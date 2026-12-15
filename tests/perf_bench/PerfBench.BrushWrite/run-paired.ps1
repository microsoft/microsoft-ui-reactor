# Paired, interleaved main-vs-head runs of BrushWrite.Reactor (spec 067 §13 Q5).
# Each rep runs every mode on both builds, alternating which build goes first (ABBA), then
# reports per-mode means and the paired per-rep percent change with PerfLib's 95% t interval.
# -SummarizeOnly re-reads an existing -Out file without running anything.
param(
    [string]$BaseExe,
    [string]$HeadExe,
    [int]$Reps = 8,
    [double]$Warmup = 3,
    [double]$Duration = 12,
    [int]$Cells = 4800,
    [string[]]$Modes = @('equal:text', 'equal:id', 'different:text', 'different:id', 'mixed:text', 'mixed:id'),
    [string]$Out = (Join-Path $PWD 'brushwrite.jsonl'),
    [string]$Summary = (Join-Path $PWD 'brushwrite-summary.md'),
    [switch]$Probe,
    [switch]$SummarizeOnly
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\stress_perf\ci\PerfLib.ps1')

function Invoke-One([string]$exe, [string]$label, [string]$brush, [string]$force, [int]$rep, [bool]$probe) {
    # Start-Process joins -ArgumentList with spaces, so quote the free-form values.
    $argList = @('--brush', $brush, '--force', $force, '--cells', $Cells, '--warmup', $Warmup, '--duration', $Duration,
        '--label', "`"$label#$rep`"", '--out', "`"$Out`"")
    if ($probe) { $argList += '--probe' }
    $p = Start-Process -FilePath $exe -ArgumentList $argList -PassThru
    if (-not $p.WaitForExit([int](($Warmup + $Duration + 90) * 1000))) { $p.Kill(); Write-Warning "timeout: $label $brush $force rep $rep" }
}

if (-not $SummarizeOnly) {
    if (-not $BaseExe -or -not $HeadExe) { throw '-BaseExe and -HeadExe are required unless -SummarizeOnly is set.' }
    if (Test-Path $Out) { Remove-Item $Out }
    if ($Probe) {
        foreach ($m in $Modes) {
            $b, $f = $m.Split(':')
            Invoke-One $BaseExe 'base-probe' $b $f 0 $true
            Invoke-One $HeadExe 'head-probe' $b $f 0 $true
        }
    }
    for ($rep = 1; $rep -le $Reps; $rep++) {
        foreach ($m in $Modes) {
            $b, $f = $m.Split(':')
            $order = if ($rep % 2) { @(@($BaseExe, 'base'), @($HeadExe, 'head')) } else { @(@($HeadExe, 'head'), @($BaseExe, 'base')) }
            foreach ($o in $order) { Invoke-One $o[0] $o[1] $b $f $rep $false }
        }
        Write-Host "rep $rep/$Reps done"
    }
}

$rows = Get-Content $Out | ForEach-Object { $_ | ConvertFrom-Json }
$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine("| Mode | Metric | main | head | Δ % (paired mean) | 95% CI | n |")
[void]$md.AppendLine("|---|---|---|---|---|---|---|")
foreach ($m in $Modes) {
    $b, $f = $m.Split(':')
    foreach ($metric in 'updatesPerSec', 'avgDiffMs', 'medianDiffMs') {
        $base = [System.Collections.Generic.List[object]]::new()
        $head = [System.Collections.Generic.List[object]]::new()
        foreach ($rep in 1..$Reps) {
            $br = $rows | Where-Object { $_.label -eq "base#$rep" -and $_.brush -eq $b -and $_.force -eq $f -and -not $_.probe } | Select-Object -First 1
            $hr = $rows | Where-Object { $_.label -eq "head#$rep" -and $_.brush -eq $b -and $_.force -eq $f -and -not $_.probe } | Select-Object -First 1
            if ($br -and $hr) { $base.Add([double]$br.$metric); $head.Add([double]$hr.$metric) }
        }
        $stats = Get-PerfPairedDeltaStats $base.ToArray() $head.ToArray()
        if (-not $stats) { continue }
        [void]$md.AppendLine(("| {0} | {1} | {2:F3} | {3:F3} | {4:+0.0;-0.0;0.0}% | [{5:+0.0;-0.0;0.0}, {6:+0.0;-0.0;0.0}] | {7} |" -f `
            $m, $metric, ($base | Measure-Object -Average).Average, ($head | Measure-Object -Average).Average,
            $stats.MeanPct, $stats.CiLowPct, $stats.CiHighPct, $stats.N))
    }
}
$probes = @($rows | Where-Object { $_.probe })
if ($probes.Count) {
    [void]$md.AppendLine()
    [void]$md.AppendLine("| Mode | build | Foreground DP changes / update | updates |")
    [void]$md.AppendLine("|---|---|---|---|")
    foreach ($r in $probes) {
        [void]$md.AppendLine("| $($r.brush):$($r.force) | $($r.label) | $($r.foregroundChangesPerUpdate) | $($r.updates) |")
    }
}
$md.ToString() | Set-Content $Summary
$md.ToString()
