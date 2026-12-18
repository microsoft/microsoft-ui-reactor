<#
.SYNOPSIS
    Dependency-free tests for Find-CoverageBaseline.ps1, the coverage poster's
    gh-backed baseline lookup.
.DESCRIPTION
    Runs the real script against a fake `gh` (a global function, which PowerShell
    resolves before the gh executable) and a no-op Start-Sleep, so the parsing of gh's
    output, the retries, the staging download, the step outputs and the exit code are
    covered without network access. CoverageLib.Tests.ps1 covers the selection logic
    itself through injected fakes.

    Run locally:  pwsh tests/coverage/ci/Find-CoverageBaseline.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Fail = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()

function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -eq $Actual) { $script:Pass++ }
    else {
        $script:Fail++
        $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]")
    }
}

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add($Message) }
}

$driver = Join-Path $PSScriptRoot 'Find-CoverageBaseline.ps1'
$repo = 'octo/repo'
$head = 'c' * 40
$base = '4021575' + ('0' * 33)
$near = '7faf5b9' + ('0' * 33)
$far = 'e993b1b' + ('0' * 33)
$newer = '98ebc70' + ('0' * 33)

# The fake gh. $global:FakeGh.Api maps a URL regex to a scriptblock (given the URL) that returns
# @{ Lines = ...; Exit = n } (lines as gh would print them after --jq). Every call is
# recorded in $global:FakeGh.Calls.
function global:gh {
    $argv = @($args | ForEach-Object { "$_" })
    $global:FakeGh.Calls.Add($argv -join ' ')
    if ($argv[0] -eq 'run' -and $argv[1] -eq 'download') {
        $dir = $argv[[array]::IndexOf($argv, '-D') + 1]
        if ($global:FakeGh.Downloadable -contains $argv[2]) {
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
            Set-Content -LiteralPath (Join-Path $dir 'coverage.json') -Value ('{ "run": ' + $argv[2] + ' }')
            $global:LASTEXITCODE = 0
            return
        }
        $global:LASTEXITCODE = 1
        return 'no artifact matches any of the names or patterns provided'
    }
    foreach ($pattern in $global:FakeGh.Api.Keys) {
        if ($argv[1] -match $pattern) {
            $r = & $global:FakeGh.Api[$pattern] $argv[1]
            $global:LASTEXITCODE = $r.Exit
            return $r.Lines
        }
    }
    $global:LASTEXITCODE = 1
    return "HTTP 404: unexpected call $($argv[1])"
}
function global:Start-Sleep { param([int]$Seconds) $global:FakeGh.Slept += $Seconds }

function Reset-FakeGh([hashtable]$Api, [string[]]$Downloadable = @()) {
    $global:FakeGh = [pscustomobject]@{
        Api = $Api; Downloadable = $Downloadable; Slept = 0
        Calls = [System.Collections.Generic.List[string]]::new()
        Counters = @{}
    }
}
function Get-CallCount([string]$key) {
    $global:FakeGh.Counters[$key] = 1 + [int]$global:FakeGh.Counters[$key]
    return $global:FakeGh.Counters[$key]
}
function Ok($lines) { @{ Lines = @($lines); Exit = 0 } }
function Err { @{ Lines = @('HTTP 502: Bad Gateway'); Exit = 1 } }
function Row($id, $sha, $status = 'completed', $conclusion = 'success') { "$id`t$sha`t$status`t$conclusion" }
$compareOk = { Ok $base }
$ancestors = { if ((Get-CallCount 'commits') -eq 1) { Ok @($base, $near, ('1' * 40), $far) } else { Ok @() } }
# Run lookups per commit: the base's handler is passed in, the ancestors have finished
# runs (12 belongs to a newer main commit and must never be asked for).
function New-RunsHandler([scriptblock]$ForBase) {
    $global:FakeBaseRuns = $ForBase
    {
        param($url)
        if ($url -match "head_sha=$base") { return & $global:FakeBaseRuns }
        if ($url -match "head_sha=$near") { return Ok (Row 7 $near) }
        if ($url -match "head_sha=$far") { return Ok (Row 6 $far) }
        if ($url -match "head_sha=$newer") { return Ok (Row 12 $newer) }
        return Ok @()
    }
}

function Invoke-Driver([int]$MaxWait = 0) {
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('find-baseline-test-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $work | Out-Null
    $out = Join-Path $work 'baseline'
    New-Item -ItemType Directory -Path $out | Out-Null
    Set-Content -LiteralPath (Join-Path $out 'keep.txt') -Value 'not ours'
    $outputs = Join-Path $work 'github_output'
    $global:LASTEXITCODE = 99
    $result = & $driver -Repo $repo -HeadSha $head -OutDir $out -MaxWaitSeconds $MaxWait -PollSeconds 60 `
        -GhRetrySeconds 0 -GitHubOutput $outputs 6>$null
    $exit = $global:LASTEXITCODE
    $json = Join-Path $out 'coverage.json'
    $info = [pscustomobject]@{
        Result   = $result
        Exit     = $exit
        Outputs  = if (Test-Path $outputs) { (Get-Content $outputs) -join '|' } else { '' }
        Json     = if (Test-Path $json) { (Get-Content $json -Raw).Trim() } else { '' }
        KeptFile = Test-Path (Join-Path $out 'keep.txt')
    }
    Remove-Item -LiteralPath $work -Recurse -Force
    return $info
}

# PR #1897's shape: the base's run is in progress (gh prints an empty trailing
# conclusion field) for two polls, then succeeds.
Reset-FakeGh @{
    '/compare/' = $compareOk
    'runs\?head_sha=' = (New-RunsHandler { if ((Get-CallCount 'runs') -le 2) { Ok (Row 9 $base 'in_progress' '') } else { Ok (Row 9 $base) } })
    '/commits\?sha=' = $ancestors
} -Downloadable @('9', '12', '7', '6')
$r = Invoke-Driver -MaxWait 2700
Assert-Equal 'Exact' $r.Result.BaseMatch   'driver 1897: exact'
Assert-Equal $base $r.Result.Sha           'driver 1897: the PR base''s baseline'
Assert-Equal 120 $r.Result.WaitedSeconds   'driver 1897: waited for the in-progress run'
Assert-Equal '{ "run": 9 }' $r.Json        'driver 1897: copied the base''s coverage.json'
Assert-True  $r.KeptFile                   'driver 1897: left other files in OutDir alone'
Assert-Equal "found=true|base_sha=$base|base_match=Exact|pr_base_sha=$base|commits_behind=0" $r.Outputs 'driver 1897: step outputs'
Assert-Equal 0 $r.Exit                     'driver 1897: exit code 0'

# The base's run was cancelled and the nearest ancestor's artifact expired: the next
# ancestor, never the newer main commit listed first.
Reset-FakeGh @{
    '/compare/' = $compareOk
    'runs\?head_sha=' = (New-RunsHandler { Ok (Row 9 $base 'completed' 'cancelled') })
    '/commits\?sha=' = $ancestors
} -Downloadable @('12', '6')
$r = Invoke-Driver -MaxWait 2700
Assert-Equal 'Ancestor' $r.Result.BaseMatch 'driver cancelled: ancestor'
Assert-Equal $far $r.Result.Sha            'driver cancelled: next ancestor after the expired one'
Assert-Equal '{ "run": 6 }' $r.Json        'driver cancelled: its coverage.json'
Assert-Equal "found=true|base_sha=$far|base_match=Ancestor|pr_base_sha=$base|commits_behind=3" $r.Outputs 'driver cancelled: step outputs'
Assert-True  (-not ($global:FakeGh.Calls -match "head_sha=$newer")) 'driver cancelled: never looks up the newer commit'
Assert-True  (-not ($global:FakeGh.Calls -match 'download 12 ')) 'driver cancelled: never downloads the newer commit'
Assert-Equal 0 $global:FakeGh.Slept        'driver cancelled: no wait'

# Every download fails: no baseline, and the handled gh failure doesn't fail the step.
Reset-FakeGh @{
    '/compare/' = $compareOk
    'runs\?head_sha=' = (New-RunsHandler { Ok @() })
    '/commits\?sha=' = $ancestors
}
$r = Invoke-Driver
Assert-Equal 'None' $r.Result.BaseMatch    'driver no download: none'
Assert-Equal ('found=false|base_sha=|base_match=None|pr_base_sha=' + $base + '|commits_behind=') $r.Outputs 'driver no download: step outputs'
Assert-Equal '' $r.Json                    'driver no download: no coverage.json'
Assert-True  $r.KeptFile                   'driver no download: OutDir untouched'
Assert-Equal 0 $r.Exit                     'driver no download: exit code 0 despite the failed gh call'
Assert-Equal 4 @($global:FakeGh.Calls -match '^run download').Count 'driver no download: each ancestor tried twice'

# The merge base can't be resolved: no baseline rather than a guess.
Reset-FakeGh @{ '/compare/' = { Err }; 'runs\?head_sha=' = (New-RunsHandler { Ok (Row 9 $base) }) } -Downloadable @('9', '7')
$r = Invoke-Driver
Assert-Equal 'None' $r.Result.BaseMatch    'driver no merge base: none'
Assert-Equal 3 @($global:FakeGh.Calls -match '/compare/').Count 'driver no merge base: compare retried'
Assert-Equal 0 @($global:FakeGh.Calls -match '^run download').Count 'driver no merge base: downloads nothing'
Assert-Equal 0 $r.Exit                     'driver no merge base: exit code 0'

# A transient compare failure is retried.
Reset-FakeGh @{
    '/compare/' = { if ((Get-CallCount 'compare') -eq 1) { Err } else { Ok $base } }
    'runs\?head_sha=' = { Ok (Row 9 $base) }
} -Downloadable @('9')
$r = Invoke-Driver
Assert-Equal 'Exact' $r.Result.BaseMatch   'driver flaky compare: still exact'

# ── Summary ──────────────────────────────────────────────────────────────────
Remove-Item function:global:gh, function:global:Start-Sleep
Remove-Variable -Name FakeGh, FakeBaseRuns -Scope Global
Write-Host ''
Write-Host "Find-CoverageBaseline tests: $script:Pass passed, $script:Fail failed."
if ($script:Fail -gt 0) {
    Write-Host ''
    Write-Host 'Failures:' -ForegroundColor Red
    foreach ($f in $script:Failures) { Write-Host "  - $f" -ForegroundColor Red }
    exit 1
}
exit 0
