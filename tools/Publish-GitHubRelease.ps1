#Requires -Version 7.4
<#
.SYNOPSIS
    Creates the draft GitHub release for a Reactor version from the signed OneBranch build.

.DESCRIPTION
    GitHub releases carry only files the OneBranch Official pipeline (definition 1181 in
    github-private/microsoft) built and signed. The pipeline can't create the release itself:
    the microsoft org caps the personal access tokens a GitHub service connection would need at
    8 days. So a maintainer runs this script with their own `az` and `gh` logins after that
    pipeline's run for the tag has succeeded, nuget.org publish included.

    The script:
      1. Finds the succeeded Official run for the tag (or takes -BuildId). It checks the run was
         built from the tag's commit, with the version parameter left as 'auto', and that its
         Production_PublishNuGet stage succeeded, so nothing is released before nuget.org has it.
         With -ManualNuGetUpload it instead requires that the stage was approved and that its
         push to nuget.org is the only thing that failed. After step 4 it checks nuget.org's
         packages: Microsoft author signature, and the same files as the run's signed ones.
      2. Downloads its drop_build_main and drop_build_vsix artifacts.
      3. Picks the release assets: the three .nupkg files, reactor-skill-kit-<version>.zip and
         Reactor.VsExtension.vsix.
         .snupkg symbol packages are not attached (they go to nuget.org with the push,
         or are uploaded there by hand after a -ManualNuGetUpload).
      4. Verifies each asset is Microsoft-signed: the NuGet author signature on every .nupkg,
         Authenticode on every .dll/.exe inside the packages, the kit and the VSIX and on the
         kit's PowerShell scripts, and the VSIX's OPC package signature (covers every part,
         Microsoft signer, trusted code-signing chain). A signer is Microsoft only when its
         certificate's organization is exactly "Microsoft Corporation" (tools/SignatureChecks.ps1).
         Any unsigned or non-Microsoft file stops the script.
      5. Creates a DRAFT GitHub release with those files and the notes from
         tools/release-notes.template.md. It never publishes: the release owner reviews the
         draft and publishes it with `gh release edit <tag> --draft=false`.

    Run with -WhatIf to do steps 1-4 without creating anything.

.PARAMETER Tag
    The release tag, for example v0.1.0-preview.19.

.PARAMETER BuildId
    The Official pipeline run to take the files from. Defaults to the latest succeeded run for
    the tag. The same checks apply either way.

.PARAMETER ManualNuGetUpload
    For a run whose push to nuget.org failed after the publish was approved, and whose signed
    packages a package owner then uploaded by hand. Needs -BuildId. Everything else in the run
    must have succeeded, and every file in nuget.org's packages must match the run's.

.PARAMETER Repository
    The GitHub repository to create the release in.

.PARAMETER Organization
    The Azure DevOps organization of the Official pipeline.

.PARAMETER Project
    The Azure DevOps project of the Official pipeline.

.PARAMETER DefinitionId
    The Official pipeline's definition id.

.PARAMETER WorkDirectory
    Parent folder for this run's downloads. Each run makes its own subfolder and deletes only
    that, after creating the release. Defaults to the temp folder.

.EXAMPLE
    pwsh tools/Publish-GitHubRelease.ps1 -Tag v0.1.0-preview.19 -WhatIf

.EXAMPLE
    pwsh tools/Publish-GitHubRelease.ps1 -Tag v0.1.0-preview.19

.EXAMPLE
    pwsh tools/Publish-GitHubRelease.ps1 -Tag v0.1.0-preview.19 -BuildId 136813 -ManualNuGetUpload -WhatIf
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Tag,

    [int] $BuildId,

    [switch] $ManualNuGetUpload,

    [string] $Repository = 'microsoft/microsoft-ui-reactor',
    [string] $Organization = 'github-private',
    [string] $Project = 'microsoft',
    [int] $DefinitionId = 1181,
    [string] $WorkDirectory = [System.IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$version = $Tag.Substring(1)
$packageIds = 'Microsoft.UI.Reactor', 'Microsoft.UI.Reactor.Advanced', 'Microsoft.UI.Reactor.Devtools'
$publishStage = 'Production_PublishNuGet'
. (Join-Path $PSScriptRoot 'SignatureChecks.ps1')

function Assert-Tool([string] $name, [string] $hint) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) { throw "'$name' is not on PATH. $hint" }
}

function Invoke-Native([string] $file, [string[]] $arguments) {
    $output = & $file @arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) { throw "$file $($arguments -join ' ') failed (exit $LASTEXITCODE):`n$output" }
    $output
}

function Get-AdoHeaders {
    # 499b84ac-... is the Azure DevOps resource ID.
    $token = & az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $token) {
        throw "Could not get an Azure DevOps token. Run 'az login' with an account that can read $Organization/$Project."
    }
    @{ Authorization = "Bearer $token" }
}

function Get-OfficialBuild($headers) {
    if ($ManualNuGetUpload -and -not $BuildId) { throw '-ManualNuGetUpload needs -BuildId: name the run whose packages were uploaded.' }
    $base = "https://dev.azure.com/$Organization/$Project/_apis/build/builds"
    if ($BuildId) {
        $build = Invoke-RestMethod -Headers $headers "$base/$($BuildId)?api-version=7.1"
    } else {
        $query = "definitions=$DefinitionId&branchName=refs/tags/$Tag&statusFilter=completed&resultFilter=succeeded&queryOrder=finishTimeDescending&`$top=1&api-version=7.1"
        $build = (Invoke-RestMethod -Headers $headers "$($base)?$query").value | Select-Object -First 1
        if (-not $build) {
            throw "No succeeded run of pipeline $DefinitionId for refs/tags/$Tag. Wait for the Official run (including $publishStage) to succeed, or pass -BuildId."
        }
    }
    Assert-OfficialBuild $build
    $timeline = Invoke-RestMethod -Headers $headers "$base/$($build.id)/timeline?api-version=7.1"
    Assert-PublishStageSucceeded $build $timeline
    $build
}

# What makes a run releasable, apart from its commit. Separate from the REST calls so tests can
# feed it recorded build records.
function Assert-OfficialBuild($build) {
    if ($build.definition.id -ne $DefinitionId) { throw "Build $($build.id) is from pipeline $($build.definition.id), not the Official pipeline $DefinitionId." }
    if ($build.sourceBranch -ne "refs/tags/$Tag") { throw "Build $($build.id) ran on $($build.sourceBranch), not refs/tags/$Tag." }
    # A failed publish stage fails the whole run. Assert-PublishStageSucceeded checks the stages.
    $accepted = if ($ManualNuGetUpload) { 'failed' } else { 'succeeded' }
    if ($build.status -ne 'completed' -or $build.result -ne $accepted) {
        throw "Build $($build.id) is $($build.status)/$($build.result). Only a succeeded Official run may be released, or with -ManualNuGetUpload one where only $publishStage failed."
    }
    # A queued run can override the version; a tag build must leave it as 'auto' so the packages
    # carry the tag's version (the build's own guard checks this too).
    $parameters = $build.PSObject.Properties['templateParameters']
    $requested = if ($parameters -and $parameters.Value -and $parameters.Value.PSObject.Properties['version']) { "$($parameters.Value.version)".Trim() } else { '' }
    if ($requested -and $requested -ne 'auto' -and $requested -ne $version) {
        throw "Build $($build.id) was queued with version '$requested', not 'auto' or $version."
    }
}

function Assert-PublishStageSucceeded($build, $timeline) {
    $stage = @($timeline.records | Where-Object { $_.type -eq 'Stage' -and $_.identifier -eq $publishStage })
    if ($stage.Count -ne 1) { throw "Build $($build.id) has no $publishStage stage, so nothing from it reached nuget.org." }
    if ($ManualNuGetUpload) {
        if ($stage[0].state -ne 'completed' -or $stage[0].result -ne 'failed') {
            throw "Build $($build.id)'s $publishStage stage is $($stage[0].state)/$($stage[0].result). -ManualNuGetUpload is only for a failed one."
        }
        $others = @($timeline.records | Where-Object { $_.type -eq 'Stage' -and $_.identifier -ne $publishStage })
        $bad = @($others | Where-Object { $_.state -ne 'completed' -or $_.result -ne 'succeeded' })
        if ($others.Count -eq 0 -or $bad.Count -gt 0) {
            throw "Build $($build.id) has other stages that didn't succeed: $(@($bad | ForEach-Object { "$($_.identifier) $($_.state)/$($_.result)" }) -join ', ')."
        }
        Assert-OnlyNuGetPushFailed $build $timeline $stage[0]
        return
    }
    if ($stage[0].state -ne 'completed' -or $stage[0].result -ne 'succeeded') {
        throw "Build $($build.id)'s $publishStage stage is $($stage[0].state)/$($stage[0].result). Release only after it succeeds."
    }
}

# A denied approval or a failed compliance or SBOM check fails the publish stage too, and none of
# those may be worked around by uploading by hand. So the approval and both gates must have passed,
# and the NuGet push task must be the only one that failed.
function Assert-OnlyNuGetPushFailed($build, $timeline, $stage) {
    $inStage = [System.Collections.Generic.List[object]]::new()
    $parents = @($stage.id)
    while ($parents.Count -gt 0) {
        $children = @($timeline.records | Where-Object { $_.parentId -and $_.parentId -in $parents })
        foreach ($child in $children) { $inStage.Add($child) }
        $parents = @($children | ForEach-Object { $_.id })
    }

    $approvals = @($inStage | Where-Object { $_.type -eq 'Checkpoint.Approval' })
    if ($approvals.Count -eq 0) { throw "Build $($build.id) has no approval for $publishStage. -ManualNuGetUpload is only for a publish that was approved." }
    foreach ($gate in 'ApprovalService', 'ReleaseCompliance') {
        if (@($inStage | Where-Object { $_.type -eq 'Phase' -and $_.identifier -eq "$publishStage.$gate" }).Count -ne 1) {
            throw "Build $($build.id) has no $gate gate in $publishStage, so there is no evidence it passed."
        }
    }

    # The push task fails its job and phase with it. Skipped tasks are the ones after the failure.
    $isPush = { ($_.type -eq 'Task' -and $_.PSObject.Properties['task'] -and $_.task -and $_.task.name -eq 'NuGetCommand') -or
        ($_.type -in 'Phase', 'Job' -and $_.identifier -in "$publishStage.push", "$publishStage.push.push") }
    $bad = @($inStage | Where-Object { -not (& $isPush) } | Where-Object {
        $_.state -ne 'completed' -or $_.result -notin 'succeeded', 'succeededWithIssues', 'skipped' -or
        ($_.result -eq 'skipped' -and $_.type -ne 'Task') })
    if ($bad.Count -gt 0) {
        throw "Build $($build.id)'s $publishStage stage didn't fail only at the push: $(@($bad | ForEach-Object { "$($_.type) '$($_.name)' $($_.state)/$($_.result)" }) -join ', '). Don't upload its packages by hand."
    }
    # Skipped is fine for the tasks after the push, but not for the SBOM check before it.
    $sbom = @($inStage | Where-Object { $_.type -eq 'Task' -and $_.name -match 'Validate SBoM Manifest' })
    if ($sbom.Count -eq 0 -or @($sbom | Where-Object { $_.result -ne 'succeeded' }).Count -gt 0) {
        throw "Build $($build.id) has no evidence that its packages passed the SBOM check. Don't upload them by hand."
    }
    $push = @($inStage | Where-Object { $_.type -eq 'Task' -and $_.PSObject.Properties['task'] -and $_.task -and $_.task.name -eq 'NuGetCommand' })
    if ($push.Count -ne 1 -or $push[0].result -ne 'failed') { throw "Build $($build.id)'s push to nuget.org isn't what failed." }
}

function Get-TagCommit {
    $ref = Invoke-Native gh @('api', "repos/$Repository/git/ref/tags/$Tag") | ConvertFrom-Json
    $object = $ref.object
    # Annotated tags point at a tag object; follow it to the commit.
    while ($object.type -eq 'tag') {
        $object = (Invoke-Native gh @('api', "repos/$Repository/git/tags/$($object.sha)") | ConvertFrom-Json).object
    }
    $object.sha
}

function Save-BuildArtifact($headers, $build, [string] $name, [string] $destination) {
    $uri = "https://dev.azure.com/$Organization/$Project/_apis/build/builds/$($build.id)/artifacts?artifactName=$name&api-version=7.1"
    $artifact = Invoke-RestMethod -Headers $headers $uri -SkipHttpErrorCheck -StatusCodeVariable status
    if ($status -ge 400 -and $status -ne 404) { throw "Reading the '$name' artifact of build $($build.id) failed (HTTP $status)." }
    if ($status -eq 404 -or -not $artifact.resource.downloadUrl) { throw "Build $($build.id) has no '$name' artifact." }
    $zip = Join-Path $destination "$name.zip"
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Write-Host "Downloading $name from build $($build.id)..."
    Invoke-WebRequest -Headers $headers -Uri $artifact.resource.downloadUrl -OutFile $zip
    Expand-Archive -Path $zip -DestinationPath $destination -Force
    Remove-Item $zip
    $root = Join-Path $destination $name
    if (-not (Test-Path $root)) { throw "The '$name' artifact didn't extract to $root." }
    $root
}

function Get-ReleaseAssets([string] $drop, [string] $vsixDrop) {
    $assets = [System.Collections.Generic.List[string]]::new()
    foreach ($id in $packageIds) {
        $package = Join-Path $drop "nupkg/$id.$version.nupkg"
        if (-not (Test-Path $package)) { throw "Missing $id.$version.nupkg in drop_build_main/nupkg." }
        $assets.Add($package)
    }
    $kit = Join-Path $drop "kit/reactor-skill-kit-$version.zip"
    if (-not (Test-Path $kit)) { throw "Missing reactor-skill-kit-$version.zip in drop_build_main/kit." }
    $assets.Add($kit)
    $vsix = Join-Path $vsixDrop 'vsix/Reactor.VsExtension.vsix'
    if (-not (Test-Path $vsix)) { throw 'Missing Reactor.VsExtension.vsix in drop_build_vsix/vsix.' }
    $assets.Add($vsix)
    $assets
}

function Assert-ReleaseAssetsSigned([string[]] $assets, [string] $scratch) {
    foreach ($asset in $assets) {
        $name = [System.IO.Path]::GetFileName($asset)
        if ($name -like '*.nupkg') {
            Assert-MicrosoftNuGetAuthor $asset $name
            $count = Assert-SignedContents $asset $scratch
        } elseif ($name -like '*.zip') {
            $count = Assert-SignedContents $asset $scratch -Scripts
        } elseif ($name -like '*.vsix') {
            Assert-MicrosoftOpcSignature $asset $name | ForEach-Object { Write-Host "  $_" }
            $count = Assert-SignedContents $asset $scratch
        } else {
            throw "Don't know how to verify $name."
        }
        Write-Host "  $name signed by Microsoft ($count files checked)"
    }
}

# SHA-256 of every file in a package, by entry name. The signature is left out: nuget.org adds its
# own countersignature, so its copy of a package never matches the uploaded one byte for byte.
function Get-PackageFileHashes([string] $package) {
    $hashes = [System.Collections.Generic.Dictionary[string, string]]::new([System.StringComparer]::Ordinal)
    $zip = [System.IO.Compression.ZipFile]::OpenRead($package)
    try {
        foreach ($entry in $zip.Entries) {
            if ([string]::Equals($entry.FullName, '.signature.p7s', [System.StringComparison]::Ordinal)) { continue }
            $stream = $entry.Open()
            try { $hashes.Add($entry.FullName, [Convert]::ToHexString([System.Security.Cryptography.SHA256]::HashData($stream))) }
            finally { $stream.Dispose() }
        }
    } finally {
        $zip.Dispose()
    }
    $hashes
}

function Assert-SamePackageContents([string] $signed, [string] $published, [string] $name) {
    $expected = Get-PackageFileHashes $signed
    $actual = Get-PackageFileHashes $published
    if ($expected.Count -eq 0) { throw "$name from the build has no files." }
    # Ordinal: Sort-Object -Unique compares by culture, which can treat two different names as one.
    $names = [System.Collections.Generic.HashSet[string]]::new([string[]] @($expected.Keys), [System.StringComparer]::Ordinal)
    $names.UnionWith([string[]] @($actual.Keys))
    $different = @($names | Where-Object { -not $expected.ContainsKey($_) -or -not $actual.ContainsKey($_) -or $expected[$_] -ne $actual[$_] })
    if ($different.Count -gt 0) {
        throw "nuget.org's $name is not the package this build signed. Different files: $($different -join ', ')."
    }
    Write-Host "  $name on nuget.org matches the build ($($expected.Count) files compared)"
}

function Assert-PackagesOnNuGetOrg([string[]] $assets, [string] $scratch) {
    $folder = Join-Path $scratch 'nuget.org'
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    foreach ($id in $packageIds) {
        $name = "$id.$version.nupkg"
        $signed = @($assets | Where-Object { [System.IO.Path]::GetFileName($_) -eq $name })
        if ($signed.Count -ne 1) { throw "Expected one $name among the release assets, found $($signed.Count)." }
        $published = Join-Path $folder $name
        try {
            Invoke-WebRequest -Uri "https://www.nuget.org/api/v2/package/$id/$version" -OutFile $published
        } catch {
            throw "Could not download $name from nuget.org. It can take several minutes to appear after an upload. $($_.Exception.Message)"
        }
        Assert-MicrosoftNuGetAuthor $published "nuget.org's $name"
        Assert-SamePackageContents $signed[0] $published $name
    }
    Write-Warning "This can't check symbols. Make sure the three .snupkg files were uploaded to nuget.org too."
}

# 'draft' or 'published' when a release for the tag exists, else $null.
function Get-ExistingReleaseState {
    $json = & gh release view $Tag --repo $Repository --json isDraft 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    if (($json | ConvertFrom-Json).isDraft) { 'draft' } else { 'published' }
}

function Invoke-PublishGitHubRelease([bool] $dryRun) {
    Assert-Tool az 'Install the Azure CLI and run az login.'
    Assert-Tool gh 'Install the GitHub CLI and run gh auth login.'
    Assert-Tool dotnet 'Install the .NET SDK (see global.json).'
    Assert-Tool powershell.exe 'Run this on Windows: the VSIX package signature check needs Windows PowerShell.'
    Invoke-Native gh @('auth', 'status', '--hostname', 'github.com', '--active') | Out-Null

    $run = Join-Path $WorkDirectory "reactor-release-$Tag-$([guid]::NewGuid().ToString('N').Substring(0, 8))"
    New-Item -ItemType Directory -Path $run | Out-Null

    $headers = Get-AdoHeaders
    $build = Get-OfficialBuild $headers
    $tagCommit = Get-TagCommit
    if ($build.sourceVersion -ne $tagCommit) {
        throw "Build $($build.id) built $($build.sourceVersion), but $Tag points at $tagCommit."
    }
    Write-Host "Using Official run $($build.id) ($($build._links.web.href)) for $Tag at $tagCommit."
    $publishState = if ($ManualNuGetUpload) { 'failed, packages uploaded by hand' } else { 'succeeded' }
    Write-Host "  Queued by $($build.requestedFor.displayName) ($($build.reason)); $publishStage $publishState."

    $existing = Get-ExistingReleaseState
    if ($existing) {
        $message = if ($existing -eq 'draft') {
            "A draft GitHub release for $Tag already exists. Delete it (gh release delete $Tag --repo $Repository) and run this again."
        } else {
            "$Tag is already published on GitHub. Don't delete a published release; ask the release owner what to do."
        }
        if (-not $dryRun) { throw $message }
        Write-Warning $message
    }

    $artifacts = Join-Path $run 'artifacts'
    $drop = Save-BuildArtifact $headers $build 'drop_build_main' $artifacts
    $vsixDrop = Save-BuildArtifact $headers $build 'drop_build_vsix' $artifacts
    $assets = @(Get-ReleaseAssets $drop $vsixDrop)
    Write-Host 'Verifying signatures:'
    Assert-ReleaseAssetsSigned $assets $run
    if ($ManualNuGetUpload) {
        Write-Host 'Comparing with nuget.org:'
        Assert-PackagesOnNuGetOrg $assets $run
    }

    $template = Join-Path $PSScriptRoot 'release-notes.template.md'
    $notes = Join-Path $run 'release-notes.md'
    (Get-Content -Raw $template).Replace('{{VERSION}}', $version).Replace('{{TAG}}', $Tag) |
        Set-Content -Path $notes -Encoding utf8NoBOM

    $arguments = @('release', 'create', $Tag, '--repo', $Repository, '--verify-tag', '--draft',
        '--title', "Reactor $version", '--notes-file', $notes, '--generate-notes')
    if ($version.Contains('-')) { $arguments += '--prerelease' }
    $arguments += $assets

    if ($dryRun) {
        Write-Host "What if: would create a draft release for $Repository $Tag with:"
        $assets | ForEach-Object { Write-Host "  $([System.IO.Path]::GetFileName($_))" }
        Write-Host "Release notes and downloads kept in $run"
    } elseif ($PSCmdlet.ShouldProcess("$Repository $Tag", 'Create draft GitHub release')) {
        $url = (Invoke-Native gh $arguments).Trim()
        Remove-Item -Recurse -Force $run
        Write-Host "Created draft release: $url"
        Write-Host "Review it, then publish with: gh release edit $Tag --repo $Repository --draft=false"
    }
}

# Dot-sourcing (tests) loads the functions without running anything.
if ($MyInvocation.InvocationName -ne '.') {
    # -WhatIf only skips creating the release. Downloading and verifying always run. This has to
    # be reset at script scope: the Archive module's cmdlets don't see a function-scope reset.
    $dryRun = [bool] $WhatIfPreference
    $WhatIfPreference = $false
    Invoke-PublishGitHubRelease $dryRun
}