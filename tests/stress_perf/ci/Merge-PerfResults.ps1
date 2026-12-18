<#
.SYNOPSIS
    Render the /perf sticky comment from the result.json of every shard.

.DESCRIPTION
    perf-compare.yml runs the shards in tests/stress_perf/ci/perf-shards.json as parallel
    jobs. Each uploads its Run-PerfBenchmark.ps1 output dir (result.json + logs) plus an
    outcome.txt as the artifact perf-<shard name>. This script reads every planned shard
    from -ArtifactsDir (one sub-folder per artifact) and writes the merged comment
    (Format-PerfMergedComment): a JIT section and a NativeAOT section, with a visible
    caution for any shard that did not produce a result.

    It only reads data (ConvertFrom-Json); nothing from the artifacts is executed.

.PARAMETER ArtifactsDir
    Folder holding one perf-<shard> sub-folder per downloaded shard artifact.

.PARAMETER OutFile
    Where to write the merged comment markdown.

.PARAMETER PlanPath
    Shard plan (defaults to perf-shards.json next to this script).

.PARAMETER HeadSha / BaseSha
    PR head and baseline SHAs for the footer (shortened to 7 characters).

.PARAMETER RunUrl
    Workflow run URL linked from the footer and the shard cautions.

.OUTPUTS
    Writes -OutFile. Exits 1 when any planned shard did not succeed, or succeeded with
    some of its legs missing (the comment is still written, with a caution or warning
    for each), so the workflow can surface a red check.

.EXAMPLE
    pwsh tests/stress_perf/ci/Merge-PerfResults.ps1 -ArtifactsDir ./shards -OutFile ./comment.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ArtifactsDir,
    [Parameter(Mandatory)][string]$OutFile,
    [string]$PlanPath = (Join-Path $PSScriptRoot 'perf-shards.json'),
    [string]$HeadSha = '',
    [string]$BaseSha = '',
    [string]$RunUrl = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'PerfLib.ps1')

$plan = Read-PerfShardPlan -Path $PlanPath
$shards = @(Read-PerfShardResults -Plan $plan -ArtifactsDir $ArtifactsDir)
foreach ($s in $shards) {
    $detail = if ($s.Detail) { " ($($s.Detail))" } else { '' }
    Write-Host ("{0,-16} {1,-9} {2}{3}" -f $s.Name, $s.BuildMode, $s.Status, $detail)
}

$short = { param($sha) if ($sha) { $sha.Substring(0, [Math]::Min(7, $sha.Length)) } else { '' } }
$ctx = @{
    HeadSha   = & $short $HeadSha
    BaseSha   = & $short $BaseSha
    RunUrl    = $RunUrl
    Timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
}
$renderFailures = [System.Collections.Generic.List[string]]::new()
$comment = Format-PerfMergedComment -Shards $shards -Context $ctx -RenderFailures $renderFailures
$outDir = Split-Path -Parent $OutFile
if ($outDir) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }
Set-Content -LiteralPath $OutFile -Value $comment -Encoding UTF8
Write-Host "merged comment written -> $OutFile"

$failed = @($shards | Where-Object { $_.Status -ne 'success' })
$partial = @($shards | Where-Object { $_.Status -eq 'success' -and @($_.MissingLegs).Count -gt 0 })
if ($failed.Count -or $partial.Count -or $renderFailures.Count) {
    if ($renderFailures.Count) { Write-Host "section(s) that could not be rendered: $($renderFailures -join ', ')" }
    if ($failed.Count) { Write-Host "$($failed.Count) of $($shards.Count) shard(s) produced no result: $(($failed | ForEach-Object Name) -join ', ')" }
    foreach ($p in $partial) { Write-Host "$($p.Name) is missing leg(s): $(@($p.MissingLegs) -join ', ')" }
    exit 1
}
exit 0
