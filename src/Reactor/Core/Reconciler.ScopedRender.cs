using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Reactor.Core;

// Component-scoped re-render (issues #1921, #1917). A state setter marks only its own component
// SelfTriggered. The pass reaches it along the dirty-ancestor path: elements on the path decline
// their skips, and a component that can skip its own render descends into the output it already
// has (ReconcileComponent). When every request in a batch came from a component, the host skips
// the root's Render() too and reconciles its current tree against itself.
public sealed partial class Reconciler
{
    /// <summary>
    /// The rerender callback a component's hooks call, and the one its subtree is mounted with.
    /// It marks only its own component and asks for a pass through <see cref="Root"/>, the first
    /// action above the component chain (the host's request), so ancestors are neither marked nor
    /// called. <see cref="Parent"/> keeps the logical ancestor chain for
    /// <see cref="EscalateAncestors"/>.
    /// </summary>
    internal sealed class ComponentRerender
    {
        internal ComponentRerender(Reconciler owner, ComponentNode node, Action parent)
        {
            Owner = owner;
            Node = node;
            Parent = parent;
            Root = parent.Target is ComponentRerender above && above.Owner == owner ? above.Root : parent;
            Callback = Invoke;
        }

        internal Reconciler Owner { get; }
        internal ComponentNode Node { get; }
        internal Action Parent { get; }
        internal Action Root { get; }
        internal Action Callback { get; }

        private void Invoke()
        {
            // SECURITY (TASK-059): bound rerender re-entrancy. A component that calls its own
            // requestRerender synchronously from Render() or an effect's cleanup would otherwise
            // blow the stack.
            if (t_rerenderDepth >= MaxRerenderReentrancy)
                throw new InvalidOperationException(
                    "Render loop detected: requestRerender re-entered more than " +
                    $"{MaxRerenderReentrancy} times. Likely cause: setState called " +
                    "synchronously inside Render() or effect cleanup.");

            // SECURITY (TASK-063): if invoked off the UI thread (e.g. setState(threadSafe:true)
            // firing from a worker, or a worker that owns its own DispatcherQueue), marshal onto
            // the UI dispatcher so we don't race the reconciler and ElementPool from a background
            // thread. That is this reconciler's owning thread (its host's), not the process-wide
            // one: hosts on a second UI thread must render on theirs. A non-null
            // GetForCurrentThread() doesn't imply UI affinity; the only authoritative check is
            // HasThreadAccess on the UI DQ.
            var uiDq = Owner.OwningDispatcher ?? Microsoft.UI.Reactor.ReactorApp.UIDispatcher;
            bool onUiThread = false;
            if (uiDq is not null)
            {
                try { onUiThread = uiDq.HasThreadAccess; }
                catch { onUiThread = false; }
            }

            if (!onUiThread && uiDq is not null)
            {
                uiDq.TryEnqueue(Request);
                return;
            }

            // Either we're on the UI thread, or no UI DQ has been captured (test/headless host):
            // run inline.
            Request();
        }

        private void Request()
        {
            Node.SelfTriggered = true;
            Node.Escalated = false;
            // A fresh state change may need recovery again even if an earlier one was missed and
            // escalated; only the host's own recovery request (which doesn't come through here)
            // must not retry.
            Node.MissEscalated = false;
            Owner._componentRequestsSinceRootPass++;
            InvokeRerenderTracked(Root, Node, Owner);
        }
    }

    /// <summary>
    /// The reconciler whose component is requesting a pass, while its request runs on this
    /// thread. <see cref="NoteRenderRequest"/> consumes it, so a request made by code that
    /// runs inside the host's request (a synchronous first render) counts as ordinary.
    /// </summary>
    [ThreadStatic]
    private static Reconciler? t_componentRequest;

    // Set while FinishRootPassRequests asks the host for its recovery pass, so NoteRenderRequest
    // can tell that request from an ordinary one.
    [ThreadStatic]
    private static Reconciler? t_recoveryRequest;

    // The pending batch: null (none), ComponentRequestMarker (only components asked),
    // RecoveryRequestMarker (also the recovery of a missed component, which needs the root to
    // render) or OrdinaryRequestMarker (something else needs the root to render).
    private static readonly object ComponentRequestMarker = new();
    private static readonly object RecoveryRequestMarker = new();
    private static readonly object OrdinaryRequestMarker = new();
    private object? _pendingRender;
    internal bool HasPendingRenderRequestForTest => Volatile.Read(ref _pendingRender) is not null;

    // The self-triggered nodes a root pass set out to reach, checked by FinishRootPassRequests.
    private List<(UIElement Control, ComponentNode Node)>? _passTargets;
    // Stamped onto every component node the reconciler reaches, so a node a pass reached and
    // then re-marked (its effect set state again) is not mistaken for one it missed.
    private int _rootPassId;
    // Component requests (UI thread) since the last root pass. Zero means no node was marked by a
    // setter, so the pre-pass scan has nothing to collect.
    private int _componentRequestsSinceRootPass;

    /// <summary>Component requests a root pass failed to reach and re-requested with a full render.</summary>
    internal int DebugScopedRenderMisses { get; set; }

    /// <summary>Child reconciles that visited only the dirty children of a reused container.</summary>
    internal int DebugDirtyOnlyChildPasses { get; set; }

    /// <summary>
    /// The rerender callback for <paramref name="node"/>'s hooks and subtree. Cached on the node,
    /// so a component that re-renders under the same parent hands out the same delegate.
    /// </summary>
    private Action CreateComponentRerender(ComponentNode node, Action requestRerender)
    {
        if (node.Rerender is { } cached && ReferenceEquals(cached.Parent, requestRerender))
            return cached.Callback;
        var created = new ComponentRerender(this, node, requestRerender);
        node.Rerender = created;
        return created.Callback;
    }

    private static void InvokeRerenderTracked(Action requestRerender, ComponentNode requester, Reconciler componentOwner)
    {
        var previous = t_componentRequest;
        t_componentRequest = componentOwner;
        t_rerenderDepth++;
        // The perf RenderPass names the component that asked.
        try { Diagnostics.RenderPassRequests.InvokeAs(requester, requestRerender); }
        finally
        {
            t_rerenderDepth--;
            t_componentRequest = previous;
        }
    }

    /// <summary>Called by the host for every render request.</summary>
    internal void NoteRenderRequest()
    {
        if (ConsumeComponentRequest(this))
            Interlocked.CompareExchange(ref _pendingRender, ComponentRequestMarker, null);
        else if (t_recoveryRequest == this)
        {
            // Over a component request, never over an ordinary one.
            var seen = Interlocked.CompareExchange(ref _pendingRender, RecoveryRequestMarker, null);
            if (ReferenceEquals(seen, ComponentRequestMarker))
                Interlocked.CompareExchange(ref _pendingRender, RecoveryRequestMarker, ComponentRequestMarker);
        }
        else
            Volatile.Write(ref _pendingRender, OrdinaryRequestMarker);
    }

    // Whether the request running on this thread came from one of owner's components. Clears the
    // tag either way, so a nested request (a synchronous first render) counts as ordinary.
    private static bool ConsumeComponentRequest(Reconciler owner)
    {
        bool fromComponent = t_componentRequest == owner;
        t_componentRequest = null;
        return fromComponent;
    }

    /// <summary>
    /// Marks every component above <paramref name="node"/> self-triggered, through the
    /// rerender chain it was mounted with: the walk a request made before component-scoped
    /// rendering. Used for a node the pass can't reach from the root control (open flyout or
    /// popup content), and for one a pass missed. An ancestor with no request of its own is also
    /// marked <see cref="ComponentNode.Escalated"/>. UI thread only.
    /// </summary>
    internal void EscalateAncestors(ComponentNode node)
    {
        for (var parent = node.Rerender?.Parent;
             parent?.Target is ComponentRerender above && above.Owner == this;
             parent = above.Parent)
        {
            if (!above.Node.SelfTriggered) above.Node.Escalated = true;
            above.Node.SelfTriggered = true;
        }
    }

    /// <summary>
    /// Whether the current root pass renders the root only to reach a component below it:
    /// nothing but components asked for the pass, and one of them had its ancestors escalated.
    /// </summary>
    internal bool RootEscalated { get; private set; }

    /// <summary>
    /// Called by a host before its root render. Collects the self-triggered nodes the pass must
    /// reach and escalates the ones whose control isn't under <paramref name="rootControl"/>.
    /// Returns true when the root's Render() can be skipped: only components asked for the
    /// pass, they are all reachable, and nothing forces a full render.
    /// </summary>
    internal bool BeginRootPassRequests(bool allow, UIElement? rootControl)
    {
        _rootPassId++;
        var pending = Interlocked.Exchange(ref _pendingRender, null);
        bool recovery = ReferenceEquals(pending, RecoveryRequestMarker);
        // Nothing but components' own requests (and their recovery) needs this pass.
        bool componentOnly = (recovery || ReferenceEquals(pending, ComponentRequestMarker))
            && allow && rootControl is not null
            && !ForceFullRenderPending && !HotReloadRetryPending && !_resourceRefreshArmed;
        RootEscalated = componentOnly && recovery;
        _passTargets?.Clear();
        if (_componentRequestsSinceRootPass == 0) return false;
        _componentRequestsSinceRootPass = 0;
        bool escalated = false;
        foreach (var (control, node) in _componentNodes)
        {
            if (!node.SelfTriggered) continue;
            (_passTargets ??= new()).Add((control, node));
            if (rootControl is not null && !IsUnder(control, rootControl))
            {
                EscalateAncestors(node);
                escalated = true;
            }
        }

        RootEscalated = componentOnly && (recovery || escalated);
        return componentOnly && !RootEscalated;
    }

    private static bool IsUnder(UIElement control, UIElement root)
    {
        for (DependencyObject? cursor = control; cursor is not null; cursor = VisualTreeHelper.GetParent(cursor))
        {
            if (ReferenceEquals(cursor, root)) return true;
        }
        return false;
    }

    /// <summary>
    /// Called by a host after its root reconcile. A node the pass set out to reach that is still
    /// mounted and was never reconciled (a container that kept it off the dirty path) has its
    /// ancestors marked, once, and <paramref name="requestRender"/> (the host's request) is
    /// called for the full render that reaches it.
    /// </summary>
    internal void FinishRootPassRequests(Action requestRender)
    {
        if (_passTargets is not { Count: > 0 } targets) return;
        bool missed = false;
        foreach (var (control, node) in targets)
        {
            if (!node.SelfTriggered || node.ReconciledPass == _rootPassId || node.MissEscalated) continue;
            if (!_componentNodes.TryGetValue(control, out var live) || !ReferenceEquals(live, node)) continue;
            node.MissEscalated = true;
            EscalateAncestors(node);
            DebugScopedRenderMisses++;
            _logger?.LogDebug("A component's state change was not reached by the render pass; re-rendering its ancestors");
            missed = true;
        }
        targets.Clear();
        if (!missed) return;

        t_recoveryRequest = this;
        try { requestRender(); }
        finally { t_recoveryRequest = null; }
    }
}
