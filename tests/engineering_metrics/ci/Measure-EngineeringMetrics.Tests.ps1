<#
.SYNOPSIS
    Offline tests for Measure-EngineeringMetrics.ps1: replays a small raw snapshot
    through the real script (no network) and checks what it writes.

.DESCRIPTION
    Wired into .github/workflows/engineering-metrics-lib-tests.yml. Exits non-zero
    if any assertion fails.

    Run locally:  pwsh tests/engineering_metrics/ci/Measure-EngineeringMetrics.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Fail = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -eq $Actual) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]") }
}
function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ } else { $script:Fail++; $script:Failures.Add($Message) }
}

$script = Join-Path $PSScriptRoot 'Measure-EngineeringMetrics.ps1'
$work = Join-Path ([System.IO.Path]::GetTempPath()) ("em-tests-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

try {
    $snapshot = [ordered]@{
        SchemaVersion = 1
        Repo          = 'microsoft/microsoft-ui-reactor'
        AsOf          = '2026-11-24T00:00:00Z'
        PullRequests  = @(
            [ordered]@{ Number = 1; Title = 'Feature'; Body = ''; Author = 'dev'; AuthorIsBot = $false; AuthorAssociation = 'OWNER'
                CreatedAt = '2026-11-01T00:00:00Z'; MergedAt = '2026-11-02T00:00:00Z'; State = 'MERGED'; MergeCommitOid = 'c1'
                FirstCommitAt = '2026-10-31T12:00:00Z'; CommitCount = 2; Reviews = @(); Comments = @(); ClosingIssues = @()
            }
            [ordered]@{ Number = 2; Title = 'Older'; Body = ''; Author = 'dev'; AuthorIsBot = $false; AuthorAssociation = 'OWNER'
                CreatedAt = '2026-09-01T00:00:00Z'; MergedAt = '2026-09-02T00:00:00Z'; State = 'MERGED'; MergeCommitOid = 'c2'
                FirstCommitAt = '2026-09-01T00:00:00Z'; CommitCount = 1; Reviews = @(); Comments = @(); ClosingIssues = @()
            }
        )
        Issues        = @()
        Releases      = @([ordered]@{ Tag = 'v0.1.0-preview.1'; Version = '0.1.0-preview.1'; PublishedAt = '2026-11-05T00:00:00Z'; Commits = @('c1', 'c2') })
        CiRuns        = @(
            [ordered]@{ Id = 1; CreatedAt = '2026-11-10T00:00:00Z'; UpdatedAt = '2026-11-10T01:00:00Z'; Conclusion = 'failure'; HeadBranch = 'main'; Event = 'push' }
            [ordered]@{ Id = 2; CreatedAt = '2026-11-10T02:00:00Z'; UpdatedAt = '2027-02-08T03:00:00Z'; CompletedAt = '2026-11-10T03:00:00Z'; Conclusion = 'success'; HeadBranch = 'main'; Event = 'schedule' }
        )
        ReleaseRuns   = @()
        WriteAccess   = @{}
        Notes         = @()
    }
    $rawPath = Join-Path $work 'snapshot.json'
    $snapshot | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $rawPath -Encoding utf8

    # ── Replay ───────────────────────────────────────────────────────────────
    $out = Join-Path $work 'out'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out | Out-Null
    Assert-Equal 0 $LASTEXITCODE 'replay succeeds'
    Assert-True (Test-Path (Join-Path $out 'report.md')) 'report.md written'
    Assert-True (Test-Path (Join-Path $out 'metrics.json')) 'metrics.json written'
    Assert-True (-not (Test-Path (Join-Path $out 'raw.json'))) 'a replay does not rewrite raw.json'

    $json = Get-Content -Raw (Join-Path $out 'metrics.json') | ConvertFrom-Json
    $metric = { param($id) @($json.metrics | Where-Object { $_.id -eq $id })[0] }
    Assert-Equal 1 $json.schemaVersion 'schema version'
    Assert-Equal 36.0 (& $metric 'lead.commit_to_merge.p50').current 'current lead time from the snapshot'
    Assert-Equal 24.0 (& $metric 'lead.commit_to_merge.p50').baseline 'baseline lead time from the snapshot'
    Assert-Equal 72.0 (& $metric 'lead.merge_to_release.p50').current 'merge to release'
    Assert-Equal 3.0 (& $metric 'stability.main_restore.p50').current 'a scheduled green run restores main'
    $report = Get-Content -Raw (Join-Path $out 'report.md')
    Assert-True ($report.StartsWith('# Engineering outcome metrics')) 'report heading'
    Assert-True ($report.Contains('As of **2026-11-24**')) 'report uses the snapshot AsOf'

    # ── AsOf override and window lengths ─────────────────────────────────────
    $out2 = Join-Path $work 'out2'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out2 -AsOf '2026-11-03T00:00:00Z' -CurrentDays 7 -BaselineDays 70 | Out-Null
    Assert-Equal 0 $LASTEXITCODE 'replay with overrides succeeds'
    $json2 = Get-Content -Raw (Join-Path $out2 'metrics.json') | ConvertFrom-Json
    Assert-Equal 7 $json2.windows.current.days 'current window length override'
    # ConvertFrom-Json may already have turned the ISO string into a [datetime].
    $start = ([datetime]$json2.windows.current.start).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    Assert-Equal '2026-10-27T00:00:00Z' $start 'AsOf override moves the window'
    Assert-Equal $null @($json2.metrics | Where-Object { $_.id -eq 'lead.merge_to_release.p50' })[0].current 'a release after AsOf has not shipped yet'

    # ── Argument validation ──────────────────────────────────────────────────
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out -Repo 'not a repo' 2>&1 | Out-Null
    Assert-True ($LASTEXITCODE -ne 0) 'an invalid repo is rejected'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out -CurrentDays 0 2>&1 | Out-Null
    Assert-True ($LASTEXITCODE -ne 0) 'a zero-length window is rejected'
} finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host "Measure-EngineeringMetrics tests: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    foreach ($f in $script:Failures) { Write-Host "  FAIL: $f" -ForegroundColor Red }
    exit 1
}
exit 0
