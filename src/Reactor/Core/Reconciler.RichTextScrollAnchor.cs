using System;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Core;

// AI-HINT: Reconciler.RichTextScrollAnchor.cs — issue #487 scroll-offset
// preservation for RichTextBlock + inline UI inside a ScrollViewer/ScrollView.
//
// Mutating any Run.Text inside a paragraph that hosts an InlineUIContainer makes
// WinUI's text engine re-measure the paragraph from scratch. ParagraphNode::Measure
// calls RemoveEmbeddedElements() and reports desiredSize=0 for one layout pass, so
// the RichTextBlock transiently shrinks, the enclosing ScrollViewer/ScrollView
// silently clamps VerticalOffset down to the (smaller) ScrollableHeight, and then
// never restores it once the embedded elements re-attach. The user perceives this
// as "the scroll position jumps to the top whenever I touch an inline control".
//
// Reactor's incremental UpdateRichTextBlocks is correct (no remount). The fix here
// is invisible to authors: ScrollViewer(RichTextBlock(...)) "Just Works". After a
// RichTextBlock that hosts inline UI is mutated, before yielding, we arm the nearest
// ancestor scroll host; after layout settles we restore the user's real offset if
// the content recovered. Five mechanisms — learned from the hand-rolled prototype —
// are ALL load-bearing (see the numbered notes inline below).
//
// This anchor is the reactive mitigation from #649. #717's proposed synchronous
// coalescing fix was disproved and superseded by #720's MinHeight extent pin.
// The mechanism described above records the historical diagnosis: the natural
// drift is not currently reproducible, even on a pre-#649 build without either
// mitigation. #718 retains and hardens the anchor's state and callback lifetime;
// it does not establish that the original live symptom is cured. The extent pin
// remains defense-in-depth alongside it. See
// docs/research/rich-text-scroll-anchor-hardening.md for the decision, runtime
// contract and controlled regression evidence.
public sealed partial class Reconciler
{
    // Mechanism #1 — per-scroll-host state keyed off the host instance via an
    // attached DP (matching ReactorAttached.StateProperty), NOT a captured
    // closure local (which would be reset on every render) and NOT a
    // ConditionalWeakTable (whose GC timing is unreliable for layout state).
    private sealed class RichTextScrollAnchorState
    {
        public bool Wired;            // Mechanism #2 — one-time wiring guard.
        public int CommittedOffsetEvents; // Test observation of lifetime-wired ViewChanged calls.
        public bool Armed;            // Set before yielding after a mutation; gates restore.
        public bool RestorePending;   // Single in-flight deferred restore.
        public bool SawClamp;         // True once we've observed the clamp (drift) this arm.
        public int RestoreAttempts;   // Bounded self-retry counter (mechanism #5).
        public int PreClampWaits;     // Bounded passes spent armed-but-not-yet-clamped.
        public int RecoveryWaits;     // Bounded passes whose extent cannot hold the intent.
        public long Generation;      // Invalidates callbacks from a previous arm or renter.
        public long ArmedAt;          // Monotonic deadline, also checked before deferred writes.
        public DispatcherQueueTimer? ExpiryTimer; // One reusable, one-shot timer per host.
        public double Intended = double.NaN;            // User's last committed offset.
        public double LastScrollableHeight = double.NaN; // Full (pre-clamp) content height.
    }

    private static readonly DependencyProperty s_richTextScrollAnchorProperty =
        DependencyProperty.RegisterAttached(
            "ReactorRichTextScrollAnchor",
            typeof(RichTextScrollAnchorState),
            typeof(Reconciler),
            new PropertyMetadata(null));

    // Sub-pixel slack so layout rounding doesn't masquerade as a real offset
    // change or a content-height shrink/recovery.
    private const double ScrollAnchorEpsilon = 0.5;

    // Upper bound on dispatcher-deferred restore attempts. A single ChangeView is
    // occasionally dropped while the host drains its in-flight layout pass, so the
    // restore re-defers itself; the (generous) cap only exists to stop a
    // pathological spin if the intent can never be reached — the normal exit is the
    // no-drift branch once the offset lands (or a genuine user scroll updates the
    // intent so it is no longer "drifted").
    private const int MaxRestoreAttempts = 64;

    // Upper bound on how many armed-but-not-yet-clamped layout passes we tolerate
    // before disarming. In production the clamp materializes in the very first
    // post-arm layout pass, so this is effectively never reached; it only exists so
    // an arm that never sees a clamp (e.g. the mutation didn't actually shrink the
    // block) eventually releases instead of staying armed forever.
    private const int MaxPreClampWaits = 64;
    private const int MaxRecoveryWaits = 64;

    // Inline re-measure normally settles within a few frames. The deadline is a
    // backstop for quiescent layouts, which cannot consume a layout-pass budget.
    private static readonly TimeSpan ScrollAnchorTimeout = TimeSpan.FromSeconds(2);

    private static RichTextScrollAnchorState GetAnchorState(FrameworkElement host)
    {
        if (host.GetValue(s_richTextScrollAnchorProperty) is RichTextScrollAnchorState s)
            return s;
        s = new RichTextScrollAnchorState();
        host.SetValue(s_richTextScrollAnchorProperty, s);
        return s;
    }

    /// <summary>
    /// Issue #487 — invoked from <see cref="UpdateRichTextBlocks"/> immediately
    /// after the document is mutated, before yielding. If it hosts inline UI and lives
    /// inside a <see cref="WinUI.ScrollViewer"/>/<see cref="WinUI.ScrollView"/>,
    /// arm a scroll anchor on that host so the silent offset clamp WinUI performs
    /// during the inline-UI re-measure is restored once layout settles.
    /// </summary>
    internal void PreserveScrollAroundInlineUiMutation(WinUI.RichTextBlock rtb, RichTextBlockElement next)
    {
        // The clamp only happens for blocks that actually host embedded
        // UIElements — pure text/hyperlink/linebreak mutations don't re-measure
        // an InlineUIContainer, so skip the ancestor walk entirely for them.
        if (!HasInlineUi(next)) return;

        switch (FindAncestorScrollHost(rtb))
        {
            case WinUI.ScrollViewer sv: ArmScrollViewer(sv); break;
            case WinUI.ScrollView sv: ArmScrollView(sv); break;
        }
    }

    private static bool HasInlineUi(RichTextBlockElement el)
    {
        if (el.Paragraphs is null) return false;
        // Explicit filter: avoid per-call LINQ allocation on the reconcile path —
        // HasInlineUi runs on every RichTextBlock update before the document is
        // mutated, so an early-returning foreach is preferred over .Any(i => ...).
        foreach (var para in el.Paragraphs)
        {
            foreach (var inline in para.Inlines)
                if (inline is RichTextInlineUIContainer) return true;
        }
        return false;
    }

    // Issue #720 — extent pin, superseding #717's coalescing proposal.
    // The trace below records the historical investigation; see #718 status above.
    //
    // Mutating a Run.Text inside an inline-UI-bearing paragraph makes WinUI's text
    // engine re-measure that paragraph from scratch: ParagraphNode::Measure calls
    // RemoveEmbeddedElements and reports desiredSize=0 for ONE pass, then re-attaches
    // the embedded UIElements roughly a frame later. In pure WinUI (and in the selftest
    // harness, which renders via a synchronous UpdateLayout) the detach + re-attach
    // coalesce into one cycle, so the collapsed extent is never committed. The live
    // Reactor app, by contrast, mutates the document inside the reconcile and then
    // yields to the dispatcher; the compositor commits a frame carrying the transient
    // collapsed extent BEFORE the re-attach pass, and the (correct) scroll host clamps
    // VerticalOffset down to the smaller ScrollableHeight. That clamp is silent and
    // LOSSY — re-growing the extent afterwards does not restore the offset (see issue
    // #717: "ViewChanged ext 796→666 IsIntermediate=False" committed, children reattach
    // ~3ms later).
    //
    // The collapse is asynchronous and unreachable from the reconcile: WinUI schedules
    // the embedded-element re-measure on a separate dispatcher callback, so a synchronous
    // rtb.UpdateLayout() — or a same-pass offset restore — cannot pre-empt it (both
    // measure the still-intact tree and are no-ops for offset preservation). Instead we
    // PREVENT the extent from ever shrinking: pin the RichTextBlock's MinHeight to its
    // current (full, pre-collapse) height before yielding, so the transient desiredSize=0
    // cannot lower the block's measured height and the scroll host never observes a
    // smaller extent — there is no clamp and nothing to restore. The pin must straddle
    // the async collapse window, so it is released only after the content has re-grown,
    // on a later rendered frame (a synchronous release would remove the pin before the
    // collapse fires).
    //
    // Gated on HasInlineUi (pure text/hyperlink/linebreak blocks never re-measure an
    // InlineUIContainer) and on the caller having actually mutated the document, so
    // unchanged renders pay nothing. The #487 anchor is retained as a belt-and-suspenders
    // backstop for any path the pin cannot cover (e.g. the block is not yet in a live,
    // measured visual tree when the mutation lands).
    private sealed class InlineUiExtentPin
    {
        public double OriginalMinHeight;
        public bool HasOriginal;

        // Frames left before the floor is released. Reset to the full window on every
        // mutation so rapid successive mutations extend the same pin rather than stacking.
        public int FramesRemaining;

        // The single CompositionTarget.Rendering delegate subscribed while a pin is pending
        // (null when not hooked). Reused across successive mutations on the same RTB so we
        // never accumulate more than one handler per pinned block, and so cancel / pool
        // return can unsubscribe it deterministically.
        public EventHandler<object>? RenderingHandler;

        // Whether MinHeight had a *local* value before the pin raised it. If it came from
        // a Style/theme setter instead, restoring by assignment would promote it to a
        // local value and freeze later style/theme updates — so we ClearValue in that
        // case rather than writing the snapshot back.
        public bool OriginalWasLocal;

        // The floor value the pin last wrote to rtb.MinHeight (NaN when the pin did not
        // raise it, e.g. an author MinHeight already exceeded the extent). The deferred
        // release restores OriginalMinHeight only while MinHeight still equals this — so
        // an author who changes MinHeight during the pin window is never clobbered.
        public double PinnedFloor = double.NaN;
    }

    // Undo the pinned floor, preserving the original WinUI value precedence: ClearValue
    // when MinHeight had no local value before the pin (so a Style/theme value re-applies
    // and keeps tracking), otherwise restore the captured local value.
    private static void RestorePinnedMinHeight(WinUI.RichTextBlock rtb, InlineUiExtentPin pin)
    {
        if (pin.OriginalWasLocal)
            rtb.MinHeight = pin.OriginalMinHeight;
        else
            rtb.ClearValue(FrameworkElement.MinHeightProperty);
    }

    // True only while MinHeight still holds the exact double the pin wrote (PinnedFloor).
    // Exact equality is intentional here: we compare the live dependency-property value
    // against the value we ourselves stored, as an identity check for "the author has not
    // changed MinHeight since the pin raised the floor." A double DP round-trips losslessly
    // and MinHeight is an input property that layout never coerces, so there is no
    // floating-point drift to absorb — an epsilon would instead open a window where an
    // author value within tolerance of the floor is silently clobbered. PinnedFloor is NaN
    // whenever the pin never raised the floor, so this is correctly false in that case too.
    private static bool IsFloorStillPinned(WinUI.RichTextBlock rtb, InlineUiExtentPin pin)
        => rtb.MinHeight == pin.PinnedFloor;

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<WinUI.RichTextBlock, InlineUiExtentPin> s_inlineUiExtentPins = new();

    // Test-only seam (InternalsVisibleTo Reactor.AppTests.Host): counts how many times
    // the inline-UI extent pin actually engaged (raised, or held, a block's MinHeight
    // floor) on an inline-UI-bearing mutation. A selftest asserts this increments so it
    // can prove the production reconcile engages the pin without racing the
    // compositor-frame-timed release.
    internal static int InlineUiPinEngagementCount;

    // Test-only seam (read-only): true while this block's pin has a release scheduled
    // on CompositionTarget.Rendering. Selftests sample it inside the reconcile (from a
    // .Set setter, which runs after UpdateRichTextBlocks in the same dispatcher turn)
    // to prove a release is pending, then wait for it to turn false to prove the
    // release actually ran — instead of racing the frame-timed release from an await.
    internal static bool IsInlineUiExtentPinPending(WinUI.RichTextBlock rtb)
        => s_inlineUiExtentPins.TryGetValue(rtb, out InlineUiExtentPin? pin) && pin.RenderingHandler is not null;

    private static void PinExtentAcrossInlineUiMutation(WinUI.RichTextBlock rtb, RichTextBlockElement next)
    {
        if (!HasInlineUi(next)) return;

        double pinHeight = rtb.ActualHeight;
        if (pinHeight <= 0) return; // Not in a live/measured tree yet — the anchor covers this.

        InlineUiExtentPin pin = s_inlineUiExtentPins.GetValue(rtb, static _ => new InlineUiExtentPin());
        if (!pin.HasOriginal)
        {
            pin.OriginalMinHeight = rtb.MinHeight;
            pin.OriginalWasLocal =
                rtb.ReadLocalValue(FrameworkElement.MinHeightProperty) != DependencyProperty.UnsetValue;
            pin.HasOriginal = true;
        }

        // Raise the floor only — never lower an author-specified MinHeight. Record the
        // value we wrote so the release can tell a still-pinned floor from one the author
        // has since changed.
        if (pinHeight > rtb.MinHeight)
        {
            rtb.MinHeight = pinHeight;
            pin.PinnedFloor = pinHeight;
        }

        InlineUiPinEngagementCount++;

        // Release a couple of rendered frames after the *latest* mutation, once WinUI's
        // deferred re-measure + reattach has re-grown the content. The frame budget is
        // reset on every mutation and a single CompositionTarget.Rendering handler is kept
        // per RTB (subscribed once while a pin is pending), so rapid successive mutations
        // extend the same pin instead of piling up a fresh handler each time — every
        // stacked handler would otherwise wake the next frame only to find it superseded.
        pin.FramesRemaining = 2;
        if (pin.RenderingHandler is null)
        {
            EventHandler<object> onRendering = null!;
            onRendering = (_, _) =>
            {
                if (--pin.FramesRemaining > 0) return;

                CompositionTarget.Rendering -= onRendering;
                pin.RenderingHandler = null;
                // Content is full again. Restore the original MinHeight only if the floor
                // we raised is still in place — if the author changed MinHeight during the
                // pin window (their setter runs after UpdateRichTextBlocks in the same
                // reconcile, or on a later render), leave their value untouched.
                if (IsFloorStillPinned(rtb, pin))
                    RestorePinnedMinHeight(rtb, pin);
                pin.HasOriginal = false;
                pin.PinnedFloor = double.NaN;
            };
            pin.RenderingHandler = onRendering;
            CompositionTarget.Rendering += onRendering;
        }
    }

    // Cancels any in-flight inline-UI extent pin for a RichTextBlock that is being
    // unmounted / returned to the ElementPool. Without this, the pin's pending
    // CompositionTarget.Rendering release closes over the control and would fire a frame
    // or two later — restoring a stale MinHeight onto a control that a different renter
    // has since rented (cross-renter floor bleed), and keeping the handler subscribed. So
    // we unsubscribe the single pending handler and undo the floor here, leaving the
    // recycled control clean.
    internal static void CancelInlineUiExtentPin(WinUI.RichTextBlock rtb)
    {
        if (!s_inlineUiExtentPins.TryGetValue(rtb, out InlineUiExtentPin? pin))
            return;

        if (pin.RenderingHandler is not null)
        {
            CompositionTarget.Rendering -= pin.RenderingHandler;
            pin.RenderingHandler = null;
        }
        if (pin.HasOriginal && IsFloorStillPinned(rtb, pin))
            RestorePinnedMinHeight(rtb, pin);
        pin.HasOriginal = false;
        pin.PinnedFloor = double.NaN;
        pin.FramesRemaining = 0;
        s_inlineUiExtentPins.Remove(rtb);
    }

    private static FrameworkElement? FindAncestorScrollHost(DependencyObject start)
    {
        var cur = VisualTreeHelper.GetParent(start);
        while (cur is not null)
        {
            if (cur is WinUI.ScrollViewer or WinUI.ScrollView)
                return (FrameworkElement)cur;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return null;
    }

    // ── Shared anchor algorithm ──────────────────────────────────────────────

    // Mechanism #4 — clamp-signature filter. The silent clamp DOES raise a
    // committed ViewChanged carrying the clamped offset. Recording it would
    // overwrite the user's real intent with the clamped value and the restore
    // would never fire. Detect the clamp (ScrollableHeight decreased AND
    // VerticalOffset pinned to the new max AND previous intent exceeded that new
    // max) and refuse to record it.
    private static void RecordCommittedOffset(RichTextScrollAnchorState st, double verticalOffset, double scrollableHeight)
    {
        st.CommittedOffsetEvents++;
        bool isClamp =
            !double.IsNaN(st.LastScrollableHeight)
            && scrollableHeight < st.LastScrollableHeight - ScrollAnchorEpsilon
            && Math.Abs(verticalOffset - scrollableHeight) <= ScrollAnchorEpsilon
            && !double.IsNaN(st.Intended)
            && st.Intended > scrollableHeight + ScrollAnchorEpsilon;

        if (isClamp) return;

        st.Intended = verticalOffset;
        st.LastScrollableHeight = scrollableHeight;
    }

    private static void DisarmScrollAnchor(RichTextScrollAnchorState st, bool forgetIntent = false)
    {
        st.Generation++;
        st.ExpiryTimer?.Stop();
        st.Armed = false;
        st.RestorePending = false;
        st.SawClamp = false;
        st.RestoreAttempts = 0;
        st.PreClampWaits = 0;
        st.RecoveryWaits = 0;
        if (forgetIntent)
        {
            st.Intended = double.NaN;
            st.LastScrollableHeight = double.NaN;
        }
    }

    private static void ArmScrollAnchor(
        RichTextScrollAnchorState st, double verticalOffset, double scrollableHeight, DispatcherQueue dispatcher)
    {
        // An overlapping mutation keeps the filtered intent, but owns a new round
        // of callbacks. In particular, an old callback must not clear this round's
        // RestorePending flag, even when the same native host has been re-rented.
        bool wasArmed = IsCurrentScrollAnchorArm(st, st.Generation);
        DisarmScrollAnchor(st);
        if (!wasArmed || double.IsNaN(st.Intended))
        {
            st.Intended = verticalOffset;
            st.LastScrollableHeight = scrollableHeight;
        }
        else if (Math.Abs(verticalOffset - st.Intended) <= ScrollAnchorEpsilon
            && scrollableHeight >= st.Intended)
        {
            // While armed, committed ViewChanged owns intent. Refresh the extent
            // only from a recovered, undrifted sample, never a pending clamp.
            st.LastScrollableHeight = scrollableHeight;
        }
        st.ArmedAt = Stopwatch.GetTimestamp();
        st.Armed = true;
        if (st.ExpiryTimer is null)
        {
            st.ExpiryTimer = dispatcher.CreateTimer();
            st.ExpiryTimer.IsRepeating = false;
            // The timer's native event source must not keep an abandoned host's
            // attached state alive through a state -> timer -> handler cycle.
            var weakState = new WeakReference<RichTextScrollAnchorState>(st);
            st.ExpiryTimer.Tick += (timer, _) =>
            {
                if (!weakState.TryGetTarget(out var current) || !current.Armed)
                {
                    timer.Stop();
                    return;
                }
                // A tick already queued before a rearm belongs to the same reusable
                // timer. Honor the latest arm's deadline instead of expiring it early.
                var remaining = ScrollAnchorTimeout - Stopwatch.GetElapsedTime(current.ArmedAt);
                if (remaining > TimeSpan.Zero)
                {
                    timer.Interval = remaining;
                    timer.Start();
                    return;
                }
                DisarmScrollAnchor(current, forgetIntent: true);
            };
        }
        st.ExpiryTimer.Stop();
        st.ExpiryTimer.Interval = ScrollAnchorTimeout;
        st.ExpiryTimer.Start();
    }

    private static bool IsCurrentScrollAnchorArm(RichTextScrollAnchorState st, long generation)
    {
        if (!st.Armed || st.Generation != generation) return false;
        // A busy dispatcher can delay the timer tick. Never replay an expired intent
        // from a LayoutUpdated or a restore callback that runs ahead of that tick.
        if (Stopwatch.GetElapsedTime(st.ArmedAt) < ScrollAnchorTimeout) return true;
        DisarmScrollAnchor(st, forgetIntent: true);
        return false;
    }

    // Mechanism #5 — restore evaluation, run from LayoutUpdated. While the inline
    // UI is detached the content is still short (scrollableHeight < intended), so
    // we wait. Once it recovers enough to hold the intended offset but the live
    // offset is still clamped below it, defer a ChangeView/ScrollTo back to the
    // intended offset (a synchronous call here is silently dropped while the host
    // drains its in-flight layout pass). The restore stays armed and re-defers on
    // each subsequent LayoutUpdated until the offset actually lands at the intended
    // value — a single deferred ChangeView is itself occasionally dropped while the
    // host is mid-pass, so one-shot disarming would leave the offset stuck at the
    // clamped value. We only disarm once the offset has recovered with no drift, so
    // we never fight a later genuine user scroll (a real user scroll updates the
    // intent through the committed-ViewChanged path and lands here as "no drift").
    //
    // Clamp-observed gate: we arm before yielding after mutation, but the silent clamp
    // only materializes once WinUI re-measures the inline UI in a later layout pass.
    // A no-drift LayoutUpdated can fire in that window (offset still == intent,
    // content not yet shrunk). Disarming on it would release the anchor a beat before
    // the clamp lands, and the clamp would then go uncorrected. So we refuse to
    // disarm-on-no-drift until we've actually observed the clamp (a drift) at least
    // once this arm; until then a no-drift pass just waits (bounded by
    // MaxPreClampWaits so an arm whose mutation never shrank anything still releases).
    private static void EvaluateRestore(
        RichTextScrollAnchorState st,
        Func<(double offset, double scrollableHeight)> read,
        DispatcherQueue dispatcher,
        Action<double> applyOffset)
    {
        long generation = st.Generation;
        if (!IsCurrentScrollAnchorArm(st, generation) || double.IsNaN(st.Intended)) return;
        if (st.RestorePending) return;

        var (verticalOffset, scrollableHeight) = read();
        bool recovered = scrollableHeight + ScrollAnchorEpsilon >= st.Intended;
        if (!recovered)
        {
            // A genuine permanent shrink never reaches the write/retry path. Count
            // these passes here so it cannot keep an unreachable intent armed forever.
            if (++st.RecoveryWaits >= MaxRecoveryWaits)
                DisarmScrollAnchor(st, forgetIntent: true);
            return;
        }

        bool drifted = verticalOffset + ScrollAnchorEpsilon < st.Intended;
        if (!drifted)
        {
            // Do not release into the pre-clamp window: WinUI may not have committed
            // the transient shrink yet. A mutation with no clamp still expires.
            if (!st.SawClamp)
            {
                if (++st.PreClampWaits >= MaxPreClampWaits)
                    DisarmScrollAnchor(st);
                return;
            }
            DisarmScrollAnchor(st);
            return;
        }

        st.SawClamp = true;
        if (st.RestoreAttempts >= MaxRestoreAttempts)
        {
            DisarmScrollAnchor(st, forgetIntent: true);
            return;
        }

        st.RestorePending = true;
        st.RestoreAttempts++;
        if (!dispatcher.TryEnqueue(() =>
            {
                // Check before touching any flags: a new arm can already have its
                // own restore pending on this same state object.
                if (!IsCurrentScrollAnchorArm(st, generation)) return;
                st.RestorePending = false;
                // Read at apply time so a genuine committed user scroll wins.
                if (!double.IsNaN(st.Intended))
                    applyOffset(st.Intended);
                // Applying can synchronously rearm/unmount the host through events.
                if (!IsCurrentScrollAnchorArm(st, generation)) return;
                if (!dispatcher.TryEnqueue(
                    DispatcherQueuePriority.Low,
                    () =>
                    {
                        if (IsCurrentScrollAnchorArm(st, generation))
                            EvaluateRestore(st, read, dispatcher, applyOffset);
                    }))
                    DisarmScrollAnchor(st, forgetIntent: true);
            }))
        {
            // Dispatcher rejected the enqueue (host tearing down).
            DisarmScrollAnchor(st, forgetIntent: true);
        }
    }

    // ── ScrollViewer (classic) ───────────────────────────────────────────────

    private void ArmScrollViewer(WinUI.ScrollViewer sv)
    {
        var st = GetAnchorState(sv);
        if (!st.Wired)
        {
            // Mechanism #3 — capture the user's last *committed* offset
            // (IsIntermediate == false) so mid-drag intermediate frames never
            // pollute the intent we restore to.
            sv.ViewChanged += static (s, e) =>
            {
                if (s is not WinUI.ScrollViewer host) return;
                if (e.IsIntermediate) return;
                RecordCommittedOffset(GetAnchorState(host), host.VerticalOffset, host.ScrollableHeight);
            };
            sv.LayoutUpdated += (_, _) =>
            {
                var s2 = GetAnchorState(sv);
                EvaluateRestore(
                    s2, () => (sv.VerticalOffset, sv.ScrollableHeight), sv.DispatcherQueue,
                    target => sv.ChangeView(null, target, null, disableAnimation: true));
            };
            st.Wired = true;
        }

        // Seed the intent from the current (pre-mutation) committed offset if the
        // user hasn't scrolled since wiring — the descriptor runs synchronously
        // before WinUI re-measures, so VerticalOffset is still the real offset.
        ArmScrollAnchor(st, sv.VerticalOffset, sv.ScrollableHeight, sv.DispatcherQueue);
    }

    // ── ScrollView (modern, InteractionTracker-backed) ───────────────────────

    private void ArmScrollView(WinUI.ScrollView sv)
    {
        var st = GetAnchorState(sv);
        if (!st.Wired)
        {
            // ScrollView's ViewChanged carries no intermediate flag; the
            // clamp-signature filter still protects the recorded intent.
            sv.ViewChanged += (s, _) =>
            {
                if (s is not WinUI.ScrollView host) return;
                RecordCommittedOffset(GetAnchorState(host), host.VerticalOffset, host.ScrollableHeight);
            };
            sv.LayoutUpdated += (_, _) =>
            {
                var s2 = GetAnchorState(sv);
                EvaluateRestore(
                    s2, () => (sv.VerticalOffset, sv.ScrollableHeight), sv.DispatcherQueue,
                    target => sv.ScrollTo(
                        sv.HorizontalOffset, target,
                        new WinUI.ScrollingScrollOptions(WinUI.ScrollingAnimationMode.Disabled)));
            };
            st.Wired = true;
        }

        ArmScrollAnchor(st, sv.VerticalOffset, sv.ScrollableHeight, sv.DispatcherQueue);
    }

    // corr-c / #487-H1: invoked from ElementPool.CleanElement when a pooled scroll
    // host (currently ScrollViewer) is returned, so a recycled host can't inherit a
    // prior renter's anchor intent (the attached-DP state survives Content = null
    // otherwise). Same pool-contamination class as issue #162.
    //
    // Reset only the transient anchor fields and deliberately PRESERVE the state
    // object and its Wired guard rather than ClearValue-ing the attached DP.
    // Clearing it outright dropped the one-time wiring guard while leaving the
    // ViewChanged/LayoutUpdated handlers subscribed, so every subsequent rent
    // re-wired the host and handler pairs accumulated without bound across pool
    // cycles. It also stranded any in-flight dispatcher-deferred restore — which
    // closes over this very state object and re-reads st.Armed at apply time —
    // still armed, letting it ChangeView the recycled host into a different
    // renter's offset (cross-renter scroll replay). Disarming here neutralizes that
    // pending restore; keeping Wired == true keeps exactly one handler pair alive
    // for the recycled host.
    internal static void ClearRichTextScrollAnchor(FrameworkElement host)
    {
        if (host.GetValue(s_richTextScrollAnchorProperty) is not RichTextScrollAnchorState st)
            return;

        DisarmScrollAnchor(st, forgetIntent: true);
        // st.Wired stays true: the existing handler trampolines remain valid for the
        // recycled host and must not be re-subscribed on the next arm.
    }
}
