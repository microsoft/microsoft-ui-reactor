using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;

namespace Microsoft.UI.Reactor.Core.Diagnostics;

/// <summary>
/// Shared plumbing for <see cref="ReactorEventSource.ComponentRendered"/>: the enable
/// gate, the instance-id counter and the reason vocabulary. Deliberately free of WinUI
/// types so the classification and gate are unit-testable headless; the UIElement
/// registry lives in <see cref="ComponentRenderControls"/>.
/// </summary>
internal static class ComponentRenderTrace
{
    /// <summary>The <c>reason</c> payload values. Stable wire tokens — never rename.</summary>
    internal static class Reasons
    {
        /// <summary>First render of a newly mounted component (or a host's first root render).</summary>
        public const string Mount = "mount";

        /// <summary>
        /// This component asked for the update: one of its hooks changed state (or a
        /// control/resource it renders asked for a re-render). Its ancestors skip their
        /// renders, or report <see cref="Escalated"/> when Reactor has to render them. A host
        /// root reports it whenever it renders outside a forced or escalated pass, including
        /// the requests the host makes itself (theme, high-contrast or animation-setting
        /// changes).
        /// </summary>
        public const string State = "state";

        /// <summary>
        /// Reactor rendered this component (or host root) for a change below it, not for its own
        /// state: to reach content the pass can't reach from the root control, such as a flyout
        /// or popup, or a component a pass missed, or to retry a render that shows an error
        /// fallback and would otherwise be skipped. When its own state changed too it reports
        /// <see cref="State"/>. Except for that retry, which follows the memo gate, it wins over
        /// <see cref="Props"/>, <see cref="Context"/> and <see cref="Parent"/>: Reactor doesn't
        /// check those for a component it renders anyway.
        /// </summary>
        public const string Escalated = "escalated";

        /// <summary>The parent re-rendered and this component's props (or a <c>Memo</c>'s dependencies) changed.</summary>
        public const string Props = "props";

        /// <summary>The parent re-rendered and a context value this component consumes changed.</summary>
        public const string Context = "context";

        /// <summary>
        /// The parent re-rendered and this component has no memo gate that could skip it
        /// (a function component, or a propless <c>Component</c> whose
        /// <c>ShouldUpdate()</c> returned true). A function component whose consumed
        /// context changed reports <see cref="Context"/> instead.
        /// </summary>
        public const string Parent = "parent";

        /// <summary>
        /// Re-rendered during a hot-reload pass (forced or not, whatever else changed), or by
        /// the retry a host schedules after a hot-reload hook-order recovery. A component
        /// first created during the pass is a new instance and reports <see cref="Mount"/>.
        /// </summary>
        public const string HotReload = "hotReload";

        /// <summary>A full re-render was forced outside hot reload (e.g. the reset-all-state escape hatch).</summary>
        public const string Forced = "forced";
    }

    /// <summary>Keyword mask of the event; enabling either bit enables it.</summary>
    internal const EventKeywords Mask =
        ReactorEventSource.Keywords.Render | ReactorEventSource.Keywords.RenderDetail;

    /// <summary>
    /// The single check every render path makes. With no listener this is the
    /// EventSource's own enabled-field test, so the disabled cost is one call that
    /// reads a bool and returns.
    /// </summary>
    internal static bool IsEnabled
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => ReactorEventSource.Log.IsEnabled(EventLevel.Verbose, Mask);
    }

    private static long s_nextId;

    /// <summary>Process-unique, never reused, never 0.</summary>
    internal static long NextId() => Interlocked.Increment(ref s_nextId);

    internal static long ElapsedMicroseconds(long startTimestamp)
        => (long)((global::System.Diagnostics.Stopwatch.GetTimestamp() - startTimestamp)
            * 1_000_000.0 / global::System.Diagnostics.Stopwatch.Frequency);

    /// <summary>
    /// Reason for a render on the reconciler's UPDATE path.
    /// </summary>
    /// <param name="forced">The pass was a forced full render (memo gates bypassed).</param>
    /// <param name="hotReloadPass">A hot-reload update pass is open.</param>
    /// <param name="selfTriggered">The node was marked for a render, by its own request or an escalation.</param>
    /// <param name="escalated">Only an escalation marked it (<see cref="Reasons.Escalated"/>).</param>
    /// <param name="memoReason">What the memo gate found when it let the render through, or null when there is no gate.</param>
    internal static string ClassifyUpdate(bool forced, bool hotReloadPass, bool selfTriggered, bool escalated, string? memoReason)
    {
        // Every render of a hot-reload pass is hot reload, whether or not the host forced it.
        if (hotReloadPass) return Reasons.HotReload;
        if (forced) return Reasons.Forced;
        if (selfTriggered) return escalated ? Reasons.Escalated : Reasons.State;
        return memoReason ?? Reasons.Parent;
    }

    /// <summary>Reason for a host's ROOT component render.</summary>
    internal static string ClassifyRoot(bool firstRender, bool hotReloadRender, bool forcePending, bool escalated)
    {
        if (firstRender) return Reasons.Mount;
        if (hotReloadRender) return Reasons.HotReload;
        if (forcePending) return Reasons.Forced;
        return escalated ? Reasons.Escalated : Reasons.State;
    }
}

/// <summary>
/// Two-way map between <c>componentId</c> values carried by
/// <see cref="ReactorEventSource.ComponentRendered"/> and the realized control whose
/// bounds are that component's. Populated only while the event is enabled, so a
/// process nobody is inspecting never touches it.
///
/// <para>Generic so the bookkeeping is testable headless with plain objects; the
/// runtime instance is <see cref="ComponentRenderControls.Registry"/>.</para>
///
/// <para>Controls are held weakly in the id → control direction. The control → id
/// direction is a slot on the control itself, reached through the accessors passed
/// in: at runtime that is <see cref="Reconciler.ReactorState"/> on the attached DP,
/// so every managed wrapper WinRT projects over the same native control sees the
/// same id (a table keyed by wrapper would miss once the wrapper is re-projected).
/// Ids are dropped explicitly when a component unmounts (a component wrapper may be
/// pooled and later reused by an unrelated element, so a stale control → id entry
/// would misattribute), and dead weak entries are swept as the table grows.</para>
/// </summary>
internal sealed class ComponentControlRegistry<TControl> where TControl : class
{
    private const int MinPruneThreshold = 256;

    private readonly Lock _gate = new();
    private readonly Dictionary<long, WeakReference<TControl>> _byId = new();
    private readonly Func<TControl, long> _readId;
    private readonly Action<TControl, long> _writeId;
    private int _pruneAt = MinPruneThreshold;

    /// <param name="readId">Reads the control's id slot; 0 when unset.</param>
    /// <param name="writeId">Writes the control's id slot; 0 clears it.</param>
    public ComponentControlRegistry(Func<TControl, long> readId, Action<TControl, long> writeId)
    {
        _readId = readId;
        _writeId = writeId;
    }

    /// <summary>
    /// Records that <paramref name="id"/> currently renders into <paramref name="control"/>.
    /// A null control clears the id → control direction. When
    /// <paramref name="mapControlToId"/> is false only id → control is recorded (a host
    /// root's content control can also be a child component's wrapper, whose own id
    /// must keep winning the reverse lookup).
    /// </summary>
    public void Track(long id, TControl? control, bool mapControlToId)
    {
        if (id == 0) return;
        lock (_gate)
        {
            if (control is null)
            {
                _byId.Remove(id);
                return;
            }

            if (_byId.TryGetValue(id, out var weak))
            {
                if (!weak.TryGetTarget(out var current) || !ReferenceEquals(current, control))
                {
                    // Retargeted (e.g. a realized-replacement adoption): the previous
                    // control must stop answering TryGetId with this id.
                    if (current is not null && _readId(current) == id) _writeId(current, 0);
                    weak.SetTarget(control);
                }
            }
            else
            {
                _byId[id] = new WeakReference<TControl>(control);
                if (_byId.Count >= _pruneAt) Prune();
            }

            if (mapControlToId) _writeId(control, id);
        }
    }

    /// <summary>Drops <paramref name="id"/>, and the reverse entry if it still names this id.</summary>
    public void Forget(long id, TControl? control)
    {
        if (id == 0) return;
        lock (_gate)
        {
            _byId.Remove(id);
            if (control is not null && _readId(control) == id)
                _writeId(control, 0);
        }
    }

    public TControl? Resolve(long id)
    {
        if (id == 0) return null;
        lock (_gate)
            return _byId.TryGetValue(id, out var weak) && weak.TryGetTarget(out var control) ? control : null;
    }

    public bool TryGetId(TControl control, out long id)
    {
        lock (_gate)
            id = _readId(control);
        return id != 0;
    }

    internal int CountForTests
    {
        get { lock (_gate) return _byId.Count; }
    }

    internal void PruneForTests()
    {
        lock (_gate) Prune();
    }

    /// <summary>Clears the weak target of <paramref name="id"/>, as if its control had been collected.</summary>
    internal void ExpireForTests(long id)
    {
        lock (_gate)
        {
            if (_byId.TryGetValue(id, out var weak)) weak.SetTarget(null!);
        }
    }

    private void Prune()
    {
        List<long>? dead = null;
        foreach (var (id, weak) in _byId)
        {
            if (!weak.TryGetTarget(out _)) (dead ??= new()).Add(id);
        }
        if (dead is not null)
        {
            foreach (var id in dead) _byId.Remove(id);
        }
        _pruneAt = Math.Max(MinPruneThreshold, _byId.Count * 2);
    }
}

/// <summary>Runtime instance of <see cref="ComponentControlRegistry{TControl}"/>.</summary>
internal static class ComponentRenderControls
{
    internal static readonly ComponentControlRegistry<Microsoft.UI.Xaml.UIElement> Registry = new(ReadId, WriteId);

    // Component wrappers are Borders, so the id slot lives on ReactorState. A
    // non-FrameworkElement control has no slot and is never reverse-mapped.
    private static long ReadId(Microsoft.UI.Xaml.UIElement control)
        => control is Microsoft.UI.Xaml.FrameworkElement fe && Reconciler.TryGetReactorState(fe, out var state)
            ? state.ComponentDiagnosticId
            : 0;

    private static void WriteId(Microsoft.UI.Xaml.UIElement control, long id)
    {
        if (control is not Microsoft.UI.Xaml.FrameworkElement fe) return;
        if (id != 0) Reconciler.GetOrCreateReactorState(fe).ComponentDiagnosticId = id;
        else if (Reconciler.TryGetReactorState(fe, out var state)) state.ComponentDiagnosticId = 0;
    }

    /// <summary>
    /// Emits <see cref="ReactorEventSource.ComponentRendered"/> for a host's ROOT
    /// component (which the host renders itself, outside the reconciler) — including a
    /// render that threw, as a child component's does. Assigns the root's id on first
    /// use and marks the root rendered. Must run before Reconcile consumes the host's
    /// pending force flag. The id → control mapping is recorded by the host after
    /// reconcile, once the root content control exists.
    /// </summary>
    /// <returns>Whether the event is enabled.</returns>
    internal static bool TraceRootRendered(
        ref long rootId, ref bool rootRendered, string componentName,
        bool hotReloadRender, bool forcePending, double elapsedMilliseconds, RenderContext? context = null,
        bool escalated = false)
        => TraceRootRendered(ref rootId, ref rootRendered, root: null, componentName,
            hotReloadRender, forcePending, elapsedMilliseconds, context, escalated);

    /// <summary>
    /// As the other overload, but names <paramref name="root"/> (null for a render-function root)
    /// only when the event is enabled. A non-null <paramref name="componentName"/> overrides it.
    /// </summary>
    internal static bool TraceRootRendered(
        ref long rootId, ref bool rootRendered, Component? root, string? componentName,
        bool hotReloadRender, bool forcePending, double elapsedMilliseconds, RenderContext? context,
        bool escalated)
    {
        bool firstRender = !rootRendered;
        rootRendered = true;
        if (!ComponentRenderTrace.IsEnabled) return false;
        if (rootId == 0) rootId = context?.EnsureDiagnosticId() ?? ComponentRenderTrace.NextId();
        ReactorEventSource.Log.ComponentRendered(
            componentName ?? ComponentNames.ForRoot(root),
            rootId,
            ComponentRenderTrace.ClassifyRoot(firstRender, hotReloadRender, forcePending, escalated),
            (long)(elapsedMilliseconds * 1000.0));
        return true;
    }
}

/// <summary>
/// A host's ROOT-component bookkeeping for <see cref="ReactorEventSource.ComponentRendered"/>,
/// shared by <c>ReactorHost</c> and <c>ReactorHostControl</c> so the two hosts cannot drift.
/// </summary>
internal sealed class RootRenderDiagnostics
{
    // componentId of the root; 0 until the root first renders while the event is enabled.
    private long _id;
    // False until the current root has rendered once (reason "mount").
    private bool _rendered;
    // The next root render is the retry a host schedules after a hot-reload hook-order
    // recovery; that retry runs outside the hot-reload pass but is still hot reload.
    private bool _hotReloadRetry;

    internal long IdForTests => _id;

    // The perf name of a render-function root, resolved on its first traced render and kept for
    // the root's lifetime (a new root gets a new instance, or Reset).
    private string? _perfFunctionName;

    /// <summary>A new (or disposed) root is a new component instance: fresh id, next render is "mount".</summary>
    public void Reset()
    {
        if (_id != 0) ComponentRenderControls.Registry.Forget(_id, null);
        _id = 0;
        _rendered = false;
        _hotReloadRetry = false;
        _perfFunctionName = null;
    }

    /// <summary>
    /// Drops the root's id → control mapping when the root is retired. The id itself is kept,
    /// so a render of the retired root still in progress reports under it.
    /// </summary>
    public void Forget()
    {
        if (_id != 0) ComponentRenderControls.Registry.Forget(_id, null);
    }

    /// <summary>Marks the next root render as a hot-reload hook-order retry (reported as <c>hotReload</c>).</summary>
    public void MarkHotReloadRetry() => _hotReloadRetry = true;

    /// <summary>See <see cref="ComponentRenderControls.TraceRootRendered"/>. Returns whether the event is enabled.</summary>
    public bool TraceRendered(string componentName, bool hotReloadRender, bool forcePending, double elapsedMilliseconds,
        RenderContext? context = null, bool escalated = false)
        => TraceRendered(root: null, componentName, hotReloadRender, forcePending, elapsedMilliseconds, context, escalated);

    /// <summary>
    /// Reports a render of <paramref name="root"/> (null for a render-function root), whose name is
    /// resolved only when the event is enabled. Returns whether it is.
    /// </summary>
    public bool TraceRendered(Component? root, bool hotReloadRender, bool forcePending, double elapsedMilliseconds,
        RenderContext? context, bool escalated)
        => TraceRendered(root, componentName: null, hotReloadRender, forcePending, elapsedMilliseconds, context, escalated);

    private bool TraceRendered(Component? root, string? componentName, bool hotReloadRender, bool forcePending,
        double elapsedMilliseconds, RenderContext? context, bool escalated)
    {
        bool hotReload = hotReloadRender || _hotReloadRetry;
        _hotReloadRetry = false;
        return ComponentRenderControls.TraceRootRendered(
            ref _id, ref _rendered, root, componentName, hotReload, forcePending, elapsedMilliseconds, context, escalated);
    }

    /// <summary>
    /// The root's componentId for the perf spans, assigned on first use. Taken from the root's
    /// <paramref name="context"/> when it has one, so it matches the id its state changes report.
    /// </summary>
    public long EnsureId(RenderContext? context)
    {
        if (_id == 0) _id = context?.EnsureDiagnosticId() ?? ComponentRenderTrace.NextId();
        return _id;
    }

    /// <summary>
    /// The reason the next <see cref="TraceRendered"/> will report, without consuming it — for
    /// the perf span that starts before the root renders.
    /// </summary>
    public string PeekReason(bool hotReloadRender, bool forcePending, bool escalated = false)
        => ComponentRenderTrace.ClassifyRoot(!_rendered, hotReloadRender || _hotReloadRetry, forcePending, escalated);

    /// <summary>
    /// Starts the root's perf <c>ComponentRender</c> span: its Render(), the reconcile and the
    /// commit into the host (the root's effects get their own <c>Effects</c> span). The caller
    /// checks <see cref="ReactorPerfTrace.ComponentEnabled"/>. <paramref name="root"/> is the
    /// class root, or null for a render-function root (<paramref name="renderFunc"/>) whose hooks
    /// live in <paramref name="funcContext"/>. <paramref name="mountSite"/> is where app code
    /// mounted the root, when source mapping recorded it.
    /// </summary>
    public ReactorPerfTrace.ComponentSpan BeginPerfSpan(Component? root, RenderContext? funcContext, Delegate? renderFunc,
        SourceLocation? mountSite, bool hotReloadRender, bool forcePending, bool escalated = false)
        => ReactorPerfTrace.ComponentSpan.Begin(
            (ulong)EnsureId(root?.Context ?? funcContext),
            PerfName(root, renderFunc),
            PeekReason(hotReloadRender, forcePending, escalated),
            mountSite);

    /// <summary>
    /// The root's name on the perf spans: a class root's type name, or the render function's
    /// display name (<see cref="ComponentNames.ForRenderFunction(Delegate, string)"/>), resolved once per root.
    /// </summary>
    public string PerfName(Component? root, Delegate? renderFunc)
        => root is not null
            ? ComponentNames.For(root, element: null)
            : _perfFunctionName ??= ComponentNames.ForRenderFunction(renderFunc, ComponentNames.RootRenderFunctionFallback);

    /// <summary>
    /// Starts a host pass on the perf provider: while the Pass keyword is on
    /// (<paramref name="perfPass"/>) writes the <c>RenderPass</c> Start (<see cref="WritePassStart"/>);
    /// otherwise drops requests a session noted before it stopped
    /// (<see cref="RenderPassRequests.DiscardStale"/>). Both hosts call it, so they cannot drift.
    /// </summary>
    public void BeginPass(bool perfPass, ulong hostId, RenderPassRequests requests,
        Component? root, RenderContext? funcContext, Delegate? renderFunc)
    {
        if (perfPass)
            WritePassStart(hostId, requests, root, funcContext, renderFunc);
        else
            requests.DiscardStale();
    }

    /// <summary>
    /// Writes a host's <c>RenderPass</c> Start, naming the component whose request scheduled the
    /// pass (see <see cref="RenderPassRequests"/>). The caller checks
    /// <see cref="ReactorPerfTrace.PassEnabled"/>. Called on the host's live root diagnostics:
    /// the root's own requests claim with this instance (<see cref="RequestFromRoot"/>), so a
    /// request from a root that has since been replaced names nobody. <paramref name="root"/>,
    /// <paramref name="funcContext"/> and <paramref name="renderFunc"/> are the live root.
    /// </summary>
    public void WritePassStart(ulong hostId, RenderPassRequests requests,
        Component? root, RenderContext? funcContext, Delegate? renderFunc)
    {
        object? requester = requests.Take(out uint count);
        ulong requesterId = 0;
        string requesterName = "";
        if (requester is Reconciler.ComponentNode node)
        {
            requesterId = (ulong)node.EnsureDiagnosticId();
            requesterName = Reconciler.PerfComponentName(node, node.Element);
        }
        else if (ReferenceEquals(requester, this) && (root is not null || funcContext is not null))
        {
            requesterId = (ulong)EnsureId(root?.Context ?? funcContext);
            requesterName = PerfName(root, renderFunc);
        }
        ReactorPerfTrace.RenderPassStart(hostId, requesterId, requesterName, count);
    }

    /// <summary>
    /// Runs a re-render request the root component's own hooks made (<paramref name="request"/>
    /// goes on to the host), attributed to this root on the next <c>RenderPass</c> Start.
    /// </summary>
    public void RequestFromRoot(Action request) => RenderPassRequests.InvokeAs(this, request);

    /// <summary>The root's perf <c>Effects</c> span, or an inactive one while the <c>Pass</c> keyword is off.</summary>
    public ReactorPerfTrace.EffectsSpan BeginEffectsPerfSpan(RenderContext? context)
        => ReactorPerfTrace.PassEnabled ? ReactorPerfTrace.EffectsSpan.Begin(EnsureId(context)) : default;

    /// <summary>
    /// Keeps the root's id pointing at the control now standing in for its content (the
    /// reconciled root, or the error panel when Render() or the pass threw). Never the
    /// reverse direction: that control is often also a child component's wrapper, whose
    /// own id must keep winning. Called on every content change: while the event is off
    /// the old mapping is dropped instead, so it can never name a control that left the
    /// screen; the next traced render maps it again. A no-op until the root has an id.
    /// </summary>
    public void TrackContent(Microsoft.UI.Xaml.UIElement? control)
    {
        if (_id == 0) return;
        if (ComponentRenderTrace.IsEnabled)
            ComponentRenderControls.Registry.Track(_id, control, mapControlToId: false);
        else
            ComponentRenderControls.Registry.Forget(_id, null);
    }
}
