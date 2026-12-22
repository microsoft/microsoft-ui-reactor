<#
.SYNOPSIS
    Detect half of the weekly Rust reference bump (perf-rust-ref-bump.yml): resolves a
    microsoft/windows-rs commit, compares it with the rust-ref.txt pin, prepares the harness
    at the new commit with the patches /perf applies, and summarizes what changed in the
    port since the pin.

.DESCRIPTION
    Steps:
      1. Read the pin from tests/stress_perf/ci/rust-ref.txt and resolve -Ref (a branch, by
         default master, or a full SHA). Stop when they're equal, unless -Force.
      2. Fetch windows-rs history from the new commit back to the pin (blobs on demand), so
         commit counts and the reactor_perf diff need no full clone.
      3. Check out the new commit and apply Set-RustHarnessPatches (RustHarness.ps1), the
         same code perf-compare.yml runs.
      4. Collect the reactor_perf commits and diff, the crates/libs/reactor commit count, and
         the Windows App SDK each pin deploys (RUNTIME_VER), which /perf builds the C#
         harnesses on.
      5. With -Smoke, run `Run-PerfBenchmark.ps1 -RustSmoke` against the prepared checkout.
         CI runs that as its own step instead, so the upstream build never shares a step
         with these outputs.

    Outputs go to -GitHubOutput (when set): prepared, changed, old_ref, new_ref, rust_repo
    and changes_b64 (base64 JSON that Format-RustRefBumpBody renders). -BodyPath writes the
    PR body as the publish job would render it, for a local preview.

    Nothing here pushes or needs a token.

.PARAMETER Ref
    windows-rs branch name or full 40-hex commit to propose. Default master.

.PARAMETER RefFile
    The pin file. Default: rust-ref.txt next to this script.

.PARAMETER WorkDir
    Scratch directory; the windows-rs checkout lands in <WorkDir>\windows-rs. Default
    $env:RUNNER_TEMP\rust-ref-bump, or the temp folder locally. Keep it short: the smoke
    run starts the exe from under it.

.PARAMETER Force
    Prepare and summarize even when -Ref resolves to the pinned commit. `changed` stays
    false, so the workflow publishes nothing.

.PARAMETER Smoke
    Also build and smoke-run the harness (local use).

.PARAMETER SmokeDuration
    Seconds the smoke run measures. Default 5.

.PARAMETER MaxDepth
    How many commits back from the new commit to look for the pin. Default 4000.

.PARAMETER BodyPath
    Write the rendered PR body here.

.PARAMETER Branch
    Bot branch named in the -BodyPath preview. Default bot/perf-rust-ref.

.PARAMETER GitHubOutput
    Append step outputs to this file ($env:GITHUB_OUTPUT in Actions).

.EXAMPLE
    # What would this week's bump PR say?
    pwsh tests/stress_perf/ci/Invoke-RustRefBump.ps1 -WorkDir C:\src\rrb -Smoke -BodyPath C:\src\rrb\body.md

.EXAMPLE
    # Re-validate an older pin against the current one
    pwsh tests/stress_perf/ci/Invoke-RustRefBump.ps1 -Ref 1db473b25b925546ebda3d7e530f4db5fe6dc2ee -Force -Smoke
#>
[CmdletBinding()]
param(
    [string]$Ref = 'master',
    [string]$RefFile,
    [string]$WorkDir,
    [switch]$Force,
    [switch]$Smoke,
    [int]$SmokeDuration = 5,
    [int]$MaxDepth = 4000,
    [string]$BodyPath,
    [string]$Branch = 'bot/perf-rust-ref',
    [string]$GitHubOutput
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'RustHarness.ps1')

if (-not $RefFile) { $RefFile = Get-RustRefFilePath }
if (-not $WorkDir) {
    $base = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
    $WorkDir = Join-Path $base 'rust-ref-bump'
}
$repoUrl = $script:RustHarnessRepoUrl
$perfPath = $script:RustHarnessPerfPath

function Set-StepOutput([string]$Name, [string]$Value) {
    if ($GitHubOutput) { "$Name=$Value" | Out-File -FilePath $GitHubOutput -Append -Encoding utf8 }
}

function Invoke-Git {
    # git with its output as one string; throws on a non-zero exit. Takes $args (no param
    # block) so git switches like -C and -q aren't bound as PowerShell parameters.
    $out = & git @args 2>&1
    if ($LASTEXITCODE -ne 0) { throw "git $($args -join ' ') failed (exit $LASTEXITCODE): $($out -join "`n")" }
    (@($out | ForEach-Object { "$_" }) -join "`n")
}

$prevEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
try {
    # ── 1. Pin vs. proposed commit ────────────────────────────────────────────────
    $oldRef = Get-PerfRustRef -Text (Get-Content -LiteralPath $RefFile -Raw)
    if ($Ref -cmatch '^[0-9a-f]{40}$') {
        $newRef = $Ref
    } else {
        $line = Invoke-Git ls-remote $repoUrl "refs/heads/$Ref"
        $newRef = ($line -split '\s+')[0]
        if ($newRef -cnotmatch '^[0-9a-f]{40}$') { throw "windows-rs has no branch '$Ref'." }
    }
    $changed = ($newRef -ne $oldRef)
    Write-Host "pinned:   $oldRef"
    Write-Host "proposed: $newRef ($Ref)"
    Set-StepOutput 'old_ref' $oldRef
    Set-StepOutput 'new_ref' $newRef
    Set-StepOutput 'changed' $changed.ToString().ToLowerInvariant()
    if (-not $changed -and -not $Force) {
        Write-Host 'rust-ref.txt already pins this commit. Nothing to do.'
        Set-StepOutput 'prepared' 'false'
        exit 0
    }

    # ── 2. History from the new commit back to the pin ───────────────────────────
    $dir = Join-Path $WorkDir 'windows-rs'
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
    $null = Invoke-Git -C $dir init -q
    $null = Invoke-Git -C $dir remote add origin $repoUrl
    $depth = 100
    $null = Invoke-Git -C $dir fetch -q --no-tags --filter=blob:none --depth $depth origin $newRef
    # Look for the pin among the commits fetched so far. In a partial clone, `cat-file -e`
    # or `merge-base` would fetch the missing pin (and its history) on demand; rev-list
    # only walks what is already local.
    $isAncestor = $false
    while ($true) {
        if ((Invoke-Git -C $dir rev-list $newRef) -split "`n" -contains $oldRef) { $isAncestor = $true; break }
        if ($depth -ge $MaxDepth) { break }
        $step = [math]::Min(500, $MaxDepth - $depth)
        $null = Invoke-Git -C $dir fetch -q --no-tags --filter=blob:none --deepen $step origin $newRef
        $depth += $step
    }
    if (-not $isAncestor) {
        Write-Warning "The pin $oldRef is not within $MaxDepth commits of $newRef; commit counts are skipped."
        $null = Invoke-Git -C $dir fetch -q --no-tags --filter=blob:none --depth 1 origin $oldRef
    }

    # ── 3. Check out + patch (the same code perf-compare.yml runs) ───────────────
    $null = Invoke-Git -C $dir -c advice.detachedHead=false checkout -q $newRef
    $patch = Set-RustHarnessPatches -RepoRoot $dir

    # ── 4. What changed in the port ──────────────────────────────────────────────
    $range = "$oldRef..$newRef"
    $perfCommits = @()
    $totalCommits = $null; $reactorCommits = $null
    if ($isAncestor) {
        $totalCommits = [int](Invoke-Git -C $dir rev-list --count $range)
        $reactorCommits = [int](Invoke-Git -C $dir rev-list --count $range -- $script:RustHarnessLibPath)
        $log = Invoke-Git -C $dir log --format=%H%x09%s $range -- $perfPath
        $perfCommits = @($log -split "`n" | Where-Object { $_ } | ForEach-Object {
                $sha, $subject = $_ -split "`t", 2
                [ordered]@{ sha = $sha; subject = $subject }
            })
    }
    $diffStat = Invoke-Git -C $dir diff --stat=120 $oldRef $newRef -- $perfPath
    $diff = Invoke-Git -C $dir diff $oldRef $newRef -- $perfPath
    & git -C $dir diff --quiet $oldRef $newRef -- "$perfPath/src/main.rs"
    if ($LASTEXITCODE -gt 1) { throw "git diff of src/main.rs failed (exit $LASTEXITCODE)" }
    $mainRsChanged = ($LASTEXITCODE -eq 1)
    # `diff --quiet` exits 1 for "changed"; don't let that become the script's exit code.
    $global:LASTEXITCODE = 0
    $truncated = $diff.Length -gt $script:RustHarnessMaxDiffChars
    if ($truncated) { $diff = $diff.Substring(0, $script:RustHarnessMaxDiffChars) }

    # The Windows App SDK each pin deploys. /perf builds the C# harnesses on the new one.
    $setupLib = $script:RustHarnessSetupLibPath
    $newSetup = Get-RustSetupVersionsFromText -Text $(if (Test-Path -LiteralPath (Join-Path $dir $setupLib)) { Get-Content -LiteralPath (Join-Path $dir $setupLib) -Raw } else { '' })
    $oldSetupText = & git -C $dir show "${oldRef}:$setupLib" 2>$null
    $oldSetup = Get-RustSetupVersionsFromText -Text $(if ($LASTEXITCODE -eq 0) { @($oldSetupText) -join "`n" } else { '' })
    $global:LASTEXITCODE = 0

    $changes = [ordered]@{
        oldRef = $oldRef; newRef = $newRef; isAncestor = $isAncestor
        totalCommits = $totalCommits; reactorCommits = $reactorCommits; perfCommits = $perfCommits
        diffStat = $diffStat; diff = $diff; diffTruncated = $truncated; mainRsChanged = $mainRsChanged
        patch = [ordered]@{
            mainRsFound = $patch.MainRsFound; bootstrapNeutralized = $patch.BootstrapNeutralized
            gridBefore = $patch.GridBefore; gridMatched = $patch.GridMatched
        }
        windowsAppSdk = [ordered]@{ old = $oldSetup.Runtime; new = $newSetup.Runtime }
    }
    $changesJson = $changes | ConvertTo-Json -Depth 5 -Compress
    Set-StepOutput 'changes_b64' ([Convert]::ToBase64String([System.Text.Encoding]::UTF8.GetBytes($changesJson)))
    Set-StepOutput 'rust_repo' $dir
    Set-StepOutput 'prepared' 'true'

    Write-Host ''
    Write-Host ("commits: {0} total, {1} in {2}, {3} in {4}" -f ($totalCommits ?? 'n/a'), ($reactorCommits ?? 'n/a'), $script:RustHarnessLibPath, $perfCommits.Count, $perfPath)
    Write-Host ("reactor_perf src/main.rs changed: {0}; upstream grid: {1}" -f $mainRsChanged, ($patch.GridBefore ?? 'not found'))
    Write-Host ("Windows App SDK deployed: {0} -> {1}" -f ($oldSetup.Runtime ?? 'unknown'), ($newSetup.Runtime ?? 'unknown'))
    if ($diffStat) { Write-Host $diffStat }

    # ── 5. Optional local smoke run ──────────────────────────────────────────────
    $smokeResult = $null
    if ($Smoke) {
        $smokeOut = Join-Path $WorkDir 'smoke'
        New-Item -ItemType Directory -Path $smokeOut -Force | Out-Null
        & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'Run-PerfBenchmark.ps1') -RustSmoke -RustRepo $dir -OutDir $smokeOut -Percent 50 -Duration $SmokeDuration
        $smokeJson = Join-Path $smokeOut 'rust-smoke.json'
        if (Test-Path -LiteralPath $smokeJson) { $smokeResult = Get-Content -LiteralPath $smokeJson -Raw | ConvertFrom-Json }
        Write-Host ("smoke: {0}" -f $(if ($smokeResult -and $smokeResult.ok) { 'OK' } else { 'FAILED' }))
    }

    if ($BodyPath) {
        $changesObj = $changesJson | ConvertFrom-Json
        $body = Format-RustRefBumpBody -Changes $changesObj -Smoke $smokeResult -Branch $Branch
        Set-Content -LiteralPath $BodyPath -Value $body -Encoding UTF8
        Write-Host "PR body written to $BodyPath"
    }
}
finally {
    [Console]::OutputEncoding = $prevEncoding
}
# Actions' pwsh wrapper exits with $LASTEXITCODE, so finish on an explicit success.
exit 0
