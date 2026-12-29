using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Per-process invisible window that anchors a tray icon's <see cref="WinUI.MenuFlyout"/>.
/// A <c>MenuFlyout</c> needs a <c>XamlRoot</c> to open against, and it only closes on an outside
/// click while its window is in the foreground. (spec 036 §11.4, issue #1978)
/// </summary>
/// <remarks>
/// The window is created on the first tray menu and reused: it is hidden between menus and never
/// closed by the user (Alt+F4 closes the menu instead). An app that leaves the process lifetime to
/// WinUI's last window gets a new one each time, because a hidden window counts as open. Each <see cref="Show"/> is its own
/// <see cref="Session"/>. WinUI queues a menu shown while another one is still closing, and a queued
/// menu cannot be canceled, so a replacement is held here until the previous menu has closed.
/// </remarks>
internal sealed class TrayMenuHostWindow : IDisposable
{
    private static TrayMenuHostWindow? s_instance;

    private readonly Window _window;
    private readonly AppWindow _appWindow;
    private readonly nint _hwnd;
    private readonly DispatcherQueue _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly WinUI.Grid _anchor = new();
    // The session last asked for, open or waiting to open.
    private Session? _session;
    // The session whose menu WinUI has open or is still closing. Differs from _session while a menu
    // is being replaced or after a waiting one was hidden.
    private Session? _native;
    // Runs while a queued menu could still open against this window. WinUI opens it once the flyout
    // ahead of it has closed, or drops it without an event when another one is queued, so only time
    // tells that it is gone. Far longer than a flyout takes to close.
    private readonly DispatcherQueueTimer _queueTimer;
    /// <summary>Settable for tests, before the host is created.</summary>
    internal static TimeSpan QueueTimeout { get; set; } = TimeSpan.FromSeconds(5);
    // Inside ShowAt, which can call back into the app.
    private bool _opening;
    private bool _disposed;

    /// <summary>One shown menu, and the item callbacks waiting for it to close.</summary>
    private sealed class Session
    {
        internal required WinUI.MenuFlyout Menu { get; init; }
        internal required FlyoutPlacementMode Placement { get; init; }
        internal List<Action> Pending { get; } = [];
        internal Action? Canceled { get; set; }
        internal bool Shown { get; set; }
        /// <summary>WinUI has not opened it yet, because another flyout of the app is still closing.</summary>
        internal bool Queued { get; set; }
        internal bool Dismissed { get; set; }
        internal bool Closed { get; set; }
    }

    /// <summary>Acquire the per-process host, creating it on first call. UI-thread only.</summary>
    public static TrayMenuHostWindow GetOrCreate() => s_instance ??= new TrayMenuHostWindow();

    /// <summary>Dismiss the open menu, if any. UI-thread only. Idempotent.</summary>
    public static void HideIfShown() => s_instance?.Hide();

    /// <summary>Test hook — destroy the singleton between fixtures.</summary>
    internal static void ResetForTests()
    {
        var instance = s_instance;
        s_instance = null;
        instance?.Dispose();
    }

    // Test-only accessors (InternalsVisibleTo Reactor.AppTests.Host).
    internal WinUI.MenuFlyout? MenuForTests => _session?.Menu;
    internal nint HwndForTests => _hwnd;
    internal bool IsAnchorVisibleForTests => _appWindow.IsVisible;
    internal bool IsOpeningForTests => _opening;
    internal static bool ExistsForTests => s_instance is not null;
    internal static bool? IsTouchForTests { get; set; }

    private TrayMenuHostWindow()
    {
        _window = new Window { Title = "ReactorTrayMenu", Content = _anchor };
        _appWindow = _window.AppWindow;
        _hwnd = global::WinRT.Interop.WindowNative.GetWindowHandle(_window);

        try
        {
            _appWindow.IsShownInSwitchers = false;
            _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            if (_appWindow.Presenter is OverlappedPresenter op)
            {
                op.IsResizable = false;
                op.IsMinimizable = false;
                op.IsMaximizable = false;
                op.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
                op.IsAlwaysOnTop = true; // WinUI presenter API; Reactor WindowSpec uses WindowLevel.
            }
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayMenu presenter setup failed: {ex.Message}"); }

        // A captioned or sizable window has a minimum size, which near a screen edge would put most
        // of the anchor, and so its DPI, on the neighboring monitor. A popup window can be 1 x 1.
        var style = (long)NativeWindowLong.GetWindowLongPtr(_hwnd, GWL_STYLE);
        NativeWindowLong.SetWindowLongPtr(_hwnd, GWL_STYLE,
            unchecked((nint)((style & ~(WS_CAPTION | WS_THICKFRAME)) | WS_POPUP)));

        // Invisible through layered alpha rather than DWM cloaking: the menu's popup windows are
        // owned by this one, and cloaking applies to owned windows too.
        var exStyle = (long)NativeWindowLong.GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        NativeWindowLong.SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (nint)(exStyle | WS_EX_LAYERED | WS_EX_TRANSPARENT));
        _ = SetLayeredWindowAttributes(_hwnd, 0, 0, LWA_ALPHA);
        _appWindow.Resize(new global::Windows.Graphics.SizeInt32(1, 1));

        _queueTimer = _dispatcher.CreateTimer();
        _queueTimer.Interval = QueueTimeout;
        _queueTimer.IsRepeating = false;
        _queueTimer.Tick += (_, _) => OnQueueTimeout();

        _window.Activated += OnActivated;
        _appWindow.Closing += OnClosing;
        _anchor.Loaded += OnAnchorLoaded;
    }

    /// <summary>
    /// Open <paramref name="content"/> as a menu at <paramref name="at"/> or else at the cursor,
    /// replacing the open one. <paramref name="canceled"/> runs when the user closes it without
    /// choosing anything or going to another window, as with Esc. <paramref name="replace"/> closes
    /// what the menu replaces once the menu is built, and returns false to not show it.
    /// <paramref name="isTouch"/> is whether the click is known to come from touch or a pen. UI-thread only.
    /// </summary>
    public void Show(MenuFlyoutContentElement content, TrayIconComInterop.POINT? at = null, Action? canceled = null,
        Func<bool>? replace = null, bool isTouch = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (_disposed) return;

        Session session;
        bool show = false;
        try
        {
            session = CreateMenuSession(content, isTouch);
            show = replace?.Invoke() ?? true;
        }
        finally
        {
            // This can be the first menu, with an anchor that nothing else would release.
            if (!show) HideAnchorWhenIdle();
        }
        if (!show || _disposed) return;
        session.Canceled = canceled;
        _session = session;
        if (_native is { } replaced) HideMenu(replaced);

        try
        {
            if (TrayPlacement.TryResolve(at, out var point))
                _appWindow.MoveAndResize(TrayPlacement.ClampToWorkArea(point, 1, 1, TrayPlacement.WorkAreaAt(point)));
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayMenu position failed: {ex.Message}"); }

        _window.Activate();
        _ = SetForegroundWindow(_hwnd);
        OpenWhenReady();
    }

    /// <summary>Dismiss the menu for the app, which is not the user canceling it. Idempotent.</summary>
    public void Hide()
    {
        if (_session is { } session) session.Canceled = null;
        Dismiss();
    }

    private void Dismiss()
    {
        if (_session is not { } session) return;
        if (session.Shown)
        {
            if (!session.Closed) HideMenu(session);
            // Otherwise OnMenuClosed finishes the session, and runs a clicked item's callback.
            if (!session.Queued) return;
            AbandonNative();
        }
        _session = null;
        HideAnchorWhenIdle();
    }

    private void AbandonNative()
    {
        if (_native is null) return;
        _native = null;
        _queueTimer.Start();
    }

    private void OnQueueTimeout()
    {
        if (_native is { Queued: true } dropped)
        {
            dropped.Dismissed = true;
            _native = null;
            if (ReferenceEquals(_session, dropped)) _session = null;
        }
        HideAnchorWhenIdle();
    }

    // WinUI can't cancel a queued menu, so its Opening handler does.
    private static void HideMenu(Session session)
    {
        session.Dismissed = true;
        session.Menu.Hide();
    }

    /// <summary>
    /// Opens the requested menu once the anchor has a <c>XamlRoot</c> (its first load) and the previous
    /// menu has closed. Called again from each of those events.
    /// </summary>
    private void OpenWhenReady()
    {
        if (_disposed || _opening || _native is { Queued: false } || _session is not { Shown: false } session || !_anchor.IsLoaded) return;
        session.Shown = true;
        _opening = true;
        // WinUI ignores the placement of a menu shown at a position. The anchor is at the point the
        // menu was asked for, so an explicit placement is relative to it.
        try
        {
            if (FlyoutPlacement.ShouldApply(session.Placement)) session.Menu.ShowAt(_anchor);
            else session.Menu.ShowAt(_anchor, new FlyoutShowOptions { Position = new global::Windows.Foundation.Point(0, 0) });
        }
        catch
        {
            _opening = false;
            // Nothing opened, so no Closed event will end this session.
            if (ReferenceEquals(_session, session)) _session = null;
            else _ = _dispatcher.TryEnqueue(() => RunCallback(OpenWhenReady));
            HideAnchorWhenIdle();
            throw;
        }
        finally { _opening = false; }
        if (_disposed) return;
        AbandonNative(); // only a queued one gets here
        session.Queued = !session.Menu.IsOpen && !session.Closed;
        if (session.Queued) _queueTimer.Start();
        _native = session;

        // ShowAt can close a flyout of the app, and that flyout's Closing handler can hide or replace
        // this menu before it is known to be queued.
        if (ReferenceEquals(_session, session))
        {
            if (session is { Dismissed: true, Queued: true }) Dismiss();
            return;
        }
        HideMenu(session);
        if (_session is not null)
        {
            OpenWhenReady();
        }
        else if (session.Queued)
        {
            AbandonNative();
            HideAnchorWhenIdle();
        }
    }

    private Session CreateMenuSession(MenuFlyoutContentElement content, bool isTouch)
    {
        var session = new Session
        {
            Menu = new WinUI.MenuFlyout { ShouldConstrainToRootBounds = false },
            Placement = content.Placement,
        };
        FlyoutPlacement.Apply(session.Menu, content.Placement);
        foreach (var item in TrayMenuItems.DeferCallbacks(content.Items, callback => Defer(session, callback)))
            session.Menu.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item));

        // WinUI sizes items by the last input this window has seen, but the shell gets the click on a tray
        // icon: the first menu would be tall for the mouse, and one opened after the window has had the
        // focus compact for a tap. Decide it here instead.
        if (IsTouchForTests ?? (isTouch || TrayIconComInterop.IsCursorSuppressed()))
            ForEachItem(session.Menu.Items, static item => item.MinHeight = TouchItemHeight);
        else if (Application.Current.Resources.TryGetValue("MenuFlyoutItemThemePaddingNarrow", out var value)
            && value is Thickness padding)
            ForEachItem(session.Menu.Items, item => item.Padding = padding);

        // Selecting an item is not canceling, even one without a callback.
        ForEachItem(session.Menu.Items, item =>
        {
            if (item is WinUI.MenuFlyoutItem selectable) selectable.Click += (_, _) => session.Canceled = null;
        });
        session.Menu.Opening += (_, _) =>
        {
            if (!session.Dismissed) return;
            session.Menu.Hide();
            LeaveQueue();
            // A menu canceled here raises no Closed event.
            if (ReferenceEquals(_native, session)) _native = null;
            _ = _dispatcher.TryEnqueue(HideAnchorWhenIdle);
        };
        session.Menu.Opened += (_, _) =>
        {
            LeaveQueue();
            if (session.Dismissed) session.Menu.Hide();
        };
        session.Menu.Closed += (_, _) => OnMenuClosed(session);
        return session;

        // WinUI queues one flyout at a time, so once this one has had its turn no other is left.
        void LeaveQueue()
        {
            if (!session.Queued) return;
            session.Queued = false;
            _queueTimer.Stop();
        }
    }

    // The height of an item with WinUI's touch padding. A minimum height, because the compact visual
    // state overrides Padding.
    private const double TouchItemHeight = 40;

    /// <summary>Applies <paramref name="action"/> to the items that show text, submenus included.</summary>
    private static void ForEachItem(IList<WinUI.MenuFlyoutItemBase> items, Action<WinUI.MenuFlyoutItemBase> action)
    {
        foreach (var item in items)
        {
            if (item is WinUI.MenuFlyoutItem or WinUI.MenuFlyoutSubItem) action(item);
            if (item is WinUI.MenuFlyoutSubItem sub) ForEachItem(sub.Items, action);
        }
    }

    private void OnAnchorLoaded(object sender, RoutedEventArgs e) => OpenWhenReady();

    private void Defer(Session session, Action callback)
    {
        if (session.Closed) _ = _dispatcher.TryEnqueue(() => RunCallback(callback));
        else session.Pending.Add(callback);
    }

    private void OnMenuClosed(Session session)
    {
        if (session.Closed) return;
        session.Closed = true;
        // Out of the Closed event as well, so neither a callback nor the next menu runs with WinUI
        // still closing this one.
        _ = _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(_native, session)) _native = null;
            try
            {
                if (ReferenceEquals(_session, session) && GetForegroundWindow() == _hwnd)
                    session.Canceled?.Invoke();
                foreach (var callback in session.Pending) RunCallback(callback);
            }
            finally
            {
                if (ReferenceEquals(_session, session)) _session = null;
                RunCallback(OpenWhenReady);
                // After the callbacks: while the anchor is in the foreground, a window that an item
                // opens can still take the foreground from it.
                HideAnchorWhenIdle();
            }
        });
    }

    // WinUI raises Application.UnhandledException for an exception from a Click handler but not for one
    // from a dispatcher callback, so offer it to the app here. An exception the app declines goes on.
    private static void RunCallback(Action callback)
    {
        using var propagationScope = RenderErrorDispatch.EnterPropagationScope();
        try { callback(); }
        catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex)) { RenderErrorDispatch.RaiseUnhandled(ex); }
    }

    private bool IsIdle => !_opening && _session is null && _native is null;

    private void HideAnchorWhenIdle()
    {
        if (_disposed || !IsIdle) return;
        try
        {
            _appWindow.Hide();
            // Reactor sets OnExplicitShutdown for its own apps, but not for a XAML app that hosts
            // ReactorHostControl. There the hidden window would keep the process running.
            if (Application.Current.DispatcherShutdownMode == DispatcherShutdownMode.OnLastWindowClose)
                _ = _dispatcher.TryEnqueue(ReleaseWhenIdle);
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayMenu Hide failed: {ex.Message}"); }
    }

    private void ReleaseWhenIdle()
    {
        if (_disposed || !IsIdle || _queueTimer.IsRunning) return;
        if (ReferenceEquals(s_instance, this)) s_instance = null;
        Dispose();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated || _session is not { } session) return;
        // Opening a submenu through UI Automation deactivates the anchor for a moment, so look at
        // where the foreground settled before closing the menu.
        _ = _dispatcher.TryEnqueue(() =>
        {
            if (ReferenceEquals(_session, session) && !OwnsForeground()) Dismiss();
        });
    }

    private bool OwnsForeground()
    {
        var foreground = GetForegroundWindow();
        return foreground != 0 && (foreground == _hwnd || GetAncestor(foreground, GA_ROOTOWNER) == _hwnd);
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Alt+F4. A closed window cannot anchor the next menu.
        if (_disposed) return;
        args.Cancel = true;
        Dismiss();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _session = null;
        _native?.Menu.Hide();
        _disposed = true;
        _queueTimer.Stop();
        _window.Activated -= OnActivated;
        _appWindow.Closing -= OnClosing;
        _anchor.Loaded -= OnAnchorLoaded;
        try { _window.Close(); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            Debug.WriteLine($"[Reactor] TrayMenu Close failed: {ex.Message}");
        }
    }

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_POPUP = 0x80000000;
    private const long WS_CAPTION = 0x00C00000;
    private const long WS_THICKFRAME = 0x00040000;
    private const long WS_EX_LAYERED = 0x00080000;
    private const long WS_EX_TRANSPARENT = 0x00000020;
    private const uint LWA_ALPHA = 0x00000002;
    private const uint GA_ROOTOWNER = 3;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(nint hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint gaFlags);
}
