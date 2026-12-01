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
- Unrecovered evaluations consume `MaxRecoveryWaits` (64), before returning.
  The existing pre-clamp and restore-attempt budgets also remain 64.
- A two-second monotonic deadline runs from the **latest** arm. Rearming restarts it.
  One lazily created, reusable, one-shot dispatcher timer disarms a quiet host and
  forgets unreachable intent. A layout-pass budget alone cannot expire quiescent
  state before a later content growth tries to replay the old offset.
- A busy dispatcher can delay the timer tick. Layout evaluation and deferred writes
  also check the deadline, so delayed callbacks cannot apply an expired intent.
  Two seconds is an internal backstop for a normally brief re-measure, not a
  guarantee that all platform layouts settle within that time.
- Each disarm/rearm invalidates the previous generation. Deferred writes and low
  priority retries check it **before** reading or changing the new arm's flags.
  Checking `Armed` alone is insufficient when the same state has already been rearmed.
  Apply-time intent is re-read so a later committed user scroll wins.
- Pool return stops the timer and forgets transient intent while preserving the
  state object and `Wired` guard. The single lifetime handler pair survives; a new
  renter cannot inherit old deferred work. The timer handler holds state weakly.
  A private committed-event counter makes duplicate ViewChanged wiring observable
  in the pool regression; it is not a public diagnostic API.

The shared arm/disarm helpers consolidate the existing duplicated resets. The timer
and generation address separate failure modes; replacing them with only a recovery
counter or an `Armed` check would weaken the guarantees above. No broader scrolling
refactor or new design-spec series is needed for this issue.

## Regression coverage and evidence limits

[Fixtures](../../tests/Reactor.AppTests.Host/SelfTest/Fixtures/Issue718ScrollAnchorFixtures.cs)
are registered in the [shared registry](../../tests/Reactor.AppTests.Host/SelfTest/SelfTestFixtureRegistry.cs)
for both unpackaged and MSIX hosts.

| Requirement | Fixture coverage |
|---|---|
| M1: refresh intent/extent safely | `RearmExtent_*` tests both fresh and overlapping arms without an intervening committed event; `RearmFresh_*`, `RearmOverlapping_*` and `RearmRecovered_*` distinguish legitimate current offsets from pending clamps. |
| M2: bounded permanent shrink | `PermanentShrink_*` covers both hosts, budget exhaustion, quiet expiry and no replay on later growth; `RearmDeadline` checks the latest arm's deadline. |
| M3: restore the intended middle | `MiddleTwoMutations_*` causes two real clamps and restores to the same middle offset, below the bottom. |
| M4: nearest nested host | `Nested_*` covers all four classic/modern inner and outer host combinations. |
| H1: safe pool reuse | `PoolReuse` counts native layout/view events and observes pending flags; `PoolRealTenant` uses actual reconciler unmount/rent; `SupersededRetry` rejects an old low-priority retry. |

The extent-baseline mutation control changes arm-time refresh to initialize-on-NaN.
Exactly four new baseline assertions fail across the two hosts and two arm modes.
**Clamp filtering and restoration still pass in that mutant.** This proves the
baseline-refresh contract is tested; it does not reproduce the original M1 claim
that a stale baseline causes a real clamp to be recorded as intent. That precise
causal chain, like the original natural drift, remains unverified.

Separate pool mutation controls detect duplicate handler wiring and old-renter
scroll replay. Controlled clamp tests deliberately alter inline-child heights and,
where necessary, cancel the extent pin to exercise the retained anchor. They are
not evidence that ordinary `Run.Text` edits naturally commit a collapsed extent.

**Validation snapshot:** 2026-12-01, base `03bd95f9` with the #718 changes.

Latest local targeted results: 23 issue-718 fixtures plus four #487 and four #717
fixtures passed without skips; the MSIX #718 wrapper run passed 151 tests. Earlier
full en-US unit tests passed 16,747 cases with 19 skips, and x64 Release solution
build plus ARM64 cross compilation passed. Those broader runs predate the two new
`RearmExtent_*` registrations; they were not repeated for that test-only addition.

The full UI suites are **not green**: original-HEAD anchor and fixture registry also
exit natively at `ConnectedNav_RoundTrip` (`0xC000027B`). Other broad-suite failures
have not all been baseline-attributed. ARM64 runtime, NativeAOT execution and remote
CI have no validation result for this local change. Machine-specific logs and
temporary desktop-isolation launchers were removed after validation; they are not
part of this patch. Temporary desktop-isolation source code has also been removed.

## Running the focused checks

After restoring dependencies as described in [TESTING.md](../../TESTING.md), these
commands build and run real WinUI windows. Use an appropriate test desktop; the
recorded local runs used a separate Win32 desktop and left the input desktop alone.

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
filter `Issue718_RearmExtent`. Mutation controls are temporary experiments: restore
the implementation before recording the final green result.
