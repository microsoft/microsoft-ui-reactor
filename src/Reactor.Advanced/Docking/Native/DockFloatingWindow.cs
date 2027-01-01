using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Docking.Native;

// ════════════════════════════════════════════════════════════════════════
//  Spec 045 §2.6 — floating windows are real Reactor Windows.
//
//  Opens a top-level Reactor `ReactorWindow` with the pane mounted as its
//  root (per spec §2.6: "Do not build a mini-window primitive"). The pane
//  Content is rendered inside the floating window with the same
//  DockContext envelope (PaneState = Floating) so hooks resolve the same
//  way inside a floating pane as inside a docked one.
//
//  Items implemented:
//    • Multi-display clamp via DockFloatingClamp.Clamp — saved off-screen
//      bounds (e.g. (10000, 10000) on a single-display rig) recenter on
//      primary. Spec §2.25 reliability.
//    • Per-host tracking via DockFloatingTracker.RegisterFor — the host's
//      unmount handler closes the floating windows opened for it, under
//      any DockManager instance it rendered, so they don't outlive the
//      host. Spec §2.25.
//    • Owner forwarding to WindowSpec.Owner — orphan-on-shell-close
//      respects spec 036 §9 ownership. Spec §2.25.
// ════════════════════════════════════════════════════════════════════════

/// <summary>
/// Opens a real Reactor window hosting a single dock pane. The returned
/// <see cref="ReactorWindow"/> closes naturally on user dismissal; when
/// closed it removes itself from the manager's tracking list (see
/// <see cref="DockFloatingTracker"/>).
/// </summary>
public static class DockFloatingWindow
{
    /// <summary>
    /// Open a floating window containing the given pane. Must be called on
    /// the UI thread.
    /// </summary>
    /// <param name="pane">The pane to host. Required.</param>
    /// <param name="title">Window title; defaults to <c>pane.Title</c> or "Floating Window".</param>
    /// <param name="width">Initial width (DIPs). Defaults to 480.</param>
    /// <param name="height">Initial height (DIPs). Defaults to 320.</param>
    /// <param name="owner">Optional owner window for owned-window semantics (spec 036 §9).</param>
    /// <param name="savedBounds">Optional restored (x, y, w, h) from layout JSON;
    /// clamped against <paramref name="displays"/> if provided.</param>
    /// <param name="displays">Optional display rectangles for the clamp.
    /// When null, no clamp is applied (current behavior); callers wiring
    /// against <c>DisplayArea.FindAll</c> pass the enumerated set.</param>
    /// <param name="manager">Optional DockManager that owns this floating
    /// window. When supplied, the window is associated with that manager's
    /// tracking set; the host unmount handler closes it. When null,
    /// the window is tracked only in the global set.</param>
    /// <param name="opacity">Window opacity in [0, 1]. Defaults to 1.0
    /// (fully opaque). Spec 045 §2.6 tear-off uses 0.5 for the immediate
    /// drag preview.</param>
    /// <param name="noActivate">When true, opens the window without
    /// stealing focus from the source. Spec 045 §2.6 tear-off uses this
    /// so the drag pointer-capture stays on the source TabView.</param>
    /// <param name="ignorePointerInput">When true, the window swallows
    /// no pointer input — drop-target overlays underneath remain hit-testable.
    /// Spec 045 §2.6 tear-off pairs this with the 0.5 opacity preview.</param>
    /// <param name="initialPosition">Optional explicit top-left (in DIPs).
    /// When provided, suppresses the WindowStartPosition.Default placement
    /// and pins the window at the supplied coordinates.</param>
    /// <returns>The opened <see cref="ReactorWindow"/>.</returns>
    public static ReactorWindow Open(
        DockableContent pane,
        string? title = null,
        double width = 480,
        double height = 320,
        ReactorWindow? owner = null,
        DockFloatingBounds? savedBounds = null,
        IReadOnlyList<DockDisplay>? displays = null,
        DockManager? manager = null,
        double opacity = 1.0,
        bool noActivate = false,
        bool ignorePointerInput = false,
        (double X, double Y)? initialPosition = null)
    {
        ArgumentNullException.ThrowIfNull(pane);

        var bounds = savedBounds;
        if (bounds is { } b && displays is { Count: > 0 } ds)
            bounds = DockFloatingClamp.Clamp(b, ds);

        // Spec 045 §2.6 tear-off — opacity/noActivate/ignorePointerInput
        // surface the WindowSpec primitives so the immediate-tear-off
        // pipeline (DockTabTearOff) can pop a 50%-opacity preview that
        // tracks the cursor without stealing focus or blocking clicks
        // on drop-target overlays below.
        WindowStartPosition startPos = WindowStartPosition.Default;
        (double X, double Y)? manualPos = null;
        if (initialPosition is { } ip)
        {
            startPos = WindowStartPosition.Manual;
            manualPos = ip;
        }

        var spec = new WindowSpec
        {
            Title = title ?? (string.IsNullOrEmpty(pane.Title)
                ? DockingStrings.Get(DockingStringKeys.FloatingWindowDefaultTitle)
                : pane.Title),
            Width = bounds?.Width ?? width,
            Height = bounds?.Height ?? height,
            Owner = owner,
            Opacity = opacity,
            NoActivate = noActivate,
            IgnorePointerInput = ignorePointerInput,
            StartPosition = startPos,
            ManualPosition = manualPos,
            // Spec 045 §4.2 — floating dockable windows extend their
            // content into the title-bar zone so the docking TabView
            // (rendered as the window's root by BuildChrome) acts as
            // the window's visible chrome. The drag region is a
            // transparent BorderElement placed in the TabView's
            // TabStripFooter; its OnMount calls Window.SetTitleBar so
            // the OS reserves the caption-button inset and treats the
            // footer area as a window drag-move surface (§4.4).
            // We do NOT use Microsoft.UI.Xaml.Controls.TitleBar /
            // TitleBarElement here — its Content slot is an in-row
            // chrome slot (Edge address-bar style) and cannot host a
            // full TabView with bodies.
            ExtendsContentIntoTitleBar = true,
        };

        // Wrap the pane content with the same DockContext envelope used
        // by the docked tree, but flag PaneState as Floating so
        // UseDockState resolves correctly inside the floating window.
        // A single-element holder lets BuildFloatingRoot find the
        // window (for tab-close → window.Close, etc.) even though we
        // can't reference `window` directly before OpenWindow returns.
        // The holder is captured by both the render closure and the
        // post-construction assignment; the render closure is invoked
        // by the host's dispatcher loop after OpenWindow returns, so
        // the holder is always populated by the time it's read.
        var windowHolder = new ReactorWindow?[] { null };
        var window = ReactorApp.OpenWindowCore(
            spec,
            rootFactory: null,
            renderFunc: _ =>
                new Microsoft.UI.Reactor.Core.ComponentElement<DockFloatingWindowProps>(
                    typeof(DockFloatingWindowComponent),
                    new DockFloatingWindowProps(pane, windowHolder, manager)),
            configure: null,
            // Spec 045 — a tear-off floating window is an auxiliary docking
            // surface. It must never be elected the app's primary window, so
            // closing it (e.g. dock-back, last-tab-close) cannot trigger
            // ShutdownPolicy.OnPrimaryWindowClosed and tear the whole app down.
            // (issue #647)
            excludeFromShutdownPolicy: true);
        windowHolder[0] = window;
        DockFloatingTracker.Register(window);
        DockFloatingTracker.RegisterEntry(window, pane, spec.Width ?? width, spec.Height ?? height);
        if (manager is not null) DockFloatingTracker.RegisterFor(manager, window);
        // Spec 045 §2.6 — fire OnFloatingWindowCreated so apps can
        // observe the new top-level for telemetry / persistence /
        // window-grouping bookkeeping.
        manager?.OnFloatingWindowCreated?.Invoke(new DockFloatingWindowCreatedEventArgs
        {
            DraggedSource = pane,
        });
        window.Closed += (_, _) =>
        {
            // Read the stashed close cause BEFORE Unregister clears it.
            // A window closed by the user / OS (no stash) reports
            // ContentClosed; a synthetic dock-back / re-tear-out close stashed
            // its reason + the migrated pane right before Close() (issue #417).
            var pending = DockFloatingTracker.TakePendingClose(window);
            DockFloatingTracker.Unregister(window);
            if (manager is not null) DockFloatingTracker.UnregisterFor(manager, window);
            // Spec 045 §2.6 — paired OnFloatingWindowClosed event. Fires
            // for both user-initiated close and host-unmount close
            // (DockingNativeInterop iterates DockFloatingTracker.SnapshotFor
            // and calls Close() on each) with Reason=ContentClosed; the
            // synthetic cross-window dock-back close instead carries
            // Reason=MigratedToHost (or MigratedToFloat) so handlers can
            // tell a true close apart from a migration whose Content is
            // still alive in its new dock position.
            manager?.OnFloatingWindowClosed?.Invoke(new DockFloatingWindowClosedEventArgs
            {
                Content = pending.Content ?? pane,
                Reason = pending.Reason,
            });
        };
        return window;
    }

    // Internal so the unit tests can exercise the floating-window
    // visual-tree shape (TitleBar wrap + tab chrome) without spinning
    // up a real WinUI window. The render-time host wiring still goes
    // through `Open()` for full coverage; unit tests assert tree
    // structure only.
    internal static Element BuildFloatingRoot(DockableContent pane, ReactorWindow?[] windowHolder, DockManager? manager)
    {
        var chrome = BuildChrome(
            new[] { pane },
            windowHolder,
            manager,
            onTabClosing: _ =>
            {
                // Closing the last tab closes the window. Single-pane
                // legacy path keeps this 1:1; the multi-pane component
                // overrides this with state-driven removal logic.
                windowHolder[0]?.Close();
            },
            onTabDragCompleted: (dragged, _) =>
            {
                if (DockDragSession.Consumed)
                {
                    var w = windowHolder[0];
                    if (w is not null)
                        DockFloatingTracker.SetPendingClose(w, MigratedReasonFor(dragged), dragged);
                    w?.Close();
                    return;
                }
                DockDragSession.Current?.Cancel();
            });

        var info = new DockPaneInfo(pane.Key, pane.Title ?? string.Empty, pane);
        return chrome
            .Provide(DockContexts.Pane, (DockPaneInfo?)info)
            .Provide(DockContexts.PaneState, DockPaneState.Floating);
    }

    // Shared TabViewElement builder. Constructs the DockTabGroup-rendered
    // tab strip plus the TabStripFooter drag-region element that gets
    // registered with the window via `SetTitleBar` on Loaded. Caller
    // controls what happens on tab-close / tab-drag-complete so the
    // multi-pane Component can drive state mutations while the
    // single-pane legacy path closes the window directly.
    //
    // Spec 045 §2.4 cross-window dock-back. The floating window's
    // content is a `DockTabGroup`-rendered `TabView`. The tabs carry
    // CanDragTabs=true so the user can drag one OUT — when WinUI
    // signals wasOutside / tear-out, the caller's
    // `onTabDragCompleted` runs and decides whether to close the
    // window or restore the drag.
    //
    // Spec 045 §4.2 / §4.3 — Edge / Files / VS Code "tabs in the
    // title bar" pattern. The TabView lives at the root of the
    // floating window. Combined with `WindowSpec.ExtendsContent
    // IntoTitleBar = true`, the tab strip occupies the title-bar
    // zone at y=0 (flush against caption buttons) and the tab
    // body fills the client area below.
    //
    // Why not the WinUI 3 `Microsoft.UI.Xaml.Controls.TitleBar`
    // control? Its `Content` slot is a small in-row chrome slot
    // (intended for things like Edge's address bar) and cannot
    // host a TabView with bodies — putting a TabView there
    // collapses the body to zero height. The Edge pattern instead
    // uses `Window.SetTitleBar(dragRegion)` directly against a
    // strip-footer element (between last tab and caption buttons)
    // so the OS knows where dragging is enabled while caption
    // buttons float at the right via `ExtendsContentIntoTitleBar`.
    internal static TabViewElement BuildChrome(
        IReadOnlyList<DockableContent> panes,
        ReactorWindow?[] windowHolder,
        DockManager? manager,
        Action<DockableContent> onTabClosing,
        Action<DockableContent, bool> onTabDragCompleted,
        Func<DockTabTearOff.TearOffRequest, DockTabTearOff.TearOffActive?>? onTabImmediateTearOff = null)
    {
        // Spec 046 §6.1 — infer the floating internal group's Role from the
        // payload categories. A floating window whose panes are all
        // Document → DocumentArea (so the cross-window drop-back into a
        // host's DocumentArea is symmetric on both sides of the drag).
        // A floating window with ANY ToolWindow pane → General;
        // strips imply edge attachment which floating windows lack, so
        // we never promote to ToolWindowStrip here. The cull-pass
        // reserved-empty rule (spec §6.5) doesn't apply to floating
        // windows — when the last pane closes the floating window closes
        // itself, regardless of the group's Role.
        var role = InferFloatingGroupRole(panes);
        var tabGroup = new DockTabGroup(
            panes is DockableContent[] arr ? arr : panes.ToArray(),
            // §4.6 + §7.1.4 — the tab strip background uses
            // `TitleBarBackgroundFillBrush` so it visually merges into
            // the OS title-bar zone (single continuous chrome row).
            TabChrome: TabChrome.TitleBar,
            Role: role);
        // Spec 045 §2.6 — when the immediate tear-off pipeline is wired,
        // the floating window's tab strip routes through it (consistent
        // UX with host tab drags: no WinUI OLE ghost; pointer-driven
        // hover on host overlays). Otherwise (legacy unit-test path /
        // back-compat for callers that haven't migrated) fall back to
        // WinUI OLE drag with the cross-window session begin handler.
        var rendered = (TabViewElement)DockTabGroupRenderer.Render(
            tabGroup,
            renderLeafContent: doc => doc.Content ?? (Element)Border(null),
            onSelectedIndexChanged: null,
            onTabClosing: onTabClosing,
            onTabDragStarting: onTabImmediateTearOff is null ? (doc, idx) =>
            {
                // Begin a cross-window session. The `manager` reference
                // is the host that originally owned this pane —
                // SourceManager is non-null per the session contract.
                if (DockDragSession.Current is { IsActive: true }) return;
                if (manager is null) return;
                DockDragSession.Begin(doc, manager, idx);
            }
            : null,
            onTabDragCompleted: onTabImmediateTearOff is null
                ? (pane, _, wasOutside) => onTabDragCompleted(pane, wasOutside)
                : null,
            onTabImmediateTearOff: onTabImmediateTearOff);

        // Spec 045 §4.2 / §4.4 — drag-region element in TabStripFooter.
        // The footer lays out in TabView's template column with
        // `Width="*"`, so a `HAlign(Stretch)` Border with a transparent
        // background fills the entire empty area between the last tab
        // and the OS caption-button cluster. On Loaded we hand this
        // element to `Window.SetTitleBar(...)` so the OS treats it as
        // the window-drag surface and reserves caption-button inset on
        // its right (the new WinUI 3 caption inset handling).
        //
        // The Background brush must be set (even Transparent) for the
        // OS to recognize the element as occupying space — a Border
        // with `Background = null` is treated as zero-area for drag
        // hit-testing and dragging the empty space won't move the
        // window. We assign the brush inside OnMount rather than via
        // `.Background("Transparent")` because that helper calls
        // `BrushHelper.Parse` eagerly at element-tree-build time,
        // constructing a WinRT `SolidColorBrush` — which throws a
        // bare COMException in headless unit tests where no WinUI
        // runtime is loaded. OnMount only fires at reconcile time
        // under a real WinUI host, so brush creation is deferred to
        // a safe context.
        //
        // `SetTitleBar` is deferred to FrameworkElement.Loaded because
        // OnMount fires during reconcile, BEFORE `_window.Content` is
        // assigned at the end of the reconcile pass — so at OnMount
        // time the Border lives in a detached subtree and SetTitleBar
        // silently no-ops.
        var dragRegion = Border(null)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .MinWidth(180)
            .OnMount(fe =>
            {
                if (fe is global::Microsoft.UI.Xaml.Controls.Border border)
                {
                    border.Background = BrushHelper.Parse("Transparent");
                }
                void Apply()
                {
                    var win = windowHolder[0]?.NativeWindow;
                    win?.SetTitleBar(fe);
                }
                if (fe.IsLoaded)
                {
                    Apply();
                }
                else
                {
                    global::Microsoft.UI.Xaml.RoutedEventHandler? handler = null;
                    handler = (_, _) =>
                    {
                        // One-shot: SetTitleBar only needs to be wired
                        // once, and WinUI Loaded can re-fire on
                        // reparent/reload. Unsubscribe ourselves so we
                        // don't leak the delegate or re-call SetTitleBar.
                        if (handler is not null) fe.Loaded -= handler;
                        Apply();
                    };
                    fe.Loaded += handler;
                }
            });

        return rendered with { TabStripFooter = dragRegion };
    }

    /// <summary>
    /// Spec 046 §6.1 — derive the floating window's internal tab group
    /// role from its payload. All-Document → <see cref="DockGroupRole.DocumentArea"/>;
    /// any non-Document pane → <see cref="DockGroupRole.General"/>. Never
    /// <see cref="DockGroupRole.ToolWindowStrip"/> (floating windows have
    /// no edges).
    /// </summary>
    internal static DockGroupRole InferFloatingGroupRole(IReadOnlyList<DockableContent> panes)
    {
        if (panes is null || panes.Count == 0) return DockGroupRole.General;
        for (int i = 0; i < panes.Count; i++)
            if (panes[i] is not Document) return DockGroupRole.General;
        return DockGroupRole.DocumentArea;
    }

    /// <summary>
    /// Maps the active drag-session consume state to a
    /// <see cref="DockFloatingCloseReason"/> scoped to a specific pane
    /// (issue #417). Returns <see cref="DockFloatingCloseReason.ContentClosed"/>
    /// unless THIS pane was the one consumed by the current drag — a
    /// multi-pane float that lost an earlier tab to a dock-back keeps
    /// <see cref="DockDragSession.Consumed"/> true, but a genuine user close
    /// of the surviving tabs must not inherit that migration. When the pane
    /// was consumed, distinguishes a dock-back into a host
    /// (<see cref="DockFloatingCloseReason.MigratedToHost"/>) from a drop
    /// into another float (<see cref="DockFloatingCloseReason.MigratedToFloat"/>).
    /// </summary>
    internal static DockFloatingCloseReason MigratedReasonFor(DockableContent pane)
    {
        if (!DockDragSession.Consumed) return DockFloatingCloseReason.ContentClosed;
        var consumed = DockDragSession.LastConsumedPane;
        // A migrated reason requires a concrete consumed pane that is THIS
        // pane. A null LastConsumedPane must never be treated as "matches
        // every pane" — otherwise an unrelated last-tab close would misreport
        // as a migration. (MarkConsumed no longer persists Consumed without a
        // pane; this consumer-side guard keeps the seam robust regardless.)
        if (consumed is null || !ReferenceEquals(consumed, pane))
            return DockFloatingCloseReason.ContentClosed;
        return DockDragSession.LastConsumedToFloat
            ? DockFloatingCloseReason.MigratedToFloat
            : DockFloatingCloseReason.MigratedToHost;
    }

    /// <summary>
    /// Stashes <paramref name="reason"/> + <paramref name="pane"/> for
    /// <paramref name="window"/> then closes it, so the paired
    /// <see cref="DockManager.OnFloatingWindowClosed"/> reports the truthful
    /// migration reason instead of the default
    /// <see cref="DockFloatingCloseReason.ContentClosed"/>. Used by every
    /// synthetic dock-back / tear-off close path whose pane has already been
    /// reinserted into its destination (issue #417) — centralizing the
    /// stash-then-close so a future close site cannot silently regress to
    /// reporting ContentClosed for a migrated pane.
    ///
    /// The close is DEFERRED onto the dispatcher when one is available — the
    /// synchronous confirm path may already be mid-render, and closing a
    /// window during another render's reentry breaks WinUI's dispatcher (see
    /// the spike doc's "render-time cleanup" gotcha). One queued tick lets the
    /// pending re-render flush. <see cref="ReactorWindow.Close"/> is idempotent
    /// (no-op after dispose) and narrows the teardown COMException set, so
    /// calling it once per branch — enqueued OR sync fallback, never both — is
    /// safe without an outer catch.
    /// </summary>
    internal static void StashReasonAndClose(ReactorWindow window, DockableContent pane, DockFloatingCloseReason reason)
    {
        DockFloatingTracker.SetPendingClose(window, reason, pane);
        var dq = global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        bool enqueued = dq is not null && dq.TryEnqueue(window.Close);
        if (!enqueued) window.Close();
    }
}

/// <summary>
/// Props for <see cref="DockFloatingWindowComponent"/> — the per-window
/// boot tuple. Equality drives <see cref="Component{TProps}.ShouldUpdate"/>;
/// these references are stable for the lifetime of a floating window so
/// the component never re-mounts.
/// </summary>
internal sealed record DockFloatingWindowProps(
    DockableContent InitialPane,
    ReactorWindow?[] WindowHolder,
    DockManager? Manager);

/// <summary>
/// Stateful component for floating windows. Owns the per-window tab list
/// (so cross-window dock-in can add tabs without re-mounting), subscribes
/// to <see cref="DockDragSession.SessionChanged"/> to surface the
/// CenterOnly drop overlay (spec 045 §4.2 / §4.3) when a foreign drag is
/// in flight, and removes consumed tabs from local state on tab-drag-out.
/// </summary>
internal sealed class DockFloatingWindowComponent : Component<DockFloatingWindowProps>
{
    public override Element Render()
    {
        var (panes, updatePanes) = UseReducer<IReadOnlyList<DockableContent>>(new[] { Props.InitialPane });
        var (_, bumpTick) = UseReducer(0);

        // §2.4 cross-window — re-render whenever any drag session in
        // the process starts / ends. The session is global so we can't
        // depend on prop-equality; UseEffect attaches once and the
        // tick reducer triggers re-renders without inflating state.
        Context.UseEffectWith(bumpTick, static bumpTick =>
        {
            Action onChanged = () => bumpTick(t => t + 1);
            DockDragSession.SessionChanged += onChanged;
            return () => DockDragSession.SessionChanged -= onChanged;
        });

        var holder = Props.WindowHolder;
        var manager = Props.Manager;

        // Shared append-as-tab callback. Used by both the UseEffect
        // router registration AND the floating→floating drag-completed
        // gap reAppend below — keeping a single implementation
        // guarantees that any side-effect (notably the AppWindow title
        // update on first-tab append) stays consistent across both
        // registration paths.
        Action<DockableContent> append = src =>
        {
            updatePanes(current =>
            {
                for (int i = 0; i < current.Count; i++)
                    if (ReferenceEquals(current[i], src)) return current;
                var list = new List<DockableContent>(current.Count + 1);
                list.AddRange(current);
                list.Add(src);
                return list;
            });
            try
            {
                var win = holder[0];
                var native = win?.NativeWindow;
                if (native is not null) native.Title = src.Title ?? string.Empty;
            }
            catch { /* window may already be closing */ }
        };

        // Register an append-as-tab callback so the source host's
        // `HandleTabDragCompleted` can route a cross-window dock-in
        // (cursor over this floating window at drop time) to us
        // without needing a direct reference to this component
        // instance. See `DockFloatingPaneRouter` for the rationale
        // around drop-time hit-testing vs. WinUI drag events.
        //
        // The registration is deferred to the next dispatcher tick
        // because this UseEffect mount fires synchronously during
        // `ReactorApp.OpenWindow` → `MountAndActivate` — BEFORE
        // `DockFloatingWindow.Open` writes `windowHolder[0] = window`
        // after OpenWindow returns. Reading `holder[0]` directly here
        // would always see null and skip the registration, leaving
        // the floating window invisible to the cross-window router.
        UseEffect(() =>
        {
            bool alive = true;
            ReactorWindow? registered = null;
            var dispatcher = global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            void TryRegister()
            {
                if (!alive) return;
                var win = holder[0];
                if (win is null)
                {
                    // Holder still not populated — try again on the
                    // next dispatcher tick. OpenWindow's caller writes
                    // holder[0] immediately after the call returns;
                    // a single re-enqueue handles the common case.
                    dispatcher?.TryEnqueue(TryRegister);
                    return;
                }
                DockFloatingPaneRouter.Register(win, append);
                registered = win;
            }
            if (dispatcher is not null) dispatcher.TryEnqueue(TryRegister);
            else TryRegister();
            return () =>
            {
                alive = false;
                if (registered is not null) DockFloatingPaneRouter.Unregister(registered);
            };
        });

        var currentPanes = panes;

        void RemoveLocal(DockableContent pane, DockFloatingCloseReason closeReason = DockFloatingCloseReason.ContentClosed)
        {
            // Filter by reference (Key equality is unreliable — apps
            // can ship multiple panes with the same Key). When the
            // pane list empties, close the window so the user isn't
            // left with an empty floating shell. The window-close
            // side-effect lives outside the reducer so it only fires
            // once even if React-strict-mode double-invokes; reading
            // current.Count==1 after the filter is the trigger.
            bool willEmpty = false;
            string? newTitle = null;
            updatePanes(current =>
            {
                var keep = new List<DockableContent>(current.Count);
                for (int i = 0; i < current.Count; i++)
                {
                    if (!ReferenceEquals(current[i], pane))
                        keep.Add(current[i]);
                }
                if (keep.Count == current.Count) return current; // no change
                if (keep.Count == 0) { willEmpty = true; return current; /* don't commit empty list */ }
                newTitle = keep[0].Title;
                return keep;
            });
            if (willEmpty)
            {
                // Stash the close cause AND the actual closing pane so the
                // window.Closed handler reports the truthful Reason *and*
                // Content on OnFloatingWindowClosed. We stash for EVERY reason,
                // including a plain last-tab ContentClosed close — NOT just
                // migrations. The handler's Content fallback is the Open()-time
                // pane (`pending.Content ?? pane`), which goes stale once any
                // pane has migrated into/out of this multi-pane float: e.g.
                // open [A], dock B in (→ [A,B]), migrate A to a host (→ [B]),
                // then genuinely close B. Without pinning the real closing pane
                // here, that close would report the already-migrated sibling A
                // (still alive in the host) instead of B — the exact #417
                // hazard, resurfacing through Content. Stashed inline +
                // synchronous Close() (rather than the deferred
                // StashReasonAndClose helper) to preserve the drag-complete
                // interleaving the float→float migration branch relies on.
                var w = holder[0];
                if (w is not null)
                    DockFloatingTracker.SetPendingClose(w, closeReason, pane);
                w?.Close();
                return;
            }
            if (newTitle is not null)
            {
                try
                {
                    var native = holder[0]?.NativeWindow;
                    if (native is not null) native.Title = newTitle;
                }
                catch { /* window may already be closing */ }
            }
        }

        // Spec 045 §2.6 — floating-window tear-off entry point. Symmetric
        // with the host's BeginImmediateTearOff: pre-check CanMove /
        // CanFloat, then either repurpose this window (single-tab case)
        // as the drag preview by applying drag styles in-place, or open
        // a NEW floating window with just the dragged pane (multi-tab
        // case — the remaining tabs stay in this window). Either way the
        // finalize path is the same: cursor-poll tracker drives the drag,
        // overlay confirm routes through DockTabTearOff.TryConfirmHoveredTargetFor,
        // drop-outside restores the drag styles.
        DockTabTearOff.TearOffActive? BeginFloatingTearOff(DockTabTearOff.TearOffRequest req)
        {
            // Defensive cleanup mirrors the host's path so a stuck state
            // from a previous drag can't block this one.
            if (DockTabTearOffTracker.IsActive)
            {
                DockTabTearOffTracker.ForceCancel();
            }
            if (DockDragSession.Current is { IsActive: true } stale)
            {
                stale.Cancel();
            }
            var pane = req.Pane;
            if (!pane.CanMove) return null;
            if (!pane.CanFloat) return null;
            if (manager is not null)
            {
                var args = new DockContentFloatingEventArgs { Content = pane };
                manager.OnContentFloating?.Invoke(args);
                if (args.Cancel) return null;
            }

            var ownWindow = holder[0];
            if (ownWindow is null) return null;
            // Capture the source XamlRoot BEFORE RemoveLocal might close
            // ownWindow (single-tab case → its only pane is the one we're
            // tearing off, panes goes to empty, ownWindow.Close()).
            //
            // Cross-render teardown race exercised by selftest T14
            // (stuck-state recovery: defensive ForceCancel + retry on a
            // TabView whose host Window was closed by the prior tear-off).
            // `holder[0]` survives across renders, so the second
            // BeginFloatingTearOff invocation reads `ownWindow` as a
            // disposed `ReactorWindow`. `NativeWindow` is a raw field
            // accessor (no `_disposed` guard) → `.Content` is a WinRT
            // projection call into the disconnected COM proxy → throws
            // COMException with HResult 0x800710DD
            // (HRESULT_FROM_WIN32(ERROR_INVALID_OPERATION_ID), surface
            // text "The operation identifier is not valid.").
            //
            // Narrow to exactly that HResult. Any other COM failure here
            // is a real bug we want to surface. The `xr ??= ...` fallback
            // below picks up the freshly-opened dragged preview's
            // XamlRoot when sourceXamlRoot stays null.
            XamlRoot? sourceXamlRoot = null;
            try { sourceXamlRoot = ownWindow.NativeWindow?.Content?.XamlRoot; }
            catch (COMException ex) when (ex.HResult == Core.Diagnostics.HResults.ERROR_INVALID_OPERATION_ID)
            {
                // Source window closed by prior tear-off — fall through to fallback.
            }

            // Whether this tear-off will leave ownWindow with no remaining
            // panes (→ RemoveLocal closes it). Drives the Z-order strategy
            // below: when the window is going away we Hide() outright;
            // when it stays open with other tabs we just stop it from
            // intercepting pointer events so the host overlays can see
            // the drag, and restore at confirm/cancel.
            bool willClose = currentPanes.Count == 1;

            // ALWAYS open a NEW preview window — see BeginImmediateTearOff
            // for rationale. The new window is born with the drag styles
            // in its WindowSpec, which WinUI applies during the initial
            // layered-window setup; that sticks. The tracker then drives
            // its position via AppWindow.Move in absolute screen
            // pixels, sidestepping any DIP/DPI uncertainty on a
            // fresh NoActivate window.
            var initialTopLeft = (
                (double)(req.CursorScreenPhys.X - req.PressOffsetPhys.X) / req.SourceScale,
                (double)(req.CursorScreenPhys.Y - req.PressOffsetPhys.Y) / req.SourceScale);
            // DockFloatingWindow.Open is a normal-code-flow call: its
            // failure modes (WinUI window-creation refusal, pre-condition
            // violations) are bugs we want to surface, not swallow. The
            // layout mutation (RemoveLocal) and session.Begin happen
            // AFTER Open returns, so a throw here leaves source state
            // intact.
            var draggedWindow = DockFloatingWindow.Open(
                pane,
                manager: manager,
                opacity: 0.5,
                noActivate: true,
                ignorePointerInput: true,
                initialPosition: initialTopLeft);
            // CRITICAL: stop ownWindow from intercepting pointer events
            // before the preview opens. ownWindow has foreground focus
            // (user just clicked a tab) and sits at the top of Z-order;
            // the new preview F2 is opened NoActivate so it goes BELOW
            // ownWindow. Pointer events through F2's WS_EX_TRANSPARENT
            // would hit ownWindow (still opaque), never reaching the
            // source host's overlays. Op-log proof: dock→host drags fire
            // Overlay.PointerEntered within 200 ms; without this guard,
            // float→host drags fire zero Overlay events.
            //
            // Two paths, depending on whether ownWindow is about to close:
            //   - Single-tab (willClose): AppWindow.Hide() — synchronous,
            //     and the window closes momentarily anyway.
            //   - Multi-tab: SetIgnorePointerInput(true) — window stays
            //     visible with its remaining tabs, but stops absorbing
            //     drag events; restored in confirm/cancel below.
            if (willClose)
            {
                // ReactorWindow.Hide() wraps _appWindow.Hide() with the
                // _disposed guard + teardown-reentry COMException catch
                // (the bare ownWindow.AppWindow.Hide() bypass below
                // didn't have either). The previous outer catch was
                // hiding any throw path; using the wrapper makes the
                // behavior explicit and the catch redundant.
                ownWindow.Hide();
            }
            else
            {
                // Multi-tab path: source window stays visible with its
                // remaining tabs. We mark it click-through so the host
                // overlays see the drag's pointer events.
                //
                // SetIgnorePointerInput requires WS_EX_LAYERED on the
                // underlying HWND (OS only honors transparent on layered
                // windows). A regular floating window opens with full
                // opacity → not layered → SetIgnorePointerInput(true)
                // would throw InvalidOperationException. Nudge opacity
                // to 0.9999 first to install WS_EX_LAYERED — the alpha
                // byte rounds to 255 so the user sees no visual change.
                // RestoreSourcePointerInput (below) reverses both.
                //
                // The previous code wrapped this whole block in a bare
                // catch and so the SetIgnorePointerInput call was being
                // silently swallowed by the InvalidOperationException
                // every multi-tab tear-off — the source window was NEVER
                // actually marked click-through. Pointer-pass-through
                // here is required behavior per §2.6, so the fix is to
                // make the call succeed, not to keep swallowing it.
                if (ownWindow.Spec.Opacity >= 1.0)
                    ownWindow.SetOpacity(0.9999);
                ownWindow.SetIgnorePointerInput(true);
            }
            // Tearing this pane out into the new preview window. If it was
            // the source window's last tab, RemoveLocal closes the source
            // with MigratedToFloat — the pane is alive in the dragged
            // preview, not genuinely closed (issue #417).
            RemoveLocal(pane, DockFloatingCloseReason.MigratedToFloat);

            if (manager is not null)
            {
                DockDragSession.Begin(pane, manager, req.TabIndex);
                manager.OnContentFloated?.Invoke(new DockContentFloatedEventArgs { Content = pane });
            }

            // Capture for the finalize closures.
            var capturedDragged = draggedWindow;
            var capturedSource = willClose ? null : ownWindow;
            void RestoreSourcePointerInput()
            {
                // Multi-tab case only — undo the SetIgnorePointerInput
                // toggle so the user can interact with the source window's
                // remaining tabs after the drag ends, and restore full
                // opacity (paired with the 0.9999 nudge above that
                // installed WS_EX_LAYERED). Both calls are no-op on a
                // disposed window, so the genuine external race (user
                // closed the source window mid-drag) is safe — no catch
                // needed.
                if (capturedSource is null) return;
                capturedSource.SetIgnorePointerInput(false);
                capturedSource.SetOpacity(1.0);
            }
            Action confirm = () =>
            {
                var target = DockTabTearOff.TryConfirmHoveredTargetFor(manager);
                if (target is not null)
                {
                    RestoreSourcePointerInput();
                    // The confirmed target is a host dock surface whose
                    // OnConfirm reinserted the pane into the docked tree, so
                    // this synthetic close is a migration, NOT a user close —
                    // stash MigratedToHost so OnFloatingWindowClosed reports
                    // the truth rather than the default ContentClosed
                    // (issue #417). StashReasonAndClose also defers the close
                    // onto the dispatcher (idempotent, COMException-narrowed).
                    DockFloatingWindow.StashReasonAndClose(capturedDragged, pane, DockFloatingCloseReason.MigratedToHost);
                    return;
                }
                // No target hit — drop-outside semantics: strip drag styles,
                // window stays at cursor's release position.
                RestoreWindowFromDrag(capturedDragged);
                RestoreSourcePointerInput();
                DockDragSession.Current?.End();
            };
            Action cancel = () =>
            {
                RestoreWindowFromDrag(capturedDragged);
                RestoreSourcePointerInput();
                DockDragSession.Current?.End();
            };

            // If we couldn't capture the source XamlRoot (rare race), fall
            // back to the dragged window's once it's mounted. Worst case
            // RasterizationScale is 1.0 default. capturedDragged was
            // opened synchronously above, so its NativeWindow chain is
            // live; the `?.` chain handles the not-yet-mounted Content.
            var xr = sourceXamlRoot ?? capturedDragged.NativeWindow?.Content?.XamlRoot;

            return new DockTabTearOff.TearOffActive
            {
                FloatingWindow = capturedDragged,
                Pane = pane,
                SourceXamlRoot = xr!,
                ConfirmDropAtCursor = confirm,
                CancelDrop = cancel,
                OffsetPhys = req.PressOffsetPhys,
            };
        }

        static void RestoreWindowFromDrag(ReactorWindow w)
        {
            // All four ReactorWindow mutators are no-op on _disposed and
            // internally narrow the teardown COMException set, so a
            // genuine external close mid-drag (e.g. user closed the
            // dragged preview through some other path) is safe without
            // an outer catch. The drop-outside contract says this window
            // stays open at the cursor's release position; if it's
            // actually closed by the time we get here, that's a bug we
            // want to surface rather than silently strip styles on a
            // dead handle.
            w.SetIgnorePointerInput(false);
            w.SetOpacity(1.0);
            w.SetNoActivate(false);
            w.Activate();
        }

        var chrome = DockFloatingWindow.BuildChrome(
            currentPanes,
            holder,
            manager,
            onTabClosing: pane => RemoveLocal(pane),
            onTabImmediateTearOff: BeginFloatingTearOff,
            onTabDragCompleted: (pane, wasOutside) =>
            {
                if (DockDragSession.Consumed)
                {
                    // The pane was docked into another surface (main
                    // host's per-group overlay, another floating
                    // window's CenterOnly overlay, etc.). Remove it
                    // from us; if it was the only tab, the window
                    // closes itself with a migration reason (issue #417).
                    RemoveLocal(pane, DockFloatingWindow.MigratedReasonFor(pane));
                    return;
                }
                // §4.2 cross-window dock-in (Center only): if the
                // user dragged a tab OUT of this floating window and
                // released the cursor over ANOTHER registered
                // floating window, route the pane to that window
                // instead of letting WinUI tear it into a new
                // floating window.
                if (wasOutside && DockFloatingPaneRouter.HasRegisteredWindows)
                {
                    // Don't append to ourselves.
                    var ownWindow = holder[0];
                    if (ownWindow is not null) DockFloatingPaneRouter.Unregister(ownWindow);
                    try
                    {
                        if (DockFloatingPaneRouter.TryAppendUnderCursor(pane))
                        {
                            // Float→float migration: mark consumed BEFORE
                            // RemoveLocal so the close (if this empties the
                            // window) carries MigratedToFloat. Issue #417.
                            DockDragSession.MarkConsumed(pane, toFloat: true);
                            RemoveLocal(pane, DockFloatingCloseReason.MigratedToFloat);
                            DockDragSession.Current?.End();
                            return;
                        }
                    }
                    finally
                    {
                        // Re-register ourselves so subsequent drags
                        // can target us again. Reuse the shared
                        // `append` closure declared above so a pane
                        // appended via this gap-bridge still updates
                        // the AppWindow title — the UseEffect
                        // re-registration on the next render would
                        // restore that behavior eventually, but the
                        // window may be a drop target during the gap.
                        if (ownWindow is not null)
                        {
                            DockFloatingPaneRouter.Register(ownWindow, append);
                        }
                    }
                }
                // Drop landed nowhere (Esc, drop on desktop). End any
                // in-flight session so the pane stays put in this
                // floating window — the TabView re-renders with the
                // pane still in its `documents` list.
                DockDragSession.Current?.Cancel();
            });

        // Provide the FIRST pane's DockPaneInfo as the floating window's
        // pane context. Per-tab context wiring is a future refinement;
        // hook resolution inside an active pane's body works because
        // the active tab's WinUI subtree inherits this context.
        var primary = currentPanes[0];
        var info = new DockPaneInfo(primary.Key, primary.Title ?? string.Empty, primary);

        return chrome
            .Provide(DockContexts.Pane, (DockPaneInfo?)info)
            .Provide(DockContexts.PaneState, DockPaneState.Floating);
    }
}

/// <summary>
/// Tracks the set of floating windows opened by the docking subsystem so
/// the manager can enumerate / close-on-unmount them. Holds both a global
/// set (for diagnostic enumeration) and a per-host set (so each host can
/// close its own floating windows on unmount without affecting other hosts
/// in the process). The per-host set is keyed by the host
/// (<see cref="DockHostIdentity"/>), not by the <see cref="DockManager"/>
/// instance a window was opened under: apps render a new instance on
/// almost every render, and the host's unmount only knows the last one.
/// </summary>
internal static class DockFloatingTracker
{
    /// <summary>
    /// Per-window tracking record. <see cref="Pane"/> is the pane currently
    /// hosted in the floating window; the initial size is captured at Open
    /// time so <see cref="DockHostModel.Floating"/> snapshots can include
    /// at least the spec dimensions until live bounds tracking is wired.
    /// </summary>
    internal sealed record Entry(ReactorWindow Window, DockableContent Pane, double InitialWidth, double InitialHeight);

    private static readonly Lock _lock = new();
    private static readonly HashSet<ReactorWindow> _open = new();
    private static readonly Dictionary<ReactorWindow, Entry> _entries = new();
    // Kept separate from _entries (rather than hung off Entry) on purpose:
    // the stash is keyed on `object`, not ReactorWindow, so the pending-close
    // round-trip is unit-testable headlessly with a plain `new object()` —
    // a real WinUI-backed ReactorWindow can't be constructed off-thread/in a
    // headless xUnit run, and an Entry only exists for a registered window.
    // The end-to-end ReactorWindow path is covered by the FloatCov_Close
    // selftest. (Issue #417, review M2.)
    private static readonly Dictionary<object, PendingClose> _pendingClose = new();
    private static readonly ConditionalWeakTable<object, HashSet<ReactorWindow>> _byHost = new();

    /// <summary>
    /// Stashed close cause for a floating window, set right before a
    /// programmatic <c>Close()</c> and read once by the <c>window.Closed</c>
    /// handler. Lets the synthetic dock-back close carry a
    /// <see cref="DockFloatingCloseReason"/> + the migrated pane through the
    /// WinUI Closed event, which otherwise has no payload (issue #417).
    /// </summary>
    internal readonly record struct PendingClose(DockFloatingCloseReason Reason, DockableContent? Content);

    /// <summary>
    /// Records why <paramref name="window"/> is about to close. Call
    /// immediately before <c>window.Close()</c> on any synthetic
    /// (migration-driven) path. A window with no stashed reason defaults to
    /// <see cref="DockFloatingCloseReason.ContentClosed"/> when read.
    /// </summary>
    public static void SetPendingClose(ReactorWindow window, DockFloatingCloseReason reason, DockableContent? content)
    {
        ArgumentNullException.ThrowIfNull(window);
        SetPendingCloseCore(window, reason, content);
    }

    /// <summary>
    /// Reads and clears the stashed close cause for <paramref name="window"/>.
    /// Returns <see cref="DockFloatingCloseReason.ContentClosed"/> with a null
    /// content when nothing was stashed — i.e. a genuine OS / user close.
    /// </summary>
    public static PendingClose TakePendingClose(ReactorWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return TakePendingCloseCore(window);
    }

    // Object-keyed core so the stash round-trip is unit-testable without a
    // real (WinUI-backed) ReactorWindow; the window's reference identity is
    // all the dictionary needs.
    internal static void SetPendingCloseCore(object key, DockFloatingCloseReason reason, DockableContent? content)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_lock) { _pendingClose[key] = new PendingClose(reason, content); }
    }

    internal static PendingClose TakePendingCloseCore(object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_lock)
        {
            if (_pendingClose.TryGetValue(key, out var pc))
            {
                _pendingClose.Remove(key);
                return pc;
            }
            return new PendingClose(DockFloatingCloseReason.ContentClosed, null);
        }
    }

    // Drops any stashed reason without reading it. Called when a window
    // unregisters without going through the Closed handler, so a stale stash
    // can never bleed onto a later window that reuses the reference (#417, M6).
    internal static void ClearPendingCloseCore(object key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_lock) { _pendingClose.Remove(key); }
    }

    public static void Register(ReactorWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        lock (_lock) { _open.Add(window); }
    }

    /// <summary>
    /// Records pane + spec bounds for a freshly-opened floating window so
    /// snapshots (model.Floating, serialization) can surface what's
    /// currently floating. Bounds are the initial spec values — live
    /// position/size tracking is a future refinement (§2.6 follow-up).
    /// </summary>
    public static void RegisterEntry(ReactorWindow window, DockableContent pane, double initialWidth, double initialHeight)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(pane);
        lock (_lock)
        {
            _entries[window] = new Entry(window, pane, initialWidth, initialHeight);
        }
    }

    public static void Unregister(ReactorWindow window)
    {
        ArgumentNullException.ThrowIfNull(window);
        lock (_lock)
        {
            _open.Remove(window);
            _entries.Remove(window);
            _pendingClose.Remove(window);
        }
    }

    public static void RegisterFor(DockManager manager, ReactorWindow window)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(window);
        var host = DockHostIdentity.KeyFor(manager);
        lock (_lock)
        {
            if (!_byHost.TryGetValue(host, out var set))
            {
                set = new HashSet<ReactorWindow>();
                _byHost.Add(host, set);
            }
            set.Add(window);
        }
    }

    public static void UnregisterFor(DockManager manager, ReactorWindow window)
    {
        ArgumentNullException.ThrowIfNull(manager);
        ArgumentNullException.ThrowIfNull(window);
        var host = DockHostIdentity.KeyFor(manager);
        lock (_lock)
        {
            if (_byHost.TryGetValue(host, out var set)) set.Remove(window);
        }
    }

    /// <summary>
    /// The floating windows opened for <paramref name="manager"/>'s host,
    /// under any <see cref="DockManager"/> instance that host rendered.
    /// </summary>
    public static IReadOnlyList<ReactorWindow> SnapshotFor(DockManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        var host = DockHostIdentity.KeyFor(manager);
        lock (_lock)
        {
            return _byHost.TryGetValue(host, out var set) ? set.ToArray() : Array.Empty<ReactorWindow>();
        }
    }

    /// <summary>
    /// Stops tracking the floating windows opened for <paramref name="host"/>
    /// and returns them, for the host's unmount to close.
    /// </summary>
    public static IReadOnlyList<ReactorWindow> TakeAllFor(DockHostIdentity host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (_lock)
        {
            if (!_byHost.TryGetValue(host, out var set)) return Array.Empty<ReactorWindow>();
            _byHost.Remove(host);
            return set.ToArray();
        }
    }

    /// <summary>
    /// Builds the read-only snapshot consumed by <see cref="DockHostModel.Floating"/>.
    /// Each entry carries the pane + best-effort bounds (initial spec
    /// dimensions today; live x/y/w/h tracking is the §2.6 follow-up).
    /// </summary>
    public static IReadOnlyList<FloatingDockWindow> SnapshotPanesFor(DockManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        var host = DockHostIdentity.KeyFor(manager);
        lock (_lock)
        {
            if (!_byHost.TryGetValue(host, out var set) || set.Count == 0)
                return Array.Empty<FloatingDockWindow>();
            var list = new List<FloatingDockWindow>(set.Count);
            foreach (var window in set)
            {
                if (!_entries.TryGetValue(window, out var entry)) continue;
                list.Add(new FloatingDockWindow
                {
                    // Window object identity is the stable id — survives
                    // re-render cycles within the host's lifetime.
                    Id = window,
                    Contents = new[] { entry.Pane },
                    Width = entry.InitialWidth,
                    Height = entry.InitialHeight,
                    // X/Y aren't tracked yet; snapshot reports 0 until the
                    // §2.6 live-bounds follow-up lands.
                });
            }
            return list;
        }
    }

    public static int Count
    {
        get { lock (_lock) return _open.Count; }
    }

    public static IReadOnlyList<ReactorWindow> Snapshot()
    {
        lock (_lock) return _open.ToArray();
    }
}
