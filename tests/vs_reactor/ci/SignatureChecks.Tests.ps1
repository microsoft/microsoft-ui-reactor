<#
.SYNOPSIS
    Headless tests for tools/SignatureChecks.ps1, the signature checks the OneBranch VSIX job
    and tools/Publish-GitHubRelease.ps1 run before a VSIX or package can ship.

.DESCRIPTION
    No build, no network, no Visual Studio. The VSIX packages under test are built here with
    System.IO.Packaging in Windows PowerShell and signed with a throwaway self-signed
    certificate, so none of them can chain to a trusted root. That makes the chain error the
    positive control: a correctly signed package must get past the digest, coverage and
    publisher checks and stop *only* at the chain. Each broken package must stop at the check
    that is meant to catch it instead, so a check that stops working shows up as the chain
    error (or no error) arriving where its own error should have.

    PowerShell 7 only: the checks use X500DistinguishedName.EnumerateRelativeDistinguishedNames,
    which .NET Framework doesn't have. They start Windows PowerShell themselves to read the
    package, so that path is exercised here too.

    Run locally:  pwsh tests/vs_reactor/ci/SignatureChecks.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Run these tests with PowerShell 7 (pwsh).' }

$script:Pass = 0
$script:Fail = 0
$script:Failures = New-Object System.Collections.Generic.List[string]

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add($Message) }
}

# Runs the VSIX check and returns its error message, or '' when it passed.
function Get-OpcCheckError([string] $Path) {
    try { Assert-MicrosoftOpcSignature $Path (Split-Path $Path -Leaf) | Out-Null; '' }
    catch { $_.Exception.Message }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
. (Join-Path $repoRoot 'tools\SignatureChecks.ps1')

# --- Test-MicrosoftOrganization -------------------------------------------------------------

function Test-Organization([string] $Subject) {
    Test-MicrosoftOrganization ([System.Security.Cryptography.X509Certificates.X500DistinguishedName]::new($Subject))
}

Assert-True (Test-Organization 'CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US') `
    'The subject of a real Microsoft signing certificate must be accepted.'
Assert-True (-not (Test-Organization 'CN=Contoso, O=Microsoft Corporation Services Ltd')) `
    'An organization that only starts with "Microsoft Corporation" must be rejected.'
Assert-True (-not (Test-Organization 'CN=Contoso, O=microsoft corporation')) `
    'The organization must match exactly, including case.'
Assert-True (-not (Test-Organization 'CN=Contoso, O=Microsoft Corporation, O=Contoso')) `
    'A subject with a second organization must be rejected.'
Assert-True (-not (Test-Organization 'CN=Contoso, O=Contoso')) 'Another publisher must be rejected.'
# A quoted value that contains the Microsoft organization text. The anchored regex the pipeline
# used before matches it (checked here so the case keeps testing something), and the name-part
# check must not.
$quoted = 'CN=Contoso, OU="Team, O=Microsoft Corporation, Unit", O=Contoso'
$parsed = [System.Security.Cryptography.X509Certificates.X500DistinguishedName]::new($quoted)
Assert-True ($parsed.Name -match '(^|,\s*)O=Microsoft Corporation(,|$)') `
    "The quoted-OU case no longer fools a subject regex ('$($parsed.Name)'), so it tests nothing."
Assert-True (-not (Test-MicrosoftOrganization $parsed)) `
    'An OU value containing ", O=Microsoft Corporation," must not count as the organization.'

# --- Assert-MicrosoftOpcSignature -------------------------------------------------------------

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('signature-checks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    # Code signing EKU by default, like the certificates ESRP signs VSIX packages with.
    function New-TestCertificate([string] $Subject, [string] $Name, [string] $Eku = '1.3.6.1.5.5.7.3.3') {
        $rsa = [System.Security.Cryptography.RSA]::Create(2048)
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            $Subject, $rsa, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $usages = [System.Security.Cryptography.OidCollection]::new()
        [void]$usages.Add([System.Security.Cryptography.Oid]::new($Eku))
        $request.CertificateExtensions.Add([System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($usages, $false))
        $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddDays(-1), [DateTimeOffset]::UtcNow.AddDays(1))
        $path = Join-Path $tmp "$Name.pfx"
        [System.IO.File]::WriteAllBytes($path, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, 'test'))
        $path
    }

    # Builds a small VSIX-shaped package, signs every part with the certificate (unless
    # -NoSign), and optionally adds an unsigned part afterwards, the way an attacker would.
    # -CertificatePart stores the signer certificate as its own part, the other layout OPC allows.
    $builder = Join-Path $tmp 'build-package.ps1'
    Set-Content -Path $builder -Encoding utf8 -Value @'
param([string] $Path, [string] $Pfx, [switch] $NoSign, [switch] $AddUnsignedPart, [switch] $AddFakeCertificatePart, [switch] $CertificatePart)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase
function Add-Part($package, [string] $uri, [string] $type, [string] $text) {
    $part = $package.CreatePart([Uri]$uri, $type)
    $writer = New-Object System.IO.StreamWriter($part.GetStream())
    $writer.Write($text)
    $writer.Dispose()
    $part
}
$package = [System.IO.Packaging.Package]::Open($Path, [System.IO.FileMode]::Create, [System.IO.FileAccess]::ReadWrite)
try {
    $manifest = Add-Part $package '/extension.vsixmanifest' 'text/xml' '<PackageManifest />'
    [void](Add-Part $package '/Reactor.VsExtension.pkgdef' 'text/plain' '[$RootKey$]')
    [void]$package.CreateRelationship($manifest.Uri, [System.IO.Packaging.TargetMode]::Internal, 'http://schemas.microsoft.com/developer/vsx-schema/2011')
    if (-not $NoSign) {
        $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Pfx, 'test')
        $manager = New-Object System.IO.Packaging.PackageDigitalSignatureManager($package)
        $manager.CertificateOption = if ($CertificatePart) { [System.IO.Packaging.CertificateEmbeddingOption]::InCertificatePart } else { [System.IO.Packaging.CertificateEmbeddingOption]::InSignaturePart }
        $parts = New-Object 'System.Collections.Generic.List[Uri]'
        foreach ($part in $package.GetParts()) { $parts.Add($part.Uri) }
        [void]$manager.Sign($parts, $certificate)
    }
} finally { $package.Close() }
if ($AddUnsignedPart) {
    $package = [System.IO.Packaging.Package]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite)
    try { [void](Add-Part $package '/extra/readme.txt' 'text/plain' 'not signed') } finally { $package.Close() }
}
# An unsigned payload that only claims to be a signature certificate.
if ($AddFakeCertificatePart) {
    $package = [System.IO.Packaging.Package]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite)
    try { [void](Add-Part $package '/extra/payload.cer' 'application/vnd.openxmlformats-package.digital-signature-certificate' 'not a certificate') } finally { $package.Close() }
}
'@

    function New-TestVsix([string] $Name, [string] $Pfx, [switch] $NoSign, [switch] $AddUnsignedPart, [switch] $AddFakeCertificatePart, [switch] $CertificatePart) {
        $path = Join-Path $tmp "$Name.vsix"
        $arguments = @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', $builder, '-Path', $path, '-Pfx', $Pfx)
        if ($NoSign) { $arguments += '-NoSign' }
        if ($AddUnsignedPart) { $arguments += '-AddUnsignedPart' }
        if ($AddFakeCertificatePart) { $arguments += '-AddFakeCertificatePart' }
        if ($CertificatePart) { $arguments += '-CertificatePart' }
        $output = & powershell.exe @arguments 2>&1 | Out-String
        if ($LASTEXITCODE -ne 0) { throw "Building $Name.vsix failed: $output" }
        $path
    }

    $microsoftPfx = New-TestCertificate 'CN=Test Signer, O=Microsoft Corporation, L=Redmond, S=Washington, C=US' 'microsoft'
    $contosoPfx = New-TestCertificate 'CN=Test Signer, O=Contoso' 'contoso'
    $tlsPfx = New-TestCertificate 'CN=Test Signer, O=Microsoft Corporation' 'tls' '1.3.6.1.5.5.7.3.1'

    # Positive control: everything holds except the chain, so the chain is what must fail.
    $signed = Get-OpcCheckError (New-TestVsix 'signed' $microsoftPfx)
    Assert-True ($signed -match "doesn't chain to a trusted root") `
        "A fully signed package must pass the digest, coverage and publisher checks and stop only at the chain. Got: [$signed]"
    Assert-True ($signed -notmatch 'NotValidForUsage') `
        "A code-signing certificate must not be rejected for its usage. Got: [$signed]"

    # A certificate that is only valid for TLS server authentication isn't a code-signing
    # certificate, however trusted it is. The positive control above shows the usage error is
    # specific to this one.
    $tls = Get-OpcCheckError (New-TestVsix 'tls' $tlsPfx)
    Assert-True ($tls -match 'NotValidForUsage') "A TLS-only certificate must be rejected for its usage. Got: [$tls]"

    $unsignedPart = Get-OpcCheckError (New-TestVsix 'unsigned-part' $microsoftPfx -AddUnsignedPart)
    Assert-True ($unsignedPart -match "doesn't cover /extra/readme\.txt") `
        "A part added after signing must be rejected by the coverage check. Got: [$unsignedPart]"

    $fakeCertificate = Get-OpcCheckError (New-TestVsix 'fake-certificate' $microsoftPfx -AddFakeCertificatePart)
    Assert-True ($fakeCertificate -match "doesn't cover /extra/payload\.cer") `
        "An unsigned part must not be exempt just because it declares the certificate content type. Got: [$fakeCertificate]"

    # The signer certificate in its own part is signature infrastructure, not an unsigned payload.
    $certificatePart = Get-OpcCheckError (New-TestVsix 'certificate-part' $microsoftPfx -CertificatePart)
    Assert-True ($certificatePart -match "doesn't chain to a trusted root") `
        "A package that stores its signer certificate as a part must stop only at the chain. Got: [$certificatePart]"

    $unsigned = Get-OpcCheckError (New-TestVsix 'unsigned' $microsoftPfx -NoSign)
    Assert-True ($unsigned -match 'has no package signature') "An unsigned package must be rejected. Got: [$unsigned]"

    $contoso = Get-OpcCheckError (New-TestVsix 'contoso' $contosoPfx)
    Assert-True ($contoso -match "signed by 'CN=Test Signer, O=Contoso', not Microsoft") `
        "A package signed by another publisher must be rejected before the chain check. Got: [$contoso]"

    # Changing a signed part after signing breaks its digest.
    $tampered = New-TestVsix 'tampered' $microsoftPfx
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($tampered, [System.IO.Compression.ZipArchiveMode]::Update)
    try {
        $stream = $zip.GetEntry('extension.vsixmanifest').Open()
        [void]$stream.Seek(0, [System.IO.SeekOrigin]::End)
        $stream.WriteByte(32)
        $stream.Dispose()
    } finally { $zip.Dispose() }
    $tamperedError = Get-OpcCheckError $tampered
    Assert-True ($tamperedError -match "package signature doesn't verify") `
        "A package whose signed part changed must fail digest verification. Got: [$tamperedError]"

    # --- Assert-SignedContents ------------------------------------------------------------------

    # Builds a zip from name -> source-file pairs.
    function New-TestArchive([string] $Name, [hashtable] $Entries) {
        $path = Join-Path $tmp $Name
        $zip = [System.IO.Compression.ZipFile]::Open($path, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in $Entries.GetEnumerator()) {
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key)
            }
        } finally { $zip.Dispose() }
        $path
    }

    function Get-ContentsCheckError([string] $Archive, [switch] $Scripts) {
        try { Assert-SignedContents $Archive $tmp -Scripts:$Scripts | Out-Null; '' }
        catch { $_.Exception.Message }
    }

    # pwsh's own assemblies are Microsoft-signed, which makes them the positive control.
    $signedDll = Join-Path $PSHOME 'pwsh.dll'
    Assert-True ((Get-AuthenticodeSignature $signedDll).Status -eq 'Valid') "$signedDll isn't validly signed, so the cases below test nothing."
    $unsignedDll = Join-Path $tmp 'Unsigned.dll'
    Add-Type -TypeDefinition 'public static class UnsignedProbe { }' -OutputAssembly $unsignedDll -OutputType Library
    $unsignedScript = Join-Path $tmp 'install.ps1'
    Set-Content -Path $unsignedScript -Value 'Write-Host hi'

    $good = New-TestArchive 'good.zip' @{ 'lib/net10.0/pwsh.dll' = $signedDll; 'tools/install.ps1' = $unsignedScript }
    Assert-True ((Assert-SignedContents $good $tmp) -eq 1) 'An archive of Microsoft-signed assemblies must pass, counting each one.'
    # Relative paths resolve against PowerShell's location, which .NET alone doesn't see.
    Push-Location $tmp
    try {
        Assert-True ([System.IO.Directory]::GetCurrentDirectory() -ne (Get-Location).ProviderPath) `
            "The process directory already is $tmp, so the relative-path case tests nothing."
        $relative = try { Assert-SignedContents '.\good.zip' '.' | Out-Null; '' } catch { $_.Exception.Message }
        Assert-True ($relative -eq '') "Relative archive and work paths must resolve against the current location. Got: [$relative]"
    } finally { Pop-Location }    Assert-True ((Get-ContentsCheckError $good -Scripts) -match 'install\.ps1 is not validly Authenticode-signed') `
        'With -Scripts, an unsigned PowerShell script must be rejected.'

    # No folder is exempt: third-party native files under runtimes/ are what an exemption would hide.
    $native = New-TestArchive 'native.nupkg' @{ 'lib/net10.0/pwsh.dll' = $signedDll; 'runtimes/win-x64/native/Unsigned.dll' = $unsignedDll }
    $nativeError = Get-ContentsCheckError $native
    Assert-True ($nativeError -match 'native\.nupkg!runtimes[\\/]win-x64[\\/]native[\\/]Unsigned\.dll is not validly Authenticode-signed') `
        "An unsigned DLL under runtimes/ must be rejected. Got: [$nativeError]"
    $empty = New-TestArchive 'empty.zip' @{ 'readme.txt' = $unsignedScript }
    Assert-True ((Get-ContentsCheckError $empty) -match 'contains no files to verify') 'An archive with nothing to check must not pass vacuously.'
    Assert-True (@(Get-ChildItem $tmp -Directory -Filter 'check-*').Count -eq 0) 'Assert-SignedContents must remove its extraction folders, also after a failure.'

    # --- Get-NuGetAuthorSubject -----------------------------------------------------------------

    # Shape of `dotnet nuget verify --all` output (en-US) for a drop package, before nuget.org adds
    # its repository countersignature.
    $verifyOutput = @"
Verifying Microsoft.UI.Reactor.Devtools.0.1.0-preview.18
Content hash: lrWonb9vk/UaaJg36H0LhOkN9BtddRq4Hyz+SZu/sqAwf8lAZ1FElSmrYeYEI8ghk9DTAeGSlSdvtXkyfB3INw==

Signature type: Author
  Subject Name: CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US
  SHA256 hash: 9A1B131BEE0605433056A4EA3815478A8E177961A968C6C0027C1093D1FEB630
  Valid from: 9/7/2026 5:00:00 PM to 12/3/2027 3:59:59 PM
"@
    Assert-True ((Get-NuGetAuthorSubject $verifyOutput) -eq 'CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US') `
        'The author signature subject must be read from verify output.'
    $repositoryOnly = $verifyOutput.Replace('Signature type: Author', 'Signature type: Repository')
    Assert-True ($null -eq (Get-NuGetAuthorSubject $repositoryOnly)) 'A repository signature must not count as the author signature.'
    Assert-True ($null -eq (Get-NuGetAuthorSubject 'Package signature validation failed.')) 'Output without a signature must give no subject.'
} finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

Write-Host "SignatureChecks tests: $script:Pass passed, $script:Fail failed."
if ($script:Fail -gt 0) {
    $script:Failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    exit 1
}
# The negative cases leave $LASTEXITCODE at 1 from the Windows PowerShell reader, and the
# Actions pwsh wrapper exits with $LASTEXITCODE when the script doesn't set one.
exit 0
