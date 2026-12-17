using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Hosting.Devtools;

/// <summary>
/// Registers the UIA-driven automation tools: <c>tree</c>, <c>click</c>, <c>type</c>,
/// <c>focus</c>, <c>waitFor</c>. Each handler marshals onto the UI dispatcher and
/// surfaces structured errors via <see cref="McpToolException"/>.
/// </summary>
internal static class DevtoolsUiaTools
{
    public static void RegisterUiaTools(
        DevtoolsMcpServer server,
        NodeRegistry nodes,
        WindowRegistry windows)
    {
        var resolver = new SelectorResolver(nodes, windows);

        Register_Tree(server, nodes, windows);
        Register_References(server, nodes, windows);
        Register_Click(server, resolver);
        Register_Type(server, resolver);
        Register_Focus(server, resolver);
        Register_WaitFor(server, resolver);
        Register_Screenshot(server, resolver, windows);
        Register_Invoke(server, resolver);
        Register_Toggle(server, resolver);
        Register_Select(server, resolver);
        Register_Scroll(server, resolver);
        Register_Expand(server, resolver);
        DevtoolsPropertyTools.Register(server, resolver);
    }

    // -- invoke / toggle / select / scroll ---------------------------------------

    private static void Register_Invoke(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "invoke",
                Description: "Calls IInvokeProvider.Invoke directly; errors if the element does not expose the pattern.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var el = resolver.Resolve(RequiredString(@params, "selector"), DevtoolsTools.ReadString(@params, "window"));
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el);
                if (peer?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
                {
                    invoke.Invoke();
                    return new OkResult(Ok: true);
                }
                throw new McpToolException(
                    "Element does not expose the Invoke pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "Invoke"));
            }));
    }

    private static void Register_Toggle(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "toggle",
                Description: "Calls IToggleProvider.Toggle; returns the resulting state.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var el = resolver.Resolve(RequiredString(@params, "selector"), DevtoolsTools.ReadString(@params, "window"));
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el);
                if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
                {
                    toggle.Toggle();
                    var state = toggle.ToggleState switch
                    {
                        global::Microsoft.UI.Xaml.Automation.ToggleState.On => "on",
                        global::Microsoft.UI.Xaml.Automation.ToggleState.Off => "off",
                        _ => "indeterminate",
                    };
                    return new OkStateResult(Ok: true, State: state);
                }
                throw new McpToolException(
                    "Element does not expose the Toggle pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "Toggle"));
            }));
    }

    private static void Register_Select(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "select",
                Description:
                    "Calls ISelectionItemProvider.Select on the item matched by itemSelector. When the container is " +
                    "a closed ComboBox (or other ExpandCollapse surface), it is expanded automatically before the " +
                    "item is resolved so the popup's items materialize.",
                InputSchema: Schema.Root(
                    new[] { "selector", "itemSelector" },
                    ("selector", Schema.Str("Container selector (ListView, ComboBox, etc.).")),
                    ("itemSelector", Schema.Str("Selector of the descendant item to select.")),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var container = resolver.Resolve(RequiredString(@params, "selector"), windowId);

                // Auto-expand closed ExpandCollapse containers (ComboBox is the
                // common one). Items inside a closed ComboBox popup aren't in
                // the live visual tree, so itemSelector resolution would miss
                // them. Expand first, then resolve the item.
                TryExpand(container);

                var item = resolver.Resolve(RequiredString(@params, "itemSelector"), windowId);

                // Selector resolution typically lands on the inner content
                // (TextBlock, Image, etc.). The *selectable container* is one
                // of its visual-tree ancestors: ListViewItem, ComboBoxItem,
                // ListBoxItem, GridViewItem — all inherit from SelectorItem
                // and expose an `IsSelected` property. WinUI's own
                // SelectorItemAutomationPeer routes `ISelectionItemProvider`
                // back through that property, but only when the peer is
                // rooted by its parent Selector's peer — a bare
                // `CreatePeerForElement(listViewItem)` returns a peer whose
                // `GetPattern(SelectionItem)` answers null. Walk up, find the
                // first SelectorItem ancestor, and flip `IsSelected` directly.
                // That fires the Selector's SelectionChanged like a real
                // click would.
                var selectorItem = FindSelectorItemAncestor(item);
                if (selectorItem is not null)
                {
                    selectorItem.IsSelected = true;
                    return new OkSelectedResult(Ok: true, Selected: selectorItem.IsSelected);
                }

                // Non-Selector containers (custom selectables) may still route
                // through UIA's SelectionItem pattern on some ancestor — fall
                // back to walking for the pattern directly.
                var (peer, _) = FindAncestorWithPattern(item, PatternInterface.SelectionItem);
                if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider sel)
                {
                    sel.Select();
                    return new OkSelectedResult(Ok: true, Selected: sel.IsSelected);
                }

                throw new McpToolException(
                    "No SelectorItem ancestor and no element exposing the SelectionItem UIA pattern (walked up from resolved element to window root).",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "SelectionItem"));
            }));
    }

    /// <summary>
    /// Walks the visual tree upward from <paramref name="start"/> looking for
    /// the first <see cref="global::Microsoft.UI.Xaml.Controls.Primitives.SelectorItem"/>
    /// ancestor — that's the common base class for ListViewItem, ComboBoxItem,
    /// ListBoxItem, GridViewItem, TabViewItem, etc.
    /// </summary>
    private static global::Microsoft.UI.Xaml.Controls.Primitives.SelectorItem? FindSelectorItemAncestor(UIElement start)
    {
        DependencyObject? current = start;
        while (current is not null)
        {
            if (current is global::Microsoft.UI.Xaml.Controls.Primitives.SelectorItem si)
                return si;
            current = global::Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    /// <summary>
    /// Walks the visual tree upward from <paramref name="start"/> looking for
    /// an element whose automation peer exposes <paramref name="pattern"/>.
    /// Returns the peer + the element the peer was built for. Used by tools
    /// like <c>select</c> where the selector lands on the item's inner content
    /// but the target pattern lives on the wrapping container (ListViewItem,
    /// ComboBoxItem, etc.).
    /// </summary>
    private static (AutomationPeer? Peer, UIElement? Host) FindAncestorWithPattern(
        UIElement start, PatternInterface pattern)
    {
        DependencyObject? current = start;
        while (current is not null)
        {
            if (current is UIElement ui)
            {
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(ui);
                if (peer?.GetPattern(pattern) is not null)
                    return (peer, ui);
            }
            current = global::Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(current);
        }
        return (null, null);
    }

    // Best-effort expand — swallows failures because auto-expand is a
    // convenience, not a contract. The dedicated `expand` tool surfaces
    // structured errors when the caller needs them.
    private static bool TryExpand(UIElement container)
    {
        try
        {
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(container);
            if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ec
                && ec.ExpandCollapseState == global::Microsoft.UI.Xaml.Automation.ExpandCollapseState.Collapsed)
            {
                ec.Expand();
                return true;
            }
        }
        catch { }
        return false;
    }

    private static void Register_Expand(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "expand",
                Description:
                    "Opens an ExpandCollapse-aware element (ComboBox popup, TreeViewItem, MenuFlyoutItem, Expander). " +
                    "Errors with `no-pattern` when the element doesn't expose IExpandCollapseProvider. Returns the " +
                    "new state.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var el = resolver.Resolve(RequiredString(@params, "selector"), DevtoolsTools.ReadString(@params, "window"));
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el);
                if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ec)
                {
                    ec.Expand();
                    return new OkStateResult(Ok: true, State: FormatExpandState(ec.ExpandCollapseState));
                }
                throw new McpToolException(
                    "Element does not expose the ExpandCollapse pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "ExpandCollapse"));
            }));

        server.Tools.Register(
            new McpToolDescriptor(
                Name: "collapse",
                Description:
                    "Closes an ExpandCollapse-aware element (ComboBox popup, TreeViewItem, Expander). Errors with " +
                    "`no-pattern` when the element doesn't expose IExpandCollapseProvider.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var el = resolver.Resolve(RequiredString(@params, "selector"), DevtoolsTools.ReadString(@params, "window"));
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el);
                if (peer?.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider ec)
                {
                    ec.Collapse();
                    return new OkStateResult(Ok: true, State: FormatExpandState(ec.ExpandCollapseState));
                }
                throw new McpToolException(
                    "Element does not expose the ExpandCollapse pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "ExpandCollapse"));
            }));
    }

    private static string FormatExpandState(global::Microsoft.UI.Xaml.Automation.ExpandCollapseState s) => s switch
    {
        global::Microsoft.UI.Xaml.Automation.ExpandCollapseState.Expanded => "expanded",
        global::Microsoft.UI.Xaml.Automation.ExpandCollapseState.Collapsed => "collapsed",
        global::Microsoft.UI.Xaml.Automation.ExpandCollapseState.PartiallyExpanded => "partial",
        _ => "leaf",
    };

    private static void Register_Scroll(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "scroll",
                Description:
                    "Scrolls a container. `by.horizontal` / `by.vertical` are PERCENTAGE deltas (0–100) added to the " +
                    "current scroll percent and clamped — NOT pixels. For virtualized lists prefer `to: <itemSelector>` " +
                    "which uses IScrollItemProvider.ScrollIntoView. The response carries both `scrollPercent` and " +
                    "`scrollOffsetPx` (resolved from the underlying ScrollViewer when available); an axis that isn't " +
                    "scrollable reports null rather than the UIA -1 sentinel.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("by", Schema.Obj(
                        "Percentage deltas (0–100) added to the current scroll percent, clamped to [0, 100].",
                        ("horizontal", Schema.Num("Percent delta (0–100).")),
                        ("vertical", Schema.Num("Percent delta (0–100).")))),
                    ("to", Schema.Str("Descendant selector to scroll into view (takes precedence over `by`).")),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher<object>(() =>
            {
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var container = resolver.Resolve(RequiredString(@params, "selector"), windowId);

                // "to" takes precedence if both are given.
                var toSel = DevtoolsTools.ReadString(@params, "to");
                if (!string.IsNullOrEmpty(toSel))
                {
                    var item = resolver.Resolve(toSel!, windowId);
                    var itemPeer = FrameworkElementAutomationPeer.CreatePeerForElement(item);
                    if (itemPeer?.GetPattern(PatternInterface.ScrollItem) is IScrollItemProvider scrollItem)
                    {
                        scrollItem.ScrollIntoView();
                        return new OkResult(Ok: true);
                    }
                    throw new McpToolException(
                        "Target does not expose the ScrollItem pattern.",
                        JsonRpcErrorCodes.ToolExecution,
                        new McpErrorData("no-pattern", Pattern: "ScrollItem"));
                }

                // By-offset on the container's Scroll pattern.
                var containerPeer = FrameworkElementAutomationPeer.CreatePeerForElement(container);
                if (containerPeer?.GetPattern(PatternInterface.Scroll) is IScrollProvider scroller)
                {
                    // UIA sentinel: -1 means "this axis is unavailable" (content
                    // fits inside the viewport, scrollbar hidden, etc.). Calling
                    // SetScrollPercent with a non-NoScroll value on a NoScroll
                    // axis throws a bare COM exception ("Cannot perform the
                    // operation") — translate those into structured errors the
                    // tool surface can reason about.
                    const double NoScroll = -1.0;
                    double horizCur = scroller.HorizontalScrollPercent;
                    double vertCur = scroller.VerticalScrollPercent;

                    double horizTarget = horizCur;
                    double vertTarget = vertCur;
                    bool horizRequested = false;
                    bool vertRequested = false;

                    if (@params is { } p && p.TryGetProperty("by", out var byEl) && byEl.ValueKind == JsonValueKind.Object)
                    {
                        if (byEl.TryGetProperty("horizontal", out var hx) && hx.ValueKind == JsonValueKind.Number)
                        {
                            horizRequested = hx.GetDouble() != 0;
                            horizTarget = horizRequested
                                ? Math.Clamp((horizCur < 0 ? 0 : horizCur) + hx.GetDouble(), 0, 100)
                                : horizCur;
                        }
                        if (byEl.TryGetProperty("vertical", out var vy) && vy.ValueKind == JsonValueKind.Number)
                        {
                            vertRequested = vy.GetDouble() != 0;
                            vertTarget = vertRequested
                                ? Math.Clamp((vertCur < 0 ? 0 : vertCur) + vy.GetDouble(), 0, 100)
                                : vertCur;
                        }

                        if (horizRequested && horizCur == NoScroll)
                            throw new McpToolException(
                                "Container's horizontal axis is not scrollable (HorizontallyScrollable=false).",
                                JsonRpcErrorCodes.ToolExecution,
                                new McpErrorData("not-scrollable", Axis: "horizontal"));
                        if (vertRequested && vertCur == NoScroll)
                            throw new McpToolException(
                                "Container's vertical axis is not scrollable (VerticallyScrollable=false).",
                                JsonRpcErrorCodes.ToolExecution,
                                new McpErrorData("not-scrollable", Axis: "vertical"));

                        // If an axis wasn't requested but is unavailable, pass
                        // NoScroll through so SetScrollPercent treats it as
                        // "leave alone" rather than a request to scroll to 0.
                        if (horizCur == NoScroll && !horizRequested) horizTarget = NoScroll;
                        if (vertCur == NoScroll && !vertRequested) vertTarget = NoScroll;

                        if (horizRequested || vertRequested)
                            scroller.SetScrollPercent(horizTarget, vertTarget);
                    }

                    // Report percent (UIA native) and pixel offsets (dug out of
                    // the underlying ScrollViewer when we can reach it, so the
                    // agent can verify "did I actually land where I expected?"
                    // without a second round-trip). An axis that isn't
                    // scrollable surfaces as null rather than the UIA -1
                    // sentinel — agents were seeing horizontal: -1 leak
                    // through and parsing it as a position.
                    double? horizPctOut = scroller.HorizontalScrollPercent == NoScroll
                        ? null
                        : scroller.HorizontalScrollPercent;
                    double? vertPctOut = scroller.VerticalScrollPercent == NoScroll
                        ? null
                        : scroller.VerticalScrollPercent;
                    double? horizPxOut = null, vertPxOut = null;
                    double? scrollableWidth = null, scrollableHeight = null;
                    var sv = FindScrollViewer(container);
                    if (sv is not null)
                    {
                        horizPxOut = sv.HorizontalOffset;
                        vertPxOut = sv.VerticalOffset;
                        scrollableWidth = sv.ScrollableWidth;
                        scrollableHeight = sv.ScrollableHeight;
                    }

                    return new ScrollResult(
                        Ok: true,
                        ScrollPercent: new ScrollAxis(horizPctOut, vertPctOut),
                        ScrollOffsetPx: new ScrollAxis(horizPxOut, vertPxOut),
                        ScrollableSizePx: new ScrollableSize(scrollableWidth, scrollableHeight));
                }

                throw new McpToolException(
                    "Container does not expose the Scroll pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern", Pattern: "Scroll"));
            }));
    }

    // -- screenshot --------------------------------------------------------------

    /// <summary>
    /// Per-process throttle for the <c>screenshot</c> tool. TASK-015: capture
    /// allocates two GDI Bitmaps + PrintWindow + PNG encode; without a min
    /// interval, a runaway loop pegs the GPU/CPU. 100ms = ~10fps cap which
    /// matches the preview server's frame rate and is plenty for an agent.
    /// </summary>
    private static long s_lastScreenshotTicks;
    private const int ScreenshotMinIntervalMs = 100;

    /// <summary>
    /// Serializes screenshot requests. A semaphore rather than a <see cref="Lock"/> so the wait
    /// is bounded by the request's deadline.
    /// </summary>
    private static readonly SemaphoreSlim s_screenshotGate = new(1, 1);

    /// <summary>
    /// Bound on a whole screenshot request, shared by its waits: the gate, an earlier capture
    /// still running, the UI-thread part (window, selector, layout) and the worker-thread part
    /// (PrintWindow, crop, PNG encode). Issue #1769: <c>PrintWindow(PW_RENDERFULLCONTENT)</c> has
    /// taken seconds on a CPU-saturated machine. It used to run on the UI thread and froze the
    /// app for that long, so it now runs on a worker and this bound only frees the HTTP worker
    /// from a wedged capture. Clients wait longer than this, so a slow capture reaches them as
    /// a tool error rather than a dropped request (#1770).
    /// </summary>
    internal const int ScreenshotTimeoutMs = 10_000;

    /// <summary>Test seam: the request bound actually used. Only selftests change it.</summary>
    internal static int ScreenshotTimeoutMsForTests { get; set; } = ScreenshotTimeoutMs;

    /// <summary>Test seam: runs on the capture worker before PrintWindow, so a selftest can hold a capture open.</summary>
    internal static Action? BeforeCaptureForTests { get; set; }

    /// <summary>Test seam: waits for a capture left running by an earlier request; false on timeout.</summary>
    internal static bool WaitForInflightCaptureForTests(TimeSpan timeout) =>
        Volatile.Read(ref s_inflightCapture) is not { IsCompleted: false } pending || WaitQuietly(pending, (int)timeout.TotalMilliseconds);

    internal const string BusyMessage = "Another screenshot capture is still running. Retry in a few seconds.";
    internal const string TimedOutMessage = "Screenshot capture timed out.";

    /// <summary>The last worker-thread capture; one still running blocks the next. Guarded by <see cref="s_screenshotGate"/>.</summary>
    private static Task? s_inflightCapture;

    private readonly record struct ScreenshotTarget(IntPtr Hwnd, bool IncludeChrome, (double x, double y, double w, double h)? Crop);

    private static void Register_Screenshot(DevtoolsMcpServer server, SelectorResolver resolver, WindowRegistry windows)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "screenshot",
                Description: "Captures a PNG of the window (or a selector-scoped region). Base64-encoded result.",
                InputSchema: Schema.Root(
                    ("selector", Schema.Str("Optional region to crop to.")),
                    ("window", Schema.Str()),
                    ("waitIdle", Schema.Bool("Force a layout pass before capture (default true).")),
                    ("includeChrome", Schema.Bool("Include the non-client titlebar frame (default false).")))),
            @params =>
            {
                var deadline = new ScreenshotDeadline(ScreenshotTimeoutMsForTests);
                var trace = ScreenshotTrace.Enabled ? new ScreenshotTimings() : null;
                if (trace is not null) trace.RequestStart = global::System.Diagnostics.Stopwatch.GetTimestamp();
                string? outcome = null;
                bool gateHeld = false;
                try
                {
                    // SECURITY (TASK-015): serialize captures and enforce a 100ms
                    // min interval. The gate also prevents two captures from
                    // racing each other's GDI Bitmap allocations. Bounded, so
                    // callers queued behind a wedged capture give up in time too.
                    gateHeld = s_screenshotGate.Wait(deadline.RemainingMs);
                    if (!gateHeld)
                    {
                        outcome = "busy";
                        throw new McpToolException(BusyMessage);
                    }
                    var nowTicks = global::System.Diagnostics.Stopwatch.GetTimestamp();
                    if (trace is not null) trace.GateWaitMs = ScreenshotTimings.Ms(trace.RequestStart, nowTicks);
                    var elapsedMs = (nowTicks - s_lastScreenshotTicks) * 1000.0 / global::System.Diagnostics.Stopwatch.Frequency;
                    if (s_lastScreenshotTicks != 0 && elapsedMs < ScreenshotMinIntervalMs)
                    {
                        var sleep = ScreenshotMinIntervalMs - (int)elapsedMs;
                        if (sleep > 0) Thread.Sleep(sleep);
                    }

                    // A capture that outlived its request still owns PrintWindow and its
                    // bitmaps; don't start a second one beside it.
                    if (s_inflightCapture is { IsCompleted: false } previous && !WaitQuietly(previous, deadline.RemainingMs))
                    {
                        outcome = "busy";
                        throw new McpToolException(BusyMessage);
                    }

                    if (trace is not null)
                    {
                        trace.EnqueuedAt = global::System.Diagnostics.Stopwatch.GetTimestamp();
                        trace.ThrottleMs = ScreenshotTimings.Ms(nowTicks, trace.EnqueuedAt);
                    }

                    // Don't queue UI work for a request that has already run out of time.
                    if (deadline.RemainingMs == 0)
                    {
                        outcome = "busy";
                        throw new McpToolException(BusyMessage);
                    }

                    ScreenshotTarget target;
                    try
                    {
                        target = server.OnDispatcher(() => PrepareScreenshot(@params, resolver, windows, trace), timeoutMs: deadline.RemainingMs);
                    }
                    catch (McpToolException) when (trace is not null && double.IsNaN(trace.UiMs))
                    {
                        outcome = "timeout:dispatcher";
                        throw;
                    }

                    // Off the UI thread, so the app keeps rendering while DWM produces the image.
                    // LongRunning gives it a dedicated thread, so a thread pool full of blocked HTTP
                    // handlers can't delay it until it times out.
                    var capture = Task.Factory.StartNew(() =>
                    {
                        BeforeCaptureForTests?.Invoke();
                        ScreenshotCapture.Capture c;
                        try
                        {
                            c = ScreenshotCapture.CaptureHwnd(target.Hwnd, target.IncludeChrome, target.Crop, trace);
                        }
                        catch (InvalidOperationException ex)
                        {
                            // The UI keeps running during the capture, so the window can close mid-way.
                            throw new McpToolException(ScreenshotCapture.IsLiveWindow(target.Hwnd)
                                ? "Screenshot capture failed: " + ex.Message
                                : "The window closed before the screenshot finished.");
                        }
                        long encodeStart = global::System.Diagnostics.Stopwatch.GetTimestamp();
                        var png = Convert.ToBase64String(c.Png);
                        if (trace is not null) trace.Base64Ms = ScreenshotTimings.Ms(encodeStart, global::System.Diagnostics.Stopwatch.GetTimestamp());
                        return new ScreenshotResult(png, new ScreenshotBounds(c.X, c.Y, c.Width, c.Height));
                    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    // The guard is a payload-free continuation, so a finished capture's PNG isn't kept
                    // alive by the static field. It also observes the fault of a capture nobody waits
                    // for any more (it timed out), so that doesn't surface as an unobserved exception.
                    s_inflightCapture = capture.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                    if (!WaitQuietly(capture, deadline.RemainingMs))
                    {
                        outcome = "timeout:capture";
                        throw new McpToolException(TimedOutMessage);
                    }
                    // Rethrows a capture failure with its original type, not an AggregateException.
                    var result = capture.GetAwaiter().GetResult();
                    outcome = "ok";
                    return result;
                }
                catch (Exception ex) when (outcome is null)
                {
                    outcome = "error:" + ex.GetType().Name;
                    throw;
                }
                finally
                {
                    long end = global::System.Diagnostics.Stopwatch.GetTimestamp();
                    if (gateHeld)
                    {
                        s_lastScreenshotTicks = end;
                        s_screenshotGate.Release();
                    }
                    if (trace is not null)
                    {
                        trace.TotalMs = ScreenshotTimings.Ms(trace.RequestStart, end);
                        trace.Outcome = outcome ?? "error";
                        ScreenshotTrace.Report(trace);
                    }
                }
            });
    }

    /// <summary>Waits for <paramref name="task"/> without throwing its fault; false on timeout.</summary>
    private static bool WaitQuietly(Task task, int timeoutMs) =>
        ((IAsyncResult)task).AsyncWaitHandle.WaitOne(timeoutMs);

    private readonly struct ScreenshotDeadline(int budgetMs)
    {
        private readonly long _end = global::System.Diagnostics.Stopwatch.GetTimestamp()
            + budgetMs * global::System.Diagnostics.Stopwatch.Frequency / 1000;

        public int RemainingMs => (int)Math.Max(0,
            (_end - global::System.Diagnostics.Stopwatch.GetTimestamp()) * 1000 / global::System.Diagnostics.Stopwatch.Frequency);
    }

    /// <summary>
    /// The UI-thread half of a capture: resolves the window and the selector's crop rect, runs
    /// the requested layout pass, and hands back what the worker needs. Nothing here waits on DWM.
    /// </summary>
    private static ScreenshotTarget PrepareScreenshot(JsonElement? @params, SelectorResolver resolver, WindowRegistry windows, ScreenshotTimings? trace)
    {
        long stage = global::System.Diagnostics.Stopwatch.GetTimestamp();
        long uiStart = stage;
        if (trace is not null)
        {
            trace.UiStarted = true;
            trace.UiThreadId = Environment.CurrentManagedThreadId;
            trace.QueueMs = ScreenshotTimings.Ms(trace.EnqueuedAt, uiStart);
        }

        try
        {
            var selector = DevtoolsTools.ReadString(@params, "selector");
            var windowId = DevtoolsTools.ReadString(@params, "window");
            var waitIdle = DevtoolsTools.ReadBool(@params, "waitIdle") ?? true;
            var includeChrome = DevtoolsTools.ReadBool(@params, "includeChrome") ?? false;

            var w = ResolveWindowForTools(windows, windowId);

            (double x, double y, double w, double h)? crop = null;
            if (!string.IsNullOrEmpty(selector))
            {
                var el = resolver.Resolve(selector!, windowId);
                if (el is FrameworkElement fe)
                {
                    // Element bounds relative to the window client area.
                    var transform = fe.TransformToVisual(w.Content);
                    var origin = transform.TransformPoint(new global::Windows.Foundation.Point(0, 0));
                    crop = (origin.X, origin.Y, fe.ActualWidth, fe.ActualHeight);
                }
            }
            if (trace is not null) trace.ResolveMs = Lap(ref stage);

            if (waitIdle && w.Content is FrameworkElement rootFe)
            {
                // A no-op UpdateLayout on the content tree forces pending layout
                // to run before we capture.
                rootFe.UpdateLayout();
            }
            if (trace is not null) trace.LayoutMs = Lap(ref stage);

            return new ScreenshotTarget(WinRT.Interop.WindowNative.GetWindowHandle(w), includeChrome, crop);
        }
        finally
        {
            if (trace is not null) trace.UiMs = ScreenshotTimings.Ms(uiStart, global::System.Diagnostics.Stopwatch.GetTimestamp());
        }

        static double Lap(ref long s)
        {
            long now = global::System.Diagnostics.Stopwatch.GetTimestamp();
            double ms = ScreenshotTimings.Ms(s, now);
            s = now;
            return ms;
        }
    }

    // -- tree --------------------------------------------------------------------

    private static void Register_Tree(DevtoolsMcpServer server, NodeRegistry nodes, WindowRegistry windows)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "tree",
                Description:
                    "Walks the visual tree and returns a flat array of nodes. view=full adds layout/context/visual " +
                    "fields for layout debugging. `includeReactorSource` is reserved for Phase 3 — setting it to " +
                    "true currently returns a not-implemented error instead of silently no-opping.",
                InputSchema: Schema.Root(
                    ("selector", Schema.Str("Optional scope; if omitted, walks the whole window.")),
                    ("window", Schema.Str()),
                    ("view", Schema.Str(oneOf: new[] { "summary", "full" })),
                    ("includeReactorSource", Schema.Bool("Reserved; lands with the Phase 3 source map. Setting true is a hard error today.")))),
            @params => server.OnDispatcher(() =>
            {
                var selector = DevtoolsTools.ReadString(@params, "selector");
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var viewStr = DevtoolsTools.ReadString(@params, "view");
                var includeReactorSource = DevtoolsTools.ReadBool(@params, "includeReactorSource") ?? false;
                if (includeReactorSource)
                    throw new McpToolException(
                        "includeReactorSource requires the Phase 3 source map.",
                        JsonRpcErrorCodes.ToolExecution,
                        new McpErrorData("not-implemented", Flag: "includeReactorSource", Phase: 3));
                var view = string.Equals(viewStr, "full", StringComparison.OrdinalIgnoreCase)
                    ? TreeView.Full
                    : TreeView.Summary;
                var w = ResolveWindowForTools(windows, windowId);
                var walker = new TreeWalker(WindowIdFor(windows, w), nodes, view);

                UIElement? root = w.Content;
                if (!string.IsNullOrEmpty(selector))
                {
                    var resolver = new SelectorResolver(nodes, windows);
                    root = resolver.Resolve(selector!, windowId);
                }

                var nodesWalked = walker.Walk(root);
                return new TreeResult
                {
                    Schema = TreeWalker.SchemaVersion,
                    WindowId = WindowIdFor(windows, w),
                    Nodes = nodesWalked,
                    Truncated = walker.Truncated ? true : null,
                };
            }));
    }

    private static void Register_References(DevtoolsMcpServer server, NodeRegistry nodes, WindowRegistry windows)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "references",
                Description:
                    "Spec 057 reference-graph overlay. Walks the visual tree and returns the reactive " +
                    "reference edges (descriptor .Reference/.ReferenceList, the binding.Reference bridge, " +
                    "and modifier edges such as LabeledBy/DescribedBy/XYFocus*) as {from,to,label,slot,kind," +
                    "resolved} plus diagnostics for cycles and unresolved (perpetually-null) references. " +
                    "Node ids match the `tree` tool. Cycles are a supported topology and are reported " +
                    "informationally, not as errors.",
                InputSchema: Schema.Root(
                    ("selector", Schema.Str("Optional scope; if omitted, walks the whole window.")),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var selector = DevtoolsTools.ReadString(@params, "selector");
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var w = ResolveWindowForTools(windows, windowId);
                var resolvedWindowId = WindowIdFor(windows, w);
                var walker = new TreeWalker(resolvedWindowId, nodes);

                UIElement? root = w.Content;
                if (!string.IsNullOrEmpty(selector))
                {
                    var resolver = new SelectorResolver(nodes, windows);
                    root = resolver.Resolve(selector!, windowId);
                }

                walker.Walk(root);
                return ReferenceOverlay.Build(walker, resolvedWindowId);
            }));
    }

    // -- click -------------------------------------------------------------------

    private static void Register_Click(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "click",
                Description: "Clicks the element matching the selector. Prefers IInvokeProvider, falls back to Toggle → SelectionItem → pointer.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var selector = RequiredString(@params, "selector");
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var el = resolver.Resolve(selector, windowId);
                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el)
                    ?? throw new McpToolException(
                        "Element has no automation peer.",
                        JsonRpcErrorCodes.ToolExecution,
                        new McpErrorData("no-peer"));

                if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)
                {
                    invoke.Invoke();
                    return new OkViaResult(Ok: true, Via: "invoke");
                }
                if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggle)
                {
                    toggle.Toggle();
                    return new OkViaResult(Ok: true, Via: "toggle");
                }
                if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider sel)
                {
                    sel.Select();
                    return new OkViaResult(Ok: true, Via: "selection");
                }

                throw new McpToolException(
                    "No UIA pattern available to click this element.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern"));
            }));
    }

    // -- type --------------------------------------------------------------------

    private static void Register_Type(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "type",
                Description: "Sets text on a value-bearing control. Clears first when clear=true.",
                InputSchema: Schema.Root(
                    new[] { "selector", "text" },
                    ("selector", Schema.Str()),
                    ("text", Schema.Str()),
                    ("clear", Schema.Bool()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var selector = RequiredString(@params, "selector");
                var text = RequiredString(@params, "text");
                var clear = DevtoolsTools.ReadBool(@params, "clear") ?? false;
                var windowId = DevtoolsTools.ReadString(@params, "window");

                var el = resolver.Resolve(selector, windowId);

                if (el is TextBox tb)
                {
                    tb.Text = clear ? text : tb.Text + text;
                    return new OkViaResult(Ok: true, Via: "value");
                }

                var peer = FrameworkElementAutomationPeer.CreatePeerForElement(el);
                if (peer?.GetPattern(PatternInterface.Value) is IValueProvider value)
                {
                    var current = value.Value ?? string.Empty;
                    value.SetValue(clear ? text : current + text);
                    return new OkViaResult(Ok: true, Via: "value");
                }

                throw new McpToolException(
                    "Element does not expose a value pattern.",
                    JsonRpcErrorCodes.ToolExecution,
                    new McpErrorData("no-pattern"));
            }));
    }

    // -- focus -------------------------------------------------------------------

    private static void Register_Focus(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "focus",
                Description: "Programmatically focuses the selected element.",
                InputSchema: Schema.Root(
                    new[] { "selector" },
                    ("selector", Schema.Str()),
                    ("window", Schema.Str()))),
            @params => server.OnDispatcher(() =>
            {
                var selector = RequiredString(@params, "selector");
                var windowId = DevtoolsTools.ReadString(@params, "window");
                var el = resolver.Resolve(selector, windowId);
                bool focused = false;
                if (el is Control ctl) focused = ctl.Focus(FocusState.Programmatic);
                return new OkResult(Ok: focused);
            }));
    }

    // -- waitFor -----------------------------------------------------------------

    private static void Register_WaitFor(DevtoolsMcpServer server, SelectorResolver resolver)
    {
        server.Tools.Register(
            new McpToolDescriptor(
                Name: "waitFor",
                Description: "Polls a predicate against the live tree until it matches or times out.",
                InputSchema: Schema.Root(
                    new[] { "predicate" },
                    ("predicate", Schema.Obj(
                        null,
                        ("selector", Schema.Str()),
                        ("textEquals", Schema.Str()),
                        ("textMatches", Schema.Str()),
                        ("visible", Schema.Bool()),
                        ("count", Schema.Int()))),
                    ("timeoutMs", Schema.Int()),
                    ("window", Schema.Str()))),
            @params =>
            {
                if (@params is not { } p || p.ValueKind != JsonValueKind.Object)
                    throw new McpToolException("waitFor requires a 'predicate' object.", JsonRpcErrorCodes.InvalidParams);
                if (!p.TryGetProperty("predicate", out var predEl) || predEl.ValueKind != JsonValueKind.Object)
                    throw new McpToolException("'predicate' must be an object.", JsonRpcErrorCodes.InvalidParams);

                var pred = WaitForPredicate.FromJson(predEl);
                int timeoutMs = DevtoolsTools.ReadInt(@params, "timeoutMs") ?? 5000;
                // SECURITY (TASK-016): clamp the timeout. Without this, a
                // caller passing int.MaxValue would park an HTTP worker for
                // ~24 days. 10 min matches the standard Unix-tool ceiling.
                const int MaxWaitMs = 10 * 60 * 1000;
                if (timeoutMs < 0) timeoutMs = 0;
                if (timeoutMs > MaxWaitMs) timeoutMs = MaxWaitMs;
                var windowId = DevtoolsTools.ReadString(@params, "window");

                var sw = global::System.Diagnostics.Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < timeoutMs)
                {
                    var observed = server.OnDispatcher(() => WaitForPredicate.Evaluate(pred, resolver, windowId));
                    if (observed.Satisfied)
                        return new WaitForResult(Ok: true, ElapsedMs: sw.ElapsedMilliseconds);
                    Thread.Sleep(50);
                }

                var final = server.OnDispatcher(() => WaitForPredicate.Evaluate(pred, resolver, windowId));
                return new WaitForResult(
                    Ok: false,
                    ElapsedMs: sw.ElapsedMilliseconds,
                    Reason: "timeout",
                    Observed: new WaitObserved(
                        Count: final.Count,
                        Text: final.Text,
                        Visible: final.Visible));
            });
    }

    // -- helpers -----------------------------------------------------------------

    private static string RequiredString(JsonElement? args, string key) =>
        DevtoolsTools.ReadString(args, key)
            ?? throw new McpToolException($"Missing required argument '{key}'.",
                JsonRpcErrorCodes.InvalidParams);

    private static Window ResolveWindowForTools(WindowRegistry windows, string? explicitWindowId)
    {
        if (!string.IsNullOrEmpty(explicitWindowId))
        {
            var w = windows.Resolve(explicitWindowId!);
            return w ?? throw new McpToolException(
                $"Window '{explicitWindowId}' not found.", JsonRpcErrorCodes.ToolExecution,
                new McpErrorData("unknown-window"));
        }
        var @default = windows.TryDefault(out var activeIds);
        if (@default is not null) return @default;
        throw new McpToolException(
            "Multiple windows are active — pass 'window'.",
            JsonRpcErrorCodes.InvalidParams,
            new McpErrorData("window-required", ActiveIds: activeIds.ToArray()));
    }

    private static string WindowIdFor(WindowRegistry windows, Window w)
    {
        foreach (var snap in windows.Snapshot())
        {
            if (windows.Resolve(snap.Id) == w) return snap.Id;
        }
        return "main";
    }

    // Walks the visual tree from `root` looking for the first ScrollViewer so
    // the scroll tool can report pixel offsets alongside UIA scroll percents.
    // Returns null for containers that aren't backed by a ScrollViewer
    // (custom scrolling surfaces exposing IScrollProvider by hand).
    private static ScrollViewer? FindScrollViewer(UIElement element)
    {
        if (element is ScrollViewer sv) return sv;
        int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(element);
        for (int i = 0; i < n; i++)
        {
            if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(element, i) is UIElement child)
            {
                var found = FindScrollViewer(child);
                if (found is not null) return found;
            }
        }
        return null;
    }
}

/// <summary>Predicate IR + evaluator for <c>reactor.waitFor</c>.</summary>
internal sealed record WaitForPredicate(
    string? Selector,
    string? TextEquals,
    string? TextMatches,
    bool? Visible,
    int? Count)
{
    public static WaitForPredicate FromJson(JsonElement el) => new(
        Selector: el.TryGetProperty("selector", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null,
        TextEquals: el.TryGetProperty("textEquals", out var te) && te.ValueKind == JsonValueKind.String ? te.GetString() : null,
        TextMatches: el.TryGetProperty("textMatches", out var tm) && tm.ValueKind == JsonValueKind.String ? tm.GetString() : null,
        Visible: el.TryGetProperty("visible", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null,
        Count: el.TryGetProperty("count", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var ci) ? ci : null);

    public readonly record struct Observation(bool Satisfied, int Count, string? Text, bool Visible);

    public static Observation Evaluate(WaitForPredicate pred, SelectorResolver resolver, string? windowId)
    {
        if (string.IsNullOrEmpty(pred.Selector))
            return new Observation(Satisfied: true, Count: 0, Text: null, Visible: false);

        // Count-first: count=0 means "wait for element to disappear", so we
        // must allow resolution failure to succeed in that case.
        try
        {
            var element = resolver.Resolve(pred.Selector!, windowId);
            var text = ExtractText(element);
            var visible = element is UIElement u && u.Visibility == Visibility.Visible;

            bool ok = true;
            if (pred.Count is int c && c != 1) ok = false; // a single Resolve() match means count=1
            if (pred.TextEquals is not null && pred.TextEquals != text) ok = false;
            if (pred.TextMatches is not null)
            {
                // SECURITY (TASK-014): cap regex execution to 200ms to defang
                // catastrophic backtracking on caller-supplied patterns.
                try
                {
                    if (!Regex.IsMatch(text ?? string.Empty, pred.TextMatches,
                        RegexOptions.None, TimeSpan.FromMilliseconds(200))) ok = false;
                }
                catch (RegexParseException) { ok = false; }
                catch (RegexMatchTimeoutException) { ok = false; }
            }
            if (pred.Visible is bool vb && vb != visible) ok = false;

            return new Observation(ok, Count: 1, Text: text, Visible: visible);
        }
        catch (McpToolException ex) when (IsUnknownSelector(ex))
        {
            // Element absent — only satisfies count==0.
            bool ok = pred.Count == 0;
            return new Observation(ok, Count: 0, Text: null, Visible: false);
        }
    }

    private static bool IsUnknownSelector(McpToolException ex)
        => ex.Payload is McpErrorData { Code: "unknown-selector" };

    private static string? ExtractText(UIElement element) => element switch
    {
        TextBlock tb => tb.Text,
        TextBox tx => tx.Text,
        Button b => b.Content?.ToString(),
        ContentControl cc => cc.Content?.ToString(),
        _ => null,
    };
}

/// <summary>
/// Result of the <c>screenshot</c> tool — a base64 PNG plus the captured bounds.
/// A named (not anonymous) record registered in <see cref="DevtoolsJsonContext"/>
/// so the JSON-RPC response's <c>object Result</c> resolves through the source
/// generator and serializes under NativeAOT instead of the reflection fallback.
/// </summary>
internal sealed record ScreenshotResult(string Png, ScreenshotBounds Bounds);

/// <summary>Captured region (physical pixels) reported by the <c>screenshot</c> tool.</summary>
internal sealed record ScreenshotBounds(int X, int Y, int Width, int Height);
