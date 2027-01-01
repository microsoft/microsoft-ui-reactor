using System.Numerics;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Core;

/// <summary>
/// The <c>.InteractionStates()</c> modifier: attaches pointer and focus handlers to a control and
/// animates its visual and brushes between the Normal, PointerOver, Pressed and Focused states.
/// The per-control tracker lives on <see cref="Reconciler.CompositionState.InteractionTracker"/>.
/// </summary>
internal static class InteractionStateApplier
{
    /// <summary>
    /// The live tracker count, for the test seam below. The trackers themselves live on each
    /// control's <see cref="Reconciler.CompositionState.InteractionTracker"/>; hosts on different
    /// UI threads update this concurrently, hence the interlocked writes.
    /// </summary>
    private static int s_interactionTrackerCount;

    // Test-only accessor (InternalsVisibleTo Reactor.AppTests.Host).
    internal static int InteractionTrackerCountForTests => Volatile.Read(ref s_interactionTrackerCount);

    /// <summary>Whether any control has a tracker, so a normal brush write may need to refresh its restore value.</summary>
    internal static bool AnyTrackers => Volatile.Read(ref s_interactionTrackerCount) > 0;

    private static InteractionStateTracker? InteractionTrackerOf(object sender)
        => sender is UIElement uie ? Reconciler.GetCompositionState(uie)?.InteractionTracker : null;

    internal static bool HasInteractionTracker(UIElement element) => AnyTrackers && InteractionTrackerOf(element) is not null;

    /// <summary>Whether a state's BorderBrush is still the local value, so a normal write would replace it.</summary>
    internal static bool ShowsInteractionBorderBrush(FrameworkElement element)
        => AnyTrackers && InteractionTrackerOf(element) is { BorderBrushOverrideApplied: true } tracker
            && OwnsInteractionBorderBrush(element, tracker.ActiveBorderBrush);

    /// <summary>Whether a state's Background is still the local value, so a normal write would replace it.</summary>
    internal static bool ShowsInteractionBackground(FrameworkElement element)
        => AnyTrackers && InteractionTrackerOf(element) is { BackgroundOverrideApplied: true } tracker
            && GetBackgroundProperty(element) is { } property && ReferenceEquals(element.ReadLocalValue(property), tracker.ActiveBackground);

    /// <summary>Whether a state's Foreground is still the local value, so a normal write would replace it.</summary>
    internal static bool ShowsInteractionForeground(FrameworkElement element)
        => AnyTrackers && InteractionTrackerOf(element) is { ForegroundOverrideApplied: true } tracker
            && ForegroundModifier.GetProperty(element) is { } property && ReferenceEquals(element.ReadLocalValue(property), tracker.ActiveForeground);

    /// <summary>Whether the state showing now declares no foreground under <paramref name="config"/> (null when the states go away).</summary>
    internal static bool StateForegroundEnds(UIElement element, InteractionStatesConfig? config)
        => InteractionTrackerOf(element) is { } tracker && GetStateValues(config, tracker.CurrentState)?.Foreground is null;

    // Test-only: drives a hover-in / hover-out transition without synthesizing pointer input.
    internal static void SimulatePointerOverForTests(UIElement uie, bool isOver)
    {
        if (InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, isOver ? InteractionState.PointerOver : InteractionState.Normal);
    }

    // Test-only: drives a press / release (back to PointerOver) without synthesizing pointer input.
    internal static void SimulatePressedForTests(UIElement uie, bool isPressed)
    {
        if (InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, isPressed ? InteractionState.Pressed : InteractionState.PointerOver);
    }

    internal sealed class InteractionStateTracker
    {
        public InteractionState CurrentState;
        public InteractionStatesConfig Config = null!;
        // The config whose state values were last put on screen (a transition or a refresh).
        public InteractionStatesConfig? ShownConfig;
        // Background/Foreground keep the raw local value (DependencyProperty.UnsetValue when there was
        // none) a state restores when it ends, captured when the state first writes over the
        // property. A Reactor theme binding is captured as UnsetValue: its binding is restored
        // instead, and if it is gone by then the property is cleared rather than given a brush
        // the binding once resolved to. Active* is the brush the state wrote: anything else
        // there when the state ends came from another writer and stands.
        public object? NormalBackground;
        public Brush? ActiveBackground;
        public bool BackgroundOverrideApplied;
        public object? NormalForeground;
        public Brush? ActiveForeground;
        public bool ForegroundOverrideApplied;
        public Brush? NormalBorderBrush;
        public Brush? ActiveBorderBrush;
        public bool NormalBorderBrushHasLocalValue;
        public bool NormalBorderBrushThemeBound;
        public bool BorderBrushOverrideApplied;
        public bool PreserveUpdatedBorderBrush;
        // A BorderBrush modifier set the restore value this update (ApplyBorderModifiers); the showing-state
        // refresh must not replace it with what a setter wrote before the modifiers ran.
        public bool BorderBrushRestorePrepared;
    }

    internal enum InteractionState { Normal, PointerOver, Pressed, Focused }

    // Returns whether a showing state's foreground was released.
    internal static bool ReleaseRemovedInteractionForeground(UIElement uie, InteractionStatesConfig? config,
        bool writesForegroundAfterSetters = false)
    {
        if (uie is not FrameworkElement element
            || InteractionTrackerOf(element) is not { ForegroundOverrideApplied: true } tracker
            || GetStateValues(config, tracker.CurrentState)?.Foreground is not null
            || ForegroundModifier.GetProperty(element) is null)
            return false;

        if (writesForegroundAfterSetters)
        {
            // The common modifier will replace or clear the property after setters.
            tracker.NormalForeground = null;
            tracker.ActiveForeground = null;
            tracker.ForegroundOverrideApplied = false;
            return true;
        }

        ApplyInteractionBrush(element, "Foreground", stateBrush: null,
            ref tracker.NormalForeground, ref tracker.ActiveForeground, ref tracker.ForegroundOverrideApplied);
        return true;
    }

    internal static bool TryReplaceInteractionForegroundRestoreValue(FrameworkElement element, Brush replacement, Reconciler reconciler)
        => InteractionTrackerOf(element)?.NormalForeground is Brush normal
            && BrushHelper.BrushesEqual(normal, replacement)
            && TryReplaceInteractionForegroundRestoreValue(element, normal, replacement, reconciler);

    internal static bool TryReplaceInteractionForegroundRestoreValue(FrameworkElement element, Brush previous, Brush replacement, Reconciler? reconciler = null)
    {
        if (ForegroundModifier.GetProperty(element) is not { } property
            || InteractionTrackerOf(element) is not { ForegroundOverrideApplied: true } tracker
            || !ReferenceEquals(tracker.NormalForeground, previous))
            return false;

        // A lookup can invoke decorator code. Only owned candidates need its final-state check;
        // the restore-only path still updates a displaced brush without a reconciler lookup.
        if (reconciler is not null && !ReferenceEquals(element.ReadLocalValue(property), tracker.ActiveForeground))
            return false;

        // Resolve the final state only for an owned equivalent-normal candidate. A pending
        // tracker clear or changed/withdrawn state foreground must allow the normal write.
        if (reconciler is not null
            && (reconciler.FindUpdatingInteractionStates(element) is not { } config
                || GetStateValues(config, tracker.CurrentState)?.Foreground is not { } stateForeground
                || !BrushHelper.BrushesEqual(tracker.ActiveForeground, stateForeground)
                || !ReferenceEquals(InteractionTrackerOf(element), tracker)
                || !ReferenceEquals(tracker.NormalForeground, previous)
                || !ReferenceEquals(element.ReadLocalValue(property), tracker.ActiveForeground)))
            return false;

        tracker.NormalForeground = replacement;
        return ReferenceEquals(element.ReadLocalValue(property), tracker.ActiveForeground);
    }

    internal static void UpdateInteractionForegroundRestoreValue(UIElement element, object restoreValue)
    {
        if (InteractionTrackerOf(element) is { ForegroundOverrideApplied: true } tracker)
            tracker.NormalForeground = restoreValue;
    }

    internal static void PreserveUpdatedBorderBrush(UIElement element)
    {
        if (InteractionTrackerOf(element) is { BorderBrushOverrideApplied: true } tracker)
            tracker.PreserveUpdatedBorderBrush = true;
    }

    internal static void UpdateInteractionBackgroundRestoreValue(UIElement element, object restoreValue)
    {
        if (InteractionTrackerOf(element) is { BackgroundOverrideApplied: true } tracker)
            tracker.NormalBackground = restoreValue;
    }

    /// <summary>
    /// Writes a Border's normal background, or, while a state's background still shows on it, makes it the brush
    /// the state's exit restores (issue #1784). Once another write displaced the state's brush, there is nothing
    /// to defer to, so the brush is written and still becomes the restore value.
    /// </summary>
    internal static void WriteNormalBackground(WinUI.Border border, Brush background)
    {
        bool deferred = ShowsInteractionBackground(border);
        UpdateInteractionBackgroundRestoreValue(border, background);
        if (!deferred)
            border.Background = background;
    }

    /// <summary>
    /// Issue #1784: a layer above a shared target writes its Background again after a Border's descriptor
    /// wrote one underneath. While a state's background shows, that write becomes the brush leaving the
    /// state restores, and the state's brush goes back on.
    /// </summary>
    internal static void KeepActiveBackground(FrameworkElement fe, Brush? normal)
    {
        if (InteractionTrackerOf(fe) is not { BackgroundOverrideApplied: true, ActiveBackground: { } active } tracker) return;
        DependencyProperty? property = fe switch
        {
            WinUI.Panel => WinUI.Panel.BackgroundProperty,
            WinUI.Control => WinUI.Control.BackgroundProperty,
            WinUI.Border => WinUI.Border.BackgroundProperty,
            _ => null,
        };
        if (property is null) return;
        tracker.NormalBackground = (object?)normal ?? DependencyProperty.UnsetValue;
        fe.SetValue(property, active);
    }

    /// <summary>
    /// <see cref="KeepActiveBackground"/> for BorderBrush (issue #1814): a layer above writes its BorderBrush
    /// again after a descriptor underneath wrote one. While a state's border brush shows, that write becomes
    /// the brush leaving the state restores, and the state's brush goes back on.
    /// </summary>
    internal static void KeepActiveBorderBrush(FrameworkElement fe, Brush normal)
    {
        if (InteractionTrackerOf(fe) is not { BorderBrushOverrideApplied: true, ActiveBorderBrush: { } active } tracker
            || GetBorderBrushProperty(fe) is not { } property) return;
        tracker.NormalBorderBrush = normal;
        tracker.NormalBorderBrushHasLocalValue = true;
        // The BorderBrush arm may have kept the state's brush on screen itself.
        if (!ReferenceEquals(fe.ReadLocalValue(property), active))
            fe.SetValue(property, active);
    }

    // A null restore value releases the local value on exit, as removing the brush did.
    internal static void UpdateInteractionBorderBrushRestoreValue(UIElement element, Brush? restoreValue)
    {
        if (InteractionTrackerOf(element) is { BorderBrushOverrideApplied: true } tracker)
        {
            tracker.NormalBorderBrush = restoreValue;
            tracker.NormalBorderBrushHasLocalValue = restoreValue is not null;
            tracker.NormalBorderBrushThemeBound = false;
        }
    }

    internal static bool OwnsInteractionBorderBrush(FrameworkElement element, Brush? activeBrush)
        => GetBorderBrushProperty(element) is { } property && ReferenceEquals(element.ReadLocalValue(property), activeBrush);

    private static DependencyProperty? GetBorderBrushProperty(FrameworkElement element) => element switch
    {
        WinUI.Control => WinUI.Control.BorderBrushProperty,
        WinUI.Border => WinUI.Border.BorderBrushProperty,
        WinUI.Grid => WinUI.Grid.BorderBrushProperty,
        WinUI.StackPanel => WinUI.StackPanel.BorderBrushProperty,
        WinUI.RelativePanel => WinUI.RelativePanel.BorderBrushProperty,
        _ => null,
    };

    private static DependencyProperty? GetBackgroundProperty(FrameworkElement element) => element switch
    {
        WinUI.Panel => WinUI.Panel.BackgroundProperty,
        WinUI.Control => WinUI.Control.BackgroundProperty,
        WinUI.Border => WinUI.Border.BackgroundProperty,
        _ => null,
    };

    /// <summary>
    /// Sets up or updates InteractionStates on an element. Registers pointer event handlers
    /// on first setup; updates cached config on subsequent calls.
    /// </summary>
    internal static void ApplyInteractionStates(UIElement uie, InteractionStatesConfig config)
    {
        ElementPool.MarkVisualTaken(uie);
        var composition = Reconciler.GetOrCreateCompositionState(uie);
        if (composition.InteractionTracker is not { } tracker)
        {
            tracker = new InteractionStateTracker();
            composition.InteractionTracker = tracker;
            Interlocked.Increment(ref s_interactionTrackerCount);

            // Register handlers
            uie.PointerEntered += OnInteractionPointerEntered;
            uie.PointerExited += OnInteractionPointerExited;
            uie.PointerPressed += OnInteractionPointerPressed;
            uie.PointerReleased += OnInteractionPointerReleased;
            uie.PointerCaptureLost += OnInteractionPointerCaptureLost;
            uie.GotFocus += OnInteractionGotFocus;
            uie.LostFocus += OnInteractionLostFocus;
        }

        tracker.Config = config;
    }

    /// <summary>
    /// After the outermost layer of an update has set the final config: a showing state whose
    /// Background or BorderBrush changed or was withdrawn shows the new brush (or the normal one) now,
    /// not at its next transition. A modifier used to rewrite a fresh but equal normal brush on every
    /// update, which hid this until brushes compared by value (spec 067 Q5). Foreground keeps its
    /// instance compare on a tracked control, so its normal write still takes over until the next
    /// transition, and a withdrawn one is released before the update's setters and callbacks run
    /// (Reconciler.Update, issue #1821). Layers on one control share the tracker, so only the final
    /// config counts.
    /// </summary>
    internal static void RefreshShowingStateBrushes(UIElement uie)
    {
        if (uie is not FrameworkElement fe || InteractionTrackerOf(fe) is not { } tracker) return;
        bool restorePrepared = tracker.BorderBrushRestorePrepared;
        tracker.BorderBrushRestorePrepared = false;
        if (tracker.CurrentState == InteractionState.Normal || tracker.ShownConfig is not { } shown
            || ReferenceEquals(shown, tracker.Config))
            return;
        var shownValues = GetStateValues(shown, tracker.CurrentState);
        var values = GetStateValues(tracker.Config, tracker.CurrentState);
        tracker.ShownConfig = tracker.Config;
        // Only the brush whose state value changed: the other may hold a normal brush this update wrote.
        bool background = !BrushHelper.BrushesEqual(shownValues?.Background, values?.Background);
        bool borderBrush = !BrushHelper.BrushesEqual(shownValues?.BorderBrush, values?.BorderBrush);
        // A changed or withdrawn BorderBrush takes as the normal brush whatever replaced the state's this update: a
        // setter may have written a new one (Background checks that itself). A modifier's prepared restore value
        // applies after setters, so it stands.
        bool preserved = tracker.PreserveUpdatedBorderBrush;
        if (borderBrush && !restorePrepared) tracker.PreserveUpdatedBorderBrush = true;
        if (background || borderBrush)
            ApplyInteractionBrushes(fe, tracker, values, background, applyForeground: false, applyBorderBrush: borderBrush);
        // A state brush still shows, so only the recapture above needed the flag.
        if (borderBrush && values?.BorderBrush is not null) tracker.PreserveUpdatedBorderBrush = preserved;
    }

    /// <summary>
    /// Removes InteractionStates from an element, unregistering handlers and clearing state.
    /// </summary>
    internal static void ClearInteractionStates(UIElement uie, bool restoreBrushes = false)
    {
        if (Reconciler.GetCompositionState(uie) is not { InteractionTracker: { } tracker } composition) return;
        composition.InteractionTracker = null;
        Interlocked.Decrement(ref s_interactionTrackerCount);

        // A control unmounted mid-hover still carries the state's brushes. Put the normal ones back,
        // so a pooled control does not hand a hover color to its next renter. An update that drops
        // the states released them before its writers ran (ReleaseRemovedInteractionBrushes).
        if (restoreBrushes && uie is FrameworkElement fe)
            ApplyInteractionBrushes(fe, tracker, values: null);

        uie.PointerEntered -= OnInteractionPointerEntered;
        uie.PointerExited -= OnInteractionPointerExited;
        uie.PointerPressed -= OnInteractionPointerPressed;
        uie.PointerReleased -= OnInteractionPointerReleased;
        uie.PointerCaptureLost -= OnInteractionPointerCaptureLost;
        uie.GotFocus -= OnInteractionGotFocus;
        uie.LostFocus -= OnInteractionLostFocus;
    }

    /// <summary>
    /// On an update that drops the states, puts the captured normal Background and BorderBrush back
    /// where a state's brush still shows, before the update's descriptor, setters and modifiers write.
    /// A declaration the update changes is then written over it, and one it leaves alone (the same
    /// brush instance as last render, issue #1780) no longer leaves the state's brush on screen. The
    /// tracker stays attached until the update ends. Foreground keeps its own release paths, whose
    /// setters must still see the hover brush (<see cref="ClearInteractionStatesForUpdate"/>).
    /// </summary>
    internal static void ReleaseRemovedInteractionBrushes(UIElement uie)
    {
        if (uie is not FrameworkElement fe || InteractionTrackerOf(fe) is not { } tracker) return;
        if (tracker.BackgroundOverrideApplied && GetBackgroundProperty(fe) is not null)
            ApplyInteractionBrush(fe, "Background", stateBrush: null,
                ref tracker.NormalBackground, ref tracker.ActiveBackground, ref tracker.BackgroundOverrideApplied);
        if (tracker.BorderBrushOverrideApplied && GetBorderBrushProperty(fe) is { } border)
        {
            if (ReferenceEquals(fe.ReadLocalValue(border), tracker.ActiveBorderBrush))
                RestoreNormalBorderBrush(fe, border, tracker);
            tracker.ActiveBorderBrush = null;
            tracker.BorderBrushOverrideApplied = false;
            tracker.PreserveUpdatedBorderBrush = false;
        }
    }

    /// <summary>
    /// Removes InteractionStates at the end of an update that drops them. The foreground paths in
    /// the update release a state's foreground the layer declares, but on a shared flyout target the
    /// foreground can be declared on another layer (issue #1780) and still show the state's brush.
    /// <paramref name="restoreUnchangedForeground"/> says this is such a layer and nothing it declares
    /// for the foreground changed, so nothing in the update wrote over it: put the captured normal back.
    /// </summary>
    internal static void ClearInteractionStatesForUpdate(UIElement uie, bool restoreUnchangedForeground)
    {
        if (uie is FrameworkElement fe && restoreUnchangedForeground
            && InteractionTrackerOf(fe) is { ForegroundOverrideApplied: true } tracker
            && ForegroundModifier.GetProperty(fe) is not null)
            ApplyInteractionBrush(fe, "Foreground", stateBrush: null,
                ref tracker.NormalForeground, ref tracker.ActiveForeground, ref tracker.ForegroundOverrideApplied);
        ClearInteractionStates(uie);
    }

    // A theme-bound BorderBrush gets its binding back rather than the brush it resolved to; a
    // failed rebind (the key is gone) clears it so a later render retries.
    private static void RestoreNormalBorderBrush(FrameworkElement fe, DependencyProperty border, InteractionStateTracker tracker)
    {
        if (ThemeBindingApplier.TryRestoreThemeBinding(fe, "BorderBrush"))
            return;
        if (tracker.NormalBorderBrushHasLocalValue && !tracker.NormalBorderBrushThemeBound)
            fe.SetValue(border, tracker.NormalBorderBrush);
        else
            fe.ClearValue(border);
    }

    private static void OnInteractionPointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, InteractionState.PointerOver);
    }

    private static void OnInteractionPointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, InteractionState.Normal);
    }

    private static void OnInteractionPointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, InteractionState.Pressed);
    }

    private static void OnInteractionPointerReleased(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
        {
            // Released goes back to PointerOver (pointer is still over the element)
            TransitionToState(uie, tracker, InteractionState.PointerOver);
        }
    }

    private static void OnInteractionPointerCaptureLost(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, InteractionState.Normal);
    }

    private static void OnInteractionGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker
            && tracker.Config.Focused is not null)
            TransitionToState(uie, tracker, InteractionState.Focused);
    }

    private static void OnInteractionLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is UIElement uie && InteractionTrackerOf(uie) is { } tracker)
            TransitionToState(uie, tracker, InteractionState.Normal);
    }

    private static void TransitionToState(UIElement uie, InteractionStateTracker tracker, InteractionState newState)
    {
        if (tracker.CurrentState == newState) return;
        tracker.CurrentState = newState;

        var config = tracker.Config;
        tracker.ShownConfig = config;
        var curve = config.Curve ?? Curve.Ease(200, Easing.Standard);

        // Resolve effective state values (Pressed inherits from PointerOver)
        var values = GetStateValues(config, newState);

        var visual = AnimationHelper.GetElementVisual(uie);
        var compositor = visual.Compositor;

        // Normal returns the transforms to the values the element's modifiers wrote, not to
        // identity, so a hover-out does not discard them (#1613). The visual was taken above,
        // so a facade transform has already moved and been recorded.
        var rest = Reconciler.RestTransformOf(uie);

        // Compositor properties — animate via Visual. The state takes the opacity channel, so a
        // pending opacity restart must not replace it (#1669).
        Reconciler.CancelOpacityRestart(uie);
        var targetOpacity = values?.Opacity ?? 1.0f;
        var opacityAnim = AnimationHelper.CreateScalarTargetAnimation(compositor, targetOpacity, curve);
        visual.StartAnimation("Opacity", opacityAnim);

        if (values?.Scale.HasValue == true || values?.ScaleV.HasValue == true || newState == InteractionState.Normal)
        {
            var targetScale = values?.ScaleV ?? (values?.Scale is { } uniform ? new Vector3(uniform, uniform, 1f) : rest.Scale);
            var scaleAnim = AnimationHelper.CreateVector3TargetAnimation(compositor, targetScale, curve);
            visual.StartAnimation("Scale", scaleAnim);
        }

        // Translation only for a declared Translation channel (spec 066 §4.3): a state that moves it,
        // or Normal after something enabled it. Enabling it otherwise would make WinUI ignore a
        // facade Translation drag on the element (#1642).
        if (values?.Translation.HasValue == true
            || (newState == InteractionState.Normal && AnimationHelper.TranslationEnabled(uie)))
        {
            // Animate Translation, not Offset: on a XAML element's handoff visual, Offset is the
            // layout position, so animating it to zero pulls the element to its parent's origin.
            AnimationHelper.EnableTranslation(uie, visual);
            var targetTranslation = values?.Translation ?? rest.Translation;
            var translationAnim = AnimationHelper.CreateVector3TargetAnimation(compositor, targetTranslation, curve);
            visual.StartAnimation("Translation", translationAnim);
        }

        if (values?.Rotation.HasValue == true || newState == InteractionState.Normal)
        {
            var targetRotation = float.DegreesToRadians(values?.Rotation ?? rest.RotationDegrees);
            var rotationAnim = AnimationHelper.CreateScalarTargetAnimation(compositor, targetRotation, curve);
            visual.StartAnimation("RotationAngle", rotationAnim);
        }

        if (uie is FrameworkElement fe)
            ApplyInteractionBrushes(fe, tracker, values);
    }

    /// <summary>
    /// Brush properties — direct set. When a state ends, what the property held before the
    /// state wrote over it comes back: an explicit local brush or binding is restored, a
    /// property Reactor theme-binds gets its binding back, and a property with no local value
    /// is cleared, instead of a brush captured earlier that would pin the theme it had then.
    /// <paramref name="values"/> null is the Normal state.
    /// </summary>
    private static void ApplyInteractionBrushes(FrameworkElement fe, InteractionStateTracker tracker, InteractionStateValues? values,
        bool applyBackground = true, bool applyForeground = true, bool applyBorderBrush = true)
    {
        if (applyBackground)
            ApplyInteractionBrush(fe, "Background", values?.Background,
                ref tracker.NormalBackground, ref tracker.ActiveBackground, ref tracker.BackgroundOverrideApplied);
        if (applyForeground)
            ApplyInteractionBrush(fe, "Foreground", values?.Foreground,
                ref tracker.NormalForeground, ref tracker.ActiveForeground, ref tracker.ForegroundOverrideApplied);

        if (!applyBorderBrush || GetBorderBrushProperty(fe) is not { } borderProperty)
            return;
        if (values?.BorderBrush is { } borderBrush)
        {
            // A Flyout can keep the tracker alive after its target writes a new normal brush:
            // that brush is what leaving the state restores, so capture again.
            if (!tracker.BorderBrushOverrideApplied || (tracker.PreserveUpdatedBorderBrush
                && !ReferenceEquals(fe.ReadLocalValue(borderProperty), tracker.ActiveBorderBrush)))
            {
                // Capture the latest normal value before applying an override.
                tracker.NormalBorderBrush = (Brush?)fe.GetValue(borderProperty);
                tracker.NormalBorderBrushHasLocalValue = fe.ReadLocalValue(borderProperty) != DependencyProperty.UnsetValue;
                tracker.NormalBorderBrushThemeBound = ThemeBindingApplier.IsThemeBound(fe, "BorderBrush");
                tracker.BorderBrushOverrideApplied = true;
            }
            tracker.ActiveBorderBrush = borderBrush;
            fe.SetValue(borderProperty, borderBrush);
        }
        else if (tracker.BorderBrushOverrideApplied)
        {
            // A Flyout can keep the tracker alive after its target writes a new normal brush: that
            // brush stands. Otherwise the captured normal value (or the theme binding) comes back.
            bool restore = !tracker.PreserveUpdatedBorderBrush
                || ReferenceEquals(fe.ReadLocalValue(borderProperty), tracker.ActiveBorderBrush);
            if (restore)
                RestoreNormalBorderBrush(fe, borderProperty, tracker);
            tracker.ActiveBorderBrush = null;
            tracker.BorderBrushOverrideApplied = false;
            tracker.PreserveUpdatedBorderBrush = false;
        }
    }

    /// <summary>
    /// Writes an interaction state's <paramref name="stateBrush"/> over <paramref name="property"/>,
    /// or, once no state sets it, puts back what the property held when the state took it over:
    /// Reactor's theme binding, the captured local brush or binding, or no local value at all. A
    /// property no state touched, or one another writer replaced the state's brush on, is left
    /// alone, so a pointer transition never overwrites another writer.
    /// </summary>
    private static void ApplyInteractionBrush(
        FrameworkElement fe, string property, Brush? stateBrush,
        ref object? normalLocal, ref Brush? activeBrush, ref bool overrideApplied)
    {
        if (ThemeBindingApplier.GetThemeBindingProperty(fe, property) is not { } dp)
            return;
        if (stateBrush is not null)
        {
            // Capture on the first override, and again if another writer replaced the state's
            // brush while a state was active (a re-render setting a new .Background): that value
            // is what the element now carries, so it is what leaving the states puts back.
            if (!overrideApplied || !ReferenceEquals(fe.ReadLocalValue(dp), activeBrush))
            {
                // A theme binding reads back as the brush it resolved to, which would pin that
                // theme if restored: it is recorded as no local value and restored as a binding.
                // An app binding is kept as its Binding, read through the typed
                // GetBindingExpression: the raw local value does not reliably project as a
                // BindingExpression under NativeAOT, so testing it with `is` would lose it there.
                var local = fe.ReadLocalValue(dp);
                normalLocal = ThemeBindingApplier.IsThemeBound(fe, property) ? DependencyProperty.UnsetValue
                    : local is null or Brush || ReferenceEquals(local, DependencyProperty.UnsetValue)
                        ? local
                        : (object?)fe.GetBindingExpression(dp)?.ParentBinding ?? local;
                overrideApplied = true;
            }
            fe.SetValue(dp, stateBrush);
            activeBrush = stateBrush;
            return;
        }

        if (!overrideApplied)
            return;
        var normal = normalLocal;
        var active = activeBrush;
        normalLocal = null;
        activeBrush = null;
        overrideApplied = false;
        if (!ReferenceEquals(fe.ReadLocalValue(dp), active))
            return;
        if (ThemeBindingApplier.IsThemeBound(fe, property))
        {
            // A failed restore (the key is gone) releases the state's brush, so a later render
            // finds the property unset and retries the binding.
            if (!ThemeBindingApplier.TryRestoreThemeBinding(fe, property))
                fe.ClearValue(dp);
            return;
        }
        // A local brush (or local null) is written back, and a binding the state wrote over is set
        // again from its Binding, so it keeps following its source. No local value clears the
        // property to what styles supply.
        if (normal is null or Brush)
            fe.SetValue(dp, normal);
        else if (normal is Microsoft.UI.Xaml.Data.BindingBase binding)
            fe.SetBinding(dp, binding);
        else
            fe.ClearValue(dp);
    }

    private static InteractionStateValues? GetStateValues(InteractionStatesConfig? config, InteractionState state) => state switch
    {
        InteractionState.PointerOver => config?.PointerOver,
        InteractionState.Pressed when config is not null => MergePressed(config.PointerOver, config.Pressed),
        InteractionState.Focused => config?.Focused,
        _ => null,
    };

    private static InteractionStateValues? MergePressed(InteractionStateValues? pointerOver, InteractionStateValues? pressed)
    {
        if (pressed is null) return pointerOver;
        if (pointerOver is null) return pressed;

        // Pressed inherits unoverridden values from PointerOver
        return new InteractionStateValues(
            Opacity: pressed.Opacity ?? pointerOver.Opacity,
            Scale: pressed.Scale ?? pointerOver.Scale,
            ScaleV: pressed.ScaleV ?? pointerOver.ScaleV,
            Translation: pressed.Translation ?? pointerOver.Translation,
            Rotation: pressed.Rotation ?? pointerOver.Rotation,
            Background: pressed.Background ?? pointerOver.Background,
            Foreground: pressed.Foreground ?? pointerOver.Foreground,
            BorderBrush: pressed.BorderBrush ?? pointerOver.BorderBrush);
    }
}
