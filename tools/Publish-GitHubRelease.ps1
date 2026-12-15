#Requires -Version 7.0
<#
.SYNOPSIS
    Creates the GitHub release for a Reactor version from the signed OneBranch build.

.DESCRIPTION
    GitHub releases carry only files the OneBranch Official pipeline (definition 1181 in
    github-private/microsoft) built and signed. The pipeline can't create the release itself:
    the microsoft org caps the personal access tokens a GitHub service connection would need at
    8 days. So a maintainer runs this script with their own `az` and `gh` logins after that
    pipeline's run for the tag has succeeded (nuget.org publish included).

    The script:
      1. Finds the succeeded Official run for the tag (or takes -BuildId) and checks it was built
         from the tag's commit.
      2. Downloads its drop_build_main and drop_build_vsix artifacts.
      3. Picks the release assets: the three .nupkg files, reactor-skill-kit-<version>.zip and
         Reactor.VsExtension.vsix.
         .snupkg symbol packages are not attached (they go to nuget.org with the push).
      4. Verifies each asset is Microsoft-signed: the NuGet package signature on every .nupkg,
         Authenticode on every .dll/.exe inside the packages, the kit and the VSIX and on the
         kit's PowerShell scripts, and the VSIX's OPC package signature (Microsoft signer,
         trusted chain). Any unsigned or non-Microsoft file stops the script.
      5. Creates a DRAFT GitHub release with those files and the notes from
         tools/release-notes.template.md. Review it, then publish it (or pass -Publish).

    Run with -WhatIf to do steps 1-4 without creating anything.

.PARAMETER Tag
    The release tag, for example v0.1.0-preview.19.

.PARAMETER BuildId
    The Official pipeline run to take the files from. Defaults to the latest succeeded run for
    the tag.

.PARAMETER Publish
    Publish the release instead of leaving it as a draft.

.EXAMPLE
    pwsh tools/Publish-GitHubRelease.ps1 -Tag v0.1.0-preview.19 -WhatIf

.EXAMPLE
    pwsh tools/Publish-GitHubRelease.ps1 -Tag v0.1.0-preview.19
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Tag,

    [int] $BuildId,

    [switch] $Publish,

    [string] $Repository = 'microsoft/microsoft-ui-reactor',
    [string] $Organization = 'github-private',
    [string] $Project = 'microsoft',
    [int] $DefinitionId = 1181,
    [string] $WorkDirectory = (Join-Path ([System.IO.Path]::GetTempPath()) "reactor-release-$Tag")
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$version = $Tag.Substring(1)
$packageIds = 'Microsoft.UI.Reactor', 'Microsoft.UI.Reactor.Advanced', 'Microsoft.UI.Reactor.Devtools'
$microsoftSigner = 'O=Microsoft Corporation'

function Assert-Tool([string] $name, [string] $hint) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) { throw "'$name' is not on PATH. $hint" }
}

function Invoke-Native([string] $file, [string[]] $arguments) {
    $output = & $file @arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "$file $($arguments -join ' ') failed (exit $LASTEXITCODE):`n$output" }
    $output
}

function Get-AdoHeaders {
    # 499b84ac-... is the Azure DevOps resource ID.
    $token = & az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $token) {
        throw "Could not get an Azure DevOps token. Run 'az login' with an account that can read $Organization/$Project."
    }
    @{ Authorization = "Bearer $token" }
}

function Get-OfficialBuild($headers) {
    $base = "https://dev.azure.com/$Organization/$Project/_apis/build/builds"
    if ($BuildId) {
        $build = Invoke-RestMethod -Headers $headers "$base/$($BuildId)?api-version=7.1"
    } else {
        $query = "definitions=$DefinitionId&branchName=refs/tags/$Tag&statusFilter=completed&resultFilter=succeeded&queryOrder=finishTimeDescending&`$top=1&api-version=7.1"
        $build = (Invoke-RestMethod -Headers $headers "$($base)?$query").value | Select-Object -First 1
        if (-not $build) {
            throw "No succeeded run of pipeline $DefinitionId for refs/tags/$Tag. Wait for the Official run (including Production_PublishNuGet) to succeed, or pass -BuildId."
        }
    }
    if ($build.definition.id -ne $DefinitionId) { throw "Build $($build.id) is from pipeline $($build.definition.id), not the Official pipeline $DefinitionId." }
    if ($build.sourceBranch -ne "refs/tags/$Tag") { throw "Build $($build.id) ran on $($build.sourceBranch), not refs/tags/$Tag." }
    if ($build.status -ne 'completed' -or $build.result -ne 'succeeded') {
        throw "Build $($build.id) is $($build.status)/$($build.result). Only a succeeded Official run may be released."
    }
    $build
}

function Get-TagCommit {
    $ref = Invoke-Native gh @('api', "repos/$Repository/git/ref/tags/$Tag") | ConvertFrom-Json
    $object = $ref.object
    # Annotated tags point at a tag object; follow it to the commit.
    while ($object.type -eq 'tag') {
        $object = (Invoke-Native gh @('api', "repos/$Repository/git/tags/$($object.sha)") | ConvertFrom-Json).object
    }
    $object.sha
}

function Save-BuildArtifact($headers, $build, [string] $name, [string] $destination) {
    $uri = "https://dev.azure.com/$Organization/$Project/_apis/build/builds/$($build.id)/artifacts?artifactName=$name&api-version=7.1"
    $artifact = Invoke-RestMethod -Headers $headers $uri -SkipHttpErrorCheck -StatusCodeVariable status
    if ($status -ge 400 -and $status -ne 404) { throw "Reading the '$name' artifact of build $($build.id) failed (HTTP $status)." }
    if ($status -eq 404 -or -not $artifact.resource.downloadUrl) { throw "Build $($build.id) has no '$name' artifact." }
    $zip = Join-Path $WorkDirectory "$name.zip"
    Write-Host "Downloading $name from build $($build.id)..."
    Invoke-WebRequest -Headers $headers -Uri $artifact.resource.downloadUrl -OutFile $zip
    Expand-Archive -Path $zip -DestinationPath $destination -Force
    Remove-Item $zip
    $root = Join-Path $destination $name
    if (-not (Test-Path $root)) { throw "The '$name' artifact didn't extract to $root." }
    $root
}

function Assert-MicrosoftAuthenticode([string] $path, [string] $label) {
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    if ($signature.Status -ne 'Valid') { throw "$label is not validly Authenticode-signed ($($signature.Status))." }
    if ($signature.SignerCertificate.Subject -notmatch [regex]::Escape($microsoftSigner)) {
        throw "$label is signed by '$($signature.SignerCertificate.Subject)', not Microsoft."
    }
}

# Checks every .dll/.exe inside a zip-based package (and its .ps1 files when -Scripts is set).
function Assert-SignedContents([string] $archive, [switch] $Scripts) {
    $extract = Join-Path $WorkDirectory ('check-' + [System.IO.Path]::GetFileNameWithoutExtension($archive))
    if (Test-Path $extract) { Remove-Item -Recurse -Force $extract }
    New-Item -ItemType Directory -Path $extract | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($archive, $extract)
    $pattern = if ($Scripts) { '\.(dll|exe|ps1|psm1)$' } else { '\.(dll|exe)$' }
    # RID-specific native files under runtimes/ come from third-party packages and aren't re-signed.
    $files = @(Get-ChildItem $extract -Recurse -File | Where-Object {
        $_.Name -match $pattern -and $_.FullName -notmatch '[\\/]runtimes[\\/]'
    })
    if ($files.Count -eq 0) { throw "$([System.IO.Path]::GetFileName($archive)) contains no files to verify." }
    foreach ($file in $files) {
        Assert-MicrosoftAuthenticode $file.FullName "$([System.IO.Path]::GetFileName($archive))!$([System.IO.Path]::GetRelativePath($extract, $file.FullName))"
    }
    Remove-Item -Recurse -Force $extract
    $files.Count
}

# A VSIX is an OPC package with its own package signature, which Authenticode tools can't read.
# Visual Studio's installer checks it through System.IO.Packaging, which is .NET Framework only,
# so this runs in Windows PowerShell. Same check as 'Verify VSIX package signature' in
# build/pipelines/templates/reactor-vsix-steps.yml.
function Assert-MicrosoftOpcSignature([string] $package, [string] $label) {
    $check = Join-Path $WorkDirectory 'check-opc-signature.ps1'
    @'
param([string] $Path, [string] $Signer)
$ErrorActionPreference = 'Stop'
trap { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
Add-Type -AssemblyName WindowsBase
$package = [System.IO.Packaging.Package]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read)
try {
    $manager = New-Object System.IO.Packaging.PackageDigitalSignatureManager($package)
    if (-not $manager.IsSigned) { throw 'it has no package signature.' }
    $result = $manager.VerifySignatures($false)
    if ($result -ne [System.IO.Packaging.VerifyResult]::Success) { throw "its package signature doesn't verify ($result)." }
    foreach ($signature in $manager.Signatures) {
        $certificate = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($signature.Signer)
        if ($certificate.Subject -notmatch [regex]::Escape($Signer)) { throw "it is signed by '$($certificate.Subject)', not Microsoft." }
        # VerifySignatures checks only the digests, so the signer must also chain to a trusted
        # root. Unreachable revocation servers alone don't count against it.
        $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
        $chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::Online
        [void]$chain.Build($certificate)
        $offline = [System.Security.Cryptography.X509Certificates.X509ChainStatusFlags]::RevocationStatusUnknown -bor
            [System.Security.Cryptography.X509Certificates.X509ChainStatusFlags]::OfflineRevocation
        $errors = @($chain.ChainStatus | Where-Object { ($_.Status -band -bnot $offline) -ne 0 })
        if ($errors.Count -gt 0) { throw "its signer doesn't chain to a trusted root: $(($errors | ForEach-Object { $_.Status }) -join ', ')." }
    }
} finally { $package.Close() }
'@ | Set-Content -Path $check -Encoding utf8
    $output = & powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $check -Path $package -Signer $microsoftSigner 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "$label failed the VSIX package signature check: $($output.Trim())" }
}

function Get-ReleaseAssets([string] $drop, [string] $vsixDrop) {
    $assets = [System.Collections.Generic.List[string]]::new()
    foreach ($id in $packageIds) {
        $package = Join-Path $drop "nupkg/$id.$version.nupkg"
        if (-not (Test-Path $package)) { throw "Missing $id.$version.nupkg in drop_build_main/nupkg." }
        $assets.Add($package)
    }
    $kit = Join-Path $drop "kit/reactor-skill-kit-$version.zip"
    if (-not (Test-Path $kit)) { throw "Missing reactor-skill-kit-$version.zip in drop_build_main/kit." }
    $assets.Add($kit)
    $vsix = Join-Path $vsixDrop 'vsix/Reactor.VsExtension.vsix'
    if (-not (Test-Path $vsix)) { throw 'Missing Reactor.VsExtension.vsix in drop_build_vsix/vsix.' }
    $assets.Add($vsix)
    $assets
}

function Assert-ReleaseAssetsSigned([string[]] $assets) {
    foreach ($asset in $assets) {
        $name = [System.IO.Path]::GetFileName($asset)
        if ($name -like '*.nupkg') {
            $output = Invoke-Native dotnet @('nuget', 'verify', '--all', $asset)
            if ($output -notmatch [regex]::Escape($microsoftSigner)) { throw "$name has a valid NuGet signature, but not from Microsoft:`n$output" }
            $count = Assert-SignedContents $asset
        } elseif ($name -like '*.zip') {
            $count = Assert-SignedContents $asset -Scripts
        } elseif ($name -like '*.vsix') {
            Assert-MicrosoftOpcSignature $asset $name
            $count = Assert-SignedContents $asset
        } else {
            throw "Don't know how to verify $name."
        }
        Write-Host "  $name signed by Microsoft ($count files checked)"
    }
}

Assert-Tool az 'Install the Azure CLI and run az login.'
Assert-Tool gh 'Install the GitHub CLI and run gh auth login.'
Assert-Tool dotnet 'Install the .NET SDK (see global.json).'
Assert-Tool powershell.exe 'Run this on Windows: the VSIX package signature check needs Windows PowerShell.'
Invoke-Native gh @('auth', 'status') | Out-Null

# -WhatIf only skips creating the release. Downloading and verifying always run.
$dryRun = [bool] $WhatIfPreference
$WhatIfPreference = $false

if (Test-Path $WorkDirectory) { Remove-Item -Recurse -Force $WorkDirectory }
New-Item -ItemType Directory -Path $WorkDirectory | Out-Null

$headers = Get-AdoHeaders
$build = Get-OfficialBuild $headers
$tagCommit = Get-TagCommit
if ($build.sourceVersion -ne $tagCommit) {
    throw "Build $($build.id) built $($build.sourceVersion), but $Tag points at $tagCommit."
}
Write-Host "Using Official run $($build.id) ($($build._links.web.href)) for $Tag at $tagCommit."

& gh release view $Tag --repo $Repository *> $null
if ($LASTEXITCODE -eq 0) {
    $message = "A GitHub release for $Tag already exists. Delete it first if it's incomplete."
    if (-not $dryRun) { throw $message }
    Write-Warning $message
}

$drop = Save-BuildArtifact $headers $build 'drop_build_main' (Join-Path $WorkDirectory 'artifacts')
$vsixDrop = Save-BuildArtifact $headers $build 'drop_build_vsix' (Join-Path $WorkDirectory 'artifacts')
$assets = @(Get-ReleaseAssets $drop $vsixDrop)
Write-Host 'Verifying signatures:'
Assert-ReleaseAssetsSigned $assets

$template = Join-Path $PSScriptRoot 'release-notes.template.md'
$notes = Join-Path $WorkDirectory 'release-notes.md'
(Get-Content -Raw $template).Replace('{{VERSION}}', $version).Replace('{{TAG}}', $Tag) |
    Set-Content -Path $notes -Encoding utf8NoBOM

$arguments = @('release', 'create', $Tag, '--repo', $Repository, '--verify-tag',
    '--title', "Reactor $version", '--notes-file', $notes, '--generate-notes')
if ($version.Contains('-')) { $arguments += '--prerelease' }
if (-not $Publish) { $arguments += '--draft' }
$arguments += $assets

$what = if ($Publish) { 'published release' } else { 'draft release' }
if ($dryRun) {
    Write-Host "What if: would create a $what for $Repository $Tag with:"
    $assets | ForEach-Object { Write-Host "  $([System.IO.Path]::GetFileName($_))" }
    Write-Host "Release notes: $notes"
} else {
    $url = (Invoke-Native gh $arguments).Trim()
    Write-Host "Created $($what): $url"
    if (-not $Publish) {
        Write-Host "Review it, then publish with: gh release edit $Tag --repo $Repository --draft=false"
    }
}
