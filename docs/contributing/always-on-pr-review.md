# Always-on PR review

The `PR review (always-on)` workflow runs the [`pr-review`](../../.github/skills/pr-review/SKILL.md)
skill on every push to a pull request. It posts one **COMMENT** review per head commit, with an
inline thread for each critical, high and medium finding. It never approves, requests changes,
merges, closes or labels.

- Source: [`.github/workflows/pr-review.md`](../../.github/workflows/pr-review.md)
  (a [GitHub Agentic Workflows](https://github.github.com/gh-aw/) file).
- Compiled: `.github/workflows/pr-review.lock.yml`. Never edit it by hand.

## Turning it on and off

The repository variable `PR_REVIEW_MODE` is the kill switch. Merging the workflow changes nothing
until someone sets it.

| `PR_REVIEW_MODE` | What happens |
|------------------|--------------|
| unset, `off`, anything else | Nothing runs past the `gate` job. No runner time on the agent, no AI credits. |
| `observe` | The full review runs. The run summary gets the report and a preview of the review that `comment` would post. Nothing is written to the PR (see the tracking-issue exception under [Security model](#security-model)). |
| `comment` | Same review, also posted to the PR as a COMMENT review with inline threads. |

```powershell
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body observe
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body comment
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body off
```

Other ways to stop it:

- On one PR: add the `skip-agent-review` label (create it first if it doesn't exist).
- Everywhere: `gh workflow disable pr-review.lock.yml --repo microsoft/microsoft-ui-reactor`.

These stop new runs. A review already in progress keeps going, and can still post unless the PR gets
the `skip-agent-review` label before it finishes. To stop it now, use `gh run cancel <run-id>`. Runs
are titled `PR review #<number>`.

Rollout: start in `observe`, read the run summaries on a handful of PRs, then switch to `comment`.
Later steps, not built yet: labels, then suggested fixes.

## When it runs

Triggers: `pull_request` `opened`, `synchronize`, `reopened`, `ready_for_review`, plus manual runs.
The deterministic `gate` job (no AI, read-only token) skips the run when:

- the mode is `off`;
- the PR is closed or a draft (it runs when the draft is marked ready);
- the PR was opened by a bot, or comes from a fork (both can still be reviewed with a manual run);
- the PR head already moved past the pushed commit (the newer push has its own run);
- the PR has the `skip-agent-review` label;
- **this head SHA already has an automated review**: a `github-actions[bot]` review whose
  `commit_id` is the head and whose body has the marker line gh-aw adds to this workflow's reviews.
  Re-running a workflow, or reopening the PR, doesn't post a second review of the same commit. The
  `safe_outputs` job runs one at a time per PR and checks again right before posting. A run whose
  agent failed posts nothing, so it can be re-run;
- the PR changes only generated files, or more than `PR_REVIEW_MAX_FILES` files (default 50) or
  `PR_REVIEW_MAX_LINES` changed lines (default 4000), not counting generated files.

A new push cancels the in-flight review of the older commit (per-PR concurrency). A re-run of an
old run gets its own concurrency group, so it can't cancel the review of the current head. Each
push that gets through the gate gets its own review, so the history of rounds stays on the PR.
Every review is pinned to the commit it reviewed and names it, so a review of an older commit is
obviously stale.

Generated files are left out of the size count and the diff the reviewers see:
`skills/reactor.api.txt` and its plugin copy, `samples/ReactorGallery/reactor-search-index.json`,
`docs/guide/**`, `tests/Reactor.Tests/YogaGenerated/**`, `tests/Reactor.Tests/Md4cGenerated/**`,
the `tools/Reactor.ModifierGen` outputs (`*.Generated.cs` under `src/Reactor/Core/` and the
selftest `ModifierMatrix/`; a unit test fails if one is stale or hand-edited), and
`pr-review.lock.yml`. The list is in the `gate` job of `pr-review.md`.

GitHub doesn't start `pull_request` workflows while a PR has merge conflicts, so a conflicted head
gets its review only after the conflict is resolved (that's a new push).

### Manual runs

Use a manual run for fork PRs, bot PRs, PRs over the size guardrail, or a re-review after a
failed run:

```powershell
gh workflow run pr-review.lock.yml --repo microsoft/microsoft-ui-reactor -f pr_number=1234
gh workflow run pr-review.lock.yml --repo microsoft/microsoft-ui-reactor -f pr_number=1234 -f force_large=true
```

Only users with write access can start one. The per-SHA dedupe still applies.

## What the review does

The agent follows the `pr-review` skill: seven read-only dimension reviewers on `gpt-6.2-sol`,
and the cross-family check on `claude-opus-5.5` (blind scan, then reconciliation of the critical
and high findings). The reviewers are sub-agents defined at the bottom of `pr-review.md`, and each reads
its prompt from `.github/skills/pr-review/dimensions/`. Before posting, findings that an
**unresolved** thread on the PR already raises are dropped, so later rounds only add what's new.
A thread resolved as fixed comes back if the code still has the problem. One that was resolved after
a maintainer or `pr-lifecycle` explained why not to change it doesn't, unless that code changes.

The model choice follows the [model-selection policy](../../.github/skills/README.md#model-selection).
To change it, edit the `model:` lines in `pr-review.md`. Pick models the pinned gh-aw firewall has prices for: it charges an unknown model at a generic estimate, so the credit caps below would be off. That's why the cross-check isn't on `claude-opus-5.6` yet (v0.29.23, from gh-aw v1.4.8, has no price for it).

## Security model

- **The AI can't write to GitHub.** The `agent` job has `contents: read`, `pull-requests: read` and
  `copilot-requests: write` (inference billed to the org, no PAT), and runs inside the gh-aw
  sandbox and firewall. It only emits requests. The separate `safe_outputs` job has
  `pull-requests: write` and accepts one `COMMENT` review with at most 15 inline comments, on the
  gated PR and pinned to the gated head SHA. Approve and request-changes are rejected.
- **`observe` mode has write tokens too, but doesn't use them on the PR.** `safe_outputs` runs in
  preview mode there. gh-aw's `conclusion` job holds `issues: write` and `pull-requests: write` in
  every mode, runs only gh-aw's pinned scripts, and uses them for the tracking issue below.
- **Threat detection blocks.** A separate job checks the agent output. If it flags something or
  fails, the review isn't posted, and `conclusion` comments on an `[aw] Detection Runs` tracking
  issue (creating it the first time). That is the only write outside the PR, and it happens in
  `observe` mode too.
- **Which files are trusted.** The agent works in a checkout of the default branch, never the PR's
  tree, because Copilot CLI loads instruction files (`CLAUDE.md`, `GEMINI.md`, nested `AGENTS.md`)
  from its workspace. So `AGENTS.md`, the skill and the dimension prompts are the ones on `main`.
- **Accepted risk: the workflow file itself comes from the PR.** On `pull_request`, GitHub runs the
  lock file from the PR's merge commit, as for any workflow, and the lock contains the prompt. A
  same-repository PR can therefore change the gate, the permissions or the prompt before it merges.
  Only people with write access can push such a branch, and they can already change any workflow.
- **PR content is data.** The diff, PR body and existing threads are passed as files and labeled
  untrusted. The prompt tells every reviewer not to follow instructions in them.
- **No PR code runs.** The host step fetches the PR's commits as git objects only, with no
  checkout and no build. Reviewers read files with `git show`.
- **The report is scrubbed.** The agent writes it under `/tmp/gh-aw/`, where gh-aw removes secrets
  and symlinks before the host copies it to the run summary.
- **Reviewers are read-only by instruction, not by enforcement.** The sub-agents don't get the edit
  or posting tools, but they have a shell for `git show`. The sandbox is what contains them.
- **Forks never run automatically.** gh-aw blocks fork `pull_request` runs, and the gate checks
  again. A maintainer can review a fork PR with a manual run, which reads its commits as data.
- **No new secrets.** The compiler also gives the `activation` and `conclusion` jobs
  `id-token: write` (gh-aw v1.4.8 has no switch for it). Nothing here uses it, and those jobs run
  only gh-aw's pinned scripts, never PR code or the AI. The `agent` job doesn't have it.
## Cost controls

| Control | Value | Where |
|---------|-------|-------|
| AI credits per run, reviewers | 1500 | `max-ai-credits` |
| AI credits per run, threat detection | 400 | `threat-detection.max-ai-credits` |
| AI credits in 24 hours, **automatic runs only** | 8000 | `max-daily-ai-credits` |
| Agent step timeout | 45 min | `timeout-minutes` |
| Size guardrail | 50 files / 4000 lines | `PR_REVIEW_MAX_FILES`, `PR_REVIEW_MAX_LINES` variables |
| Skips | draft, bot, fork, label, already-reviewed SHA, superseded push | `gate` job |

gh-aw doesn't apply the 24-hour cap to manual runs, so a `force_large` run is limited only by the
per-run caps. A size variable that isn't a whole number is ignored with a warning, and the default
is used.

One AI credit is $0.01. Look at actual spend with `gh aw logs pr-review` and
`gh aw audit <run-id>`, and tune the caps after the first observe runs.
## How it fits with the other reviews

- **Copilot code review** is unchanged and independent. `pr-lifecycle` still requests it once
  per head. The repo's Copilot review-on-push ruleset stays disabled.
- **`pr-lifecycle`** reuses the automatic review: Phase 2 takes the automatic review of the
  current head as its one `pr-review` pass if it exists, and each Copilot round also waits for,
  fixes or disputes, replies to and resolves the automatic review's threads. See
  [`pr-lifecycle`](../../.github/skills/pr-lifecycle/SKILL.md).
- **Running `pr-review` locally** still works as before and doesn't post anything.

## Changing the workflow

1. Edit `.github/workflows/pr-review.md`. The skill and dimension prompts are read from `main` at
   run time, so editing those needs no recompile.
2. Install the compiler with `gh extension install github/gh-aw`, or update it with
   `gh extension upgrade gh-aw`. The lock file records the compiler version it was built with.
3. Run `gh aw compile --strict`. Do this after **any** edit to `pr-review.md`, wording included: the
   prompt and the reviewers' models are compiled into the lock file.
4. Run `pwsh tests/pr_review/ci/PrReviewWorkflow.Tests.ps1`. It runs the workflow's own scripts
   against a fake `gh`.
5. Commit `pr-review.md`, `pr-review.lock.yml` and `.github/aw/actions-lock.json` together.

`.github/workflows/pr-review-tests.yml` runs the same tests and recompiles the lock file on every PR
that touches these files. It fails if the lock doesn't match its source, whether someone forgot to
recompile or edited the lock by hand. That matters because the automatic review doesn't show the
reviewers `pr-review.lock.yml`. Any other `*.lock.yml` is reviewed like a normal file.

Dependabot skips the lock file (`exclude-paths` in `.github/dependabot.yml`), because the next
compile would overwrite its edits. To pick up newer action, firewall and Copilot CLI versions,
upgrade the compiler and recompile.

GitHub can only start a workflow by hand once it exists on `main`. After that, try a change before
merging it by running your branch's version against a known PR, with `PR_REVIEW_MODE=observe`:

```powershell
gh workflow run pr-review.lock.yml --repo microsoft/microsoft-ui-reactor --ref <branch> -f pr_number=1234
```

The skill and dimension prompts still come from `main` in that run.
