using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Core;

public sealed partial class Reconciler
{
    // Keep the normal SelfTriggered chain intact: if any other request joins this batch
    // the ordinary root pass must still get through every enclosing memo gate.
    private sealed record ResizeRequest(Reconciler Owner, ComponentNode Target, Action Parent);

    [ThreadStatic]
    private static ResizeRequest? t_bubblingResize;

    // null = no request, this = ordinary work, ResizeRequest = a single resize origin.
    private object? _pendingRender;
    private ResizeRequest? _activeResize;

    private static ResizeRequest? TakeBubblingResize(Reconciler owner)
    {
        var resize = t_bubblingResize;
        if (resize?.Owner != owner) return null;
        t_bubblingResize = null;
        return resize;
    }

    internal void NoteRenderRequest(bool rendering)
    {
        if (TakeBubblingResize(this) is { } resize && !rendering)
        {
            var previous = Interlocked.CompareExchange(ref _pendingRender, resize, null);
            if (previous is null || previous is ResizeRequest prior && prior.Target == resize.Target)
                return;
        }
        Volatile.Write(ref _pendingRender, this);
    }

    internal bool TryReuseRootForResize(bool allow)
    {
        if (Interlocked.Exchange(ref _pendingRender, null) is not ResizeRequest request ||
            !allow || ForceFullRenderPending || HotReloadRetryPending || _resourceRefreshArmed ||
            !request.Target.SelfTriggered)
            return false;

        _activeResize = request;
        return true;
    }

    private bool TryReplayResizeAncestor(ComponentNode node, Element element, UIElement control, Action requestRerender)
    {
        if (_activeResize is not { } resize) return false;
        if (resize.Target == node)
        {
            _activeResize = null;
            return false;
        }
        // A callback earlier in this walk may itself have updated this component.
        // Don't consume that fresh SelfTriggered flag by replaying the old output.
        if (!node.SelfTriggered || Volatile.Read(ref _pendingRender) is not null ||
            _forceFullRenderActive || !ReferenceEquals(node.Element, element) ||
            RenderErrorDispatch.IsAppFallback(node.RenderedElement) || HasConsumedContextChanged(node))
            return false;

        node.SelfTriggered = false;
        ReconcileComponentChild(node, element, node.RenderedElement, control, CreateComponentRerender(node, requestRerender));
        return true;
    }

    internal void FinishScopedResize()
    {
        // A detached or virtualized slot need not be reachable by the visual dirty path.
        // Re-arm its ancestors once, without tagging the retry as another scoped request.
        var missed = _activeResize;
        _activeResize = null;
        if (missed is not null && missed.Target.SelfTriggered && _componentNodes.ContainsValue(missed.Target))
            InvokeRerenderTracked(missed.Parent, missed.Target);
    }
}
