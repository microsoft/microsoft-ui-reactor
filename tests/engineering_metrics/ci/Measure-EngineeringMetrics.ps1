<#
.SYNOPSIS
    Fetches the GitHub + git data behind the engineering outcome report, computes
    the metrics, and writes raw.json, metrics.json and report.md, plus issue.md and
    comment.md for Publish-EngineeringReport.ps1.

.DESCRIPTION
    Read-only. Everything it needs comes from:
      - GraphQL search (PRs merged / created / open, bug, regression and flaky-test issues)
      - REST Actions runs for ci.yml (push to main) and release.yml (release tag pushes)
      - REST releases (publish times) and each human login's permission on the repo
      - local git: release tags and the commits each release shipped (needs full history)

    -RawSnapshot replays a saved raw.json instead of calling the network, so a past
    report can be recomputed exactly and the pipeline can be tested offline.

    Run locally (needs `gh auth login` and a full clone with tags):
      pwsh tests/engineering_metrics/ci/Measure-EngineeringMetrics.ps1 -OutDir out/eng-metrics
#>
[CmdletBinding()]
param(
    [string]$Repo = $(if ($env:GITHUB_REPOSITORY) { $env:GITHUB_REPOSITORY } else { 'microsoft/microsoft-ui-reactor' }),
    [string]$AsOf = '',
    [int]$CurrentDays = 28,
    [int]$BaselineDays = 84,
    [string]$OutDir = 'eng-metrics-out',
    [string]$RawSnapshot = '',
    [string]$RunUrl = '',
    [string]$GitDir = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'EngineeringMetricsLib.ps1')

if ($CurrentDays -lt 1 -or $BaselineDays -lt 1) { throw 'CurrentDays and BaselineDays must be positive.' }
if ($Repo -notmatch '^[\w.\-]+/[\w.\-]+$') { throw "Invalid repo '$Repo' (expected owner/name)." }

# ── Fetch helpers ────────────────────────────────────────────────────────────

function Invoke-EmGh {
    # gh with a clear error. Returns stdout lines; stderr is kept out of the output.
    param([string[]]$Arguments)
    $errs = [System.Collections.Generic.List[string]]::new()
    $out = & gh @Arguments 2>&1 | ForEach-Object {
        if ($_ -is [System.Management.Automation.ErrorRecord]) { $errs.Add([string]$_) } else { $_ }
    }
    if ($LASTEXITCODE -ne 0) { throw "gh $($Arguments[0..1] -join ' ') failed: $($errs -join "`n")" }
    return $out
}

function Format-EmSearchDate {
    param([datetime]$Date)
    return $Date.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}

$script:PrFields = @'
... on PullRequest {
  number title body state baseRefName createdAt mergedAt authorAssociation
  author { __typename login }
  mergeCommit { oid }
  commits(first: 1) { totalCount nodes { commit { authoredDate } } }
  reviews(first: 100) { nodes { author { __typename login } authorAssociation submittedAt } }
  comments(first: 50) { nodes { author { __typename login } authorAssociation createdAt } }
  closingIssuesReferences(first: 20) { nodes { number } }
}
'@

$script:IssueFields = @'
... on Issue {
  number title body createdAt closedAt stateReason authorAssociation
  author { __typename login }
  labels(first: 30) { nodes { name } }
}
'@

function Invoke-EmSearch {
    # All nodes for one GitHub search query. Search stops at 1,000 results, so a
    # query that hits the cap fails loudly instead of silently undercounting.
    param([string]$Query, [string]$Fields)
    $gql = "query(`$q: String!, `$cursor: String) { search(query: `$q, type: ISSUE, first: 50, after: `$cursor) { issueCount pageInfo { hasNextPage endCursor } nodes { $Fields } } }"
    $nodes = [System.Collections.Generic.List[object]]::new()
    $cursor = $null
    do {
        $ghArgs = @('api', 'graphql', '-f', "query=$gql", '-f', "q=$Query")
        if ($null -ne $cursor) { $ghArgs += @('-f', "cursor=$cursor") }
        $res = (Invoke-EmGh $ghArgs) -join "`n" | ConvertFrom-Json
        $search = $res.data.search
        if ($search.issueCount -ge 1000) { throw "Search '$Query' matched $($search.issueCount) items (cap is 1000). Narrow the date chunks." }
        foreach ($n in @($search.nodes)) { if ($null -ne $n) { $nodes.Add($n) } }
        $cursor = $search.pageInfo.endCursor
    } while ($search.pageInfo.hasNextPage)
    return , $nodes.ToArray()
}

function Invoke-EmChunkedSearch {
    # The same qualifier over consecutive date chunks, so no single search nears the cap.
    param([string]$Base, [string]$Qualifier, [datetime]$From, [datetime]$To, [string]$Fields, [int]$ChunkDays = 28)
    $all = [System.Collections.Generic.List[object]]::new()
    $start = $From
    while ($start -lt $To) {
        $end = $start.AddDays($ChunkDays)
        if ($end -gt $To) { $end = $To }
        $q = "$Base ${Qualifier}:$(Format-EmSearchDate $start)..$(Format-EmSearchDate $end)"
        foreach ($n in (Invoke-EmSearch -Query $q -Fields $Fields)) { $all.Add($n) }
        $start = $end
    }
    return , $all.ToArray()
}

function ConvertFrom-EmPrNode {
    param($n)
    $login = [string](Get-EmProp $n.author 'login' '')
    $type = [string](Get-EmProp $n.author '__typename' '')
    $first = @($n.commits.nodes) | Select-Object -First 1
    [ordered]@{
        Number            = $n.number
        Title             = $n.title
        Body              = $n.body
        Author            = $login
        AuthorIsBot       = (Test-EmBotLogin $login $type)
        AuthorAssociation = $n.authorAssociation
        CreatedAt         = $n.createdAt
        MergedAt          = $n.mergedAt
        State             = $n.state
        BaseRefName       = $n.baseRefName
        MergeCommitOid    = if ($null -ne $n.mergeCommit) { $n.mergeCommit.oid } else { '' }
        FirstCommitAt     = if ($null -ne $first) { $first.commit.authoredDate } else { $null }
        CommitCount       = $n.commits.totalCount
        Reviews           = @(@($n.reviews.nodes) | ForEach-Object { [ordered]@{ Author = [string](Get-EmProp $_.author 'login' ''); AuthorAssociation = $_.authorAssociation; At = $_.submittedAt } })
        Comments          = @(@($n.comments.nodes) | ForEach-Object { [ordered]@{ Author = [string](Get-EmProp $_.author 'login' ''); AuthorAssociation = $_.authorAssociation; At = $_.createdAt } })
        ClosingIssues     = @(@($n.closingIssuesReferences.nodes) | ForEach-Object { $_.number })
    }
}

function ConvertFrom-EmIssueNode {
    param($n)
    $login = [string](Get-EmProp $n.author 'login' '')
    $type = [string](Get-EmProp $n.author '__typename' '')
    [ordered]@{
        Number            = $n.number
        Title             = $n.title
        Body              = $n.body
        Author            = $login
        AuthorIsBot       = (Test-EmBotLogin $login $type)
        AuthorAssociation = $n.authorAssociation
        CreatedAt         = $n.createdAt
        ClosedAt          = $n.closedAt
        StateReason       = $n.stateReason
        Labels            = @(@($n.labels.nodes) | ForEach-Object { $_.name })
    }
}

function Get-EmRuns {
    param([string]$Workflow, [string]$Query)
    $jq = '.workflow_runs[] | {Id: .id, CreatedAt: .created_at, StartedAt: .run_started_at, UpdatedAt: .updated_at, Conclusion: (.conclusion // ""), HeadBranch: .head_branch, Event: .event}'
    $lines = Invoke-EmGh @('api', '--paginate', "repos/$Repo/actions/workflows/$Workflow/runs?per_page=100&$Query", '--jq', $jq)
    $runs = @($lines | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
    foreach ($run in (Get-EmRunsToResolve $runs)) {
        $completed = Invoke-EmGh @('api', "repos/$Repo/actions/runs/$($run.Id)/jobs?per_page=100", '--jq', '[.jobs[].completed_at | select(. != null)] | max // ""')
        if ($completed) { $run | Add-Member -NotePropertyName CompletedAt -NotePropertyValue ([string]$completed) }
    }
    return $runs
}

function Invoke-EmGit {
    param([string[]]$Arguments)
    $gitArgs = if ($GitDir) { @('-C', $GitDir) + $Arguments } else { $Arguments }
    $out = & git @gitArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw "git $($Arguments -join ' ') failed: $($out -join "`n")" }
    return $out
}

function Get-EmReleases {
    # Release tags from local git, publish time from the GitHub release (tag commit
    # time when there is none), and the commits each shipped. Commit lists are only
    # built for releases that can contain fetched PRs.
    param([datetime]$FetchStart)
    $published = @{}
    $lines = Invoke-EmGh @('api', '--paginate', "repos/$Repo/releases?per_page=100", '--jq', '.[] | select(.draft == false) | "\(.tag_name) \(.published_at)"')
    foreach ($l in $lines) {
        $parts = ([string]$l).Split(' ', 2)
        if ($parts.Count -eq 2 -and $parts[1] -ne 'null') { $published[$parts[0]] = ConvertTo-EmUtc $parts[1] }
    }
    $tags = @(Invoke-EmGit @('tag', '--list') | Where-Object { $_ -match $script:EmReleaseTagPattern })
    $rel = foreach ($t in $tags) {
        $at = if ($published.ContainsKey($t)) { $published[$t] } else { ConvertTo-EmUtc ((Invoke-EmGit @('log', '-1', '--format=%cI', $t)) | Select-Object -First 1) }
        [pscustomobject]@{ Tag = $t; Version = ($t -replace '^v', ''); PublishedAt = $at; Commits = @() }
    }
    $rel = @($rel | Sort-Object PublishedAt)
    for ($k = 0; $k -lt $rel.Count; $k++) {
        if ($rel[$k].PublishedAt -lt $FetchStart) { continue }
        $range = if ($k -gt 0) { "$($rel[$k - 1].Tag)..$($rel[$k].Tag)" } else { $rel[$k].Tag }
        $rel[$k].Commits = @(Invoke-EmGit @('rev-list', $range))
    }
    return , @($rel | ForEach-Object {
            [ordered]@{ Tag = $_.Tag; Version = $_.Version; PublishedAt = $_.PublishedAt.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture); Commits = $_.Commits }
        })
}

function Get-EmWriteAccess {
    # Real permission per login. See Test-EmHasWriteAccess for why the association is
    # not enough.
    param([string[]]$Logins, [System.Collections.Generic.List[string]]$Notes)
    $map = [ordered]@{}
    $unresolved = 0
    foreach ($login in ($Logins | Sort-Object -Unique)) {
        $out = & gh api "repos/$Repo/collaborators/$login/permission" --jq '.permission' 2>&1
        if ($LASTEXITCODE -eq 0) {
            $map[$login] = ([string]($out | Select-Object -First 1)) -in @('admin', 'maintain', 'write')
        } elseif (($out -join ' ') -match 'HTTP 404') {
            $map[$login] = $false
        } else {
            $unresolved++
        }
    }
    if ($unresolved -gt 0) {
        $Notes.Add("Write access could not be checked for $unresolved account(s), so their GitHub association was used instead. Escaped defects and external review latency may be off.")
    }
    return $map
}

# ── Fetch or replay ──────────────────────────────────────────────────────────

if ($RawSnapshot) {
    Write-Host "Replaying $RawSnapshot"
    $rawInput = Get-Content -Raw -LiteralPath $RawSnapshot | ConvertFrom-Json
    if ($AsOf) { $rawInput.AsOf = $AsOf }
} else {
    $asOfUtc = if ($AsOf) { ConvertTo-EmUtc $AsOf } else { [datetime]::UtcNow }
    $w = New-EmWindows -AsOf $asOfUtc -CurrentDays $CurrentDays -BaselineDays $BaselineDays
    $fetchStart = $w.FetchStart
    $notes = [System.Collections.Generic.List[string]]::new()
    $base = "repo:$Repo"
    Write-Host "Fetching $Repo from $(Format-EmSearchDate $fetchStart) to $(Format-EmSearchDate $asOfUtc)"

    $prNodes = [System.Collections.Generic.List[object]]::new()
    # Merged PRs: the flow metrics plus the later PRs that can flag a change failure.
    # Unmerged PRs created in range, and open PRs: review latency on external PRs (a
    # merged PR created in range also merged in range, so the first search has it).
    foreach ($n in (Invoke-EmChunkedSearch -Base "$base is:pr is:merged" -Qualifier 'merged' -From $fetchStart -To $asOfUtc -Fields $script:PrFields)) { $prNodes.Add($n) }
    foreach ($n in (Invoke-EmChunkedSearch -Base "$base is:pr is:unmerged" -Qualifier 'created' -From $fetchStart -To $asOfUtc -Fields $script:PrFields)) { $prNodes.Add($n) }
    foreach ($n in (Invoke-EmSearch -Query "$base is:pr is:open" -Fields $script:PrFields)) { $prNodes.Add($n) }
    $prs = @($prNodes | Group-Object number | ForEach-Object { ConvertFrom-EmPrNode $_.Group[0] })
    Write-Host "  $($prs.Count) PRs"

    $issueNodes = [System.Collections.Generic.List[object]]::new()
    $since = Format-EmSearchDate $fetchStart
    foreach ($q in @(
            "$base is:issue label:bug created:>=$since",
            "$base is:issue label:bug closed:>=$since",
            "$base is:issue label:bug is:open",
            "$base is:issue label:regression",
            "$base is:issue label:flaky-test created:>=$since")) {
        foreach ($n in (Invoke-EmSearch -Query $q -Fields $script:IssueFields)) { $issueNodes.Add($n) }
    }
    $issues = @($issueNodes | Group-Object number | ForEach-Object { ConvertFrom-EmIssueNode $_.Group[0] })
    Write-Host "  $($issues.Count) issues"

    $created = "created=%3E%3D$($fetchStart.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture))"
    # Pushes and the nightly schedule both run main's full suite, so a nightly green
    # closes a red episode that would otherwise stay open over a quiet weekend.
    $ciRuns = @(Get-EmRuns -Workflow 'ci.yml' -Query "branch=main&$created" | Where-Object { $_.Event -in @('push', 'schedule') })
    $releaseRuns = @(Get-EmRuns -Workflow 'release.yml' -Query "event=push&$created" | Where-Object { $_.HeadBranch -match $script:EmReleaseTagPattern })
    Write-Host "  $($ciRuns.Count) main CI runs, $($releaseRuns.Count) release tag runs"

    $releases = Get-EmReleases -FetchStart $fetchStart
    Write-Host "  $($releases.Count) release tags"

    $humans = [System.Collections.Generic.List[string]]::new()
    foreach ($p in $prs) {
        if ($p.Author -and -not $p.AuthorIsBot) { $humans.Add($p.Author) }
        foreach ($a in @($p.Reviews) + @($p.Comments)) { if ($a.Author -and -not (Test-EmBotLogin $a.Author '')) { $humans.Add($a.Author) } }
    }
    foreach ($i in $issues) { if ($i.Author -and -not $i.AuthorIsBot) { $humans.Add($i.Author) } }
    $writeAccess = Get-EmWriteAccess -Logins $humans.ToArray() -Notes $notes

    $rawInput = [ordered]@{
        SchemaVersion = $script:EmSchemaVersion
        Repo          = $Repo
        AsOf          = (Format-EmSearchDate $asOfUtc)
        PullRequests  = $prs
        Issues        = $issues
        Releases      = $releases
        CiRuns        = $ciRuns
        ReleaseRuns   = $releaseRuns
        WriteAccess   = $writeAccess
        Notes         = $notes.ToArray()
    }
}

# ── Compute + write ──────────────────────────────────────────────────────────

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
if (-not $RawSnapshot) {
    $rawInput | ConvertTo-Json -Depth 10 -Compress | Set-Content -LiteralPath (Join-Path $OutDir 'raw.json') -Encoding utf8NoBOM
}
$raw = ConvertTo-NormalizedRaw $rawInput
$model = Get-EngineeringMetrics -Raw $raw -CurrentDays $CurrentDays -BaselineDays $BaselineDays
ConvertTo-EmMetricsJson $model | Set-Content -LiteralPath (Join-Path $OutDir 'metrics.json') -Encoding utf8NoBOM
$report = Format-EngineeringMetricsReport -Model $model -RunUrl $RunUrl
$report | Set-Content -LiteralPath (Join-Path $OutDir 'report.md') -Encoding utf8NoBOM -NoNewline
Format-EmIssueBody -Model $model -RunUrl $RunUrl | Set-Content -LiteralPath (Join-Path $OutDir 'issue.md') -Encoding utf8NoBOM -NoNewline
Format-EmIssueComment -Model $model -RunUrl $RunUrl | Set-Content -LiteralPath (Join-Path $OutDir 'comment.md') -Encoding utf8NoBOM -NoNewline
Write-Host "Wrote $(Join-Path $OutDir 'report.md')"
