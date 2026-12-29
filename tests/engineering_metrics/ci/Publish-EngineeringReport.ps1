<#
.SYNOPSIS
    Puts the weekly engineering outcome report in one GitHub issue: replaces the issue's
    body with the latest report and adds a short comment with the main numbers.

.DESCRIPTION
    Posts issue.md and comment.md from Measure-EngineeringMetrics.ps1. Creates the issue
    the first time. It finds the issue by a hidden marker, and only among issues opened by
    the workflow's own account, so nobody else can point the workflow at another issue.

    Closing the issue turns the posts off. Reopening it turns them back on.

    Needs GH_TOKEN with issues: write. -WhatIf prints what it would do and posts nothing.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Repo,
    [Parameter(Mandatory)][string]$InputDir,
    [string]$Assignee = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'EngineeringMetricsLib.ps1')

if ($Repo -notmatch '^[\w.\-]+/[\w.\-]+$') { throw "Invalid repo '$Repo' (expected owner/name)." }
$bodyFile = Join-Path $InputDir 'issue.md'
$commentFile = Join-Path $InputDir 'comment.md'
foreach ($f in @($bodyFile, $commentFile)) { if (-not (Test-Path -LiteralPath $f)) { throw "Missing $f. Run Measure-EngineeringMetrics.ps1 first." } }

function Invoke-Gh {
    param([string[]]$Arguments)
    $out = & gh @Arguments
    if ($LASTEXITCODE -ne 0) { throw "gh $($Arguments[0..3] -join ' ') failed with exit code $LASTEXITCODE." }
    return $out
}

$found = @(Invoke-Gh @('api', '--paginate', "repos/$Repo/issues?creator=github-actions%5Bbot%5D&state=all&per_page=100", '--jq',
        '.[] | select(.pull_request == null) | {number, state, body}') |
    Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json } |
    Where-Object { ([string]$_.body).Contains($script:EmIssueMarker) } | Sort-Object number)
$open = @($found | Where-Object { $_.state -eq 'open' })

if ($open.Count -eq 0 -and $found.Count -gt 0) {
    Write-Host "::notice::Report issue #$($found[-1].number) is closed, so nothing was posted. Reopen it to resume the weekly updates."
    return
}

if ($open.Count -gt 0) {
    $number = $open[-1].number
    if (-not $PSCmdlet.ShouldProcess("issue #$number", 'Update the report and add a comment')) { return }
    Invoke-Gh @('api', '-X', 'PATCH', "repos/$Repo/issues/$number", '-F', "body=@$bodyFile", '--silent') | Out-Null
} else {
    if (-not $PSCmdlet.ShouldProcess($Repo, 'Create the report issue and add a comment')) { return }
    $create = @('api', '-X', 'POST', "repos/$Repo/issues", '-f', "title=$script:EmIssueTitle", '-F', "body=@$bodyFile", '--jq', '.number')
    # Assigning subscribes that person, so they are notified of each weekly comment.
    if ($Assignee) { $create += @('-f', "assignees[]=$Assignee") }
    $number = [int](Invoke-Gh $create | Select-Object -Last 1)
}
Invoke-Gh @('api', '-X', 'POST', "repos/$Repo/issues/$number/comments", '-F', "body=@$commentFile", '--silent') | Out-Null
Write-Host "Updated https://github.com/$Repo/issues/$number"
