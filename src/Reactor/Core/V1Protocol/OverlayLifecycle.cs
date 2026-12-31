using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Xaml;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;

namespace Microsoft.UI.Reactor.Core.V1Protocol;

// Spec 047 §14 Phase 4 (§4.0.1) — V1-owned modal-lifecycle logic for the seven
// overlay / dialog elements (ContentDialog, Flyout, Popup, MenuBar, MenuFlyout,
// CommandBar, CommandBarFlyout).
//
// These controls are control-side-mounted (modal lifecycle), not
// parent-tree-mounted: the value returned to the engine is a placeholder
// (ContentDialog), a wrapper (Popup), or the Target's own control (the three
// flyouts), while the real overlay content lives in a side-owned slot
// (ContentDialog.Content / Flyout.Content / Popup.Child / menu Items /
// command bar Primary+SecondaryCommands).
//
// Ownership model (genuine port per §4.0.1): the orchestration lives HERE and
// is owned by the V1 layer. Both dispatch paths reach the same implementation:
//   • V1 ON  — the decorator handlers in Handlers/OverlayDecoratorHandlers.cs
//              call straight into these methods.
//   • V1 OFF — the legacy Reconciler.MountXxx/UpdateXxx members are now thin
//              delegators to these methods (transitional bridge).
// This makes the two paths byte-identical and lets §4.5 delete the legacy
// delegators + the V1-OFF switch arms without touching this logic.
//
// Unmount is intentionally NOT ported here: both paths return
// V1UnmountDisposition.ContinueDefaultTraversal so the engine's type-based
// unmount recursion runs identically V1 ON ≡ V1 OFF. Reworking overlay teardown
// (closing/detaching the side object) is deferred to §4.5 where it can change
// for the V1-only world without breaking the parity bar.
internal static class OverlayLifecycle
{
    // ── ContentDialog ───────────────────────────────────────────────────

    // Back-reference from the collapsed placeholder to the live WinUI dialog.
    // ContentDialog is side-mounted — dialog.Content is a Reactor subtree owned
    // by the dialog object, not a visual child of the placeholder — and unlike
    // Flyout (Reconciler.GetFlyoutOnControl) or Popup (wrapper.Children[0])
    // there is no slot to read the side object back from. Without this, update
    // and unmount cannot reach the dialog at all: open content never
    // re-renders, a declared IsOpen = false never closes it, and an unmounted
    // owner leaves the dialog on screen with its subtree leaked. Keyed weakly
    // by the placeholder, so entries die with it.
    //
    // A side table rather than a ReactorState slot, matching how every other
    // rare, feature-local native association is stored (DragDropDispatch._dndStates,
    // GestureDispatch._gestureStates, Reconciler.s_inlineUiExtentPins): ReactorState
    // is allocated for every native element in the tree, and its slots are all
    // Reactor abstractions rather than concrete WinUI control types. StackPanel
    // is poolable, so the placeholder can be recycled into an unrelated element
    // — ContentDialogHandler.Unmount takes the entry back out during the V1
    // unmount dispatch, which runs before the control reaches the pool.
    private sealed record LiveContentDialog(WinUI.ContentDialog Dialog, ContentDialogThemeBinding Theme, ContentDialogLifetime Lifetime);

    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, LiveContentDialog> s_liveDialogs = new();
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, ContentDialogLifetime> s_pendingDialogs = new();

    // Terminal disposal does not unmount the ordinary tree. Keep pending and live
    // dialogs reachable from their reconciler, including dialogs already closing.
    internal sealed class ContentDialogLifetime(Reconciler owner, FrameworkElement anchor)
    {
        internal RoutedEventHandler? LoadedHandler;
        internal WinUI.ContentDialog? Dialog;
        internal ContentDialogThemeBinding? Theme;
        internal bool Retired;

        internal void DetachLoaded()
        {
            if (LoadedHandler is not { } handler) return;
            anchor.Loaded -= handler;
            LoadedHandler = null;
            if (s_pendingDialogs.TryGetValue(anchor, out var pending) && ReferenceEquals(pending, this))
                s_pendingDialogs.Remove(anchor);
        }

        internal void StopTracking()
        {
            DetachLoaded();
            Theme?.Dispose();
            owner.ContentDialogLifetimes?.Remove(this);
        }

        internal void Retire()
        {
            Retired = true;
            StopTracking();
            if (s_liveDialogs.TryGetValue(anchor, out var live) && ReferenceEquals(live.Lifetime, this))
            {
                s_liveDialogs.Remove(anchor);
                Reconciler.ClearElementTag(anchor);
            }
            if (Dialog is not { } dialog) return;
            Reconciler.ClearElementTag(dialog);
            // Component cleanups still belong to DisposeCollectingPropagation's
            // batch. Do not unmount here and run them re-entrantly or twice.
            dialog.Content = null;
            dialog.Hide();
        }
    }

    public static UIElement MountContentDialog(Reconciler reconciler, ContentDialogElement cdEl, Action requestRerender)
    {
        var placeholder = new WinUI.StackPanel { Visibility = Visibility.Collapsed };
        Reconciler.SetElementTag(placeholder, cdEl);
        if (cdEl.IsOpen) ShowContentDialog(reconciler, cdEl, placeholder, requestRerender);
        return placeholder;
    }

    public static UIElement? UpdateContentDialog(Reconciler reconciler, ContentDialogElement o, ContentDialogElement n, FrameworkElement fe, Action requestRerender)
    {
        // Retag first so the Opened/Closed handlers — and the deferred Loaded
        // path — resolve this render's closures instead of the mount-time ones.
        Reconciler.SetElementTag(fe, n);

        if (n.IsOpen && !o.IsOpen)
        {
            ShowContentDialog(reconciler, n, fe, requestRerender);
            return null;
        }

        // No live dialog: never opened, still deferred waiting on XamlRoot, or
        // already dismissed. A rising edge above is the only way back.
        if (!s_liveDialogs.TryGetValue(fe, out var live)) return null;
        if (live.Lifetime.Retired || reconciler.IsDisposingContentDialogs) return null;
        var dialog = live.Dialog;

        if (!n.IsOpen)
        {
            // Falling edge — honor the declared IsOpen. Hide() drives ShowAsync's
            // continuation, which unmounts the content and dispatches OnClosed,
            // exactly as a user dismissal does (and matching Popup, whose
            // IsOpen = false likewise raises Closed).
            // Stop following as soon as closing starts, not only when ShowAsync
            // completes after the close transition. Intervening renders must not
            // re-sync a dialog that is already on its way out.
            live.Theme.Dispose();
            if (o.IsOpen) dialog.Hide();
            return null;
        }

        SyncContentDialogProps(dialog, n);
        TagDialogForDiagnostics(dialog, n);
        live.Theme.Apply(n);

        // Reconcile the side-mounted content in place so transient state inside
        // the dialog (focus, scroll, caret) survives the owner's re-renders.
        if (dialog.Content is UIElement existing && reconciler.CanUpdate(o.Content, n.Content))
        {
            var replacement = reconciler.UpdateHostedChild(o.Content, n.Content, existing, requestRerender);
            if (live.Lifetime.Retired || reconciler.IsDisposingContentDialogs)
            {
                if (replacement is not null) reconciler.UnmountChild(replacement);
                return null;
            }
            if (replacement is not null && !ReferenceEquals(dialog.Content, replacement))
                dialog.Content = replacement;
        }
        else
        {
            if (dialog.Content is UIElement stale) reconciler.UnmountChild(stale);
            if (live.Lifetime.Retired || reconciler.IsDisposingContentDialogs) return null;
            var mounted = reconciler.Mount(n.Content, requestRerender) as UIElement;
            if (live.Lifetime.Retired || reconciler.IsDisposingContentDialogs)
            {
                if (mounted is not null) reconciler.UnmountChild(mounted);
                return null;
            }
            dialog.Content = mounted;
        }

        if (live.Lifetime.Retired || reconciler.IsDisposingContentDialogs) return null;
        live.Theme.ApplySetters(n);
        return null;
    }

    private static void SyncContentDialogProps(WinUI.ContentDialog dialog, ContentDialogElement n)
    {
        if (dialog.Title as string != n.Title) dialog.Title = n.Title;
        if (dialog.PrimaryButtonText != n.PrimaryButtonText) dialog.PrimaryButtonText = n.PrimaryButtonText;
        if (dialog.DefaultButton != n.DefaultButton) dialog.DefaultButton = n.DefaultButton;
        if (dialog.IsPrimaryButtonEnabled != n.IsPrimaryButtonEnabled) dialog.IsPrimaryButtonEnabled = n.IsPrimaryButtonEnabled;
        if (dialog.IsSecondaryButtonEnabled != n.IsSecondaryButtonEnabled) dialog.IsSecondaryButtonEnabled = n.IsSecondaryButtonEnabled;
        // Optional labels converge on null: the element's null means "no such
        // button", so a render that drops one has to clear the text or the
        // button would be unremovable once shown. Normalizing to "" — WinUI's
        // own DP default, and what the mount path leaves behind when it skips
        // the write — keeps Update(o, n) landing exactly where Mount(n) would,
        // and keeps the comparison from thrashing null against "".
        var secondary = n.SecondaryButtonText ?? string.Empty;
        if (dialog.SecondaryButtonText != secondary) dialog.SecondaryButtonText = secondary;
        var close = n.CloseButtonText ?? string.Empty;
        if (dialog.CloseButtonText != close) dialog.CloseButtonText = close;
    }

    /// <summary>
    /// Hands the dialog currently showing for <paramref name="anchor"/> to the caller and
    /// drops the tracking entry, transferring ownership so the <c>ShowAsync</c> continuation's
    /// own cleanup becomes a no-op. Returns null when no dialog is showing for the placeholder.
    /// </summary>
    internal static WinUI.ContentDialog? TryTakeLiveContentDialog(FrameworkElement anchor)
    {
        if (s_pendingDialogs.TryGetValue(anchor, out var pending))
            pending.Retire();
        if (!s_liveDialogs.TryGetValue(anchor, out var live)) return null;
        s_liveDialogs.Remove(anchor);
        live.Theme.Dispose();
        live.Lifetime.Retired = true;
        return live.Dialog;
    }

    /// <summary>The dialog currently showing for <paramref name="anchor"/>, without taking it.</summary>
    internal static WinUI.ContentDialog? PeekLiveContentDialog(FrameworkElement anchor)
        => s_liveDialogs.TryGetValue(anchor, out var live) ? live.Dialog : null;

    private static void ShowContentDialog(Reconciler reconciler, ContentDialogElement cdEl, FrameworkElement anchor, Action requestRerender)
    {
        if (reconciler.IsDisposingContentDialogs) return;
        if (s_pendingDialogs.TryGetValue(anchor, out var pending))
            pending.Retire();
        var lifetime = new ContentDialogLifetime(reconciler, anchor);
        (reconciler.ContentDialogLifetimes ??= []).Add(lifetime);
        // Source XamlRoot from the placeholder so the dialog routes to the
        // window that owns the anchor. If the anchor isn't attached yet
        // (mount-time IsOpen=true) defer via Loaded — falling back to
        // PrimaryWindow here would misroute the dialog when the anchor lives
        // in a secondary window.
        if (anchor.XamlRoot is null)
        {
            void OnLoaded(object sender, RoutedEventArgs _)
            {
                lifetime.DetachLoaded();
                // Re-read the current element from the anchor's Tag in case
                // IsOpen was toggled back to false (or the element was
                // replaced) before Loaded fired.
                //
                // The second term is defensive: a dialog may already be showing
                // for this placeholder by the time this fires. A rising edge that
                // lands once the anchor has picked up a XamlRoot takes the direct
                // path below while this handler is still pending, and one that
                // lands before then arms a second deferred open — either way two
                // shows would race for a placeholder that tracks exactly one
                // dialog. The loser's ShowAsync throws (WinUI permits one dialog
                // per XamlRoot) out of an async void, after it has already
                // overwritten the tracking entry and stranded the winner's content
                // subtree. Whoever published first owns the placeholder:
                // ShowContentDialogCore publishes before its first await, so this
                // sees the winner even within one dispatcher tick.
                var tag = Reconciler.GetElementTag(anchor);
                var alreadyShowing = s_liveDialogs.TryGetValue(anchor, out var live) && live is not null;
                if (lifetime.Retired || reconciler.IsDisposingContentDialogs
                    || !ShouldStartDeferredDialog(tag, alreadyShowing))
                {
                    lifetime.StopTracking();
                    return;
                }
                var deferredRoot = anchor.XamlRoot
                    ?? ReactorApp.PrimaryWindow?.NativeWindow.Content?.XamlRoot;
                ShowContentDialogCore(reconciler, (ContentDialogElement)tag!, anchor, deferredRoot, requestRerender, lifetime);
            }
            lifetime.LoadedHandler = OnLoaded;
            s_pendingDialogs.Add(anchor, lifetime);
            anchor.Loaded += OnLoaded;
            return;
        }
        ShowContentDialogCore(reconciler, cdEl, anchor, anchor.XamlRoot, requestRerender, lifetime);
    }

    /// <summary>
    /// Whether a deferred <c>Loaded</c> open should still start a dialog.
    /// </summary>
    /// <param name="tag">
    /// The anchor's element tag, re-read at <c>Loaded</c> time. Between arming the
    /// deferral and this callback the element can be re-rendered with
    /// <c>IsOpen=false</c>, replaced by a different element, or unmounted (which
    /// clears the tag), so a stale request must not pop a dialog.
    /// </param>
    /// <param name="alreadyShowing">
    /// Whether the anchor already tracks a live dialog. A placeholder tracks exactly
    /// one, so a second show would throw out of an <c>async void</c> and strand the
    /// first dialog's content subtree.
    /// </param>
    /// <remarks>
    /// The ContentDialog counterpart to <see cref="IsStillRequestingOpen"/>, split out
    /// so the decision is unit-testable without a live WinUI tree.
    /// </remarks>
    internal static bool ShouldStartDeferredDialog(Element? tag, bool alreadyShowing)
        => !alreadyShowing && tag is ContentDialogElement { IsOpen: true };

    /// <summary>
    /// Points the live <see cref="WinUI.ContentDialog"/> back at its element so an inspector
    /// that picks the dialog's chrome (title, primary/secondary/close buttons) can attribute
    /// it to the <c>ContentDialog(...)</c> call site: it walks up to the dialog and reads
    /// <see cref="Reconciler.GetElementTag(UIElement)"/> /
    /// <see cref="Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.GetSource"/>.
    ///
    /// <para>The placeholder already carries the tag, but it is collapsed and lives in the
    /// owner's tree, while the dialog is shown in its own popup root, so no ancestor walk
    /// from a dialog button can reach it. Tagging the dialog is the only bridge.</para>
    ///
    /// <para>Nothing in Reactor reads this tag back (callbacks resolve through the
    /// placeholder), so it is only written when there is something to attribute — see
    /// <see cref="ShouldTagDialog"/> — and production pays nothing.</para>
    /// </summary>
    private static void TagDialogForDiagnostics(WinUI.ContentDialog dialog, ContentDialogElement element)
        // Passing null when tagging is off retires a tag an earlier render wrote (the flag
        // was flipped off while the dialog stayed open), and is a no-op on an untagged dialog.
        => Reconciler.SetElementTag(dialog, ShouldTagDialog(element) ? element : null);

    /// <summary>
    /// Tag when the element carries a call site (it was stamped, or hand-stamped) or when
    /// source mapping is on (so an inspector can still read the element record).
    /// </summary>
    internal static bool ShouldTagDialog(ContentDialogElement element)
        => element.CallSite is not null || Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled;

    /// <summary>
    /// True when <paramref name="control"/>'s tag only attributes it to its element: a side-mounted
    /// <c>ContentDialog</c> tagged for source attribution. The element's modifiers were applied to
    /// the collapsed placeholder, not to the dialog, so diagnostics must not read them as the
    /// dialog's own. The one exception is <c>RequestedTheme</c>, which
    /// <see cref="ContentDialogThemeBinding"/> also forwards to the dialog; the dialog's theme may
    /// instead come from its owner or a <c>.Set</c> callback, so it is deliberately not reported
    /// as an applied property either.
    /// </summary>
    internal static bool IsAttributionOnlyTag(UIElement control, Element tag)
        => control is WinUI.ContentDialog && tag is ContentDialogElement;

    private static async void ShowContentDialogCore(Reconciler reconciler, ContentDialogElement cdEl, FrameworkElement anchor, XamlRoot? xamlRoot, Action requestRerender, ContentDialogLifetime lifetime)
    {
        var dialog = new WinUI.ContentDialog
        {
            Title = cdEl.Title, PrimaryButtonText = cdEl.PrimaryButtonText,
            DefaultButton = cdEl.DefaultButton,
            IsPrimaryButtonEnabled = cdEl.IsPrimaryButtonEnabled,
            IsSecondaryButtonEnabled = cdEl.IsSecondaryButtonEnabled,
        };
        // Resolve the style before the first template realization so WinUI's
        // entrance animation survives ShowAsync (microsoft-ui-xaml#8476).
        // Keep app-level implicit styles, including those in merged dictionaries.
        // Caller setters still run last and may supply their own style.
        var appResources = Application.Current.Resources;
        if (appResources.TryGetValue(typeof(WinUI.ContentDialog), out var implicitValue)
            && implicitValue is Style implicitStyle)
            dialog.Style = implicitStyle;
        else if (appResources.TryGetValue("DefaultContentDialogStyle", out var defaultStyle)
            && defaultStyle is Style style)
            dialog.Style = style;
        if (cdEl.SecondaryButtonText is not null) dialog.SecondaryButtonText = cdEl.SecondaryButtonText;
        if (cdEl.CloseButtonText is not null) dialog.CloseButtonText = cdEl.CloseButtonText;
        if (xamlRoot is not null) dialog.XamlRoot = xamlRoot;
        TagDialogForDiagnostics(dialog, cdEl);
        // Resolve callbacks through the anchor's live Tag the way Flyout/Popup do,
        // rather than capturing the mount-time element: the dialog re-renders
        // while open so those closures go stale, and clearing the tag is how
        // unmount teardown suppresses an OnClosed it did not mean to raise.
        void OnOpened(object? _, object? __)
        {
            // Hide before Opened need not cancel a queued native ShowAsync.
            if (lifetime.Retired || reconciler.IsDisposingContentDialogs)
                dialog.Hide();
            else
                (Reconciler.GetElementTag(anchor) as ContentDialogElement)?.OnOpened?.Invoke();
        }
        var theme = new ContentDialogThemeBinding(anchor, dialog);
        lifetime.Dialog = dialog;
        lifetime.Theme = theme;
        var liveDialog = new LiveContentDialog(dialog, theme, lifetime);
        // Publish before showing so the very next render can reach the dialog.
        s_liveDialogs.AddOrUpdate(anchor, liveDialog);
        reconciler.NoteOverlayContent(anchor, Reconciler.OverlaySlots.Dialog);
        // The visible dialog describes the element too, not only its collapsed placeholder: an
        // out-of-process inspector sees the dialog. A deferred (Loaded) open finds the
        // placeholder already published; a mount-time open is covered by the reconciler, which
        // mirrors the placeholder's value onto the live dialog when it publishes it.
        if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
            && Diagnostics.ReactorSourcePublisher.IsEnabled
            && anchor.GetValue(Diagnostics.ReactorDiagnostics.SourceProperty) is string published)
            dialog.SetValue(Diagnostics.ReactorDiagnostics.SourceProperty, published);
        // True when this call still owns the placeholder's tracking entry at
        // close time. False once unmount teardown has taken it, or once a
        // re-open has installed a newer dialog over it.
        bool ownsClose;
        WinUI.ContentDialogResult winUiResult;
        dialog.Opened += OnOpened;
        try
        {
            theme.Apply(cdEl);
            dialog.Content = reconciler.MountDialogContent(
                anchor, cdEl.Content, requestRerender, dialog.RequestedTheme, lifetime);
            // ApplySetters last so caller .Set(...) wins (including theme/XamlRoot).
            theme.ApplySetters(cdEl);
            if (lifetime.Retired)
            {
                dialog.Content = null;
                return;
            }
            winUiResult = await dialog.ShowAsync();
        }
        finally
        {
            dialog.Opened -= OnOpened;
            // In a finally so it also runs when ShowAsync throws — WinUI rejects
            // a second dialog on the same XamlRoot — which would otherwise strand
            // the tracking entry and leak the content subtree mounted above.
            lifetime.StopTracking();
            ownsClose = s_liveDialogs.TryGetValue(anchor, out var tracked) && ReferenceEquals(tracked, liveDialog);
            if (ownsClose) s_liveDialogs.Remove(anchor);
            // A caller can keep the dialog through .Set(...); a closed dialog must not keep
            // resolving to (and keeping alive) its element, nor keep the published
            // ReactorSource that Native AOT's GetSource falls back to. No-op when untagged.
            Reconciler.ClearElementTag(dialog);
            // Unmount the content: it was mounted at open time and nothing else
            // tears it down, so every open/close cycle would otherwise leak its
            // component cleanups. Already null when teardown took ownership.
            if (dialog.Content is UIElement content)
            {
                dialog.Content = null;
                reconciler.UnmountChild(content);
            }
        }

        // Closed by the user or by a declared IsOpen = false. Resolved through
        // the anchor's live tag so the latest render's closure wins. Gated on
        // ownership: teardown must not raise a close it deliberately suppressed,
        // and a dialog that a re-open replaced must not fire its close against
        // the element now driving the newer dialog.
        if (ownsClose)
            (Reconciler.GetElementTag(anchor) as ContentDialogElement)?.OnClosed?.Invoke(winUiResult);
    }

    // ── Flyout ──────────────────────────────────────────────────────────

    // A retained native flyout must not keep its old target or callbacks alive.
    private static DependencyProperty? s_flyoutOwnerProperty;
    private static DependencyProperty FlyoutOwnerProperty => s_flyoutOwnerProperty ??=
        DependencyProperty.RegisterAttached("FlyoutOwner", typeof(object), typeof(OverlayLifecycle), new PropertyMetadata(null));

    private static FrameworkElement? FlyoutTarget(WinPrim.FlyoutBase? flyout) =>
        s_flyoutOwnerProperty is { } property && flyout?.GetValue(property) is WeakReference<FrameworkElement> reference
        && reference.TryGetTarget(out var target) ? target : null;

    /// <summary>
    /// The flyout a decorator (<c>Flyout</c>, <c>MenuFlyout</c>, <c>CommandBarFlyout</c>) installed on
    /// <paramref name="target"/>: the one in its slot or waiting for it, or the one a <c>.WithFlyout(...)</c> over the
    /// decorator displaced there and hands back when it goes away.
    /// </summary>
    internal static WinPrim.FlyoutBase? DecoratorFlyout(Reconciler reconciler, FrameworkElement target)
    {
        if (s_flyoutOwnerProperty is null) return null;
        if (reconciler.SeatedFlyout(target) is { } flyout && ReferenceEquals(FlyoutTarget(flyout), target)) return flyout;
        return Reconciler.TryGetReactorState(target, out var state) && state.ModifierDisplacedFlyout is { } displaced
            && ReferenceEquals(FlyoutTarget(displaced), target) ? displaced : null;
    }

    /// <summary>Clears the installed flyout's owner when its target releases its identity.</summary>
    internal static void ForgetFlyoutOwner(FrameworkElement target)
    {
        if (s_flyoutOwnerProperty is { } property && Reconciler.GetFlyoutOnControl(target) is { } flyout)
            flyout.ClearValue(property);
    }

    // A fresh target takes over a descendant's flyout, including one mounted through Memo.
    // On an existing target only the outermost update may patch the installed flyout.
    private static bool PrepareFlyout(Reconciler reconciler, FrameworkElement target,
        Element? oldElement, out WinPrim.FlyoutBase? existing)
    {
        existing = null;
        if (oldElement is not null && (!Reconciler.TryGetReactorState(target, out var state)
            || state.ActiveFlyoutUpdates != 1)) return false;

        existing = DecoratorFlyout(reconciler, target);
        if (existing is null) return true;
        if (oldElement is not null) return true;

        ReleaseFlyout(reconciler, target, existing);
        if (DiagnosticLog.IsWarningEnabled)
            DiagnosticLog.Warning(LogCategory.Reactor, "Flyout.NestedTarget",
                "Nested flyout decorators share a target; only the outermost flyout is attached.");
        existing = null;
        return true;
    }

    private static void InstallFlyout(Reconciler reconciler, FrameworkElement target, WinPrim.FlyoutBase flyout)
    {
        flyout.SetValue(FlyoutOwnerProperty, new WeakReference<FrameworkElement>(target));
        if (flyout is WinUI.Flyout contentFlyout)
        {
            contentFlyout.Opened += static (sender, _) => LiveFlyoutElement(sender)?.OnOpened?.Invoke();
            contentFlyout.Closed += static (sender, _) => LiveFlyoutElement(sender)?.OnClosed?.Invoke();
        }
        // A button's own flyout never gets the slot back from a decorator.
        reconciler.DropButtonFlyout(target);
        reconciler.SeatFlyout(target, flyout);
        if (flyout is WinUI.Flyout) reconciler.NoteOverlayContent(target, Reconciler.OverlaySlots.DecoratorFlyout);
    }

    /// <summary>Unmounts the native flyout attached to this decorator's target.</summary>
    internal static void ReleaseFlyout(Reconciler reconciler, FrameworkElement target, Element? element)
    {
        if (element is not null && ReferenceEquals(element, Reconciler.GetMountedElement(target))
            && DecoratorFlyout(reconciler, target) is { } flyout)
            ReleaseFlyout(reconciler, target, flyout);
    }

    private static void ReleaseFlyout(Reconciler reconciler, FrameworkElement target, WinPrim.FlyoutBase flyout)
    {
        if (Reconciler.TryGetReactorState(target, out var retainedState)
            && ReferenceEquals(retainedState.CommandBarFlyoutCommands?.Flyout, flyout))
            retainedState.CommandBarFlyoutCommands = null;
        flyout.ClearValue(FlyoutOwnerProperty);
        // Left open, it would stay on screen after its target is gone.
        if (flyout.IsOpen) flyout.Hide();
        if (flyout is WinUI.Flyout contentFlyout)
        {
            reconciler.UnmountFlyoutContent(contentFlyout);
            if (contentFlyout.OverlayInputPassThroughElement is UIElement passThrough) reconciler.UnmountChild(passThrough);
            contentFlyout.OverlayInputPassThroughElement = null;
        }
        if (ReferenceEquals(Reconciler.GetFlyoutOnControl(target), flyout))
            Reconciler.ClearFlyoutOnControl(target);
        else if (ReferenceEquals(reconciler.SeatedFlyout(target), flyout))
            reconciler.SeatFlyout(target, null);
        else if (Reconciler.TryGetReactorState(target, out var state) && ReferenceEquals(state.ModifierDisplacedFlyout, flyout))
            state.ModifierDisplacedFlyout = null;
    }

    private static FlyoutElement? LiveFlyoutElement(object? sender) =>
        sender is WinUI.Flyout flyout && FlyoutTarget(flyout) is { } target
        && ReferenceEquals(Reconciler.GetFlyoutOnControl(target), flyout)
            ? Reconciler.GetMountedElement(target) as FlyoutElement : null;

    public static UIElement? MountFlyout(Reconciler reconciler, FlyoutElement flyEl, Action requestRerender)
    {
        var target = reconciler.MountSharedTarget(flyEl.Target, requestRerender);
        if (target is FrameworkElement targetFe)
        {
            PrepareFlyout(reconciler, targetFe, null, out _);
            var flyoutContent = reconciler.Mount(flyEl.FlyoutContent, requestRerender);
            var flyout = new WinUI.Flyout
            {
                Content = flyoutContent,
                ShowMode = flyEl.ShowMode,
                AreOpenCloseAnimationsEnabled = flyEl.AreOpenCloseAnimationsEnabled,
            };
            FlyoutPlacement.Apply(flyout, flyEl.Placement);
            if (flyEl.OverlayInputPassThroughElement is not null
                && reconciler.Mount(flyEl.OverlayInputPassThroughElement, requestRerender) is DependencyObject pt)
                flyout.OverlayInputPassThroughElement = pt;
            Reconciler.SetDecoratorElementTag(targetFe, flyEl);
            // SetFlyoutOnControl wires .Flyout on Button/SplitButton targets so
            // clicking opens the flyout natively; non-button targets fall back
            // to SetAttachedFlyout metadata (opened only by an explicit show).
            InstallFlyout(reconciler, targetFe, flyout);
            Reconciler.ApplySetters(flyEl.Setters, flyout);
            if (flyEl.IsOpen) ShowFlyoutWhenReady(targetFe, flyout, IsFlyoutStillRequestingOpen);
        }
        return target;
    }

    public static UIElement? UpdateFlyoutElement(Reconciler reconciler, FlyoutElement o, FlyoutElement n, UIElement targetControl, Action requestRerender)
    {
        UIElement? updated = targetControl;
        if (reconciler.CanUpdate(o.Target, n.Target))
        {
            var replacement = reconciler.UpdateSharedTarget(o.Target, n.Target, targetControl, requestRerender);
            if (replacement is not null) updated = replacement;
            // Markdown selection reconciles a different native child, whose shallow skip
            // cannot consume this target's pending release. Finish it before Flyout setters.
            else reconciler.ReleaseDeferredFlyoutForeground(targetControl);
        }
        else
        {
            reconciler.UnmountChild(targetControl);
            updated = reconciler.MountSharedTarget(n.Target, requestRerender);
        }

        if (updated is FrameworkElement targetFe)
        {
            if (!PrepareFlyout(reconciler, targetFe, updated == targetControl ? o : null, out var existingFlyout))
                return updated == targetControl ? null : updated;
            Reconciler.SetDecoratorElementTag(targetFe, n);

            if (existingFlyout is WinUI.Flyout flyout)
            {
                if (flyout.Content is UIElement existingContent && reconciler.CanUpdate(o.FlyoutContent, n.FlyoutContent))
                {
                    var contentRepl = reconciler.UpdateHostedChild(o.FlyoutContent, n.FlyoutContent, existingContent, requestRerender);
                    if (contentRepl is not null) flyout.Content = contentRepl;
                }
                else
                {
                    if (flyout.Content is UIElement stale) reconciler.UnmountChild(stale);
                    flyout.Content = reconciler.Mount(n.FlyoutContent, requestRerender);
                }
                FlyoutPlacement.Apply(flyout, n.Placement);
                if (flyout.ShowMode != n.ShowMode) flyout.ShowMode = n.ShowMode;
                if (flyout.AreOpenCloseAnimationsEnabled != n.AreOpenCloseAnimationsEnabled)
                    flyout.AreOpenCloseAnimationsEnabled = n.AreOpenCloseAnimationsEnabled;
                Reconciler.ApplySetters(n.Setters, flyout);
            }
            else
            {
                // No existing flyout or type mismatch — create fresh.
                var flyoutContent = reconciler.Mount(n.FlyoutContent, requestRerender);
                var newFlyout = new WinUI.Flyout
                {
                    Content = flyoutContent,
                    ShowMode = n.ShowMode,
                    AreOpenCloseAnimationsEnabled = n.AreOpenCloseAnimationsEnabled,
                };
                FlyoutPlacement.Apply(newFlyout, n.Placement);
                InstallFlyout(reconciler, targetFe, newFlyout);
                Reconciler.ApplySetters(n.Setters, newFlyout);
            }
            // Open through the installed flyout itself (ShowAt), never ShowAttachedFlyout:
            // a Button/SplitButton target holds its flyout in the control's own Flyout
            // slot, and ShowAttachedFlyout on such a target throws ArgumentException
            // ("ShowAttached was called on an element without an attached FlyoutBase"),
            // which tore the whole tree down into a render-error screen.
            if (n.IsOpen && !o.IsOpen && reconciler.SeatedFlyout(targetFe) is { } installed)
                ShowFlyoutWhenReady(targetFe, installed, IsFlyoutStillRequestingOpen);
        }
        return updated == targetControl ? null : updated;
    }

    // ── MenuBar ─────────────────────────────────────────────────────────

    public static WinUI.MenuBar MountMenuBar(Reconciler reconciler, MenuBarElement mbEl)
    {
        var menuBar = new WinUI.MenuBar();
        foreach (var menuItem in mbEl.Items)
        {
            var mbi = new WinUI.MenuBarItem { Title = menuItem.Title };
            foreach (var flyoutItem in menuItem.Items) mbi.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(flyoutItem, reconciler));
            menuBar.Items.Add(mbi);
        }
        Reconciler.ApplySetters(mbEl.Setters, menuBar);
        return menuBar;
    }

    public static UIElement? UpdateMenuBar(Reconciler reconciler, MenuBarElement o, MenuBarElement n, WinUI.MenuBar mb)
    {
        int oldCount = o.Items.Length;
        int newCount = n.Items.Length;
        int shared = global::System.Math.Min(oldCount, newCount);

        // Patch shared top-level menus
        for (int i = 0; i < shared; i++)
        {
            var mbi = (WinUI.MenuBarItem)mb.Items[i];
            if (o.Items[i].Title != n.Items[i].Title)
                mbi.Title = n.Items[i].Title;
            MenuCommandFactory.UpdateMenuFlyoutItems(mbi.Items, o.Items[i].Items, n.Items[i].Items, reconciler);
        }

        // Remove excess top-level menus
        for (int i = oldCount - 1; i >= shared; i--)
            mb.Items.RemoveAt(i);

        // Add new top-level menus
        for (int i = shared; i < newCount; i++)
        {
            var mbi = new WinUI.MenuBarItem { Title = n.Items[i].Title };
            foreach (var item in n.Items[i].Items)
                mbi.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item, reconciler));
            mb.Items.Add(mbi);
        }

        Reconciler.ApplySetters(n.Setters, mb);
        return null;
    }

    // ── CommandBar ──────────────────────────────────────────────────────

    public static WinUI.CommandBar MountCommandBar(Reconciler reconciler, CommandBarElement cmdEl, Action requestRerender)
    {
        var commandBar = new WinUI.CommandBar
        {
            DefaultLabelPosition = cmdEl.DefaultLabelPosition,
            IsOpen = cmdEl.IsOpen,
        };
        if (cmdEl.Content is not null) commandBar.Content = reconciler.Mount(cmdEl.Content, requestRerender);
        if (cmdEl.PrimaryCommands is not null)
            foreach (var cmd in cmdEl.PrimaryCommands) commandBar.PrimaryCommands.Add(MenuCommandFactory.CreateAppBarItem(cmd, reconciler));
        if (cmdEl.SecondaryCommands is not null)
            foreach (var cmd in cmdEl.SecondaryCommands) commandBar.SecondaryCommands.Add(MenuCommandFactory.CreateAppBarItem(cmd, reconciler));
        Reconciler.SetElementTag(commandBar, cmdEl);
        Reconciler.ApplySetters(cmdEl.Setters, commandBar);
        return commandBar;
    }

    public static UIElement? UpdateCommandBar(Reconciler reconciler, CommandBarElement o, CommandBarElement n, WinUI.CommandBar cb, Action requestRerender)
    {
        cb.DefaultLabelPosition = n.DefaultLabelPosition;
        cb.IsOpen = n.IsOpen;

        // Update primary commands in-place
        MenuCommandFactory.UpdateAppBarItems(cb.PrimaryCommands, n.PrimaryCommands, reconciler);
        MenuCommandFactory.UpdateAppBarItems(cb.SecondaryCommands, n.SecondaryCommands, reconciler);

        reconciler.ReconcileChild(o.Content, n.Content, cb,
            static bar => bar.Content as UIElement,
            static (bar, content) => bar.Content = content,
            requestRerender);

        Reconciler.SetElementTag(cb, n);
        Reconciler.ApplySetters(n.Setters, cb);
        return null;
    }

    // ── MenuFlyout ──────────────────────────────────────────────────────

    public static UIElement? MountMenuFlyout(Reconciler reconciler, MenuFlyoutElement mfEl, Action requestRerender)
    {
        var target = reconciler.MountSharedTarget(mfEl.Target, requestRerender);
        if (target is FrameworkElement targetFe)
        {
            PrepareFlyout(reconciler, targetFe, null, out _);
            var menuFlyout = new WinUI.MenuFlyout();
            foreach (var item in mfEl.Items) menuFlyout.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item, reconciler));
            Reconciler.SetDecoratorElementTag(targetFe, mfEl);
            // Use SetFlyoutOnControl so clicking a Button/SplitButton target opens
            // the flyout via .Flyout; non-button targets fall back to attached-flyout
            // metadata (still requires explicit ShowAttachedFlyout to open).
            InstallFlyout(reconciler, targetFe, menuFlyout);
            Reconciler.ApplySetters(mfEl.Setters, menuFlyout);
        }
        return target;
    }

    public static UIElement? UpdateMenuFlyout(Reconciler reconciler, MenuFlyoutElement o, MenuFlyoutElement n, UIElement targetControl, Action requestRerender)
    {
        UIElement? updated = targetControl;
        if (reconciler.CanUpdate(o.Target, n.Target))
        {
            var replacement = reconciler.UpdateSharedTarget(o.Target, n.Target, targetControl, requestRerender);
            if (replacement is not null) updated = replacement;
            else reconciler.ReleaseDeferredFlyoutForeground(targetControl);
        }
        else
        {
            reconciler.UnmountChild(targetControl);
            updated = reconciler.MountSharedTarget(n.Target, requestRerender);
        }

        if (updated is FrameworkElement targetFe)
        {
            if (!PrepareFlyout(reconciler, targetFe, updated == targetControl ? o : null, out var existingFlyout))
                return updated == targetControl ? null : updated;
            Reconciler.SetDecoratorElementTag(targetFe, n);
            if (existingFlyout is WinUI.MenuFlyout mf)
            {
                MenuCommandFactory.UpdateMenuFlyoutItems(mf.Items, o.Items, n.Items, reconciler);
                Reconciler.ApplySetters(n.Setters, mf);
            }
            else
            {
                // Flyout type changed or was missing — create fresh.
                var menuFlyout = new WinUI.MenuFlyout();
                foreach (var item in n.Items) menuFlyout.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item, reconciler));
                InstallFlyout(reconciler, targetFe, menuFlyout);
                Reconciler.ApplySetters(n.Setters, menuFlyout);
            }
        }
        return updated == targetControl ? null : updated;
    }

    // ── Popup ───────────────────────────────────────────────────────────

    public static UIElement MountPopup(Reconciler reconciler, PopupElement popup, Action requestRerender)
    {
        // Popup is not a UIElement child, so we wrap it in a StackPanel
        var wrapper = new WinUI.StackPanel();
        var p = new WinPrim.Popup
        {
            IsLightDismissEnabled = popup.IsLightDismissEnabled,
            HorizontalOffset = popup.HorizontalOffset,
            VerticalOffset = popup.VerticalOffset,
        };
        var child = reconciler.Mount(popup.Child, requestRerender);
        p.Child = child as UIElement;
        Reconciler.SetElementTag(wrapper, popup);
        p.Opened += (s, _) => (Reconciler.GetElementTag(wrapper) as PopupElement)?.OnOpened?.Invoke();
        p.Closed += (s, _) => (Reconciler.GetElementTag(wrapper) as PopupElement)?.OnClosed?.Invoke();
        Reconciler.ApplySetters(popup.Setters, p);
        wrapper.Children.Add(p);
        reconciler.NoteOverlayContent(wrapper, Reconciler.OverlaySlots.Popup);
        if (popup.IsOpen) OpenPopupWhenReady(wrapper, p);
        return wrapper;
    }

    public static UIElement? UpdatePopup(Reconciler reconciler, PopupElement o, PopupElement n, WinUI.StackPanel wrapper, Action requestRerender)
    {
        // The popup itself is the wrapper's first child. Update its scalar
        // props and reconcile the hosted Child in place so transient popup
        // state (focus, scroll) survives parent re-renders.
        if (wrapper.Children.Count == 0 || wrapper.Children[0] is not WinPrim.Popup popup)
            return reconciler.Mount(n, requestRerender);

        // Retag first so Closed/Opened handlers that resolve callbacks via the
        // wrapper's Tag see the new element's closures.
        Reconciler.SetElementTag(wrapper, n);

        if (popup.IsOpen != n.IsOpen)
        {
            if (n.IsOpen) OpenPopupWhenReady(wrapper, popup);
            else popup.IsOpen = false;
        }
        if (popup.IsLightDismissEnabled != n.IsLightDismissEnabled) popup.IsLightDismissEnabled = n.IsLightDismissEnabled;
        if (popup.HorizontalOffset != n.HorizontalOffset) popup.HorizontalOffset = n.HorizontalOffset;
        if (popup.VerticalOffset != n.VerticalOffset) popup.VerticalOffset = n.VerticalOffset;

        if (popup.Child is UIElement existing && reconciler.CanUpdate(o.Child, n.Child))
        {
            var replacement = reconciler.UpdateHostedChild(o.Child, n.Child, existing, requestRerender);
            if (replacement is not null && !ReferenceEquals(popup.Child, replacement))
                popup.Child = replacement;
        }
        else
        {
            if (popup.Child is UIElement stale) reconciler.UnmountChild(stale);
            popup.Child = reconciler.Mount(n.Child, requestRerender) as UIElement;
        }

        Reconciler.ApplySetters(n.Setters, popup);
        return null;
    }

    private static readonly RoutedEventHandler s_openPopupOnLoaded = OpenPopupOnLoaded;

    /// <summary>
    /// Opens <paramref name="popup"/>, deferring to its wrapper's next <c>Loaded</c> when the
    /// wrapper isn't in a window yet: WinUI throws "XamlRoot must be explicitly set for
    /// unparented popup" for a popup with a child that opens before then.
    /// </summary>
    private static void OpenPopupWhenReady(WinUI.StackPanel wrapper, WinPrim.Popup popup)
    {
        if (wrapper.IsLoaded)
        {
            popup.IsOpen = true;
            return;
        }

        // Every render before the wrapper loads comes through here, so keep a single subscription.
        CancelPendingPopupOpen(wrapper);
        wrapper.Loaded += s_openPopupOnLoaded;
    }

    /// <summary>Drops an open that is still waiting for <paramref name="wrapper"/> to load.</summary>
    internal static void CancelPendingPopupOpen(WinUI.StackPanel wrapper) => wrapper.Loaded -= s_openPopupOnLoaded;

    private static void OpenPopupOnLoaded(object sender, RoutedEventArgs e)
    {
        var wrapper = (WinUI.StackPanel)sender;
        CancelPendingPopupOpen(wrapper);
        // A render since then may have closed it.
        if (Reconciler.GetElementTag(wrapper) is PopupElement { IsOpen: true }
            && wrapper.Children is [WinPrim.Popup popup, ..])
            popup.IsOpen = true;
    }

    // ── CommandBarFlyout ────────────────────────────────────────────────

    internal sealed class CommandBarFlyoutCommands(WinUI.CommandBarFlyout flyout, int capacity)
    {
        internal WinUI.CommandBarFlyout Flyout { get; } = flyout;
        internal List<WinUI.ICommandBarElement> Items { get; } = new(capacity);
    }

    private static void PopulateCommandBarFlyout(Reconciler reconciler, FrameworkElement target,
        WinUI.CommandBarFlyout flyout, CommandBarFlyoutElement element)
    {
        // Publish an empty replacement first, then retain each command before handing it to
        // the native collection. Replacing the snapshot also drops old commands and callbacks.
        var retained = new CommandBarFlyoutCommands(flyout,
            (element.PrimaryCommands?.Length ?? 0) + (element.SecondaryCommands?.Length ?? 0));
        Reconciler.GetOrCreateReactorState(target).CommandBarFlyoutCommands = retained;
        flyout.PrimaryCommands.Clear();
        flyout.SecondaryCommands.Clear();
        if (element.PrimaryCommands is not null)
            foreach (var command in element.PrimaryCommands)
            {
                var control = MenuCommandFactory.CreateAppBarItem(command, reconciler);
                retained.Items.Add(control);
                flyout.PrimaryCommands.Add(control);
            }
        if (element.SecondaryCommands is not null)
            foreach (var command in element.SecondaryCommands)
            {
                var control = MenuCommandFactory.CreateAppBarItem(command, reconciler);
                retained.Items.Add(control);
                flyout.SecondaryCommands.Add(control);
            }
    }

    public static UIElement? MountCommandBarFlyout(Reconciler reconciler, CommandBarFlyoutElement cbf, Action requestRerender)
    {
        var target = reconciler.MountSharedTarget(cbf.Target, requestRerender);
        if (target is FrameworkElement targetFe)
        {
            PrepareFlyout(reconciler, targetFe, null, out _);
            var flyout = new WinUI.CommandBarFlyout();
            FlyoutPlacement.Apply(flyout, cbf.Placement);
            PopulateCommandBarFlyout(reconciler, targetFe, flyout, cbf);
            Reconciler.SetDecoratorElementTag(targetFe, cbf);
            // SetFlyoutOnControl (not SetAttachedFlyout) so clicking a Button/SplitButton
            // target opens the flyout natively, matching Flyout and MenuFlyout. WinUI's
            // own AttachedFlyout docs say the same: "To attach a flyout to a Button, use
            // Button.Flyout instead." An attached flyout only ever opens via an explicit
            // ShowAttachedFlyout call, which nothing here makes.
            InstallFlyout(reconciler, targetFe, flyout);
            Reconciler.ApplySetters(cbf.Setters, flyout);
            if (cbf.IsOpen) ShowFlyoutWhenReady(targetFe, flyout, IsStillRequestingOpen);
        }
        return target;
    }

    public static UIElement? UpdateCommandBarFlyout(Reconciler reconciler, CommandBarFlyoutElement o, CommandBarFlyoutElement n, UIElement targetControl, Action requestRerender)
    {
        // Reconcile the target in place and reuse the installed flyout when
        // possible — re-installing a brand-new flyout on every update would
        // close an already-open flyout and discard its transient state.
        UIElement? updated = targetControl;
        if (reconciler.CanUpdate(o.Target, n.Target))
        {
            var replacement = reconciler.UpdateSharedTarget(o.Target, n.Target, targetControl, requestRerender);
            if (replacement is not null) updated = replacement;
            else reconciler.ReleaseDeferredFlyoutForeground(targetControl);
        }
        else
        {
            reconciler.UnmountChild(targetControl);
            updated = reconciler.MountSharedTarget(n.Target, requestRerender);
        }

        if (updated is FrameworkElement targetFe)
        {
            if (!PrepareFlyout(reconciler, targetFe, updated == targetControl ? o : null, out var installed))
                return updated == targetControl ? null : updated;
            Reconciler.SetDecoratorElementTag(targetFe, n);
            // Must read from the same slot mount wrote to — an attached-only lookup
            // returns null for a Button target and this would create a duplicate
            // flyout the user can never see while the live one keeps stale commands.
            var existing = installed as WinUI.CommandBarFlyout;
            var commandsChanged =
                !ReferenceEquals(o.PrimaryCommands, n.PrimaryCommands) ||
                !ReferenceEquals(o.SecondaryCommands, n.SecondaryCommands);

            if (existing is null)
            {
                var flyout = new WinUI.CommandBarFlyout();
                FlyoutPlacement.Apply(flyout, n.Placement);
                PopulateCommandBarFlyout(reconciler, targetFe, flyout, n);
                InstallFlyout(reconciler, targetFe, flyout);
                Reconciler.ApplySetters(n.Setters, flyout);
                existing = flyout;
            }
            else
            {
                FlyoutPlacement.Apply(existing, n.Placement);
                if (commandsChanged)
                    PopulateCommandBarFlyout(reconciler, targetFe, existing, n);
                Reconciler.ApplySetters(n.Setters, existing);
            }
            if (n.IsOpen && !o.IsOpen) ShowFlyoutWhenReady(targetFe, existing, IsStillRequestingOpen);
        }
        return updated == targetControl ? null : updated;
    }

    /// <summary>
    /// Whether a target's current element still wants its CommandBarFlyout open. Guards the
    /// deferred (Loaded) open against the element being re-rendered with <c>IsOpen = false</c>,
    /// swapped for a different element, or unmounted (the tag is cleared on pool return) in the
    /// window between mount and the target entering the live tree.
    /// </summary>
    internal static bool IsStillRequestingOpen(Element? tag) => tag is CommandBarFlyoutElement { IsOpen: true };

    /// <summary>
    /// <see cref="IsStillRequestingOpen"/> for <see cref="FlyoutElement"/>: whether the
    /// target's current element is still a <see cref="FlyoutElement"/> asking to be open.
    /// </summary>
    internal static bool IsFlyoutStillRequestingOpen(Element? tag) => tag is FlyoutElement { IsOpen: true };

    /// <summary>
    /// Opens <paramref name="flyout"/> against <paramref name="target"/>, deferring to the
    /// target's first <c>Loaded</c> when it isn't in a live tree yet (at mount time it has no
    /// XamlRoot and <c>ShowAt</c> would throw).
    ///
    /// Deliberately not <c>FlyoutBase.ShowAttachedFlyout</c>: that reads the AttachedFlyout
    /// property, and a Button/SplitButton target holds its flyout in the control's own
    /// <c>Flyout</c> slot, so the attached lookup finds nothing — and WinUI throws
    /// <see cref="ArgumentException"/> rather than no-op'ing.
    /// </summary>
    private static void ShowFlyoutWhenReady(FrameworkElement target, WinPrim.FlyoutBase flyout, Func<Element?, bool> stillRequestingOpen)
    {
        if (target.IsLoaded)
        {
            flyout.ShowAt(target);
            return;
        }
        ShowFlyoutOnceLoaded(target, flyout, stillRequestingOpen);
    }

    private static void ShowFlyoutOnceLoaded(FrameworkElement target, WinPrim.FlyoutBase flyout, Func<Element?, bool> stillRequestingOpen)
    {
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            target.Loaded -= OnLoaded;
            // Only honour a deferred open if this flyout is still the one installed on the
            // target AND the target's current element still asks to be open — otherwise a
            // re-render that cleared IsOpen (or a recycled control) would pop a stale flyout.
            if (ReferenceEquals(Reconciler.GetFlyoutOnControl(target), flyout)
                && stillRequestingOpen(Reconciler.GetMountedElement(target)))
            {
                flyout.ShowAt(target);
            }
        }

        target.Loaded += OnLoaded;
    }
}
