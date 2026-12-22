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
        if (TryGetReactorState(fe, out var state) && state.ModifierFlyout is { } installed)
        {
            // One .WithFlyout layer owns the control's modifier flyout: the first to install it.
            // Another layer on the same control (a keyed Memo's modifiers over its body's) yields.
            if (!OwnsModifierFlyout(state, oldFlyoutEl, ownsControl)) return;
            // Patch the flyout this layer installed, even when another writer (a button's own
            // flyout: argument, a flyout decorator) has since taken the slot. That writer's flyout
            // is left alone, and this content stays reconciled until it is released (#1753).
            UpdateFlyoutInPlace(installed, oldFlyoutEl!, newFlyoutEl, requestRerender);
            return;
        }

        // First mount — create new flyout
        var flyout = CreateFlyoutFromElement(newFlyoutEl, requestRerender);
        if (flyout is null) return;

        // What this replaces is the slot's fallback once the modifier is dropped. Only a local
        // value is kept: a Style-supplied flyout comes back by itself when the slot is cleared,
        // and restoring it locally would pin it.
        var displaced = fe.ReadLocalValue(FlyoutSlotProperty(fe)) as WinPrim.FlyoutBase;
        SetFlyoutOnControl(fe, flyout);
        var installedState = GetOrCreateReactorState(fe);
        installedState.ModifierFlyout = flyout;
        installedState.ModifierDisplacedFlyout = displaced;
        installedState.ModifierFlyoutLayer = FlyoutLayer(ownsControl);
        NoteFlyoutContent(fe, flyout, OverlaySlots.Flyout);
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
        if (existingFlyout is WinUI.Flyout plainFlyout && plainFlyout.Content is UIElement existingCtrl)
        {
            if (CanUpdate(oldEl, newEl))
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
        if (flyout is WinUI.Flyout contentFlyout) UnmountFlyoutContent(contentFlyout);
        return ReferenceEquals(GetFlyoutOnControl(fe), flyout);
    }

    /// <summary>Puts <paramref name="displaced"/> back in the slot, or clears it when there is none.</summary>
    private void RestoreFlyoutSlot(FrameworkElement fe, WinPrim.FlyoutBase? displaced)
    {
        if (displaced is null) fe.ClearValue(FlyoutSlotProperty(fe));
        else SetFlyoutOnControl(fe, displaced);
    }

    /// <summary>
    /// Unmount counterpart of the <c>.WithFlyout(...)</c> unset arm in
    /// <c>ApplyFlyoutModifiers</c>: a control leaving the tree takes its modifier
    /// flyout's content with it, so the content's components run their cleanups and a pooled
    /// control holds no flyout from its previous renter (issue #1753).
    /// </summary>
    private void ReleaseFlyoutAttachment(FrameworkElement fe)
    {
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
    /// Spec 047 §14 Phase 3-final — descriptor-facing sibling of
    /// <see cref="CreateFlyoutFromElement"/>. Same shape as
    /// <see cref="IconResolver.ResolveIconForDescriptor"/>: a thin forwarder that tolerates
    /// <see langword="null"/> input so a <c>.OneWayBridged</c> entry on a
    /// button-family descriptor can wire
    /// <c>(c, v, rec, rr) =&gt; c.Flyout = rec.CreateFlyoutForDescriptor(v, rr)</c>
    /// without an upstream null guard.
    /// </summary>
    internal WinPrim.FlyoutBase? CreateFlyoutForDescriptor(Element? flyoutEl, Action requestRerender)
        => flyoutEl is null ? null : CreateFlyoutFromElement(flyoutEl, requestRerender);

    // Marks the flyout built from a button's own flyout: argument, so an update can tell it from one
    // a modifier or a flyout decorator put in the same slot. Registered on first use: registration
    // needs WinUI, which a headless reconciler doesn't have.
    private static DependencyProperty? s_buttonFlyoutProperty;

    /// <summary>
    /// Creates the flyout for <paramref name="button"/>'s own <c>flyout:</c> argument. The caller
    /// assigns it to the button's <c>Flyout</c> property. The content of the one it replaces is
    /// unmounted.
    /// </summary>
    internal WinPrim.FlyoutBase? CreateButtonFlyout(FrameworkElement button, Element? flyoutEl, Action requestRerender)
    {
        ReleaseButtonFlyoutContent(button);
        var flyout = CreateFlyoutForDescriptor(flyoutEl, requestRerender);
        if (flyout is WinUI.Flyout)
        {
            flyout.SetValue(s_buttonFlyoutProperty ??= DependencyProperty.RegisterAttached(
                "ReactorButtonFlyout", typeof(bool), typeof(Reconciler), new PropertyMetadata(false)), true);
            NoteFlyoutContent(button, flyout, OverlaySlots.Flyout);
        }
        return flyout;
    }

    /// <summary>
    /// Reconciles the content of <paramref name="button"/>'s own flyout when its <c>flyout:</c>
    /// element is the instance that built it. Nothing about the element changed, so only a context
    /// change can have work to do below it (issue #1927).
    /// </summary>
    internal void RefreshButtonFlyout(FrameworkElement button, Element? flyoutEl, Action requestRerender)
    {
        if (flyoutEl is null || !MayHaveChangedContext) return;
        if (ButtonFlyout(button) is { } flyout)
            UpdateFlyoutInPlace(flyout, flyoutEl, flyoutEl, requestRerender);
    }

    /// <summary>
    /// The live flyout built from a button's own <c>flyout:</c> argument: the one in its slot, or the
    /// one a <c>.WithFlyout(...)</c> modifier displaced there and hands back when it goes away.
    /// </summary>
    private static WinUI.Flyout? ButtonFlyout(FrameworkElement button)
    {
        if (s_buttonFlyoutProperty is not { } property) return null;
        if (GetFlyoutOnControl(button) is WinUI.Flyout installed && installed.GetValue(property) is true) return installed;
        return TryGetReactorState(button, out var state) && state.ModifierDisplacedFlyout is WinUI.Flyout displaced
            && displaced.GetValue(property) is true ? displaced : null;
    }

    // ── Overlay content (issue #1927) ───────────────────────────────────

    /// <summary>
    /// The places a control can hold Reactor content outside its visual children. Menu and command
    /// items hold no Reactor content, so a flyout made of them sets nothing.
    /// </summary>
    [Flags]
    internal enum OverlaySlots : byte
    {
        None = 0,
        /// <summary><c>.WithFlyout</c>, <c>Flyout(...)</c> or a button's own <c>flyout:</c>.</summary>
        Flyout = 1,
        ContextFlyout = 2,
        ToolTip = 4,
        /// <summary>A <c>Popup(...)</c>'s wrapper panel.</summary>
        Popup = 8,
        /// <summary>A <c>ContentDialog(...)</c>'s placeholder.</summary>
        Dialog = 16,
    }

    // The mounted controls that hold overlay content, and where. The child walks can't reach that
    // content, so the context walk looks here. Like _componentNodes, an entry keeps its control's
    // wrapper alive and goes away when the control is unmounted. A table rather than ReactorState
    // because the walk asks for every control below a skip: this lookup is a managed hash, while
    // an attached-state read would about double the walk's cost.
    private readonly Dictionary<UIElement, OverlaySlots> _overlayAnchors = new();

    internal void NoteOverlayContent(FrameworkElement anchor, OverlaySlots slot)
    {
        ref var slots = ref global::System.Runtime.InteropServices.CollectionsMarshal
            .GetValueRefOrAddDefault(_overlayAnchors, anchor, out bool known);
        slots |= slot;
        if (!known) NoteBoundaryMountRegistration(anchor);
    }

    internal void NoteFlyoutContent(FrameworkElement anchor, WinPrim.FlyoutBase? flyout, OverlaySlots slot)
    {
        if (flyout is WinUI.Flyout) NoteOverlayContent(anchor, slot);
    }

    private bool TakeOverlaySlot(FrameworkElement anchor, OverlaySlots slot)
    {
        if (!_overlayAnchors.TryGetValue(anchor, out var slots) || (slots & slot) == 0) return false;
        _overlayAnchors[anchor] = slots & ~slot;
        return true;
    }

    /// <summary>Unmounts the element a <c>.WithToolTip(element)</c> put on <paramref name="fe"/>, before it is replaced or cleared.</summary>
    private void ReleaseToolTipContent(FrameworkElement fe)
    {
        if (TakeOverlaySlot(fe, OverlaySlots.ToolTip) && WinUI.ToolTipService.GetToolTip(fe) is UIElement tip)
            UnmountChild(tip);
    }

    /// <summary><see cref="ReleaseToolTipContent"/> for <c>.WithContextFlyout(...)</c>.</summary>
    private void ReleaseContextFlyoutContent(FrameworkElement fe)
    {
        if (TakeOverlaySlot(fe, OverlaySlots.ContextFlyout) && fe.ContextFlyout is WinUI.Flyout flyout)
            UnmountFlyoutContent(flyout);
    }

    /// <summary><see cref="ReleaseToolTipContent"/> for a button's own <c>flyout:</c>.</summary>
    internal void ReleaseButtonFlyoutContent(FrameworkElement button)
    {
        if (_overlayAnchors.ContainsKey(button) && ButtonFlyout(button) is { } flyout)
            UnmountFlyoutContent(flyout);
    }

    /// <summary>
    /// Unmounts the overlay content a control leaving the tree still holds, and forgets the control.
    /// A <c>.WithFlyout</c> modifier, flyout decorator, popup and dialog release their own.
    /// </summary>
    private void ReleaseOverlayContent(UIElement control)
    {
        if (_overlayAnchors.Count == 0 || !_overlayAnchors.TryGetValue(control, out var slots)) return;
        var fe = (FrameworkElement)control;
        try
        {
            if ((slots & OverlaySlots.Flyout) != 0) ReleaseButtonFlyoutContent(fe);
            ReleaseContextFlyoutContent(fe);
            ReleaseToolTipContent(fe);
        }
        finally { _overlayAnchors.Remove(control); }
    }

    /// <summary>
    /// <see cref="HasConsumedContextChangedInSubtree"/> for the content <paramref name="fe"/> holds
    /// outside its visual children. Looks only at content that updating the control's element
    /// reconciles: declining a skip for any other would do nothing for its consumers.
    /// </summary>
    private bool HasConsumedContextChangedInOverlays(FrameworkElement fe, OverlaySlots slots)
    {
        if ((slots & OverlaySlots.Flyout) != 0)
        {
            var installed = GetFlyoutOnControl(fe);
            if (InFlyout(installed)) return true;
            // A flyout that lost the slot to another writer is still reconciled.
            if (TryGetReactorState(fe, out var state))
            {
                if (state.ModifierFlyout is { } modifier && !ReferenceEquals(modifier, installed) && InFlyout(modifier)) return true;
                if (state.ModifierDisplacedFlyout is not null && ButtonFlyout(fe) is { } own
                    && !ReferenceEquals(own, installed) && InFlyout(own)) return true;
            }
        }
        return (slots & OverlaySlots.ContextFlyout) != 0 && InFlyout(fe.ContextFlyout)
            || (slots & OverlaySlots.ToolTip) != 0 && InContent(WinUI.ToolTipService.GetToolTip(fe) as UIElement)
            || (slots & OverlaySlots.Popup) != 0 && fe is WinUI.Panel { Children: [WinPrim.Popup popup, ..] } && InContent(popup.Child)
            || (slots & OverlaySlots.Dialog) != 0 && InContent(V1Protocol.OverlayLifecycle.PeekLiveContentDialog(fe)?.Content as UIElement);

        bool InFlyout(WinPrim.FlyoutBase? flyout) => InContent((flyout as WinUI.Flyout)?.Content);
        bool InContent(UIElement? content) => content is not null && HasConsumedContextChangedInSubtree(content);
    }
}
