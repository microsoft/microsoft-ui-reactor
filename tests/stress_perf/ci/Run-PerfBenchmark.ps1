<#
.SYNOPSIS
    Build + run the StressPerf WinUI harnesses, capture the four headline perf
    metrics, and (in compare mode) render the sticky PR-comparison comment.

.DESCRIPTION
    Used both locally (developers) and by .github/workflows/perf-compare.yml.

    Two modes, auto-selected:

      * Local / single-tree (no -BaselineRoot): builds and runs the requested
        harness(es) in -Root, prints a results table to the console, and writes
        result.json. Good for "what are my four numbers right now, and how do
        they line up against vanilla WinUI3 and the Rust reference?".

      * Compare (with -BaselineRoot): builds + runs the selected legs (-Legs, or the
        -Include* switches, all on by default) in BOTH trees, INTERLEAVED on the same
        machine (main, PR, main, PR, ...) to cancel time-correlated drift, then writes
        comment.md and result.json. The /perf workflow runs this once per shard
        (perf-shards.json) and posts the comment Merge-PerfResults.ps1 renders from all
        shards' result.json files; a single run's comment.md is just an artifact there.

    Variance mitigations (we don't own CI runners): same-runner A/B, interleaved
    reps, warm-up discard, median of N with a paired 95%-confidence-interval band
    on the deltas (PerfLib flags a change only when its CI excludes 0), High
    process priority, a pinned workstation/non-concurrent GC, a high-performance
    power plan for the duration, and an opt-in Defender exclusion
    (-DefenderExclude). Runner identity (CPU / cores / RAM) is recorded in the
    comment so absolute numbers are interpreted in context — trust the delta, not
    the absolutes.

    The Rust `windows-reactor` cross-framework column is measured live when
    -RustRepo points at a microsoft/windows-rs checkout (its `test_reactor_perf`
    crate is a port of this harness with the same CLI + report). Without it, the
    Rust column reads n/a.

.PARAMETER Root
    Checkout to build + run (the PR head in compare mode). Defaults to the repo
    root inferred from this script's location.

.PARAMETER BaselineRoot
    Second checkout (the `main` baseline). When set, the script runs in compare
    mode and renders comment.md.

.PARAMETER Percent
    Fraction of grid cells mutated per tick. Methodology default 50.

.PARAMETER Duration
    Measured seconds per run. Methodology default 10.

.PARAMETER Reps
    Measured runs per side whose median is reported and whose per-run samples feed
    the paired 95% CI (default 12 — enough to resolve the ~1-3% deltas these perf
    PRs target; a 2-run median cannot). Lower it only for a quick local smoke run.

.PARAMETER Warmup
    Leading runs discarded before the Reps measured runs (default 2) to absorb
    JIT/tiered-compilation and first-window warm-up.

.PARAMETER RefReps
    Measured runs for the reference-only legs — vanilla WinUI3 (StressPerf.Direct)
    and the Rust column (default 3). These contribute a single reference absolute,
    not a paired CI, so they don't need the full -Reps budget; keeping them small
    bounds total runner time.

.PARAMETER RefWarmup
    Warm-up runs discarded for the reference-only legs (default 1).

.PARAMETER MicroReps
    Measured interleaved rep rounds for the reconciler micro-suite
    (PerfBench.ControlModel, spec-047 M1&ndash;M13). Default 12. Each round runs a
    FRESH main process then a fresh PR process (one inner --reps each), alternating
    per round so the process-to-process timing offset randomizes into the paired
    variance rather than biasing every rep one way; the per-round samples feed the
    paired 95% CI on ns/op and allocated bytes/op.

.PARAMETER MicroWarmup
    Interleaved warm-up rounds discarded before the measured MicroReps rounds
    (default 1). Like the macro -Warmup, the first round per side pays cold-start /
    JIT costs, so it is dropped from the accumulator on both sides.

.PARAMETER MicroIterations
    Inner iterations per micro repetition (default 1000) over which each bench's
    mean ns/op and allocated bytes/op are averaged. The suite runs 27 benches
    (the spec-047 M1&ndash;M14 set plus 3 supplementary + IH1&ndash;IH6 ItemsHost + KX1&ndash;KX4 keyed-exit benches) and the heaviest
    (M7&ndash;M9 reconcile a 1000-node tree per op) run >=120 us/op,
    so even 1000 iterations keep each per-rep mean >=120 ms &mdash; hundreds of
    thousands of times the Stopwatch floor &mdash; while letting each per-round
    launch finish inside -MicroRepTimeoutSec. (At 10000 the suite ran ~3x over its
    budget, completed only M1&ndash;M4, and was silently dropped from every comment.)

.PARAMETER MicroRepTimeoutSec
    Per-round launch timeout in seconds for one micro side (default 180). Each
    interleaved round runs the 27-bench suite once (one inner --reps) per side; a
    round that exceeds this is dropped on BOTH sides to keep the rep indices
    aligned. Replaces the old whole-suite timeout that silently truncated the
    suite to M1&ndash;M4.

.PARAMETER IncludeMicro
    Run the reconciler micro-suite on each side and append its per-bench ns/op +
    alloc-bytes/op PR-vs-main table (ns-resolution, WinUI-undiluted) to the
    comment. Default $true; disable with -IncludeMicro:$false.

.PARAMETER IncludeSkipFloor
    Run a second interleaved A/B leg at -SkipFloorPercent and append a low-mutation
    skip-floor table to the comment (compare mode). Default $true; disable with
    -IncludeSkipFloor:$false to halve the macro runtime.

.PARAMETER SkipFloorPercent
    Mutation percent for the skip-floor leg (default 0). At 0 the workload still
    mutates one cell/tick (StockDataSource.Update clamps the count to Math.Max(1, ...)),
    so reconcile/diff isolate the O(n) per-tick child skip-walk floor the 50% leg
    dilutes — the fixed cost a structural-skip optimization targets.

.PARAMETER IncludeKeyedList
    Run a third interleaved A/B leg on StressPerf.KeyedList — a ~500-row stably
    keyed list whose rows are REORDERED / inserted / removed each tick — and append
    its own PR-vs-main table to the comment (compare mode). This drives the child
    reconciler's KEYED arm (ReconcileKeyed → ReconcileKeyedMiddle, the LIS-based
    minimal-move pass) that the positional StocksGrid cells can never reach, so it
    is the sensitive macro measure for keyed-diff optimizations. Default $true;
    build is best-effort (a KeyedList build failure just omits the table). Disable
    with -IncludeKeyedList:$false to skip the extra leg.

.PARAMETER IncludeFlex
    Run a fourth interleaved A/B leg on StressPerf.Flex — a deep nested, fully-realized
    (non-virtualized) flex tree (~2000 leaf cells) whose per-child flex inputs
    (grow / basis / width) are re-rolled on a `--percent` fraction of the leaves each
    tick, forcing a real Yoga measure/layout pass every frame — and append its own
    PR-vs-main table to the comment (compare mode). This exercises the FlexPanel / Yoga
    LAYOUT engine (the Flex/ + Yoga/ subsystems) that the positional StocksGrid and the
    keyed-list legs can never reach, so it is the sensitive macro measure for Yoga/Flex
    layout-engine allocation + memory optimizations. Default $true; build is best-effort
    (a Flex build failure just omits the table). Disable with -IncludeFlex:$false to skip
    the extra leg.

.PARAMETER IncludeDataGrid
    Run a fifth interleaved A/B leg on StressPerf.DataGrid — the real DataGrid control
    (DataGridComponent) over a 30-column × 200-row IObservableDataSource whose cells are
    mutated on a `--percent` fraction each tick, forcing a full DataGridComponent.Render()
    every frame — and append its own PR-vs-main table to the comment (compare mode). This
    exercises the DataGrid control's per-render array/LINQ allocation path (#663/#669) and
    its per-cell/row modifier-delegate churn (#671) that the StocksGrid / keyed-list / flex
    legs never reach, so it is the sensitive macro measure for DataGrid allocation +
    delegate-stability optimizations. Default $true; build is best-effort (a DataGrid build
    failure just omits the table). Disable with -IncludeDataGrid:$false to skip the extra leg.

.PARAMETER IncludeRowMemo
    Run a SINGLE-TREE, best-effort leg that builds + runs PerfBench.RowMemo from the PR
    head ONLY (never the `main` baseline — `main` lacks the opt-in `Memo(key, () => row)`
    API this measures, so building it there would fail) and appends a same-build
    Baseline-vs-Memo table demonstrating the keyed row-memoization win (#327): a realistic
    9-node variable-height row recycled ~1,000,000× through the real ElementFactory.BuildOrCache
    realize path, with vs without `Memo`. The StocksGrid macro legs can't surface this — they
    never opt into the API, so the optimization is dormant there and every metric reads
    within-noise. Default $true; build + run are best-effort (any failure just omits the
    table, leaving the rest of the comment unaffected). Disable with -IncludeRowMemo:$false.

.PARAMETER IncludeHeadline
    Run the headline StocksGrid A/B leg (StressPerf.ReactorOptimized at -Percent) and its
    allocation table (compare mode). Default $true. Turning it off also turns off the
    skip-floor and cross-framework legs, which reuse its exes and PR aggregate; the
    remaining legs still render. /perf shards get the same effect by leaving Headline out
    of -Legs. Passing -IncludeSkipFloor or -IncludeCrossFramework explicitly with it off
    is an error.

.PARAMETER IncludeCrossFramework
    Measure vanilla WinUI3 (StressPerf.Direct, PR head) and, with -RustRepo, the Rust
    port on this runner, and render the cross-framework reference table (compare mode).
    Default $true; requires the headline leg.

.PARAMETER IncludeLightUi
    Run the light-UI cross-framework leg (compare mode): StressPerf.LightUi, a C# port of the
    Rust port's `--workload tasks` and `--workload contexts`, from both trees, plus (with
    -RustRepo) the Rust workloads themselves, interleaved round by round on this runner.
    Renders per-action commit latency and allocation tables. Does not need the headline leg.
    A baseline without the harness only empties the Reactor `main` column. Default $true.

.PARAMETER LightReps
    Measured rounds for the light-UI leg (default 6). Each round runs main, PR and Rust once
    per workload (about 13 s for tasks, 8 s for contexts per run), alternating whether main or
    the PR goes first, so keep it even; the main/PR per-run medians feed the paired 95% CI.

.PARAMETER LightWarmup
    Light-UI warmup rounds discarded first (default 1).

.PARAMETER Legs
    Run exactly these compare-mode legs and no others: Headline, SkipFloor, KeyedList, Flex,
    DataGrid, Micro, RowMemo, CrossFramework, LightUi (case-insensitive). This is how a /perf shard
    (tests/stress_perf/ci/perf-shards.json) selects its slice. SkipFloor and CrossFramework
    need Headline. Cannot be combined with any -Include* switch. When omitted, the -Include*
    switches decide (all on by default).

.PARAMETER Apps
    Which harnesses to run in single-tree mode: ReactorOptimized, Direct, KeyedList,
    Flex, DataGrid. Ignored in compare mode, where -Legs or the -Include* switches (all on
    by default) pick the legs. The light-UI workloads run only in compare mode (-Legs LightUi).

.PARAMETER OutDir
    Where logs, comment.md and result.json land. Defaults to ci\out next to this
    script.

.PARAMETER SkipBuild
    Reuse existing binaries (skip dotnet build / dotnet publish).

.PARAMETER Aot
    Opt in to NativeAOT for the StressPerf macro harnesses (ReactorOptimized, Direct,
    KeyedList, Flex, DataGrid, LightUi). Instead of `dotnet build` (JIT + tiered compilation)
    each is published with `dotnet publish -c Release -p:Platform=<plat> -r win-<arch>
    -p:PerfCiSelfContained=true -o <OutDir>\aot\<plat>\<main|head>\<short name>` and the published exe is
    run. NativeAOT comes from each harness csproj's own <PublishAot>true</PublishAot>;
    it is deliberately NOT passed as -p:PublishAot=true, which would flow into the
    netstandard2.0 analyzer projects and fail with NETSDK1207. Keep -OutDir short: the
    published exe runs from under it, and deep paths break the Windows App SDK
    bootstrap. In compare mode both trees are published the same way. The micro-suite
    (PerfBench.ControlModel) and row-memo bench stay `dotnet build` (JIT). Runs are
    labelled "(NativeAOT)" in the console table and the comment.md heading and main tables,
    and result.json records buildMode, so they are never mixed with JIT baselines.
    -SkipBuild reuses a publish only from the same tree and platform. Publishing needs the
    MSVC linker (Visual Studio C++ build tools; see docs/guide/native-aot.md). Default off: the JIT path, and every
    existing CI / local baseline, is unchanged. Use it for a like-for-like read against
    the Rust column, which is an optimized native binary.

.PARAMETER SelfContained
    Build the harness self-contained (WindowsAppSDKSelfContained=true + the
    matching win-x64 / win-arm64 RID) so no machine-wide Windows App SDK runtime
    install is needed. Default $true. Disable with -SelfContained:$false.

.PARAMETER Platform
    Target architecture (x64 or ARM64). Defaults to the host's native
    architecture, so an ARM64 box builds and runs the harness natively instead
    of x64-under-emulation — emulated WinUI composition crashes with a stowed
    exception (0xC000027B). GitHub-hosted runners are x64, so CI builds x64.

.PARAMETER PinAffinity
    Pin each harness to a single CPU core (opt-in; can hurt on busy 2-core
    runners, off by default).

.PARAMETER RustRepo
    Path to a microsoft/windows-rs checkout. When set, the script builds + runs
    its `test_reactor_perf` crate (cargo, release) and fills the Rust
    cross-framework column with a live measurement. Omit to leave it n/a.

.PARAMETER RustSmoke
    Smoke-test the Rust column only: build -RustRepo's `test_reactor_perf` (unless
    -SkipBuild), stage its runtime and run it once for -Duration seconds at -Percent,
    the same way the cross-framework leg does. Then check its report has every field
    the Rust column shows (Get-PerfRustSmokeMissing) and exit. Nothing C# is built or
    run. Writes rust-smoke.json to -OutDir and exits 0 only when the run is usable.
    perf-rust-ref-bump.yml uses it to validate a new windows-rs pin.

.PARAMETER WindowsAppSDKVersion
    Windows App SDK to build every C# harness on (main and PR, JIT and NativeAOT, the
    micro-suite and row-memo bench too), passed as -p:WindowsAppSDKVersion. Empty = the
    tree's Directory.Build.props default. /perf passes the version the pinned Rust port
    deploys (RustHarness.ps1 Resolve-RustWindowsAppSdkVersions), so every table of a run,
    including the cross-framework one, runs on one runtime. When this and -WinUIVersion
    are both empty and -RustRepo has crates/libs/reactor-setup/src/lib.rs, both are
    derived from that checkout the same way. Directory.Build.props is never edited.

.PARAMETER WinUIVersion
    Microsoft.WindowsAppSDK.WinUI version, passed as -p:WindowsAppSDKWinUIVersion. When
    only -WindowsAppSDKVersion is set, it is the WinUI dependency of that metapackage on
    nuget.org, else the same version.

.PARAMETER DefenderExclude
    Opt in to a best-effort Microsoft Defender exclusion on -Root for the run
    (restored on exit). Off by default; intended for ephemeral CI runners, not
    developer machines.

.PARAMETER HeadSha
    PR head SHA echoed into the comment footer (compare mode).

.PARAMETER BaseSha
    Baseline (`main`) SHA echoed into the comment footer (compare mode).

.PARAMETER RunUrl
    Workflow run URL linked in the comment footer (compare mode).

.EXAMPLE
    # Local: my four numbers + cross-framework reference
    pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1

.EXAMPLE
    # Local A/B vs a clean main worktree
    git worktree add ../main origin/main
    pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -BaselineRoot ../main -Reps 3

.EXAMPLE
    # Local A/B + a live Rust column from a windows-rs checkout
    pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -BaselineRoot ../main -RustRepo ../windows-rs

.EXAMPLE
    # Like-for-like C# vs Rust: publish the C# harnesses NativeAOT (keep -OutDir short)
    pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -Aot -RustRepo ../windows-rs -OutDir C:\perfout

.EXAMPLE
    # Does a windows-rs checkout (prepared with RustHarness.ps1) still produce a Rust column?
    pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -RustSmoke -RustRepo C:\src\windows-rs-perf -Duration 5
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$BaselineRoot = '',
    [double]$Percent = 50,
    [int]$Duration = 10,
    [int]$Reps = 12,
    [int]$Warmup = 2,
    [int]$RefReps = 3,
    [int]$RefWarmup = 1,
    [int]$MicroReps = 12,
    [int]$MicroWarmup = 1,
    [int]$MicroIterations = 2000,
    [int]$MicroRepTimeoutSec = 180,
    [bool]$IncludeMicro = $true,
    [double]$SkipFloorPercent = 0,
    [bool]$IncludeSkipFloor = $true,
    [bool]$IncludeKeyedList = $true,
    [bool]$IncludeFlex = $true,
    [bool]$IncludeDataGrid = $true,
    [bool]$IncludeRowMemo = $true,
    [bool]$IncludeHeadline = $true,
    [bool]$IncludeCrossFramework = $true,
    [bool]$IncludeLightUi = $true,
    [int]$LightReps = 6,
    [int]$LightWarmup = 1,
    [string[]]$Legs,
    [ValidateSet('ReactorOptimized', 'Direct', 'KeyedList', 'Flex', 'DataGrid')]
    [string[]]$Apps = @('ReactorOptimized', 'Direct'),
    [string]$OutDir,
    [switch]$SkipBuild,
    [switch]$Aot,
    [bool]$SelfContained = $true,
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = $(if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'ARM64' } else { 'x64' }),
    [switch]$PinAffinity,
    [string]$RustRepo = '',
    [switch]$RustSmoke,
    [ValidatePattern('^$|^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')]
    [string]$WindowsAppSDKVersion = '',
    [ValidatePattern('^$|^\d+(\.\d+){1,3}(-[0-9A-Za-z][0-9A-Za-z.-]*)?$')]
    [string]$WinUIVersion = '',
    [switch]$DefenderExclude,
    [string]$HeadSha = '',
    [string]$BaseSha = '',
    [string]$RunUrl = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'PerfLib.ps1')
. (Join-Path $PSScriptRoot 'RustHarness.ps1')

# -Legs is the /perf shard form: it names exactly the compare-mode legs to run and turns
# every other one off (Resolve-PerfIncludeSwitches).
$includeParamFor = [ordered]@{
    Headline = 'IncludeHeadline'; SkipFloor = 'IncludeSkipFloor'; KeyedList = 'IncludeKeyedList'; Flex = 'IncludeFlex'
    DataGrid = 'IncludeDataGrid'; Micro = 'IncludeMicro'; RowMemo = 'IncludeRowMemo'; CrossFramework = 'IncludeCrossFramework'
    LightUi = 'IncludeLightUi'
}
$includeNow = @{}
foreach ($leg in $includeParamFor.Keys) { $includeNow[$leg] = (Get-Variable -Name $includeParamFor[$leg] -ValueOnly) }
# What was asked for, before a failed build switches a best-effort leg off; a requested
# leg that ends up with no table is called out in the comment note.
$resolveArgs = @{
    Include       = $includeNow
    BoundIncludes = @($includeParamFor.Values | Where-Object { $PSBoundParameters.ContainsKey($_) })
}
if ($PSBoundParameters.ContainsKey('Legs')) { $resolveArgs['Legs'] = [string[]]@($Legs) }
$RequestedLegs = Resolve-PerfIncludeSwitches @resolveArgs
foreach ($leg in $includeParamFor.Keys) { Set-Variable -Name $includeParamFor[$leg] -Value $RequestedLegs[$leg] }
if (-not $Root)   { $Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path }
if (-not $OutDir) { $OutDir = Join-Path $PSScriptRoot 'out' }
$Root = (Resolve-Path $Root).Path
if ($BaselineRoot) { $BaselineRoot = (Resolve-Path $BaselineRoot).Path }
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

$Compare = [bool]$BaselineRoot
$tfmGuess = 'net10.0-windows10.0.22621.0'

$BuildMode = if ($Aot) { 'NativeAOT' } else { 'JIT' }

# AotDir marks a harness whose csproj sets <PublishAot>true</PublishAot>, so -Aot
# publishes it (to <OutDir>\aot\<Platform>\<side>\<AotDir>) instead of building it.
$AppRegistry = @{
    ReactorOptimized = @{ AppName = 'StressPerf.ReactorOptimized'; ProjectRel = 'tests\stress_perf\StressPerf.ReactorOptimized\StressPerf.ReactorOptimized.csproj'; AotDir = 'ro' }
    Direct           = @{ AppName = 'StressPerf.Direct';           ProjectRel = 'tests\stress_perf\StressPerf.Direct\StressPerf.Direct.csproj'; AotDir = 'direct' }
    KeyedList        = @{ AppName = 'StressPerf.KeyedList';         ProjectRel = 'tests\stress_perf\StressPerf.KeyedList\StressPerf.KeyedList.csproj'; AotDir = 'keyed' }
    Flex             = @{ AppName = 'StressPerf.Flex';              ProjectRel = 'tests\stress_perf\StressPerf.Flex\StressPerf.Flex.csproj'; AotDir = 'flex' }
    DataGrid         = @{ AppName = 'StressPerf.DataGrid';          ProjectRel = 'tests\stress_perf\StressPerf.DataGrid\StressPerf.DataGrid.csproj'; AotDir = 'datagrid' }
    LightUi          = @{ AppName = 'StressPerf.LightUi';           ProjectRel = 'tests\stress_perf\StressPerf.LightUi\StressPerf.LightUi.csproj'; AotDir = 'light' }
    MicroControlModel = @{ AppName = 'PerfBench.ControlModel';     ProjectRel = 'tests\perf_bench\PerfBench.ControlModel\PerfBench.ControlModel.csproj' }
    RowMemo          = @{ AppName = 'PerfBench.RowMemo';            ProjectRel = 'tests\perf_bench\PerfBench.RowMemo\PerfBench.RowMemo.csproj' }
}

function Write-Log {
    param([string]$Message, [string]$Color = 'Gray')
    $ts = (Get-Date).ToString('HH:mm:ss')
    Write-Host "[$ts] $Message" -ForegroundColor $Color
}

function Get-RunnerInfo {
    $info = [ordered]@{ Cpu = ''; Cores = [Environment]::ProcessorCount; MemoryGB = ''; Runner = $env:RUNNER_NAME }
    try { $info.Cpu = (Get-CimInstance Win32_Processor -ErrorAction Stop | Select-Object -First 1).Name.Trim() } catch {}
    try { $info.MemoryGB = [math]::Round((Get-CimInstance Win32_ComputerSystem -ErrorAction Stop).TotalPhysicalMemory / 1GB) } catch {}
    return [pscustomobject]$info
}

function Test-AotHarness {
    <# True when -Aot is on and this harness is NativeAOT-publishable (registry AotDir). #>
    param([hashtable]$AppMeta)
    return [bool]($Aot -and $AppMeta.ContainsKey('AotDir') -and $AppMeta.AotDir)
}

function Get-HarnessRid {
    if ($Platform -eq 'ARM64') { return 'win-arm64' }
    return 'win-x64'
}

function Get-HarnessPublishDir {
    <# Short -o directory for an -Aot publish: <OutDir>\aot\<Platform>\<main|head>\<AotDir>.
       Kept short on purpose (deep exe paths break the Windows App SDK bootstrap), split by
       platform so -SkipBuild never reuses another architecture's binary, and split by side
       so the compare-mode main and PR publishes never overwrite each other. #>
    param([string]$TreeRoot, [hashtable]$AppMeta)
    $side = if ($BaselineRoot -and ($TreeRoot -eq $BaselineRoot)) { 'main' } else { 'head' }
    return [IO.Path]::Combine($OutDir, 'aot', $Platform, $side, $AppMeta.AotDir)
}

# Written next to a published exe; records which tree it was published from so an
# -Aot -SkipBuild run against a different -Root/-BaselineRoot never reuses it.
$script:AotSourceMarker = '.perfci-source'

function Get-HarnessMissingHint {
    <# Where Resolve-HarnessExe looked, for the "exe not found" messages. #>
    param([string]$TreeRoot, [hashtable]$AppMeta)
    if (Test-AotHarness -AppMeta $AppMeta) {
        $pubExe = Join-Path (Get-HarnessPublishDir -TreeRoot $TreeRoot -AppMeta $AppMeta) ("{0}.exe" -f $AppMeta.AppName)
        return "at $pubExe (published from $TreeRoot). -Aot -SkipBuild only reuses a publish of the same tree and platform into the same -OutDir; drop -SkipBuild to publish"
    }
    return "under $TreeRoot"
}

function Get-HarnessLabel {
    <# Display/JSON label for a harness: "<Key> (NativeAOT)" when it is AOT-published so an
       AOT number can never be mistaken for a JIT one. #>
    param([string]$Key, [hashtable]$AppMeta)
    if (Test-AotHarness -AppMeta $AppMeta) { return "$Key (NativeAOT)" }
    return $Key
}

function Resolve-HarnessExe {
    param([string]$TreeRoot, [hashtable]$AppMeta)
    if (Test-AotHarness -AppMeta $AppMeta) {
        # Only the published NativeAOT exe counts: falling back to a JIT bin\ build would
        # silently report JIT numbers under the NativeAOT label.
        $pubDir = Get-HarnessPublishDir -TreeRoot $TreeRoot -AppMeta $AppMeta
        $pubExe = Join-Path $pubDir ("{0}.exe" -f $AppMeta.AppName)
        $marker = Join-Path $pubDir $script:AotSourceMarker
        if ((Test-Path $pubExe) -and (Test-Path $marker) -and
            ((Get-Content -LiteralPath $marker -Raw).Trim() -eq $TreeRoot)) { return $pubExe }
        return $null
    }
    $projDir = Split-Path (Join-Path $TreeRoot $AppMeta.ProjectRel)
    $binRoot = Join-Path $projDir "bin\$Platform\Release"
    if (-not (Test-Path $binRoot)) { return $null }
    # An -Aot publish also leaves its NativeAOT intermediate (bin\...\<rid>\native\) and
    # publish (bin\...\<rid>\publish\) exes here; neither is a JIT build output. Match
    # below bin\ only, so a checkout under a folder named native/publish still resolves.
    $binFull = (Resolve-Path -LiteralPath $binRoot).ProviderPath
    $candidates = @(Get-ChildItem -Path $binRoot -Recurse -Filter ("{0}.exe" -f $AppMeta.AppName) -ErrorAction SilentlyContinue |
        Where-Object { [IO.Path]::GetRelativePath($binFull, $_.FullName) -notmatch '(^|[\\/])(native|publish)[\\/]' })
    if ($SelfContained) {
        # Prefer the RID-specific (self-contained) output; a stale framework-dependent
        # exe from an earlier build can otherwise win on LastWriteTime and fail to launch.
        $ridDir = Get-HarnessRid
        $rid = @($candidates | Where-Object { $_.FullName -match "\\$ridDir\\" })
        if ($rid.Count) { $candidates = $rid }
    }
    $exe = $candidates | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($exe) { return $exe.FullName }
    return $null
}

function Build-Harness {
    param([string]$TreeRoot, [hashtable]$AppMeta)
    $proj = Join-Path $TreeRoot $AppMeta.ProjectRel
    if (-not (Test-Path $proj)) { throw "Project not found: $proj" }
    Write-Log "build $($AppMeta.AppName)  [$TreeRoot]" 'Cyan'

    # Compare mode only: overlay the harness .csproj from the trusted baseline tree
    # over the PR tree's copy for the duration of the build, then restore it. The
    # harness csproj is fixed test scaffolding — the build recipe for the StocksGrid
    # workload, including the PerfCiSelfContained self-contained knob — NOT the code
    # under measurement. The PR's actual perf change lives in src/Reactor/, which the
    # harness still compiles via its relative ProjectReference into the PR tree, so
    # overlaying only the csproj is fair. This guarantees the self-contained build
    # block is present even for PRs opened before the gate landed (whose tree predates
    # that csproj block), so /perf needs no rebase. The overlay is build-scoped: the
    # original csproj is restored in the finally below, so the checkout is never left
    # modified — important for local compare runs against a developer's own worktree,
    # and it keeps repeated runs deterministic. Never runs in local single-tree mode
    # ($BaselineRoot empty) or when building the baseline itself ($TreeRoot -eq
    # $BaselineRoot).
    # $overlayBackup is set only AFTER the backup file is successfully written, and the
    # overlay itself lives inside the try below. That ordering keeps the "checkout is
    # never left modified" guarantee even if a Copy-Item throws mid-overlay: the finally
    # restores from (and removes) the backup whenever it exists, so a failed trusted copy
    # can't orphan a *.perfci-orig file or leave the PR csproj swapped out.
    $overlayBackup = $null
    try {
        if ($BaselineRoot -and ($TreeRoot -ne $BaselineRoot)) {
            $trusted = Join-Path $BaselineRoot $AppMeta.ProjectRel
            if (Test-Path $trusted) {
                $bak = "$proj.perfci-orig"
                Copy-Item -LiteralPath $proj -Destination $bak -Force
                $overlayBackup = $bak
                Copy-Item -LiteralPath $trusted -Destination $proj -Force
                Write-Log "  overlaid trusted csproj (self-contained knob) from baseline" 'DarkGray'
            } else {
                Write-Log "  trusted csproj not found in baseline ($trusted) — using PR tree copy" 'Yellow'
            }
        }

        $log = Join-Path $OutDir ("build-{0}-{1}.log" -f $AppMeta.AppName, ([IO.Path]::GetFileName($TreeRoot)))
        if (Test-AotHarness -AppMeta $AppMeta) {
            # NativeAOT comes from the harness csproj's own <PublishAot>true</PublishAot>.
            # Never add -p:PublishAot=true here: a global property flows into the
            # netstandard2.0 analyzer ProjectReferences and fails with NETSDK1207.
            $rid = Get-HarnessRid
            $pubDir = Get-HarnessPublishDir -TreeRoot $TreeRoot -AppMeta $AppMeta
            $pubMarker = Join-Path $pubDir $script:AotSourceMarker
            if (Test-Path -LiteralPath $pubMarker) { Remove-Item -LiteralPath $pubMarker -Force }
            Write-Log "  publish (NativeAOT, $rid) -> $pubDir" 'DarkGray'
            $buildArgs = @('publish', $proj, '-c', 'Release', "-p:Platform=$Platform", '-r', $rid,
                '-p:PerfCiSelfContained=true', '-o', $pubDir, '--nologo')
        } else {
            $pubMarker = $null
            $buildArgs = @('build', $proj, '-c', 'Release', "-p:Platform=$Platform", '--nologo')
            if ($SelfContained) { $buildArgs += '-p:PerfCiSelfContained=true' }
        }
        # One Windows App SDK for every harness of the run (main and PR trees alike), so no
        # table compares two runtimes. Empty = the tree's Directory.Build.props default.
        $buildArgs += (Get-HarnessWinAppSdkArgs)
        if ($WindowsAppSDKVersion -or $WinUIVersion) {
            Write-Log "  Windows App SDK override: $((Get-HarnessWinAppSdkArgs) -join ' ')" 'DarkGray'
        }
        # The command line heads the log, so the uploaded artifact shows what was built.
        Set-Content -LiteralPath $log -Value "dotnet $($buildArgs -join ' ')"
        & dotnet @buildArgs 2>&1 | Tee-Object -FilePath $log -Append | Out-Null
        if ($LASTEXITCODE -ne 0) {
            Write-Host (Get-Content $log -Raw) -ForegroundColor DarkRed
            throw "dotnet $($buildArgs[0]) failed for $($AppMeta.AppName) in $TreeRoot (see $log)"
        }
        if ($pubMarker) {
            $null = New-Item -ItemType Directory -Force (Split-Path $pubMarker)
            Set-Content -LiteralPath $pubMarker -Value $TreeRoot -NoNewline
        }
    } finally {
        if ($overlayBackup -and (Test-Path $overlayBackup)) {
            Copy-Item -LiteralPath $overlayBackup -Destination $proj -Force
            Remove-Item -LiteralPath $overlayBackup -Force -ErrorAction SilentlyContinue
            Write-Log "  restored original PR csproj (overlay is build-scoped)" 'DarkGray'
        }
    }
}

function Build-RustHarness {
    <# Build the windows-rs `test_reactor_perf` crate (release) for the Rust column.
       Bounded by -TimeoutSec so a slow/stuck cargo build can never consume the
       whole job or starve the C# comparison (the Rust leg is best-effort). #>
    param([string]$RepoRoot, [int]$TimeoutSec = 1500)
    Write-Log "build Rust test_reactor_perf  [$RepoRoot] (timeout ${TimeoutSec}s)" 'Cyan'
    $log = Join-Path $OutDir 'build-rust.out.log'
    $err = Join-Path $OutDir 'build-rust.err.log'
    $p = Start-Process -FilePath 'cargo' -ArgumentList @('build', '--release', '-p', 'test_reactor_perf') `
        -WorkingDirectory $RepoRoot -PassThru -NoNewWindow `
        -RedirectStandardOutput $log -RedirectStandardError $err
    if (-not $p.WaitForExit($TimeoutSec * 1000)) {
        try { $p.Kill($true) } catch { try { $p.Kill() } catch {} }
        throw "cargo build for test_reactor_perf exceeded ${TimeoutSec}s — aborted"
    }
    if ($p.ExitCode -ne 0) {
        if (Test-Path $err) { Write-Host (Get-Content $err -Raw) -ForegroundColor DarkRed }
        throw "cargo build failed for test_reactor_perf in $RepoRoot (exit=$($p.ExitCode); see $log / $err)"
    }
}

function Resolve-RustExe {
    param([string]$RepoRoot)
    $exe = Join-Path $RepoRoot 'target\release\test_reactor_perf.exe'
    if (Test-Path $exe) { return (Resolve-Path $exe).Path }
    return $null
}

function Get-RustSetupVersions {
    <# The WinAppSDK runtime and WebView2 package versions the pinned windows-rs checkout's
       windows_reactor_setup deploys (RUNTIME_VER / WEBVIEW2_VER in
       crates/libs/reactor-setup/src/lib.rs). Stage-RustRuntime must stage these same versions:
       staging older ones over upstream's deployment would silently run the Rust column on a
       downgraded runtime. Falls back to the versions older pins deployed when the file or a
       constant is missing. #>
    param([string]$RepoRoot)
    # Literal pin shape read by WinAppSDKReferenceGuardTests (never below the central floor).
    $pkg = 'Microsoft.WindowsAppSDK.Runtime'; $ver = '2.6.6-experimental'
    $versions = @{ Runtime = $ver; WebView2 = '1.0.4022.49' }
    $lib = if ($RepoRoot) { [IO.Path]::Combine($RepoRoot, 'crates', 'libs', 'reactor-setup', 'src', 'lib.rs') } else { $null }
    if ($lib -and (Test-Path -LiteralPath $lib)) {
        # Shared with the /perf plan job (Resolve-RustWindowsAppSdkVersions), so the runtime
        # staged here is the one the C# harnesses were built on.
        $parsed = Get-RustSetupVersionsFromText -Text (Get-Content -LiteralPath $lib -Raw)
        if ($parsed.Runtime) { $versions.Runtime = $parsed.Runtime }
        if ($parsed.WebView2) { $versions.WebView2 = $parsed.WebView2 }
    }
    return $versions
}

function Get-HarnessWinAppSdkArgs {
    <# The -p overrides Build-Harness adds to every harness build/publish: one per set
       version (-WindowsAppSDKVersion / -WinUIVersion), none when both are empty (the tree's
       Directory.Build.props default). #>
    $p = @()
    if ($WindowsAppSDKVersion) { $p += "-p:WindowsAppSDKVersion=$WindowsAppSDKVersion" }
    if ($WinUIVersion) { $p += "-p:WindowsAppSDKWinUIVersion=$WinUIVersion" }
    return , $p
}

function Get-CentralWinAppSdkVersions {
    <# The unconditional WindowsAppSDKVersion / WindowsAppSDKWinUIVersion in a tree's
       Directory.Build.props ($null each when unreadable). #>
    param([string]$TreeRoot)
    $out = @{ WindowsAppSDK = $null; WinUI = $null }
    $props = [IO.Path]::Combine($TreeRoot, 'Directory.Build.props')
    if (-not (Test-Path -LiteralPath $props)) { return $out }
    try {
        $doc = [xml](Get-Content -LiteralPath $props -Raw)
        $read = {
            param([string]$Name)
            foreach ($n in @($doc.SelectNodes("//*[local-name()='$Name']"))) {
                $conditional = $false
                for ($a = $n; $a -is [System.Xml.XmlElement]; $a = $a.ParentNode) { if ($a.HasAttribute('Condition')) { $conditional = $true; break } }
                if (-not $conditional) { return $n.InnerText.Trim() }
            }
            $null
        }
        $out.WindowsAppSDK = & $read 'WindowsAppSDKVersion'
        $out.WinUI = & $read 'WindowsAppSDKWinUIVersion'
    } catch { }
    return $out
}

function Get-PerfToolchainContext {
    <# Footer facts for comment.md / result.json context: the .NET SDK and target framework
       that builds the harnesses (queried from the directory Build-Harness invokes dotnet from,
       so its global.json selection matches), the target framework, the effective Windows App
       SDK + WinUI (override, else the PR tree's central values), and, when -RustRepo is set,
       rustc, the windows-rs short SHA and the Windows App SDK actually staged next to the Rust
       exe (from Stage-RustRuntime's verified completion marker; unknown without one). Absent
       facts are left out. #>
    param([string]$TreeRoot, [string]$RustRoot)
    $ctx = @{}
    # Same working directory as Build-Harness's `& dotnet @buildArgs` (no Push-Location).
    try { $v = (& dotnet --version 2>$null | Select-Object -First 1); if ($LASTEXITCODE -eq 0 -and $v) { $ctx.DotNetSdk = ([string]$v).Trim() } } catch { }
    $csproj = Join-Path $TreeRoot $AppRegistry.ReactorOptimized.ProjectRel
    if (Test-Path -LiteralPath $csproj) {
        $m = [regex]::Match((Get-Content -LiteralPath $csproj -Raw), '<TargetFramework>\s*([^<\s]+)\s*</TargetFramework>')
        if ($m.Success) { $ctx.TargetFramework = $m.Groups[1].Value }
    }
    $central = Get-CentralWinAppSdkVersions -TreeRoot $TreeRoot
    $wasdk = if ($WindowsAppSDKVersion) { $WindowsAppSDKVersion } else { $central.WindowsAppSDK }
    $winui = if ($WinUIVersion) { $WinUIVersion } else { $central.WinUI }
    if ($wasdk) { $ctx.WindowsAppSDK = $wasdk }
    if ($winui) { $ctx.WinUI = $winui }
    if ($RustRoot -and (Test-Path -LiteralPath $RustRoot)) {
        try {
            Push-Location -LiteralPath $RustRoot
            try { $rv = (& rustc --version 2>$null | Select-Object -First 1); if ($LASTEXITCODE -eq 0 -and $rv) { $ctx.Rustc = ([string]$rv).Trim() } }
            finally { Pop-Location }
        } catch { }
        try { $sha = (& git -C $RustRoot rev-parse --short=7 HEAD 2>$null | Select-Object -First 1); if ($LASTEXITCODE -eq 0 -and $sha) { $ctx.RustRef = ([string]$sha).Trim() } } catch { }
        # The runtime actually staged (it can differ from what reactor-setup declares when
        # the pinned download failed and a newer cached one was used), never the declared one.
        $rustExe = Resolve-RustExe -RepoRoot $RustRoot
        if ($rustExe) {
            $staged = Get-StagedRustRuntimeVersion -ExeDir (Split-Path $rustExe)
            if ($staged) { $ctx.RustWindowsAppSDK = $staged }
        }
    }
    $global:LASTEXITCODE = 0
    return $ctx
}

function Get-StagedRustRuntimeVersion {
    <# The WinAppSDK runtime version recorded in Stage-RustRuntime's completion marker
       ("runtime=<v>;webview2=<w>") next to the Rust exe, or $null when there is no verified
       stage to read. #>
    param([string]$ExeDir)
    $marker = Join-Path $ExeDir '.perfci-runtime-staged'
    if (-not (Test-Path -LiteralPath $marker)) { return $null }
    $m = [regex]::Match((Get-Content -LiteralPath $marker -Raw), '(?:^|;)runtime=(?<v>[0-9][0-9A-Za-z.-]*)(?:;|$)')
    if ($m.Success) { return $m.Groups['v'].Value }
    return $null
}

function Get-StagedFileMismatch {
    <# Names of -SourceFiles whose copy in -DestDir is missing or differs from the source
       (length, then SHA-256). Stage-RustRuntime gates its completion marker on this, so a
       stale same-name file (another runtime version) never passes for the staged one. #>
    param([AllowEmptyCollection()][System.IO.FileInfo[]]$SourceFiles = @(), [string]$DestDir)
    @(foreach ($f in @($SourceFiles)) {
            $dest = Join-Path $DestDir $f.Name
            if (-not (Test-Path -LiteralPath $dest -PathType Leaf)) { $f.Name; continue }
            if ((Get-Item -LiteralPath $dest).Length -ne $f.Length) { $f.Name; continue }
            if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash) { $f.Name }
        })
}

function Stage-RustRuntime {
    <# Stage the Windows App SDK self-contained runtime DLLs next to the Rust
       test_reactor_perf.exe, with hard verification + loud logging (issue #674).

       The crate's build.rs is patched to windows_reactor_setup::as_self_contained(),
       which embeds an app.manifest that declares the WinAppSDK runtime DLLs as SxS
       <file> entries — so the loader requires those DLLs *next to the exe at process
       start*. as_self_contained() also tries to copy them there during `cargo build`,
       but every download/extract/copy step in the upstream helper swallows its error
       (`let _ = ...` / `.ok()`), so a single transient runner hiccup leaves ZERO DLLs
       staged while the build still "Finishes". The exe then dies at load with
       0xC0000135 (STATUS_DLL_NOT_FOUND) and 0-byte stdout/stderr, and the Rust column
       reads n/a. This re-does the staging explicitly and verifies the result.

       Best-effort: any failure here only leaves the Rust column n/a — the C# legs are
       self-contained independently of this and are unaffected. Mirrors the upstream
       layout: nupkg -> (strip leading dir) -> MSIX\win10-<arch>\...2.msix -> extract
       -> copy the root *.dll / *.pri next to the exe. We copy the full runtime DLL set
       (a superset of the crate's runtime.txt allow-list) so every manifest-referenced
       file is present. The embedded manifest also declares Microsoft.Web.WebView2.Core.dll,
       which ships in the SEPARATE Microsoft.Web.WebView2 package (not the runtime MSIX), so we
       stage it too — mirroring upstream windows_reactor_setup::deploy_webview2. #>
    param([string]$ExeDir, [string]$Platform, [string]$RuntimeVersion = '2.2.0', [string]$WebView2Version = '1.0.4022.49')

    $arch = if ($Platform -match 'arm64') { 'arm64' } else { 'x64' }
    # The marker records the versions it staged, so a stage of other versions (an earlier pin)
    # is restaged rather than trusted.
    $markerValue = "runtime=$RuntimeVersion;webview2=$WebView2Version"
    # Idempotency is gated on a positive completion marker that we write ONLY after a
    # full, verified stage (below) — NOT on the presence of a subset of DLLs. A copy that
    # fails is recorded rather than aborting the stage, so a prior *partial* stage could leave a few
    # runtime DLLs present while others are missing, which still faults the loader at
    # process start; keying the early-return on a DLL subset would wrongly short-circuit
    # that incomplete state and never finish staging. The marker only exists once every
    # manifest-referenced file has been verified next to the exe — and we still re-check the
    # core set when the marker is present, so an external wipe can't leave a stale marker
    # pointing at a now-broken exe.
    $required = @('microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll', 'Microsoft.Web.WebView2.Core.dll')
    $sentinel = 'microsoft.ui.xaml.dll'
    $marker = Join-Path $ExeDir '.perfci-runtime-staged'
    if ((Test-Path $marker) -and ((Get-Content -LiteralPath $marker -Raw -ErrorAction SilentlyContinue) -ne $markerValue)) {
        Write-Log "  Rust runtime staged for other versions — re-staging $markerValue" 'Yellow'
        Remove-Item $marker -Force -ErrorAction SilentlyContinue
    }
    if (Test-Path $marker) {
        if (-not ($required | Where-Object { -not (Test-Path (Join-Path $ExeDir $_)) })) {
            Write-Log "  Rust runtime already staged next to exe (completion marker present)" 'DarkGray'
            return
        }
        # Marker survived but a core DLL was removed (external cleanup / partial dir wipe):
        # the marker is stale and must not short-circuit into a broken exe — drop it and
        # fall through to a full restage.
        Write-Log "  stale Rust runtime marker (core DLL missing) — re-staging" 'Yellow'
        Remove-Item $marker -Force -ErrorAction SilentlyContinue
    }

    try {
        $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
        if (-not (Test-Path $tar)) { Write-Log "  System32\tar.exe not found — cannot stage Rust runtime (#674)" 'Yellow'; return }
        $base = if ($env:LOCALAPPDATA) { $env:LOCALAPPDATA } else { $env:TEMP }
        $cache = Join-Path $base 'windows-reactor-setup\temp'

        # 1. Locate the runtime nupkg: the pinned version ($pkg.$ver.nupkg) from the cache, else
        #    downloaded, so runs measure exactly the runtime upstream deploys. Only if that
        #    download fails, fall back to a newer cached version of the same major (the highest
        #    *version*, never the largest file) and log it loudly; the completion marker then
        #    records that version, so the next run retries the pinned one rather than trusting it.
        $pkg = 'Microsoft.WindowsAppSDK.Runtime'; $ver = $RuntimeVersion
        $nupkg = $null
        $pinned = Join-Path $cache "$pkg.$ver.nupkg"
        if ((Test-Path $pinned) -and (Get-Item $pinned).Length -lt 1MB) { Remove-Item $pinned -Force -ErrorAction SilentlyContinue }
        if (-not (Test-Path $pinned)) {
            $null = New-Item -ItemType Directory -Force -Path $cache -ErrorAction SilentlyContinue
            $url = "https://www.nuget.org/api/v2/package/$pkg/$ver"
            Write-Log "  staging WinAppSDK runtime for Rust harness: downloading $pkg $ver" 'DarkGray'
            $curl = Join-Path $env:SystemRoot 'System32\curl.exe'
            try {
                if (Test-Path $curl) { & $curl -s -L -o $pinned $url }
                else { Invoke-WebRequest -Uri $url -OutFile $pinned }
            } catch { }
            if ((Test-Path $pinned) -and (Get-Item $pinned).Length -lt 1MB) { Remove-Item $pinned -Force -ErrorAction SilentlyContinue }
        }
        if (Test-Path $pinned) {
            $nupkg = $pinned
        } elseif (Test-Path $cache) {
            # Only a version that can load what this build produces: 2.x services in place, so
            # a cached version BELOW the pin (and any other major) cannot satisfy an app built
            # against $ver and would fail at runtime with 0xC0000135.
            $minVer = [version]$ver
            $nupkg = Get-ChildItem $cache -Filter "$pkg.*.nupkg" -File -ErrorAction SilentlyContinue |
                ForEach-Object {
                    $p = [version]'0.0'
                    $ok = [version]::TryParse($_.BaseName.Substring($pkg.Length + 1), [ref]$p)
                    if ($ok) { [pscustomobject]@{ File = $_.FullName; Ver = $p } }
                } |
                Where-Object { $_.Ver.Major -eq $minVer.Major -and $_.Ver -ge $minVer } |
                Sort-Object Ver -Descending |
                Select-Object -First 1 -ExpandProperty File
            if ($nupkg) { Write-Log "  WinAppSDK runtime $ver unavailable — staging cached $([IO.Path]::GetFileNameWithoutExtension($nupkg)) instead; Rust numbers may not match the pinned runtime" 'Yellow' }
        }
        if ($nupkg) {
            $stagedRuntime = [IO.Path]::GetFileNameWithoutExtension($nupkg).Substring($pkg.Length + 1)
            $markerValue = "runtime=$stagedRuntime;webview2=$WebView2Version"
        }
        if (-not $nupkg -or -not (Test-Path $nupkg) -or (Get-Item $nupkg).Length -lt 1MB) {
            # A truncated/partial nupkg (failed download or corrupt cache entry) would be
            # preferred again next run via the pinned-cache fast path above, permanently
            # poisoning the cache and pinning the Rust leg at n/a. Evict it so the next
            # invocation re-downloads (or falls back to another cached version) instead of
            # looping on a bad artifact — the top of the same self-healing chain applied to
            # $msix and $msixOut below.
            if ($nupkg -and (Test-Path $nupkg)) { Remove-Item $nupkg -Force -ErrorAction SilentlyContinue }
            Write-Log "  WinAppSDK runtime nupkg unavailable — Rust column may read n/a (#674)" 'Yellow'
            return
        }

        # 2. Extract the nupkg (strip the leading 'tools/'-style component, matching upstream)
        #    so the MSIX lands at MSIX\win10-<arch>\... Key the extract dir by the selected
        #    nupkg name (version) so a different version selected later cannot reuse a stale
        #    cross-version MSIX payload from a stable path.
        $extract = Join-Path $cache ("perfci-runtime-extract-" + [IO.Path]::GetFileNameWithoutExtension($nupkg))
        $msixDir = Join-Path $extract "MSIX\win10-$arch"
        # Resolve the per-arch framework MSIX. 2.x ships Microsoft.WindowsAppRuntime.2.msix
        # (the '2' is the stable WinAppSDK API-contract major, identical across 2.2.0/2.10/…),
        # so that exact name is the fast path. The glob below is a safety net for a payload
        # whose framework MSIX is numbered differently (…\Microsoft.WindowsAppRuntime.N.msix);
        # the cache fallback above is now constrained to the SAME major at or above $ver, so a
        # cross-major payload should no longer reach here — the glob exists so an unexpected
        # layout still stages a valid runtime instead of failing outright.
        # The glob is scoped to the 'Microsoft.WindowsAppRuntime.<major>.msix' shape (no embedded
        # dot after the stem) so it can't pick an unrelated package (DDLM/Singleton) that lacks
        # the runtime DLLs.
        $resolveMsix = {
            $exact = Join-Path $msixDir 'Microsoft.WindowsAppRuntime.2.msix'
            if (Test-Path $exact) { return $exact }
            Get-ChildItem -Path $msixDir -Filter 'Microsoft.WindowsAppRuntime.*.msix' -File -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -match '^Microsoft\.WindowsAppRuntime\.\d+\.msix$' } |
                Select-Object -First 1 -ExpandProperty FullName
        }
        $msix = & $resolveMsix
        if (-not $msix) {
            $null = New-Item -ItemType Directory -Force -Path $extract -ErrorAction SilentlyContinue
            & $tar -xf $nupkg -C $extract --strip-components=1
            $msix = & $resolveMsix
        }
        if (-not $msix -or -not (Test-Path $msix)) {
            Write-Log "  runtime MSIX not found after extract ($msixDir) — Rust column may read n/a (#674)" 'Yellow'
            return
        }

        # 3. Extract the per-arch MSIX (its root holds the runtime DLLs + .pri). We only
        #    reach here when the completion marker is absent, so the cached scratch dir is
        #    untrusted: clear any prior (possibly partial) payload and re-extract fresh, then
        #    require BOTH a clean tar exit and the sentinel before trusting $msixOut as the
        #    completeness source below — a partial/stale extraction must never feed the
        #    verification and write the marker from an incomplete payload.
        $msixOut = Join-Path $extract ".msix_extract-$arch"
        if (Test-Path $msixOut) { Remove-Item $msixOut -Recurse -Force -ErrorAction SilentlyContinue }
        $null = New-Item -ItemType Directory -Force -Path $msixOut -ErrorAction SilentlyContinue
        & $tar -xf $msix -C $msixOut
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path (Join-Path $msixOut $sentinel))) {
            # The MSIX itself is corrupt/partial (a truncated nupkg extract can yield a bad
            # .msix that tar -xf still "produces"). Evict the cached $msix so the next call's
            # step 2 — which skips re-extract while $msix exists — is forced to re-extract a
            # fresh MSIX from the nupkg instead of looping forever on the poisoned cache.
            Remove-Item $msix -Force -ErrorAction SilentlyContinue
            Write-Log "  runtime MSIX extraction failed/incomplete — Rust column may read n/a (#674)" 'Yellow'
            return
        }

        # 4. Copy the runtime DLLs + resource indices next to the exe. A failed copy is
        #    recorded, not just skipped: an older same-name DLL already next to the exe (an
        #    earlier stage of another version, or upstream's own deployment) would otherwise
        #    survive and still pass for this version.
        $staged = 0
        $copyFailed = @()
        $srcFiles = @(Get-ChildItem $msixOut -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.dll', '.pri' })
        foreach ($f in $srcFiles) {
            try { Copy-Item -LiteralPath $f.FullName -Destination $ExeDir -Force -ErrorAction Stop; $staged++ }
            catch { $copyFailed += $f.Name }
        }

        # 5. Stage the WebView2 Core DLL (issue #674). The embedded app.manifest declares
        #    Microsoft.Web.WebView2.Core.dll as a load-time SxS <file>, but unlike the other
        #    16 manifest files it does NOT ship in the WinAppSDK runtime MSIX — it lives in the
        #    SEPARATE Microsoft.Web.WebView2 package. The runtime copy above can never produce
        #    it, so the loader faults with 0xC0000135 at process start. Mirror upstream
        #    windows_reactor_setup::deploy_webview2 (reactor-setup/src/lib.rs @ the commit
        #    pinned in rust-ref.txt): stage Microsoft.Web.WebView2 <ver> and copy its
        #    win-<arch>/native_uap/Microsoft.Web.WebView2.Core.dll next to the exe, reusing the
        #    same shared windows-reactor-setup cache + self-healing (evict truncated nupkg /
        #    partial extract) as the runtime above.
        $wpkg = 'Microsoft.Web.WebView2'; $wver = $WebView2Version; $wdll = 'Microsoft.Web.WebView2.Core.dll'
        # A Core DLL already next to the exe may be another version (upstream's deployment or an
        # earlier stage), so only this run's successful copy lets the marker claim $wver.
        $webView2Staged = $false
        $wnupkg = Join-Path $cache "$wpkg.$wver.nupkg"
        if ((Test-Path $wnupkg) -and (Get-Item $wnupkg).Length -lt 1MB) {
            Remove-Item $wnupkg -Force -ErrorAction SilentlyContinue
        }
        if (-not (Test-Path $wnupkg)) {
            $wurl = "https://www.nuget.org/api/v2/package/$wpkg/$wver"
            $wcurl = Join-Path $env:SystemRoot 'System32\curl.exe'
            Write-Log "  staging WebView2 Core DLL for Rust harness: downloading $wpkg $wver" 'DarkGray'
            if (Test-Path $wcurl) { & $wcurl -s -L -o $wnupkg $wurl }
            else { Invoke-WebRequest -Uri $wurl -OutFile $wnupkg }
        }
        if ((Test-Path $wnupkg) -and (Get-Item $wnupkg).Length -ge 1MB) {
            $wextract = Join-Path $cache "$wpkg-$wver"
            $wsrc = Join-Path $wextract "win-$arch\native_uap\$wdll"
            $wok = $true
            if (-not (Test-Path $wsrc)) {
                # Clear any prior partial extract, then re-extract fresh (strip the leading
                # package dir, matching upstream stage_pkg's --strip-components=1).
                if (Test-Path $wextract) { Remove-Item $wextract -Recurse -Force -ErrorAction SilentlyContinue }
                $null = New-Item -ItemType Directory -Force -Path $wextract -ErrorAction SilentlyContinue
                & $tar -xf $wnupkg -C $wextract --strip-components=1
                # A truncated nupkg that still cleared the coarse 1MB gate can make tar emit a
                # partial/corrupt Core.dll that Test-Path alone would accept. Mirror the
                # runtime-MSIX guard above: require a clean tar exit before trusting the extract.
                if ($LASTEXITCODE -ne 0) { $wok = $false }
            }
            if ($wok -and (Test-Path $wsrc)) {
                try { Copy-Item -LiteralPath $wsrc -Destination $ExeDir -Force; $staged++; $webView2Staged = $true } catch {}
            } else {
                # Either tar failed on a truncated-but->1MB nupkg (partial/corrupt extract) or the
                # package extracted cleanly but genuinely lacks the DLL. Either way evict the nupkg
                # AND clear the partial extract so the next run re-downloads a fresh copy instead of
                # staging a broken Core.dll and writing the completion marker over it — but log the
                # two causes distinctly so a tar failure isn't misread as a missing-from-package.
                Remove-Item $wnupkg -Force -ErrorAction SilentlyContinue
                Remove-Item $wextract -Recurse -Force -ErrorAction SilentlyContinue
                $wwhy = if (-not $wok) { 'extract failed (tar exit nonzero)' } else { 'DLL absent from package' }
                Write-Log "  WebView2 Core DLL not staged ($wwhy) — Rust column may read n/a (#674)" 'Yellow'
            }
        } else {
            if (Test-Path $wnupkg) { Remove-Item $wnupkg -Force -ErrorAction SilentlyContinue }
            Write-Log "  WebView2 package unavailable — Rust column may read n/a (#674)" 'Yellow'
        }

        # Verify completeness against the actual MSIX payload for this package version (not
        # just one sentinel): every runtime file (.dll AND .pri) from the MSIX root must have
        # been copied in THIS run and must now match its source next to the exe (length +
        # SHA-256), and the required core DLL set must be present. A swallowed copy failure,
        # or a stale same-name file from another version, blocks the completion marker the
        # same way a WebView2 Core DLL not copied in this run ($webView2Staged) does.
        $notCopied = @(@($copyFailed) + @(Get-StagedFileMismatch -SourceFiles $srcFiles -DestDir $ExeDir) | Where-Object { $_ } | Select-Object -Unique)
        $coreMissing = @($required | Where-Object { -not (Test-Path (Join-Path $ExeDir $_)) })
        if (-not $webView2Staged) { $coreMissing = @(@($coreMissing) + $wdll | Select-Object -Unique) }
        if ($srcFiles.Count -gt 0 -and $notCopied.Count -eq 0 -and $coreMissing.Count -eq 0) {
            # Completion marker: written only now that staging is fully verified, so a later
            # call can trust it and skip re-staging (a partial stage never reaches here).
            Set-Content -LiteralPath $marker -Value $markerValue -NoNewline -ErrorAction SilentlyContinue
            Write-Log "  staged $staged self-contained file(s) next to test_reactor_perf.exe (WinAppSDK runtime $stagedRuntime + WebView2 Core $WebView2Version)" 'Green'
        } else {
            # List exactly what's wrong — MSIX payload files whose copy failed or that don't
            # match their source, plus any required core / SxS file (e.g. the WebView2 Core
            # DLL) — so a partial stage is diagnosable from the log.
            $missing = @(@($notCopied) + @($coreMissing) | Where-Object { $_ } | Select-Object -Unique)
            if ($srcFiles.Count -eq 0) { $missing = @('the MSIX payload has no .dll/.pri files') + $missing }
            $failedPart = if ($copyFailed.Count) { "copy failed: $($copyFailed -join ', '); " } else { '' }
            Write-Log "  runtime staging incomplete (copied $staged; ${failedPart}missing or not matching the payload: $($missing -join ', ')) — Rust column may read n/a (#674)" 'Yellow'
        }
    } catch {
        Write-Log "  Rust runtime staging failed ($($_.Exception.Message)) — Rust column may read n/a (#674)" 'Yellow'
    }
}

function Install-RustHarnessRuntime {
    <# Stage the runtime the pinned checkout's windows_reactor_setup deploys next to its
       test_reactor_perf.exe. Shared by the Rust column (Invoke-RustLeg), the light-UI leg and
       -RustSmoke, so a smoke run validates exactly what /perf runs. #>
    param([string]$RepoRoot, [string]$Exe)
    $setup = Get-RustSetupVersions -RepoRoot $RepoRoot
    Stage-RustRuntime -ExeDir (Split-Path $Exe) -Platform $Platform -RuntimeVersion $setup.Runtime -WebView2Version $setup.WebView2
}

function Get-RustHarnessExe {
    <# Build (once per script run) and stage the windows-rs `test_reactor_perf` exe that both
       the cross-framework StocksGrid column and the light-UI leg run. Best-effort: logs a
       warning and returns $null when -RustRepo is unset or the build fails. #>
    if (-not $RustRepo) { return $null }
    if ($script:RustExeResolved) { return $script:RustExe }
    $script:RustExeResolved = $true
    $script:RustExe = $null
    if (-not (Test-Path $RustRepo)) { Write-Log "RustRepo '$RustRepo' not found — Rust column n/a" 'Yellow'; return $null }
    try {
        if (-not $SkipBuild) { Build-RustHarness -RepoRoot $RustRepo }
        $rustExe = Resolve-RustExe -RepoRoot $RustRepo
        if (-not $rustExe) { Write-Log "test_reactor_perf.exe not found after build — Rust column n/a" 'Yellow'; return $null }
        Install-RustHarnessRuntime -RepoRoot $RustRepo -Exe $rustExe
        $script:RustExe = $rustExe
    } catch {
        Write-Log "Rust harness build failed ($($_.Exception.Message)) — Rust column n/a" 'Yellow'
    }
    return $script:RustExe
}
$script:RustExeResolved = $false
$script:RustExe = $null

function Invoke-RustLeg {
    <# Build + run the windows-rs `test_reactor_perf` crate for the Rust column.
       Best-effort: any failure logs a warning and yields $null (column reads n/a). #>
    if (-not $RustRepo) { return $null }
    try {
        $rustExe = Get-RustHarnessExe
        if (-not $rustExe) { return $null }
        Write-Log "Rust windows-reactor (test_reactor_perf)" 'Green'
        # The Rust port writes StressPerf.Reactor.report.txt next to its exe and has
        # no --json mode, so run with -NoJson and read the report.
        $rustRuns = Measure-Sequential -Exe $rustExe -AppMeta @{ AppName = 'StressPerf.Reactor' } -Tag 'rust' -NoJson -RepCount $RefReps -WarmupCount $RefWarmup
        if ($rustRuns.Count) { return Measure-PerfRuns -Runs $rustRuns }
        Write-Log "Rust harness produced no metrics — Rust column n/a" 'Yellow'
        return $null
    } catch {
        Write-Log "Rust leg failed ($($_.Exception.Message)) — Rust column n/a" 'Yellow'
        return $null
    }
}

function Invoke-RustSmoke {
    <# -RustSmoke: one Rust run through the cross-framework leg's own build, staging and run
       code, checked against the fields the Rust column shows. Writes rust-smoke.json to
       -OutDir and returns the exit code (0 = usable). `stage` names the step that failed. #>
    $result = [ordered]@{
        ok = $false; stage = 'setup'; error = $null; missing = @(); metrics = $null; exitCode = $null
        percent = $Percent; duration = $Duration; logTail = $null
    }
    $logTail = {
        param([string]$Path)
        if ($Path -and (Test-Path -LiteralPath $Path)) { (@(Get-Content -LiteralPath $Path -Tail 40) -join "`n").Trim() }
    }
    try {
        if (-not $RustRepo -or -not (Test-Path -LiteralPath $RustRepo)) { throw "-RustSmoke needs -RustRepo pointing at a windows-rs checkout (got '$RustRepo')." }
        $result.stage = 'build'
        if (-not $SkipBuild) {
            try { Build-RustHarness -RepoRoot $RustRepo }
            catch { $result.logTail = & $logTail (Join-Path $OutDir 'build-rust.err.log'); throw }
        }
        $exe = Resolve-RustExe -RepoRoot $RustRepo
        if (-not $exe) { throw 'test_reactor_perf.exe not found after the build.' }
        $result.stage = 'stage'
        Install-RustHarnessRuntime -RepoRoot $RustRepo -Exe $exe
        $result.stage = 'run'
        Write-Log "Rust smoke run (test_reactor_perf)" 'Green'
        $m = Invoke-OneRun -Exe $exe -AppMeta @{ AppName = 'StressPerf.Reactor' } -Index 1 -Tag 'rust-smoke' -NoJson
        $result.missing = @(Get-PerfRustSmokeMissing -Metrics $m)
        if ($m) {
            $result.metrics = [ordered]@{
                TotalRenders = $m.TotalRenders; DurationSeconds = $m.DurationSeconds; RendersPerSec = $m.RendersPerSec
                AvgReconcileMs = $m.AvgReconcileMs; AvgDiffMs = $m.AvgDiffMs; AvgMemoryMB = $m.AvgMemoryMB
            }
        }
        $stderrLog = Get-HarnessRunLog -AppName 'StressPerf.Reactor' -Tag 'rust-smoke' -Index 1 -Stream 'err'
        if ($result.missing.Count -gt 0) {
            $result.stage = 'report'
            $result.logTail = & $logTail $stderrLog
            throw "The run's report is missing $($result.missing -join ', ')."
        }
        # The report alone isn't enough: the run must also end on its own, with exit code 0.
        $timedOut = [bool]($m.PSObject.Properties['TimedOut'] -and $m.TimedOut)
        $exitCode = if ($m.PSObject.Properties['ExitCode']) { $m.ExitCode } else { $null }
        $result.exitCode = $exitCode
        if ($timedOut -or $exitCode -ne 0) {
            $result.stage = 'run'
            $result.logTail = & $logTail $stderrLog
            if ($timedOut) { throw 'The run wrote its report but did not exit in time, so it was killed.' }
            throw ('The run wrote its report but exited with code {0} (0x{1:X8}).' -f $exitCode, [int]$exitCode)
        }
        $result.stage = 'done'
        $result.ok = $true
        Write-Log "Rust smoke run OK: every Rust column field is present" 'Green'
    } catch {
        $result.error = $_.Exception.Message
        Write-Log "Rust smoke run failed at '$($result.stage)': $($result.error)" 'Red'
    }
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $OutDir 'rust-smoke.json') -Encoding UTF8
    if ($result.ok) { return 0 }
    return 1
}

function Get-HarnessRunLog {
    <# Path of one harness run's redirected stdout ('out') or stderr ('err') log. #>
    param([string]$AppName, [string]$Tag, [int]$Index, [ValidateSet('out', 'err')][string]$Stream)
    Join-Path $OutDir ("run-{0}-{1}-{2}.{3}.log" -f $AppName, $Tag, $Index, $Stream)
}

function Invoke-OneRun {
    <# Run the harness once; return a metric object (Read-HarnessMetrics) or $null. #>
    param([string]$Exe, [hashtable]$AppMeta, [int]$Index, [string]$Tag, [switch]$NoJson, [double]$RunPercent = $Percent)

    $exeDir = Split-Path $Exe
    foreach ($ext in 'metrics.json', 'report.txt', 'samples.csv') {
        $p = Join-Path $exeDir ("{0}.{1}" -f $AppMeta.AppName, $ext)
        if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue }
    }

    $stdout = Get-HarnessRunLog -AppName $AppMeta.AppName -Tag $Tag -Index $Index -Stream 'out'
    $stderr = Get-HarnessRunLog -AppName $AppMeta.AppName -Tag $Tag -Index $Index -Stream 'err'
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    # The Rust port has no --json mode; it always writes report.txt. C# harnesses get --json.
    $harnessArgs = @('--headless', '--percent', $RunPercent.ToString($inv), '--duration', $Duration.ToString($inv))
    if (-not $NoJson) { $harnessArgs += '--json' }
    $timeoutSec = $Duration + 90

    Write-Log ("  run [{0} #{1}] {2} --percent {3} --duration {4}" -f $Tag, $Index, $AppMeta.AppName, $RunPercent, $Duration)
    $proc = Start-Process -FilePath $Exe -ArgumentList $harnessArgs -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden
    try {
        $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::High
        if ($PinAffinity) { $proc.ProcessorAffinity = [IntPtr]([int64]1 -shl (($Index - 1) % [Environment]::ProcessorCount)) }
    } catch {}

    $timedOut = -not $proc.WaitForExit($timeoutSec * 1000)
    if ($timedOut) {
        Write-Log "  TIMEOUT after ${timeoutSec}s — killing $($AppMeta.AppName)" 'Yellow'
        try { $proc.Kill($true) } catch { try { $proc.Kill() } catch {} }
        Start-Sleep -Seconds 2
    }

    $metrics = Read-HarnessMetrics -Directory $exeDir -AppName $AppMeta.AppName
    if ($metrics.Source -eq 'none') {
        Write-Log "  no metrics for $($AppMeta.AppName) run #$Index (exit=$($proc.ExitCode)). stderr tail:" 'Yellow'
        if (Test-Path $stderr) { Get-Content $stderr -Tail 8 | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkYellow } }
        return $null
    }
    # How the process ended, for -RustSmoke (a complete report from a run that then crashed
    # or hung is not a healthy harness). The measurement legs ignore these.
    $metrics | Add-Member -NotePropertyName ExitCode -NotePropertyValue $(if ($timedOut) { $null } else { $proc.ExitCode }) -Force
    $metrics | Add-Member -NotePropertyName TimedOut -NotePropertyValue $timedOut -Force
    Write-Log ("  -> renders/sec={0}  reconcile={1}  diff={2}  mem={3}  ({4})" -f `
        (Format-PerfNumber $metrics.RendersPerSec 2), (Format-PerfNumber $metrics.AvgReconcileMs 1), `
        (Format-PerfNumber $metrics.AvgDiffMs 1), (Format-PerfNumber $metrics.AvgMemoryMB 1), $metrics.Source) 'DarkGray'
    return $metrics
}

function Get-LightUiReportPath {
    <# Where an exe writes its light-UI report: the Rust port's TaskViewer/Contexts.Reactor
       names, or StressPerf.LightUi.<workload>.report.txt for the C# port. #>
    param([string]$Exe, [ValidateSet('tasks', 'contexts')][string]$Workload, [switch]$Rust)
    $name = if ($Rust) { if ($Workload -eq 'tasks') { 'TaskViewer.Reactor.report.txt' } else { 'Contexts.Reactor.report.txt' } }
            else { "StressPerf.LightUi.$Workload.report.txt" }
    return Join-Path (Split-Path $Exe) $name
}

function Invoke-LightUiRun {
    <# Run one light-UI workload once and return its parsed report (Read-LightUiReport) or
       $null. The window stays visible (Normal), as the Rust port's readme asks: ItemsRepeater
       realization and Rendering callbacks follow the window's visibility. #>
    param([string]$Exe, [ValidateSet('tasks', 'contexts')][string]$Workload, [string[]]$WorkloadArgs, [string]$Tag, [int]$Index, [switch]$Rust, [int]$TimeoutSec = 180)
    $report = Get-LightUiReportPath -Exe $Exe -Workload $Workload -Rust:$Rust
    $errFile = Join-Path (Split-Path $Exe) "StressPerf.LightUi.$Workload.error.txt"
    foreach ($p in @($report, $errFile)) { if (Test-Path $p) { Remove-Item $p -Force -ErrorAction SilentlyContinue } }
    $stdout = Join-Path $OutDir ("light-{0}-{1}-{2}.out.log" -f $Workload, $Tag, $Index)
    $stderr = Join-Path $OutDir ("light-{0}-{1}-{2}.err.log" -f $Workload, $Tag, $Index)
    Write-Log ("  run [{0} #{1}] {2} {3}" -f $Tag, $Index, (Split-Path $Exe -Leaf), ($WorkloadArgs -join ' '))
    $proc = Start-Process -FilePath $Exe -ArgumentList $WorkloadArgs -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Normal
    try {
        # High priority, but never the -PinAffinity single core: these time UI-thread latency,
        # and one core would make the UI thread contend with the compositor and .NET's GC
        # thread (Rust has none), skewing the cross-framework read. Invoke-MicroRun skips it too.
        $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::High
    } catch {}
    $timedOut = $false
    if (-not $proc.WaitForExit($TimeoutSec * 1000)) {
        Write-Log "  TIMEOUT after ${TimeoutSec}s — killing $(Split-Path $Exe -Leaf)" 'Yellow'
        try { $proc.Kill($true) } catch { try { $proc.Kill() } catch {} }
        Start-Sleep -Seconds 2
        $timedOut = $true
    }
    # Both ports write the report before they shut down, so a crash or hang on the way out
    # can leave a complete report behind: only a clean, in-time exit counts as a run.
    $parsed = if (-not $timedOut -and $proc.ExitCode -eq 0) { Read-LightUiReport -Path $report -Workload $Workload } else { $null }
    if ($null -eq $parsed) {
        $why = if ($timedOut) { 'timed out' } elseif ($proc.ExitCode -ne 0) { "exit=$($proc.ExitCode)" } else { 'no parseable report' }
        Write-Log "  light-UI run failed for [$Tag #$Index] $Workload ($why)" 'Yellow'
        foreach ($p in @($errFile, $stderr)) {
            if (Test-Path $p) { Get-Content $p -Tail 8 | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkYellow } }
        }
        return $null
    }
    $first = $parsed.Rows[0]
    Write-Log ("  -> {0} median {1} ms, {2} B" -f $first.Action, (Format-PerfNumber $first.MedianMs 3), (Format-PerfNumber $first.MeanBytes 0)) 'DarkGray'
    return $parsed
}

function Invoke-LightUiLeg {
    <# The light-UI cross-framework leg: StressPerf.LightUi from `main` and the PR, plus the
       Rust port's light workloads, interleaved round by round on this runner. $LaunchRun is a
       (Side 'main'|'pr'|'rust', Workload, WorkloadArgs, Round) -> parsed-report-or-$null
       scriptblock, so the round loop is testable without the exes; a side whose launch throws
       counts as a failed run. main[i] and PR[i] feed a paired CI, so a one-sided failure drops
       both; if no pair survives, the PR runs still fill the PR column and main reads n/a.
       Returns the result.json `lightUi` object, or $null when the PR produced nothing. #>
    param(
        [Parameter(Mandatory)][scriptblock]$LaunchRun,
        [bool]$HasMain, [bool]$HasRust,
        [AllowNull()][string]$MainNote,
        [int]$RepCount = $LightReps, [int]$WarmupCount = $LightWarmup
    )
    $workloads = [ordered]@{
        tasks    = @('--workload', 'tasks', '--count', '1000', '--cycles', '20')
        contexts = @('--workload', 'contexts', '--count', '1000', '--contexts', '16', '--provider-depth', '8', '--cycles', '50')
    }
    $result = [ordered]@{
        tasksArgs = ($workloads.tasks -join ' '); contextsArgs = ($workloads.contexts -join ' ')
        reps = $RepCount; warmup = $WarmupCount; mainNote = $MainNote
    }
    $launch = {
        param($side, $w, $round)
        try { & $LaunchRun $side $w $workloads[$w] $round }
        catch { Write-Log ("  light-UI {0} {1} round #{2} launch threw ({3}) — counted as failed" -f $side, $w, $round, $_) 'Yellow'; $null }
    }
    $mainFailed = @(); $unpaired = @()
    foreach ($w in $workloads.Keys) {
        $mainRuns = @(); $prRuns = @(); $prAll = @(); $mainAll = @(); $rustRuns = @()
        Write-Log "interleaving light-UI $w (main=$HasMain Rust=$HasRust; $WarmupCount warmup + $RepCount measured)" 'Green'
        for ($i = 1; $i -le ($WarmupCount + $RepCount); $i++) {
            # Alternate which side goes first (ABBA): running main first every round biased an
            # identical-code A/A check by 4-10% on several actions, enough to flag noise.
            if ($i % 2 -eq 0) {
                $pm = & $launch 'pr' $w $i
                $mm = if ($HasMain) { & $launch 'main' $w $i } else { $null }
            } else {
                $mm = if ($HasMain) { & $launch 'main' $w $i } else { $null }
                $pm = & $launch 'pr' $w $i
            }
            $rm = if ($HasRust) { & $launch 'rust' $w $i } else { $null }
            if ($i -le $WarmupCount) { Write-Log "  (light-UI warmup round #$i discarded)" 'DarkGray'; continue }
            if ($pm) { $prAll += $pm }
            if ($mm) { $mainAll += $mm }
            if ($rm) { $rustRuns += $rm }
            if ($mm -and $pm) { $mainRuns += $mm; $prRuns += $pm }
            elseif ($HasMain -and ($mm -or $pm)) { Write-Log "  light-UI $w round #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped from the paired CI" 'Yellow' }
        }
        if ($mainRuns.Count -eq 0) {
            # No pair survived: keep the PR's own runs rather than losing its column too.
            $prRuns = $prAll
            if ($HasMain -and $prAll.Count) { if ($mainAll.Count) { $unpaired += $w } else { $mainFailed += $w } }
        }
        $result[$w] = [ordered]@{
            rust = $(if ($rustRuns.Count) { Measure-LightUiRuns -Runs $rustRuns -Workload $w } else { $null })
            main = $(if ($mainRuns.Count) { Measure-LightUiRuns -Runs $mainRuns -Workload $w } else { $null })
            pr   = $(if ($prRuns.Count) { Measure-LightUiRuns -Runs $prRuns -Workload $w } else { $null })
        }
    }
    $notes = @()
    if ($mainFailed.Count) { $notes += "Every ``main`` run of the $($mainFailed -join ' and ') workload failed on this runner, so the Reactor ``main`` column reads n/a there and there is no Δ." }
    if ($unpaired.Count) { $notes += "No round of the $($unpaired -join ' and ') workload had both a ``main`` and a PR result, so the Reactor ``main`` column reads n/a there and there is no Δ." }
    if ($notes.Count -and -not $result.mainNote) { $result.mainNote = $notes -join ' ' }
    if ($null -eq $result.tasks.pr -and $null -eq $result.contexts.pr) { return $null }
    # Same shape as a result.json round trip, so the single-run and merged comments match.
    return ($result | ConvertTo-Json -Depth 10 | ConvertFrom-Json)
}
function Measure-Sequential {
    # RepCount/WarmupCount default to the script-level paired-A/B budget but are
    # overridable so the reference-only legs (vanilla WinUI3, Rust) can run a small
    # fixed number of reps — they contribute a single reference absolute, not a
    # paired CI, so spending the full -Reps on them is wasted runner time.
    param(
        [string]$Exe, [hashtable]$AppMeta, [string]$Tag, [switch]$NoJson,
        [int]$RepCount = $Reps, [int]$WarmupCount = $Warmup
    )
    $runs = @()
    for ($i = 1; $i -le ($WarmupCount + $RepCount); $i++) {
        $m = Invoke-OneRun -Exe $Exe -AppMeta $AppMeta -Index $i -Tag $Tag -NoJson:$NoJson
        if ($i -le $WarmupCount) { Write-Log "  (warmup #$i discarded)" 'DarkGray'; continue }
        if ($m) { $runs += $m }
    }
    return , $runs
}

function Invoke-MicroRun {
    <# Run PerfBench.ControlModel once for the production Reactor variant and return the
       results .jsonl path (or $null if it produced nothing). The measured region inside
       BenchRunner is bracketed by per-thread alloc + GC counters, so unlike the macro
       StressPerf legs this is ns-resolution and free of WinUI render / working-set
       dilution. This is the single-launch primitive: Invoke-MicroInterleaved drives it
       once per round per side with -RepCount 1 so each round is a FRESH process, which
       randomizes the process-to-process timing offset (ASLR/layout/scheduling) into the
       paired variance instead of biasing every rep one direction. That per-rep interleave
       is what lets the ns/op paired CI be trusted (see PerfLib Get-PerfMicroRowStatus);
       allocated bytes/op was already deterministic and flagged. No single-core pin: the
       within-process reps are GC-bracketed + warmed, and pinning would only contend the
       app's dispatcher/render threads. #>
    param([string]$Exe, [string]$Tag, [int]$RepCount, [int]$IterCount, [int]$TimeoutSec = 600)

    $outJson = Join-Path $OutDir ("micro-{0}.jsonl" -f $Tag)
    if (Test-Path $outJson) { Remove-Item $outJson -Force -ErrorAction SilentlyContinue }
    $stdout = Join-Path $OutDir ("micro-{0}.out.log" -f $Tag)
    $stderr = Join-Path $OutDir ("micro-{0}.err.log" -f $Tag)
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $microArgs = @('--variant', 'Reactor', '--reps', $RepCount.ToString($inv),
        '--iterations', $IterCount.ToString($inv), '--out', $outJson, '--headless')
    # Per-launch budget. When the interleaver calls this with -RepCount 1 the launch runs
    # the 27-bench suite once (each bench still does its own internal warmup + one timed
    # rep), so the default 180s the caller passes is sized with wide headroom over the
    # tens of seconds a single round needs at 2000 iters, while a genuine hang is still
    # bounded. (At 420s with 10000 iterations the whole-suite single launch timed out
    # after only M1-M4, so the micro section was silently absent from every comment —
    # hence the iter cut + the per-rep launches.)
    $timeoutSec = $TimeoutSec

    Write-Log ("  micro [{0}] PerfBench.ControlModel --variant Reactor --reps {1} --iterations {2}" -f $Tag, $RepCount, $IterCount)
    $proc = Start-Process -FilePath $Exe -ArgumentList $microArgs -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden
    try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::High } catch {}

    if (-not $proc.WaitForExit($timeoutSec * 1000)) {
        # The bench writes results.jsonl incrementally (one line per rep, flushed
        # between benches), so a killed run leaves a TRUNCATED file — a prefix subset
        # of benches/reps. Treat a timeout as "no results" rather than comparing a
        # silent subset: omit the micro section instead of reporting misleading data.
        Write-Log "  micro TIMEOUT after ${timeoutSec}s — killing PerfBench.ControlModel ($Tag); discarding any partial output" 'Yellow'
        try { $proc.Kill($true) } catch { try { $proc.Kill() } catch {} }
        Start-Sleep -Seconds 2
        return $null
    }

    if (-not (Test-Path $outJson) -or (Get-Item $outJson).Length -eq 0) {
        Write-Log "  micro produced no results for '$Tag' (exit=$($proc.ExitCode)). stderr tail:" 'Yellow'
        if (Test-Path $stderr) { Get-Content $stderr -Tail 8 | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkYellow } }
        return $null
    }
    # A clean run exits 0 (per-bench exceptions are caught and written as a filtered
    # status:"error" row, so they don't fail the process). A non-zero exit means the
    # harness crashed — and because the file is written incrementally, whatever is on
    # disk is a truncated prefix. Discard it rather than compare a silent subset.
    if ($proc.ExitCode -ne 0) {
        Write-Log "  micro exited non-zero ($($proc.ExitCode)) for '$Tag' — discarding possibly-truncated output" 'Yellow'
        if (Test-Path $stderr) { Get-Content $stderr -Tail 8 | ForEach-Object { Write-Host "      $_" -ForegroundColor DarkYellow } }
        return $null
    }
    return $outJson
}

function Invoke-RowMemoRun {
    <# Run PerfBench.RowMemo once (a single self-contained PR-head build) and return the
       parsed Baseline-vs-Memo result (Read-RowMemoResults) or $null. The bench runs the
       measurement headlessly IN-PROCESS — no window, no main-vs-PR interleave: it internally
       A/Bs a 9-node row realized through ElementFactory.BuildOrCache with vs without
       Memo(i, () => row), then writes stable key=value lines to the --out path, which we
       parse. Best-effort: a timeout / nonzero exit / missing or unparseable output yields
       $null so the caller omits the row-memo table. Mirrors Invoke-MicroRun's launch shape
       (High priority, redirected std streams, bounded wait). #>
    param([string]$Exe, [int]$TimeoutSec = 180)

    $outKv = Join-Path $OutDir 'rowmemo.kv.txt'
    if (Test-Path $outKv) { Remove-Item $outKv -Force -ErrorAction SilentlyContinue }
    $stdout = Join-Path $OutDir 'rowmemo.out.log'
    $stderr = Join-Path $OutDir 'rowmemo.err.log'
    $rmArgs = @('--headless', '--out', $outKv)

    Write-Log "  row-memo PerfBench.RowMemo --out rowmemo.kv.txt"
    $proc = Start-Process -FilePath $Exe -ArgumentList $rmArgs -PassThru `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr -WindowStyle Hidden
    try { $proc.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::High } catch {}

    # On any failure, dump BOTH the stderr and stdout tails. PerfBench.RowMemo prints the
    # machine-parseable key=value block to stdout as well as to --out, so when the --out FILE
    # write is what failed (parse returned $null) the stdout tail still shows the block — that
    # is the difference between "the bench crashed" and "the bench ran fine but couldn't write
    # the file", which stderr alone can't distinguish.
    $dumpTails = {
        if (Test-Path $stderr) {
            $et = @(Get-Content $stderr -Tail 8)
            if ($et.Count) { Write-Host "      stderr tail:" -ForegroundColor DarkYellow; $et | ForEach-Object { Write-Host "        $_" -ForegroundColor DarkYellow } }
        }
        if (Test-Path $stdout) {
            $ot = @(Get-Content $stdout -Tail 12)
            if ($ot.Count) { Write-Host "      stdout tail (PerfBench.RowMemo echoes the key=value block here):" -ForegroundColor DarkYellow; $ot | ForEach-Object { Write-Host "        $_" -ForegroundColor DarkYellow } }
        }
    }

    if (-not $proc.WaitForExit($TimeoutSec * 1000)) {
        Write-Log "  row-memo TIMEOUT after ${TimeoutSec}s — killing PerfBench.RowMemo" 'Yellow'
        try { $proc.Kill($true) } catch { try { $proc.Kill() } catch {} }
        Start-Sleep -Seconds 2
        & $dumpTails
        return $null
    }
    if ($proc.ExitCode -ne 0) {
        Write-Log "  row-memo exited non-zero ($($proc.ExitCode)). stderr + stdout tails:" 'Yellow'
        & $dumpTails
        return $null
    }
    $parsed = Read-RowMemoResults -Path $outKv
    if ($null -eq $parsed) {
        Write-Log "  row-memo produced no parseable key=value output (exit=$($proc.ExitCode)) — the --out file was missing/partial. stderr + stdout tails:" 'Yellow'
        & $dumpTails
        return $null
    }
    Write-Log ("  -> baseline {0} ns / {1} B; memo {2} ns / {3} B; memo_rebuilds={4} can_skip={5}" -f `
        (Format-PerfNumber $parsed.BaselineNs 1), (Format-PerfNumber $parsed.BaselineBytes 0), `
        (Format-PerfNumber $parsed.MemoNs 1), (Format-PerfNumber $parsed.MemoBytes 0), `
            $parsed.MemoRebuilds, $parsed.MemoCanSkip) 'DarkGray'
    return $parsed
}

function ConvertTo-MicroRepLines {
    <# Read one per-round micro .jsonl (produced by a single --reps 1 launch, so every
       line carries "repetition":0) and renumber its repetition to $RepIndex, returning
       the rewritten line array — or $null if the file is missing/empty so the caller can
       drop BOTH sides of the round and keep the paired indices aligned. The accumulated
       per-side file must look byte-compatible with a single multi-rep launch because
       Get-PerfMicroComparison pairs main<->pr BY repetition value (not file position), so
       both sides have to carry the SAME dense indices 0,1,2,... The serializer writes the
       repetition field compact + camelCase ("repetition":0, no space — MeasurementResult
       uses WriteIndented=false), and -RepCount 1 means the value is always the literal 0,
       so the surgical literal replace can never collide with another numeric field. #>
    param([string]$RoundFile, [int]$RepIndex)
    if (-not $RoundFile -or -not (Test-Path $RoundFile)) { return $null }
    $lines = @(Get-Content -LiteralPath $RoundFile | Where-Object { $_.Trim() })
    if ($lines.Count -eq 0) { return $null }
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $repl = '"repetition":' + $RepIndex.ToString($inv)
    return @($lines | ForEach-Object { $_ -replace '"repetition":0', $repl })
}

function Invoke-MicroInterleaved {
    <# Per-rep interleave of the reconciler micro-suite. Each round launches a FRESH
       main-side then pr-side process (via $LaunchRep, a (Side,Round)->jsonl-path-or-$null
       scriptblock so the loop is unit-testable without the exe) so the process-to-process
       timing offset that otherwise makes the ns paired CI exclude 0 for identical code is
       randomized round-to-round into the paired variance instead of biasing every rep the
       same direction. Mirrors the macro legs' warmup-drop + drop-both alignment: warmup
       rounds are discarded, and a round is kept only if BOTH sides produced output — the
       surviving rounds are appended to the per-side accumulators with contiguous dense
       repetition indices (0,1,2,...) on both sides. Best-effort per side: a launcher that
       THROWS (a transient Start-Process / runner hiccup) is caught and treated like a
       $null return, so only that round is dropped and the surviving reps still produce a
       micro section instead of the exception aborting the whole leg. Returns @{ MainJson; PrJson; Reps } or
       $null if fewer than 2 paired rounds survive (too few for a paired CI). #>
    param(
        [scriptblock]$LaunchRep,
        [int]$RepCount,
        [int]$WarmupCount,
        [string]$MainOut,
        [string]$PrOut
    )
    foreach ($f in @($MainOut, $PrOut)) {
        if (Test-Path $f) { Remove-Item $f -Force -ErrorAction SilentlyContinue }
    }
    $kept = 0
    for ($round = 1; $round -le ($WarmupCount + $RepCount); $round++) {
        # Best-effort per side: a launcher that THROWS (e.g. a transient Start-Process
        # failure) is treated like a $null return — only this round is dropped (drop-both
        # keeps the paired indices aligned) instead of the exception aborting the whole
        # micro leg and discarding every surviving rep.
        $mainRound = $null; $prRound = $null
        try { $mainRound = & $LaunchRep 'main' $round } catch { Write-Log ("  micro round #{0} main launch threw ({1}) — dropping the round" -f $round, $_) 'Yellow' }
        try { $prRound = & $LaunchRep 'pr' $round } catch { Write-Log ("  micro round #{0} pr launch threw ({1}) — dropping the round" -f $round, $_) 'Yellow' }
        if ($round -le $WarmupCount) {
            Write-Log ("  (micro warmup round #{0} discarded)" -f $round) 'DarkGray'
            continue
        }
        if ($mainRound -and $prRound) {
            # Validate BOTH sides BEFORE appending either, so a one-sided empty file drops
            # the whole round and never leaves the accumulators at mismatched rep counts.
            $mLines = ConvertTo-MicroRepLines -RoundFile $mainRound -RepIndex $kept
            $pLines = ConvertTo-MicroRepLines -RoundFile $prRound -RepIndex $kept
            if ($mLines -and $pLines) {
                Add-Content -LiteralPath $MainOut -Value $mLines -Encoding UTF8
                Add-Content -LiteralPath $PrOut -Value $pLines -Encoding UTF8
                $kept++
            } else {
                Write-Log ("  micro round #{0} produced empty output (main={1} pr={2}) — dropped" -f $round, [bool]$mLines, [bool]$pLines) 'Yellow'
            }
        } elseif ($mainRound -or $prRound) {
            Write-Log ("  micro round #{0} incomplete (main={1} pr={2}) — dropped to keep the paired CI aligned" -f $round, [bool]$mainRound, [bool]$prRound) 'Yellow'
        }
    }
    if ($kept -lt 2) {
        Write-Log ("  micro interleave kept only {0} paired round(s) — too few for a paired CI; omitting micro section" -f $kept) 'Yellow'
        return $null
    }
    return @{ MainJson = $MainOut; PrJson = $PrOut; Reps = $kept }
}

# ── Rust smoke mode: no C# harness, no power plan / GC / Defender changes ─────
if ($RustSmoke) { exit (Invoke-RustSmoke) }

# ── Power plan + Defender (best-effort, restored on exit) ────────────────────
$prevScheme = $null
try {
    $active = (& powercfg /getactivescheme) 2>$null
    if ($active -match '([0-9a-fA-F-]{36})') { $prevScheme = $Matches[1] }
    & powercfg /setactive SCHEME_MIN 2>$null | Out-Null   # High performance
    Write-Log "power plan -> High performance (was $prevScheme)" 'DarkGray'
} catch { Write-Log "power plan unchanged ($_)" 'DarkGray' }

# ── GC mode pinning (restored on exit) ───────────────────────────────────────
# Pin a deterministic GC for every harness child process so run-to-run variance
# is governed by the workload, not by background-GC scheduling, and so main and
# PR are compared under identical runtime settings. Workstation + non-concurrent
# is the low-variance choice for this single-window render loop; env vars override
# each harness' runtimeconfig and are inherited by Start-Process. Captured and
# restored in the finally below so we never leak runtime state to later steps.
$prevGcServer     = $env:DOTNET_gcServer
$prevGcConcurrent = $env:DOTNET_gcConcurrent
$env:DOTNET_gcServer     = '0'
$env:DOTNET_gcConcurrent = '0'
Write-Log "GC pinned -> workstation, non-concurrent (DOTNET_gcServer=0 DOTNET_gcConcurrent=0)" 'DarkGray'

if ($DefenderExclude) {
    try { Add-MpPreference -ExclusionPath $Root -ErrorAction Stop; Write-Log "Defender exclusion added for $Root" 'DarkGray' }
    catch { Write-Log "Defender exclusion skipped ($_)" 'DarkGray' }
}

$runner = Get-RunnerInfo
Write-Log ("runner: {0} | {1} cores | {2} GB | {3}" -f $runner.Cpu, $runner.Cores, $runner.MemoryGB, ($runner.Runner ?? 'local')) 'Cyan'
$modeSuffix = if ($Compare) {
    # COMPARE mode runs the interleaved A/B legs, so the skip-floor / keyed-list
    # opt-out switches are what actually decide which legs run.
    "headline={5} | skip-floor={0} | keyed-list={1} | flex={2} | datagrid={3} | row-memo={4} | micro={6} | cross-framework={7} | light-ui={8}" -f `
        $(if ($IncludeSkipFloor) { "on (--percent $SkipFloorPercent)" } else { 'off' }), `
        $(if ($IncludeKeyedList) { 'on' } else { 'off' }), `
        $(if ($IncludeFlex) { 'on' } else { 'off' }), `
        $(if ($IncludeDataGrid) { 'on' } else { 'off' }), `
        $(if ($IncludeRowMemo) { 'on (PR head only)' } else { 'off' }), `
        $(if ($IncludeHeadline) { 'on' } else { 'off' }), `
        $(if ($IncludeMicro) { 'on' } else { 'off' }), `
        $(if ($IncludeCrossFramework) { 'on' } else { 'off' }), `
        $(if ($IncludeLightUi) { "on ($LightWarmup warmup + $LightReps measured)" } else { 'off' })
} else {
    # LOCAL mode ignores the interleaved-leg switches entirely; the workload set is
    # whatever -Apps selects, so report that instead of a misleading on/off.
    "apps={0}" -f ($Apps -join ',')
}
Write-Log ("mode: {0} | platform={1} | build={7} | percent={2} duration={3} reps={4} warmup={5} | {6}" -f ($(if ($Compare) { 'COMPARE' } else { 'LOCAL' })), $Platform, $Percent, $Duration, $Reps, $Warmup, $modeSuffix, $BuildMode) 'Cyan'
if ($Aot -and -not $SelfContained) {
    Write-Log "-Aot always publishes self-contained (-p:PerfCiSelfContained=true); -SelfContained:`$false only affects the JIT-built micro/row-memo benches" 'Yellow'
}

# ── Windows App SDK for every C# harness ─────────────────────────────────────
# /perf passes the version the pinned Rust port deploys. Locally, a -RustRepo checkout
# supplies it the same way, so the cross-framework table never mixes two runtimes.
if (-not $WindowsAppSDKVersion -and -not $WinUIVersion -and $RustRepo) {
    $rustSetupLib = [IO.Path]::Combine($RustRepo, 'crates', 'libs', 'reactor-setup', 'src', 'lib.rs')
    if (Test-Path -LiteralPath $rustSetupLib) {
        try {
            $derived = Resolve-RustWindowsAppSdkVersions -LibText (Get-Content -LiteralPath $rustSetupLib -Raw)
            $WindowsAppSDKVersion = $derived.WindowsAppSDK
            $WinUIVersion = $derived.WinUI
            $winuiSource = if ($derived.WinUIFromNuGet) { 'its nuget.org WinUI dependency' } else { 'nuget.org unreadable, WinUI assumed equal' }
            Write-Log "Windows App SDK from -RustRepo's reactor-setup: $WindowsAppSDKVersion (WinUI $WinUIVersion; $winuiSource)" 'Cyan'
        } catch {
            Write-Log "could not derive the Windows App SDK from -RustRepo ($($_.Exception.Message)) — building on the repo default" 'Yellow'
        }
    }
} elseif ($WindowsAppSDKVersion -and -not $WinUIVersion) {
    $winuiDep = Get-WinAppSdkWinUIVersion -Version $WindowsAppSDKVersion
    $WinUIVersion = if ($winuiDep) { $winuiDep } else { $WindowsAppSDKVersion }
}
if ($WindowsAppSDKVersion -or $WinUIVersion) {
    Write-Log "C# harnesses build on Windows App SDK $(if ($WindowsAppSDKVersion) { $WindowsAppSDKVersion } else { '(repo default)' }), WinUI $(if ($WinUIVersion) { $WinUIVersion } else { '(repo default)' }) ($((Get-HarnessWinAppSdkArgs) -join ' '))" 'Cyan'
} else {
    $centralWasdk = Get-CentralWinAppSdkVersions -TreeRoot $Root
    Write-Log "C# harnesses build on the repo-default Windows App SDK $($centralWasdk.WindowsAppSDK) (WinUI $($centralWasdk.WinUI))" 'Cyan'
}

$exit = 0
try {
    if ($Compare) {
        # ---- Compare mode: interleaved ReactorOptimized A/B + WinUI3 once -----
        $ro = $AppRegistry.ReactorOptimized
        $direct = $AppRegistry.Direct
        $keyed = $AppRegistry.KeyedList
        $flex = $AppRegistry.Flex
        $datagrid = $AppRegistry.DataGrid
        $microMeta = $AppRegistry.MicroControlModel
        $rowMemoMeta = $AppRegistry.RowMemo

        if (-not $SkipBuild) {
            if ($IncludeHeadline) {
                Build-Harness -TreeRoot $BaselineRoot -AppMeta $ro
                Build-Harness -TreeRoot $Root -AppMeta $ro
            }
            if ($IncludeCrossFramework) { Build-Harness -TreeRoot $Root -AppMeta $direct }
        }
        if ($IncludeMicro -and -not $SkipBuild) {
            try {
                Build-Harness -TreeRoot $BaselineRoot -AppMeta $microMeta
                Build-Harness -TreeRoot $Root -AppMeta $microMeta
            } catch {
                Write-Log "reconciler micro-suite build failed ($_) — omitting micro-benchmarks" 'Yellow'
                $IncludeMicro = $false
            }
        }
        if ($IncludeKeyedList -and -not $SkipBuild) {
            try {
                Build-Harness -TreeRoot $BaselineRoot -AppMeta $keyed
                Build-Harness -TreeRoot $Root -AppMeta $keyed
            } catch {
                Write-Log "keyed-list workload build failed ($_) — omitting the keyed-list table" 'Yellow'
                $IncludeKeyedList = $false
            }
        }
        if ($IncludeFlex -and -not $SkipBuild) {
            try {
                Build-Harness -TreeRoot $BaselineRoot -AppMeta $flex
                Build-Harness -TreeRoot $Root -AppMeta $flex
            } catch {
                Write-Log "flex workload build failed ($_) — omitting the flex table" 'Yellow'
                $IncludeFlex = $false
            }
        }
        if ($IncludeDataGrid -and -not $SkipBuild) {
            try {
                Build-Harness -TreeRoot $BaselineRoot -AppMeta $datagrid
                Build-Harness -TreeRoot $Root -AppMeta $datagrid
            } catch {
                Write-Log "datagrid workload build failed ($_) — omitting the datagrid table" 'Yellow'
                $IncludeDataGrid = $false
            }
        }
        if ($IncludeRowMemo -and -not $SkipBuild) {
            try {
                # SINGLE-TREE: build the row-memo bench from the PR head ONLY. It calls the
                # opt-in Memo(key, () => row) API (#327) that exists on the PR but NOT on the
                # `main` baseline, so building it against $BaselineRoot would fail the compile —
                # which is exactly why this leg is single-tree. Best-effort: a build failure
                # just omits the row-memo table and leaves the rest of the comment intact.
                Build-Harness -TreeRoot $Root -AppMeta $rowMemoMeta
            } catch {
                Write-Log "row-memo bench build failed ($_) — omitting the row-memo table" 'Yellow'
                $IncludeRowMemo = $false
            }
        }
        # Light-UI leg: StressPerf.LightUi from both trees. A baseline that predates the
        # harness (or fails to build it) only empties the Reactor `main` column; the PR and
        # Rust columns still render.
        $lightMeta = $AppRegistry.LightUi
        $lightMainNote = $null
        # A failed build must not fall back to an exe an earlier run left behind.
        $lightPrBuilt = $true; $lightMainBuilt = $true
        if ($IncludeLightUi -and -not $SkipBuild) {
            try { Build-Harness -TreeRoot $Root -AppMeta $lightMeta }
            catch {
                Write-Log "light-UI harness build failed on the PR head ($_) — omitting the light-UI tables" 'Yellow'
                $lightPrBuilt = $false
            }
            if (Test-Path (Join-Path $BaselineRoot $lightMeta.ProjectRel)) {
                try { Build-Harness -TreeRoot $BaselineRoot -AppMeta $lightMeta }
                catch {
                    Write-Log "light-UI harness build failed on main ($_) — the Reactor main column will read n/a" 'Yellow'
                    $lightMainNote = 'The `StressPerf.LightUi` build failed on `main`, so the Reactor `main` column reads n/a and there is no Δ.'
                    $lightMainBuilt = $false
                }
            } else {
                $lightMainBuilt = $false
            }
        }
        $mainRuns = @(); $prRuns = @()
        $directExe = $null
        if ($IncludeCrossFramework) { $directExe = Resolve-HarnessExe -TreeRoot $Root -AppMeta $direct }
        if ($IncludeHeadline) {
            $mainExe = Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $ro
            $prExe = Resolve-HarnessExe -TreeRoot $Root -AppMeta $ro
            if (-not $mainExe) { throw "main ReactorOptimized exe not found $(Get-HarnessMissingHint -TreeRoot $BaselineRoot -AppMeta $ro)" }
            if (-not $prExe) { throw "PR ReactorOptimized exe not found $(Get-HarnessMissingHint -TreeRoot $Root -AppMeta $ro)" }

            Write-Log "interleaving main/PR $(Get-HarnessLabel -Key 'ReactorOptimized' -AppMeta $ro) ($($Warmup) warmup + $($Reps) measured each)" 'Green'
            for ($i = 1; $i -le ($Warmup + $Reps); $i++) {
                $mm = Invoke-OneRun -Exe $mainExe -AppMeta $ro -Index $i -Tag 'main'
                $pm = Invoke-OneRun -Exe $prExe -AppMeta $ro -Index $i -Tag 'pr'
                if ($i -le $Warmup) { Write-Log "  (warmup pair #$i discarded)" 'DarkGray'; continue }
                # Keep the A/B pair index-aligned: the paired CI zips main[i] vs pr[i], so a
                # one-sided failure must drop BOTH halves of the pair, not shift later runs.
                if ($mm -and $pm) { $mainRuns += $mm; $prRuns += $pm }
                elseif ($mm -or $pm) { Write-Log "  pair #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped to keep the paired CI aligned" 'Yellow' }
            }
        }

        # Second interleaved A/B leg at near-zero mutation. Same two exes, same paired
        # interleaving, but at $SkipFloorPercent so reconcile/diff isolate the O(n)
        # positional child skip-walk floor the 50% leg dilutes. Each side's delta is
        # internally interleaved (main-floor vs pr-floor pair-by-pair), so it controls
        # for drift the same way the headline leg does.
        $mainFloorRuns = @(); $prFloorRuns = @()
        if ($IncludeSkipFloor) {
            Write-Log "interleaving main/PR skip-floor (--percent $SkipFloorPercent; $($Warmup) warmup + $($Reps) measured each)" 'Green'
            for ($i = 1; $i -le ($Warmup + $Reps); $i++) {
                $mm = Invoke-OneRun -Exe $mainExe -AppMeta $ro -Index $i -Tag 'main-floor' -RunPercent $SkipFloorPercent
                $pm = Invoke-OneRun -Exe $prExe -AppMeta $ro -Index $i -Tag 'pr-floor' -RunPercent $SkipFloorPercent
                if ($i -le $Warmup) { Write-Log "  (floor warmup pair #$i discarded)" 'DarkGray'; continue }
                if ($mm -and $pm) { $mainFloorRuns += $mm; $prFloorRuns += $pm }
                elseif ($mm -or $pm) { Write-Log "  floor pair #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped to keep the paired CI aligned" 'Yellow' }
            }
            if ($mainFloorRuns.Count -lt $Reps -or $prFloorRuns.Count -lt $Reps) {
                Write-Log "  skip-floor leg short (main $($mainFloorRuns.Count)/$Reps, PR $($prFloorRuns.Count)/$Reps) — its paired CI uses fewer samples" 'Yellow'
            }
        }

        # Third interleaved A/B leg: the keyed-list workload. StressPerf.KeyedList
        # renders a ~500-row stably KEYED list and reorders/inserts/removes rows each
        # tick, driving the child reconciler's keyed arm (ReconcileKeyed →
        # ReconcileKeyedMiddle, the LIS minimal-move pass) that StocksGrid's positional
        # cells never reach. Same paired interleaving + drop-both alignment as above.
        # Best-effort: if either exe is missing (build omitted/failed) the leg is
        # skipped and the keyed-list table is omitted — the StocksGrid comparison is
        # unaffected.
        $mainKeyedRuns = @(); $prKeyedRuns = @()
        if ($IncludeKeyedList) {
            $mainKeyedExe = Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $keyed
            $prKeyedExe   = Resolve-HarnessExe -TreeRoot $Root -AppMeta $keyed
            if (-not $mainKeyedExe -or -not $prKeyedExe) {
                Write-Log "keyed-list exe not found (main=$([bool]$mainKeyedExe) pr=$([bool]$prKeyedExe)) — omitting the keyed-list table" 'Yellow'
            } else {
                Write-Log "interleaving main/PR keyed-list (--percent $Percent; $($Warmup) warmup + $($Reps) measured each)" 'Green'
                for ($i = 1; $i -le ($Warmup + $Reps); $i++) {
                    $mm = Invoke-OneRun -Exe $mainKeyedExe -AppMeta $keyed -Index $i -Tag 'main-keyed'
                    $pm = Invoke-OneRun -Exe $prKeyedExe -AppMeta $keyed -Index $i -Tag 'pr-keyed'
                    if ($i -le $Warmup) { Write-Log "  (keyed warmup pair #$i discarded)" 'DarkGray'; continue }
                    if ($mm -and $pm) { $mainKeyedRuns += $mm; $prKeyedRuns += $pm }
                    elseif ($mm -or $pm) { Write-Log "  keyed pair #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped to keep the paired CI aligned" 'Yellow' }
                }
                if ($mainKeyedRuns.Count -lt $Reps -or $prKeyedRuns.Count -lt $Reps) {
                    Write-Log "  keyed-list leg short (main $($mainKeyedRuns.Count)/$Reps, PR $($prKeyedRuns.Count)/$Reps) — its paired CI uses fewer samples" 'Yellow'
                }
            }
        }

        # Fourth interleaved A/B leg: the flex workload. StressPerf.Flex renders a deep
        # nested, fully-realized (non-virtualized) flex tree (~2000 leaf cells) and
        # re-rolls the per-child flex inputs (grow / basis / width) on a --percent
        # fraction of the leaves each tick, forcing a real Yoga measure/layout pass every
        # frame — the FlexPanel / Yoga LAYOUT engine that StocksGrid's positional cells
        # and the keyed-list reorder leg never reach. Same paired interleaving +
        # drop-both alignment as above. Best-effort: if either exe is missing
        # (build omitted/failed) the leg is skipped and the flex table is omitted — the
        # StocksGrid comparison is unaffected.
        $mainFlexRuns = @(); $prFlexRuns = @()
        if ($IncludeFlex) {
            $mainFlexExe = Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $flex
            $prFlexExe   = Resolve-HarnessExe -TreeRoot $Root -AppMeta $flex
            if (-not $mainFlexExe -or -not $prFlexExe) {
                Write-Log "flex exe not found (main=$([bool]$mainFlexExe) pr=$([bool]$prFlexExe)) — omitting the flex table" 'Yellow'
            } else {
                Write-Log "interleaving main/PR flex (--percent $Percent; $($Warmup) warmup + $($Reps) measured each)" 'Green'
                for ($i = 1; $i -le ($Warmup + $Reps); $i++) {
                    $mm = Invoke-OneRun -Exe $mainFlexExe -AppMeta $flex -Index $i -Tag 'main-flex'
                    $pm = Invoke-OneRun -Exe $prFlexExe -AppMeta $flex -Index $i -Tag 'pr-flex'
                    if ($i -le $Warmup) { Write-Log "  (flex warmup pair #$i discarded)" 'DarkGray'; continue }
                    if ($mm -and $pm) { $mainFlexRuns += $mm; $prFlexRuns += $pm }
                    elseif ($mm -or $pm) { Write-Log "  flex pair #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped to keep the paired CI aligned" 'Yellow' }
                }
                if ($mainFlexRuns.Count -lt $Reps -or $prFlexRuns.Count -lt $Reps) {
                    Write-Log "  flex leg short (main $($mainFlexRuns.Count)/$Reps, PR $($prFlexRuns.Count)/$Reps) — its paired CI uses fewer samples" 'Yellow'
                }
            }
        }

        # Fifth interleaved A/B leg: the DataGrid workload. StressPerf.DataGrid stands up
        # the real DataGrid control (DataGridComponent) over a 30-column × 200-row
        # IObservableDataSource and mutates a --percent fraction of cells each tick,
        # forcing a full DataGridComponent.Render() every frame — the per-render
        # array/LINQ allocation path (#663/#669) and per-cell/row .OnTapped/.OnPointerPressed
        # delegate churn (#671) that StocksGrid's native Grid, the keyed-list reorder leg
        # and the flex layout leg never reach. Same paired interleaving + drop-both
        # alignment as above. Best-effort: if either exe is missing (build omitted/failed)
        # the leg is skipped and the datagrid table is omitted — the StocksGrid comparison
        # is unaffected.
        $mainDataGridRuns = @(); $prDataGridRuns = @()
        if ($IncludeDataGrid) {
            $mainDataGridExe = Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $datagrid
            $prDataGridExe   = Resolve-HarnessExe -TreeRoot $Root -AppMeta $datagrid
            if (-not $mainDataGridExe -or -not $prDataGridExe) {
                Write-Log "datagrid exe not found (main=$([bool]$mainDataGridExe) pr=$([bool]$prDataGridExe)) — omitting the datagrid table" 'Yellow'
            } else {
                Write-Log "interleaving main/PR datagrid (--percent $Percent; $($Warmup) warmup + $($Reps) measured each)" 'Green'
                for ($i = 1; $i -le ($Warmup + $Reps); $i++) {
                    $mm = Invoke-OneRun -Exe $mainDataGridExe -AppMeta $datagrid -Index $i -Tag 'main-datagrid'
                    $pm = Invoke-OneRun -Exe $prDataGridExe -AppMeta $datagrid -Index $i -Tag 'pr-datagrid'
                    if ($i -le $Warmup) { Write-Log "  (datagrid warmup pair #$i discarded)" 'DarkGray'; continue }
                    if ($mm -and $pm) { $mainDataGridRuns += $mm; $prDataGridRuns += $pm }
                    elseif ($mm -or $pm) { Write-Log "  datagrid pair #$i incomplete (main=$([bool]$mm) pr=$([bool]$pm)) — dropped to keep the paired CI aligned" 'Yellow' }
                }
                if ($mainDataGridRuns.Count -lt $Reps -or $prDataGridRuns.Count -lt $Reps) {
                    Write-Log "  datagrid leg short (main $($mainDataGridRuns.Count)/$Reps, PR $($prDataGridRuns.Count)/$Reps) — its paired CI uses fewer samples" 'Yellow'
                }
            }
        }

        # Row-memoization leg (#327 opt-in win). SINGLE-TREE, NOT a main-vs-PR interleave:
        # one self-contained PR-head build internally A/Bs Baseline vs Memo(i, () => row) and
        # prints key=value lines, so it needs no `main` side (which couldn't even compile the
        # Memo API) and doesn't use the paired-CI machinery — the two columns come from the
        # bench's own two arms. Best-effort: a missing exe / nonzero exit / unparseable output
        # leaves $rowMemo = $null and the table is omitted; the StocksGrid comparison and every
        # other leg are unaffected.
        $rowMemo = $null
        if ($IncludeRowMemo) {
            try {
                $rowMemoExe = Resolve-HarnessExe -TreeRoot $Root -AppMeta $rowMemoMeta
                if (-not $rowMemoExe) {
                    Write-Log "row-memo exe not found under the PR head — omitting the row-memo table" 'Yellow'
                } else {
                    Write-Log "row-memo bench (PerfBench.RowMemo, PR head only; same-build Baseline vs Memo)" 'Green'
                    $rowMemo = Invoke-RowMemoRun -Exe $rowMemoExe
                }
            } catch {
                Write-Log "row-memo leg failed ($_) — omitting the row-memo table" 'Yellow'
                $rowMemo = $null
            }
        }

        # Light-UI cross-framework leg (StressPerf.LightUi main + PR, Rust light workloads).
        # Best-effort: no PR result just omits the tables, and the leg is reported missing.
        $lightUi = $null
        if ($IncludeLightUi) {
            try {
                $lightPrExe = if ($lightPrBuilt) { Resolve-HarnessExe -TreeRoot $Root -AppMeta $lightMeta } else { $null }
                $lightMainExe = if ($lightMainBuilt) { Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $lightMeta } else { $null }
                if (-not $lightMainExe -and -not $lightMainNote) {
                    $lightMainNote = if (Test-Path (Join-Path $BaselineRoot $lightMeta.ProjectRel)) {
                        'No `StressPerf.LightUi` exe was found for `main`, so the Reactor `main` column reads n/a and there is no Δ.'
                    } else {
                        '`main` does not have `StressPerf.LightUi` yet, so the Reactor `main` column reads n/a and there is no Δ.'
                    }
                }
                $lightRustExe = Get-RustHarnessExe
                if (-not $lightPrExe) {
                    Write-Log "light-UI exe not found $(Get-HarnessMissingHint -TreeRoot $Root -AppMeta $lightMeta) — omitting the light-UI tables" 'Yellow'
                } else {
                    $lightStart = [Diagnostics.Stopwatch]::StartNew()
                    # A plain scriptblock (not GetNewClosure) so it keeps reading this scope's exes.
                    $launchLight = {
                        param($side, $workload, $workloadArgs, $round)
                        $exe = switch ($side) { 'main' { $lightMainExe } 'pr' { $lightPrExe } default { $lightRustExe } }
                        Invoke-LightUiRun -Exe $exe -Workload $workload -WorkloadArgs $workloadArgs -Tag $side -Index $round -Rust:($side -eq 'rust')
                    }
                    $lightUi = Invoke-LightUiLeg -LaunchRun $launchLight -HasMain ([bool]$lightMainExe) -HasRust ([bool]$lightRustExe) -MainNote $lightMainNote
                    Write-Log ("light-UI leg took {0:N1} min" -f $lightStart.Elapsed.TotalMinutes) 'DarkGray'
                }
            } catch {
                Write-Log "light-UI leg failed ($_) — omitting the light-UI tables" 'Yellow'
                $lightUi = $null
            }
        }

        $winRuns = @()
        $rust = $null
        if ($IncludeCrossFramework) {
            if ($directExe) {
                Write-Log "vanilla WinUI3 (StressPerf.Direct)" 'Green'
                $winRuns = Measure-Sequential -Exe $directExe -AppMeta $direct -Tag 'winui3' -RepCount $RefReps -WarmupCount $RefWarmup
            } else {
                Write-Log "StressPerf.Direct exe not found — WinUI3 column will read n/a" 'Yellow'
            }

            $rust = Invoke-RustLeg
        }

        # Reconciler micro-suite (ns-resolution, WinUI-undiluted). Best-effort: any
        # failure here leaves $micro = $null and the macro comment is unaffected.
        $micro = $null
        $microOmitReason = $null
        if ($IncludeMicro) {
            try {
                $microMainExe = Resolve-HarnessExe -TreeRoot $BaselineRoot -AppMeta $microMeta
                $microPrExe   = Resolve-HarnessExe -TreeRoot $Root -AppMeta $microMeta
                if ($microMainExe -and $microPrExe) {
                    Write-Log "reconciler micro-suite (PerfBench.ControlModel --variant Reactor; per-rep interleaved, $MicroWarmup warmup + $MicroReps measured each side)" 'Green'
                    $microMainJson = Join-Path $OutDir 'micro-main.jsonl'
                    $microPrJson   = Join-Path $OutDir 'micro-pr.jsonl'
                    # Fresh process per round per side. A plain scriptblock (NOT a
                    # GetNewClosure) so it stays bound to THIS script scope: it reads the
                    # exes/iter/timeout here and calls Invoke-MicroRun, which itself reads
                    # the script-param $OutDir — a module-bound closure would sever that.
                    # The captured vars are not reassigned before the loop runs them.
                    $launchRep = {
                        param($side, $round)
                        $exe = if ($side -eq 'main') { $microMainExe } else { $microPrExe }
                        Invoke-MicroRun -Exe $exe -Tag ("{0}-r{1}" -f $side, $round) -RepCount 1 -IterCount $MicroIterations -TimeoutSec $MicroRepTimeoutSec
                    }
                    $microInter = Invoke-MicroInterleaved -LaunchRep $launchRep -RepCount $MicroReps -WarmupCount $MicroWarmup -MainOut $microMainJson -PrOut $microPrJson
                    if ($microInter) {
                        $micro = Get-PerfMicroComparison `
                            -Main (Read-MicroBenchResults $microInter.MainJson) `
                            -Pr (Read-MicroBenchResults $microInter.PrJson)
                        Write-Log ("  micro: {0} bench(es) compared across {1} interleaved rep(s)" -f @($micro).Count, $microInter.Reps) 'DarkGray'
                        if (@($micro).Count -eq 0) {
                            # >=2 paired rounds survived, but NO bench produced a comparable ok
                            # row on both sides (every bench filtered/errored, or no benchId
                            # overlapped) -> $micro is empty and Format-PerfMicroSection would
                            # otherwise omit the section SILENTLY. Capture a reason so it renders
                            # the loud callout instead, closing the last silent-omit path.
                            $microOmitReason = 'the rep-interleave completed but no bench produced a comparable ok Reactor row on both sides'
                        }
                    } else {
                        # Invoke-MicroInterleaved returned $null: fewer than 2 paired rounds
                        # survived (a per-round timeout, or truncated/empty output on a side).
                        # Capture WHY so Format-PerfComment renders a visible "incomplete"
                        # callout instead of silently dropping the section (the #693 bug); the
                        # per-round detail is already in the run log above.
                        $microOmitReason = "the rep-interleave kept fewer than 2 paired rounds (a per-round timeout at ${MicroRepTimeoutSec}s, or truncated/empty output on one or both sides)"
                    }
                } else {
                    Write-Log "micro-suite exe not found (main=$([bool]$microMainExe) pr=$([bool]$microPrExe)) — omitting micro-benchmarks" 'Yellow'
                    $microOmitReason = "the PerfBench.ControlModel micro exe was not built for one or both sides (main=$([bool]$microMainExe) pr=$([bool]$microPrExe))"
                }
            } catch {
                Write-Log "reconciler micro-suite leg failed ($_) — omitting micro-benchmarks" 'Yellow'
                $micro = $null
                $microOmitReason = "the micro leg threw: $($_.Exception.Message)"
            }
        }

        $main = if ($IncludeHeadline) { Measure-PerfRuns -Runs $mainRuns } else { $null }
        $pr = if ($IncludeHeadline) { Measure-PerfRuns -Runs $prRuns } else { $null }
        $winui3 = if ($winRuns.Count) { Measure-PerfRuns -Runs $winRuns } else { $null }
        $mainFloor = if ($mainFloorRuns.Count) { Measure-PerfRuns -Runs $mainFloorRuns } else { $null }
        $prFloor = if ($prFloorRuns.Count) { Measure-PerfRuns -Runs $prFloorRuns } else { $null }
        $mainKeyed = if ($mainKeyedRuns.Count) { Measure-PerfRuns -Runs $mainKeyedRuns } else { $null }
        $prKeyed = if ($prKeyedRuns.Count) { Measure-PerfRuns -Runs $prKeyedRuns } else { $null }
        $mainFlex = if ($mainFlexRuns.Count) { Measure-PerfRuns -Runs $mainFlexRuns } else { $null }
        $prFlex = if ($prFlexRuns.Count) { Measure-PerfRuns -Runs $prFlexRuns } else { $null }
        $mainDataGrid = if ($mainDataGridRuns.Count) { Measure-PerfRuns -Runs $mainDataGridRuns } else { $null }
        $prDataGrid = if ($prDataGridRuns.Count) { Measure-PerfRuns -Runs $prDataGridRuns } else { $null }

        $notes = @()
        if ($RequestedLegs.Headline -and ($prRuns.Count -eq 0 -or $mainRuns.Count -eq 0)) {
            $notes += 'One or both of the main/PR ReactorOptimized runs produced no metrics — the harness may have failed to open a window on this runner. See the workflow run log and the uploaded ``perf-*`` artifact.'
            $exit = 1
        }
        elseif ($RequestedLegs.Headline) {
            $short = @()
            if ($mainRuns.Count -lt $Reps) { $short += "main $($mainRuns.Count)/$Reps" }
            if ($prRuns.Count -lt $Reps) { $short += "PR $($prRuns.Count)/$Reps" }
            if ($short.Count) {
                $notes += "Some measured runs produced no metrics ($($short -join ', ')); the reported median uses fewer than $Reps samples, so treat the delta with extra caution. See the uploaded ``perf-*`` artifact."
                $exit = 1
            }
        }
        # The other legs are best-effort (a failure omits only their table), but a requested
        # table must never vanish silently, least of all in a /perf shard that exists to run it.
        # $missingLegKeys (canonical leg names) goes into result.json so the merged comment
        # can warn and Merge-PerfResults.ps1 can turn the check red.
        $missingLegs = @(); $missingLegKeys = @()
        $microEmpty = ($null -eq $micro -or @($micro).Count -eq 0)
        if ($RequestedLegs.Micro -and $microEmpty -and -not $microOmitReason) {
            # A failed micro build turns the leg off before it runs; give the section its
            # visible "omitted" callout instead of letting it disappear.
            $microOmitReason = 'the PerfBench.ControlModel build failed on one or both sides (see the build log in the uploaded artifact)'
        }
        if ($RequestedLegs.Headline -and ($mainRuns.Count -eq 0 -or $prRuns.Count -eq 0)) { $missingLegKeys += 'Headline' }
        if ($RequestedLegs.SkipFloor -and ($null -eq $mainFloor -or $null -eq $prFloor)) { $missingLegs += 'skip-floor'; $missingLegKeys += 'SkipFloor' }
        if ($RequestedLegs.KeyedList -and ($null -eq $mainKeyed -or $null -eq $prKeyed)) { $missingLegs += 'keyed-list'; $missingLegKeys += 'KeyedList' }
        if ($RequestedLegs.Flex -and ($null -eq $mainFlex -or $null -eq $prFlex)) { $missingLegs += 'flex'; $missingLegKeys += 'Flex' }
        if ($RequestedLegs.DataGrid -and ($null -eq $mainDataGrid -or $null -eq $prDataGrid)) { $missingLegs += 'datagrid'; $missingLegKeys += 'DataGrid' }
        if ($RequestedLegs.Micro -and $microEmpty) { $missingLegKeys += 'Micro' }
        if ($RequestedLegs.RowMemo -and $null -eq $rowMemo) { $missingLegs += 'row-memo'; $missingLegKeys += 'RowMemo' }
        if ($RequestedLegs.CrossFramework -and $null -eq $winui3) { $missingLegs += 'vanilla WinUI3 (cross-framework)'; $missingLegKeys += 'CrossFramework' }
        # Invoke-LightUiLeg returns $null only when neither workload has a PR result; one missing
        # workload gets its own warning inside the light-UI section, so the other still publishes.
        if ($RequestedLegs.LightUi -and $null -eq $lightUi) { $missingLegs += 'light UI'; $missingLegKeys += 'LightUi' }
        if ($missingLegs.Count) {
            $notes += "Requested leg(s) produced no result this run, so their tables are missing: $($missingLegs -join ', '). See the workflow run log and the uploaded ``perf-*`` artifact."
        }
        $note = if ($notes.Count) { $notes -join ' ' } else { $null }

        $ctx = @{
            Percent = $Percent; Duration = $Duration; Reps = $Reps; Warmup = $Warmup
            SkipFloorPercent = $SkipFloorPercent
            Platform = $Platform
            BuildMode = $BuildMode
            MainSamples = $mainRuns.Count; PrSamples = $prRuns.Count
            MainFloorSamples = $mainFloorRuns.Count; PrFloorSamples = $prFloorRuns.Count
            MainKeyedSamples = $mainKeyedRuns.Count; PrKeyedSamples = $prKeyedRuns.Count
            MainFlexSamples = $mainFlexRuns.Count; PrFlexSamples = $prFlexRuns.Count
            MainDataGridSamples = $mainDataGridRuns.Count; PrDataGridSamples = $prDataGridRuns.Count
            BaseSha = $(if ($BaseSha) { $BaseSha.Substring(0, [Math]::Min(7, $BaseSha.Length)) } else { '' })
            HeadSha = $(if ($HeadSha) { $HeadSha.Substring(0, [Math]::Min(7, $HeadSha.Length)) } else { '' })
            Runner = $runner.Runner; Cpu = $runner.Cpu; Cores = $runner.Cores; MemoryGB = $runner.MemoryGB
            RunUrl = $RunUrl; Timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'); Note = $note
        }
        # Toolchain footer: .NET SDK + TFM + Windows App SDK, and rustc / windows-rs / the
        # Rust port's Windows App SDK when this run's cross-framework or light-UI leg used -RustRepo.
        $rustRoot = if (($IncludeCrossFramework -or $IncludeLightUi) -and $RustRepo) { $RustRepo } else { '' }
        $toolchain = Get-PerfToolchainContext -TreeRoot $Root -RustRoot $rustRoot
        foreach ($k in $toolchain.Keys) { $ctx[$k] = $toolchain[$k] }
        $comment = Format-PerfComment -Main $main -Pr $pr -WinUI3 $winui3 -Rust $rust -Micro $micro -MicroOmitReason $microOmitReason -MainFloor $mainFloor -PrFloor $prFloor -MainKeyed $mainKeyed -PrKeyed $prKeyed -MainFlex $mainFlex -PrFlex $prFlex -MainDataGrid $mainDataGrid -PrDataGrid $prDataGrid -RowMemo $rowMemo -LightUi $lightUi -Context $ctx -IncludeCrossFramework $RequestedLegs.CrossFramework
        $commentPath = Join-Path $OutDir 'comment.md'
        Set-Content -LiteralPath $commentPath -Value $comment -Encoding UTF8
        Write-Log "comment.md written -> $commentPath" 'Green'

        # result.json is also the /perf shard hand-off: Format-PerfMergedComment rebuilds the
        # comment from these fields, so every Format-PerfComment input must be in here.
        $legsRun = @($RequestedLegs.Keys | Where-Object { $RequestedLegs[$_] })
        $result = [pscustomobject]@{ buildMode = $BuildMode; legs = $legsRun; main = $main; pr = $pr; winui3 = $winui3; mainFloor = $mainFloor; prFloor = $prFloor; mainKeyed = $mainKeyed; prKeyed = $prKeyed; mainFlex = $mainFlex; prFlex = $prFlex; mainDataGrid = $mainDataGrid; prDataGrid = $prDataGrid; rowMemo = $rowMemo; lightUi = $lightUi; rust = $rust; micro = $micro; microOmitReason = $microOmitReason; missingLegs = $missingLegKeys; runner = $runner; context = $ctx }
        $result | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $OutDir 'result.json') -Encoding UTF8

        Write-Host "`n----- comment.md -----" -ForegroundColor DarkGray
        Write-Host $comment
    }
    else {
        # ---- Local single-tree mode ------------------------------------------
        $aggs = [ordered]@{}
        $labels = @{}
        foreach ($key in $Apps) {
            $meta = $AppRegistry[$key]
            if (-not $SkipBuild) { Build-Harness -TreeRoot $Root -AppMeta $meta }
            $exe = Resolve-HarnessExe -TreeRoot $Root -AppMeta $meta
            if (-not $exe) { Write-Log "exe for $key not found $(Get-HarnessMissingHint -TreeRoot $Root -AppMeta $meta) — skipping" 'Yellow'; continue }
            $runs = Measure-Sequential -Exe $exe -AppMeta $meta -Tag $key
            # result.json keeps the stable registry key (buildMode says JIT vs NativeAOT);
            # only the console column header carries the "(NativeAOT)" label.
            $aggs[$key] = Measure-PerfRuns -Runs $runs
            $labels[$key] = Get-HarnessLabel -Key $key -AppMeta $meta
        }

        $rust = Invoke-RustLeg
        if ($rust) { $aggs['Rust'] = $rust; $labels['Rust'] = 'Rust' }

        Write-Host ""
        $buildTag = if ($Aot) { ', C# harnesses NativeAOT' } else { '' }
        Write-Host "==== Perf results ($Platform$buildTag, median of $Reps, $Warmup warmup) ====" -ForegroundColor Green
        $rows = foreach ($m in $script:PerfMetricSpec) {
            $row = [ordered]@{ Metric = ("{0} {1}" -f $m.Label, $(if ($m.LowerIsBetter) { '(lower better)' } else { '(higher better)' })) }
            foreach ($key in $aggs.Keys) { $row[$labels[$key]] = Format-PerfNumber $aggs[$key].($m.Key) $m.Digits }
            [pscustomobject]$row
        }
        $rows | Format-Table -AutoSize | Out-String | Write-Host
        if ($RustRepo -and -not $rust) { Write-Host "Rust column n/a — see warnings above." -ForegroundColor DarkGray }
        elseif (-not $RustRepo) { Write-Host "Tip: pass -RustRepo <windows-rs checkout> to add a live Rust column." -ForegroundColor DarkGray }

        $result = [pscustomobject]@{ buildMode = $BuildMode; apps = $aggs; runner = $runner }
        $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $OutDir 'result.json') -Encoding UTF8
        Write-Log "result.json written -> $(Join-Path $OutDir 'result.json')" 'Green'
    }
}
finally {
    if ($prevScheme) { try { & powercfg /setactive $prevScheme 2>$null | Out-Null; Write-Log "power plan restored -> $prevScheme" 'DarkGray' } catch {} }
    $env:DOTNET_gcServer     = $prevGcServer
    $env:DOTNET_gcConcurrent = $prevGcConcurrent
    if ($DefenderExclude) { try { Remove-MpPreference -ExclusionPath $Root -ErrorAction SilentlyContinue } catch {} }
}

exit $exit
