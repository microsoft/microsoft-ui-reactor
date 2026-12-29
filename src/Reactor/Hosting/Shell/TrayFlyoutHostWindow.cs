using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Per-process WinUI window that hosts the reconciled content of a tray icon's
/// flyout. Borderless, non-resizable, hidden from the taskbar / Alt-Tab; auto-
/// dismisses on deactivation. (spec 036 §11.4)
/// </summary>
/// <remarks>
/// <para>One instance per process — only one tray flyout can be open at a
/// time, so a single host window is reused across every
/// <see cref="ReactorTrayIcon"/>. Lazily created on the first
/// <see cref="ReactorTrayIcon.ShowFlyout"/> call. Disposed on
/// <see cref="ReactorApp.Exit"/> via the static <see cref="ResetForTests"/>
/// path or on process teardown.</para>
/// <para>The host owns a transient <see cref="ReactorHost"/> for each show:
/// the previous host is disposed before the next mount so the flyout content
/// gets a fresh hook state per invocation. Components inside the flyout's
/// element tree still get their own <c>UseState</c> / <c>UseEffect</c>
/// lifetimes scoped to that single show.</para>
/// </remarks>
internal sealed class TrayFlyoutHostWindow : IDisposable
{
    private static TrayFlyoutHostWindow? s_instance;
    private static readonly Lock s_lock = new();

    private readonly Window _window;
    private readonly AppWindow _appWindow;
    private ReactorHost? _host;
    private bool _disposed;
    private bool _isShowing;
    // Bumped by every Show and Hide, so a Show can tell that its content's first effects replaced it.
    private int _generation;
    // The host inside its first Mount. Its effects have no cleanups to run until that returns.
    private ReactorHost? _mounting;
    // A host replaced or hidden by an effect of its own later render, which is disposed after that
    // render for the same reason.
    private ReactorHost? _ending;
    // Content shown by the first effects or the cleanups of another. Two hosts must not share the
    // window, so the latest one waits until that host is disposed.
    private (Element Content, TrayIconComInterop.POINT? At)? _next;

    /// <summary>Acquire the per-process host, creating it on first call. UI-thread only.</summary>
    public static TrayFlyoutHostWindow GetOrCreate()
    {
        var existing = Volatile.Read(ref s_instance);
        if (existing is not null) return existing;
        lock (s_lock)
        {
            if (s_instance is not null) return s_instance;
            var instance = new TrayFlyoutHostWindow();
            Volatile.Write(ref s_instance, instance);
            return instance;
        }
    }

    /// <summary>Dismiss the currently visible flyout, if any. UI-thread only. Idempotent.</summary>
    public static void HideIfShown()
    {
        var existing = Volatile.Read(ref s_instance);
        existing?.Hide();
    }

    /// <summary>Test hook — destroy the singleton between fixtures.</summary>
    internal static void ResetForTests()
    {
        lock (s_lock)
        {
            var instance = s_instance;
            s_instance = null;
            instance?.Dispose();
        }
    }

    // Test-only accessors (InternalsVisibleTo Reactor.AppTests.Host).
    internal Window WindowForTests => _window;
    internal ReactorHost? HostForTests => _host;
    internal bool IsShowingForTests => _isShowing;

    private TrayFlyoutHostWindow()
    {
        _window = new Window { Title = "ReactorTrayFlyout" };
        _appWindow = _window.AppWindow;

        try { _appWindow.IsShownInSwitchers = false; }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayFlyout IsShownInSwitchers failed: {ex.Message}"); }

        try
        {
            _appWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            if (_appWindow.Presenter is OverlappedPresenter op)
            {
                op.IsResizable = false;
                op.IsMinimizable = false;
                op.IsMaximizable = false;
                op.SetBorderAndTitleBar(hasBorder: true, hasTitleBar: false);
                op.IsAlwaysOnTop = true; // WinUI presenter API; Reactor WindowSpec uses WindowLevel.
            }
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayFlyout presenter setup failed: {ex.Message}"); }

        _window.Activated += OnActivated;
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // Light-dismiss on focus loss — clicking outside the flyout, pressing
        // Esc, or invoking another window all deactivate this one.
        if (args.WindowActivationState == WindowActivationState.Deactivated && _isShowing)
            Hide();
    }

    /// <summary>
    /// Mount the flyout content via a fresh <see cref="ReactorHost"/>, position
    /// the window at <paramref name="at"/> or else at the cursor, and activate it. UI-thread only.
    /// </summary>
    public void Show(Element flyoutContent, TrayIconComInterop.POINT? at = null)
    {
        if (_disposed) return;
        ArgumentNullException.ThrowIfNull(flyoutContent);

        if (_mounting is not null || _ending is not null || IsTearingDown)
        {
            _generation++;
            _next = (flyoutContent, at);
            return;
        }

        // Tear down the previous mount before re-mounting so the flyout gets
        // a fresh hook state per invocation.
        _next = null;
        int request = ReactorTrayIcon.ShowRequests;
        DisposeHost();
        if (_ending is not null)
        {
            _generation++;
            _next = (flyoutContent, at);
            return;
        }
        if (request != ReactorTrayIcon.ShowRequests) // a cleanup has made a newer one
        {
            ShowNext();
            return;
        }

        int generation = ++_generation;
        var host = _host = new ReactorHost(_window);
        _mounting = host;
        bool mounted = false;
        try
        {
            host.Mount(_ => flyoutContent);
            mounted = true;
        }
        finally
        {
            _mounting = null;
            if (generation != _generation) // a first effect did
            {
                if (ReferenceEquals(_host, host)) _host = null;
                // A failed cleanup must not hide the error the mount is failing with.
                try { DisposeQuietly(host); }
                catch (Exception ex) when (!mounted)
                {
                    Debug.WriteLine($"[Reactor] TrayFlyout cleanup failed after its mount did: {ex.Message}");
                }
                if (!mounted) _ = _window.DispatcherQueue.TryEnqueue(ShowNext);
            }
        }
        if (generation != _generation)
        {
            ShowNext();
            return;
        }

        // Position where the icon was clicked, or at the current cursor. Size is denominated in
        // DIPs and scaled to the *destination* monitor's DPI so the flyout is
        // visually consistent on mixed-DPI setups; the rect is then clamped to
        // that monitor's work area so we never open off-screen near taskbar
        // edges. We don't auto-fit content because an UpdateLayout-then-resize
        // pass causes a visible flicker. (spec 036 §11.4)
        const int LogicalWidth = 280;
        const int LogicalHeight = 360;
        try
        {
            if (TrayPlacement.TryResolve(at, out var pt))
            {
                uint dpi = GetDpiForMonitorSafe(pt);
                int width  = (int)Math.Round(LogicalWidth  * dpi / 96.0);
                int height = (int)Math.Round(LogicalHeight * dpi / 96.0);

                // Clamp the origin so the flyout's full rect stays within the
                // work area; if the cursor is in the bottom-right corner, the
                // flyout opens above/left of the cursor instead of off-screen.
                _appWindow.MoveAndResize(
                    TrayPlacement.ClampToWorkArea(pt, width, height, TrayPlacement.WorkAreaAt(pt)));
            }
        }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayFlyout position failed: {ex.Message}"); }

        _isShowing = true;
        try { _window.Activate(); }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayFlyout Activate failed: {ex.Message}"); }
    }

    private void ShowNext()
    {
        if (_next is not { } next) return;
        _next = null;
        Show(next.Content, next.At);
    }

    /// <summary>Hide the flyout without disposing the cached host window. Idempotent.</summary>
    public void Hide()
    {
        _generation++;
        _next = null;
        if (!_isShowing) return;
        _isShowing = false;
        try { _appWindow.Hide(); }
        catch (Exception ex) { Debug.WriteLine($"[Reactor] TrayFlyout Hide failed: {ex.Message}"); }

        // Dispose the per-show host so its hook-state cleanups run promptly;
        // the next Show creates a new host on the same window.
        DisposeHost();
        ShowNext();
    }

    /// <summary>
    /// Detaches and disposes the per-show host. The field is cleared first so a declined
    /// <c>RenderError.Propagate()</c> escaping <see cref="ReactorHost.Dispose"/> (issue #1291)
    /// can never leave a disposed host behind for a later Show/Hide/Dispose. A host that is
    /// still mounting is only detached; <see cref="Show"/> disposes it when its mount returns.
    /// One that is rendering again is disposed once that render has returned.
    /// </summary>
    private void DisposeHost()
    {
        var host = _host;
        _host = null;
        if (host is null || ReferenceEquals(host, _mounting)) return;
        if (!_disposed && host.IsRendering)
        {
            _ending = host;
            host.EnqueueAfterRender(EndHost);
            return;
        }
        DisposeQuietly(host);
    }

    // Internal so that a selftest can run it early.
    internal void EndHost()
    {
        if (_ending is not { } host) return;
        // State set on another thread can have queued one more render ahead of this.
        if (host.IsRendering)
        {
            host.EnqueueAfterRender(EndHost);
            return;
        }
        _ending = null;
        DisposeQuietly(host);
        ShowNext();
    }

    /// <summary>Whether the cleanups of flyout content are running.</summary>
    internal static bool IsTearingDown => s_teardowns > 0;
    private static int s_teardowns;

    /// <summary>Whether one of those cleanups has shown a menu or flyout of its own.</summary>
    internal static bool TeardownShowedFlyout => ReactorTrayIcon.ShowRequests != s_requestsAtTeardown;
    private static int s_requestsAtTeardown;

    private void DisposeQuietly(ReactorHost host)
    {
        if (s_teardowns++ == 0) s_requestsAtTeardown = ReactorTrayIcon.ShowRequests;
        bool escaping = true;
        try { host.Dispose(); escaping = false; } catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex)) { escaping = false; /* best effort; a declined RenderError.Propagate() keeps going out (issue #1291) */ }
        finally
        {
            s_teardowns--;
            // The error skips the caller's own ShowNext.
            if (escaping && _next is not null) _ = _window.DispatcherQueue.TryEnqueue(ShowNext);
        }
    }

    private static uint GetDpiForMonitorSafe(TrayIconComInterop.POINT pt)
    {
        // W-9: any silent fallback to 96 DPI is a flyout-sizing bug on
        // hi-DPI displays — Debug.WriteLine the exact branch we took so a
        // developer chasing a too-small flyout has somewhere to look.
        try
        {
            var mon = MonitorFromPoint(new POINT { x = pt.x, y = pt.y }, MONITOR_DEFAULTTONEAREST);
            if (mon == 0)
            {
                Debug.WriteLine($"[Reactor] TrayFlyout: MonitorFromPoint returned 0 at ({pt.x},{pt.y}); falling back to 96 DPI.");
                return 96;
            }

            int hr = GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, out uint dx, out _);
            if (hr != 0)
            {
                DiagnosticLog.HResultFailed(LogCategory.Shell, "TrayFlyout.GetDpiForMonitor", hr);
                return 96;
            }
            if (dx == 0)
            {
                Debug.WriteLine("[Reactor] TrayFlyout: GetDpiForMonitor returned dpiX=0; falling back to 96 DPI.");
                return 96;
            }
            return dx;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Reactor] TrayFlyout: GetDpiForMonitor threw {ex.GetType().Name}: {ex.Message}; falling back to 96 DPI.");
            return 96;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint MDT_EFFECTIVE_DPI = 0;

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(nint hMonitor, uint dpiType, out uint dpiX, out uint dpiY);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        try { _window.Activated -= OnActivated; } catch { /* best effort */ }
        try
        {
            _host ??= _ending;
            _ending = null;
            DisposeHost();
        }
        finally
        {
            // Close even when a declined propagation escapes the host teardown.
            try { _window.Close(); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
            {
                Debug.WriteLine($"[Reactor] TrayFlyout Close failed: {ex.Message}");
            }
        }
    }
}
