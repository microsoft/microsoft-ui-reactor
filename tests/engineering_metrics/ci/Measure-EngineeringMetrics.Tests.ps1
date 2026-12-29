<#
.SYNOPSIS
    Offline tests for Measure-EngineeringMetrics.ps1. They replay a small raw snapshot
    through the real script, and run its live fetch against a fake GitHub and a small git
    repo. No network.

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
                CreatedAt = '2026-11-01T00:00:00Z'; MergedAt = '2026-11-02T00:00:00Z'; MergeCommitOid = 'c1'
                FirstCommitAt = '2026-10-31T12:00:00Z'; CommitCount = 2; Reviews = @(); Comments = @(); ClosingIssues = @()
            }
            [ordered]@{ Number = 2; Title = 'Older'; Body = ''; Author = 'dev'; AuthorIsBot = $false; AuthorAssociation = 'OWNER'
                CreatedAt = '2026-09-01T00:00:00Z'; MergedAt = '2026-09-02T00:00:00Z'; MergeCommitOid = 'c2'
                FirstCommitAt = '2026-09-01T00:00:00Z'; CommitCount = 1; Reviews = @(); Comments = @(); ClosingIssues = @()
            }
        )
        Issues        = @()
        Releases      = @([ordered]@{ Tag = 'v0.1.0-preview.1'; Version = '0.1.0-preview.1'; PublishedAt = '2026-11-05T00:00:00Z'; Commits = @('c1', 'c2') })
        CiRuns        = @(
            [ordered]@{ Id = 1; CreatedAt = '2026-11-10T00:00:00Z'; Conclusion = 'failure'; HeadBranch = 'main'; Event = 'push' }
            [ordered]@{ Id = 2; CreatedAt = '2026-11-10T02:00:00Z'; Conclusion = 'success'; HeadBranch = 'main'; Event = 'schedule' }
        )
        ReleaseRuns   = @()
        WriteAccess   = @{}
        Notes         = @()
    }
    $rawPath = Join-Path $work 'snapshot.json'
    $snapshot | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $rawPath -Encoding utf8

    # ── Replay ───────────────────────────────────────────────────────────────
    $out = Join-Path $work 'out'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out -RunUrl 'https://example.test/run' | Out-Null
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
    Assert-Equal 2.0 (& $metric 'stability.main_restore.p50').current 'a scheduled green run restores main'
    $report = Get-Content -Raw (Join-Path $out 'report.md')
    Assert-True ($report.StartsWith('# Engineering outcome metrics')) 'report heading'
    Assert-True ($report.Contains('As of **2026-11-24**')) 'report uses the snapshot AsOf'

    $issue = Get-Content -Raw (Join-Path $out 'issue.md')
    Assert-True ($issue.StartsWith('<!-- reactor-engineering-report -->')) 'issue.md starts with the marker the publish script looks for'
    Assert-True ($issue.Contains('https://example.test/run')) 'issue.md links to the run'
    Assert-True ((Get-Content -Raw (Join-Path $out 'comment.md')).Contains('https://example.test/run')) 'comment.md links to the run'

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

    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out2 -AsOf '2026-12-24T00:00:00Z' *> $null
    Assert-True ($LASTEXITCODE -ne 0) 'a date after the saved data ends is rejected'

    # ── A replay uses the saved window lengths ───────────────────────────────
    $snapshot['CurrentDays'] = 7; $snapshot['BaselineDays'] = 14; $snapshot['FetchStart'] = '2026-10-20T00:00:00Z'
    $snapshot | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $rawPath -Encoding utf8
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out2 | Out-Null
    $json3 = Get-Content -Raw (Join-Path $out2 'metrics.json') | ConvertFrom-Json
    Assert-Equal '7 14' "$($json3.windows.current.days) $($json3.windows.baseline.days)" 'saved window lengths are the default'
    Assert-Equal 0 @($json3.notes).Count 'no warning when the saved data covers the windows'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out2 -BaselineDays 84 | Out-Null
    $json3 = Get-Content -Raw (Join-Path $out2 'metrics.json') | ConvertFrom-Json
    Assert-Equal '7 84' "$($json3.windows.current.days) $($json3.windows.baseline.days)" 'an explicit length wins'
    Assert-True ([bool](@($json3.notes) -match 'baseline is undercounted')) 'windows older than the saved data are flagged'

    # ── Live fetch against a fake GitHub ─────────────────────────────────────
    $gitDir = Join-Path $work 'repo'
    & git init -q $gitDir
    $commit = {
        param([string]$Name, [string]$Date, [string]$Tag)
        $env:GIT_AUTHOR_DATE = $Date; $env:GIT_COMMITTER_DATE = $Date
        & git -C $gitDir -c user.name=t -c user.email=t@example.test -c commit.gpgsign=false commit -q --allow-empty -m $Name
        & git -C $gitDir -c tag.gpgsign=false tag $Tag
        return (& git -C $gitDir rev-parse HEAD)
    }
    $null = & $commit 'one' '2026-10-01T00:00:00Z' 'v0.1.0-preview.1'
    $c2 = & $commit 'two' '2026-11-01T00:00:00Z' 'v0.1.0-preview.2'   # tagged, never published
    $c3 = & $commit 'three' '2026-11-05T00:00:00Z' 'v0.1.0-preview.3'
    $c4 = & $commit 'four' '2026-11-20T00:00:00Z' 'v0.1.0-preview.4'  # tagged, publish pending
    Remove-Item Env:GIT_AUTHOR_DATE, Env:GIT_COMMITTER_DATE

    $user = { param($Login, $Type = 'User') @{ __typename = $Type; login = $Login } }
    $done = @{ hasNextPage = $false; endCursor = $null }
    $prNode = {
        param($n, $Author, $Created, $Merged = $null, $Closed = $Merged, $Oid = '')
        [ordered]@{
            id = "PR_$n"; number = $n; title = "PR $n"; body = 'b'; baseRefName = 'main'; createdAt = $Created; mergedAt = $Merged; closedAt = $Closed; authorAssociation = 'NONE'; author = $Author
            mergeCommit = $(if ($Oid) { @{ oid = $Oid } }); commits = @{ totalCount = 3; nodes = @(@{ commit = @{ authoredDate = '2026-10-31T00:00:00Z' } }) }
            reviews = @{ pageInfo = $done; nodes = @(@{ author = (& $user 'copilot-pull-request-reviewer' 'Bot'); authorAssociation = 'NONE'; submittedAt = '2026-11-02T00:00:00Z' }) }
            comments = @{ pageInfo = $(if ($n -eq 1) { @{ hasNextPage = $true; endCursor = 'c1' } } else { $done }); nodes = @(@{ author = (& $user 'zed'); authorAssociation = 'MEMBER'; createdAt = '2026-11-03T00:00:00Z' }) }
            closingIssuesReferences = @{ pageInfo = $done; nodes = @(@{ number = 50; repository = @{ nameWithOwner = 'o/r' } }, @{ number = 51; repository = @{ nameWithOwner = 'other/r' } }) }
        }
    }
    $fixture = [ordered]@{
        prs    = @(
            (& $prNode 1 (& $user 'admin') '2026-11-01T00:00:00Z' '2026-11-02T00:00:00Z' '2026-11-02T00:00:00Z' $c2)
            (& $prNode 2 (& $user 'dependabot' 'Bot') '2026-11-01T00:00:00Z' '2026-11-03T00:00:00Z' '2026-11-03T00:00:00Z' $c3)
            (& $prNode 3 $null '2026-11-04T00:00:00Z' '2026-11-06T00:00:00Z' '2026-11-06T00:00:00Z' $c4)
            (& $prNode 4 (& $user 'reader') '2026-11-10T00:00:00Z' '2026-12-01T00:00:00Z')
            (& $prNode 5 (& $user 'gone') '2026-05-01T00:00:00Z')
            (& $prNode 6 (& $user 'maintainer') '2026-05-02T00:00:00Z' $null '2026-12-02T00:00:00Z')
            (& $prNode 7 (& $user 'reader') '2026-05-03T00:00:00Z' '2026-05-04T00:00:00Z')
            (& $prNode 8 (& $user 'admin') '2026-11-04T00:00:00Z' '2026-11-05T00:00:00Z' '2026-11-05T00:00:00Z' $c3)   # the release commit itself
        )
        issues = @([ordered]@{
                number = 50; title = 'Bug'; body = 'b'; createdAt = '2026-11-01T00:00:00Z'; closedAt = '2026-11-02T00:00:00Z'; stateReason = 'COMPLETED'
                authorAssociation = 'NONE'; author = (& $user 'reader'); labels = @{ nodes = @(@{ name = 'bug' }, @{ name = 'accessibility' }) }
            })
        runs   = @(
            [ordered]@{ id = 1; at = '2026-11-10T00:00:00Z'; result = 'failure'; branch = 'main'; event = 'push'; file = 'ci.yml' }
            [ordered]@{ id = 2; at = '2026-11-10T01:00:00Z'; result = 'success'; branch = 'main'; event = 'workflow_dispatch'; file = 'ci.yml' }
            [ordered]@{ id = 3; at = '2026-11-10T02:00:00Z'; result = 'success'; branch = 'main'; event = 'schedule'; file = 'ci.yml' }
            [ordered]@{ id = 4; at = '2026-09-01T00:00:00Z'; result = 'success'; branch = 'main'; event = 'push'; file = 'ci.yml' }
            [ordered]@{ id = 5; at = '2026-11-25T00:00:00Z'; result = 'success'; branch = 'main'; event = 'push'; file = 'ci.yml' }
            [ordered]@{ id = 6; at = '2026-11-05T00:00:00Z'; result = 'success'; branch = 'v0.1.0-preview.3'; event = 'push'; file = 'release.yml' }
            [ordered]@{ id = 7; at = '2026-11-05T00:00:00Z'; result = 'success'; branch = 'main'; event = 'push'; file = 'release.yml' }
        )
    }
    $fixture | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $work 'github.json') -Encoding utf8

    # Answers what the real API would for the queries this script sends: search qualifiers
    # and `created` ranges are applied, and searches come two results to a page.
    $fake = @'
$global:Hub = Get-Content -Raw $env:EM_HUB | ConvertFrom-Json -DateKind String
function global:gh {
    $a = @($args)
    $global:LASTEXITCODE = 0
    if ($a[1] -eq 'graphql' -and $a -contains 'id=PR_1') {
        # PR 1 has three pages of comments.
        $next = @{ 'after=c1' = @('second', 'c2'); 'after=c2' = @('third', $null) }[[string]@($a | Where-Object { $_ -like 'after=*' })[0]]
        if (-not $next -or ($a -join ' ') -notmatch 'comments\(first: 100, after: \$after\)') { throw "Unexpected page: $($a -join ' ')" }
        $node = @{ author = @{ __typename = 'User'; login = $next[0] }; authorAssociation = 'NONE'; createdAt = '2026-11-04T00:00:00Z' }
        return @{ data = @{ node = @{ comments = @{ pageInfo = @{ hasNextPage = [bool]$next[1]; endCursor = $next[1] }; nodes = @($node) } } } } | ConvertTo-Json -Depth 10
    }
    if ($a[1] -eq 'graphql') {
        $q = (@($a | Where-Object { $_ -like 'q=*' })[0]).Substring(2)
        $cursor = @($a | Where-Object { $_ -like 'cursor=*' })
        $skip = if ($cursor.Count) { [int]$cursor[0].Substring(7) } else { 0 }
        $items = if ($q -match 'is:pr') { $Hub.prs } else { $Hub.issues }
        if ($q -match 'is:merged') { $items = $items | Where-Object { $_.mergedAt } }
        if ($q -match 'is:open') { $items = $items | Where-Object { -not $_.closedAt } }
        if ($q -match 'label:(\S+)') { $l = $Matches[1]; $items = $items | Where-Object { $_.labels.nodes.name -contains $l } }
        foreach ($m in [regex]::Matches($q, '(created|merged|closed):(\S+)')) {
            $key = "$($m.Groups[1].Value)At"; $v = $m.Groups[2].Value
            $items = $items | Where-Object {
                $x = [string]$_.$key
                if (-not $x) { $false }
                elseif ($v -match '^(.+)\.\.(.+)$') { $x -ge $Matches[1] -and $x -le $Matches[2] }
                elseif ($v -match '^>=(.+)$') { $x -ge $Matches[1] }
                elseif ($v -match '^>(.+)$') { $x -gt $Matches[1] }
                elseif ($v -match '^<(.+)$') { $x -lt $Matches[1] }
                else { throw "Unhandled qualifier $v" }
            }
        }
        $items = @($items | Where-Object { $_ })
        $count = if ($env:EM_CAP -eq 'search') { 1000 } else { $items.Count }
        $page = @{ hasNextPage = ($skip + 2 -lt $items.Count); endCursor = "$($skip + 2)" }
        return @{ data = @{ search = @{ issueCount = $count; pageInfo = $page; nodes = @($items | Select-Object -Skip $skip -First 2) } } } | ConvertTo-Json -Depth 14
    }
    $path = @($a | Where-Object { $_ -like 'repos/*' })[0]
    if ($path -match 'collaborators/([^/]+)/permission') {
        switch ($Matches[1]) {
            'admin' { return 'admin' }
            'maintainer' { return 'maintain' }
            'reader' { return 'read' }
            'gone' { $global:LASTEXITCODE = 1; return 'gh: Not Found (HTTP 404)' }
            default { $global:LASTEXITCODE = 1; return 'gh: Resource not accessible by integration (HTTP 403)' }
        }
    }
    if ($path -match 'workflows/([\w.]+)/runs\?(.*)$') {
        $file = $Matches[1]; $query = [uri]::UnescapeDataString($Matches[2])
        if ($query -notmatch 'created=(.+)\.\.([^&]+)') { throw "No created range in $query" }
        $from = $Matches[1]; $to = $Matches[2]
        $rows = @($Hub.runs | Where-Object { $_.file -eq $file -and $_.at -ge $from -and $_.at -le $to -and
                ($query -notmatch 'branch=main' -or $_.branch -eq 'main') -and ($query -notmatch 'event=push' -or $_.event -eq 'push') })
        if ($env:EM_CAP -eq 'runs') { '1000' } else { "$($rows.Count)" }
        foreach ($r in $rows) { @{ Id = $r.id; CreatedAt = $r.at; StartedAt = $r.at; Conclusion = $r.result; HeadBranch = $r.branch; Event = $r.event } | ConvertTo-Json -Compress }
        return
    }
    if ($path -like '*/releases?*') { return @('v0.1.0-preview.3 2026-11-06T00:00:00Z', 'v0.1.0-preview.1 2026-10-02T00:00:00Z') }
    throw "Unexpected gh call: $($a -join ' ')"
}
'@
    $runner = Join-Path $work 'live.ps1'
    "$fake`n& '$script' -Repo o/r -GitDir '$gitDir' -AsOf '2026-11-24T00:00:00Z' @args`nexit `$LASTEXITCODE" | Set-Content -LiteralPath $runner -Encoding utf8
    $env:EM_HUB = Join-Path $work 'github.json'
    $live = Join-Path $work 'live'
    $log = & pwsh -NoProfile -File $runner -OutDir $live -CurrentDays 14 -BaselineDays 28 2>&1
    Assert-Equal 0 $LASTEXITCODE "a live run succeeds even when the last permission lookup is refused: $($log -join ' ')"
    $raw = Get-Content -Raw (Join-Path $live 'raw.json') | ConvertFrom-Json -DateKind String

    Assert-Equal '1 2 3 4 5 6 8' (@($raw.PullRequests | ForEach-Object { [int]$_.Number } | Sort-Object) -join ' ') 'PRs merged in range, created in range, and older ones open at AsOf, once each, across pages'
    $p1 = @($raw.PullRequests | Where-Object { $_.Number -eq 1 })[0]
    Assert-Equal "2026-11-01T00:00:00Z 2026-11-02T00:00:00Z 2026-10-31T00:00:00Z main $c2 3 50" "$($p1.CreatedAt) $($p1.MergedAt) $($p1.FirstCommitAt) $($p1.BaseRefName) $($p1.MergeCommitOid) $($p1.CommitCount) $($p1.ClosingIssues)" 'PR fields, without the other repository''s issue'
    Assert-Equal 'zed second third' (@($p1.Comments | ForEach-Object { $_.Author }) -join ' ') 'every page of a long comment list'
    Assert-Equal 'copilot-pull-request-reviewer 2026-11-02T00:00:00Z, zed 2026-11-03T00:00:00Z' "$($p1.Reviews[0].Author) $($p1.Reviews[0].At), $($p1.Comments[0].Author) $($p1.Comments[0].At)" 'reviews and comments'
    Assert-Equal 'False True False' (@(1, 2, 3 | ForEach-Object { $n = $_; @($raw.PullRequests | Where-Object { $_.Number -eq $n })[0].AuthorIsBot }) -join ' ') 'bots, and a deleted account that is not one'
    $i50 = @($raw.Issues)[0]
    Assert-Equal '1 bug,accessibility COMPLETED reader 2026-11-02T00:00:00Z' "$(@($raw.Issues).Count) $($i50.Labels -join ',') $($i50.StateReason) $($i50.Author) $($i50.ClosedAt)" 'an issue that several searches return is kept once'
    Assert-Equal '1 3' (@($raw.CiRuns | ForEach-Object { $_.Id }) -join ' ') 'main CI: push and nightly runs only, up to AsOf'
    Assert-Equal '6' (@($raw.ReleaseRuns | ForEach-Object { $_.Id }) -join ' ') 'release runs: tag pushes only'
    Assert-Equal 'v0.1.0-preview.1 v0.1.0-preview.3' (@($raw.Releases | ForEach-Object { $_.Tag }) -join ' ') 'only published releases count'
    Assert-Equal (@($c2, $c3 | Sort-Object) -join ' ') (@($raw.Releases[1].Commits | Sort-Object) -join ' ') 'the commits of an unpublished tag ship with the next published release'
    $notes = @($raw.Notes) -join ' '
    Assert-True ($notes.Contains('v0.1.0-preview.4') -and -not $notes.Contains('v0.1.0-preview.2')) 'a pending release tag is named, an old skipped one is not'
    Assert-Equal 'True True False False' "$($raw.WriteAccess.admin) $($raw.WriteAccess.maintainer) $($raw.WriteAccess.reader) $($raw.WriteAccess.gone)" 'write access by permission, and no access on 404'
    Assert-True ($null -eq $raw.WriteAccess.PSObject.Properties['zed'] -and $notes.Contains('could not be checked for 3 account')) 'a refused lookup is unknown, not "no access"'
    Assert-Equal '14 28 2026-09-29T00:00:00Z' "$($raw.CurrentDays) $($raw.BaselineDays) $($raw.FetchStart)" 'windows are saved for replay'
    $liveJson = Get-Content -Raw (Join-Path $live 'metrics.json') | ConvertFrom-Json
    Assert-Equal 2.0 @($liveJson.metrics | Where-Object { $_.id -eq 'stability.main_restore.p50' })[0].current 'the manual run between push and nightly does not end the red episode'
    Assert-Equal 1 $liveJson.snapshot.UnreleasedPrs 'the PR in the pending tag is not released'

    # Two-day windows start after PR 3 merged, but it still hasn't shipped.
    $short = Join-Path $work 'short'
    & pwsh -NoProfile -File $runner -OutDir $short -CurrentDays 1 -BaselineDays 1 *> $null
    Assert-Equal 1 (Get-Content -Raw (Join-Path $short 'metrics.json') | ConvertFrom-Json).snapshot.UnreleasedPrs 'an unreleased PR older than the windows is still counted, and the last release''s own PR is not'

    foreach ($cap in 'search', 'runs') {
        $env:EM_CAP = $cap
        $log = & pwsh -NoProfile -File $runner -OutDir (Join-Path $work "cap-$cap") -CurrentDays 14 -BaselineDays 28 2>&1
        # The error text is colored and wrapped to the console width.
        Assert-True ($LASTEXITCODE -ne 0 -and (($log -join ' ') -replace '\x1b\[[\d;]*m' -replace '[\s|]+', ' ') -match 'cap is 1000') "hitting GitHub's $cap cap fails instead of undercounting"
    }

    # ── Argument validation ──────────────────────────────────────────────────
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out -Repo 'not a repo' 2>&1 | Out-Null
    Assert-True ($LASTEXITCODE -ne 0) 'an invalid repo is rejected'
    & pwsh -NoProfile -File $script -RawSnapshot $rawPath -OutDir $out -CurrentDays 0 2>&1 | Out-Null
    Assert-True ($LASTEXITCODE -ne 0) 'a zero-length window is rejected'
} finally {
    Remove-Item Env:EM_HUB, Env:EM_CAP -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}

Write-Host "Measure-EngineeringMetrics tests: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    foreach ($f in $script:Failures) { Write-Host "  FAIL: $f" -ForegroundColor Red }
    exit 1
}
exit 0
