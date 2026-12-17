<#
.SYNOPSIS
    Headless tests for tools/ReleaseChecks.ps1, the version guard and package checks the OneBranch
    build and .github/workflows/release.yml run before anything ships.

.DESCRIPTION
    No build, no network. The packages under test are zips built here, holding an assembly
    compiled here, so each check sees one good input it must accept and one broken input it must
    reject for the reason it exists.

    Run locally:  pwsh tests/vs_reactor/ci/ReleaseChecks.Tests.ps1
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

# Runs the block and returns its error message, or '' when it passed.
function Get-Error([scriptblock] $Block) {
    try { & $Block | Out-Null; '' } catch { $_.Exception.Message }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
. (Join-Path $repoRoot 'tools\ReleaseChecks.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem

$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('release-checks-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    # --- Get-ReactorPublicVersion / Assert-ReleaseVersion ---------------------------------------

    $props = Join-Path $tmp 'Directory.Build.props'
    Set-Content -Path $props -Value @'
<Project>
  <PropertyGroup>
    <!-- <ReactorPublicVersion>9.9.9</ReactorPublicVersion> -->
    <ReactorPublicVersion>0.1.0-preview.18</ReactorPublicVersion>
    <ReactorPublicVersion> 0.1.0-preview.19 </ReactorPublicVersion>
  </PropertyGroup>
</Project>
'@
    Assert-True ((Get-ReactorPublicVersion $props) -eq '0.1.0-preview.19') `
        'The last live <ReactorPublicVersion> must win, ignoring comments, as in MSBuild.'
    $real = Get-ReactorPublicVersion (Join-Path $repoRoot 'Directory.Build.props')
    Assert-True ($real -match '^\d+\.\d+\.\d+') "The repository's own ReactorPublicVersion must parse. Got: [$real]"

    Assert-True ((Assert-ReleaseVersion 'refs/tags/v0.1.0-preview.19' '0.1.0-preview.19' 'release' $props) -eq '0.1.0-preview.19') `
        'A tag build whose package version, tag and ReactorPublicVersion agree must pass and return the version.'
    Assert-True ($null -eq (Assert-ReleaseVersion 'refs/heads/main' '0.1.0-preview.19.4' 'release' $props)) `
        'A branch build is not a release build and must not be checked.'
    Assert-True ($null -eq (Assert-ReleaseVersion 'refs/tags/v0.1.0-preview.19' '0.2.0-nightly.1' 'nightly' $props)) `
        'A nightly build is not a release build and must not be checked.'
    $override = Get-Error { Assert-ReleaseVersion 'refs/tags/v0.1.0-preview.19' '0.1.0-preview.20' 'release' $props }
    Assert-True ($override -match "Package version '0\.1\.0-preview\.20' does not match release tag version '0\.1\.0-preview\.19'") `
        "A tag build queued with another version must fail. Got: [$override]"
    $stale = Get-Error { Assert-ReleaseVersion 'refs/tags/v0.1.0-preview.20' '0.1.0-preview.20' 'release' $props }
    Assert-True ($stale -match "Release tag version '0\.1\.0-preview\.20' does not match ReactorPublicVersion '0\.1\.0-preview\.19'") `
        "A tag without the matching ReactorPublicVersion bump must fail. Got: [$stale]"

    # --- Assert-PackagesAnyCpu / Assert-PackageLayout -------------------------------------------

    $anyCpuDll = Join-Path $tmp 'AnyCpu.dll'
    Add-Type -TypeDefinition 'public static class ReleaseChecksProbe { }' -OutputAssembly $anyCpuDll -OutputType Library
    # Same assembly with the COFF machine set to ARM64 (0xAA64), like the preview.15/16 copy.
    $arm64Dll = Join-Path $tmp 'Arm64.dll'
    $bytes = [System.IO.File]::ReadAllBytes($anyCpuDll)
    $machine = [BitConverter]::ToInt32($bytes, 0x3C) + 4
    $bytes[$machine] = 0x64; $bytes[$machine + 1] = 0xAA
    [System.IO.File]::WriteAllBytes($arm64Dll, $bytes)
    $file = Join-Path $tmp 'file.bin'
    Set-Content -Path $file -Value 'x'

    function New-Package([string] $Directory, [string] $Name, [hashtable] $Entries) {
        New-Item -ItemType Directory -Force -Path $Directory | Out-Null
        $zip = [System.IO.Compression.ZipFile]::Open((Join-Path $Directory $Name), [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($entry in $Entries.GetEnumerator()) {
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key)
            }
        } finally { $zip.Dispose() }
    }

    # A good set of the three packages. $Core overrides or adds entries in the framework package.
    function New-PackageSet([string] $Name, [hashtable] $Core = @{}, [switch] $NoDevtools) {
        $dir = Join-Path $tmp $Name
        $tfm = 'lib/net10.0-windows10.0.22621'
        $entries = @{
            "$tfm/Microsoft.UI.Reactor.dll" = $anyCpuDll
            "$tfm/Microsoft.UI.Reactor.pri" = $file
            "$tfm/Microsoft.UI.Reactor/Hosting/ReactorApplication.xbf" = $file
            "$tfm/Reactor.Wrappers.Abstractions.dll" = $anyCpuDll
            'runtimes/win-arm64/native/Native.dll' = $arm64Dll
        }
        foreach ($key in $Core.Keys) { $entries[$key] = $Core[$key] }
        New-Package $dir 'Microsoft.UI.Reactor.0.1.0-preview.19.nupkg' $entries
        New-Package $dir 'Microsoft.UI.Reactor.Advanced.0.1.0-preview.19.nupkg' @{ "$tfm/Microsoft.UI.Reactor.Advanced.dll" = $anyCpuDll }
        if (-not $NoDevtools) {
            New-Package $dir 'Microsoft.UI.Reactor.Devtools.0.1.0-preview.19.nupkg' @{ "$tfm/Microsoft.UI.Reactor.Devtools.dll" = $anyCpuDll }
        }
        $dir
    }

    $good = New-PackageSet 'good'
    $checked = @(Assert-PackagesAnyCpu $good)
    Assert-True ($checked.Count -eq 4) "Every managed DLL outside runtimes/ must be checked. Got: [$($checked -join '; ')]"
    Assert-True ((Assert-PackageLayout $good) -eq 3) 'A complete set of three packages must pass the layout check.'

    $arm64 = New-PackageSet 'arm64' @{ 'lib/net10.0-windows10.0.22621/Reactor.Wrappers.Abstractions.dll' = $arm64Dll }
    $arm64Error = Get-Error { Assert-PackagesAnyCpu $arm64 }
    Assert-True ($arm64Error -match 'Reactor\.Wrappers\.Abstractions\.dll has machine Arm64') `
        "An ARM64-only Reactor.Wrappers.Abstractions.dll must be rejected. Got: [$arm64Error]"

    $noWrappers = Join-Path $tmp 'no-wrappers'
    New-Package $noWrappers 'Microsoft.UI.Reactor.Advanced.0.1.0-preview.19.nupkg' @{ 'lib/net10.0/A.dll' = $anyCpuDll }
    $noWrappersError = Get-Error { Assert-PackagesAnyCpu $noWrappers }
    Assert-True ($noWrappersError -match 'No packed Reactor\.Wrappers\.Abstractions\.dll') `
        "The AnyCPU check must not pass when the assembly it exists for wasn't packed. Got: [$noWrappersError]"

    $missing = New-PackageSet 'missing' -NoDevtools
    $missingError = Get-Error { Assert-PackageLayout $missing }
    Assert-True ($missingError -match 'Expected one Microsoft\.UI\.Reactor\.Devtools package in .+, found 0\.') `
        "A missing package must fail the layout check. Got: [$missingError]"

    $twoLibs = New-PackageSet 'two-libs' @{ 'lib/net10.0-windows10.0.22621.0/Microsoft.UI.Reactor.pri' = $file }
    $twoLibsError = Get-Error { Assert-PackageLayout $twoLibs }
    Assert-True ($twoLibsError -match 'Microsoft\.UI\.Reactor\.0\.1\.0-preview\.19\.nupkg has 2 lib/ folders') `
        "A second lib/ folder must fail the layout check. Got: [$twoLibsError]"

    $noXbf = Join-Path $tmp 'no-xbf'
    New-PackageSet 'no-xbf' | Out-Null
    $zip = [System.IO.Compression.ZipFile]::Open((Join-Path $noXbf 'Microsoft.UI.Reactor.0.1.0-preview.19.nupkg'), [System.IO.Compression.ZipArchiveMode]::Update)
    try { $zip.GetEntry('lib/net10.0-windows10.0.22621/Microsoft.UI.Reactor/Hosting/ReactorApplication.xbf').Delete() } finally { $zip.Dispose() }
    $noXbfError = Get-Error { Assert-PackageLayout $noXbf }
    Assert-True ($noXbfError -match 'has no lib/net10\.0-windows10\.0\.22621/Microsoft\.UI\.Reactor/Hosting/ReactorApplication\.xbf') `
        "A framework package without ReactorApplication.xbf must fail. Got: [$noXbfError]"
} finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

Write-Host "ReleaseChecks tests: $script:Pass passed, $script:Fail failed."
if ($script:Fail -gt 0) {
    $script:Failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    exit 1
}
exit 0
