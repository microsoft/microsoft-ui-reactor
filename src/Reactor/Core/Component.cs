using Microsoft.UI.Reactor.Hooks;

namespace Microsoft.UI.Reactor.Core;

/// <summary>
/// Base class for stateful components (like React class components, but using hooks).
/// Components hold a RenderContext that tracks their hook state across re-renders.
/// </summary>
// <snippet:render-loop>
public abstract class Component
{
    // Settable so the reconciler can transfer a live RenderContext (hooks +
    // cleanups) onto a freshly-constructed instance when a Hot Reload edit
    // mints a new component Type token (spec 049 §7 subtree migration). Outside
    // that path the value is the per-instance context created here.
    internal RenderContext Context { get; set; } = new();

    /// <summary>
    /// Override to describe the UI. Use UseState, UseEffect, etc. from the context.
    /// Must call hooks in the same order every render.
    /// </summary>
    public abstract Element Render();

    /// <summary>
    /// Controls whether this propless component should re-render when its parent re-renders.
    /// Default: false — propless components only re-render from their own state changes or context changes.
    /// Override and return true to re-render whenever the parent re-renders and creates this
    /// component's element again; an element instance the parent hands back unchanged (cached,
    /// or a pass the parent itself skipped) re-renders it only when a context it reads changed,
    /// whatever this returns.
    /// Overriding it is rarely needed: context reads through UseContext are already tracked, and other data
    /// the component shows belongs in state, a context or an observable. A
    /// <see cref="Component{TProps}"/> never calls this overload; it uses
    /// <c>ShouldUpdate(oldProps, newProps)</c>.
    /// </summary>
    protected internal virtual bool ShouldUpdate() => false;
// </snippet:render-loop>

    // ── Hook convenience methods (delegate to Context) ─────────────

    protected (T Value, Action<T> Set) UseState<T>(T initialValue, bool threadSafe = false)
        => Context.UseState(initialValue, threadSafe);

    protected (T Value, Action<Func<T, T>> Update) UseReducer<T>(T initialValue, bool threadSafe = false)
        => Context.UseReducer(initialValue, threadSafe);

    /// <summary>
    /// Redux-style reducer: takes a reducer function (state, action) => newState.
    /// Returns (currentState, dispatch) where dispatch sends an action through the reducer.
    /// </summary>
    protected (TState Value, Action<TAction> Dispatch) UseReducer<TState, TAction>(
        Func<TState, TAction, TState> reducer, TState initialValue, bool threadSafe = false)
        => Context.UseReducer(reducer, initialValue, threadSafe);

    protected void UseEffect(Action effect, params object[] dependencies)
        => Context.UseEffect(effect, dependencies);

    /// <summary>Typed-arity <see cref="UseEffect(Action, object[])"/> — passes one dependency
    /// positionally, avoiding the <c>params object[]</c> allocation and value-type boxing.</summary>
    protected void UseEffect<T1>(Action effect, T1 d1)
        => Context.UseEffect(effect, d1);

    /// <inheritdoc cref="UseEffect{T1}(Action, T1)"/>
    protected void UseEffect<T1, T2>(Action effect, T1 d1, T2 d2)
        => Context.UseEffect(effect, d1, d2);

    /// <inheritdoc cref="UseEffect{T1}(Action, T1)"/>
    protected void UseEffect<T1, T2, T3>(Action effect, T1 d1, T2 d2, T3 d3)
        => Context.UseEffect(effect, d1, d2, d3);

    protected void UseEffect(Func<Action> effectWithCleanup, params object[] dependencies)
        => Context.UseEffect(effectWithCleanup, dependencies);

    /// <inheritdoc cref="UseEffect{T1}(Action, T1)"/>
    protected void UseEffect<T1>(Func<Action> effectWithCleanup, T1 d1)
        => Context.UseEffect(effectWithCleanup, d1);

    /// <inheritdoc cref="UseEffect{T1}(Action, T1)"/>
    protected void UseEffect<T1, T2>(Func<Action> effectWithCleanup, T1 d1, T2 d2)
        => Context.UseEffect(effectWithCleanup, d1, d2);

    /// <inheritdoc cref="UseEffect{T1}(Action, T1)"/>
    protected void UseEffect<T1, T2, T3>(Func<Action> effectWithCleanup, T1 d1, T2 d2, T3 d3)
        => Context.UseEffect(effectWithCleanup, d1, d2, d3);

    protected T UseMemo<T>(Func<T> factory, params object[] dependencies)
        => Context.UseMemo(factory, dependencies);

    /// <summary>Typed-arity <see cref="UseMemo{T}(Func{T}, object[])"/> — passes one dependency
    /// positionally, avoiding the <c>params object[]</c> allocation and value-type boxing.</summary>
    protected T UseMemo<T, T1>(Func<T> factory, T1 d1)
        => Context.UseMemo(factory, d1);

    /// <inheritdoc cref="UseMemo{T, T1}(Func{T}, T1)"/>
    protected T UseMemo<T, T1, T2>(Func<T> factory, T1 d1, T2 d2)
        => Context.UseMemo(factory, d1, d2);

    /// <inheritdoc cref="UseMemo{T, T1}(Func{T}, T1)"/>
    protected T UseMemo<T, T1, T2, T3>(Func<T> factory, T1 d1, T2 d2, T3 d3)
        => Context.UseMemo(factory, d1, d2, d3);

    protected Action UseCallback(Action callback, params object[] dependencies)
        => Context.UseCallback(callback, dependencies);

    /// <summary>Typed-arity <see cref="UseCallback(Action, object[])"/> — passes one dependency
    /// positionally, avoiding the <c>params object[]</c> allocation and value-type boxing.</summary>
    protected Action UseCallback<T1>(Action callback, T1 d1)
        => Context.UseCallback(callback, d1);

    /// <inheritdoc cref="UseCallback{T1}(Action, T1)"/>
    protected Action UseCallback<T1, T2>(Action callback, T1 d1, T2 d2)
        => Context.UseCallback(callback, d1, d2);

    /// <inheritdoc cref="UseCallback{T1}(Action, T1)"/>
    protected Action UseCallback<T1, T2, T3>(Action callback, T1 d1, T2 d2, T3 d3)
        => Context.UseCallback(callback, d1, d2, d3);

    protected Ref<T> UseRef<T>(T initialValue = default!)
        => Context.UseRef(initialValue);

    protected (double Width, double Height) UseWindowSize(Microsoft.UI.Xaml.Window window)
        => Context.UseWindowSize(window);

    /// <summary>
    /// Parameterless overload — resolves the host window from the current
    /// host's owning window. Returns <c>(0, 0)</c> outside a window.
    /// (spec 036 §5.2)
    /// </summary>
    protected (double Width, double Height) UseWindowSize()
        => Context.UseWindowSize();

    protected bool UseBreakpoint(Microsoft.UI.Xaml.Window window, double minWidth)
        => Context.UseBreakpoint(window, minWidth);

    /// <summary>
    /// Window-inferring overload — takes only <paramref name="minWidth"/> and
    /// resolves the host window from the current host. Returns <c>false</c>
    /// outside a window. (spec 036 §5.2)
    /// </summary>
    protected bool UseBreakpoint(double minWidth)
        => Context.UseBreakpoint(minWidth);

    /// <summary>
    /// Per-monitor DPI of the host window; re-renders on DPI change. Returns
    /// the system primary-monitor DPI when called outside a window.
    /// (spec 036 §5.2)
    /// </summary>
    protected uint UseDpi()
        => Context.UseDpi();

    /// <summary>
    /// Returns the host window or <c>null</c> outside a window. (spec 036 §7)
    /// </summary>
    protected Microsoft.UI.Reactor.ReactorWindow? UseWindow()
        => Context.UseWindow();

    /// <summary>Re-renders on window state changes. (spec 036 §7)</summary>
    protected Microsoft.UI.Reactor.WindowState UseWindowState()
        => Context.UseWindowState();

    /// <summary>Re-renders on window activation changes. (spec 036 §7)</summary>
    protected bool UseIsActive()
        => Context.UseIsActive();

    /// <summary>
    /// Register a synchronous "can the window close right now?" predicate.
    /// (spec 036 §7 / §13.4)
    /// </summary>
    protected void UseClosingGuard(Func<bool> canClose)
        => Context.UseClosingGuard(canClose);

    /// <summary>Opens a single-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.</summary>
    protected Task<Microsoft.Windows.Storage.Pickers.PickFileResult?> PickFileAsync(FilePickerOptions options)
        => Context.PickFileAsync(options);

    /// <summary>Opens a multiple-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.</summary>
    protected Task<IReadOnlyList<Microsoft.Windows.Storage.Pickers.PickFileResult>> PickMultipleFilesAsync(FilePickerOptions options)
        => Context.PickMultipleFilesAsync(options);

    /// <summary>Opens a single-folder picker owned by this component's window. Not a hook: call from a UI-thread event handler.</summary>
    protected Task<Microsoft.Windows.Storage.Pickers.PickFolderResult?> PickFolderAsync(FolderPickerOptions options)
        => Context.PickFolderAsync(options);

    /// <summary>Opens a multiple-folder picker owned by this component's window. Not a hook: call from a UI-thread event handler.</summary>
    protected Task<IReadOnlyList<Microsoft.Windows.Storage.Pickers.PickFolderResult>> PickMultipleFoldersAsync(FolderPickerOptions options)
        => Context.PickMultipleFoldersAsync(options);

    /// <summary>Opens a save-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.</summary>
    protected Task<Microsoft.Windows.Storage.Pickers.PickFileResult?> PickSaveFileAsync(SaveFilePickerOptions options)
        => Context.PickSaveFileAsync(options);

    /// <summary>Subscribes to the host window's position-changed event and re-renders on move. (spec 054 §5.5)</summary>
    protected (double X, double Y) UseWindowPosition()
        => Context.UseWindowPosition();

    /// <summary>Returns the current display snapshot and re-renders when the display layout changes. (spec 054 §5.6)</summary>
    protected IReadOnlyList<Microsoft.UI.Reactor.DisplayInfo> UseDisplays()
        => Context.UseDisplays();

    /// <summary>Returns a covered hint based on the host window's z-order transitions. (spec 054 §5.5)</summary>
    protected bool UseIsCovered()
        => Context.UseIsCovered();

    /// <summary>Applies a lifetime-bound width/height aspect lock to the owning window. (spec 054 §5.2)</summary>
    protected void UseWindowAspectRatio(double? widthOverHeight)
        => Context.UseWindowAspectRatio(widthOverHeight);

    /// <summary>Returns a stable callback that starts the framework-managed window drag/move loop. (spec 054 §5.3)</summary>
    protected Action UseWindowDragMove()
        => Context.UseWindowDragMove();

    /// <summary>
    /// Open or reuse a secondary window keyed by <paramref name="key"/>. Stable
    /// identity across re-renders. (spec 036 §4.3)
    /// </summary>
    protected Microsoft.UI.Reactor.ReactorWindow? UseOpenWindow(
        Microsoft.UI.Reactor.WindowKey key,
        Microsoft.UI.Reactor.WindowSpec spec,
        Func<Component> factory)
        => Context.UseOpenWindow(key, spec, factory);

    /// <summary>
    /// Component mirror of <see cref="RenderContext.UseTrayIcon"/>. Opens
    /// (or reuses by key) a system-tray icon scoped to this component;
    /// closes on unmount. (spec 036 §11.4)
    /// </summary>
    protected Microsoft.UI.Reactor.ReactorTrayIcon? UseTrayIcon(Microsoft.UI.Reactor.TrayIconSpec spec)
        => Context.UseTrayIcon(spec);

    protected T UseObservableTree<T>(T source) where T : global::System.ComponentModel.INotifyPropertyChanged
        => Context.UseObservableTree(source);

    protected T UseObservable<T>(T source) where T : global::System.ComponentModel.INotifyPropertyChanged
        => Context.UseObservable(source);

    protected TSnapshot UseExternalStore<TSnapshot>(
        Func<Action, Action> subscribe,
        Func<TSnapshot> getSnapshot,
        IEqualityComparer<TSnapshot>? comparer = null)
        => Context.UseExternalStore(subscribe, getSnapshot, comparer);

    protected TProp UseObservableProperty<T, TProp>(T source, Func<T, TProp> selector, string propertyName)
        where T : global::System.ComponentModel.INotifyPropertyChanged
        => Context.UseObservableProperty(source, selector, propertyName);

    protected IReadOnlyList<T> UseCollection<T>(global::System.Collections.ObjectModel.ObservableCollection<T> collection)
        => Context.UseCollection(collection);

    protected ColorScheme UseColorScheme()
        => Context.UseColorScheme();

    protected bool UseIsDarkTheme()
        => Context.UseIsDarkTheme();

    /// <summary>
    /// Re-renders when the user's OS reduced-motion preference changes; returns
    /// the current value. Pair with <c>Animations.Animate(...)</c> to opt out
    /// of structural transitions when accessibility settings request it
    /// (WCAG 2.3.3 — spec 042 §6).
    /// </summary>
    protected bool UseReducedMotion()
        => Context.UseReducedMotion();

    /// <summary>
    /// Returns a value that eases toward <paramref name="target"/> once per frame, re-rendering
    /// until it lands. See <see cref="RenderContext.UseAnimatedValue(double, AnimatedValueOptions?)"/>.
    /// </summary>
    protected double UseAnimatedValue(double target, AnimatedValueOptions? options = null)
        => Context.UseAnimatedValue(target, options);

    protected Localization.IntlAccessor UseIntl()
        => Context.UseIntl();

    protected T UseContext<T>(Context<T> context)
        => Context.UseContext(context);

    protected Navigation.NavigationHandle<TRoute> UseNavigation<TRoute>(TRoute initial) where TRoute : notnull
        => Context.UseNavigation(initial);

    protected Navigation.NavigationHandle<TRoute> UseNavigation<TRoute>() where TRoute : notnull
        => Context.UseNavigation<TRoute>();

    protected void UseNavigationLifecycle(
        Action<Navigation.NavigatingToContext>? onNavigatingTo = null,
        Action<Navigation.NavigatedToContext>? onNavigatedTo = null,
        Action<Navigation.NavigatingFromContext>? onNavigatingFrom = null,
        Action<Navigation.NavigatedFromContext>? onNavigatedFrom = null)
        => Context.UseNavigationLifecycle(onNavigatingTo, onNavigatedTo, onNavigatingFrom, onNavigatedFrom);

    protected void UseSystemBackButton<TRoute>(
        Navigation.NavigationHandle<TRoute> nav,
        Microsoft.UI.Xaml.Window window) where TRoute : notnull
        => Context.UseSystemBackButton(nav, window);

    protected (T Value, Action<T> Set) UsePersisted<T>(string key, T initialValue)
        => Context.UsePersisted(key, initialValue);

    /// <summary>
    /// Persisted-state hook with explicit scope (spec 033 §2). Prefer this over
    /// the two-arg overload in new code so the call site documents whether the
    /// state is per-window or process-wide.
    /// </summary>
    protected (T Value, Action<T> Set) UsePersisted<T>(string key, T initialValue, PersistedScope scope)
        => Context.UsePersisted(key, initialValue, scope);

    protected Command UseCommand(Command command)
        => Context.UseCommand(command);

    protected Command<T> UseCommand<T>(Command<T> command)
        => Context.UseCommand(command);

    protected Hooks.AnnounceHandle UseAnnounce()
        => Context.UseAnnounce();

    protected bool UseHighContrast()
        => Context.UseHighContrast();

    protected string? UseHighContrastScheme()
        => Context.UseHighContrastScheme();

    protected AsyncValue<T> UseResource<T>(
        Func<CancellationToken, Task<T>> fetcher,
        object[] deps,
        Hooks.ResourceOptions? options = null)
        => Context.UseResource(fetcher, deps, options);

    protected AsyncValue<T> UseResource<T>(
        Func<CancellationToken, Task<T>> fetcher,
        QueryCache cache,
        object[] deps,
        Hooks.ResourceOptions? options = null)
        => Context.UseResource(fetcher, cache, deps, options);

    protected InfiniteResource<TItem> UseInfiniteResource<TItem, TCursor>(
        Func<TCursor?, CancellationToken, Task<Page<TItem, TCursor>>> fetchPage,
        object[] deps,
        InfiniteResourceOptions? options = null)
        => Context.UseInfiniteResource(fetchPage, deps, options);

    /// <summary>Projects a data source into a paged resource using the ambient query cache.</summary>
    /// <remarks>
    /// The initial page size comes from <c>options.PageSize</c> (default 50) when
    /// <paramref name="options"/> is supplied, or <c>request.PageSize</c> otherwise,
    /// and is clamped to at least 1.
    /// This size stays fixed across renders and query restarts. To change it,
    /// have the parent remount the calling component with a different key,
    /// e.g. <c>.WithKey($"tasks:{pageSize}")</c>, or increment a parent-owned
    /// reset version used by <c>.WithKey($"tasks:{resetVersion}")</c>.
    /// </remarks>
    protected InfiniteResource<TItem> UseDataSource<TItem>(
        Data.IDataSource<TItem> source,
        Data.DataRequest request,
        InfiniteResourceOptions? options = null)
        => Data.DataSourceResourceExtensions.UseDataSource(Context, source, request, options);

    protected Hooks.Mutation<TInput, TResult> UseMutation<TInput, TResult>(
        Func<TInput, CancellationToken, Task<TResult>> mutator,
        Hooks.MutationOptions<TInput, TResult>? options = null)
        => Context.UseMutation(mutator, options);
}

/// <summary>
/// Interface for setting props without reflection.
/// </summary>
internal interface IPropsReceiver
{
    void SetProps(object props);

    /// <summary>Boxed current props, for diagnostics (no reflection).</summary>
    object? PropsBoxed { get; }

    /// <summary>The declared props type (<c>TProps</c>), for diagnostics.</summary>
    Type PropsType { get; }
}

/// <summary>
/// Interface for comparing props without reflection (avoids per-reconcile GetMethod/Invoke overhead).
/// </summary>
internal interface IPropsComparable
{
    bool CompareProps(object? oldProps, object? newProps);
}

/// <summary>
/// Base class for components that receive typed props (e.g., navigation parameters).
/// Props are set by the host before rendering.
/// </summary>
public abstract class Component<TProps> : Component, IPropsReceiver, IPropsComparable
{
    /// <summary>
    /// The typed props passed to this component by its parent or host.
    /// </summary>
    public TProps Props { get; internal set; } = default!;

    void IPropsReceiver.SetProps(object props) => Props = (TProps)props;

    object? IPropsReceiver.PropsBoxed => Props;

    Type IPropsReceiver.PropsType => typeof(TProps);

    bool IPropsComparable.CompareProps(object? oldProps, object? newProps)
        => ShouldUpdate((TProps?)oldProps, (TProps?)newProps);

    /// <summary>
    /// Controls whether this component should re-render when its parent re-renders with new props.
    /// Default: structural equality via record Equals — record props get auto-comparison for free;
    /// class props need an Equals override.
    /// Override for custom comparison logic. Not consulted for an element instance the parent
    /// hands back unchanged (cached, or a pass the parent itself skipped): that re-renders this
    /// component only when a context it reads changed.
    /// </summary>
    protected internal virtual bool ShouldUpdate(TProps? oldProps, TProps? newProps)
        => !Equals(oldProps, newProps);
}
