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
| `observe` | The full review runs. The report goes to the run summary and the `pr-review-report` artifact. Nothing is written to the PR (see the tracking-issue exception under [Security model](#security-model)). |
| `comment` | Same review, also posted to the PR as a COMMENT review with inline threads. |

```powershell
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body observe
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body comment
gh variable set PR_REVIEW_MODE --repo microsoft/microsoft-ui-reactor --body off
```

Other ways to stop it:

- On one PR: add the `skip-agent-review` label (create it first if it doesn't exist).
- Everywhere, immediately: `gh workflow disable pr-review.lock.yml --repo microsoft/microsoft-ui-reactor`.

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
  `commit_id` is the head and whose body names the full head SHA. Re-running a workflow, or
  reopening the PR, doesn't post a second review of the same commit. The `safe_outputs` job
  checks again right before posting, in case another run posted in the meantime, and then only
  previews instead;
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
selftest `ModifierMatrix/`; a unit test fails if one is stale or hand-edited), and `*.lock.yml`.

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
and high findings). Each reviewer is a sub-agent defined at the bottom of `pr-review.md`, and reads
its prompt from `.github/skills/pr-review/dimensions/`. Before posting, findings that an
**unresolved** thread on the PR already raises are dropped, so later rounds only add what's new.
A finding that a resolved thread raised comes back if the code still has the problem.

The model choice follows the [model-selection policy](../../.github/skills/README.md#model-selection).
To change it, edit the `model:` lines in `pr-review.md`. Pick models the pinned gh-aw firewall has prices for: it charges an unknown model at a generic estimate, so the credit caps below would be off. That's why the cross-check isn't on `claude-opus-5.6` yet (v0.29.23, from gh-aw v1.4.8, has no price for it).

## Security model

- **Two jobs, two tokens.** The `agent` job has `contents: read`, `pull-requests: read` and
  `copilot-requests: write` (inference billed to the org, no PAT). It runs inside the gh-aw
  firewall. It can't write to GitHub. It only emits requests to the separate `safe_outputs` job,
  which has `pull-requests: write` and accepts only a `COMMENT` review plus at most 15 inline
  comments, on the gated PR number and pinned to the gated head SHA. Approve and
  request-changes are rejected. In `observe` mode the `safe_outputs` job doesn't run at all.
- **A threat-detection job** checks the agent output before `safe_outputs` runs. If detection
  flags something or fails, gh-aw's `conclusion` job comments on an `[aw] Detection Runs`
  tracking issue (creating it the first time). That is the only write outside the PR, and it
  happens in `observe` mode too.
- **Which files are trusted.** On `pull_request`, GitHub runs the workflow file from the PR's
  merge commit, as for any workflow. That is acceptable because only users with write access can
  push a same-repository branch, and they can already change any workflow. What gh-aw adds is
  that after checking out the PR it restores `.github/` and `AGENTS.md` from the base, so the
  skill, dimension prompts and sub-agent definitions the reviewers read are the base versions,
  not ones a PR edits. The capture step also recreates `.pr-review/` and `.pr-review-out/` from
  scratch, so a PR can't plant files or symlinks there.
- **PR content is data.** The diff, PR body, commit messages and existing threads are passed as
  files and labeled untrusted. The prompt tells every reviewer not to follow instructions in them.
- **No PR code runs.** The host step fetches the head commit as git objects only, with no
  checkout and no build. Reviewers read files with `git show`.
- **Forks never run automatically.** gh-aw blocks fork `pull_request` runs, and the gate checks
  again. A maintainer can review a fork PR with a manual run, which reads its commits as data.
- **No new secrets.** The compiler also gives the `activation` and `conclusion` jobs
  `id-token: write` (gh-aw v1.4.8 has no switch for it). Nothing here uses it, and those jobs run
  only gh-aw's pinned scripts, never PR code or the AI. The `agent` job doesn't have it.

## Cost controls

| Control | Value | Where |
|---------|-------|-------|
| AI credits per run | 1500 | `max-ai-credits` |
| AI credits per day, whole workflow | 8000 | `max-daily-ai-credits` |
| Agent step timeout | 45 min | `timeout-minutes` |
| Size guardrail | 50 files / 4000 lines | `PR_REVIEW_MAX_FILES`, `PR_REVIEW_MAX_LINES` variables |
| Skips | draft, bot, fork, label, already-reviewed SHA, superseded push | `gate` job |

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

1. Edit `.github/workflows/pr-review.md`. The skill and dimension prompts can be edited in place
   and need no recompile.
2. Install the compiler with `gh extension install github/gh-aw`, or update it with
   `gh extension upgrade gh-aw`. The lock file records the compiler version it was built with.
3. Run `gh aw compile pr-review --strict`, and `gh aw compile pr-review --strict --validate --no-emit`
   for schema and action-pin checks.
4. Commit `pr-review.md`, `pr-review.lock.yml` and `.github/aw/actions-lock.json` together. The
   activation job fails if the lock file is stale. It compares the two files from the same
   commit, so that failure always means a missed recompile.

Dependabot skips the lock file (`exclude-paths` in `.github/dependabot.yml`), because the next
compile would overwrite its edits. To pick up newer action, firewall and Copilot CLI versions,
upgrade the compiler and recompile.

A workflow needs to be on `main` before `workflow_dispatch` can run it, so a change can only be
tried for real after it merges. Test with `PR_REVIEW_MODE=observe` and a manual run on a known PR.
