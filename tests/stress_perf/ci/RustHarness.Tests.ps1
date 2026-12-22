<#
.SYNOPSIS
    Dependency-free unit tests for RustHarness.ps1: the rust-ref.txt pin, the reactor_perf
    prep patches shared by perf-compare.yml and perf-rust-ref-bump.yml, the bump PR body
    and the publish decision.

.DESCRIPTION
    Headless, cross-platform and network-free, so it runs on the Linux runner in
    perf-lib-tests.yml. Exits non-zero if any assertion fails. The git/gh side of
    Invoke-RustRefBump.ps1 and Publish-RustRefBump.ps1 is only parse-checked here.

    Run locally:  pwsh tests/stress_perf/ci/RustHarness.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'RustHarness.ps1')

$script:Pass = 0
$script:Fail = 0
$script:Failures = [System.Collections.Generic.List[string]]::new()
function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ } else { $script:Fail++; $script:Failures.Add($Message) }
}
function Assert-Equal {
    param($Expected, $Actual, [string]$Message)
    if ($Expected -eq $Actual) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add("$Message`n    expected: [$Expected]`n    actual:   [$Actual]") }
}
function Assert-Throws {
    param([scriptblock]$Block, [string]$Message)
    try { & $Block; $script:Fail++; $script:Failures.Add("$Message (did not throw)") } catch { $script:Pass++ }
}

$shaA = 'ef02ee6f600e75540653c505b8dbb6821e82c694'
$shaB = '1db473b25b925546ebda3d7e530f4db5fe6dc2ee'

# ── Scripts parse ───────────────────────────────────────────────────────────────
foreach ($f in 'RustHarness.ps1', 'Invoke-RustRefBump.ps1', 'Publish-RustRefBump.ps1') {
    $errs = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $f), [ref]$null, [ref]$errs)
    Assert-Equal 0 @($errs).Count "[parse] $f has no parse errors"
}

# ── Get-PerfRustRef / Set-PerfRustRef ───────────────────────────────────────────
$real = Get-Content -LiteralPath (Get-RustRefFilePath) -Raw
Assert-True ((Get-PerfRustRef -Text $real) -cmatch '^[0-9a-f]{40}$') '[ref] the committed rust-ref.txt holds one full SHA'
$sample = "# pin`n# more`n`n$shaA`n"
Assert-Equal $shaA (Get-PerfRustRef -Text $sample) '[ref] comments and blank lines are skipped'
Assert-Throws { Get-PerfRustRef -Text "# only comments`n" } '[ref] no commit line throws'
Assert-Throws { Get-PerfRustRef -Text "$shaA`n$shaB`n" } '[ref] two commit lines throw'
Assert-Throws { Get-PerfRustRef -Text "1db473b25`n" } '[ref] a short SHA throws'
Assert-Throws { Get-PerfRustRef -Text "$($shaA.ToUpperInvariant())`n" } '[ref] an uppercase SHA throws'

$bumped = Set-PerfRustRef -Text $sample -NewRef $shaB
Assert-Equal "# pin`n# more`n`n$shaB`n" $bumped '[ref] Set replaces only the commit line'
$crlf = "# pin`r`n$shaA`r`n"
Assert-Equal "# pin`r`n$shaB`r`n" (Set-PerfRustRef -Text $crlf -NewRef $shaB) '[ref] Set keeps CRLF line endings'
Assert-Equal $shaB (Get-PerfRustRef -Text (Set-PerfRustRef -Text $real -NewRef $shaB)) '[ref] Set on the committed file round-trips'
Assert-Throws { Set-PerfRustRef -Text $sample -NewRef 'master' } '[ref] Set rejects a non-SHA'
# A comment that mentions the old SHA is not the pin line and must stay as it was.
$mention = "# was $shaA before`n$shaA`n"
Assert-Equal "# was $shaA before`n$shaB`n" (Set-PerfRustRef -Text $mention -NewRef $shaB) '[ref] Set leaves a comment quoting the old SHA alone'

# ── Update-RustHarnessMainRs ────────────────────────────────────────────────────
$oldMain = "use x;`nconst COLUMNS: usize = 80;`nconst ROWS: usize = 60;`nfn main() -> Result<()> {`n    bootstrap()?;`n    run()`n}`n"
$r = Update-RustHarnessMainRs -Source $oldMain
Assert-True $r.BootstrapNeutralized '[main.rs] an old pin''s bootstrap() call is neutralized'
Assert-True ($r.Text -match '(?m)^    // bootstrap\(\)\?;') '[main.rs] the neutralized call keeps its indentation'
Assert-True ($r.Text -notmatch '(?m)^\s*bootstrap\(\)\?;') '[main.rs] no live bootstrap() call remains'
Assert-Equal '80x60' $r.GridBefore '[main.rs] upstream grid is reported before forcing'
Assert-True $r.GridMatched '[main.rs] an 80x60 grid is forced to 70x70'
Assert-True ($r.Text -match 'const COLUMNS: usize = 70;' -and $r.Text -match 'const ROWS: usize = 70;') '[main.rs] both consts read 70'

$curMain = "const COLUMNS: usize = 70;`nconst ROWS: usize = 70;`nconst TOTAL_ITEMS: usize = COLUMNS * ROWS;`nfn main() {}`n"
$r = Update-RustHarnessMainRs -Source $curMain
Assert-True (-not $r.BootstrapNeutralized) '[main.rs] no bootstrap() call -> nothing neutralized'
Assert-Equal '70x70' $r.GridBefore '[main.rs] current pin reports 70x70'
Assert-Equal $curMain $r.Text '[main.rs] the current pin is left byte-identical'

$r = Update-RustHarnessMainRs -Source "const GRID: usize = 70;`nfn main() {}`n"
Assert-True ($null -eq $r.GridBefore -and -not $r.GridMatched) '[main.rs] renamed consts -> grid not found, not matched'

# ── Set-RustHarnessPatches ──────────────────────────────────────────────────────
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('rustharness-tests-' + [Guid]::NewGuid().ToString('N'))
try {
    $perfDir = Join-Path $tmp 'crates/tests/libs/reactor_perf'
    New-Item -ItemType Directory -Force -Path (Join-Path $perfDir 'src') | Out-Null
    Set-Content -LiteralPath (Join-Path $perfDir 'build.rs') -Value 'fn main() { upstream(); }'
    Set-Content -LiteralPath (Join-Path $perfDir 'src/main.rs') -Value $oldMain -NoNewline
    $p = Set-RustHarnessPatches -RepoRoot $tmp 6>$null
    Assert-Equal 'fn main() { windows_reactor_setup::as_self_contained(); }' (Get-Content -LiteralPath (Join-Path $perfDir 'build.rs') -Raw).Trim() '[patch] build.rs becomes as_self_contained()'
    Assert-True ((Get-Content -LiteralPath (Join-Path $perfDir 'src/main.rs') -Raw) -match 'const ROWS: usize = 70;') '[patch] main.rs is written back patched'
    Assert-True ($p.MainRsFound -and $p.BootstrapNeutralized -and $p.GridBefore -eq '80x60') '[patch] the result reports what was patched'

    Remove-Item -LiteralPath (Join-Path $perfDir 'src/main.rs')
    $p = Set-RustHarnessPatches -RepoRoot $tmp -WarningAction SilentlyContinue 6>$null
    Assert-True (-not $p.MainRsFound) '[patch] a missing main.rs warns instead of throwing'

    Remove-Item -LiteralPath (Join-Path $perfDir 'build.rs')
    Assert-Throws { Set-RustHarnessPatches -RepoRoot $tmp 6>$null } '[patch] a missing build.rs throws'
} finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

# ── Markdown safety ─────────────────────────────────────────────────────────────
Assert-Equal '```' (Get-MarkdownFence 'plain') '[md] a plain text gets a 3-backtick fence'
Assert-Equal '````' (Get-MarkdownFence "a`n``````rust`nb") '[md] a text holding ``` gets a 4-backtick fence'
Assert-Equal 'Fix it (microsoft/windows-rs#5507)' (ConvertTo-RustSafeMarkdown 'Fix it (#5507)') '[md] a bare #N points at windows-rs'
Assert-Equal 'see microsoft/windows-rs#1' (ConvertTo-RustSafeMarkdown 'see microsoft/windows-rs#1') '[md] an already-qualified ref is kept'
Assert-True (-not ((ConvertTo-RustSafeMarkdown 'thanks @kennykerr') -match '@kennykerr')) '[md] an @mention is broken up'
Assert-Equal "a`tb`nc" (ConvertTo-RustSafeLog "a`tb`n$([char]0x1b)c") '[md] control characters are dropped from logs'
$closing = ConvertTo-RustSafeMarkdown 'Port it (fixes microsoft/microsoft-ui-reactor#1914, Closes https://github.com/microsoft/microsoft-ui-reactor/issues/2)'
Assert-True ($closing -notmatch '(?i)\b(fixes|closes)\b') '[md] closing keywords are broken up, so merging the bump closes nothing here'
Assert-True ($closing -match 'microsoft/microsoft-ui-reactor#1914') '[md] an already-qualified ref keeps its text'
Assert-Equal '\[x\](https://e.test) &lt;img src=x>' (ConvertTo-RustSafeMarkdown '[x](https://e.test) <img src=x>') '[md] links and HTML are neutralized'

# ── Get-RustSetupVersionsFromText / Get-NuGetDependencyVersion ──────────────────
$lib = "const RUNTIME_PKG: &str = `"Microsoft.WindowsAppSDK.Runtime`";`nconst RUNTIME_VER: &str = `"2.6.4`";`nconst WEBVIEW2_PKG: &str = `"Microsoft.Web.WebView2`";`nconst WEBVIEW2_VER: &str = `"1.0.4078.44`";`n"
$sv = Get-RustSetupVersionsFromText -Text $lib
Assert-Equal '2.6.4' $sv.Runtime '[setup] RUNTIME_VER is read from reactor-setup lib.rs'
Assert-Equal '1.0.4078.44' $sv.WebView2 '[setup] WEBVIEW2_VER is read from reactor-setup lib.rs'
$sv = Get-RustSetupVersionsFromText -Text "pub(crate) const RUNTIME_VER: &'static str = `"2.7.0-preview1`";`r`n"
Assert-Equal '2.7.0-preview1' $sv.Runtime '[setup] a pub(crate) &''static str const with a prerelease version is read'
$sv = Get-RustSetupVersionsFromText -Text "const WEBVIEW2_VER: &str = `"1.0.4078.44`";`n"
Assert-True ($null -eq $sv.Runtime -and $sv.WebView2 -eq '1.0.4078.44') '[setup] a missing RUNTIME_VER reads as $null, the other const still reads'
$sv = Get-RustSetupVersionsFromText -Text "// const RUNTIME_VER: &str = `"2.9.0`";`nconst RUNTIME_VER: &str = `"2.6.4`";`n"
Assert-Equal '2.6.4' $sv.Runtime '[setup] a commented-out const is ignored'
$sv = Get-RustSetupVersionsFromText -Text "const RUNTIME_VER: &str = `"2.6.4; rm -rf`";`n"
Assert-True ($null -eq $sv.Runtime) '[setup] a value that is not a version is rejected'
Assert-True ($null -eq (Get-RustSetupVersionsFromText -Text '').Runtime) '[setup] empty text -> $null'

function New-NuGetEntry([string]$Deps) {
    "<?xml version=`"1.0`" encoding=`"utf-8`"?><entry xmlns=`"http://www.w3.org/2005/Atom`" xmlns:d=`"http://schemas.microsoft.com/ado/2007/08/dataservices`" xmlns:m=`"http://schemas.microsoft.com/ado/2007/08/dataservices/metadata`"><m:properties><d:Id>Microsoft.WindowsAppSDK</d:Id><d:Dependencies>$Deps</d:Dependencies><d:Description>Microsoft.WindowsAppSDK.WinUI:9.9.9</d:Description></m:properties></entry>"
}
$deps264 = 'Microsoft.WindowsAppSDK.Base:[2.6.4]|Microsoft.WindowsAppSDK.Foundation:2.6.4|Microsoft.WindowsAppSDK.WinUIEx:7.7.7|Microsoft.WindowsAppSDK.WinUI:2.6.4|Microsoft.WindowsAppSDK.Runtime:[2.6.4]'
Assert-Equal '2.6.4' (Get-NuGetDependencyVersion -Xml (New-NuGetEntry $deps264)) '[nuget] WinUI dependency read from the OData entry'
Assert-Equal '2.2.1' (Get-NuGetDependencyVersion -Xml (New-NuGetEntry 'Microsoft.WindowsAppSDK.Base:2.0.4|Microsoft.WindowsAppSDK.WinUI:2.2.1:net8.0|Microsoft.WindowsAppSDK.Runtime:[2.2.0]')) '[nuget] WinUI versioned apart from the metapackage (2.2.0 -> 2.2.1), with a framework suffix'
Assert-Equal '2.6.5' (Get-NuGetDependencyVersion -Xml (New-NuGetEntry 'Microsoft.WindowsAppSDK.WinUI:[2.6.5]')) '[nuget] an exact range [v] yields v'
Assert-Equal '2.6.5' (Get-NuGetDependencyVersion -Xml (New-NuGetEntry 'Microsoft.WindowsAppSDK.WinUI:[2.6.5, )')) '[nuget] an open range yields its lower bound'
Assert-True ($null -eq (Get-NuGetDependencyVersion -Xml (New-NuGetEntry 'Microsoft.WindowsAppSDK.WinUI:(, 3.0)'))) '[nuget] a range with no lower bound -> $null'
Assert-True ($null -eq (Get-NuGetDependencyVersion -Xml (New-NuGetEntry 'Microsoft.WindowsAppSDK.Base:[2.6.4]|Microsoft.WindowsAppSDK.Runtime:[2.6.4]'))) '[nuget] no WinUI dependency -> $null (never another package''s version)'
Assert-True ($null -eq (Get-NuGetDependencyVersion -Xml (New-NuGetEntry ''))) '[nuget] empty Dependencies -> $null'
Assert-True ($null -eq (Get-NuGetDependencyVersion -Xml '<html>Not found</html>')) '[nuget] a non-entry response -> $null'
Assert-Equal '2.6.4' (Get-NuGetDependencyVersion -Xml (New-NuGetEntry $deps264) -DependencyId 'Microsoft.WindowsAppSDK.Runtime') '[nuget] any dependency id can be read'

# Resolve-RustWindowsAppSdkVersions, with the nuget.org lookup stubbed (network-free).
$realWinUI = ${function:Get-WinAppSdkWinUIVersion}
try {
    ${function:Get-WinAppSdkWinUIVersion} = { param([string]$Version) if ($Version -eq '2.2.0') { '2.2.1' } else { $null } }
    $rv = Resolve-RustWindowsAppSdkVersions -LibText "const RUNTIME_VER: &str = `"2.2.0`";"
    Assert-True ($rv.WindowsAppSDK -eq '2.2.0' -and $rv.WinUI -eq '2.2.1' -and $rv.WinUIFromNuGet) '[resolve] WinUI comes from the metapackage''s NuGet dependency'
    $rv = Resolve-RustWindowsAppSdkVersions -LibText $lib
    Assert-True ($rv.WindowsAppSDK -eq '2.6.4' -and $rv.WinUI -eq '2.6.4' -and -not $rv.WinUIFromNuGet -and $rv.WebView2 -eq '1.0.4078.44') '[resolve] unreadable NuGet -> WinUI falls back to the Windows App SDK version'
    Assert-Throws { Resolve-RustWindowsAppSdkVersions -LibText 'const OTHER: &str = "1.0";' } '[resolve] lib.rs without RUNTIME_VER throws (the plan job then leaves the repo default)'
    Assert-Throws { Resolve-RustWindowsAppSdkVersions } '[resolve] neither -Ref nor -LibText throws'
    Assert-Throws { Get-RustSetupLibText -Ref 'master' } '[resolve] a non-SHA ref is rejected before any request'
} finally {
    ${function:Get-WinAppSdkWinUIVersion} = $realWinUI
}

# ── Format-RustRefBumpBody ──────────────────────────────────────────────────────
function New-Changes {
    param([string]$Diff = "diff --git a/x b/x`n+fn f() {}", [bool]$MainRsChanged = $true, [string]$GridBefore = '70x70', [bool]$Truncated = $false, $WindowsAppSdk = $null)
    $c = [ordered]@{
        oldRef = $shaA; newRef = $shaB; isAncestor = $true; totalCommits = 655; reactorCommits = 260
        perfCommits = @([ordered]@{ sha = $shaB; subject = 'Simplify Reactor view context ownership (#5456)' })
        diffStat = ' src/main.rs | 2 +-'; diff = $Diff; diffTruncated = $Truncated; mainRsChanged = $MainRsChanged
        patch = [ordered]@{ mainRsFound = $true; bootstrapNeutralized = $false; gridBefore = $GridBefore; gridMatched = $true }
    }
    if ($null -ne $WindowsAppSdk) { $c['windowsAppSdk'] = $WindowsAppSdk }
    ($c | ConvertTo-Json -Depth 5 | ConvertFrom-Json)
}
$okSmoke = '{"ok":true,"stage":"done","missing":[],"percent":50,"duration":5,"metrics":{"TotalRenders":17,"DurationSeconds":5.1,"RendersPerSec":3.3333,"AvgReconcileMs":13.8,"AvgDiffMs":13.3,"AvgMemoryMB":191.8}}' | ConvertFrom-Json
$body = Format-RustRefBumpBody -Changes (New-Changes) -Smoke $okSmoke -Branch 'bot/perf-rust-ref' -RunUrl 'https://example.test/run/1'
Assert-True ($body -match [regex]::Escape("compare/$shaA...$shaB")) '[body] links the windows-rs compare'
Assert-True ($body -match '\| Commits \| 655 ') '[body] shows the commit count'
Assert-True ($body -match '`crates/libs/reactor` commits \| 260') '[body] shows the crates/libs/reactor commit count'
Assert-True ($body -match '✅' -and $body -match '17 renders in 5\.1 s \(3\.3/s\)' -and $body -match 'Avg Diff 13\.30 ms') '[body] a passing smoke run shows its numbers'
Assert-True ($body -match 'gh workflow run perf-compare\.yml --ref bot/perf-rust-ref') '[body] tells the reviewer how to run /perf with the new pin'
Assert-True ($body -match 'StressPerf\.ReactorOptimized' -and $body -match 'SPEC\.md') '[body] carries the realignment checklist'
Assert-True ($body -match '⚠️ `src/main.rs` changed') '[body] flags a main.rs change'
Assert-True ($body -match 'microsoft/windows-rs#5456' -and $body -notmatch '\(#5456\)') '[body] upstream PR numbers never link this repo'
Assert-True ($body -match 'upstream grid is 70x70') '[body] reports the upstream grid'
Assert-True ($body -match [regex]::Escape('[Workflow run](https://example.test/run/1)')) '[body] links the run'

$failSmoke = '{"ok":false,"stage":"report","error":"The run''s report is missing AvgDiffMs.","missing":["AvgDiffMs"],"logTail":"thread main panicked"}' | ConvertFrom-Json
$body = Format-RustRefBumpBody -Changes (New-Changes -GridBefore '80x60') -Smoke $failSmoke -Branch 'b'
Assert-True ($body -match '❌ The smoke run failed at the `report` stage' -and $body -match 'Missing report fields: `AvgDiffMs`') '[body] a failed smoke run names its stage and fields'
Assert-True ($body -match 'thread main panicked') '[body] a failed smoke run includes its log tail'
Assert-True ($body -match 'upstream grid is 80x60, forced to 70x70') '[body] a changed upstream grid is called out'

# The smoke JSON is written by the step that ran upstream code: only known stages and
# field-shaped names reach the body verbatim.
$forged = ([ordered]@{ ok = $false; stage = "run`` stage`nFixes #1"; error = 'boom'; missing = @('AvgDiffMs', "x``)`nCloses #2") } | ConvertTo-Json | ConvertFrom-Json)
$body = Format-RustRefBumpBody -Changes (New-Changes) -Smoke $forged -Branch 'b'
Assert-True ($body -match 'failed at the `unknown` stage' -and $body -notmatch 'Fixes #1' -and $body -notmatch 'Closes #2') '[body] forged smoke stage/missing values are not rendered'
Assert-True ($body -match 'Missing report fields: `AvgDiffMs`\.') '[body] valid missing field names still render'
Assert-True ($body -match 'treat it as a signal, not proof') '[body] says the smoke verdict is the build''s own report'

$body = Format-RustRefBumpBody -Changes (New-Changes) -Smoke $null -Branch 'b'
Assert-True ($body -match '⚠️ The smoke run did not report a result') '[body] a missing smoke result is called out'
Assert-True ($body -notmatch 'Windows App SDK') '[body] a changes object without windowsAppSdk says nothing about it'

# The Windows App SDK the new pin deploys: /perf builds the C# harnesses on it.
$body = Format-RustRefBumpBody -Changes (New-Changes -WindowsAppSdk ([ordered]@{ old = '2.2.0'; new = '2.6.4' })) -Smoke $okSmoke -Branch 'bot/perf-rust-ref'
Assert-True ($body -match '\| Windows App SDK \| 2\.2\.0 → \*\*2\.6\.4\*\*') '[body] a changed Windows App SDK shows old -> new'
Assert-True ($body -match '(?m)^- \[ \] The new pin deploys Windows App SDK 2\.6\.4\. `/perf` builds every C# harness on that version automatically') '[body] a changed Windows App SDK adds the /perf build checklist line'
Assert-True ($body -match 'restored and built all of them on it') '[body] the checklist line asks to confirm the harnesses build on it'
$body = Format-RustRefBumpBody -Changes (New-Changes -WindowsAppSdk ([ordered]@{ old = '2.6.4'; new = '2.6.4' })) -Smoke $okSmoke -Branch 'b'
Assert-True ($body -match '\| Windows App SDK \| 2\.6\.4 \(unchanged\) \|') '[body] an unchanged Windows App SDK is stated'
Assert-True ($body -notmatch 'The new pin deploys Windows App SDK') '[body] an unchanged Windows App SDK adds no checklist line'
$body = Format-RustRefBumpBody -Changes (New-Changes -WindowsAppSdk ([ordered]@{ old = '2.6.4'; new = $null })) -Smoke $okSmoke -Branch 'b'
Assert-True ($body -match '⚠️ unknown: `RUNTIME_VER` not found') '[body] an unreadable new RUNTIME_VER is flagged'
$body = Format-RustRefBumpBody -Changes (New-Changes -WindowsAppSdk ([ordered]@{ old = '2.6.4'; new = "2.7.0 |`nFixes #1" })) -Smoke $okSmoke -Branch 'b'
Assert-True ($body -notmatch 'Fixes #1' -and $body -match '⚠️ unknown') '[body] a forged (non-version) RUNTIME_VER is not rendered'

$body = Format-RustRefBumpBody -Changes (New-Changes -Diff '' -MainRsChanged $false) -Smoke $okSmoke -Branch 'b'
Assert-True ($body -match 'No changes under `crates/tests/libs/reactor_perf`') '[body] an unchanged port says no realignment is needed'

$fenced = "diff --git a/readme.md b/readme.md`n+``````rust`n+fn main() {}`n+``````"
$body = Format-RustRefBumpBody -Changes (New-Changes -Diff $fenced -Truncated $true) -Smoke $okSmoke -Branch 'b'
Assert-True ($body -match '(?m)^````diff$') '[body] a diff holding ``` gets a longer fence'
Assert-True ($body -match 'Truncated\. See the \[full compare\]') '[body] a truncated diff links the full compare'

$bad = New-Changes; $bad.newRef = 'master'
Assert-Throws { Format-RustRefBumpBody -Changes $bad -Smoke $okSmoke -Branch 'b' } '[body] a non-SHA ref is rejected'

$huge = Format-RustRefBumpBody -Changes (New-Changes -Diff ('+x' * 40000)) -Smoke $okSmoke -Branch 'b'
Assert-True ($huge.Length -lt 65536) '[body] an oversized diff still fits a GitHub PR body'
Assert-Equal 10 (Get-MarkdownFence (ConvertTo-RustSafeLog ('`' * 500))).Length '[md] long backtick runs are split, so a fence stays at most 10 backticks'
# Backtick runs in every fenced section must not inflate the fences past the budget.
$ticks = New-Changes -Diff ('`' * 40000); $ticks.diffStat = '`' * 20000
$tickSmoke = ([ordered]@{ ok = $false; stage = 'run'; error = 'e'; missing = @(); logTail = '`' * 20000 } | ConvertTo-Json | ConvertFrom-Json)
$tickBody = Format-RustRefBumpBody -Changes $ticks -Smoke $tickSmoke -Branch 'b'
Assert-True ($tickBody.Length -le $script:RustHarnessMaxBodyChars) "[body] long backtick runs still stay within the body budget (got $($tickBody.Length))"
# Every section at once oversized: 700 long commit subjects, a huge stat, error and log tail.
$big = New-Changes -Diff ('+y' * 40000)
$big.perfCommits = @(1..700 | ForEach-Object { [pscustomobject]@{ sha = $shaB; subject = 's' * 500 } })
$big.diffStat = 'z' * 20000
$bigSmoke = ([ordered]@{ ok = $false; stage = 'run'; error = 'e' * 20000; missing = @(); logTail = 'l' * 20000 } | ConvertTo-Json | ConvertFrom-Json)
$all = Format-RustRefBumpBody -Changes $big -Smoke $bigSmoke -Branch 'b' -RunUrl 'https://example.test/run/1'
Assert-True ($all.Length -le $script:RustHarnessMaxBodyChars) "[body] every section oversized still stays within the body budget (got $($all.Length))"
Assert-True ($all -match 'and 650 more in the \[full compare\]' -and $all -match 'Truncated\. See the \[full compare\]') '[body] cut sections link the full compare'

# ── Get-RustRefPublishAction ────────────────────────────────────────────────────
$bot = $script:RustRefBotEmail
Assert-Equal 'landed'    (Get-RustRefPublishAction -DefaultRef $shaB -NewRef $shaB -BranchExists $true -BranchRef $shaB) '[publish] default branch already pins it -> landed'
Assert-Equal 'push'      (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaB -DetectedOldRef $shaA -BranchExists $false) '[publish] no bot branch -> push'
Assert-Equal 'stale'     (Get-RustRefPublishAction -DefaultRef ('d' * 40) -NewRef $shaB -DetectedOldRef $shaA -BranchExists $false) '[publish] default pin moved after detect -> stale, never a rollback'
$amended = "{`"behind_by`":0,`"commits`":[{`"commit`":{`"author`":{`"email`":`"$bot`"},`"committer`":{`"email`":`"dev@example.com`"}}}]}" | ConvertFrom-Json
$amendedEmails = Get-RustRefBranchEmails -Compare $amended
Assert-True ($amendedEmails -contains 'dev@example.com') '[publish] a maintainer who amended the bot commit is seen as its committer'
Assert-Equal 'hands-off' (Get-RustRefPublishAction -DefaultRef $shaA -NewRef ('c' * 40) -BranchExists $true -BranchRef $shaB -AuthorEmails $amendedEmails -PriorPrState 'OPEN') '[publish] a maintainer-amended bot commit on an open PR -> hands-off'
$shaC = 'c' * 40
$human = @($bot, 'dev@example.com')
Assert-Equal 'hands-off' (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaC -BranchExists $true -BranchRef $shaB -AuthorEmails $human -PriorPrState 'OPEN') '[publish] maintainer commits on an open bump PR -> hands-off'
Assert-Equal 'hands-off' (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaB -BranchExists $true -BranchRef $shaB -BehindBy 4 -AuthorEmails $human -PriorPrState 'OPEN') '[publish] maintainer commits that already pin the new ref -> hands-off: their PR''s text and draft state stay theirs'
Assert-Equal 'push'      (Get-RustRefPublishAction -DefaultRef $shaB -NewRef $shaC -BranchExists $true -BranchRef $shaB -BehindBy 1 -AuthorEmails $human -PriorPrState 'MERGED') '[publish] maintainer commits left by a squash-merged bump -> push (the bot resumes)'
Assert-Equal 'push'      (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaC -BranchExists $true -BranchRef $shaB -AuthorEmails $human -PriorPrState 'CLOSED') '[publish] maintainer commits on a closed bump PR -> push'
Assert-Equal 'refresh'   (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaB -BranchExists $true -BranchRef $shaB -BehindBy 0 -AuthorEmails @($bot)) '[publish] branch already proposes it on current base -> refresh'
Assert-Equal 'push'      (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaB -BranchExists $true -BranchRef $shaB -BehindBy 3 -AuthorEmails @($bot)) '[publish] branch behind the default branch -> push'
Assert-Equal 'push'      (Get-RustRefPublishAction -DefaultRef $shaA -NewRef $shaB -BranchExists $true -BranchRef $shaA -BehindBy 0 -AuthorEmails @($bot)) '[publish] branch proposes an older commit -> push'

# ── Both workflows prepare the harness through this file ────────────────────────
$wf = Join-Path $PSScriptRoot '..' '..' '..' '.github' 'workflows'
$compare = Get-Content -LiteralPath (Join-Path $wf 'perf-compare.yml') -Raw
Assert-True ($compare -match 'Initialize-RustHarness -Dir') '[workflow] perf-compare.yml prepares the Rust harness with Initialize-RustHarness'
Assert-True ($compare -notmatch 'RUST_REF:') '[workflow] perf-compare.yml has no second pin (rust-ref.txt is the only one)'

# ── perf-rust-ref-bump.yml calls the scripts with parameters they declare ───────
# The scheduled workflow can't run before merge, so a renamed parameter would only show
# up as a failed Monday run. Check every -Name the workflow passes on each (backtick-continued)
# command line, and the @bump keys.
$bump = Get-Content -LiteralPath (Join-Path $wf 'perf-rust-ref-bump.yml') -Raw
function Get-ScriptParams([string]$Name) {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot $Name), [ref]$null, [ref]$null)
    @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
}
foreach ($script in 'Invoke-RustRefBump.ps1', 'Run-PerfBenchmark.ps1', 'Publish-RustRefBump.ps1') {
    $declared = Get-ScriptParams $script
    $calls = [regex]::Matches($bump, "\./tests/stress_perf/ci/$([regex]::Escape($script))(?<args>(?:[^\r\n]*``\r?\n)*[^\r\n]*)")
    Assert-True ($calls.Count -gt 0) "[workflow] perf-rust-ref-bump.yml calls $script"
    foreach ($c in $calls) {
        foreach ($m in [regex]::Matches($c.Groups['args'].Value, '(?<![\w-])-(?<n>[A-Za-z]\w*)')) {
            Assert-True ($declared -contains $m.Groups['n'].Value) "[workflow] $script declares -$($m.Groups['n'].Value)"
        }
    }
}
$pub = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'Publish-RustRefBump.ps1') -Raw
Assert-True (($pub -match 'git fetch -q --no-tags --depth 1 origin \$branchSha') -and ($pub -match 'git show "\$\{branchSha\}:') -and ($pub -notmatch 'FETCH_HEAD')) '[publish] reads rust-ref.txt from the inspected SHA, not the moving branch'
Assert-True ($pub -match '(?s)Keeping its head|\$nowSha') '[publish] has a no-push path'
Assert-True ($pub -match '(?s)\} else \{\s*#[^\n]*\n(?:\s*#[^\n]*\n)*\s*\$nowSha = .*?git ls-remote.*?if \(\$nowSha -cne \$branchSha\) \{.*?exit 0.*?Keeping its head') '[publish] no-push refresh rechecks the remote head and skips if it moved'
$bumpKeys = [regex]::Match($bump, '(?s)\$bump = @\{(?<body>.*?)\n\s*\}').Groups['body'].Value
$keys = @([regex]::Matches($bumpKeys, '(?m)^\s*(?<k>\w+)\s*=') | ForEach-Object { $_.Groups['k'].Value }) + @([regex]::Matches($bump, "\`$bump\['(?<k>\w+)'\]") | ForEach-Object { $_.Groups['k'].Value })
Assert-True ($keys.Count -ge 4) '[workflow] found the @bump splat keys'
foreach ($k in $keys) { Assert-True ((Get-ScriptParams 'Invoke-RustRefBump.ps1') -contains $k) "[workflow] Invoke-RustRefBump.ps1 declares -$k (splatted)" }

Write-Host ''
if ($script:Fail -gt 0) {
    Write-Host "RustHarness tests: $script:Pass passed, $script:Fail FAILED" -ForegroundColor Red
    $script:Failures | ForEach-Object { Write-Host "  FAIL: $_" -ForegroundColor Red }
    exit 1
}
Write-Host "PASSED: all $script:Pass assertions" -ForegroundColor Green
exit 0
