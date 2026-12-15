# Brush write experiment

Measures what the modifier apply arms cost when a re-render declares a fresh brush (spec 067
§6.6, §13 Q5). Every cell is a `TextBlock` with a fluent `.Foreground("<name>")`, which allocates a
new `SolidColorBrush` per render, and every update forces a non-skipped update on every cell.

| Flag | Values |
|---|---|
| `--brush` | `equal` (colour never changes), `different` (every cell flips every update), `mixed` (half flip) |
| `--force` | `text` (the forcing change is the text, so the cell re-renders anyway) or `id` (`AutomationId`, no render of its own) |
| `--probe` | counts `Foreground` property changes per update, to check a build writes what you think it writes |

Updates run from `CompositionTarget.Rendering`, one per frame and only after the previous one has
reconciled, so updates per second is the whole UI-thread cost of an update. `avgDiffMs` is the
reconcile phase alone (`OnRenderComplete`).

## Reproduce

Build the harness in this tree and in a baseline worktree, then run paired, interleaved reps:

```powershell
git worktree add --detach C:\src\reactor-base origin/main
Copy-Item -Recurse tests\perf_bench\PerfBench.BrushWrite C:\src\reactor-base\tests\perf_bench\
foreach ($root in '.', 'C:\src\reactor-base') {
    dotnet build "$root\tests\perf_bench\PerfBench.BrushWrite\BrushWrite.Reactor.csproj" -c Release -p:Platform=x64
}
$rel = 'tests\perf_bench\PerfBench.BrushWrite\bin\x64\Release\net10.0-windows10.0.22621.0\BrushWrite.Reactor.exe'
pwsh tests\perf_bench\PerfBench.BrushWrite\run-paired.ps1 -BaseExe "C:\src\reactor-base\$rel" -HeadExe (Resolve-Path $rel) -Probe
```

The script alternates which build runs first in each rep and prints, per mode, both means and the
paired per-rep percent change with a 95% t interval (`Get-PerfPairedDeltaStats` from
`tests/stress_perf/ci/PerfLib.ps1`). `-SummarizeOnly -Out <file>` re-reads an earlier results file.
On a busy machine the intervals get wide; a hosted runner is quieter. Pass
`-p:PerfCiSelfContained=true` to build a runner-friendly self-contained exe (it lands under `win-x64\`).
