<#
.SYNOPSIS
    Pure, dot-source-able helpers for the on-demand /perf comparison workflow
    (.github/workflows/perf-compare.yml).

.DESCRIPTION
    These functions have no side effects beyond Write-Warning so they can be
    unit-tested locally without running a WinUI harness:

      Read-HarnessMetrics       parse one run's {AppName}.metrics.json (preferred)
                                or fall back to {AppName}.report.txt.
      Get-PerfMedian            median of a numeric sample.
      Get-PerfRelativeSpreadPct (max-min)/|median| as a percent — run-to-run noise.
      Measure-PerfRuns          median + spread across N per-run metric objects.
      Get-PerfDelta             signed %, direction-aware, with a noise band.
      Format-PerfComment        the sticky two-table markdown comment.

    The four headline metrics (Release build, StocksGrid workload):
      Renders/sec      higher is better
      Avg Reconcile ms lower is better
      Avg Diff ms      lower is better
      Avg Memory MB    lower is better
#>

Set-StrictMode -Version Latest

# Hidden marker used to find + update-in-place the sticky PR comment.
$script:PerfCommentMarker = '<!-- reactor-perf-compare -->'

# Headline metric table spec, shared by the comment renderer.
$script:PerfMetricSpec = @(
    [pscustomobject]@{ Key = 'RendersPerSec';  Label = 'Renders/sec';       LowerIsBetter = $false; Digits = 2; Arrow = [char]0x2191 } # up
    [pscustomobject]@{ Key = 'AvgReconcileMs'; Label = 'Avg Reconcile (ms)'; LowerIsBetter = $true;  Digits = 1; Arrow = [char]0x2193 } # down
    [pscustomobject]@{ Key = 'AvgDiffMs';      Label = 'Avg Diff (ms)';      LowerIsBetter = $true;  Digits = 1; Arrow = [char]0x2193 }
    [pscustomobject]@{ Key = 'AvgMemoryMB';    Label = 'Avg Memory (MB)';    LowerIsBetter = $true;  Digits = 1; Arrow = [char]0x2193 }
)

# Allocation metric table spec (Reactor main-vs-PR only — there is no meaningful
# cross-framework allocation comparison). Lower is better for both. These move
# directly when an allocation-reduction PR lands, where the mean-ms / working-set
# headline metrics above are largely insensitive. Emitted by PerfTracker as
# allocBytesPerRender / gen0PerKRenders; absent (n/a) for harness builds that
# predate the metric (e.g. a PR head opened before this gate merged).
$script:PerfAllocMetricSpec = @(
    [pscustomobject]@{ Key = 'AllocBytesPerRender'; Label = 'Alloc bytes/render';   LowerIsBetter = $true; Digits = 0; Arrow = [char]0x2193 }
    [pscustomobject]@{ Key = 'Gen0PerKRenders';     Label = 'Gen0 GC / 1k renders'; LowerIsBetter = $true; Digits = 2; Arrow = [char]0x2193 }
)

# Minimum-effect band (percent) for the micro-suite ALLOC flag. Even though the micro
# runs are now rep-interleaved (PR5b: a fresh process per rep randomizes the
# process-to-process alloc offset on non-deterministic benches -- dispatcher /
# background-thread allocations, e.g. M5 "Dispatch_Switch_Warm" measured 6/6 distinct
# alloc values per rep -- into the paired variance instead of a constant bias), a
# residual PER-OP offset survives and scales as offset/iterations: the band that held
# at 10000 inner iterations is correspondingly tighter now that PR5a/PR5c run the suite
# at 2000 iters to fit the CI budget. Requiring the paired CI to clear +-this band
# absorbs that residual offset while still catching real structural alloc changes
# (several percent to many-x). Set to 0 to restore the pure "CI excludes 0" rule.
#
# PROVISIONAL VALUE: 3.0 is a deliberately conservative interim hedge (<= the ns band)
# chosen to avoid a latent false-flag at 2000 iters. Like the ns band it MUST be reset
# from a real-CI identical-binary interleaved A/B at the live iteration count (which can
# only run once this harness is on the default branch, since /perf builds it from main);
# that post-merge calibration is expected to TIGHTEN it back toward the true offset.
$script:MicroAllocMinEffectPct = 3.0

# Minimum-effect band (percent) for the micro-suite ns/op flag, applied ONLY when the
# ns flag is armed (see $MicroNsAutoFlag). ns is noisier than the deterministic alloc
# metric even once rep-interleaved — a fresh process per rep randomizes the
# process-to-process timing offset into the paired variance rather than leaving it a
# constant bias, but residual cold-JIT / scheduling jitter remains. Both bands are now
# PROVISIONALLY set to the same conservative interim value; ns is expected to stay >=
# alloc once calibrated (alloc is the more deterministic axis). Per the arming gate it must be
# recalibrated from a real-CI identical-binary interleaved A/B (which can only run after
# the interleave is on main, since /perf builds the harness from the default branch)
# so the ns CI stays within +-band for an unchanged diff before the flag goes live.
$script:MicroNsMinEffectPct = 3.0

# Master switch promoting the micro ns/op delta from informational to a flagged signal.
# DORMANT ($false) by default: the row Status tracks allocated bytes/op only (v1
# behaviour), and the ns column is shown for context but never drives a verdict. The
# rep-level interleave that makes the ns paired CI unbiased ships with this OFF; arming
# it ($true) is a deliberate, separately-ratified one-line follow-up gated on the
# real-CI identical-binary band calibration above. Arming is MEASUREMENT-ONLY — it
# changes /perf verdict labels, never what merges.
$script:MicroNsAutoFlag = $false

# Canonical reconciler micro-suite size: the FULL emitted comparison set. That is the
# spec-047 M1-M13 set, the M14 DSL-cascade alloc instrument (PR #665), PLUS 3 supplementary
# benches (ids OAlloc / OUpdate / C207), plus IH1-IH6 ItemsHost and KX1-KX4 keyed-exit benches, that
# BenchCatalog.All also runs for `--variant Reactor`. The source of truth is
# tests/perf_bench/PerfBench.ControlModel/Benches/AllBenches.cs (BenchCatalog.All); there is
# NO bench-id allowlist in Read-MicroBenchResults, so every Reactor 'ok' row is compared and a
# healthy run produces exactly this many paired rows. FEWER means one or more benches errored
# or were filtered on a side and dropped from the paired comparison; Format-PerfMicroSection
# surfaces that as a visible "N/<this>" note rather than silently rendering a short table that
# is indistinguishable from a clean full run. A drift-guard test (RunPerfBenchmark.Tests)
# asserts this equals the BenchCatalog.All count so the two can't silently diverge -- keep them
# in sync when the suite changes.
$script:MicroExpectedBenchCount = 37

function ConvertTo-PerfDouble {
    <#
    .SYNOPSIS Culture-tolerant parse of a captured numeric string, or $null.
    #>
    param([string]$Raw)
    if ([string]::IsNullOrWhiteSpace($Raw)) { return $null }
    # Harness report numbers carry no thousands separators, so a comma can only
    # be a decimal separator emitted under a comma-decimal culture — normalise it.
    $norm = ($Raw.Trim() -replace ',', '.')
    [double]$val = 0
    $ok = [double]::TryParse(
        $norm,
        [System.Globalization.NumberStyles]::Float,
        [System.Globalization.CultureInfo]::InvariantCulture,
        [ref]$val)
    if ($ok) { return $val }
    return $null
}

function Get-PerfReportField {
    param([string]$Text, [string]$Pattern, [switch]$AsInt)
    $m = [regex]::Match($Text, $Pattern)
    if (-not $m.Success) { return $null }
    $val = ConvertTo-PerfDouble $m.Groups[1].Value
    if ($null -eq $val) { return $null }
    if ($AsInt) { return [int][math]::Round($val) }
    return $val
}

function Read-HarnessMetrics {
    <#
    .SYNOPSIS
        Normalised metrics for one harness run. Prefers {AppName}.metrics.json
        (emitted by --json); falls back to {AppName}.report.txt regex parsing
        for harness builds/variants that predate --json (e.g. StressPerf.Direct).
    .OUTPUTS
        PSCustomObject with RendersPerSec, AvgReconcileMs, AvgDiffMs,
        AvgMemoryMB, TotalRenders, DurationSeconds (any of which may be $null
        when not applicable), and Source ('json' | 'report' | 'none').
    #>
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Directory,
        [Parameter(Mandatory)][string]$AppName
    )

    $result = [pscustomobject]@{
        AppName             = $AppName
        RendersPerSec       = $null
        AvgReconcileMs      = $null
        AvgDiffMs           = $null
        AvgMemoryMB         = $null
        AllocBytesPerRender = $null
        Gen0PerKRenders     = $null
        Gen0                = $null
        Gen1                = $null
        Gen2                = $null
        TotalRenders        = $null
        DurationSeconds     = $null
        Source              = 'none'
    }

    $jsonPath   = Join-Path $Directory ("{0}.metrics.json" -f $AppName)
    $reportPath = Join-Path $Directory ("{0}.report.txt" -f $AppName)

    if (Test-Path -LiteralPath $jsonPath) {
        try {
            $j = Get-Content -LiteralPath $jsonPath -Raw | ConvertFrom-Json
            # Every field below is always emitted by GetMetricsJson, so a missing
            # or null one means a partial write or a schema mismatch. Reject the
            # JSON and fall back to report.txt rather than coerce null -> 0 and
            # surface a misleading metric / delta.
            $required = 'rendersPerSec', 'avgReconcileMs', 'avgDiffMs', 'avgMemoryMB', 'totalRenders', 'durationSeconds'
            $missing = @($required | Where-Object {
                    $p = $j.PSObject.Properties[$_]
                    (-not $p) -or ($null -eq $p.Value)
                })
            if ($missing.Count -gt 0) {
                Write-Warning "Read-HarnessMetrics: '$jsonPath' is missing/null field(s): $($missing -join ', '); falling back to report.txt."
            }
            else {
                $result.RendersPerSec   = [double]$j.rendersPerSec
                $result.AvgReconcileMs  = [double]$j.avgReconcileMs
                $result.AvgDiffMs       = [double]$j.avgDiffMs
                $result.AvgMemoryMB     = [double]$j.avgMemoryMB
                $result.TotalRenders    = [int]$j.totalRenders
                $result.DurationSeconds = [double]$j.durationSeconds
                # Optional allocation fields (added after the headline four). Read
                # when present so a PR head that predates them still parses via the
                # required-set above (its alloc cells just read n/a) instead of being
                # rejected. Guarded with PSObject.Properties for Set-StrictMode.
                if ($j.PSObject.Properties['allocBytesPerRender'] -and $null -ne $j.allocBytesPerRender) { $result.AllocBytesPerRender = [double]$j.allocBytesPerRender }
                if ($j.PSObject.Properties['gen0PerKRenders'] -and $null -ne $j.gen0PerKRenders) { $result.Gen0PerKRenders = [double]$j.gen0PerKRenders }
                if ($j.PSObject.Properties['gen0'] -and $null -ne $j.gen0) { $result.Gen0 = [int]$j.gen0 }
                if ($j.PSObject.Properties['gen1'] -and $null -ne $j.gen1) { $result.Gen1 = [int]$j.gen1 }
                if ($j.PSObject.Properties['gen2'] -and $null -ne $j.gen2) { $result.Gen2 = [int]$j.gen2 }
                $result.Source          = 'json'
                return $result
            }
        }
        catch {
            Write-Warning "Read-HarnessMetrics: '$jsonPath' is not valid JSON ($($_.Exception.Message)); falling back to report.txt."
        }
    }

    if (-not (Test-Path -LiteralPath $reportPath)) {
        Write-Warning "Read-HarnessMetrics: no metrics.json or report.txt for '$AppName' in '$Directory'."
        return $result
    }

    $text = Get-Content -LiteralPath $reportPath -Raw
    $result.Source          = 'report'
    $result.TotalRenders    = Get-PerfReportField $text 'Total Renders:\s*([0-9][0-9.,]*)' -AsInt
    $result.DurationSeconds = Get-PerfReportField $text 'Duration:\s*([0-9][0-9.,]*)\s*s'
    # Reconcile / Diff lines only exist for declarative (Reactor) variants;
    # imperative WinUI3 (StressPerf.Direct) omits them -> stay $null (n/a).
    $result.AvgReconcileMs  = Get-PerfReportField $text 'Avg Reconcile:\s*([0-9][0-9.,]*)\s*ms'
    $result.AvgDiffMs       = Get-PerfReportField $text 'Avg Diff:\s*([0-9][0-9.,]*)\s*ms'
    $result.AvgMemoryMB     = Get-PerfReportField $text 'Avg Memory:\s*([0-9][0-9.,]*)\s*MB'
    # Optional allocation lines: absent in pre-metric harness builds and in the
    # Rust port's report.txt, so they stay $null (n/a) there.
    $result.AllocBytesPerRender = Get-PerfReportField $text 'Alloc/render:\s*([0-9][0-9.,]*)\s*bytes'
    $result.Gen0PerKRenders     = Get-PerfReportField $text 'Gen0/Krender:\s*([0-9][0-9.,]*)'
    $gcm = [regex]::Match($text, 'GC Gen0/1/2:\s*([0-9]+)\s*/\s*([0-9]+)\s*/\s*([0-9]+)')
    if ($gcm.Success) {
        $result.Gen0 = [int]$gcm.Groups[1].Value
        $result.Gen1 = [int]$gcm.Groups[2].Value
        $result.Gen2 = [int]$gcm.Groups[3].Value
    }

    if ($null -ne $result.TotalRenders -and $null -ne $result.DurationSeconds -and $result.DurationSeconds -gt 0) {
        $result.RendersPerSec = [math]::Round($result.TotalRenders / $result.DurationSeconds, 4)
    }
    return $result
}

function Get-PerfRustSmokeMissing {
    <#
    .SYNOPSIS
        Names of the report.txt fields the Rust column needs that a run did not produce,
        empty when the run is usable. Used by `Run-PerfBenchmark.ps1 -RustSmoke`.
    .DESCRIPTION
        The Rust port has no --json mode, so its metrics must come from
        StressPerf.Reactor.report.txt (Source 'report'). The cross-framework table shows
        renders/sec (Total Renders / Duration, both > 0), Avg Reconcile, Avg Diff and
        Avg Memory, so each must parse.
    #>
    param($Metrics)
    $fields = 'TotalRenders', 'DurationSeconds', 'AvgReconcileMs', 'AvgDiffMs', 'AvgMemoryMB'
    if ($null -eq $Metrics -or $Metrics.Source -ne 'report') { return @(@('report.txt') + $fields) }
    $missing = [System.Collections.Generic.List[string]]::new()
    foreach ($f in $fields) {
        $v = $Metrics.$f
        if ($null -eq $v -or (($f -eq 'TotalRenders' -or $f -eq 'DurationSeconds') -and $v -le 0)) { $missing.Add($f) }
    }
    return @($missing)
}

function Get-PerfMedian {
    param([Parameter(ValueFromPipeline)][AllowNull()][double[]]$Values)
    $v = @($Values | Where-Object { $null -ne $_ })
    if ($v.Count -eq 0) { return $null }
    $sorted = @($v | Sort-Object)
    $n = $sorted.Count
    if ($n % 2 -eq 1) { return [double]$sorted[[int][math]::Floor($n / 2)] }
    return ([double]$sorted[$n / 2 - 1] + [double]$sorted[$n / 2]) / 2.0
}

function Get-PerfRelativeSpreadPct {
    <#
    .SYNOPSIS Run-to-run dispersion (max-min)/|median| as a percent. 0 for <2 samples.
    #>
    param([AllowNull()][double[]]$Values)
    $v = @($Values | Where-Object { $null -ne $_ })
    if ($v.Count -lt 2) { return 0.0 }
    $min = ($v | Measure-Object -Minimum).Minimum
    $max = ($v | Measure-Object -Maximum).Maximum
    $med = Get-PerfMedian $v
    if ($null -eq $med -or $med -eq 0) { return 0.0 }
    return [math]::Round((($max - $min) / [math]::Abs($med)) * 100.0, 1)
}

function Get-StudentTCritical {
    <#
    .SYNOPSIS
        Two-sided 95% Student-t critical value for the given degrees of freedom.
        Exact hard-coded table for df 1..30, then a CONSERVATIVE step function
        for df > 30 — keeps PerfLib dependency-free.
    .DESCRIPTION
        t(.975, df) decreases monotonically in df, so for any df in a band
        (a, b] the largest true value occurs at the small-df edge. Each band
        therefore returns t(.975, a) (the value at its left edge), which is
        >= the true critical value for every df it covers. This guarantees the
        resulting CI half-width is never understated (we never flag a delta as
        significant on too-narrow an interval); it is mildly conservative within
        a band. The default reps (12 -> df=11) land in the exact table, so this
        only matters if someone runs >31 reps.
    #>
    param([int]$Df)
    if ($Df -lt 1) { return [double]::NaN }
    $t = @(
        12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228,
        2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086,
        2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042
    )
    if ($Df -le 30) { return [double]$t[$Df - 1] }
    # Step down using each band's left-edge t(.975) value (>= true across the band).
    if ($Df -le 35) { return 2.042 }   # t(30)
    if ($Df -le 40) { return 2.030 }   # t(35)
    if ($Df -le 45) { return 2.021 }   # t(40)
    if ($Df -le 50) { return 2.014 }   # t(45)
    if ($Df -le 60) { return 2.009 }   # t(50)
    if ($Df -le 70) { return 2.000 }   # t(60)
    if ($Df -le 80) { return 1.994 }   # t(70)
    if ($Df -le 90) { return 1.990 }   # t(80)
    if ($Df -le 100) { return 1.987 }  # t(90)
    if ($Df -le 120) { return 1.984 }  # t(100)
    if ($Df -le 150) { return 1.980 }  # t(120)
    if ($Df -le 200) { return 1.976 }  # t(150)
    if ($Df -le 300) { return 1.972 }  # t(200)
    if ($Df -le 500) { return 1.968 }  # t(300)
    if ($Df -le 1000) { return 1.965 } # t(500)
    return 1.962                       # t(1000); asymptote -> 1.960
}

function Get-PerfPairedDeltaStats {
    <#
    .SYNOPSIS
        Paired per-iteration percent-change statistics for two index-aligned
        samples (Baseline run i vs Candidate run i, as collected interleaved).
        Returns $null when fewer than 2 valid pairs survive (a CI needs >= 2).
    .DESCRIPTION
        For each index i where both samples are non-null and the baseline is
        non-zero, the per-pair change is ((cand_i - base_i) / |base_i|) * 100.
        Reports N, the mean / median change, the sample standard deviation, the
        standard error, and a two-sided 95% confidence interval for the MEAN
        change (mean +/- t(.975, N-1) * SE). The interval excluding 0 is the
        data-driven "is this a real change?" test that replaces a fixed % floor.
        All fields are returned at full precision (no rounding) because callers
        gate significance on them; round only when formatting for display.
    .OUTPUTS
        PSCustomObject { N; MeanPct; MedianPct; SdPct; SePct; CiLowPct; CiHighPct;
        CiHalfWidthPct } or $null.
    #>
    param(
        [AllowNull()][object[]]$BaselineSamples,
        [AllowNull()][object[]]$CandidateSamples
    )
    if ($null -eq $BaselineSamples -or $null -eq $CandidateSamples) { return $null }
    $n = [math]::Min($BaselineSamples.Count, $CandidateSamples.Count)
    $deltas = [System.Collections.Generic.List[double]]::new()
    for ($i = 0; $i -lt $n; $i++) {
        $b = $BaselineSamples[$i]
        $c = $CandidateSamples[$i]
        if ($null -eq $b -or $null -eq $c) { continue }
        $bd = [double]$b
        $cd = [double]$c
        if ($bd -eq 0) { continue }
        $deltas.Add((($cd - $bd) / [math]::Abs($bd)) * 100.0)
    }
    if ($deltas.Count -lt 2) { return $null }
    $cnt = $deltas.Count
    $mean = ($deltas | Measure-Object -Average).Average
    $ss = 0.0
    foreach ($d in $deltas) { $ss += ($d - $mean) * ($d - $mean) }
    $sd = [math]::Sqrt($ss / ($cnt - 1))
    $se = $sd / [math]::Sqrt($cnt)
    $half = (Get-StudentTCritical -Df ($cnt - 1)) * $se
    # Full precision on purpose: Get-PerfDelta gates significance/direction on
    # these values, so rounding here (e.g. a CI bound of 0.004 -> 0.00) could
    # silently flip a real change to "noise". Rounding is a display concern and
    # happens at format time (Format-PerfDeltaCell / Get-PerfDelta display fields).
    return [pscustomobject]@{
        N              = $cnt
        MeanPct        = $mean
        MedianPct      = Get-PerfMedian ([double[]]$deltas.ToArray())
        SdPct          = $sd
        SePct          = $se
        CiLowPct       = $mean - $half
        CiHighPct      = $mean + $half
        CiHalfWidthPct = $half
    }
}

function Measure-PerfRuns {
    <#
    .SYNOPSIS
        Collapse N per-run metric objects (from Read-HarnessMetrics) into a
        single object carrying the median of each metric plus a "<Key>Spread"
        relative-dispersion percent.
    #>
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Runs)

    $keys = 'RendersPerSec', 'AvgReconcileMs', 'AvgDiffMs', 'AvgMemoryMB',
            'AllocBytesPerRender', 'Gen0PerKRenders', 'Gen0', 'Gen1', 'Gen2',
            'TotalRenders', 'DurationSeconds'
    $agg = [ordered]@{ RunCount = @($Runs).Count }
    foreach ($k in $keys) {
        # Ordered per-run values WITH $null placeholders preserved (and tolerant of
        # run objects that lack a key, e.g. a variant that predates the metric), so
        # a paired analysis downstream can zip Baseline run i against Candidate run i
        # by index. Get-PerfPairedDeltaStats skips any pair with a null/zero side.
        $ordered = @($Runs | ForEach-Object { if ($_.PSObject.Properties[$k]) { $_.$k } else { $null } })
        $vals = @($ordered | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ })
        $agg[$k] = Get-PerfMedian $vals
        $agg["${k}Spread"] = Get-PerfRelativeSpreadPct $vals
        $agg["${k}Samples"] = $ordered
    }
    return [pscustomobject]$agg
}

function Get-PerfDelta {
    <#
    .SYNOPSIS
        Signed percent change of Candidate vs Baseline, direction-aware. Status is
        one of: better | worse | noise | na.
    .DESCRIPTION
        Preferred path (when per-iteration samples are supplied): a paired 95%
        confidence interval over the per-pair percent deltas. The change is flagged
        better/worse ONLY when that CI excludes 0 — the data-driven band that
        replaces the fixed % floor. DeltaPct is the mean paired change; CiLowPct /
        CiHighPct / N describe the interval.

        Fallback path (no samples, e.g. legacy callers / unit tests): the point
        delta of the scalar Baseline/Candidate vs a max(NoiseFloorPct, SpreadPct)
        noise band.
    .PARAMETER NoiseFloorPct
        Absolute floor for the fallback "within noise" band (default 4%). Unused on
        the sample/CI path.
    .PARAMETER SpreadPct
        Run-to-run dispersion for this metric; the fallback band is
        max(NoiseFloorPct, SpreadPct).
    .PARAMETER BaselineSamples / CandidateSamples
        Index-aligned per-run values (with $null placeholders) for the paired CI.
    .PARAMETER RequirePairedCI
        When set, the paired 95% CI is the ONLY admissible flag: if fewer than 2
        aligned pairs survive (so Get-PerfPairedDeltaStats returns $null) the result
        is 'na' rather than the point-delta vs % -floor fallback. Used by the
        micro-suite, whose contract is "flag only when the paired CI excludes 0" —
        without it a single surviving pair (e.g. after later reps error out and are
        filtered) would be flagged better/worse off one sample with N=$null. The
        macro path leaves it off and keeps the legacy point-delta fallback.
    .PARAMETER MinEffectPct
        Minimum effect size (percent) for a paired-CI flag. The change is flagged
        better/worse only when the 95% CI lies ENTIRELY beyond +-MinEffectPct, not
        merely beyond 0. Default 0 keeps the pure "CI excludes 0" rule (macro path).
        The micro-suite passes a small band (~1%) on the ALLOC delta because the
        per-side micro runs are not rep-interleaved: a sub-1% systematic
        process-to-process alloc offset (dispatcher / background-thread allocations
        on benches like M5 are not bit-deterministic) can make the tight
        within-process CI exclude 0 on identical code. Requiring >= MinEffectPct
        absorbs that offset while still catching real structural alloc changes,
        which are multiple percent to many-x. This is NOT the blanket point-delta
        floor PR1 removed: it is a CI-vs-band test, applied only to the
        non-interleaved micro alloc metric.
    #>
    param(
        [AllowNull()]$Baseline,
        [AllowNull()]$Candidate,
        [Parameter(Mandatory)][bool]$LowerIsBetter,
        [double]$NoiseFloorPct = 4.0,
        [double]$SpreadPct = 0.0,
        [AllowNull()][object[]]$BaselineSamples,
        [AllowNull()][object[]]$CandidateSamples,
        [switch]$RequirePairedCI,
        [double]$MinEffectPct = 0.0
    )
    if ($null -eq $Baseline -or $null -eq $Candidate -or [double]$Baseline -eq 0) {
        return [pscustomobject]@{ DeltaPct = $null; Status = 'na'; Improved = $null; CiLowPct = $null; CiHighPct = $null; N = $null }
    }
    $b = [double]$Baseline
    $c = [double]$Candidate
    $deltaPct = (($c - $b) / [math]::Abs($b)) * 100.0

    # Preferred: paired CI over the per-iteration deltas. Significant only when the
    # 95% CI excludes 0 — the data-driven band that replaces the fixed % floor.
    $stats = Get-PerfPairedDeltaStats -BaselineSamples $BaselineSamples -CandidateSamples $CandidateSamples
    if ($null -ne $stats) {
        # Decide direction + significance on FULL-PRECISION stats. Rounding is a
        # display-only concern: a CI bound like 0.004 must not round to 0.00 and
        # silently flip a genuine change to "noise". The returned CI fields are
        # rounded to 2dp for presentation; the cell format rounds again to 1dp.
        $meanPct = [double]$stats.MeanPct
        $ciLow = [double]$stats.CiLowPct
        $ciHigh = [double]$stats.CiHighPct
        $improved = if ($LowerIsBetter) { $meanPct -lt 0 } else { $meanPct -gt 0 }
        # Flag only when the CI lies entirely beyond +-MinEffectPct (default 0 => the
        # pure "excludes 0" rule). The micro alloc path passes a small band so a
        # sub-band process-to-process offset on non-deterministic benches reads noise.
        $ciExcludesBand = ($ciLow -gt $MinEffectPct) -or ($ciHigh -lt -$MinEffectPct)
        $status = if (-not $ciExcludesBand) { 'noise' } elseif ($improved) { 'better' } else { 'worse' }
        return [pscustomobject]@{
            DeltaPct  = [math]::Round($meanPct, 1)
            Status    = $status
            Improved  = $improved
            CiLowPct  = [math]::Round($ciLow, 2)
            CiHighPct = [math]::Round($ciHigh, 2)
            N         = $stats.N
        }
    }

    # Micro-suite contract: with < 2 rep-aligned pairs there is no admissible CI, so
    # report 'na' rather than flag a lone surviving pair off the point-delta fallback.
    if ($RequirePairedCI) {
        return [pscustomobject]@{ DeltaPct = $null; Status = 'na'; Improved = $null; CiLowPct = $null; CiHighPct = $null; N = $null }
    }

    # Fallback: point delta vs a max(floor, spread) noise band.
    $improved = if ($LowerIsBetter) { $deltaPct -lt 0 } else { $deltaPct -gt 0 }
    $band = [math]::Max($NoiseFloorPct, $SpreadPct)
    $status = if ([math]::Abs($deltaPct) -lt $band) { 'noise' } elseif ($improved) { 'better' } else { 'worse' }
    return [pscustomobject]@{ DeltaPct = [math]::Round($deltaPct, 1); Status = $status; Improved = $improved; CiLowPct = $null; CiHighPct = $null; N = $null }
}

function Format-PerfNumber {
    param([AllowNull()]$Value, [int]$Digits = 1)
    if ($null -eq $Value) { return 'n/a' }
    # Digits=0 (used by the alloc-bytes metric) must render a clean integer — a
    # "0.<zeros>" format with zero zeros collapses to "0." and emits a trailing
    # dot ("52000."), so format integers with a plain "0" pattern instead.
    $d = [math]::Max(0, $Digits)
    $rounded = [math]::Round([double]$Value, $d)
    $fmt = if ($d -le 0) { '0' } else { "0.$('0' * $d)" }
    return $rounded.ToString($fmt, [System.Globalization.CultureInfo]::InvariantCulture)
}

function Format-PerfDeltaCell {
    param([pscustomobject]$Delta)
    if ($null -eq $Delta.DeltaPct) { return '—' }
    $s = ('{0:+0.0;-0.0;0.0}' -f $Delta.DeltaPct)
    $cell = "$s%"
    # Append the 95% CI of the paired delta when present. Set-StrictMode-safe
    # property probe so legacy callers passing only DeltaPct still render a bare %.
    if (($Delta.PSObject.Properties['CiLowPct']) -and ($null -ne $Delta.CiLowPct) -and
        ($Delta.PSObject.Properties['CiHighPct']) -and ($null -ne $Delta.CiHighPct)) {
        $lo = ('{0:+0.0;-0.0;0.0}' -f $Delta.CiLowPct)
        $hi = ('{0:+0.0;-0.0;0.0}' -f $Delta.CiHighPct)
        $cell += " <sub>95% CI [$lo, $hi]</sub>"
    }
    return $cell
}

function Get-PerfStatusGlyph {
    param([string]$Status)
    switch ($Status) {
        'better' { return [char]0x2705 + ' improvement' }                       # checkmark
        'worse'  { return [char]0x26A0 + [char]0xFE0F + ' regression' }          # warning
        'noise'  { return [char]0x2248 + ' within noise' }                       # almost-equal
        'mixed'  { return [char]0x2195 + [char]0xFE0F + ' mixed' }               # up-down arrow
        default  { return '—' }
    }
}

# ── Reconciler micro-suite (PerfBench.ControlModel) ──────────────────────────
# /perf's macro StocksGrid workload is render-bound and WinUI-diluted, so it can
# neither resolve small Core/Reconciler time deltas nor see allocation changes.
# The PerfBench.ControlModel micro-suite (spec-047 M1-M13) runs the production
# `--variant Reactor` control-model path as a headless loop bracketed by
# per-thread alloc + GC counters at ns-resolution, with no render pipeline in the
# measured region. These helpers parse its JSON-Lines output and compute the
# PR-vs-main paired delta per bench, reusing the same CI machinery as the macro
# table (Get-PerfDelta / Get-PerfPairedDeltaStats).

function Read-MicroBenchResults {
    <#
    .SYNOPSIS
        Parse a PerfBench.ControlModel results.jsonl (JSON-Lines) into a per-bench
        sample map for the production `Reactor` variant.
    .DESCRIPTION
        Each line is one MeasurementResult (camelCase JSON). Only variant == 'Reactor'
        rows with status 'ok' are kept — the legacy Direct / ReactorToday variants are
        an intra-build A/B (Reactor-vs-today / Reactor-vs-raw-WinUI), NOT the PR-vs-main
        delta /perf reports. Rows are ordered by repetition and tagged with their
        repetition index so the paired analysis can align baseline rep i against
        candidate rep i BY REPETITION (not array position) — a dropped/errored rep on
        one side must not shift every later sample. Malformed lines are skipped,
        including any row missing benchId / meanNs / allocBytes or whose repetition
        is absent or non-numeric (it would otherwise throw on the [int] cast below).
    .OUTPUTS
        OrderedDictionary benchId -> [pscustomobject]@{ BenchId; Name;
        Repetitions [int[]]; MeanNsSamples [double[]]; AllocBytesSamples [double[]] }
        (the three arrays are parallel / index-aligned). MeanNsSamples and
        AllocBytesSamples are both PER-OP: BenchRunner already divides meanNs by the
        iteration count, and allocBytes (reported as the whole-loop total) is divided
        by the row's iterations here so both sit on the same per-op basis as the
        "B/op" column. Empty when the file is missing / empty / has no usable
        Reactor rows.
    #>
    param([AllowNull()][string]$Path)
    $map = [ordered]@{}
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return $map }
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($line in [System.IO.File]::ReadLines($Path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $obj = $null
        try { $obj = $line | ConvertFrom-Json } catch { continue }
        if ($null -eq $obj) { continue }
        $variant = if ($obj.PSObject.Properties['variant']) { [string]$obj.variant } else { '' }
        if ($variant -ne 'Reactor') { continue }
        $status = if ($obj.PSObject.Properties['status']) { [string]$obj.status } else { 'ok' }
        if ($status -and $status -ne 'ok') { continue }
        if (-not $obj.PSObject.Properties['benchId'] -or
            -not $obj.PSObject.Properties['meanNs'] -or
            -not $obj.PSObject.Properties['allocBytes'] -or
            -not $obj.PSObject.Properties['repetition']) { continue }
        # repetition drives the rep-keyed pairing and is cast to [int] when ordering /
        # tagging samples below; a present-but-non-numeric value would throw PAST the
        # malformed-line guard and break /perf comment generation, so validate the cast
        # here and skip the row if it won't parse (honors "malformed lines are skipped").
        try { $null = [int]$obj.repetition } catch { continue }
        $rows.Add($obj)
    }
    if ($rows.Count -eq 0) { return $map }
    foreach ($g in ($rows | Group-Object -Property benchId)) {
        $ordered = @($g.Group | Sort-Object { [int]$_.repetition })
        $name = ''
        if ($ordered.Count -gt 0 -and $ordered[0].PSObject.Properties['benchName']) { $name = [string]$ordered[0].benchName }
        $map[[string]$g.Name] = [pscustomobject]@{
            BenchId           = [string]$g.Name
            Name              = $name
            Repetitions       = [int[]]@($ordered | ForEach-Object { [int]$_.repetition })
            MeanNsSamples     = [double[]]@($ordered | ForEach-Object { [double]$_.meanNs })
            AllocBytesSamples = [double[]]@($ordered | ForEach-Object {
                    # Per-OP allocation: meanNs is already per-op but BenchRunner reports
                    # allocBytes as the whole-loop total, so normalize by the row's
                    # iterations to match the "B/op" column. Constant divisor keeps it
                    # deterministic for identical code.
                    $iter = if ($_.PSObject.Properties['iterations']) { [double]$_.iterations } else { 0 }
                    if ($iter -gt 0) { [double]$_.allocBytes / $iter } else { [double]$_.allocBytes }
                })
        }
    }
    return $map
}

function Get-PerfMicroComparison {
    <#
    .SYNOPSIS
        Per-bench PR-vs-main paired comparison for the micro-suite. For each bench
        present in BOTH maps, computes the paired 95%-CI delta of mean ns/op and
        alloc bytes/op (lower is better), reusing Get-PerfDelta. Returns rows sorted
        by the numeric bench-id suffix (M1, M2, ... M13).
    .OUTPUTS
        Array of [pscustomobject]@{ BenchId; Name; MainMeanNs; PrMeanNs; NsDelta;
        MainAllocBytes; PrAllocBytes; AllocDelta }. Empty when no bench overlaps.
    #>
    param([AllowNull()]$Main, [AllowNull()]$Pr)
    if ($null -eq $Main -or $null -eq $Pr) { return @() }
    $rows = [System.Collections.Generic.List[object]]::new()
    foreach ($benchId in @($Main.Keys)) {
        if (-not $Pr.Contains($benchId)) { continue }
        $m = $Main[$benchId]
        $p = $Pr[$benchId]
        # Align samples BY REPETITION, not by array position: if a repetition was
        # dropped/errored (and filtered) on one side, position-zipping would compare
        # main rep i against pr rep i+1 for every later sample and silently mis-pair
        # the paired CI. Pair only repetitions present on BOTH sides.
        $prIdxByRep = @{}
        for ($j = 0; $j -lt $p.Repetitions.Count; $j++) { $prIdxByRep[[int]$p.Repetitions[$j]] = $j }
        $mNs = [System.Collections.Generic.List[object]]::new()
        $pNs = [System.Collections.Generic.List[object]]::new()
        $mAlloc = [System.Collections.Generic.List[object]]::new()
        $pAlloc = [System.Collections.Generic.List[object]]::new()
        for ($i = 0; $i -lt $m.Repetitions.Count; $i++) {
            $rep = [int]$m.Repetitions[$i]
            if (-not $prIdxByRep.ContainsKey($rep)) { continue }
            $j = $prIdxByRep[$rep]
            $mNs.Add($m.MeanNsSamples[$i]);       $pNs.Add($p.MeanNsSamples[$j])
            $mAlloc.Add($m.AllocBytesSamples[$i]); $pAlloc.Add($p.AllocBytesSamples[$j])
        }
        # Displayed medians AND the paired CI are both computed over the SAME
        # rep-aligned sample set, so the table's main/PR columns can't be drawn from
        # a different set of reps than the Δ when a repetition is missing on one side.
        $mNsArr = [object[]]$mNs.ToArray();    $pNsArr = [object[]]$pNs.ToArray()
        $mAllocArr = [object[]]$mAlloc.ToArray(); $pAllocArr = [object[]]$pAlloc.ToArray()
        $mainMeanNs = Get-PerfMedian $mNsArr; $prMeanNs = Get-PerfMedian $pNsArr
        $mainAlloc = Get-PerfMedian $mAllocArr; $prAlloc = Get-PerfMedian $pAllocArr
        $nsDelta = Get-PerfDelta -Baseline $mainMeanNs -Candidate $prMeanNs `
            -LowerIsBetter $true -BaselineSamples $mNsArr -CandidateSamples $pNsArr `
            -RequirePairedCI -MinEffectPct $script:MicroNsMinEffectPct
        # Both deltas clear a +-MinEffectPct band before flagging. The two bands are
        # provisionally EQUAL (a conservative interim hedge pending the real-CI identical-binary
        # calibration); alloc bytes/op are deterministic for identical code, so alloc is the more
        # trustworthy axis and should tighten below ns once calibrated, while ns carries residual
        # cold-JIT / scheduling jitter. Whether ns actually DRIVES the row flag is gated separately on
        # $MicroNsAutoFlag (see Get-PerfMicroRowStatus): dormant => alloc-only (v1), so a
        # bench's ns band only matters once the flag is armed.
        $allocDelta = Get-PerfDelta -Baseline $mainAlloc -Candidate $prAlloc `
            -LowerIsBetter $true -BaselineSamples $mAllocArr -CandidateSamples $pAllocArr `
            -RequirePairedCI -MinEffectPct $script:MicroAllocMinEffectPct
        $rows.Add([pscustomobject]@{
            BenchId        = $benchId
            Name           = $m.Name
            MainMeanNs     = $mainMeanNs
            PrMeanNs       = $prMeanNs
            NsDelta        = $nsDelta
            MainAllocBytes = $mainAlloc
            PrAllocBytes   = $prAlloc
            AllocDelta     = $allocDelta
        })
    }
    return @($rows | Sort-Object `
        @{ Expression = { $n = 0; if ([int]::TryParse(($_.BenchId -replace '\D', ''), [ref]$n)) { $n } else { [int]::MaxValue } } }, `
        @{ Expression = { $_.BenchId } })
}

function Get-PerfMicroRowStatus {
    <#
    .SYNOPSIS
        Row flag for a micro-bench, combining the ns/op and allocated-bytes/op paired
        deltas. Whether ns participates is gated on $script:MicroNsAutoFlag.
    .DESCRIPTION
        Allocated bytes/op is deterministic for identical code (an unchanged diff
        reproduces the same byte count exactly), so its paired CI is always a trustworthy
        flag. ns/op is trustworthy only once the per-side runs are rep-interleaved: a
        fresh alternated process per rep randomizes the process-to-process timing offset
        into the paired variance instead of leaving it a constant bias between one
        all-main and one all-pr process (which empirically flagged a no-op diff -14.8% ns
        on one bench, and on a near-neutral PR pushed ~9/16 benches' ns CI to exclude 0
        with a uniform negative sign — the offset signature).

        DORMANT ($MicroNsAutoFlag = $false, the default): the row tracks ALLOC ONLY (v1
        behaviour); ns is shown for context but never drives the verdict.

        ARMED ($MicroNsAutoFlag = $true): ns and alloc are combined. Each is one of
        better | worse | noise | na (already band-gated by Get-PerfDelta -MinEffectPct).
        They measure different axes (time vs bytes), so a bench can move on one and not
        the other; the row summarises both:
          - any 'worse' and any 'better'  -> 'mixed'   (axes disagree; see the cells)
          - any 'worse'  (none better)    -> 'worse'
          - any 'better' (none worse)     -> 'better'
          - else any 'noise'              -> 'noise'
          - else (both na/empty)          -> 'na'
    #>
    param([AllowNull()][string]$NsStatus, [AllowNull()][string]$AllocStatus)
    if (-not $script:MicroNsAutoFlag) {
        # Dormant: alloc-only v1 behaviour. ns is ignored (shown for context only).
        if ([string]::IsNullOrEmpty($AllocStatus)) { return 'na' }
        return $AllocStatus
    }
    # Armed: combine the two axes. Treat empty as 'na'.
    $ns = if ([string]::IsNullOrEmpty($NsStatus)) { 'na' } else { $NsStatus }
    $al = if ([string]::IsNullOrEmpty($AllocStatus)) { 'na' } else { $AllocStatus }
    $hasBetter = ($ns -eq 'better') -or ($al -eq 'better')
    $hasWorse = ($ns -eq 'worse') -or ($al -eq 'worse')
    if ($hasBetter -and $hasWorse) { return 'mixed' }
    if ($hasWorse) { return 'worse' }
    if ($hasBetter) { return 'better' }
    if (($ns -eq 'noise') -or ($al -eq 'noise')) { return 'noise' }
    return 'na'
}

function Format-PerfMicroSection {
    <#
    .SYNOPSIS
        Render the reconciler micro-benchmark table (mean ns/op + alloc bytes/op,
        PR vs main) as markdown lines.
    .DESCRIPTION
        Visibility contract -- the section must never SILENTLY vanish when the leg was
        attempted (the #693-class regression where a per-round timeout dropped the whole
        section and it went unnoticed for the PR's entire life):
          * rows present            -> the comparison table, preceded by a visible
                                       "N/<expected> benches" warning when a side dropped
                                       benches (a short table is otherwise indistinguishable
                                       from a clean full run);
          * no rows but -OmitReason -> a visible "omitted this run -- <reason>" warning
                                       callout (the leg was attempted and failed);
          * no rows and no reason   -> empty array (the leg was not requested -> stay silent).
    .PARAMETER Micro         Per-bench comparison rows (Get-PerfMicroComparison), or $null.
    .PARAMETER OmitReason    Why the section produced no rows despite being attempted; when set
                             (and Micro is empty) a visible omission callout is rendered instead
                             of nothing, so a timeout / missing-exe / thrown leg is never
                             mistaken for a clean absence.
    .PARAMETER ExpectedCount Canonical bench count for the N/<expected> completeness check
                             (defaults to $script:MicroExpectedBenchCount = the full emitted
                             set: spec-047 M1-M14 + 3 supplementary + IH1-IH6 ItemsHost + KX1-KX4 keyed-exit benches); 0 disables the check.
    #>
    param(
        [AllowNull()][object[]]$Micro,
        [AllowNull()][string]$OmitReason,
        [int]$ExpectedCount = $script:MicroExpectedBenchCount
    )
    $heading = "### Reconciler micro-benchmarks (``PerfBench.ControlModel``)"
    if ($null -eq $Micro -or @($Micro).Count -eq 0) {
        if ([string]::IsNullOrWhiteSpace($OmitReason)) { return @() }
        # The reason is interpolated into a single-line GitHub blockquote and may carry raw
        # exception text: collapse any whitespace runs / CR-LF (a newline would break out of the
        # `>` quote after the first line) to single spaces and cap the length so a stack-trace-
        # laden message can't bloat or corrupt the posted comment. Full detail stays in the run log.
        $reason = ($OmitReason -replace '\s+', ' ').Trim()
        if ($reason.Length -gt 300) { $reason = $reason.Substring(0, 297) + '...' }
        return @(
            $heading
            ''
            '> [!WARNING]'
            "> **Micro-suite omitted this run** &mdash; $reason."
            "> The ns/op + allocated-bytes/op reconciler deltas (spec-047 M1&ndash;M14 + 3 supplementary + IH1&ndash;IH6 ItemsHost + KX1&ndash;KX4 keyed-exit benches) are unavailable for this comparison &mdash; a harness/runner condition, **not** a clean result. See the workflow run log for the per-side detail."
            ''
        )
    }
    $down = [char]0x2193
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add($heading)
    $lines.Add('')
    $renderedCount = @($Micro).Count
    if ($ExpectedCount -gt 0 -and $renderedCount -lt $ExpectedCount) {
        $missingCount = $ExpectedCount - $renderedCount
        $lines.Add('> [!WARNING]')
        $lines.Add("> **Incomplete &mdash; $renderedCount/$ExpectedCount benches.** $missingCount bench(es) errored or were filtered on a side this run and dropped from the paired comparison; the rows below are only the benches that reported on **both** sides. See the workflow run log.")
        $lines.Add('')
    }
    if ($script:MicroNsAutoFlag) {
        $lines.Add("Production ``--variant Reactor`` control-model path, ns-resolution and WinUI-undiluted (spec-047 M1&ndash;M13) &mdash; $down lower is better. **Status combines ns/op and allocated bytes/op**: the per-side runs are rep-interleaved (a fresh alternated process per rep), so the ns paired CI is unbiased and a bench is flagged when EITHER axis' 95% CI clears its minimum-effect band &mdash; &plusmn;$($script:MicroNsMinEffectPct)% for ns (residual cold-JIT / scheduling jitter), &plusmn;$($script:MicroAllocMinEffectPct)% for the deterministic alloc metric. When the two axes disagree the row reads $([char]0x2195)$([char]0xFE0F) mixed &mdash; consult the individual Δ cells. Δ is the mean paired change with a 95% CI.")
    } else {
        $lines.Add("Production ``--variant Reactor`` control-model path, ns-resolution and WinUI-undiluted (spec-047 M1&ndash;M13) &mdash; $down lower is better. **Status tracks allocated bytes/op**, the authoritative signal here; it is deterministic for structurally-fixed benches, while dispatcher / background-thread benches carry a small process-to-process offset, so a bench is flagged only when its 95% CI clears a &plusmn;$($script:MicroAllocMinEffectPct)% minimum-effect band (real structural alloc changes are several percent to many-x). **ns/op is shown for context** but is not auto-flagged (its paired CI is rep-interleaved but the flag remains dormant pending a real-CI identical-binary band calibration). Δ is the mean paired change with a 95% CI.")
    }
    $lines.Add('')
    $lines.Add('| Bench | `main` ns/op | Δ ns (95% CI) | `main` B/op | Δ alloc (95% CI) | Status |')
    $lines.Add('|---|--:|--:|--:|--:|:--|')
    foreach ($r in $Micro) {
        $label = if ($r.Name) { ('`{0}` {1}' -f $r.BenchId, $r.Name) } else { ('`{0}`' -f $r.BenchId) }
        $status = Get-PerfMicroRowStatus -NsStatus $r.NsDelta.Status -AllocStatus $r.AllocDelta.Status
        $lines.Add(('| {0} | {1} | {2} | {3} | {4} | {5} |' -f `
                $label, `
            (Format-PerfNumber $r.MainMeanNs 1), `
            (Format-PerfDeltaCell $r.NsDelta), `
            (Format-PerfNumber $r.MainAllocBytes 1), `
            (Format-PerfDeltaCell $r.AllocDelta), `
            (Get-PerfStatusGlyph $status)))
    }
    $lines.Add('')
    return $lines.ToArray()
}

function Format-PerfSkipFloorSection {
    <#
    .SYNOPSIS
        Render the low-mutation skip-floor table: the four headline metrics measured
        at a near-zero mutation percent, isolating the per-tick O(n) child skip-walk
        floor that the 50%-mutation headline workload dilutes. Empty array when there
        is nothing to show.
    .DESCRIPTION
        At ``--percent 0`` the StocksGrid source still mutates exactly one cell per
        tick (StockDataSource.Update clamps the change count to Math.Max(1, ...)), so
        virtually every child is unchanged and reconcile/diff time is dominated by
        ChildReconciler's positional re-walk over all children — the fixed per-tick
        cost a structural-skip optimization targets. The 50%-mutation headline table
        dilutes this floor; here it is the whole signal. Reuses the same paired-Δ 95%
        CI machinery (Get-PerfDelta over the index-aligned per-run samples) as the
        headline table. Returns an empty array when either floor aggregate is $null
        (skip-floor leg disabled, or one side produced no metrics), so the caller
        renders nothing.
    .PARAMETER MainFloor  Aggregated baseline low-mutation metrics (Measure-PerfRuns), or $null.
    .PARAMETER PrFloor    Aggregated PR-head low-mutation metrics, or $null.
    .PARAMETER Percent    The mutation percent the floor leg ran at (heading / preamble).
    #>
    param(
        [AllowNull()][pscustomobject]$MainFloor,
        [AllowNull()][pscustomobject]$PrFloor,
        [double]$Percent = 0
    )
    if ($null -eq $MainFloor -or $null -eq $PrFloor) { return @() }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### Low-mutation skip-floor (``--percent $Percent``)")
    $lines.Add('')
    $lines.Add("At ``--percent $Percent`` the workload mutates few cells per tick (always at least one), so **reconcile/diff isolate the O(n) per-tick child skip-walk floor** that higher mutation rates dilute &mdash; ``ChildReconciler`` re-walks every child each tick even when nothing moved. The closer ``--percent`` is to 0, the more this floor _is_ the signal, so a structural-skip optimization shows up cleanly where the headline table above buries it. Δ is the mean paired change with a 95% CI.")
    $lines.Add('')
    $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
    $lines.Add('|---|--:|--:|--:|:--|')
    foreach ($m in $script:PerfMetricSpec) {
        $bVal = $MainFloor.($m.Key)
        $pVal = $PrFloor.($m.Key)
        $spread = [math]::Max([double]$MainFloor."$($m.Key)Spread", [double]$PrFloor."$($m.Key)Spread")
        $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
            -BaselineSamples $MainFloor."$($m.Key)Samples" -CandidateSamples $PrFloor."$($m.Key)Samples"
        $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
            (Format-PerfNumber $bVal $m.Digits), `
            (Format-PerfNumber $pVal $m.Digits), `
            (Format-PerfDeltaCell $delta), `
            (Get-PerfStatusGlyph $delta.Status)))
    }
    $lines.Add('')
    return $lines.ToArray()
}

function Format-PerfKeyedListSection {
    <#
    .SYNOPSIS
        Render the keyed-list workload section: the four headline metrics plus an
        allocation sub-table measured on StressPerf.KeyedList — a ~500-row stably keyed
        list whose rows are reordered / inserted / removed each tick. Empty array when
        there is nothing to show.
    .DESCRIPTION
        Unlike the positional StocksGrid headline/skip-floor legs (whose cells mutate
        in place by index, always taking ChildReconciler.ReconcilePositional), this is
        a SEPARATE macro workload that drives the child reconciler's KEYED arm
        (ReconcileKeyed → ReconcileKeyedMiddle, the LIS-based minimal-move pass). It is
        the sensitive macro measure for keyed-diff optimizations (keyed-list diff,
        keyed structural-skip) that the StocksGrid workload can never exercise. Reuses
        the same paired-Δ 95% CI machinery (Get-PerfDelta over the index-aligned
        per-run samples) as the headline table. Also appends an **allocation** sub-table
        — the shared PerfAllocMetricSpec (alloc bytes/render + Gen0 GC / 1k renders) over
        the keyed aggregates — the sensitive macro signal for keyed-DIFF allocation
        reductions that the positional StocksGrid allocation table can never isolate;
        rendered only when the keyed leg reported allocation metrics. Returns an empty
        array when either aggregate is $null (keyed-list leg disabled, build omitted, or
        one side produced no metrics), so the caller renders nothing.
    .PARAMETER MainKeyed  Aggregated baseline keyed-list metrics (Measure-PerfRuns), or $null.
    .PARAMETER PrKeyed     Aggregated PR-head keyed-list metrics, or $null.
    .PARAMETER Percent     The mutation percent the keyed-list leg ran at (heading / preamble).
    #>
    param(
        [AllowNull()][pscustomobject]$MainKeyed,
        [AllowNull()][pscustomobject]$PrKeyed,
        [double]$Percent = 50
    )
    if ($null -eq $MainKeyed -or $null -eq $PrKeyed) { return @() }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### Keyed-list workload (``StressPerf.KeyedList``, ``--percent $Percent``)")
    $lines.Add('')
    $lines.Add("A separate macro workload: a ~500-row **stably keyed** list whose rows are reordered / inserted / removed each tick. Because every child carries a key, the child reconciler takes its **keyed arm** (``ReconcileKeyed`` → ``ReconcileKeyedMiddle``, the LIS-based minimal-move pass) instead of the positional re-walk the StocksGrid tables above measure &mdash; so this is the sensitive macro signal for **keyed-diff** work the positional cells can never reach. Same interleaved paired-Δ 95% CI as the headline table.")
    $lines.Add('')
    $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
    $lines.Add('|---|--:|--:|--:|:--|')
    foreach ($m in $script:PerfMetricSpec) {
        $bVal = $MainKeyed.($m.Key)
        $pVal = $PrKeyed.($m.Key)
        $spread = [math]::Max([double]$MainKeyed."$($m.Key)Spread", [double]$PrKeyed."$($m.Key)Spread")
        $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
            -BaselineSamples $MainKeyed."$($m.Key)Samples" -CandidateSamples $PrKeyed."$($m.Key)Samples"
        $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
            (Format-PerfNumber $bVal $m.Digits), `
            (Format-PerfNumber $pVal $m.Digits), `
            (Format-PerfDeltaCell $delta), `
            (Get-PerfStatusGlyph $delta.Status)))
    }
    $lines.Add('')

    # Allocation sub-table for the keyed workload: the shared PerfAllocMetricSpec
    # (Alloc bytes/render, Gen0 GC / 1k renders) rendered over the keyed aggregates with
    # the identical paired-Δ 95% CI machinery used above. This is the sensitive MACRO
    # signal for keyed-DIFF allocation reductions — allocBytesPerRender tracks reorder
    # volume on the keyed (ReconcileKeyed → ReconcileKeyedMiddle / LIS) path, an alloc
    # signal the positional StocksGrid allocation table can never isolate. Rendered only
    # when the keyed leg reported allocation metrics (every StressPerf.KeyedList build
    # does; n/a only for a legacy head opened before the metric landed).
    $hasKeyedAlloc = ($null -ne $MainKeyed.AllocBytesPerRender) -or ($null -ne $PrKeyed.AllocBytesPerRender) -or
                     ($null -ne $MainKeyed.Gen0PerKRenders) -or ($null -ne $PrKeyed.Gen0PerKRenders)
    if ($hasKeyedAlloc) {
        $lines.Add('**Allocation (keyed-list)** &mdash; lower is better')
        $lines.Add('')
        $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
        $lines.Add('|---|--:|--:|--:|:--|')
        foreach ($m in $script:PerfAllocMetricSpec) {
            $bVal = $MainKeyed.($m.Key)
            $pVal = $PrKeyed.($m.Key)
            $spread = [math]::Max([double]$MainKeyed."$($m.Key)Spread", [double]$PrKeyed."$($m.Key)Spread")
            $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
                -BaselineSamples $MainKeyed."$($m.Key)Samples" -CandidateSamples $PrKeyed."$($m.Key)Samples"
            $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                    $m.Label, $m.Arrow, `
                (Format-PerfNumber $bVal $m.Digits), `
                (Format-PerfNumber $pVal $m.Digits), `
                (Format-PerfDeltaCell $delta), `
                (Get-PerfStatusGlyph $delta.Status)))
        }
        $lines.Add('')
    }

    return $lines.ToArray()
}

function Format-PerfFlexSection {
    <#
    .SYNOPSIS
        Render the flex workload section: the four headline metrics plus an
        allocation sub-table measured on StressPerf.Flex — a deep nested, fully-realized
        (non-virtualized) flex tree (~2000 leaf cells) whose per-child flex inputs
        (grow / basis / width) are re-rolled on a fraction of the leaves each tick. Empty
        array when there is nothing to show.
    .DESCRIPTION
        Unlike the positional StocksGrid headline/skip-floor legs (cells mutated in place
        by index, child reconcile only) and the keyed-list leg (reordered keyed rows,
        child reconcile only), this is a SEPARATE macro workload that drives the
        FlexPanel / Yoga LAYOUT engine: re-rolling grow/basis/width re-dirties the Yoga
        nodes and forces a real measure/layout pass every frame, while the unchanged
        leaves re-push identical inputs (the YogaNode setter-equality-guard / layout
        cache-hit path). It is the sensitive macro measure for Yoga/Flex layout-engine
        allocation + memory work (layout-cache guards, inline per-node arrays, attached-DP
        push caching, per-frame list/line pooling) that the positional StocksGrid and the
        keyed-list legs can never exercise. Reuses the same paired-Δ 95% CI machinery
        (Get-PerfDelta over the index-aligned per-run samples) as the headline table. Also
        appends an **allocation** sub-table — the shared PerfAllocMetricSpec (alloc
        bytes/render + Gen0 GC / 1k renders) over the flex aggregates — the sensitive
        macro signal for LAYOUT-engine allocation reductions that the positional StocksGrid
        allocation table can never isolate; rendered only when the flex leg reported
        allocation metrics. Returns an empty array when either aggregate is $null (flex leg
        disabled, build omitted, or one side produced no metrics), so the caller renders
        nothing.
    .PARAMETER MainFlex  Aggregated baseline flex metrics (Measure-PerfRuns), or $null.
    .PARAMETER PrFlex    Aggregated PR-head flex metrics, or $null.
    .PARAMETER Percent   The churn percent the flex leg ran at (heading / preamble).
    #>
    param(
        [AllowNull()][pscustomobject]$MainFlex,
        [AllowNull()][pscustomobject]$PrFlex,
        [double]$Percent = 50
    )
    if ($null -eq $MainFlex -or $null -eq $PrFlex) { return @() }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### Flex/Yoga layout workload (``StressPerf.Flex``, ``--percent $Percent``)")
    $lines.Add('')
    $lines.Add("A separate macro workload: a **deep nested, fully-realized** (non-virtualized) flex tree (~2000 leaf cells) whose per-child flex inputs (grow / basis / width) are re-rolled on a ``--percent`` fraction of the leaves each tick, forcing a real **Yoga measure/layout pass** every frame while the unchanged leaves re-push identical inputs (the YogaNode setter-equality-guard / layout-cache-hit path). This drives the **FlexPanel / Yoga LAYOUT engine** &mdash; the sensitive macro signal for Yoga/Flex layout-engine **allocation + memory** work the positional StocksGrid and keyed-list legs can never reach. Same interleaved paired-Δ 95% CI as the headline table.")
    $lines.Add('')
    $lines.Add("> **Reading this table:** the **reconcile / diff timing** rows do **not** capture the deferred Yoga Measure/Arrange pass &mdash; it runs *after* the harness' ``OnRenderComplete`` phase hook, in ``FlexPanel.MeasureOverride``/``ArrangeOverride``. Judge layout-engine wins primarily on the **flex allocation table** below (process-wide GC counters capture the whole run, layout pass included) and the **renders-per-second** figure. The working-set memory figure is informational only &mdash; too coarse to resolve inline-per-node-array gains at this node count.")
    $lines.Add('')
    $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
    $lines.Add('|---|--:|--:|--:|:--|')
    foreach ($m in $script:PerfMetricSpec) {
        $bVal = $MainFlex.($m.Key)
        $pVal = $PrFlex.($m.Key)
        $spread = [math]::Max([double]$MainFlex."$($m.Key)Spread", [double]$PrFlex."$($m.Key)Spread")
        $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
            -BaselineSamples $MainFlex."$($m.Key)Samples" -CandidateSamples $PrFlex."$($m.Key)Samples"
        $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
            (Format-PerfNumber $bVal $m.Digits), `
            (Format-PerfNumber $pVal $m.Digits), `
            (Format-PerfDeltaCell $delta), `
            (Get-PerfStatusGlyph $delta.Status)))
    }
    $lines.Add('')

    # Allocation sub-table for the flex workload: the shared PerfAllocMetricSpec
    # (Alloc bytes/render, Gen0 GC / 1k renders) rendered over the flex aggregates with
    # the identical paired-Δ 95% CI machinery used above. This is the sensitive MACRO
    # signal for LAYOUT-engine allocation reductions — allocBytesPerRender tracks the
    # per-frame layout-pass alloc volume (rented child/line lists, attached-DP pushes) on
    # the Yoga path, an alloc signal the positional StocksGrid allocation table can never
    # isolate. Rendered only when the flex leg reported allocation metrics (every
    # StressPerf.Flex build does; n/a only for a legacy head opened before the metric
    # landed).
    $hasFlexAlloc = ($null -ne $MainFlex.AllocBytesPerRender) -or ($null -ne $PrFlex.AllocBytesPerRender) -or
                    ($null -ne $MainFlex.Gen0PerKRenders) -or ($null -ne $PrFlex.Gen0PerKRenders)
    if ($hasFlexAlloc) {
        $lines.Add('**Allocation (flex)** &mdash; lower is better')
        $lines.Add('')
        $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
        $lines.Add('|---|--:|--:|--:|:--|')
        foreach ($m in $script:PerfAllocMetricSpec) {
            $bVal = $MainFlex.($m.Key)
            $pVal = $PrFlex.($m.Key)
            $spread = [math]::Max([double]$MainFlex."$($m.Key)Spread", [double]$PrFlex."$($m.Key)Spread")
            $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
                -BaselineSamples $MainFlex."$($m.Key)Samples" -CandidateSamples $PrFlex."$($m.Key)Samples"
            $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                    $m.Label, $m.Arrow, `
                (Format-PerfNumber $bVal $m.Digits), `
                (Format-PerfNumber $pVal $m.Digits), `
                (Format-PerfDeltaCell $delta), `
                (Get-PerfStatusGlyph $delta.Status)))
        }
        $lines.Add('')
    }

    return $lines.ToArray()
}

function Format-PerfDataGridSection {
    <#
    .SYNOPSIS
        Render the DataGrid workload section: the four headline metrics plus an
        allocation sub-table measured on StressPerf.DataGrid — the real DataGrid control
        (DataGridComponent) over a 30-column × 200-row IObservableDataSource whose cells
        are mutated on a fraction each tick. Empty array when there is nothing to show.
    .DESCRIPTION
        Unlike the positional StocksGrid headline/skip-floor legs (a native Grid mutated
        in place), the keyed-list leg (reordered keyed rows) and the flex leg (Yoga layout),
        this is a SEPARATE macro workload that drives the **DataGrid control** itself: each
        tick mutates a fraction of cells and fires DataChanged, forcing a full
        DataGridComponent.Render() that unconditionally rebuilds its per-render arrays / LINQ
        (the sortKey join, the DataRequest + .ToList()s, the header+row colWidths/gridColDefs
        arrays, the Columns getter Where+ToList, the per-column lookups, the row-def arrays,
        the setter spread — #663/#669) and re-allocates the per-realized-cell/row
        .OnTapped/.OnPointerPressed closures (#671). It is the sensitive macro measure for
        DataGrid per-render allocation + delegate-stability work that the positional
        StocksGrid, keyed-list and flex legs can never exercise. Reuses the same paired-Δ
        95% CI machinery (Get-PerfDelta over the index-aligned per-run samples) as the
        headline table. Also appends an **allocation** sub-table — the shared
        PerfAllocMetricSpec (alloc bytes/render + Gen0 GC / 1k renders) over the DataGrid
        aggregates — the sensitive macro signal for DataGrid allocation reductions that the
        positional StocksGrid allocation table can never isolate; rendered only when the
        DataGrid leg reported allocation metrics. Returns an empty array when either
        aggregate is $null (DataGrid leg disabled, build omitted, or one side produced no
        metrics), so the caller renders nothing.
    .PARAMETER MainDataGrid  Aggregated baseline DataGrid metrics (Measure-PerfRuns), or $null.
    .PARAMETER PrDataGrid    Aggregated PR-head DataGrid metrics, or $null.
    .PARAMETER Percent       The churn percent the DataGrid leg ran at (heading / preamble).
    #>
    param(
        [AllowNull()][pscustomobject]$MainDataGrid,
        [AllowNull()][pscustomobject]$PrDataGrid,
        [double]$Percent = 50
    )
    if ($null -eq $MainDataGrid -or $null -eq $PrDataGrid) { return @() }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### DataGrid control workload (``StressPerf.DataGrid``, ``--percent $Percent``)")
    $lines.Add('')
    $lines.Add("A separate macro workload: the **real DataGrid control** (``DataGridComponent``) over a **30-column × 200-row** ``IObservableDataSource`` whose cells are mutated on a ``--percent`` fraction each tick, forcing a full ``DataGridComponent.Render()`` every frame. This re-runs &mdash; unconditionally, regardless of whether sort/filter changed &mdash; the per-render array/LINQ rebuilds (#663/#669) and re-allocates the per-realized-cell/row ``.OnTapped``/``.OnPointerPressed`` closures (#671) that the StocksGrid, keyed-list and flex legs never reach. Same interleaved paired-Δ 95% CI as the headline table.")
    $lines.Add('')
    $lines.Add("> **Reading this table:** the DataGrid's re-render is **async / dispatcher-debounced** (``DataChanged`` &rarr; ``InfiniteResource.Refresh`` &rarr; the paging hook's coalesced re-render + a scroll-settle timer), so the **reconcile / diff timing** rows are noisier here and a render may be coalesced. Judge DataGrid allocation / delegate wins primarily on the **DataGrid allocation table** below (process-wide GC counters capture the whole run) and the **renders-per-second** figure. The working-set memory figure is informational only.")
    $lines.Add('')
    $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
    $lines.Add('|---|--:|--:|--:|:--|')
    foreach ($m in $script:PerfMetricSpec) {
        $bVal = $MainDataGrid.($m.Key)
        $pVal = $PrDataGrid.($m.Key)
        $spread = [math]::Max([double]$MainDataGrid."$($m.Key)Spread", [double]$PrDataGrid."$($m.Key)Spread")
        $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
            -BaselineSamples $MainDataGrid."$($m.Key)Samples" -CandidateSamples $PrDataGrid."$($m.Key)Samples"
        $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
            (Format-PerfNumber $bVal $m.Digits), `
            (Format-PerfNumber $pVal $m.Digits), `
            (Format-PerfDeltaCell $delta), `
            (Get-PerfStatusGlyph $delta.Status)))
    }
    $lines.Add('')

    # Allocation sub-table for the DataGrid workload: the shared PerfAllocMetricSpec
    # (Alloc bytes/render, Gen0 GC / 1k renders) rendered over the DataGrid aggregates with
    # the identical paired-Δ 95% CI machinery used above. This is the sensitive MACRO
    # signal for DataGrid allocation reductions — allocBytesPerRender tracks the per-render
    # array/LINQ + delegate-closure alloc volume on the DataGridComponent path, an alloc
    # signal the positional StocksGrid allocation table can never isolate. Rendered only
    # when the DataGrid leg reported allocation metrics (every StressPerf.DataGrid build
    # does; n/a only for a legacy head opened before the metric landed).
    $hasDgAlloc = ($null -ne $MainDataGrid.AllocBytesPerRender) -or ($null -ne $PrDataGrid.AllocBytesPerRender) -or
                  ($null -ne $MainDataGrid.Gen0PerKRenders) -or ($null -ne $PrDataGrid.Gen0PerKRenders)
    if ($hasDgAlloc) {
        $lines.Add('**Allocation (datagrid)** &mdash; lower is better')
        $lines.Add('')
        $lines.Add('| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |')
        $lines.Add('|---|--:|--:|--:|:--|')
        foreach ($m in $script:PerfAllocMetricSpec) {
            $bVal = $MainDataGrid.($m.Key)
            $pVal = $PrDataGrid.($m.Key)
            $spread = [math]::Max([double]$MainDataGrid."$($m.Key)Spread", [double]$PrDataGrid."$($m.Key)Spread")
            $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
                -BaselineSamples $MainDataGrid."$($m.Key)Samples" -CandidateSamples $PrDataGrid."$($m.Key)Samples"
            $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                    $m.Label, $m.Arrow, `
                (Format-PerfNumber $bVal $m.Digits), `
                (Format-PerfNumber $pVal $m.Digits), `
                (Format-PerfDeltaCell $delta), `
                (Get-PerfStatusGlyph $delta.Status)))
        }
        $lines.Add('')
    }

    return $lines.ToArray()
}

function Read-RowMemoResults {
    <#
    .SYNOPSIS
        Parse the PerfBench.RowMemo `key=value` output into a typed result object for
        the Format-PerfRowMemoSection renderer.
    .DESCRIPTION
        PerfBench.RowMemo is a SINGLE self-contained PR-head build (no `main` A/B — see
        the section renderer) that isolates the opt-in keyed-row-memoization win (#327):
        a realistic 9-node variable-height row recycled ~1,000,000 times through the real
        ElementFactory.BuildOrCache realize path, once WITHOUT Memo (Baseline) and once
        WITH Memo(i, () => row). It emits stable `key=value` lines (also written to its
        --out path); this reads them into a pscustomobject. Returns $null when the file is
        missing/empty or any required key is absent/unparseable, so the caller omits the
        table (the leg is best-effort).
    .OUTPUTS
        [pscustomobject] with BaselineNs/MemoNs (double), BaselineBytes/MemoBytes and
        BaselineRebuilds/MemoRebuilds (long), the four bool skip-precondition flags, and
        RecyclesPerArm (long) / RowNodes / Window (int) — or $null.
    #>
    param([AllowNull()][string]$Path)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return $null }
    $kv = @{}
    foreach ($line in [System.IO.File]::ReadLines($Path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $m = [regex]::Match($line, '^\s*([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+?)\s*$')
        if ($m.Success) { $kv[$m.Groups[1].Value] = $m.Groups[2].Value }
    }
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    # The Win column + the skip-precondition note are computed from these; a row missing
    # any of them can't render a trustworthy table, so treat it as "no result" and omit.
    # PerfBench.RowMemo always emits the four same_instance / can_skip flags, and the
    # narrative asserts the Baseline pair is false vs the Memo pair true, so ALL of them are
    # required: a truncated/partial capture that dropped one must fail fast (return $null and
    # omit the table) rather than silently default a flag to $false and render a story the
    # bench never actually measured.
    $required = @('baseline_ns', 'baseline_bytes', 'baseline_rebuilds',
        'baseline_same_instance', 'baseline_can_skip',
        'memo_ns', 'memo_bytes', 'memo_rebuilds', 'memo_same_instance', 'memo_can_skip')
    foreach ($k in $required) { if (-not $kv.ContainsKey($k)) { return $null } }
    # The four skip-precondition flags must be EXACTLY true/false (case-insensitive). A plain
    # "== 'true'" test would silently read any other token (e.g. "maybe", a truncated "tru", an
    # empty value) as false and render a wrong skip-precondition claim, so validate the tokens
    # up front and fail fast to $null (omit the table) on anything unrecognized.
    $boolKeys = @('baseline_same_instance', 'baseline_can_skip', 'memo_same_instance', 'memo_can_skip')
    foreach ($bk in $boolKeys) {
        $tok = ([string]$kv[$bk]).Trim().ToLowerInvariant()
        if ($tok -ne 'true' -and $tok -ne 'false') { return $null }
    }
    $toD = { param($s) [double]::Parse([string]$s, [System.Globalization.NumberStyles]::Float, $inv) }
    $toL = { param($s) [long]::Parse([string]$s, [System.Globalization.NumberStyles]::Integer, $inv) }
    $toB = { param($s) (([string]$s).Trim().ToLowerInvariant() -eq 'true') }
    try {
        return [pscustomobject]@{
            BaselineNs           = & $toD $kv['baseline_ns']
            BaselineBytes        = & $toL $kv['baseline_bytes']
            BaselineRebuilds     = & $toL $kv['baseline_rebuilds']
            BaselineSameInstance = & $toB $kv['baseline_same_instance']
            BaselineCanSkip      = & $toB $kv['baseline_can_skip']
            MemoNs               = & $toD $kv['memo_ns']
            MemoBytes            = & $toL $kv['memo_bytes']
            MemoRebuilds         = & $toL $kv['memo_rebuilds']
            MemoSameInstance     = & $toB $kv['memo_same_instance']
            MemoCanSkip          = & $toB $kv['memo_can_skip']
            RecyclesPerArm       = if ($kv.ContainsKey('recycles_per_arm')) { & $toL $kv['recycles_per_arm'] } else { [long]0 }
            RowNodes             = if ($kv.ContainsKey('row_nodes')) { [int](& $toL $kv['row_nodes']) } else { 0 }
            Window               = if ($kv.ContainsKey('window')) { [int](& $toL $kv['window']) } else { 0 }
        }
    } catch { return $null }
}

function Format-PerfRowMemoSection {
    <#
    .SYNOPSIS
        Render the opt-in row-memoization section: a SAME-BUILD Baseline-vs-Memo table
        (ns/recycle, bytes/recycle, factory rebuilds) measured by PerfBench.RowMemo.
    .DESCRIPTION
        Unlike every other leg (each a PR-head-vs-`main` interleaved A/B), this is a single
        self-contained PR-head build that internally compares two arms — a realistic
        variable-height row realized through the real ElementFactory.BuildOrCache path
        WITHOUT Memo (Baseline) vs WITH Memo(i, () => row) (#327's opt-in keyed row memo).
        It exists because the StocksGrid /perf legs can't surface this win: StocksGrid never
        opts into the API, so its metrics read within-noise, and `main` lacks the Memo API
        entirely (hence single-tree, PR head only, best-effort). Returns an empty array when
        $RowMemo is $null (leg disabled, or build/run/parse failed), so the caller renders
        nothing.
    .PARAMETER RowMemo  Parsed PerfBench.RowMemo result (Read-RowMemoResults), or $null.
    #>
    param([AllowNull()][pscustomobject]$RowMemo)
    if ($null -eq $RowMemo) { return @() }

    $down = [char]0x2193
    $times = [char]0x00D7
    $inv = [System.Globalization.CultureInfo]::InvariantCulture
    $n0 = { param($v) ([long][math]::Round([double]$v)).ToString('N0', $inv) }
    # Direction-aware Win cell for a lower-is-better metric (ns and bytes are both
    # lower-is-better, Memo is the candidate). Memo better => "N× {better}", Memo WORSE =>
    # "N× {worse}" (so a regression reads as a slowdown/increase, not a misleading "0.8×
    # faster"), tie => "no change". The ratio is always the larger/smaller so it reads >= 1.
    $winCell = {
        param([double]$base, [double]$cand, [string]$better, [string]$worse)
        if ($base -le 0 -or $cand -le 0) { return [char]0x2014 }
        if ($cand -lt $base) { return ('{0}{1} {2}' -f (Format-PerfNumber ($base / $cand) 1), $times, $better) }
        elseif ($cand -gt $base) { return ('{0}{1} {2}' -f (Format-PerfNumber ($cand / $base) 1), $times, $worse) }
        else { return 'no change' }
    }

    $nodes = if ($RowMemo.RowNodes -gt 0) { [string]$RowMemo.RowNodes } else { 'multi' }
    $rec = if ($RowMemo.RecyclesPerArm -gt 0) { & $n0 $RowMemo.RecyclesPerArm } else { 'N' }

    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("### Row memoization (opt-in) &mdash; same-build Baseline vs Memo")
    $lines.Add('')
    $lines.Add("A separate **single-build** micro-bench (``PerfBench.RowMemo``, **PR head only**) that isolates the opt-in keyed **row-memoization** win from #327: a realistic **$nodes-node variable-height row** recycled **$rec times** through the real ``ElementFactory.BuildOrCache`` realize path &mdash; once **without** ``Memo`` (Baseline) and once **with** ``Memo(i, () => row)`` (Memo). The StocksGrid ``/perf`` legs can't show this (StocksGrid never opts into the API, so they read within-noise) and ``main`` lacks the ``Memo`` API entirely, so this leg is built + run from the **PR head only**, best-effort. Both arms share **one build**, so the two columns are an apples-to-apples A/B with no cross-tree drift; absolute ns is runner-dependent, so trust the **Win** ratios and the rebuilds&rarr;0 / ``CanSkipUpdate`` facts.")
    $lines.Add('')
    $lines.Add('| Metric | Baseline | Memo | Win |')
    $lines.Add('|---|--:|--:|:--|')

    $nsWin = & $winCell $RowMemo.BaselineNs $RowMemo.MemoNs 'faster' 'slower'
    $lines.Add(('| ns/recycle {0} | {1} | {2} | {3} |' -f $down,
        (Format-PerfNumber $RowMemo.BaselineNs 1), (Format-PerfNumber $RowMemo.MemoNs 1), $nsWin))

    $byWin = & $winCell $RowMemo.BaselineBytes $RowMemo.MemoBytes 'less' 'more'
    $lines.Add(('| bytes/recycle {0} | {1} | {2} | {3} |' -f $down,
        (& $n0 $RowMemo.BaselineBytes), (& $n0 $RowMemo.MemoBytes), $byWin))

    $perN = if ($RowMemo.RecyclesPerArm -gt 0) { ' (per {0} recycles)' -f (& $n0 $RowMemo.RecyclesPerArm) } else { '' }
    $rbWin = if ($RowMemo.BaselineRebuilds -gt 0 -and $RowMemo.MemoRebuilds -eq 0) { '**eliminated**' } elseif ($RowMemo.MemoRebuilds -lt $RowMemo.BaselineRebuilds) { 'reduced' } else { [char]0x2014 }
    $lines.Add(('| factory rebuilds{0} {1} | {2} | {3} | {4} |' -f $perN, $down,
        (& $n0 $RowMemo.BaselineRebuilds), (& $n0 $RowMemo.MemoRebuilds), $rbWin))
    $lines.Add('')

    if ($RowMemo.MemoSameInstance -and $RowMemo.MemoCanSkip) {
        # Render the Baseline flags from the MEASURED values rather than hard-coding
        # "false"/"false": the bench asserts them false, but if a bench bug or a future
        # runtime change ever flipped one, the note must reflect what was actually measured
        # instead of a stale claim (the data is right here in $RowMemo).
        $baseSame = ([string]$RowMemo.BaselineSameInstance).ToLowerInvariant()
        $baseSkip = ([string]$RowMemo.BaselineCanSkip).ToLowerInvariant()
        $lines.Add("> **Why the real win is bigger than the table.** On a recycle that re-asks a still-cached key, ``Memo`` returns the **same ``Element`` instance**, so ``ReferenceEquals`` holds and ``Element.CanSkipUpdate`` is **true** &mdash; the reconciler returns at the row **root** and skips the entire $nodes-node per-row descent **and** the downstream WinUI control-patch. That stacked reconcile + control-patch saving is **not** captured by the headless ns/bytes figures above (which time only ``BuildOrCache``). Baseline hands the reconciler a fresh-but-equal tree every recycle (``sameInstance=$baseSame``, ``CanSkipUpdate=$baseSkip``), forcing the full walk.")
    } else {
        # The Memo arm did NOT achieve the skip precondition this run (sameInstance and/or
        # CanSkipUpdate came back false). Do NOT restate the "Memo unlocks reconcile/patch
        # savings" claim — those savings depend on exactly the precondition that failed here,
        # so asserting them would mislead. Surface the MEASURED flags and flag it as a likely
        # regression instead.
        $memoSame = ([string]$RowMemo.MemoSameInstance).ToLowerInvariant()
        $memoSkip = ([string]$RowMemo.MemoCanSkip).ToLowerInvariant()
        $lines.Add("> **Note &mdash; the expected skip precondition did NOT hold this run.** The Memo arm measured ``sameInstance=$memoSame`` / ``CanSkipUpdate=$memoSkip``, so on this build a recycle did **not** short-circuit at the row root &mdash; the reconcile-descent + WinUI control-patch savings keyed memoization is meant to unlock are **not** in effect here (the ns/bytes above remain headless ``BuildOrCache`` timings only). That usually signals a bench or runtime regression worth investigating.")
    }
    $lines.Add('')

    return $lines.ToArray()
}

# ── Light-UI cross-framework workloads (StressPerf.LightUi vs the Rust port) ──
# StocksGrid is dominated by WinUI's own layout/text/render work, so framework overhead
# barely moves its renders/sec. The Rust port (windows-rs reactor_perf) also has two light
# workloads, `--workload tasks` and `--workload contexts`, that time each scripted action
# from dispatch to the end of the target component's commit. StressPerf.LightUi ports them
# to C# Reactor with the same tree, script, warmup and report layout, so one parser reads
# both. Each report row is one action; the LightUi leg runs every exe several times and
# takes the median of the per-run figures.

# A light-UI cell is flagged only when its paired 95% CI clears +-this band. The section has
# 22 cells (11 actions x latency and bytes), so plain 'CI excludes 0' flags about one of them by
# chance on every run; an identical-code A/A run on one machine did exactly that (+9.1%, CI
# [+0.6, +17.7]). Real changes worth flagging here are larger than this band.
$script:LightUiMinEffectPct = 5.0

$script:LightUiTaskActions = @('Select', 'Type', 'Status', 'Filter', 'ClearFilter', 'UpdateRow', 'Reverse', 'Close', 'Open')
$script:LightUiContextActions = @('broad', 'local')

function Read-LightUiReport {
    <#
    .SYNOPSIS
        Parse one light-UI report (Rust TaskViewer.Reactor / Contexts.Reactor .report.txt, or
        StressPerf.LightUi.<workload>.report.txt) into per-action rows.
    .DESCRIPTION
        Both ports print the same columns. tasks: action samples median_ms p95_ms mean_app_ms
        mean_bytes app_bytes mean_calls [views]. contexts: action samples median_ms p95_ms
        mean_bytes mean_calls median_live median_private median_working live_first live_last.
        mean_calls is 'n/a' in the C# report (.NET has no allocation-call counter) and reads
        $null. Returns $null when the file is missing or any expected action row is absent, so
        a truncated report never feeds a partial table.
    .OUTPUTS
        [pscustomobject]@{ Workload; Rows = @( @{ Action; Samples; MedianMs; P95Ms; MeanBytes; Calls; ... } ) } or $null.
    #>
    param([AllowNull()][string]$Path, [Parameter(Mandatory)][ValidateSet('tasks', 'contexts')][string]$Workload)
    if (-not $Path -or -not (Test-Path -LiteralPath $Path)) { return $null }
    $num = '([0-9]+(?:\.[0-9]+)?)'
    $calls = '([0-9]+(?:\.[0-9]+)?|n/a)'
    $pattern = if ($Workload -eq 'tasks') {
        "^\s*([A-Za-z]+)\s+(\d+)\s+$num\s+$num\s+$num\s+$num\s+$num\s+$calls\s+\[([^\]]*)\]\s*$"
    } else {
        "^\s*(broad|local)\s+(\d+)\s+$num\s+$num\s+$num\s+$calls\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s+(\d+)\s*$"
    }
    $expected = if ($Workload -eq 'tasks') { $script:LightUiTaskActions } else { $script:LightUiContextActions }
    $rows = @{}
    foreach ($line in [System.IO.File]::ReadLines($Path)) {
        $m = [regex]::Match($line, $pattern)
        if (-not $m.Success -or $expected -notcontains $m.Groups[1].Value) { continue }
        $g = $m.Groups
        $callsVal = if ($Workload -eq 'tasks') { $g[8].Value } else { $g[6].Value }
        $row = [ordered]@{
            Action    = $g[1].Value
            Samples   = [int]$g[2].Value
            MedianMs  = ConvertTo-PerfDouble $g[3].Value
            P95Ms     = ConvertTo-PerfDouble $g[4].Value
            MeanBytes = ConvertTo-PerfDouble $(if ($Workload -eq 'tasks') { $g[6].Value } else { $g[5].Value })
            Calls     = if ($callsVal -eq 'n/a') { $null } else { ConvertTo-PerfDouble $callsVal }
        }
        if ($Workload -eq 'tasks') {
            $row.MeanAppMs = ConvertTo-PerfDouble $g[5].Value
            $row.AppBytes = ConvertTo-PerfDouble $g[7].Value
            $row.Views = @($g[9].Value -split ',' | ForEach-Object { ConvertTo-PerfDouble $_ })
        } else {
            $row.MedianLive = [double]$g[7].Value
            $row.MedianPrivate = [double]$g[8].Value
            $row.MedianWorking = [double]$g[9].Value
        }
        $rows[$row.Action] = [pscustomobject]$row
    }
    foreach ($a in $expected) { if (-not $rows.ContainsKey($a)) { return $null } }
    return [pscustomobject]@{ Workload = $Workload; Rows = @($expected | ForEach-Object { $rows[$_] }) }
}

function Measure-LightUiRuns {
    <#
    .SYNOPSIS
        Collapse several parsed runs of one light-UI workload (Read-LightUiReport, index-aligned,
        $null for a failed run) into per-action medians plus the ordered per-run samples a
        paired main-vs-PR CI needs. $null when no run parsed.
    #>
    param([Parameter(Mandatory)][AllowEmptyCollection()][AllowNull()][object[]]$Runs, [Parameter(Mandatory)][ValidateSet('tasks', 'contexts')][string]$Workload)
    $ok = @($Runs | Where-Object { $null -ne $_ })
    if ($ok.Count -eq 0) { return $null }
    $expected = if ($Workload -eq 'tasks') { $script:LightUiTaskActions } else { $script:LightUiContextActions }
    $actions = foreach ($a in $expected) {
        $agg = [ordered]@{ Action = $a }
        foreach ($k in @('MedianMs', 'P95Ms', 'MeanBytes', 'Calls')) {
            $ordered = @($Runs | ForEach-Object {
                    if ($null -eq $_) { $null } else { ($_.Rows | Where-Object Action -eq $a | Select-Object -First 1).$k }
                })
            $agg[$k] = Get-PerfMedian @($ordered | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ })
            $agg["${k}Samples"] = $ordered
        }
        [pscustomobject]$agg
    }
    return [pscustomobject]@{ Workload = $Workload; RunCount = $ok.Count; Actions = @($actions) }
}

function Get-PerfProp {
    <# A property of a pscustomobject or a key of a hashtable, or $null when absent (Set-StrictMode-safe). #>
    param([AllowNull()]$Object, [Parameter(Mandatory)][string]$Name)
    if ($null -eq $Object) { return $null }
    if ($Object -is [System.Collections.IDictionary]) { if ($Object.Contains($Name)) { return $Object[$Name] } else { return $null } }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $null }
    return $p.Value
}

function Test-PerfLightUiHasRust {
    <# True when a light-UI result (Format-PerfLightUiSection's -LightUi shape) has a Rust
       column for either workload, so the footer's Windows App SDK mismatch warning applies. #>
    param([AllowNull()]$LightUi)
    foreach ($w in 'tasks', 'contexts') {
        if ($null -ne (Get-PerfProp (Get-PerfProp $LightUi $w) 'rust')) { return $true }
    }
    return $false
}

function Format-PerfLightUiSection {
    <#
    .SYNOPSIS
        Render the light-UI cross-framework tables: Rust windows-reactor, Reactor `main` and
        Reactor (this PR) on the tasks and contexts workloads, with a paired main-vs-PR Δ.
    .PARAMETER LightUi
        @{ tasks = @{ rust; main; pr }; contexts = @{ rust; main; pr }; tasksArgs; contextsArgs;
        reps; warmup; mainNote } where rust/main/pr are Measure-LightUiRuns outputs (or $null).
        Returns nothing when $null or when neither workload has a PR result.
    .PARAMETER BuildMode  'NativeAOT' or 'JIT': how the C# harness was built, for the label.
    #>
    param([AllowNull()]$LightUi, [string]$BuildMode = 'NativeAOT')
    if ($null -eq $LightUi) { return @() }
    $workloads = [ordered]@{
        tasks    = @{ Title = 'Task viewer'; Args = (Get-PerfProp $LightUi 'tasksArgs'); Label = { param($a) $a } }
        contexts = @{ Title = 'Context propagation'; Args = (Get-PerfProp $LightUi 'contextsArgs'); Label = { param($a) if ($a -eq 'broad') { 'broad (root providers change)' } else { 'local (one leaf''s state)' } } }
    }
    $present = @($workloads.Keys | Where-Object { $null -ne (Get-PerfProp (Get-PerfProp $LightUi $_) 'pr') })
    if ($present.Count -eq 0) { return @() }

    $lines = [System.Collections.Generic.List[string]]::new()
    # The Rust port is native code; a JIT C# build is labelled so it is never read as like-for-like.
    $buildLabel = if ($BuildMode -eq 'JIT') { 'JIT build, not like-for-like with the native Rust binary' } else { 'NativeAOT' }
    $reps = Get-PerfProp $LightUi 'reps'; $warmup = Get-PerfProp $LightUi 'warmup'
    $lines.Add('### Light UI cross-framework (commit latency per action)')
    $lines.Add('')
    $lines.Add("StocksGrid is dominated by WinUI's own layout and text rendering, so framework overhead barely moves renders/sec there. These two workloads from the Rust port (``test_reactor_perf --workload tasks|contexts``) keep the UI small and time each scripted action **from dispatch to the end of the target component's commit** (Rust: its post-commit effect; Reactor: the end of the render pass in which its effect ran), excluding later layout and presentation. The C# side is ``StressPerf.LightUi`` ($buildLabel), a port of the same tree and script. Each exe ran $reps times after $warmup warmup run(s), interleaved on this runner; cells are the median across runs of each run's median (and p95) commit time. &Delta; is the mean of the run-by-run changes between ``main`` and PR (alternating which goes first), so it can differ from the change between the two median cells; a cell is flagged only when its 95% CI clears &plusmn;$($script:LightUiMinEffectPct)%.")
    $lines.Add('')
    foreach ($gone in @($workloads.Keys | Where-Object { $present -notcontains $_ })) {
        $lines.Add('> [!WARNING]')
        $lines.Add("> The $($workloads[$gone].Title.ToLowerInvariant()) workload produced no PR result on this runner, so its table is missing. See the run log and the shard's artifact.")
        $lines.Add('')
    }
    $mainNote = Get-PerfProp $LightUi 'mainNote'
    if ($mainNote) {
        $lines.Add("> [!NOTE]")
        $lines.Add("> $mainNote")
        $lines.Add('')
    }
    $down = [char]0x2193
    foreach ($w in $present) {
        $spec = $workloads[$w]
        $set = Get-PerfProp $LightUi $w
        $rust = Get-PerfProp $set 'rust'; $main = Get-PerfProp $set 'main'; $pr = Get-PerfProp $set 'pr'
        $argText = if ($spec.Args) { " (``$($spec.Args)``)" } else { '' }
        $lines.Add("#### $($spec.Title)$argText")
        $lines.Add('')
        # A failed launch drops that run (and, for main/PR, its pair), so say when a column
        # rests on fewer runs than planned instead of presenting it as a full measurement.
        $short = @(foreach ($col in @(@('Rust', $rust), @('main', $main), @('PR', $pr))) {
                $n = Get-PerfProp $col[1] 'RunCount'
                if ($null -ne $n -and $null -ne $reps -and [int]$n -lt [int]$reps) { "$($col[0]) $n/$reps" }
            })
        if ($short.Count) {
            $lines.Add('> [!WARNING]')
            $lines.Add("> Some runs failed, so these columns rest on fewer runs than planned: $($short -join ', '). See the run log.")
            $lines.Add('')
        }
        $lines.Add("| Action | Rust ``windows-reactor`` | Reactor ``main`` | Reactor (this PR) | &Delta; paired mean (95% CI) | Status |")
        $lines.Add('|---|--:|--:|--:|--:|:--|')
        $alloc = [System.Collections.Generic.List[string]]::new()
        foreach ($a in @(Get-PerfProp $pr 'Actions')) {
            $name = [string]$a.Action
            $find = { param($agg) if ($null -eq $agg) { $null } else { @(Get-PerfProp $agg 'Actions') | Where-Object { $_.Action -eq $name } | Select-Object -First 1 } }
            $r = & $find $rust; $m = & $find $main; $p = $a
            $msCell = { param($row) if ($null -eq $row -or $null -eq $row.MedianMs) { 'n/a' } else { "$(Format-PerfNumber $row.MedianMs 2) ms <sub>p95 $(Format-PerfNumber $row.P95Ms 2)</sub>" } }
            $delta = if ($null -ne $m) {
                Get-PerfDelta -Baseline $m.MedianMs -Candidate $p.MedianMs -LowerIsBetter $true `
                    -BaselineSamples @($m.MedianMsSamples) -CandidateSamples @($p.MedianMsSamples) -RequirePairedCI -MinEffectPct $script:LightUiMinEffectPct
            } else { [pscustomobject]@{ DeltaPct = $null; Status = 'na' } }
            $label = & $spec.Label $name
            $lines.Add(('| {0} {1} | {2} | {3} | {4} | {5} | {6} |' -f $label, $down, (& $msCell $r), (& $msCell $m), (& $msCell $p), (Format-PerfDeltaCell $delta), (Get-PerfStatusGlyph $delta.Status)))

            $kb = { param($row) if ($null -eq $row -or $null -eq $row.MeanBytes) { 'n/a' } else { "$(Format-PerfNumber ($row.MeanBytes / 1024.0) 1) KB" } }
            $rustKb = & $kb $r
            if ($null -ne $r -and $null -ne $r.Calls) { $rustKb += " <sub>$(Format-PerfNumber $r.Calls 0) allocs</sub>" }
            $aDelta = if ($null -ne $m) {
                Get-PerfDelta -Baseline $m.MeanBytes -Candidate $p.MeanBytes -LowerIsBetter $true `
                    -BaselineSamples @($m.MeanBytesSamples) -CandidateSamples @($p.MeanBytesSamples) -RequirePairedCI -MinEffectPct $script:LightUiMinEffectPct
            } else { [pscustomobject]@{ DeltaPct = $null; Status = 'na' } }
            $alloc.Add(('| {0} {1} | {2} | {3} | {4} | {5} | {6} |' -f $label, $down, $rustKb, (& $kb $m), (& $kb $p), (Format-PerfDeltaCell $aDelta), (Get-PerfStatusGlyph $aDelta.Status)))
        }
        $lines.Add('')
        $lines.Add('<details><summary>Allocated per action</summary>')
        $lines.Add('')
        $lines.Add('| Action | Rust `windows-reactor` | Reactor `main` | Reactor (this PR) | &Delta; (95% CI) | Status |')
        $lines.Add('|---|--:|--:|--:|--:|:--|')
        foreach ($l in $alloc) { $lines.Add($l) }
        $lines.Add('')
        $lines.Add('</details>')
        $lines.Add('')
    }
    $lines.Add("<sub>Light UI: Rust bytes and allocs are process-wide Rust allocator traffic; C# bytes are managed bytes allocated on the UI thread (``GC.GetAllocatedBytesForCurrentThread``), and .NET has no allocation-call counter. Neither counts WinUI's native allocations. Commit time includes dispatcher delay and native property application but not layout, virtualized row realization or presentation. Tree, script and the deliberate differences between the ports: ``tests/stress_perf/StressPerf.LightUi/README.md``.</sub>")
    $lines.Add('')
    return $lines.ToArray()
}

function Format-PerfComment {
    <#
    .SYNOPSIS
        Render the sticky two-table comparison comment (markdown), prefixed with
        the hidden marker used for update-in-place.
    .PARAMETER Main       Aggregated baseline metrics (Measure-PerfRuns output).
    .PARAMETER Pr         Aggregated PR-head metrics.
    .PARAMETER WinUI3     Aggregated vanilla-WinUI3 (StressPerf.Direct) metrics, or $null.
    .PARAMETER Rust       Aggregated Rust windows-reactor (test_reactor_perf) metrics
                          measured live on this runner, or $null when not run.
    .PARAMETER Micro      Per-bench reconciler micro-suite comparison rows
                          (Get-PerfMicroComparison output), or $null when not run.
    .PARAMETER MicroOmitReason  Why the micro section has no rows despite the leg being
                          attempted (timeout / missing exe / thrown leg). When set and Micro is
                          empty, a visible omission callout is rendered instead of a silent
                          absence. $null when the leg ran or was not requested.
    .PARAMETER MainFloor  Aggregated baseline low-mutation skip-floor metrics, or $null.
    .PARAMETER PrFloor    Aggregated PR-head low-mutation skip-floor metrics, or $null.
    .PARAMETER MainKeyed  Aggregated baseline keyed-list workload metrics, or $null.
    .PARAMETER PrKeyed     Aggregated PR-head keyed-list workload metrics, or $null.
    .PARAMETER MainFlex   Aggregated baseline flex workload metrics, or $null.
    .PARAMETER PrFlex      Aggregated PR-head flex workload metrics, or $null.
    .PARAMETER MainDataGrid  Aggregated baseline DataGrid workload metrics, or $null.
    .PARAMETER PrDataGrid    Aggregated PR-head DataGrid workload metrics, or $null.
    .PARAMETER RowMemo    Parsed opt-in row-memoization bench result (Read-RowMemoResults),
                          or $null when the row-memo leg was disabled / its build/run failed.
    .PARAMETER Context    Hashtable: Percent, Duration, Reps, Warmup, SkipFloorPercent,
                          Platform, BuildMode ('JIT' or 'NativeAOT'; NativeAOT labels
                          the headings/columns), BaseSha, HeadSha, Runner, Cpu, Cores,
                          MemoryGB, RunUrl, Timestamp, Note, and the toolchain footer keys
                          (Format-PerfRunnerFooter): DotNetSdk, TargetFramework,
                          WindowsAppSDK, WinUI, Rustc, RustRef, RustWindowsAppSDK.
    .PARAMETER IncludeCrossFramework  Render the cross-framework reference table (default
                          $true). Run-PerfBenchmark.ps1 passes $false when the cross-framework leg was not requested.
    .NOTES
        Main and Pr may both be $null when the headline StocksGrid leg was not run
        (a /perf shard without Headline in -Legs); the headline, allocation and
        cross-framework tables are then omitted and the other legs render as usual.
    #>
    param(
        [AllowNull()][pscustomobject]$Main,
        [AllowNull()][pscustomobject]$Pr,
        [AllowNull()][pscustomobject]$WinUI3,
        [AllowNull()][pscustomobject]$Rust,
        [AllowNull()][object[]]$Micro,
        [AllowNull()][string]$MicroOmitReason,
        [AllowNull()][pscustomobject]$MainFloor,
        [AllowNull()][pscustomobject]$PrFloor,
        [AllowNull()][pscustomobject]$MainKeyed,
        [AllowNull()][pscustomobject]$PrKeyed,
        [AllowNull()][pscustomobject]$MainFlex,
        [AllowNull()][pscustomobject]$PrFlex,
        [AllowNull()][pscustomobject]$MainDataGrid,
        [AllowNull()][pscustomobject]$PrDataGrid,
        [AllowNull()][pscustomobject]$RowMemo,
        [AllowNull()]$LightUi,
        [Parameter(Mandatory)][hashtable]$Context,
        [bool]$IncludeCrossFramework = $true
    )

    $nl = "`n"
    $lines = [System.Collections.Generic.List[string]]::new()

    $lines.Add($script:PerfCommentMarker)
    # BuildMode 'NativeAOT' (Run-PerfBenchmark.ps1 -Aot) labels every C# harness figure so
    # an AOT comment is never read against a JIT one. Absent / 'JIT' renders exactly as before.
    $aot = $Context.ContainsKey('BuildMode') -and $Context.BuildMode -eq 'NativeAOT'
    $aotTag = if ($aot) { ' (NativeAOT)' } else { '' }
    $lines.Add("## $([char]0x26A1) Reactor perf comparison$aotTag")
    $lines.Add('')
    foreach ($bline in (Format-PerfModeBody @PSBoundParameters)) { $lines.Add($bline) }
    foreach ($fline in (Format-PerfRunnerFooter -Context $Context -HasRust (($null -ne $Rust) -or (Test-PerfLightUiHasRust $LightUi)))) { $lines.Add($fline) }
    $lines.Add((Format-PerfGeneratedLine -Context $Context))

    if ($Context.ContainsKey('Note') -and $Context.Note) {
        $lines.Add('')
        $lines.Add("> [!NOTE]$nl> $($Context.Note)")
    }

    return ($lines -join $nl)
}

function Format-PerfRunnerFooter {
    <#
    .SYNOPSIS
        The footer lines for one runner: "<sub>Runner: CPU ...</sub>", then
        "<sub>Toolchain: .NET SDK ... · Windows App SDK ... · Rust: ...</sub>", each only
        when the context has something for it.
    .DESCRIPTION
        Toolchain keys (all optional): DotNetSdk, TargetFramework, WindowsAppSDK, WinUI,
        Rustc, RustRef, RustWindowsAppSDK. With -HasRust (the run has a Rust result) and a
        C# WindowsAppSDK that differs from RustWindowsAppSDK, a WARNING callout follows: the
        cross-framework table then compares two Windows App SDK runtimes.
    #>
    param(
        [Parameter(Mandatory)][hashtable]$Context,
        [string]$Label = 'Runner',
        [string]$ToolchainLabel = 'Toolchain',
        [bool]$HasRust = $false
    )
    $has = { param([string]$k) $Context.ContainsKey($k) -and $Context[$k] }
    $out = @()
    $ctxBits = @()
    if (& $has 'Cpu')      { $ctxBits += "CPU: $($Context.Cpu)" }
    if (& $has 'Cores')    { $ctxBits += "$($Context.Cores) logical cores" }
    if (& $has 'MemoryGB') { $ctxBits += "$($Context.MemoryGB) GB RAM" }
    if (& $has 'Runner')   { $ctxBits += "runner: $($Context.Runner)" }
    if ($ctxBits.Count -gt 0) { $out += "<sub>${Label}: " + ($ctxBits -join ' &middot; ') + ".</sub>" }

    $tool = @()
    if (& $has 'DotNetSdk') {
        $tool += ".NET SDK $($Context.DotNetSdk)" + $(if (& $has 'TargetFramework') { " ($($Context.TargetFramework))" } else { '' })
    } elseif (& $has 'TargetFramework') {
        $tool += [string]$Context.TargetFramework
    }
    if (& $has 'WindowsAppSDK') {
        $tool += "Windows App SDK $($Context.WindowsAppSDK)" + $(if (& $has 'WinUI') { " (WinUI $($Context.WinUI))" } else { '' })
    } elseif (& $has 'WinUI') {
        $tool += "WinUI $($Context.WinUI)"
    }
    $rust = @()
    if (& $has 'Rustc')   { $rust += [string]$Context.Rustc }
    if (& $has 'RustRef') { $rust += "windows-rs ``$($Context.RustRef)``" }
    $rustText = $rust -join ', '
    if (& $has 'RustWindowsAppSDK') {
        $rustText = if ($rustText) { "$rustText (Windows App SDK $($Context.RustWindowsAppSDK))" } else { "Windows App SDK $($Context.RustWindowsAppSDK)" }
    }
    if ($rustText) { $tool += "Rust: $rustText" }
    if ($tool.Count -gt 0) { $out += "<sub>${ToolchainLabel}: " + ($tool -join ' &middot; ') + ".</sub>" }

    if ($HasRust -and (& $has 'WindowsAppSDK') -and (& $has 'RustWindowsAppSDK') -and
        [string]$Context.WindowsAppSDK -ne [string]$Context.RustWindowsAppSDK) {
        $out += ''
        $out += '> [!WARNING]'
        $out += "> **The cross-framework table compares different Windows App SDK runtimes:** the C# harnesses ran on $($Context.WindowsAppSDK), the Rust port on $($Context.RustWindowsAppSDK), so read its C#-vs-Rust gap with that in mind. /perf builds the C# harnesses on the Rust pin's version, so there this means the plan job could not resolve it (see its log)."
        $out += ''
    }
    return $out
}

function Format-PerfGeneratedLine {
    <# The closing "Generated by perf-compare.yml · PR sha vs main sha · timestamp · run log" line. #>
    param([Parameter(Mandatory)][hashtable]$Context)
    $shaBits = @()
    if ($Context.ContainsKey('HeadSha') -and $Context.HeadSha) { $shaBits += "PR ``$($Context.HeadSha)``" }
    if ($Context.ContainsKey('BaseSha') -and $Context.BaseSha) { $shaBits += "main ``$($Context.BaseSha)``" }
    $genLine = "<sub>Generated by ``.github/workflows/perf-compare.yml``"
    if ($shaBits.Count -gt 0) { $genLine += ' &middot; ' + ($shaBits -join ' vs ') }
    if ($Context.ContainsKey('Timestamp') -and $Context.Timestamp) { $genLine += " &middot; $($Context.Timestamp)" }
    if ($Context.ContainsKey('RunUrl') -and $Context.RunUrl) { $genLine += " &middot; [run log]($($Context.RunUrl))" }
    return $genLine + '.</sub>'
}

function Format-PerfModeBody {
    <#
    .SYNOPSIS
        The body of a one-build-mode comparison: the methodology line, every table and
        the table footnotes, as markdown lines. Shared by Format-PerfComment (one run)
        and Format-PerfMergedComment (one section per build mode, merged across /perf
        shards). Takes the same parameters as Format-PerfComment.
    #>
    param(
        [AllowNull()][pscustomobject]$Main,
        [AllowNull()][pscustomobject]$Pr,
        [AllowNull()][pscustomobject]$WinUI3,
        [AllowNull()][pscustomobject]$Rust,
        [AllowNull()][object[]]$Micro,
        [AllowNull()][string]$MicroOmitReason,
        [AllowNull()][pscustomobject]$MainFloor,
        [AllowNull()][pscustomobject]$PrFloor,
        [AllowNull()][pscustomobject]$MainKeyed,
        [AllowNull()][pscustomobject]$PrKeyed,
        [AllowNull()][pscustomobject]$MainFlex,
        [AllowNull()][pscustomobject]$PrFlex,
        [AllowNull()][pscustomobject]$MainDataGrid,
        [AllowNull()][pscustomobject]$PrDataGrid,
        [AllowNull()][pscustomobject]$RowMemo,
        [AllowNull()]$LightUi,
        [Parameter(Mandatory)][hashtable]$Context,
        [bool]$IncludeCrossFramework = $true
    )

    $lines = [System.Collections.Generic.List[string]]::new()
    $add = { param($t) $lines.Add($t) }

    $aot = $Context.ContainsKey('BuildMode') -and $Context.BuildMode -eq 'NativeAOT'
    $aotTag = if ($aot) { ' (NativeAOT)' } else { '' }
    $hasHeadline = ($null -ne $Main) -and ($null -ne $Pr)
    $plat = if ($Context.ContainsKey('Platform') -and $Context.Platform) { $Context.Platform } else { 'x64' }
    $buildDesc = if ($aot) { "$plat Release **NativeAOT** (``dotnet publish``)" } else { "$plat Release" }
    $methodology = if ($hasHeadline) {
        "**Workload:** ``StressPerf.ReactorOptimized``$aotTag StocksGrid &middot; " +
        "``--percent $($Context.Percent) --duration $($Context.Duration)`` &middot; $buildDesc &middot; " +
        "median of $($Context.Reps) paired runs ($($Context.Warmup) warmup dropped); Δ is the mean change with a 95% CI &middot; " +
        "PR head and ``main`` built and run **interleaved on the same runner**."
    } else {
        "**Method:** ``--duration $($Context.Duration)`` &middot; $buildDesc &middot; " +
        "median of $($Context.Reps) paired runs ($($Context.Warmup) warmup dropped); Δ is the mean change with a 95% CI &middot; " +
        "PR head and ``main`` built and run **interleaved on the same runner**."
    }
    & $add $methodology
    & $add ''

    # ── Table 1: regression vs main ──────────────────────────────────────────
    if ($hasHeadline) {
        & $add "### Regression vs ``main`` baseline"
        & $add ''
        & $add ('| Metric | `main` (baseline{0}) | This PR{1} | Δ (95% CI) | Status |' -f $(if ($aot) { ', NativeAOT' } else { '' }), $aotTag)
        & $add '|---|--:|--:|--:|:--|'
        foreach ($m in $script:PerfMetricSpec) {
            $bVal = $Main.($m.Key)
            $pVal = $Pr.($m.Key)
            $spread = [math]::Max([double]$Main."$($m.Key)Spread", [double]$Pr."$($m.Key)Spread")
            $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
                -BaselineSamples $Main."$($m.Key)Samples" -CandidateSamples $Pr."$($m.Key)Samples"
            $row = '| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
                (Format-PerfNumber $bVal $m.Digits), `
                (Format-PerfNumber $pVal $m.Digits), `
                (Format-PerfDeltaCell $delta), `
                (Get-PerfStatusGlyph $delta.Status)
            & $add $row
        }
        & $add ''
    }

    # ── Low-mutation skip-floor table (--percent ~0) ─────────────────────────
    # A second interleaved A/B leg at near-zero mutation. With ~1 cell changing per
    # tick, reconcile/diff isolate the O(n) positional child skip-walk floor that the
    # 50%-mutation headline table above dilutes — the signal a structural-skip
    # optimization moves. Rendered only when both floor aggregates are present.
    $floorPct = if ($Context.ContainsKey('SkipFloorPercent')) { [double]$Context.SkipFloorPercent } else { 0 }
    foreach ($fline in (Format-PerfSkipFloorSection -MainFloor $MainFloor -PrFloor $PrFloor -Percent $floorPct)) { & $add $fline }

    # ── Allocation table (Reactor main vs PR; lower is better) ────────────────
    # Rendered only when at least one side reports an allocation metric. A PR head
    # opened before this metric landed reports n/a until rebased onto main.
    $hasAlloc = $hasHeadline -and (
                ($null -ne $Main.AllocBytesPerRender) -or ($null -ne $Pr.AllocBytesPerRender) -or
                ($null -ne $Main.Gen0PerKRenders) -or ($null -ne $Pr.Gen0PerKRenders))
    if ($hasAlloc) {
        & $add "### Allocation (Reactor) &mdash; lower is better"
        & $add ''
        & $add '| Metric | `main` (baseline) | This PR | Δ (95% CI) | Status |'
        & $add '|---|--:|--:|--:|:--|'
        foreach ($m in $script:PerfAllocMetricSpec) {
            $bVal = $Main.($m.Key)
            $pVal = $Pr.($m.Key)
            $spread = [math]::Max([double]$Main."$($m.Key)Spread", [double]$Pr."$($m.Key)Spread")
            $delta = Get-PerfDelta -Baseline $bVal -Candidate $pVal -LowerIsBetter $m.LowerIsBetter -SpreadPct $spread `
                -BaselineSamples $Main."$($m.Key)Samples" -CandidateSamples $Pr."$($m.Key)Samples"
            $row = '| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
                (Format-PerfNumber $bVal $m.Digits), `
                (Format-PerfNumber $pVal $m.Digits), `
                (Format-PerfDeltaCell $delta), `
                (Get-PerfStatusGlyph $delta.Status)
            & $add $row
        }
        & $add ''
    }

    # ── Keyed-list workload table (StressPerf.KeyedList) ─────────────────────
    # A separate macro workload driving the child reconciler's KEYED arm
    # (ReconcileKeyed → ReconcileKeyedMiddle, the LIS minimal-move pass) that the
    # positional StocksGrid cells above never reach. The sensitive macro signal for
    # keyed-diff optimizations. Rendered only when both keyed aggregates are present.
    $keyedPct = if ($Context.ContainsKey('Percent')) { [double]$Context.Percent } else { 50 }
    foreach ($kline in (Format-PerfKeyedListSection -MainKeyed $MainKeyed -PrKeyed $PrKeyed -Percent $keyedPct)) { & $add $kline }

    # ── Flex/Yoga layout workload table (StressPerf.Flex) ────────────────────
    # A separate macro workload driving the FlexPanel / Yoga LAYOUT engine — a deep
    # nested, fully-realized flex tree re-laid-out each tick — that neither the positional
    # StocksGrid legs nor the keyed-list leg (both child-reconcile only) reach. The
    # sensitive macro signal for Yoga/Flex layout-engine alloc + memory optimizations.
    # Rendered only when both flex aggregates are present.
    $flexPct = if ($Context.ContainsKey('Percent')) { [double]$Context.Percent } else { 50 }
    foreach ($fline in (Format-PerfFlexSection -MainFlex $MainFlex -PrFlex $PrFlex -Percent $flexPct)) { & $add $fline }

    # ── DataGrid control workload table (StressPerf.DataGrid) ────────────────
    # A separate macro workload driving the real DataGrid control (DataGridComponent) —
    # its per-render array/LINQ rebuilds (#663/#669) and per-cell/row modifier-delegate
    # churn (#671) — that neither the positional StocksGrid legs, the keyed-list leg nor
    # the flex layout leg reach. The sensitive macro signal for DataGrid allocation +
    # delegate-stability optimizations. Rendered only when both DataGrid aggregates present.
    $dataGridPct = if ($Context.ContainsKey('Percent')) { [double]$Context.Percent } else { 50 }
    foreach ($dline in (Format-PerfDataGridSection -MainDataGrid $MainDataGrid -PrDataGrid $PrDataGrid -Percent $dataGridPct)) { & $add $dline }

    # ── Row memoization (opt-in) — same-build Baseline vs Memo ───────────────
    # A single PR-head build that internally A/Bs the #327 Memo(key, () => row) opt-in
    # keyed row memo (Baseline vs Memo) — the win the StocksGrid legs can't show (they
    # never opt in) and `main` can't even build (it lacks the Memo API), so this leg is
    # single-tree / best-effort. Rendered only when the bench produced a parseable result.
    foreach ($rline in (Format-PerfRowMemoSection -RowMemo $RowMemo)) { & $add $rline }

    # ── Reconciler micro-benchmarks (ns-resolution, WinUI-undiluted) ──────────
    # Rendered only when the PerfBench.ControlModel micro leg produced results for
    # both sides. Resolves Core/Reconciler time + allocation deltas the macro
    # StocksGrid workload above cannot (it is render-bound and working-set diluted).
    foreach ($mline in (Format-PerfMicroSection -Micro $Micro -OmitReason $MicroOmitReason)) { & $add $mline }

    # ── Table 2: cross-framework reference ───────────────────────────────────
    # Needs the headline main + PR aggregates (the two Reactor columns) measured on the same
    # runner as the WinUI3 + Rust columns, so it is skipped with the headline leg.
    $hasCross = $IncludeCrossFramework -and $hasHeadline
    if ($hasCross) {
        & $add "### Cross-framework reference (same StocksGrid workload)"
        & $add ''
        $reactorTag = if ($aot) { ', NativeAOT' } else { '' }
        & $add ('| Metric | vanilla WinUI3{2}{0} | Rust `windows-reactor`{1} | Reactor (`main`{3}) | Reactor (this PR{3}) |' -f [char]0x00B9, [char]0x00B2, $aotTag, $reactorTag)
        & $add '|---|--:|--:|--:|--:|'
        foreach ($m in $script:PerfMetricSpec) {
            $w = if ($null -ne $WinUI3) { $WinUI3.($m.Key) } else { $null }
            $r = if ($null -ne $Rust) { $Rust.($m.Key) } else { $null }
            $row = '| {0} {1} | {2} | {3} | {4} | {5} |' -f `
                $m.Label, $m.Arrow, `
                (Format-PerfNumber $w $m.Digits), `
                (Format-PerfNumber $r $m.Digits), `
                (Format-PerfNumber $Main.($m.Key) $m.Digits), `
                (Format-PerfNumber $Pr.($m.Key) $m.Digits)
            & $add $row
        }
        & $add ''
    }

    # ── Light-UI cross-framework tables (StressPerf.LightUi vs the Rust port) ──
    # Independent of the headline leg: the LightUi leg runs its own exes on its own shard.
    foreach ($lline in (Format-PerfLightUiSection -LightUi $LightUi -BuildMode $(if ($aot) { 'NativeAOT' } else { 'JIT' }))) { & $add $lline }

    # ── Footnotes ────────────────────────────────────────────────────────────
    $up = [char]0x2191; $down = [char]0x2193
    $rustNote = if ($null -ne $Rust) {
        'Built from source and measured **live on this runner**.'
    } else {
        '*Not run* on this runner (Rust toolchain/checkout unavailable or the Rust leg failed) — its cells read *n/a*.'
    }
    & $add "<sub>$up higher is better &middot; $down lower is better. **Within noise** = the 95% confidence interval of the paired Δ includes 0 (no change resolvable at this sample size); $([char]0x2705) improvement / $([char]0x26A0)$([char]0xFE0F) regression require the CI to **exclude** 0.</sub>"
    if ($hasHeadline) {
        & $add "<sub>Allocation metrics (alloc bytes/render, Gen0 GC) are the sensitive signal for allocation-reduction work, where the mean-ms / memory figures are largely flat. They read *n/a* for a harness built from a revision that predates them (rebase the PR onto ``main`` to populate them).</sub>"
    }
    if ($null -ne $Micro -and @($Micro).Count -gt 0) {
        if ($script:MicroNsAutoFlag) {
            & $add "<sub>Reconciler micro-benchmarks run ``PerfBench.ControlModel --variant Reactor`` (M1&ndash;M13) as a headless loop bracketed by per-thread alloc + GC counters &mdash; ns-resolution and free of WinUI render / working-set dilution, so they resolve Core/Reconciler time and allocation deltas the macro StocksGrid workload cannot. ``main`` and PR each link their own ``src/Reactor`` build and are **rep-interleaved** (a fresh alternated process per rep), so the paired ns CI is unbiased. The **Status** column combines ns/op and allocated bytes/op &mdash; a bench flags when either axis' 95% CI clears its minimum-effect band, and $([char]0x2195)$([char]0xFE0F) mixed when the axes disagree.</sub>"
        } else {
            & $add "<sub>Reconciler micro-benchmarks run ``PerfBench.ControlModel --variant Reactor`` (M1&ndash;M13) as a headless loop bracketed by per-thread alloc + GC counters &mdash; ns-resolution and free of WinUI render / working-set dilution, so they resolve Core/Reconciler allocation deltas the macro StocksGrid workload cannot. ``main`` and PR each link their own ``src/Reactor`` build and are rep-interleaved (a fresh alternated process per rep); Δ is the paired 95% CI over per-rep means. The **Status** column tracks allocated bytes/op (deterministic for identical code); ns/op is informational &mdash; its paired CI is now unbiased but the flag stays dormant pending a real-CI identical-binary band calibration.</sub>"
        }
    }
    if ($hasCross) {
        & $add "<sub>$([char]0x00B9) vanilla WinUI3 = ``StressPerf.Direct`` (imperative; no virtual-DOM, so it has no reconcile/diff phase — those cells read *n/a*). Measured live on this runner.</sub>"
        & $add "<sub>$([char]0x00B2) Rust = ``test_reactor_perf`` from [microsoft/windows-rs](https://github.com/microsoft/windows-rs/tree/master/crates/tests/libs/reactor_perf) — a port of this harness (same StocksGrid, same ``--percent``/``--duration`` CLI). $rustNote</sub>"
    }
    & $add "<sub>Absolute numbers are runner-dependent — trust the **Δ vs main**, not the absolute values. Memory (working set) is the noisiest metric.</sub>"
    if ($aot) {
        $jitOnly = if (($null -ne $Micro -and @($Micro).Count -gt 0) -or $null -ne $RowMemo) { ' The micro-suite and row-memo bench remain JIT builds.' } else { '' }
        & $add "<sub>**NativeAOT run** (``Run-PerfBenchmark.ps1 -Aot``): the C# StressPerf harnesses were published with NativeAOT on both sides, for a like-for-like read against the native Rust binary. Do not compare these figures with a JIT (``dotnet build``) run or baseline.$jitOnly</sub>"
    }

    return $lines.ToArray()
}

# ── /perf shards: per-leg selection, the checked-in shard plan, and the merged comment ──
#
# perf-compare.yml splits one /perf into parallel shards (perf-shards.json): each is a
# separate job that runs Run-PerfBenchmark.ps1 in compare mode for a subset of legs in one
# build mode, interleaving main and PR on its own runner. A final job renders all shards'
# result.json files into one comment with Format-PerfMergedComment. A delta is only ever
# computed inside one shard, so nothing is paired across runners.

# Every selectable compare-mode leg, in comment order. SkipFloor and CrossFramework reuse
# the headline leg's StocksGrid exes / PR aggregate, so they require Headline. LightUi runs
# its own exes (StressPerf.LightUi and the Rust port's light workloads), so it does not.
$script:PerfLegNames = @('Headline', 'SkipFloor', 'KeyedList', 'Flex', 'DataGrid', 'Micro', 'RowMemo', 'CrossFramework', 'LightUi')
$script:PerfLegsNeedingHeadline = @('SkipFloor', 'CrossFramework')

# result.json fields each leg owns. The merged comment takes a field only from the shard
# that ran its leg, never from a shard that merely serialized an empty placeholder.
$script:PerfLegFields = [ordered]@{
    Headline       = @('main', 'pr')
    SkipFloor      = @('mainFloor', 'prFloor')
    KeyedList      = @('mainKeyed', 'prKeyed')
    Flex           = @('mainFlex', 'prFlex')
    DataGrid       = @('mainDataGrid', 'prDataGrid')
    Micro          = @('micro', 'microOmitReason')
    RowMemo        = @('rowMemo')
    CrossFramework = @('winui3', 'rust')
    LightUi        = @('lightUi')
}

# result.json field -> Format-PerfModeBody parameter.
$script:PerfResultFieldParams = @{
    main = 'Main'; pr = 'Pr'; winui3 = 'WinUI3'; rust = 'Rust'; micro = 'Micro'; microOmitReason = 'MicroOmitReason'
    mainFloor = 'MainFloor'; prFloor = 'PrFloor'; mainKeyed = 'MainKeyed'; prKeyed = 'PrKeyed'
    mainFlex = 'MainFlex'; prFlex = 'PrFlex'; mainDataGrid = 'MainDataGrid'; prDataGrid = 'PrDataGrid'; rowMemo = 'RowMemo'
    lightUi = 'LightUi'
}

function Resolve-PerfLegs {
    <#
    .SYNOPSIS
        Turn a -Legs list into the on/off state of every compare-mode leg.
    .DESCRIPTION
        Names are matched case-insensitively against $script:PerfLegNames; an entry may
        also be a comma-separated list ("Headline,SkipFloor"), which is what `pwsh -File`
        passes for -Legs. An unknown
        name, or SkipFloor / CrossFramework without Headline, throws: a mis-typed shard
        plan must fail loudly instead of silently dropping a table.
    .OUTPUTS
        Ordered hashtable keyed by canonical leg name (Headline, SkipFloor, ...) -> bool.
    #>
    param([Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Legs)
    $state = [ordered]@{}
    foreach ($n in $script:PerfLegNames) { $state[$n] = $false }
    foreach ($raw in @($Legs | ForEach-Object { ([string]$_) -split ',' })) {
        $name = ([string]$raw).Trim()
        if (-not $name) { continue }
        $canon = $script:PerfLegNames | Where-Object { $_ -ieq $name } | Select-Object -First 1
        if (-not $canon) { throw "Unknown perf leg '$name'. Valid legs: $($script:PerfLegNames -join ', ')." }
        $state[$canon] = $true
    }
    if (-not $state.Headline) {
        foreach ($dep in $script:PerfLegsNeedingHeadline) {
            if ($state[$dep]) { throw "Perf leg '$dep' needs the 'Headline' leg in the same run (it reuses the headline StocksGrid build and PR aggregate)." }
        }
    }
    return $state
}

function Resolve-PerfIncludeSwitches {
    <#
    .SYNOPSIS
        The final on/off state of every compare-mode leg for Run-PerfBenchmark.ps1, from
        either -Legs or its -Include* switches.
    .DESCRIPTION
        -Legs (the /perf shard form) names exactly the legs to run; combining it with an
        explicitly passed -Include* switch throws, so there is one source of truth. Without
        -Legs the -Include* values stand, except that SkipFloor and CrossFramework need
        Headline: left at their defaults they are switched off with it, and passed
        explicitly without it they throw.
    .PARAMETER Legs           The -Legs value; omit when -Legs was not passed.
    .PARAMETER Include        Current -Include* values keyed by leg name (Headline, SkipFloor, ...).
    .PARAMETER BoundIncludes  Names of the -Include* parameters passed explicitly.
    .OUTPUTS
        Ordered hashtable keyed by canonical leg name -> bool.
    #>
    param(
        [AllowEmptyCollection()][string[]]$Legs,
        [Parameter(Mandatory)][hashtable]$Include,
        [AllowEmptyCollection()][string[]]$BoundIncludes = @()
    )
    if ($PSBoundParameters.ContainsKey('Legs')) {
        if (@($BoundIncludes).Count) { throw "-Legs cannot be combined with $(@($BoundIncludes) -join ', '); list the legs to run in -Legs instead." }
        $state = Resolve-PerfLegs -Legs $Legs
        if (-not ($state.Values -contains $true)) { throw '-Legs selects no legs.' }
        return $state
    }
    $state = [ordered]@{}
    foreach ($n in $script:PerfLegNames) { $state[$n] = [bool]$Include[$n] }
    if (-not $state.Headline) {
        foreach ($dep in $script:PerfLegsNeedingHeadline) {
            # An explicitly requested dependent leg is an error, like in -Legs; only the
            # all-on defaults are dropped quietly.
            if ($state[$dep] -and (@($BoundIncludes) -contains "Include$dep")) {
                throw "-Include$dep needs the headline leg; it reuses the headline StocksGrid build and PR aggregate. Drop -IncludeHeadline:`$false or -Include$dep."
            }
            $state[$dep] = $false
        }
    }
    return $state
}

function Get-PerfBuildModeName {
    <# Map a shard-plan mode ('jit' / 'aot') to the result.json buildMode ('JIT' / 'NativeAOT'). #>
    param([Parameter(Mandatory)][string]$Mode)
    switch ($Mode.ToLowerInvariant()) {
        'jit' { return 'JIT' }
        'aot' { return 'NativeAOT' }
        default { throw "Unknown perf shard mode '$Mode' (expected 'jit' or 'aot')." }
    }
}

function Read-PerfShardPlan {
    <#
    .SYNOPSIS
        Load and validate the /perf shard plan (tests/stress_perf/ci/perf-shards.json).
    .DESCRIPTION
        Each shard is { name, mode: 'jit' | 'aot', legs: [...] }. Names must be unique and
        artifact-safe (lowercase letters, digits, '-'); legs must resolve (Resolve-PerfLegs)
        and no leg may appear twice within one mode, or the merged comment could not tell
        which shard's table to show.
    .OUTPUTS
        Array of [pscustomobject]@{ Name; Mode; BuildMode; Legs (canonical names) }.
    #>
    param([Parameter(Mandatory)][string]$Path)
    $doc = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    if (-not $doc.PSObject.Properties['shards'] -or @($doc.shards).Count -eq 0) { throw "$Path has no 'shards' array." }
    $seenNames = @{}
    $seenLegs = @{}
    $plan = foreach ($s in @($doc.shards)) {
        $name = [string]$s.name
        if ($name -cnotmatch '^[a-z0-9][a-z0-9-]*$') { throw "Shard name '$name' must be lowercase letters, digits and '-'." }
        if ($seenNames.ContainsKey($name)) { throw "Duplicate shard name '$name'." }
        $seenNames[$name] = $true
        $buildMode = Get-PerfBuildModeName -Mode ([string]$s.mode)
        $legState = Resolve-PerfLegs -Legs @($s.legs)
        $legs = @($legState.Keys | Where-Object { $legState[$_] })
        if ($legs.Count -eq 0) { throw "Shard '$name' selects no legs." }
        foreach ($leg in $legs) {
            $key = "$buildMode/$leg"
            if ($seenLegs.ContainsKey($key)) { throw "Leg '$leg' appears in both '$($seenLegs[$key])' and '$name' for $buildMode." }
            $seenLegs[$key] = $name
        }
        [pscustomobject]@{ Name = $name; Mode = ([string]$s.mode).ToLowerInvariant(); BuildMode = $buildMode; Legs = $legs }
    }
    return @($plan)
}

function ConvertTo-PerfHashtable {
    <# Shallow PSCustomObject (e.g. a result.json "context") -> hashtable; $null -> empty. #>
    param([AllowNull()]$Object)
    $h = @{}
    if ($null -eq $Object) { return $h }
    if ($Object -is [System.Collections.IDictionary]) { foreach ($k in $Object.Keys) { $h[[string]$k] = $Object[$k] }; return $h }
    foreach ($p in $Object.PSObject.Properties) { $h[$p.Name] = $p.Value }
    return $h
}

function Read-PerfShardResults {
    <#
    .SYNOPSIS
        Pair every planned shard with what its job left behind in <ArtifactsDir>/perf-<name>/.
    .DESCRIPTION
        A shard counts as 'success' only when its outcome.txt (written by the workflow from
        the benchmark step's outcome) reads success AND its result.json parses AND that
        result's buildMode matches the plan. Anything else is reported, never guessed at:
        'missing' (no artifact; the job was cancelled or never ran), 'failed' (non-success
        outcome; no, empty or unparseable result.json; no run context; or none of its legs
        produced a result) or 'mismatch' (wrong build mode). A success that is missing only
        some legs lists them in MissingLegs.
        result.json is written by a job that also built and ran PR code, so it is read as
        data only (ConvertFrom-Json), never executed.
    .OUTPUTS
        Array of [pscustomobject]@{ Name; BuildMode; Legs; Status; Detail; Result; MissingLegs }.
    #>
    param(
        [Parameter(Mandatory)][object[]]$Plan,
        [Parameter(Mandatory)][string]$ArtifactsDir,
        [string]$ArtifactPrefix = 'perf-'
    )
    foreach ($shard in $Plan) {
        $dir = Join-Path $ArtifactsDir ($ArtifactPrefix + $shard.Name)
        $status = 'success'; $detail = $null; $result = $null
        if (-not (Test-Path -LiteralPath $dir)) {
            $status = 'missing'; $detail = 'no artifact was uploaded, so the job was cancelled, timed out before its upload, or never started'
        } else {
            $outcomePath = Join-Path $dir 'outcome.txt'
            $outcome = if (Test-Path -LiteralPath $outcomePath) { (Get-Content -LiteralPath $outcomePath -Raw).Trim() } else { '' }
            $resultPath = Join-Path $dir 'result.json'
            if ($outcome -ne 'success') {
                $status = 'failed'; $detail = if ($outcome) { "the benchmark step ended '$outcome'" } else { 'the benchmark step did not record an outcome' }
            } elseif (-not (Test-Path -LiteralPath $resultPath)) {
                $status = 'failed'; $detail = 'no result.json was written'
            } else {
                try { $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json }
                catch { $status = 'failed'; $detail = 'result.json could not be parsed'; $result = $null }
                if ($status -eq 'success') {
                    # An empty file or a JSON null parses to $null without throwing; a non-object
                    # or a missing context would throw later, inside the merged render.
                    if ($null -eq $result -or $result -isnot [System.Management.Automation.PSCustomObject]) {
                        $status = 'failed'; $detail = 'result.json is empty or not a JSON object'; $result = $null
                    } elseif (-not $result.PSObject.Properties['context'] -or $result.context -isnot [System.Management.Automation.PSCustomObject]) {
                        $status = 'failed'; $detail = 'result.json has no run context'; $result = $null
                    } else {
                        $mode = if ($result.PSObject.Properties['buildMode']) { [string]$result.buildMode } else { '' }
                        if ($mode -ne $shard.BuildMode) {
                            $status = 'mismatch'; $detail = "result.json reports build mode '$mode', expected '$($shard.BuildMode)'"; $result = $null
                        }
                    }
                }
            }
        }
        # Legs the shard asked for but got no table from (Run-PerfBenchmark.ps1 records them).
        $missingLegs = @()
        if ($null -ne $result -and $result.PSObject.Properties['missingLegs']) {
            $missingLegs = @(@($result.missingLegs) | ForEach-Object { [string]$_ } | Where-Object { @($shard.Legs) -contains $_ })
            if (@($shard.Legs).Count -gt 0 -and $missingLegs.Count -eq @($shard.Legs).Count) {
                $status = 'failed'; $detail = 'none of its legs produced a result'; $result = $null
            }
        }
        if ($null -ne $result) {
            # Every string in the artifact is untrusted: neutralize it once, here, so no
            # renderer downstream has to. Then render this shard's own tables on their own,
            # so a malformed payload fails this shard alone instead of its whole section.
            $result = ConvertTo-PerfSafeTree $result
            try {
                $trial = ConvertTo-PerfShardBodyArgs -Shards @([pscustomobject]@{ Legs = @($shard.Legs); Result = $result }) -BuildMode $shard.BuildMode
                $null = Format-PerfModeBody @trial
            } catch {
                $status = 'failed'; $detail = "its result.json could not be rendered ($(ConvertTo-PerfSafeText $_.Exception.Message 160))"; $result = $null
            }
        }
        if ($detail) { $detail = ConvertTo-PerfSafeText $detail 300 }
        [pscustomobject]@{ Name = $shard.Name; BuildMode = $shard.BuildMode; Legs = @($shard.Legs); Status = $status; Detail = $detail; Result = $result; MissingLegs = $missingLegs }
    }
}

function ConvertTo-PerfSafeTree {
    <#
    .SYNOPSIS
        Copy a parsed result.json with every string leaf passed through
        ConvertTo-PerfSafeText; numbers, booleans and nulls are kept as they are.
    #>
    param([AllowNull()]$Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [string]) { return (ConvertTo-PerfSafeText $Value 1000) }
    if ($Value -is [System.Management.Automation.PSCustomObject]) {
        $copy = [ordered]@{}
        foreach ($p in $Value.PSObject.Properties) { $copy[$p.Name] = ConvertTo-PerfSafeTree $p.Value }
        return [pscustomobject]$copy
    }
    if ($Value -is [System.Collections.IList]) {
        return , @(foreach ($item in $Value) { ConvertTo-PerfSafeTree $item })
    }
    return $Value
}

function ConvertTo-PerfShardBodyArgs {
    <#
    .SYNOPSIS
        Build the Format-PerfModeBody arguments for one build mode from its successful
        shards: each table's fields come only from the shard whose legs own it.
    #>
    param([Parameter(Mandatory)][object[]]$Shards, [Parameter(Mandatory)][string]$BuildMode)
    $bodyArgs = @{}
    $crossFramework = $false
    foreach ($s in $Shards) {
        foreach ($leg in @($s.Legs)) {
            if ($leg -eq 'CrossFramework') { $crossFramework = $true }
            foreach ($field in $script:PerfLegFields[$leg]) {
                $prop = $s.Result.PSObject.Properties[$field]
                if ($null -ne $prop -and $null -ne $prop.Value) { $bodyArgs[$script:PerfResultFieldParams[$field]] = $prop.Value }
            }
        }
    }
    # Micro is [object[]]; a one-row JSON array can come back unwrapped.
    if ($bodyArgs.ContainsKey('Micro')) { $bodyArgs['Micro'] = @($bodyArgs['Micro']) }
    if ($bodyArgs.ContainsKey('MicroOmitReason')) { $bodyArgs['MicroOmitReason'] = [string]$bodyArgs['MicroOmitReason'] }
    # Run parameters (percent, reps, ...) are identical across shards of one /perf;
    # take them from the first shard.
    $ctx = ConvertTo-PerfSafeContext $Shards[0].Result.context
    $ctx['BuildMode'] = $BuildMode
    $bodyArgs['Context'] = $ctx
    $bodyArgs['IncludeCrossFramework'] = $crossFramework
    return $bodyArgs
}

function ConvertTo-PerfSafeText {
    <#
    .SYNOPSIS
        Make a string from a shard's result.json safe to drop into the sticky comment:
        one line, length-capped, with no HTML tags and no @mentions. result.json is
        written by a job that runs PR code, so its strings are untrusted.
    #>
    param([AllowNull()]$Value, [int]$MaxLength = 200)
    if ($null -eq $Value) { return $null }
    $t = ([string]$Value -replace '\s+', ' ').Trim()
    if ($t.Length -gt $MaxLength) { $t = $t.Substring(0, $MaxLength - 3) + '...' }
    return ($t -replace '<', '&lt;' -replace '>', '&gt;' -replace '@', '&#64;')
}

function ConvertTo-PerfSafeContext {
    <# A result.json "context" as a hashtable with its strings sanitized and its numbers coerced. #>
    param([AllowNull()]$Object)
    $h = ConvertTo-PerfHashtable $Object
    $safe = @{}
    foreach ($k in @('Percent', 'Duration', 'Reps', 'Warmup', 'SkipFloorPercent', 'Cores', 'MemoryGB')) {
        if ($h.ContainsKey($k) -and $null -ne $h[$k]) {
            $d = 0.0
            if ([double]::TryParse([string]$h[$k], [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$d)) { $safe[$k] = $d }
        }
    }
    foreach ($k in @('Platform', 'Cpu', 'Runner')) {
        if ($h.ContainsKey($k) -and $h[$k]) { $safe[$k] = ConvertTo-PerfSafeText $h[$k] 120 }
    }
    # Toolchain footer (Format-PerfRunnerFooter). Versions and the TFM are short tokens;
    # rustc's banner carries a commit hash and date.
    $toolchainMax = [ordered]@{ DotNetSdk = 40; TargetFramework = 60; WindowsAppSDK = 40; WinUI = 40; Rustc = 100; RustWindowsAppSDK = 40 }
    foreach ($k in $toolchainMax.Keys) {
        if ($h.ContainsKey($k) -and $h[$k]) { $safe[$k] = ConvertTo-PerfSafeText $h[$k] $toolchainMax[$k] }
    }
    # Rendered inside a code span, so only a hex short SHA is kept.
    if ($h.ContainsKey('RustRef') -and [string]$h.RustRef -cmatch '^[0-9a-f]{7,40}$') { $safe['RustRef'] = [string]$h.RustRef }
    if ($h.ContainsKey('Note') -and $h.Note) { $safe['Note'] = ConvertTo-PerfSafeText $h.Note 1000 }
    return $safe
}

function Format-PerfMergedComment {
    <#
    .SYNOPSIS
        Render the sticky /perf comment from every shard: one section per build mode
        (JIT, then NativeAOT), each holding the tables of that mode's shards.
    .DESCRIPTION
        Within a section, each table comes from exactly one shard (the one whose legs own
        it, $script:PerfLegFields), so every Δ still pairs main and PR runs that were
        interleaved on one runner. Shards that did not succeed get a visible caution naming
        their legs instead of a silent gap. Each section lists the runner of every shard
        that contributed to it.
    .PARAMETER Shards   Read-PerfShardResults output.
    .PARAMETER Context  Hashtable: HeadSha, BaseSha (already shortened), RunUrl, Timestamp.
    #>
    param(
        [Parameter(Mandatory)][object[]]$Shards,
        [Parameter(Mandatory)][hashtable]$Context,
        # Collects the build modes whose section could not be rendered, so the caller can
        # fail the run (Merge-PerfResults.ps1 does).
        [AllowNull()][System.Collections.Generic.List[string]]$RenderFailures
    )
    $nl = "`n"
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add($script:PerfCommentMarker)
    $lines.Add("## $([char]0x26A1) Reactor perf comparison")
    $lines.Add('')
    $lines.Add('Each StressPerf workload is measured in two builds: **JIT** (`dotnet build`, tiered compilation) and **NativeAOT** (`dotnet publish`, like-for-like with the native Rust port in the cross-framework table). The reconciler micro-suite and row-memo bench are JIT builds and appear only in the JIT section. In every table, `main` and this PR were run **interleaved on one runner**. The shards listed under each section ran in parallel on separate runners, so read each Δ within its own table and don''t compare absolute numbers across tables or between the two sections.')
    $lines.Add('')

    $modeLabels = [ordered]@{ JIT = 'JIT (`dotnet build`)'; NativeAOT = 'NativeAOT (`dotnet publish`)' }
    $runLink = if ($Context.ContainsKey('RunUrl') -and $Context.RunUrl) { "[run log]($($Context.RunUrl))" } else { 'run log' }
    foreach ($mode in $modeLabels.Keys) {
        $modeShards = @($Shards | Where-Object { $_.BuildMode -eq $mode })
        if ($modeShards.Count -eq 0) { continue }
        $lines.Add("## $($modeLabels[$mode])")
        $lines.Add('')

        foreach ($bad in @($modeShards | Where-Object { $_.Status -ne 'success' })) {
            $lines.Add('> [!CAUTION]')
            $lines.Add("> **``$($bad.Name)`` produced no result** ($($bad.Detail)), so its legs are missing here: $(@($bad.Legs) -join ', '). See the $runLink and the ``perf-$($bad.Name)`` artifact.")
            $lines.Add('')
        }

        $ok = @($modeShards | Where-Object { $_.Status -eq 'success' -and $null -ne $_.Result })
        foreach ($part in @($ok | Where-Object { $_.PSObject.Properties['MissingLegs'] -and @($_.MissingLegs).Count -gt 0 })) {
            $lines.Add('> [!WARNING]')
            $lines.Add("> **``$($part.Name)`` ran, but some of its legs produced no result:** $(@($part.MissingLegs) -join ', '). See the $runLink and the ``perf-$($part.Name)`` artifact.")
            $lines.Add('')
        }
        if ($ok.Count -eq 0) { continue }

        # Each shard already passed the shape checks and a render of its own tables in
        # Read-PerfShardResults. If the combined section still can't be rendered, lose
        # only this section rather than the whole comment, and report it to the caller.
        $section = [System.Collections.Generic.List[string]]::new()
        try {
            $bodyArgs = ConvertTo-PerfShardBodyArgs -Shards $ok -BuildMode $mode
            foreach ($bline in (Format-PerfModeBody @bodyArgs)) { $section.Add($bline) }

            foreach ($s in $ok) {
                $sctx = ConvertTo-PerfSafeContext $s.Result.context
                $rustProp = $s.Result.PSObject.Properties['rust']
                $shardHasRust = ((@($s.Legs) -contains 'CrossFramework') -and $null -ne $rustProp -and $null -ne $rustProp.Value) -or
                    ((@($s.Legs) -contains 'LightUi') -and (Test-PerfLightUiHasRust (Get-PerfProp $s.Result 'lightUi')))
                foreach ($rline in (Format-PerfRunnerFooter -Context $sctx -Label "Runner for ``$($s.Name)`` ($(@($s.Legs) -join ', '))" -ToolchainLabel "Toolchain for ``$($s.Name)``" -HasRust $shardHasRust)) { $section.Add($rline) }
            }
            foreach ($s in $ok) {
                $sctx = ConvertTo-PerfSafeContext $s.Result.context
                if ($sctx.ContainsKey('Note') -and $sctx.Note) {
                    $section.Add('')
                    $section.Add("> [!NOTE]$nl> **``$($s.Name)``:** $($sctx.Note)")
                }
            }
        } catch {
            $section.Clear()
            $section.Add('> [!CAUTION]')
            $section.Add("> **The $mode section could not be rendered** from its shards' results ($(ConvertTo-PerfSafeText $_.Exception.Message 200)). See the $runLink and the ``perf-*`` artifacts.")
            if ($null -ne $RenderFailures) { $RenderFailures.Add($mode) }
        }
        foreach ($l in $section) { $lines.Add($l) }
        $lines.Add('')
    }

    $lines.Add((Format-PerfGeneratedLine -Context $Context))
    return ($lines -join $nl)
}