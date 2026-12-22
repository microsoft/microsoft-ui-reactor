<#
.SYNOPSIS
    Dependency-free unit tests for the testable functions in Run-PerfBenchmark.ps1
    (the /perf benchmark orchestrator): the compare-mode .csproj overlay in
    Build-Harness and the required-set idempotency gate in Stage-RustRuntime.

.DESCRIPTION
    Run-PerfBenchmark.ps1 isn't dot-sourceable (it has a param block + a main run
    flow), so each function under test is extracted via the PowerShell AST and
    defined in isolation with `dotnet` / the runtime download stubbed out. Runs
    headless and cross-platform with no WinUI harness and no network, so it is safe
    on the cheap Linux runner in .github/workflows/perf-lib-tests.yml. Exits
    non-zero if any assertion fails.

    The full Stage-RustRuntime download/extract/copy path is Windows + network +
    MSIX-extraction bound; it is validated by the live `/perf` run (the stated
    final acceptance for #674), not here. This file covers the pure branching that
    does NOT need a runner: the overlay/restore guarantees and the staging
    idempotency gate.

    Run locally:  pwsh tests/stress_perf/ci/RunPerfBenchmark.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Fail = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ } else { $script:Fail++; $script:Failures.Add($Message) }
}

# --- Extract the functions under test from the orchestrator script. ---
$scriptPath = Join-Path $PSScriptRoot 'Run-PerfBenchmark.ps1'
$src = Get-Content $scriptPath -Raw
# Capture parse errors instead of discarding them: a syntax error in the orchestrator
# script makes every extracted function extent unreliable, so fail fast and let CI flag
# the broken script rather than silently testing garbage.
$parseTokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseInput($src, [ref]$parseTokens, [ref]$parseErrors)
if ($parseErrors -and $parseErrors.Count -gt 0) {
    Write-Host "Run-PerfBenchmark.ps1 has $($parseErrors.Count) parse error(s):" -ForegroundColor Red
    $parseErrors | ForEach-Object { Write-Host "  line $($_.Extent.StartLineNumber): $($_.Message)" -ForegroundColor Red }
    exit 1
}
function Get-Func([string]$name) {
    $f = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $name }, $true) |
        Select-Object -First 1
    if (-not $f) { throw "$name not found in Run-PerfBenchmark.ps1" }
    $f.Extent.Text
}

$global:LogLines = [System.Collections.Generic.List[string]]::new()
function Write-Log { param($Message, $Color) $global:LogLines.Add([string]$Message) }
# Stub `dotnet`: record the .csproj content the build actually saw + the full argv, honor a forced exit code.
function dotnet { $global:SAW = Get-Content $args[1] -Raw; $global:SAWDOTNET = @($args); $global:LASTEXITCODE = $global:ForceExit }

. (Join-Path $PSScriptRoot 'RustHarness.ps1')
Invoke-Expression (Get-Func 'Test-AotHarness')
Invoke-Expression (Get-Func 'Get-HarnessRid')
Invoke-Expression (Get-Func 'Get-HarnessPublishDir')
Invoke-Expression (Get-Func 'Get-HarnessMissingHint')
Invoke-Expression (Get-Func 'Get-HarnessLabel')
Invoke-Expression (Get-Func 'Resolve-HarnessExe')
Invoke-Expression (Get-Func 'Get-HarnessWinAppSdkArgs')
Invoke-Expression (Get-Func 'Build-Harness')
Invoke-Expression (Get-Func 'Get-StagedFileMismatch')
Invoke-Expression (Get-Func 'Get-StagedRustRuntimeVersion')
Invoke-Expression (Get-Func 'Stage-RustRuntime')
Invoke-Expression (Get-Func 'Get-RustSetupVersions')
Invoke-Expression (Get-Func 'Get-CentralWinAppSdkVersions')

# ===========================================================================
#  Build-Harness — compare-mode .csproj overlay / restore
# ===========================================================================
# Script-scope inputs Build-Harness reads.
$Platform = 'x64'; $SelfContained = $true; $Aot = $false
$WindowsAppSDKVersion = ''; $WinUIVersion = ''
$OutDir = Join-Path ([IO.Path]::GetTempPath()) 'perfci-bh-out'
$null = New-Item -ItemType Directory -Force $OutDir | Out-Null

$meta = @{ AppName = 'RO'; ProjectRel = [IO.Path]::Combine('h', 'app.csproj') }
$baseTree = Join-Path ([IO.Path]::GetTempPath()) 'perfci-bh-base'
$prTree   = Join-Path ([IO.Path]::GetTempPath()) 'perfci-bh-pr'
$prCsproj = Join-Path $prTree $meta.ProjectRel

function New-Tree([string]$root, [string]$content) {
    if (Test-Path $root) { Remove-Item $root -Recurse -Force }
    $proj = Join-Path $root $meta.ProjectRel
    $null = New-Item -ItemType Directory -Force (Split-Path $proj) | Out-Null
    Set-Content -LiteralPath $proj -Value $content -NoNewline
}

# 1. compare mode, PR tree, trusted present -> build sees TRUSTED; PR tree restored; no leftover.
$global:ForceExit = 0
New-Tree $baseTree 'TRUSTED'; New-Tree $prTree 'PRORIG'
$BaselineRoot = $baseTree
Build-Harness -TreeRoot $prTree -AppMeta $meta
Assert-True ($global:SAW -eq 'TRUSTED')                  '[1] compare/PR: build saw trusted csproj'
Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')  '[1] compare/PR: PR csproj restored'
Assert-True (-not (Test-Path "$prCsproj.perfci-orig"))   '[1] compare/PR: no backup leftover'

# 2. compare mode, building the BASELINE itself -> no overlay, no backup.
New-Tree $baseTree 'TRUSTED'
$BaselineRoot = $baseTree
Build-Harness -TreeRoot $baseTree -AppMeta $meta
$baseCsproj = Join-Path $baseTree $meta.ProjectRel
Assert-True ($global:SAW -eq 'TRUSTED')                  '[2] baseline-self: build saw own csproj'
Assert-True (-not (Test-Path "$baseCsproj.perfci-orig")) '[2] baseline-self: no backup created'

# 3. local single-tree mode ($BaselineRoot empty) -> no overlay.
New-Tree $prTree 'PRORIG'
$BaselineRoot = ''
Build-Harness -TreeRoot $prTree -AppMeta $meta
Assert-True ($global:SAW -eq 'PRORIG')                   '[3] local: build saw PR csproj (no overlay)'
Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')  '[3] local: PR csproj unchanged'

# 4. compare mode, PR tree, trusted MISSING -> graceful fallback, PR untouched.
New-Tree $prTree 'PRORIG'
if (Test-Path $baseTree) { Remove-Item $baseTree -Recurse -Force }
$null = New-Item -ItemType Directory -Force $baseTree | Out-Null
$BaselineRoot = $baseTree
Build-Harness -TreeRoot $prTree -AppMeta $meta
Assert-True ($global:SAW -eq 'PRORIG')                   '[4] trusted-missing: fallback to PR csproj'
Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')  '[4] trusted-missing: PR csproj untouched'

# 5. compare mode, build FAILS -> throws, but finally restores + removes backup.
$global:ForceExit = 1
New-Tree $baseTree 'TRUSTED'; New-Tree $prTree 'PRORIG'
$BaselineRoot = $baseTree
$threw = $false
try { Build-Harness -TreeRoot $prTree -AppMeta $meta } catch { $threw = $true }
Assert-True $threw                                       '[5] build-fails: Build-Harness threw'
Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')  '[5] build-fails: PR csproj restored'
Assert-True (-not (Test-Path "$prCsproj.perfci-orig"))   '[5] build-fails: no backup leftover'

# 6. compare mode, the trusted overlay Copy-Item THROWS after the backup is created ->
#    finally must still restore from backup and remove it (the new cleanup guarantee).
$global:ForceExit = 0
New-Tree $baseTree 'TRUSTED'; New-Tree $prTree 'PRORIG'
$BaselineRoot = $baseTree
# Shadow Copy-Item so ONLY the overlay copy (source in the baseline tree) fails; the
# backup-create copy and the finally restore copy (source = *.perfci-orig) still work.
function Copy-Item {
    param([string]$LiteralPath, [string]$Destination, [switch]$Force)
    if ($LiteralPath -like '*perfci-bh-base*') { throw 'simulated overlay copy failure' }
    Microsoft.PowerShell.Management\Copy-Item -LiteralPath $LiteralPath -Destination $Destination -Force:$Force
}
$threw6 = $false
try { Build-Harness -TreeRoot $prTree -AppMeta $meta } catch { $threw6 = $true }
Remove-Item function:Copy-Item
Assert-True $threw6                                      '[6] overlay-throws: Build-Harness rethrew'
Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')  '[6] overlay-throws: PR csproj restored'
Assert-True (-not (Test-Path "$prCsproj.perfci-orig"))   '[6] overlay-throws: no backup leftover'

# ===========================================================================
#  -Aot — NativeAOT publish instead of build (opt-in; default path unchanged)
# ===========================================================================
function Get-ArgAfter([string]$flag) {
    $i = [Array]::IndexOf($global:SAWDOTNET, $flag)
    if ($i -ge 0 -and $i + 1 -lt $global:SAWDOTNET.Count) { return $global:SAWDOTNET[$i + 1] }
    return $null
}
$global:ForceExit = 0
$aotMeta = @{ AppName = 'RO'; ProjectRel = $meta.ProjectRel; AotDir = 'ro' }
$markerAssign = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
    $n.Left.Extent.Text -eq '$script:AotSourceMarker' }, $true) | Select-Object -First 1
Assert-True ($null -ne $markerAssign) '[aot] script defines $script:AotSourceMarker'
Invoke-Expression $markerAssign.Extent.Text

# $BuildMode derivation: evaluate the script's own assignment for both -Aot values.
$bmAssign = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
    $n.Left.Extent.Text -eq '$BuildMode' }, $true) | Select-Object -First 1
$Aot = $false; Invoke-Expression $bmAssign.Extent.Text
Assert-True ($BuildMode -eq 'JIT')                                         '[aot] BuildMode is JIT without -Aot'
$Aot = $true; Invoke-Expression $bmAssign.Extent.Text
Assert-True ($BuildMode -eq 'NativeAOT')                                   '[aot] BuildMode is NativeAOT with -Aot'
$Aot = $false
$BaselineRoot = ''

# default (-Aot off): the existing `dotnet build` command, even for an AOT-capable harness.
New-Tree $prTree 'PRORIG'
Build-Harness -TreeRoot $prTree -AppMeta $aotMeta
Assert-True ($global:SAWDOTNET[0] -eq 'build')                             '[aot] off: dotnet build (JIT path unchanged)'
Assert-True ($global:SAWDOTNET -contains '-p:PerfCiSelfContained=true')     '[aot] off: still self-contained by default'
Assert-True (-not ($global:SAWDOTNET -contains '-o'))                       '[aot] off: no publish output dir'
Assert-True ((Get-HarnessLabel -Key 'ReactorOptimized' -AppMeta $aotMeta) -eq 'ReactorOptimized') '[aot] off: label unchanged'

$Aot = $true
try {
    # -Aot, local mode: publish with -r <rid> self-contained into the short head dir.
    Build-Harness -TreeRoot $prTree -AppMeta $aotMeta
    $headDir = [IO.Path]::Combine($OutDir, 'aot', 'x64', 'head', 'ro')
    Assert-True ($global:SAWDOTNET[0] -eq 'publish')                         '[aot] on: dotnet publish'
    Assert-True ($global:SAWDOTNET[1] -eq $prCsproj)                         '[aot] on: publishes the harness csproj'
    Assert-True ((Get-ArgAfter '-c') -eq 'Release')                          '[aot] on: Release'
    Assert-True ((Get-ArgAfter '-r') -eq 'win-x64')                          '[aot] on: -r win-x64 for x64'
    Assert-True ($global:SAWDOTNET -contains '-p:Platform=x64')              '[aot] on: -p:Platform passed'
    Assert-True ($global:SAWDOTNET -contains '-p:PerfCiSelfContained=true')  '[aot] on: self-contained WinAppSDK'
    Assert-True ((Get-ArgAfter '-o') -eq $headDir)                           '[aot] on: -o <OutDir>/aot/<plat>/head/<AotDir>'
    $markerFile = Join-Path $headDir $script:AotSourceMarker
    Assert-True ((Test-Path $markerFile) -and ((Get-Content $markerFile -Raw) -eq $prTree)) '[aot] on: successful publish records its source tree'
    Assert-True (@($global:SAWDOTNET | Where-Object { $_ -match 'PublishAot' }).Count -eq 0) '[aot] on: never passes PublishAot globally (NETSDK1207)'
    Assert-True ((Get-HarnessLabel -Key 'ReactorOptimized' -AppMeta $aotMeta) -eq 'ReactorOptimized (NativeAOT)') '[aot] on: label says NativeAOT'

    # ARM64 -> win-arm64 RID.
    $Platform = 'ARM64'
    Build-Harness -TreeRoot $prTree -AppMeta $aotMeta
    Assert-True ((Get-ArgAfter '-r') -eq 'win-arm64')                        '[aot] on: -r win-arm64 for ARM64'
    Assert-True ((Get-ArgAfter '-o') -eq [IO.Path]::Combine($OutDir, 'aot', 'ARM64', 'head', 'ro')) '[aot] on: ARM64 publishes to its own platform dir'

    # A failed publish must not leave a marker that makes a stale exe look current.
    $global:ForceExit = 1
    try { Build-Harness -TreeRoot $prTree -AppMeta $aotMeta } catch { }
    $global:ForceExit = 0
    Assert-True (-not (Test-Path ([IO.Path]::Combine($OutDir, 'aot', 'ARM64', 'head', 'ro', $script:AotSourceMarker)))) '[aot] on: failed publish leaves no source marker'
    $Platform = 'x64'

    # A harness without AotDir (micro / row-memo) keeps `dotnet build` under -Aot.
    Build-Harness -TreeRoot $prTree -AppMeta $meta
    Assert-True ($global:SAWDOTNET[0] -eq 'build')                           '[aot] on: non-AOT harness still dotnet build'
    Assert-True ((Get-HarnessLabel -Key 'RowMemo' -AppMeta $meta) -eq 'RowMemo') '[aot] on: non-AOT harness label unchanged'

    # Compare mode: both sides publish, into distinct main/head dirs, and the trusted
    # csproj overlay still wraps the PR-side publish.
    New-Tree $baseTree 'TRUSTED'; New-Tree $prTree 'PRORIG'
    $BaselineRoot = $baseTree
    Build-Harness -TreeRoot $baseTree -AppMeta $aotMeta
    $mainOut = Get-ArgAfter '-o'
    Assert-True ($global:SAWDOTNET[0] -eq 'publish')                         '[aot] compare: baseline side published'
    Assert-True ($mainOut -eq [IO.Path]::Combine($OutDir, 'aot', 'x64', 'main', 'ro')) '[aot] compare: baseline -> aot/<plat>/main/<AotDir>'
    Build-Harness -TreeRoot $prTree -AppMeta $aotMeta
    Assert-True ($global:SAWDOTNET[0] -eq 'publish')                         '[aot] compare: PR side published'
    Assert-True ((Get-ArgAfter '-o') -eq $headDir)                           '[aot] compare: PR -> aot/head/<AotDir> (no collision with main)'
    Assert-True ($global:SAW -eq 'TRUSTED')                                  '[aot] compare: PR publish saw the trusted csproj overlay'
    Assert-True ((Get-Content $prCsproj -Raw) -eq 'PRORIG')                  '[aot] compare: PR csproj restored after publish'

    # Resolve-HarnessExe: only the published exe counts — a JIT bin\ build must never be
    # picked up under the NativeAOT label.
    $BaselineRoot = ''
    if (Test-Path $headDir) { Remove-Item $headDir -Recurse -Force }
    $jitBin = Join-Path (Split-Path $prCsproj) ([IO.Path]::Combine('bin', 'x64', 'Release', 'net', 'win-x64'))
    $null = New-Item -ItemType Directory -Force $jitBin | Out-Null
    Set-Content -LiteralPath (Join-Path $jitBin 'RO.exe') -Value 'x' -NoNewline
    Assert-True ($null -eq (Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta)) '[aot] resolve: JIT bin exe ignored when not published'
    $null = New-Item -ItemType Directory -Force $headDir | Out-Null
    Set-Content -LiteralPath (Join-Path $headDir 'RO.exe') -Value 'x' -NoNewline
    Assert-True ($null -eq (Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta)) '[aot] resolve: exe without a source marker ignored'
    Set-Content -LiteralPath (Join-Path $headDir $script:AotSourceMarker) -Value $baseTree -NoNewline
    Assert-True ($null -eq (Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta)) '[aot] resolve: exe published from another tree ignored'
    Set-Content -LiteralPath (Join-Path $headDir $script:AotSourceMarker) -Value $prTree -NoNewline
    Assert-True ((Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta) -eq (Join-Path $headDir 'RO.exe')) '[aot] resolve: published exe returned'
    $Platform = 'ARM64'
    Assert-True ($null -eq (Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta)) '[aot] resolve: x64 publish not reused for ARM64'
    Assert-True ((Get-HarnessMissingHint -TreeRoot $prTree -AppMeta $aotMeta) -match [regex]::Escape([IO.Path]::Combine($OutDir, 'aot', 'ARM64', 'head', 'ro', 'RO.exe'))) '[aot] missing hint names the publish path'
    $Platform = 'x64'

    # JIT resolve after an -Aot publish: the NativeAOT intermediate (bin\...\native\) and
    # the publish\ copy are never JIT outputs, even when newer than the JIT apphost.
    $Aot = $false
    $nativeDir = Join-Path $jitBin 'native'; $publishDir = Join-Path $jitBin 'publish'
    $null = New-Item -ItemType Directory -Force $nativeDir, $publishDir | Out-Null
    (Get-Item (Join-Path $jitBin 'RO.exe')).LastWriteTime = (Get-Date).AddHours(-1)
    Set-Content -LiteralPath (Join-Path $nativeDir 'RO.exe') -Value 'x' -NoNewline
    Set-Content -LiteralPath (Join-Path $publishDir 'RO.exe') -Value 'x' -NoNewline
    Assert-True ((Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta) -eq (Join-Path $jitBin 'RO.exe')) '[jit] resolve: JIT apphost preferred over newer native/publish exes'
    Assert-True ((Get-HarnessMissingHint -TreeRoot $prTree -AppMeta $aotMeta) -eq "under $prTree") '[jit] missing hint names the tree'
    Remove-Item (Join-Path $jitBin 'RO.exe') -Force
    Assert-True ($null -eq (Resolve-HarnessExe -TreeRoot $prTree -AppMeta $aotMeta)) '[jit] resolve: native-only bin yields no JIT exe'

    # The exclusion only applies below bin\: a checkout under a folder named native/publish
    # must still resolve its JIT apphost.
    $nativeTree = [IO.Path]::Combine([IO.Path]::GetTempPath(), 'perfci-native', 'native', 'publish', 'tree')
    $nativeBin = Join-Path (Split-Path (Join-Path $nativeTree $meta.ProjectRel)) ([IO.Path]::Combine('bin', 'x64', 'Release', 'net', 'win-x64'))
    $null = New-Item -ItemType Directory -Force $nativeBin | Out-Null
    Set-Content -LiteralPath (Join-Path $nativeBin 'RO.exe') -Value 'x' -NoNewline
    Assert-True ((Resolve-HarnessExe -TreeRoot $nativeTree -AppMeta $aotMeta) -eq (Join-Path $nativeBin 'RO.exe')) '[jit] resolve: checkout under a native/publish folder still resolves'
    Remove-Item ([IO.Path]::Combine([IO.Path]::GetTempPath(), 'perfci-native')) -Recurse -Force
}
finally {
    $Aot = $false; $Platform = 'x64'; $BaselineRoot = ''
    Remove-Item function:Get-ArgAfter -ErrorAction SilentlyContinue
}

# Static contract: -Aot is an opt-in switch, every StressPerf macro harness is marked
# AOT-publishable, their csprojs carry PublishAot themselves (the -Aot path relies on it),
# and the label + buildMode reach result.json / comment.md.
$ap = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'Aot' } | Select-Object -First 1
Assert-True ($null -ne $ap -and $ap.StaticType -eq [System.Management.Automation.SwitchParameter] -and -not $ap.DefaultValue) '[aot] -Aot is a switch, off by default'
foreach ($k in 'ReactorOptimized', 'Direct', 'KeyedList', 'Flex', 'DataGrid') {
    Assert-True ($src -match "(?m)^\s*$k\s*=\s*@\{[^\r\n]*AotDir\s*=\s*'\w+'") "[aot] registry marks $k AOT-publishable"
    $csproj = [IO.Path]::Combine($PSScriptRoot, '..', "StressPerf.$k", "StressPerf.$k.csproj")
    Assert-True ((Test-Path $csproj) -and ((Get-Content $csproj -Raw) -match '<PublishAot>true</PublishAot>')) "[aot] StressPerf.$k.csproj sets <PublishAot>true</PublishAot>"
}
Assert-True ($src -notmatch "(?m)^\s*MicroControlModel\s*=\s*@\{[^\r\n]*AotDir") '[aot] micro-suite stays a JIT build'
Assert-True ($src -match '\$aggs\[\$key\] = Measure-PerfRuns')                 '[aot] local result.json keeps stable app keys'
Assert-True ($src -match '\$row\[\$labels\[\$key\]\]')                        '[aot] local console columns use the NativeAOT label'
Assert-True ($src -cmatch 'BuildMode = \$BuildMode')                       '[aot] compare context carries BuildMode to comment.md'
Assert-True (([regex]::Matches($src, 'buildMode = \$BuildMode')).Count -ge 2) '[aot] result.json records buildMode in both modes'

# ===========================================================================
#  Windows App SDK override (-WindowsAppSDKVersion / -WinUIVersion)
# ===========================================================================
# Both set -> both -p overrides on every build and publish, both sides; empty -> none, so
# the tree's Directory.Build.props default applies.
$global:ForceExit = 0
New-Tree $prTree 'PRORIG'; New-Tree $baseTree 'TRUSTED'
$wasdkArgs = { @($global:SAWDOTNET | Where-Object { $_ -match '^-p:WindowsAppSDK(WinUI)?Version=' }) }
$BaselineRoot = ''
Build-Harness -TreeRoot $prTree -AppMeta $meta
Assert-True (@(& $wasdkArgs).Count -eq 0) '[wasdk] no override -> no -p:WindowsAppSDK* (repo default)'
$WindowsAppSDKVersion = '2.6.4'; $WinUIVersion = '2.6.5'
try {
    $BaselineRoot = $baseTree
    foreach ($side in $baseTree, $prTree) {
        foreach ($aotOn in $false, $true) {
            $Aot = $aotOn
            Build-Harness -TreeRoot $side -AppMeta $aotMeta
            $tag = "$(if ($side -eq $baseTree) { 'main' } else { 'PR' }) $(if ($aotOn) { 'publish' } else { 'build' })"
            Assert-True ($global:SAWDOTNET[0] -eq $(if ($aotOn) { 'publish' } else { 'build' })) "[wasdk] $tag ran"
            Assert-True ($global:SAWDOTNET -contains '-p:WindowsAppSDKVersion=2.6.4') "[wasdk] $tag passes -p:WindowsAppSDKVersion"
            Assert-True ($global:SAWDOTNET -contains '-p:WindowsAppSDKWinUIVersion=2.6.5') "[wasdk] $tag passes -p:WindowsAppSDKWinUIVersion"
            Assert-True (@(& $wasdkArgs).Count -eq 2) "[wasdk] $tag passes each override once"
        }
    }
    $Aot = $false
    Build-Harness -TreeRoot $prTree -AppMeta $meta
    Assert-True (@(& $wasdkArgs).Count -eq 2) '[wasdk] a non-AOT bench (micro / row-memo) gets the overrides too'
    $buildLog = Join-Path $OutDir ("build-RO-{0}.log" -f [IO.Path]::GetFileName($prTree))
    Assert-True ((Get-Content -LiteralPath $buildLog -Raw) -match '-p:WindowsAppSDKVersion=2\.6\.4') '[wasdk] the build log records the command line with the override'
    $WinUIVersion = ''
    Build-Harness -TreeRoot $prTree -AppMeta $meta
    Assert-True ((@(& $wasdkArgs) -join ' ') -eq '-p:WindowsAppSDKVersion=2.6.4') '[wasdk] only the set version is overridden'
} finally {
    $WindowsAppSDKVersion = ''; $WinUIVersion = ''; $Aot = $false; $BaselineRoot = ''
}
foreach ($pn in 'WindowsAppSDKVersion', 'WinUIVersion') {
    $pp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $pn } | Select-Object -First 1
    Assert-True ($null -ne $pp -and $pp.DefaultValue.Extent.Text -eq "''") "[wasdk] -$pn is declared, empty by default"
}
# Never write the product floor: the override is a build property only.
Assert-True ($src -notmatch 'Set-Content[^\r\n]*Directory\.Build\.props') '[wasdk] Directory.Build.props is never edited'
Assert-True ($src -match '\(\$RustRepo, ''crates'', ''libs'', ''reactor-setup'', ''src'', ''lib\.rs''\)[\s\S]{0,300}Resolve-RustWindowsAppSdkVersions -LibText') '[wasdk] a -RustRepo checkout supplies the version locally'

# The /perf shards pass the plan job's resolved versions to every Run-PerfBenchmark.ps1 call.
$wfText = Get-Content -LiteralPath ([IO.Path]::Combine($PSScriptRoot, '..', '..', '..', '.github', 'workflows', 'perf-compare.yml')) -Raw
Assert-True ($wfText -match 'Resolve-RustWindowsAppSdkVersions -Ref') '[wasdk] plan job resolves the versions from the Rust pin'
Assert-True ($wfText -match '(?s)Resolve-RustWindowsAppSdkVersions -Ref.*?finally \{[^}]*\$global:LASTEXITCODE = 0') '[wasdk] plan step resets LASTEXITCODE so a handled gh failure stays best-effort'
# The footer's Rust runtime is the staged one from the completion marker, never the declared one.
$mdir = Join-Path ([IO.Path]::GetTempPath()) 'perfci-staged-ver'
$null = New-Item -ItemType Directory -Force $mdir | Out-Null
Assert-True ($null -eq (Get-StagedRustRuntimeVersion -ExeDir $mdir)) '[toolchain] no marker -> Rust runtime unknown'
Set-Content -LiteralPath (Join-Path $mdir '.perfci-runtime-staged') -Value 'runtime=2.7.1;webview2=1.0.4078.44' -NoNewline
Assert-True ((Get-StagedRustRuntimeVersion -ExeDir $mdir) -eq '2.7.1') '[toolchain] marker -> staged Rust runtime version'
Remove-Item $mdir -Recurse -Force
Assert-True ($src -match '\$staged = Get-StagedRustRuntimeVersion -ExeDir') '[toolchain] RustWindowsAppSDK comes from the staged marker'
$tcFn = Get-Func 'Get-PerfToolchainContext'
Assert-True (($tcFn -match 'dotnet --version') -and ($tcFn -notmatch 'Push-Location -LiteralPath \$TreeRoot')) '[toolchain] .NET SDK queried from Build-Harness''s working directory'
Assert-True ($wfText -match 'windows_app_sdk: \$\{\{ steps\.wasdk\.outputs\.windows_app_sdk \}\}' -and $wfText -match 'winui: \$\{\{ steps\.wasdk\.outputs\.winui \}\}') '[wasdk] plan job exposes both as job outputs'
$benchCalls = [regex]::Matches($wfText, '\./tests/stress_perf/ci/Run-PerfBenchmark\.ps1(?<args>(?:[^\r\n]*`\r?\n)*[^\r\n]*)')
Assert-True ($benchCalls.Count -ge 1) '[wasdk] found the shard Run-PerfBenchmark.ps1 call'
foreach ($c in $benchCalls) {
    Assert-True ($c.Groups['args'].Value -match '-WindowsAppSDKVersion "\$env:WINDOWS_APP_SDK"' -and $c.Groups['args'].Value -match '-WinUIVersion "\$env:WINUI_VERSION"') '[wasdk] every shard call passes -WindowsAppSDKVersion and -WinUIVersion'
}
Assert-True ($wfText -match 'WINDOWS_APP_SDK: \$\{\{ needs\.plan\.outputs\.windows_app_sdk \}\}' -and $wfText -match 'WINUI_VERSION: \$\{\{ needs\.plan\.outputs\.winui \}\}') '[wasdk] the shard env reads the plan job outputs'

# Get-CentralWinAppSdkVersions: the unconditional central values, never a conditional override.
$propsTree = Join-Path ([IO.Path]::GetTempPath()) 'perfci-central-props'
$null = New-Item -ItemType Directory -Force $propsTree | Out-Null
Set-Content -LiteralPath (Join-Path $propsTree 'Directory.Build.props') -Value @'
<Project>
  <PropertyGroup Condition="'$(X)' == 'y'"><WindowsAppSDKVersion>9.9.9</WindowsAppSDKVersion></PropertyGroup>
  <PropertyGroup>
    <WindowsAppSDKVersion>2.2.0</WindowsAppSDKVersion>
    <WindowsAppSDKWinUIVersion Condition="'$(Y)' == 'z'">8.8.8</WindowsAppSDKWinUIVersion>
    <WindowsAppSDKWinUIVersion>2.2.1</WindowsAppSDKWinUIVersion>
  </PropertyGroup>
</Project>
'@
$central = Get-CentralWinAppSdkVersions -TreeRoot $propsTree
Assert-True ($central.WindowsAppSDK -eq '2.2.0' -and $central.WinUI -eq '2.2.1') '[wasdk] central versions skip conditional definitions'
Remove-Item $propsTree -Recurse -Force
$central = Get-CentralWinAppSdkVersions -TreeRoot ([IO.Path]::Combine($PSScriptRoot, '..', '..', '..'))
Assert-True ($central.WindowsAppSDK -match '^\d+\.\d+' -and $central.WinUI -match '^\d+\.\d+') '[wasdk] the repo''s own Directory.Build.props yields both central versions'

# ===========================================================================
#  Stage-RustRuntime — completion-marker idempotency gate (network-free)
# ===========================================================================
# Early-return requires BOTH the completion marker AND the core DLLs present next to the
# exe. The marker is written only after a fully verified stage (so a partial stage can't
# set it); the core-DLL re-check guards against the marker surviving an external wipe.

# (1) marker + core DLLs present -> early-return before any download/extract/tar.
$exeDir = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-exedir'
if (Test-Path $exeDir) { Remove-Item $exeDir -Recurse -Force }
$null = New-Item -ItemType Directory -Force $exeDir | Out-Null
Set-Content -LiteralPath (Join-Path $exeDir '.perfci-runtime-staged') -Value 'runtime=2.6.4;webview2=1.0.4078.44' -NoNewline
foreach ($f in 'microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll', 'Microsoft.Web.WebView2.Core.dll') {
    Set-Content -LiteralPath (Join-Path $exeDir $f) -Value 'x' -NoNewline
}
$global:LogLines.Clear()
Stage-RustRuntime -ExeDir $exeDir -Platform 'x64' -RuntimeVersion '2.6.4' -WebView2Version '1.0.4078.44'
Assert-True (@($global:LogLines | Where-Object { $_ -match 'already staged' }).Count -ge 1) `
    '[stage] marker + core DLLs present -> idempotent early-return (no download)'

# (1b) the same complete stage, but recorded for other versions (an earlier pin), must be
# restaged at the requested versions, never trusted. Force the tar probe to miss so it bails
# network-free right after the gate.
$savedSysRoot = $env:SystemRoot
$env:SystemRoot = [IO.Path]::GetTempPath()
$global:LogLines.Clear()
try { Stage-RustRuntime -ExeDir $exeDir -Platform 'x64' -RuntimeVersion '2.7.0' -WebView2Version '1.0.4078.44' } finally { $env:SystemRoot = $savedSysRoot }
Assert-True (@($global:LogLines | Where-Object { $_ -match 'already staged' }).Count -eq 0) `
    '[stage] marker for other versions -> does NOT early-return (no runtime downgrade/upgrade mix)'
Assert-True (-not (Test-Path (Join-Path $exeDir '.perfci-runtime-staged'))) `
    '[stage] marker for other versions -> dropped before restage'

# Get-RustSetupVersions: the versions come from the pinned checkout's reactor-setup source.
$setupRepo = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-setup'
$setupSrc = [IO.Path]::Combine($setupRepo, 'crates', 'libs', 'reactor-setup', 'src')
$null = New-Item -ItemType Directory -Force $setupSrc | Out-Null
Set-Content -LiteralPath (Join-Path $setupSrc 'lib.rs') -Value "const RUNTIME_PKG: &str = `"Microsoft.WindowsAppSDK.Runtime`";`nconst RUNTIME_VER: &str = `"2.6.4`";`nconst WEBVIEW2_VER: &str = `"1.0.4078.44`";"
$sv = Get-RustSetupVersions -RepoRoot $setupRepo
Assert-True ($sv.Runtime -eq '2.6.4' -and $sv.WebView2 -eq '1.0.4078.44') '[setup] versions read from reactor-setup lib.rs'
Remove-Item $setupRepo -Recurse -Force
$sv = Get-RustSetupVersions -RepoRoot $setupRepo
# The fallback runtime is the script's literal pin, which tracks the central WindowsAppSDK floor.
$fallbackRuntime = [regex]::Match($src, "function Get-RustSetupVersions[\s\S]*?\`$ver = '([^']+)'").Groups[1].Value
Assert-True ($fallbackRuntime -and $sv.Runtime -eq $fallbackRuntime -and $sv.WebView2 -eq '1.0.4022.49') '[setup] missing lib.rs -> older-pin fallback versions'
Assert-True ($src -match 'Install-RustHarnessRuntime -RepoRoot \$RustRepo -Exe \$rustExe') `
    '[setup] Invoke-RustLeg stages the pinned checkout''s versions (via Install-RustHarnessRuntime)'

# (2) a DLL subset present but NO marker must NOT early-return — a partial prior stage has
# to be allowed to finish. Point SystemRoot at a dir with no System32\tar.exe so the
# function bails network-free right after the gate on any OS, and assert it never logged
# 'already staged' (i.e. the DLL subset did not satisfy the gate).
$exeDir2 = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-exedir2'
if (Test-Path $exeDir2) { Remove-Item $exeDir2 -Recurse -Force }
$null = New-Item -ItemType Directory -Force $exeDir2 | Out-Null
foreach ($f in 'microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll') {
    Set-Content -LiteralPath (Join-Path $exeDir2 $f) -Value 'x' -NoNewline
}
$savedSysRoot = $env:SystemRoot
$env:SystemRoot = [IO.Path]::GetTempPath()
$global:LogLines.Clear()
try { Stage-RustRuntime -ExeDir $exeDir2 -Platform 'x64' } finally { $env:SystemRoot = $savedSysRoot }
Assert-True (@($global:LogLines | Where-Object { $_ -match 'already staged' }).Count -eq 0) `
    '[stage] DLL subset without marker -> does NOT early-return (no false idempotency)'
Remove-Item $exeDir2 -Recurse -Force -ErrorAction SilentlyContinue

# (3) marker present but the core DLLs were externally removed -> the marker is stale: the
# function must delete it and NOT early-return (it falls through to restage). Force the tar
# probe to miss so it bails network-free after dropping the marker.
$exeDir3 = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-exedir3'
if (Test-Path $exeDir3) { Remove-Item $exeDir3 -Recurse -Force }
$null = New-Item -ItemType Directory -Force $exeDir3 | Out-Null
$marker3 = Join-Path $exeDir3 '.perfci-runtime-staged'
Set-Content -LiteralPath $marker3 -Value 'runtime=2.2.0;webview2=1.0.4022.49' -NoNewline
$savedSysRoot = $env:SystemRoot
$env:SystemRoot = [IO.Path]::GetTempPath()
$global:LogLines.Clear()
try { Stage-RustRuntime -ExeDir $exeDir3 -Platform 'x64' } finally { $env:SystemRoot = $savedSysRoot }
Assert-True (@($global:LogLines | Where-Object { $_ -match 'already staged' }).Count -eq 0) `
    '[stage] stale marker (core DLLs missing) -> does NOT early-return'
Assert-True (-not (Test-Path $marker3)) `
    '[stage] stale marker (core DLLs missing) -> marker deleted before restage'
Remove-Item $exeDir3 -Recurse -Force -ErrorAction SilentlyContinue

# (4) marker + the WinAppSDK core DLLs present but the WebView2 Core DLL MISSING -> the stage
# is incomplete (WebView2 is a manifest-required SxS file that ships in a SEPARATE package), so
# the gate must treat the marker as stale, drop it, and NOT early-return. Force the tar probe to
# miss so it bails network-free right after the gate.
$exeDir4 = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-exedir4'
if (Test-Path $exeDir4) { Remove-Item $exeDir4 -Recurse -Force }
$null = New-Item -ItemType Directory -Force $exeDir4 | Out-Null
$marker4 = Join-Path $exeDir4 '.perfci-runtime-staged'
Set-Content -LiteralPath $marker4 -Value 'runtime=2.2.0;webview2=1.0.4022.49' -NoNewline
foreach ($f in 'microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll') {
    Set-Content -LiteralPath (Join-Path $exeDir4 $f) -Value 'x' -NoNewline
}
$savedSysRoot = $env:SystemRoot
$env:SystemRoot = [IO.Path]::GetTempPath()
$global:LogLines.Clear()
try { Stage-RustRuntime -ExeDir $exeDir4 -Platform 'x64' } finally { $env:SystemRoot = $savedSysRoot }
Assert-True (@($global:LogLines | Where-Object { $_ -match 'already staged' }).Count -eq 0) `
    '[stage] WebView2 Core DLL missing -> does NOT early-return (WebView2 is required)'
Assert-True (-not (Test-Path $marker4)) `
    '[stage] WebView2 Core DLL missing -> stale marker dropped before restage'
Remove-Item $exeDir4 -Recurse -Force -ErrorAction SilentlyContinue

# (5) Get-StagedFileMismatch gates the completion marker on the payload actually landing:
# every source file must sit next to the exe with the same bytes. A stale same-name DLL from
# another version (same or different length) left behind by a failed copy must not pass.
$payload = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-payload'
$exeDir5 = Join-Path ([IO.Path]::GetTempPath()) 'perfci-rust-exedir5'
foreach ($d in $payload, $exeDir5) { if (Test-Path $d) { Remove-Item $d -Recurse -Force }; $null = New-Item -ItemType Directory -Force $d | Out-Null }
Set-Content -LiteralPath (Join-Path $payload 'a.dll') -Value 'NEW-A' -NoNewline
Set-Content -LiteralPath (Join-Path $payload 'b.dll') -Value 'NEW-B' -NoNewline
Set-Content -LiteralPath (Join-Path $payload 'c.pri') -Value 'NEW-C' -NoNewline
Set-Content -LiteralPath (Join-Path $payload 'd.dll') -Value 'NEW-D' -NoNewline
Set-Content -LiteralPath (Join-Path $exeDir5 'a.dll') -Value 'NEW-A' -NoNewline   # copied this run
Set-Content -LiteralPath (Join-Path $exeDir5 'b.dll') -Value 'OLD-B' -NoNewline   # stale, same length
Set-Content -LiteralPath (Join-Path $exeDir5 'c.pri') -Value 'OLD-C-LONGER' -NoNewline   # stale, other length
$srcSet = @(Get-ChildItem -LiteralPath $payload -File)
$mismatch = @(Get-StagedFileMismatch -SourceFiles $srcSet -DestDir $exeDir5)
Assert-True ($mismatch -contains 'b.dll') '[stage] stale same-name file with the same length -> mismatch (hash)'
Assert-True ($mismatch -contains 'c.pri') '[stage] stale same-name file with another length -> mismatch'
Assert-True ($mismatch -contains 'd.dll') '[stage] payload file absent next to the exe -> mismatch'
Assert-True (-not ($mismatch -contains 'a.dll')) '[stage] identical copy -> no mismatch'
foreach ($f in $srcSet) { Copy-Item -LiteralPath $f.FullName -Destination $exeDir5 -Force }
Assert-True (@(Get-StagedFileMismatch -SourceFiles $srcSet -DestDir $exeDir5).Count -eq 0) '[stage] full fresh copy -> no mismatch'
Assert-True (@(Get-StagedFileMismatch -SourceFiles @() -DestDir $exeDir5).Count -eq 0) '[stage] empty payload -> nothing to report'
Remove-Item $payload, $exeDir5 -Recurse -Force -ErrorAction SilentlyContinue

# The marker gate uses it, a failed copy is recorded (never swallowed), and the incomplete
# log names the files.
$stageSrc = Get-Func 'Stage-RustRuntime'
Assert-True ($stageSrc -match 'catch \{ \$copyFailed \+= \$f\.Name \}') '[stage] a failed runtime copy is recorded'
Assert-True ($stageSrc -notmatch 'Copy-Item[^\r\n]*\$staged\+\+ \} catch \{\}') '[stage] no runtime copy failure is swallowed'
Assert-True ($stageSrc -match '\$notCopied = @\(@\(\$copyFailed\) \+ @\(Get-StagedFileMismatch -SourceFiles \$srcFiles -DestDir \$ExeDir\)') '[stage] the marker gate requires this run''s copies to match the payload'
Assert-True ($stageSrc -match 'copy failed: \$\(\$copyFailed -join') '[stage] the incomplete log lists the failed copies'

# ===========================================================================
#  Invoke-MicroRun — output-integrity discard paths (timeout / non-zero exit)
# ===========================================================================
# PerfBench.ControlModel writes results.jsonl incrementally (one line per rep), so a
# killed or crashed run leaves a TRUNCATED prefix. Invoke-MicroRun must return $null
# (omit the micro section) rather than hand back a silent subset. Stub Start-Process so
# each scenario drives WaitForExit / ExitCode without launching a real child; the stub
# simulates the child writing output by honoring an --out path it finds in ArgumentList.
Invoke-Expression (Get-Func 'Invoke-MicroRun')

$global:MicroWaitResult = $true     # $false => WaitForExit timed out
$global:MicroExit = 0               # process exit code
$global:MicroWriteContent = $null   # non-null => stub writes it to the --out file
function Start-Process {
    param(
        [string]$FilePath, [string[]]$ArgumentList, [switch]$PassThru,
        [string]$RedirectStandardOutput, [string]$RedirectStandardError, $WindowStyle
    )
    $outIdx = [Array]::IndexOf($ArgumentList, '--out')
    if ($outIdx -ge 0 -and $global:MicroWriteContent) {
        Set-Content -LiteralPath $ArgumentList[$outIdx + 1] -Value $global:MicroWriteContent -NoNewline
    }
    $exit = $global:MicroExit; $wait = $global:MicroWaitResult
    [pscustomobject]@{ PriorityClass = $null } |
        Add-Member -MemberType NoteProperty -Name ExitCode -Value $exit -PassThru |
        Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($ms) $wait }.GetNewClosure() -PassThru |
        Add-Member -MemberType ScriptMethod -Name Kill -Value { param($entireTree) } -PassThru
}
function Start-Sleep { param([int]$Seconds, [int]$Milliseconds) }   # no-op: skip the post-kill settle wait

# Wrap the scenarios in try/finally so the stub functions are removed deterministically:
# if any assertion throws, an un-finally'd Remove-Item would be skipped and the
# Start-Process / Start-Sleep stubs would leak into the rest of the script.
try {
    # A. clean exit 0 + non-empty output -> returns the jsonl path.
    $global:MicroWaitResult = $true; $global:MicroExit = 0; $global:MicroWriteContent = '{"benchId":"M1"}'
    $resA = Invoke-MicroRun -Exe 'x.exe' -Tag 'okrun' -RepCount 2 -IterCount 10
    Assert-True ($resA -eq (Join-Path $OutDir 'micro-okrun.jsonl')) '[micro] clean exit 0 + output -> returns jsonl path'

    # B. timeout (WaitForExit=$false) + partial output present -> $null (truncated prefix discarded).
    $global:MicroWaitResult = $false; $global:MicroExit = 0; $global:MicroWriteContent = '{"benchId":"M1"}'
    $resB = Invoke-MicroRun -Exe 'x.exe' -Tag 'timeoutrun' -RepCount 2 -IterCount 10
    Assert-True ($null -eq $resB) '[micro] timeout + partial output -> $null (truncated prefix discarded)'

    # C. non-zero exit + non-empty output -> $null (a crash leaves a silent subset).
    $global:MicroWaitResult = $true; $global:MicroExit = 3; $global:MicroWriteContent = '{"benchId":"M1"}'
    $resC = Invoke-MicroRun -Exe 'x.exe' -Tag 'crashrun' -RepCount 2 -IterCount 10
    Assert-True ($null -eq $resC) '[micro] non-zero exit + output -> $null (truncated prefix discarded)'

    # D. clean exit 0 but NO output file written -> $null (nothing produced).
    $global:MicroWaitResult = $true; $global:MicroExit = 0; $global:MicroWriteContent = $null
    $resD = Invoke-MicroRun -Exe 'x.exe' -Tag 'emptyrun' -RepCount 2 -IterCount 10
    Assert-True ($null -eq $resD) '[micro] clean exit but empty/no output -> $null'
}
finally {
    Remove-Item function:Start-Process -ErrorAction SilentlyContinue
    Remove-Item function:Start-Sleep -ErrorAction SilentlyContinue
}

# ===========================================================================
#  Micro-suite budget — iterations + per-side timeout sized to actually finish
# ===========================================================================
# The 16-bench suite was silently dropped from every comment because at
# -MicroIterations 10000 it ran ~3x over the per-side timeout (completed only
# M1-M4, then Invoke-MicroRun discarded the truncated prefix). PR5a cut the inner
# iteration count to fit the per-side budget; PR5c raised it to 2000 (still 5x under
# the 10000 that overran) to steady the per-op alloc variance for the min-effect band.
# It stays a pure capacity knob — each bench remains hundreds of thousands of times the
# timer floor, so the per-op ns/alloc math is unchanged.
$mip = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'MicroIterations' } | Select-Object -First 1
Assert-True ($null -ne $mip) '[micro] -MicroIterations parameter exists'
Assert-True ($mip -and $mip.DefaultValue -and $mip.DefaultValue.Extent.Text -eq '2000') '[micro] -MicroIterations defaults to 2000 (fits the per-side budget; steadies per-op alloc variance for the band)'
$mrp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'MicroReps' } | Select-Object -First 1
Assert-True ($mrp -and $mrp.DefaultValue -and $mrp.DefaultValue.Extent.Text -eq '12') '[micro] -MicroReps defaults to 12 (paired-CI sample count unchanged)'
$mwp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'MicroWarmup' } | Select-Object -First 1
Assert-True ($mwp -and $mwp.DefaultValue -and $mwp.DefaultValue.Extent.Text -eq '1') '[micro] -MicroWarmup defaults to 1 (one interleaved warmup round dropped per side)'
$mtp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'MicroRepTimeoutSec' } | Select-Object -First 1
Assert-True ($mtp -and $mtp.DefaultValue -and $mtp.DefaultValue.Extent.Text -eq '180') '[micro] -MicroRepTimeoutSec defaults to 180 (per-round launch budget, not the whole suite)'
$microFn = Get-Func 'Invoke-MicroRun'
# Invoke-MicroRun is now the single-launch primitive; its timeout is a param (default
# 600) that the interleaver overrides per round via -MicroRepTimeoutSec, rather than a
# hardcoded whole-suite constant.
Assert-True ($microFn -match '\[int\]\$TimeoutSec\s*=\s*600') '[micro] Invoke-MicroRun -TimeoutSec defaults to 600s'
Assert-True ($microFn -match '\$timeoutSec\s*=\s*\$TimeoutSec') '[micro] Invoke-MicroRun honors the -TimeoutSec param (no hardcoded constant)'

# ===========================================================================
#  Compare-mode micro call-site wiring — the glue that feeds the helpers
# ===========================================================================
# ConvertTo-MicroRepLines / Invoke-MicroInterleaved are unit-tested in isolation
# below with a synthetic launch stub, but the MAIN-FLOW wiring that drives them in a
# real /perf compare run is only as good as the call site. Lock it so a refactor
# can't silently break rep interleaving (drop -TimeoutSec, mis-pass the rep/warmup
# counts, pick the wrong side exe, or read the wrong accumulator). The call site
# lives in the script body (after the last function), so assert against the raw
# source scoped to the $IncludeMicro block.
$microWire = [regex]::Match($src, '(?s)if \(\$IncludeMicro\).*?\$main = (if \(\$IncludeHeadline\) \{ )?Measure-PerfRuns').Value
Assert-True ($microWire.Length -gt 0) '[micro-wiring] $IncludeMicro call-site block located in the orchestrator body'
Assert-True ($microWire -match '\$exe\s*=\s*if.*\$microMainExe.*\$microPrExe') '[micro-wiring] launchRep selects the side exe (main vs pr)'
Assert-True ($microWire -match 'Invoke-MicroRun\s+-Exe\s+\$exe\s+-Tag\s+.+-RepCount\s+1\s+-IterCount\s+\$MicroIterations\s+-TimeoutSec\s+\$MicroRepTimeoutSec') '[micro-wiring] launchRep runs ONE rep/round at the micro iter + per-round timeout budget'
Assert-True ($microWire -match 'Invoke-MicroInterleaved\s+-LaunchRep\s+\$launchRep\s+-RepCount\s+\$MicroReps\s+-WarmupCount\s+\$MicroWarmup') '[micro-wiring] interleaver gets MicroReps measured + MicroWarmup warmup rounds'
Assert-True (($microWire -match '\$microInter\.MainJson') -and ($microWire -match '\$microInter\.PrJson')) '[micro-wiring] comparison reads the interleaved accumulators (.MainJson/.PrJson)'
Assert-True ($microWire -match 'Get-PerfMicroComparison') '[micro-wiring] interleaved accumulators feed Get-PerfMicroComparison'
# PR5c: incompleteness must reach the COMMENT, not just the run log. Lock that the omit
# reason is captured when the leg produces no comparison (timeout / missing-exe / thrown) and
# that it threads into Format-PerfComment so the section renders a visible "incomplete" callout
# instead of silently vanishing (the #693 regression).
Assert-True ($microWire -match '\$microOmitReason\s*=\s*"') '[micro-wiring] an omit reason is captured when the micro leg yields no comparison'
Assert-True ($src -match 'Format-PerfComment .*-MicroOmitReason \$microOmitReason') '[micro-wiring] the captured omit reason threads into Format-PerfComment'
# Every silent-omit PATH must capture a reason — one per failure mode — so none of them can
# regress back to a vanished section. Four sites: too-few-rounds, zero comparable rows after a
# successful interleave (the residual path PR5c added), exe-not-built, and the catch-all throw.
Assert-True ($microWire -match 'fewer than 2 paired rounds')        '[micro-wiring] omit reason set on the interleave-null (too-few-rounds) path'
Assert-True ($microWire -match 'no bench produced a comparable ok') '[micro-wiring] omit reason set when the interleave succeeds but yields zero comparable rows'
Assert-True ($microWire -match 'micro exe was not built')           '[micro-wiring] omit reason set on the exe-not-found path'
Assert-True ($microWire -match 'the micro leg threw')               '[micro-wiring] omit reason set on the thrown-leg (catch) path'

# ===========================================================================
#  Invoke-OneRun — --percent threading (-RunPercent defaults to $Percent)
# ===========================================================================
# The low-mutation skip-floor leg drives the SAME exe at a different mutation
# percent via -RunPercent. Lock the contract that the harness CLI actually
# receives that percent (and that omitting -RunPercent falls back to $Percent),
# so a floor run can't silently re-measure the 50% workload. Stub Start-Process
# to capture the ArgumentList, plus the two PerfLib helpers Invoke-OneRun calls
# (Read-HarnessMetrics / Format-PerfNumber) that aren't loaded in this file.
Invoke-Expression (Get-Func 'Get-HarnessRunLog')
Invoke-Expression (Get-Func 'Invoke-OneRun')
$Percent = 50; $Duration = 10; $PinAffinity = $false
$roMeta = @{ AppName = 'RO' }
$oneRunExe = Join-Path ([IO.Path]::GetTempPath()) 'RO.exe'
function Read-HarnessMetrics { param($Directory, $AppName) [pscustomobject]@{ Source = 'json'; RendersPerSec = 1; AvgReconcileMs = 1; AvgDiffMs = 1; AvgMemoryMB = 1 } }
function Format-PerfNumber { param($Value, $Digits) [string]$Value }
$global:SAWARGS = $null
function Start-Process {
    param([string]$FilePath, [string[]]$ArgumentList, [switch]$PassThru,
        [string]$RedirectStandardOutput, [string]$RedirectStandardError, $WindowStyle)
    $global:SAWARGS = $ArgumentList
    [pscustomobject]@{ PriorityClass = $null; ExitCode = 0 } |
        Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($ms) $true } -PassThru |
        Add-Member -MemberType ScriptMethod -Name Kill -Value { param($t) } -PassThru
}
function Start-Sleep { param([int]$Seconds, [int]$Milliseconds) }
try {
    # default: -RunPercent omitted -> harness gets the script-level $Percent (50).
    $null = Invoke-OneRun -Exe $oneRunExe -AppMeta $roMeta -Index 1 -Tag 'main'
    $pIdx = [Array]::IndexOf($global:SAWARGS, '--percent')
    Assert-True (($pIdx -ge 0) -and ($global:SAWARGS[$pIdx + 1] -eq '50')) '[onerun] -RunPercent omitted -> harness gets --percent 50 ($Percent)'

    # explicit -RunPercent 0 -> the skip-floor leg drives the harness at --percent 0.
    $null = Invoke-OneRun -Exe $oneRunExe -AppMeta $roMeta -Index 1 -Tag 'main-floor' -RunPercent 0
    $fIdx = [Array]::IndexOf($global:SAWARGS, '--percent')
    Assert-True (($fIdx -ge 0) -and ($global:SAWARGS[$fIdx + 1] -eq '0')) '[onerun] -RunPercent 0 -> harness gets --percent 0 (skip-floor leg)'
}
finally {
    Remove-Item function:Start-Process -ErrorAction SilentlyContinue
    Remove-Item function:Start-Sleep -ErrorAction SilentlyContinue
    Remove-Item function:Read-HarnessMetrics -ErrorAction SilentlyContinue
    Remove-Item function:Format-PerfNumber -ErrorAction SilentlyContinue
}

# ===========================================================================
#  Keyed-list leg — static wiring contract (param + registry + leg + comment)
# ===========================================================================
# The keyed-list leg lives in the orchestrator's main run flow (not a dot-sourceable
# function), exactly like the headline + skip-floor legs, so — as with those — its
# Invoke-OneRun threading is covered by the -RunPercent test above (the keyed leg omits
# -RunPercent, so it inherits $Percent). What is NEW and worth locking here is the
# static wiring: the opt-out switch defaults on, the registry resolves the right
# exe/csproj, the interleave runs both sides, and the aggregates reach the renderer.
$kp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'IncludeKeyedList' } | Select-Object -First 1
Assert-True ($null -ne $kp) '[keyed] -IncludeKeyedList parameter exists'
Assert-True ($kp -and $kp.DefaultValue -and $kp.DefaultValue.Extent.Text -eq '$true') '[keyed] -IncludeKeyedList defaults to $true (on unless opted out)'
Assert-True ($src -match "KeyedList\s*=\s*@\{\s*AppName\s*=\s*'StressPerf\.KeyedList';\s*ProjectRel\s*=\s*'tests\\stress_perf\\StressPerf\.KeyedList") '[keyed] AppRegistry maps KeyedList -> StressPerf.KeyedList exe + csproj'
Assert-True ($src -match "-Tag 'main-keyed'") '[keyed] leg interleaves the main side (main-keyed)'
Assert-True ($src -match "-Tag 'pr-keyed'")   '[keyed] leg interleaves the PR side (pr-keyed)'
Assert-True ($src -match '-MainKeyed \$mainKeyed') '[keyed] Format-PerfComment receives the main keyed aggregate'
Assert-True ($src -match '-PrKeyed \$prKeyed')     '[keyed] Format-PerfComment receives the PR keyed aggregate'

# Opt-out + best-effort build fallback: the keyed build is guarded by the switch, and a
# build failure flips the switch off (omit the table, never throw) so the leg is skipped.
Assert-True ($src -match 'if \(\$IncludeKeyedList -and -not \$SkipBuild\)') '[keyed] build is guarded by -IncludeKeyedList (and -SkipBuild)'
Assert-True ($src -match '(?s)keyed-list workload build failed.*?\$IncludeKeyedList = \$false') '[keyed] a build failure flips -IncludeKeyedList off (best-effort: omit table, never throw)'
Assert-True ($src -match '\$mainKeyedRuns = @\(\); \$prKeyedRuns = @\(\)\s*\r?\n\s*if \(\$IncludeKeyedList\)') '[keyed] the run leg is skipped unless -IncludeKeyedList is on'

# Paired drop-both alignment: a complete keyed pair appends BOTH sides; a one-sided
# failure drops BOTH halves so the paired CI's main[i]/pr[i] zip stays index-aligned.
Assert-True ($src -match 'if \(\$mm -and \$pm\) \{ \$mainKeyedRuns \+= \$mm; \$prKeyedRuns \+= \$pm \}') '[keyed] a complete pair appends both main + pr samples'
Assert-True ($src -match 'elseif \(\$mm -or \$pm\) \{ Write-Log "  keyed pair #\$i incomplete') '[keyed] a one-sided keyed run drops both halves (paired CI stays aligned)'

# ===========================================================================
#  Flex leg — static wiring contract (param + registry + leg + comment)
# ===========================================================================
# Mirrors the keyed-list leg contract above: a fourth interleaved A/B leg
# (StressPerf.Flex) whose opt-out switch defaults on, registry resolves the right
# exe/csproj, interleave runs both sides with drop-both pairing, and aggregates reach
# the renderer. Its Invoke-OneRun threading inherits $Percent (no -RunPercent), as the
# keyed leg does.
$fp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'IncludeFlex' } | Select-Object -First 1
Assert-True ($null -ne $fp) '[flex] -IncludeFlex parameter exists'
Assert-True ($fp -and $fp.DefaultValue -and $fp.DefaultValue.Extent.Text -eq '$true') '[flex] -IncludeFlex defaults to $true (on unless opted out)'
Assert-True ($src -match "Flex\s*=\s*@\{\s*AppName\s*=\s*'StressPerf\.Flex';\s*ProjectRel\s*=\s*'tests\\stress_perf\\StressPerf\.Flex") '[flex] AppRegistry maps Flex -> StressPerf.Flex exe + csproj'
Assert-True ($src -match "-Tag 'main-flex'") '[flex] leg interleaves the main side (main-flex)'
Assert-True ($src -match "-Tag 'pr-flex'")   '[flex] leg interleaves the PR side (pr-flex)'
Assert-True ($src -match '-MainFlex \$mainFlex') '[flex] Format-PerfComment receives the main flex aggregate'
Assert-True ($src -match '-PrFlex \$prFlex')     '[flex] Format-PerfComment receives the PR flex aggregate'

# Opt-out + best-effort build fallback: the flex build is guarded by the switch, and a
# build failure flips the switch off (omit the table, never throw) so the leg is skipped.
Assert-True ($src -match 'if \(\$IncludeFlex -and -not \$SkipBuild\)') '[flex] build is guarded by -IncludeFlex (and -SkipBuild)'
Assert-True ($src -match '(?s)flex workload build failed.*?\$IncludeFlex = \$false') '[flex] a build failure flips -IncludeFlex off (best-effort: omit table, never throw)'
Assert-True ($src -match '\$mainFlexRuns = @\(\); \$prFlexRuns = @\(\)\s*\r?\n\s*if \(\$IncludeFlex\)') '[flex] the run leg is skipped unless -IncludeFlex is on'

# Paired drop-both alignment: a complete flex pair appends BOTH sides; a one-sided
# failure drops BOTH halves so the paired CI's main[i]/pr[i] zip stays index-aligned.
Assert-True ($src -match 'if \(\$mm -and \$pm\) \{ \$mainFlexRuns \+= \$mm; \$prFlexRuns \+= \$pm \}') '[flex] a complete pair appends both main + pr samples'
Assert-True ($src -match 'elseif \(\$mm -or \$pm\) \{ Write-Log "  flex pair #\$i incomplete') '[flex] a one-sided flex run drops both halves (paired CI stays aligned)'

# result.json carries the flex aggregates so downstream tooling can read the leg.
Assert-True ($src -match 'mainFlex = \$mainFlex')   '[flex] result.json object includes the main flex aggregate'
Assert-True ($src -match 'prFlex = \$prFlex')       '[flex] result.json object includes the PR flex aggregate'

# ===========================================================================
#  DataGrid leg — static wiring contract (param + registry + leg + comment)
# ===========================================================================
# Mirrors the flex leg contract above: a fifth interleaved A/B leg
# (StressPerf.DataGrid) whose opt-out switch defaults on, registry resolves the right
# exe/csproj, interleave runs both sides with drop-both pairing, and aggregates reach
# the renderer. Its Invoke-OneRun threading inherits $Percent (no -RunPercent), as the
# flex leg does.
$dp = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'IncludeDataGrid' } | Select-Object -First 1
Assert-True ($null -ne $dp) '[datagrid] -IncludeDataGrid parameter exists'
Assert-True ($dp -and $dp.DefaultValue -and $dp.DefaultValue.Extent.Text -eq '$true') '[datagrid] -IncludeDataGrid defaults to $true (on unless opted out)'
Assert-True ($src -match "DataGrid\s*=\s*@\{\s*AppName\s*=\s*'StressPerf\.DataGrid';\s*ProjectRel\s*=\s*'tests\\stress_perf\\StressPerf\.DataGrid") '[datagrid] AppRegistry maps DataGrid -> StressPerf.DataGrid exe + csproj'
Assert-True ($src -match "-Tag 'main-datagrid'") '[datagrid] leg interleaves the main side (main-datagrid)'
Assert-True ($src -match "-Tag 'pr-datagrid'")   '[datagrid] leg interleaves the PR side (pr-datagrid)'
Assert-True ($src -match '-MainDataGrid \$mainDataGrid') '[datagrid] Format-PerfComment receives the main datagrid aggregate'
Assert-True ($src -match '-PrDataGrid \$prDataGrid')     '[datagrid] Format-PerfComment receives the PR datagrid aggregate'

# Opt-out + best-effort build fallback: the datagrid build is guarded by the switch, and
# a build failure flips the switch off (omit the table, never throw) so the leg is skipped.
Assert-True ($src -match 'if \(\$IncludeDataGrid -and -not \$SkipBuild\)') '[datagrid] build is guarded by -IncludeDataGrid (and -SkipBuild)'
Assert-True ($src -match '(?s)datagrid workload build failed.*?\$IncludeDataGrid = \$false') '[datagrid] a build failure flips -IncludeDataGrid off (best-effort: omit table, never throw)'
Assert-True ($src -match '\$mainDataGridRuns = @\(\); \$prDataGridRuns = @\(\)\s*\r?\n\s*if \(\$IncludeDataGrid\)') '[datagrid] the run leg is skipped unless -IncludeDataGrid is on'

# Paired drop-both alignment: a complete datagrid pair appends BOTH sides; a one-sided
# failure drops BOTH halves so the paired CI's main[i]/pr[i] zip stays index-aligned.
Assert-True ($src -match 'if \(\$mm -and \$pm\) \{ \$mainDataGridRuns \+= \$mm; \$prDataGridRuns \+= \$pm \}') '[datagrid] a complete pair appends both main + pr samples'
Assert-True ($src -match 'elseif \(\$mm -or \$pm\) \{ Write-Log "  datagrid pair #\$i incomplete') '[datagrid] a one-sided datagrid run drops both halves (paired CI stays aligned)'

# result.json carries the datagrid aggregates so downstream tooling can read the leg.
Assert-True ($src -match 'mainDataGrid = \$mainDataGrid') '[datagrid] result.json object includes the main datagrid aggregate'
Assert-True ($src -match 'prDataGrid = \$prDataGrid')     '[datagrid] result.json object includes the PR datagrid aggregate'

# ===========================================================================
#  Micro rep-interleave — ConvertTo-MicroRepLines + Invoke-MicroInterleaved
# ===========================================================================
# Per-rep interleaving runs a FRESH process per round per side (so the
# process-to-process timing offset is randomized into the paired variance rather
# than biasing every rep one way). Each --reps 1 launch emits "repetition":0 on
# every bench line; the accumulator must look byte-compatible with a single
# multi-rep launch (Get-PerfMicroComparison pairs main<->pr BY repetition value),
# so surviving rounds are renumbered to dense indices 0,1,2,... on BOTH sides, and
# a one-sided failure drops the whole round to keep the indices aligned. Stub the
# launch with a scriptblock so the loop is exercised without the exe.
Invoke-Expression (Get-Func 'ConvertTo-MicroRepLines')
Invoke-Expression (Get-Func 'Invoke-MicroInterleaved')

$microIntTmp = Join-Path ([IO.Path]::GetTempPath()) ("perfci-microint-" + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Force $microIntTmp | Out-Null

# A per-round launch writes one line per bench, every line carrying "repetition":0
# (exactly what a single --reps 1 PerfBench.ControlModel launch produces).
function New-RoundFile([string]$side, [int]$round, [string[]]$benchIds) {
    $p = Join-Path $microIntTmp ("round-{0}-{1}.jsonl" -f $side, $round)
    $lines = $benchIds | ForEach-Object { '{"benchId":"' + $_ + '","variant":"Reactor","repetition":0,"meanNs":100,"allocBytes":200}' }
    Set-Content -LiteralPath $p -Value $lines -Encoding UTF8
    $p
}
function Get-RepSeq([string[]]$lines, [string]$benchId) {
    # The repetition indices (in file order) for one bench across the accumulator.
    ($lines | Where-Object { $_ -match ('"benchId":"' + $benchId + '"') } |
        ForEach-Object { ([regex]'"repetition":(\d+)').Match($_).Groups[1].Value }) -join ','
}

try {
    # --- ConvertTo-MicroRepLines: surgical repetition renumber. ---
    $roundD = New-RoundFile 'main' 9 @('M1', 'M2', 'M3')
    $rw = ConvertTo-MicroRepLines -RoundFile $roundD -RepIndex 7
    Assert-True (@($rw).Count -eq 3) '[rewrite] returns one line per bench'
    Assert-True (@($rw | Where-Object { $_ -match '"repetition":7' }).Count -eq 3) '[rewrite] every line renumbered to the target rep index'
    Assert-True (@($rw | Where-Object { $_ -match '"repetition":0' }).Count -eq 0) '[rewrite] no line keeps the original repetition:0'
    Assert-True (@($rw | Where-Object { $_ -match '"benchId":"M2"' -and $_ -match '"meanNs":100' -and $_ -match '"allocBytes":200' }).Count -eq 1) '[rewrite] payload (benchId/meanNs/allocBytes) preserved — only repetition changes'
    Assert-True ($null -eq (ConvertTo-MicroRepLines -RoundFile (Join-Path $microIntTmp 'nope.jsonl') -RepIndex 0)) '[rewrite] missing file -> $null (drop the round)'
    $emptyF = Join-Path $microIntTmp 'empty.jsonl'; Set-Content -LiteralPath $emptyF -Value '' -NoNewline
    Assert-True ($null -eq (ConvertTo-MicroRepLines -RoundFile $emptyF -RepIndex 0)) '[rewrite] empty file -> $null (drop the round)'

    # --- Invoke-MicroInterleaved: the launch stub. FailRounds drives one-sided $null
    #     failures; ThrowRounds drives one-sided EXCEPTIONS (a transient runner hiccup). ---
    $global:FailRounds = @{}
    $global:ThrowRounds = @{}
    # Plain scriptblock (NOT .GetNewClosure()): a closure rebinds to a module whose
    # scope-parent is GLOBAL, which can't see the script-scoped New-RoundFile when the
    # test runs in its own script scope (CI invokes the file via the call operator, not
    # dot-source). A plain scriptblock stays bound to THIS session state where both
    # New-RoundFile and the explicit $global:FailRounds resolve.
    $launch = {
        param($side, $round)
        if ($global:ThrowRounds.ContainsKey("${side}:${round}")) { throw "synthetic transient launch failure ${side}:${round}" }
        if ($global:FailRounds.ContainsKey("${side}:${round}")) { return $null }
        New-RoundFile $side $round @('M1', 'M2')
    }

    # A. happy path: 1 warmup + 3 measured rounds -> 3 dense reps on both sides.
    $global:FailRounds = @{}
    $accMain = Join-Path $microIntTmp 'acc-main.jsonl'; $accPr = Join-Path $microIntTmp 'acc-pr.jsonl'
    $res = Invoke-MicroInterleaved -LaunchRep $launch -RepCount 3 -WarmupCount 1 -MainOut $accMain -PrOut $accPr
    Assert-True ($null -ne $res -and $res.Reps -eq 3) '[interleave] 1 warmup + 3 measured rounds -> 3 kept reps'
    $mL = @(Get-Content $accMain); $pL = @(Get-Content $accPr)
    Assert-True ($mL.Count -eq 6 -and $pL.Count -eq 6) '[interleave] each accumulator has 3 reps x 2 benches = 6 lines'
    Assert-True ((Get-RepSeq $mL 'M1') -eq '0,1,2') '[interleave] M1 renumbered to dense 0,1,2 (warmup round not numbered)'
    Assert-True ((Get-RepSeq $pL 'M2') -eq '0,1,2') '[interleave] pr side carries the SAME dense indices (paired by repetition value)'

    # B. one-sided failure drops the WHOLE round; surviving reps stay dense (no gap).
    $global:FailRounds = @{ 'pr:3' = $true }   # round 3: pr launch fails
    $accMain2 = Join-Path $microIntTmp 'acc2-main.jsonl'; $accPr2 = Join-Path $microIntTmp 'acc2-pr.jsonl'
    $res2 = Invoke-MicroInterleaved -LaunchRep $launch -RepCount 3 -WarmupCount 1 -MainOut $accMain2 -PrOut $accPr2
    Assert-True ($null -ne $res2 -and $res2.Reps -eq 2) '[interleave] one-sided round failure drops both -> 2 kept (not 3)'
    $mL2 = @(Get-Content $accMain2); $pL2 = @(Get-Content $accPr2)
    Assert-True ($mL2.Count -eq 4 -and $pL2.Count -eq 4) '[interleave] drop-both keeps main/pr line counts equal'
    Assert-True ((Get-RepSeq $mL2 'M1') -eq '0,1') '[interleave] after a dropped round, surviving reps stay dense 0,1 (no gap)'
    Assert-True (@($mL2 | Where-Object { $_ -match '"benchId":"M1"' }).Count -eq 2) '[interleave] the failed round''s main file was NOT appended (no orphan rep)'

    # C. fewer than 2 paired rounds survive -> $null (too few for a paired CI).
    $global:FailRounds = @{ 'pr:3' = $true; 'pr:4' = $true }   # only round 2 survives
    $accMain3 = Join-Path $microIntTmp 'acc3-main.jsonl'; $accPr3 = Join-Path $microIntTmp 'acc3-pr.jsonl'
    $res3 = Invoke-MicroInterleaved -LaunchRep $launch -RepCount 3 -WarmupCount 1 -MainOut $accMain3 -PrOut $accPr3
    Assert-True ($null -eq $res3) '[interleave] <2 paired rounds survive -> $null (omit micro section)'

    # D. stale accumulators are cleared before the run (no cross-run bleed).
    $accMain4 = Join-Path $microIntTmp 'acc4-main.jsonl'; $accPr4 = Join-Path $microIntTmp 'acc4-pr.jsonl'
    Set-Content -LiteralPath $accMain4 -Value 'STALE' -Encoding UTF8
    Set-Content -LiteralPath $accPr4 -Value 'STALE' -Encoding UTF8
    $global:FailRounds = @{}
    $res4 = Invoke-MicroInterleaved -LaunchRep $launch -RepCount 2 -WarmupCount 0 -MainOut $accMain4 -PrOut $accPr4
    Assert-True ($null -ne $res4 -and @(Get-Content $accMain4 | Where-Object { $_ -match 'STALE' }).Count -eq 0) '[interleave] pre-existing accumulator content is cleared before appending'

    # E. a launcher that THROWS (transient runner hiccup) is caught and drops only that
    #    round like a $null return — surviving reps are kept and the leg still produces a
    #    result, rather than the exception aborting the whole micro leg.
    $global:FailRounds = @{}
    $global:ThrowRounds = @{ 'pr:3' = $true }   # round 3: pr launch throws
    $accMain5 = Join-Path $microIntTmp 'acc5-main.jsonl'; $accPr5 = Join-Path $microIntTmp 'acc5-pr.jsonl'
    $res5 = Invoke-MicroInterleaved -LaunchRep $launch -RepCount 3 -WarmupCount 1 -MainOut $accMain5 -PrOut $accPr5
    Assert-True ($null -ne $res5 -and $res5.Reps -eq 2) '[interleave] a throwing launch drops only that round (not the whole leg) -> 2 kept'
    Assert-True ((Get-RepSeq @(Get-Content $accMain5) 'M1') -eq '0,1') '[interleave] reps surviving a thrown round stay dense 0,1'
    $global:ThrowRounds = @{}
}
finally {
    Remove-Item function:New-RoundFile -ErrorAction SilentlyContinue
    Remove-Item function:Get-RepSeq -ErrorAction SilentlyContinue
    Remove-Variable -Name FailRounds -Scope Global -ErrorAction SilentlyContinue
    Remove-Variable -Name ThrowRounds -Scope Global -ErrorAction SilentlyContinue
    if (Test-Path $microIntTmp) { Remove-Item $microIntTmp -Recurse -Force -ErrorAction SilentlyContinue }
}

# ===========================================================================
#  -Legs (the /perf shard form) — rejected combinations fail before any side effect
# ===========================================================================
$legsOut = Join-Path ([System.IO.Path]::GetTempPath()) ("perf-legs-" + [guid]::NewGuid().ToString('N'))
$legsErr = & pwsh -NoProfile -Command "& '$scriptPath' -Legs Flex -IncludeMicro:`$false -OutDir '$legsOut'" 2>&1 | Out-String
Assert-True (($LASTEXITCODE -ne 0) -and ($legsErr -match 'cannot be combined with IncludeMicro')) '[legs] -Legs plus an explicit -Include* switch is rejected'
$legsErr = & pwsh -NoProfile -Command "& '$scriptPath' -Legs SkipFloor -OutDir '$legsOut'" 2>&1 | Out-String
Assert-True (($LASTEXITCODE -ne 0) -and ($legsErr -match "needs the 'Headline' leg")) '[legs] -Legs SkipFloor without Headline is rejected'
Assert-True (-not (Test-Path $legsOut)) '[legs] a rejected -Legs fails before creating -OutDir or building anything'
# Positive: run the script's own switch-resolution block (lifted verbatim from the source)
# inside a function with the same -Legs / -Include* parameters, and check the resulting
# -Include* variables. This is what turns the other legs off in a /perf shard.
. (Join-Path $PSScriptRoot 'PerfLib.ps1')
$legStart = $src.IndexOf('$includeParamFor = [ordered]@{')
$legApply = [regex]::Match($src, 'foreach \(\$leg in \$includeParamFor\.Keys\) \{ Set-Variable[^\r\n]*')
Assert-True (($legStart -ge 0) -and $legApply.Success -and ($legApply.Index -gt $legStart)) '[legs] the switch-resolution block is located in the orchestrator'
$legBlock = if (($legStart -ge 0) -and $legApply.Success -and ($legApply.Index -gt $legStart)) { $src.Substring($legStart, $legApply.Index + $legApply.Length - $legStart) } else { '' }
$incParams = '[bool]$IncludeHeadline = $true, [bool]$IncludeSkipFloor = $true, [bool]$IncludeKeyedList = $true, [bool]$IncludeFlex = $true, [bool]$IncludeDataGrid = $true, [bool]$IncludeMicro = $true, [bool]$IncludeRowMemo = $true, [bool]$IncludeCrossFramework = $true, [bool]$IncludeLightUi = $true'
Invoke-Expression @"
function Test-LegSwitches {
    param([string[]]`$Legs, $incParams)
$legBlock
    [ordered]@{ Headline = `$IncludeHeadline; SkipFloor = `$IncludeSkipFloor; KeyedList = `$IncludeKeyedList; Flex = `$IncludeFlex; DataGrid = `$IncludeDataGrid; Micro = `$IncludeMicro; RowMemo = `$IncludeRowMemo; CrossFramework = `$IncludeCrossFramework; LightUi = `$IncludeLightUi }
}
"@
$on = Test-LegSwitches -Legs @('KeyedList')
Assert-True ($on.KeyedList -and -not ($on.Headline -or $on.SkipFloor -or $on.Flex -or $on.DataGrid -or $on.Micro -or $on.RowMemo -or $on.CrossFramework -or $on.LightUi)) '[legs] -Legs KeyedList switches every other -Include* variable off'
$on = Test-LegSwitches -Legs @('LightUi')
Assert-True ($on.LightUi -and -not ($on.Headline -or $on.CrossFramework -or $on.KeyedList)) '[legs] -Legs LightUi runs on its own, without the headline StocksGrid leg'
$on = Test-LegSwitches -Legs @('Headline,SkipFloor,CrossFramework')
Assert-True ($on.Headline -and $on.SkipFloor -and $on.CrossFramework -and -not ($on.KeyedList -or $on.Micro -or $on.RowMemo)) '[legs] the workflow''s comma-joined -Legs selects exactly those legs'
$on = Test-LegSwitches
Assert-True (-not ($on.Values -contains $false)) '[legs] without -Legs every leg stays on (the local default is unchanged)'
Remove-Item function:Test-LegSwitches -ErrorAction SilentlyContinue
# The merged /perf comment is rebuilt from result.json, so it must carry every input
# Format-PerfComment takes from the run, and which legs ran.
Assert-True ($src -match 'microOmitReason = \$microOmitReason;') '[legs] result.json carries microOmitReason'
Assert-True ($src -match 'missingLegs = \$missingLegKeys;') '[legs] result.json records requested legs that produced nothing'
# Only the headline leg's failure fails the run: a shard without it must not exit 1 (and
# lose its tables to a caution) just because it has no StocksGrid runs.
Assert-True ($src -match 'if \(\$RequestedLegs\.Headline -and \(\$prRuns\.Count -eq 0 -or \$mainRuns\.Count -eq 0\)\)') '[legs] the no-headline-runs failure is gated on the headline leg being requested'
Assert-True ($src -match 'legs = \$legsRun;') '[legs] result.json records the legs that ran'
Assert-True ($src -match 'Format-PerfComment .*-IncludeCrossFramework \$RequestedLegs\.CrossFramework') '[legs] the single-run comment drops the cross-framework table when that leg was not requested'

# ===========================================================================
#  Invoke-LightUiLeg — warmup discard, main/PR pairing, Rust collection, PR-only fallback
# ===========================================================================
Invoke-Expression (Get-Func 'Invoke-LightUiLeg')
$fakeReport = {
    param([string]$Workload, [double]$Ms)
    $names = if ($Workload -eq 'tasks') { $script:LightUiTaskActions } else { $script:LightUiContextActions }
    [pscustomobject]@{ Workload = $Workload; Rows = @($names | ForEach-Object { [pscustomobject]@{ Action = $_; MedianMs = $Ms; P95Ms = $Ms; MeanBytes = 100; Calls = $null } }) }
}
# Scripted outcomes: main fails in measured round 2 of tasks, the PR's launch throws in round 3
# of tasks, Rust never fails. Round 1 is warmup and returns a sentinel value that must not show.
$global:LightLaunches = [System.Collections.Generic.List[string]]::new()
$launchFake = {
    param($side, $workload, $workloadArgs, $round)
    $global:LightLaunches.Add("$side/$workload/$round")
    if ($round -eq 1) { return (& $fakeReport $workload 999) }
    if ($workload -eq 'tasks' -and $side -eq 'main' -and $round -eq 3) { return $null }
    if ($workload -eq 'tasks' -and $side -eq 'pr' -and $round -eq 4) { throw 'launch failed' }
    $ms = switch ($side) { 'main' { 2 } 'pr' { 1 } default { 0.5 } }
    & $fakeReport $workload ($ms + $round / 100)
}
$lu = Invoke-LightUiLeg -LaunchRun $launchFake -HasMain $true -HasRust $true -MainNote $null -RepCount 4 -WarmupCount 1
Assert-True ($global:LightLaunches.IndexOf('pr/tasks/2') -lt $global:LightLaunches.IndexOf('main/tasks/2') -and $global:LightLaunches.IndexOf('main/tasks/3') -lt $global:LightLaunches.IndexOf('pr/tasks/3')) '[light] rounds alternate whether main or the PR goes first'
Assert-True ($global:LightLaunches.Count -eq 30) "[light] every round launches main, PR and Rust for both workloads (got $($global:LightLaunches.Count))"
$tMain = @($lu.tasks.main.Actions)[0]; $tPr = @($lu.tasks.pr.Actions)[0]; $tRust = @($lu.tasks.rust.Actions)[0]
Assert-True ($lu.tasks.main.RunCount -eq 2 -and $lu.tasks.pr.RunCount -eq 2) '[light] a one-sided failure (or a throwing launch) drops both halves of that pair'
Assert-True ($lu.tasks.rust.RunCount -eq 4) '[light] Rust runs are kept regardless of main/PR pairing'
Assert-True ((@($tMain.MedianMsSamples) -join ',') -eq '2.02,2.05' -and (@($tPr.MedianMsSamples) -join ',') -eq '1.02,1.05') '[light] the surviving main and PR samples stay round-aligned'
Assert-True (-not ((@($tRust.MedianMsSamples) + @($tMain.MedianMsSamples)) -contains 999)) '[light] warmup rounds never reach the aggregates'
Assert-True ($lu.contexts.main.RunCount -eq 4 -and -not $lu.mainNote) '[light] a clean workload keeps every pair and adds no note'

$mainDown = { param($side, $workload, $workloadArgs, $round) if ($side -eq 'main') { $null } else { & $fakeReport $workload 1 } }
$lu = Invoke-LightUiLeg -LaunchRun $mainDown -HasMain $true -HasRust $false -MainNote $null -RepCount 3 -WarmupCount 0
Assert-True ($null -eq $lu.tasks.main -and $lu.tasks.pr.RunCount -eq 3) '[light] main failing every run still leaves the PR column'
Assert-True ($null -eq $lu.tasks.rust) '[light] no Rust exe -> no Rust column'
Assert-True ([string]$lu.mainNote -like '*tasks and contexts workload failed*') '[light] main failing every run explains the n/a main column'
# main and PR both succeed, but never in the same round: no pair, and main did not "fail".
$alternate = { param($side, $workload, $workloadArgs, $round) if (($side -eq 'main') -eq ($round % 2 -eq 0)) { & $fakeReport $workload 1 } else { $null } }
$lu = Invoke-LightUiLeg -LaunchRun $alternate -HasMain $true -HasRust $false -MainNote $null -RepCount 4 -WarmupCount 0
Assert-True ($null -eq $lu.tasks.main -and $lu.tasks.pr.RunCount -eq 2 -and [string]$lu.mainNote -like '*had both a ``main`` and a PR result*' -and [string]$lu.mainNote -notlike '*failed*') '[light] main runs that never pair with a PR run are not reported as failed'
$prDown = { param($side, $workload, $workloadArgs, $round) if ($side -eq 'pr') { $null } else { & $fakeReport $workload 1 } }
Assert-True ($null -eq (Invoke-LightUiLeg -LaunchRun $prDown -HasMain $true -HasRust $true -MainNote $null -RepCount 2 -WarmupCount 0)) '[light] no PR result for either workload -> $null (the leg is reported missing)'
Assert-True ($src -match "if \(\`$RequestedLegs\.LightUi -and \`$null -eq \`$lightUi\)") '[light] the leg is missing only when no workload produced a PR result'
Assert-True (($src -match '\$lightPrExe = if \(\$lightPrBuilt\)') -and ($src -match '\$lightMainExe = if \(\$lightMainBuilt\)') -and ($src -match '\$lightMainBuilt = \$false')) '[light] a failed light-UI build never falls back to an exe an earlier run left behind'

# Invoke-LightUiRun: a complete report counts only after a clean, in-time exit (the ports
# write it before shutting down, so a crash or hang on the way out can leave one behind).
Invoke-Expression (Get-Func 'Get-LightUiReportPath')
Invoke-Expression (Get-Func 'Invoke-LightUiRun')
$lightExeDir = Join-Path ([System.IO.Path]::GetTempPath()) ("perf-light-run-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $lightExeDir | Out-Null
$lightExe = Join-Path $lightExeDir 'StressPerf.LightUi.exe'
$global:LightReportText = @('action samples median_ms p95_ms mean_bytes mean_calls median_live median_private median_working live_first live_last',
    'broad 50 9.9 14.1 1000 n/a 1 2 3 4 5', 'local 50 0.1 0.2 100 n/a 1 2 3 4 5')
function Start-Process {
    param([string]$FilePath, [string[]]$ArgumentList, [switch]$PassThru, [string]$RedirectStandardOutput, [string]$RedirectStandardError, $WindowStyle)
    Set-Content -LiteralPath (Join-Path (Split-Path $FilePath) 'StressPerf.LightUi.contexts.report.txt') -Value $global:LightReportText
    $exit = $global:LightExit; $wait = $global:LightWait
    [pscustomobject]@{ PriorityClass = $null } |
        Add-Member -MemberType NoteProperty -Name ExitCode -Value $exit -PassThru |
        Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($ms) $wait }.GetNewClosure() -PassThru |
        Add-Member -MemberType ScriptMethod -Name Kill -Value { param($entireTree) } -PassThru
}
function Start-Sleep { param([int]$Seconds, [int]$Milliseconds) }
try {
    $runArgs = @{ Exe = $lightExe; Workload = 'contexts'; WorkloadArgs = @('--workload', 'contexts'); Tag = 'pr'; Index = 1 }
    $global:LightExit = 0; $global:LightWait = $true
    Assert-True ($null -ne (Invoke-LightUiRun @runArgs)) '[light] a clean exit with a complete report is a run'
    $global:LightExit = -1073741189; $global:LightWait = $true
    Assert-True ($null -eq (Invoke-LightUiRun @runArgs)) '[light] a non-zero exit is a failed run even with a complete report'
    $global:LightExit = 0; $global:LightWait = $false
    Assert-True ($null -eq (Invoke-LightUiRun @runArgs)) '[light] a timeout is a failed run even with a complete report'
}
finally {
    Remove-Item function:Start-Process, function:Start-Sleep -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $lightExeDir -Recurse -Force -ErrorAction SilentlyContinue
}

# ===========================================================================
#  Invoke-RustSmoke — the -RustSmoke result and exit code
# ===========================================================================
# Run against stubs of the cross-framework leg's own helpers, so each case drives one
# failure point. The real Get-PerfRustSmokeMissing (PerfLib) decides usability.
$perfLibAst = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'PerfLib.ps1'), [ref]$null, [ref]$null)
Invoke-Expression ($perfLibAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-PerfRustSmokeMissing' }, $true) | Select-Object -First 1).Extent.Text
Invoke-Expression (Get-Func 'Invoke-RustSmoke')
Invoke-Expression (Get-Func 'Install-RustHarnessRuntime')
# RustRepo carries a reactor-setup lib.rs, so the staged versions must come from it.
$RustRepo = Join-Path $OutDir 'smoke-repo'; $SkipBuild = $false; $Percent = 50; $Duration = 5
$smokeSetup = [IO.Path]::Combine($RustRepo, 'crates', 'libs', 'reactor-setup', 'src')
$null = New-Item -ItemType Directory -Force $smokeSetup | Out-Null
Set-Content -LiteralPath (Join-Path $smokeSetup 'lib.rs') -Value "const RUNTIME_VER: &str = `"2.6.4`";`nconst WEBVIEW2_VER: &str = `"1.0.4078.44`";"
$global:SmokeBuildThrows = $false; $global:SmokeMetrics = $null; $global:SmokeStaged = $null
function Build-RustHarness { param($RepoRoot) if ($global:SmokeBuildThrows) { Set-Content (Join-Path $OutDir 'build-rust.err.log') 'error[E0425]: cannot find value'; throw 'cargo build failed' } }
function Resolve-RustExe { param($RepoRoot) Join-Path $OutDir 'test_reactor_perf.exe' }
function Stage-RustRuntime { param($ExeDir, $Platform, $RuntimeVersion, $WebView2Version) $global:SmokeStaged = "$RuntimeVersion/$WebView2Version" }
# Writes stderr where the real Invoke-OneRun redirects it (same Get-HarnessRunLog call).
function Invoke-OneRun { param($Exe, $AppMeta, $Index, $Tag, [switch]$NoJson) Set-Content (Get-HarnessRunLog -AppName $AppMeta.AppName -Tag $Tag -Index $Index -Stream 'err') 'thread main panicked at grid.rs'; $global:SmokeMetrics }
function Read-SmokeJson { Get-Content (Join-Path $OutDir 'rust-smoke.json') -Raw | ConvertFrom-Json }
try {
    $global:SmokeMetrics = [pscustomobject]@{ Source = 'report'; TotalRenders = 17; DurationSeconds = 5.1; RendersPerSec = 3.3; AvgReconcileMs = 13.8; AvgDiffMs = 13.3; AvgMemoryMB = 191.8; ExitCode = 0; TimedOut = $false }
    Assert-True ((Invoke-RustSmoke) -eq 0) '[rust-smoke] a complete report exits 0'
    $j = Read-SmokeJson
    Assert-True ($j.ok -and $j.stage -eq 'done' -and $j.metrics.TotalRenders -eq 17) '[rust-smoke] rust-smoke.json records ok + metrics'
    Assert-True ($global:SmokeStaged -eq '2.6.4/1.0.4078.44') '[rust-smoke] stages the versions the checkout''s reactor-setup deploys, like the Rust column'

    $global:SmokeMetrics = [pscustomobject]@{ Source = 'report'; TotalRenders = 17; DurationSeconds = 5.1; RendersPerSec = 3.3; AvgReconcileMs = 13.8; AvgDiffMs = $null; AvgMemoryMB = 191.8 }
    Assert-True ((Invoke-RustSmoke) -eq 1) '[rust-smoke] a report missing a column field exits 1'
    $j = Read-SmokeJson
    Assert-True (-not $j.ok -and $j.stage -eq 'report' -and (@($j.missing) -join ',') -eq 'AvgDiffMs') '[rust-smoke] the missing field is named at the report stage'
    Assert-True ($j.logTail -match 'grid\.rs') '[rust-smoke] a report-stage failure carries the run''s stderr tail'

    # A complete report from a run that then crashed or hung is still a failed smoke run.
    $global:SmokeMetrics = [pscustomobject]@{ Source = 'report'; TotalRenders = 17; DurationSeconds = 5.1; RendersPerSec = 3.3; AvgReconcileMs = 13.8; AvgDiffMs = 13.3; AvgMemoryMB = 191.8; ExitCode = -1073741819; TimedOut = $false }
    Assert-True ((Invoke-RustSmoke) -eq 1) '[rust-smoke] a complete report from a crashed run exits 1'
    $j = Read-SmokeJson
    Assert-True ($j.stage -eq 'run' -and $j.error -match '0xC0000005' -and $j.exitCode -eq -1073741819 -and $j.logTail -match 'grid\.rs') '[rust-smoke] a crash after the report names the run stage, the exit code and the stderr tail'
    $global:SmokeMetrics = [pscustomobject]@{ Source = 'report'; TotalRenders = 17; DurationSeconds = 5.1; RendersPerSec = 3.3; AvgReconcileMs = 13.8; AvgDiffMs = 13.3; AvgMemoryMB = 191.8; ExitCode = $null; TimedOut = $true }
    Assert-True ((Invoke-RustSmoke) -eq 1) '[rust-smoke] a complete report from a run that had to be killed exits 1'
    Assert-True ((Read-SmokeJson).error -match 'did not exit in time') '[rust-smoke] a timeout is named'

    $global:SmokeMetrics = $null
    Assert-True ((Invoke-RustSmoke) -eq 1) '[rust-smoke] a run with no report exits 1'

    $global:SmokeBuildThrows = $true
    Assert-True ((Invoke-RustSmoke) -eq 1) '[rust-smoke] a failed cargo build exits 1'
    $j = Read-SmokeJson
    Assert-True ($j.stage -eq 'build' -and $j.logTail -match 'E0425') '[rust-smoke] a failed build reports the build stage and the cargo error tail'
} finally {
    foreach ($f in 'Build-RustHarness', 'Resolve-RustExe', 'Stage-RustRuntime', 'Invoke-OneRun', 'Read-SmokeJson') { Remove-Item "function:$f" -ErrorAction SilentlyContinue }
}
Assert-True ($src -match '(?m)^if \(\$RustSmoke\) \{ exit \(Invoke-RustSmoke\) \}') '[rust-smoke] -RustSmoke exits before the power plan / GC / C# legs'
Assert-True ($src -match '\$stderr = Get-HarnessRunLog ') '[rust-smoke] Invoke-OneRun redirects stderr to the Get-HarnessRunLog path the smoke run reads'

# cleanup
foreach ($d in @($baseTree, $prTree, $OutDir, $exeDir)) {
    if (Test-Path $d) { Remove-Item $d -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host ""
if ($script:Fail -gt 0) {
    Write-Host "Run-PerfBenchmark tests: $script:Pass passed, $script:Fail FAILED" -ForegroundColor Red
    $script:Failures | ForEach-Object { Write-Host "  FAIL: $_" -ForegroundColor Red }
    exit 1
}
Write-Host "PASSED: all $script:Pass assertions" -ForegroundColor Green
# Explicit success exit: the perf-lib-tests workflow invokes this via `pwsh -Command
# ". '<script>'"` (dot-source), under which a non-zero $LASTEXITCODE left over from the
# stubbed `dotnet` build-failure scenario leaks into the process exit code on Linux even
# though every assertion passed. Pin the exit code to the test result. (Mirrors
# PerfLib.Tests.ps1.)
exit 0
