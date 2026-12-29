# Engineering outcome metrics

A weekly report on how the agent-driven workflow behaves: how fast changes reach users, how
often they break, how many defects escape, and how quickly they get fixed. It measures the system,
not its output volume. PR count appears only as context.

| File | Role |
|---|---|
| `EngineeringMetricsLib.ps1` | Pure functions: windows, classification, change-failure matching, every metric, markdown and JSON rendering. No network. |
| `Measure-EngineeringMetrics.ps1` | Fetches GitHub and git data, then writes `raw.json`, `metrics.json` and `report.md`. `-RawSnapshot` replays a saved `raw.json` offline. |
| `Publish-EngineeringReport.ps1` | Puts the latest report in one GitHub issue and adds a short comment. `-WhatIf` posts nothing. |
| `*.Tests.ps1` | Dependency-free tests (`engineering-metrics-lib-tests.yml`). |

The workflow is [`.github/workflows/engineering-metrics.yml`](../../../.github/workflows/engineering-metrics.yml).
It runs Mondays and on demand (`as_of`, `current_days`, `baseline_days` inputs). The report lands in two places:

- **The run**: its job summary shows the report, and the files are uploaded as the `engineering-metrics` artifact
  (kept 90 days).
- **One issue**, "Weekly engineering report": the description is always the latest report, and each run adds a comment
  with six main numbers, which keeps a history. The first run creates it. Close the issue to stop the posts and reopen
  it to resume. Runs with custom dates or window lengths don't touch it.

The issue copy uses `redirect.github.com` links and breaks up `#123` and `@name`, so the weekly update doesn't notify
contributors or add "mentioned this" entries to their PRs. The job that computes the report is read-only. Only the job
that posts it can write issues.

## Running locally

Needs `gh auth login` and a full clone with tags (`git fetch --tags`).

```powershell
pwsh tests/engineering_metrics/ci/Measure-EngineeringMetrics.ps1 -OutDir out/eng-metrics
# Recompute a saved run exactly (no network):
pwsh tests/engineering_metrics/ci/Measure-EngineeringMetrics.ps1 -RawSnapshot raw.json -OutDir out/replay
# Tests:
pwsh tests/engineering_metrics/ci/EngineeringMetricsLib.Tests.ps1
pwsh tests/engineering_metrics/ci/Measure-EngineeringMetrics.Tests.ps1
pwsh tests/engineering_metrics/ci/Publish-EngineeringReport.Tests.ps1
```

A live fetch takes about four minutes, mostly GitHub search pagination.

## Windows

- **Current**: the 28 days ending at `AsOf` (the run time by default).
- **Baseline**: the 84 days right before the current window.
- **Change-failure cohorts**: the same two windows shifted back 14 days. A PR merged yesterday has had no
  time to fail, so counting it as healthy would flatter the rate.
- Counts are shown **per 28 days**, so the baseline compares directly. Rates and medians are not scaled.
- A change shows 🟢 or 🔴 only when it moves by 10% or more in the metric's better or worse direction. Otherwise it shows ⚪.

## Populations

- **Flow PRs**: PRs merged into `main` in the window whose author is not a bot (`Bot` account type, `*[bot]`,
  `app/*`, `dependabot`, `github-actions`). Bot PR counts are listed separately. A stacked PR merged into another
  branch is left out, because its commits reach `main` inside the parent PR.
- **Write access**: every human login is checked with `GET /repos/{repo}/collaborators/{login}/permission` (`admin`,
  `maintain` or `write`). GitHub's author association is only a fallback, and the report says when it was used. The
  association depends on who asks: a token outside the org sees a private org member as a collaborator or contributor.
  Deleted accounts (`ghost`) count as people without write access.
- **Bugs**: issues labeled `bug`, not bot-authored, and not closed as duplicate or not planned (or labeled
  `duplicate`, `wontfix` or `invalid`).
- **Run completion**: GitHub changes a run's `updated_at` again about 90 days after it ran. When that happened to a
  green run that ends a red episode, its completion time comes from its jobs instead.
- **Releases**: tags matching `^v\d+\.\d+\.\d+(-preview\.\d+)?$`. Release time is the GitHub release's
  `published_at`, or the tag commit time when there is no release. A release ships
  `git rev-list <previous release tag>..<tag>`.

## Metrics

Distributions report the nearest-rank median and p90.

| Group | Metric | Definition |
|---|---|---|
| Lead time | First commit to merge | `mergedAt` minus the `authoredDate` of the PR's first commit, over flow PRs. |
| | PR opened to merge | `mergedAt − createdAt`. |
| | Merge to release | From `mergedAt` to the publish time of the first release whose range contains the PR's squash commit. Only PRs that have shipped by `AsOf` count. |
| Delivery | Releases published | Releases published in the window. |
| | Days between releases | Gap from each release published in the window to the release before it. |
| | Release tag to published | From pushing the tag (its first `release.yml` run) to publishing the GitHub release. Since #1878 that happens by hand after the Azure DevOps build has signed the packages and pushed them to nuget.org, so failed or retried publishes show up as extra hours. Up to preview.18 `release.yml` published the GitHub release itself within minutes, without waiting for nuget.org, so those values are not comparable. |
| Stability | Change-failure rate | Cohort PRs with at least one failure signal (below), over cohort flow PRs. The note gives how many are confirmed. |
| | Main CI red time | `ci.yml` runs on `main` (push and nightly schedule) form red episodes. An episode starts when a failed run is created after a green one, and ends when the next green run completes. Reported as the share of the window spent red. Cancelled and skipped runs are ignored. A failed run that was rerun to green counts as green. |
| | Main CI time to restore | Length of red episodes that ended in the window. |
| | Main CI runs failed | Failed (or timed-out) runs over counted runs. |
| | Release tag package checks failed | Failed `release.yml` runs on release-tag pushes. These only check that the packages build. A failed signing or publish run in Azure DevOps does not show here. |
| | flaky-test issues opened | Issues labeled `flaky-test` created in the window. |
| Rework | Copilot review rounds per PR | Reviews by `copilot-pull-request-reviewer` on each flow PR. Also the share needing more than 3 rounds. |
| | Commits per PR | Commits on each flow PR before the squash. |
| Quality | Bugs filed | Context only, with no better direction. More filing can mean more testing. |
| | Escaped defects | Bugs filed in the window whose "Reactor version / commit" answer names a real release version, or whose reporter has no write access. Also broken down by the `accessibility` and `performance` labels. |
| | Bug filed to fix merged | For bugs closed by a flow PR merged in the window (`closingIssuesReferences`), the time from the issue being filed to the earliest such PR merging. |
| Review | External PR to first maintainer response | For non-bot PRs created in the window by authors without write access, the time to the first review or comment by someone else who has write access. |

**Right now** (a point-in-time section) shows open bugs and their age, the last release, merged human PRs
not released yet, and external PRs waiting more than 7 days for a first response.

### Change-failure signals

PR P from the cohort failed if any of these is true. Bot-authored sources are ignored, because Dependabot
bodies quote upstream release notes.

1. **revert** (confirmed): a later merged PR titled `Revert…` cites `#P`, this repo's `owner/name#P`, a P
   pull URL, or a prefix of P's squash SHA (at least 7 characters).
2. **regression** (confirmed): a later merged PR has a `Regressed by #P` line (a squash SHA works too). No label
   or time limit applies. Or an issue labeled `regression` names P in its **Regressed by** field or line, or in
   failure wording (see below) when it has neither. Other PRs a labeled issue mentions are not blamed.
3. **heuristic** (needs checking): a later merged PR, or a bug, created within 30 days of P merging, with a
   line where P's reference directly follows failure attribution. Examples are "regression from #P",
   "broken by #P", "regressed by: #P", "reverts #P" and "hotfix for #P". A filled **Regressed by** field on
   an unlabeled bug counts here too.

`Fixes #P` never counts, because issues and PRs share numbers and "Fixes" almost always names an issue.
Wording such as "regression test for #P", "regression coverage (#P)", or a failure word elsewhere on the
line does not count either. The report lists every match with its source so a human can check it.

**To record a regression**: write `Regressed by #P` on its own line in the PR that fixes it. That line is what
counts, so a forgotten label loses nothing. Also label the PR and the bug `regression`, which makes them easy to
find and confirms a bug before its fix lands. `AGENTS.md` and the PR template ask agents to do both. HTML
comments are ignored, so the template's own example never counts.

## Not measured

- **Failed Azure DevOps release runs.** Shipping happens in the OneBranch Official pipeline, which GitHub cannot see.
  "Release tag to published" is the closest signal.
- **Token and compute cost per accepted change.** GitHub has no data source for it.
- **CI minutes.** Collecting them takes one timing call per run, thousands per window.
- **Performance SLOs.** `perf-compare.yml` runs per PR, with no time series on `main`.
- **Localization escapes.** There is no label for them.
- **Coverage trend.** `coverage.yml` already reports it on every PR.
