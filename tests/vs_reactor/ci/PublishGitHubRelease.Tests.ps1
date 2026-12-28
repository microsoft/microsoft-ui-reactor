<#
.SYNOPSIS
    Headless tests for the run checks in tools/Publish-GitHubRelease.ps1: which Official pipeline
    runs it will take release assets from.

.DESCRIPTION
    No network, no az or gh. The script is dot-sourced, which loads its functions without running
    it, and its checks are fed build and timeline records shaped like the Azure DevOps REST
    responses. Each case breaks one property of a good run, so a check that stops working lets
    its case through.

    Run locally:  pwsh tests/vs_reactor/ci/PublishGitHubRelease.Tests.ps1
#>
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Run these tests with PowerShell 7 (pwsh).' }

$script:Pass = 0
$script:Fail = 0
$script:Failures = New-Object System.Collections.Generic.List[string]

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if ($Condition) { $script:Pass++ }
    else { $script:Fail++; $script:Failures.Add($Message) }
}

function Get-Error([scriptblock] $Block) {
    try { & $Block | Out-Null; '' } catch { $_.Exception.Message }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
# Dot-sourcing must only define functions. If it ran the release flow, it would call az here.
. (Join-Path $repoRoot 'tools\Publish-GitHubRelease.ps1') -Tag 'v0.1.0-preview.19'
Assert-True ($version -eq '0.1.0-preview.19') 'Dot-sourcing must bind -Tag and derive the version.'
Assert-True ([bool](Get-Command Invoke-PublishGitHubRelease -ErrorAction SilentlyContinue)) 'Dot-sourcing must load the release flow without running it.'

function New-Build([hashtable] $Override = @{}) {
    $build = [pscustomobject]@{
        id = 140000
        definition = [pscustomobject]@{ id = 1181 }
        sourceBranch = 'refs/tags/v0.1.0-preview.19'
        status = 'completed'
        result = 'succeeded'
        templateParameters = [pscustomobject]@{ version = 'auto'; publishNuGet = 'False' }
    }
    foreach ($key in $Override.Keys) { $build.$key = $Override[$key] }
    $build
}

function New-Timeline([string] $State = 'completed', [string] $Result = 'succeeded', [switch] $NoPublishStage) {
    $records = @(
        [pscustomobject]@{ type = 'Stage'; identifier = 'build'; state = 'completed'; result = 'succeeded' }
        # The stage's phases and jobs (identifiers as in a real run) can succeed while the stage waits.
        [pscustomobject]@{ type = 'Phase'; identifier = 'Production_PublishNuGet.ReleaseCompliance'; state = 'completed'; result = 'succeeded' }
        [pscustomobject]@{ type = 'Job'; identifier = 'Production_PublishNuGet.ReleaseCompliance.__default'; state = 'completed'; result = 'succeeded' }
    )
    if (-not $NoPublishStage) {
        $records += [pscustomobject]@{ type = 'Stage'; identifier = 'Production_PublishNuGet'; state = $State; result = $Result }
    }
    [pscustomobject]@{ records = $records }
}

# --- Assert-OfficialBuild ---------------------------------------------------------------------

Assert-True ((Get-Error { Assert-OfficialBuild (New-Build) }) -eq '') 'A succeeded Official tag run with version auto must be accepted.'
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ templateParameters = [pscustomobject]@{ version = '0.1.0-preview.19' } }) }) -eq '') `
    "A run queued with the tag's own version must be accepted."
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ templateParameters = $null }) }) -eq '') `
    'A run without template parameters (the defaults) must be accepted.'

$otherPipeline = Get-Error { Assert-OfficialBuild (New-Build @{ definition = [pscustomobject]@{ id = 1185 } }) }
Assert-True ($otherPipeline -match 'is from pipeline 1185, not the Official pipeline 1181') "A run of another pipeline must be refused. Got: [$otherPipeline]"
$otherRef = Get-Error { Assert-OfficialBuild (New-Build @{ sourceBranch = 'refs/heads/main' }) }
Assert-True ($otherRef -match 'ran on refs/heads/main, not refs/tags/v0\.1\.0-preview\.19') "A run of another ref must be refused. Got: [$otherRef]"
$failed = Get-Error { Assert-OfficialBuild (New-Build @{ result = 'partiallySucceeded' }) }
Assert-True ($failed -match 'is completed/partiallySucceeded') "A run that didn't fully succeed must be refused. Got: [$failed]"
$versionOverride = Get-Error { Assert-OfficialBuild (New-Build @{ templateParameters = [pscustomobject]@{ version = '0.1.0-preview.20' } }) }
Assert-True ($versionOverride -match "was queued with version '0\.1\.0-preview\.20', not 'auto' or 0\.1\.0-preview\.19") `
    "A run queued with another version must be refused. Got: [$versionOverride]"

# --- Assert-PublishStageSucceeded -------------------------------------------------------------

Assert-True ((Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline) }) -eq '') 'A run whose publish stage succeeded must be accepted.'
$waiting = Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline 'pending' '') }
Assert-True ($waiting -match "Production_PublishNuGet stage is pending/\. Release only after it succeeds") `
    "A run still waiting for publish approval must be refused. Got: [$waiting]"
$skipped = Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline 'completed' 'skipped') }
Assert-True ($skipped -match 'stage is completed/skipped') "A run whose publish stage was skipped must be refused. Got: [$skipped]"
$noStage = Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline -NoPublishStage) }
Assert-True ($noStage -match 'has no Production_PublishNuGet stage') "A run without the publish stage must be refused. Got: [$noStage]"

# --- -ManualNuGetUpload -----------------------------------------------------------------------

# The publish stage of run 136813 (preview.19), whose API key nuget.org rejected, without its
# injected SDL tasks. $Override changes the result of the record with that name.
function New-FailedPushTimeline([hashtable] $Override = @{}, [string[]] $Without = @()) {
    $p = 'Production_PublishNuGet'
    $rows = @(
        @('b', $null, 'Stage', 'build', 'build', 'succeeded', $null),
        @('s', $null, 'Stage', $p, $p, 'failed', $null),
        @('c', 's', 'Checkpoint', 'Checkpoint', 'Checkpoint', 'succeeded', $null),
        @('ca', 'c', 'Checkpoint.Approval', 'guid', 'Checkpoint.Approval', 'succeeded', $null),
        @('a', 's', 'Phase', "$p.ApprovalService", 'ApprovalService', 'succeeded', $null),
        @('r', 's', 'Phase', "$p.ReleaseCompliance", 'ReleaseCompliance', 'succeeded', $null),
        @('rj', 'r', 'Job', "$p.ReleaseCompliance.__default", 'ReleaseCompliance job', 'succeeded', $null),
        @('p', 's', 'Phase', "$p.push", 'push', 'failed', $null),
        @('pj', 'p', 'Job', "$p.push.push", 'push job', 'failed', $null),
        @('t1', 'pj', 'Task', $null, 'Validate SBoM Manifest', 'succeeded', '1ESGPTRunTask'),
        @('t2', 'pj', 'Task', $null, 'Publish NuGet packages (nuget.org)', 'failed', 'NuGetCommand'),
        @('t3', 'pj', 'Task', $null, 'Component Detection', 'skipped', 'ComponentGovernanceComponentDetection'),
        @('t4', 'pj', 'Task', $null, 'Finalize Job', 'succeeded', $null)
    )
    $records = foreach ($row in $rows) {
        if ($row[4] -in $Without) { continue }
        $result = if ($Override.ContainsKey($row[4])) { $Override[$row[4]] } else { $row[5] }
        [pscustomobject]@{
            id = $row[0]; parentId = $row[1]; type = $row[2]; identifier = $row[3]; name = $row[4]; state = 'completed'; result = $result
            task = if ($row[6]) { [pscustomobject]@{ name = $row[6] } } else { $null }
        }
    }
    [pscustomobject]@{ records = @($records) }
}

$failedPublish = New-FailedPushTimeline
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ result = 'failed' }) }) -match 'is completed/failed') 'Without -ManualNuGetUpload a failed run must be refused.'
Assert-True ((Get-Error { Assert-PublishStageSucceeded (New-Build) $failedPublish }) -match 'stage is completed/failed') 'Without -ManualNuGetUpload a failed publish stage must be refused.'

$ManualNuGetUpload = $true
$noBuildId = Get-Error { Get-OfficialBuild @{} }
Assert-True ($noBuildId -match '-ManualNuGetUpload needs -BuildId') "-ManualNuGetUpload without -BuildId must be refused. Got: [$noBuildId]"
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ result = 'failed' }) }) -eq '') 'With -ManualNuGetUpload a failed run must be accepted.'
Assert-True ((Get-Error { Assert-PublishStageSucceeded (New-Build) $failedPublish }) -eq '') 'With -ManualNuGetUpload an approved run where only the nuget.org push failed must be accepted.'
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ result = 'canceled' }) }) -match 'is completed/canceled') 'With -ManualNuGetUpload a canceled run must be refused.'
Assert-True ((Get-Error { Assert-OfficialBuild (New-Build @{ result = 'failed'; sourceBranch = 'refs/heads/main' }) }) -match 'ran on refs/heads/main') 'With -ManualNuGetUpload a run of another ref must still be refused.'
Assert-True ((Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline) }) -match 'is only for a failed one') 'With -ManualNuGetUpload a succeeded publish stage must be refused.'
Assert-True ((Get-Error { Assert-PublishStageSucceeded (New-Build) (New-Timeline 'pending' '') }) -match 'is only for a failed one') 'With -ManualNuGetUpload a publish stage still waiting for approval must be refused.'
$buildFailed = New-FailedPushTimeline @{ build = 'failed' }
$otherStage = Get-Error { Assert-PublishStageSucceeded (New-Build) $buildFailed }
Assert-True ($otherStage -match "other stages that didn't succeed: build completed/failed") "With -ManualNuGetUpload another failed stage must be refused. Got: [$otherStage]"

$refused = @(
    @{ Case = 'a denied approval'; Timeline = New-FailedPushTimeline @{ 'Checkpoint.Approval' = 'failed'; Checkpoint = 'failed'; push = 'skipped' }; Expect = "didn't fail only at the push: .*'Checkpoint\.Approval' completed/failed" }
    @{ Case = 'a run without an approval record'; Timeline = New-FailedPushTimeline -Without 'Checkpoint.Approval'; Expect = 'has no approval' }
    @{ Case = 'a failed compliance check'; Timeline = New-FailedPushTimeline @{ 'ReleaseCompliance job' = 'failed'; ReleaseCompliance = 'failed' }; Expect = "'ReleaseCompliance' completed/failed" }
    @{ Case = 'a skipped compliance check'; Timeline = New-FailedPushTimeline @{ ReleaseCompliance = 'skipped' }; Expect = "'ReleaseCompliance' completed/skipped" }
    @{ Case = 'a run without the compliance gate'; Timeline = New-FailedPushTimeline -Without 'ReleaseCompliance'; Expect = 'has no ReleaseCompliance gate' }
    @{ Case = 'a failed SBOM check'; Timeline = New-FailedPushTimeline @{ 'Validate SBoM Manifest' = 'failed'; 'Publish NuGet packages (nuget.org)' = 'skipped' }; Expect = "'Validate SBoM Manifest' completed/failed" }
    @{ Case = 'a skipped SBOM check'; Timeline = New-FailedPushTimeline @{ 'Validate SBoM Manifest' = 'skipped' }; Expect = 'no evidence that its packages passed the SBOM check' }
    @{ Case = 'a run without an SBOM check'; Timeline = New-FailedPushTimeline -Without 'Validate SBoM Manifest'; Expect = 'no evidence that its packages passed the SBOM check' }
    @{ Case = 'a push that never ran'; Timeline = New-FailedPushTimeline @{ 'Publish NuGet packages (nuget.org)' = 'skipped' }; Expect = "isn't what failed" }
)
foreach ($case in $refused) {
    $message = Get-Error { Assert-PublishStageSucceeded (New-Build) $case.Timeline }
    Assert-True ($message -match $case.Expect) "With -ManualNuGetUpload $($case.Case) must be refused. Got: [$message]"
}
$ManualNuGetUpload = $false

# --- Assert-SamePackageContents ---------------------------------------------------------------

$packages = Join-Path ([System.IO.Path]::GetTempPath()) "reactor-package-tests-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $packages | Out-Null
try {
    function New-Package([string] $Name, [hashtable] $Files) {
        $path = Join-Path $packages $Name
        $zip = [System.IO.Compression.ZipFile]::Open($path, 'Create')
        try {
            foreach ($file in $Files.Keys) {
                $writer = [System.IO.StreamWriter]::new($zip.CreateEntry($file).Open())
                try { $writer.Write($Files[$file]) } finally { $writer.Dispose() }
            }
        } finally { $zip.Dispose() }
        $path
    }
    $signed = New-Package 'signed.nupkg' @{ 'lib/a.dll' = 'a'; 'a.nuspec' = 'n'; '.signature.p7s' = 'author' }
    $countersigned = New-Package 'countersigned.nupkg' @{ 'lib/a.dll' = 'a'; 'a.nuspec' = 'n'; '.signature.p7s' = 'author+nuget.org' }
    $changed = New-Package 'changed.nupkg' @{ 'lib/a.dll' = 'b'; 'a.nuspec' = 'n'; '.signature.p7s' = 'author' }
    $extra = New-Package 'extra.nupkg' @{ 'lib/a.dll' = 'a'; 'lib/b.dll' = 'b'; 'a.nuspec' = 'n' }
    $missing = New-Package 'missing.nupkg' @{ 'a.nuspec' = 'n' }

    Assert-True ((Get-Error { Assert-SamePackageContents $signed $countersigned 'p' }) -eq '') "nuget.org's added signature must not count as a difference."
    Assert-True ((Get-Error { Assert-SamePackageContents $signed $changed 'p' }) -match 'Different files: lib/a\.dll\.') 'A changed file must be refused.'
    Assert-True ((Get-Error { Assert-SamePackageContents $signed $extra 'p' }) -match 'Different files: lib/b\.dll\.') 'A file only nuget.org has must be refused.'
    Assert-True ((Get-Error { Assert-SamePackageContents $signed $missing 'p' }) -match 'Different files: lib/a\.dll\.') 'A file only the build has must be refused.'
    # A zero-width joiner makes a different name that culture-aware comparison treats as the same.
    $lookalike = New-Package 'lookalike.nupkg' @{ 'lib/a.dll' = 'a'; "lib/a$([char] 0x200D).dll" = 'evil'; 'a.nuspec' = 'n' }
    Assert-True ((Get-Error { Assert-SamePackageContents $signed $lookalike 'p' }) -match 'Different files') 'An extra file with a look-alike name must be refused.'
    $fakeSignature = New-Package 'fake-signature.nupkg' @{ 'lib/a.dll' = 'a'; 'a.nuspec' = 'n'; '.signature.p7s' = 'author'; ".signature$([char] 0x200D).p7s" = 'evil' }
    Assert-True ((Get-Error { Assert-SamePackageContents $signed $fakeSignature 'p' }) -match 'Different files') 'Only the real signature file may be left out of the comparison.'

    # --- Assert-PackagesOnNuGetOrg, with nuget.org and the signature check stubbed ---
    $script:Requested = @(); $script:AuthorChecked = @(); $script:Serve = @{}
    function Invoke-WebRequest([string] $Uri, [string] $OutFile) {
        $script:Requested += $Uri
        $source = if ($script:Serve.ContainsKey($Uri)) { $script:Serve[$Uri] } else { $signed }
        if (-not $source) { throw '404 (Not Found)' }
        Copy-Item $source $OutFile
    }
    function Assert-MicrosoftNuGetAuthor([string] $Package, [string] $Label) {
        $script:AuthorChecked += $Label
        if ($script:AuthorFails) { throw "$Label has no Microsoft author signature" }
    }
    $script:AuthorFails = $false
    $assets = foreach ($id in $packageIds) { Copy-Item $signed (Join-Path $packages "$id.$version.nupkg") -PassThru | ForEach-Object FullName }
    $urls = @($packageIds | ForEach-Object { "https://www.nuget.org/api/v2/package/$_/$version" })
    $scratch = Join-Path $packages 'scratch'

    Assert-True ((Get-Error { Assert-PackagesOnNuGetOrg $assets $scratch 3>$null }) -eq '') 'Matching packages on nuget.org must be accepted.'
    Assert-True (($script:Requested -join ' ') -eq ($urls -join ' ')) "All three packages must be downloaded from nuget.org. Got: [$script:Requested]"
    Assert-True ($script:AuthorChecked.Count -eq 3) "nuget.org's copies must have their author signature checked. Got: [$script:AuthorChecked]"
    $script:Serve = @{ $urls[2] = $changed }
    Assert-True ((Get-Error { Assert-PackagesOnNuGetOrg $assets $scratch 3>$null }) -match 'Devtools.*is not the package this build signed') 'A mismatch in the last package must be refused.'
    $script:Serve = @{ $urls[1] = $null }
    Assert-True ((Get-Error { Assert-PackagesOnNuGetOrg $assets $scratch 3>$null }) -match 'Could not download Microsoft\.UI\.Reactor\.Advanced') 'A package missing from nuget.org must be refused.'
    $script:Serve = @{}; $script:AuthorFails = $true
    Assert-True ((Get-Error { Assert-PackagesOnNuGetOrg $assets $scratch 3>$null }) -match 'no Microsoft author signature') "A nuget.org copy without Microsoft's author signature must be refused."
} finally {
    Remove-Item -Recurse -Force $packages
}

Write-Host "Publish-GitHubRelease tests: $script:Pass passed, $script:Fail failed."
if ($script:Fail -gt 0) {
    $script:Failures | ForEach-Object { Write-Host "FAIL: $_" -ForegroundColor Red }
    exit 1
}
exit 0
