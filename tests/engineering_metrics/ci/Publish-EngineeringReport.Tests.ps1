<#
.SYNOPSIS
    Offline tests for Publish-EngineeringReport.ps1. A fake `gh` records every call
    and returns canned issues, so nothing is posted.

    Run locally:  pwsh tests/engineering_metrics/ci/Publish-EngineeringReport.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Fail = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    # Case-sensitive: gh's -f and -F differ.
    if ($Expected -ceq $Actual) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]") }
}

$noBom = [System.Text.UTF8Encoding]::new($false)
$scriptPath = Join-Path $PSScriptRoot 'Publish-EngineeringReport.ps1'
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('em-publish-' + [guid]::NewGuid().ToString('N'))
$bin = Join-Path $tmp 'bin'
New-Item -ItemType Directory -Path $bin | Out-Null

try {
    # A function in the child session, because cmd.exe would mangle the --jq filter on the
    # way to a .cmd shim. It logs each field with its flag: -F reads @file, -f does not.
    $fake = @"
function global:gh {
    `$a = @(`$args)
    `$x = [array]::IndexOf(`$a, '-X')
    `$verb = if (`$x -ge 0) { `$a[`$x + 1] } else { 'GET' }
    `$path = @(`$a | Where-Object { `$_ -like 'repos/*' })[0]
    `$extra = @(for (`$k = 0; `$k -lt `$a.Count; `$k++) { if (`$a[`$k] -in '-f', '-F') { "`$(`$a[`$k]) `$(`$a[`$k + 1] -replace 'body=@.*[\\/]', 'body=@')" } }) -join ' '
    `$j = [array]::IndexOf(`$a, '--jq')
    `$jq = if (`$j -ge 0) { `$a[`$j + 1] } else { '' }
    Add-Content -LiteralPath `$env:GH_LOG -Value ("`$verb `$path `$extra").Trim()
    `$global:LASTEXITCODE = 0
    if (`$env:GH_FAIL -and `$verb -eq `$env:GH_FAIL) { `$global:LASTEXITCODE = 1; return }
    if (`$verb -eq 'GET') {
        if (`$a -notcontains '--paginate' -or `$jq -ne '.[] | select(.pull_request == null) | {number, state, body}') { throw 'wrong lookup' }
        if (`$env:GH_ISSUES) { `$env:GH_ISSUES -split "``n" }
    } elseif (`$path -like '*/issues') { if (`$jq -eq '.number') { '77' } else { '{"number":77,"title":"x"}' } }
}
"@
    $runner = Join-Path $bin 'run.ps1'
    [System.IO.File]::WriteAllText($runner, "$fake`n& '$scriptPath' -Repo o/r -InputDir '$tmp' -Assignee me @args`n", $noBom)
    [System.IO.File]::WriteAllText((Join-Path $tmp 'issue.md'), 'body', $noBom)
    [System.IO.File]::WriteAllText((Join-Path $tmp 'comment.md'), 'comment', $noBom)

    function Invoke-Case {
        param([string[]]$Issues = @(), [string]$FailVerb = '', [string[]]$Extra = @())
        $env:GH_LOG = Join-Path $tmp 'gh.log'
        Set-Content -LiteralPath $env:GH_LOG -Value $null
        $env:GH_ISSUES = $Issues -join "`n"
        $env:GH_FAIL = $FailVerb
        & pwsh -NoProfile -File $runner @Extra *> $null
        $script:Exit = $LASTEXITCODE
        # Everything after the lookup.
        return (@(Get-Content -LiteralPath $env:GH_LOG | Where-Object { $_ -and $_ -notlike 'GET *' }) -join ' ; ')
    }
    $marker = '<!-- reactor-engineering-report -->'
    $mine = { param($n, $state) "{`"number`":$n,`"state`":`"$state`",`"body`":`"$marker x`"}" }
    $other = '{"number":5,"state":"open","body":"Windows NuGet updates ready to open"}'
    $post = { param($n) "POST repos/o/r/issues/$n/comments -F body=@comment.md" }

    Assert-Equal "POST repos/o/r/issues -f title=Weekly engineering report -F body=@issue.md -f assignees[]=me ; $(& $post 77)" (Invoke-Case @($other)) 'first run creates the issue, ignoring other bot issues, then comments'
    Assert-Equal "PATCH repos/o/r/issues/9 -F body=@issue.md ; $(& $post 9)" (Invoke-Case @($other, (& $mine 9 'open'))) 'later runs update the same issue'
    Assert-Equal '' (Invoke-Case @((& $mine 9 'closed'))) 'a closed issue turns the posts off'
    Assert-Equal 0 $script:Exit 'a closed issue does not fail the run'
    Assert-Equal "PATCH repos/o/r/issues/12 -F body=@issue.md ; $(& $post 12)" (Invoke-Case @((& $mine 9 'closed'), (& $mine 12 'open'))) 'an open issue wins over an older closed one'
    Assert-Equal '' (Invoke-Case @() -Extra @('-WhatIf')) '-WhatIf posts nothing'
    Assert-Equal '' (Invoke-Case @() -FailVerb 'GET') 'a failed lookup never creates a duplicate issue'
    Assert-Equal $true ($script:Exit -ne 0) 'a failed lookup fails the run'
    Assert-Equal 'PATCH repos/o/r/issues/9 -F body=@issue.md' (Invoke-Case @((& $mine 9 'open')) -FailVerb 'PATCH') 'no comment when the update failed'

    Invoke-Case @((& $mine 9 'open')) | Out-Null
    Assert-Equal 'GET repos/o/r/issues?creator=github-actions%5Bbot%5D&state=all&per_page=100' (Get-Content -LiteralPath $env:GH_LOG | Where-Object { $_ } | Select-Object -First 1) 'only issues opened by the workflow account are considered'
} finally {
    foreach ($v in 'GH_LOG', 'GH_ISSUES', 'GH_FAIL') { Remove-Item "Env:$v" -ErrorAction SilentlyContinue }
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}

Write-Host "Publish-EngineeringReport tests: $script:Pass passed, $script:Fail failed"
if ($script:Fail -gt 0) {
    foreach ($f in $script:Failures) { Write-Host "  FAIL: $f" -ForegroundColor Red }
    exit 1
}
exit 0
