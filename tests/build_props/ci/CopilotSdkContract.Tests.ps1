<#
.SYNOPSIS
    Headless tests for the repo's dependency on GitHub.Copilot.SDK's MSBuild
    contract: the reviewed SDK version, the CI-only CopilotSkipCliDownload
    default that Directory.Build.props derives from $(CI), and the offline
    fallback in src/Reactor.Cli/CopilotRuntime.targets (issue #1133).

.DESCRIPTION
    Evaluates Directory.Build.props from a bare non-SDK project in a temp directory
    outside the repo and asserts the resolved $(CopilotSkipCliDownload). No network
    access, package restore, or credentials required.

    This suite is the only coverage the contract gets. The ordinary CI matrix runs
    with the download already skipped, so it would stay green if a future SDK
    renamed or dropped CopilotSkipCliDownload (and started downloading the native
    CLI in every CI build), or if the $(CI) block in Directory.Build.props were
    deleted. GitHub.Copilot.SDK 1.0.14 dropping CopilotNpmRegistryUrl is the
    precedent: the version pin below is what caught it.
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Fail = 0
$script:Failures = New-Object System.Collections.Generic.List[string]

function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -eq $Actual) { $script:Pass++ }
    else {
        $script:Fail++
        $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]")
    }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$buildProps = Join-Path $repoRoot 'Directory.Build.props'
$packagesProps = Join-Path $repoRoot 'Directory.Packages.props'

# Re-reviewing on every SDK bump is the point: reading the SDK's own targets here
# would need a package restore and a reachable feed. On failure, diff
# build/GitHub.Copilot.SDK.targets between the old and new SDK tags
# (gh api repos/github/copilot-sdk/compare/v<old>...v<new>) and confirm that
# CopilotSkipCliDownload still gates the native CLI download, and that
# CopilotCliReleaseBaseUrl / COPILOT_CLI_DOWNLOAD_BASE_URL / CopilotCliBinaryPath
# still behave as Directory.Build.props and CONTRIBUTING.md describe. Also confirm what
# src/Reactor.Cli/CopilotRuntime.targets mirrors: the release URL and tag shape, the
# $(_CopilotPlatform) / $(CopilotCliVersion) properties, the
# copilot-cli\<version>\<platform>\.copilot-runtime-complete cache marker, and that
# _DownloadCopilotCli, _CopyCopilotCliToOutput and _RegisterCopilotCliForCopy still run on
# BeforeBuild / Build / GetCopyTo*DirectoryItems. Then bump this.
$reviewedSdkVersion = '1.0.34'
$sdkPinned = [regex]::Match(
    [IO.File]::ReadAllText($packagesProps),
    '<PackageVersion\s+Include="GitHub\.Copilot\.SDK"\s+Version="(?<v>[^"]+)"').Groups['v'].Value
Assert-Equal $reviewedSdkVersion $sdkPinned `
    'the GitHub.Copilot.SDK version whose MSBuild contract was reviewed is still the pinned one'

# Deliberately outside the repo, so the probe imports Directory.Build.props exactly
# once rather than also inheriting it implicitly.
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("copilot-sdk-contract-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$probe = Join-Path $tmp 'probe.proj'
Set-Content -LiteralPath $probe -Encoding UTF8 -Value @"
<Project DefaultTargets="Echo">
  <Import Project="$buildProps" />
  <Target Name="Echo">
    <Message Importance="high" Text="SKIP=[`$(CopilotSkipCliDownload)]" />
  </Target>
</Project>
"@

# The probe inherits this process's environment and the CI runner exports CI=true,
# so clear the inputs once and let each case opt back in.
$scrubbed = @('CI', 'CopilotSkipCliDownload')
$saved = @{}
foreach ($name in $scrubbed) { $saved[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

function Invoke-Probe {
    param(
        [hashtable]$Environment = @{},
        [string[]]$Properties = @()
    )

    foreach ($name in $scrubbed) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
    foreach ($key in $Environment.Keys) { [Environment]::SetEnvironmentVariable($key, $Environment[$key], 'Process') }

    $output = & dotnet msbuild $probe -nologo -v:m @Properties 2>&1 | Out-String
    $rc = $LASTEXITCODE
    $global:LASTEXITCODE = 0
    if ($rc -ne 0) { throw "dotnet msbuild exited $rc`n$output" }

    $match = [regex]::Match($output, 'SKIP=\[(?<v>[^\]]*)\]')
    if (-not $match.Success) { throw "Probe produced no SKIP marker:`n$output" }
    return $match.Groups['v'].Value
}

# Stand-in for Reactor.Cli: the inputs GitHub.Copilot.SDK's build props and targets provide,
# then CopilotRuntime.targets, then a stand-in for the SDK's _DownloadCopilotCli.
$runtimeTargets = Join-Path $repoRoot 'src\Reactor.Cli\CopilotRuntime.targets'
$runtimeProbe = Join-Path $tmp 'runtime-probe.proj'
Set-Content -LiteralPath $runtimeProbe -Encoding UTF8 -Value @"
<Project DefaultTargets="Build">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <CopilotCliVersion>9.9.9</CopilotCliVersion>
    <_CopilotPlatform>win32-x64</_CopilotPlatform>
    <IntermediateOutputPath>obj\</IntermediateOutputPath>
  </PropertyGroup>
  <Import Project="$runtimeTargets" />
  <Target Name="_DownloadCopilotCli" BeforeTargets="BeforeBuild"
          Condition="'`$(CopilotCliBinaryPath)' == '' And '`$(CopilotSkipCliDownload)' != 'true'">
    <Message Importance="high" Text="SDK_DOWNLOAD_RAN" />
  </Target>
  <Target Name="BeforeBuild" />
  <Target Name="Build" DependsOnTargets="BeforeBuild">
    <Message Importance="high" Text="SKIP=[`$(CopilotSkipCliDownload)]" />
  </Target>
</Project>
"@

function Invoke-RuntimeProbe {
    param([string[]]$Properties = @())

    foreach ($name in $scrubbed) { [Environment]::SetEnvironmentVariable($name, $null, 'Process') }
    $output = & dotnet msbuild $runtimeProbe -nologo -v:m @Properties 2>&1 | Out-String
    $rc = $LASTEXITCODE
    $global:LASTEXITCODE = 0
    if ($rc -ne 0) { throw "dotnet msbuild exited $rc`n$output" }
    return $output
}

function Get-Marker {
    param([string]$Output, [string]$Name)
    $match = [regex]::Match($Output, "$Name=\[(?<v>[^\]]*)\]")
    if (-not $match.Success) { throw "Probe produced no $Name marker:`n$Output" }
    return $match.Groups['v'].Value
}

try {
    Assert-Equal 'true' (Invoke-Probe -Environment @{ CI = 'true' }) `
        'CI=true from the environment (GitHub Actions) skips the native CLI download'
    Assert-Equal 'true' (Invoke-Probe -Properties @('-p:CI=true')) `
        'CI=true as a global property (OneBranch reactor-build-steps.yml) skips the native CLI download'
    Assert-Equal '' (Invoke-Probe) `
        'a local build without CI leaves the SDK download on, so mur loc translate and the samples get their CLI'
    Assert-Equal '' (Invoke-Probe -Environment @{ CI = 'false' }) `
        'CI=false does not skip the native CLI download'
    Assert-Equal 'false' (Invoke-Probe -Environment @{ CI = 'true' } -Properties @('-p:CopilotSkipCliDownload=false')) `
        'an explicit CopilotSkipCliDownload=false opts a CI build back into the download'

    # src/Reactor.Cli/CopilotRuntime.targets (issue #1133): a cold build that cannot reach the
    # release host skips the download with REACTORCLI001 instead of failing on MSB3923. The
    # stand-in SDK target is declared after the import, as nuget.g.targets is, so these cases
    # also pin that the probe's property reaches the SDK's same-hook target in time.
    # 127.0.0.1:1 refuses at once, so no case touches the network.
    $unreachable = '-p:CopilotCliReleaseBaseUrl=https://127.0.0.1:1/releases'

    $out = Invoke-RuntimeProbe -Properties @($unreachable)
    Assert-Equal 'true' (Get-Marker $out 'SKIP') 'an unreachable release host skips the download for this build'
    Assert-Equal $true ($out -match 'warning REACTORCLI001') 'the skipped download is reported as REACTORCLI001'
    Assert-Equal $true ($out -match '127\.0\.0\.1:1/releases/v9\.9\.9/SHA256SUMS\.txt') 'the probe checks the release the SDK would download'
    Assert-Equal $false ($out -match 'SDK_DOWNLOAD_RAN') "the SDK's download target sees the skip"

    $out = Invoke-RuntimeProbe -Properties @($unreachable, '-p:CopilotSkipCliDownload=false')
    Assert-Equal $false ($out -match 'REACTORCLI001') 'an explicit CopilotSkipCliDownload=false is not probed'
    Assert-Equal $true ($out -match 'SDK_DOWNLOAD_RAN') 'an explicit CopilotSkipCliDownload=false keeps the strict SDK download'

    $out = Invoke-RuntimeProbe -Properties @($unreachable, '-p:CopilotSkipCliDownload=true')
    Assert-Equal $false ($out -match 'REACTORCLI001') 'CopilotSkipCliDownload=true (CI) is not probed'

    $out = Invoke-RuntimeProbe -Properties @($unreachable, '-p:CopilotCliBinaryPath=C:\copilot\copilot.exe')
    Assert-Equal $false ($out -match 'REACTORCLI001') 'a supplied CopilotCliBinaryPath is not probed'

    $marker = Join-Path $tmp 'obj\copilot-cli\9.9.9\win32-x64\.copilot-runtime-complete'
    New-Item -ItemType File -Force -Path $marker | Out-Null
    $out = Invoke-RuntimeProbe -Properties @($unreachable)
    Remove-Item -LiteralPath $marker
    Assert-Equal $false ($out -match 'REACTORCLI001') 'a warm runtime cache is not probed, so offline rebuilds stay quiet'
    Assert-Equal $true ($out -match 'SDK_DOWNLOAD_RAN') 'a warm runtime cache leaves the SDK target to reuse it'
}
finally {
    foreach ($name in $scrubbed) { [Environment]::SetEnvironmentVariable($name, $saved[$name], 'Process') }
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "Copilot SDK contract: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    foreach ($failure in $script:Failures) { Write-Host "  [FAIL] $failure" -ForegroundColor Red }
    exit 1
}
