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

// Reconciler partial: Context scopes, provider/theme change tracking, and context replay for virtualized realization.
public sealed partial class Reconciler
{
    // ════════════════════════════════════════════════════════════════════
    //  Disposable wrappers for V1 MountContext (1.6)
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Spec 047 §14 Phase 1 (1.6) — typed context push that returns an
    /// <see cref="IDisposable"/> the handler disposes when its scope ends.
    /// The underlying scope is the same one used by built-in ContextProvider
    /// elements.
    /// </summary>
    internal IDisposable PushContextDisposable<T>(Context<T> context, T value)
    {
        var dict = new Dictionary<ContextBase, object?>(1) { [context] = value };
        // A handler push has no previous value to compare against, so it never enters a
        // provider change; skip checks below it stay on for as long as it is pushed, and it
        // counts as a change for subtrees that compare stamps (ContextStamp).
        _untrackedPushDepth++;
        _dispatchPushedContext = true;
        _hasHandlerPushes = true;
        _contextScope.BumpProviderGeneration();
        _contextScope.Push(dict);
        return new PopOnDispose(this, 1);
    }

    // Whether the V1 handler dispatch currently open (see BeginHandlerDispatch) pushed a value.
    // Saved and reset per dispatch, so a child handler's push isn't attributed to its parent.
    private bool _dispatchPushedContext;

    // Set once any handler pushes a value, so apps that never do skip the per-control state
    // reads in Begin/EndHandlerDispatch.
    private bool _hasHandlerPushes;

    // Advances each time a dispatch records a push on its control (ReactorState.HandlerPushedSeq).
    private long _handlerPushSeq;

    /// <summary>
    /// Opens a V1 handler's Mount or Update dispatch for <paramref name="control"/> (null on
    /// Mount, before the handler creates it). A handler whose last dispatch pushed context
    /// values may push different ones or none this time, which can leave a reference-stable
    /// consumer below it stale, so its Update runs as a provider change. Pass the result to
    /// <see cref="EndHandlerDispatch"/> with the control the dispatch produced.
    /// </summary>
    internal HandlerDispatch BeginHandlerDispatch(UIElement? control)
    {
        bool pushedBefore = _hasHandlerPushes && control is FrameworkElement fe
            && TryGetReactorState(fe, out var state) && state.HandlerPushedSeq != 0;
        if (pushedBefore) EnterProviderChange();
        var dispatch = new HandlerDispatch(_dispatchPushedContext, pushedBefore, _handlerPushSeq);
        _dispatchPushedContext = false;
        return dispatch;
    }

    internal void EndHandlerDispatch(in HandlerDispatch dispatch, UIElement? control)
    {
        if (dispatch.EnteredChange) ExitProviderChange();
        bool pushed = _dispatchPushedContext;
        _dispatchPushedContext = dispatch.OuterPushed;
        if (control is not FrameworkElement fe) return;
        if (pushed)
            GetOrCreateReactorState(fe).HandlerPushedSeq = ++_handlerPushSeq;
        // A layer that shares the control (a decorator around its target) ends after the
        // target's dispatch: keep a push the target recorded during this dispatch.
        else if (_hasHandlerPushes && TryGetReactorState(fe, out var state)
            && state.HandlerPushedSeq <= dispatch.SeqAtBegin)
            state.HandlerPushedSeq = 0;
    }

    internal readonly record struct HandlerDispatch(bool OuterPushed, bool EnteredChange, long SeqAtBegin);

    // Internal so V1-owned lifecycle classes can read ambient Context<T> values
    // without exposing the traversal stack itself.
    internal T ReadContext<T>(Context<T> context) => _contextScope.Read(context);

    /// <summary>
    /// Whether a skip check must look below the skipped child for a consumer that now reads
    /// a different context value (or a virtualized host whose snapshot is out of date).
    /// </summary>
    /// <remarks>
    /// Issue #1920: this used to be true whenever any provider was on the stack, so with a
    /// single provider at the root every skipped child paid a COM read and a subtree walk
    /// in every pass. A consumer below a skipped child can only read a new value when a
    /// provider (or a RequestedTheme) on the current path changed in this pass: the pass
    /// starts at the root, a provider whose values changed can't be skipped (ShallowEquals
    /// compares ContextValues), and its Update enters a provider change for its subtree.
    /// That holds only for subtrees the pass that changed the provider reached. A cached
    /// navigation page records <see cref="ContextStamp"/> and comes back through
    /// <see cref="EnterContextRecheck"/>; a virtualized host whose row refresh missed the change
    /// stays in the pending-row-refresh set until a refresh reaches its rows. Two more cases
    /// keep the checks on: a replayed host snapshot (a reused row may have been built under an
    /// older snapshot), and values a handler pushes through <c>MountContext.PushContext</c>,
    /// which bypass change tracking.
    /// </remarks>
    internal bool MayHaveChangedContext
        => _providerChangeDepth > 0 || _themeChangeDepth > 0 || _contextScope.IsReplayingValues
            || _untrackedPushDepth > 0 || _pendingRowRefreshes is { Count: > 0 };

    // Handler-pushed values currently on the stack (PushContextDisposable).
    private int _untrackedPushDepth;

    // Virtualized hosts (by capture) whose realized rows missed a provider or theme change:
    // the row refresh was deferred (ElementFactory.ShouldSkipRefresh, the data grid
    // mid-scroll) or couldn't reach every row. While any is pending, skip checks stay on, so
    // an ancestor (or the host itself, when its element is reference-stable) declines its skip
    // on the walk that finds the stale rows, and the host's next refresh reaches them.
    private HashSet<ContextCapture>? _pendingRowRefreshes;

    internal void SetPendingRowRefresh(ContextCapture capture, bool pending)
    {
        if (pending)
        {
            (_pendingRowRefreshes ??= new()).Add(capture);
            capture.PendingRowRefreshOwner = this;
        }
        else if (_pendingRowRefreshes?.Remove(capture) == true)
            capture.PendingRowRefreshOwner = null;
    }

    // Disposal drops the tree without detaching its hosts, so their captures never clear.
    private void ReleasePendingRowRefreshes()
    {
        if (_pendingRowRefreshes is not { } pending) return;
        foreach (var capture in pending)
            capture.PendingRowRefreshOwner = null;
        _pendingRowRefreshes = null;
    }

    /// <summary>
    /// Takes the pending row refreshes of hosts under <paramref name="root"/> out of the active
    /// set while the subtree is parked outside the traversal (a cached navigation page), so they
    /// don't keep skip checks on for the rest of the app. Hand the result to
    /// <see cref="ResumePendingRowRefreshes"/> when the subtree comes back.
    /// </summary>
    internal List<ContextCapture>? SuspendPendingRowRefreshes(UIElement root)
    {
        if (_pendingRowRefreshes is not { Count: > 0 }) return null;
        List<ContextCapture>? suspended = null;
        var visited = new HashSet<UIElement>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<UIElement>();
        Action<UIElement> push = stack.Push;
        stack.Push(root);
        // Handler-declared slots too (VisitMountedChildControls), e.g. NavigationView.PaneCustomContent.
        while (stack.Count > 0 && _pendingRowRefreshes.Count > 0)
        {
            var control = stack.Pop();
            if (!visited.Add(control)) continue;
            if (TryGetContextCapture(control) is { } capture && ReferenceEquals(capture.PendingRowRefreshOwner, this))
            {
                SetPendingRowRefresh(capture, false);
                (suspended ??= []).Add(capture);
            }
            VisitMountedChildControls(control, push);
        }
        return suspended;
    }

    internal void ResumePendingRowRefreshes(List<ContextCapture>? suspended)
    {
        if (suspended is null) return;
        foreach (var capture in suspended)
            SetPendingRowRefresh(capture, true);
    }

    /// <summary>
    /// Advances whenever a provider or a RequestedTheme changes anywhere. A subtree the
    /// traversal didn't reach records this when it was last reconciled; a different value
    /// when it comes back means a provider above it may have changed in between. Taken from
    /// <see cref="ContextScope.SnapshotGeneration"/>, so a subtree built while an outdated
    /// snapshot was replayed never records a stamp that looks current.
    /// </summary>
    internal (long Provider, long Theme) ContextStamp => (_contextScope.SnapshotGeneration, _themeGeneration);

    /// <summary>
    /// When <paramref name="mayHaveChanged"/>, reconciling inside the returned scope checks
    /// skipped children for stale consumers as if a provider above them had just changed.
    /// For a subtree coming back after the traversal didn't reach it (see
    /// <see cref="ContextStamp"/>).
    /// </summary>
    internal ContextRecheckScope EnterContextRecheck(bool mayHaveChanged)
    {
        if (!mayHaveChanged) return default;
        _providerChangeDepth++;
        return new ContextRecheckScope(this);
    }

    internal readonly struct ContextRecheckScope(Reconciler? owner) : IDisposable
    {
        public void Dispose()
        {
            if (owner is not null) owner._providerChangeDepth--;
        }
    }

    // Depth of non-skip Updates, on the current traversal path, whose element's own
    // ContextValues differ from the previous render's (a provider added, removed or
    // changed), plus open EnterContextRecheck scopes. Removing the LAST provider leaves the
    // live stack empty, so this, not the stack, is what tells a skip check below it to look
    // for a stale consumer. Host snapshots use the longer-lived
    // ContextScope.ProviderGeneration instead (bumped alongside).
    private int _providerChangeDepth;

    internal void EnterProviderChange()
    {
        _providerChangeDepth++;
        _contextScope.BumpProviderGeneration();
    }

    internal void ExitProviderChange() => _providerChangeDepth--;

    // Same idea for RequestedTheme: depth of non-skip Updates on the current path whose
    // own RequestedTheme changed, plus a generation bumped alongside. A virtualized host
    // records the generation when it is reached; a host skipped below a theme change
    // would keep the previous pass's subtree theme, so the skip check declines it once
    // and its Update re-records the pending theme for rows realized later in the pass.
    private int _themeChangeDepth;
    private long _themeGeneration;

    internal void EnterThemeChange()
    {
        _themeChangeDepth++;
        _themeGeneration++;
    }

    internal void ExitThemeChange() => _themeChangeDepth--;

    // ── Context replay for virtualized realization ─────────────────────
    //
    // ItemsRepeater (IElementFactory.GetElement), ListViewBase
    // (ContainerContentChanging) and the typed TreeView build row content from
    // WinUI layout callbacks. Those run after the traversal that maintains
    // _contextScope has unwound (first realization, scrolling) or re-entrantly in
    // the middle of an unrelated subtree's update (a sibling's synchronous
    // UpdateLayout), so the live stack is either empty or someone else's. Each
    // such host captures the stack whenever it is reconciled, and the realization
    // callbacks replay that capture around the row mount (see EnterRealization).

    // Gates the per-control capture lookups so apps without a virtualized host
    // never pay the attached-state read.
    private bool _hasContextCaptures;

    // The innermost element currently in Mount/Update dispatch. A capture registered
    // by a host handler records this element's type as its owner: a decorator
    // (Flyout, MenuFlyout, …) or a transparent wrapper shares the host's control but
    // sits at a shallower depth, so only the owner's own Update/skip may re-snapshot.
    private Element? _reconcilingElement;
    // The outermost current layer updating this same native control. Custom
    // decorators share modifier priority just like the built-in flyout decorators.
    // A pending clear only vetoes foreground preservation; it does not change tracker lifetime.
    internal (UIElement? Control, Element? Root, ElementModifiers? Modifiers, bool ClearsInteractionStates) ModifierUpdate;
    private bool _hasModifierTargets;
    private Element? _modifierMountParent;
    private List<(UIElement Control, Element Target)>? _modifierMounts;
    // Until the target update returns, its mounted decorator still describes the previous render.
    internal (FrameworkElement? Target, Element? Decorator) UpdatingFlyout;

    private static bool MayHostContextCapture(UIElement control)
        => control is WinUI.ScrollViewer or WinUI.ItemsRepeater or WinUI.ItemsView
            or WinUI.ListViewBase or WinUI.TreeView;

    /// <summary>
    /// Registers <paramref name="host"/> as a virtualized host and snapshots the live
    /// provider stack onto it. Call from the host's Mount, while the traversal is at
    /// the host; the generic Update path refreshes the snapshot from then on.
    /// </summary>
    internal ContextCapture CaptureContextForHost(FrameworkElement host)
    {
        global::System.Diagnostics.Debug.Assert(MayHostContextCapture(host),
            $"{host.GetType().Name} is not covered by MayHostContextCapture; its capture would never refresh.");
        var state = GetOrCreateReactorState(host);
        var capture = state.ContextCapture ??= new ContextCapture { OwnerType = _reconcilingElement?.GetType() };
        capture.Refresh(_contextScope);
        capture.NotePass(_passId, _ambientRequestedTheme, _themeGeneration);
        _hasContextCaptures = true;
        return capture;
    }

    private ContextCapture? TryGetContextCapture(UIElement control)
        => _hasContextCaptures
            && MayHostContextCapture(control)
            && ((FrameworkElement)control).GetValue(ReactorAttached.StateProperty) is ReactorState { ContextCapture: { } capture }
                ? capture
                : null;

    /// <summary>
    /// Re-snapshots a host's provider stack when <paramref name="newEl"/> is the element that
    /// owns the capture; a no-op for any other control or element.
    /// </summary>
    internal void RefreshContextCapture(UIElement control, Element newEl, ElementTheme effectiveTheme)
    {
        if (TryGetContextCapture(control) is { } capture && capture.IsOwnedBy(newEl))
        {
            capture.Refresh(_contextScope);
            capture.NotePass(_passId, effectiveTheme, _themeGeneration);
        }
    }

    /// <summary>
    /// Skip-arm counterpart of <see cref="RefreshContextCapture"/>. The skip arm runs
    /// before the element's own <c>ContextValues</c> are pushed, so they are pushed here
    /// for the snapshot. A decorator sharing the host's control is not the owner, so a
    /// skipped decorator leaves the host's snapshot (taken at the host's own depth)
    /// untouched; if a provider above it changed, the stale check declines that skip and
    /// the decorator's Update reaches the host element.
    /// </summary>
    internal void RefreshContextCaptureOnSkip(UIElement control, Element newEl, ElementTheme effectiveTheme)
    {
        if (TryGetContextCapture(control) is not { } capture || !capture.IsOwnedBy(newEl)) return;
        capture.NotePass(_passId, effectiveTheme, _themeGeneration);
        var own = newEl.ContextValues;
        if (own is not { Count: > 0 })
        {
            capture.Refresh(_contextScope);
            return;
        }
        _contextScope.Push(own);
        try { capture.Refresh(_contextScope); }
        finally { _contextScope.Pop(own.Count); }
    }

    /// <summary>
    /// A standalone snapshot of the live provider stack, for an <see cref="ElementFactory{T}"/>
    /// whose host never registered one (an out-of-tree handler installing the factory).
    /// </summary>
    internal ContextCapture CaptureLiveContext()
    {
        var capture = new ContextCapture();
        capture.Refresh(_contextScope);
        capture.NotePass(_passId, _ambientRequestedTheme, _themeGeneration);
        return capture;
    }

    internal void RefreshLiveContext(ContextCapture capture)
    {
        capture.Refresh(_contextScope);
        capture.NotePass(_passId, _ambientRequestedTheme, _themeGeneration);
    }

    /// <summary>
    /// Opens a realization frame for building a row outside (or re-entrantly inside) the
    /// traversal. Until the returned scope is disposed:
    /// <list type="bullet">
    ///   <item><description>the live provider stack is replaced with <paramref name="capture"/>,
    ///     and the ambient theme is read live off <paramref name="host"/> (see
    ///     <see cref="LiveAmbientTheme"/>);</description></item>
    ///   <item><description>the in-flight pass's per-subtree bookkeeping is set aside, so the
    ///     row is not recorded in an ErrorBoundary's rollback lists (a failing boundary child
    ///     would otherwise tear down a live row in an unrelated list), a row that throws gets
    ///     its own in-tree fallback instead of escaping into WinUI layout, and stagger,
    ///     provider/theme-change state and the diagnostic owner of the surrounding subtree
    ///     do not leak in.</description></item>
    /// </list>
    /// Window hooks need nothing here: they read <see cref="Owner"/>, which every component
    /// render receives regardless of when it runs.
    /// A null capture still isolates; it just leaves the provider stack as it is.
    /// </summary>
    internal RealizationFrame EnterRealization(ContextCapture? capture, UIElement? host)
        => new(this, capture, RealizationTheme(capture, host));

    /// <inheritdoc cref="EnterRealization(ContextCapture?, UIElement?)"/>
    internal RealizationFrame EnterRealization(UIElement host) => EnterRealization(TryGetContextCapture(host), host);

    // Inside the pass that last reached the host, the theme that pass is applying to the
    // host's subtree (its native RequestedTheme modifier lands only after children are
    // dispatched); otherwise the host's live inherited RequestedTheme.
    private ElementTheme RealizationTheme(ContextCapture? capture, UIElement? host)
        => capture is not null && _entryDepth > 0 && capture.PassId == _passId
            ? capture.PassTheme
            : LiveAmbientTheme(host);

    /// <summary>
    /// The theme a row realized into <paramref name="host"/> should resolve ThemeRef
    /// resource overrides against. Read from the host's visual tree rather than captured at
    /// reconcile time, so an ancestor <c>RequestedTheme</c> that changed while the host was
    /// skipped is still seen. Uses the same rule as <see cref="EnterRealizationTheme"/> (the
    /// nearest explicit <c>RequestedTheme</c>, or Default), so a row's recorded realization
    /// theme compares equal whichever path built it.
    /// </summary>
    private static ElementTheme LiveAmbientTheme(UIElement? host) => InheritedRequestedTheme(host);

    /// <summary>
    /// Registers <paramref name="host"/> (see <see cref="CaptureContextForHost"/>) and
    /// hands its capture to <paramref name="factory"/> so <c>GetElement</c> replays it.
    /// </summary>
    internal void AttachContextCapture(IElementFactory factory, FrameworkElement host)
    {
        if (factory is IContextCapturingFactory capturing)
            capturing.ContextCapture = CaptureContextForHost(host);
    }

    internal readonly struct RealizationFrame : IDisposable
    {
        private readonly Reconciler _owner;
        private readonly List<(ContextBase Context, object? Value)>? _previousStack;
        private readonly ElementTheme _previousTheme;
        private readonly List<UIElement>? _previousJournal;
        private readonly List<UIElement>? _previousRoots;
        private readonly int _previousBoundaryDepth;
        private readonly ErrorBoundaryNode? _previousBoundary;
        private readonly int _previousProviderChangeDepth;
        private readonly int _previousThemeChangeDepth;
        private readonly int _previousUntrackedPushDepth;
        private readonly bool _previousDispatchPushed;
        private readonly Element? _previousReconcilingElement;
        private readonly StaggerScope? _previousStagger;
        private readonly string? _previousDiagOwner;
        private readonly string? _previousDiagRootOwner;
        private readonly ContextScope? _previousStringScope;

        internal RealizationFrame(Reconciler owner, ContextCapture? capture, ElementTheme ambientTheme)
        {
            _owner = owner;
            // A row template runs here, outside any entry frame, so built-in strings must read
            // this reconciler's (replayed) scope, not whichever host rendered last.
            _previousStringScope = Localization.ReactorStrings.SwapRenderScope(owner._contextScope);
            _previousTheme = owner._ambientRequestedTheme;
            _previousJournal = owner._boundaryMountJournal;
            _previousRoots = owner._boundaryMountRoots;
            _previousBoundaryDepth = owner._errorBoundaryDepth;
            _previousBoundary = owner._currentBoundary;
            _previousProviderChangeDepth = owner._providerChangeDepth;
            _previousThemeChangeDepth = owner._themeChangeDepth;
            _previousUntrackedPushDepth = owner._untrackedPushDepth;
            _previousDispatchPushed = owner._dispatchPushedContext;
            _previousReconcilingElement = owner._reconcilingElement;
            _previousStagger = _staggerScope;
            _previousDiagOwner = owner._diagOwner;
            _previousDiagRootOwner = owner.DiagnosticRootOwner;

            owner._boundaryMountJournal = null;
            owner._boundaryMountRoots = null;
            owner._errorBoundaryDepth = 0;
            owner._currentBoundary = null;
            owner._providerChangeDepth = 0;
            owner._themeChangeDepth = 0;
            owner._untrackedPushDepth = 0;
            owner._dispatchPushedContext = false;
            owner._reconcilingElement = null;
            owner._ambientRequestedTheme = ambientTheme;
            // A row built re-entrantly is not part of the component being rendered: report
            // its owner as unknown, as for any row realized during layout.
            owner._diagOwner = null;
            owner.DiagnosticRootOwner = null;
            _staggerScope = null;

            _previousStack = capture is not null ? owner._contextScope.Replace(capture.Entries, capture.Generation) : null;
        }

        public void Dispose()
        {
            var owner = _owner;
            if (owner is null) return;
            if (_previousStack is not null)
                owner._contextScope.Restore(_previousStack);
            owner._ambientRequestedTheme = _previousTheme;
            owner._boundaryMountJournal = _previousJournal;
            owner._boundaryMountRoots = _previousRoots;
            owner._errorBoundaryDepth = _previousBoundaryDepth;
            owner._currentBoundary = _previousBoundary;
            owner._providerChangeDepth = _previousProviderChangeDepth;
            owner._themeChangeDepth = _previousThemeChangeDepth;
            owner._untrackedPushDepth = _previousUntrackedPushDepth;
            owner._dispatchPushedContext = _previousDispatchPushed;
            owner._reconcilingElement = _previousReconcilingElement;
            owner._diagOwner = _previousDiagOwner;
            owner.DiagnosticRootOwner = _previousDiagRootOwner;
            _staggerScope = _previousStagger;
            Localization.ReactorStrings.SwapRenderScope(_previousStringScope);
        }
    }

    /// <summary>
    /// Spec 047 §14 Phase 1 (1.6) — push a stagger scope for child enter
    /// transitions. Returns an <see cref="IDisposable"/> that pops the
    /// scope on dispose.
    /// </summary>
    internal IDisposable PushStaggerScopeDisposable(TimeSpan delay)
    {
        PushStaggerScope(delay);
        return new PopStaggerOnDispose();
    }

    private sealed class PopOnDispose : IDisposable
    {
        private Reconciler? _owner;
        private readonly int _count;
        public PopOnDispose(Reconciler owner, int count) { _owner = owner; _count = count; }
        public void Dispose()
        {
            var owner = _owner;
            if (owner is null) return;
            _owner = null;
            owner._contextScope.Pop(_count);
            owner._untrackedPushDepth--;
        }
    }

    private sealed class PopStaggerOnDispose : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            PopStaggerScope();
        }
    }
}
