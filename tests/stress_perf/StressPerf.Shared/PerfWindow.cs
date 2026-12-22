using System.Runtime.InteropServices;

namespace StressPerf.Shared;

/// <summary>
/// Window sizing shared by the StocksGrid harnesses. The Rust port (windows-rs
/// reactor_perf) opens a 1600x900 DIP client area, not a full-screen window, so the
/// C# harnesses size their client area the same way: the visible cell count, and with
/// it layout and render work, then matches across the /perf cross-framework table.
/// </summary>
public static partial class PerfWindow
{
    public const double ClientWidthDip = 1600;
    public const double ClientHeightDip = 900;

    /// <summary>The 1600x900 DIP client area in physical pixels for <paramref name="hwnd"/>'s DPI.</summary>
    public static (int Width, int Height) ClientSizePx(nint hwnd)
        => ClientSizePx(hwnd, ClientWidthDip, ClientHeightDip);

    /// <summary>A <paramref name="widthDip"/> x <paramref name="heightDip"/> client area in physical pixels for <paramref name="hwnd"/>'s DPI.</summary>
    public static (int Width, int Height) ClientSizePx(nint hwnd, double widthDip, double heightDip)
    {
        uint dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) dpi = 96;
        return ((int)Math.Round(widthDip * dpi / 96.0), (int)Math.Round(heightDip * dpi / 96.0));
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
