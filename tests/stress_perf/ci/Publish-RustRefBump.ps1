<#
.SYNOPSIS
    Publish half of the weekly Rust reference bump (perf-rust-ref-bump.yml): writes the new
    pin to rust-ref.txt, force-pushes the bot branch and opens or refreshes the bump PR. When
    GitHub Actions may not create PRs here, it falls back to a tracking issue with a
    one-click link that opens the PR.

.DESCRIPTION
    Runs in the workflow's `publish` job, which holds the write token, on a clean checkout
    of the default branch. It never builds or runs windows-rs code. -ChangesB64 comes from
    the detect job's pre-build step. -SmokeB64 comes from the step that built and ran the
    upstream harness, so it is sanitized before it's rendered, and its verdict only picks
    draft vs. ready-for-review (the PR body says the verdict is the build's own report).

    With -Reconcile it only closes a stale tracking issue (the bump landed, or there is
    nothing to bump).

    Needs git and gh, with GH_TOKEN set. See Get-RustRefPublishAction (RustHarness.ps1) for
    when the bot branch is pushed, kept or left alone.
#>
[CmdletBinding()]
param(
    [string]$NewRef,
    [string]$ChangesB64,
    [string]$SmokeB64,
    [Parameter(Mandatory)][string]$Branch,
    [Parameter(Mandatory)][string]$DefaultBranch,
    [Parameter(Mandatory)][string]$Repo,
    [Parameter(Mandatory)][string]$IssueTitle,
    [string]$RunUrl,
    [string]$ServerUrl = 'https://github.com',
    [string]$SummaryPath,
    [switch]$Reconcile
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. (Join-Path $PSScriptRoot 'RustHarness.ps1')

function Add-Summary([string[]]$Lines) {
    if ($SummaryPath) { $Lines | Out-File -FilePath $SummaryPath -Append -Encoding utf8 }
}

function Close-TrackingIssue([string]$Reason) {
    # Best-effort: never fail the run over the fallback issue.
    try {
        $open = @(gh issue list --repo $Repo --state open --search "`"$IssueTitle`" in:title" --json number,title | ConvertFrom-Json)
        foreach ($i in @($open | Where-Object { $_.title -eq $IssueTitle })) {
            Write-Host "Closing tracking issue #$($i.number): $Reason"
            gh issue close $i.number --repo $Repo --comment "Closed automatically: $Reason"
        }
    } catch {
        Write-Host "::warning::Tracking-issue reconcile skipped: $($_.Exception.Message)"
    }
}

# Every path below ends with `exit 0` (or throws): Actions' pwsh wrapper exits with
# $LASTEXITCODE, which a gh failure this script caught and handled would otherwise leave set.
if ($Reconcile) {
    Close-TrackingIssue 'the Rust reference is already current, so there is nothing left to open.'
    exit 0
}

if ($NewRef -cnotmatch '^[0-9a-f]{40}$') { throw "Invalid new ref '$NewRef'." }
$changes = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($ChangesB64)) | ConvertFrom-Json
if ($changes.newRef -ne $NewRef) { throw "changes_b64 describes $($changes.newRef), not $NewRef." }
$smoke = $null
if ($SmokeB64) {
    try { $smoke = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($SmokeB64)) | ConvertFrom-Json }
    catch { Write-Host "::warning::Unreadable smoke result: $($_.Exception.Message)" }
}
$validated = [bool](Get-RustProp $smoke 'ok')
$short = $NewRef.Substring(0, 9)

# ── Decide what to do with the bot branch ────────────────────────────────────────
$refFile = 'tests/stress_perf/ci/rust-ref.txt'
$text = Get-Content -LiteralPath $refFile -Raw
$defaultRef = Get-PerfRustRef -Text $text
# The head we inspect is the head we may overwrite: the push below is leased to it, so a
# commit pushed in between makes the push fail instead of being lost. Any failure while
# inspecting an existing branch stops the run (fail closed) rather than reading as "absent".
$remoteLine = (git ls-remote origin "refs/heads/$Branch") -join "`n"
$branchSha = ($remoteLine -split '\s+')[0]
$branchExists = $branchSha -cmatch '^[0-9a-f]{40}$'
$branchRef = $null; $behindBy = 0; $emails = @()
if ($branchExists) {
    $cmp = gh api "repos/$Repo/compare/$DefaultBranch...$branchSha" | ConvertFrom-Json
    $behindBy = [int]$cmp.behind_by
    $emails = Get-RustRefBranchEmails -Compare $cmp
    # The inspected commit, not the branch name: a push in between must not change what we read.
    git fetch -q --no-tags --depth 1 origin $branchSha
    try { $branchRef = Get-PerfRustRef -Text ((git show "${branchSha}:$refFile") -join "`n") }
    catch { Write-Host "The bot branch's rust-ref.txt doesn't parse ($($_.Exception.Message))." }
}

# Only this repo's own bot-branch PRs into the default branch: a fork PR can use the same
# branch name, and `gh pr list --head` matches on the name alone.
$prJson = gh pr list --repo $Repo --head $Branch --base $DefaultBranch --state all --json number,state,isCrossRepository --jq '[.[] | select(.isCrossRepository | not)] | sort_by(.number) | last'
$prior = if ($prJson -and $prJson.Trim() -ne 'null') { $prJson | ConvertFrom-Json } else { $null }
$priorState = if ($prior) { [string]$prior.state } else { '' }

$action = Get-RustRefPublishAction -DefaultRef $defaultRef -NewRef $NewRef -DetectedOldRef $changes.oldRef -BranchExists $branchExists -BranchRef $branchRef -BehindBy $behindBy -AuthorEmails $emails -PriorPrState $priorState
Write-Host "publish action: $action (branch head: $(if ($branchExists) { $branchSha } else { 'none' }), PR: $(if ($prior) { "#$($prior.number) $priorState" } else { 'none' }))"

if ($action -eq 'landed') {
    Write-Host "$DefaultBranch already pins $NewRef. Nothing to publish."
    Close-TrackingIssue 'the Rust reference bump already landed.'
    exit 0
}

if ($action -eq 'stale') {
    $msg = "$DefaultBranch now pins $defaultRef, not $($changes.oldRef) as when this run detected the bump, so publishing would roll it back. Skipped; the next run re-detects."
    Write-Host "::warning::$msg"
    Add-Summary @('## Perf Rust reference bump', '', $msg)
    exit 0
}

if ($action -eq 'hands-off') {
    $msg = if ($branchRef -eq $NewRef) {
        "$Branch already pins $NewRef and has commits from someone other than the bot, so this run left the branch and its PR alone."
    } else {
        "windows-rs moved to $NewRef, but $Branch has commits from someone other than the bot, so this run did not force-push it. Update $refFile on that branch by hand to take the newer commit."
    }
    Write-Host "::warning::$msg"
    Add-Summary @('## Perf Rust reference bump', '', $msg)
    # A note only when there is something newer to take than what the branch pins.
    if ($prior -and $prior.state -eq 'OPEN' -and $branchRef -ne $NewRef) {
        # One note per proposed commit, so the weekly run doesn't repeat itself.
        $marker = "<!-- perf-rust-ref-bump:hands-off:$NewRef -->"
        $seen = gh api "repos/$Repo/issues/$($prior.number)/comments" --paginate --jq '.[].body' | Select-String -SimpleMatch $marker
        if (-not $seen) {
            $note = "$marker`nwindows-rs ``master`` is now at [``$short``](https://github.com/microsoft/windows-rs/commit/$NewRef). This branch has commits that aren't the bot's, so the weekly run left it alone. To take the newer commit, set ``$refFile`` to it here."
            gh pr comment $prior.number --repo $Repo --body $note
        }
    }
    exit 0
}

# ── Push the bump (or keep the branch as it is) ──────────────────────────────────
if ($action -eq 'push') {
    Set-Content -LiteralPath $refFile -Value (Set-PerfRustRef -Text $text -NewRef $NewRef) -NoNewline
    git config user.name $script:RustRefBotName
    git config user.email $script:RustRefBotEmail
    git checkout -q -B $Branch
    git add $refFile
    git commit -q -m "perf-ci: bump the Rust reference to windows-rs $short" -m "Pins tests/stress_perf/ci/rust-ref.txt to microsoft/windows-rs@$NewRef. Opened by perf-rust-ref-bump.yml."
    # Leased to the head inspected above (or to "no branch" when there was none).
    $lease = if ($branchExists) { $branchSha } else { '' }
    git push "--force-with-lease=refs/heads/${Branch}:$lease" origin "HEAD:refs/heads/$Branch"
} else {
    # No push, so no lease protects this path. If someone pushed after the inspection above,
    # $emails no longer describes the head, so don't overwrite the PR's body or draft state.
    $nowSha = ((git ls-remote origin "refs/heads/$Branch") -join "`n" -split '\s+')[0]
    if ($nowSha -cne $branchSha) {
        $msg = "$Branch moved from $branchSha to $(if ($nowSha) { $nowSha } else { 'nothing' }) during this run, so the PR was left alone. The next run re-inspects it."
        Write-Host "::warning::$msg"
        Add-Summary @('## Perf Rust reference bump', '', $msg)
        exit 0
    }
    Write-Host "$Branch already proposes $NewRef on top of $DefaultBranch. Keeping its head."
}

# ── Open or refresh the PR, else the tracking issue ──────────────────────────────
$title = "perf-ci: bump the Rust reference to windows-rs $short"
$body = Format-RustRefBumpBody -Changes $changes -Smoke $smoke -Branch $Branch -RunUrl $RunUrl
Set-Content -LiteralPath 'pr-body.md' -Value $body -Encoding utf8
$compareUrl = "$ServerUrl/$Repo/compare/$DefaultBranch...$Branch`?expand=1"
$status = if ($validated) { '✅ Smoke run passed.' } else { '❌ Smoke run failed, so the PR opens as a draft.' }
Add-Summary @('## Perf Rust reference bump', '', "Proposes windows-rs $NewRef. $status", '', "**[Open the pull request]($compareUrl)**")

function Sync-Pr([int]$Number) {
    gh pr edit $Number --repo $Repo --title $title --body-file pr-body.md
    try {
        if ($validated) { gh pr ready $Number --repo $Repo } else { gh pr ready $Number --repo $Repo --undo }
    } catch { Write-Host "Draft-state toggle skipped: $($_.Exception.Message)" }
}

function New-BumpPr {
    $draft = @(); if (-not $validated) { $draft = @('--draft') }
    gh pr create --repo $Repo --base $DefaultBranch --head $Branch --title $title --body-file pr-body.md --label performance --label ci @draft
}

$prOk = $false
try {
    if ($prior -and $prior.state -eq 'OPEN') {
        Write-Host "Refreshing open PR #$($prior.number)."
        Sync-Pr $prior.number
    } elseif ($prior -and $prior.state -eq 'CLOSED' -and $action -eq 'refresh') {
        # Same head as when it was closed, so it can be reopened; else open a new one.
        try {
            gh pr reopen $prior.number --repo $Repo
            Write-Host "Reopened PR #$($prior.number)."
            Sync-Pr $prior.number
        } catch {
            Write-Host "Reopen failed ($($_.Exception.Message)); opening a new PR."
            New-BumpPr
        }
    } else {
        New-BumpPr
    }
    $prOk = $true
} catch {
    Write-Host "Could not open or refresh a PR from Actions ($($_.Exception.Message))."
}

if ($prOk) {
    Close-TrackingIssue 'the bump is now tracked by an open pull request.'
} else {
    # Actions may not be allowed to create PRs in this repo. Issues aren't covered by that
    # policy, so leave a one-click link that opens the PR, with the same details.
    try {
        $open = @(gh issue list --repo $Repo --state open --search "`"$IssueTitle`" in:title" --json number,title | ConvertFrom-Json)
        $issue = $open | Where-Object { $_.title -eq $IssueTitle } | Select-Object -First 1
        if ($issue) {
            $num = $issue.number
        } else {
            $created = gh issue create --repo $Repo --title $IssueTitle --body 'Preparing the Rust reference bump.' --label performance --label ci
            $num = [regex]::Match(($created -join "`n"), '/issues/(\d+)').Groups[1].Value
            if (-not $num) { throw "Could not parse the new issue number from: $created" }
        }
        $checklist = (Format-RustRefBumpChecklist -Branch $Branch) -join "`n"
        $prBody = "Bumps the /perf Rust reference to microsoft/windows-rs@$NewRef.`n`nCloses #$num, which has the smoke result and the reactor_perf diff.`n`n### Review checklist`n`n$checklist"
        $link = "$compareUrl&title=$([Uri]::EscapeDataString($title))&body=$([Uri]::EscapeDataString($prBody))"
        $lines = @(
            "The weekly Rust reference bump pushed ``$Branch``, but GitHub Actions can't open pull requests in this repo, so someone has to open it.",
            '',
            "### ▶ [Open the pull request]($link)",
            "Its body already has the review checklist, and merging it closes this issue.",
            '',
            '---',
            '',
            $body
        )
        Set-Content -LiteralPath 'issue-body.md' -Value $lines -Encoding utf8
        gh issue edit $num --repo $Repo --body-file issue-body.md
        Write-Host "Tracking issue #$num is up to date."
    } catch {
        Write-Host "::warning::Could not open a PR or a tracking issue ($($_.Exception.Message)). The bump is on $Branch. Open it here: $compareUrl"
    }
}
Remove-Item -LiteralPath 'pr-body.md', 'issue-body.md' -ErrorAction SilentlyContinue
exit 0
