# Release runbook

This runbook describes how to prepare and trigger a public Microsoft.UI.Reactor preview release.

## Quick checklist (happy path)

Releases are **tag-driven**, but pushing a tag only *starts* the pipelines — it does **not** publish to NuGet.org. The two steps people most often miss (the approval gate and the two-person rule) are called out below.

1. **Pre-flight** — pick the next `v0.1.0-preview.N` and confirm the tag, GitHub release, and the three NuGet packages don't already exist (`git tag --list`, `gh release view`, NuGet.org). Make sure whoever will run step 5 has the [GitHub release prerequisites](#create-the-github-release). If `build/pipelines/` changed since the last release, queue a manual run of the OneBranch official pipeline (1181) on `main`, with **publishNuGet** unchecked, and make sure it succeeds before you tag. Ask the owner of the NuGet.org API key whether it's still valid (see [Check the NuGet.org API key](#check-the-nugetorg-api-key)). The `vsix` job is in the same build stage as the packages, so a VSIX build failure also blocks the NuGet.org publish: the two ship together.
2. **Prep PR (bump one property + recompile docs)** — bump `<ReactorPublicVersion>` in the root `Directory.Build.props` to the version you're about to tag, run `dotnet run --project tools/Reactor.DocPipeline -- compile --skip-screenshots --skip-diagrams`, and commit the regenerated `docs/guide` pages. That single property is the source of truth: the guide's `{{reactorVersion}}` token derives from it, and `README.md` is version-agnostic (no sweep needed). CI's docs freshness gate fails the PR if you bump the property without recompiling. Run the [VSIX manual checklist](../../src/vs-reactor/TESTING.md) on a release-candidate VSIX and attach the results to the PR. Use the VSIX in that PR's `Package` workflow artifact (same source, unsigned). If the artifact has none, the runner's desktop VSIX build failed, so build it locally with `pwsh src/vs-reactor/Build-Vsix.ps1 -Configuration Release` instead. New `dotnet new reactor` projects float to the latest Reactor, so also check that the Windows App SDK templates build clean against the same artifact's packages (see [Validate the release PR](#validate-the-release-pr)). Land a PR, merge to `main`.
3. **Tag `main`** — `git checkout main && git pull`, then `git tag -a v<version> -m "Release <version>"` and `git push origin v<version>`. This starts the GitHub `Package` workflow and the OneBranch official pipeline, and publishes the versioned docs site (see [Versioned documentation site](#versioned-documentation-site)).
4. **Publish to NuGet.org (gated)** — the tag push does **not** publish to NuGet.org. Rerun the template check against the tag run's packages, then approve the OneBranch `Production_PublishNuGet` stage, wait for the run to succeed, then verify the packages appear on NuGet.org.
5. **Create the GitHub release** — nothing creates it automatically. Once the OneBranch run has succeeded, run `pwsh tools/Publish-GitHubRelease.ps1 -Tag v<version>`. It creates a **draft** release from that run's signed files and never publishes it. Check the draft, then **ask the release owner before publishing it** (see [Create the GitHub release](#create-the-github-release)).
6. **Two-person rule** — the publish approver in step 4 **must be a different person than whoever pushed the tag** (a self-approval is rejected by the compliance gate). Line up a second approver *before* you tag.
7. **Smoke-test** — scaffold from the latest published template pack without `--reactor-version`, restore from NuGet.org only, and confirm it resolves the new version.

Each step is expanded in the sections below.

## Internal nightly channel

Reactor also has an internal nightly channel for signed pre-release packages on
the Azure Artifacts feed used by the OneBranch build. The nightly pipeline is
`build/pipelines/OneBranch.Nightly.Reactor.yml`; it runs on a daily schedule,
builds `main`, and publishes versions shaped like
`0.2.0-nightly.<yyyyMMdd>.<counter>` to the internal feed.

To consume the nightly channel internally, add this feed source to your
`nuget.config` and float the package version on the nightly label, for example:

`https://pkgs.dev.azure.com/github-private/microsoft/_packaging/microsoft-ui-reactor-internal/nuget/v3/index.json`

```xml
<PackageReference Include="Microsoft.UI.Reactor" Version="0.*-nightly*" />
```

Nightly packages are internal-only and auto-published; they do not go through
the public NuGet.org approval gate below.

## Release model

Reactor versions are tag-driven. A tag named `v0.1.0-preview.3` makes MinVer resolve package version `0.1.0-preview.3` for that exact commit. The tag push starts the GitHub packaging workflow and the OneBranch official pipeline; the OneBranch NuGet publish stage is approval-gated. The GitHub `Package` workflow only validates the build: its output is unsigned, so it never creates the GitHub release. The OneBranch pipeline doesn't create it either, because the microsoft org caps the GitHub tokens it would need at 8 days. A maintainer creates it with `tools/Publish-GitHubRelease.ps1`, which takes only the files the OneBranch run signed.

Prepare release content in a PR before tagging. Do not create the release tag first if docs need to point at the new version; otherwise the release assets are built from a commit whose docs still name the previous version. (The `dotnet new reactor` templates float to the latest Reactor, so a release needs no template bump, but check the templates against it before you tag. See [Validate the release PR](#validate-the-release-pr).)

See the [Quick checklist](#quick-checklist-happy-path) above for the actionable order.

## Choose the version

Use SemVer prerelease tags with the `v` prefix:

```powershell
$version = "0.1.0-preview.3"
$tag = "v$version"
```

Before starting, check that the tag and package version do not already exist:

```powershell
git fetch origin --tags
git tag --list $tag
gh release view $tag
```

Also check NuGet.org for already-published packages:

- `Microsoft.UI.Reactor`
- `Microsoft.UI.Reactor.Advanced`
- `Microsoft.UI.Reactor.Devtools` — **deprecated**. After publishing, mark the new version
  deprecated on NuGet.org (Manage package → Deprecation → "Legacy", alternate package: none,
  message: "Use the WinUI DevTools in the winapp CLI: `winapp run . --devtools on`."). NuGet
  deprecation metadata lives on the gallery, not in the `.nupkg`.

### Check the NuGet.org API key

`Production_PublishNuGet` pushes with an API key stored in the `nuget-org` service connection of
the `github-private/microsoft` project. NuGet.org keys expire, and neither the pipeline nor the
connection shows when. NuGet.org rejected the key at preview.17 and again at preview.19, both
times only after the tag was pushed and the publish approved.

Before you tag, ask whoever created the key to check it under
[API Keys](https://www.nuget.org/account/apikeys) on NuGet.org. It needs to be unexpired and
allowed to push new versions of `Microsoft.UI.Reactor*`. If it's close to expiring, have them
replace it and update the service connection first.

## Prepare the release PR

Start from current `main`:

```powershell
git checkout main
git pull origin main
git switch -c release/$version
```

Bump the **single source of truth** for the public package version — the
`<ReactorPublicVersion>` property in the root `Directory.Build.props` — to the version you
are about to tag:

```xml
<ReactorPublicVersion>0.1.0-preview.N</ReactorPublicVersion>
```

That one property feeds every version-bearing surface, so there is **no `rg` sweep and no
per-file bump**:

- **Guide docs** — `docs/_pipeline/templates/*.md.dt` reference the version through the
  `{{reactorVersion}}` token, which `dotnet run --project tools/Reactor.DocPipeline -- compile` substitutes from this property.
- **README** — is deliberately version-agnostic (it names no version and links to NuGet /
  Releases), so it needs no edit at all and `dotnet run --project tools/Reactor.DocPipeline -- compile` never touches it.

Project scaffolding is **not** released from this repo. The `dotnet new reactor` templates ship
in the Windows App SDK template pack (`Microsoft.WindowsAppSDK.WinUI.CSharp.Templates`), versioned
and published by the WindowsAppSDK repo. The in-repo `Microsoft.UI.Reactor.ProjectTemplates`
package was removed.

Template packs that include
[microsoft/WindowsAppSDK#7079](https://github.com/microsoft/WindowsAppSDK/pull/7079) reference
`Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Devtools` with the floating version `*-*` (the
`reactor-singlefile` template uses `#:package Microsoft.UI.Reactor@*-*`), so a new project
restores the latest prerelease on NuGet.org. A Reactor release doesn't need a change in the
WindowsAppSDK repo. Older packs pin a single Reactor version and stay installed until someone
updates them, so run `winapp new --list --template-version latest` before either template check
below. If a default scaffold still pins a version, the installed pack predates the change.

The flip side is that every new project picks up a release as soon as it's published, so a
release that breaks the template code, or adds build warnings to it, breaks `dotnet new reactor`
for everyone. Check the templates against the release before you tag (see
[Validate the release PR](#validate-the-release-pr)). If the template code has to change, land
that change in the WindowsAppSDK repo and ship a new template pack before the release goes out.
Unlisting a bad release on NuGet.org doesn't take it back, because restore still picks unlisted
versions for floating ranges ([NuGet/Home#15120](https://github.com/NuGet/Home/issues/15120)).
Ship a fixed `preview.N+1` instead, and `*-*` picks it up as soon as it's published.

Two guards keep the bump honest so it can't silently go stale:

- **Docs freshness gate** (CI `docs-build` job) recompiles the whole guide and fails the
  PR if any generated file under `docs/guide` differs from what is committed — so a
  `<ReactorPublicVersion>` bump that skipped a recompile is caught along with every other
  kind of compiled-doc drift. See
  [doc-pipeline.md §10](doc-pipeline.md#10-compiled-output-freshness-gate).
- **Tag-vs-property guard** (tag pushes only) fails the release if
  `<ReactorPublicVersion>` doesn't equal the MinVer-resolved tag version — so the tag, the
    packages, and the docs are provably one version. The OneBranch official build's
  `Resolve version` step enforces it, together with the package version matching the tag, so a
  mismatch fails before anything is published. The GitHub `Package` workflow runs the same check
  for visibility.

Then regenerate the guide (authored docs live under `docs/_pipeline/templates/`; never edit
generated `docs/guide/` files directly). Use a full compile for release-prep changes because
some pages (for example `getting-started`) pull snippets from other topics:

```powershell
dotnet run --project tools/Reactor.DocPipeline -- compile --skip-screenshots --skip-diagrams
```

## Validate the release PR

Run the focused version-consistency tests:

```powershell
dotnet test tests/Reactor.Tests/Reactor.Tests.csproj `
  -p:Platform=x64 `
  --filter FullyQualifiedName~VersionSingleSourceTests
```

Because new projects float to the latest Reactor, check the **published** Windows App SDK
templates against the release candidate before you tag. Download the `release-<version>` artifact
from the release PR's `Package` workflow run and build every Reactor template against its
packages. The artifact's version is the previous tag plus the commit height (for example
`0.1.0-preview.18.290`), not the version you're about to tag. Warnings count as errors, because an
app created from the templates should build clean. `-warnaserror` doesn't work for the
single-file template, so the loop sets `MSBuildTreatWarningsAsErrors`, which does the same thing.

The loop removes the candidate version from the NuGet global packages folder before and after the
build. PR builds from the same merge base can produce the same version, so a cached copy from an
earlier run would otherwise be built instead of this artifact, and the unsigned CI packages
shouldn't stay in the shared cache afterwards.

```powershell
winapp new --list --template-version latest   # installs or updates the published template pack

$runId = "<the release PR's Package workflow run id>"
$candidate = "<the artifact's version, for example 0.1.0-preview.18.290>"
$download = Join-Path $env:TEMP "reactor-template-smoke\artifact"
Remove-Item $download -Recurse -Force -ErrorAction SilentlyContinue
gh run download $runId -R microsoft/microsoft-ui-reactor -n "release-$candidate" -D $download
$feed = "$download\nupkg"

$globalPackages = (dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
function Clear-Candidate {
    Get-ChildItem $globalPackages -Directory -Filter 'microsoft.ui.reactor*' |
        ForEach-Object { Remove-Item (Join-Path $_.FullName $candidate) -Recurse -Force -ErrorAction SilentlyContinue }
}

Clear-Candidate
try {
    foreach ($template in 'reactor', 'reactor-mvu', 'reactor-navview', 'reactor-tabview', 'reactor-singlefile') {
        $scratch = Join-Path $env:TEMP "reactor-template-smoke\$template"
        Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
        dotnet new $template -n ReactorTemplateSmoke -o $scratch --no-restore --reactor-version $candidate
        $project = if ($template -eq 'reactor-singlefile') { "$scratch\ReactorTemplateSmoke.cs" } else { "$scratch\ReactorTemplateSmoke.csproj" }
        dotnet build $project -p:Platform=x64 -p:MSBuildTreatWarningsAsErrors=true "-p:RestoreAdditionalProjectSources=$feed"
        if ($LASTEXITCODE -ne 0) { Write-Error "$template failed to build against $candidate" }
    }
}
finally {
    Clear-Candidate
}
```

Open the PR and wait for CI. Do not tag until the release PR is merged.

## Tag the merged release commit

After the release PR merges:

```powershell
git checkout main
git pull origin main
git tag -a v0.1.0-preview.3 -m "Release 0.1.0-preview.3"
git push origin v0.1.0-preview.3
```

Tagging the merge commit ensures the generated packages, docs, GitHub Release assets, and OneBranch official packages all correspond to the same source tree.

## Monitor and publish

After pushing the tag:

1. Confirm the GitHub `Package` workflow runs for the tag. It validates the tagged build and does **not** create the GitHub release. Don't wait for a release to appear on its own; step 6 creates it.
2. Confirm the OneBranch official pipeline starts for the tag. Find its run: pipeline 1181 in `github-private/microsoft`, branch `refs/tags/v<version>`. With an `az login` that can read the project:

   ```powershell
   $token = az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv
   (Invoke-RestMethod -Headers @{ Authorization = "Bearer $token" } "https://dev.azure.com/github-private/microsoft/_apis/build/builds?definitions=1181&branchName=refs/tags/v<version>&api-version=7.1").value |
       Select-Object id, status, result, @{ n = 'url'; e = { $_._links.web.href } }
   ```
3. Confirm the `Publish docs` workflow runs for the tag and that the new version is selectable at <https://microsoft.github.io/microsoft-ui-reactor/> (see [Versioned documentation site](#versioned-documentation-site)). The tag run publishes the version to `gh-pages` but does not deploy it: its `handoff` job dispatches `Publish docs` on `main`, and that run deploys and verifies (see [Why a release tag hands its deployment to main](#why-a-release-tag-hands-its-deployment-to-main)). Follow the link in the tag run's `handoff` summary and check the dispatched run's jobs:
   - a red `handoff` on the tag run means the dispatch was refused, or the dispatched run ended before it could deploy (the annotation says which). `gh-pages` is already correct, so dispatch `Publish docs` on `main` by hand with **handoff_versions** set to the release version, so `verify` also probes its directory;
   - a green `publish` beside a red `deploy` means the environment refused the ref, and the site stays stale even though `gh-pages` is already correct — see [Which refs may deploy](#which-refs-may-deploy);
   - a green `deploy` beside a red `verify` means the deployment reported success but the live site did not confirm it. Read the annotation before concluding anything: `…is not serving the artifact this run published` means the deployment was stranded, while `Could not read … at all` means no probe reached known-good content and the run says nothing either way. The two call for different responses — see [Why a release tag hands its deployment to main](#why-a-release-tag-hands-its-deployment-to-main).
4. When the run reaches `Production_PublishNuGet`, it waits for approval. Before you approve, run the template check from [Validate the release PR](#validate-the-release-pr) again against the tag's `Package` run, with `$candidate` set to the release version. The tag can include commits that landed after the release PR, and this approval is the last point before every new project picks the release up. Report that it's waiting and who can approve it (not the person who pushed the tag, see the two-person rule below), then approve it when ready to publish to NuGet.org.
5. Wait for the OneBranch run to finish with result `succeeded`, then verify the packages appear on NuGet.org. If the run fails, stop and report the failing stage. If only `Production_PublishNuGet` failed, see [If the NuGet.org publish fails](#if-the-nugetorg-publish-fails). Don't create the GitHub release from any other failed or partial run.
6. Create the GitHub release as described in [Create the GitHub release](#create-the-github-release).
7. Confirm a default scaffold picks up the new version. The templates have no version to bump, so leave out `--reactor-version`. `--source` keeps other feeds out of the restore, such as the internal nightly feed, whose `0.2.0-nightly` versions would win over the release:

   ```powershell
   winapp new --list --template-version latest

   $scratch = Join-Path $env:TEMP "reactor-template-smoke\published"
   Remove-Item $scratch -Recurse -Force -ErrorAction SilentlyContinue
   dotnet new reactor -n ReactorTemplateSmoke -o $scratch --no-restore
   Select-String "$scratch\ReactorTemplateSmoke.csproj" -Pattern 'Microsoft\.UI\.Reactor.*\*-\*'   # no match: the pack predates the floating change
   dotnet restore "$scratch\ReactorTemplateSmoke.csproj" --no-http-cache --source https://api.nuget.org/v3/index.json
   dotnet list "$scratch\ReactorTemplateSmoke.csproj" package --no-restore | Select-String Microsoft.UI.Reactor
   ```

> **Two-person rule (submitter ≠ approver).** Publishing passes through two distinct gates, not one: the ADO Environment approval *and* the OneBranch ApprovalService / ServiceTree compliance check. The OneBranch approver **must be a different person than whoever pushed the release tag** — a self-approval by the tag pusher will be rejected by the compliance gate (and has bitten past release cycles). Line up a second approver before tagging so the publish is not blocked.

### If the NuGet.org publish fails

A rejected key fails the push with:

```text
Response status code does not indicate success: 403 (The specified API key is invalid, has expired, or does not have permission to access the specified package.).
```

The build and its signed packages are still good, so don't re-tag and don't start a new run.

1. Have a package owner create a new key on NuGet.org that can push new versions of
   `Microsoft.UI.Reactor*`, and have someone who can edit the `nuget-org` service connection
   put it there.
2. Open the failed run, choose **Rerun failed jobs** on `Production_PublishNuGet`, and approve it
   again. Packages that already reached NuGet.org are skipped.

If nobody can replace the key in time, a package owner can upload the packages by hand, with the
release owner's agreement. This is only for a run whose publish was approved and whose
**Publish NuGet packages (nuget.org)** task is what failed. If the approval was denied, or a
compliance or SBOM check failed, don't upload anything: that's a decision or a finding, not an
outage. Check that in the run before you start, because a NuGet.org version can't be taken back:

1. Download the `drop_build_main` artifact from the failed OneBranch run. Never use the GitHub
   `Package` workflow's packages: they're unsigned, and a NuGet.org version can't be replaced.
2. Check the author signature of the three `.nupkg` files in its `nupkg` folder with
   `dotnet nuget verify --all`.
3. Upload them at <https://www.nuget.org/packages/manage/upload>, `Microsoft.UI.Reactor` first
   because the other two depend on it, then the `.snupkg` files. They can take several minutes to appear.
4. Create the GitHub release with `-BuildId <the failed run's id> -ManualNuGetUpload`. The script
   then accepts that run if it was approved and only the push failed. It stops unless NuGet.org's
   packages have Microsoft's author signature and every file in them matches the signed one. It
   can't check the `.snupkg` files, so confirm those yourself.

The key still has to be replaced before the next release.

## Create the GitHub release

GitHub releases carry only files the OneBranch official pipeline built and signed. Neither the GitHub `Package` workflow nor the OneBranch pipeline creates the release, so a maintainer, or an agent working for one, runs `tools/Publish-GitHubRelease.ps1` after the tag's OneBranch run has **succeeded**.

Prerequisites, on Windows:

- PowerShell 7.4 or later (`pwsh`) and the .NET SDK from `global.json` (for `dotnet nuget verify`).
- Windows PowerShell (`powershell.exe`, built into Windows), which checks the VSIX package signature.
- `az login` with an account that can read builds in `github-private/microsoft`.
- `gh auth login` as someone with write access to `microsoft/microsoft-ui-reactor`.

Steps:

1. Optionally check everything first without creating anything:

   ```powershell
   pwsh tools/Publish-GitHubRelease.ps1 -Tag v<version> -WhatIf
   ```

2. Create the draft release:

   ```powershell
   pwsh tools/Publish-GitHubRelease.ps1 -Tag v<version>
   ```

   The script finds the latest succeeded run of pipeline 1181 for the tag (pass `-BuildId` to pick one). It refuses a run that didn't build the tag's commit, was queued with a version other than `auto`, or whose `Production_PublishNuGet` stage didn't succeed, so a release can't get ahead of NuGet.org. The one exception is `-ManualNuGetUpload`, for a run whose packages were [uploaded by hand](#if-the-nugetorg-publish-fails). It prints the run's URL and who queued it. It downloads `drop_build_main` and `drop_build_vsix` and stops if any file isn't Microsoft-signed: the NuGet author signature on each `.nupkg`, the package signature on the `.vsix` (it must cover every file in the VSIX, and its certificate must be a code-signing certificate that chains to a trusted root), and Authenticode on every `.dll`/`.exe` in the packages, the skill kit and the VSIX and on the kit's PowerShell scripts. A signer counts as Microsoft only when the certificate's organization is exactly `Microsoft Corporation`. It then creates a draft prerelease (always a draft) with the notes from `tools/release-notes.template.md` plus GitHub's generated list of changes.

3. Check the draft on GitHub. It should have `Microsoft.UI.Reactor`, `Microsoft.UI.Reactor.Advanced` and `Microsoft.UI.Reactor.Devtools` `.nupkg` files, `reactor-skill-kit-<version>.zip` and `Reactor.VsExtension.vsix`, no `.snupkg` files, and notes that render.

4. **Ask the release owner before publishing it.** Once they confirm, publish it:

   ```powershell
   gh release edit v<version> --repo microsoft/microsoft-ui-reactor --draft=false
   ```

If a draft for the tag already exists, for example from an earlier attempt, the script stops. Delete the draft (`gh release delete v<version> --repo microsoft/microsoft-ui-reactor --yes`, which keeps the tag) and run it again. If the release is already published, stop and ask the release owner. Don't delete a published release.

## Versioned documentation site

<https://microsoft.github.io/microsoft-ui-reactor/> is built with
[Blume](https://www.npmjs.com/package/blume) from the `docs/_website` project, which reads
the generated pages in `docs/guide`. Every published version is built once and kept as its
own directory in the `gh-pages` branch, and the Pages artifact is that whole branch — so a
version's pages stay byte-identical after it ships. `docs/_website/scripts/publish.mjs`
writes each version and keeps the `versions.json` at the site root up to date; the version
switcher in the site header lists what it held when that version was built.

Each version also has a `/changelog` page. `docs/_website/scripts/sync.mjs` builds it from
the root `CHANGELOG.md` of the ref it syncs, one entry per dated release, so a release's
notes land on the site without any extra step. `[Unreleased]` stays off the site. Link to
guide pages from `CHANGELOG.md` with repo paths (`docs/guide/…`); sync turns them into site
routes, and `npm run validate` catches a link whose page or anchor has moved.

Versions published before the move to Blume stay the MkDocs sites they were until they are
backfilled. Backfill them once (see [Publishing a version retroactively](#publishing-a-version-retroactively))
so they get the new theme and version menu, plus a banner that links to the latest release.
Until then, `versions.json` keeps the format their MkDocs version selector reads, so they
keep listing every newer version.

Nothing about this is manual on the happy path. `.github/workflows/docs.yml` handles it:

| Trigger | Result |
| --- | --- |
| Push to `main` touching the docs | Republishes the `main (development)` version |
| Push of a `v*` tag | Publishes `<version>`, rebuilds `latest/` from it, repoints the site root, and hands the deployment to a `main` run |

A release commit triggers both, but only the `main` runs deploy — see
[Why a release tag hands its deployment to main](#why-a-release-tag-hands-its-deployment-to-main).

The site root redirects to whichever version holds the `latest` alias, so readers landing
on the bare URL always get the newest release rather than unreleased `main`. `latest/` is a
separate build of the same release, because Blume bakes its base path into every URL. Every
other version shows a banner linking to the latest release; it is set in
`docs/_website/blume.config.ts`.

A tag only takes the `latest` alias if it is the highest tag by version sort. Re-cutting or
backporting an older tag therefore publishes that version without dragging `latest`
backwards.

To preview the site locally, run `npm ci` once and then `npm run dev` in `docs/_website`
(Node 22.23.4 or newer). `npm run site` and `npm run validate` are the strict checks CI runs.

### Which refs may deploy

The workflow's `deploy` job targets the `github-pages` environment, and that environment
carries a deployment-branch policy naming the refs allowed to deploy from it. Every
deployment is now made from `main` — a tag run hands its deployment off rather than
deploying from the tag — so the policy must admit `main`. It also admits `v*` (a tag),
which tag runs needed while they deployed themselves; nothing deploys from a tag any more,
so that entry is unused but harmless.

That policy lives in repository settings, not in this repo, so nothing in `docs.yml` hints
at it. Read it with:

```powershell
gh api repos/microsoft/microsoft-ui-reactor/environments/github-pages/deployment-branch-policies `
  --jq '.branch_policies[] | "\(.type): \(.name)"'
```

It should print `branch: main`. Adding a missing entry needs repository **admin** —
`maintain` gets `HTTP 403: Must have admin rights to Repository`:

```powershell
gh api -X POST repos/microsoft/microsoft-ui-reactor/environments/github-pages/deployment-branch-policies `
  -f name='main' -f type='branch'
```

The failure is worth recognising on sight, because the run half-succeeds: `publish` goes
green and `deploy` goes red with a message such as

```text
Tag "v0.1.0-preview.15" is not allowed to deploy to github-pages due to environment protection rules.
```

(that one is from preview.15, when tag runs still deployed and the policy did not yet admit
`v*`).

Nothing is lost when that happens. `publish` is the job that writes to `gh-pages`, so the
new version *is* rendered there — and the `latest` alias has already moved to it if the tag
qualifies under the version-sort rule above. Only the serving step was refused, which is
why the live site keeps showing the previous release while the branch is already correct.
Once the policy admits the ref, dispatch `Publish docs` on `main` to serve the stranded
release: the artifact is the whole `gh-pages` branch, so a deploy from `main` publishes
every version already committed to it.

### Why a release tag hands its deployment to main

A release PR always edits `docs/guide/**` — the `{{reactorVersion}}` substitutions — so the
push that merges it matches the workflow's path filter, and the release tag then points at
that same merge commit. That produces **two** `Publish docs` runs with an identical
`github.sha`: the `main` run publishes `main` and deploys, and the tag run publishes the
release version.

**The tag run used to deploy too, and GitHub Pages silently dropped it every time.** On
0.1.0-preview.16, .17 and .18 the tag run's deployment was accepted, `actions/deploy-pages`
read `success` on its first status poll, and the GitHub Deployments API even marked it the
active `github-pages` deployment — yet the live site kept serving the artifact the `main`
run had deployed minutes earlier. It was not a race: on preview.18 the tag run deployed 14
minutes after the `main` run and was dropped all the same. A `Publish docs` dispatch on
`main` for the very same commit then went live within seconds, every time. The same
behaviour is reported upstream in
[actions/deploy-pages#383](https://github.com/actions/deploy-pages/issues/383), reproduced
there with `release` events (also a tag ref): tag-ref deployments of an already-deployed
commit were never served, while `push` and `workflow_dispatch` deployments of the same
commit from a branch were.

What is established and what is inferred:

- **Established** (from this repo's runs and deployment records, and independently
  upstream): a deployment made from a tag ref, for a commit Pages is already serving,
  reports success and is not served; a deployment of the same commit from `main` is.
- **Established**: `actions/deploy-pages` sends `pages_build_version = github.sha` with no
  input to override it, and the Pages deployment ID it gets back *is* that SHA, so all three
  deployments of a release commit share one ID.
- **Reported upstream, not reproduced here**: the Pages API answers a non-SHA build version
  with a 404 ([community discussion 170184](https://github.com/orgs/community/discussions/170184),
  and a comment on actions/deploy-pages#383), so making the version unique per run does not
  look like an available fix.
- **Inferred**: that the ref type is the discriminator, rather than the triggering event.
  Every failing case, here and upstream, had a tag ref; every working one had a branch ref.
  Whether a tag-ref deployment of a commit Pages has *never* served would land is unknown,
  so tag runs do not deploy at all rather than relying on it.
- **Not knowable from outside**: why Pages behaves this way. It is server-side.

**What happens now.** The tag run's `publish` job writes the release version to `gh-pages`
exactly as before. Its `deploy` and `verify` jobs are skipped, and a `handoff` job dispatches
`Publish docs` on `main` with `handoff_versions` set to what the tag run published. That
dispatched run republishes `main`, assembles its artifact from the whole `gh-pages` branch
(which already holds the release), deploys from `main`, and its `verify` job probes the
handed-off release directories as well as `main`. The tag run's `handoff` summary links the
dispatched run.

The tag run cannot wait for the dispatched run and mirror its result: both are in the
`pages` concurrency group, the tag run holds it until its last job finishes, and the
dispatched run queues behind it. So the release's verdict lives on the dispatched `main`
run, which is why step 3 of [Monitor and publish](#monitor-and-publish) sends you there.

**Why this does not reintroduce the old silent failures.** An earlier attempt avoided the
duplicate deployment by having the `main` run skip deploying when a release tag pointed at
the same commit. Every form of that *predicted* that another run would deploy, and each way
the prediction could fail was silent:

- a still-pending tag run can be cancelled by a later docs push, so the run deferred to
  never happens;
- a tag deleted or re-cut on `origin` after checkout leaves a stale local tag that still
  points at the commit;
- an unreachable `origin` makes the check answer "no tag here" from stale data;
- the two runs are not guaranteed to enter the concurrency group in the order their events
  fired, so the tag run can deploy an artifact that predates the branch run's `main`.

The handoff predicts nothing. Every `main` run still deploys and is verified. Every tag run
hands off unconditionally, after its own publish has already written the version to
`gh-pages`. The dispatched run is created by the tag run itself, so it enters the
concurrency group behind it and always finds the version there, whatever order the other
runs arrive in; it reads no tag state from `origin`. A refused dispatch fails the tag run's
`handoff` job, and so does a dispatched run that ends before its turn — `queue: max` still
cancels a run that arrives once 100 are pending, so `handoff` checks the dispatched run was
admitted rather than trusting the API's acceptance.

**The concurrency queue still matters.** The workflow's concurrency block sets `queue: max`.
Under the Actions default (`queue: single`) only one run may be *pending* per group, and a
newly queued run cancels the previous pending one. During a release that is reachable: the
merge's `main` run holds the group, the tag run waits behind it, and any further docs push
to `main` evicts the tag run (or later the dispatched run) before it ever starts — so the
release version is never written to `gh-pages`, or never served, with nothing failing.
`queue: max` makes runs wait in FIFO order instead. Removing it silently re-arms that
failure, which is why `DocsDeployWiringTests` asserts it.

`verify` distinguishes two failures, and they call for different responses:

| Annotation | Meaning | What to do |
| --- | --- | --- |
| `…is not serving the artifact this run published` | The deployment was stranded. It names the run id the live site *is* serving. | Dispatch `Publish docs` on `main` (below). |
| `Could not read … at all, so the deployment is unverified` | Not one probe reached known-good content, so the run says nothing about the deployment. | Treat it as a broken check: confirm the site is up, then re-run the job. |

Every probe uses a unique `?nc=` query key, so a pass cannot come from a cached response,
and an already-published version is fetched with the identical request shape as a positive
control — a no-match is not a measurement until the same probe is shown able to match.

What `verify` actually asserts, beyond the stamp: that the live `versions.json` contains
every version the artifact declared and puts `latest` where this run put it; that each
version **this run published** serves its own `index.html` (not just the `latest` holder,
which a backported tag deliberately does not move and a `main` push never touches); and
that the site root — the URL readers land on, written only by the publish script — responds
and still forwards to the expected default. The list of versions a run published is
recorded by the publishing steps and cross-checked against the `versions.json` the publish
script wrote before the artifact is uploaded, so the two cannot drift apart unnoticed.

**The remedy, verified.** Dispatch `Publish docs` on `main`, and set **handoff_versions** to
the release version (e.g. `0.1.0-preview.18`) so `verify` probes that directory too. The
`publish` job assembles the artifact from the whole `gh-pages` branch, so a run on `main`
re-serves every published version. With no `backfill_tags` the release step is skipped, and
publishing `main` never moves the `latest` alias — the site root keeps forwarding to the
release that holds it — so it **cannot drag `latest` backwards**. A plain dispatch on `main`
is what restored preview.16, .17 and .18. Do not dispatch from a tag: that run would hand
off to `main` anyway.

The gate's own oracle is `deploy-stamp.json` at the site root: `publish` writes it into the
artifact with the run id that built it, and `verify` asserts the live copy matches. It is
refreshed from the workflow on every deploy rather than committed to `gh-pages`, for the
same reason `404.html` is — it describes a deployment, not a published version. Comparing
`versions.json` alone would not do: publishing `main` again republishes an existing version, so
on a `main` push the version set is unchanged and the comparison would pass whether or not
the deployment ever landed.

### Legacy unversioned links

Before versioning, pages lived at unversioned paths such as
`https://microsoft.github.io/microsoft-ui-reactor/getting-started/`. Those paths no longer
exist — every page now sits under a version directory — so the publish workflow copies
`docs/_site-root/404.html` to the published site root, where GitHub Pages serves it for
unmatched paths. It forwards those legacy paths to the same page under `latest`, preserving
any query string and anchor. When a Blume build holds `latest`, a page whose route changed in
the move (`getting-started` is now `get-started/quickstart`) is served by a redirect page
from `blume.config.ts`'s `redirects`. Astro writes those as meta-refresh pages, which drop the
anchor, so `scripts/redirect-pages.mjs` adds a script that carries it over after every build.

It deliberately does **not** forward a path that already starts with a published version or
alias (`latest`, `main`, or anything beginning with a digit) to `latest`: those are genuine 404s
inside a published version, and forwarding them would produce nonsense paths or a redirect
loop. If version identifiers ever stop matching that shape, update the guard in that file.
The one thing it does with such a miss is retry it once in lowercase, so old capitalized API
reference URLs such as `/latest/reference/hooks/Pending` reach `/latest/reference/hooks/pending`.
A redirect in `nav.json` can't do this, because its page would differ from the real page only
by case. A lowercase path that still misses shows the 404 page, so the retry can't loop.

The site's home page handles old links into the pre-Blume index (`/latest/#minimal-project-setup`).
`scripts/legacy-fragments.mjs` lists the sections that moved, and `scripts/sync.mjs` keeps only
the ones that apply to the guide being built, so a rebuilt old tag keeps the plain forward to
`/get-started`.

Blume never sees this file, so the strict site build cannot catch a mistake in it. Its
behaviour is covered by `docs/_site-root/404.redirect.test.js` instead — run it with
`node docs/_site-root/404.redirect.test.js`, or let CI run it via `SiteRootRedirectTests` in
`tests/Reactor.DocPipeline.Tests`.

### Publishing a version retroactively

Run the `Publish docs` workflow manually and set **backfill_tags** to a space-separated tag
list, e.g. `v0.1.0-preview.12 v0.1.0-preview.13`. Every tag is verified to exist before
anything is published — a typo or a missing leading `v` fails the run up front rather than
halfway through — and each tag is then checked out and built in turn.

Each tag's `docs/guide` is built with the publish script and site config of the ref you
dispatch from, since tags cut before the move to Blume have no `docs/_website`. These builds
are lenient: a page in `nav.json` that the tag lacks is skipped with a warning, a page the tag
has but `nav.json` does not know lands in a "More" group, a `nav.json` redirect away from a
page the tag still has is skipped, and broken links do not fail the build, because the tag's
links were checked when it shipped. Backfilling the newest tag also rebuilds `latest/`.

## If a release tag is wrong

Do not move or rewrite a pushed release tag after release workflows or publishing have started. Instead:

1. Fix the issue in a new PR.
2. Merge to `main`.
3. Mint the next preview version with a new tag.
