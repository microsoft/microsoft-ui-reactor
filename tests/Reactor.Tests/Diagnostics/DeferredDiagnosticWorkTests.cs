using System.Diagnostics.Tracing;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Navigation;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Diagnostics;

/// <summary>
/// Diagnostic payloads are built only for an enabled event, while the bookkeeping beside them runs
/// either way. A generic name is cached when it is first built, so the cache shows whether a
/// disabled event asked for one.
/// </summary>
[Collection(ReactorPerfTraceCollection.Name)]
public sealed class DeferredDiagnosticWorkTests
{
    private sealed class Root<T> : Component
    {
        public override Element Render() => new EmptyElement();
    }

    private sealed class Route<T>;

    private sealed record Transition<T> : NavigationTransition;

    private static bool NameWasBuilt(Component root) =>
        ComponentNames.s_genericNames.TryGetValue(root.GetType(), out _);

    [Fact]
    public void RootRender_WithTracingOff_ConsumesFirstRenderAndRetry_WithoutBuildingTheName()
    {
        Assert.False(ComponentRenderTrace.IsEnabled);
        var root = new Root<int>();
        var diagnostics = new RootRenderDiagnostics();

        Assert.False(Trace(diagnostics, root));
        diagnostics.MarkHotReloadRetry();
        Assert.False(Trace(diagnostics, root));
        Assert.False(NameWasBuilt(root));
        Assert.Equal(0, diagnostics.IdForTests);

        using var collector = ReactorTraceCollector.Capture(
            EventLevel.Verbose, ReactorEventSource.Keywords.RenderDetail);
        Assert.True(Trace(diagnostics, root));
        diagnostics.Reset();
        Assert.True(Trace(diagnostics, root: null));

        var events = collector.ByName(nameof(ReactorEventSource.ComponentRendered)).ToList();
        Assert.Equal(new object?[] { "Root<Int32>", "FuncElement" }, events.Select(e => e.Payload[0]));
        Assert.Equal(new object?[] { "state", "mount" }, events.Select(e => e.Payload[2]));
        Assert.All(events, e => Assert.Equal(1500L, e.Payload[3]));

        static bool Trace(RootRenderDiagnostics diagnostics, Component? root) => diagnostics.TraceRendered(
            root, hotReloadRender: false, forcePending: false, elapsedMilliseconds: 1.5, context: null, escalated: false);
    }

    [Fact]
    public void RenderError_BuildsTheNameOnlyWhenEnabled()
    {
        Assert.False(ReactorEventSource.Log.IsEnabled(EventLevel.Error, ReactorEventSource.Keywords.Errors));
        var child = new Root<long>();
        var root = new Root<short>();
        var ex = new InvalidOperationException();

        Reconciler.EmitRenderError(child, element: null, ex);
        Reconciler.EmitRootRenderError(root, ex);
        Assert.False(NameWasBuilt(child));
        Assert.False(NameWasBuilt(root));

        using var collector = ReactorTraceCollector.Capture(EventLevel.Error, ReactorEventSource.Keywords.Errors);
        Reconciler.EmitRenderError(child, element: null, ex);
        Reconciler.EmitRenderError(null, new FuncElement(static _ => new EmptyElement()), ex);
        Reconciler.EmitRootRenderError(root, ex);
        Reconciler.EmitRootRenderError(root: null, ex);

        Assert.Equal(
            new object?[] { "Root<Int64>", "FuncElement", "Root<Int16>", "FuncElement" },
            collector.ByName(nameof(ReactorEventSource.RenderError)).Select(e => e.Payload[0]));
    }

    [Fact]
    public void Navigation_WithTracingOff_BuildsNoRouteTemplate()
    {
        Assert.False(ReactorEventSource.Log.IsEnabled(EventLevel.Informational, ReactorEventSource.Keywords.Navigation));
        // Each Type builds its name once, so every call needs a type of its own.
        NavigateAll(new Route<string>(), new Route<object>(), new Route<Version>(), new Route<Uri>(), new Route<Random>(), new Route<Type>(),
            new Transition<string>(), new Transition<object>());

        object[] routes = [new Route<Action>(), new Route<Array>(), new Route<Delegate>(), new Route<Exception>(), new Route<Attribute>(), new Route<Enum>()];
        NavigationTransition[] transitions = [new Transition<Action>(), new Transition<Array>()];
        long before = GC.GetAllocatedBytesForCurrentThread();
        NavigateAll(routes[0], routes[1], routes[2], routes[3], routes[4], routes[5], transitions[0], transitions[1]);
        long tracedOff = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var route in routes) _ = route.GetType().FullName;
        foreach (var transition in transitions) _ = transition.GetType().Name;
        long templates = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(0, tracedOff);
        Assert.True(templates > 0, "the route types must still have their names to build");

        static void NavigateAll(object requested, object completed, object cancelled, object hit, object miss, object evicted,
            NavigationTransition started, NavigationTransition ended)
        {
            NavigationDiagnostics.OnNavigationRequested(requested, requested, NavigationMode.Push);
            NavigationDiagnostics.OnNavigationCompleted(completed, completed, NavigationMode.Push);
            NavigationDiagnostics.OnNavigationCancelled(cancelled, cancelled, NavigationMode.Push, "guard");
            NavigationDiagnostics.OnCacheHit(hit);
            NavigationDiagnostics.OnCacheMiss(miss);
            NavigationDiagnostics.OnCacheEviction(evicted);
            NavigationDiagnostics.OnTransitionStarted(started, NavigationMode.Push);
            NavigationDiagnostics.OnTransitionCompleted(ended, NavigationMode.Push);
        }
    }

    [Fact]
    public void Navigation_WithTracingOff_StillRaisesTheClrEvents()
    {
        Assert.False(ReactorEventSource.Log.IsEnabled(EventLevel.Informational, ReactorEventSource.Keywords.Navigation));
        var route = new Route<int>();
        var transition = NavigationTransition.None;
        var raised = new List<string>();
        EventHandler<NavigationDiagnosticEvent> requested = (_, e) => Add("requested", e.To);
        EventHandler<NavigationDiagnosticEvent> completed = (_, e) => Add("completed", e.To);
        EventHandler<NavigationDiagnosticEvent> cancelled = (_, e) => Add($"cancelled:{e.Reason}", e.To);
        EventHandler<CacheDiagnosticEvent> hit = (_, e) => Add("hit", e.Route);
        EventHandler<CacheDiagnosticEvent> miss = (_, e) => Add("miss", e.Route);
        EventHandler<CacheDiagnosticEvent> evicted = (_, e) => Add("evicted", e.Route);
        EventHandler<TransitionDiagnosticEvent> started = (_, _) => raised.Add("started");
        EventHandler<TransitionDiagnosticEvent> ended = (_, _) => raised.Add("ended");

        NavigationDiagnostics.NavigationRequested += requested;
        NavigationDiagnostics.NavigationCompleted += completed;
        NavigationDiagnostics.NavigationCancelled += cancelled;
        NavigationDiagnostics.CacheHit += hit;
        NavigationDiagnostics.CacheMiss += miss;
        NavigationDiagnostics.CacheEviction += evicted;
        NavigationDiagnostics.TransitionStarted += started;
        NavigationDiagnostics.TransitionCompleted += ended;
        try
        {
            NavigationDiagnostics.OnNavigationRequested(route, route, NavigationMode.Push);
            NavigationDiagnostics.OnNavigationCompleted(route, route, NavigationMode.Push);
            NavigationDiagnostics.OnNavigationCancelled(route, route, NavigationMode.Push, "guard");
            NavigationDiagnostics.OnCacheHit(route);
            NavigationDiagnostics.OnCacheMiss(route);
            NavigationDiagnostics.OnCacheEviction(route);
            NavigationDiagnostics.OnTransitionStarted(transition, NavigationMode.Push);
            NavigationDiagnostics.OnTransitionCompleted(transition, NavigationMode.Push);
        }
        finally
        {
            NavigationDiagnostics.NavigationRequested -= requested;
            NavigationDiagnostics.NavigationCompleted -= completed;
            NavigationDiagnostics.NavigationCancelled -= cancelled;
            NavigationDiagnostics.CacheHit -= hit;
            NavigationDiagnostics.CacheMiss -= miss;
            NavigationDiagnostics.CacheEviction -= evicted;
            NavigationDiagnostics.TransitionStarted -= started;
            NavigationDiagnostics.TransitionCompleted -= ended;
        }

        Assert.Equal(
            new[] { "requested", "completed", "cancelled:guard", "hit", "miss", "evicted", "started", "ended" },
            raised);

        void Add(string name, object? payload)
        {
            Assert.Same(route, payload);
            raised.Add(name);
        }
    }
}
