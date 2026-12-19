<#
.SYNOPSIS
    Helpers for the Rust `windows-reactor` reference behind the /perf cross-framework
    column: the pinned microsoft/windows-rs commit (rust-ref.txt), the patches that let
    its `reactor_perf` harness run self-contained on a runtime-less runner, and the body
    of the weekly bump PR.

.DESCRIPTION
    Dot-source it. Both workflows share it, so a bump is validated with exactly the
    patches /perf applies:

      * perf-compare.yml ("Prepare Rust harness") calls Initialize-RustHarness.
      * perf-rust-ref-bump.yml runs Invoke-RustRefBump.ps1 (Set-RustHarnessPatches
        plus the diff summary) and Publish-RustRefBump.ps1 (Set-PerfRustRef,
        Format-RustRefBumpBody).

    Everything except Initialize-RustHarness and Set-RustHarnessPatches is pure.
    Tests: RustHarness.Tests.ps1 (headless, cross-platform, no network).
#>

$script:RustHarnessRepoUrl = 'https://github.com/microsoft/windows-rs'
$script:RustHarnessPerfPath = 'crates/tests/libs/reactor_perf'
$script:RustHarnessLibPath = 'crates/libs/reactor'
# StockDataSource is 70x70 (tests/stress_perf/SPEC.md, Grid Layout).
$script:RustHarnessGridSize = 70
# GitHub rejects PR and issue bodies over 65,536 characters. The bump body stays under
# this budget, which leaves room for the fallback issue's wrapper around it.
$script:RustHarnessMaxBodyChars = 60000
$script:RustHarnessMaxDiffChars = 30000

function Get-RustRefFilePath {
    <# Path of the pin file, next to this script. #>
    Join-Path $PSScriptRoot 'rust-ref.txt'
}

function Get-PerfRustRef {
    <#
    .SYNOPSIS
        The pinned windows-rs commit from the text of rust-ref.txt: the single line
        that is not blank and not a '#' comment, which must be a full 40-hex SHA.
    #>
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Text)
    $lines = @($Text -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -and -not $_.StartsWith('#') })
    if ($lines.Count -ne 1) { throw "rust-ref.txt must hold exactly one commit line, found $($lines.Count)." }
    if ($lines[0] -cnotmatch '^[0-9a-f]{40}$') { throw "rust-ref.txt commit line '$($lines[0])' is not a full lowercase 40-hex SHA." }
    $lines[0]
}

function Set-PerfRustRef {
    <#
    .SYNOPSIS
        rust-ref.txt text with its commit line replaced by -NewRef. Comments, line
        endings and the trailing newline are kept as they were.
    #>
    param(
        [Parameter(Mandatory)][string]$Text,
        [Parameter(Mandatory)][string]$NewRef
    )
    if ($NewRef -cnotmatch '^[0-9a-f]{40}$') { throw "New ref '$NewRef' is not a full lowercase 40-hex SHA." }
    $old = Get-PerfRustRef -Text $Text
    [regex]::Replace($Text, "(?m)^(?<pre>[ \t]*)$old(?<post>[ \t]*\r?)$", "`${pre}$NewRef`${post}")
}

function Update-RustHarnessMainRs {
    <#
    .SYNOPSIS
        Applies the /perf patches to the text of reactor_perf/src/main.rs.
    .DESCRIPTION
        * Comments out a `bootstrap()?;` call. Older pins called it to find a machine-wide
          Windows App SDK runtime, which the self-contained runner doesn't have (the exe
          then fails to load with 0xC0000135). The current pin no longer calls it.
        * Forces `const COLUMNS` / `const ROWS` to 70, the StockDataSource grid. Older pins
          were 80x60. The port's Random(42) draws from COLUMNS * ROWS, so its update
          sequence then matches the C# one too.
    .OUTPUTS
        Text, BootstrapNeutralized, GridBefore ('<cols>x<rows>' as upstream wrote it, or
        $null when the consts weren't found) and GridMatched (the patched text is 70x70).
    #>
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Source)
    $comment = '// bootstrap()?; // perf CI self-contained: reg-free manifest provides the runtime app-local; the framework-dependent bootstrapper is not staged and would fail with no machine-wide WinAppSDK runtime'
    $patched = [regex]::Replace($Source, '(?m)^(?<indent>[ \t]*)bootstrap\(\)\?;', '${indent}' + $comment)
    $cols = [regex]::Match($patched, '(?m)^[ \t]*const COLUMNS: usize = (\d+);')
    $rows = [regex]::Match($patched, '(?m)^[ \t]*const ROWS: usize = (\d+);')
    $gridBefore = if ($cols.Success -and $rows.Success) { '{0}x{1}' -f $cols.Groups[1].Value, $rows.Groups[1].Value } else { $null }
    $n = $script:RustHarnessGridSize
    $sized = [regex]::Replace($patched, '(?m)^(?<decl>[ \t]*const COLUMNS: usize = )\d+;', "`${decl}$n;")
    $sized = [regex]::Replace($sized, '(?m)^(?<decl>[ \t]*const ROWS: usize = )\d+;', "`${decl}$n;")
    [pscustomobject]@{
        Text                 = $sized
        BootstrapNeutralized = ($patched -ne $Source)
        GridBefore           = $gridBefore
        GridMatched          = ($sized -match "(?m)^[ \t]*const COLUMNS: usize = $n;" -and $sized -match "(?m)^[ \t]*const ROWS: usize = $n;")
    }
}

function Set-RustHarnessPatches {
    <#
    .SYNOPSIS
        Patches a windows-rs checkout so its `reactor_perf` harness builds self-contained
        and builds the same 70x70 grid as the C# harnesses.
    .DESCRIPTION
        build.rs becomes `windows_reactor_setup::as_self_contained()`, the upstream-supported
        setup the windows-rs reactor samples use, and main.rs gets Update-RustHarnessMainRs.
        Both are benchmark-neutral: they change runtime discovery and grid size, not the
        per-tick work. Throws when build.rs is missing. A missing main.rs or a patch that no
        longer matches only warns, so /perf still gets a Rust column it can label.
    .OUTPUTS
        MainRsFound plus the Update-RustHarnessMainRs flags.
    #>
    param([Parameter(Mandatory)][string]$RepoRoot)
    $perfDir = Join-Path $RepoRoot $script:RustHarnessPerfPath
    $buildRs = Join-Path $perfDir 'build.rs'
    if (-not (Test-Path -LiteralPath $buildRs)) { throw "reactor_perf/build.rs missing in $RepoRoot" }
    Set-Content -LiteralPath $buildRs -Value 'fn main() { windows_reactor_setup::as_self_contained(); }' -Encoding UTF8

    $mainRs = Join-Path $perfDir 'src/main.rs'
    if (-not (Test-Path -LiteralPath $mainRs)) {
        Write-Warning "reactor_perf/src/main.rs missing in $RepoRoot - Rust column may read n/a"
        return [pscustomobject]@{ MainRsFound = $false; BootstrapNeutralized = $false; GridBefore = $null; GridMatched = $false }
    }
    $r = Update-RustHarnessMainRs -Source (Get-Content -LiteralPath $mainRs -Raw)
    if ($r.BootstrapNeutralized) {
        Write-Host 'Patched main.rs: neutralized bootstrap() for the self-contained run'
    } else {
        Write-Host 'main.rs: no bootstrap() call to neutralize'
    }
    if ($r.GridMatched) {
        Write-Host "main.rs: grid is 70x70, matching StockDataSource (upstream: $($r.GridBefore))"
    } else {
        Write-Warning 'main.rs: COLUMNS/ROWS consts not found (upstream may have changed) - Rust column may not match the C# grid'
    }
    Set-Content -LiteralPath $mainRs -Value $r.Text -Encoding UTF8 -NoNewline
    [pscustomobject]@{ MainRsFound = $true; BootstrapNeutralized = $r.BootstrapNeutralized; GridBefore = $r.GridBefore; GridMatched = $r.GridMatched }
}

function Initialize-RustHarness {
    <#
    .SYNOPSIS
        Shallow-clones windows-rs at -Ref into -Dir (replacing it) and applies
        Set-RustHarnessPatches. -Ref defaults to the rust-ref.txt pin.
    #>
    param(
        [Parameter(Mandatory)][string]$Dir,
        [string]$Ref
    )
    if (-not $Ref) { $Ref = Get-PerfRustRef -Text (Get-Content -LiteralPath (Get-RustRefFilePath) -Raw) }
    if (Test-Path -LiteralPath $Dir) { Remove-Item -LiteralPath $Dir -Recurse -Force }
    New-Item -ItemType Directory -Path $Dir | Out-Null
    git -C $Dir init -q
    git -C $Dir remote add origin $script:RustHarnessRepoUrl
    git -C $Dir fetch --depth 1 origin $Ref 2>&1 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "git fetch of windows-rs@$Ref failed (exit $LASTEXITCODE)" }
    git -C $Dir checkout -q FETCH_HEAD
    if ($LASTEXITCODE -ne 0) { throw "git checkout of windows-rs@$Ref failed (exit $LASTEXITCODE)" }
    Write-Host "windows-rs@$Ref checked out at $Dir"
    Set-RustHarnessPatches -RepoRoot $Dir
}

function Get-MarkdownFence {
    <# A backtick fence longer than any backtick run in -Text, so the text can't close it. #>
    param([AllowEmptyString()][string]$Text)
    $longest = 0
    foreach ($m in [regex]::Matches([string]$Text, '`+')) { if ($m.Length -gt $longest) { $longest = $m.Length } }
    '`' * [math]::Max(3, $longest + 1)
}

function ConvertTo-RustSafeMarkdown {
    <#
    .SYNOPSIS
        Upstream text made safe for this repo's markdown. `#123` becomes
        microsoft/windows-rs#123 (a bare number would link an issue here), closing
        keywords (fixes, closes, resolves...) are broken up so merging the bump can't close
        anything here, `@` can't mention anyone, `[`, `]` and `<` can't form links or HTML,
        and newlines collapse.
    #>
    param([AllowEmptyString()][string]$Text)
    $zw = [string][char]0x200B
    $t = ([string]$Text -replace '[\r\n]+', ' ').Trim()
    $t = [regex]::Replace($t, '(?<![\w/])#(\d+)', 'microsoft/windows-rs#$1')
    $t = [regex]::Replace($t, '(?i)\b(?<first>c)(?<rest>lose[sd]?)\b|\b(?<first>f)(?<rest>ix(?:e[sd])?)\b|\b(?<first>r)(?<rest>esolve[sd]?)\b', { param($m) $m.Groups['first'].Value + $zw + $m.Groups['rest'].Value })
    $t = $t -replace '@', ('@' + $zw)
    $t = $t -replace '\[', '\[' -replace '\]', '\]' -replace '<', '&lt;'
    $t
}

function Limit-RustText {
    <# -Text cut to -Max characters, with a marker when it was cut. #>
    param([AllowEmptyString()][string]$Text, [int]$Max)
    if ([string]$Text -and $Text.Length -gt $Max) { return $Text.Substring(0, [math]::Max(0, $Max)) + ' [...]' }
    [string]$Text
}

function Format-RustSmokeNumber {
    param($Value, [int]$Digits = 1)
    $d = 0.0
    if ($null -eq $Value -or -not [double]::TryParse([string]$Value, [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$d)) { return 'n/a' }
    $d.ToString("F$Digits", [System.Globalization.CultureInfo]::InvariantCulture)
}

function Get-RustProp {
    <# Property of a deserialized JSON object, or $null when it's absent (StrictMode-safe). #>
    param($Object, [string]$Name)
    if ($null -eq $Object) { return $null }
    $p = $Object.PSObject.Properties[$Name]
    if ($p) { return $p.Value }
    $null
}

function Format-RustRefBumpChecklist {
    <# The bump PR's review checklist, as markdown lines. #>
    param([Parameter(Mandatory)][string]$Branch)
    @(
        '- [ ] Read the `reactor_perf` changes. If `src/main.rs` changed the tree it builds, realign `StressPerf.Direct`, `StressPerf.Reactor`, `StressPerf.ReactorOptimized` and `tests/stress_perf/SPEC.md` (Grid Layout) in this PR. Compare grid size, window size and mode, root layout and scroll host, cell properties, and per-tick writes.'
        '- [ ] If `src/tasks.rs` or `src/contexts.rs` changed, realign `StressPerf.LightUi` (tree, script, timing boundary and report columns; see its README).'
        "- [ ] Run /perf with this branch's workflow: ``gh workflow run perf-compare.yml --ref $Branch -f pr_number=<this PR>``. A ``/perf`` comment runs the default branch's workflow, which still measures the old pin."
        '- [ ] Note in the merge commit that the Rust column baseline resets (and the StocksGrid one too, if the C# harnesses were realigned).'
    )
}

function Format-RustRefBumpBody {
    <#
    .SYNOPSIS
        Markdown body of the rust-ref.txt bump PR (and its fallback tracking issue).
    .PARAMETER Changes
        The `changes` object Invoke-RustRefBump.ps1 emits: oldRef, newRef, isAncestor,
        totalCommits, reactorCommits, perfCommits[{sha,subject}], diffStat, diff,
        diffTruncated, mainRsChanged, patch{mainRsFound,bootstrapNeutralized,gridBefore,gridMatched}.
    .PARAMETER Smoke
        rust-smoke.json from `Run-PerfBenchmark.ps1 -RustSmoke`, or $null when it didn't run.
    #>
    param(
        [Parameter(Mandatory)]$Changes,
        $Smoke,
        [Parameter(Mandatory)][string]$Branch,
        [string]$RunUrl
    )
    $old = [string](Get-RustProp $Changes 'oldRef'); $new = [string](Get-RustProp $Changes 'newRef')
    foreach ($r in $old, $new) { if ($r -cnotmatch '^[0-9a-f]{40}$') { throw "Changes carry an invalid ref '$r'." } }
    $repo = $script:RustHarnessRepoUrl
    $perf = $script:RustHarnessPerfPath
    $link = { param($sha) "[``$($sha.Substring(0, 9))``]($repo/commit/$sha)" }
    $count = { param($v) if ($null -eq $v) { 'n/a' } else { [string][int]$v } }

    $b = [System.Collections.Generic.List[string]]::new()
    $b.Add('Bumps the Rust `windows-reactor` reference behind the `/perf` cross-framework column (`tests/stress_perf/ci/rust-ref.txt`) to a newer microsoft/windows-rs commit. Opened by `.github/workflows/perf-rust-ref-bump.yml`.')
    $b.Add('')
    $b.Add('| | windows-rs |')
    $b.Add('|---|---|')
    $b.Add("| From | $(& $link $old) |")
    $b.Add("| To | $(& $link $new) |")
    $isAncestor = [bool](Get-RustProp $Changes 'isAncestor')
    if ($isAncestor) {
        $b.Add("| Commits | $(& $count (Get-RustProp $Changes 'totalCommits')) ([compare]($repo/compare/$old...$new)) |")
        $b.Add("| ``$($script:RustHarnessLibPath)`` commits | $(& $count (Get-RustProp $Changes 'reactorCommits')) |")
        $b.Add("| ``$perf`` commits | $(@(Get-RustProp $Changes 'perfCommits').Where({ $_ }).Count) |")
    } else {
        $b.Add("| Commits | n/a, the old pin isn't an ancestor of the new one ([compare]($repo/compare/$old...$new)) |")
    }
    $b.Add('')

    $b.Add('### Smoke run')
    $b.Add('')
    $b.Add('_The build under test reports this result, so treat it as a signal, not proof._')
    $b.Add('')
    $smokeOk = [bool](Get-RustProp $Smoke 'ok')
    if ($null -eq $Smoke) {
        $b.Add('⚠️ The smoke run did not report a result. See the workflow run.')
    } elseif ($smokeOk) {
        $m = Get-RustProp $Smoke 'metrics'
        $b.Add(('✅ `test_reactor_perf` built and ran headless (`--percent {0} --duration {1}`): {2} renders in {3} s ({4}/s), Avg Reconcile {5} ms, Avg Diff {6} ms, Avg Memory {7} MB. Every field PerfLib reads from its report is present.' -f `
            (Format-RustSmokeNumber (Get-RustProp $Smoke 'percent') 0), (Format-RustSmokeNumber (Get-RustProp $Smoke 'duration') 0),
            (Format-RustSmokeNumber (Get-RustProp $m 'TotalRenders') 0), (Format-RustSmokeNumber (Get-RustProp $m 'DurationSeconds') 1),
            (Format-RustSmokeNumber (Get-RustProp $m 'RendersPerSec') 1), (Format-RustSmokeNumber (Get-RustProp $m 'AvgReconcileMs') 2),
            (Format-RustSmokeNumber (Get-RustProp $m 'AvgDiffMs') 2), (Format-RustSmokeNumber (Get-RustProp $m 'AvgMemoryMB') 1)))
    } else {
        # The smoke JSON comes from the step that ran upstream code, so only known stage
        # names and field-shaped `missing` entries are rendered verbatim.
        $stage = [string](Get-RustProp $Smoke 'stage')
        if ($stage -notin 'setup', 'build', 'stage', 'run', 'report') { $stage = 'unknown' }
        $err = ConvertTo-RustSafeMarkdown (Limit-RustText ([string](Get-RustProp $Smoke 'error')) 1000)
        $missing = @(Get-RustProp $Smoke 'missing') | Where-Object { $_ -is [string] -and $_ -cmatch '^[A-Za-z.]{1,40}$' }
        $line = "❌ The smoke run failed at the ``$stage`` stage"
        if ($err) { $line += ": $err" }
        if ($missing) {
            $names = @($missing | ForEach-Object { '`' + $_ + '`' }) -join ', '
            $line += " Missing report fields: $names."
        }
        $b.Add($line)
        $b.Add('This PR opens as a draft. The /perf Rust column would read n/a at this ref until the prep step in `tests/stress_perf/ci/RustHarness.ps1` or the staging in `Run-PerfBenchmark.ps1` is fixed.')
        $tail = [string](Get-RustProp $Smoke 'logTail')
        if ($tail) {
            $tail = ConvertTo-RustSafeLog (Limit-RustText $tail 6000)
            $f = Get-MarkdownFence $tail
            $b.Add('')
            $b.Add('<details><summary>Log tail</summary>')
            $b.Add('')
            $b.Add($f)
            $b.Add($tail)
            $b.Add($f)
            $b.Add('</details>')
        }
    }
    $b.Add('')

    $patch = Get-RustProp $Changes 'patch'
    $gridBefore = [string](Get-RustProp $patch 'gridBefore')
    $boot = if ([bool](Get-RustProp $patch 'bootstrapNeutralized')) { 'commented out a `bootstrap()?;` call' } else { 'no `bootstrap()` call to comment out' }
    $grid = if (-not [bool](Get-RustProp $patch 'mainRsFound')) { '`src/main.rs` not found' }
            elseif (-not $gridBefore) { '⚠️ `COLUMNS`/`ROWS` consts not found, so the grid could not be checked' }
            elseif ($gridBefore -eq '70x70') { 'upstream grid is 70x70, matching `StockDataSource`' }
            else { "⚠️ upstream grid is $gridBefore, forced to 70x70. The port's tree changed, so check the C# harnesses" }
    $b.Add("Prep patches (the same ones /perf applies): ``build.rs`` set to ``as_self_contained()``, $boot, $grid.")
    $b.Add('')

    $b.Add('### Review checklist')
    $b.Add('')
    foreach ($l in (Format-RustRefBumpChecklist -Branch $Branch)) { $b.Add($l) }
    $b.Add('')
    $b.Add('> CI does not start on its own for a PR opened with the workflow token. Close and reopen the PR, or push a commit, to run it. While this PR is open, realignment commits pushed here stop the weekly run from force-pushing this branch.')
    $b.Add('')

    $b.Add("### ``$perf`` changes")
    $b.Add('')
    $commits = @(Get-RustProp $Changes 'perfCommits') | Where-Object { $_ }
    $diff = [string](Get-RustProp $Changes 'diff')
    if (-not $diff) {
        $b.Add("No changes under ``$perf``, so the port's tree is unchanged and the C# harnesses need no realignment.")
    } else {
        if ([bool](Get-RustProp $Changes 'mainRsChanged')) { $b.Add('⚠️ `src/main.rs` changed. Check its tree against the C# harnesses.') }
        else { $b.Add('`src/main.rs` is unchanged.') }
        $b.Add('')
        $listed = 0
        foreach ($c in $commits) {
            $sha = [string](Get-RustProp $c 'sha')
            if ($sha -cnotmatch '^[0-9a-f]{40}$') { continue }
            if ($listed -ge 50) { $b.Add("- ...and $(@($commits).Count - $listed) more in the [full compare]($repo/compare/$old...$new)"); break }
            $b.Add("- $(& $link $sha) $(ConvertTo-RustSafeMarkdown (Limit-RustText ([string](Get-RustProp $c 'subject')) 200))")
            $listed++
        }
        $stat = Limit-RustText ([string](Get-RustProp $Changes 'diffStat')) 4000
        if ($stat) {
            $f = Get-MarkdownFence $stat
            $b.Add('')
            $b.Add($f)
            $b.Add($stat)
            $b.Add($f)
        }
        # The diff gets whatever the rest of the body leaves of the budget.
        $room = [math]::Min($script:RustHarnessMaxDiffChars, $script:RustHarnessMaxBodyChars - ($b -join "`n").Length - 1500)
        $cut = [string](Get-RustProp $Changes 'diff')
        $omitted = [bool](Get-RustProp $Changes 'diffTruncated') -or $cut.Length -gt $room
        $diff = ConvertTo-RustSafeLog $(if ($cut.Length -gt $room) { $cut.Substring(0, [math]::Max(0, $room)) } else { $cut })
        $f = Get-MarkdownFence $diff
        $b.Add('')
        $b.Add('<details><summary>Diff</summary>')
        $b.Add('')
        $b.Add("${f}diff")
        $b.Add($diff)
        $b.Add($f)
        if ($omitted) {
            $b.Add('')
            $b.Add("Truncated. See the [full compare]($repo/compare/$old...$new).")
        }
        $b.Add('</details>')
    }
    if ($RunUrl) {
        $b.Add('')
        $b.Add("[Workflow run]($RunUrl)")
    }
    $b -join "`n"
}

function ConvertTo-RustSafeLog {
    <# Text for a code block: control characters other than tab/newline are dropped. #>
    param([AllowEmptyString()][string]$Text)
    [regex]::Replace([string]$Text, '[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]', '')
}

# Author of the bump commits Publish-RustRefBump.ps1 pushes.
$script:RustRefBotName = 'github-actions[bot]'
$script:RustRefBotEmail = '41898282+github-actions[bot]@users.noreply.github.com'

function Get-RustRefBranchEmails {
    <# Author and committer emails of every commit in a GitHub compare response. A
       maintainer who amends the bot's commit keeps the bot as author but becomes its
       committer, so both must count. #>
    param($Compare)
    @(@(Get-RustProp $Compare 'commits') | Where-Object { $_ } | ForEach-Object {
            $c = Get-RustProp $_ 'commit'
            Get-RustProp (Get-RustProp $c 'author') 'email'
            Get-RustProp (Get-RustProp $c 'committer') 'email'
        } | Where-Object { $_ })
}

function Get-RustRefPublishAction {
    <#
    .SYNOPSIS
        What the publish job does with the bot branch.
    .OUTPUTS
        'landed'    the default branch already pins -NewRef; push nothing.
        'stale'     the default branch's pin moved since detect read -DetectedOldRef, so
                    the bump (and its change summary) is out of date; push nothing, the
                    next run re-detects.
        'hands-off' the bot branch's PR is open and has commits by someone else
                    (realignment work for the bump); leave the branch and the PR as they
                    are. This run's smoke result came from the default branch's scripts, not
                    theirs, so it must not touch the PR's text or draft state either.
        'refresh'   the bot-only branch already proposes -NewRef on top of the current
                    default branch; keep its head (and any /perf result on it) and refresh
                    the PR text.
        'push'      (re)create the bot branch with one commit and force-push it. Commits by
                    others are only dropped once their PR is merged or closed; GitHub keeps
                    them under refs/pull/<n>/head.
    .PARAMETER DetectedOldRef
        The pin the detect job compared against (changes.oldRef).
    .PARAMETER AuthorEmails
        Author and committer emails of the bot branch's commits that aren't on the default
        branch. A maintainer who amends the bot's commit keeps its author but becomes its
        committer, so both count.
    .PARAMETER PriorPrState
        State of the newest same-repo PR from the bot branch: OPEN, CLOSED, MERGED, or
        empty when there is none.
    #>
    param(
        [Parameter(Mandatory)][string]$DefaultRef,
        [Parameter(Mandatory)][string]$NewRef,
        [string]$DetectedOldRef,
        [bool]$BranchExists,
        [string]$BranchRef,
        [int]$BehindBy,
        [string[]]$AuthorEmails = @(),
        [string]$PriorPrState
    )
    if ($DefaultRef -eq $NewRef) { return 'landed' }
    if ($DetectedOldRef -and $DefaultRef -ne $DetectedOldRef) { return 'stale' }
    if (-not $BranchExists) { return 'push' }
    $foreign = @($AuthorEmails | Where-Object { $_ -ne $script:RustRefBotEmail }).Count -gt 0
    if ($foreign -and $PriorPrState -eq 'OPEN') { return 'hands-off' }
    if (-not $foreign -and $BehindBy -eq 0 -and $BranchRef -eq $NewRef) { return 'refresh' }
    'push'
}
