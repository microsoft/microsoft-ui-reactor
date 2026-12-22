# StressPerf.LightUi

C# Reactor ports of the two light-UI workloads in the Rust `windows-reactor` perf crate,
[`microsoft/windows-rs` `crates/tests/libs/reactor_perf`](https://github.com/microsoft/windows-rs/tree/master/crates/tests/libs/reactor_perf)
(`tasks.rs`, `contexts.rs`, options and report format from `main.rs`), at the revision
`.github/workflows/perf-compare.yml` pins as `RUST_REF`.

On the StocksGrid workload (4,900 `TextBlock`s) WinUI's own layout, text and render work
dominates each frame, so C# Reactor and the Rust port land on about the same renders/sec even
where their reconcile times differ (see the cross-framework table in a `/perf` comment). These
workloads keep the UI small and time each scripted action from dispatch to the end of its
commit, so the framework's own cost is what gets measured.

```powershell
dotnet publish tests/stress_perf/StressPerf.LightUi -c Release -p:Platform=x64 -r win-x64 -p:PerfCiSelfContained=true -o C:\perf\light
C:\perf\light\StressPerf.LightUi.exe --workload tasks --count 1000 --cycles 20
C:\perf\light\StressPerf.LightUi.exe --workload contexts --count 1000 --contexts 16 --provider-depth 8 --cycles 50
```

Publish to a short path (deep paths break the Windows App SDK bootstrap), leave the window
visible and don't interact with it during a run. `--headless` is accepted, as in the Rust
port, but the window still opens. The report is written next to the exe as
`StressPerf.LightUi.<workload>.report.txt`, in the Rust port's column layout, so
`Read-LightUiReport` in `tests/stress_perf/ci/PerfLib.ps1` parses both. A failed check writes
`StressPerf.LightUi.<workload>.error.txt` instead and exits 1. The `/perf` comment runs both
workloads in the `aot-light` shard next to the Rust exe (`-Legs LightUi` in
`tests/stress_perf/ci/Run-PerfBenchmark.ps1`).

## `--workload tasks`

A task list (`LazyVStack`, which is a WinUI `ItemsRepeater` in a `ScrollViewer`), a filter box,
a toolbar, a detail editor and a background-status component. A driver sends one message per
33 ms tick and waits for its commit before the next, replaying
`Select, Type, Type, Status, Filter, ClearFilter, UpdateRow, Reverse, Reverse, Close, Open, Status`
once as warmup and then `--cycles` times. 1100x750 DIP client area.

| Column | Meaning |
|---|---|
| `median_ms`, `p95_ms` | Message dispatch through the end of the render pass in which the target component's (workspace, detail or status) `UseEffect` ran |
| `mean_app_ms`, `app_bytes` | Reducer and `Render()` time and bytes within that interval |
| `mean_bytes` | Managed bytes allocated on the UI thread within that interval (`GC.GetAllocatedBytesForCurrentThread`) |
| `mean_calls` | `n/a`: .NET has no allocation-call counter (the Rust port counts allocator calls) |
| `mean_views` | Workspace, list, detail, status and row `Render()` calls through the following tick |

A second table, with rows starting `layout`, times forced `UpdateLayout()` passes on the window
content right after each commit (`median_ms`, `p95_ms`) and adds them to the commit time
(`commit+layout_median_ms`). It covers the rows the list realizes after a change, which the
commit interval excludes, without the idle wait for the next frame. There are two passes because
`LayoutUpdated` handlers run inside the first and can invalidate layout again (the list parks
recycled containers there). The Rust port has no such table, and `Read-LightUiReport`'s column
pattern skips these rows (`PerfLib.Tests.ps1` checks that).

## `--workload contexts`

`--count` retained leaf components, each reading all `--contexts` values. The root provides
every context; each leaf also provides its own value for the first `--provider-depth` of them.
The driver alternates a broad update (the root's values change) and a local one (one leaf's
own state), waits for the target's commit, checks that the expected number of leaves
re-rendered, and excludes one broad/local warmup cycle. 700x500 DIP client area at (100, 100).
`median_live` is `GC.GetTotalMemory(false)`, which includes garbage not yet collected;
private bytes and working set come from `GetProcessMemoryInfo` at the following tick.

## Differences from the Rust port

The tree, sizes, script, warmup and timing boundaries follow the Rust files. These
differ, because the frameworks do:

- **The interval ends at the end of the render pass.** The Rust port stops the clock in the
  target's post-commit effect, after its native property writes. Reactor flushes a nested
  component's effects right after its `Render()`, before its output is reconciled onto WinUI,
  so stopping there would leave those writes out (#1918). The effect only marks the action; the clock
  stops in `ReactorHost.OnRenderComplete` for that pass. Layout, virtualized row realization
  and presentation still come after.
- **Messages are reducer dispatches.** A Rust component handles a message in `update` on a
  later dispatcher turn. Here each component's message is its `UseReducer` dispatch, which runs
  the reducer at once and queues the render. Both are inside the measured interval.
- **Providers.** Rust nests one provider node per overridden context. `.Provide()` merges every
  value an element provides into one dictionary, so each leaf has one provider holding
  `--provider-depth` values. The values each leaf reads are the same.
- **`Forest` renders with the root and reuses its tree.** Reactor's component memo skip does
  not look for context consumers below a skipped component, so with the default `ShouldUpdate`
  a broad update would commit with no leaf updated (they catch up on the next pass that renders
  `Forest`) and the leaf-count check fails (#1917). `Forest` opts out of the memo skip, and returns the
  tree it built on its first render, as Rust's `Forest` keeps its one view. The reconciler skips
  each unchanged leaf by reference, and its context check sends through only the leaves whose
  consumed values changed.
- **Every pass renders the root.** `ReactorHost` re-runs the root component on every render pass,
  and a component's state change also marks its ancestor components, so on `Type` and `Status`
  the workspace re-renders (view count 1) where the Rust port renders only the detail or status
  component. This is Reactor's behaviour, measured as is.
- **Key revision.** Reactor's keyed list diffs keys itself, so the model's `KeyRevision` is
  computed (same work as the Rust model) but nothing reads it.
- **Bytes.** Rust counts process-wide Rust allocator traffic; C# counts managed allocations on
  the UI thread, where every measured interval starts and ends. Neither counts WinUI's native
  allocations.
