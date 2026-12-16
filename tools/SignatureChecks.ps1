# Signature checks shared by tools/Publish-GitHubRelease.ps1 and the 'Check VSIX assemblies are
# signed' / 'Verify VSIX package signature' steps in build/pipelines/templates/reactor-vsix-steps.yml.
# Dot-source it from PowerShell 7.4 or later.

# True when the distinguished name has exactly one Organization (2.5.4.10) attribute and its value
# is exactly 'Microsoft Corporation'. Matching text in the subject string isn't enough: a
# substring check accepts 'O=Microsoft Corporation Services', and even an anchored regex accepts
# a quoted OU value that contains ', O=Microsoft Corporation,'.
function Test-MicrosoftOrganization([System.Security.Cryptography.X509Certificates.X500DistinguishedName] $Name) {
    $organizations = [System.Collections.Generic.List[string]]::new()
    foreach ($rdn in $Name.EnumerateRelativeDistinguishedNames()) {
        if ($rdn.HasMultipleElements) { return $false }
        if ($rdn.GetSingleElementType().Value -eq '2.5.4.10') { $organizations.Add($rdn.GetSingleElementValue()) }
    }
    $organizations.Count -eq 1 -and $organizations[0] -ceq 'Microsoft Corporation'
}

# Throws unless the file has a valid Authenticode signature from Microsoft.
function Assert-MicrosoftAuthenticode([string] $Path, [string] $Label) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid') { throw "$Label is not validly Authenticode-signed ($($signature.Status))." }
    if (-not (Test-MicrosoftOrganization $signature.SignerCertificate.SubjectName)) {
        throw "$Label is signed by '$($signature.SignerCertificate.Subject)', not Microsoft."
    }
}

# Checks every .dll/.exe inside a zip-based archive (.nupkg, .zip, .vsix), and its PowerShell
# scripts too when -Scripts is set, wherever they sit in the archive. Extracts into a new folder
# under $WorkDirectory and removes it afterwards. Returns how many files were checked.
function Assert-SignedContents([string] $Archive, [string] $WorkDirectory, [switch] $Scripts) {
    # .NET resolves a relative path against the process directory, not PowerShell's location.
    $Archive = Convert-Path -LiteralPath $Archive -ErrorAction Stop
    $extract = Join-Path (Convert-Path -LiteralPath $WorkDirectory -ErrorAction Stop) ('check-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $extract | Out-Null
    try {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [System.IO.Compression.ZipFile]::ExtractToDirectory($Archive, $extract)
        $pattern = if ($Scripts) { '\.(dll|exe|ps1|psm1)$' } else { '\.(dll|exe)$' }
        $files = @(Get-ChildItem $extract -Recurse -File | Where-Object { $_.Name -match $pattern })
        $name = [System.IO.Path]::GetFileName($Archive)
        if ($files.Count -eq 0) { throw "$name contains no files to verify." }
        foreach ($file in $files) {
            Assert-MicrosoftAuthenticode $file.FullName "$name!$([System.IO.Path]::GetRelativePath($extract, $file.FullName))"
        }
        $files.Count
    } finally {
        Remove-Item -Recurse -Force $extract -ErrorAction SilentlyContinue
    }
}

# The subject of the author signature in `dotnet nuget verify --all` output, or $null. Run the
# verify with DOTNET_CLI_UI_LANGUAGE=en-US: the labels parsed here are localized.
function Get-NuGetAuthorSubject([string] $VerifyOutput) {
    $author = [regex]::Match($VerifyOutput, '(?m)^\s*Signature type: Author\s*\r?\n\s*Subject Name: (.+?)\s*$')
    if ($author.Success) { $author.Groups[1].Value } else { $null }
}

# Throws unless the package's NuGet signatures verify and its author signature is Microsoft's.
# The drop holds packages before nuget.org adds its repository countersignature, so the author
# signature is the one that has to be Microsoft's.
function Assert-MicrosoftNuGetAuthor([string] $Package, [string] $Label) {
    $previous = $env:DOTNET_CLI_UI_LANGUAGE
    $env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
    try {
        $output = & dotnet nuget verify --all $Package 2>&1 | Out-String
        $exitCode = $LASTEXITCODE
    } finally { $env:DOTNET_CLI_UI_LANGUAGE = $previous }
    if ($exitCode -ne 0) { throw "$Label failed dotnet nuget verify (exit $exitCode):`n$output" }
    $subject = Get-NuGetAuthorSubject $output
    if (-not $subject -or -not (Test-MicrosoftOrganization ([System.Security.Cryptography.X509Certificates.X500DistinguishedName]::new($subject)))) {
        throw "$Label has a valid NuGet signature, but not a Microsoft author signature:`n$output"
    }
}

# Throws unless the certificate chains to a trusted root and is valid for code signing (EKU
# 1.3.6.1.5.5.7.3.3). Without the usage check, a trusted certificate issued only for TLS or
# client authentication would pass. Revocation servers the build network can't reach don't count
# against it.
function Assert-TrustedChain([System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate, [string] $Label) {
    $chain = [System.Security.Cryptography.X509Certificates.X509Chain]::new()
    $chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::Online
    [void]$chain.ChainPolicy.ApplicationPolicy.Add([System.Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.3'))
    [void]$chain.Build($Certificate)
    $offline = [System.Security.Cryptography.X509Certificates.X509ChainStatusFlags]::RevocationStatusUnknown -bor
        [System.Security.Cryptography.X509Certificates.X509ChainStatusFlags]::OfflineRevocation
    $errors = @($chain.ChainStatus | Where-Object { ($_.Status -band -bnot $offline) -ne 0 })
    if ($errors.Count -gt 0) {
        throw "$Label signer doesn't chain to a trusted root: $(($errors | ForEach-Object { "$($_.Status): $($_.StatusInformation.Trim())" }) -join '; ')"
    }
    ($chain.ChainElements | ForEach-Object { $_.Certificate.Subject }) -join ' <- '
}

# A VSIX is an OPC package with its own package signature, which Authenticode tools can't read.
# Visual Studio's installer checks it through System.IO.Packaging, whose signature manager is
# .NET Framework only, so the package is read in Windows PowerShell. That part verifies the
# digests and that the signatures cover every part, and hands the signer certificates back for
# the publisher and chain checks here. Returns one line per signer for the log.
function Assert-MicrosoftOpcSignature([string] $Package, [string] $Label) {
    # The reader opens it with .NET, which doesn't resolve a path against PowerShell's location.
    $Package = Convert-Path -LiteralPath $Package -ErrorAction Stop
    $reader = @'
param([string] $Path)
$ErrorActionPreference = 'Stop'
trap { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
Add-Type -AssemblyName WindowsBase
$package = [System.IO.Packaging.Package]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read)
try {
    $manager = New-Object System.IO.Packaging.PackageDigitalSignatureManager($package)
    if (-not $manager.IsSigned) { throw 'it has no package signature.' }
    $result = $manager.VerifySignatures($false)
    if ($result -ne [System.IO.Packaging.VerifyResult]::Success) { throw "its package signature doesn't verify ($result)." }
    # VerifySignatures only checks the parts a signature lists, so a part added after signing
    # still verifies. Every part but the signature infrastructure (the origin part and its
    # relationships, the signature parts, and the certificate parts they link to) must be signed.
    # Relationship parts are parts here, so this covers relationships too. Extra signatures listed
    # in the origin's relationships are verified and checked like the first one.
    $origin = $manager.SignatureOrigin
    $exempt = @{
        $origin.OriginalString = $true
        ([System.IO.Packaging.PackUriHelper]::GetRelationshipPartUri($origin)).OriginalString = $true
    }
    $signed = @{}
    $certificateRelationship = 'http://schemas.openxmlformats.org/package/2006/relationships/digital-signature/certificate'
    foreach ($signature in $manager.Signatures) {
        $signaturePart = $signature.SignaturePart
        $exempt[$signaturePart.Uri.OriginalString] = $true
        foreach ($uri in $signature.SignedParts) { $signed[$uri.OriginalString] = $true }
        # A signer certificate can be stored as its own part instead of inside the signature.
        # Exempt that part only when it is this signature's signer certificate, not anything
        # that merely declares the certificate content type.
        $relationships = @($signaturePart.GetRelationships())
        foreach ($relationship in $relationships) {
            if ($relationship.RelationshipType -ne $certificateRelationship) {
                throw "its signature part $($signaturePart.Uri) has an unexpected relationship ($($relationship.RelationshipType))."
            }
            $target = [System.IO.Packaging.PackUriHelper]::ResolvePartUri($signaturePart.Uri, $relationship.TargetUri)
            $stream = $package.GetPart($target).GetStream([System.IO.FileMode]::Open, [System.IO.FileAccess]::Read)
            try { $buffer = New-Object System.IO.MemoryStream; $stream.CopyTo($buffer); $bytes = $buffer.ToArray() } finally { $stream.Dispose() }
            if ([Convert]::ToBase64String($bytes) -ne [Convert]::ToBase64String($signature.Signer.GetRawCertData())) {
                throw "its certificate part $target isn't the signer certificate of $($signaturePart.Uri)."
            }
            $exempt[$target.OriginalString] = $true
        }
        if ($relationships.Count -gt 0) {
            $exempt[([System.IO.Packaging.PackUriHelper]::GetRelationshipPartUri($signaturePart.Uri)).OriginalString] = $true
        }
    }
    $unsigned = @($package.GetParts() | ForEach-Object { $_.Uri.OriginalString } |
        Where-Object { -not $signed.ContainsKey($_) -and -not $exempt.ContainsKey($_) })
    if ($unsigned.Count -gt 0) { throw "its package signature doesn't cover $($unsigned -join ', ')." }
    foreach ($signature in $manager.Signatures) { 'SIGNER ' + [Convert]::ToBase64String($signature.Signer.GetRawCertData()) }
} finally { $package.Close() }
'@
    $script = Join-Path ([System.IO.Path]::GetTempPath()) "read-opc-signature-$([guid]::NewGuid().ToString('N')).ps1"
    Set-Content -Path $script -Value $reader -Encoding utf8
    try {
        $output = & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $script -Path $Package 2>&1 | Out-String
        $exitCode = $LASTEXITCODE
    } finally { Remove-Item $script -ErrorAction SilentlyContinue }
    if ($exitCode -ne 0) { throw "$Label failed the VSIX package signature check: $($output.Trim())" }
    $signers = @([regex]::Matches($output, '(?m)^SIGNER (\S+)') | ForEach-Object { $_.Groups[1].Value })
    if ($signers.Count -eq 0) { throw "$Label failed the VSIX package signature check: no signer certificate." }
    foreach ($raw in $signers) {
        $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new([Convert]::FromBase64String($raw))
        if (-not (Test-MicrosoftOrganization $certificate.SubjectName)) { throw "$Label is signed by '$($certificate.Subject)', not Microsoft." }
        # VerifySignatures checks only the digests, so a self-signed certificate claiming
        # Microsoft as its organization would pass without this.
        "Signed by $(Assert-TrustedChain $certificate $Label)"
    }
}
