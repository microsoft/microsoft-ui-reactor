# RichTextBlock scroll-anchor hardening (#718)

The decision for [issue #718](https://github.com/microsoft/microsoft-ui-reactor/issues/718)
is to retain and harden the reactive anchor from #649. The current natural inline-edit
scroll drift has not been reproduced; this change is validated against controlled native
clamps and specific anchor-state defects, not as a demonstrated cure of that symptom.

## Context and scope

[#717](https://github.com/microsoft/microsoft-ui-reactor/issues/717) was superseded by
[#720](https://github.com/microsoft/microsoft-ui-reactor/pull/720), which added a
`MinHeight` extent pin. The proposed synchronous coalescing approach was disproved.
The author's [status update](https://github.com/microsoft/microsoft-ui-reactor/issues/718#issuecomment-4847628874)
also reports no natural drift on a pre-#649 build with neither mitigation.
Non-reproduction alone does not establish that the anchor is redundant. Controlled
clamps still demonstrate its offset-preservation behavior, while permanent shrink
and stale deferred work require bounded state and callback isolation if it is retained.

The change owns only the anchor state machine and its regression fixtures. It keeps
nearest-ancestor host selection, the extent pin, reconciliation scheduling and public
APIs unchanged. This is not a general scroll-position persistence mechanism.

## Runtime contract and implementation choices

[Implementation](../../src/Reactor/Core/Reconciler.RichTextScrollAnchor.cs) is called
from [UpdateRichTextBlocks](../../src/Reactor/Core/Reconciler.Update.cs) after an actual
document mutation, before yielding to the dispatcher. It walks to the nearest
`ScrollViewer` or `ScrollView`; committed view changes record intent and layout
updates evaluate a dispatcher-deferred restore.

- A fresh or expired arm snapshots the current offset and `ScrollableHeight`.
  An overlapping active arm preserves clamp-filtered intent; it refreshes the extent
  only from a recovered, undrifted sample. Blindly adopting a still-clamped offset
  would discard the position that a pending restore must preserve.
- Unrecovered evaluations consume `MaxRecoveryWaits` (64). The count and the
  first-unreachable timestamp survive overlapping arms, so rapid edits cannot
  renew an unreachable intent indefinitely. A recovered extent or an accepted
  committed view starts a new recovery episode.
- Recovery expires after two seconds of continuous unreachability. Recoverable
  arms retain a two-second deadline renewed by each mutation; pre-clamp and
  restore-attempt budgets remain 64. These are internal backstops, not platform
  timing guarantees.
- Expiry is lazy: idle state may retain its flag until the next arm, layout or
  queued restore. Every restore path checks expiry before touching flags or
  writing an offset, including the layout caused by later growth. No timer is
  needed merely to clear quiescent state.
- Each disarm/rearm invalidates the previous generation. Deferred writes and low
  priority retries check it **before** reading or changing the new arm's flags.
  Checking `Armed` alone is insufficient when the same state has already been rearmed.
  Apply-time intent is re-read so a later committed user scroll wins.
- `ScrollView` retries on completion, not on the next dispatcher turn. Its offset
  only moves when the compositor's InteractionTracker reports back, and the tracker
  can clamp a `ScrollTo` against bounds that still reflect the shrunk extent. So each
  restore attempt keeps `RestorePending` until that `ScrollTo`'s `ScrollCompleted`,
  then re-evaluates (issue #1935). A user gesture (`StateChanged` entering
  `Interaction`) disarms the anchor, so an attempt queued by the gesture's own
  interruption never scrolls against it. `ScrollViewer` keeps the low-priority retry.
  A committed `ViewChanged` is still recorded as intent while an attempt is pending:
  `ScrollView` gives no way to tell the restore's own partially clamped offset from
  a newer scroll, so a stale bound between the clamped offset and the target can
  still stop a restore short.
- Pool return forgets transient intent while preserving the state object and
  `Wired` guard. The single lifetime handler pair survives; a new renter cannot
  inherit old deferred work. The internal committed-event counter makes duplicate
  ViewChanged wiring observable in the pool regression.

The shared arm/disarm helpers consolidate the existing duplicated resets. Recovery
age, pass budgets and generation isolation cover distinct cases without a broader
scrolling refactor.

## Regression coverage and evidence limits

[Fixtures](../../tests/Reactor.AppTests.Host/SelfTest/Fixtures/Issue718ScrollAnchorFixtures.cs)
use direct internal calls through the existing friend assemblies and are
registered in the [shared registry](../../tests/Reactor.AppTests.Host/SelfTest/SelfTestFixtureRegistry.cs)
for both unpackaged and MSIX hosts.

| Requirement | Fixture coverage |
|---|---|
| M1: baseline bookkeeping and intent | `RearmExtent_*` tests both fresh and overlapping arms without an intervening committed event; `RearmFresh_*`, `RearmOverlapping_*` and `RearmRecovered_*` distinguish legitimate current offsets from pending clamps. |
| M2: bounded permanent shrink | `PermanentShrink_*` asserts actual shrink and growth; `ContinuousShrink_*` edits every 500 ms beyond the recovery deadline; `RearmDeadline` distinguishes expiry from the pre-clamp budget by forgotten intent. |
| M3: restore the intended middle | `MiddleTwoMutations_*` causes two real clamps and restores to the same middle offset, below the bottom. |
| M4: nearest nested host | `Nested_*` covers all four classic/modern inner and outer host combinations. |
| H1: safe pool reuse | `PoolReuse` counts native layout/view events and observes pending flags; `PoolRealTenant` uses actual reconciler unmount/rent; `SupersededRetry` rejects an old low-priority retry. |
| `ScrollView` restore pacing | `ScrollViewRetryOnCompletion` checks that a `ScrollView` restore issues no further `ScrollTo` until the pending one completes, and retries a completed attempt that the tracker clamped. It also covers a stale completion after a rearm, and a gesture dropping a queued attempt. |

For valid samples, `Intended <= LastScrollableHeight`. If a real clamp satisfies
`Intended > ScrollableHeight + epsilon`, the saved baseline necessarily exceeds
the new height by epsilon even when stale. The original M1 misclassification
rationale therefore does not follow from this invariant. Baseline refresh is
checked as bookkeeping consistency; fresh-arm stale-intent replay is a separate
behavioral case.

Changing baseline refresh to initialize-on-NaN makes four baseline assertions fail
while clamp filtering and restoration still pass. The continuous-edit regression
fails on the original implementation because an unreachable intent survives rearms.
These controls do not demonstrate the original natural drift.

Separate pool mutation controls detect duplicate handler wiring and old-renter
scroll replay. Controlled clamp tests deliberately alter inline-child heights and,
where necessary, cancel the extent pin to exercise the retained anchor. They are
not evidence that ordinary `Run.Text` edits naturally commit a collapsed extent.

## Running the focused checks

After restoring dependencies as described in [TESTING.md](../../TESTING.md), these
commands build and run real WinUI windows. Use an appropriate test desktop;
pass counts, CI outcomes and machine-specific run details belong in the PR body.

```powershell
dotnet build tests/Reactor.AppTests.Host --no-restore -c Release -p:Platform=x64 -p:CI=true
dotnet run --project tests/Reactor.AppTests.Host --no-build -c Release -p:Platform=x64 -- --self-test --filter Issue718
$env:REACTOR_PACKAGED_FILTER = 'Issue718'
try {
    dotnet test tests/Reactor.PackagedTests --no-restore -c Release -p:Platform=x64 -p:CI=true
} finally {
    Remove-Item Env:REACTOR_PACKAGED_FILTER
}
```

MSIX execution requires Developer Mode; see the existing packaged-test guidance in
[TESTING.md](../../TESTING.md). To isolate the new baseline checks, use raw-host
filter `Issue718_RearmExtent` or `Issue718_ContinuousShrink`. See
[TESTING.md](../../TESTING.md) for NativeAOT publication. Mutation controls are temporary experiments: restore
the implementation before recording the final green result.
