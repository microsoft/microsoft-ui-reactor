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
Assert-Equal 5 (Get-EmMedian @(1..10)) 'nearest-rank median of 1..10 is 5'
Assert-Equal 9 (Get-EmP90 @(10, 1, 9, 2, 8, 3, 7, 4, 6, 5)) 'p90 sorts first'
Assert-Equal 7 (Get-EmMedian @(7)) 'single value'

# ── Dates ────────────────────────────────────────────────────────────────────
$u = ConvertTo-EmUtc '2026-11-24T03:20:01Z'
Assert-Equal ([DateTimeKind]::Utc) $u.Kind 'ISO string -> UTC kind'
Assert-Equal 3 $u.Hour 'ISO string keeps the UTC hour'
Assert-Equal 3 (ConvertTo-EmUtc ([datetime]::SpecifyKind([datetime]'2026-11-24T03:20:01', 'Unspecified'))).Hour 'unspecified kind is read as UTC'
Assert-Equal 8 (ConvertTo-EmUtc '2026-11-24T00:00:00-08:00').Hour 'offset is converted to UTC'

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
Assert-Equal '' (& $refs 'a &#124; b') 'HTML entity is not a reference'
Assert-Equal '120' (& $refs '#120') '#120 is not #12'

$fl = { param($t) @((Get-EmFailureLineRefs $t $rx).Keys | Sort-Object) -join ',' }
Assert-Equal '1429' (& $fl 'Fixes the perf regression from #1429 and keeps its fixes.') 'regression from #N'
Assert-Equal '10' (& $fl 'This was broken by #10.') 'broken by #N'
Assert-Equal '11' (& $fl 'Regressed by: #11') 'issue-form style "Regressed by: #N"'
Assert-Equal '7' (& $fl "Reverts $repo#7") 'GitHub revert body'
Assert-Equal '' (& $fl "with #1393's package bumps reverted locally (not committed)") 'a failure word elsewhere on the line is not attribution'
Assert-Equal '' (& $fl 'Existing headless regression coverage passes for page-size consistency (#1453).') 'regression coverage is not a failure'
Assert-Equal '' (& $fl 'Adds a regression test for #5.') 'regression test for #N is not a failure'
Assert-Equal '' (& $fl 'Fixes #9') 'plain fix wording never counts'
Assert-Equal '' (& $fl "The perf sentence fixes #1429's own regression (#1445)") 'regression next to a parenthesized ref has no connective'

# ── Change failures ──────────────────────────────────────────────────────────
$oid = 'aaaaaaaa11111111222222223333333344444444'
function New-TestPr {
    param([int]$Number, [string]$Title = 'x', [string]$Body = '', $CreatedAt, $MergedAt, [bool]$Bot = $false, [string]$Oid = '', [string]$Author = 'dev', [string]$Assoc = 'OWNER', [string]$State = 'MERGED', $FirstCommitAt = $null, [int]$Commits = 1, $Reviews = @(), $Comments = @(), $Closing = @(), [string]$Base = 'main')
    [pscustomobject]@{
        Number = $Number; Title = $Title; Body = $Body; Author = $Author; AuthorIsBot = $Bot; AuthorAssociation = $Assoc
        CreatedAt = $CreatedAt; MergedAt = $MergedAt; State = $State; BaseRefName = $Base; MergeCommitOid = $Oid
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

$p100 = New-TestPr 100 'Feature' '' $t0.AddDays(-1) $t0 -Oid $oid
$prs = @(
    $p100
    New-TestPr 101 'Revert "Feature (#100)"' 'Reverts it' $t0.AddDays(2) $t0.AddDays(2)
    New-TestPr 102 'Fix' 'Fixes the crash regression from #100.' $t0.AddDays(3) $t0.AddDays(3)
    New-TestPr 103 'Before' 'regression from #100' $t0.AddDays(-2) $t0.AddDays(1)
    New-TestPr 104 'Late' 'regression from #100' $t0.AddDays(40) $t0.AddDays(40)
    New-TestPr 105 'Revert late change' "This reverts commit $($oid.Substring(0, 9))." $t0.AddDays(45) $t0.AddDays(45)
    New-TestPr 106 'Bump x' 'regression from #100' $t0.AddDays(4) $t0.AddDays(4) -Bot $true
    New-TestPr 107 'Revert "Feature (#100)" again' 'and the regression from #100' $t0.AddDays(5) $t0.AddDays(5)
)
$issues = @(
    New-TestIssue 200 'It broke' "### Regressed by`n`n#100`n`n### Other`n`n#999" $t0.AddDays(60) -Labels @('bug', 'regression')
    New-TestIssue 201 'Crash' 'This is broken by #100.' $t0.AddDays(5)
    New-TestIssue 202 'Dup' 'broken by #100' $t0.AddDays(5) -Reason 'NOT_PLANNED'
    New-TestIssue 203 'Old' "### Regressed by`n`n$($oid.Substring(0, 10))" $t0.AddDays(70) -Labels @('regression')
    New-TestIssue 204 'Other' "### Regressed by`n`n#999`n`n### What happened?`n`nbroken by #100 elsewhere" $t0.AddDays(6) -Labels @('bug', 'regression')
    New-TestIssue 205 'Unlabeled' "### Reactor version / commit`n`nmain`n`n### Regressed by`n`n#100`n`n### Platform`n`nx64" $t0.AddDays(7)
)
$cf = Find-EmChangeFailures -CohortPrs @($p100) -AllPrs $prs -Issues $issues -Repo $repo -AsOf $t0.AddDays(100)
$sig = { param($type, $n) @($cf | Where-Object { $_.SourceType -eq $type -and $_.Source -eq $n } | ForEach-Object { $_.Signal }) -join ',' }
Assert-Equal 'revert' (& $sig 'pr' 101) 'revert PR citing #P in its title'
Assert-Equal 'heuristic' (& $sig 'pr' 102) 'later PR attributing a regression'
Assert-Equal '' (& $sig 'pr' 103) 'a PR created before P merged cannot report its failure'
Assert-Equal '' (& $sig 'pr' 104) 'heuristic matches stop after the horizon'
Assert-Equal 'revert' (& $sig 'pr' 105) 'reverts have no horizon and can cite the merge SHA'
Assert-Equal '' (& $sig 'pr' 106) 'bot-authored sources are ignored'
Assert-Equal 'revert' (& $sig 'pr' 107) 'a revert is not also reported as heuristic'
Assert-Equal 'regression' (& $sig 'issue' 200) 'regression label with Regressed by #P'
Assert-Equal 'heuristic' (& $sig 'issue' 201) 'bug attributing a failure to P'
Assert-Equal '' (& $sig 'issue' 202) 'closed as not planned is not a defect'
Assert-Equal 'regression' (& $sig 'issue' 203) 'Regressed by can cite a SHA prefix'
Assert-Equal 'heuristic' (& $sig 'issue' 204) 'a filled Regressed by field naming another PR is not a confirmed match for P, but the bug body still counts heuristically'
Assert-Equal 'heuristic' (& $sig 'issue' 205) 'an unlabeled bug whose Regressed by field names P is a heuristic candidate'
Assert-Equal 9 $cf.Count 'one record per matching source'

# Fixing PRs and labeled bugs that name their cause.
$dc = { param($t) [string](Get-EmDeclaredCause $t) }
Assert-Equal '#100' (& $dc "Fixes #5`nRegressed by #100") 'plain line'
Assert-Equal '#100' (& $dc '- **Regressed by:** #100, found while testing #30') 'bold list item, and later references are not causes'
Assert-Equal '#100 and #101' (& $dc 'Regressed by: #100 and #101') 'more than one cause'
Assert-Equal '' (& $dc 'Regressed by: not a regression, see #5') 'an answer that is not a reference'
Assert-Equal '' (& $dc 'Regressed by: unknown') 'unknown'
Assert-Equal '' (& $dc 'This was regressed by #100') 'prose stays with the heuristic'
$causePrs = @(
    $p100
    New-TestPr 110 'Fix crash' "Fixes #5`nRegressed by #100" $t0.AddDays(50) $t0.AddDays(50)
    New-TestPr 111 'Fix other' "<!-- Example: `nRegressed by #100`n-->`nRegressed by: not a regression" $t0.AddDays(5) $t0.AddDays(5)
    New-TestPr 112 'Fix by SHA' "Regressed by $($oid.Substring(0, 9))" $t0.AddDays(5) $t0.AddDays(5)
)
$causeIssues = @(
    New-TestIssue 210 'Labeled, only related' 'Similar to the work in #100.' $t0.AddDays(5) -Labels @('bug', 'regression')
    New-TestIssue 211 'Labeled, attributed' 'This is broken by #100.' $t0.AddDays(50) -Labels @('bug', 'regression')
)
$cf = Find-EmChangeFailures -CohortPrs @($p100) -AllPrs $causePrs -Issues $causeIssues -Repo $repo -AsOf $t0.AddDays(100)
Assert-Equal 'regression' (& $sig 'pr' 110) 'a fixing PR that names its cause is confirmed with no label and no time limit'
Assert-Equal '' (& $sig 'pr' 111) 'the PR template example inside a comment never counts'
Assert-Equal 'regression' (& $sig 'pr' 112) 'a fixing PR can name the cause by SHA'
Assert-Equal '' (& $sig 'issue' 210) 'a labeled bug that only mentions P does not blame it'
Assert-Equal 'regression' (& $sig 'issue' 211) 'a labeled bug that attributes the failure to P is confirmed'

# ── Windows ──────────────────────────────────────────────────────────────────
$w = New-EmWindows -AsOf '2026-11-24T00:00:00Z' -CurrentDays 28 -BaselineDays 84
Assert-Equal '2026-10-27' $w.Current.Start.ToString('yyyy-MM-dd') 'current window start'
Assert-Equal '2026-08-04' $w.Baseline.Start.ToString('yyyy-MM-dd') 'baseline is the 84 days before'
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
function New-TestRun { param([int]$H, [string]$C, [int]$Dur = 1) [pscustomobject]@{ Id = $H; CreatedAt = $t0.AddHours($H); CompletedAt = $t0.AddHours($H + $Dur); Conclusion = $C; HeadBranch = 'main'; Event = 'push' } }
$runs = @((New-TestRun 0 'success'), (New-TestRun 10 'failure'), (New-TestRun 12 'cancelled'), (New-TestRun 14 'failure'), (New-TestRun 20 'success'), (New-TestRun 30 'failure'))
$eps = Get-EmRedEpisodes $runs
Assert-Equal 2 $eps.Count 'two red episodes'
Assert-Equal 11.0 ($eps[0].End - $eps[0].Start).TotalHours 'episode runs from the first failure to the next green completion'
Assert-Equal 2 $eps[0].FailedRuns 'cancelled runs are ignored'
Assert-Equal $null $eps[1].End 'trailing failure is still open'
Assert-Equal 21.0 (Get-EmRedHours $eps (New-EmWindow $t0 $t0.AddHours(40) 0)) 'open episode counts to the window end'
Assert-Equal 6.0 (Get-EmRedHours $eps (New-EmWindow $t0.AddHours(15) $t0.AddHours(24) 0)) 'episodes are clipped to the window'

# GitHub touches updated_at about 90 days after a run, when its logs expire.
$late = $t0.AddDays(90)
$apiRuns = @(
    [pscustomobject]@{ Id = 1; CreatedAt = $t0; UpdatedAt = $late; Conclusion = 'success' }
    [pscustomobject]@{ Id = 2; CreatedAt = $t0.AddHours(1); UpdatedAt = $late; Conclusion = 'failure' }
    [pscustomobject]@{ Id = 3; CreatedAt = $t0.AddHours(2); UpdatedAt = $late; Conclusion = 'cancelled' }
    [pscustomobject]@{ Id = 4; CreatedAt = $t0.AddHours(3); UpdatedAt = $late; Conclusion = 'success' }
    [pscustomobject]@{ Id = 5; CreatedAt = $t0.AddHours(4); UpdatedAt = $late; Conclusion = 'success' }
    [pscustomobject]@{ Id = 6; CreatedAt = $t0.AddHours(5); UpdatedAt = $t0.AddHours(6); Conclusion = 'failure' }
    [pscustomobject]@{ Id = 7; CreatedAt = $t0.AddHours(7); UpdatedAt = $t0.AddHours(8); Conclusion = 'success' }
)
Assert-Equal '4' (@((Get-EmRunsToResolve $apiRuns) | ForEach-Object { $_.Id }) -join ',') 'only an episode-closing green run with an implausible updated_at is looked up'
Assert-Equal $t0.AddHours(3) (ConvertTo-EmRun $apiRuns[3]).CompletedAt 'an unresolved late updated_at falls back to the start'
Assert-Equal $t0.AddHours(8) (ConvertTo-EmRun $apiRuns[6]).CompletedAt 'a plausible updated_at is the completion time'
$apiRuns[3] | Add-Member -NotePropertyName CompletedAt -NotePropertyValue $t0.AddHours(3.5)
Assert-Equal $t0.AddHours(3.5) (ConvertTo-EmRun $apiRuns[3]).CompletedAt 'a resolved completion time wins'
$rerun = [pscustomobject]@{ Id = 8; CreatedAt = $t0; StartedAt = $t0.AddDays(2); UpdatedAt = $t0.AddDays(2).AddHours(1); Conclusion = 'success' }
Assert-Equal $t0.AddDays(2).AddHours(1) (ConvertTo-EmRun $rerun).CompletedAt 'a rerun is measured from the rerun start'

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
Assert-Equal 1.33 (Get-EmRate -Count 4 -WindowDays 84 -PerDays 28) 'baseline counts normalize to the current window length'

# ── End to end over a small snapshot ─────────────────────────────────────────
$asOf = $t0.AddDays(60)
$rawIn = [ordered]@{
    Repo         = $repo
    AsOf         = $asOf.ToString('o')
    PullRequests = @(
        # Current window [t0+32, t0+60), cohort [t0+18, t0+46).
        New-TestPr 300 'A' '' $t0.AddDays(40) $t0.AddDays(41) -Oid 'o300' -FirstCommitAt $t0.AddDays(40) -Commits 3 -Reviews @(
            [pscustomobject]@{ Author = 'copilot-pull-request-reviewer'; AuthorAssociation = 'NONE'; At = $t0.AddDays(40) }
            [pscustomobject]@{ Author = 'copilot-pull-request-reviewer'; AuthorAssociation = 'NONE'; At = $t0.AddDays(40) }) -Closing @(400)
        New-TestPr 301 'B' 'Fixes the regression from #300' $t0.AddDays(50) $t0.AddDays(51) -Oid 'o301' -FirstCommitAt $t0.AddDays(49) -Commits 5
        New-TestPr 302 'bump' '' $t0.AddDays(42) $t0.AddDays(42) -Bot $true -Oid 'o302'
        New-TestPr 303 'external' '' $t0.AddDays(45) $null -Author 'outsider' -Assoc 'CONTRIBUTOR' -State 'OPEN' -Comments @(
            [pscustomobject]@{ Author = 'github-actions'; AuthorAssociation = 'NONE'; At = $t0.AddDays(45) }
            [pscustomobject]@{ Author = 'dev'; AuthorAssociation = 'OWNER'; At = $t0.AddDays(46) })
        New-TestPr 306 'stacked' '' $t0.AddDays(42) $t0.AddDays(43) -Oid 'o306' -FirstCommitAt $t0.AddDays(30) -Commits 9 -Base 'feature' -Closing @(401)
        New-TestPr 304 'external waiting' '' $t0.AddDays(50) $null -Author 'outsider' -Assoc 'NONE' -State 'OPEN'
        # Baseline window [t0-52, t0+32).
        New-TestPr 305 'old' '' $t0.AddDays(10) $t0.AddDays(11) -Oid 'o305' -FirstCommitAt $t0.AddDays(9) -Commits 1
    )
    Issues       = @(
        New-TestIssue 400 'external bug' '' $t0.AddDays(39) $t0.AddDays(41) -Author 'outsider' -Assoc 'NONE' -Labels @('bug', 'accessibility')
        New-TestIssue 401 'internal bug' "### Reactor version / commit`n`nmain" $t0.AddDays(45)
        New-TestIssue 402 'released bug' "### Reactor version / commit`n`n0.1.0-preview.1" $t0.AddDays(46)
        New-TestIssue 403 'flaky' '' $t0.AddDays(47) -Labels @('flaky-test')
    )
    Releases     = @(
        [ordered]@{ Tag = 'v0.1.0-preview.1'; PublishedAt = $t0.AddDays(20).ToString('o'); Commits = @('o305') }
        [ordered]@{ Tag = 'v0.1.0-preview.2'; PublishedAt = $t0.AddDays(44).ToString('o'); Commits = @('o300', 'o302') }
    )
    CiRuns       = @()
    ReleaseRuns  = @()
    WriteAccess  = @{}
    Notes        = @('test note')
}
$raw = ConvertTo-NormalizedRaw ($rawIn | ConvertTo-Json -Depth 10 | ConvertFrom-Json)
$model = Get-EngineeringMetrics -Raw $raw
$metric = { param($id) ($model.Metrics | Where-Object { $_.Id -eq $id }).Current }
Assert-Equal 2 $model.Snapshot.CurrentFlowPrs 'bots are excluded from flow PRs'
Assert-Equal 1 $model.Snapshot.CurrentBotPrs 'bot PRs are counted separately'
Assert-Equal 1 $model.Snapshot.UnreleasedPrs 'PR 301 has not shipped, and stacked PR 306 is not counted'
Assert-Equal 2 $model.Snapshot.OpenBugs 'open bugs 401 and 402; 400 is closed and the flaky issue is not a bug'
Assert-Equal 72.0 (& $metric 'lead.merge_to_release.p50') 'merge to release uses the shipping release'
Assert-Equal 24.0 (& $metric 'lead.commit_to_merge.p50') 'lead time from first commit'
Assert-Equal 100.0 (& $metric 'stability.change_failure_rate') 'the only cohort PR (300) failed; 301 merged after the lagged cohort'
Assert-Equal 2 (& $metric 'rework.copilot_rounds.p90') 'Copilot rounds counted per PR'
Assert-Equal 2 (& $metric 'quality.escaped') 'external reporter plus a cited release'
Assert-Equal 1 (& $metric 'quality.escaped.accessibility') 'escaped a11y defect'
Assert-Equal 48.0 (& $metric 'quality.bug_to_fix.p50') 'bug filed to closing PR merged'
Assert-Equal 1 (& $metric 'stability.flaky_issues') 'flaky-test issue'
Assert-Equal 24.0 (& $metric 'review.external_first_response.p50') 'bot comments do not count as a maintainer response'
Assert-Equal 1 @($model.Details.ExternalPrsWaiting).Count 'external PR with no response is waiting'
Assert-Equal 1 (& $metric 'delivery.releases') 'release in the current window'

$md = Format-EngineeringMetricsReport -Model $model -RunUrl 'https://example.test/run'
Assert-Match $md '| Change-failure rate | 100.0%' 'report row'
Assert-Match $md '[#300](https://github.com/microsoft/microsoft-ui-reactor/pull/300) | heuristic | [#301]' 'change-failure evidence row'
Assert-Match $md '[#402](https://github.com/microsoft/microsoft-ui-reactor/issues/402) | cites 0.1.0-preview.1' 'escaped defect row'
Assert-Match $md '> test note' 'fetcher notes are surfaced'
Assert-Match $md 'Generated by [this run](https://example.test/run)' 'run link'
$json = ConvertTo-EmMetricsJson $model | ConvertFrom-Json
Assert-Equal 1 $json.schemaVersion 'JSON schema version'
Assert-Equal 'worse' (@($json.metrics | Where-Object { $_.id -eq 'stability.change_failure_rate' })[0].status) 'JSON carries the delta status'

# The issue copy must not notify anyone or leave entries on the PRs it links to.
$quiet = ConvertTo-EmQuietMarkdown "[#12](https://github.com/o/r/pull/12) from #34, other/repo#5, a &#124; b, by @someone"
Assert-Equal '[#12](https://redirect.github.com/o/r/pull/12) from #&#8203;34, other/repo#&#8203;5, a &#124; b, by @&#8203;someone' $quiet 'links, bare references and mentions are neutralized'
$issueBody = Format-EmIssueBody -Model $model -RunUrl 'https://github.com/o/r/actions/runs/1'
Assert-True $issueBody.StartsWith($script:EmIssueMarker) 'issue body starts with the marker'
Assert-True (-not $issueBody.Contains('https://github.com/')) 'no direct GitHub links in the issue body'
Assert-True (-not ($issueBody -match '@\w')) 'no live mentions in the issue body'
Assert-Match $issueBody '@&#8203;outsider' 'the waiting contributor is still named'
Assert-Equal '&#91;x](http://evil.test)' (ConvertTo-EmMarkdownCell '[x](http://evil.test)') 'a title cannot inject a link'
$saved = $script:EmIssueMaxChars; $script:EmIssueMaxChars = 500
$short = Format-EmIssueBody -Model $model -RunUrl 'https://example.test/run'
$script:EmIssueMaxChars = $saved
Assert-True ($short.Length -lt 1000) 'an oversized body is cut'
Assert-Match $short 'The full report is on [the run page](https://example.test/run)' 'a cut body links to the full report'
$comment = Format-EmIssueComment -Model $model -RunUrl 'https://example.test/run'
Assert-Match $comment '| Change-failure rate | 100.0% |' 'comment has the headline numbers'
Assert-Match $comment 'need a look: 1.' 'comment counts the unconfirmed change failures'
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
