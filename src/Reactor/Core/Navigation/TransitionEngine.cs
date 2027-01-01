using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Microsoft.UI.Reactor.Navigation;

/// <summary>
/// Runs GPU-accelerated Composition-layer transitions between navigation pages.
/// All animations run on the compositor thread — zero managed-code involvement during playback.
/// </summary>
internal static class TransitionEngine
{
    /// <summary>
    /// Runs a transition animation between two page visuals.
    /// </summary>
    /// <param name="outgoing">The page being navigated away from.</param>
    /// <param name="incoming">The page being navigated to (mounted at Opacity 0).</param>
    /// <param name="transition">The transition type to apply.</param>
    /// <param name="mode">The navigation mode (used for automatic reverse on GoBack).</param>
    /// <param name="onComplete">Callback invoked when the transition finishes.</param>
    public static void RunTransition(
        UIElement outgoing, UIElement incoming,
        NavigationTransition transition, NavigationMode mode,
        Action onComplete)
    {
        var outVisual = global::Microsoft.UI.Reactor.Animation.AnimationHelper.GetElementVisual(outgoing);
        var inVisual = global::Microsoft.UI.Reactor.Animation.AnimationHelper.GetElementVisual(incoming);

        // A navigation's completion can still reach both pages after they leave the tree (it
        // unmounts or caches the outgoing one and normalizes both visuals), so neither may go
        // back to the pool, where a later renter could be handed a control that completion then
        // tears down. Page roots are often Borders or Grids, which are poolable.
        Core.ElementPool.ExcludeFromPool(outgoing);
        Core.ElementPool.ExcludeFromPool(incoming);

        var compositor = outVisual.Compositor;
        var suppressesHitTesting = transition is SlideTransition;

        // Claim both pages for this transition before anything else, on every path including
        // the instant-swap ones. Navigations can overlap — double-clicking a NavigationView
        // item is enough — and the stamp is what stops an older transition's Completed handler
        // from stopping a newer transition's animations or snapping a shared page to a finished
        // state. Claiming here means "the newest navigation owns these pages" holds even when
        // this call animates nothing, so an in-flight predecessor cannot reach back and undo the
        // swap we are about to perform.
        var generation = ClaimForTransition(outgoing, incoming);

        // Instant-swap paths, in order of why:
        //
        //  1. The user turned animations off (Settings → Accessibility → Visual effects →
        //     Animation effects). WinUI's own theme transitions honour this; because Reactor
        //     replays those motions on the Composition layer rather than handing a
        //     NavigationTransitionInfo to a Frame, nothing honours it for us unless we do it
        //     here. Spec 006 §4.3 requires it. This is the single choke point every animated
        //     navigation passes through, so gating here covers all of them.
        //  2. SuppressTransition — the author asked for no animation.
        //  3. An unrecognised subclass: NavigationTransition is a public abstract record, so a
        //     third party can subclass it and we have no animation to run.
        //
        // All three are handled before the scoped batch exists; an early return past a
        // subscribed batch would leak it.
        if (!AnimationsEnabled
            || transition is SuppressTransition
            || transition is not (EntranceTransition or SlideTransition or FadeTransition
                or DrillInTransition or SpringSlideTransition or ConnectedTransition))
        {
            // Normalize both pages rather than just the incoming one. Having revoked the
            // predecessor's ownership above, nothing else will take the outgoing page out of
            // whatever state its interrupted animation left it in — and NavigationCacheMode can
            // hand that control back as a later page.
            NormalizeVisual(incoming, inVisual);
            NormalizeVisual(outgoing, outVisual);

            // Same reasoning for hit testing. A slide that is still in flight suppressed both of
            // its pages, and one of them can be a page this swap is about to show — navigating
            // A→B with a slide and then straight back to A instantly would otherwise display A
            // while it is still non-hit-testable, leaving the visible page unclickable until the
            // older slide's completion handler happens to run. "No animation" has to mean these
            // two pages are interactive now, so clear outright instead of decrementing.
            ClearHitTestSuppression(outgoing);
            ClearHitTestSuppression(incoming);

            onComplete();
            return;
        }

        // Reset stale compositor properties from previous animations
        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Offset = Vector3.Zero;
        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Scale = Vector3.One;

        HitTestSuppression? outgoingSuppression = null;
        HitTestSuppression? incomingSuppression = null;
        if (suppressesHitTesting)
        {
            outgoingSuppression = SuppressHitTesting(outgoing);
            incomingSuppression = SuppressHitTesting(incoming);
        }
        else
        {
            // This transition does not suppress hit testing, but an overlapping slide may
            // already have suppressed one of these pages — and that page can be the one this
            // navigation is about to *show*. Slide A→B, then Entrance B→A before the slide
            // finishes, and A appears still non-hit-testable. Clear outright for the same reason
            // the instant-swap path does: only a transition that is itself suppressing gets to
            // leave these pages inert.
            ClearHitTestSuppression(outgoing);
            ClearHitTestSuppression(incoming);
        }

        PrepareTransitionAnimations(outgoing, outVisual, incoming, inVisual, transition);

        var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

        // Subscribe before End(). A scoped batch can complete synchronously inside End()
        // — most obviously when it captured no animations — and a handler attached
        // afterwards would never run, stranding the navigation: the outgoing page would
        // never be cached or unmounted, onNavigatedTo/From would never fire, and a
        // hit-test-suppressed page would stay unclickable.
        batch.Completed += (_, _) =>
        {
            if (StillOwns(incoming, generation))
            {
                // Finalize: ensure incoming is fully visible
                NormalizeVisual(incoming, inVisual);
            }
            if (suppressesHitTesting)
            {
                // Release only the entries this transition acquired. A newer
                // navigation may have cleared them and installed replacements.
                RestoreHitTesting(outgoing, outgoingSuppression);
                RestoreHitTesting(incoming, incomingSuppression);
            }

            try
            {
                // onComplete runs app lifecycle callbacks (onNavigatedTo / onNavigatedFrom) and
                // can throw. The finally block still has to run: it takes the outgoing page out
                // of the animation's end state, and disposes the batch.
                onComplete();
            }
            finally
            {
                // Normalize the outgoing visual too, but only after onComplete has taken it out
                // of the tree — cached or unmounted. Its animation left it faded out and possibly
                // offset or scaled, and NavigationCacheMode can hand that same control back as a
                // later page: NavigationHostLifecycle's instant-swap path (SuppressTransition, or
                // a navigation with no outgoing page) adds a cached control to the tree without
                // touching its visual, so a page cached mid-fade would return invisible. Doing
                // this before onComplete would instead flash the old page at full opacity over
                // the new one, since both are still children of the host Grid.
                //
                // Ownership is re-checked here rather than reused from before the try: an
                // onNavigatedTo handler can start another navigation synchronously, and that
                // navigation claims these same pages. Normalizing on a stale answer would snap
                // a transition that is already running.
                if (StillOwns(outgoing, generation))
                {
                    NormalizeVisual(outgoing, outVisual);
                }

                batch.Dispose();
            }
        };

        StartTransitionAnimations(compositor, outVisual, inVisual, transition, mode);
        batch.End();
    }

    internal static void PrepareTransitionAnimations(
        UIElement outgoing, Visual outVisual, UIElement incoming, Visual inVisual, NavigationTransition transition)
    {
        if (transition is not DrillInTransition) return;
        // Persistent expressions must not become part of a finite animation batch.
        Animation.TransformOriginBinding.BindCentre(outgoing, outVisual);
        Animation.TransformOriginBinding.BindCentre(incoming, inVisual);
    }

    internal static void StartTransitionAnimations(
        Compositor compositor, Visual outVisual, Visual inVisual,
        NavigationTransition transition, NavigationMode mode)
    {
        switch (transition)
        {
            case EntranceTransition:
                RunEntrance(compositor, outVisual, inVisual, mode);
                break;
            case SlideTransition slide:
                RunSlide(compositor, outVisual, inVisual, slide, mode);
                break;
            case FadeTransition fade:
                RunFade(compositor, outVisual, inVisual, fade);
                break;
            case DrillInTransition drill:
                RunDrillIn(compositor, outVisual, inVisual, drill, mode);
                break;
            case SpringSlideTransition spring:
                RunSpringSlide(compositor, outVisual, inVisual, spring, mode);
                break;
            case ConnectedTransition:
                // NavigationHost owns the shared-element lifecycle. Direct callers of
                // this whole-page engine have no element pair; use its documented fallback.
                RunEntrance(compositor, outVisual, inVisual, mode);
                break;
            default:
                // Shared-element-only navigation still swaps the surrounding pages.
                using (Core.Reconciler.SuspendImplicitAnimations(outVisual))
                    outVisual.Opacity = 0;
                using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
                    inVisual.Opacity = 1;
                break;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  Transition ownership
    //
    //  Navigations overlap. A page can be the incoming half of one transition and the
    //  outgoing half of the next before the first has finished, so an older Completed
    //  handler must not stop the newer transition's animations or snap the page to a
    //  finished state. Each RunTransition claims its two pages with a monotonic stamp;
    //  a handler only resets a visual it still owns.
    // ════════════════════════════════════════════════════════════════

    private static long _transitionGeneration;

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, global::System.Runtime.CompilerServices.StrongBox<long>>
        _elementGeneration = new();

    internal static long ClaimForTransition(UIElement outgoing, UIElement incoming)
    {
        var generation = global::System.Threading.Interlocked.Increment(ref _transitionGeneration);
        _elementGeneration.GetOrCreateValue(outgoing).Value = generation;
        _elementGeneration.GetOrCreateValue(incoming).Value = generation;
        // The transition owns both pages' opacity now (it hides, fades and normalizes them), so an
        // opacity restart waiting for XAML's opacity push must not show a page early (#1669).
        Core.Reconciler.CancelOpacityRestart(outgoing);
        Core.Reconciler.CancelOpacityRestart(incoming);
        return generation;
    }

    internal static bool StillOwns(UIElement element, long generation) =>
        _elementGeneration.TryGetValue(element, out var stamp) && stamp.Value == generation;

    // ════════════════════════════════════════════════════════════════
    //  Reduced motion
    // ════════════════════════════════════════════════════════════════

    private static readonly global::Windows.UI.ViewManagement.UISettings? _uiSettings =
        CreateUiSettings();

    private static global::Windows.UI.ViewManagement.UISettings? CreateUiSettings()
    {
        try
        {
            var settings = new global::Windows.UI.ViewManagement.UISettings();
            // Implicit transitions check the setting when they're applied, and an unchanged
            // element skips its update, so a change refreshes every host (issue #1702).
            // ColorValuesChanged doesn't fire for this setting.
            if (Core.UiSettingsCapabilities.HasAnimationsEnabledChanged)
                settings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;
            return settings;
        }
        catch (global::System.Runtime.InteropServices.COMException ex)
        {
            // UISettings is a WinRT activation and needs a usable view context. Some host, test,
            // or headless configuration can refuse it. Fall back to animating — the pre-existing
            // behaviour — rather than failing the navigation, but do not go silent about it.
            Core.Diagnostics.DiagnosticLog.SwallowedError(
                Core.Diagnostics.LogCategory.Navigation, "UISettings activation", ex);
            return null;
        }
        catch (global::System.InvalidOperationException ex)
        {
            Core.Diagnostics.DiagnosticLog.SwallowedError(
                Core.Diagnostics.LogCategory.Navigation, "UISettings activation", ex);
            return null;
        }
    }

    private static void OnAnimationsEnabledChanged(global::Windows.UI.ViewManagement.UISettings sender, object args)
        => RefreshHostsForAnimationsChange();

    // The setting at the last poll: -1 before the first, then 0 or 1.
    private static int _polledAnimationsEnabled = -1;

    /// <summary>
    /// Where the change notification doesn't exist (before Windows 10 2004), each host's root
    /// pass calls this, and a setting that moved since the last poll refreshes every host. The
    /// first poll only records the value. UI thread.
    /// </summary>
    internal static void PollAnimationsEnabled()
    {
        int now = AnimationsEnabled ? 1 : 0;
        int before = global::System.Threading.Interlocked.Exchange(ref _polledAnimationsEnabled, now);
        if (before >= 0 && before != now)
            RefreshHostsForAnimationsChange();
    }

    /// <summary>
    /// Asks every live host for a pass that skips no element, so implicit transitions are
    /// applied again under the current setting. Any thread. Internal so a selftest can drive
    /// what the settings notification does.
    /// </summary>
    internal static void RefreshHostsForAnimationsChange()
    {
        try
        {
            Core.ThemeResourceListeners.NotifyAll();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Raised on the WinRT notification thread, where nothing above would catch it.
            Core.Diagnostics.DiagnosticLog.SwallowedError(
                Core.Diagnostics.LogCategory.Navigation, "AnimationsEnabledChanged refresh", ex);
        }
    }

    /// <summary>
    /// Whether the user has left animations on
    /// (Settings → Accessibility → Visual effects → Animation effects).
    /// </summary>
    /// <remarks>
    /// Read live rather than cached: the setting can be toggled while the app is running, and
    /// WinUI's own theme transitions pick that up without a restart. <c>UISettings</c> itself is
    /// cached because constructing it is the expensive part.
    /// <para>
    /// A navigation still happens when this is false — the pages swap instantly, exactly as
    /// <see cref="NavigationTransition.None"/> does. Only the motion is dropped.
    /// </para>
    /// </remarks>
    internal static bool AnimationsEnabled
    {
        get
        {
            if (_animationsEnabledOverride is { } forced) return forced;
            if (_uiSettings is null) return true;

            try
            {
                return _uiSettings.AnimationsEnabled;
            }
            catch (global::System.Runtime.InteropServices.COMException ex)
            {
                // Reading across the WinRT boundary can fail during teardown. Animating is the
                // pre-existing behaviour, so prefer it over failing the navigation.
                Core.Diagnostics.DiagnosticLog.SwallowedError(
                    Core.Diagnostics.LogCategory.Navigation, "UISettings.AnimationsEnabled", ex);
                return true;
            }
            catch (global::System.ObjectDisposedException ex)
            {
                Core.Diagnostics.DiagnosticLog.SwallowedError(
                    Core.Diagnostics.LogCategory.Navigation, "UISettings.AnimationsEnabled", ex);
                return true;
            }
            catch (global::System.InvalidOperationException ex)
            {
                Core.Diagnostics.DiagnosticLog.SwallowedError(
                    Core.Diagnostics.LogCategory.Navigation, "UISettings.AnimationsEnabled", ex);
                return true;
            }
        }
    }

    // Test seam (InternalsVisibleTo Reactor.Tests / Reactor.AppTests.Host): the real setting is
    // machine state, so a fixture cannot rely on it being either value.
    private static bool? _animationsEnabledOverride;

    internal static IDisposable OverrideAnimationsEnabled(bool value)
    {
        _animationsEnabledOverride = value;
        return new AnimationsEnabledScope();
    }

    private sealed class AnimationsEnabledScope : IDisposable
    {
        public void Dispose() => _animationsEnabledOverride = null;
    }

    /// <summary>
    /// Stops the animations this engine starts and returns the visual to its resting state. The
    /// reset doesn't fire the page's implicit keys (an <c>.OpacityTransition()</c> on its root).
    /// A <c>.TransformOrigin()</c> the page declares gets its pivot expression back (spec 066 §8.2).
    /// </summary>
    internal static void NormalizeVisual(UIElement page)
        => NormalizeVisual(page, Animation.AnimationHelper.GetElementVisual(page));

    /// <inheritdoc cref="NormalizeVisual(UIElement)"/>
    internal static void NormalizeVisual(UIElement page, Visual visual)
    {
        ReleaseAnimatedProperties(visual);
        using (Core.Reconciler.SuspendImplicitAnimations(visual))
        {
            visual.Opacity = 1;
            visual.Offset = Vector3.Zero;
            visual.Scale = Vector3.One;
        }
        Animation.TransformOriginBinding.Restore(page, visual);
    }

    /// <summary>
    /// Hides a page at once, without fading it through an implicit Opacity key the page declares
    /// (spec 066 §5: <c>.OpacityTransition()</c> is a key on the visual).
    /// </summary>
    internal static void SetOpacityNow(UIElement page, float opacity)
    {
        var visual = Animation.AnimationHelper.GetElementVisual(page);
        using (Core.Reconciler.SuspendImplicitAnimations(visual))
            visual.Opacity = opacity;
    }

    /// <summary>
    /// Stops the animations this engine starts, so the following direct assignments are
    /// unambiguous.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is load-bearing, not defensive. A finished <c>KeyFrameAnimation</c> does not detach
    /// itself — <c>NavCov_CompletedAnimationReleasesProperty</c> measures that the property is
    /// still associated with the animation after the scoped batch completes, and only
    /// <c>StopAnimation</c> clears it. Note that reading the property back is not a way to check
    /// this: a Composition getter returns the last value the app assigned, not what the
    /// compositor is rendering.
    /// </para>
    /// <para>
    /// <c>CenterPoint</c> matters most. DrillIn binds it with an <b>expression</b> animation,
    /// which is not time-based and never ends, so it holds the property until stopped. Stopping
    /// it here rather than in DrillIn's own branch is deliberate: when navigations overlap, a
    /// DrillIn can lose ownership of a page to a Slide or an instant swap and never run its own
    /// cleanup, so whichever transition ends up owning the page has to be the one that clears
    /// it — otherwise a live animation leaks onto a control that <c>NavigationCacheMode</c> may
    /// hand back later. Since spec 066 layer 5 that expression is the <c>.TransformOrigin</c> binding,
    /// so a bound visual keeps it here and <see cref="NormalizeVisual(UIElement, Visual)"/> hands it to
    /// <c>TransformOriginBinding.Restore</c>, which releases it unless the page declares an origin.
    /// </para>
    /// </remarks>
    private static void ReleaseAnimatedProperties(Visual visual)
    {
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Offset");
        visual.StopAnimation("Scale");
        // A bound pivot expression stays: TransformOriginBinding.Restore writes into it or releases it.
        if (!Animation.TransformOriginBinding.OwnsCenterPoint(visual)) visual.StopAnimation("CenterPoint");
    }

    // ════════════════════════════════════════════════════════════════
    //  Hit-test suppression
    //
    //  Slide transitions make both pages non-hit-testable while they animate. Navigations
    //  can overlap (double-clicking a NavigationView item is enough), so this is nest-aware:
    //  the value from *before* any suppression is recorded once and restored only when the
    //  last overlapping transition finishes. Snapshotting `IsHitTestVisible` per transition
    //  instead would let the second transition capture the first one's `false` and restore
    //  that — and a page cached by NavigationCacheMode would come back permanently
    //  unclickable.
    // ════════════════════════════════════════════════════════════════

    internal sealed class HitTestSuppression
    {
        public bool OriginalValue;
        public int Depth;
    }

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, HitTestSuppression>
        _hitTestSuppressions = new();

    internal static HitTestSuppression SuppressHitTesting(UIElement element)
    {
        if (!_hitTestSuppressions.TryGetValue(element, out var state))
        {
            state = new HitTestSuppression
            {
                OriginalValue = element.IsHitTestVisible,
            };
            _hitTestSuppressions.Add(element, state);
        }

        state.Depth++;
        element.IsHitTestVisible = false;
        return state;
    }

    internal static void RestoreHitTesting(UIElement element, HitTestSuppression? expected)
    {
        if (!_hitTestSuppressions.TryGetValue(element, out var state)
            || !ReferenceEquals(state, expected)) return;

        if (--state.Depth > 0) return;

        _hitTestSuppressions.Remove(element);
        element.IsHitTestVisible = state.OriginalValue;
    }

    /// <summary>
    /// Ends suppression on an element outright, whatever its nesting depth, restoring the value
    /// from before the first suppression. Used by the instant-swap path: those navigations must
    /// leave both pages interactive immediately, even when an older animated transition still
    /// holds a claim. A later <see cref="RestoreHitTesting"/> from that transition is then a
    /// no-op, since its entry has been invalidated, even if a newer one exists.
    /// </summary>
    internal static void ClearHitTestSuppression(UIElement element)
    {
        if (!_hitTestSuppressions.TryGetValue(element, out var state)) return;

        _hitTestSuppressions.Remove(element);
        element.IsHitTestVisible = state.OriginalValue;
    }

    // ════════════════════════════════════════════════════════════════
    //  Slide transition
    // ════════════════════════════════════════════════════════════════

    private static void RunSlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        SlideTransition slide, NavigationMode mode)
    {
        if (UsesWinUISlideSpecification(slide))
        {
            RunWinUISlide(compositor, outVisual, inVisual, slide.Direction, mode);
            return;
        }

        RunCustomSlide(compositor, outVisual, inVisual, slide, mode);
    }

    internal static bool UsesWinUISlideSpecification(SlideTransition slide) =>
        slide.Direction != SlideDirection.FromTop
        && slide.Duration is null
        && slide.Distance is null
        && slide.Easing is null;

    private static void RunCustomSlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        SlideTransition slide, NavigationMode mode)
    {
        var duration = slide.Duration ?? TimeSpan.FromMilliseconds(250);
        var distance = slide.Distance ?? 200f;
        var direction = slide.Direction;

        // Reverse direction for GoBack/Forward-reverse
        if (mode == NavigationMode.Pop)
            direction = ReverseDirection(direction);

        var (outEnd, inStart) = GetSlideOffsets(direction, distance);
        var easing = slide.Easing ?? compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1.0f));

        // Outgoing: slide out + fade out
        var outOffset = compositor.CreateVector3KeyFrameAnimation();
        outOffset.InsertKeyFrame(0f, Vector3.Zero);
        outOffset.InsertKeyFrame(1f, outEnd, easing);
        outOffset.Duration = duration;

        var outFade = compositor.CreateScalarKeyFrameAnimation();
        outFade.InsertKeyFrame(0f, 1f);
        outFade.InsertKeyFrame(1f, 0f, easing);
        outFade.Duration = duration;

        outVisual.StartAnimation("Offset", outOffset);
        outVisual.StartAnimation("Opacity", outFade);

        // Incoming: slide in + fade in
        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Offset = inStart;

        var inOffset = compositor.CreateVector3KeyFrameAnimation();
        inOffset.InsertKeyFrame(0f, inStart);
        inOffset.InsertKeyFrame(1f, Vector3.Zero, easing);
        inOffset.Duration = duration;

        var inFade = compositor.CreateScalarKeyFrameAnimation();
        inFade.InsertKeyFrame(0f, 0f);
        inFade.InsertKeyFrame(1f, 1f, easing);
        inFade.Duration = duration;

        inVisual.StartAnimation("Offset", inOffset);
        inVisual.StartAnimation("Opacity", inFade);
    }

    internal const float HorizontalSlideExitOffset = 150f;
    internal const float HorizontalSlideEntranceOffset = 200f;
    internal static readonly TimeSpan HorizontalSlideExitDuration = TimeSpan.FromMilliseconds(150);
    internal static readonly TimeSpan HorizontalSlideEntranceDuration = TimeSpan.FromMilliseconds(300);
    internal static readonly Vector2 SlideInEasingControlPoint1 = new(0.1f, 0.9f);
    internal static readonly Vector2 SlideInEasingControlPoint2 = new(0.2f, 1.0f);
    internal static readonly Vector2 SlideOutEasingControlPoint1 = new(0.7f, 0.0f);
    internal static readonly Vector2 SlideOutEasingControlPoint2 = new(1.0f, 0.5f);

    internal const float VerticalSlideOffset = 200f;
    internal const float VerticalSlideExponent = 6f;
    internal static readonly TimeSpan VerticalSlideHandoffTime = TimeSpan.FromMilliseconds(250);
    internal static readonly TimeSpan VerticalSlideDuration = TimeSpan.FromMilliseconds(600);

    internal readonly record struct HorizontalSlidePlan(Vector3 OutEnd, Vector3 InStart);

    internal static HorizontalSlidePlan GetHorizontalSlidePlan(
        SlideDirection direction, NavigationMode mode)
    {
        var directionFactor = direction == SlideDirection.FromLeft ? 1f : -1f;

        return mode == NavigationMode.Pop
            ? new(
                new Vector3(-HorizontalSlideEntranceOffset * directionFactor, 0, 0),
                new Vector3(HorizontalSlideExitOffset * directionFactor, 0, 0))
            : new(
                new Vector3(HorizontalSlideExitOffset * directionFactor, 0, 0),
                new Vector3(-HorizontalSlideEntranceOffset * directionFactor, 0, 0));
    }

    private static void RunWinUISlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        SlideDirection direction, NavigationMode mode)
    {
        if (direction is SlideDirection.FromLeft or SlideDirection.FromRight)
        {
            RunWinUIHorizontalSlide(compositor, outVisual, inVisual, direction, mode);
        }
        else
        {
            RunWinUIVerticalSlide(compositor, outVisual, inVisual, mode);
        }
    }

    private static void RunWinUIHorizontalSlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        SlideDirection direction, NavigationMode mode)
    {
        var plan = GetHorizontalSlidePlan(direction, mode);
        var inEasing = compositor.CreateCubicBezierEasingFunction(
            SlideInEasingControlPoint1, SlideInEasingControlPoint2);
        var outEasing = compositor.CreateCubicBezierEasingFunction(
            SlideOutEasingControlPoint1, SlideOutEasingControlPoint2);

        var outOffset = compositor.CreateVector3KeyFrameAnimation();
        outOffset.InsertKeyFrame(1f, plan.OutEnd, outEasing);
        outOffset.Duration = HorizontalSlideExitDuration;
        outVisual.StartAnimation("Offset", outOffset);

        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Offset = plan.InStart;
        var inOffset = compositor.CreateVector3KeyFrameAnimation();
        inOffset.InsertKeyFrame(1f, Vector3.Zero, inEasing);
        inOffset.Duration = HorizontalSlideEntranceDuration;
        inOffset.DelayTime = HorizontalSlideExitDuration;
        inVisual.StartAnimation("Offset", inOffset);

        StartDelayedOpacitySnap(compositor, outVisual, 0f, HorizontalSlideExitDuration);
        StartDelayedOpacitySnap(compositor, inVisual, 1f, HorizontalSlideExitDuration);
    }

    private static void RunWinUIVerticalSlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        NavigationMode mode)
    {
        var offset = new Vector3(0, VerticalSlideOffset, 0);
        var easingMode = mode == NavigationMode.Pop
            ? CompositionEasingFunctionMode.In
            : CompositionEasingFunctionMode.Out;
        var easing = CompositionEasingFunction.CreateExponentialEasingFunction(
            compositor, easingMode, VerticalSlideExponent);

        if (mode == NavigationMode.Pop)
        {
            var outOffset = compositor.CreateVector3KeyFrameAnimation();
            outOffset.InsertKeyFrame(1f, offset, easing);
            outOffset.Duration = VerticalSlideDuration;
            outVisual.StartAnimation("Offset", outOffset);
        }
        else
        {
            using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
                inVisual.Offset = offset;
            var inOffset = compositor.CreateVector3KeyFrameAnimation();
            inOffset.InsertKeyFrame(
                (float)(VerticalSlideHandoffTime.TotalMilliseconds / VerticalSlideDuration.TotalMilliseconds),
                offset);
            inOffset.InsertKeyFrame(1f, Vector3.Zero, easing);
            inOffset.Duration = VerticalSlideDuration;
            inVisual.StartAnimation("Offset", inOffset);
        }

        StartDelayedOpacitySnap(compositor, outVisual, 0f, VerticalSlideHandoffTime);
        StartDelayedOpacitySnap(compositor, inVisual, 1f, VerticalSlideHandoffTime);
    }

    internal static SlideDirection ReverseDirection(SlideDirection direction) => direction switch
    {
        SlideDirection.FromRight => SlideDirection.FromLeft,
        SlideDirection.FromLeft => SlideDirection.FromRight,
        SlideDirection.FromBottom => SlideDirection.FromTop,
        SlideDirection.FromTop => SlideDirection.FromBottom,
        _ => direction,
    };

    internal static (Vector3 OutEnd, Vector3 InStart) GetSlideOffsets(SlideDirection direction, float distance = 200f)
    {
        return direction switch
        {
            SlideDirection.FromRight => (new Vector3(-distance, 0, 0), new Vector3(distance, 0, 0)),
            SlideDirection.FromLeft => (new Vector3(distance, 0, 0), new Vector3(-distance, 0, 0)),
            SlideDirection.FromBottom => (new Vector3(0, -distance, 0), new Vector3(0, distance, 0)),
            SlideDirection.FromTop => (new Vector3(0, distance, 0), new Vector3(0, -distance, 0)),
            _ => (Vector3.Zero, Vector3.Zero),
        };
    }

    // ════════════════════════════════════════════════════════════════
    //  WinUI entrance transition
    // ════════════════════════════════════════════════════════════════

    internal const float EntranceTranslationOffset = 140f;
    internal static readonly TimeSpan EntranceExitDuration = TimeSpan.FromMilliseconds(150);
    internal static readonly TimeSpan EntranceDuration = TimeSpan.FromMilliseconds(300);
    internal static readonly TimeSpan EntranceOpacitySnapDuration = TimeSpan.FromMilliseconds(1);
    internal static readonly Vector2 EntranceInEasingControlPoint1 = new(0.1f, 0.9f);
    internal static readonly Vector2 EntranceInEasingControlPoint2 = new(0.2f, 1.0f);
    internal static readonly Vector2 EntranceOutEasingControlPoint1 = new(0.7f, 0.0f);
    internal static readonly Vector2 EntranceOutEasingControlPoint2 = new(1.0f, 0.5f);

    private static void RunEntrance(
        Compositor compositor, Visual outVisual, Visual inVisual,
        NavigationMode mode)
    {
        var inEasing = compositor.CreateCubicBezierEasingFunction(
            EntranceInEasingControlPoint1, EntranceInEasingControlPoint2);
        var outEasing = compositor.CreateCubicBezierEasingFunction(
            EntranceOutEasingControlPoint1, EntranceOutEasingControlPoint2);

        if (mode == NavigationMode.Pop)
        {
            var outOffset = compositor.CreateVector3KeyFrameAnimation();
            outOffset.InsertKeyFrame(1f, new Vector3(0, EntranceTranslationOffset, 0), outEasing);
            outOffset.Duration = EntranceExitDuration;
            outVisual.StartAnimation("Offset", outOffset);

            StartDelayedOpacitySnap(compositor, outVisual, 0f, EntranceExitDuration);

            var inFade = compositor.CreateScalarKeyFrameAnimation();
            inFade.InsertKeyFrame(1f, 1f, inEasing);
            inFade.Duration = EntranceDuration;
            inFade.DelayTime = EntranceExitDuration;
            inVisual.StartAnimation("Opacity", inFade);
        }
        else
        {
            var outFade = compositor.CreateScalarKeyFrameAnimation();
            outFade.InsertKeyFrame(1f, 0f, outEasing);
            outFade.Duration = EntranceExitDuration;
            outVisual.StartAnimation("Opacity", outFade);

            using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
                inVisual.Offset = new Vector3(0, EntranceTranslationOffset, 0);
            var inOffset = compositor.CreateVector3KeyFrameAnimation();
            inOffset.InsertKeyFrame(1f, Vector3.Zero, inEasing);
            inOffset.Duration = EntranceDuration;
            inOffset.DelayTime = EntranceExitDuration;
            inVisual.StartAnimation("Offset", inOffset);

            StartDelayedOpacitySnap(compositor, inVisual, 1f, EntranceExitDuration);
        }
    }

    private static void StartDelayedOpacitySnap(
        Compositor compositor, Visual visual, float opacity, TimeSpan delay)
    {
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.InsertKeyFrame(1f, opacity);
        animation.Duration = EntranceOpacitySnapDuration;
        animation.DelayTime = delay;
        visual.StartAnimation("Opacity", animation);
    }

    // ════════════════════════════════════════════════════════════════
    //  Fade transition
    // ════════════════════════════════════════════════════════════════

    internal static readonly TimeSpan FadeDefaultDuration = TimeSpan.FromMilliseconds(200);

    private static void RunFade(
        Compositor compositor, Visual outVisual, Visual inVisual,
        FadeTransition fade)
    {
        var duration = fade.Duration ?? FadeDefaultDuration;

        // Outgoing: fade out
        var outFade = compositor.CreateScalarKeyFrameAnimation();
        outFade.InsertKeyFrame(0f, 1f);
        outFade.InsertKeyFrame(1f, 0f);
        outFade.Duration = duration;
        outVisual.StartAnimation("Opacity", outFade);

        // Incoming: fade in
        var inFade = compositor.CreateScalarKeyFrameAnimation();
        inFade.InsertKeyFrame(0f, 0f);
        inFade.InsertKeyFrame(1f, 1f);
        inFade.Duration = duration;
        inVisual.StartAnimation("Opacity", inFade);
    }

    // ════════════════════════════════════════════════════════════════
    //  DrillIn transition
    // ════════════════════════════════════════════════════════════════

    internal const float DrillInForwardOutScale = 1.04f;
    internal const float DrillInForwardInScale = 0.94f;
    internal const float DrillInBackOutScale = 0.96f;
    internal const float DrillInBackInScale = 1.06f;
    internal static readonly TimeSpan DrillInOutScaleDuration = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan DrillInOutOpacityDuration = TimeSpan.FromMilliseconds(100);
    internal static readonly TimeSpan DrillInForwardInScaleDuration = TimeSpan.FromMilliseconds(783);
    internal static readonly TimeSpan DrillInForwardInOpacityDuration = TimeSpan.FromMilliseconds(333);
    internal static readonly TimeSpan DrillInBackInScaleDuration = TimeSpan.FromMilliseconds(333);
    internal static readonly TimeSpan DrillInBackInOpacityDuration = TimeSpan.FromMilliseconds(333);
    internal static readonly Vector2 DrillInScaleEasingControlPoint1 = new(0.1f, 0.9f);
    internal static readonly Vector2 DrillInScaleEasingControlPoint2 = new(0.2f, 1.0f);
    internal static readonly Vector2 DrillInBackScaleEasingControlPoint1 = new(0.12f, 0.0f);
    internal static readonly Vector2 DrillInBackScaleEasingControlPoint2 = new(0.0f, 1.0f);
    internal static readonly Vector2 DrillInOpacityEasingControlPoint1 = new(0.17f, 0.17f);
    internal static readonly Vector2 DrillInOpacityEasingControlPoint2 = new(0.0f, 1.0f);

    internal readonly record struct DrillInPlan(
        float OutEndScale,
        float InStartScale,
        TimeSpan OutScaleDuration,
        TimeSpan OutOpacityDuration,
        TimeSpan InScaleDuration,
        TimeSpan InOpacityDuration,
        Vector2 InScaleEasingControlPoint1,
        Vector2 InScaleEasingControlPoint2);

    internal static DrillInPlan GetDrillInPlan(NavigationMode mode) =>
        mode == NavigationMode.Pop
            ? new(
                DrillInBackOutScale,
                DrillInBackInScale,
                DrillInOutScaleDuration,
                DrillInOutOpacityDuration,
                DrillInBackInScaleDuration,
                DrillInBackInOpacityDuration,
                DrillInBackScaleEasingControlPoint1,
                DrillInBackScaleEasingControlPoint2)
            : new(
                DrillInForwardOutScale,
                DrillInForwardInScale,
                DrillInOutScaleDuration,
                DrillInOutOpacityDuration,
                DrillInForwardInScaleDuration,
                DrillInForwardInOpacityDuration,
                DrillInScaleEasingControlPoint1,
                DrillInScaleEasingControlPoint2);

    private static void RunDrillIn(
        Compositor compositor, Visual outVisual, Visual inVisual,
        DrillInTransition drill, NavigationMode mode)
    {
        if (!UsesWinUIDrillInSpecification(drill))
        {
            RunCustomDrillIn(compositor, outVisual, inVisual, drill.Duration!.Value, mode);
            return;
        }

        var plan = GetDrillInPlan(mode);
        var outScaleEasing = compositor.CreateCubicBezierEasingFunction(
            DrillInScaleEasingControlPoint1, DrillInScaleEasingControlPoint2);
        var inScaleEasing = compositor.CreateCubicBezierEasingFunction(
            plan.InScaleEasingControlPoint1, plan.InScaleEasingControlPoint2);
        var opacityEasing = compositor.CreateCubicBezierEasingFunction(
            DrillInOpacityEasingControlPoint1, DrillInOpacityEasingControlPoint2);

        var outScale = compositor.CreateVector3KeyFrameAnimation();
        outScale.InsertKeyFrame(1f, new Vector3(plan.OutEndScale, plan.OutEndScale, 1f), outScaleEasing);
        outScale.Duration = plan.OutScaleDuration;
        outVisual.StartAnimation("Scale", outScale);

        var outFade = compositor.CreateScalarKeyFrameAnimation();
        outFade.InsertKeyFrame(1f, 0f, opacityEasing);
        outFade.Duration = plan.OutOpacityDuration;
        outVisual.StartAnimation("Opacity", outFade);

        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Scale = new Vector3(plan.InStartScale, plan.InStartScale, 1f);

        var inScale = compositor.CreateVector3KeyFrameAnimation();
        inScale.InsertKeyFrame(1f, Vector3.One, inScaleEasing);
        inScale.Duration = plan.InScaleDuration;
        inVisual.StartAnimation("Scale", inScale);

        var inFade = compositor.CreateScalarKeyFrameAnimation();
        inFade.InsertKeyFrame(1f, 1f, opacityEasing);
        inFade.Duration = plan.InOpacityDuration;
        inVisual.StartAnimation("Opacity", inFade);
    }

    internal static bool UsesWinUIDrillInSpecification(DrillInTransition drill) =>
        drill.Duration is null;

    private static void RunCustomDrillIn(
        Compositor compositor, Visual outVisual, Visual inVisual,
        TimeSpan duration, NavigationMode mode)
    {
        var easing = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1.0f));

        if (mode == NavigationMode.Pop)
        {
            // Reverse: outgoing scales down + fades out, incoming fades in
            var outScale = compositor.CreateVector3KeyFrameAnimation();
            outScale.InsertKeyFrame(0f, Vector3.One);
            outScale.InsertKeyFrame(1f, new Vector3(0.85f, 0.85f, 1f), easing);
            outScale.Duration = duration;

            var outFade = compositor.CreateScalarKeyFrameAnimation();
            outFade.InsertKeyFrame(0f, 1f);
            outFade.InsertKeyFrame(1f, 0f, easing);
            outFade.Duration = duration;

            outVisual.StartAnimation("Scale", outScale);
            outVisual.StartAnimation("Opacity", outFade);

            var inFade = compositor.CreateScalarKeyFrameAnimation();
            inFade.InsertKeyFrame(0f, 0f);
            inFade.InsertKeyFrame(1f, 1f, easing);
            inFade.Duration = duration;
            inVisual.StartAnimation("Opacity", inFade);
        }
        else
        {
            // Forward: incoming scales up from 0.85 + fades in, outgoing fades out
            using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
                inVisual.Scale = new Vector3(0.85f, 0.85f, 1f);

            var inScale = compositor.CreateVector3KeyFrameAnimation();
            inScale.InsertKeyFrame(0f, new Vector3(0.85f, 0.85f, 1f));
            inScale.InsertKeyFrame(1f, Vector3.One, easing);
            inScale.Duration = duration;

            var inFade = compositor.CreateScalarKeyFrameAnimation();
            inFade.InsertKeyFrame(0f, 0f);
            inFade.InsertKeyFrame(1f, 1f, easing);
            inFade.Duration = duration;

            inVisual.StartAnimation("Scale", inScale);
            inVisual.StartAnimation("Opacity", inFade);

            var outFade = compositor.CreateScalarKeyFrameAnimation();
            outFade.InsertKeyFrame(0f, 1f);
            outFade.InsertKeyFrame(1f, 0f, easing);
            outFade.Duration = duration;
            outVisual.StartAnimation("Opacity", outFade);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  Spring slide transition
    // ════════════════════════════════════════════════════════════════

    private static void RunSpringSlide(
        Compositor compositor, Visual outVisual, Visual inVisual,
        SpringSlideTransition spring, NavigationMode mode)
    {
        var direction = spring.Direction;
        if (mode == NavigationMode.Pop)
            direction = ReverseDirection(direction);

        var (outEnd, inStart) = GetSlideOffsets(direction);

        // Outgoing: spring offset + fade
        var outSpring = compositor.CreateSpringVector3Animation();
        outSpring.DampingRatio = spring.DampingRatio;
        outSpring.Period = TimeSpan.FromSeconds(spring.Period);
        outSpring.FinalValue = outEnd;
        outVisual.StartAnimation("Offset", outSpring);

        var outFade = compositor.CreateScalarKeyFrameAnimation();
        outFade.InsertKeyFrame(0f, 1f);
        outFade.InsertKeyFrame(1f, 0f);
        outFade.Duration = TimeSpan.FromMilliseconds(200);
        outVisual.StartAnimation("Opacity", outFade);

        // Incoming: spring offset + fade
        using (Core.Reconciler.SuspendImplicitAnimations(inVisual))
            inVisual.Offset = inStart;

        var inSpring = compositor.CreateSpringVector3Animation();
        inSpring.DampingRatio = spring.DampingRatio;
        inSpring.Period = TimeSpan.FromSeconds(spring.Period);
        inSpring.FinalValue = Vector3.Zero;
        inVisual.StartAnimation("Offset", inSpring);

        var inFade = compositor.CreateScalarKeyFrameAnimation();
        inFade.InsertKeyFrame(0f, 0f);
        inFade.InsertKeyFrame(1f, 1f);
        inFade.Duration = TimeSpan.FromMilliseconds(200);
        inVisual.StartAnimation("Opacity", inFade);
    }
}
