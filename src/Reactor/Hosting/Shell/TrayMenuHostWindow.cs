using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Per-process invisible window that anchors a tray icon's <see cref="WinUI.MenuFlyout"/>.
/// A <c>MenuFlyout</c> needs a <c>XamlRoot</c> to open against, and it only closes on an outside
/// click while its window is in the foreground. (spec 036 §11.4, issue #1978)
/// </summary>
/// <remarks>
/// The window is created on the first tray menu and reused: it is hidden between menus and never
/// closed by the user (Alt+F4 closes the menu instead). Each <see cref="Show"/> is its own
/// <see cref="Session"/>, so a late <c>Closed</c> from a replaced menu cannot hide the next one.
/// </remarks>
internal sealed class TrayMenuHostWindow : IDisposable
{
    private static TrayMenuHostWindow? s_instance;

    private readonly Window _window;
    private readonly AppWindow _appWindow;
    private readonly nint _hwnd;
    private readonly WinUI.Grid _anchor = new();
    private Session? _session;
    private bool _disposed;

    /// <summary>One shown menu, and the item callbacks waiting for it to close.</summary>
    private sealed class Session
    {
        internal required WinUI.MenuFlyout Menu { get; init; }
        internal List<Action> Pending { get; } = [];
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

        _window.Activated += OnActivated;
        _appWindow.Closing += OnClosing;
        _anchor.Loaded += OnAnchorLoaded;
    }

    /// <summary>Open <paramref name="content"/> as a menu at the cursor, replacing the open one. UI-thread only.</summary>
    public void Show(MenuFlyoutContentElement content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (_disposed) return;

        var previous = _session;
        var session = CreateMenuSession(content);
        _session = session;
        previous?.Menu.Hide();

        try
        {
            if (TrayIconComInterop.GetCursorPos(out var cursor))
                _appWindow.MoveAndResize(TrayPlacement.ClampToWorkArea(cursor, 1, 1, TrayPlacement.WorkAreaAt(cursor)));
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayMenu position failed: {ex.Message}"); }

        _window.Activate();
        _ = SetForegroundWindow(_hwnd);

        // The anchor has no XamlRoot until its first load; OnAnchorLoaded opens the menu then.
        if (_anchor.IsLoaded) Open(session);
    }

    /// <summary>Dismiss the menu. Idempotent.</summary>
    public void Hide()
    {
        if (_session is not { } session) return;
        if (session.Menu.IsOpen)
        {
            session.Menu.Hide(); // OnMenuClosed finishes the session.
            return;
        }
        // Shown before the anchor's first load, so there is no menu to close yet.
        if (!session.Closed) EndSession(session);
    }

    private Session CreateMenuSession(MenuFlyoutContentElement content)
    {
        var session = new Session { Menu = new WinUI.MenuFlyout { ShouldConstrainToRootBounds = false } };
        FlyoutPlacement.Apply(session.Menu, content.Placement);
        foreach (var item in TrayMenuItems.DeferCallbacks(content.Items, callback => Defer(session, callback)))
            session.Menu.Items.Add(MenuCommandFactory.CreateMenuFlyoutItem(item));

        // WinUI uses the compact padding only when the window has already seen mouse, pen or keyboard
        // input. The shell gets the click on a tray icon, so this window has seen none and its first
        // menu would open with the taller touch padding.
        if (Application.Current.Resources.TryGetValue("MenuFlyoutItemThemePaddingNarrow", out var value)
            && value is Thickness padding)
            ApplyPadding(session.Menu.Items, padding);

        session.Menu.Closed += (_, _) => OnMenuClosed(session);
        return session;
    }

    private static void ApplyPadding(IList<WinUI.MenuFlyoutItemBase> items, Thickness padding)
    {
        foreach (var item in items)
        {
            if (item is WinUI.MenuFlyoutItem or WinUI.MenuFlyoutSubItem) item.Padding = padding;
            if (item is WinUI.MenuFlyoutSubItem sub) ApplyPadding(sub.Items, padding);
        }
    }

    private void OnAnchorLoaded(object sender, RoutedEventArgs e)
    {
        if (_session is { Closed: false, Menu.IsOpen: false } session) Open(session);
    }

    private void Open(Session session) =>
        session.Menu.ShowAt(_anchor, new WinPrim.FlyoutShowOptions { Position = new global::Windows.Foundation.Point(0, 0) });

    private void Defer(Session session, Action callback)
    {
        if (session.Closed) _ = _window.DispatcherQueue.TryEnqueue(() => RunCallback(callback));
        else session.Pending.Add(callback);
    }

    private void OnMenuClosed(Session session)
    {
        if (session.Closed) return;
        session.Closed = true;
        // Out of the Closed event as well, so a callback can end the app without WinUI on the stack.
        _ = _window.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                foreach (var callback in session.Pending) RunCallback(callback);
            }
            finally
            {
                // After the callbacks: while the anchor is in the foreground, a window that an item
                // opens can still take the foreground from it.
                EndSession(session);
            }
        });
    }

    // WinUI raises Application.UnhandledException for an exception from a Click handler but not for one
    // from a dispatcher callback, so offer it to the app here. An exception the app declines goes on.
    private static void RunCallback(Action callback)
    {
        try { callback(); }
        catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex) && RenderErrorDispatch.TryReportUnhandled(ex)) { }
    }

    private void EndSession(Session session)
    {
        session.Closed = true;
        if (!ReferenceEquals(_session, session)) return;
        _session = null;
        if (_disposed) return;
        try { _appWindow.Hide(); }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayMenu Hide failed: {ex.Message}"); }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated || _session is not { } session) return;
        // Opening a submenu through UI Automation deactivates the anchor for a moment, so look at
        // where the foreground settled before closing the menu.
        _ = _window.DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(_session, session) && !OwnsForeground()) Hide();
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
        Hide();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _session?.Menu.Hide();
        _disposed = true;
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
