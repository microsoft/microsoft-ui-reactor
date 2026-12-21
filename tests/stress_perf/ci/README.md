# Perf comparison (`/perf`) — CI workflow + local runner

On-demand benchmarking for the Reactor data-grid stress harness. The same
PowerShell entry point powers two things:

- **In CI** — comment **`/perf`** on a pull request and
  [`.github/workflows/perf-compare.yml`](../../../.github/workflows/perf-compare.yml)
  builds every workload on the **PR head** and on **`main`**, twice (JIT and
  NativeAOT), in parallel shards that each interleave `main` and the PR on one
  runner, and posts one sticky comparison comment.
- **Locally** — run [`Run-PerfBenchmark.ps1`](Run-PerfBenchmark.ps1) yourself to
  get your four numbers (and an optional A/B against a clean `main` worktree)
  before you ever push.

> There is also a Copilot skill — [`perf-compare`](../../../.github/skills/perf-compare/SKILL.md) —
> that drives the local runner for you. Just ask Copilot to "benchmark my perf
> changes vs main".

## The four metrics

Measured on the `StressPerf.ReactorOptimized` StocksGrid workload (Release, built for the host architecture — x64 on the CI runner):

| Metric | Meaning | Direction |
|---|---|:--:|
| **Renders/sec** | `Total Renders` ÷ `Duration` — render throughput | higher is better ↑ |
| **Avg Reconcile (ms)** | mean reconcile-phase time per render | lower is better ↓ |
| **Avg Diff (ms)** | mean element-tree diff time per render | lower is better ↓ |
| **Avg Memory (MB)** | mean working set during the measured window | lower is better ↓ |

Imperative WinUI3 (`StressPerf.Direct`) has no virtual-DOM, so it has **no**
reconcile/diff phase — those cells read *n/a*.

### Allocation metrics (Reactor, lower is better)

The mean-ms and working-set numbers above are largely **blind to
allocation-reduction work** — a PR that removes per-render allocations often
moves them < 1% while cutting allocations by double digits. So the comment also
reports a Reactor-only allocation table, captured by `PerfTracker` over the
measured render loop:

| Metric | Meaning | Direction |
|---|---|:--:|
| **Alloc bytes/render** | managed bytes allocated per render (`GC.GetTotalAllocatedBytes` Δ ÷ renders) | lower is better ↓ |
| **Gen0 GC / 1k renders** | Gen0 collections per 1,000 renders (`GC.CollectionCount(0)` Δ) | lower is better ↓ |

These read *n/a* for a PR head whose harness sources predate the metric — rebase
onto `main` to populate them. They are the **sensitive signal** for the
allocation-focused PRs in the current fleet.

### Reconciler micro-benchmarks (ns-resolution, WinUI-undiluted)

The StocksGrid macro workload above is **render-bound and working-set diluted**:
renders/sec is ~76% gated by the WinUI render thread, and the reconcile/diff ms
and alloc figures are measured across a live render pipeline. That makes it a poor
instrument for the **Core/Reconciler** layer most of the perf fleet actually
operates on — small reconcile-time and per-reconcile allocation deltas are buried
under render + GC noise.

So `/perf` also runs the **`PerfBench.ControlModel` micro-suite** (spec-047
M1–M13: `PropertyDiff` / `Allocation` / `StructuralSharing` / `ControlModel`),
interleaved at the **rep level** (a fresh alternated `main`/PR process per rep), and
reports a per-bench PR-vs-`main` table:

| Metric | Meaning | Direction |
|---|---|:--:|
| **ns/op** | mean reconcile time per operation, `Stopwatch` over the loop body only | lower is better ↓ |
| **B/op** | managed bytes allocated per operation (`GC.GetAllocatedBytesForCurrentThread` Δ, **per-thread** so it excludes WinUI/background allocs) | lower is better ↓ |

It runs the production **`--variant Reactor`** path as a headless loop whose
measured region brackets only the reconciler — no render pipeline, ns-resolution,
free of working-set dilution. `main` and the PR each link their **own
`src/Reactor` build** (via the project's relative `ProjectReference`), so the
delta is a clean read on the code change. Both deltas use the **same paired 95% CI**
machinery as the macro tables, but they are **read differently**:

- **B/op drives the row flag.** Allocated bytes/op is *deterministic* for identical
  code — an unchanged diff reproduces the same byte count exactly — so its paired CI
  is trustworthy. The ✅/⚠️/≈ status of each row tracks the alloc delta.
- **ns/op is rep-interleaved but not auto-flagged by default.** The two per-side runs
  are interleaved at the **rep level** (each rep alternates a fresh `main` then PR
  process), so the systematic process-to-process timing offset (thermal/scheduling
  drift) that a single back-to-back pair leaves as a *constant* bias is randomized
  round-to-round into the paired variance, making the ns CI unbiased. Before
  interleaving that offset made the paired CI exclude 0 even for an identical binary —
  running the **same** ControlModel binary as both "main" and "PR", alloc was
  deterministic (14/16 benches exactly 0.0% Δ) but ns spuriously flagged up to −14.8%
  on a no-op. Even interleaved, ns keeps residual cold-JIT / scheduling jitter, so it
  is promoted to a flag only behind a minimum-effect band **and** a master switch
  (`$MicroNsAutoFlag`) that stays **dormant** pending a real-CI identical-binary
  calibration of that band. While dormant the row status tracks the alloc delta;
  arming the switch — a measurement-only follow-up that never changes what merges —
  makes the row combine ns and alloc, reading ↕️ mixed when the two axes disagree.

The whole leg is best-effort: if the micro build or run fails, the macro comment is
unaffected and the section is simply omitted.

## Prerequisites

- **Windows** with a real interactive desktop session (the harness opens a real
  WinUI window — see [Troubleshooting](#troubleshooting)).
- **.NET 11 SDK** (`dotnet --version` ≥ 11, pinned in `global.json`) plus the
  **.NET 10 runtime** (the harness targets `net10.0`).
- **PowerShell 7+** (`pwsh`). The scripts use pwsh-7 syntax (`??`, `(if …)`
  sub-expressions) and will not run under Windows PowerShell 5.1.
- **No Windows App SDK runtime install needed.** The runner builds the harness
  with `WindowsAppSDKSelfContained=true` (via the gated `-p:PerfCiSelfContained=true`
  property), the same hermetic trick the WinUI selftest hosts use, so the
  bundled runtime ships next to the exe. Pass `-SelfContained:$false` to use a
  machine-wide runtime instead.
- **Any architecture.** The harness builds for your **host architecture** by
  default (`x64` or `ARM64`), so it runs natively. This matters on ARM64 boxes:
  an x64 build there runs under emulation and crashes WinUI composition with a
  stowed exception (`0xC000027B`). Override with `-Platform x64|ARM64` if needed.

## Run it locally

### Quick: my four numbers right now

```pwsh
pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1
```

Builds + runs `StressPerf.ReactorOptimized` **and** `StressPerf.Direct`
(vanilla WinUI3) in the current checkout, prints a console table, and writes
`tests/stress_perf/ci/out/result.json`. Both build for your host architecture.
Add a live Rust `windows-reactor` column with `-RustRepo <windows-rs checkout>`
(see [Parameters](#parameters)).

### A/B against a clean `main` baseline

Create a worktree on `main`, then point `-BaselineRoot` at it. This switches the
script into **compare mode**: it interleaves the PR-tree and main-tree
`ReactorOptimized` runs on the same machine, runs WinUI3 once, and renders the
exact sticky comment (`out/comment.md`) the CI workflow would post.

```pwsh
git worktree add ../main origin/main
pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -BaselineRoot ../main -Reps 3
# when done:
git worktree remove ../main
```

### Parameters

| Parameter | Default | Purpose |
|---|---|---|
| `-Root` | repo root | Checkout to build + run (the **PR head** in compare mode). |
| `-BaselineRoot` | _(unset)_ | A second checkout (the **`main`** baseline). Setting it enables **compare mode** and renders `comment.md`. |
| `-Percent` | `50` | Fraction of grid cells mutated per tick (methodology default). |
| `-Duration` | `10` | Measured seconds per run (methodology default). |
| `-Reps` | `12` | Measured runs per side whose **median** is reported and whose per-run samples feed the **paired 95% CI**. 12 resolves the ~1–3% deltas these PRs target; a 2-run median cannot. |
| `-Warmup` | `2` | Leading runs discarded before the measured `Reps` (absorbs JIT / first-window warm-up). |
| `-RefReps` | `3` | Measured runs for the **reference-only** legs (vanilla WinUI3, Rust) — a single reference absolute, not a paired CI, so it needs far fewer reps. |
| `-RefWarmup` | `1` | Warm-up runs discarded for the reference-only legs. |
| `-IncludeMicro` | `$true` | Run the `PerfBench.ControlModel` reconciler micro-suite (compare mode) and append its per-bench ns/op + B/op table. Set `$false` to skip it. |
| `-MicroReps` | `12` | Measured **rep rounds** per side for the micro-suite; each round alternates a fresh `main` then PR `--reps 1` process (rep-level interleaving) and feeds the paired 95% CI, mirroring `-Reps`. |
| `-MicroWarmup` | `1` | Leading interleaved rep rounds discarded before the measured `-MicroReps` (absorbs per-process cold-JIT before the timed rounds are paired). |
| `-MicroIterations` | `2000` | Inner iterations per repetition inside each micro-bench (amortises timer resolution; sized so each `--reps 1` round finishes well inside its per-round timeout). |
| `-MicroRepTimeoutSec` | `180` | Per-round launch budget (one `--reps 1` run of the 16-bench suite). A round that overruns is killed and dropped; the previous whole-suite single launch used a 600 s cap. |
| `-IncludeSkipFloor` | `$true` | Run a **second interleaved A/B leg** at `-SkipFloorPercent` and append a low-mutation skip-floor table (compare mode). Set `$false` to skip it (halves the macro runtime). |
| `-SkipFloorPercent` | `0` | Mutation percent for the skip-floor leg. At `0` the workload still mutates one cell/tick (`StockDataSource.Update` clamps the count to `Math.Max(1, …)`), so reconcile/diff isolate the O(n) per-tick child skip-walk floor the 50% leg dilutes. |
| `-IncludeKeyedList` | `$true` | Run a **third interleaved A/B leg** on `StressPerf.KeyedList` — a ~500-row stably keyed list reordered/inserted/removed each tick — and append its own table (compare mode). Drives the child reconciler's **keyed arm** (`ReconcileKeyed` → `ReconcileKeyedMiddle`, the LIS minimal-move pass) the positional StocksGrid cells never reach. Build is best-effort; set `$false` to skip the leg. |
| `-IncludeRowMemo` | `$true` | Run a **single-tree, best-effort leg** that builds + runs `PerfBench.RowMemo` from the **PR head only** (never the `main` baseline — `main` lacks the opt-in `Memo(key, () => row)` API this measures, so it couldn't compile there) and appends a **same-build Baseline-vs-Memo** table for the keyed row-memoization win (#327). The StocksGrid legs can't show it — they never opt into the API, so it reads within-noise. Build + run are best-effort; set `$false` to skip. |
| `-IncludeHeadline` | `$true` | Run the headline StocksGrid A/B leg and its allocation table (compare mode). Turning it off also turns off the skip-floor and cross-framework legs, which reuse its exes and PR aggregate. |
| `-IncludeCrossFramework` | `$true` | Measure vanilla WinUI3 (`StressPerf.Direct`) and, with `-RustRepo`, the Rust port on this runner, and render the cross-framework table (compare mode). Needs the headline leg. |
| `-IncludeLightUi` | `True` | Run the **light-UI cross-framework** leg (compare mode): `StressPerf.LightUi` from both trees and, with `-RustRepo`, the Rust port's `--workload tasks` / `--workload contexts`, interleaved round by round, and render per-action commit latency and allocation tables. Independent of the headline leg. A `main` that predates the harness only empties its column. |
| `-LightReps` | `6` | Measured rounds for the light-UI leg. Each round runs `main`, PR and Rust once per workload, alternating whether `main` or the PR goes first (keep it even); the `main`/PR per-run medians feed the paired 95% CI. |
| `-LightWarmup` | `1` | Light-UI warmup rounds discarded first. |
| `-Legs` | _(unset)_ | Run exactly these compare-mode legs: `Headline`, `SkipFloor`, `KeyedList`, `Flex`, `DataGrid`, `Micro`, `RowMemo`, `CrossFramework`, `LightUi` (a list or one comma-separated string). This is how a `/perf` shard picks its slice ([`perf-shards.json`](perf-shards.json)). `SkipFloor` and `CrossFramework` need `Headline`. Cannot be combined with an `-Include*` switch. |
| `-Apps` | `ReactorOptimized,Direct` | Single-tree mode only: which harnesses to run (`ReactorOptimized`, `Direct`, `KeyedList`). The light-UI workloads run only in compare mode (`-Legs LightUi`) or by launching `StressPerf.LightUi.exe` directly. |
| `-Platform` | host arch | Target architecture (`x64` or `ARM64`). Defaults to your machine's native arch so the WinUI harness runs without emulation. |
| `-SelfContained` | `$true` | Build with the bundled WinApp runtime (no machine-wide install). Ignored for the StressPerf harnesses under `-Aot`, which always publish self-contained. |
| `-SkipBuild` | off | Reuse existing binaries (skip `dotnet build` / `dotnet publish`). |
| `-Aot` | off | Publish the C# StressPerf harnesses (`ReactorOptimized`, `Direct`, `KeyedList`, `Flex`, `DataGrid`, `LightUi`) with **NativeAOT** (`dotnet publish -c Release -p:Platform=<plat> -r win-<arch> -p:PerfCiSelfContained=true -o <OutDir>/aot/<plat>/<main\|head>/<short name>`) and run the published exe, instead of `dotnet build` (JIT). Both sides are published the same way in compare mode. The console table and the `comment.md` heading and main tables are labelled `(NativeAOT)`, and `result.json` records `buildMode`. Keep `-OutDir` short. See [JIT vs NativeAOT](#jit-vs-nativeaot). |
| `-PinAffinity` | off | Pin each run to one CPU core (can hurt on small runners). |
| `-RustRepo` | _(unset)_ | Path to a [`microsoft/windows-rs`](https://github.com/microsoft/windows-rs) checkout. Builds + runs its `reactor_perf` harness to add a **live** Rust column (best-effort). |
| `-RustSmoke` | off | Only smoke-test the Rust column: build `-RustRepo`'s harness, stage its runtime, run it once and check its report has every field the column shows. Writes `rust-smoke.json`; exits 0 only when the run is usable. Builds and runs nothing C#. Used by the [weekly bump](#keeping-the-rust-reference-current). |
| `-WindowsAppSDKVersion` / `-WinUIVersion` | _(empty)_ | Build every C# harness (both trees, JIT and NativeAOT, micro-suite and row-memo too) with `-p:WindowsAppSDKVersion=<v>` / `-p:WindowsAppSDKWinUIVersion=<w>`. Empty = the tree's `Directory.Build.props` default. When both are empty and `-RustRepo` has `crates/libs/reactor-setup/src/lib.rs`, both are derived from it (see [One Windows App SDK](#one-windows-app-sdk-for-every-table)). `/perf` always passes them. |
| `-DefenderExclude` | off | Add a temporary Defender exclusion on the output tree (removed afterward). CI-only; opt-in locally. |
| `-OutDir` | `ci/out` | Where logs, `result.json` and `comment.md` land. |
| `-HeadSha` / `-BaseSha` / `-RunUrl` | _(empty)_ | Context echoed into the comment footer (compare mode). |

### Outputs

- **Console table** — median per metric, per app (plus a live Rust column when `-RustRepo` is set).
- **`out/result.json`** — machine-readable medians + run-to-run spread + runner identity, plus `buildMode` (`JIT` or `NativeAOT`). App keys stay the same under `-Aot`.
- **`out/comment.md`** _(compare mode only)_ — the rendered sticky comment.
- **`out/*.log`** — per-build and per-run stdout/stderr for debugging. Each `build-*.log` starts with the exact `dotnet` command line.

### JIT vs NativeAOT

By default the C# harnesses are built with `dotnet build`, so they run JIT-compiled
with tiered compilation. The Rust `windows-reactor` column is an optimized native
binary, so a default run is not like-for-like: JIT compilation and background tiering
take UI-thread time inside the measured window. On one local x64 desktop (i9-10900K),
NativeAOT alone raised `StressPerf.ReactorOptimized` renders/sec by about 9%. Pass `-Aot` when the
question is "C# vs Rust". `/perf` runs both: its NativeAOT shards pass `-Aot` and its
JIT shards don't, and the comment keeps the two in separate sections. JIT and NativeAOT
numbers must never be compared with each other. That is why an AOT run says so in the console
table, the `comment.md` heading, its main and cross-framework tables and footnote, and
`result.json` (`buildMode`). The per-workload sections in `comment.md` sit under that
heading and are not labelled separately.

- NativeAOT comes from each harness csproj's own `<PublishAot>true</PublishAot>`
  (all six StressPerf harnesses set it). The script never passes
  `-p:PublishAot=true`: a global property flows into the `netstandard2.0` analyzer
  projects and fails with `NETSDK1207`.
- The published exe runs from `<OutDir>/aot/<plat>/<main|head>/<short name>`, where the
  short name is `ro`, `direct`, `keyed`, `flex`, `datagrid` or `light`. Deep exe paths break the
  Windows App SDK bootstrap, so pass a short `-OutDir` (for example `C:\perfout`) when
  your checkout path is long.
- `-Aot -SkipBuild` reuses a publish only when it came from the same tree and platform
  (a marker file next to the exe records the source tree). Otherwise the harness is
  reported as not found.
- Publishing calls the MSVC linker, so the Visual Studio C++ build tools must be
  installed (plus the ARM64 tools for `-Platform ARM64`). See
  [Native AOT](../../../docs/guide/native-aot.md).
- The `PerfBench.ControlModel` micro-suite and `PerfBench.RowMemo` stay JIT builds
  under `-Aot`; they measure steady state after warm-up and are not compared with Rust.

```pwsh
pwsh tests/stress_perf/ci/Run-PerfBenchmark.ps1 -Aot -RustRepo ../windows-rs -OutDir C:\perfout
```

## How `/perf` works in CI

1. A trusted author (**OWNER / MEMBER / COLLABORATOR**, checked via
   `github.event.comment.author_association`) comments **`/perf`** on a PR.
   `workflow_dispatch` with a `pr_number` input is also supported for manual runs.
2. The workflow runs from the **default branch** (that is how `issue_comment`
   behaves), so once this is on `main` it works on **every already-open PR with
   no rebase** — important while a fleet of perf PRs is in flight. To honour that
   promise even for PRs opened *before* the gate landed (whose tree predates the
   self-contained csproj block), `Run-PerfBenchmark.ps1` overlays the harness
   `.csproj` from the trusted baseline over the PR tree's copy before building
   (compare mode only), restoring it afterwards — see below.
3. A small **`plan`** job captures the PR **head SHA up front** (as the trigger
   fires), runs the PerfLib tests, reads the shard plan
   ([`perf-shards.json`](perf-shards.json)), and resolves the Windows App SDK the
   pinned Rust port deploys (see [One Windows App SDK](#one-windows-app-sdk-for-every-table)).
4. One **`bench`** job per shard runs in parallel on its own `windows-latest`
   runner. Each checks out the trusted perf scripts from the workflow's commit,
   puts the pinned `main` baseline (the default branch's head; for `/perf` that is
   the trigger commit) in one worktree, fetches the PR head via `refs/pull/N/head`
   into another (so forks work), and **re-verifies the fetched head still equals
   the pinned SHA** before building, so the commit that gets benchmarked is the one
   that existed at trigger time. It then runs `Run-PerfBenchmark.ps1` in compare
   mode with the shard's `-Legs` (plus `-Aot` for a NativeAOT shard) and uploads
   its output folder, `result.json` included, as the `perf-<shard>` artifact. The
   bench jobs get a read-only `GITHUB_TOKEN`. The PR code they run can still write
   that job's artifact and, on the Rust shards (`aot-stocks`, `aot-light`), the Rust build cache, so review a
   fork PR before commenting `/perf` on it.
5. A final **`comment`** job runs `Merge-PerfResults.ps1` over every shard's
   `result.json` (read as data, with its strings sanitized) and posts — or
   **updates in place** on re-runs, via the hidden `<!-- reactor-perf-compare -->`
   marker — one sticky comment. A shard that failed gets a caution in its section,
   a shard missing some legs gets a warning, and the other shards still publish.
   Only if the `plan` job fails (for example it rejects a head that advanced after
   the trigger) does a neutral fallback comment point at the logs instead.

#### Shards

| Shard | Build | Legs |
|---|---|---|
| `jit-stocks` | JIT | headline StocksGrid + allocation, skip-floor, row-memo |
| `jit-workloads` | JIT | keyed-list, flex, DataGrid |
| `jit-micro` | JIT | reconciler micro-suite |
| `aot-stocks` | NativeAOT | headline StocksGrid + allocation, skip-floor, cross-framework (WinUI3 + Rust) |
| `aot-keyed` / `aot-flex` / `aot-datagrid` | NativeAOT | one workload each |
| `aot-light` | NativeAOT | light-UI cross-framework (`StressPerf.LightUi` main + PR, Rust `tasks`/`contexts`) |

The pairing rule is what makes this safe: a Δ only ever compares `main` and PR
runs that were interleaved **on one runner**. Shards run on different machines,
so no number is pooled or paired across shards, and the cross-framework table
lives in `aot-stocks` so its WinUI3, Rust and Reactor columns share a runner and
are all native code. The micro-suite and row-memo bench are JIT builds by design
and run once. The NativeAOT workloads get a shard each because a NativeAOT publish
costs several minutes per harness per side; splitting them keeps every shard well
inside the old single-job time. Before this split, `/perf` was one job of
roughly 50–70 minutes (about 29 of them in the micro-suite).

To change the split, edit `perf-shards.json`; `Read-PerfShardPlan` validates it
(unique names, known legs, no leg twice in one build mode) and `PerfLib.Tests.ps1`
checks that each mode still covers every A/B leg.

In compare mode the PR tree supplies everything it normally would — `src/Reactor/`
(the code under measurement) **and** the harness/workload sources under
`tests/stress_perf/` — *except* the harness `.csproj` build recipe, which
`Build-Harness` overlays from the trusted baseline tree for the duration of the
build and then restores. That `.csproj` is fixed test scaffolding (the StocksGrid
build recipe, including the `PerfCiSelfContained` self-contained knob), not a
perf-sensitive input; sourcing only it from baseline guarantees the self-contained
build works regardless of how old the PR is, while the PR's actual `src/Reactor/`
change is still compiled in via the harness's relative `ProjectReference`. (A PR
that deliberately edits the harness *sources* still has those changes measured —
only the project file comes from baseline.) The perf scripts and the `main`
baseline also come from the trusted default branch. The `author_association` gate
is the primary security control; the head SHA is additionally pinned to the
trigger-time commit and re-verified before building, and the only jobs with a
write token (`plan`, `comment`) never build or run PR code.

#### One Windows App SDK for every table

The C# harnesses and the Rust port must run on the same Windows App SDK, or the
cross-framework table measures two runtimes. The Rust pin is the source of truth: the
`plan` job reads `RUNTIME_VER` from `crates/libs/reactor-setup/src/lib.rs` at the
[`rust-ref.txt`](rust-ref.txt) commit, asks nuget.org which
`Microsoft.WindowsAppSDK.WinUI` that `Microsoft.WindowsAppSDK` version depends on (falling
back to the same version), and every shard passes both to `Run-PerfBenchmark.ps1`
(`-WindowsAppSDKVersion` / `-WinUIVersion`). `Build-Harness` then adds
`-p:WindowsAppSDKVersion` and `-p:WindowsAppSDKWinUIVersion` to every harness build and
publish, on both trees, so all tables of a run share one runtime. `Directory.Build.props`
is never edited, so the product floor stays where it is, and a pin bump moves `/perf` to
the new runtime with no other change. Resolution is best-effort: if it fails, the plan job
logs a warning and the shards build on the repo default.

Each section's footer has a `Toolchain` line per shard: the .NET SDK (`dotnet --version`
in the PR tree) and target framework, the Windows App SDK and WinUI the C# harnesses built
on, and, for the shard that ran the Rust port, `rustc --version`, the windows-rs commit and
the Windows App SDK it deploys. If the C# and Rust Windows App SDKs differ where a Rust
result exists, a warning says so.

Locally, a `-RustRepo` checkout supplies the same versions. Switching
`-WindowsAppSDKVersion` between runs in one checkout can leave the other version's
generated XAML in `obj\`, which can break the build with `CS0759` in
`StressPerf.Direct`'s `App.g.cs`. Clean the harness outputs first
(`git clean -fdX tests/stress_perf`). CI trees are always fresh.

### The comment

One section per build, **JIT (`dotnet build`)** then **NativeAOT (`dotnet publish`)**,
each holding the tables below from that build's shards, followed by a runner line and a
toolchain line per shard. Read each Δ inside its own table; absolute numbers in different tables can come
from different runners. Within a section, the tables plus footnotes are:

- **Regression vs `main`** — `Metric | main | This PR | Δ (95% CI) | Status`,
  where Status is direction-aware (`✅ improvement` / `⚠️ regression` / `≈ within
  noise`). The Δ is the **mean of the paired per-run deltas** (PR run *i* vs
  `main` run *i*, collected interleaved) with a two-sided **95% confidence
  interval**. A change is flagged improvement/regression **only when that CI
  excludes 0**; if the CI straddles 0 it is *within noise* — no change resolvable
  at this sample size. This data-driven band replaces the old fixed 4% floor,
  which both buried real sub-4% wins and rubber-stamped any sub-4% number as
  "noise" regardless of how tight the runs were.
- **Low-mutation skip-floor (`--percent 0`)** — the same four headline metrics
  from a **second interleaved A/B leg** at near-zero mutation. With ~1 cell
  changing per tick, reconcile/diff are dominated by the **O(n) positional child
  skip-walk** (`ChildReconciler` re-walks every child each tick even when nothing
  moved) — the fixed per-tick cost the 50%-mutation headline table dilutes. This
  is the column a structural-skip optimization moves cleanly: at 50% the floor is
  a fraction of the work, at 0% it *is* the work. Same paired-CI gating as Table 1;
  omitted when `-IncludeSkipFloor $false` or a side produces no metrics.
- **Allocation (Reactor)** — `Alloc bytes/render` and `Gen0 GC / 1k renders`,
  `main` vs PR with the same paired-CI band. Rendered only when the harness
  reports the metric (n/a for pre-metric PR heads). This is the table that moves
  for allocation-reduction PRs.
- **Keyed-list workload (`StressPerf.KeyedList`)** — the four headline metrics
  from a **third interleaved A/B leg** on a separate ~500-row **stably keyed** list
  whose rows are reordered / inserted / removed each tick. Because every child
  carries a key, the child reconciler takes its **keyed arm** (`ReconcileKeyed` →
  `ReconcileKeyedMiddle`, the LIS-based minimal-move pass) instead of the positional
  re-walk the StocksGrid tables measure — so this is the sensitive macro signal for
  **keyed-diff** optimizations (keyed-list diff, keyed structural-skip) that the
  positional cells can never exercise. It also carries its own **allocation**
  sub-table (`Alloc bytes/render` + `Gen0 GC / 1k renders` over the keyed aggregates,
  same spec as the StocksGrid allocation table) — the sensitive macro signal for
  keyed-diff *allocation* reductions the positional alloc table can't isolate, rendered
  only when the keyed leg reports the metric. Same paired-CI gating as Table 1; omitted
  when `-IncludeKeyedList $false`, the workload build fails, or a side produces no
  metrics.
- **Row memoization (opt-in)** — a **same-build Baseline-vs-Memo** table from
  `PerfBench.RowMemo`, the one leg that is **single-tree** (PR head only) rather than a
  `main`-vs-PR A/B. It recycles a realistic 9-node variable-height row ~1,000,000× through
  the real `ElementFactory.BuildOrCache` realize path with vs without `Memo(i, () => row)`
  and reports `ns/recycle`, `bytes/recycle` and factory rebuilds for each arm plus a `Win`
  ratio. It exists because the StocksGrid legs can't surface the #327 win (they never opt
  into the API, so every metric reads within-noise) and `main` can't even build the `Memo`
  API — hence PR-head-only and best-effort: a build / run / parse failure simply omits the
  table, leaving every other table intact. The headless figures time only `BuildOrCache`;
  the reconcile-descent + WinUI control-patch that `Memo` *also* skips (via `ReferenceEquals`
  + `Element.CanSkipUpdate`) stack on top and aren't captured in the number. Omitted when
  `-IncludeRowMemo $false`, the bench build/run fails, or its output won't parse.
- **Reconciler micro-benchmarks** — per-bench `ns/op` and `B/op` from the
  `PerfBench.ControlModel` micro-suite (M1–M13), `main` vs PR. ns-resolution and
  WinUI-undiluted, so it resolves Core/Reconciler time and allocation deltas the
  render-bound macro table cannot. The row flag tracks the **deterministic B/op**
  delta; the two sides are now rep-interleaved (a fresh alternated process per rep) so
  the `ns/op` paired CI is unbiased, but ns stays shown-for-context — not auto-flagged
  by default — pending the band calibration that arms it (see the section above).
  Omitted when the micro leg is disabled or
  fails to produce results for both sides.
- **Cross-framework reference** (NativeAOT section only) — `vanilla WinUI3 | Rust windows-reactor |
  Reactor (main) | Reactor (this PR)` on the same StocksGrid workload, **all measured live on the
  same runner**. The Rust column builds and runs the
  [`microsoft/windows-rs`](https://github.com/microsoft/windows-rs) `reactor_perf`
  harness (a port of this workload) at the commit pinned in [`rust-ref.txt`](rust-ref.txt). Because
  that harness is built self-contained, two things are patched into the pinned
  checkout before it builds (`Set-RustHarnessPatches` in [`RustHarness.ps1`](RustHarness.ps1)): its `build.rs` is set to
  `windows_reactor_setup::as_self_contained()`, and the single `bootstrap()` call
  in its `main()` is commented out. The second patch matters as much as the first:
  the harness `main()` otherwise calls the framework-dependent Windows App SDK
  bootstrapper (`MddBootstrapInitialize2`) to locate a *machine-wide* runtime —
  which a self-contained app neither needs nor finds on the runtime-less runner.
  That call adds an unsatisfiable load-time import on
  `Microsoft.WindowsAppRuntime.Bootstrap.dll` (which `as_self_contained()` does not
  stage), so the exe dies at load with `0xC0000135` (DLL-not-found) and 0-byte
  output — exactly the failure first seen in issue #674. (Even if that DLL were
  staged, the bootstrapper fail-fasts headless with no machine-wide package —
  `0xC0000602`.) Dropping the call removes the import; the embedded `app.manifest`
  then activates the runtime app-local (reg-free). The DLLs that manifest declares
  must still sit next to `test_reactor_perf.exe` at process start, so
  `Stage-RustRuntime` in `Run-PerfBenchmark.ps1` stages and verifies them
  explicitly: both the Windows App SDK runtime MSIX payload and
  `Microsoft.Web.WebView2.Core.dll` (a manifest-declared SxS file that ships in the
  separate `Microsoft.Web.WebView2` package, mirroring upstream `deploy_webview2`).
  It is best-effort: if the Rust build, staging, or run fails the column reads `n/a`
  and the PR-vs-`main` comparison is unaffected. The WinUI3 column is the local
  `StressPerf.Direct` build. All three columns run on the Windows App SDK the pin
  deploys ([One Windows App SDK](#one-windows-app-sdk-for-every-table)). Staging only
  writes its completion marker once every runtime file was copied in that run and matches
  the payload byte for byte, so a DLL left by another runtime version can't pass for it.
  The current pin no longer calls `bootstrap()`, so that patch is a logged no-op
  there. CI also forces the port's `COLUMNS`/`ROWS` to the 70x70 of `StockDataSource`
  (older pins were 80x60; the current one already matches), so all three columns
  build the same tree and do the same work per tick (see
  [SPEC.md, Grid Layout](../SPEC.md#grid-layout)). Pass a checkout prepared the same
  way to `-RustRepo` when you compare locally:

  ```powershell
  . tests/stress_perf/ci/RustHarness.ps1
  # Deletes -Dir if it exists, then clones the pinned commit and patches it. Use a scratch path.
  Initialize-RustHarness -Dir C:\src\windows-rs-perf
  ```
- **Light UI cross-framework** (in `/perf`, NativeAOT section only, `aot-light` shard; a local run without `-Aot` labels the C# column as a JIT build) — the Rust port's two
  light workloads (`test_reactor_perf --workload tasks` and `--workload contexts`) against
  [`StressPerf.LightUi`](../StressPerf.LightUi/README.md), their C# Reactor port, from `main` and the
  PR. StocksGrid is dominated by WinUI's own layout and text rendering, so it barely shows
  framework overhead; these keep the UI small and time each scripted action **from dispatch to
  the end of the target component's commit**. One table per workload, one row per action:
  median (p95) commit ms for Rust, Reactor `main` and Reactor (this PR), plus a paired
  `main`-vs-PR Δ with a 95% CI. A collapsed table under each gives allocated bytes per action
  (Rust's allocator calls too; .NET has no allocation-call counter). Each exe runs
  `-LightWarmup` + `-LightReps` rounds interleaved on the shard's runner, alternating whether `main` or
  the PR goes first (an identical-code A/A run with `main` always first showed a 4-10% bias). With
  22 cells per comment, a cell is flagged only when its 95% CI clears &plusmn;5%, so chance noise stays
  unflagged. A `main` without the
  harness (before it merges) reads n/a with a note. Omitted when the PR harness produces no report.

## Keeping the Rust reference current

The pin in [`rust-ref.txt`](rust-ref.txt) keeps the Rust numbers comparable between runs, but it
has to move with `windows-reactor`. Left alone it once fell 655 commits behind windows-rs
`master` while the port changed its grid, window, layout and startup (#1914).
[`perf-rust-ref-bump.yml`](../../../.github/workflows/perf-rust-ref-bump.yml) proposes a bump
every Monday, or on demand from the Actions tab (with optional `ref`, `force` and `dry-run`
inputs):

1. **`detect`** (read-only token, no persisted credentials) runs
   [`Invoke-RustRefBump.ps1`](Invoke-RustRefBump.ps1). It resolves windows-rs `master`, stops if
   that matches the pin, fetches history back to the pin, applies the same patches `/perf`
   applies, and collects the `reactor_perf` commits and diff plus the `crates/libs/reactor`
   commit count and the Windows App SDK each pin deploys (`RUNTIME_VER`). A separate step then runs `Run-PerfBenchmark.ps1 -RustSmoke`, which uses the
   Rust column's own build, runtime staging and run code for one 5-second run and checks the
   report has every field the column shows. The job uses no actions (it clones this repo with
   plain `git`), so the upstream build has no Actions runtime token or JavaScript action to
   tamper with. The smoke result says it comes from the build under test, and only decides
   whether the PR opens as a draft.
2. **`publish`** (write token, clean checkout, never builds windows-rs) runs
   [`Publish-RustRefBump.ps1`](Publish-RustRefBump.ps1). It updates `rust-ref.txt`, force-pushes
   `bot/perf-rust-ref` with that one change, and opens or refreshes one PR (a draft if the
   smoke run failed). When Actions may not create PRs here, it keeps a "Perf Rust reference
   bump ready to open" issue with a one-click link instead, and closes that issue once a PR
   tracks the bump or the bump lands. It never merges. While the bump PR is open and someone
   else has pushed to the bot branch, it stops force-pushing it and leaves a note on the PR.
   Once that PR is merged or closed, the next run recreates the branch. Every push is leased
   to the head it inspected.

The pin lives in `rust-ref.txt` rather than in `perf-compare.yml` because the workflow token
can't push changes to workflow files.

Reviewing the bump PR is the part that can't be automated. Its body carries this checklist:

- If `reactor_perf/src/main.rs` changed the tree it builds, realign `StressPerf.Direct`,
  `StressPerf.Reactor`, `StressPerf.ReactorOptimized` and [SPEC.md](../SPEC.md#grid-layout) in
  the same PR. Compare grid size, window size and mode, root layout and scroll host, cell
  properties, and per-tick writes.
- If `reactor_perf/src/tasks.rs` or `contexts.rs` changed, realign
  [`StressPerf.LightUi`](../StressPerf.LightUi/README.md) in the same PR.
- Run `/perf` with the bot branch's workflow:
  `gh workflow run perf-compare.yml --ref bot/perf-rust-ref -f pr_number=<N>`. A `/perf`
  comment runs the default branch's workflow, which still reads the old pin.
- When the new pin deploys another Windows App SDK (the body's table shows old → new),
  `/perf` builds the C# harnesses on it automatically. Check in that `/perf` run that every
  harness still restores and builds on it before merging.
- Note that the Rust column baseline resets (and the StocksGrid one, if the C# harnesses moved).

Like the NuGet update PRs, a bump PR opened with the workflow token doesn't start CI by itself.
Close and reopen it, or push a commit. To preview a bump locally:

```powershell
pwsh tests/stress_perf/ci/Invoke-RustRefBump.ps1 -WorkDir C:\src\rrb -Smoke -BodyPath C:\src\rrb\body.md
```

## Variance: trust the delta, not the absolutes

GitHub-hosted runners are shared and heterogeneous — absolute numbers drift
between runs and machines. We do not own them, so the design leans on
**relative** measurement and several mitigations:

- **Same-runner A/B** — PR and `main` are built and measured on the *same*
  machine in the *same* shard job, so machine-class differences cancel. Shards
  run in parallel on different runners, so a Δ is never computed across shards.
- **Interleaving** — runs alternate `main, PR, main, PR, …` so slow time
  windows hit both sides roughly equally, and each `main`/PR pair is measured
  back-to-back so the **paired** delta cancels time-correlated drift.
- **Warm-up discard + 12 measured reps** — the first runs are dropped; 12 paired
  reps give the delta's confidence interval enough power to resolve a few-percent
  change (a 2-run median cannot — its run-to-run swing dwarfs the effect).
- **Paired 95% CI, not a fixed floor** — a change is called only when the 95% CI
  of the paired delta excludes 0. This adapts to the actual run-to-run noise
  instead of a blanket 4% threshold that both hid real sub-4% wins and accepted
  any sub-4% number as noise.
- **Pinned runtime** — High process priority, a high-performance power plan, a
  pinned **workstation / non-concurrent GC** (`DOTNET_gcServer=0`,
  `DOTNET_gcConcurrent=0`, applied identically to both sides), and `-PinAffinity`
  in CI, all restored afterward, plus a best-effort Defender exclusion.
- **Runner identity** — CPU / cores / RAM are recorded in the comment so the
  absolute numbers are read in context.

For the steadiest local numbers: close other apps, stay on AC power, and keep the
default `-Reps 12` (drop to e.g. `-Reps 3` only for a quick smoke run).

## Files here

| File | Role |
|---|---|
| [`Run-PerfBenchmark.ps1`](Run-PerfBenchmark.ps1) | Orchestrator — build, run, interleave, render. Used by both the workflow and humans. |
| [`PerfLib.ps1`](PerfLib.ps1) | Pure, side-effect-free helpers (parse, median, spread, paired-Δ 95% CI stats, direction-aware delta, micro-suite parse/compare, comment renderer, shard plan + merged comment) + the sticky-comment marker. |
| [`perf-shards.json`](perf-shards.json) | The `/perf` shard plan: which legs each parallel job runs, in which build. |
| [`Merge-PerfResults.ps1`](Merge-PerfResults.ps1) | Renders the sticky comment from every shard's `result.json` (the workflow's `comment` job). |
| [`RustHarness.ps1`](RustHarness.ps1) | The Rust reference: the [`rust-ref.txt`](rust-ref.txt) pin, the `reactor_perf` prep patches (shared by `/perf` and the weekly bump), the Windows App SDK the pin deploys, and the bump PR body. |
| [`Invoke-RustRefBump.ps1`](Invoke-RustRefBump.ps1) / [`Publish-RustRefBump.ps1`](Publish-RustRefBump.ps1) | The `detect` and `publish` halves of `perf-rust-ref-bump.yml`. |
| `PerfLib.Tests.ps1` / `RunPerfBenchmark.Tests.ps1` / `RustHarness.Tests.ps1` | Dependency-free unit tests for the helpers + orchestrator branching (run on a Linux runner via `perf-lib-tests.yml`). |
| [`PerfBench.ControlModel`](../../perf_bench/PerfBench.ControlModel) | The reconciler micro-suite (spec-047 M1–M13) the micro leg builds + runs per side. Lives under `tests/perf_bench/`; `/perf` consumes its JSON-Lines output. |

## Troubleshooting

- **Run crashes with `0xC000027B` during first-frame window activation.** That is a
  stowed XAML/compositor exception. Most often the box cannot composite a real
  WinUI window (headless server, no GPU/desktop session, or an RDP session
  without composition) — run from an interactive desktop session. **On an ARM64
  machine** it also happens when an **x64** harness runs under emulation; the
  runner builds for your host architecture by default (so ARM64 runs natively),
  but if you forced `-Platform x64` on ARM64, drop it or pass `-Platform ARM64`.
  The build and runtime are otherwise fine — `windows-latest` CI runners
  composite XAML correctly (the selftest/E2E jobs prove it).
- **`exe … not found`.** The self-contained build nests the exe under an arch +
  RID folder (`bin\<arch>\Release\<tfm>\win-<arch>\`); the script finds it
  recursively. If it is genuinely missing, check the `out/build-*.log` for the
  real `dotnet` error.
- **Rust column reads `n/a` with the harness exiting `0xC0000135`.** The
  self-contained `test_reactor_perf.exe` must not import the framework-dependent
  Windows App SDK bootstrapper. The workflow patches the harness `main()` to skip
  its `bootstrap()` call (alongside the `build.rs` → `as_self_contained()` patch);
  if upstream `windows-rs` moves that call and the patch's regex stops matching,
  the bootstrapper's load-time import on `Microsoft.WindowsAppRuntime.Bootstrap.dll`
  returns — and on the runtime-less runner the loader fails with `0xC0000135`. The
  "Prepare Rust harness" step prints `main.rs: no bootstrap() call to neutralize` when the
  patch finds no call. That is expected at the current pin, which no longer calls it, but
  together with a `0xC0000135` exit it means the call moved: re-point the regex in
  `Update-RustHarnessMainRs` (`RustHarness.ps1`) at it. See issue #674.
- **Scripts won't parse.** Use `pwsh` (PowerShell 7+), not `powershell.exe` 5.1.
