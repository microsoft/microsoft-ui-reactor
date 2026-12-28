using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace Microsoft.UI.Reactor.Hosting.Shell;

/// <summary>
/// Cursor and work-area placement shared by the two tray surfaces,
/// <see cref="TrayFlyoutHostWindow"/> and <see cref="TrayMenuHostWindow"/>. (spec 036 §11.4)
/// </summary>
internal static class TrayPlacement
{
    /// <summary>
    /// <paramref name="at"/>, or the cursor position when there is none. False when the cursor position
    /// is not available either.
    /// </summary>
    internal static bool TryResolve(TrayIconComInterop.POINT? at, out TrayIconComInterop.POINT point)
    {
        if (at is not { } known) return TrayIconComInterop.GetCursorPos(out point);
        point = known;
        return true;
    }

    /// <summary>The work area of the monitor nearest to <paramref name="point"/>, in physical pixels.</summary>
    internal static RectInt32 WorkAreaAt(TrayIconComInterop.POINT point) =>
        DisplayArea.GetFromPoint(new PointInt32(point.x, point.y), DisplayAreaFallback.Nearest)?.WorkArea
            ?? DisplayArea.Primary?.WorkArea
            ?? new RectInt32(0, 0, 1920, 1080);

    /// <summary>
    /// A <paramref name="width"/> × <paramref name="height"/> rectangle at <paramref name="point"/>,
    /// moved as far as needed to stay inside <paramref name="work"/>. The top-left corner wins when
    /// the rectangle is larger than the work area.
    /// </summary>
    internal static RectInt32 ClampToWorkArea(TrayIconComInterop.POINT point, int width, int height, RectInt32 work)
    {
        int x = Math.Max(work.X, Math.Min(point.x, work.X + work.Width - width));
        int y = Math.Max(work.Y, Math.Min(point.y, work.Y + work.Height - height));
        return new RectInt32(x, y, width, height);
    }
}
