<#
.SYNOPSIS
    Pure, dot-source-able helpers for the weekly engineering outcome report
    (.github/workflows/engineering-metrics.yml).

.DESCRIPTION
    The report measures how the system behaves (lead time, change failures,
    escaped defects, time to fix, gate health), not how much it produces.
    Everything here is a pure function over a normalized "raw snapshot" (see
    Measure-EngineeringMetrics.ps1 for how it is fetched), so the whole metric
    pipeline is unit-tested offline (EngineeringMetricsLib.Tests.ps1).

    Metric definitions live in README.md next to this file. Keep the two in sync.

    Raw snapshot shape (every date is a UTC [datetime] after ConvertTo-NormalizedRaw):
      AsOf, Repo
      PullRequests[]  Number Title Body Author AuthorIsBot AuthorAssociation
                      CreatedAt MergedAt ClosedAt BaseRefName MergeCommitOid FirstCommitAt
                      CommitCount Reviews[] Comments[] ClosingIssues[]
                      (Reviews/Comments: Author AuthorAssociation At)
      Issues[]        Number Title Body Author AuthorIsBot AuthorAssociation
                      CreatedAt ClosedAt StateReason Labels[]
      Releases[]      Tag Version PublishedAt Commits[] (full OIDs reachable from
                      the tag but not from the previous release tag)
      CiRuns[]        Id CreatedAt StartedAt Conclusion HeadBranch Event   (ci.yml, push + nightly, main)
      ReleaseRuns[]   same shape                                           (release.yml, tag pushes)
      WriteAccess     login -> $true/$false, resolved for every human login
      Notes[]         caveats the fetcher wants surfaced in the report
#>

Set-StrictMode -Version Latest

$script:EmSchemaVersion = 1
$script:EmReleaseTagPattern = '^v\d+\.\d+\.\d+(-preview\.\d+)?$'
$script:EmCopilotReviewerPattern = '^copilot-pull-request-reviewer'
# Heuristic change-failure wording. A line must contain one of these words, and a
# PR reference only counts when the text right before it reads as failure attribution
# ("regression from #N", "broken by #N", "reverts #N"), per EmFailurePrefixPattern. Text
# that credits a PR with the fix ("the regression was fixed in #N") or denies a failure
# ("no regressions from #N") does not. Neither does "reverting #N", which in
# this repo describes a mutation check. Plain "fix" is deliberately absent: "Fixes #N"
# almost always names an issue, and issues share the PR number space.
$script:EmFailureKeywordPattern = '(?i)\b(revert(s|ed)?|regress\w*|broke|broken|hotfix)\b'
$script:EmFailurePrefixPattern = '(?i)(?<!\b(?:no|not|without|never|zero)\s+(?:\w+\s+)?)\b(?:revert(?:s|ed)?(?:\s+(?:the|commit|change|pr|of))*|(?:regress\w*|broke|broken|hotfix)\s+(?:(?!(?:tests?|coverage|fixtures?|selftests?|guards?|suites?|checks?|fix(?:ed|es)?|resolved?|addressed|solved|tracked|reported|covered|out)\b)[\w''\-]+\s+){0,3}?(?:by|in|from|since|after|of|for|with|on))\s*:?\s*\(?\s*$'
# Every PR gets the same number of days to fail, and the cohorts are lagged by the same
# number so that even the newest cohort PR has had all of them.
$script:EmObservationDays = 14
$script:EmInternalAssociations = @('OWNER', 'COLLABORATOR')
$script:EmCountedConclusions = @('success', 'failure', 'timed_out', 'startup_failure')
$script:EmDeltaNoisePct = 10.0
$script:EmInv = [Globalization.CultureInfo]::InvariantCulture

# ── Small helpers ────────────────────────────────────────────────────────────

function Get-EmProp {
    # StrictMode-safe property read on a pscustomobject or hashtable.
    param($Object, [string]$Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}

function ConvertTo-EmUtc {
    # ConvertFrom-Json turns ISO strings into [datetime] on some pwsh versions and
    # leaves them as strings on others; normalize both to a UTC [datetime]. A string
    # without a time zone is read as UTC, so it means the same on every machine.
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [datetime]) {
        if ($Value.Kind -eq [DateTimeKind]::Local) { return $Value.ToUniversalTime() }
        if ($Value.Kind -eq [DateTimeKind]::Unspecified) { return [datetime]::SpecifyKind($Value, [DateTimeKind]::Utc) }
        return $Value
    }
    if ($Value -is [DateTimeOffset]) { return $Value.UtcDateTime }
    $s = [string]$Value
    if ([string]::IsNullOrWhiteSpace($s)) { return $null }
    return [DateTimeOffset]::Parse($s, $script:EmInv, [Globalization.DateTimeStyles]::AssumeUniversal).UtcDateTime
}

function Test-EmBotLogin {
    param([string]$Login, [string]$TypeName)
    if ($TypeName -eq 'Bot') { return $true }
    # A deleted account has no login. It was a person, so it is not a bot.
    if ([string]::IsNullOrEmpty($Login)) { return $false }
    return [bool]($Login -match '(\[bot\]$)|(^app/)|(^dependabot)|(^github-actions)|(^copilot-pull-request-reviewer)|(^github-code-quality)|(^Copilot$)|(^copilot-swe-agent)')
}

function Get-EmPercentile {
    # Nearest-rank percentile. Returns $null for an empty set.
    param([double[]]$Values, [double]$Percentile)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = [double[]]@($Values | Sort-Object)
    $rank = [math]::Ceiling(($Percentile / 100.0) * $sorted.Count)
    if ($rank -lt 1) { $rank = 1 }
    return $sorted[$rank - 1]
}

function Get-EmMedian {
    # Averages the two middle values of an even-sized set, like Get-PerfMedian.
    param([double[]]$Values)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = [double[]]@($Values | Sort-Object)
    $mid = [math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2) { return $sorted[$mid] }
    return ($sorted[$mid - 1] + $sorted[$mid]) / 2
}
function Get-EmP90 { param([double[]]$Values) return Get-EmPercentile -Values $Values -Percentile 90 }

function Get-EmHours {
    param([datetime]$From, [datetime]$To)
    return ($To - $From).TotalHours
}

function Test-EmInWindow {
    param($Date, $Window)
    if ($null -eq $Date) { return $false }
    return ($Date -ge $Window.Start -and $Date -lt $Window.End)
}

function New-EmWindow {
    param([datetime]$Start, [datetime]$End, [int]$Days)
    [pscustomobject]@{ Start = $Start; End = $End; Days = $Days }
}

function New-EmWindows {
    # Current = [AsOf-CurrentDays, AsOf). Baseline = the BaselineDays before it.
    # The change-failure cohorts are the same windows shifted back by LagDays, so a
    # PR has had time to fail before it is counted as healthy.
    param($AsOf, [int]$CurrentDays = 28, [int]$BaselineDays = 84, [int]$LagDays = $script:EmObservationDays)
    $asOfUtc = ConvertTo-EmUtc $AsOf
    $curStart = $asOfUtc.AddDays(-$CurrentDays)
    $baseStart = $curStart.AddDays(-$BaselineDays)
    return [pscustomobject]@{
        AsOf           = $asOfUtc
        Current        = New-EmWindow $curStart $asOfUtc $CurrentDays
        Baseline       = New-EmWindow $baseStart $curStart $BaselineDays
        CurrentCohort  = New-EmWindow $curStart.AddDays(-$LagDays) $asOfUtc.AddDays(-$LagDays) $CurrentDays
        BaselineCohort = New-EmWindow $baseStart.AddDays(-$LagDays) $curStart.AddDays(-$LagDays) $BaselineDays
        FetchStart     = $baseStart.AddDays(-$LagDays)
        LagDays        = $LagDays
    }
}

# ── Snapshot normalization ───────────────────────────────────────────────────

function ConvertTo-EmActivity {
    param($Item)
    [pscustomobject]@{
        Author            = [string](Get-EmProp $Item 'Author' '')
        AuthorAssociation = [string](Get-EmProp $Item 'AuthorAssociation' 'NONE')
        At                = ConvertTo-EmUtc (Get-EmProp $Item 'At')
    }
}

function ConvertTo-EmRun {
    # StartedAt is the latest attempt's start, so a rerun counts from when it was rerun.
    param($Run)
    $created = ConvertTo-EmUtc (Get-EmProp $Run 'CreatedAt')
    $started = ConvertTo-EmUtc (Get-EmProp $Run 'StartedAt')
    [pscustomobject]@{
        Id         = [long](Get-EmProp $Run 'Id' 0)
        CreatedAt  = $created
        StartedAt  = if ($null -ne $started) { $started } else { $created }
        Conclusion = [string](Get-EmProp $Run 'Conclusion' '')
        HeadBranch = [string](Get-EmProp $Run 'HeadBranch' '')
        Event      = [string](Get-EmProp $Run 'Event' '')
    }
}

function ConvertTo-NormalizedRaw {
    # Coerce every date to UTC and every list to an array, so the metric functions
    # rely on one shape whether the snapshot came from the API or a JSON file.
    param([Parameter(Mandatory)]$Raw)

    $prs = foreach ($p in @(Get-EmProp $Raw 'PullRequests' @())) {
        [pscustomobject]@{
            Number            = [int](Get-EmProp $p 'Number')
            Title             = [string](Get-EmProp $p 'Title' '')
            Body              = [string](Get-EmProp $p 'Body' '')
            Author            = [string](Get-EmProp $p 'Author' '')
            AuthorIsBot       = [bool](Get-EmProp $p 'AuthorIsBot' $false)
            AuthorAssociation = [string](Get-EmProp $p 'AuthorAssociation' 'NONE')
            CreatedAt         = ConvertTo-EmUtc (Get-EmProp $p 'CreatedAt')
            MergedAt          = ConvertTo-EmUtc (Get-EmProp $p 'MergedAt')
            ClosedAt          = ConvertTo-EmUtc (Get-EmProp $p 'ClosedAt')
            BaseRefName       = [string](Get-EmProp $p 'BaseRefName' 'main')
            MergeCommitOid    = [string](Get-EmProp $p 'MergeCommitOid' '')
            FirstCommitAt     = ConvertTo-EmUtc (Get-EmProp $p 'FirstCommitAt')
            CommitCount       = [int](Get-EmProp $p 'CommitCount' 0)
            Reviews           = @(foreach ($r in @(Get-EmProp $p 'Reviews' @())) { ConvertTo-EmActivity $r })
            Comments          = @(foreach ($c in @(Get-EmProp $p 'Comments' @())) { ConvertTo-EmActivity $c })
            ClosingIssues     = @(@(Get-EmProp $p 'ClosingIssues' @()) | ForEach-Object { [int]$_ })
        }
    }
    $issues = foreach ($i in @(Get-EmProp $Raw 'Issues' @())) {
        [pscustomobject]@{
            Number            = [int](Get-EmProp $i 'Number')
            Title             = [string](Get-EmProp $i 'Title' '')
            Body              = [string](Get-EmProp $i 'Body' '')
            Author            = [string](Get-EmProp $i 'Author' '')
            AuthorIsBot       = [bool](Get-EmProp $i 'AuthorIsBot' $false)
            AuthorAssociation = [string](Get-EmProp $i 'AuthorAssociation' 'NONE')
            CreatedAt         = ConvertTo-EmUtc (Get-EmProp $i 'CreatedAt')
            ClosedAt          = ConvertTo-EmUtc (Get-EmProp $i 'ClosedAt')
            StateReason       = [string](Get-EmProp $i 'StateReason' '')
            Labels            = @(@(Get-EmProp $i 'Labels' @()) | ForEach-Object { [string]$_ })
        }
    }
    $releases = foreach ($r in @(Get-EmProp $Raw 'Releases' @())) {
        $tag = [string](Get-EmProp $r 'Tag')
        [pscustomobject]@{
            Tag         = $tag
            Version     = [string](Get-EmProp $r 'Version' ($tag -replace '^v', ''))
            PublishedAt = ConvertTo-EmUtc (Get-EmProp $r 'PublishedAt')
            Commits     = @(@(Get-EmProp $r 'Commits' @()) | ForEach-Object { [string]$_ })
        }
    }
    $writeAccess = @{}
    $wa = Get-EmProp $Raw 'WriteAccess'
    if ($wa -is [System.Collections.IDictionary]) {
        foreach ($k in $wa.Keys) { $writeAccess[[string]$k] = [bool]$wa[$k] }
    } elseif ($null -ne $wa) {
        foreach ($prop in $wa.PSObject.Properties) { $writeAccess[$prop.Name] = [bool]$prop.Value }
    }

    return [pscustomobject]@{
        SchemaVersion = $script:EmSchemaVersion
        Repo          = [string](Get-EmProp $Raw 'Repo' '')
        AsOf          = ConvertTo-EmUtc (Get-EmProp $Raw 'AsOf')
        PullRequests  = @($prs)
        Issues        = @($issues)
        Releases      = @($releases | Sort-Object PublishedAt)
        CiRuns        = @(foreach ($run in @(Get-EmProp $Raw 'CiRuns' @())) { ConvertTo-EmRun $run })
        ReleaseRuns   = @(foreach ($run in @(Get-EmProp $Raw 'ReleaseRuns' @())) { ConvertTo-EmRun $run })
        WriteAccess   = $writeAccess
        Notes         = @(@(Get-EmProp $Raw 'Notes' @()) | ForEach-Object { [string]$_ })
    }
}

# ── Classification ───────────────────────────────────────────────────────────

function Test-EmHasWriteAccess {
    # The fetched permission decides. The association is only a fallback, because it
    # depends on who asks: a token outside the org sees a private org member as
    # COLLABORATOR or CONTRIBUTOR, and COLLABORATOR can mean read-only.
    param([string]$Login, [string]$Association, [hashtable]$WriteAccess)
    if ($Login -and $null -ne $WriteAccess -and $WriteAccess.ContainsKey($Login)) { return [bool]$WriteAccess[$Login] }
    if ($script:EmInternalAssociations -contains $Association) { return $true }
    return ($Association -eq 'MEMBER')
}

function Get-EmFormField {
    # The answer under an issue-form "### <Heading>", or $null when absent or blank.
    # A line scan rather than a regex: anyone can write an issue body, and a pattern here
    # backtracks badly on long runs of spaces.
    param([string]$Body, [string]$Heading)
    if ([string]::IsNullOrEmpty($Body)) { return $null }
    $answer = $null
    foreach ($line in (Remove-EmHtmlComments $Body).Split("`n")) {
        if ($line.StartsWith('### ')) {
            if ($null -ne $answer) { break }
            if ($line.Substring(4).Trim() -eq $Heading) { $answer = [System.Text.StringBuilder]::new() }
        } elseif ($null -ne $answer) {
            [void]$answer.Append($line).Append("`n")
        }
    }
    if ($null -eq $answer) { return $null }
    $v = $answer.ToString().Trim()
    if ($v -eq '' -or $v -eq '_No response_') { return $null }
    return $v
}

function Get-EmCitedReleaseVersion {
    # The released Reactor version an issue says it reproduces on, or $null.
    # Only versions that are real release tags count, so another package's
    # "1.2.3-preview.4" cannot turn an issue into an escaped defect.
    param([string]$Body, [string[]]$ReleaseVersions)
    if ($null -eq $ReleaseVersions -or $ReleaseVersions.Count -eq 0) { return $null }
    $field = Get-EmFormField $Body 'Reactor version / commit'
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($null -ne $field) {
        foreach ($m in [regex]::Matches($field, '(?<![\w.])v?(\d+\.\d+\.\d+(?:-preview\.\d+)?)(?![\w.])')) { $candidates.Add($m.Groups[1].Value) }
    } elseif (-not [string]::IsNullOrEmpty($Body)) {
        # Free-form issue: only trust a version explicitly tied to Reactor.
        foreach ($m in [regex]::Matches((Remove-EmHtmlComments $Body), '(?i)\b(?:Microsoft\.UI\.Reactor|Reactor)\b[^\r\n\d]{0,20}v?(\d+\.\d+\.\d+(?:-preview\.\d+)?)(?![\w.])')) { $candidates.Add($m.Groups[1].Value) }
    }
    foreach ($c in $candidates) {
        if ($ReleaseVersions -contains $c) { return $c }
    }
    return $null
}

function Test-EmIssueHasLabel {
    param($Issue, [string]$Label)
    foreach ($l in @($Issue.Labels)) { if ($l -ieq $Label) { return $true } }
    return $false
}

function Test-EmIssueDiscarded {
    # Closed as a duplicate or "not planned", or labeled duplicate/wontfix/invalid:
    # not a real defect.
    param($Issue)
    if ($Issue.StateReason -in @('NOT_PLANNED', 'DUPLICATE')) { return $true }
    foreach ($l in @('duplicate', 'wontfix', 'invalid')) { if (Test-EmIssueHasLabel $Issue $l) { return $true } }
    return $false
}

function Test-EmIsBug {
    param($Issue)
    return ((Test-EmIssueHasLabel $Issue 'bug') -and -not $Issue.AuthorIsBot -and -not (Test-EmIssueDiscarded $Issue))
}

# ── Change-failure matching ──────────────────────────────────────────────────

function Get-EmReferenceRegex {
    # "#N", "owner/repo#N" (this repo only) and this repo's pull/issue URLs, but not
    # "other/repo#N", HTML entities like "&#124;", or anchors like "page#123".
    param([string]$Repo)
    $parts = [System.Collections.Generic.List[string]]::new()
    $parts.Add('(?<![\w/.\-#&])#(?<n>\d+)')
    if (-not [string]::IsNullOrEmpty($Repo)) {
        $r = [regex]::Escape($Repo)
        $parts.Add("(?<![\w.\-/])$r#(?<n>\d+)")
        $parts.Add("(?:https?://)?(?:www\.)?github\.com/$r/(?:pull|issues)/(?<n>\d+)")
    }
    return [regex]::new('(?:' + ($parts -join '|') + ')(?!\d)', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
}

function Resolve-EmMarkdownLinks {
    # "[#100](https://github.com/other/repo/pull/100)" is about the other repo's PR, so a
    # link counts as its destination and not as its label.
    param([string]$Text)
    return ($Text -replace '\[[^\]\r\n]{0,200}\]\((https?://[^)\s]{1,500})\)', '$1')
}

function Get-EmReferencedNumbers {
    param([string]$Text, [regex]$Regex)
    $set = [System.Collections.Generic.HashSet[int]]::new()
    if ([string]::IsNullOrEmpty($Text)) { return , $set }
    foreach ($m in $Regex.Matches((Resolve-EmMarkdownLinks $Text))) {
        $n = 0
        if ([int]::TryParse($m.Groups['n'].Value, [ref]$n)) { [void]$set.Add($n) }
    }
    return , $set
}

function Get-EmFailureLineRefs {
    # number -> the first line that attributes a failure to it, e.g. "fixes the perf
    # regression from #N". A reference elsewhere on a line that merely contains a
    # failure word ("#N's bumps reverted locally", "regression coverage (#N)") does
    # not count.
    param([string]$Text, [regex]$Regex)
    $map = @{}
    if ([string]::IsNullOrEmpty($Text)) { return $map }
    foreach ($line in ($Text -split "`r?`n")) {
        if ($line -notmatch $script:EmFailureKeywordPattern) { continue }
        $resolved = Resolve-EmMarkdownLinks $line
        foreach ($m in $Regex.Matches($resolved)) {
            $n = 0
            if (-not [int]::TryParse($m.Groups['n'].Value, [ref]$n) -or $map.ContainsKey($n)) { continue }
            $from = [math]::Max(0, $m.Index - 80)
            if ($resolved.Substring($from, $m.Index - $from) -notmatch $script:EmFailurePrefixPattern) { continue }
            $t = $line.Trim()
            if ($t.Length -gt 160) { $t = $t.Substring(0, 157) + '...' }
            $map[$n] = $t
        }
    }
    return $map
}

function Get-EmShaTokens {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return , @() }
    return , @([regex]::Matches($Text, '\b[0-9a-f]{7,40}\b') | ForEach-Object { $_.Value.ToLowerInvariant() })
}

function Remove-EmHtmlComments {
    # Template instructions live in HTML comments and contain example references.
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    $sb = [System.Text.StringBuilder]::new()
    $at = 0
    while ($true) {
        $open = $Text.IndexOf('<!--', $at, [StringComparison]::Ordinal)
        $close = if ($open -ge 0) { $Text.IndexOf('-->', $open, [StringComparison]::Ordinal) } else { -1 }
        if ($close -lt 0) { return $sb.Append($Text, $at, $Text.Length - $at).ToString() }
        [void]$sb.Append($Text, $at, $open - $at)
        $at = $close + 3
    }
}

$script:EmCauseToken = '\[[^\]]{1,200}\]\([^)\s]{1,300}\)|(?:[\w.\-]{1,100}/[\w.\-]{1,100})?#\d{1,9}|https?://(?:www\.)?github\.com/[^\s,)]{1,200}|\b[0-9a-f]{7,40}\b'

function New-EmCauseAnswer {
    param([string]$Kind, [string]$Refs = '')
    [pscustomobject]@{ Kind = $Kind; Refs = $Refs }
}

function Get-EmCauseAnswer {
    <#
      What a PR or issue says after "Regressed by", on a line of its own (optionally a
      list item, bold, in backticks, or with a colon).
        cause           one or more PR references or commit SHAs, in Refs
        not-regression  "not a regression", "n/a", "none", "no"
        unknown         "unknown", "not sure"
        unreadable      anything else
        none            there is no such line
      Only the references right after "Regressed by" count: "#100, found with #30" names #100.
    #>
    param([string]$Text)
    $refs = [System.Collections.Generic.List[string]]::new()
    $kinds = @{}
    foreach ($line in ([string]$Text).Split("`n")) {
        $t = $line.Replace('*', '').Replace('`', '').Trim()
        if ($t.StartsWith('- ')) { $t = $t.Substring(2).TrimStart() }
        if (-not $t.StartsWith('Regressed by', [StringComparison]::OrdinalIgnoreCase)) { continue }
        $rest = $t.Substring(12)
        if ($rest -match '^\w') { continue }
        $rest = $rest.TrimStart(' ', "`t", ':')
        if ($rest.Length -gt 500) { $rest = $rest.Substring(0, 500) }
        if ($rest -match '^(?:not a regression|n/?a|none|no)\b') { $kinds['not-regression'] = $true; continue }
        if ($rest -match '^(?:unknown|not sure|unclear)\b') { $kinds['unknown'] = $true; continue }
        # The template's list of choices pasted as is, not an answer.
        if ($rest -match 'regressed by') { $kinds['unreadable'] = $true; continue }
        $before = $refs.Count
        while ($rest -match "^(?:[\s,&]|and\s)*(?:(?:PRs?|pull\s+requests?|commits?)\s+)?(?<t>$script:EmCauseToken)") {
            $refs.Add($Matches['t'])
            $rest = $rest.Substring($Matches[0].Length)
        }
        if ($refs.Count -eq $before) { $kinds['unreadable'] = $true }
    }
    if ($refs.Count) { return New-EmCauseAnswer 'cause' ($refs -join ' ') }
    foreach ($k in 'not-regression', 'unknown', 'unreadable') { if ($kinds.ContainsKey($k)) { return New-EmCauseAnswer $k } }
    return New-EmCauseAnswer 'none'
}

function Get-EmIssueCauseAnswer {
    # The bug form's "Regressed by" field, else a "Regressed by" line in the text. The
    # field is free text, so references anywhere in it count.
    param([string]$Body, [string]$Text, [regex]$Regex)
    $field = Get-EmFormField $Body 'Regressed by'
    if ($null -eq $field) { return Get-EmCauseAnswer $Text }
    if ($field -match '^(?:not a regression|n/?a|none|no)\b') { return New-EmCauseAnswer 'not-regression' }
    if ((Get-EmReferencedNumbers $field $Regex).Count -or (Get-EmShaTokens $field).Count) { return New-EmCauseAnswer 'cause' $field }
    return New-EmCauseAnswer 'unknown'
}

function Find-EmChangeFailures {
    <#
      One evidence record per (failed PR, source) for the cohort PRs.
        revert      a later merged PR titled "Revert..." that names P (number or SHA)
        regression  a later merged PR with a "Regressed by #P" line (label or not), or
                    an issue labeled `regression` that names P after "Regressed by", or in
                    failure wording when it has no such answer
        heuristic   a later merged PR or bug with a line that attributes a failure to P, or
                    an unlabeled bug that names P after "Regressed by"
      A source's own "Regressed by" answer wins over its prose, so a source that says "not
      a regression" or names another PR is never a heuristic match.

      InTime says whether the source appeared (a PR merged, an issue was filed) within
      EmObservationDays of P merging. Only those count in the rate, so every PR gets the
      same time to fail. Later confirmed sources are still returned; later guesses are not.
      Bot-authored sources are ignored: Dependabot bodies quote upstream release notes.
    #>
    param([object[]]$CohortPrs, [object[]]$AllPrs, [object[]]$Issues, [string]$Repo, [datetime]$AsOf)

    $regex = Get-EmReferenceRegex $Repo
    $byNumber = @{}    # number -> entries that name it
    $withSha = [System.Collections.Generic.List[object]]::new()
    $add = {
        param([string]$Type, $Item, $FoundAt, [string]$Signal, [string]$Refs, [string]$Line)
        $entry = [pscustomobject]@{
            Type = $Type; Number = $Item.Number; FoundAt = $FoundAt; Signal = $Signal; Line = $Line
            Rank = $(if ($Signal -eq 'heuristic') { 1 } else { 0 }); Shas = (Get-EmShaTokens $Refs)
        }
        foreach ($n in (Get-EmReferencedNumbers $Refs $regex)) {
            if (-not $byNumber.ContainsKey($n)) { $byNumber[$n] = [System.Collections.Generic.List[object]]::new() }
            $byNumber[$n].Add($entry)
        }
        if ($entry.Shas.Count) { $withSha.Add($entry) }
    }
    $addProse = {
        param([string]$Type, $Item, $FoundAt, [string]$Signal, [string]$Text)
        $refs = Get-EmFailureLineRefs $Text $regex
        foreach ($n in $refs.Keys) { & $add $Type $Item $FoundAt $Signal "#$n" $refs[$n] }
    }

    foreach ($s in @($AllPrs)) {
        if ($null -eq $s.MergedAt -or $s.AuthorIsBot -or $s.MergedAt -gt $AsOf) { continue }
        $text = "$($s.Title)`n$(Remove-EmHtmlComments $s.Body)"
        $answer = Get-EmCauseAnswer $text
        if ($s.Title -match '^\s*Revert\b') {
            # The lines about the revert, so that other PRs the body mentions are not blamed.
            $refs = @($text.Split("`n") | Where-Object { $_ -match '\brevert' }) -join "`n"
            if (-not (Get-EmReferencedNumbers $refs $regex).Count -and -not (Get-EmShaTokens $refs).Count) { $refs = $text }
            & $add 'pr' $s $s.MergedAt 'revert' $refs $s.Title
        }
        if ($answer.Kind -eq 'cause') { & $add 'pr' $s $s.MergedAt 'regression' $answer.Refs $s.Title }
        elseif ($answer.Kind -ne 'not-regression') { & $addProse 'pr' $s $s.MergedAt 'heuristic' $text }
    }
    foreach ($i in @($Issues)) {
        if ($i.AuthorIsBot -or $null -eq $i.CreatedAt -or $i.CreatedAt -gt $AsOf -or (Test-EmIssueDiscarded $i)) { continue }
        $labeled = Test-EmIssueHasLabel $i 'regression'
        if (-not $labeled -and -not (Test-EmIsBug $i)) { continue }
        $text = "$($i.Title)`n$(Remove-EmHtmlComments $i.Body)"
        # Without the label, "Regressed by" is the reporter's guess.
        $signal = if ($labeled) { 'regression' } else { 'heuristic' }
        $answer = Get-EmIssueCauseAnswer $i.Body $text $regex
        if ($answer.Kind -eq 'cause') { & $add 'issue' $i $i.CreatedAt $signal $answer.Refs $i.Title }
        elseif ($answer.Kind -ne 'not-regression') { & $addProse 'issue' $i $i.CreatedAt $signal $text }
    }

    $evidence = [System.Collections.Generic.List[object]]::new()
    foreach ($p in @($CohortPrs | Where-Object { $null -ne $_ })) {
        $hits = [System.Collections.Generic.List[object]]::new()
        if ($byNumber.ContainsKey($p.Number)) { $hits.AddRange($byNumber[$p.Number]) }
        $oid = ([string]$p.MergeCommitOid).ToLowerInvariant()
        if ($oid.Length -ge 7) {
            foreach ($entry in $withSha) {
                if (@($entry.Shas | Where-Object { $oid.StartsWith($_) }).Count) { $hits.Add($entry) }
            }
        }
        $deadline = $p.MergedAt.AddDays($script:EmObservationDays)
        $seen = @{}
        foreach ($h in ($hits | Sort-Object Rank, Type, Number)) {
            $key = "$($h.Type)|$($h.Number)"
            if ($seen.ContainsKey($key) -or $h.Number -eq $p.Number -or $h.FoundAt -le $p.MergedAt) { continue }
            $inTime = $h.FoundAt -le $deadline
            if (-not $inTime -and $h.Signal -eq 'heuristic') { continue }
            $seen[$key] = $true
            $evidence.Add([pscustomobject]@{
                    Pr = $p.Number; PrTitle = $p.Title; Signal = $h.Signal; InTime = $inTime
                    SourceType = $h.Type; Source = $h.Number; Snippet = $h.Line
                })
        }
    }
    return , $evidence.ToArray()
}

function Get-EmFixesWithoutCause {
    # PRs in the list that close a bug but give no readable "Regressed by" answer, or that
    # have such a line which cannot be read. These are where a regression can go missing.
    param([object[]]$Prs, [object[]]$Issues)
    $bugs = @{}
    foreach ($i in @($Issues)) { if (Test-EmIsBug $i) { $bugs[$i.Number] = $true } }
    return , @($Prs | Where-Object {
            $kind = (Get-EmCauseAnswer (Remove-EmHtmlComments $_.Body)).Kind
            $_.Title -notmatch '^\s*Revert\b' -and ($kind -eq 'unreadable' -or
                ($kind -eq 'none' -and @($_.ClosingIssues | Where-Object { $bugs.ContainsKey($_) }).Count))
        } | ForEach-Object { $_.Number } | Sort-Object)
}

# ── Release assignment ───────────────────────────────────────────────────────

function Get-EmReleaseIndex {
    # oid -> the first release (by PublishedAt) whose commit range contains it.
    param([object[]]$Releases)
    $index = @{}
    foreach ($r in @($Releases | Sort-Object PublishedAt)) {
        foreach ($c in $r.Commits) {
            if (-not $index.ContainsKey($c)) { $index[$c] = $r }
        }
    }
    return $index
}

# ── CI episodes ──────────────────────────────────────────────────────────────

function Get-EmRedEpisodes {
    <#
      Completed runs on one branch -> red episodes. An episode runs from the start of the
      first failing run after a green one to the start of the next green run. Both ends
      are starts because runs overlap, which makes completion times out of order, and
      because GitHub changes a run's updated_at again about 90 days after it ran.
      Cancelled and skipped runs say nothing about the branch and are ignored. An episode
      still open has End = $null.
    #>
    param([object[]]$Runs)
    $episodes = [System.Collections.Generic.List[object]]::new()
    $open = $null
    foreach ($run in @($Runs | Where-Object { $_.Conclusion -in $script:EmCountedConclusions } | Sort-Object StartedAt)) {
        if ($run.Conclusion -eq 'success') {
            if ($null -ne $open) {
                $open.End = $run.StartedAt
                $episodes.Add($open)
                $open = $null
            }
        } else {
            if ($null -eq $open) { $open = [pscustomobject]@{ Start = $run.StartedAt; End = $null; FailedRuns = 0 } }
            $open.FailedRuns++
        }
    }
    if ($null -ne $open) { $episodes.Add($open) }
    return , $episodes.ToArray()
}

function Get-EmRedHours {
    # Hours of red overlapping the window. An open episode runs to the window end.
    param([object[]]$Episodes, $Window)
    $total = 0.0
    foreach ($e in @($Episodes)) {
        $s = if ($e.Start -gt $Window.Start) { $e.Start } else { $Window.Start }
        $eEnd = if ($null -eq $e.End) { $Window.End } else { $e.End }
        $f = if ($eEnd -lt $Window.End) { $eEnd } else { $Window.End }
        if ($f -gt $s) { $total += ($f - $s).TotalHours }
    }
    return $total
}

# ── Metric building blocks ───────────────────────────────────────────────────

function Get-EmRate {
    # Count normalized to a per-PerDays rate, so an 84-day baseline compares with a
    # 28-day window.
    param([int]$Count, [int]$WindowDays, [int]$PerDays)
    if ($WindowDays -le 0) { return $null }
    return $Count * $PerDays / [double]$WindowDays
}

function Get-EmRatio {
    param([int]$Numerator, [int]$Denominator)
    if ($Denominator -le 0) { return $null }
    return 100.0 * $Numerator / $Denominator
}

function Test-EmMergedToMain {
    # A stacked PR merged into another branch reaches main inside its parent PR.
    param($Pr)
    return ($null -ne $Pr.MergedAt -and $Pr.BaseRefName -eq 'main')
}

function Get-EmFlowPrs {
    # Non-bot PRs merged into main in the window.
    param([object[]]$Prs, $Window)
    # Leading comma: an empty result must stay an empty array, not unroll to $null.
    return , @($Prs | Where-Object { $null -ne $_ -and -not $_.AuthorIsBot -and (Test-EmMergedToMain $_) -and (Test-EmInWindow $_.MergedAt $Window) })
}

function Get-EmEscapedDefects {
    # Bugs filed in the window that either cite a released version or come from a
    # reporter without write access.
    param([object[]]$Issues, $Window, [string[]]$ReleaseVersions, [hashtable]$WriteAccess)
    $out = [System.Collections.Generic.List[object]]::new()
    foreach ($i in @($Issues)) {
        if (-not (Test-EmIsBug $i) -or -not (Test-EmInWindow $i.CreatedAt $Window)) { continue }
        $version = Get-EmCitedReleaseVersion -Body $i.Body -ReleaseVersions $ReleaseVersions
        $external = -not (Test-EmHasWriteAccess -Login $i.Author -Association $i.AuthorAssociation -WriteAccess $WriteAccess)
        if ($null -eq $version -and -not $external) { continue }
        $out.Add([pscustomobject]@{
                Number = $i.Number; Title = $i.Title; Author = $i.Author
                Version = $version; External = $external
                Accessibility = (Test-EmIssueHasLabel $i 'accessibility'); Performance = (Test-EmIssueHasLabel $i 'performance')
            })
    }
    return , $out.ToArray()
}

function Get-EmFixTimes {
    # Bugs closed by a non-bot PR merged in the window: hours from the issue being
    # filed to the earliest closing PR merging.
    param([object[]]$Prs, [object[]]$Issues, $Window)
    $bugs = @{}
    foreach ($i in @($Issues)) { if (Test-EmIsBug $i) { $bugs[$i.Number] = $i } }
    $best = @{}
    foreach ($p in @($Prs)) {
        if ($p.AuthorIsBot -or -not (Test-EmMergedToMain $p)) { continue }
        foreach ($n in $p.ClosingIssues) {
            if (-not $bugs.ContainsKey($n)) { continue }
            if (-not $best.ContainsKey($n) -or $p.MergedAt -lt $best[$n]) { $best[$n] = $p.MergedAt }
        }
    }
    $hours = [System.Collections.Generic.List[double]]::new()
    foreach ($n in $best.Keys) {
        if (-not (Test-EmInWindow $best[$n] $Window)) { continue }
        $h = Get-EmHours $bugs[$n].CreatedAt $best[$n]
        if ($h -ge 0) { $hours.Add($h) }
    }
    return , $hours.ToArray()
}

function Get-EmExternalReviewLatency {
    # PRs by authors without write access, created in the window: hours to the first
    # review or comment by someone else who has write access. PRs still open at AsOf with
    # no such response are returned as Waiting.
    param([object[]]$Prs, $Window, [hashtable]$WriteAccess, [datetime]$AsOf)
    $hours = [System.Collections.Generic.List[double]]::new()
    $waiting = [System.Collections.Generic.List[object]]::new()
    foreach ($p in @($Prs)) {
        if ($p.AuthorIsBot -or -not (Test-EmInWindow $p.CreatedAt $Window)) { continue }
        if (Test-EmHasWriteAccess -Login $p.Author -Association $p.AuthorAssociation -WriteAccess $WriteAccess) { continue }
        $first = $null
        foreach ($a in (@($p.Reviews) + @($p.Comments))) {
            if ($null -eq $a.At -or $a.At -gt $AsOf -or $a.Author -eq $p.Author -or (Test-EmBotLogin $a.Author '')) { continue }
            if (-not (Test-EmHasWriteAccess -Login $a.Author -Association $a.AuthorAssociation -WriteAccess $WriteAccess)) { continue }
            if ($null -eq $first -or $a.At -lt $first) { $first = $a.At }
        }
        if ($null -ne $first) {
            $hours.Add((Get-EmHours $p.CreatedAt $first))
        } elseif (($null -eq $p.MergedAt -or $p.MergedAt -gt $AsOf) -and ($null -eq $p.ClosedAt -or $p.ClosedAt -gt $AsOf)) {
            $waiting.Add([pscustomobject]@{ Number = $p.Number; Author = $p.Author; WaitingHours = (Get-EmHours $p.CreatedAt $AsOf) })
        }
    }
    return [pscustomobject]@{ Hours = $hours.ToArray(); Waiting = $waiting.ToArray() }
}

function Get-EmEpisodeStats {
    param([object[]]$Runs, $Window)
    $episodes = Get-EmRedEpisodes -Runs @($Runs | Where-Object { $_.StartedAt -lt $Window.End })
    $restored = @($episodes | Where-Object { $null -ne $_.End -and (Test-EmInWindow $_.End $Window) } | ForEach-Object { ($_.End - $_.Start).TotalHours })
    $runsIn = @($Runs | Where-Object { (Test-EmInWindow $_.StartedAt $Window) -and $_.Conclusion -in $script:EmCountedConclusions })
    $windowHours = ($Window.End - $Window.Start).TotalHours
    return [pscustomobject]@{
        Runs          = $runsIn.Count
        Failed        = @($runsIn | Where-Object { $_.Conclusion -ne 'success' }).Count
        RedPct        = if ($windowHours -gt 0) { 100.0 * (Get-EmRedHours $episodes $Window) / $windowHours } else { $null }
        RestoreHours  = $restored
    }
}

function Get-EmTagToPublished {
    # Hours from pushing a release tag (its first release.yml run) to publishing the
    # GitHub release. That happens after the Azure DevOps build has signed and pushed
    # the packages, so a failed or retried publish shows up here as extra hours.
    param([object[]]$Releases, [object[]]$ReleaseRuns)
    $hours = [System.Collections.Generic.List[double]]::new()
    foreach ($r in @($Releases)) {
        $pushed = @($ReleaseRuns | Where-Object { $_.HeadBranch -eq $r.Tag } | Sort-Object CreatedAt | Select-Object -First 1)
        if ($pushed.Count -and $r.PublishedAt -ge $pushed[0].CreatedAt) { $hours.Add((Get-EmHours $pushed[0].CreatedAt $r.PublishedAt)) }
    }
    return , $hours.ToArray()
}

function Get-EmWindowStats {
    # Every windowed figure for one (window, cohort) pair.
    param($Raw, $Window, $Cohort, [hashtable]$ReleaseIndex, [string[]]$ReleaseVersions, [datetime]$AsOf)

    $flow = Get-EmFlowPrs -Prs $Raw.PullRequests -Window $Window
    $bots = @($Raw.PullRequests | Where-Object { $_.AuthorIsBot -and (Test-EmMergedToMain $_) -and (Test-EmInWindow $_.MergedAt $Window) })

    $commitToMerge = @($flow | Where-Object { $null -ne $_.FirstCommitAt } | ForEach-Object { [math]::Max(0.0, (Get-EmHours $_.FirstCommitAt $_.MergedAt)) })
    $openToMerge = @($flow | ForEach-Object { Get-EmHours $_.CreatedAt $_.MergedAt })
    $mergeToRelease = @(foreach ($p in $flow) {
            if ($ReleaseIndex.ContainsKey($p.MergeCommitOid) -and $ReleaseIndex[$p.MergeCommitOid].PublishedAt -le $AsOf) {
                [math]::Max(0.0, (Get-EmHours $p.MergedAt $ReleaseIndex[$p.MergeCommitOid].PublishedAt))
            }
        })

    $releases = @($Raw.Releases | Where-Object { Test-EmInWindow $_.PublishedAt $Window })
    $ordered = @($Raw.Releases | Where-Object { $_.PublishedAt -lt $Window.End } | Sort-Object PublishedAt)
    $gaps = @(for ($k = 1; $k -lt $ordered.Count; $k++) {
            if (Test-EmInWindow $ordered[$k].PublishedAt $Window) { ($ordered[$k].PublishedAt - $ordered[$k - 1].PublishedAt).TotalDays }
        })

    $cohortPrs = Get-EmFlowPrs -Prs $Raw.PullRequests -Window $Cohort
    $failures = Find-EmChangeFailures -CohortPrs $cohortPrs -AllPrs $Raw.PullRequests -Issues $Raw.Issues -Repo $Raw.Repo -AsOf $AsOf
    $counted = @($failures | Where-Object { $_.InTime })
    $failedPrs = @($counted | ForEach-Object { $_.Pr } | Sort-Object -Unique)
    $confirmedPrs = @($counted | Where-Object { $_.Signal -ne 'heuristic' } | ForEach-Object { $_.Pr } | Sort-Object -Unique)

    $rounds = @($flow | ForEach-Object { @($_.Reviews | Where-Object { $_.Author -match $script:EmCopilotReviewerPattern -and $_.At -le $AsOf }).Count })
    $commits = @($flow | ForEach-Object { $_.CommitCount })

    $ci = Get-EmEpisodeStats -Runs $Raw.CiRuns -Window $Window
    $rel = Get-EmEpisodeStats -Runs $Raw.ReleaseRuns -Window $Window

    $flaky = @($Raw.Issues | Where-Object { (Test-EmIssueHasLabel $_ 'flaky-test') -and (Test-EmInWindow $_.CreatedAt $Window) })
    $bugsFiled = @($Raw.Issues | Where-Object { (Test-EmIsBug $_) -and (Test-EmInWindow $_.CreatedAt $Window) })
    $escaped = Get-EmEscapedDefects -Issues $Raw.Issues -Window $Window -ReleaseVersions $ReleaseVersions -WriteAccess $Raw.WriteAccess
    $fixHours = Get-EmFixTimes -Prs $Raw.PullRequests -Issues $Raw.Issues -Window $Window
    $review = Get-EmExternalReviewLatency -Prs $Raw.PullRequests -Window $Window -WriteAccess $Raw.WriteAccess -AsOf $AsOf

    return [pscustomobject]@{
        Days                       = $Window.Days
        FlowPrs                    = $flow.Count
        BotPrs                     = $bots.Count
        CommitToMergeMedian        = Get-EmMedian $commitToMerge
        CommitToMergeP90           = Get-EmP90 $commitToMerge
        OpenToMergeMedian          = Get-EmMedian $openToMerge
        MergeToReleaseMedian       = Get-EmMedian $mergeToRelease
        MergeToReleaseP90          = Get-EmP90 $mergeToRelease
        Releases                   = $releases.Count
        ReleaseGapMedianDays       = Get-EmMedian $gaps
        CohortPrs                  = $cohortPrs.Count
        FailedPrs                  = $failedPrs.Count
        ConfirmedFailedPrs         = $confirmedPrs.Count
        ChangeFailureRate          = Get-EmRatio $failedPrs.Count $cohortPrs.Count
        ChangeFailures             = $failures
        RegressionFixes            = @($flow | Where-Object { $_.Title -match '^\s*Revert\b' -or (Get-EmCauseAnswer (Remove-EmHtmlComments $_.Body)).Kind -eq 'cause' }).Count
        FixesWithoutCause          = (Get-EmFixesWithoutCause -Prs $flow -Issues $Raw.Issues)
        CopilotRoundsMedian        = Get-EmMedian $rounds
        CopilotRoundsP90           = Get-EmP90 $rounds
        CopilotRoundsOver3Pct      = Get-EmRatio @($rounds | Where-Object { $_ -gt 3 }).Count $flow.Count
        CommitsPerPrMedian         = Get-EmMedian $commits
        MainRedPct                 = $ci.RedPct
        MainRestoreMedianHours     = Get-EmMedian $ci.RestoreHours
        MainRestoreCount           = $ci.RestoreHours.Count
        MainCiRuns                 = $ci.Runs
        MainCiFailedRuns           = $ci.Failed
        MainCiFailurePct           = Get-EmRatio $ci.Failed $ci.Runs
        ReleaseRuns                = $rel.Runs
        ReleaseRunsFailed          = $rel.Failed
        TagToPublishedMedianHours  = Get-EmMedian (Get-EmTagToPublished -Releases $releases -ReleaseRuns $Raw.ReleaseRuns)
        FlakyIssues                = $flaky.Count
        BugsFiled                  = $bugsFiled.Count
        Escaped                    = $escaped.Count
        EscapedList                = $escaped
        EscapedAccessibility       = @($escaped | Where-Object { $_.Accessibility }).Count
        EscapedPerformance         = @($escaped | Where-Object { $_.Performance }).Count
        FixMedianHours             = Get-EmMedian $fixHours
        FixP90Hours                = Get-EmP90 $fixHours
        FixCount                   = $fixHours.Count
        ExternalReviewMedianHours  = Get-EmMedian $review.Hours
        ExternalReviewCount        = $review.Hours.Count
    }
}

function New-EmMetric {
    param([string]$Id, [string]$Group, [string]$Label, [string]$Unit, [string]$Better, $Current, $Baseline, [string]$Note = '', [switch]$Rate)
    [pscustomobject]@{
        Id = $Id; Group = $Group; Label = $Label; Unit = $Unit; Better = $Better
        Current = $Current; Baseline = $Baseline; Note = $Note; Rate = [bool]$Rate
    }
}

function Get-EngineeringMetrics {
    <#
      Normalized raw snapshot -> report model: windows, a flat metric list (current
      vs baseline), point-in-time figures, and the lists a human needs to audit them.
    #>
    param([Parameter(Mandatory)]$Raw, [int]$CurrentDays = 28, [int]$BaselineDays = 84)

    $w = New-EmWindows -AsOf $Raw.AsOf -CurrentDays $CurrentDays -BaselineDays $BaselineDays
    $asOf = $w.AsOf
    $releaseIndex = Get-EmReleaseIndex $Raw.Releases
    $versions = [string[]]@($Raw.Releases | Where-Object { $_.PublishedAt -le $asOf } | ForEach-Object { $_.Version })
    $c = Get-EmWindowStats -Raw $Raw -Window $w.Current -Cohort $w.CurrentCohort -ReleaseIndex $releaseIndex -ReleaseVersions $versions -AsOf $asOf
    $b = Get-EmWindowStats -Raw $Raw -Window $w.Baseline -Cohort $w.BaselineCohort -ReleaseIndex $releaseIndex -ReleaseVersions $versions -AsOf $asOf
    $rc = { param($n) Get-EmRate -Count $n -WindowDays $c.Days -PerDays $CurrentDays }
    $rb = { param($n) Get-EmRate -Count $n -WindowDays $b.Days -PerDays $CurrentDays }

    $m = @(
        New-EmMetric 'lead.commit_to_merge.p50' 'Lead time' 'First commit to merge (median)' 'hours' 'lower' $c.CommitToMergeMedian $b.CommitToMergeMedian
        New-EmMetric 'lead.commit_to_merge.p90' 'Lead time' 'First commit to merge (p90)' 'hours' 'lower' $c.CommitToMergeP90 $b.CommitToMergeP90
        New-EmMetric 'lead.open_to_merge.p50' 'Lead time' 'PR opened to merge (median)' 'hours' 'lower' $c.OpenToMergeMedian $b.OpenToMergeMedian
        New-EmMetric 'lead.merge_to_release.p50' 'Lead time' 'Merge to release (median)' 'hours' 'lower' $c.MergeToReleaseMedian $b.MergeToReleaseMedian 'released PRs only'
        New-EmMetric 'lead.merge_to_release.p90' 'Lead time' 'Merge to release (p90)' 'hours' 'lower' $c.MergeToReleaseP90 $b.MergeToReleaseP90 'released PRs only'
        New-EmMetric 'delivery.releases' 'Delivery' 'Releases published' 'count' 'higher' (& $rc $c.Releases) (& $rb $b.Releases) -Rate
        New-EmMetric 'delivery.release_gap.p50' 'Delivery' 'Days between releases (median)' 'days' 'lower' $c.ReleaseGapMedianDays $b.ReleaseGapMedianDays
        New-EmMetric 'delivery.tag_to_published.p50' 'Delivery' 'Release tag to published (median)' 'hours' 'lower' $c.TagToPublishedMedianHours $b.TagToPublishedMedianHours 'before preview.19 the GitHub release was automatic and did not wait for nuget.org'
        New-EmMetric 'stability.change_failure_rate' 'Stability' 'Change-failure rate' 'percent' 'lower' $c.ChangeFailureRate $b.ChangeFailureRate "$($c.FailedPrs)/$($c.CohortPrs) vs $($b.FailedPrs)/$($b.CohortPrs) PRs ($($c.ConfirmedFailedPrs) vs $($b.ConfirmedFailedPrs) confirmed), both windows shifted $($w.LagDays) d back so every PR had $($w.LagDays) d to fail"
        New-EmMetric 'stability.regression_fixes' 'Stability' 'Reverts and regression fixes merged' 'count' 'none' (& $rc $c.RegressionFixes) (& $rb $b.RegressionFixes) 'however old the cause, context only because PRs only recently started naming it' -Rate
        New-EmMetric 'stability.main_red' 'Stability' 'Main CI red time' 'percent' 'lower' $c.MainRedPct $b.MainRedPct
        New-EmMetric 'stability.main_restore.p50' 'Stability' 'Main CI time to restore (median)' 'hours' 'lower' $c.MainRestoreMedianHours $b.MainRestoreMedianHours "$($c.MainRestoreCount) vs $($b.MainRestoreCount) red episodes"
        New-EmMetric 'stability.main_failed_runs' 'Stability' 'Main CI runs failed' 'percent' 'lower' $c.MainCiFailurePct $b.MainCiFailurePct "$($c.MainCiFailedRuns)/$($c.MainCiRuns) vs $($b.MainCiFailedRuns)/$($b.MainCiRuns)"
        New-EmMetric 'stability.release_failed_runs' 'Stability' 'Release tag package checks failed' 'count' 'lower' (& $rc $c.ReleaseRunsFailed) (& $rb $b.ReleaseRunsFailed) "of $($c.ReleaseRuns) vs $($b.ReleaseRuns) runs, packaging only, publishing runs in Azure DevOps" -Rate
        New-EmMetric 'stability.flaky_issues' 'Stability' 'flaky-test issues opened' 'count' 'lower' (& $rc $c.FlakyIssues) (& $rb $b.FlakyIssues) -Rate
        New-EmMetric 'rework.copilot_rounds.p50' 'Rework' 'Copilot review rounds per PR (median)' 'count' 'lower' $c.CopilotRoundsMedian $b.CopilotRoundsMedian
        New-EmMetric 'rework.copilot_rounds.p90' 'Rework' 'Copilot review rounds per PR (p90)' 'count' 'lower' $c.CopilotRoundsP90 $b.CopilotRoundsP90
        New-EmMetric 'rework.copilot_rounds.over3' 'Rework' 'PRs needing more than 3 Copilot rounds' 'percent' 'lower' $c.CopilotRoundsOver3Pct $b.CopilotRoundsOver3Pct
        New-EmMetric 'rework.commits.p50' 'Rework' 'Commits per PR (median)' 'count' 'lower' $c.CommitsPerPrMedian $b.CommitsPerPrMedian
        New-EmMetric 'quality.bugs_filed' 'Quality' 'Bugs filed' 'count' 'none' (& $rc $c.BugsFiled) (& $rb $b.BugsFiled) 'context only, more filing can mean more testing' -Rate
        New-EmMetric 'quality.escaped' 'Quality' 'Escaped defects' 'count' 'lower' (& $rc $c.Escaped) (& $rb $b.Escaped) 'cites a release, or the reporter has no write access' -Rate
        New-EmMetric 'quality.escaped.accessibility' 'Quality' 'Escaped accessibility defects' 'count' 'lower' (& $rc $c.EscapedAccessibility) (& $rb $b.EscapedAccessibility) -Rate
        New-EmMetric 'quality.escaped.performance' 'Quality' 'Escaped performance defects' 'count' 'lower' (& $rc $c.EscapedPerformance) (& $rb $b.EscapedPerformance) -Rate
        New-EmMetric 'quality.bug_to_fix.p50' 'Quality' 'Bug filed to fix merged (median)' 'hours' 'lower' $c.FixMedianHours $b.FixMedianHours "$($c.FixCount) vs $($b.FixCount) bugs fixed"
        New-EmMetric 'quality.bug_to_fix.p90' 'Quality' 'Bug filed to fix merged (p90)' 'hours' 'lower' $c.FixP90Hours $b.FixP90Hours
        New-EmMetric 'review.external_first_response.p50' 'Review' 'External PR to first maintainer response (median)' 'hours' 'lower' $c.ExternalReviewMedianHours $b.ExternalReviewMedianHours "$($c.ExternalReviewCount) vs $($b.ExternalReviewCount) PRs"
    )

    # Point-in-time figures.
    $openBugAges = @($Raw.Issues | Where-Object {
            (Test-EmIsBug $_) -and $_.CreatedAt -le $asOf -and ($null -eq $_.ClosedAt -or $_.ClosedAt -gt $asOf)
        } | ForEach-Object { ($asOf - $_.CreatedAt).TotalDays })
    $lastRelease = @($Raw.Releases | Where-Object { $_.PublishedAt -le $asOf } | Sort-Object PublishedAt | Select-Object -Last 1)
    # Only PRs merged since the oldest fetched release can be attributed; older ones
    # are outside the snapshot.
    $firstRelease = @($Raw.Releases | Sort-Object PublishedAt | Select-Object -First 1)
    $unshippedAges = @($Raw.PullRequests | Where-Object {
            -not $_.AuthorIsBot -and (Test-EmMergedToMain $_) -and $_.MergedAt -le $asOf -and
            ($firstRelease.Count -eq 0 -or $_.MergedAt -gt $firstRelease[0].PublishedAt) -and
            -not ($releaseIndex.ContainsKey($_.MergeCommitOid) -and $releaseIndex[$_.MergeCommitOid].PublishedAt -le $asOf)
        } | ForEach-Object { ($asOf - $_.MergedAt).TotalDays })
    $all = New-EmWindow ([datetime]::MinValue) $asOf 0
    $waiting = @((Get-EmExternalReviewLatency -Prs $Raw.PullRequests -Window $all -WriteAccess $Raw.WriteAccess -AsOf $asOf).Waiting | Sort-Object WaitingHours -Descending)
    $max = { param($xs) if (@($xs).Count) { (@($xs) | Measure-Object -Maximum).Maximum } else { $null } }

    $snapshot = [pscustomobject]@{
        OpenBugs                 = $openBugAges.Count
        OpenBugMedianAgeDays     = Get-EmMedian $openBugAges
        OldestOpenBugDays        = & $max $openBugAges
        LastRelease              = if ($lastRelease.Count) { $lastRelease[0].Tag } else { $null }
        DaysSinceLastRelease     = if ($lastRelease.Count) { ($asOf - $lastRelease[0].PublishedAt).TotalDays } else { $null }
        UnreleasedPrs            = $unshippedAges.Count
        OldestUnreleasedDays     = & $max $unshippedAges
        ExternalPrsWaitingOver7d = @($waiting | Where-Object { $_.WaitingHours -gt 168 }).Count
        CurrentFlowPrs           = $c.FlowPrs
        CurrentBotPrs            = $c.BotPrs
        BaselineFlowPrs          = $b.FlowPrs
        BaselineBotPrs           = $b.BotPrs
    }

    return [pscustomobject]@{
        SchemaVersion = $script:EmSchemaVersion
        Repo          = $Raw.Repo
        AsOf          = $asOf
        Windows       = $w
        Metrics       = $m
        Snapshot      = $snapshot
        Details       = [pscustomobject]@{
            ChangeFailures         = $c.ChangeFailures
            BaselineChangeFailures = $b.ChangeFailures
            EscapedDefects         = $c.EscapedList
            FixesWithoutCause      = $c.FixesWithoutCause
            ExternalPrsWaiting     = $waiting
        }
        Notes         = $Raw.Notes
    }
}

# ── Rendering ────────────────────────────────────────────────────────────────

function Format-EmNumber {
    param([double]$Value, [string]$Format)
    return [string]::Format($script:EmInv, "{0:$Format}", $Value)
}

function Format-EmValue {
    param($Value, [string]$Unit)
    if ($null -eq $Value) { return 'n/a' }
    $v = [double]$Value
    switch ($Unit) {
        'hours' {
            if ([math]::Abs($v) -lt 48) { return "$(Format-EmNumber $v '0.0') h" }
            return "$(Format-EmNumber ($v / 24) '0.0') d"
        }
        'days' { return "$(Format-EmNumber $v '0.0') d" }
        'percent' { return "$(Format-EmNumber $v '0.0')%" }
        default {
            if ($v -eq [math]::Floor($v)) { return (Format-EmNumber $v '0') }
            return (Format-EmNumber $v '0.0#')
        }
    }
}

function Get-EmDelta {
    # Direction-aware comparison of current vs baseline: improved / worse / flat
    # (inside the noise band, or a metric with no better direction) / na.
    param($Current, $Baseline, [string]$Better, [double]$NoisePct = $script:EmDeltaNoisePct)
    if ($null -eq $Current -or $null -eq $Baseline) { return [pscustomobject]@{ Status = 'na'; Pct = $null } }
    $cv = [double]$Current; $bv = [double]$Baseline
    $pct = $null
    if ($bv -eq 0) {
        if ($cv -eq 0) { return [pscustomobject]@{ Status = 'flat'; Pct = 0.0 } }
    } else {
        $exact = 100.0 * ($cv - $bv) / [math]::Abs($bv)
        $pct = [math]::Round($exact, 1)
        if ([math]::Abs($exact) -lt $NoisePct) { return [pscustomobject]@{ Status = 'flat'; Pct = $pct } }
    }
    if ($Better -eq 'none') { return [pscustomobject]@{ Status = 'flat'; Pct = $pct } }
    $good = if ($Better -eq 'lower') { $cv -lt $bv } else { $cv -gt $bv }
    return [pscustomobject]@{ Status = $(if ($good) { 'improved' } else { 'worse' }); Pct = $pct }
}

function Format-EmDeltaCell {
    param($Delta)
    if ($Delta.Status -eq 'na') { return 'n/a' }
    $glyph = switch ($Delta.Status) { 'improved' { '🟢' } 'worse' { '🔴' } default { '⚪' } }
    if ($null -eq $Delta.Pct) { return "$glyph new" }
    $sign = if ($Delta.Pct -gt 0) { '+' } else { '' }
    return "$glyph $sign$(Format-EmNumber $Delta.Pct '0.0')%"
}

function ConvertTo-EmMarkdownCell {
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    # & first, so an encoded "&#64;name" in a title cannot turn into a live mention.
    return ($Text -replace '&', '&amp;' -replace '\|', '&#124;' -replace '[\r\n]+', ' ' -replace '<', '&lt;' -replace '>', '&gt;' -replace '\[', '&#91;')
}

function Format-EngineeringMetricsReport {
    param([Parameter(Mandatory)]$Model, [string]$RunUrl = '')
    $w = $Model.Windows
    $day = { param($d) $d.ToString('yyyy-MM-dd', $script:EmInv) }
    $repoUrl = "https://github.com/$($Model.Repo)"
    $s = $Model.Snapshot
    $lines = [System.Collections.Generic.List[string]]::new()

    $lines.Add('# Engineering outcome metrics')
    $lines.Add('')
    $lines.Add("As of **$(& $day $w.AsOf)**. Current window $(& $day $w.Current.Start) to $(& $day $w.Current.End) ($($w.Current.Days) d), baseline $(& $day $w.Baseline.Start) to $(& $day $w.Baseline.End) ($($w.Baseline.Days) d).")
    $lines.Add("Counts marked *per $($w.Current.Days) d* are normalized so the longer baseline compares directly. Changes under $($script:EmDeltaNoisePct)% show as ⚪.")
    $lines.Add("PR metrics exclude bots. $($s.CurrentFlowPrs) human PRs merged in the current window and $($s.BaselineFlowPrs) in the baseline ($($s.CurrentBotPrs) and $($s.BaselineBotPrs) bot PRs left out). PR count is context, not a goal.")
    $lines.Add('')
    $lines.Add('| Metric | Current | Baseline | Change | Note |')
    $lines.Add('|---|---:|---:|---|---|')
    $group = $null
    foreach ($metric in $Model.Metrics) {
        if ($metric.Group -ne $group) {
            $group = $metric.Group
            $lines.Add("| **$group** | | | | |")
        }
        $label = $metric.Label
        if ($metric.Rate) { $label += " *per $($w.Current.Days) d*" }
        $delta = Get-EmDelta -Current $metric.Current -Baseline $metric.Baseline -Better $metric.Better
        $lines.Add("| $(ConvertTo-EmMarkdownCell $label) | $(Format-EmValue $metric.Current $metric.Unit) | $(Format-EmValue $metric.Baseline $metric.Unit) | $(Format-EmDeltaCell $delta) | $(ConvertTo-EmMarkdownCell $metric.Note) |")
    }
    $lines.Add('')

    $lines.Add('## Right now')
    $lines.Add('')
    $lines.Add("- Open bugs: **$($s.OpenBugs)**, median age $(Format-EmValue $s.OpenBugMedianAgeDays 'days'), oldest $(Format-EmValue $s.OldestOpenBugDays 'days').")
    $lastRel = if ($null -ne $s.LastRelease) { "``$($s.LastRelease)``, $(Format-EmValue $s.DaysSinceLastRelease 'days') ago" } else { 'none found' }
    $lines.Add("- Last release: $lastRel. Human PRs merged but not released yet: **$($s.UnreleasedPrs)** (oldest $(Format-EmValue $s.OldestUnreleasedDays 'days')).")
    $lines.Add("- External PRs with no maintainer response for over 7 days: **$($s.ExternalPrsWaitingOver7d)** ([open PRs without a review]($repoUrl/pulls?q=is%3Apr+is%3Aopen+review%3Anone+sort%3Acreated-asc)).")
    $lines.Add('')

    $lines.Add('## Change failures in the current cohort')
    $lines.Add('')
    $lines.Add("PRs merged $(& $day $w.CurrentCohort.Start) to $(& $day $w.CurrentCohort.End). ``revert`` and ``regression`` are confirmed. A ``heuristic`` match is a guess from the wording of a later PR or bug, so check it. If it holds, add a ``Regressed by #N`` line to that PR, or label the bug ``regression``. If it doesn't, add ``Regressed by: not a regression`` and it goes away.")
    $lines.Add('')
    $cf = @($Model.Details.ChangeFailures)
    if ($cf.Count -eq 0) {
        $lines.Add('None found.')
    } else {
        $lines.Add('| PR | Signal | Evidence | Line |')
        $lines.Add('|---|---|---|---|')
        foreach ($e in ($cf | Sort-Object Pr, Signal, Source)) {
            $kind = if ($e.SourceType -eq 'pr') { 'pull' } else { 'issues' }
            $signal = if ($e.InTime) { $e.Signal } else { "$($e.Signal), after $($w.LagDays) d so not in the rate" }
            $lines.Add("| [#$($e.Pr)]($repoUrl/pull/$($e.Pr)) | $signal | [#$($e.Source)]($repoUrl/$kind/$($e.Source)) | $(ConvertTo-EmMarkdownCell $e.Snippet) |")
        }
    }
    $lines.Add('')
    $missing = @($Model.Details.FixesWithoutCause)
    if ($missing.Count) {
        $shown = @($missing | Select-Object -First 15 | ForEach-Object { "[#$_]($repoUrl/pull/$_)" }) -join ', '
        $more = if ($missing.Count -gt 15) { " and $($missing.Count - 15) more" } else { '' }
        $lines.Add("Bug fixes merged in the current window without a readable ``Regressed by`` line: **$($missing.Count)** ($shown$more).")
        $lines.Add('')
    }

    $lines.Add('## Escaped defects in the current window')
    $lines.Add('')
    # Only the bugs that cite a release are listed. Who has write access is not public, and
    # naming the other reporters, or the PRs waiting for a maintainer, would give it away:
    # anyone left out would have to have it.
    $ed = @($Model.Details.EscapedDefects | Where-Object { $_.Version })
    $unlisted = @($Model.Details.EscapedDefects | Where-Object { -not $_.Version }).Count
    if ($ed.Count) {
        $lines.Add('| Issue | Cites | Title |')
        $lines.Add('|---|---|---|')
        foreach ($e in ($ed | Sort-Object Number)) {
            $lines.Add("| [#$($e.Number)]($repoUrl/issues/$($e.Number)) | $(ConvertTo-EmMarkdownCell $e.Version) | $(ConvertTo-EmMarkdownCell $e.Title) |")
        }
    } else {
        $lines.Add('None that cite a release.')
    }
    $lines.Add('')
    if ($unlisted) {
        $lines.Add("Others, filed by people without write access: **$unlisted**. They are only counted, because listing them would show who does have it.")
        $lines.Add('')
    }

    $lines.Add('## Not measured')
    $lines.Add('')
    $lines.Add('Token and compute cost per accepted change (no data source on GitHub), failed Azure DevOps release runs (not visible from GitHub), CI minutes, perf SLOs (perf-compare runs per PR, with no series on main), localization escapes (no label), and coverage trend (coverage.yml reports per PR). Definitions are in `tests/engineering_metrics/ci/README.md`.')
    foreach ($n in @($Model.Notes)) {
        $lines.Add('')
        $lines.Add("> $n")
    }
    if (-not [string]::IsNullOrEmpty($RunUrl)) {
        $lines.Add('')
        $lines.Add("Generated by [this run]($RunUrl).")
    }
    return ($lines -join "`n") + "`n"
}

$script:EmIssueMarker = '<!-- reactor-engineering-report -->'
$script:EmIssueTitle = 'Weekly engineering report'
$script:EmIssueMaxChars = 60000   # GitHub rejects bodies over 65,536 characters
$script:EmHeadlineIds = @(
    'lead.commit_to_merge.p50', 'lead.merge_to_release.p50', 'stability.change_failure_rate',
    'stability.main_red', 'quality.escaped', 'quality.bug_to_fix.p50')

function ConvertTo-EmQuietMarkdown {
    # GitHub adds a "mentioned this" entry to every issue or PR a post links to, and
    # notifies every @name, again each week. redirect.github.com links and a zero-width
    # space after # and @ read the same but trigger neither.
    param([string]$Text)
    return ($Text -replace 'https?://(?:www\.)?github\.com/', 'https://redirect.github.com/' `
            -replace '(?<![\[&])#(?=\d)', '#&#8203;' -replace '@(?=\w)', '@&#8203;' `
            -replace '\b(GH-)(?=\d)', '$1&#8203;')
}

function Format-EmIssueBody {
    param([Parameter(Mandatory)]$Model, [string]$RunUrl = '')
    $body = ConvertTo-EmQuietMarkdown (Format-EngineeringMetricsReport -Model $Model -RunUrl $RunUrl)
    $intro = "$script:EmIssueMarker`n_This always shows the latest report. It is replaced every Monday, and each update adds a comment with the main numbers. Close this issue to stop the updates._`n`n"
    if ($body.Length -gt $script:EmIssueMaxChars) {
        $cut = $body.LastIndexOf("`n", $script:EmIssueMaxChars)
        $body = $body.Substring(0, $cut) + "`n`n_Cut to fit. The full report is on [the run page]($RunUrl)._`n"
    }
    return $intro + $body
}

function Format-EmIssueComment {
    param([Parameter(Mandatory)]$Model, [string]$RunUrl = '')
    $w = $Model.Windows
    $lines = [System.Collections.Generic.List[string]]::new()
    $lines.Add("**$($w.AsOf.ToString('yyyy-MM-dd', $script:EmInv))**")
    $lines.Add('')
    $lines.Add("| | Last $($w.Current.Days) days | Previous $($w.Baseline.Days) days | Change |")
    $lines.Add('|---|---:|---:|---|')
    foreach ($id in $script:EmHeadlineIds) {
        $x = @($Model.Metrics | Where-Object { $_.Id -eq $id })[0]
        $label = if ($x.Rate) { "$($x.Label) per $($w.Current.Days) days" } else { $x.Label }
        if ($id -eq 'stability.change_failure_rate') { $label += ' \*' }
        $delta = Format-EmDeltaCell (Get-EmDelta -Current $x.Current -Baseline $x.Baseline -Better $x.Better)
        $lines.Add("| $label | $(Format-EmValue $x.Current $x.Unit) | $(Format-EmValue $x.Baseline $x.Unit) | $delta |")
    }
    $lines.Add('')
    $lines.Add("\* Both periods are shifted $($w.LagDays) days back, so every PR had $($w.LagDays) days to fail.")
    $lines.Add('')
    $check = @($Model.Details.ChangeFailures | Where-Object { $_.Signal -eq 'heuristic' } | ForEach-Object { $_.Pr } | Sort-Object -Unique).Count
    if ($check -gt 0) { $lines.Add("PRs that may have broken something and need a look: $check."); $lines.Add('') }
    $lines.Add("Full report in the issue description$(if ($RunUrl) { " and on [the run page]($RunUrl)" }).")
    return ($lines -join "`n") + "`n"
}

function ConvertTo-EmMetricsJson {
    # Machine-readable model for trend tooling. Dates are ISO-8601 UTC strings.
    param([Parameter(Mandatory)]$Model)
    $iso = { param($d) if ($null -eq $d) { $null } else { $d.ToString('yyyy-MM-ddTHH:mm:ssZ', $script:EmInv) } }
    $num = { param($v) if ($null -eq $v) { $null } else { [math]::Round([double]$v, 4) } }
    $fail = { param($e) [ordered]@{ pr = $e.Pr; signal = $e.Signal; counted = $e.InTime; sourceType = $e.SourceType; source = $e.Source; line = $e.Snippet } }
    $win = { param($x) [ordered]@{ start = (& $iso $x.Start); end = (& $iso $x.End); days = $x.Days } }
    $obj = [ordered]@{
        schemaVersion  = $Model.SchemaVersion
        repo           = $Model.Repo
        asOf           = & $iso $Model.AsOf
        windows        = [ordered]@{
            current        = & $win $Model.Windows.Current
            baseline       = & $win $Model.Windows.Baseline
            currentCohort  = & $win $Model.Windows.CurrentCohort
            baselineCohort = & $win $Model.Windows.BaselineCohort
        }
        metrics        = @($Model.Metrics | ForEach-Object {
                $d = Get-EmDelta -Current $_.Current -Baseline $_.Baseline -Better $_.Better
                [ordered]@{
                    id = $_.Id; group = $_.Group; label = $_.Label; unit = $_.Unit; better = $_.Better
                    perWindow = $_.Rate; current = (& $num $_.Current); baseline = (& $num $_.Baseline)
                    changePct = $d.Pct; status = $d.Status; note = $_.Note
                }
            })
        snapshot       = $Model.Snapshot
        changeFailures         = @($Model.Details.ChangeFailures | ForEach-Object { & $fail $_ })
        baselineChangeFailures = @($Model.Details.BaselineChangeFailures | ForEach-Object { & $fail $_ })
        fixesWithoutCause      = @($Model.Details.FixesWithoutCause)
        escapedDefects = @($Model.Details.EscapedDefects | Where-Object { $_.Version } | ForEach-Object { [ordered]@{ issue = $_.Number; version = $_.Version } })
        notes          = @($Model.Notes)
    }
    return ($obj | ConvertTo-Json -Depth 8)
}
