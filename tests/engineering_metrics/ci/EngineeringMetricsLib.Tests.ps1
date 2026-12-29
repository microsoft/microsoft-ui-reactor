<#
.SYNOPSIS
    Dependency-free unit tests for EngineeringMetricsLib.ps1 (the pure metric
    pipeline behind the weekly engineering outcome report).

.DESCRIPTION
    Runs headless with no network and no external test framework (wired into
    .github/workflows/engineering-metrics-lib-tests.yml). Exits non-zero if any
    assertion fails.

    Run locally:  pwsh tests/engineering_metrics/ci/EngineeringMetricsLib.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'EngineeringMetricsLib.ps1')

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

function Assert-Match {
    param([string]$Haystack, [string]$Needle, [string]$Message)
    if ($Haystack.Contains($Needle)) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add("$Message`n    missing substring: [$Needle]") }
}

$repo = 'microsoft/microsoft-ui-reactor'
$t0 = [datetime]::SpecifyKind([datetime]'2026-10-01T00:00:00', 'Utc')

# ── Percentiles ──────────────────────────────────────────────────────────────
Assert-Equal $null (Get-EmPercentile -Values @() -Percentile 50) 'empty set has no percentile'
Assert-Equal 5.5 (Get-EmMedian @(10, 1, 9, 2, 8, 3, 7, 4, 6, 5)) 'an even-sized median averages the two middle values'
Assert-Equal 3 (Get-EmMedian @(9, 1, 3)) 'an odd-sized median is the middle value'
Assert-Equal 9 (Get-EmP90 @(10, 1, 9, 2, 8, 3, 7, 4, 6, 5)) 'p90 sorts first'
Assert-Equal 7 (Get-EmMedian @(7)) 'single value'

# ── Dates ────────────────────────────────────────────────────────────────────
$u = ConvertTo-EmUtc '2026-11-24T03:20:01Z'
Assert-Equal ([DateTimeKind]::Utc) $u.Kind 'ISO string -> UTC kind'
Assert-Equal 3 $u.Hour 'ISO string keeps the UTC hour'
Assert-Equal 3 (ConvertTo-EmUtc ([datetime]::SpecifyKind([datetime]'2026-11-24T03:20:01', 'Unspecified'))).Hour 'unspecified kind is read as UTC'
Assert-Equal 8 (ConvertTo-EmUtc '2026-11-24T00:00:00-08:00').Hour 'offset is converted to UTC'
Assert-Equal '2026-11-24T00' (ConvertTo-EmUtc '2026-11-24').ToString('yyyy-MM-ddTHH') 'a date without a time zone is UTC on every machine'

# ── Bots and write access ────────────────────────────────────────────────────
Assert-True (Test-EmBotLogin 'dependabot' 'Bot') 'Bot typename'
Assert-True (Test-EmBotLogin 'app/dependabot' '') 'app/ prefix'
Assert-True (Test-EmBotLogin 'copilot-pull-request-reviewer' 'User') 'Copilot reviewer login'
Assert-True (Test-EmBotLogin 'copilot-swe-agent' '') 'Copilot coding agent login'
Assert-True (-not (Test-EmBotLogin 'azchohfi' 'User')) 'a person is not a bot'
Assert-True (-not (Test-EmBotLogin '' '')) 'a deleted account was a person, not a bot'
$wa = @{ 'member-reader' = $false; 'member-writer' = $true }
Assert-True (-not (Test-EmHasWriteAccess 'member-reader' 'COLLABORATOR' $wa)) 'a read-only collaborator is external'
Assert-True (Test-EmHasWriteAccess 'member-writer' 'CONTRIBUTOR' $wa) 'a maintainer whose org membership is private still has write'
Assert-True (-not (Test-EmHasWriteAccess '' 'NONE' $wa)) 'a deleted account is external'
Assert-True (Test-EmHasWriteAccess 'x' 'OWNER' $wa) 'OWNER has write'
Assert-True (Test-EmHasWriteAccess 'x' 'COLLABORATOR' $wa) 'COLLABORATOR has write'
Assert-True (-not (Test-EmHasWriteAccess 'member-reader' 'MEMBER' $wa)) 'resolved MEMBER without write'
Assert-True (Test-EmHasWriteAccess 'member-writer' 'MEMBER' $wa) 'resolved MEMBER with write'
Assert-True (Test-EmHasWriteAccess 'unknown' 'MEMBER' $wa) 'unresolved MEMBER counts as internal'
Assert-True (-not (Test-EmHasWriteAccess 'x' 'CONTRIBUTOR' $wa)) 'CONTRIBUTOR is external'

# ── References ───────────────────────────────────────────────────────────────
$rx = Get-EmReferenceRegex $repo
$refs = { param($t) ((Get-EmReferencedNumbers $t $rx) | Sort-Object) -join ',' }
Assert-Equal '12' (& $refs 'see #12.') 'bare #N'
Assert-Equal '' (& $refs 'other/repo#12') 'another repo is ignored'
Assert-Equal '7' (& $refs "Reverts $repo#7") 'this repo owner/name#N'
Assert-Equal '8' (& $refs "https://github.com/$repo/pull/8") 'PR URL'
Assert-Equal '8' (& $refs "[the fix](https://github.com/$repo/pull/8)") 'a link counts as its destination'
Assert-Equal '' (& $refs '[#8](https://github.com/other/repo/pull/8)') 'a link to another repo is not about this one'
Assert-Equal '' (& $refs 'a &#124; b') 'HTML entity is not a reference'
Assert-Equal '120' (& $refs '#120') '#120 is not #12'

$fl = { param($t) @((Get-EmFailureLineRefs $t $rx).Keys | Sort-Object) -join ',' }
Assert-Equal '1429' (& $fl 'Fixes the perf regression from #1429 and keeps its fixes.') 'regression from #N'
Assert-Equal '10' (& $fl 'This was broken by #10.') 'broken by #N'
Assert-Equal '10' (& $fl "Regression from [#10](https://github.com/$repo/pull/10).") 'blame through a link'
Assert-Equal '' (& $fl 'Regression from [#10](https://github.com/other/repo/pull/10).') 'blaming another repo'
Assert-Equal '11' (& $fl 'Regressed by: #11') 'issue-form style "Regressed by: #N"'
Assert-Equal '7' (& $fl "Reverts $repo#7") 'GitHub revert body'
Assert-Equal '' (& $fl "with #1393's package bumps reverted locally (not committed)") 'a failure word elsewhere on the line is not attribution'
Assert-Equal '' (& $fl 'Existing headless regression coverage passes for page-size consistency (#1453).') 'regression coverage is not a failure'
Assert-Equal '' (& $fl 'Adds a regression test for #5.') 'regression test for #N is not a failure'
Assert-Equal '' (& $fl 'Fixes #9') 'plain fix wording never counts'
Assert-Equal '' (& $fl "The perf sentence fixes #1429's own regression (#1445)") 'regression next to a parenthesized ref has no connective'
foreach ($text in 'The regression was fixed in #123.', 'The broken layout was fixed by #123', 'Verified no regressions from #123', 'It is not broken by #123', 'split and broken out of #123', "Mutation check: reverting #123's fix reddens the test") {
    Assert-Equal '' (& $fl $text) "credit or denial is not blame: $text"
}

# ── Issue form and PR template ───────────────────────────────────────────────
Assert-Equal 'a b' (Get-EmFormField "### X`r`n`r`na b`r`n`r`n### Y`r`n`r`nc" 'X') 'form answer, CRLF body'
Assert-Equal $null (Get-EmFormField "### X`n`n_No response_`n" 'X') 'a blank optional field'
Assert-Equal $null (Get-EmFormField "### X`n`n<!-- #100 -->`n" 'X') 'a comment is not an answer'
Assert-Equal $null (Get-EmFormField "### Xy`n`na" 'X') 'the heading must match exactly'
# Anyone can write these bodies, so the parsers must not slow down on them.
$spaces = ' ' * 60000
$watch = [Diagnostics.Stopwatch]::StartNew()
Get-EmFormField "### X`n`nx$($spaces)y" 'X' | Out-Null
Get-EmCauseAnswer "Regressed by$($spaces)y" | Out-Null
Get-EmCauseAnswer "Regressed by$('*' * 60000)y" | Out-Null
Remove-EmHtmlComments ('<!--' * 15000) | Out-Null
Assert-True ($watch.Elapsed.TotalSeconds -lt 5) "crafted bodies parse quickly (took $([int]$watch.Elapsed.TotalSeconds) s)"

$github = Join-Path $PSScriptRoot '..' '..' '..' '.github'
$form = Get-Content -Raw (Join-Path $github 'ISSUE_TEMPLATE' 'bug_report.yml')
foreach ($label in 'Regressed by', 'Reactor version / commit') { Assert-True ($form -match "(?m)^\s+label: $([regex]::Escape($label))\s*$") "the bug form still has the '$label' field the report reads" }
$template = Get-Content -Raw (Join-Path $github 'PULL_REQUEST_TEMPLATE.md')
Assert-Equal 'none' (Get-EmCauseAnswer (Remove-EmHtmlComments $template)).Kind 'the unedited PR template gives no answer'
$choices = @($template -split "`r?`n" | Where-Object { $_ -match '^Regressed by' })[0]
Assert-Equal 'cause,not-regression,unknown' ((@($choices -split '\s+/\s+') | ForEach-Object { (Get-EmCauseAnswer ($_ -replace '\s*-->', '')).Kind }) -join ',') 'each choice the PR template offers is readable'
Assert-Equal 'unreadable' (Get-EmCauseAnswer ($choices -replace '\s*-->', '')).Kind 'the whole list of choices pasted as is blames nobody'

# ── Change failures ──────────────────────────────────────────────────────────
$oid = 'aaaaaaaa11111111222222223333333344444444'
function New-TestPr {
    param([int]$Number, [string]$Title = 'x', [string]$Body = '', $CreatedAt, $MergedAt, [bool]$Bot = $false, [string]$Oid = '', [string]$Author = 'dev', [string]$Assoc = 'OWNER', $ClosedAt = $null, $FirstCommitAt = $null, [int]$Commits = 1, $Reviews = @(), $Comments = @(), $Closing = @(), [string]$Base = 'main')
    [pscustomobject]@{
        Number = $Number; Title = $Title; Body = $Body; Author = $Author; AuthorIsBot = $Bot; AuthorAssociation = $Assoc
        CreatedAt = $CreatedAt; MergedAt = $MergedAt; ClosedAt = $(if ($null -ne $ClosedAt) { $ClosedAt } else { $MergedAt }); BaseRefName = $Base; MergeCommitOid = $Oid
        FirstCommitAt = $FirstCommitAt; CommitCount = $Commits; Reviews = @($Reviews); Comments = @($Comments); ClosingIssues = @($Closing)
    }
}
function New-TestIssue {
    param([int]$Number, [string]$Title = 'bug', [string]$Body = '', $CreatedAt, $ClosedAt = $null, [string[]]$Labels = @('bug'), [string]$Reason = '', [string]$Author = 'dev', [string]$Assoc = 'OWNER', [bool]$Bot = $false)
    [pscustomobject]@{
        Number = $Number; Title = $Title; Body = $Body; Author = $Author; AuthorIsBot = $Bot; AuthorAssociation = $Assoc
        CreatedAt = $CreatedAt; ClosedAt = $ClosedAt; StateReason = $Reason; Labels = @($Labels)
    }
}

$cause = { param($t) $a = Get-EmCauseAnswer $t; if ($a.Kind -eq 'cause') { $a.Refs } else { $a.Kind } }
foreach ($case in @(
        @("Fixes #5`nRegressed by #100", '#100'),
        @('- **Regressed by:** #100, found while testing #30', '#100'),
        @('Regressed by: #100 and #101', '#100 #101'),
        @('Regressed by PR #100', '#100'),
        @('Regressed by: pull request #100', '#100'),
        @('Regressed by commit abcdef1', 'abcdef1'),
        @('`Regressed by #100`', '#100'),
        @('Regressed by: `#100`', '#100'),
        @('Regressed by [#100](https://github.com/o/r/pull/100)', '[#100](https://github.com/o/r/pull/100)'),
        @('Regressed by: not a regression, see #5', 'not-regression'),
        @('Regressed by: unknown', 'unknown'),
        @('Regressed by: the new layout', 'unreadable'),
        @('Regressed by', 'unreadable'),
        @('This was regressed by #100', 'none'))) {
    Assert-Equal $case[1] (& $cause $case[0]) "cause line: $($case[0])"
}

# One source at a time against PR 100, merged at $t0.
$p100 = New-TestPr 100 'Feature' '' $t0.AddDays(-1) $t0 -Oid $oid
$sha = $oid.Substring(0, 9)
$blame = {
    param($Source, [bool]$IsIssue = $false, $AsOf = $t0.AddDays(100))
    $r = Find-EmChangeFailures -CohortPrs @($p100) -AllPrs @(@($p100) + $(if (-not $IsIssue) { $Source })) -Issues @($(if ($IsIssue) { $Source })) -Repo $repo -AsOf $AsOf
    return @($r | ForEach-Object { "$($_.Signal)$(if (-not $_.InTime) { ' late' })" }) -join ','
}
$pr = { param($Title, $Body, $Day, $Bot = $false, $Opened = $Day) New-TestPr 101 $Title $Body $t0.AddDays($Opened) $t0.AddDays($Day) -Bot $Bot }
$issue = { param($Body, $Day, [string[]]$Labels = @('bug'), $Reason = '') New-TestIssue 200 'Crash' $Body $t0.AddDays($Day) -Labels $Labels -Reason $Reason }
$field = { param($Answer, $Rest = '') "### Regressed by`n`n$Answer`n`n### What happened?`n`n$Rest" }

Assert-Equal 'revert' (& $blame (& $pr 'Revert "Feature (#100)"' 'x' 2)) 'revert naming P in its title'
Assert-Equal 'revert' (& $blame (& $pr 'Revert it' "This reverts commit $sha." 2)) 'revert naming P by SHA'
Assert-Equal 'revert' (& $blame (& $pr 'Revert it' 'See #100' 2)) 'a revert whose only reference is elsewhere in the body'
Assert-Equal '' (& $blame (& $pr 'Revert "Other (#99)"' 'Related to #100.' 2)) 'a revert does not blame other PRs it mentions'
Assert-Equal 'revert' (& $blame (& $pr 'Revert "Feature (#100)"' 'Regressed by #100' 2)) 'one source is reported once'
Assert-Equal 'regression' (& $blame (& $pr 'Fix' "Fixes #5`nRegressed by #100" 2)) 'fixing PR with a cause line, no label needed'
Assert-Equal 'regression' (& $blame (& $pr 'Fix' "Regressed by $sha" 2)) 'fixing PR naming the cause by SHA'
Assert-Equal 'regression' (& $blame (& $pr 'Fix' 'Regressed by #100' 2 $false -3)) 'a PR opened before P merged but merged after it still counts'
Assert-Equal '' (& $blame (& $pr 'Fix' 'Regressed by #100' -1)) 'a PR merged before P cannot be fixing it'
Assert-Equal 'regression' (& $blame (& $pr 'Fix' 'Regressed by #100' 14)) 'day 14 is in time'
Assert-Equal 'regression late' (& $blame (& $pr 'Fix' 'Regressed by #100' 15)) 'a later confirmed cause is listed but not counted'
Assert-Equal '' (& $blame (& $pr 'Fix' 'Regressed by #100' 5) $false $t0.AddDays(4)) 'a PR merged after AsOf is not used'
Assert-Equal '' (& $blame (& $pr 'Fix' "<!--`nRegressed by #100`n-->" 2)) 'a template example inside a comment never counts'
Assert-Equal 'heuristic' (& $blame (& $pr 'Fix' 'Fixes the crash regression from #100.' 2)) 'wording is a guess'
Assert-Equal '' (& $blame (& $pr 'Fix' 'Fixes the crash regression from #100.' 15)) 'a guess after 14 days is dropped'
Assert-Equal '' (& $blame (& $pr 'Fix' "Regressed by: not a regression`nLooked like a regression from #100." 2)) '"not a regression" overrides the wording'
Assert-Equal '' (& $blame (& $pr 'Fix' "Regressed by #99`nLooked like a regression from #100." 2)) 'naming another PR overrides the wording'
Assert-Equal 'heuristic' (& $blame (& $pr 'Fix' "Regressed by: unknown`nMaybe a regression from #100." 2)) '"unknown" keeps the guess'
Assert-Equal '' (& $blame (& $pr 'Bump x' 'Regressed by #100' 2 $true)) 'bot-authored sources are ignored'

$label = @('bug', 'regression')
Assert-Equal 'regression' (& $blame (& $issue (& $field '#100') 2 $label) $true) 'labeled bug, cause field'
Assert-Equal 'regression' (& $blame (& $issue (& $field "PR #100") 2 @('regression')) $true) 'the regression label is enough without the bug label'
Assert-Equal '' (& $blame (& $issue (& $field '<!-- #100 -->') 2 $label) $true) 'a comment in the field blames nobody'
Assert-Equal '' (& $blame (& $pr 'Fix' 'Regressed by [#100](https://github.com/other/repo/pull/100)' 2)) 'another repo''s PR #100 is not this one'
Assert-Equal 'regression' (& $blame (& $issue "Text`nRegressed by #100" 2 $label) $true) 'labeled free-form issue with a cause line'
Assert-Equal 'regression' (& $blame (& $issue (& $field '_No response_' 'broken by #100') 2 $label) $true) 'labeled bug with a blank field falls back to the wording'
Assert-Equal '' (& $blame (& $issue 'Similar to the work in #100.' 2 $label) $true) 'labeled bug that only mentions P'
Assert-Equal '' (& $blame (& $issue (& $field '#99' 'broken by #100') 2 $label) $true) 'the field wins over the wording'
Assert-Equal '' (& $blame (& $issue (& $field '#100') -5 $label) $true) 'a bug filed before P merged is not P''s fault'
Assert-Equal 'regression late' (& $blame (& $issue (& $field '#100') 30 $label) $true) 'a bug filed late is listed but not counted'
Assert-Equal '' (& $blame (& $issue (& $field '#100') 2 $label 'NOT_PLANNED') $true) 'a discarded issue is not a failure, even labeled'
foreach ($answer in '#100', 'PR #100', "``#100``", $sha, "https://github.com/$repo/pull/100", 'I think #100') {
    Assert-Equal 'heuristic' (& $blame (& $issue (& $field $answer) 2) $true) "unlabeled bug, field says: $answer"
}
Assert-Equal 'heuristic' (& $blame (& $issue 'This is broken by #100.' 2) $true) 'unlabeled bug, wording only'

# ── Windows ──────────────────────────────────────────────────────────────────
$w = New-EmWindows -AsOf '2026-11-24T00:00:00Z' -CurrentDays 28 -BaselineDays 84
Assert-Equal '2026-10-27' $w.Current.Start.ToString('yyyy-MM-dd') 'current window start'
Assert-Equal '2026-08-04' $w.Baseline.Start.ToString('yyyy-MM-dd') 'baseline is the 84 days before'
Assert-Equal '2026-07-21 2026-10-13' "$($w.BaselineCohort.Start.ToString('yyyy-MM-dd')) $($w.BaselineCohort.End.ToString('yyyy-MM-dd'))" 'baseline cohort is shifted back 14 days at both ends'
Assert-True (Test-EmInWindow $w.Current.Start $w.Current) 'a window includes its start'
Assert-True (-not (Test-EmInWindow $w.Current.End $w.Current)) 'a window excludes its end, so nothing is counted twice'
Assert-Equal '2026-11-10' $w.CurrentCohort.End.ToString('yyyy-MM-dd') 'cohort ends 14 days before AsOf'
Assert-Equal '2026-07-21' $w.FetchStart.ToString('yyyy-MM-dd') 'fetch reaches the start of the lagged baseline cohort'

# ── Releases ─────────────────────────────────────────────────────────────────
$rels = @(
    [pscustomobject]@{ Tag = 'v1.0.0-preview.2'; Version = '1.0.0-preview.2'; PublishedAt = $t0.AddDays(10); Commits = @('c2', 'c1') }
    [pscustomobject]@{ Tag = 'v1.0.0-preview.1'; Version = '1.0.0-preview.1'; PublishedAt = $t0.AddDays(5); Commits = @('c1') }
)
$ri = Get-EmReleaseIndex $rels
Assert-Equal 'v1.0.0-preview.1' $ri['c1'].Tag 'a commit ships in the earliest release that contains it'
Assert-Equal 'v1.0.0-preview.2' $ri['c2'].Tag 'later commit, later release'
Assert-True ('v0.1.0' -match $script:EmReleaseTagPattern) 'release tag pattern'
Assert-True (-not ('0.1.1' -match $script:EmReleaseTagPattern)) 'unprefixed tag is not a release'
Assert-True (-not ('issue-1565-handoff-7ed0eb048' -match $script:EmReleaseTagPattern)) 'handoff tag is not a release'

# ── Cited versions ───────────────────────────────────────────────────────────
$vers = @('0.1.0-preview.17', '0.1.0-preview.18')
Assert-Equal '0.1.0-preview.18' (Get-EmCitedReleaseVersion "### Reactor version / commit`n`n``main`` at 4cd6397 (0.1.0-preview.18)`n`n### Platform`n`nx64" $vers) 'template field cites a release'
Assert-Equal $null (Get-EmCitedReleaseVersion "### Reactor version / commit`n`nmain at 28a872255`n`n### Platform`n`nx64" $vers) 'main at a SHA is not a release'
Assert-Equal $null (Get-EmCitedReleaseVersion "### Reactor version / commit`n`n2.0.0-preview.1" $vers) 'only real release versions count'
Assert-Equal $null (Get-EmCitedReleaseVersion "### Reactor version / commit`n`nmain`n`n### Windows App SDK version`n`n0.1.0-preview.17" $vers) 'a version under another heading does not count'
Assert-Equal '0.1.0-preview.17' (Get-EmCitedReleaseVersion 'Using Reactor v0.1.0-preview.17 on x64' $vers) 'free-form issue tied to Reactor'
Assert-Equal $null (Get-EmCitedReleaseVersion 'WindowsAppSDK 0.1.0-preview.17' $vers) 'free-form version not tied to Reactor'

# ── CI episodes ──────────────────────────────────────────────────────────────
function New-TestRun { param([double]$H, [string]$C, $CreatedH = $H) [pscustomobject]@{ Id = [long]($H * 10); CreatedAt = $t0.AddHours($CreatedH); StartedAt = $t0.AddHours($H); Conclusion = $C; HeadBranch = 'main'; Event = 'push' } }
$runs = @((New-TestRun 0 'success'), (New-TestRun 10 'failure'), (New-TestRun 12 'cancelled'), (New-TestRun 14 'timed_out'), (New-TestRun 20 'success'), (New-TestRun 30 'startup_failure'))
$eps = Get-EmRedEpisodes $runs
Assert-Equal 2 $eps.Count 'two red episodes'
Assert-Equal 10.0 ($eps[0].End - $eps[0].Start).TotalHours 'episode runs from the first failing start to the next green start'
Assert-Equal 2 $eps[0].FailedRuns 'timed-out runs are failures and cancelled runs are ignored'
Assert-Equal $null $eps[1].End 'trailing failure is still open'
Assert-Equal 20.0 (Get-EmRedHours $eps (New-EmWindow $t0 $t0.AddHours(40) 0)) 'open episode counts to the window end'
Assert-Equal 5.0 (Get-EmRedHours $eps (New-EmWindow $t0.AddHours(15) $t0.AddHours(24) 0)) 'episodes are clipped to the window'
# A new failure starting while the previous green run is still going must not count twice.
$busy = Get-EmRedEpisodes @((New-TestRun 1 'failure'), (New-TestRun 2 'success'), (New-TestRun 2.1 'failure'), (New-TestRun 3 'success'))
Assert-True ($busy[0].End -le $busy[1].Start) 'episodes never overlap'
$rerun = Get-EmRedEpisodes @((New-TestRun 1 'failure'), (New-TestRun 9 'success' 2))
Assert-Equal 8.0 ($rerun[0].End - $rerun[0].Start).TotalHours 'a rerun counts from when it was rerun'
$fromApi = ConvertTo-EmRun ([pscustomobject]@{ Id = 1; CreatedAt = '2026-10-01T00:00:00Z'; StartedAt = '2026-10-02T00:00:00Z'; Conclusion = 'success' })
Assert-Equal 2 $fromApi.StartedAt.Day 'StartedAt is read from the snapshot'

$tagRuns = @(
    [pscustomobject]@{ HeadBranch = 'v1.0.0-preview.2'; CreatedAt = $t0.AddDays(10).AddHours(-1) }
    [pscustomobject]@{ HeadBranch = 'v1.0.0-preview.2'; CreatedAt = $t0.AddDays(10).AddHours(-5) }
)
Assert-Equal '5' ((Get-EmTagToPublished $rels $tagRuns) -join ',') 'tag to published counts from the first run, and skips releases with no run'

# ── Deltas and formatting ────────────────────────────────────────────────────
Assert-Equal 'improved' (Get-EmDelta 5 10 'lower').Status 'lower is better and went down'
Assert-Equal 'worse' (Get-EmDelta 15 10 'lower').Status 'lower is better and went up'
Assert-Equal 'improved' (Get-EmDelta 15 10 'higher').Status 'higher is better and went up'
Assert-Equal 'flat' (Get-EmDelta 10.5 10 'lower').Status 'inside the noise band'
Assert-Equal 'flat' (Get-EmDelta 50 10 'none').Status 'no-direction metrics never flag'
$d = Get-EmDelta 3 0 'lower'
Assert-Equal 'worse' $d.Status 'from zero to non-zero still has a direction'
Assert-Equal $null $d.Pct 'from zero has no percentage'
Assert-Equal 'na' (Get-EmDelta $null 3 'lower').Status 'missing value'
Assert-Equal '10.0 h' (Format-EmValue 10 'hours') 'short durations in hours'
Assert-Equal '3.0 d' (Format-EmValue 72 'hours') 'long durations in days'
Assert-Equal 'n/a' (Format-EmValue $null 'hours') 'null value'
Assert-Equal '1.33' (Format-EmValue 1.333 'count') 'fractional rate'
Assert-Equal '🔴 +50.0%' (Format-EmDeltaCell (Get-EmDelta 15 10 'lower')) 'delta cell'
Assert-Equal '1.33' (Format-EmValue (Get-EmRate -Count 4 -WindowDays 84 -PerDays 28) 'count') 'baseline counts normalize to the current window length'
Assert-Equal 'flat' (Get-EmDelta (Get-EmRatio 1 175) (Get-EmRatio 1 192) 'lower').Status 'rates are compared before rounding: 1/175 vs 1/192 is +9.7%, not 0.6 vs 0.5'
Assert-Equal 'worse' (Get-EmDelta 110 100 'lower').Status 'exactly 10% is a change'

# ── End to end: every metric, current and baseline ───────────────────────────
# AsOf is day 60. Current window is days 32-60 and its cohort days 18-46. Baseline is
# days -52 to 32 and its cohort days -66 to 18. Every value below differs between the two.
$asOf = $t0.AddDays(60)
$merged = { param($n, $Day, $FirstH, $OpenH, $Commits, $Rounds, $Title = 'x', $Body = '', $Closing = @())
    New-TestPr $n $Title $Body $t0.AddDays($Day).AddHours(-$OpenH) $t0.AddDays($Day) -Oid "o$n" -FirstCommitAt $t0.AddDays($Day).AddHours(-$FirstH) -Commits $Commits -Closing $Closing `
        -Reviews @(
            for ($k = 0; $k -lt $Rounds; $k++) { [pscustomobject]@{ Author = 'copilot-pull-request-reviewer'; AuthorAssociation = 'NONE'; At = $t0.AddDays($Day) } }
            # Every PR also got a review after AsOf, which must never count.
            [pscustomobject]@{ Author = 'copilot-pull-request-reviewer'; AuthorAssociation = 'NONE'; At = $t0.AddDays(61) }) }
$external = { param($n, $Day, $Replies = @(), $ClosedDay = $null)
    New-TestPr $n 'external' '' $t0.AddDays($Day) $null -Author 'outsider' -Assoc 'CONTRIBUTOR' -ClosedAt $(if ($null -ne $ClosedDay) { $t0.AddDays($ClosedDay) }) `
        -Comments @($Replies | ForEach-Object { [pscustomobject]@{ Author = $_[0]; AuthorAssociation = $_[1]; At = $t0.AddDays($Day).AddHours($_[2]) } }) }
$run = { param($Branch, $Day, $Hour, $Conclusion) [ordered]@{ Id = 1; CreatedAt = $t0.AddDays($Day).AddHours($Hour).ToString('o'); Conclusion = $Conclusion; HeadBranch = $Branch; Event = 'push' } }
$release = { param($n, $Day, $Commits) [ordered]@{ Tag = "v0.1.0-preview.$n"; PublishedAt = $t0.AddDays($Day).ToString('o'); Commits = $Commits } }
$rawIn = [ordered]@{
    Repo         = $repo
    AsOf         = $asOf.ToString('o')
    PullRequests = @(
        (& $merged 501 40 10 8 2 1)
        (& $merged 502 41 20 12 4 2 'x' 'Regressed by: unknown' @(601))
        (& $merged 503 42 90 60 9 5 'x' 'Regressed by: the old layout' @(601, 602))
        (& $merged 504 50 40 30 6 0 'x' 'Regressed by #501')
        (& $merged 511 -10 5 4 1 4 'x' '' @(604))
        (& $merged 512 5 15 6 3 6 'Revert "y"' 'Reverts #511' @(605))
        New-TestPr 530 'stacked' '' $t0.AddDays(42) $t0.AddDays(43) -Oid 'o530' -FirstCommitAt $t0.AddDays(30) -Commits 99 -Base 'feature' -Closing @(606)
        New-TestPr 531 'bump' '' $t0.AddDays(42) $t0.AddDays(42) -Bot $true -Oid 'o531'
        (& $external 520 45 @(@('kibitzer', 'NONE', 1), @('github-actions', 'NONE', 2), @('dev', 'OWNER', 24), @('dev2', 'MEMBER', 10)))
        (& $external 521 50)
        (& $external 522 55)
        (& $external 523 1 @(, @('dev', 'OWNER', 6)) 3)
        (& $external 524 20 @() 70)
    )
    Issues       = @(
        New-TestIssue 601 'a11y bug' '' $t0.AddDays(38) $t0.AddDays(41) -Author 'outsider' -Assoc 'NONE' -Labels @('bug', 'accessibility')
        New-TestIssue 602 'slow' "### Reactor version / commit`n`n0.1.0-preview.2" $t0.AddDays(35) $t0.AddDays(42) -Labels @('bug', 'performance')
        New-TestIssue 606 'cites a version not published by AsOf' "### Reactor version / commit`n`n0.1.0-preview.5" $t0.AddDays(46)
        New-TestIssue 603 'broken' 'This was broken by #512.' $t0.AddDays(8) -Author 'outsider' -Assoc 'NONE' -Labels @('bug', 'performance')
        New-TestIssue 604 'old bug' '' $t0.AddDays(-12) $t0.AddDays(-10)
        New-TestIssue 605 'old a11y bug' '' $t0.AddDays(1) $t0.AddDays(5) -Author 'outsider' -Assoc 'NONE' -Labels @('bug', 'accessibility')
        New-TestIssue 610 'flaky' '' $t0.AddDays(47) -Labels @('flaky-test')
        foreach ($n in 611..616) { New-TestIssue $n 'flaky' '' $t0.AddDays(3) -Labels @('flaky-test') }
    )
    Releases     = @((& $release 0 -60 @()), (& $release 1 0 @('o511')), (& $release 2 20 @('o512')), (& $release 3 44 @('o501', 'o502', 'o503', 'o531')), (& $release 4 58 @()), (& $release 5 70 @()))
    CiRuns       = @(
        (& $run 'main' -2 0 'success'), (& $run 'main' -1 0 'failure'), (& $run 'main' -1 6 'success')
        (& $run 'main' 31 0 'failure'), (& $run 'main' 32 10 'success')
        (& $run 'main' 33 0 'failure'), (& $run 'main' 33 12 'success'), (& $run 'main' 45 0 'timed_out'), (& $run 'main' 45 4 'success'))
    ReleaseRuns  = @(
        (& $run 'v0.1.0-preview.1' 0 -2 'timed_out'), (& $run 'v0.1.0-preview.2' 20 -1 'success'), (& $run 'v0.1.0-preview.3' 44 -3 'success')
        (& $run 'v0.1.0-preview.4' 58 -6 'failure'), (& $run 'v0.1.0-preview.4' 58 -5 'success'))
    WriteAccess  = @{ dev = $true; dev2 = $true; outsider = $false; kibitzer = $false }
    Notes        = @('test note')
}
$raw = ConvertTo-NormalizedRaw ($rawIn | ConvertTo-Json -Depth 10 | ConvertFrom-Json)
$model = Get-EngineeringMetrics -Raw $raw
$expected = [ordered]@{
    'lead.commit_to_merge.p50'           = @(30, 10, 'lower')
    'lead.commit_to_merge.p90'           = @(90, 15, 'lower')
    'lead.open_to_merge.p50'             = @(21, 5, 'lower')
    'lead.merge_to_release.p50'          = @(72, 300, 'lower')
    'lead.merge_to_release.p90'          = @(96, 360, 'lower')
    'delivery.releases'                  = @(2, (2 / 3), 'higher')
    'delivery.release_gap.p50'           = @(19, 40, 'lower')
    'delivery.tag_to_published.p50'      = @(4.5, 1.5, 'lower')
    'stability.change_failure_rate'      = @((100 / 3), 50, 'lower')
    'stability.regression_fixes'         = @(1, (1 / 3), 'none')
    'stability.main_red'                 = @((2600 / 672), (3000 / 2016), 'lower')
    'stability.main_restore.p50'         = @(12, 6, 'lower')
    'stability.main_failed_runs'         = @(40, 50, 'lower')
    'stability.release_failed_runs'      = @(1, (1 / 3), 'lower')
    'stability.flaky_issues'             = @(1, 2, 'lower')
    'rework.copilot_rounds.p50'          = @(1.5, 5, 'lower')
    'rework.copilot_rounds.p90'          = @(5, 6, 'lower')
    'rework.copilot_rounds.over3'        = @(25, 100, 'lower')
    'rework.commits.p50'                 = @(5, 2, 'lower')
    'quality.bugs_filed'                 = @(3, 1, 'none')
    'quality.escaped'                    = @(2, (2 / 3), 'lower')
    'quality.escaped.accessibility'      = @(1, (1 / 3), 'lower')
    'quality.escaped.performance'        = @(1, (1 / 3), 'lower')
    'quality.bug_to_fix.p50'             = @(120, 72, 'lower')
    'quality.bug_to_fix.p90'             = @(168, 96, 'lower')
    'review.external_first_response.p50' = @(10, 6, 'lower')
}
Assert-Equal ($expected.Keys -join ' ') (@($model.Metrics | ForEach-Object { $_.Id }) -join ' ') 'the metric list'
foreach ($x in $model.Metrics) {
    $show = { param($c, $b, $dir) "$([math]::Round([double]$c, 6)) vs $([math]::Round([double]$b, 6)), $dir" }
    $want = $expected[$x.Id]
    if ($want) { Assert-Equal (& $show $want[0] $want[1] $want[2]) (& $show $x.Current $x.Baseline $x.Better) $x.Id }
}
$note = { param($id) ($model.Metrics | Where-Object { $_.Id -eq $id }).Note }
Assert-Match (& $note 'stability.change_failure_rate') '1/3 vs 1/2 PRs (1 vs 0 confirmed)' 'guesses are not confirmed, and the 15-day-old revert is not counted'
Assert-Match (& $note 'stability.main_failed_runs') '2/5 vs 2/4' 'failed-run counts'
$snap = $model.Snapshot
Assert-Equal '4 1 2 0' "$($snap.CurrentFlowPrs) $($snap.CurrentBotPrs) $($snap.BaselineFlowPrs) $($snap.BaselineBotPrs)" 'human and bot PRs per window, without the stacked PR'
Assert-Equal 1 $snap.UnreleasedPrs 'only PR 504 has not shipped'
Assert-Equal 2 $snap.OpenBugs 'open bugs 603 and 606'
Assert-Equal 'v0.1.0-preview.4' $snap.LastRelease 'last release'
Assert-Equal '524 521 522' (@($model.Details.ExternalPrsWaiting | ForEach-Object { $_.Number }) -join ' ') 'waiting PRs, including one closed after AsOf'
Assert-Equal 2 $snap.ExternalPrsWaitingOver7d 'only waits over 7 days'
Assert-Equal '503' ($model.Details.FixesWithoutCause -join ' ') 'bug fixes with no readable cause; "unknown" is an answer'

$md = Format-EngineeringMetricsReport -Model $model -RunUrl 'https://example.test/run'
Assert-Match $md '| Change-failure rate | 33.3% | 50.0% | 🟢 -33.3%' 'report row'
Assert-Match $md '[#501](https://github.com/microsoft/microsoft-ui-reactor/pull/501) | regression | [#504]' 'change-failure evidence row'
Assert-Match $md 'without a readable `Regressed by` line: **1** ([#503]' 'fixes that need an answer'
Assert-Match $md '[#602](https://github.com/microsoft/microsoft-ui-reactor/issues/602) | 0.1.0-preview.2 | slow |' 'escaped defect row'
Assert-Match $md 'people without write access: **1**' 'other escaped defects are only counted'
Assert-Match $md '> test note' 'fetcher notes are surfaced'
Assert-Match $md 'Generated by [this run](https://example.test/run)' 'run link'
$json = ConvertTo-EmMetricsJson $model | ConvertFrom-Json
Assert-Equal 1 $json.schemaVersion 'JSON schema version'
Assert-Equal 'improved' (@($json.metrics | Where-Object { $_.id -eq 'stability.change_failure_rate' })[0].status) 'JSON carries the delta status'
Assert-Equal 'revert False, heuristic True' (@($json.baselineChangeFailures | Sort-Object pr | ForEach-Object { "$($_.signal) $($_.counted)" }) -join ', ') 'JSON explains the baseline rate too'

# The issue copy must not notify anyone or leave entries on the PRs it links to.
$quiet = ConvertTo-EmQuietMarkdown "[#12](https://github.com/o/r/pull/12) from #34, other/repo#5, a &#124; b, by @someone"
Assert-Equal '[#12](https://redirect.github.com/o/r/pull/12) from #&#8203;34, other/repo#&#8203;5, a &#124; b, by @&#8203;someone' $quiet 'links, bare references and mentions are neutralized'
$sneaky = ConvertTo-EmQuietMarkdown (ConvertTo-EmMarkdownCell '&#64;octocat &#35;12 GH-12 http://github.com/o/r/pull/12 https://www.github.com/o/r/pull/12')
Assert-Equal '&amp;#&#8203;64;octocat &amp;#&#8203;35;12 GH-&#8203;12 https://redirect.github.com/o/r/pull/12 https://redirect.github.com/o/r/pull/12' $sneaky 'encoded and unusual forms are neutralized too'
$issueBody = Format-EmIssueBody -Model $model -RunUrl 'https://github.com/o/r/actions/runs/1'
Assert-True $issueBody.StartsWith($script:EmIssueMarker) 'issue body starts with the marker'
Assert-True (-not $issueBody.Contains('https://github.com/')) 'no direct GitHub links in the issue body'
Assert-True (-not ($issueBody -match '@\w')) 'no live mentions in the issue body'
# Write access is private. Take it away from everyone who has it: totals may change, but
# nothing said about a particular issue, PR or person may.
$named = {
    param($Model)
    $all = (Format-EngineeringMetricsReport -Model $Model) + (Format-EmIssueBody -Model $Model) + (Format-EmIssueComment -Model $Model) + (ConvertTo-EmMetricsJson $Model)
    (@([regex]::Matches($all, '(?:issues|pull)/\d+|"(?:issue|pr|source)": \d+|\| 0\.1\.0[^|]*\|') | ForEach-Object { $_.Value }) -join ' ')
}
$rawIn.WriteAccess = @{ dev = $false; dev2 = $false; outsider = $false; kibitzer = $false }
$nobody = Get-EngineeringMetrics -Raw (ConvertTo-NormalizedRaw ($rawIn | ConvertTo-Json -Depth 10 | ConvertFrom-Json))
Assert-True ($nobody.Details.EscapedDefects.Count -gt $model.Details.EscapedDefects.Count) 'the change does reach the totals'
Assert-Equal (& $named $model) (& $named $nobody) 'the report names the same issues and PRs whoever has write access'
foreach ($person in 'outsider', 'kibitzer', 'dev') { Assert-True (-not ((Format-EmIssueBody -Model $model) -match "\b$person\b")) "no one is named: $person" }
Assert-Equal '&#91;x](http://evil.test)' (ConvertTo-EmMarkdownCell '[x](http://evil.test)') 'a title cannot inject a link'
$saved = $script:EmIssueMaxChars; $script:EmIssueMaxChars = 500
$short = Format-EmIssueBody -Model $model -RunUrl 'https://example.test/run'
$script:EmIssueMaxChars = $saved
Assert-True ($short.Length -lt 1000) 'an oversized body is cut'
Assert-Match $short 'The full report is on [the run page](https://example.test/run)' 'a cut body links to the full report'
$comment = Format-EmIssueComment -Model $model -RunUrl 'https://example.test/run'
Assert-Match $comment '| Change-failure rate \* | 33.3% |' 'comment has the headline numbers'
Assert-Match $comment '14 days to fail' 'comment explains the shifted period'
Assert-True (-not $comment.Contains('need a look')) 'nothing to check when every failure is confirmed'
$model.Details.ChangeFailures[0].Signal = 'heuristic'
Assert-Match (Format-EmIssueComment -Model $model) 'need a look: 1.' 'comment counts the unconfirmed change failures'
Assert-Equal $script:EmHeadlineIds.Count (@($comment -split "`n" | Where-Object { $_ -match '^\| \w' }).Count) 'one row per headline metric'

# An empty snapshot (no PRs in any window) must render, not throw.
$emptyModel = Get-EngineeringMetrics -Raw (ConvertTo-NormalizedRaw ([ordered]@{ Repo = $repo; AsOf = $asOf.ToString('o') }))
Assert-Equal $null (@($emptyModel.Metrics | Where-Object { $_.Id -eq 'stability.change_failure_rate' })[0].Current) 'empty cohort has no change-failure rate'
Assert-Match (Format-EngineeringMetricsReport -Model $emptyModel) 'None found.' 'empty report renders'

# ── Summary ──────────────────────────────────────────────────────────────────
Write-Host "EngineeringMetricsLib tests: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    foreach ($f in $script:Failures) { Write-Host "  FAIL: $f" -ForegroundColor Red }
    exit 1
}
exit 0
