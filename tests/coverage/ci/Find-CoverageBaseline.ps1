<#
.SYNOPSIS
    Download the main coverage baseline a PR head should be compared against.
.DESCRIPTION
    Resolves the PR head's merge base with the default branch through the GitHub
    compare API, then runs Resolve-CoverageBaseline (CoverageLib.ps1) with gh-backed
    I/O: the baseline for that exact commit (waiting up to -MaxWaitSeconds while its
    Coverage run is still going), else the nearest ancestor that has one. The chosen
    run's coverage.json is copied into -OutDir (created if missing; nothing else in it
    is touched).

    Executes no PR code: it only reads the GitHub API and downloads artifacts produced
    by main runs. Used by .github/workflows/coverage-comment.yml; also runnable
    locally with an authenticated gh to see which baseline a PR would get:

      pwsh tests/coverage/ci/Find-CoverageBaseline.ps1 -Repo microsoft/microsoft-ui-reactor `
          -HeadSha <pr head sha> -OutDir baseline

    Each gh call is retried before it counts as failed. A merge base that still can't be
    resolved finds no baseline (the comment then reports it unavailable) rather than
    comparing against a commit that may not be the PR's base. Leaves $LASTEXITCODE at 0
    when it returns normally, so a gh failure it already handled doesn't fail the
    Actions step.
.OUTPUTS
    The Resolve-CoverageBaseline result plus MergeBaseSha and BaseMatch
    (Exact / Ancestor / None). With -GitHubOutput, also appends found, base_sha,
    base_match, pr_base_sha and commits_behind to that file.
#>
param(
    [Parameter(Mandatory)][string]$Repo,
    [Parameter(Mandatory)][string]$HeadSha,
    [string]$DefaultBranch = 'main',
    [string]$OutDir = 'baseline',
    [int]$MaxWaitSeconds = 0,
    [int]$PollSeconds = 60,
    [int]$GhAttempts = 3,
    [int]$GhRetrySeconds = 5,
    [string]$GitHubOutput = ''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'CoverageLib.ps1')

# Baselines come only from push / branch-dispatch runs of coverage.yml on the default
# branch (coverage.yml's is_baseline); PR runs upload coverage-data instead.
$runsJq = '.workflow_runs[] | select(.event == "push" or .event == "workflow_dispatch") | [.id, .head_sha, .status, (.conclusion // "")] | @tsv'

function Invoke-GhLines([string[]]$GhArgs) {
    # Emits the output lines, and throws once every attempt has failed. Callers wrap
    # the call in @() so a single line stays an array.
    for ($attempt = 1; ; $attempt++) {
        $out = & gh @GhArgs 2>&1
        if ($LASTEXITCODE -eq 0) { return ($out | ForEach-Object { "$_" } | Where-Object { $_ }) }
        $msg = "gh $($GhArgs[0..1] -join ' ') failed (attempt $attempt): $(($out | Select-Object -First 3) -join ' ')"
        Write-Host $msg
        if ($attempt -ge $GhAttempts) { throw $msg }
        Start-Sleep -Seconds $GhRetrySeconds
    }
}

function ConvertFrom-RunLines($lines) {
    foreach ($line in @($lines)) {
        $f = $line -split "`t"
        if ($f.Count -lt 4) { continue }
        [pscustomobject]@{ Id = [long]$f[0]; HeadSha = $f[1]; Status = $f[2]; Conclusion = $f[3] }
    }
}

$mergeBase = ''
if (Test-CoverageCommitSha $HeadSha) {
    try {
        $mb = @(Invoke-GhLines @('api', "repos/$Repo/compare/${DefaultBranch}...${HeadSha}?per_page=1", '--jq', '.merge_base_commit.sha'))
        if ($mb.Count -gt 0 -and (Test-CoverageCommitSha $mb[0])) { $mergeBase = $mb[0] }
    } catch { }
}
if ($mergeBase) { Write-Host "PR head $HeadSha is based on $DefaultBranch at $mergeBase" }
else { Write-Host "Could not resolve the merge base of $HeadSha with $DefaultBranch; no baseline will be used." }

$getRunsForSha = {
    param($sha)
    ConvertFrom-RunLines @(Invoke-GhLines @('api', "repos/$Repo/actions/workflows/coverage.yml/runs?head_sha=${sha}&branch=${DefaultBranch}&per_page=100", '--jq', $runsJq))
}

$getRecentRuns = {
    for ($page = 1; $page -le 3; $page++) {
        $lines = @(Invoke-GhLines @('api', "repos/$Repo/actions/workflows/coverage.yml/runs?branch=${DefaultBranch}&status=success&per_page=100&page=${page}", '--jq', $runsJq))
        if ($lines.Count -eq 0) { break }
        ConvertFrom-RunLines $lines
    }
}

# Nearest first, the commit itself at index 0. Main is squash-merged, so the index is
# the number of commits between them.
$getAncestorShas = {
    param($sha)
    for ($page = 1; $page -le 3; $page++) {
        $lines = @(Invoke-GhLines @('api', "repos/$Repo/commits?sha=${sha}&per_page=100&page=${page}", '--jq', '.[].sha'))
        if ($lines.Count -eq 0) { break }
        $lines
    }
}

# Downloads into a fresh staging directory this script owns, then copies only
# coverage.json into OutDir. Retries once: a transient artifact-API failure must not
# push the choice to an older baseline.
$tryDownload = {
    param($runId)
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        $stage = Join-Path ([System.IO.Path]::GetTempPath()) ('coverage-baseline-' + [guid]::NewGuid().ToString('N'))
        try {
            $out = & gh run download $runId --repo $Repo -n coverage-baseline -D $stage 2>&1
            $json = Join-Path $stage 'coverage.json'
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $json)) {
                New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
                Copy-Item -LiteralPath $json -Destination (Join-Path $OutDir 'coverage.json') -Force
                return $true
            }
            Write-Host "No coverage-baseline from run $runId (attempt $attempt): $(($out | Select-Object -First 2) -join ' ')"
        } finally {
            if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
        }
        if ($attempt -eq 1) { Start-Sleep -Seconds $GhRetrySeconds }
    }
    return $false
}

$sleep = {
    param($seconds)
    Write-Host "Coverage run for $mergeBase is still in progress; waiting ${seconds}s."
    Start-Sleep -Seconds $seconds
}

$result = Resolve-CoverageBaseline -MergeBaseSha $mergeBase `
    -GetRunsForSha $getRunsForSha -GetRecentRuns $getRecentRuns `
    -GetAncestorShas $getAncestorShas -TryDownload $tryDownload -Sleep $sleep `
    -MaxWaitSeconds $MaxWaitSeconds -PollSeconds $PollSeconds

$match = if (-not $result.Found) { 'None' } elseif ($result.Exact) { 'Exact' } else { 'Ancestor' }

switch ($match) {
    'Exact'    { Write-Host "Using the baseline for the PR's base $($result.Sha) (run $($result.RunId))." }
    'Ancestor' { Write-Host "No baseline for $mergeBase; using $($result.Sha) (run $($result.RunId)), $($result.CommitsBehind) commit(s) behind it." }
    default    { Write-Host 'No usable main baseline found; the comment will say the baseline is unavailable.' }
}

if ($GitHubOutput) {
    @(
        "found=$(if ($result.Found) { 'true' } else { 'false' })"
        "base_sha=$($result.Sha)"
        "base_match=$match"
        "pr_base_sha=$mergeBase"
        "commits_behind=$($result.CommitsBehind)"
    ) | Out-File -FilePath $GitHubOutput -Append -Encoding utf8
}

$result | Add-Member -NotePropertyName MergeBaseSha -NotePropertyValue $mergeBase -PassThru |
    Add-Member -NotePropertyName BaseMatch -NotePropertyValue $match -PassThru

# The last gh call may have failed and been handled (a fallback download, a retry). The
# Actions pwsh wrapper exits with $LASTEXITCODE, so reset it for a normal return.
$global:LASTEXITCODE = 0
