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

    /// <summary>
    /// Where a context-menu request happened. The shell fills in the position in practice but does not
    /// document it, so <paramref name="reported"/> only counts near the icon. Ten icon widths, because
    /// <paramref name="icon"/> can be the overflow button while the icon is in the panel above it.
    /// Null when the icon's own position is unknown.
    /// </summary>
    internal static TrayIconComInterop.POINT? ContextMenuAnchor(TrayIconComInterop.POINT reported, RectInt32? icon)
    {
        if (icon is not { } rect) return null;
        int reach = 10 * rect.Width;
        bool near = reported is not { x: 0, y: 0 } // unset, which can be near an icon on another monitor
            && reported.x >= rect.X - reach && reported.x <= rect.X + rect.Width + reach
            && reported.y >= rect.Y - reach && reported.y <= rect.Y + rect.Height + reach;
        return near ? reported
            : new TrayIconComInterop.POINT { x = rect.X + rect.Width / 2, y = rect.Y + rect.Height / 2 };
    }

    /// <summary>The work area of the monitor nearest to <paramref name="point"/>, in screen coordinates like the point.</summary>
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
