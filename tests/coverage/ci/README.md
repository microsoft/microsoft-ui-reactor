# Merged-coverage comparison PR comment

An automatic, self-updating PR comment that reports the PR's merged (unit +
selftest) line + branch coverage **against the `main` baseline of the commit the PR is
based on**, with a signed per-metric delta. Informational only — a missing baseline never fails a PR;
only a failure to measure the PR head itself is surfaced as a red check.

Example:

> ## 🧪 Merged coverage
>
> Coverage for `deadbee` vs the base branch (`cafef00`) — unit + selftest merged.
>
> | Metric | base | PR | Δ | |
> |---|--:|--:|--:|:-:|
> | Line   | 86.10% | 87.34% | +1.24 pp | ✅ |
> | Branch | 74.50% (500/671) | 75.20% (510/678) | +0.70 pp | ✅ |

## What is measured

The canonical repo metric — **unit + selftest merged** — computed exactly as in
[`TESTING.md`](../../../TESTING.md#code-coverage). A **PR** run measures only the PR
head; the **base** is the baseline measured on push to `main` for the PR's base commit (see
[Baseline model](#baseline-model)). Each side reports:

| Metric | What | Source |
|---|---|---|
| **Line** | merged line coverage | the merged report's root `line-rate` |
| **Branch** | merged conditional-branch coverage, with the covered/total counts | summed from the class-level lines' `condition-coverage="P% (c/t)"` attributes |

The lane reports are merged by `Merge-Cobertura.ps1`, which takes the **exact union** of
their covered lines: a line is covered when any lane covers it. Lines are matched on
package, class, file and line number. `dotnet-coverage merge` is not used. It matches lines
through their *method*, and the lanes name methods differently: the dynamically
instrumented unit lane names constructors `.ctor` / `.cctor`, while the statically
instrumented selftest lanes name both after the type. So the tool dropped covered lines,
and it dropped different ones from run to run. On #1464 it lost 62 `FlexPanel.cs` lines
that both selftest lanes covered, which showed up as a spurious -0.10 pp. It also threw
away the unit lane's class-level branch data, so the branch row was summed from about 4%
of the branches.

The merge also refuses lane reports that do not list the same lines, naming the lane and
the first lines it lacks. Every lane of one run measures the same build, so their lines
match. When they don't, a lane did not measure what the others did, for example an
assembly that only one lane instruments. A union would then lose that lane's coverage, or
count a class twice if one lane named it differently, without any error. Pass
`-AllowDifferentLines` to `Merge-Cobertura.ps1` to merge reports of different builds anyway.

The branch rate is summed from the class-level lines (`Get-CoberturaRates`) rather than read
from the root, because the selftest lanes' reports write `branch-rate="1"` with no branch
data at all. Only the unit lane records branches, so the branch row is the unit lane's
branch coverage. The selftests cannot raise it. Where several lanes do record a line's
branches, the merge keeps the lane with the most covered conditions: cobertura counts a
line's conditions without saying which ones ran, so that is a lower bound.

Δ is reported in **percentage points** (`pp`). Higher coverage is the improvement
direction, so a rise clears as ✅, a fall as ⚠️, and a move below the noise floor
(0.1 pp) as ≈.

`coverage.json` also records a `scoringVersion`, and the comment shows a Δ only when the
PR and the baseline carry the same one. Numbers without one count as version 1: the
`dotnet-coverage merge`, whose branch row was about 66% because it counted only the 4% of
branches that survived the merge. Version 2 is the exact union, which moved the branch row
to about 46.5%. Comparing across versions would report that move as a regression or an
improvement. **Bump `$script:CoverageScoringVersion` in `CoverageLib.ps1`** whenever a
change to the merge or to `Get-CoberturaRates` changes what the numbers mean.

## Files

| File | Role |
|---|---|
| `CoverageLib.ps1` | **Pure** helpers (no filesystem side effects): the cobertura parser (`Get-CoberturaRates` / `Get-CoberturaRatesFromXml`), the lane merge (`Merge-CoberturaDocuments`), percent/delta formatting, `Get-CoverageDelta`, the sticky-comment renderer (`Format-CoverageComment`) + the render-mode selector (`Format-CoverageCommentFromMetrics`), the render-time security boundary (`ConvertTo-SafeCoverageMetrics`), and the baseline choice (`Resolve-CoverageBaseline`, with its GitHub I/O injected). Unit-testable headless. |
| `CoverageLib.Tests.ps1` | Dependency-free assertions for the pure lib (parser, merge, delta math, formatting, render-mode selection, sanitizer, baseline choice). Exits non-zero on failure. |
| `Find-CoverageBaseline.Tests.ps1` | Runs `Find-CoverageBaseline.ps1` against a fake `gh` function: run-list parsing (including an in-progress run), retries, the staged download, step outputs and the exit code. |
| `Find-CoverageBaseline.ps1` | The poster's baseline lookup: resolves the PR head's merge base with `main` through the compare API, runs `Resolve-CoverageBaseline` with `gh`-backed I/O, downloads the chosen `coverage-baseline`, and writes `found` / `base_sha` / `base_match` / `pr_base_sha` / `commits_behind` step outputs. Runs no PR code. Locally: `pwsh tests/coverage/ci/Find-CoverageBaseline.ps1 -Repo microsoft/microsoft-ui-reactor -HeadSha <sha>`. |
| `Merge-Cobertura.ps1` | Merges cobertura report files into their exact union (`Merge-CoberturaDocuments`), refusing reports that list different lines unless given `-AllowDifferentLines`. Use it in place of `dotnet-coverage merge`: `pwsh tests/coverage/ci/Merge-Cobertura.ps1 -OutFile merged.cobertura.xml unit.cobertura.xml selftest.cobertura.xml`. |
| `Measure-Coverage.ps1` | Orchestrator: build + instrument + collect (unit + selftest) + merge in one source tree, then aggregate the merged report into a `coverage.json` of numbers and its `scoringVersion`. `-Part Unit` / `-Part SelfTest [-Shard k/n]` run one CI lane each, and `-Part Merge` unions the lane reports (refusing a missing or unexpected one, or lanes that list different lines). The default, `-Part All`, is the local one-tree run. |
| `Measure-Coverage.Tests.ps1` | AST-extracted tests for the orchestrator's `Invoke-Checked` guard, the lane plan (`Resolve-CoveragePlan`) and lane-set check (`Assert-ExpectedParts`), the report-reading path, `Merge-Cobertura.ps1`, an end-to-end `-Part Merge`, and the JSON contract the poster reads. |

## Baseline model

The base numbers are **cached**, not re-measured on every PR:

- A **push to `main`** measures main and uploads a `coverage-baseline` artifact
  (numbers only, 90-day retention). Main pushes don't cancel each other: each runs in
  its own concurrency group, so every code-changing commit gets a baseline. Doc-only
  pushes are skipped — they don't move coverage, so the previous baseline stays valid.
- A **PR** run measures only the head (a unit lane plus three selftest shards,
  merged) and uploads `coverage-data`.
- The poster reads the head from the triggering run and the base from the
  `coverage-baseline` of the **PR's merge base with `main`**, the commit the measured
  head is built on (`Find-CoverageBaseline.ps1` / `Resolve-CoverageBaseline`), then
  renders `base | PR | Δ`:
  1. If that commit's Coverage run is still queued or running, the poster waits for it,
     up to 45 minutes. A failed API call while waiting counts as still running.
  2. If it has no baseline (its run failed or was skipped as doc-only, or the artifact
     expired), the poster walks its ancestors nearest first, up to 150 commits back,
     and uses the first one with a baseline. The comment notes how many commits
     behind the PR's base that baseline is.
  3. A newer `main` commit is never used. Its baseline includes other PRs' changes.
     If the merge base can't be resolved, no baseline is used at all.

  If the PR moved on while the poster waited, or its head can't be confirmed, the
  poster doesn't post, so an older head can't overwrite the comment for a newer one.

Comparing against any other `main` commit puts unrelated changes in the delta. On #1897,
a dependency bump that changes no measured code, the old lookup took the newest `main`
baseline it could download. The PR's own base was still being measured, and the lookup
silently skipped the newer baselines that did exist (its download errors went to
`/dev/null`), landing on one 13 commits older. The comment reported a -0.32 pp branch
regression. Against its own base the change was +0.01 pp (#1905). The lookup now logs
failed downloads and retries each one once. Reusing `main`'s
baselines still costs about half the CI time of re-measuring the PR's base on every run.
Until the first post-merge push publishes a baseline, PRs render "baseline unavailable".

## Workflows

Two workflows implement the standard secure `pull_request` + `workflow_run` split,
so untrusted PR build code never holds a write token **and never renders the
comment body**:

| Workflow | Trigger | Privilege | Job |
|---|---|---|---|
| `.github/workflows/coverage.yml` | `pull_request` + `push` (main) (+ manual `workflow_dispatch`) | read-only | On a PR: builds + instruments + measures the **head** and uploads `coverage-data`. On push to `main`: measures main and uploads the `coverage-baseline`. The measurement runs as four parallel lanes (unit, selftest 1/3, selftest 2/3, selftest 3/3) and a **Merged coverage** job that unions them. Runs untrusted PR build code (on PRs). |
| `.github/workflows/coverage-comment.yml` | `workflow_run` | `pull-requests: write` | Checks out **trusted** default-branch code, downloads the head numbers + the `coverage-baseline` for the PR's base (`Find-CoverageBaseline.ps1`), validates both via `ConvertTo-SafeCoverageMetrics`, **renders** the comparison comment itself, and posts/updates it. Runs **no** PR code. Resolves the target PR from the trusted `workflow_run` head SHA, never an artifact. |
| `.github/workflows/coverage-lib-tests.yml` | `pull_request` / `push` on `tests/coverage/ci/**` | read-only | Fast headless run of the `*.Tests.ps1` files. |

A comment is posted **only for `pull_request` runs**. A manual `workflow_dispatch`
run is **measure-only**: it still measures and uploads the `coverage.json`
artifact, but the poster can't safely resolve a PR from a dispatch's head SHA, so
it posts nothing — read the numbers from the run's **job summary** / artifact.

**Why the poster renders (not the measure job):** the measure job builds untrusted
PR code, so if it produced the final markdown a PR could make the privileged bot
post arbitrary content. Instead the artifact carries only a handful of numbers per
side; the poster re-validates each through `ConvertTo-SafeCoverageMetrics`
(percentages accepted only as a plain decimal in `[0, 100]`; counts only as
non-negative integers; everything else — signs, exponents, pipes, markup — dropped
to `null`) and renders from trusted code. So the comment is fully determined by
trusted code plus a set of validated numbers — the untrusted artifact can never
inject markdown into the bot-authored comment.

### Degraded modes

- **Baseline from an earlier `main` commit** (no baseline for the PR's base) → the
  comparison plus a `> [!NOTE]` naming the PR's base, the baseline used and how many
  commits apart they are.
- **No baseline** (before the first post-merge push publishes one, or no ancestor of
  the PR's base has an unexpired one) → the comment shows the PR's absolute coverage with an em-dash
  delta and a "baseline unavailable" note. The PR's coverage **check stays green**.
- **Head measurement fails** → a `> [!CAUTION]` "run failed" comment, and the
  measure job is a **red check**.
- **Base and PR scored by different versions of these scripts** (different
  `scoringVersion`) → the PR's absolute coverage, an em-dash delta, and a warning that
  says which side is older. A PR older than its base is told to update from the base
  branch; a baseline older than the PR gets compared again once `main` is re-measured.
  The check stays green.
- **Base = head (no change)** → a "No coverage change beyond the noise floor" note.

The sticky comment is found + updated in place via a hidden marker
(`<!-- reactor-coverage -->`) — the same *mechanism* as
`tests/build_metrics/ci/BuildMetricsLib.ps1`, which uses its own distinct marker.

## Local runbook

Unit-test the parser + renderer (seconds, no build):

```pwsh
pwsh tests/coverage/ci/CoverageLib.Tests.ps1
pwsh tests/coverage/ci/Find-CoverageBaseline.Tests.ps1
pwsh tests/coverage/ci/Measure-Coverage.Tests.ps1
```

Measure the current tree and render a comment against a baseline (needs
`dotnet tool install -g dotnet-coverage`):

```pwsh
# Measure this working tree -> head.coverage.json (~10 min, instrumented).
pwsh tests/coverage/ci/Measure-Coverage.ps1 -Root . -OutFile head.coverage.json

# Measure another checkout/worktree (e.g. main) the same way -> base.coverage.json,
# then render:
. tests/coverage/ci/CoverageLib.ps1
$head = ConvertTo-SafeCoverageMetrics (Get-Content head.coverage.json -Raw | ConvertFrom-Json)
$base = ConvertTo-SafeCoverageMetrics (Get-Content base.coverage.json -Raw | ConvertFrom-Json)
Format-CoverageComment -BaseMetrics $base -HeadMetrics $head -HeadSha HEAD -BaseSha main
```

## Notes

- The base is the **`main` baseline of the PR's base commit** (measured on push to
  `main`), so a PR measures only its head, not its base as well. The `build-metrics`
  double-build re-measures the base on every run instead (see
  `tests/build_metrics/ci/README.md`).
- A small noise band (0.1 pp) keeps sub-noise branch-coverage jitter from rendering
  as a spurious ✅/⚠️.
- Not yet reported (candidate future work): **patch/diff-scoped** coverage (coverage
  of only the lines the PR changed), which complements — but does not replace — this
  whole-repo baseline delta.
