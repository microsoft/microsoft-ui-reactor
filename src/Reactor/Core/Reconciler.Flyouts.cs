using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinShapes = Microsoft.UI.Xaml.Shapes;
using ReactorSourceMap = Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap;

namespace Microsoft.UI.Reactor.Core;

// Reconciler partial: Flyout attachment and flyout slots.
public sealed partial class Reconciler
{
    /// <summary>
    /// Sets or updates the flyout on a control. On first mount, creates a new flyout.
    /// On update, reconciles the content inside the existing flyout to keep it open.
    /// </summary>
    private void ApplyFlyoutAttachment(FrameworkElement fe, Element? oldFlyoutEl, Element newFlyoutEl, bool ownsControl, Action requestRerender)
    {
        // What the modifier's flyout replaces in the slot, once it takes it.
        WinPrim.FlyoutBase? displaced = null;
        bool replaces = false, takesSlot = true;
        if (TryGetReactorState(fe, out var state) && state.ModifierFlyout is { } installed)
        {
            // One .WithFlyout layer owns the control's modifier flyout: the first to install it.
            // Another layer on the same control (a keyed Memo's modifiers over its body's) yields.
            if (!OwnsModifierFlyout(state, oldFlyoutEl, ownsControl)) return;
            // Patch the flyout this layer installed, even when another writer (a button's own
            // flyout: argument, a flyout decorator) has since taken the slot. That writer's flyout
            // is left alone, and this content stays reconciled until it is released (#1753).
            if (CanUpdateFlyout(installed, newFlyoutEl))
            {
                UpdateFlyoutInPlace(installed, oldFlyoutEl!, newFlyoutEl, requestRerender);
                return;
            }
            // A change between content and menu items needs another flyout, which inherits this
            // one's place: the slot if it held it, or behind the writer that took it.
            replaces = true;
            takesSlot = UnmountFlyoutAttachmentContent(fe, oldFlyoutEl, ownsControl, out displaced);
            if (takesSlot) SeatFlyout(fe, displaced);
        }

        var flyout = CreateFlyoutFromElement(newFlyoutEl, requestRerender);
        if (flyout is null) return;

        // What this replaces is the slot's fallback once the modifier is dropped. Only a local
        // value is kept: a Style-supplied flyout comes back by itself when the slot is cleared,
        // and restoring it locally would pin it.
        if (!replaces)
            displaced = _overlayAnchors.TryGetValue(fe, out var overlays) && overlays.Seat is { } pending
                ? pending.Next : fe.ReadLocalValue(FlyoutSlotProperty(fe)) as WinPrim.FlyoutBase;
        if (takesSlot) SeatFlyout(fe, flyout);
        var installedState = GetOrCreateReactorState(fe);
        installedState.ModifierFlyout = flyout;
        installedState.ModifierDisplacedFlyout = displaced;
        installedState.ModifierFlyoutLayer = FlyoutLayer(ownsControl);
        if (flyout is WinUI.Flyout) NoteOverlayContent(fe, OverlaySlots.ModifierFlyout);
    }

    private static readonly object s_controlOwnerFlyoutLayer = new();

    // How many keyed Memos and flyout decorators directly enclose the element being mounted or
    // updated. Set around each Mount/Update dispatch: a keyed Memo or flyout decorator adds one for
    // what it wraps (a decorator's flyout content included, which it reconciles in the same
    // dispatch), and any other element resets it for the elements it reconciles. It is a property
    // of the element tree, so every mount, update and resource refresh sees the same value for a
    // layer.
    private int _sharedLayerDepth;

    private static bool WrapsSharedLayer(Element element) => element is KeyedMemoElement || IsFlyoutDecorator(element);

    /// <summary>
    /// The identity of the layer applying modifiers to the control: its owning element, or a layer
    /// over it (a keyed Memo, a flyout decorator, a forwarding registered type) by its element type,
    /// its <see cref="KeyedMemoElement.MemoKey"/> when it is a keyed Memo, and its depth. The depth
    /// tells apart nested layers that share a type and key, with or without others between them.
    /// All three are properties of the element tree, so they hold across a keyed Memo's resource
    /// refresh, which rebuilds the layers' <c>.WithFlyout</c> elements.
    /// </summary>
    private object FlyoutLayer(bool ownsControl) =>
        ownsControl ? s_controlOwnerFlyoutLayer
        : (_reconcilingElement?.GetType(), (_reconcilingElement as KeyedMemoElement)?.MemoKey, _sharedLayerDepth);

    /// <summary>
    /// Whether the <c>.WithFlyout(...)</c> layer whose previous declaration was
    /// <paramref name="declared"/> is the one that installed the tracked modifier flyout.
    /// </summary>
    private bool OwnsModifierFlyout(ReactorState state, Element? declared, bool ownsControl) =>
        declared is not null && Equals(state.ModifierFlyoutLayer, FlyoutLayer(ownsControl));

    /// <summary>
    /// Whether <see cref="UpdateFlyoutInPlace"/> can turn <paramref name="existing"/> into
    /// <paramref name="newEl"/>: menu items need a <c>MenuFlyout</c>, anything else a <c>Flyout</c>.
    /// </summary>
    private static bool CanUpdateFlyout(WinPrim.FlyoutBase existing, Element newEl) =>
        newEl is MenuFlyoutContentElement ? existing is WinUI.MenuFlyout : existing is WinUI.Flyout;

    /// <summary>
    /// Updates the content inside an existing flyout without replacing the flyout object.
    /// This keeps the flyout open while its content changes.
    /// </summary>
    private void UpdateFlyoutInPlace(WinPrim.FlyoutBase existingFlyout, Element oldEl, Element newEl, Action requestRerender)
    {
        // ContentFlyout → reconcile child content inside the existing Flyout
        if (newEl is ContentFlyoutElement newCf && existingFlyout is WinUI.Flyout flyout)
        {
            var oldContent = oldEl is ContentFlyoutElement oldCf ? oldCf.Content : null;
            if (oldContent is not null && flyout.Content is UIElement existingContent && CanUpdate(oldContent, newCf.Content))
            {
                var replacement = UpdateHostedChild(oldContent, newCf.Content, existingContent, requestRerender);
                if (replacement is not null && !ReferenceEquals(flyout.Content, replacement))
                    flyout.Content = replacement;
            }
            else
            {
                // Type changed — remount content
                UnmountFlyoutContent(flyout);
                flyout.Content = Mount(newCf.Content, requestRerender);
            }
            FlyoutPlacement.Apply(flyout, newCf.Placement);
            return;
        }

        // MenuFlyout → recreate items (lightweight, no open-state issue)
        if (newEl is MenuFlyoutContentElement newMf && existingFlyout is WinUI.MenuFlyout menuFlyout)
        {
            menuFlyout.Items.Clear();
            foreach (var item in newMf.Items) menuFlyout.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item, this));
            FlyoutPlacement.Apply(menuFlyout, newMf.Placement);
            return;
        }

        // Fallback: plain element → reconcile inside existing Flyout
        if (existingFlyout is WinUI.Flyout plainFlyout)
        {
            // An Empty() element left the flyout without content, so there may be nothing to patch.
            if (plainFlyout.Content is UIElement existingCtrl && CanUpdate(oldEl, newEl))
            {
                var replacement = UpdateHostedChild(oldEl, newEl, existingCtrl, requestRerender);
                if (replacement is not null && !ReferenceEquals(plainFlyout.Content, replacement))
                    plainFlyout.Content = replacement;
            }
            else
            {
                UnmountFlyoutContent(plainFlyout);
                plainFlyout.Content = Mount(newEl, requestRerender);
            }
        }
    }

    /// <summary>
    /// Which slot a flyout occupies on a given target control. Button-family targets
    /// get the control's own <c>Flyout</c> property, which WinUI opens on click; every
    /// other target falls back to <c>FlyoutBase.AttachedFlyout</c> metadata, which only
    /// opens via an explicit <c>ShowAttachedFlyout</c> call.
    /// </summary>
    internal enum FlyoutSlot
    {
        Attached,
        Button,
        SplitButton,
    }

    /// <summary>
    /// Single source of truth for the flyout-slot rule shared by
    /// <see cref="SetFlyoutOnControl"/> and <see cref="GetFlyoutOnControl"/>. Writers and
    /// readers that disagree on the slot silently lose the flyout, so both go through here.
    /// </summary>
    internal static FlyoutSlot ResolveFlyoutSlot(Type targetType)
    {
        // Check SplitButton before Button (SplitButton doesn't inherit from Button,
        // but DropDownButton does, so the Button catch-all handles it).
        if (typeof(WinUI.SplitButton).IsAssignableFrom(targetType)) return FlyoutSlot.SplitButton;
        if (typeof(WinUI.Button).IsAssignableFrom(targetType)) return FlyoutSlot.Button;  // AppBarButton, DropDownButton inherit from Button
        return FlyoutSlot.Attached;
    }

    internal void SetFlyoutOnControl(FrameworkElement fe, WinPrim.FlyoutBase flyout)
    {
        switch (ResolveFlyoutSlot(fe.GetType()))
        {
            case FlyoutSlot.SplitButton: ((WinUI.SplitButton)fe).Flyout = flyout; break;
            case FlyoutSlot.Button: ((WinUI.Button)fe).Flyout = flyout; break;
            default: WinPrim.FlyoutBase.SetAttachedFlyout(fe, flyout); break;
        }
    }

    /// <summary>
    /// Reads back the flyout <see cref="SetFlyoutOnControl"/> installed. Update paths must
    /// use this rather than <c>GetAttachedFlyout</c> — a Button/SplitButton target holds its
    /// flyout in the control's own slot, so an attached-only lookup returns null and the
    /// caller creates a duplicate flyout the user can never see.
    /// </summary>
    internal static WinPrim.FlyoutBase? GetFlyoutOnControl(FrameworkElement fe) =>
        ResolveFlyoutSlot(fe.GetType()) switch
        {
            FlyoutSlot.SplitButton => ((WinUI.SplitButton)fe).Flyout,
            FlyoutSlot.Button => ((WinUI.Button)fe).Flyout,
            _ => WinPrim.FlyoutBase.GetAttachedFlyout(fe),
        };

    /// <summary>
    /// Detaches whatever <see cref="SetFlyoutOnControl"/> installed, so a pooled/reused target
    /// retains no stale flyout. Clears the same slot the writer and reader agree on.
    /// </summary>
    internal static void ClearFlyoutOnControl(FrameworkElement fe)
    {
        V1Protocol.OverlayLifecycle.ForgetFlyoutOwner(fe);
        switch (ResolveFlyoutSlot(fe.GetType()))
        {
            case FlyoutSlot.SplitButton: ((WinUI.SplitButton)fe).Flyout = null; break;
            case FlyoutSlot.Button: ((WinUI.Button)fe).Flyout = null; break;
            default: WinPrim.FlyoutBase.SetAttachedFlyout(fe, null); break;
        }
    }

    /// <summary>The dependency property behind <paramref name="fe"/>'s flyout slot.</summary>
    internal static DependencyProperty FlyoutSlotProperty(FrameworkElement fe) =>
        ResolveFlyoutSlot(fe.GetType()) switch
        {
            FlyoutSlot.SplitButton => WinUI.SplitButton.FlyoutProperty,
            FlyoutSlot.Button => WinUI.Button.FlyoutProperty,
            _ => WinPrim.FlyoutBase.AttachedFlyoutProperty,
        };

    /// <summary>
    /// Unmounts and detaches a flyout's Reactor-mounted content. Shared by the
    /// <c>.WithFlyout(...)</c> release and <c>OverlayLifecycle.ReleaseFlyout</c>.
    /// </summary>
    internal void UnmountFlyoutContent(WinUI.Flyout flyout)
    {
        if (flyout.Content is UIElement content) UnmountChild(content);
        flyout.Content = null;
    }

    /// <summary>
    /// Releases the flyout a <c>.WithFlyout(...)</c> modifier installed on
    /// <paramref name="fe"/> (issue #1753), when <paramref name="dropped"/> is null or is the
    /// layer that installed it: unmounts its content and forgets it. Returns true
    /// when that flyout still occupies the slot, which the caller then hands back to
    /// <paramref name="displaced"/>, the flyout the modifier replaced there (a button's own
    /// <c>flyout:</c> argument, which its descriptor won't write again while it is unchanged).
    /// Another writer, such as a flyout decorator or a changed <c>flyout:</c> argument, may have
    /// replaced the modifier's flyout, and that writer's flyout is left alone.
    /// </summary>
    private bool UnmountFlyoutAttachmentContent(FrameworkElement fe, Element? dropped, bool ownsControl, out WinPrim.FlyoutBase? displaced)
    {
        displaced = null;
        if (!TryGetReactorState(fe, out var state) || state.ModifierFlyout is not { } flyout) return false;
        // A drop releases only what that layer installed; an unmount (no layer) releases it all.
        if (dropped is not null && !OwnsModifierFlyout(state, dropped, ownsControl)) return false;
        displaced = state.ModifierDisplacedFlyout;
        state.ModifierFlyout = null;
        state.ModifierDisplacedFlyout = null;
        state.ModifierFlyoutLayer = null;
        bool seated = ReferenceEquals(SeatedFlyout(fe), flyout);
        // SeatFlyout closes the one in a split button's slot, unless the button is going away.
        if (flyout.IsOpen && (dropped is null || !seated || fe is not WinUI.SplitButton)) flyout.Hide();
        if (flyout is WinUI.Flyout contentFlyout) UnmountFlyoutContent(contentFlyout);
        return seated;
    }

    /// <summary>Puts <paramref name="displaced"/> back in the slot, or clears it when there is none.</summary>
    private void RestoreFlyoutSlot(FrameworkElement fe, WinPrim.FlyoutBase? displaced)
    {
        if (displaced is null) fe.ClearValue(FlyoutSlotProperty(fe));
        else SetFlyoutOnControl(fe, displaced);
    }

    /// <summary>
    /// Puts <paramref name="next"/> in the slot, or clears it. A split button leaves its FlyoutOpen
    /// visual state only on the <c>Closed</c> event of the flyout in its slot, which comes after
    /// <c>Hide</c> returns, so a flyout open there is closed first and replaced once it has closed.
    /// </summary>
    internal void SeatFlyout(FrameworkElement fe, WinPrim.FlyoutBase? next)
    {
        if (fe is WinUI.SplitButton splitButton)
        {
            if (_overlayAnchors.TryGetValue(fe, out var overlays) && overlays.Seat is { } pending)
            {
                pending.Next = next;
                return;
            }
            if (splitButton.Flyout is { IsOpen: true } closing && !ReferenceEquals(closing, next))
            {
                var seat = new PendingSeat { Next = next };
                OverlaysOf(fe).Seat = seat;
                closing.Closed += OnClosed;
                closing.Hide();
                return;

                void OnClosed(object? sender, object args)
                {
                    closing.Closed -= OnClosed;
                    if (_overlayAnchors.TryGetValue(fe, out var current) && ReferenceEquals(current.Seat, seat)) current.Seat = null;
                    if (ReferenceEquals(splitButton.Flyout, closing)) RestoreFlyoutSlot(fe, seat.Next);
                }
            }
        }
        RestoreFlyoutSlot(fe, next);
    }

    /// <summary>The flyout in the slot, or the one that will be once the flyout closing there has closed.</summary>
    internal WinPrim.FlyoutBase? SeatedFlyout(FrameworkElement fe) =>
        _overlayAnchors.TryGetValue(fe, out var overlays) && overlays.Seat is { } pending ? pending.Next : GetFlyoutOnControl(fe);

    /// <summary>
    /// Fills the slot now with the flyout waiting for it. For a control leaving the tree: its teardown
    /// finds the flyouts it releases through the slot.
    /// </summary>
    private void SettleSeat(FrameworkElement fe)
    {
        if (!_overlayAnchors.TryGetValue(fe, out var overlays) || overlays.Seat is not { } pending) return;
        overlays.Seat = null;
        RestoreFlyoutSlot(fe, pending.Next);
    }

    private sealed class PendingSeat
    {
        internal WinPrim.FlyoutBase? Next;
    }

    /// <summary>
    /// Unmount counterpart of the <c>.WithFlyout(...)</c> unset arm in
    /// <c>ApplyFlyoutModifiers</c>: a control leaving the tree takes its modifier
    /// flyout's content with it, so the content's components run their cleanups and a pooled
    /// control holds no flyout from its previous renter (issue #1753).
    /// </summary>
    private void ReleaseFlyoutAttachment(FrameworkElement fe)
    {
        SettleSeat(fe);
        if (UnmountFlyoutAttachmentContent(fe, dropped: null, ownsControl: false, out var displaced)) RestoreFlyoutSlot(fe, displaced);
    }

    /// <summary>
    /// Creates a WinUI FlyoutBase from a Reactor element descriptor.
    /// Recognizes ContentFlyoutElement and MenuFlyoutContentElement for configured flyouts,
    /// and falls back to wrapping plain elements in a basic Flyout.
    /// Used by both ApplyModifiers (for .WithFlyout()/.WithContextFlyout()) and
    /// button mount methods (for direct Flyout parameter).
    /// </summary>
    internal WinPrim.FlyoutBase? CreateFlyoutFromElement(Element flyoutEl, Action requestRerender)
    {
        switch (flyoutEl)
        {
            case ContentFlyoutElement cf:
            {
                var content = Mount(cf.Content, requestRerender);
                if (content is null) return null;
                var contentFlyout = new WinUI.Flyout { Content = content };
                FlyoutPlacement.Apply(contentFlyout, cf.Placement);
                return contentFlyout;
            }
            case MenuFlyoutContentElement mf:
            {
                var menuFlyout = new WinUI.MenuFlyout();
                // Placement is routed through FlyoutPlacement so Auto is never written
                // (WinUI's FlyoutBase validator rejects it — see FlyoutPlacement).
                FlyoutPlacement.Apply(menuFlyout, mf.Placement);
                foreach (var item in mf.Items) menuFlyout.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item, this));
                return menuFlyout;
            }
            default:
            {
                var content = Mount(flyoutEl, requestRerender);
                return content is not null ? new WinUI.Flyout { Content = content } : null;
            }
        }
    }

    /// <summary>
    /// Mounts or updates the flyout of a button's own <c>flyout:</c> argument. Content is reconciled
    /// inside the existing flyout, which keeps it open and keeps its components' state, and a menu
    /// gets its new items in place, as with <c>.WithFlyout(...)</c>. A change between content and
    /// menu replaces the flyout, and dropping the argument removes it.
    /// </summary>
    internal void ApplyButtonFlyout(FrameworkElement button, Element? oldFlyoutEl, Element? newFlyoutEl, Action requestRerender)
    {
        if (oldFlyoutEl is null && newFlyoutEl is null) return;
        if (oldFlyoutEl is not null && newFlyoutEl is not null)
        {
            if (_overlayAnchors.TryGetValue(button, out var overlays) && overlays.ButtonFlyout is { } own
                && CanUpdateFlyout(own, newFlyoutEl))
            {
                // Content can have work of its own below an unchanged element. A menu can't.
                if (own is WinUI.Flyout || !ReferenceEquals(oldFlyoutEl, newFlyoutEl))
                    UpdateFlyoutInPlace(own, oldFlyoutEl, newFlyoutEl, requestRerender);
                return;
            }
            if (ReferenceEquals(oldFlyoutEl, newFlyoutEl)) return;
        }
        // A flyout decorator over the button dropped this flyout and keeps the slot.
        if (V1Protocol.OverlayLifecycle.DecoratorFlyout(this, button) is not null) return;
        DropButtonFlyout(button);
        if (newFlyoutEl is null || CreateFlyoutFromElement(newFlyoutEl, requestRerender) is not { } flyout) return;
        SeatFlyout(button, flyout);
        OverlaysOf(button).ButtonFlyout = flyout;
    }

    /// <summary>
    /// Unmounts a button's own flyout and gives the slot to the <c>.WithFlyout</c> modifier it had
    /// displaced, if any, or makes the modifier that displaced it forget it.
    /// </summary>
    internal void DropButtonFlyout(FrameworkElement button)
    {
        if (!_overlayAnchors.TryGetValue(button, out var overlays) || overlays.ButtonFlyout is not { } flyout) return;
        overlays.ButtonFlyout = null;
        TryGetReactorState(button, out var state);
        if (ReferenceEquals(SeatedFlyout(button), flyout)) SeatFlyout(button, state?.ModifierFlyout);
        else if (state is not null && ReferenceEquals(state.ModifierDisplacedFlyout, flyout)) state.ModifierDisplacedFlyout = null;
        CloseAndUnmount(flyout);
    }

    // ── Overlay content (issue #1927) ───────────────────────────────────

    /// <summary>
    /// What one control holds where the generic child walk can't see it. Holds the mounted overlay
    /// objects themselves where Reactor has no other record of them: another writer can take the
    /// native slot.
    /// </summary>
    private sealed class OverlayContent
    {
        internal WinPrim.FlyoutBase? ButtonFlyout;
        internal WinPrim.FlyoutBase? ContextFlyout;
        internal UIElement? ToolTip;
        internal OverlaySlots Slots;
        // Set while a split button's flyout is closing to make room for another (see SeatFlyout).
        internal PendingSeat? Seat;
        // Child slots the generic child walk doesn't know (see NoteSlotChildren).
        internal Action<UIElement, Action<UIElement>>? VisitSlots;
        internal bool SlotsReplaceChildWalk;
    }

    /// <summary>Overlay content that already has an owner to find and unmount it.</summary>
    [Flags]
    internal enum OverlaySlots : byte
    {
        None = 0,
        /// <summary><c>.WithFlyout(...)</c>: <c>ReactorState.ModifierFlyout</c>.</summary>
        ModifierFlyout = 1,
        /// <summary><c>Flyout(...)</c>: the flyout it installed on its target.</summary>
        DecoratorFlyout = 2,
        /// <summary><c>Popup(...)</c>: the popup in its wrapper panel.</summary>
        Popup = 4,
        /// <summary><c>ContentDialog(...)</c>: the dialog showing for its placeholder.</summary>
        Dialog = 8,
    }

    // The mounted controls that hold overlay content, or children in slots the generic child walk
    // doesn't know. The context walk looks here for both. Like _componentNodes, an entry keeps its
    // control's wrapper alive and goes away when the control is unmounted. A table rather than a
    // flag on ReactorState, because the walk asks about every control below a skip and this lookup
    // makes no WinRT call.
    private readonly Dictionary<UIElement, OverlayContent> _overlayAnchors = new();

    private OverlayContent OverlaysOf(FrameworkElement anchor)
    {
        if (!_overlayAnchors.TryGetValue(anchor, out var overlays))
        {
            _overlayAnchors[anchor] = overlays = new OverlayContent();
            NoteBoundaryMountRegistration(anchor);
        }
        return overlays;
    }

    internal void NoteOverlayContent(FrameworkElement anchor, OverlaySlots slot) => OverlaysOf(anchor).Slots |= slot;

    /// <summary>
    /// Records how to visit the children <paramref name="control"/> holds in slots that
    /// <see cref="ForEachReactorChildControl(UIElement, Func{UIElement, bool})"/> doesn't know, such as
    /// a NavigationView header or a tab's content, so the context walk reaches them (issue #1965).
    /// Unmount and pooling don't use it: a control's handler tears those children down itself.
    /// </summary>
    /// <param name="control">The control that holds the children.</param>
    /// <param name="visit">Visits the children that updating the control's element reconciles.</param>
    /// <param name="replacesChildWalk">True when <paramref name="visit"/> covers every child of the
    /// control, so the generic walk would only visit some of them a second time.</param>
    internal void NoteSlotChildren(FrameworkElement control, Action<UIElement, Action<UIElement>> visit, bool replacesChildWalk = false)
    {
        var overlays = OverlaysOf(control);
        overlays.VisitSlots = visit;
        overlays.SlotsReplaceChildWalk = replacesChildWalk;
    }

    /// <summary>Unmounts the element a <c>.WithToolTip(element)</c> put on <paramref name="fe"/>, before it is replaced or cleared.</summary>
    private void ReleaseToolTipContent(FrameworkElement fe, bool dropped = true)
    {
        // An unset arm also runs for a layer that only declared text: the element belongs to another layer.
        if (!dropped || !_overlayAnchors.TryGetValue(fe, out var overlays) || overlays.ToolTip is not { } tip) return;
        overlays.ToolTip = null;
        UnmountChild(tip);
    }

    /// <summary><see cref="ReleaseToolTipContent"/> for <c>.WithContextFlyout(...)</c>.</summary>
    private void ReleaseContextFlyoutContent(FrameworkElement fe)
    {
        if (!_overlayAnchors.TryGetValue(fe, out var overlays) || overlays.ContextFlyout is not { } flyout) return;
        overlays.ContextFlyout = null;
        CloseAndUnmount(flyout);
    }

    // Closed first: a flyout left open would stay on screen with nothing in it.
    private void CloseAndUnmount(WinPrim.FlyoutBase flyout)
    {
        if (flyout.IsOpen) flyout.Hide();
        if (flyout is WinUI.Flyout content) UnmountFlyoutContent(content);
    }

    /// <summary>
    /// Forgets a control leaving the tree, and unmounts the overlay content nothing else would. A
    /// <c>.WithFlyout</c> modifier, flyout decorator, popup and dialog release their own.
    /// </summary>
    private void ReleaseOverlayContent(UIElement control)
    {
        if (_overlayAnchors.Count == 0 || !_overlayAnchors.TryGetValue(control, out var overlays)) return;
        try
        {
            SettleSeat((FrameworkElement)control);
            if (overlays.ButtonFlyout is { } own) CloseAndUnmount(own);
            ReleaseContextFlyoutContent((FrameworkElement)control);
            ReleaseToolTipContent((FrameworkElement)control);
        }
        finally { _overlayAnchors.Remove(control); }
    }

    /// <summary>
    /// <see cref="HasConsumedContextChangedInSubtree"/> for the content <paramref name="fe"/> holds
    /// outside its visual children. Looks only at content that updating the control's element
    /// reconciles: declining a skip for any other would do nothing for its consumers.
    /// </summary>
    private bool HasConsumedContextChangedInOverlays(FrameworkElement fe, OverlayContent overlays)
    {
        if (InFlyout(overlays.ButtonFlyout) || InFlyout(overlays.ContextFlyout) || InContent(overlays.ToolTip)) return true;
        var slots = overlays.Slots;
        return (slots & OverlaySlots.ModifierFlyout) != 0 && TryGetReactorState(fe, out var state) && InFlyout(state.ModifierFlyout)
            || (slots & OverlaySlots.DecoratorFlyout) != 0 && InFlyout(V1Protocol.OverlayLifecycle.DecoratorFlyout(this, fe))
            || (slots & OverlaySlots.Popup) != 0 && fe is WinUI.Panel { Children: [WinPrim.Popup popup, ..] } && InContent(popup.Child)
            || (slots & OverlaySlots.Dialog) != 0 && InContent(V1Protocol.OverlayLifecycle.PeekLiveContentDialog(fe)?.Content as UIElement);

        bool InFlyout(WinPrim.FlyoutBase? flyout) => InContent((flyout as WinUI.Flyout)?.Content);
        bool InContent(UIElement? content) => content is not null && HasConsumedContextChangedInSubtree(content);
    }

    /// <summary>
    /// <see cref="HasConsumedContextChangedInSubtree"/> for the children recorded by <see cref="NoteSlotChildren"/>.
    /// </summary>
    private bool HasConsumedContextChangedInSlots(FrameworkElement fe, OverlayContent overlays)
    {
        if (overlays.VisitSlots is not { } visitSlots) return false;
        // The generic walk that follows visits this one.
        var walked = overlays.SlotsReplaceChildWalk ? null : (fe as WinUI.ContentControl)?.Content;
        bool found = false;
        visitSlots(fe, child =>
        {
            if (!found && !ReferenceEquals(child, walked)) found = HasConsumedContextChangedInSubtree(child);
        });
        return found;
    }
}
