<#
.SYNOPSIS
    Headless tests for bootstrap's user-scoped NuGet feed selection.

.DESCRIPTION
    Runs under PowerShell 7 and Windows PowerShell 5.1. No network access,
    package restore, credentials, or developer machine configuration required.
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

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add($Message) }
}

function Assert-Throws {
    param([scriptblock]$Action, [string]$Message)
    try {
        & $Action
        $script:Fail++
        $script:Failures.Add($Message)
    } catch {
        $script:Pass++
    }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
. (Join-Path $repoRoot 'tools\BootstrapFeedResolver.ps1')

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("bootstrap-feeds-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$originalRestoreConfig = $env:RestoreConfigFile
$originalRestoreSources = $env:RestoreSources

try {
    $profile = Join-Path $tmp 'profile'
    New-Item -ItemType Directory -Path $profile | Out-Null

    $appData = Join-Path $tmp 'appdata'
    $nugetDir = Join-Path $appData 'NuGet'
    New-Item -ItemType Directory -Path $nugetDir | Out-Null
    Set-Content (Join-Path $nugetDir 'NuGet.Config') @'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="azure-default" value="https://packagefeedproxy.microsoft.io/nuget/v3/index.json" />
  </packageSources>
</configuration>
'@

    $nuget = Resolve-ReactorNuGetFeed -AppData $appData -UserProfile $profile
    Assert-Equal 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' $nuget.Source `
        'automatic NuGet selection finds the Microsoft proxy in user configuration'
    Assert-Equal 'azure-default' $nuget.SourceKey 'automatic NuGet selection retains the source key'
    Assert-Equal (Join-Path $nugetDir 'NuGet.Config') $nuget.ConfigPath `
        'automatic NuGet selection retains the originating config path'
    Assert-Equal $false $nuget.Explicit 'automatic NuGet selection is marked non-explicit'

    $profileNugetDir = Join-Path $profile '.nuget\NuGet'
    New-Item -ItemType Directory -Path $profileNugetDir -Force | Out-Null
    Set-Content (Join-Path $profileNugetDir 'NuGet.Config') @'
<configuration>
  <packageSources>
    <add key="profile-proxy" value="https://packagefeedproxy.microsoft.io/nuget/profile/v3/index.json" />
  </packageSources>
</configuration>
'@
    Set-Content (Join-Path $nugetDir 'NuGet.Config') @'
<configuration>
  <packageSources>
    <add key="disabled-proxy" value="https://packagefeedproxy.microsoft.io/nuget/disabled/v3/index.json" />
  </packageSources>
  <disabledPackageSources>
    <add key="disabled-proxy" value="true" />
  </disabledPackageSources>
</configuration>
'@
    $nuget = Resolve-ReactorNuGetFeed -AppData $appData -UserProfile $profile
    Assert-Equal 'profile-proxy' $nuget.SourceKey `
        'disabled Microsoft proxy is skipped in favor of an enabled secondary config'

    Set-Content (Join-Path $nugetDir 'NuGet.Config') '<configuration><broken>'
    $nuget = Resolve-ReactorNuGetFeed -AppData $appData -UserProfile $profile
    Assert-Equal 'profile-proxy' $nuget.SourceKey `
        'malformed NuGet config is skipped in favor of a valid secondary config'

    $nugetSearchSuccess = {
        param($Source)
        return [pscustomobject]@{
            ExitCode = 0
            Output = '{"searchResult":[{"packages":[{"id":"GitHub.Copilot.SDK"}]}]}'
        }
    }
    Assert-True (Test-ReactorNuGetSourceAccess `
            -Source 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' `
            -SearchRequest $nugetSearchSuccess) `
        'NuGet proxy probe succeeds only when the required SDK package is present'
    Assert-Equal $false (Test-ReactorNuGetSourceAccess `
            -Source 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' `
            -SearchRequest {
                return [pscustomobject]@{ ExitCode = 0; Output = '{"searchResult":[]}' }
            }) `
        'NuGet proxy probe rejects successful searches that omit the required SDK package'
    Assert-Equal $false (Test-ReactorNuGetSourceAccess `
            -Source 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' `
            -SearchRequest {
                return [pscustomobject]@{ ExitCode = 1; Output = '{"id":"GitHub.Copilot.SDK"}' }
            }) `
        'NuGet proxy probe rejects failed package searches even when output contains the package ID'

    $explicitConfig = Join-Path $tmp 'explicit.config'
    Set-Content $explicitConfig '<configuration />'
    $explicitNuget = Resolve-ReactorNuGetFeed -ExplicitConfig $explicitConfig
    Assert-Equal (Resolve-Path $explicitConfig).Path $explicitNuget.ConfigPath `
        'explicit NuGet config resolves to an absolute path'
    Assert-Equal $true $explicitNuget.Explicit 'explicit NuGet selection is marked explicit'
    Assert-Throws { Resolve-ReactorNuGetFeed -ExplicitConfig (Join-Path $tmp 'missing.config') } `
        'missing explicit NuGet config is rejected'


    $restoreArgs = Get-ReactorRestoreArguments `
        -NuGetSource 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json'
    Assert-Equal '-p:RestoreSources=https://packagefeedproxy.microsoft.io/nuget/v3/index.json' `
        ($restoreArgs -join '|') 'automatic feed arguments propagate the NuGet proxy to MSBuild'

    $restoreArgs = Get-ReactorRestoreArguments `
        -NuGetConfig $explicitConfig `
        -NuGetSource 'https://ignored.example.test/nuget'
    Assert-Equal "-p:RestoreConfigFile=$explicitConfig" `
        ($restoreArgs -join '|') 'explicit NuGet config takes precedence in MSBuild arguments'

    $toolArgs = Get-ReactorToolArguments `
        -Feed 'C:\repo\local-nupkgs' `
        -NuGetSource 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json'
    Assert-Equal '-g|--add-source|C:\repo\local-nupkgs|--add-source|https://packagefeedproxy.microsoft.io/nuget/v3/index.json|Microsoft.UI.Reactor.Cli|--no-cache|--ignore-failed-sources' `
        ($toolArgs -join '|') 'tool arguments include both local and automatic proxy sources'

    # Resolve-ReactorNuGetFeedOverride is what scripts a developer runs directly
    # (Build-Vsix.ps1) use: explicit arguments first, then the same user-config
    # discovery, and no network probe. $profile still carries `profile-proxy`
    # from the discovery cases above.
    $override = Resolve-ReactorNuGetFeedOverride -AppData $appData -UserProfile $profile
    Assert-Equal 'https://packagefeedproxy.microsoft.io/nuget/profile/v3/index.json' $override.Source `
        'feed override falls back to the Microsoft proxy in user configuration'
    Assert-Equal $null $override.ConfigPath 'detected override selects a source, not a config file'
    Assert-Equal 'user configuration (profile-proxy)' $override.Origin `
        'detected override reports which configured source it picked'

    $override = Resolve-ReactorNuGetFeedOverride `
        -NuGetConfig $explicitConfig `
        -NuGetSource 'https://ignored.example.test/nuget' `
        -AppData $appData -UserProfile $profile
    Assert-Equal (Resolve-Path $explicitConfig).Path $override.ConfigPath `
        'explicit config wins over both an explicit source and discovery'
    Assert-Equal $null $override.Source 'explicit config suppresses any source override'
    Assert-Equal 'explicit config' $override.Origin 'explicit config reports its origin'

    $override = Resolve-ReactorNuGetFeedOverride `
        -NuGetSource 'https://contoso.example.test/nuget/v3/index.json/' `
        -AppData $appData -UserProfile $profile
    Assert-Equal 'https://contoso.example.test/nuget/v3/index.json' $override.Source `
        'explicit source wins over discovery and is normalized'
    Assert-Equal 'explicit source' $override.Origin 'explicit source reports its origin'

    Assert-Throws { Resolve-ReactorNuGetFeedOverride -NuGetSource 'http://contoso.example.test/nuget' } `
        'explicit source over plain HTTP to a remote host is rejected'
    Assert-Throws { Resolve-ReactorNuGetFeedOverride -NuGetConfig (Join-Path $tmp 'missing.config') } `
        'missing explicit config is rejected by the override resolver too'

    $emptyHome = Join-Path $tmp 'no-user-config'
    New-Item -ItemType Directory -Path $emptyHome | Out-Null
    Assert-Equal $null (Resolve-ReactorNuGetFeedOverride -AppData $emptyHome -UserProfile $emptyHome) `
        'no configured proxy yields no override, preserving the repo public default'

    # An omitted -Version must not emit a --version flag (back-compat with the
    # pre-existing call shape asserted above).
    Assert-True ($toolArgs -notcontains '--version') `
        'tool arguments omit --version when no version is supplied'

    # Regression guard for the stale-global-tool bug: bootstrap packs a per-run
    # version stamp and must pin it explicitly, because `dotnet tool update`
    # silently no-ops (exit 0) when the resolved version equals the installed
    # one. Sample value matches the shipped stamp shape.
    $toolArgs = Get-ReactorToolArguments `
        -Feed 'C:\repo\local-nupkgs' `
        -Version '1.2429.1352.7'
    Assert-Equal '-g|--add-source|C:\repo\local-nupkgs|Microsoft.UI.Reactor.Cli|--version|1.2429.1352.7|--no-cache|--ignore-failed-sources' `
        ($toolArgs -join '|') 'tool arguments pin the explicitly supplied version'

    # ---- Get-ReactorLocalCliVersion -------------------------------------
    # The stamp is what actually broke: a constant 1.0.0 made `dotnet tool
    # update` a silent no-op. These assert the three constraints the encoding
    # has to satisfy at once, each of which a plausible alternative violates.

    $v = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 7, [DateTimeKind]::Utc))
    Assert-Equal '1.2429.913.7000' $v 'stamp encodes days-since-2020, minute-of-day, and second+millisecond'

    # Must outrank the stable 1.0.0 that older bootstraps installed, or
    # `dotnet tool update` refuses to move to it.
    Assert-True ([version]$v -gt [version]'1.0.0') 'stamp sorts above the legacy constant 1.0.0'

    # AssemblyVersion/FileVersion components are UInt16; 1.<yyMMdd>.<HHmm>
    # overflows and fails the build with CS7034. The revision is the tightest
    # component: 59*1000+999 = 59999.
    $maxRevision = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 23, 59, 59, 999, [DateTimeKind]::Utc))
    foreach ($part in $maxRevision.Split('.')) {
        Assert-True ([int]$part -le 65534) "stamp component '$part' fits in UInt16 at the worst-case instant"
    }

    # minute-of-day must stay within 0-1439. A plain [int] cast rounds
    # half-to-even, so the last 30 seconds of every minute would be stamped with
    # the following minute and 23:59:59.999 would emit 1440.
    Assert-Equal '1.2429.1439.59999' $maxRevision 'the last instant of a day floors to minute 1439, not 1440'
    Assert-Equal '1.2429.913.42000' `
        (Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 42, [DateTimeKind]::Utc))) `
        'a second past the half-minute stays in the current minute'

    # Unique per run: two packs within the same *second* must still yield
    # distinct, ordered versions, otherwise the second install is a no-op that
    # silently keeps the older binary.
    $sameSecondA = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 7, 120, [DateTimeKind]::Utc))
    $sameSecondB = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 7, 880, [DateTimeKind]::Utc))
    Assert-True ([version]$sameSecondB -gt [version]$sameSecondA) `
        'two stamps in the same second are distinct and ordered'

    # Ordering must also hold across the coarser boundaries.
    $sameMinuteA = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 7, [DateTimeKind]::Utc))
    $sameMinuteB = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 15, 13, 42, [DateTimeKind]::Utc))
    Assert-True ([version]$sameMinuteB -gt [version]$sameMinuteA) `
        'two stamps in the same minute are distinct and ordered'

    # Ordering must hold across a day boundary, where minute-of-day resets.
    $endOfDay = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 26, 23, 59, 59, [DateTimeKind]::Utc))
    $nextDay  = Get-ReactorLocalCliVersion -Now ([datetime]::new(2026, 8, 27, 0, 0, 0, [DateTimeKind]::Utc))
    Assert-True ([version]$nextDay -gt [version]$endOfDay) 'stamp keeps ordering across a day boundary'

    # A wrong system clock would otherwise emit a negative or absurd minor and
    # produce a confusing NuGet error far from the cause.
    Assert-Throws { Get-ReactorLocalCliVersion -Now ([datetime]::new(2019, 12, 31, 0, 0, 0, [DateTimeKind]::Utc)) } `
        'a pre-epoch clock is rejected rather than emitting a bad version'

    $env:RestoreConfigFile = 'before.config'
    $env:RestoreSources = 'before-source'
    $script:ObservedRestoreConfig = 'not-run'
    $script:ObservedRestoreSources = 'not-run'
    $nativeExit = 0
    Invoke-ReactorWithRestoreEnvironment `
        -NuGetSource 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' `
        -ExitCode ([ref]$nativeExit) `
        -Action {
            $script:ObservedRestoreConfig = $env:RestoreConfigFile
            $script:ObservedRestoreSources = $env:RestoreSources
            & $env:ComSpec /d /c 'exit 7'
        }
    Assert-True ([string]::IsNullOrEmpty($script:ObservedRestoreConfig)) `
        'automatic source clears an ambient explicit restore config during the command'
    Assert-Equal 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json' $script:ObservedRestoreSources `
        'automatic source is visible to nested restore commands'
    Assert-Equal 7 $nativeExit 'native command exit code is captured through the restore environment wrapper'
    Assert-Equal 'before.config' $env:RestoreConfigFile 'restore config environment is restored after the command'
    Assert-Equal 'before-source' $env:RestoreSources 'restore sources environment is restored after the command'

    # Template install folder (issue #1508). With no selected feed there is no
    # folder, so a machine without a mirror keeps installing from the repo root.
    $templateRoot = Join-Path $tmp 'template-roots'
    New-Item -ItemType Directory -Path $templateRoot | Out-Null
    Assert-True ($null -eq (New-ReactorTemplateInstallDirectory -Root $templateRoot)) `
        'no selected feed creates no template install folder'
    Assert-Equal 0 @(Get-ChildItem $templateRoot).Count 'no selected feed leaves nothing behind'

    # NuGet merges every config from the working directory up. This parent
    # config stands in for the user's: it adds nuget.org, disables the mirror's
    # key and maps every package to a source the template folder lacks. Each of
    # those reaches the folder unless its section is cleared there.
    $mirror = 'https://packagefeedproxy.microsoft.io/nuget/v3/index.json'
    $mirrorKey = 'azure & default'
    Set-Content (Join-Path $templateRoot 'nuget.config') @'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <add key="inherited-nuget-org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <disabledPackageSources>
    <add key="azure &amp; default" value="true" />
  </disabledPackageSources>
  <packageSourceMapping>
    <packageSource key="inherited-nuget-org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
'@

    $hasDotnet = [bool](Get-Command dotnet -ErrorAction SilentlyContinue)
    if (-not $hasDotnet) {
        if ($env:CI) { Assert-True $false 'dotnet is required in CI for the NuGet source checks' }
        else { Write-Host '  [skip] dotnet not found: NuGet source checks did not run' -ForegroundColor Yellow }
    }
    function Get-NuGetSourceListing {
        param([string]$Directory)
        Push-Location -LiteralPath $Directory
        try { return (& dotnet nuget list source --format short 2>&1 | Out-String) }
        finally { Pop-Location }
    }

    $fakeGlobalJson = Join-Path $tmp 'global.json'
    Set-Content $fakeGlobalJson '{ "sdk": { "rollForward": "latestMajor" } }'
    if ($hasDotnet) {
        # Positive control: the inherited config is visible where nothing clears it.
        $inherited = Get-NuGetSourceListing $templateRoot
        Assert-True ($inherited -match 'api\.nuget\.org') "parent config is visible to NuGet: $inherited"
    }

    $mirrorDir = New-ReactorTemplateInstallDirectory `
        -NuGetSource $mirror -SourceKey $mirrorKey -GlobalJson $fakeGlobalJson -Root $templateRoot
    try {
        Assert-True ($mirrorDir.StartsWith($templateRoot)) 'template install folder is created under the requested root'
        Assert-Equal (Get-Content $fakeGlobalJson -Raw) (Get-Content (Join-Path $mirrorDir 'global.json') -Raw) `
            'template install folder pins the repo SDK through a global.json copy'
        [xml]$mirrorXml = Get-Content (Join-Path $mirrorDir 'nuget.config') -Raw
        foreach ($section in 'packageSources', 'disabledPackageSources', 'packageSourceMapping') {
            $first = $mirrorXml.SelectSingleNode("/configuration/$section/*[1]")
            Assert-Equal 'clear' $(if ($first) { $first.Name }) `
                "generated config clears inherited $section first"
        }
        $mirrorAdds = @($mirrorXml.SelectNodes('/configuration/packageSources/add'))
        Assert-Equal 1 $mirrorAdds.Count 'generated config names exactly one source'
        Assert-Equal $mirrorKey $mirrorAdds[0].GetAttribute('key') 'generated config keeps the user source key, escaped'
        Assert-Equal $mirror $mirrorAdds[0].GetAttribute('value') 'generated config names the selected mirror'

        if ($hasDotnet) {
            $listed = Get-NuGetSourceListing $mirrorDir
            Assert-True ($listed -match ('(?m)^\s*E\s+' + [regex]::Escape($mirror))) `
                "NuGet sees the mirror enabled in the template folder: $listed"
            Assert-True ($listed -notmatch 'api\.nuget\.org') "NuGet sees no inherited source in the template folder: $listed"
        }
    } finally {
        if ($mirrorDir) { Remove-Item -LiteralPath $mirrorDir -Recurse -Force -ErrorAction SilentlyContinue }
    }

    # An explicit config without <clear/> must still mean "only this file", as
    # -p:RestoreConfigFile and --configfile do in the other steps.
    $explicitDir = Join-Path $tmp 'explicit-config'
    New-Item -ItemType Directory -Path $explicitDir | Out-Null
    $explicitConfig = Join-Path $explicitDir 'custom.config'
    Set-Content $explicitConfig @'
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <config>
    <add key="globalPackagesFolder" value="pkgs" />
  </config>
  <packageSources>
    <add key="local" value="feed\sub" />
    <add key="mirror" value="https://mirror.example.test/v3/index.json" />
    <add key="file-uri" value="file:///C:/feeds/uri" />
    <add key="drive" value="C:\feeds\abs" />
    <add key="unc" value="\\server\share\feed" />
    <add key="env" value="%USERPROFILE%\feed" />
    <add key="env-url" value="%REACTOR_TEST_FEED_URL%" />
    <add key="env-relative" value="%REACTOR_TEST_RELATIVE_FEED%\..\packages" />
  </packageSources>
  <fallbackPackageFolders>
    <add key="fallback" value="fallback" />
  </fallbackPackageFolders>
  <packageSourceMapping>
    <packageSource key="mirror">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
'@
    $env:REACTOR_TEST_FEED_URL = 'https://env.example.test/v3/index.json'
    $env:REACTOR_TEST_RELATIVE_FEED = 'cache\mirror'
    try {
        $copiedDir = New-ReactorTemplateInstallDirectory -NuGetConfig $explicitConfig -NuGetSource $mirror -Root $templateRoot
    } finally {
        Remove-Item Env:\REACTOR_TEST_FEED_URL -ErrorAction SilentlyContinue
        Remove-Item Env:\REACTOR_TEST_RELATIVE_FEED -ErrorAction SilentlyContinue
    }
    try {
        [xml]$copiedXml = Get-Content (Join-Path $copiedDir 'nuget.config') -Raw
        function Get-CopiedSource([string]$Key) {
            return $copiedXml.SelectSingleNode("/configuration/packageSources/add[@key='$Key']").GetAttribute('value')
        }
        Assert-Equal (Join-Path $explicitDir 'feed\sub') (Get-CopiedSource 'local') `
            'explicit config: a relative local source resolves against the original config folder'
        Assert-Equal 'https://mirror.example.test/v3/index.json' (Get-CopiedSource 'mirror') `
            'explicit config: URL sources are copied unchanged'
        Assert-Equal 'file:///C:/feeds/uri' (Get-CopiedSource 'file-uri') 'explicit config: file URIs are copied unchanged'
        Assert-Equal 'C:\feeds\abs' (Get-CopiedSource 'drive') 'explicit config: drive paths are copied unchanged'
        Assert-Equal '\\server\share\feed' (Get-CopiedSource 'unc') 'explicit config: UNC paths are copied unchanged'
        Assert-Equal '%USERPROFILE%\feed' (Get-CopiedSource 'env') `
            'explicit config: paths NuGet expands from environment variables are copied unchanged'
        Assert-Equal '%REACTOR_TEST_FEED_URL%' (Get-CopiedSource 'env-url') `
            'explicit config: a variable that expands to a URL is copied unchanged'
        Assert-Equal (Join-Path $explicitDir 'cache\packages') (Get-CopiedSource 'env-relative') `
            'explicit config: a relative variable path is resolved after expansion, so ..\ keeps its meaning'
        Assert-Equal (Join-Path $explicitDir 'pkgs') `
            $copiedXml.SelectSingleNode("/configuration/config/add[@key='globalPackagesFolder']").GetAttribute('value') `
            'explicit config: a relative globalPackagesFolder resolves against the original config folder'
        Assert-Equal (Join-Path $explicitDir 'fallback') `
            $copiedXml.SelectSingleNode('/configuration/fallbackPackageFolders/add').GetAttribute('value') `
            'explicit config: a relative fallback package folder resolves against the original config folder'
        foreach ($section in 'packageSources', 'disabledPackageSources', 'packageSourceMapping') {
            $first = $copiedXml.SelectSingleNode("/configuration/$section/*[1]")
            Assert-Equal 'clear' $(if ($first) { $first.Name }) `
                "explicit config: inherited $section are cleared first"
        }
        Assert-Equal 'mirror' `
            $copiedXml.SelectSingleNode('/configuration/packageSourceMapping/packageSource').GetAttribute('key') `
            "explicit config: the file's own package source mapping is kept after the clear"
        Assert-True ($null -eq $copiedXml.SelectSingleNode("//add[@value='$mirror']")) `
            'explicit config wins over a selected source'
        Assert-True (-not (Test-Path (Join-Path $copiedDir 'global.json'))) 'no global.json is written when none is given'

        if ($hasDotnet) {
            $copiedListing = Get-NuGetSourceListing $copiedDir
            Assert-True ($copiedListing -match 'mirror\.example\.test') "NuGet sees the explicit config's sources: $copiedListing"
            Assert-True ($copiedListing -notmatch 'api\.nuget\.org') `
                "NuGet sees no inherited source next to an explicit config without <clear/>: $copiedListing"
        }
    } finally {
        if ($copiedDir) { Remove-Item -LiteralPath $copiedDir -Recurse -Force -ErrorAction SilentlyContinue }
    }

    # The wrapper bootstrap's template step calls.
    $here = (Get-Location).Path
    $script:RanIn = $null
    $wrapperExit = 0
    Invoke-ReactorInTemplateInstallDirectory -NuGetSource $mirror -SourceKey $mirrorKey -Root $templateRoot `
        -ExitCode ([ref]$wrapperExit) -Action {
            $script:RanIn = (Get-Location).Path
            & $env:ComSpec /d /c 'exit 7'
        }
    Assert-True ($script:RanIn.StartsWith((Join-Path $templateRoot 'reactor-templates-'))) `
        "with a selected feed the action runs in the template folder: $script:RanIn"
    Assert-Equal 7 $wrapperExit 'the action exit code is captured'
    Assert-Equal $here (Get-Location).Path 'the previous location is restored'
    Assert-True (-not (Test-Path -LiteralPath $script:RanIn)) 'the template folder is deleted afterwards'

    $script:RanIn = $null
    Invoke-ReactorInTemplateInstallDirectory -Root $templateRoot -ExitCode ([ref]$wrapperExit) `
        -Action { $script:RanIn = (Get-Location).Path; & $env:ComSpec /d /c 'exit 0' }
    Assert-Equal $here $script:RanIn 'with no selected feed the action runs where it did before'
    Assert-Equal 0 $wrapperExit 'a zero exit code is captured too'

    # A folder that can't be prepared must not end bootstrap: warn, run as before.
    $script:RanIn = $null
    $missing = Join-Path $tmp 'missing\nuget.config'
    $fallbackOutput = ''
    try {
        $fallbackOutput = Invoke-ReactorInTemplateInstallDirectory -NuGetConfig $missing -Root $templateRoot `
            -ExitCode ([ref]$wrapperExit) -Action { $script:RanIn = (Get-Location).Path; & $env:ComSpec /d /c 'exit 0' } 6>&1 |
            Out-String
    } catch {
        Assert-True $false "a folder that cannot be prepared must not throw: $($_.Exception.Message)"
    }
    Assert-Equal $here $script:RanIn 'a folder that cannot be prepared falls back to the current location'
    Assert-True ($fallbackOutput -match 'Could not prepare a folder') "the fallback is reported: $fallbackOutput"

    # A delete that fails is reported: the folder may hold a copy of credentials.
    $script:Held = $null
    try {
        $cleanupOutput = Invoke-ReactorInTemplateInstallDirectory -NuGetSource $mirror -Root $templateRoot `
            -ExitCode ([ref]$wrapperExit) -Action {
                $script:RanIn = (Get-Location).Path
                $script:Held = [IO.File]::Open((Join-Path $script:RanIn 'nuget.config'), 'Open', 'Read', 'None')
                & $env:ComSpec /d /c 'exit 0'
            } 6>&1 | Out-String
        Assert-True ($cleanupOutput -match 'Could not delete') "a failed delete is reported: $cleanupOutput"
    } finally {
        if ($script:Held) { $script:Held.Dispose() }
        if ($script:RanIn) { Remove-Item -LiteralPath $script:RanIn -Recurse -Force -ErrorAction SilentlyContinue }
    }
    Assert-True ($null -ne $script:Held) 'the delete-failure case held the file open (positive control)'

    # bootstrap.ps1 must hand the wrapper the selected feed, not the raw parameters.
    $bootstrapAst = [System.Management.Automation.Language.Parser]::ParseInput(
        [IO.File]::ReadAllText((Join-Path $repoRoot 'bootstrap.ps1'), [Text.Encoding]::UTF8), [ref]$null, [ref]$null)
    $calls = @($bootstrapAst.FindAll({
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                $n.GetCommandName() -eq 'Invoke-ReactorInTemplateInstallDirectory'
            }, $true))
    Assert-Equal 1 $calls.Count 'bootstrap.ps1 calls Invoke-ReactorInTemplateInstallDirectory once'
    $callArgs = @{}
    if ($calls.Count -eq 1) {
        $elements = $calls[0].CommandElements
        for ($i = 1; $i -lt $elements.Count - 1; $i++) {
            if ($elements[$i] -is [System.Management.Automation.Language.CommandParameterAst]) {
                $callArgs[$elements[$i].ParameterName] = $elements[$i + 1].Extent.Text
            }
        }
    }
    Assert-Equal '$effectiveNuGetConfig' $callArgs['NuGetConfig'] 'bootstrap passes the selected explicit config'
    Assert-Equal '$effectiveNuGetSource' $callArgs['NuGetSource'] 'bootstrap passes the selected source'
    Assert-True ([string]$callArgs['SourceKey'] -match '\$nugetSelection\.SourceKey') 'bootstrap passes the user source key'
    Assert-Equal '([ref]$templatesExit)' $callArgs['ExitCode'] 'bootstrap reads the template exit code from the wrapper'
    Assert-True ([string]$callArgs['Action'] -match '&\s*\$winAppExe\s+@winAppNewArgs') 'the wrapped action runs winapp'
}
finally {
    $env:RestoreConfigFile = $originalRestoreConfig
    $env:RestoreSources = $originalRestoreSources
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Bootstrap feed resolver tests: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    Write-Host ""
    $script:Failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    exit 1
}
exit 0
