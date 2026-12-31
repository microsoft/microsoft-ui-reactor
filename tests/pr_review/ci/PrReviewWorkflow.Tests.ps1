<#
.SYNOPSIS
    Dependency-free tests for the inline scripts in .github/workflows/pr-review.md, the
    always-on PR review workflow.

.DESCRIPTION
    A change to that workflow can't be fully tried on its own PR, so these tests are the
    main check before it merges. They slice the real `run: |` blocks out of pr-review.md
    and run them under bash:

      - the gate that decides whether to review (kill switch, PR state, dedupe, size)
      - the step that decides whether to post or only preview
      - the step that captures the PR for the reviewers

    A fake `gh` on PATH serves canned JSON through the real `jq`, using the filter the
    script passed, so the filters are tested too. The capture test uses real git against
    a throwaway repository. Needs bash, jq and git (all on ubuntu-latest; on Windows
    install Git for Windows and put jq on PATH). No network.

    Run locally:  pwsh tests/pr_review/ci/PrReviewWorkflow.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:Pass = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -ceq $Actual) { $script:Pass++ }
    else { $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]") }
}
function Assert-Contains {
    param([string]$Haystack, [string]$Needle, [string]$Message)
    if ($Haystack.Contains($Needle)) { $script:Pass++ }
    else { $script:Failures.Add("$Message`n    missing: [$Needle]`n    in:      [$Haystack]") }
}
function Assert-True { param([bool]$Condition, [string]$Message) Assert-Equal $true $Condition $Message }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..' '..' '..')).Path
$workflows = Join-Path $repoRoot '.github' 'workflows'
$source = (Get-Content (Join-Path $workflows 'pr-review.md') -Raw).Replace("`r`n", "`n")
$lock = (Get-Content (Join-Path $workflows 'pr-review.lock.yml') -Raw).Replace("`r`n", "`n")

$bash = if ($IsWindows) { Join-Path $env:ProgramFiles 'Git\bin\bash.exe' } else { 'bash' }
if (-not (Get-Command jq -ErrorAction SilentlyContinue)) { Write-Host 'jq is not on PATH.' -ForegroundColor Red; exit 1 }

$noBom = [System.Text.UTF8Encoding]::new($false)
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) ('pr-review-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $tmp 'bin') | Out-Null
function ConvertTo-UnixPath([string]$Path) { $Path.Replace('\', '/') }
function Write-Text([string]$Path, [string]$Text) { [System.IO.File]::WriteAllText($Path, $Text.Replace("`r`n", "`n"), $noBom) }

# Writes the script of the step called $Name, without its YAML indentation, to a file.
function Get-StepScript([string]$Name) {
    $lines = $source.Split("`n")
    $i = 0
    while ($i -lt $lines.Count -and $lines[$i].Trim() -cne "- name: $Name") { $i++ }
    while ($i -lt $lines.Count -and $lines[$i].Trim() -cne 'run: |') { $i++ }
    if ($i -ge $lines.Count) { throw "pr-review.md has no script step named '$Name'." }
    $indent = $lines[$i].Length - $lines[$i].TrimStart().Length + 2
    $body = [System.Collections.Generic.List[string]]::new()
    for ($i++; $i -lt $lines.Count; $i++) {
        if ($lines[$i].Trim() -and -not $lines[$i].StartsWith(' ' * $indent)) { break }
        $body.Add($(if ($lines[$i].Length -ge $indent) { $lines[$i].Substring($indent) } else { '' }))
    }
    $path = Join-Path $tmp (($Name -replace '\W+', '-') + '.sh')
    Write-Text $path ($body -join "`n")
    return $path
}

# Endpoints map to files in $GH_STUB_DIR. A missing file is an API error: like the real
# gh, the stub then prints the error JSON on stdout and exits 1.
Write-Text (Join-Path $tmp 'bin' 'gh') (@(
        '#!/usr/bin/env bash'
        'filter=.; endpoint=; query='
        'while [ $# -gt 0 ]; do'
        '  case "$1" in'
        '    --jq) filter="$2"; shift ;;'
        '    -f|-F) if [[ "$2" == query=* ]]; then query="$2"; fi; shift ;;'
        '    repos/*|graphql) endpoint="$1" ;;'
        '  esac'
        '  shift'
        'done'
        'echo "$endpoint" >> "$GH_STUB_DIR/calls"'
        'case "$endpoint" in'
        '  */files\?*) file=files.json ;;'
        '  */reviews\?*) file=reviews.json ;;'
        '  */compare/*) file=compare.json ;;'
        '  graphql) file=threads.json ;;'
        '  *) file=pr.json ;;'
        'esac'
        'if [ ! -f "$GH_STUB_DIR/$file" ]; then echo ''{"message":"Server Error"}''; exit 1; fi'
        '# Like the real API, return only the comments the query asked for.'
        'if [[ "$query" =~ comments\((first|last):\ ([0-9]+)\) ]]; then'
        '  if [ "${BASH_REMATCH[1]}" = first ]; then range=":${BASH_REMATCH[2]}"; else range="-${BASH_REMATCH[2]}:"; fi'
        '  jq ".data.repository.pullRequest.reviewThreads.nodes[].comments.nodes |= .[$range]" "$GH_STUB_DIR/$file" > "$GH_STUB_DIR/page.json"'
        '  file=page.json'
        'fi'
        'jq -r "$filter" "$GH_STUB_DIR/$file"'
        ''
    ) -join "`n")
if ($IsWindows) {
    # jq.exe writes CRLF unless told not to.
    Write-Text (Join-Path $tmp 'bin' 'jq') ("#!/usr/bin/env bash`nexec '$(ConvertTo-UnixPath (Get-Command jq).Source)' -b `"`$@`"`n")
}
else { & chmod +x (Join-Path $tmp 'bin' 'gh') }

$head = 'a' * 40
$base = 'b' * 40
$other = 'c' * 40
$repo = 'microsoft/microsoft-ui-reactor'
$marker = '[gh-aw-workflow-call-id]: # "microsoft%2Fmicrosoft-ui-reactor%2Fpr-review"'

function Merge-Table([hashtable]$Base, [hashtable]$Change) {
    $merged = $Base.Clone()
    foreach ($k in $Change.Keys) { $merged[$k] = $Change[$k] }
    return $merged
}
function New-Pr([hashtable]$Change = @{}) {
    Merge-Table @{
        number = 7; title = 'T'; body = 'B'; state = 'open'; draft = $false; labels = @()
        user = @{ login = 'dev'; type = 'User' }
        head = @{ sha = $head; ref = 'topic'; repo = @{ full_name = $repo } }
        base = @{ sha = $base; ref = 'main' }
    } $Change
}
function New-Review([hashtable]$Change = @{}) {
    Merge-Table @{ id = 99; user = @{ login = 'github-actions[bot]' }; commit_id = $head; state = 'COMMENTED'; body = "Review`n`n$marker" } $Change
}
function New-File([string]$Name, [int]$Lines = 1) { @{ filename = $Name; status = 'modified'; additions = $Lines; deletions = 0 } }

# Runs a step script. $Api holds the canned responses; a $null entry makes that request fail.
function Invoke-Step([string]$Script, [hashtable]$Variables, [hashtable]$Api) {
    $dir = Join-Path $tmp ([Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $dir | Out-Null
    foreach ($k in $Api.Keys) {
        if ($null -ne $Api[$k]) { Write-Text (Join-Path $dir "$k.json") (ConvertTo-Json -InputObject $Api[$k] -Depth 9) }
    }
    foreach ($f in 'output', 'env', 'summary', 'calls') { Write-Text (Join-Path $dir $f) '' }
    $all = Merge-Table @{
        GH_TOKEN = 'x'; REPO = $repo; GH_STUB_DIR = ConvertTo-UnixPath $dir
        GITHUB_OUTPUT = ConvertTo-UnixPath (Join-Path $dir 'output'); GITHUB_ENV = ConvertTo-UnixPath (Join-Path $dir 'env')
        GITHUB_STEP_SUMMARY = ConvertTo-UnixPath (Join-Path $dir 'summary')
        PATH = (Join-Path $tmp 'bin') + [IO.Path]::PathSeparator + $env:PATH
    } $Variables
    $saved = @{}
    foreach ($k in $all.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k) }
    try {
        foreach ($k in $all.Keys) { [Environment]::SetEnvironmentVariable($k, [string]$all[$k]) }
        $log = & $bash (ConvertTo-UnixPath $Script) 2>&1 | Out-String
        $exit = $LASTEXITCODE
    }
    finally { foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) } }
    $outputs = @{}
    foreach ($line in @(Get-Content (Join-Path $dir 'output'))) { $k, $v = $line.Split('=', 2); $outputs[$k] = $v }
    [pscustomobject]@{
        Exit = $exit; Log = $log; Outputs = $outputs
        Env = [System.IO.File]::ReadAllText((Join-Path $dir 'env'))
        Summary = [System.IO.File]::ReadAllText((Join-Path $dir 'summary'))
        Calls = @(Get-Content (Join-Path $dir 'calls')).Count
    }
}

try {
    # ── The gate. Each case changes one thing from a baseline that gets reviewed. ──
    $gate = Get-StepScript 'Decide'
    $manual = @{ EVENT_NAME = 'workflow_dispatch'; EVENT_PR = ''; EVENT_HEAD_SHA = ''; INPUT_PR = '7' }
    function Invoke-Gate([hashtable]$Variables = @{}, [hashtable]$Api = @{}) {
        $v = Merge-Table @{
            EVENT_NAME = 'pull_request'; EVENT_PR = '7'; EVENT_HEAD_SHA = $head; INPUT_PR = ''; FORCE_LARGE = ''
            MODE = 'comment'; MAX_FILES = '50'; MAX_LINES = '4000'
        } $Variables
        Invoke-Step $gate $v (Merge-Table @{ pr = New-Pr; reviews = @(); files = @(New-File 'src/A.cs' 10) } $Api)
    }
    function Assert-Gate($Result, [string]$Expected, [string]$Reason, [string]$Case) {
        Assert-Equal 0 $Result.Exit "gate, ${Case}: exit code. $($Result.Log)"
        Assert-Equal $Expected $Result.Outputs['should_review'] "gate, ${Case}: should_review"
        Assert-Contains $Result.Summary $Reason "gate, ${Case}: summary"
    }

    $r = Invoke-Gate
    Assert-Gate $r 'true' 'Reviewing PR #7' 'baseline'
    Assert-Equal $head $r.Outputs['head_sha'] 'gate, baseline: head_sha'
    Assert-Equal $base $r.Outputs['base_sha'] 'gate, baseline: base_sha'
    $generated = $r.Outputs['generated']

    foreach ($mode in '', 'off', 'bogus') {
        $r = Invoke-Gate @{ MODE = $mode }
        Assert-Gate $r 'false' 'PR_REVIEW_MODE' "mode '$mode'"
        Assert-Equal 0 $r.Calls "gate, mode '$mode': makes no API calls"
    }
    Assert-Equal 'observe' (Invoke-Gate @{ MODE = 'observe' }).Outputs['mode'] 'gate: passes observe on'

    Assert-Gate (Invoke-Gate -Api @{ pr = New-Pr @{ state = 'closed' } }) 'false' 'not open' 'closed'
    Assert-Gate (Invoke-Gate -Api @{ pr = New-Pr @{ draft = $true } }) 'false' 'draft' 'draft'
    Assert-Gate (Invoke-Gate -Api @{ pr = New-Pr @{ labels = @(@{ name = 'skip-agent-review' }) } }) 'false' 'label' 'skip label'
    Assert-Gate (Invoke-Gate -Api @{ pr = New-Pr @{ labels = @(@{ name = 'bug' }) } }) 'true' 'Reviewing' 'another label'
    Assert-Gate (Invoke-Gate @{ EVENT_HEAD_SHA = $other }) 'false' 'moved to' 'superseded push'

    $bot = New-Pr @{ user = @{ login = 'dependabot[bot]'; type = 'Bot' } }
    $fork = New-Pr @{ head = @{ sha = $head; ref = 'topic'; repo = @{ full_name = 'someone/fork' } } }
    Assert-Gate (Invoke-Gate -Api @{ pr = $bot }) 'false' 'bot' 'bot PR'
    Assert-Gate (Invoke-Gate $manual @{ pr = $bot }) 'true' 'Reviewing' 'bot PR, manual run'
    Assert-Gate (Invoke-Gate -Api @{ pr = $fork }) 'false' 'fork' 'fork PR'
    Assert-Gate (Invoke-Gate $manual @{ pr = $fork }) 'true' 'Reviewing' 'fork PR, manual run'

    foreach ($bad in '#7', '7;id', '') {
        $r = Invoke-Gate (Merge-Table $manual @{ INPUT_PR = $bad })
        Assert-Equal 1 $r.Exit "gate, pr_number '$bad': fails the run"
        Assert-Equal 0 $r.Calls "gate, pr_number '$bad': makes no API calls"
    }

    # Dedupe needs all three: our bot, this commit and this workflow's marker.
    Assert-Gate (Invoke-Gate -Api @{ reviews = @((New-Review), (New-Review @{ id = 100 })) }) 'false' '(99)' 'already reviewed'
    Assert-Gate (Invoke-Gate -Api @{ reviews = @(New-Review @{ user = @{ login = 'someone' } }) }) 'true' 'Reviewing' 'marker from another author'
    Assert-Gate (Invoke-Gate -Api @{ reviews = @(New-Review @{ commit_id = $other }) }) 'true' 'Reviewing' 'review of an older commit'
    Assert-Gate (Invoke-Gate -Api @{ reviews = @(New-Review @{ body = "Mentions $head" }) }) 'true' 'Reviewing' 'review by another workflow'
    Assert-Gate (Invoke-Gate -Api @{ reviews = @(New-Review @{ body = $null }) }) 'true' 'Reviewing' 'review without a body'

    # The size check.
    $fifty = @(1..50 | ForEach-Object { New-File "src/F$_.cs" })
    $extra = @(New-File 'src/Extra.cs')
    $noise = @((New-File 'docs/guide/a.md' 9000), (New-File 'skills/reactor.api.txt' 9000))
    Assert-Gate (Invoke-Gate -Api @{ files = $fifty + $noise }) 'true' '50 files, 50 lines' '50 files plus generated ones'
    Assert-Gate (Invoke-Gate -Api @{ files = $fifty + $extra }) 'false' '51 files' '51 files'
    Assert-Gate (Invoke-Gate @{ FORCE_LARGE = 'true' } @{ files = $fifty + $extra }) 'true' 'Reviewing' '51 files, forced'
    Assert-Gate (Invoke-Gate -Api @{ files = @(New-File 'src/A.cs' 4001) }) 'false' '4001 lines' '4001 lines'
    Assert-Gate (Invoke-Gate -Api @{ files = $noise }) 'false' 'only generated' 'only generated files'
    foreach ($limit in 'MAX_FILES', 'MAX_LINES') {
        $r = Invoke-Gate @{ $limit = '4k' } @{ files = @(1..51 | ForEach-Object { New-File "src/F$_.cs" 100 }) }
        Assert-Gate $r 'false' '(limit 50 / 4000)' "$limit '4k'"
        Assert-Contains $r.Log "::warning::PR_REVIEW_$limit" "gate, $limit '4k': warns"
    }

    # A failed request must fail the job, not look like a small or generated-only PR.
    foreach ($request in 'pr', 'reviews', 'files') {
        $r = Invoke-Gate -Api @{ $request = $null }
        Assert-True ($r.Exit -ne 0) "gate, $request request fails: the job fails"
        Assert-Equal $null $r.Outputs['should_review'] "gate, $request request fails: decides nothing"
    }

    # ── The generated-file list. Every file tools/Reactor.ModifierGen writes must be on it. ──
    $emitter = Get-Content (Join-Path $repoRoot 'tools' 'Reactor.ModifierGen' 'ModifierEmitter.cs') -Raw
    $emitted = @([regex]::Matches($emitter, 'const string \w+Path = "([^"]+)"') | ForEach-Object { $_.Groups[1].Value })
    Assert-True ($emitted.Count -ge 8) "generated list: found ModifierGen's output paths (got $($emitted.Count))"
    foreach ($path in $emitted) { Assert-True ($path -cmatch $generated) "generated list: covers $path" }
    foreach ($path in 'src/Reactor/Core/Reconciler.cs', '.github/workflows/pr-review.md', '.github/workflows/other.lock.yml', 'x/skills/reactor.api.txt') {
        Assert-True ($path -cnotmatch $generated) "generated list: does not hide $path"
    }

    # ── Post or preview. ──
    $publish = Get-StepScript 'Decide whether to post or only preview'
    function Invoke-Publish([string]$Mode = 'comment', [hashtable]$Api = @{}) {
        Invoke-Step $publish @{ MODE = $Mode; PR_NUMBER = '7'; HEAD_SHA = $head } (Merge-Table @{ pr = New-Pr; reviews = @() } $Api)
    }
    $post = "GH_AW_SAFE_OUTPUTS_STAGED=false`n"
    $preview = "GH_AW_SAFE_OUTPUTS_STAGED=true`n"
    Assert-Equal $post (Invoke-Publish).Env 'publish: comment mode posts'
    foreach ($mode in 'observe', '') { Assert-Equal $preview (Invoke-Publish $mode).Env "publish: mode '$mode' only previews" }
    Assert-Equal $preview (Invoke-Publish -Api @{ reviews = @(New-Review) }).Env 'publish: previews when this head has a review'
    Assert-Equal $post (Invoke-Publish -Api @{ reviews = @(New-Review @{ commit_id = $other }) }).Env 'publish: a review of another commit does not count'
    Assert-Equal $preview (Invoke-Publish -Api @{ pr = New-Pr @{ state = 'closed' } }).Env 'publish: previews when the PR was closed'
    Assert-Equal $preview (Invoke-Publish -Api @{ pr = New-Pr @{ labels = @(@{ name = 'skip-agent-review' }) } }).Env 'publish: previews when the label was added'
    foreach ($request in 'pr', 'reviews') {
        Assert-True ((Invoke-Publish -Api @{ $request = $null }).Exit -ne 0) "publish: a failed $request request fails the job before anything is posted"
    }

    # ── Capture, against a real repository. ──
    function Invoke-Git {
        $o = & git -c user.name=t -c user.email=t@example.com -c core.autocrlf=false -c commit.gpgsign=false @args 2>&1
        if ($LASTEXITCODE) { throw "git $args`n$o" }
        return $o
    }
    $origin = Join-Path $tmp 'origin' "$repo.git"
    $work = Join-Path $tmp 'work'
    New-Item -ItemType Directory -Path $origin, $work | Out-Null
    Invoke-Git init -q --bare $origin
    Invoke-Git config --file (Join-Path $origin 'config') uploadpack.allowAnySHA1InWant true
    Invoke-Git init -q $work
    Write-Text (Join-Path $work 'a.txt') "one`n"
    Invoke-Git -C $work add .
    Invoke-Git -C $work commit -q -m base
    $mergeBase = [string](Invoke-Git -C $work rev-parse HEAD)
    Write-Text (Join-Path $work 'a.txt') "two`n"
    New-Item -ItemType Directory -Path (Join-Path $work 'docs' 'guide') | Out-Null
    Write-Text (Join-Path $work 'docs' 'guide' 'g.md') "generated`n"
    Invoke-Git -C $work add .
    Invoke-Git -C $work commit -q -m head
    $prHead = [string](Invoke-Git -C $work rev-parse HEAD)
    Invoke-Git -C $work push -q $origin HEAD:refs/heads/topic

    $workspace = Join-Path $tmp 'workspace'
    $captured = Join-Path $workspace '.pr-review'
    New-Item -ItemType Directory -Path $captured | Out-Null
    Invoke-Git init -q $workspace
    Write-Text (Join-Path $captured 'planted.txt') 'x'
    $comments = @(1..100 | ForEach-Object { @{ body = "comment $_" } }) + @(@{ body = 'Not changing: settled' })
    $thread = @{ isResolved = $true; isOutdated = $true; path = 'a.txt'; line = $null; originalLine = 3; comments = @{ nodes = $comments } }
    $r = Invoke-Step (Get-StepScript 'Capture PR context for the reviewers') @{
        GITHUB_WORKSPACE = ConvertTo-UnixPath $workspace; PR_NUMBER = '7'; HEAD_SHA = $prHead; BASE_SHA = $mergeBase; GENERATED = $generated
        GIT_CONFIG_COUNT = '1'; GIT_CONFIG_KEY_0 = "url.$(ConvertTo-UnixPath (Join-Path $tmp 'origin'))/.insteadOf"; GIT_CONFIG_VALUE_0 = 'https://github.com/'
    } @{
        pr = New-Pr; compare = @{ merge_base_commit = @{ sha = $mergeBase } }
        files = @((New-File 'a.txt'), (New-File 'docs/guide/g.md'))
        threads = @{ data = @{ repository = @{ pullRequest = @{ reviewThreads = @{ nodes = @($thread) } } } } }
    }
    Assert-Equal 0 $r.Exit "capture: exit code. $($r.Log)"
    if ($r.Exit -eq 0) {
        $diff = Get-Content (Join-Path $captured 'pr.diff') -Raw
        Assert-Contains $diff '+two' 'capture: the diff has the change'
        Assert-True (-not $diff.Contains('docs/guide/g.md')) 'capture: the diff leaves generated files out'
        Assert-Contains (Get-Content (Join-Path $captured 'files.tsv') -Raw) "docs/guide/g.md`tgenerated" 'capture: files.tsv marks generated files'
        $threads = @(Get-Content (Join-Path $captured 'threads.json') -Raw | ConvertFrom-Json)
        Assert-Equal 3 ([int]$threads[0].originalLine) 'capture: threads keep the original line'
        Assert-Equal 'Not changing: settled' $threads[0].comments.nodes[-1].body 'capture: a long thread keeps the reply that settled it'
        Assert-True (-not (Test-Path (Join-Path $captured 'planted.txt'))) 'capture: starts from an empty folder'
    }

    # ── What the prompt tells the agent has to be acceptable to gh-aw. ──
    $pattern = [regex]::Match($lock, '\^#\?aw_\[A-Za-z0-9_\]\{\d+,\d+\}\$').Value
    Assert-True ($pattern.Length -gt 0) 'prompt: found the temporary_id pattern in the lock file'
    $ids = @([regex]::Matches($source, '\baw_\w+') | ForEach-Object Value | Sort-Object -Unique)
    Assert-True ($ids.Count -gt 0) 'prompt: has example comment IDs'
    foreach ($id in $ids) { Assert-True ($id -cmatch $pattern) "prompt: gh-aw accepts the example comment ID $id" }
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "pr-review workflow tests: $script:Pass passed, $($script:Failures.Count) failed"
if ($script:Failures.Count) {
    $script:Failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    exit 1
}
exit 0
