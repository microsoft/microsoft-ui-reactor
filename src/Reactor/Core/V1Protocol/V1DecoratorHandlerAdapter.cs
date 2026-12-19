using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Core.V1Protocol;

/// <summary>
/// Spec 047 §14 Phase 3 completion — adapter that bridges an
/// <see cref="IDecoratorElementHandler{TElement}"/> to the type-erased
/// <see cref="IV1HandlerEntry"/> dispatch table.
///
/// <para>Decorator handlers differ from standard
/// <see cref="V1HandlerAdapter{TElement,TControl}"/> in three ways:
/// <list type="number">
///   <item>The returned <see cref="UIElement"/> identity may change on
///   update (target-wrapping decorators like FlyoutElement whose
///   returned control is the user's inner Target).</item>
///   <item>Unmount returns a <see cref="V1UnmountDisposition"/> to
///   control pool / traversal behavior — the wrapped child may need
///   the default traversal to run.</item>
///   <item>No <see cref="ChildrenStrategy{TElement,TControl}"/> dispatch —
///   children (and any decorator side-channels like attached flyouts)
///   are managed by the handler's Mount/Update bodies directly.</item>
/// </list></para>
/// </summary>
internal sealed class V1DecoratorHandlerAdapter<TElement> : IV1HandlerEntry, IV1SourceTargetResolver
    where TElement : Element
{
    private readonly IDecoratorElementHandler<TElement> _handler;

    public V1DecoratorHandlerAdapter(IDecoratorElementHandler<TElement> handler)
    {
        _handler = handler;
        PreservesTargetTag = handler is Handlers.FlyoutHandler
            or Handlers.MenuFlyoutHandler or Handlers.CommandBarFlyoutHandler;
    }

    public bool HasUnmount => true;
    public bool PreservesTargetTag { get; }
    public bool OwnsControl(Element element) => element is TElement typed && _handler.GetSourceTarget(typed) is null;

    public UIElement Mount(Element element, Action requestRerender, Reconciler reconciler)
    {
        var typedEl = (TElement)element;
        var ctx = new MountContext(reconciler, requestRerender);
        using var mounted = reconciler.CaptureModifierMounts(typedEl);
        var control = _handler.Mount(ctx, typedEl);
        mounted.RecordReturnedChild(control);

        // Anchor element identity on the returned control via the
        // attached state DP. Target-wrapping flyouts use a separate slot so
        // their target's events and the decorator's teardown resolve their own identities.
        if (control is FrameworkElement fe)
            TagControl(fe, typedEl);

        return control;
    }

    public UIElement Update(Element oldEl, Element newEl, UIElement control, Action requestRerender, Reconciler reconciler)
    {
        var typedOld = (TElement)oldEl;
        var typedNew = (TElement)newEl;
        var ctx = new UpdateContext(reconciler, requestRerender);
        using var mounted = reconciler.CaptureModifierMounts(typedNew);
        if (PreservesTargetTag && control is FrameworkElement target)
        {
            var state = Reconciler.GetOrCreateReactorState(target);
            var previousFlyout = reconciler.UpdatingFlyout;
            state.ActiveFlyoutUpdates++;
            try
            {
                // Memo can reconstruct old/new from one factory call. Diff the outer flyout
                // against the configuration actually installed on the control.
                if (state.ActiveFlyoutUpdates == 1)
                {
                    if (state.DecoratorElement is TElement installed) typedOld = installed;
                    reconciler.UpdatingFlyout = (target, typedNew);
                }
                var result = _handler.Update(ctx, typedOld, typedNew, control);
                mounted.RecordReturnedChild(result);
                return result;
            }
            finally
            {
                reconciler.UpdatingFlyout = previousFlyout;
                state.ActiveFlyoutUpdates--;
            }
        }
        var next = _handler.Update(ctx, typedOld, typedNew, control);
        mounted.RecordReturnedChild(next);

        // Re-tag whichever control is going to live in the slot — `next`
        // may equal `control` (in-place update) or be a different
        // instance (decorator target swap).
        if (next is FrameworkElement nextFe)
            TagControl(nextFe, typedNew);

        return next;
    }

    private void TagControl(FrameworkElement control, TElement element)
    {
        if (PreservesTargetTag) return; // The flyout handler publishes only the active layer.
        var state = Reconciler.GetOrCreateReactorState(control);
        state.Wrapper ??= control;
        state.Element = element;
        if (state.ActiveFlyoutUpdates == 0) state.DecoratorElement = null;
    }

    public V1UnmountDisposition Unmount(UIElement control, Reconciler reconciler)
    {
        // Read the element from the attached state DP — may be null if
        // the tag was already detached (defensive). Decorator handlers
        // are expected to tolerate the null case.
        TElement? typedEl = null;
        if (control is FrameworkElement fe && Reconciler.GetMountedElement(fe) is TElement attached)
            typedEl = attached;

        var ctx = new UnmountContext(reconciler);
        return _handler.Unmount(ctx, typedEl, control);
    }

    public Element? GetSourceTarget(Element element)
        => element is TElement typed ? _handler.GetSourceTarget(typed) : null;
}
