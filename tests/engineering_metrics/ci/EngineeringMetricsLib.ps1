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
                      CreatedAt MergedAt State BaseRefName MergeCommitOid FirstCommitAt
                      CommitCount Reviews[] Comments[] ClosingIssues[]
                      (Reviews/Comments: Author AuthorAssociation At)
      Issues[]        Number Title Body Author AuthorIsBot AuthorAssociation
                      CreatedAt ClosedAt StateReason Labels[]
      Releases[]      Tag Version PublishedAt Commits[] (full OIDs reachable from
                      the tag but not from the previous release tag)
      CiRuns[]        Id CreatedAt CompletedAt Conclusion HeadBranch Event   (ci.yml, push + nightly, main)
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
# ("regression from #N", "broken by #N", "reverts #N"), per EmFailurePrefixPattern.
# Plain "fix" is deliberately absent: "Fixes #N" almost always names an issue, and
# issues share the PR number space.
$script:EmFailureKeywordPattern = '(?i)\b(revert(s|ed|ing)?|regress\w*|broke|broken|hotfix)\b'
$script:EmFailurePrefixPattern = '(?i)\b(?:revert(?:s|ed|ing)?(?:\s+(?:the|commit|change|pr|of))*|(?:regress\w*|broke|broken|hotfix)\s+(?:(?!(?:tests?|coverage|fixtures?|selftests?|guards?|suites?|checks?)\b)[\w''\-]+\s+){0,3}?(?:by|in|from|since|after|of|for|with|on))\s*:?\s*\(?\s*$'
$script:EmHeuristicDays = 30
$script:EmCohortLagDays = 14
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
    # leaves them as strings on others; normalize both to a UTC [datetime].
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
    return [DateTimeOffset]::Parse($s, $script:EmInv).UtcDateTime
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

function Get-EmMedian { param([double[]]$Values) return Get-EmPercentile -Values $Values -Percentile 50 }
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
    param($AsOf, [int]$CurrentDays = 28, [int]$BaselineDays = 84, [int]$LagDays = $script:EmCohortLagDays)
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

# GitHub touches a run's updated_at again about 90 days after it ran, when its logs
# expire. An updated_at this long after the start is therefore not a completion time.
$script:EmMaxRunHours = 12

function Get-EmRunStart {
    param($Run)
    $started = ConvertTo-EmUtc (Get-EmProp $Run 'StartedAt')
    if ($null -ne $started) { return $started }
    return ConvertTo-EmUtc (Get-EmProp $Run 'CreatedAt')
}

function Test-EmRunCompletionUnknown {
    param($Run)
    if ($null -ne (Get-EmProp $Run 'CompletedAt')) { return $false }
    $updated = ConvertTo-EmUtc (Get-EmProp $Run 'UpdatedAt')
    return ($null -eq $updated -or ($updated - (Get-EmRunStart $Run)).TotalHours -gt $script:EmMaxRunHours)
}

function Get-EmRunCompletion {
    # CompletedAt when the fetcher resolved it from the run's jobs, else a plausible
    # updated_at, else the start time (short by one run, never by months).
    param($Run)
    $completed = ConvertTo-EmUtc (Get-EmProp $Run 'CompletedAt')
    if ($null -ne $completed) { return $completed }
    if (Test-EmRunCompletionUnknown $Run) { return Get-EmRunStart $Run }
    return ConvertTo-EmUtc (Get-EmProp $Run 'UpdatedAt')
}

function Get-EmRunsToResolve {
    # Only a green run right after a failed one closes a red episode, so only those need
    # an exact completion time. Returns the ones whose updated_at cannot be trusted.
    param([object[]]$Runs)
    $previousFailed = $false
    $out = [System.Collections.Generic.List[object]]::new()
    foreach ($run in @($Runs | Where-Object { $_.Conclusion -in $script:EmCountedConclusions } | Sort-Object { ConvertTo-EmUtc $_.CreatedAt })) {
        if ($run.Conclusion -eq 'success' -and $previousFailed -and (Test-EmRunCompletionUnknown $run)) { $out.Add($run) }
        $previousFailed = $run.Conclusion -ne 'success'
    }
    return , $out.ToArray()
}

function ConvertTo-EmRun {
    param($Run)
    [pscustomobject]@{
        Id          = [long](Get-EmProp $Run 'Id' 0)
        CreatedAt   = ConvertTo-EmUtc (Get-EmProp $Run 'CreatedAt')
        CompletedAt = Get-EmRunCompletion $Run
        Conclusion  = [string](Get-EmProp $Run 'Conclusion' '')
        HeadBranch  = [string](Get-EmProp $Run 'HeadBranch' '')
        Event       = [string](Get-EmProp $Run 'Event' '')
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
            State             = [string](Get-EmProp $p 'State' '')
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
    param([string]$Body, [string]$Heading)
    if ([string]::IsNullOrEmpty($Body)) { return $null }
    $m = [regex]::Match($Body, "(?ms)^###\s*$([regex]::Escape($Heading))\s*$\s*(.*?)\s*(?=^###\s|\z)")
    if (-not $m.Success) { return $null }
    $v = $m.Groups[1].Value.Trim()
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
        foreach ($m in [regex]::Matches($Body, '(?i)\b(?:Microsoft\.UI\.Reactor|Reactor)\b[^\r\n\d]{0,20}v?(\d+\.\d+\.\d+(?:-preview\.\d+)?)(?![\w.])')) { $candidates.Add($m.Groups[1].Value) }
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
        $parts.Add("github\.com/$r/(?:pull|issues)/(?<n>\d+)")
    }
    return [regex]::new('(?:' + ($parts -join '|') + ')(?!\d)', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
}

function Get-EmReferencedNumbers {
    param([string]$Text, [regex]$Regex)
    $set = [System.Collections.Generic.HashSet[int]]::new()
    if ([string]::IsNullOrEmpty($Text)) { return , $set }
    foreach ($m in $Regex.Matches($Text)) {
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
        foreach ($m in $Regex.Matches($line)) {
            $n = 0
            if (-not [int]::TryParse($m.Groups['n'].Value, [ref]$n) -or $map.ContainsKey($n)) { continue }
            $from = [math]::Max(0, $m.Index - 80)
            if ($line.Substring($from, $m.Index - $from) -notmatch $script:EmFailurePrefixPattern) { continue }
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

# "Regressed by #N" on a line of its own (optionally a list item, bold, or with a colon),
# followed by one or more PR references or SHAs. Text after them is not read.
$script:EmDeclaredCausePattern = '(?im)^[ \t]*(?:[-*][ \t]+)?\**Regressed by\**[ \t]*:?\**[ \t]*(?<v>(?:(?:\[[^\]\r\n]+\]\([^)\s]+\)|(?:[\w.\-]+/[\w.\-]+)?#\d+|https://github\.com/\S+|`?\b[0-9a-f]{7,40}\b`?)(?:[ \t]*(?:,|and|&)[ \t]*)?)+)'

function Remove-EmHtmlComments {
    # Template instructions live in HTML comments and contain example references.
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return '' }
    return ($Text -replace '(?s)<!--.*?-->', '')
}

function Get-EmDeclaredCause {
    # The references from every "Regressed by ..." line, or $null when there are none.
    param([string]$Text)
    if ([string]::IsNullOrEmpty($Text)) { return $null }
    $found = @([regex]::Matches($Text, $script:EmDeclaredCausePattern) | ForEach-Object { $_.Groups['v'].Value.Trim(' ', ',') })
    if ($found.Count -eq 0) { return $null }
    return ($found -join ' ')
}

function Find-EmChangeFailures {
    <#
      One evidence record per (failed PR, source, signal) for the cohort PRs.
        revert      a later merged PR titled "Revert..." citing #P or P's merge SHA
        regression  a later merged PR with a "Regressed by #P" line (label or not), or
                    an issue labeled `regression` that names P in its "Regressed by"
                    field or line, or in failure wording when it has neither
        heuristic   a later merged PR or bug issue, created within EmHeuristicDays of
                    P merging, with one line citing #P next to failure wording
      A source that matched as revert/regression is not also reported as heuristic.
      Bot-authored sources are ignored: Dependabot bodies quote upstream release notes.
      Sources are indexed once (number -> sources) so this is linear in the data.
    #>
    param([object[]]$CohortPrs, [object[]]$AllPrs, [object[]]$Issues, [string]$Repo, [datetime]$AsOf)

    $regex = Get-EmReferenceRegex $Repo
    $strong = @{}      # number -> sources whose revert/regression text cites it
    $lines = @{}       # number -> @(source, line) for heuristic lines
    $shaSources = [System.Collections.Generic.List[object]]::new()

    $addTo = {
        param([hashtable]$Map, [int]$Key, $Value)
        if (-not $Map.ContainsKey($Key)) { $Map[$Key] = [System.Collections.Generic.List[object]]::new() }
        $Map[$Key].Add($Value)
    }
    $index = {
        param($src, [string]$strongText, [string]$fullText, [bool]$heuristic)
        if ($null -ne $strongText) {
            foreach ($n in (Get-EmReferencedNumbers $strongText $regex)) { & $addTo $strong $n $src }
            $tokens = Get-EmShaTokens $strongText
            if ($tokens.Count) { $shaSources.Add([pscustomobject]@{ Source = $src; Tokens = $tokens }) }
        }
        if ($heuristic) {
            $refs = Get-EmFailureLineRefs $fullText $regex
            foreach ($n in $refs.Keys) { & $addTo $lines $n ([pscustomobject]@{ Source = $src; Line = $refs[$n] }) }
        }
    }

    foreach ($s in @($AllPrs)) {
        if ($null -eq $s.MergedAt -or $s.AuthorIsBot -or $s.MergedAt -gt $AsOf) { continue }
        $text = "$($s.Title)`n$(Remove-EmHtmlComments $s.Body)"
        $isRevert = $s.Title -match '^\s*Revert\b'
        $src = [pscustomobject]@{ Type = 'pr'; Number = $s.Number; CreatedAt = $s.CreatedAt; Signal = $(if ($isRevert) { 'revert' } else { 'regression' }); Title = $s.Title }
        & $index $src $(if ($isRevert) { $text } else { Get-EmDeclaredCause $text }) $text $true
    }
    foreach ($i in @($Issues)) {
        if ($i.AuthorIsBot -or $null -eq $i.CreatedAt -or $i.CreatedAt -gt $AsOf) { continue }
        $isRegression = Test-EmIssueHasLabel $i 'regression'
        $isBug = Test-EmIsBug $i
        if (-not $isRegression -and -not $isBug) { continue }
        $text = "$($i.Title)`n$(Remove-EmHtmlComments $i.Body)"
        $field = Get-EmFormField $i.Body 'Regressed by'
        $strongText = $null
        if ($isRegression) {
            # Not every PR the issue mentions: a labeled bug often links related work too.
            $strongText = if ($null -ne $field) { $field } else { Get-EmDeclaredCause $text }
            if (-not $strongText) { $strongText = @((Get-EmFailureLineRefs $text $regex).Keys | ForEach-Object { "#$_" }) -join ' ' }
        }
        # An unlabeled bug's "Regressed by" answer is the reporter's guess, so it is a
        # heuristic candidate until a maintainer adds the label.
        $heuristicText = if ($null -ne $field) { "$text`nRegressed by $($field -replace '\s+', ' ')" } else { $text }
        $src = [pscustomobject]@{ Type = 'issue'; Number = $i.Number; CreatedAt = $i.CreatedAt; Signal = 'regression'; Title = $i.Title }
        & $index $src $strongText $heuristicText $isBug
    }

    $evidence = [System.Collections.Generic.List[object]]::new()
    foreach ($p in @($CohortPrs | Where-Object { $null -ne $_ })) {
        $horizon = $p.MergedAt.AddDays($script:EmHeuristicDays)
        $matched = @{}
        $emit = {
            param($src, [string]$signal, [string]$snippet)
            $key = "$($src.Type)|$($src.Number)"
            if ($matched.ContainsKey($key)) { return }
            $matched[$key] = $true
            $evidence.Add([pscustomobject]@{
                    Pr = $p.Number; PrTitle = $p.Title; Signal = $signal
                    SourceType = $src.Type; Source = $src.Number; Snippet = $snippet
                })
        }
        $isLater = { param($src) $src.Number -ne $p.Number -and ($src.Type -eq 'issue' -or $src.CreatedAt -gt $p.MergedAt) }

        $strongHits = [System.Collections.Generic.List[object]]::new()
        if ($strong.ContainsKey($p.Number)) { foreach ($src in $strong[$p.Number]) { $strongHits.Add($src) } }
        $oid = ([string]$p.MergeCommitOid).ToLowerInvariant()
        if ($oid.Length -ge 7) {
            foreach ($entry in $shaSources) {
                foreach ($t in $entry.Tokens) { if ($oid.StartsWith($t)) { $strongHits.Add($entry.Source); break } }
            }
        }
        foreach ($src in ($strongHits | Sort-Object Type, Number)) {
            if (& $isLater $src) { & $emit $src $src.Signal $src.Title }
        }
        if ($lines.ContainsKey($p.Number)) {
            foreach ($hit in $lines[$p.Number]) {
                $src = $hit.Source
                if ($src.Number -eq $p.Number -or $src.CreatedAt -le $p.MergedAt -or $src.CreatedAt -gt $horizon) { continue }
                & $emit $src 'heuristic' $hit.Line
            }
        }
    }
    return , $evidence.ToArray()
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
      Completed runs on one branch -> red episodes. An episode opens at the
      CreatedAt of the first failing run after a green one and closes at the
      CompletedAt of the next successful run. Cancelled and skipped runs
      say nothing about the branch and are ignored. An episode still open has
      End = $null.
    #>
    param([object[]]$Runs)
    $episodes = [System.Collections.Generic.List[object]]::new()
    $open = $null
    foreach ($run in @($Runs | Where-Object { $_.Conclusion -in $script:EmCountedConclusions } | Sort-Object CreatedAt)) {
        if ($run.Conclusion -eq 'success') {
            if ($null -ne $open) {
                $open.End = $run.CompletedAt
                $episodes.Add($open)
                $open = $null
            }
        } else {
            if ($null -eq $open) {
                $open = [pscustomobject]@{ Start = $run.CreatedAt; End = $null; FailedRuns = 0; FirstRunId = $run.Id }
            }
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
    return [math]::Round($Count * $PerDays / [double]$WindowDays, 2)
}

function Get-EmRatio {
    param([int]$Numerator, [int]$Denominator)
    if ($Denominator -le 0) { return $null }
    return [math]::Round(100.0 * $Numerator / $Denominator, 1)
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
        $reasons = @()
        if ($null -ne $version) { $reasons += "cites $version" }
        if ($external) { $reasons += 'external reporter' }
        $out.Add([pscustomobject]@{
                Number = $i.Number; Title = $i.Title; Author = $i.Author
                Version = $version; External = $external; Reason = ($reasons -join ', ')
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
    # review or comment by someone else who has write access. Open PRs with no such
    # response are returned as Waiting.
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
        } elseif ($p.State -eq 'OPEN') {
            $waiting.Add([pscustomobject]@{ Number = $p.Number; Author = $p.Author; WaitingHours = (Get-EmHours $p.CreatedAt $AsOf) })
        }
    }
    return [pscustomobject]@{ Hours = $hours.ToArray(); Waiting = $waiting.ToArray() }
}

function Get-EmEpisodeStats {
    param([object[]]$Runs, $Window)
    $episodes = Get-EmRedEpisodes -Runs @($Runs | Where-Object { $_.CreatedAt -lt $Window.End })
    $restored = @($episodes | Where-Object { $null -ne $_.End -and (Test-EmInWindow $_.End $Window) } | ForEach-Object { ($_.End - $_.Start).TotalHours })
    $runsIn = @($Runs | Where-Object { (Test-EmInWindow $_.CreatedAt $Window) -and $_.Conclusion -in $script:EmCountedConclusions })
    $windowHours = ($Window.End - $Window.Start).TotalHours
    return [pscustomobject]@{
        Runs          = $runsIn.Count
        Failed        = @($runsIn | Where-Object { $_.Conclusion -ne 'success' }).Count
        RedPct        = if ($windowHours -gt 0) { [math]::Round(100.0 * (Get-EmRedHours $episodes $Window) / $windowHours, 1) } else { $null }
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
    $failedPrs = @($failures | ForEach-Object { $_.Pr } | Sort-Object -Unique)
    $confirmedPrs = @($failures | Where-Object { $_.Signal -ne 'heuristic' } | ForEach-Object { $_.Pr } | Sort-Object -Unique)

    $rounds = @($flow | ForEach-Object { @($_.Reviews | Where-Object { $_.Author -match $script:EmCopilotReviewerPattern }).Count })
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
    $versions = [string[]]@($Raw.Releases | ForEach-Object { $_.Version })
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
        New-EmMetric 'stability.change_failure_rate' 'Stability' 'Change-failure rate' 'percent' 'lower' $c.ChangeFailureRate $b.ChangeFailureRate "$($c.FailedPrs)/$($c.CohortPrs) vs $($b.FailedPrs)/$($b.CohortPrs) PRs ($($c.ConfirmedFailedPrs) vs $($b.ConfirmedFailedPrs) confirmed), cohort lagged $($w.LagDays) d"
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
        $pct = [math]::Round(100.0 * ($cv - $bv) / [math]::Abs($bv), 1)
        if ([math]::Abs($pct) -lt $NoisePct) { return [pscustomobject]@{ Status = 'flat'; Pct = $pct } }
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
    return ($Text -replace '\|', '&#124;' -replace '[\r\n]+', ' ' -replace '<', '&lt;' -replace '>', '&gt;' -replace '\[', '&#91;')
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
    $lines.Add("- External PRs with no maintainer response for over 7 days: **$($s.ExternalPrsWaitingOver7d)**.")
    $lines.Add('')

    $lines.Add('## Change failures in the current cohort')
    $lines.Add('')
    $lines.Add("PRs merged $(& $day $w.CurrentCohort.Start) to $(& $day $w.CurrentCohort.End). ``revert`` and ``regression`` are confirmed. A ``heuristic`` match is a later PR or bug that attributes a failure to the PR (""regression from #N"", ""broken by #N""), so check it. If it holds, add a ``Regressed by #N`` line to the fixing PR.")
    $lines.Add('')
    $cf = @($Model.Details.ChangeFailures)
    if ($cf.Count -eq 0) {
        $lines.Add('None found.')
    } else {
        $lines.Add('| PR | Signal | Evidence | Line |')
        $lines.Add('|---|---|---|---|')
        foreach ($e in ($cf | Sort-Object Pr, Signal, Source)) {
            $kind = if ($e.SourceType -eq 'pr') { 'pull' } else { 'issues' }
            $lines.Add("| [#$($e.Pr)]($repoUrl/pull/$($e.Pr)) | $($e.Signal) | [#$($e.Source)]($repoUrl/$kind/$($e.Source)) | $(ConvertTo-EmMarkdownCell $e.Snippet) |")
        }
    }
    $lines.Add('')

    $lines.Add('## Escaped defects in the current window')
    $lines.Add('')
    $ed = @($Model.Details.EscapedDefects)
    if ($ed.Count -eq 0) {
        $lines.Add('None.')
    } else {
        $lines.Add('| Issue | Why | Title |')
        $lines.Add('|---|---|---|')
        foreach ($e in ($ed | Sort-Object Number)) {
            $lines.Add("| [#$($e.Number)]($repoUrl/issues/$($e.Number)) | $(ConvertTo-EmMarkdownCell $e.Reason) | $(ConvertTo-EmMarkdownCell $e.Title) |")
        }
    }
    $lines.Add('')

    $waiting = @($Model.Details.ExternalPrsWaiting)
    if ($waiting.Count -gt 0) {
        $lines.Add('## External PRs waiting for a first response')
        $lines.Add('')
        foreach ($p in $waiting) {
            $lines.Add("- [#$($p.Number)]($repoUrl/pull/$($p.Number)) by @$($p.Author), $(Format-EmValue $p.WaitingHours 'hours')")
        }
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
    return ($Text -replace 'https://github\.com/', 'https://redirect.github.com/' `
            -replace '(?<![\[&])#(?=\d)', '#&#8203;' -replace '@(?=\w)', '@&#8203;')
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
        $delta = Format-EmDeltaCell (Get-EmDelta -Current $x.Current -Baseline $x.Baseline -Better $x.Better)
        $lines.Add("| $label | $(Format-EmValue $x.Current $x.Unit) | $(Format-EmValue $x.Baseline $x.Unit) | $delta |")
    }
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
                    perWindow = $_.Rate; current = $_.Current; baseline = $_.Baseline
                    changePct = $d.Pct; status = $d.Status; note = $_.Note
                }
            })
        snapshot       = $Model.Snapshot
        changeFailures = @($Model.Details.ChangeFailures | ForEach-Object { [ordered]@{ pr = $_.Pr; signal = $_.Signal; sourceType = $_.SourceType; source = $_.Source; line = $_.Snippet } })
        escapedDefects = @($Model.Details.EscapedDefects | ForEach-Object { [ordered]@{ issue = $_.Number; reason = $_.Reason; version = $_.Version; external = $_.External } })
        notes          = @($Model.Notes)
    }
    return ($obj | ConvertTo-Json -Depth 8)
}
