using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;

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
            Owner.MarkSelfTriggered(Node);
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

    // The pending batch: null (none), ComponentRequestMarker (only components asked) or
    // OrdinaryRequestMarker (something needs the root to render).
    private static readonly object ComponentRequestMarker = new();
    private static readonly object OrdinaryRequestMarker = new();
    private object? _pendingRender;
    internal bool HasPendingRenderRequestForTest => Volatile.Read(ref _pendingRender) is not null;

    // The next root pass recovers a component the last one missed, so it renders the root even
    // though only components asked. UI thread only.
    private bool _recoveryPending;

    // Every node marked self-triggered and not yet known to be reconciled or unmounted, so a pass
    // finds its pending components without reading all the mounted ones. Added to by whichever
    // thread sets state when no UI dispatcher is known.
    private readonly List<ComponentNode> _selfTriggeredNodes = new();
    private readonly Lock _selfTriggeredGate = new();

    internal int SelfTriggeredCountForTest => _selfTriggeredNodes.Count;

    private void MarkSelfTriggered(ComponentNode node)
    {
        lock (_selfTriggeredGate)
        {
            node.SelfTriggered = true;
            // A setter the app kept after its component unmounted: no pass will reach it.
            if (node.InSelfTriggeredList || node.Wrapper is null) return;
            node.InSelfTriggeredList = true;
            _selfTriggeredNodes.Add(node);
        }
    }

    // Drops the nodes that were reconciled or unmounted since they were marked.
    private void PruneSelfTriggeredNodes()
    {
        lock (_selfTriggeredGate)
        {
            int kept = 0;
            for (int i = 0; i < _selfTriggeredNodes.Count; i++)
            {
                var node = _selfTriggeredNodes[i];
                if (node.SelfTriggered && node.Wrapper is not null) _selfTriggeredNodes[kept++] = node;
                else node.InSelfTriggeredList = false;
            }
            _selfTriggeredNodes.RemoveRange(kept, _selfTriggeredNodes.Count - kept);
        }
    }

    // The self-triggered nodes a root pass set out to reach, checked by FinishRootPassRequests.
    private List<(UIElement Control, ComponentNode Node)>? _passTargets;
    // The ones among them that the walk up from their control can't lead to; see AddDetachedPaths.
    private List<(UIElement Control, ComponentNode Node, bool UnderRoot)>? _detachedTargets;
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
        // A callback that reconciles before it returns starts again at the root: outside the
        // providers, the ErrorBoundaries and the theme of the traversal that is under way.
        using var frame = componentOwner.IsInsideTraversal
            ? new RealizationFrame(componentOwner,
                ContextCapture.Of([], componentOwner._contextScope.ProviderGeneration), componentOwner._renderedHostTheme)
            : default;
        t_rerenderDepth++;
        // The perf RenderPass names the component that asked.
        try { Diagnostics.RenderPassRequests.InvokeAs(requester, requestRerender); }
        finally
        {
            t_rerenderDepth--;
            t_componentRequest = previous;
        }
    }

    // Not only during an entry: a fallback for a failed effect is mounted between them.
    private bool IsInsideTraversal => _entryDepth > 0 || _errorBoundaryDepth > 0 || _currentBoundary is not null
        || _contextScope.HasEntries || _ambientRequestedTheme != ElementTheme.Default;

    // For the recovery of a missed component: a component asked for it, not the root or the host.
    private static void InvokeAsComponentRequest(Action requestRender, Reconciler componentOwner)
    {
        var previous = t_componentRequest;
        t_componentRequest = componentOwner;
        try { requestRender(); }
        finally { t_componentRequest = previous; }
    }

    /// <summary>Called by the host for every render request.</summary>
    internal void NoteRenderRequest()
    {
        if (ConsumeComponentRequest(this))
            Interlocked.CompareExchange(ref _pendingRender, ComponentRequestMarker, null);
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
            MarkSelfTriggered(above.Node);
        }
    }

    /// <summary>
    /// Whether the root renders in the current pass although only components asked for it: one of
    /// them had its ancestors escalated, or the host shows error content and retries the root.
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
        bool componentOnly = ReferenceEquals(Interlocked.Exchange(ref _pendingRender, null), ComponentRequestMarker);
        bool escalated = _recoveryPending;
        _recoveryPending = false;
        // Holds unless the root is reused below.
        RootEscalated = componentOnly && !_resourceRefreshArmed;
        ClearPassTargets();
        ClearDirtyPath();
        CachedPageRestored = false;
        // A recovery has a component to find even when nothing asked since, and a new root output can
        // hold one that an earlier search gave up on.
        bool recovering = escalated;
        if (_componentRequestsSinceRootPass == 0 && !recovering && (componentOnly || _selfTriggeredNodes.Count == 0)) return false;
        _componentRequestsSinceRootPass = 0;
        lock (_selfTriggeredGate)
        {
            PruneSelfTriggeredNodes();
            // Escalating appends the ancestors; Reconcile adds their paths.
            int count = _selfTriggeredNodes.Count;
            for (int i = 0; i < count; i++)
            {
                var node = _selfTriggeredNodes[i];
                var control = node.Wrapper!;
                (_passTargets ??= new()).Add((control, node));
                bool underRoot = rootControl is null || AddDirtyPath(control, rootControl);
                bool again = !componentOnly && node.Search == DetachedSearch.GaveUp;
                if (again) node.Search = DetachedSearch.Outputs;
                bool searchUnderRoot = again || (recovering && (node.MissEscalated || node.Search == DetachedSearch.Outputs));
                if (underRoot && !searchUnderRoot && node.Search is DetachedSearch.None or DetachedSearch.Outputs)
                    node.Search = DetachedSearch.Overlays;
                if (!underRoot || searchUnderRoot)
                {
                    EscalateAncestors(node);
                    (_detachedTargets ??= new()).Add((control, node, underRoot));
                    escalated = true;
                }
            }
        }

        bool reuseRoot = componentOnly && allow && !escalated && rootControl is not null
            && !ForceFullRenderPending && !HotReloadRetryPending && !_resourceRefreshArmed;
        if (reuseRoot) RootEscalated = false;
        return reuseRoot;
    }

    // The controls of _dirtyAncestorPath whose walk ended above the tree without meeting the
    // root (open flyout or popup content). Rare, so created on first use.
    private HashSet<UIElement>? _dirtyPathOffRoot;

    private void ClearDirtyPath()
    {
        _dirtyAncestorPath?.Clear();
        _dirtyPathChildren?.Clear();
        _dirtyPathOffRoot?.Clear();
        _outerAnchors?.Clear();
        _visitOutput = false;
    }

    /// <summary>
    /// Adds <paramref name="control"/> and its ancestors up to <paramref name="root"/> to the
    /// dirty-ancestor path. Returns whether it is under <paramref name="root"/>.
    /// </summary>
    private bool AddDirtyPath(UIElement control, UIElement? root)
    {
        var path = _dirtyAncestorPath ??= new();
        var edges = _dirtyPathChildren ??= new();
        // Already on the path of a component below it, which was walked all the way.
        if (!path.Add(control)) return !IsOffRoot(control);
        // The control itself is on the path too: the update of the element that owns it has to
        // reach the component.
        var child = control;
        bool underRoot;
        while (true)
        {
            if (ReferenceEquals(child, root))
            {
                underRoot = true;
                break;
            }
            if (VisualTreeHelper.GetParent(child) is not UIElement parent)
            {
                underRoot = false;
                break;
            }
            // Before the early-out: a second component joining a walked path still enters it
            // through a child of its own.
            AddDirtyPathChild(edges, parent, child);
            if (!path.Add(parent))
            {
                underRoot = !IsOffRoot(parent);
                break;
            }
            child = parent;
        }
        if (!underRoot)
        {
            _dirtyPathOffRoot ??= new();
            for (UIElement? cursor = control; cursor is not null && _dirtyPathOffRoot.Add(cursor);)
                cursor = VisualTreeHelper.GetParent(cursor) as UIElement;
        }
        return underRoot;

        bool IsOffRoot(UIElement walked) => _dirtyPathOffRoot is { } offRoot && offRoot.Contains(walked);
    }

    /// <summary>
    /// Builds the dirty-ancestor path of a top-level <see cref="Reconcile"/>: the controls from
    /// each self-triggered component up to <paramref name="rootControl"/>. Update's skip checks
    /// let the pass through them, so it reaches the component even when every element above it is
    /// unchanged. In a host pass <see cref="BeginRootPassRequests"/> has added most of them already.
    /// </summary>
    private void PopulateDirtyAncestorPath(UIElement? rootControl)
    {
        lock (_selfTriggeredGate)
        {
            PruneSelfTriggeredNodes();
            foreach (var node in _selfTriggeredNodes)
                AddDirtyPath(node.Wrapper!, rootControl);
        }
        if (rootControl is not null && _detachedTargets is { Count: > 0 }) AddDetachedPaths(rootControl);
    }

    /// <summary>
    /// Called by a host after its root reconcile. A node the pass set out to reach that is still
    /// mounted and was never reconciled (a container that kept it off the dirty path) has its
    /// ancestors marked, once, and <paramref name="requestRender"/> (the host's request) is
    /// called for the full render that reaches it. That pass searches the ancestors' outputs for it
    /// (<see cref="AddDetachedPaths"/>), since a reused element there would keep it from the node
    /// again, unless that search has already failed on the same outputs.
    /// </summary>
    internal void FinishRootPassRequests(Action requestRender)
    {
        if (_passTargets is not { Count: > 0 } targets) return;
        bool missed = false;
        foreach (var (control, node) in targets)
        {
            if (!node.SelfTriggered || node.ReconciledPass == _rootPassId) continue;
            if (!_componentNodes.TryGetValue(control, out var live) || !ReferenceEquals(live, node)) continue;
            int version = AncestorOutputVersion(node);
            if (CachedPageRestored || (node.Search == DetachedSearch.GaveUp && node.GaveUpAt != version))
            {
                node.Search = DetachedSearch.Outputs;
                node.MissEscalated = false;
            }
            else
            {
                node.Search = node.Search is DetachedSearch.Overlays or DetachedSearch.None ? DetachedSearch.Outputs : DetachedSearch.GaveUp;
            }
            node.GaveUpAt = version;
            if (node.MissEscalated) continue;
            node.MissEscalated = true;
            EscalateAncestors(node);
            DebugScopedRenderMisses++;
            _logger?.LogDebug("A component's state change was not reached by the render pass; re-rendering its ancestors");
            missed = true;
        }
        ClearPassTargets();
        if (!missed) return;

        _recoveryPending = true;
        InvokeAsComponentRequest(requestRender, this);
    }

    private void ClearPassTargets()
    {
        _passTargets?.Clear();
        _detachedTargets?.Clear();
    }

    // ── Components outside the visual tree (issue #1964) ────────────────

    /// <summary>How a root pass looks for a component that isn't under the root control.</summary>
    internal enum DetachedSearch : byte
    {
        /// <summary>In the content of flyouts, tooltips, popups and dialogs.</summary>
        Overlays,
        /// <summary>
        /// Nowhere: no overlay on a control in the visual tree leads to it. Passes reach it anyway,
        /// as long as nothing above it is reused.
        /// </summary>
        None,
        /// <summary>
        /// Everywhere in the outputs of the components above it. A pass has missed it, so a reused
        /// element there keeps it from being reached.
        /// </summary>
        Outputs,
        /// <summary>
        /// Updating everything in the outputs didn't reach it either: it isn't in the tree now (a
        /// page a NavigationHost keeps cached, a recycled list row), or a custom control doesn't
        /// update it. Not looked for until one of those outputs changes.
        /// </summary>
        GaveUp,
    }

    /// <summary>
    /// A NavigationHost put a cached page back in the tree in this pass, after the pass looked for the
    /// components that set state while it was away.
    /// </summary>
    internal bool CachedPageRestored { get; set; }

    // While set, nothing in the output being reconciled is skipped. Holds for one component's
    // output, or the root's (see ComponentNode.VisitOutput).
    private bool _visitOutput;

    /// <summary>Passes that looked at the content of every overlay for a component.</summary>
    internal int DebugOverlayScans { get; set; }

    // Changes when a component above the node renders for a reason of its own. The root isn't
    // counted: BeginRootPassRequests looks again when it renders.
    private int AncestorOutputVersion(ComponentNode node)
    {
        int version = 0;
        for (var parent = node.Rerender?.Parent;
             parent?.Target is ComponentRerender above && above.Owner == this;
             parent = above.Parent)
            version += above.Node.OutputVersion;
        return version;
    }

    // For a control with an overlay that is itself in overlay content: the control holding that one.
    private Dictionary<UIElement, UIElement>? _outerAnchors;

    /// <summary>
    /// Completes the dirty-ancestor path of the components that aren't under
    /// <paramref name="root"/>: overlay content, and content its control hasn't put in the visual
    /// tree (a collapsed Expander, an unselected tab). WinUI reports no parent for a control outside
    /// the live tree, and an open flyout's leads to the popup root, so the walk up from the
    /// component stops short. This looks down from the controls that could hold it instead.
    /// </summary>
    private void AddDetachedPaths(UIElement root)
    {
        var visited = new HashSet<UIElement>();
        // A page can have an overlay on every row, so look at all of them only for a component not
        // found in one before.
        bool scan = false;
        foreach (var (control, node, _) in _detachedTargets!)
        {
            if (node.Search == DetachedSearch.Overlays
                && !(node.OverlayAnchor is { } anchor && _overlayAnchors.TryGetValue(anchor, out var overlays)
                    && OverlaysLeadToDirtyPath((FrameworkElement)anchor, overlays, visited, anchor)
                    && visited.Contains(control) && AddDirtyPath(anchor, root)))
                scan = true;
        }
        if (scan)
        {
            DebugOverlayScans++;
            foreach (var (anchor, overlays) in _overlayAnchors)
            {
                if (OverlaysLeadToDirtyPath((FrameworkElement)anchor, overlays, visited, anchor))
                    AddDirtyPath(anchor, root);
            }
            foreach (var (control, node, _) in _detachedTargets)
            {
                if (node.Search != DetachedSearch.Overlays) continue;
                // A flyout in a flyout is reached through the outer one.
                var anchor = visited.Contains(control) ? node.OverlayAnchor : null;
                while (anchor is not null && _outerAnchors is { } outer && outer.TryGetValue(anchor, out var next)) anchor = next;
                if (anchor is not null && AddDirtyPath(anchor, root)) node.OverlayAnchor = anchor;
                else node.Search = DetachedSearch.None;
            }
        }

        bool searched = false;
        foreach (var (control, node, underRoot) in _detachedTargets)
        {
            if (node.Search != DetachedSearch.Outputs) continue;
            if (!searched)
            {
                searched = true;
                visited.Clear();
                LeadsToDirtyPath(root, visited, anchor: null);
            }
            // Under a custom control that doesn't say which children it has, or in the visual tree
            // somewhere else than where the control that owns it is.
            if (underRoot || !visited.Contains(control)) VisitAncestorOutputs(node);
        }
    }

    /// <summary>
    /// Whether <paramref name="control"/> is on the dirty-ancestor path or has something below it
    /// that is, in which case it is added along with the controls between. <paramref name="anchor"/>
    /// is the control whose overlay content is being searched, if any.
    /// </summary>
    private bool LeadsToDirtyPath(UIElement control, HashSet<UIElement> visited, UIElement? anchor)
    {
        var path = _dirtyAncestorPath!;
        // A child can be reported twice, by its control's type and by its handler.
        if (!visited.Add(control)) return path.Contains(control);
        // The components above a detached one are all self-triggered (EscalateAncestors).
        if (_componentNodes.TryGetValue(control, out var node))
        {
            if (!node.SelfTriggered) return path.Contains(control);
            if (anchor is not null) node.OverlayAnchor = anchor;
        }
        return ChildrenLeadToDirtyPath(control, visited, anchor);
    }

    // Separate so that a control LeadsToDirtyPath answers without looking below allocates no closure.
    private bool ChildrenLeadToDirtyPath(UIElement control, HashSet<UIElement> visited, UIElement? anchor)
    {
        var path = _dirtyAncestorPath!;
        // Overlay content is not a child of its control, so it adds no edge.
        bool leads = false;
        Action<UIElement> visitChild = VisitChild;
        if (_overlayAnchors.TryGetValue(control, out var overlays))
        {
            if (anchor is not null) (_outerAnchors ??= new())[control] = anchor;
            leads = OverlaysLeadToDirtyPath((FrameworkElement)control, overlays, visited, anchor);
        }
        try { VisitMountedChildControls(control, visitChild); }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Runs a custom handler's child accessors, outside any ErrorBoundary around the control.
            // One that keeps failing fails the control's update too, where the boundary catches it.
            _logger?.LogDebug(ex, "Could not read the children of a {Control} while looking for a component", control.GetType().Name);
        }
        switch (control)
        {
            case WinUI.RichTextBlock richText:
                VisitInlineUIChildren(richText, visitChild);
                break;
            case WinUI.TabView tabs:
                foreach (var tab in tabs.TabItems.OfType<UIElement>()) VisitChild(tab);
                break;
            // Pivot, FlipView. With an ItemsSource, the items are data.
            case WinUI.ItemsControl { ItemsSource: null } items:
                foreach (var item in items.Items.OfType<UIElement>()) VisitChild(item);
                break;
        }
        if (leads) path.Add(control);
        return leads || path.Contains(control);

        void VisitChild(UIElement child)
        {
            if (!LeadsToDirtyPath(child, visited, anchor)) return;
            leads = true;
            AddDirtyPathChild(_dirtyPathChildren!, control, child);
        }
    }

    private bool OverlaysLeadToDirtyPath(FrameworkElement holder, OverlayContent overlays, HashSet<UIElement> visited, UIElement? anchor)
    {
        bool leads = false;
        // Never matches, so that it looks at all of the content.
        AnyOverlayContent(holder, overlays, content =>
        {
            leads |= LeadsToDirtyPath(content, visited, anchor);
            return false;
        });
        return leads;
    }

    private void VisitAncestorOutputs(ComponentNode node)
    {
        for (var parent = node.Rerender?.Parent;
             parent?.Target is ComponentRerender above && above.Owner == this;
             parent = above.Parent)
            above.Node.VisitOutput = true;
        _visitOutput = true;
    }
}
