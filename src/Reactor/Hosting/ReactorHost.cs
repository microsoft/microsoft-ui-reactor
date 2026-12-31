using System.Diagnostics;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Hosting;

/// <summary>
/// Hosts a Reactor component tree inside a WinUI Window.
/// Manages the render loop: when state changes, re-renders the component
/// and reconciles the virtual tree against the real WinUI control tree.
/// </summary>
public sealed class ReactorHost : IDisposable, Core.Diagnostics.IReactorDiagnosticHost, IThemeResourceListener, IContentOwner
{
#pragma warning disable CS0414 // Design constant for render-loop limiting; wiring pending
    private static readonly int MaxRenderIterations = 50;
#pragma warning restore CS0414

    private readonly Window _window;
    private readonly Reconciler _reconciler;
    private readonly DispatcherQueue _dispatcherQueue;
    // Null when the caller passes no logger and ReactorApp.AppLogger is unset.
    // Snapshotted at ctor; later AppLogger writes don't retro-wire this host.
    // Leaving null keeps the Microsoft.Extensions.Logging call paths off the
    // JIT critical path — saves ~3-5 ms of cold-start JIT + assembly resolve.
    private readonly ILogger? _logger;

    private Component? _rootComponent;
    // The root's ReactorEventSource.ComponentRendered bookkeeping (id, first render).
    // Replaced (not reset) when the root is retired, so a render already in progress keeps
    // reporting as the root it started with (see _renderingRootDiagnostics).
    private Microsoft.UI.Reactor.Core.Diagnostics.RootRenderDiagnostics _rootDiagnostics = new();
    // The root and its diagnostics as of the current Render()'s start: app code in the root's
    // Render() can Mount() a replacement, and the attempt in progress is still the old root's.
    private Microsoft.UI.Reactor.Core.Diagnostics.RootRenderDiagnostics? _renderingRootDiagnostics;
    private Component? _renderingRoot;
    // The render-function root's context as of the same snapshot: a reentrant Mount() replaces
    // _funcContext mid-pass, and the root diagnostics must keep naming the root that rendered.
    private RenderContext? _renderingFuncContext;

    // The rendering root's context: the pass snapshot while a pass runs, else the live root's.
    private RenderContext? RootDiagnosticContext => _renderingRootDiagnostics is null
        ? _rootComponent?.Context ?? _funcContext
        : _renderingRoot?.Context ?? _renderingFuncContext;
    // The root mount site as of the same snapshot: a root render function's hooks resolve
    // through it, and a reentrant Mount() replaces the live one mid-pass.
    private SourceLocation? _renderingMountSite;

    // Process-unique id on this host's Microsoft-UI-Reactor-Perf RenderPass spans.
    private readonly ulong _perfHostId = Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.NextHostId();

    // The root's perf spans; see RootRenderDiagnostics. Callers of BeginRootPerfSpan check the keyword.
    private Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.ComponentSpan BeginRootPerfSpan(bool hotReloadRender)
        => (_renderingRootDiagnostics ?? _rootDiagnostics).BeginPerfSpan(
            _rootComponent, _funcContext, _rootComponent is null ? _rootRenderFunc : null, DiagnosticMountSite,
            hotReloadRender, _reconciler.ForceFullRenderPending, _reconciler.RootEscalated);

    private Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.EffectsSpan BeginRootEffectsPerfSpan(Component? effectsRoot)
        // The live root's: the effects flushed are the live root's (_rootComponent or _funcContext),
        // which a reentrant Mount() during the pass may already have replaced.
        => _rootDiagnostics.BeginEffectsPerfSpan(effectsRoot?.Context ?? _funcContext);

    private Func<RenderContext, Element>? _rootRenderFunc;
    private RenderContext? _funcContext;

    // Where app code mounted the root (Run / OpenWindow / Mount), when source mapping
    // was on. Diagnostics only — see ReactorDiagnostics.GetHosts.
    private readonly Diagnostics.RootMountSiteSlot _mountSite = new();

    private Element? _currentTree;
    private UIElement? _currentControl;
    // The root that produced _currentControl (diagnostics); see RenderedRoot.
    private RenderedRoot _renderedRoot;
    // An error fallback (not the root's output) is displayed; a null render keeps it shown.
    private bool _showingErrorContent;
    private int _renderPending;    // 0 or 1 — Interlocked for thread-safe access
    private volatile bool _isRendering;     // only touched on UI thread
    private volatile bool _needsRerender;   // only touched on UI thread
    private FrameworkElement? _themeListenerElement;
    // Test-only accessor (InternalsVisibleTo Reactor.AppTests.Host).
    internal FrameworkElement? ThemeListenerElement => _themeListenerElement;
    // Issue #1506: follows the content root with the theme listener; see HighContrastProbe.
    private HighContrastProbe? _contrastProbe;
    // The contrast state of the last disposed probe, handed to the next one.
    private bool? _renderedHighContrast;
    internal HighContrastProbe? ContrastProbeForTest => _contrastProbe;
    internal int ContrastRefreshCountForTest { get; private set; }
    private volatile bool _disposed;

    // Set at the start of Dispose(), before component cleanups run.
    internal bool IsDisposed => _disposed;

    /// <summary>Whether a render pass, its effects included, is running. UI-thread only.</summary>
    internal bool IsRendering => _isRendering;

    private Action? _renderExited;

    /// <summary>
    /// Queues <paramref name="callback"/> on the dispatcher once the running render pass has exited,
    /// normally or not. Queuing it earlier is not enough: a nested message loop in an effect would
    /// run it inside the pass. UI-thread only, while <see cref="IsRendering"/>.
    /// </summary>
    internal void EnqueueAfterRender(Action callback) => _renderExited += callback;

    // Set when the owning window has raised Closed — i.e. the native window is
    // being torn down. Drives BackdropApplier.Reset so it does NOT write
    // Window.SystemBackdrop on an already-destroyed window, which AVs
    // (0xC0000005) and corrupts the WinUI backdrop interop for later windows in
    // the same process. (issue #647)
    private bool _windowClosed;

    // Spec 033 §6 — declarative SystemBackdrop modifier on the root tree.
    // Owned for the host's lifetime; reset on dispose so a non-Reactor
    // window-reuse path returns to a clean slate.
    private readonly BackdropApplier _backdropApplier;

    /// <summary>
    /// Internal accessor for <see cref="ReactorWindow"/> to seed
    /// <see cref="WindowSpec.Backdrop"/> as the window-level default before
    /// mount. (spec 036 §3.3)
    /// </summary>
    internal BackdropApplier BackdropApplier => _backdropApplier;
    private readonly global::Windows.Foundation.TypedEventHandler<object, WindowEventArgs> _closedHandler;
    // Null when the window has no activation event to hook (windowless / headless host).
    private global::Windows.Foundation.TypedEventHandler<object, WindowActivatedEventArgs>? _activatedHandler;

    // Accessibility: forced-colors and reduced-motion auto-propagation.
    // Allocation is deferred until the first chart element is created (see
    // EnsureChartingActive). Apps without charts skip the WinRT activation
    // cost (15–30 ms each) and the Charting.D3Charts cctor cascade.
    private global::Windows.UI.ViewManagement.AccessibilitySettings? _accessibilitySettings;
    private global::Windows.UI.ViewManagement.UISettings? _uiSettings;
    private volatile bool _isForcedColors;
    private volatile bool _isReducedMotion;
    // Opaque forced-colors theme payload produced by the charting bridge
    // (issue #498). Typed as object so the host never statically references
    // Charting.ForcedColorsTheme — keeping it out of chart-free AOT binaries.
    private object? _forcedColorsTheme;
    // 0 = inactive, 1 = activation in flight or done. Flipped atomically
    // via Interlocked.CompareExchange so concurrent chart-element creation
    // from background threads can't double-subscribe HighContrastChanged.
    private int _chartingActiveFlag;

    // Captured AnimationScope curve — when a state setter is called inside
    // WithAnimation, the scope is synchronous but the render is async.
    // We capture the curve here so the reconcile pass can restore it.
    private Curve? _pendingAnimationCurve;

    // Captured AmbientAnimation snapshot (spec 042 §6 Q3). Setters that
    // fire inside Animations.Animate(...) snapshot AnimationAmbient.Current
    // synchronously and stash it here; the render loop re-pushes it onto
    // the AsyncLocal stack around the reconcile pass so KeyedListDiff /
    // ChildReconciler observe the same intent even when the rerender hops
    // a dispatcher. Last-writer-wins matches _pendingAnimationCurve.
    private Microsoft.UI.Reactor.Core.Internal.AmbientAnimation? _pendingAmbientAnimation;

    // ── Single shared overlay surface ──
    // One wrapper Grid + Canvas hosts every dev overlay (reconcile highlight,
    // layout cost, future additions). Constructed lazily when any overlay flag
    // flips on.
    private OverlayHostWiring? _overlayWiring;

    /// <summary>Test-only: access the live overlay-host wiring (null if not constructed).</summary>
    internal OverlayHostWiring? OverlayWiring => _overlayWiring;

    // Render phase timing instrumentation
    private readonly Stopwatch _phaseSw = new();
    private double _treeBuildSum;
    private double _reconcileSum;
    private double _effectsSum;
    private int _renderCount;
    private readonly Stopwatch _reportClock = Stopwatch.StartNew();
    private long _totalRenderCount;

    // Last render's total duration (tree + reconcile + effects), in ms.
    // Read by RequestRender to demote the next enqueue to Low priority when a
    // slow render is starving the dispatcher of input/layout/paint slots.
    // Published via Interlocked.Exchange / read via Volatile.Read because the
    // write happens on the UI thread inside Render() but RequestRender() can
    // be called from any thread — a plain double write is not guaranteed
    // atomic on 32-bit and lacks the publication semantics this contract
    // implies. See RenderPriorityPolicy.
    private double _lastRenderMs;

    // Public perf snapshot — updated every ~1 second, readable from components
    private RenderStats _stats;

    // Issue #660 (#179/#180): per-frame delegates cached once instead of
    // re-allocated every render. _rerenderAction wraps the optional-arg
    // RequestRender (which can't bind to an Action method group directly);
    // _renderLoopHandler is the DispatcherQueueHandler passed to TryEnqueue.
    private Action? _rerenderAction;
    // The root component's own rerender (its hooks' requests): claims the request for the root
    // on the perf RenderPass, then RequestRender. Children reach the host through
    // _rerenderAction after their own wrappers have claimed. Bound to the root diagnostics it
    // was built with and dropped when the root is retired, so a retired root's late requests
    // claim for the retired root (and name nobody), never for its replacement.
    private Action? _rootRerenderAction;
    private Microsoft.UI.Dispatching.DispatcherQueueHandler? _renderLoopHandler;

    // Who scheduled the next pass, for the perf RenderPass Start.
    private readonly Microsoft.UI.Reactor.Core.Diagnostics.RenderPassRequests _perfRequests;

    // Test-only (InternalsVisibleTo Reactor.AppTests.Host).
    internal Microsoft.UI.Reactor.Core.Diagnostics.RenderPassRequests PerfRequestsForTests => _perfRequests;

    // One closure per root, not per render.
    private Action RootRerenderAction()
    {
        if (_rootRerenderAction is null)
        {
            var diagnostics = _rootDiagnostics;
            var request = _rerenderAction ??= () => RequestRender();
            _rootRerenderAction = () => diagnostics.RequestFromRoot(request);
        }
        return _rootRerenderAction;
    }

    /// <summary>
    /// Live render performance snapshot, updated every ~1 second.
    /// Always available (FPS, frame time). DEBUG builds include per-reconcile element counters.
    /// </summary>
    public ref readonly RenderStats Stats => ref _stats;

    /// <summary>
    /// Provides access to the underlying reconciler for RegisterType calls.
    /// </summary>
    public Reconciler Reconciler => _reconciler;

    /// <summary>
    /// Optional callback invoked after each render pass with phase timings (ms):
    /// treeBuildMs, reconcileMs, effectsMs. Used by perf harnesses to capture
    /// the breakdown of a Reactor render cycle.
    /// </summary>
    public Action<double, double, double>? OnRenderComplete { get; set; }

    /// <summary>
    /// The WinUI Window hosting this Reactor tree.
    /// Useful for obtaining the HWND (e.g., for file pickers in unpackaged apps).
    /// </summary>
    public Window Window => _window;

    /// <summary>
    /// The <see cref="ReactorWindow"/> that owns this host, when the host was
    /// constructed by Reactor's window primitive. Null for hosts created
    /// directly (test harnesses, <see cref="ReactorHostControl"/> embeds).
    /// (spec 036 §3.4)
    /// </summary>
    public ReactorWindow? OwningWindow
    {
        get => Volatile.Read(ref _owningWindow);
        internal set => Volatile.Write(ref _owningWindow, value);
    }
    private ReactorWindow? _owningWindow;

    ReactorWindow? IContentOwner.ReactorWindow => OwningWindow;

    // The window this host renders into owns its content, whether a ReactorWindow claimed the
    // host or it was constructed over a raw Window (spec 054 §8.3).
    ContentOwnerStatus IContentOwner.TryGetWindowId(out WindowId id)
    {
        id = default;
        // Reachable while a closing window's host runs component cleanups: a sibling not yet
        // cleaned up still records this host. On a native close the host is disposed first, on
        // a direct ReactorWindow.Dispose() the window is, so check both.
        if (_disposed || Volatile.Read(ref _windowClosed) || OwningWindow is { IsClosingOrDisposed: true })
            return ContentOwnerStatus.Closed;
        if (!_dispatcherQueue.HasThreadAccess)
            return ContentOwnerStatus.WrongThread;
        id = _window.AppWindow.Id;
        return ContentOwnerStatus.Available;
    }

    /// <summary>
    /// The currently mounted root Component, if any. Used by MCP devtools to
    /// resolve event handlers on the root for the <c>fire</c> escape-hatch tool.
    /// </summary>
    internal Component? RootComponent => _rootComponent;

    internal UIElement? CurrentControl => _currentControl;

    /// <summary>
    /// <see cref="Reconciler.DiagnosticsRootResolver"/> for this host. The root anchor is
    /// the rendered root control, or — while this host's content is the one installed there —
    /// the element it installed it into (the <see cref="ContentTarget"/> border or the window
    /// content) and the dev-overlay wrapper it puts around the root while an overlay is on.
    /// Several hosts can share one container over time (a replaced, undisposed host keeps
    /// its stale reference to it), so the container only counts for the host whose content
    /// is actually in it — or, while it is empty (an <c>Empty()</c> root), for the host that
    /// last rendered into it.
    /// </summary>
    private RootComponentSource? ResolveDiagnosticsRoot(UIElement element)
    {
        if (_disposed) return null;
        // Null when the root rendered Empty(); see the ownership rule below.
        var control = _currentControl;

        // Resolve against where the displayed root was published, not the requested ContentTarget:
        // retargeting takes effect only when the next render writes the new container, and until
        // then the previous one is still the root's anchor. A claimed Border is that destination;
        // with no claim the root went to the window content (a window write releases any claim).
        var published = _claimedContentTarget as WinUI.Border;
        if (published is not null && !OwnsContentTarget(published)) published = null; // taken over by another host
        UIElement? container = published
            ?? (_claimedContentTarget is null && !_windowClosed ? _window.Content as UIElement : null);
        UIElement? installed = published is not null ? published.Child : container;
        var wrapper = _overlayWiring?.WrapperRoot;
        // Content identity proves ownership when there is content. An empty container proves
        // nothing (any empty-root host sharing it would match), so then it must be the container
        // this host published into.
        bool ours = installed is not null
            ? ReferenceEquals(installed, control) || (wrapper is not null && ReferenceEquals(installed, wrapper))
            : control is null && published is not null;

        bool isAnchor = (control is not null && ReferenceEquals(element, control))
            || (ours && (ReferenceEquals(element, container) || ReferenceEquals(element, installed)));
        if (!isAnchor) return null;

        // The root that produced the displayed control, never the requested one: Mount swaps the
        // requested root before its queued render. Empty once that root is retired (RetireRoot),
        // so a control still on screen from a retired root describes nothing.
        var rendered = _renderedRoot;
        if (rendered.IsEmpty) return null;
        return new RootComponentSource(
            rendered.Component,
            rendered.FuncContext,
            rendered.RenderFunc,
            control,
            _currentTree,
            RootLiveness(rendered));
    }

    // Separate so ResolveDiagnosticsRoot creates no closure when the element is not the root.
    private Func<bool> RootLiveness(RenderedRoot rendered)
        => () => !_disposed && _renderedRoot.SameRootAs(rendered);

    /// <summary>
    /// Optional: when set, Reactor renders into this Border instead of Window.Content.
    /// Useful for embedding Reactor content in a pre-existing layout (e.g., a test harness
    /// with a persistent TitleBar).
    /// </summary>
    public WinUI.Border? ContentTarget
    {
        get => _reconciler.ThemeAnchor as WinUI.Border;
        set => _reconciler.ThemeAnchor = value;
    }

    private RenderErrorHandler? _renderErrorHandler;

    /// <summary>
    /// Replaces the built-in render-error fallback for this host only. <c>null</c> (the
    /// default) falls through to <see cref="ReactorApp.DefaultRenderErrorHandler"/> at
    /// error time. A <see cref="ReactorWindow"/> seeds it from
    /// <see cref="WindowSpec.RenderErrorHandler"/>. See <see cref="Core.RenderErrorHandler"/>.
    /// (issue #1291)
    /// </summary>
    public RenderErrorHandler? RenderErrorHandler
    {
        get => Volatile.Read(ref _renderErrorHandler);
        set => Volatile.Write(ref _renderErrorHandler, value);
    }

    /// <summary>
    /// The handler this host would use right now: its own <see cref="RenderErrorHandler"/>,
    /// else <see cref="ReactorApp.DefaultRenderErrorHandler"/>, else <c>null</c> (built-in
    /// fallback).
    /// </summary>
    public RenderErrorHandler? EffectiveRenderErrorHandler => RenderErrorDispatch.Resolve(RenderErrorHandler);

    public ReactorHost(Window window, ILogger? logger = null)
    {
        // Fall back to <see cref="ReactorApp.AppLogger"/> when the caller
        // didn't pass one — apps that want unified host diagnostics set
        // AppLogger once before constructing their first host. Snapshotted
        // at ctor time; later AppLogger writes don't propagate to existing
        // hosts. Apps that don't set either pay zero JIT cost for the
        // Microsoft.Extensions.Logging call paths.
        _logger = logger ?? ReactorApp.AppLogger;
        _reconciler = new Reconciler(_logger);
        _perfRequests = new(() => _needsRerender);
        // Diagnostics mode needs call sites stamped from the very first render, so it
        // implies source mapping (REACTOR_SOURCEMAP=1 alone remains the narrower opt-in).
        if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
            && Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourcePublisher.IsEnabled)
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled = true;
        _reconciler.DiagnosticsRootResolver = ResolveDiagnosticsRoot;
        _reconciler.RenderErrorHandlerProvider = () => EffectiveRenderErrorHandler;
        _window = window;
        _reconciler.HostWindow = window;
        _backdropApplier = new BackdropApplier(window);
        _dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        _reconciler.OwningDispatcher = _dispatcherQueue;
        _reconciler.Owner = this;
        // Off-thread rerenders marshal via ReactorApp.UIDispatcher (captured
        // in OnLaunched). For embedded ReactorHostControl scenarios where
        // there's no Reactor.Run, fall back to seeding UIDispatcher with this
        // host's queue if it hasn't been set yet so cross-thread setState
        // callers still resolve a target. (spec 036 §4.3)
        if (ReactorApp.UIDispatcher is null)
            ReactorApp.UIDispatcher = _dispatcherQueue;
        ReactorApp.ActiveHostInternal = this;

        // Route QueryCache.EntryChanged notifications through our dispatcher so subscribers
        // observe cache changes on the UI thread even when Set/Invalidate were called from
        // a background thread (fetch continuation). First host on the process wins — all
        // hosts share the same process-wide default cache.
        var dq = _dispatcherQueue;
        var defaultCache = AppContexts.QueryCache.DefaultValue;
        defaultCache.DispatcherPost ??= action =>
        {
            // Issue #660 (#178): pass the Action's Invoke method group directly
            // instead of wrapping it in a fresh `() => action()` closure per post.
            if (!dq.TryEnqueue(action.Invoke))
                action(); // dispatcher shut down — fall back to inline
        };

        // Hook the window's Activated event into the focus-revalidation service in
        // <see cref="AppContexts.FocusRevalidation"/>. The sweep only touches resources
        // that opted in with ResourceOptions.RefetchOnWindowFocus, so an app with none
        // pays one throttle check per activation.
        var focusService = AppContexts.FocusRevalidation.DefaultValue;
        if (focusService is not null)
        {
            global::Windows.Foundation.TypedEventHandler<object, WindowActivatedEventArgs> activated =
                (_, args) => focusService.OnWindowActivated(args.WindowActivationState);
            try
            {
                _window.Activated += activated;
                _activatedHandler = activated;
            }
            catch { /* windowless / headless host — no activation hook */ }
        }

        // ── Accessibility: forced-colors / reduced-motion ──
        // Deferred to EnsureChartingActive(), called the first time a chart
        // element is constructed (Charting.ChartingActivation.RequestActivation).
        // Apps without charts pay zero cost here.

        // Stop the render loop when the window closes — background threads
        // may still call setState after this, but RequestRender will bail out.
        // Mark the window's native surface gone BEFORE disposing so neither this
        // host's Reset nor any host later created on a reused Window writes
        // SystemBackdrop on it — that AVs (0xC0000005) and corrupts the WinUI
        // backdrop interop for the rest of the process. This handler is wired in
        // the host ctor, before ReactorWindow.OnNativeClosed, so the guard is set
        // ahead of any teardown that reaches a SystemBackdrop write. (issue #647)
        _closedHandler = (_, _) =>
        {
            _windowClosed = true;
            BackdropApplier.MarkWindowClosed(_window);
            Dispose();
        };
        _window.Closed += _closedHandler;

        Core.Diagnostics.ReactorHostRegistry.Register(this);
        ThemeResourceListeners.Register(this);
    }

    void Core.Diagnostics.IReactorDiagnosticHost.TagComponentBoundaries()
    {
        if (_disposed) return;
        if (_dispatcherQueue.HasThreadAccess)
            _reconciler.TagComponentBoundaries();
        else
            _dispatcherQueue.TryEnqueue(() => { if (!_disposed) _reconciler.TagComponentBoundaries(); });
    }

    Reconciler? Core.Diagnostics.IReactorDiagnosticHost.DiagnosticReconciler => _disposed ? null : _reconciler;

    Core.Diagnostics.ReactorHostInfo? Core.Diagnostics.IReactorDiagnosticHost.CaptureDiagnosticInfo()
    {
        if (_disposed) return null;
        var contentTarget = ContentTarget;
        // ForRoot reports the root that actually renders: Render() prefers the component
        // when both have been mounted on this host.
        return Core.Diagnostics.ReactorHostInfo.ForRoot(
            Core.Diagnostics.ReactorHostKind.WindowHost,
            host: this,
            hostControl: null,
            reactorWindow: OwningWindow,
            window: _window,
            hostElement: contentTarget,
            rootControl: _currentControl,
            rootComponent: _rootComponent,
            rootRenderFunction: _rootRenderFunc,
            mountSite: _mountSite.Value);
    }

    // Theme.NotifyResourcesChanged: a resource-refresh pass — past memoization AND past
    // every structural skip, so every theme-resolved value is resolved again.
    // RequestResourceRefresh and RequestRender are thread-safe.
    void IThemeResourceListener.OnThemeResourcesChanged()
    {
        if (_disposed) return;
        _reconciler.RequestResourceRefresh();
        RequestRender();
    }

    /// <summary>Ensure the overlay wrapper exists whenever any dev overlay flag is on.</summary>
    private bool AnyOverlayFlagOn => ReactorFeatureFlags.HighlightReconcileChanges;

    /// <summary>
    /// Called by chart elements (via <see cref="ChartingActivation.RequestActivation"/>)
    /// the first time a chart appears in the tree. Lazily allocates the WinRT
    /// accessibility settings, reads their initial values, subscribes for change
    /// notifications, and pushes the values into <c>Charting.D3Charts</c>'s
    /// thread-statics so the about-to-mount chart sees correct forced-colors /
    /// reduced-motion state.
    /// <para>
    /// Idempotent and thread-safe. The 0→1 transition is gated by an
    /// <see cref="Interlocked.CompareExchange(ref int, int, int)"/> so concurrent
    /// callers can't double-subscribe the change handlers. The init body runs
    /// on the dispatcher thread regardless of the caller's thread —
    /// <c>AccessibilitySettings</c> / <c>UISettings</c> are WinRT projections
    /// that prefer the UI thread, and <c>D3Charts</c>'s <c>[ThreadStatic]</c>
    /// flags must be written on the thread that will read them (the UI thread,
    /// where reconciliation runs).
    /// </para>
    /// </summary>
    internal void EnsureChartingActive()
    {
        if (Interlocked.CompareExchange(ref _chartingActiveFlag, 1, 0) != 0)
            return;

        if (_dispatcherQueue.HasThreadAccess)
            InitChartingState();
        else
            _dispatcherQueue.TryEnqueue(InitChartingState);
    }

    private void InitChartingState()
    {
        try
        {
            _accessibilitySettings = new global::Windows.UI.ViewManagement.AccessibilitySettings();
            _isForcedColors = _accessibilitySettings.HighContrast;
            if (_isForcedColors)
                _forcedColorsTheme = s_chartingBridge?.CaptureForcedColorsTheme();
        }
        catch { /* headless / unit-test host — no accessibility settings */ }

        try
        {
            _uiSettings = new global::Windows.UI.ViewManagement.UISettings();
            _isReducedMotion = !_uiSettings.AnimationsEnabled;
            // ColorValuesChanged covers high-contrast toggles and palette changes. It does
            // NOT fire for AnimationsEnabled — that needs AnimationsEnabledChanged, which
            // requires Windows 10 2004 (19041), above this assembly's minimum.
            _uiSettings.ColorValuesChanged += OnColorValuesChanged;
            if (UiSettingsCapabilities.HasAnimationsEnabledChanged)
                _uiSettings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;
        }
        catch { /* headless / unit-test host — no UI settings */ }

        PushChartingState();
    }

    // Registered by the Charting subsystem (issue #498) the first time a chart
    // element activates. Null in chart-free apps, so the trimmer never roots
    // the concrete Charting bridge implementation or its D3Color/ForcedColorsTheme
    // /D3Charts dependency chain.
    private static IChartingHostBridge? s_chartingBridge;

    /// <summary>
    /// Internal registration hook for the Charting subsystem to install its
    /// host bridge. Idempotent at the call site (Charting registers once on
    /// first chart activation). See <see cref="IChartingHostBridge"/>.
    /// </summary>
    internal static void RegisterChartingBridge(IChartingHostBridge bridge)
        => s_chartingBridge = bridge;

    // Kept in a separate method so the JIT doesn't resolve the charting bridge
    // when Render() is compiled — the bridge only loads (and runs the D3Charts
    // static cctor cascade) the first time PushChartingState is actually
    // invoked, which only happens for apps that use charts.
    private void PushChartingState()
        => s_chartingBridge?.PushAccessibilityState(_isForcedColors, _isReducedMotion, _forcedColorsTheme);

    /// <summary>
    /// <c>hooks=</c> for this host's root on ReactorDiagnostics.SourceProperty: a root component's
    /// <c>Render()</c> hooks, or a root render function's, which the source map keys by the call
    /// the function was passed to: exactly the recorded root mount site.
    /// </summary>
    private string? DiagnosticRootHooks()
        => DiagnosticRoot is { } root
            ? Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.GetComponentHooks(root.GetType())
            : DiagnosticMountSite is { } rootSite
                ? Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.GetRenderFunctionHooks(rootSite)
                : null;

    /// <summary>Owner / root= name of this host's root component for ReactorDiagnostics.SourceProperty.</summary>
    private string DiagnosticRootName()
        => DiagnosticRoot is { } root
            ? Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourceFormat.ComponentName(root.GetType())
            : nameof(FuncElement);

    // During a render pass, the root that pass renders (snapshotted before app code runs,
    // which can Mount() a replacement); otherwise the live root.
    private Component? DiagnosticRoot
        => _renderingRootDiagnostics is not null ? _renderingRoot : _rootComponent;

    private SourceLocation? DiagnosticMountSite
        => _renderingRootDiagnostics is not null ? _renderingMountSite : _mountSite.Value;

    /// <summary>
    /// A null render keeps the root's content, which no publishing pass then re-describes.
    /// Describe it again as one would, so static facts that went stale since (a hot-reload
    /// update, a late conflicting registration) are dropped: the content's own names and hooks,
    /// and the hooks the host added for the root from its mount site.
    /// </summary>
    private void RepublishRetainedRoot()
    {
        if (_currentTree is null)
        {
            // The built-in error panel (or nothing): no root element to describe.
            _reconciler.RefreshRetainedContentFacts(_currentControl);
            return;
        }
        if (RenderErrorDispatch.IsAppFallback(_currentTree))
        {
            _reconciler.PublishFallbackRootSource(_currentControl, DiagnosticRootName(), DiagnosticRootHooks());
            return;
        }
        _reconciler.PublishRootSource(_currentControl, _currentTree, DiagnosticRootName(), DiagnosticRootHooks());
    }

    /// <summary>
    /// The root's Render() threw: report the render (as a throwing child component's is)
    /// and map its id to the error panel that now stands in for the root's content.
    /// </summary>
    private void ShowRootRenderError(Exception ex, bool hotReloadRender, string? componentName, double elapsedMilliseconds)
    {
        TraceRootRendered(hotReloadRender, elapsedMilliseconds);
        ShowErrorFallback(ex, RenderErrorSource.RootRender, componentName);
    }

    /// <summary>ComponentRendered for the root; must run before Reconcile consumes ForceFullRenderPending.</summary>
    private void TraceRootRendered(bool hotReloadRender, double elapsedMilliseconds)
        => (_renderingRootDiagnostics ?? _rootDiagnostics).TraceRendered(
            _renderingRoot is null ? nameof(FuncElement) : Microsoft.UI.Reactor.Core.Diagnostics.ComponentNames.For(_renderingRoot, element: null),
            hotReloadRender, _reconciler.ForceFullRenderPending, Math.Max(0, elapsedMilliseconds - _rootRenderOffsetMs),
            RootDiagnosticContext, _reconciler.RootEscalated);

    // True when a re-entrant Mount replaced the root this pass is rendering (RetireRoot
    // swaps the diagnostics instance the pass snapshotted).
    private bool RootReplacedDuringPass
        => _renderingRootDiagnostics is { } rendering && !ReferenceEquals(rendering, _rootDiagnostics);

    // _phaseSw reading at which the root's Render() started this pass; see Render.
    private double _rootRenderOffsetMs;

    // Set by RetireRoot while the previous root's content is still shown; cleared once the
    // replacement renders content, or when it renders nothing and the old tree is released.
    private bool _releaseReplacedTreeOnNullRender;

    /// <summary>
    /// A replacement root's render returned null: nothing reconciles the previous root's tree
    /// away, so release it here (its components unmount and their cleanups run) and show no
    /// content. A root that merely re-renders to null keeps its content, as before.
    /// </summary>
    private void ReleaseReplacedTree()
    {
        // The teardown finishes even when one of the old tree's cleanups throws: every
        // cleanup runs and failures are collected, then routed like disposal's (issue
        // #1291) once the release is done: reported to the RenderErrorHandler as Cleanup,
        // or with none the first is rethrown.
        var cleanupFailures = new List<Exception>();
        if (_currentTree is not null)
        {
            using (_reconciler.IsolateUnmountCleanupFailures(cleanupFailures.Add))
                _reconciler.Reconcile(_currentTree, null, _currentControl, _rerenderAction ??= () => RequestRender());
        }
        // Cleared only once the old tree is released: if the release itself failed, the
        // outer render-error path still sees a pending replacement and releases it there.
        _releaseReplacedTreeOnNullRender = false;
        // Installs "no content" through the same path as a render-error outcome that shows
        // nothing: clears the content, moves the theme listener and window hooks off it.
        SetErrorContent(null, null, replacesTree: true);
        _rootDiagnostics.TrackContent(null);
        if (cleanupFailures.Count > 0)
        {
            global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure;
            using (RenderErrorDispatch.EnterPropagationScope())
                failure = RenderErrorDispatch.ReportCleanupFailures(
                    cleanupFailures, () => EffectiveRenderErrorHandler, isHostLevel: false, _logger);
            failure?.Throw();
        }
    }

    // Roots replaced re-entrantly during a render pass, retired by the next pass (or Dispose).
    private List<(Component? Component, RenderContext? FuncContext)>? _deferredRetirements;

    /// <summary>
    /// Runs a retired root's cleanups (draining all of them; failures routed like disposal's)
    /// and detaches its contexts from this host. Returns the failure to rethrow, if any.
    /// </summary>
    private global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? RetireContexts(
        Component? component, RenderContext? funcContext)
    {
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        Func<RenderErrorHandler?> cleanupHandler = () => EffectiveRenderErrorHandler;
        try
        {
            using (RenderErrorDispatch.EnterPropagationScope())
            {
                RenderErrorDispatch.RunCleanups(component?.Context, cleanupHandler, component?.GetType().Name,
                    isHostLevel: true, _logger, ref failure, drain: true);
                RenderErrorDispatch.RunCleanups(funcContext, cleanupHandler, componentName: null,
                    isHostLevel: true, _logger, ref failure, drain: true);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Defensive: the cleanups drain, so only an unexpected dispatch failure lands here.
            failure ??= global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
        }
        // Drop (not just clean up) the component's hooks: the caller owns the instance and
        // may mount it again later, which must then be a fresh mount. Both contexts also
        // let go of this host, so a retained instance or hook setter neither pins it nor
        // requests renders of the replacement root.
        component?.Context.DetachFromHost();
        funcContext?.DetachFromHost();
        return failure;
    }

    /// <summary>
    /// Retires the roots a previous pass replaced re-entrantly. Runs at the start of the next
    /// pass, inside its error handling: with no <c>RenderErrorHandler</c> a cleanup failure
    /// surfaces as that pass's render error (as <c>ReleaseReplacedTree</c>'s does).
    /// </summary>
    private void RetireDeferredRoots()
    {
        if (_deferredRetirements is not { } deferred) return;
        _deferredRetirements = null;
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? first = null;
        foreach (var (component, funcContext) in deferred)
        {
            // Every queued root is retired; only the first failure is kept.
            // The retired root may be the one diagnostics still describes (it called Mount mid-pass).
            if (_renderedRoot.SameRootAs(new RenderedRoot(component, funcContext, null)))
                _renderedRoot = default;
            var failure = RetireContexts(component, funcContext);
            first ??= failure;
        }
        first?.Throw();
    }

    /// <summary>
    /// Retires the current root before another is mounted: its effects' cleanups run (as on
    /// Dispose), whichever kind it was, and both root slots are cleared so the render loop
    /// (which checks the component root first) only sees the new one.
    ///
    /// <para>Cleanup failures are routed like disposal's (issue #1291): with a
    /// <c>RenderErrorHandler</c> each is reported; with none, the first escapes. Every
    /// cleanup runs either way. Either way retirement completes first (a failed cleanup is not left
    /// armed, and the hook state and root slots are cleared), and the failure to rethrow
    /// is returned so the caller can install the new root before throwing it.</para>
    ///
    /// <para>Called re-entrantly from the pass that is rendering the root (its Render() or
    /// an effect mounted the replacement), the cleanups and detach are deferred to the next
    /// pass: see <see cref="RetireDeferredRoots"/>.</para>
    /// </summary>
    private global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? RetireRoot()
    {
        var outgoingComponent = _rootComponent;
        var outgoingFuncContext = _funcContext;
        // The slots are cleared before any outgoing cleanup runs: a cleanup can call Mount,
        // and the root it mounts must not be retired or overwritten by this call's caller
        // (see _mountGeneration).
        _rootComponent = null;
        _rootRenderFunc = null;
        _funcContext = null;
        // A fresh instance rather than Reset(): a render of the old root may still be in
        // progress (it called Mount), and it reports as the old root.
        _rootDiagnostics.Forget();
        _rootDiagnostics = new();
        _rootRerenderAction = null;
        // The old root's content stays on screen until the replacement renders; if that
        // render produces nothing, the old tree must still be released (see Render).
        _releaseReplacedTreeOnNullRender = _currentTree is not null || _currentControl is not null;
        if (outgoingComponent is null && outgoingFuncContext is null)
            return null;
        if (_isRendering)
        {
            // Re-entrant: app code in this pass (the root's Render() or an effect) called
            // Mount. That code is still running against the outgoing contexts, so retiring
            // them now would let later hooks repopulate them and an effect's returned cleanup
            // land after the hook list was dropped. Retire them once the pass has exited.
            (_deferredRetirements ??= new()).Add((outgoingComponent, outgoingFuncContext));
            return null;
        }
        // Retired now: its hooks are dropped, so diagnostics no longer describes or writes the
        // root whose control may still be on screen until the replacement renders.
        _renderedRoot = default;
        return RetireContexts(outgoingComponent, outgoingFuncContext);
    }

    // Bumped by every Mount. A mount whose retirement ran a cleanup that mounted another
    // root sees it changed and leaves that newer root in place (as a cleanup-mounted root
    // also wins when the retirement is deferred to the next pass).
    private int _mountGeneration;

    public void Mount(Component component)
        => Mount(component, Diagnostics.ReactorSourceMap.TakeRootMountSite());

    public void Mount(Func<RenderContext, Element> renderFunc)
        => Mount(renderFunc, Diagnostics.ReactorSourceMap.TakeRootMountSite());

    /// <summary>
    /// Mount with an explicit diagnostics call site — used by <see cref="ReactorWindow"/>,
    /// whose own public entry point (<c>ReactorApp.Run</c> / <c>OpenWindow</c> /
    /// <c>ReactorWindow.Mount</c>) already claimed it.
    /// </summary>
    internal void Mount(Component component, SourceLocation? mountSite)
    {
        // Re-mounting the active instance keeps it (and its effects) alive: retiring it
        // would run its cleanups and then reuse the same context, whose unchanged effects
        // would never be scheduled again.
        int generation = ++_mountGeneration;
        if (ReferenceEquals(component, _rootComponent))
        {
            // Still an explicit mount: the diagnostics site follows the latest call.
            _mountSite.Value = Diagnostics.ReactorSourceMap.KeepIfEnabled(mountSite);
            RequestRender();
            return;
        }
        var retireFailure = RetireRoot();
        if (generation == _mountGeneration)
        {
            _rootComponent = component;
            _mountSite.Value = Diagnostics.ReactorSourceMap.KeepIfEnabled(mountSite);
        }
        RequestRender();
        retireFailure?.Throw();
    }

    internal void Mount(Func<RenderContext, Element> renderFunc, SourceLocation? mountSite)
    {
        int generation = ++_mountGeneration;
        var retireFailure = RetireRoot();
        if (generation == _mountGeneration)
        {
            _rootRenderFunc = renderFunc;
            _funcContext = new RenderContext();
            // RetireRoot cleared any component root, so the render function is the live root.
            _mountSite.Value = Diagnostics.ReactorSourceMap.KeepIfEnabled(mountSite);
        }
        RequestRender();
        retireFailure?.Throw();
    }

    // Diagnostics ownership of a shared ContentTarget: the host that last rendered into it
    // (wrote its content, or published an Empty() root while targeting it) — so ownership and
    // the published rendered root always change together. Only consulted when the container is
    // empty, where content identity cannot say whose it is. Not written on an ordinary
    // re-render that changes nothing. The owner is held weakly and released on Dispose, so the
    // table never keeps a host (or its window and reconciler) alive.
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, WeakReference<ReactorHost>> s_contentTargetOwner = new();

    private void ClaimContentTarget()
    {
        if (ContentTarget is not { } target) return;
        // Already the owner: nothing to update (keeps repeat renders allocation-free).
        if (ReferenceEquals(_claimedContentTarget, target) && OwnsContentTarget(target)) return;
        // Retargeted: drop the claim on the previous container so it cannot resolve to a root
        // this host has since rendered elsewhere.
        if (_claimedContentTarget is { } previous && !ReferenceEquals(previous, target) && OwnsContentTarget(previous))
            s_contentTargetOwner.Remove(previous);
        s_contentTargetOwner.AddOrUpdate(target, new WeakReference<ReactorHost>(this));
        _claimedContentTarget = target;
    }

    // The container this host last claimed (not necessarily the current ContentTarget).
    private UIElement? _claimedContentTarget;

    private void ReleaseContentTarget()
    {
        if (_claimedContentTarget is { } target && OwnsContentTarget(target))
            s_contentTargetOwner.Remove(target);
        _claimedContentTarget = null;
    }

    private bool OwnsContentTarget(UIElement target)
        => ReferenceEquals(_claimedContentTarget, target)
            && s_contentTargetOwner.TryGetValue(target, out var owner)
            && owner.TryGetTarget(out var host) && ReferenceEquals(host, this);

    // Test-only accessor (InternalsVisibleTo Reactor.AppTests.Host): whether any live host owns
    // the container in the diagnostics ownership table.
    internal static bool HasContentTargetOwnerForTest(UIElement target)
        => s_contentTargetOwner.TryGetValue(target, out var owner) && owner.TryGetTarget(out _);

    // Test seam: runs right after RequestRender reads _isRendering, so a selftest can finish the
    // in-flight render pass inside that window. Null outside the test.
    internal static Action<ReactorHost>? RequestRenderAfterRenderingCheckForTest { get; set; }

    /// <summary>
    /// Thread-safe: can be called from any thread. Coalesces multiple calls into
    /// a single render. At most one RenderLoop is ever pending on the dispatcher.
    ///
    /// Every call sets _needsRerender first. During render that is all it does (no enqueue).
    /// Between renders: first setState CAS-flips _renderPending 0→1 and enqueues.
    /// _renderPending stays 1 throughout the render, blocking duplicate enqueues.
    ///
    /// Pass <paramref name="force"/>=true to bypass component memoization
    /// (Props/deps equality, ShouldUpdate) for the next pass — used by hot
    /// reload where the updated Render() body lives on the type, not in props.
    /// </summary>
    internal void RequestRender(bool force = false)
    {
        if (_disposed) return;

        _reconciler.NoteRenderRequest();
        // Before the flag is set below: Note reads it to see whether a pass was already pending.
        _perfRequests.Note();

        if (force)
            _reconciler.ForceFullRenderPending = true;

        // Capture ambient animation curve so the async render pass can restore it.
        // Multiple state changes may fire before the render — last curve wins.
        if (AnimationScope.HasScope)
            _pendingAnimationCurve = AnimationScope.Current;

        // Same snapshot pattern for the Animations.Animate ambient. AsyncLocal
        // flows through DispatcherQueue.TryEnqueue on WinUI 1.5+, but a
        // setter that fires from a Task.Run that never awaits back would
        // otherwise lose the ambient. This snapshot is the explicit
        // insurance against that case (spec 042 §9 Q3).
        var captured = Microsoft.UI.Reactor.Core.Internal.AnimationAmbient.HasAny
            ? Microsoft.UI.Reactor.Core.Internal.AnimationAmbient.Current
            : null;
        if (captured is not null)
            _pendingAmbientAnimation = captured;

        // Flag re-render before the _isRendering / CAS checks, as ReactorHostControl does: a caller
        // off the UI thread (Theme.NotifyResourcesChanged) can read _isRendering == true and lose the
        // race with the end of that render pass, which has already checked _needsRerender. Writing
        // the flag first means the pass either sees it or this call finds the gate open and enqueues.
        _needsRerender = true;
        bool rendering = _isRendering;
        RequestRenderAfterRenderingCheckForTest?.Invoke(this);

        // During render: the flag is sufficient — RenderLoop re-checks after Render().
        if (rendering) return;

        // Between renders: CAS 0→1 gates a single TryEnqueue.
        if (Interlocked.CompareExchange(ref _renderPending, 1, 0) != 0) return;

        // First render synchronous-on-UI-thread: the very first render
        // fires from Mount() inside OnLaunched, which is already on the
        // dispatcher. Skipping the queue saves one tick (~2-5 ms on cold
        // start) and lets content attach before window.Activate() returns,
        // matching what an imperative WinUI3 app does. Only the very first
        // render takes this path — subsequent setStates keep the existing
        // batch-via-dispatcher behavior so multiple synchronous setState
        // calls still coalesce into one render.
        if (_currentControl is null && _dispatcherQueue.HasThreadAccess)
        {
            RenderLoop();
            return;
        }

        // Demote to Low priority when the previous render exceeded the frame
        // budget — high-frequency setState sources (animation, simulation,
        // streaming data) otherwise pack the dispatcher with back-to-back
        // Normal-priority renders and starve input/layout/paint. See
        // RenderPriorityPolicy. Volatile.Read pairs with Interlocked.Exchange
        // in Render() so an off-UI-thread caller observes the latest value.
        _dispatcherQueue.TryEnqueue(
            RenderPriorityPolicy.PickPriority(Volatile.Read(ref _lastRenderMs)),
            _renderLoopHandler ??= RenderLoop);
    }

    private void RenderLoop()
    {
        if (_disposed) return;

        // _renderPending is 1 here — all concurrent RequestRender calls are
        // blocked from enqueuing duplicates. Render once, then decide.
        _needsRerender = false;
        // Outermost frame for a propagated render error (issue #1291). Scoped, so a first
        // render started synchronously from inside another frame (e.g. app cleanup code
        // mounting a new host) restores that frame's marker instead of clearing it.
        using (RenderErrorDispatch.EnterPropagationScope())
        {
            // The pass span: root render, reconcile, commit and root effects.
            bool perfPass = Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.PassEnabled;
            _rootDiagnostics.BeginPass(perfPass, _perfHostId, _perfRequests,
                _rootComponent, _funcContext, _rootComponent is null ? _rootRenderFunc : null);
            try
            {
                Render();
            }
            finally
            {
                if (perfPass)
                    Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.RenderPassStop(_perfHostId);
                _renderingRoot = null;
                _renderingRootDiagnostics = null;
                _renderingFuncContext = null;
                _renderingMountSite = null;
                // Reset the gate so future setState calls can enqueue — also when a render
                // error the app chose to propagate (RenderError.Propagate) escapes Render().
                Interlocked.Exchange(ref _renderPending, 0);
                if (_renderExited is { } exited)
                {
                    _renderExited = null;
                    _dispatcherQueue.TryEnqueue(new DispatcherQueueHandler(exited));
                }
            }
        }

        // If state changed during render, re-enqueue at LOW priority so WinUI
        // layout/paint/input (normal priority + WM_PAINT) run first. Without this,
        // high-frequency setState sources cause back-to-back renders that starve the
        // compositor — layout never runs, property sets on dirty elements get
        // progressively slower, and reconcile time blows up non-linearly.
        if (_needsRerender)
        {
            if (Interlocked.CompareExchange(ref _renderPending, 1, 0) == 0)
                _dispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, _renderLoopHandler ??= RenderLoop);
        }
    }

    /// <summary>
    /// Hot Reload state migration entry point (spec 049 §6). Runs once at the
    /// start of a hot-reload render pass, before any component re-renders. Reads
    /// the set of edited types from <see cref="HotReloadService.UpdatedTypes"/>
    /// and asks every live <see cref="RenderContext"/> to value-swap matching
    /// hook cells. The root component/function context is not registered with
    /// the reconciler, so it is migrated explicitly here; child contexts are
    /// reached via <see cref="Reconciler.ForEachLiveContext"/>. Never throws out
    /// — a migration failure must not abort the reload render.
    /// </summary>
    private void MigrateHotReloadState()
    {
        // Route through IsHotReloadLive (MetadataUpdater.IsSupported) so the
        // reflection-bearing migration call graph is statically dead and trims
        // away under NativeAOT (spec 049 §8).
        if (!HotReloadService.IsHotReloadLive) return;

        var updatedTypes = HotReloadService.UpdatedTypes;
        if (updatedTypes is null || updatedTypes.Count == 0) return;

        try
        {
            _rootComponent?.Context.MigrateHooksForHotReload(updatedTypes);
            _funcContext?.MigrateHooksForHotReload(updatedTypes);
            _reconciler.ForEachLiveContext(ctx => ctx.MigrateHooksForHotReload(updatedTypes));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Hot reload: state migration pass failed; continuing with re-render");
        }
    }

    private void Render()
    {
        _isRendering = true;
        // This pass is the hook-order retry if the previous one scheduled it; the marker is
        // dropped when the pass ends even if it never reconciled (a null or failed root).
        bool hotReloadRetryPass = _reconciler.HotReloadRetryPending;
        // Atomic capture-and-clear gives us at-most-once recovery per
        // UpdateApplication call — see the matching block in
        // ReactorHostControl.Render() for the full rationale.
        bool hotReloadRender = HotReloadService.ConsumeUpdatePending();

        // Open a tree-wide hot-reload pass for the duration of this render so
        // the reconciler can recover hook-order changes in non-root children
        // (Reconciler.UpdateComponent reads HotReloadService.WithinUpdatePass).
        // The using disposes on every exit path, clearing the flag.
        using IDisposable? hotReloadPass = hotReloadRender
            ? HotReloadService.BeginUpdatePass()
            : null;

        // Hot Reload state migration (spec 049 §6). Before any component
        // re-renders, walk every live RenderContext (root + reconciler-tracked
        // children) and value-swap hook cells whose stored type was edited, so
        // adding/removing a field on a record used in UseState/UseReducer/etc.
        // preserves surviving values instead of resetting to the initializer.
        // Gated on the pass being live + the runtime reporting updated types;
        // a plain force-render (UpdatedTypes == null) is a no-op.
        if (hotReloadRender)
            MigrateHotReloadState();

        // Multi-window: scope ReactorApp.ActiveHostInternal to this pass for the process-wide
        // consumers that still read it (hot reload, charting activation, devtools). Window
        // hooks and TitleBar handling do NOT: they read the owner this host's reconciler
        // records on each RenderContext, because this static is repointed by a window opened
        // mid-render and is not scoped at all for virtualized-row renders. Restore the
        // previous value in the finally so re-entrant renders unwind correctly.
        // (spec 036 §3.4 / §7.1, issue #1396)
        var prevActiveHost = ReactorApp.ActiveHostInternal;
        ReactorApp.ActiveHostInternal = this;

        void RecoverFromHookOrder(HookOrderException ex, RenderContext ctx, string mode)
        {
            double renderMs = _phaseSw.Elapsed.TotalMilliseconds;
            // This path returns without reconciling, so nothing downstream will consume
            // or retire what the aborted render claimed (issue #1262).
            Controls.Validation.ValidationRenderScope.AbandonPendingClaims();
            // The aborted attempt still ran Render(); report it (the retry reports itself).
            TraceRootRendered(hotReloadRender: true, renderMs);
            _logger?.LogWarning(ex,
                "Hot reload: hook order/type changed — resetting {Mode} state and re-rendering",
                mode);
            ctx.ResetForHotReload();
            // The retry runs outside a hot-reload pass; keep ComponentRendered attributing
            // it to hot reload: the root here, and its children via the reconciler.
            _rootDiagnostics.MarkHotReloadRetry();
            _reconciler.HotReloadRetryPending = true;
            RequestRender();
        }

        // Which phase the outer catch attributes a failure to (issue #1291).
        var failurePhase = RenderErrorSource.Reconcile;
        // The root whose effects are being flushed, captured before app code runs: an effect
        // can Mount() a replacement root and then throw, and the failure is the original's.
        Component? effectsRoot = null;
        // Ended before the root effects, or by the finally on any early exit.
        Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.ComponentSpan rootPerfSpan = default;
        try
        {
            if (_deferredRetirements is not null)
            {
                failurePhase = RenderErrorSource.Cleanup;
                RetireDeferredRoots();
                failurePhase = RenderErrorSource.Reconcile;
            }
            // Snapshot the root this pass renders, after deferred retirement (whose cleanups
            // may Mount) and before any of its code runs (which may Mount again; RenderLoop
            // clears the snapshot when the pass ends).
            _renderingRoot = _rootComponent;
            _renderingRootDiagnostics = _rootDiagnostics;
            _renderingFuncContext = _rootComponent is null ? _funcContext : null;
            _renderingMountSite = _mountSite.Value;
            // Same snapshot for component inspection: Render() can Mount() a replacement, and the
            // tree this pass commits is still the original root's.
            var passRoot = new RenderedRoot(_rootComponent, _funcContext, _rootRenderFunc);

            Element? newTree = null;

            // Before the root render, so a resource notification that lands while the tree is
            // being built stays pending for the render it queues instead of being taken by this
            // pass, whose render may already have read the old resources.
            _reconciler.BeginRootPass();
            bool reuseRoot = _reconciler.BeginRootPassRequests(!hotReloadRender && !_showingErrorContent && !_releaseReplacedTreeOnNullRender
                && _currentTree is not null && _currentControl is not null, _currentControl);

            _phaseSw.Restart();

            // Propagate accessibility state to D3Charts thread-statics so all
            // chart rendering picks up forced-colors / reduced-motion. Skipped
            // entirely (no D3Charts type touch, no cctor cascade) when no
            // chart has ever been mounted in this host. PushChartingState is
            // a separate method so the JIT doesn't load Charting.D3Charts
            // when Render() is compiled.
            // Volatile read so a chart-element create on a background thread
            // that flipped _chartingActiveFlag is observed by this UI-thread
            // render. Plain reads can hoist past the Interlocked write under
            // sufficiently aggressive JITs.
            if (Volatile.Read(ref _chartingActiveFlag) != 0) PushChartingState();

            // Issue #660 (#179): RequestRender has an optional `force` parameter,
            // so it can't bind to an Action method group — cache the wrapper once
            // instead of allocating `() => RequestRender()` every render.
            Action rerender = _rerenderAction ??= () => RequestRender();

            // ComponentRendered times the root's Render() alone; _phaseSw (the PERF "tree"
            // phase) also covers the charting-state push above.
            _rootRenderOffsetMs = _phaseSw.Elapsed.TotalMilliseconds;

            if (!reuseRoot && Microsoft.UI.Reactor.Core.Diagnostics.ReactorPerfTrace.ComponentEnabled
                && (_rootComponent is not null || (_rootRenderFunc is not null && _funcContext is not null)))
                rootPerfSpan = BeginRootPerfSpan(hotReloadRender);

            // Captured before app code runs: the root's Render() can Mount() a replacement
            // root and then throw, and the failure belongs to the component that threw.
            if (reuseRoot)
                newTree = _currentTree;
            else if (_rootComponent is { } renderingRoot)
            {
                renderingRoot.Context.BeginRender(RootRerenderAction(), this);
                try
                {
                    using (ValidationRenderScope.Begin(null))
                    {
                        newTree = ValidationRenderScope.ApplyProvide(renderingRoot.Render());
                    }
                }
                catch (HookOrderException ex) when (hotReloadRender)
                {
                    RecoverFromHookOrder(ex, renderingRoot.Context, "component");
                    return;
                }
                catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
                {
                    // Sampled before any debugger break or logging: this is the render's time.
                    double renderMs = _phaseSw.Elapsed.TotalMilliseconds;
                    Debugger.BreakForUserUnhandledException(ex);
                    _logger?.LogError(ex, "Component Render() threw");
                    // Before the fallback: the app's handler may call Propagate(), which throws.
                    Reconciler.EmitRenderError(
                        Microsoft.UI.Reactor.Core.Diagnostics.ComponentNames.For(renderingRoot, element: null), ex);
                    ShowRootRenderError(ex, hotReloadRender, renderingRoot.GetType().Name, renderMs);
                    return;
                }
                // A propagation the app requested (RenderError.Propagate()) leaves without a
                // fallback; the root's Render() still ran, so report it on the way out (also marks
                // the root rendered for the perf span's next reason).
                catch (Exception) when (Microsoft.UI.Reactor.Core.Diagnostics.ComponentRenderTrace.IsEnabled || rootPerfSpan.IsActive)
                {
                    TraceRootRendered(hotReloadRender, _phaseSw.Elapsed.TotalMilliseconds);
                    throw;
                }
            }
            else if (_rootRenderFunc is not null && _funcContext is not null)
            {
                _funcContext.BeginRender(RootRerenderAction(), this);
                try
                {
                    using (ValidationRenderScope.Begin(null))
                    {
                        newTree = ValidationRenderScope.ApplyProvide(_rootRenderFunc(_funcContext));
                    }
                }
                catch (HookOrderException ex) when (hotReloadRender)
                {
                    RecoverFromHookOrder(ex, _funcContext, "function-component");
                    return;
                }
                catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
                {
                    // Sampled before logging: this is the render's time.
                    double renderMs = _phaseSw.Elapsed.TotalMilliseconds;
                    _logger?.LogError(ex, "Function component threw");
                    // Before the fallback: the app's handler may call Propagate(), which throws.
                    Reconciler.EmitRenderError(nameof(FuncElement), ex);
                    ShowRootRenderError(ex, hotReloadRender, componentName: null, renderMs);
                    return;
                }
                // See the component branch: report an app-requested propagation on the way out.
                catch (Exception) when (Microsoft.UI.Reactor.Core.Diagnostics.ComponentRenderTrace.IsEnabled || rootPerfSpan.IsActive)
                {
                    TraceRootRendered(hotReloadRender, _phaseSw.Elapsed.TotalMilliseconds);
                    throw;
                }
            }

            double treeBuildMs = _phaseSw.Elapsed.TotalMilliseconds;

            if (newTree is null)
            {
                // A root whose Render() returned null still rendered; there is just no
                // content to reconcile. (No root at all is not a render.)
                if (_rootComponent is not null || _rootRenderFunc is not null)
                    TraceRootRendered(hotReloadRender, treeBuildMs);
                if (_releaseReplacedTreeOnNullRender)
                    ReleaseReplacedTree();
                if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
                    && Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourcePublisher.IsEnabled)
                    RepublishRetainedRoot();
                // The root rendered (to nothing) and its hooks are live: publish it like the
                // non-null path does, so diagnostics can reach it. Claimed only into an empty
                // container, as for an Empty() render.
                // Not while it keeps an error fallback on screen: that content is not the root's.
                if (!passRoot.IsEmpty && !_showingErrorContent)
                {
                    _renderedRoot = passRoot;
                    if (_currentControl is null && ContentTarget is { Child: null } nullTarget && !OwnsContentTarget(nullTarget))
                        ClaimContentTarget();
                }
                // Commit the render like any other: the root's effects still run, and a
                // failure among them is routed as an effect failure by the outer catch.
                rootPerfSpan.Dispose();
                rootPerfSpan = default;
                failurePhase = RenderErrorSource.Effects;
                // Captured like the non-null path's, so a failure is named after this root.
                effectsRoot = _rootComponent;
                using (BeginRootEffectsPerfSpan(effectsRoot))
                {
                    if (effectsRoot is not null)
                        effectsRoot.Context.FlushEffects();
                    else if (_funcContext is not null)
                        _funcContext.FlushEffects();
                }
                failurePhase = RenderErrorSource.Reconcile;
                return;
            }
            if (!reuseRoot) TraceRootRendered(hotReloadRender, treeBuildMs);

            _phaseSw.Restart();

            // Restore captured animation scope so ApplyModifiers routes through
            // compositor animations instead of direct property sets.
            var capturedCurve = Interlocked.Exchange(ref _pendingAnimationCurve, null);
            if (capturedCurve is not null)
                AnimationScope.PushScope(capturedCurve);

            // Same restore for the Animations.Animate ambient (spec 042 §6).
            // The scope re-pushes the captured snapshot onto the AsyncLocal
            // so reconcile-time consumers (KeyedListDiff, ChildReconciler)
            // see the same intent the originating setter saw.
            var capturedAmbient = Interlocked.Exchange(ref _pendingAmbientAnimation, null);
            using var ambientRestore = capturedAmbient is not null
                ? new Microsoft.UI.Reactor.Core.Internal.AnimationAmbient.Scope(capturedAmbient)
                : default;

            // Guarded inline (not through a local) so ILC's scanner folds the switch and drops
            // the publishing path entirely from a build without Reactor.DevtoolsSupport.
            if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
                && Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourcePublisher.IsEnabled)
                _reconciler.DiagnosticRootOwner = DiagnosticRootName();
            UIElement? newControl;
            // Component effects wait until the new tree is attached (issue #1918).
            _reconciler.HoldEffects();
            try
            {
                newControl = _reconciler.Reconcile(
                    _currentTree,
                    newTree,
                    _currentControl,
                    rerender
                );
                // A component the pass missed gets the full render its request used to make.
                _reconciler.FinishRootPassRequests(rerender);
            }
            finally
            {
                // The root owner names what this pass renders; a row an ItemsRepeater realizes
                // or reuses later, during layout, has no known owner (see CurrentDiagnosticOwner).
                _reconciler.DiagnosticRootOwner = null;
                if (capturedCurve is not null)
                    AnimationScope.PopScope();
            }

            // Single unified install path: any dev overlay flag → install the
            // shared wrapper (once). Sub-overlays paint into the shared Canvas
            // via OverlayHostWiring's root ContainerVisual.
            bool anyOverlayOn = AnyOverlayFlagOn;

            if (anyOverlayOn)
                _overlayWiring ??= new OverlayHostWiring(_dispatcherQueue);

            // Per-feature teardown: if a flag flipped off while another is
            // still on, dispose just that sub-overlay. The shared wrapper
            // stays put for the remaining overlay.
            _overlayWiring?.ApplyFlagState();

            if (newControl != _currentControl)
            {
                UIElement? contentToSet = newControl;
                if (anyOverlayOn)
                    contentToSet = _overlayWiring!.SetContentViaWrapper(newControl);
                if (ContentTarget is not null)
                {
                    ContentTarget.Child = contentToSet;
                    ClaimContentTarget();
                }
                else
                {
                    _window.Content = contentToSet;
                    ReleaseContentTarget();
                }
                AttachThemeListener(newControl);
            }
            else if (anyOverlayOn && _overlayWiring!.WrapperRoot is null)
            {
                // Flag flipped on mid-session. Detach the current content
                // before re-parenting into the wrapper slot — WinUI throws
                // "Element already has a logical parent" if we skip this.
                if (ContentTarget is not null)
                    ContentTarget.Child = null;
                else
                    _window.Content = null;
                var wrapper = _overlayWiring.SetContentViaWrapper(newControl);
                if (ContentTarget is not null)
                {
                    ContentTarget.Child = wrapper;
                    ClaimContentTarget();
                }
                else
                {
                    _window.Content = wrapper;
                    ReleaseContentTarget();
                }
                Debug.WriteLine($"[Reactor.Overlay] wrapper installed mid-session; content={newControl?.GetType().Name ?? "null"}");
            }
            else if (!anyOverlayOn && _overlayWiring?.WrapperRoot is not null)
            {
                // All overlay flags off — tear down the wrapper and reinstate
                // the raw control. Explicitly detach the content from the
                // wrapper's slot first, otherwise WinUI throws "Element
                // already has a logical parent" when we re-attach it to the
                // window.
                _overlayWiring.DetachContent();
                if (ContentTarget is not null)
                {
                    ContentTarget.Child = newControl;
                    ClaimContentTarget();
                }
                else
                {
                    _window.Content = newControl;
                    ReleaseContentTarget();
                }
                _overlayWiring.Dispose();
                _overlayWiring = null;
            }

            _currentControl = newControl;
            _currentTree = newTree;
            _renderedRoot = passRoot;
            _showingErrorContent = false;
            // An Empty() render may write nothing (the container was already empty), yet the
            // container now shows this root: claim it alongside the published root. Only an empty
            // container: an occupied one still shows another host's content, which keeps it.
            if (newControl is null && ContentTarget is { Child: null } emptyTarget && !OwnsContentTarget(emptyTarget))
                ClaimContentTarget();
            // A root replaced during this pass (it called Mount) still committed its own tree;
            // that tree is the replacement's to release if its first render produces nothing.
            _releaseReplacedTreeOnNullRender = RootReplacedDuringPass;
            if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
                && Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourcePublisher.IsEnabled)
                _reconciler.PublishRootSource(
                    newControl, newTree, DiagnosticRootName(),
                    DiagnosticRootHooks());
            _rootDiagnostics.TrackContent(newControl);
            OwningWindow?.OnHostContentRendered(newControl);

            // Spec 033 §6 — apply (or clear) the SystemBackdrop modifier carried on
            // the root tree's modifiers. A no-op when the modifier hasn't changed
            // since the last apply.
            _backdropApplier.Apply(newTree?.Modifiers?.Backdrop);

            // Start any connected animations now that the new tree is in the visual tree
            _reconciler.FlushConnectedAnimations();

            // Schedule overlay flushes after layout so elements have final
            // bounds. The flush is a no-op when the highlight flag is off.
            _overlayWiring?.ScheduleHighlightFlush(_reconciler);

            double reconcileMs = _phaseSw.Elapsed.TotalMilliseconds;

            _phaseSw.Restart();

            // The root's span covers its render, the reconcile and the commit; effects are separate.
            rootPerfSpan.Dispose();
            rootPerfSpan = default;
            // State an effect sets animates like the change that led to it.
            if (capturedCurve is not null)
                AnimationScope.PushScope(capturedCurve);
            try { _reconciler.RunHeldEffects(); }
            finally
            {
                if (capturedCurve is not null)
                    AnimationScope.PopScope();
            }
            failurePhase = RenderErrorSource.Effects;
            if (!reuseRoot)
            {
                effectsRoot = _rootComponent;
                using var effectsSpan = BeginRootEffectsPerfSpan(effectsRoot);
                if (effectsRoot is not null)
                    effectsRoot.Context.FlushEffects();
                else if (_funcContext is not null)
                    _funcContext.FlushEffects();
            }
            failurePhase = RenderErrorSource.Reconcile;

            double effectsMs = _phaseSw.Elapsed.TotalMilliseconds;

            // Feed RenderPriorityPolicy so the next RequestRender knows whether
            // to demote to Low priority. Stored as the most-recent measurement
            // — no smoothing — so a single slow render is enough to back off,
            // and a single fast render is enough to return to Normal priority.
            // Issue #660 (#185): single writer (this UI-thread Render); the
            // off-thread RequestRender readers use Volatile.Read, so a release
            // Volatile.Write suffices — no need for a full-barrier Interlocked.
            Volatile.Write(ref _lastRenderMs, treeBuildMs + reconcileMs + effectsMs);

            OnRenderComplete?.Invoke(treeBuildMs, reconcileMs, effectsMs);

#if DEBUG
            _logger?.LogDebug(
                "RECONCILE: tree={TreeBuildMs:F2}ms  reconcile={ReconcileMs:F2}ms  effects={EffectsMs:F2}ms  total={TotalMs:F2}ms  |  diffed={Diffed}  skipped={Skipped}  created={Created}  modified={Modified}",
                treeBuildMs, reconcileMs, effectsMs, treeBuildMs + reconcileMs + effectsMs,
                _reconciler.DebugElementsDiffed, _reconciler.DebugElementsSkipped,
                _reconciler.DebugUIElementsCreated, _reconciler.DebugUIElementsModified);
#endif

            // Accumulate and report every ~1 second
            _treeBuildSum += treeBuildMs;
            _reconcileSum += reconcileMs;
            _effectsSum += effectsMs;
            _renderCount++;
            _totalRenderCount++;

            // Issue #660 (#186): the per-frame report gate compared
            // Stopwatch.Elapsed.TotalSeconds — a TimeSpan construction + double
            // division every render. ElapsedMilliseconds is a plain long read;
            // compare against 1000 instead. The (rare) report branch still uses
            // the precise TotalSeconds for the FPS figure.
            if (_reportClock.ElapsedMilliseconds >= 1000 && _renderCount > 0)
            {
                double avgTree = _treeBuildSum / _renderCount;
                double avgReconcile = _reconcileSum / _renderCount;
                double avgEffects = _effectsSum / _renderCount;
                double avgTotal = avgTree + avgReconcile + avgEffects;

                _stats = new RenderStats
                {
                    Fps = _renderCount / _reportClock.Elapsed.TotalSeconds,
                    RendersInWindow = _renderCount,
                    TotalRenders = _totalRenderCount,
                    AvgTreeBuildMs = avgTree,
                    AvgReconcileMs = avgReconcile,
                    AvgEffectsMs = avgEffects,
                    AvgTotalMs = avgTotal,
                    LastDiffed = _reconciler.DebugElementsDiffed,
                    LastSkipped = _reconciler.DebugElementsSkipped,
                    LastCreated = _reconciler.DebugUIElementsCreated,
                    LastModified = _reconciler.DebugUIElementsModified,
                };

                _logger?.LogDebug(
                    "PERF [{RenderCount} renders]: tree={TreeMs:F2}ms  reconcile={ReconcileMs:F2}ms  effects={EffectsMs:F2}ms  total={TotalMs:F2}ms",
                    _renderCount, avgTree, avgReconcile, avgEffects, avgTotal);
                _treeBuildSum = 0;
                _reconcileSum = 0;
                _effectsSum = 0;
                _renderCount = 0;
                _reportClock.Restart();
            }
        }
        catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
        {
            _logger?.LogError(ex, "Render FAILED");
            _reconciler.DropHeldEffects();
            // A root effect failure belongs to the root component and is reported like a
            // child's effect-flush failure (issue #1321) — before the fallback, because the
            // app's handler may call Propagate(), which throws. A commit-phase failure has no
            // single owning component, so it is not a RenderError: it is reported as a
            // CommitError naming the phase and the host's root instead.
            if (failurePhase == RenderErrorSource.Effects)
            {
                Reconciler.EmitRenderError(
                    effectsRoot is not null
                        ? Microsoft.UI.Reactor.Core.Diagnostics.ComponentNames.For(effectsRoot, element: null)
                        : nameof(FuncElement),
                    ex);
            }
            else
            {
                Reconciler.EmitCommitError(failurePhase, DiagnosticRoot, ex);
            }
            ShowErrorFallback(ex, failurePhase,
                failurePhase == RenderErrorSource.Effects ? effectsRoot?.GetType().Name : null);
        }
        finally
        {
            rootPerfSpan.Dispose();
            _reconciler.DropHeldEffects();
            _reconciler.EndRootPass();
            _isRendering = false;
            if (hotReloadRetryPass) _reconciler.HotReloadRetryPending = false;
            ReactorApp.ActiveHostInternal = prevActiveHost;
        }
    }

    /// <summary>
    /// Subscribes to ActualThemeChanged on the root content element so that
    /// ThemeRef-bound properties are re-resolved when the theme switches.
    /// WinUI controls handle theme changes natively via {ThemeResource} bindings,
    /// but Reactor's ThemeRef values are resolved once during reconciliation —
    /// this listener triggers a re-render so they pick up the new theme.
    /// </summary>
    private void AttachThemeListener(UIElement? control)
    {
        if (_themeListenerElement is not null)
            _themeListenerElement.ActualThemeChanged -= OnActualThemeChanged;

        if (control is not FrameworkElement fe)
        {
            _themeListenerElement = null;
            DetachContrastProbe();
            return;
        }

        _themeListenerElement = fe;
        fe.ActualThemeChanged += OnActualThemeChanged;

        // Issue #1506: ActualThemeChanged does not cover a contrast theme being switched on, so
        // a probe on the same root reports it, once WinUI has applied it.
        if (!ReferenceEquals(_contrastProbe?.Owner, fe))
        {
            DetachContrastProbe();
            _contrastProbe = HighContrastProbe.TryAttach(fe, OnContrastThemeApplied, _renderedHighContrast);
        }
    }

    private void DetachContrastProbe()
    {
        if (_contrastProbe is null) return;
        // The next probe starts from this one's state, so a switch it had not reported yet, or
        // one made while the host had no probe, still refreshes the host.
        _renderedHighContrast = _contrastProbe.LastHighContrast;
        _contrastProbe.Dispose();
        _contrastProbe = null;
    }

    private void OnContrastThemeApplied()
    {
        if (_disposed) return;
        _logger?.LogDebug("Contrast theme switched — refreshing theme resources");
        ContrastRefreshCountForTest++;
        // A resource-refresh pass, as Theme.NotifyResourcesChanged does for this host:
        // memoized subtrees hold resolved brushes too.
        Microsoft.UI.Reactor.Core.ThemeRef.InvalidateResolutionCache();
        ((IThemeResourceListener)this).OnThemeResourcesChanged();
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args)
    {
        _logger?.LogDebug("Theme changed to {Theme} — re-rendering", sender.ActualTheme);
        // Issue #660 (#86): drop the (key,theme)->Brush cache so ThemeRef
        // resolves re-read the now-current ThemeDictionaries on the next render.
        Microsoft.UI.Reactor.Core.ThemeRef.InvalidateResolutionCache();
        // Intentionally NOT calling ThemeBindingApplier.ClearStyleCache() here:
        //   - Cached Styles are content-addressed (BuildCacheKey over the
        //     bindings dict) and use {ThemeResource} markup that WinUI
        //     re-resolves live on theme change — no Style regeneration
        //     needed for correctness.
        //   - Issue #522: ClearThemeBindings relies on stable Style identity
        //     to match fe.Style against the cache via ReferenceEquals. Clearing
        //     the cache here would create a window where a coincident
        //     ThemeBindings removal in the same render frame would silently
        //     fail to drop the prior themed Style.
        RequestRender();
    }

    private void OnColorValuesChanged(
        global::Windows.UI.ViewManagement.UISettings sender, object args)
    {
        // ColorValuesChanged does NOT fire for AnimationsEnabled — that arrives on
        // OnAnimationsEnabledChanged. The re-read stays because it is the only path
        // available before Windows 10 2004 (19041), where that event does not exist:
        // there, an animation flip is picked up at the next palette or theme change.
        _isReducedMotion = !sender.AnimationsEnabled;
        // High-contrast palette may also change — re-read to be safe.
        if (_accessibilitySettings is { } a11y)
        {
            _isForcedColors = a11y.HighContrast;
            _forcedColorsTheme = _isForcedColors ? s_chartingBridge?.CaptureForcedColorsTheme() : null;
        }
        // Issue #660 (#86): a palette / high-contrast change can alter the brush
        // a (key,theme) pair resolves to — drop the cache so it re-resolves.
        Microsoft.UI.Reactor.Core.ThemeRef.InvalidateResolutionCache();
        RequestRender();
    }

    private void OnAnimationsEnabledChanged(
        global::Windows.UI.ViewManagement.UISettings sender, object args)
    {
        var value = !sender.AnimationsEnabled;
        // A coincident palette change re-reads the same field through
        // OnColorValuesChanged, so bail out when nothing actually moved.
        if (value == _isReducedMotion) return;
        _isReducedMotion = value;
        // No PushChartingState here, matching OnColorValuesChanged: D3Charts' flags are
        // [ThreadStatic] and this runs on the WinRT notification thread, so a push here
        // would write a copy the render thread never reads. Render() pushes on the UI
        // thread every frame, so RequestRender is what actually propagates this.
        RequestRender();
    }

    /// <summary>
    /// True when the render loop has no pending or in-flight render and no
    /// re-render queued for the next tick. Mirrors the early-out predicate
    /// inside <see cref="WaitForIdleAsync"/>; exposed so test harnesses can
    /// drive bounded-convergence wait loops without polling the same fields
    /// reflectively. The renderPending read uses Volatile.Read so off-thread
    /// callers see a stable snapshot of the Interlocked-managed field.
    /// A disposed host reports idle (nothing left to render, ever) to match
    /// the disposed-arm short-circuit in <see cref="WaitForIdleAsync"/>;
    /// otherwise convergence loops would spin to their pass cap during/after
    /// host teardown and emit misleading non-idle diagnostics.
    /// </summary>
    public bool IsIdle =>
        _disposed ||
        (Volatile.Read(ref _renderPending) == 0 &&
         !_isRendering &&
         !_needsRerender);

    /// <summary>
    /// Awaits until the render loop is idle (no pending or in-flight renders).
    /// Yields to the dispatcher at Low priority in a loop so that Normal-priority
    /// RenderLoop callbacks and Low-priority re-renders all complete before returning.
    /// Used by test harnesses to replace blind Task.Delay waits.
    /// </summary>
    public Task WaitForIdleAsync(int maxYields = 50)
        => RenderLoopIdle.WaitAsync(
            () => IsIdle,
            _dispatcherQueue.TryEnqueue,
            maxYields,
            () => $"renderPending={_renderPending} isRendering={_isRendering} needsRerender={_needsRerender}");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // Retire modal UI before user cleanup can throw or pump the dispatcher.
        _reconciler.RetireContentDialogs();

        ThemeResourceListeners.Unregister(this);
        Core.Diagnostics.ReactorHostRegistry.Unregister(this);

        _window.Closed -= _closedHandler;
        if (_activatedHandler is not null)
        {
            _window.Activated -= _activatedHandler;
            _activatedHandler = null;
        }

        // Theme listener touches UI-affine objects — marshal to UI thread if needed.
        _dispatcherQueue.TryEnqueue(() =>
        {
            if (_themeListenerElement is not null)
                _themeListenerElement.ActualThemeChanged -= OnActualThemeChanged;
            _themeListenerElement = null;
            DetachContrastProbe();
        });

        // Accessibility listener cleanup
        if (_uiSettings is not null)
        {
            _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
            if (UiSettingsCapabilities.HasAnimationsEnabledChanged)
                _uiSettings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged;
        }

        // Issue #1291: with a RenderErrorHandler configured, every cleanup runs and each
        // failure is reported (Source = Cleanup); a requested, unhandled propagation is
        // rethrown once disposal has finished. With no handler they escape as before.
        // The root's and the reconciler's cleanups share one propagation scope, so only
        // the first propagated failure is rethrown, and a nested frame started by app
        // cleanup code cannot disturb it.
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? pendingPropagation = null;
        // Resolved per failure (a cleanup may change the handler), not once per batch.
        Func<RenderErrorHandler?> cleanupHandler = () => EffectiveRenderErrorHandler;
        using (RenderErrorDispatch.EnterPropagationScope())
        {
            // Roots replaced re-entrantly by a pass that never got a successor.
            if (_deferredRetirements is { } deferred)
            {
                _deferredRetirements = null;
                foreach (var (component, funcContext) in deferred)
                {
                    // Cleans up and detaches, so a retained old root or setter does not pin
                    // this disposed host; the first failure escapes once disposal is done.
                    var failure = RetireContexts(component, funcContext);
                    pendingPropagation ??= failure;
                }
            }
            RenderErrorDispatch.RunCleanups(_rootComponent?.Context, cleanupHandler, _rootComponent?.GetType().Name,
                isHostLevel: true, _logger, ref pendingPropagation);
            RenderErrorDispatch.RunCleanups(_funcContext, cleanupHandler, componentName: null,
                isHostLevel: true, _logger, ref pendingPropagation);

            // Clear the SystemBackdrop so a window-reuse path returns to the WinUI
            // default. Skip the actual window write when the window has already been
            // closed/destroyed — touching set_SystemBackdrop on a torn-down window
            // AVs (0xC0000005) and corrupts the backdrop interop for later windows.
            // Best effort either way. (issue #647)
            try { _backdropApplier.Reset(_windowClosed); }
            catch (global::System.Exception ex)
                when (ex is not global::System.OutOfMemoryException and not global::System.StackOverflowException)
            {
                Debug.WriteLine($"[Reactor] backdrop reset on dispose failed (best effort): {ex.GetType().Name}: {ex.Message}");
            }

            // Always dispose the reconciler (it runs every child cleanup), even when a root
            // cleanup already holds the propagation; only then keep the first propagation.
            var reconcilerPropagation = _reconciler.DisposeCollectingPropagation();
            pendingPropagation ??= reconcilerPropagation;
        }
        _rootDiagnostics.Reset();
        _rootComponent = null;
        _rootRenderFunc = null;
        _funcContext = null;
        _currentTree = null;
        if (_currentControl is not null) Reconciler.ReleaseRetainedWrappers(_currentControl);
        _currentControl = null;
        _renderedRoot = default;
        ReleaseContentTarget();

        try { _overlayWiring?.Dispose(); } catch { /* best effort */ }
        _overlayWiring = null;

        ReactorApp.ActiveHostInternal = null;
        pendingPropagation?.Throw();
    }

    private void ShowErrorFallback(Exception ex, RenderErrorSource source, string? componentName = null)
    {
        // The render that failed never reaches Reconcile, so its validation claims have
        // no consumer. Withdraw them here rather than waiting for a next render that may
        // never come (issue #1262).
        Controls.Validation.ValidationRenderScope.AbandonPendingClaims();

        // Issue #1291 — the app's handler (host override, else the app-wide default) may
        // replace the built-in panel, or ask to propagate.
        var error = new RenderError(ex, source, componentName, isHostLevel: true);
        var rerender = _rerenderAction ??= () => RequestRender();
        // Replacing or releasing the old tree must finish even when one of its cleanups
        // throws: the host forgets that tree afterwards, so anything left registered would
        // stay alive. Every cleanup runs; failures are collected and reported below.
        // A swapped-out root's tree follows the disposal contract instead: its cleanup
        // failures are collected and offered to the handler once the outcome is installed.
        var releasedTreeFailures = _releaseReplacedTreeOnNullRender ? new List<Exception>() : null;
        var teardownErrors = new RenderErrorDispatch.TeardownErrors(_logger, releasedTreeFailures);
        var (content, tree, propagate, replacesTree) = RenderErrorDispatch.BuildHostFallback(
            EffectiveRenderErrorHandler, error, _logger,
            install: element =>
            {
                // The fallback's effects wait until it is attached below, like a render's.
                _reconciler.HoldEffects();
                using (_reconciler.IsolateUnmountCleanupFailures(teardownErrors.Add))
                    return _reconciler.Reconcile(_currentTree, element, _currentControl, rerender);
            },
            releaseCurrent: () =>
            {
                if (_currentTree is null) return;
                using (_reconciler.IsolateUnmountCleanupFailures(teardownErrors.Add))
                    _reconciler.Reconcile(_currentTree, null, _currentControl, rerender);
            },
            // The previous root's tree is still shown after a root swap; like an app fallback,
            // it must be released rather than abandoned when the replacement fails.
            currentIsAppFallback: RenderErrorDispatch.IsAppFallback(_currentTree) || _releaseReplacedTreeOnNullRender);
        SetErrorContent(content, tree, replacesTree);
        // An app-supplied fallback tree stands in for the root's content: name the root on it.
        if (tree is not null
            && global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
            && Microsoft.UI.Reactor.Core.Diagnostics.ReactorSourcePublisher.IsEnabled)
            _reconciler.PublishFallbackRootSource(
                _currentControl, DiagnosticRootName(),
                DiagnosticRootHooks());
        // ComponentRendered bookkeeping. A built-in or neutral panel is a raw control, so no
        // Reactor component is on screen any more; the built-in panel's path also leaves the
        // previous tree unmounted, so its ids must be dropped here. An app fallback was
        // reconciled against the previous tree, which kept the mappings current. Either
        // way the root's id now names whatever stands in for its content.
        if (tree is null)
            _reconciler.ForgetComponentDiagnostics();
        _rootDiagnostics.TrackContent(_currentControl);
        if (tree is null)
        {
            _reconciler.DropHeldEffects();
        }
        else
        {
            try
            {
                using (_reconciler.IsolateUnmountCleanupFailures(teardownErrors.Add))
                    _reconciler.RunHeldEffects();
            }
            // Like a fallback that fails to mount: nothing catches what leaves here.
            catch (Exception effectEx) when (effectEx is not OutOfMemoryException and not StackOverflowException
                && !RenderErrorDispatch.IsPropagating(effectEx))
            {
                _logger?.LogError(effectEx, "RenderErrorHandler fallback failed in its effects; showing the neutral fallback");
                SetErrorContent(ErrorFallback.BuildSafePanel(), null, replacesTree: true);
                _reconciler.ForgetComponentDiagnostics();
                _rootDiagnostics.TrackContent(_currentControl);
            }
        }
        teardownErrors.RethrowPropagated();
        if (releasedTreeFailures is not null)
            RenderErrorDispatch.ReportReleasedTreeCleanupFailures(
                releasedTreeFailures, () => EffectiveRenderErrorHandler, _logger)?.Throw();
        // Nothing is shown where the failure happened. Returns only when the app's
        // unhandled-exception callback handled it; otherwise rethrows.
        if (propagate)
            RenderErrorDispatch.RaiseUnhandled(ex);
    }

    // Installs the error content. A handler-supplied fallback is kept as the current tree
    // so the next successful render reconciles away from it (running its cleanups); the
    // built-in panel is a raw control, so the tree is cleared and the next render mounts fresh.
    private void SetErrorContent(UIElement? errorPanel, Element? errorTree, bool replacesTree)
    {
        // Whatever was shown has been replaced; nothing is left for ReleaseReplacedTree,
        // unless this is the outgoing attempt of a root replaced during this pass: the
        // content it leaves behind is the replacement's to release.
        _releaseReplacedTreeOnNullRender = RootReplacedDuringPass && (errorPanel is not null || errorTree is not null);
        if (_overlayWiring is not null && _overlayWiring.TryShowErrorInWrapper(errorPanel))
        {
            // shared overlay wrapper took it
        }
        else if (ContentTarget is not null)
        {
            ContentTarget.Child = errorPanel;
            ClaimContentTarget();
        }
        else
        {
            _window.Content = errorPanel;
            ReleaseContentTarget();
        }
        _currentControl = errorPanel;
        _currentTree = errorTree;
        // A fallback is shown, not the root's output, so no root is described from it.
        _renderedRoot = default;
        _showingErrorContent = errorPanel is not null || errorTree is not null;
        // When the handler's outcome replaced (and released) the tree, the theme listener
        // moves to the new content like any content swap, or is detached when there is none,
        // so it neither pins the released root nor misses a ThemeRef-bound app fallback. The
        // owning window likewise moves its background-drag and SizeToContent hooks off the
        // released root. The no-handler built-in panel keeps the pre-#1291 behavior.
        if (replacesTree)
        {
            AttachThemeListener(errorPanel);
            OwningWindow?.OnHostContentRendered(errorPanel);
        }
    }
}
