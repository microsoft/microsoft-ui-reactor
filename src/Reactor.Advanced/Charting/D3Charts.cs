using Microsoft.UI.Reactor.Charting.D3;
// Declarative D3 drawing primitives for Reactor's virtual tree.
// Replaces imperative G.AddRect/AddLine/AddEllipse/AddText/MakePath patterns
// with composable Reactor Elements that work with the reconciler.
//
// Usage: using static Microsoft.UI.Reactor.Charting.D3Charts;

using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
// Spec 048 §7 — direct `Reg<>` touch alias for chart hot-path factories
// that build element records by hand (avoids the extra clone-via-`with`
// that routing through Factories.Line()/Path2D() would incur).
using V1 = Microsoft.UI.Reactor.Core.V1Protocol;
using Desc = Microsoft.UI.Reactor.Core.V1Protocol.Descriptor.Descriptors;
using WinShapes = Microsoft.UI.Xaml.Shapes;

namespace Microsoft.UI.Reactor.Charting;

/// <summary>
/// Static factory methods for declarative D3 chart drawing.
/// Import with: using static Microsoft.UI.Reactor.Charting.D3Charts;
/// </summary>
public static class D3Charts
{
    // Cctor — runs the first time anything in this class is touched. Tells
    // the active host to lazy-init forced-colors / reduced-motion watchers
    // and push their values into our thread-statics, before chart code
    // reads them. See Hosting.ChartingActivation for details.
    static D3Charts()
    {
        ChartingRuntime.Activate();
    }

    // ── Color helpers ───────────────────────────────────────────────────

    public static readonly IReadOnlyList<D3Color> Palette = D3Color.Category10;

    public static SolidColorBrush Brush(string color)
    {
        var c = D3Color.Parse(color);
        return new SolidColorBrush(global::Windows.UI.Color.FromArgb((byte)(c.Opacity * 255), c.R, c.G, c.B));
    }

    public static SolidColorBrush Brush(D3Color c)
        => new(global::Windows.UI.Color.FromArgb((byte)(c.Opacity * 255), c.R, c.G, c.B));

    public static SolidColorBrush Brush(D3Color c, double opacity)
        => new(global::Windows.UI.Color.FromArgb((byte)(opacity * 255), c.R, c.G, c.B));

    public static SolidColorBrush Brush(string color, double opacity)
        => Brush(D3Color.Parse(color), opacity);

    public static SolidColorBrush Gray(byte v, byte alpha = 255)
        => new(global::Windows.UI.Color.FromArgb(alpha, v, v, v));

    // ── Theme-aware chart chrome brushes ──────────────────────────────
    //
    // Charts draw axes, gridlines, labels and titles that need enough contrast
    // on both light and dark surfaces. Host applications set IsDarkTheme once
    // per render (e.g. from the app's light/dark toggle) and all chart helpers
    // — and any user code using ChartForeground/ChartAxis/etc. — pick the right
    // brush automatically.

    [ThreadStatic] private static bool _isDarkTheme;

    public static bool IsDarkTheme
    {
        get => _isDarkTheme;
        set => _isDarkTheme = value;
    }

    // ── Forced-colors (high-contrast) mode ───────────────────────────
    //
    // When the system is in High Contrast / forced-colors mode, charts must
    // use system colors rather than their normal palette. The host sets this
    // flag alongside IsDarkTheme so all chart helpers automatically adapt.
    //
    // NOTE: IsForcedColors and IsReducedMotion are [ThreadStatic] — consistent
    // with the existing IsDarkTheme pattern. All chart rendering must occur on
    // the thread that called DoRender(). If chart callbacks dispatch to thread
    // pool threads, those threads will see default (false) values.

    [ThreadStatic] private static bool _isForcedColors;

    /// <summary>
    /// When true, chart brushes use system high-contrast colors instead of
    /// the normal palette. Set automatically by the host when
    /// <c>AccessibilitySettings.HighContrast</c> is active.
    /// </summary>
    public static bool IsForcedColors
    {
        get => _isForcedColors;
        set => _isForcedColors = value;
    }

    [ThreadStatic] private static bool _isReducedMotion;

    /// <summary>
    /// When true, chart entrance/exit animations snap to final state, pan inertia
    /// is disabled, and force-graph simulation terminates immediately. Set
    /// automatically by the host from <c>UISettings.AnimationsEnabled</c>.
    /// </summary>
    public static bool IsReducedMotion
    {
        get => _isReducedMotion;
        set => _isReducedMotion = value;
    }

    // ── System high-contrast color mapping ───────────────────────────

    [ThreadStatic] private static ForcedColorsTheme? _forcedColorsTheme;

    /// <summary>
    /// System high-contrast colors queried from <c>UISettings.GetColorValue</c>.
    /// Set automatically by the host each render cycle. When null, falls back to
    /// safe defaults (white foreground, black background).
    /// </summary>
    public static ForcedColorsTheme? ForcedColors
    {
        get => _forcedColorsTheme;
        set => _forcedColorsTheme = value;
    }

    /// <summary>
    /// Returns the brush for a chart series. In forced-colors mode, returns
    /// system high-contrast colors; otherwise returns the normal palette color.
    /// </summary>
    public static SolidColorBrush ChartSeries(int seriesIndex)
    {
        if (_isForcedColors)
        {
            var fc = _forcedColorsTheme ?? ForcedColorsTheme.Default;
            var color = fc.SeriesColors[((seriesIndex % fc.SeriesColors.Length) + fc.SeriesColors.Length) % fc.SeriesColors.Length];
            return new SolidColorBrush(color);
        }
        return Brush(Palette[seriesIndex % Palette.Count]);
    }

    /// <summary>
    /// Returns the dash pattern for a chart series from the default cycle.
    /// </summary>
    public static Accessibility.DashStyle ChartSeriesDash(int seriesIndex) =>
        Accessibility.ChartPalette.DefaultDashCycle[
            ((seriesIndex % Accessibility.ChartPalette.DefaultDashCycle.Length) + Accessibility.ChartPalette.DefaultDashCycle.Length)
            % Accessibility.ChartPalette.DefaultDashCycle.Length];

    /// <summary>
    /// Returns the marker shape for a chart series from the default cycle.
    /// </summary>
    public static Accessibility.MarkerShape ChartSeriesMarker(int seriesIndex) =>
        Accessibility.ChartPalette.DefaultMarkerCycle[
            ((seriesIndex % Accessibility.ChartPalette.DefaultMarkerCycle.Length) + Accessibility.ChartPalette.DefaultMarkerCycle.Length)
            % Accessibility.ChartPalette.DefaultMarkerCycle.Length];

    /// <summary>Primary text on a chart surface — titles, strong labels.</summary>
    public static SolidColorBrush ChartForeground =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).Foreground)
        : _isDarkTheme ? Gray(235) : Gray(40);

    /// <summary>Secondary text — tick labels, subtle annotations, legend labels.</summary>
    public static SolidColorBrush ChartMutedForeground =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).Foreground)
        : _isDarkTheme ? Gray(190) : Gray(90);

    /// <summary>Axis lines + their tick labels.</summary>
    public static SolidColorBrush ChartAxis =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).Foreground)
        : _isDarkTheme ? Gray(190, 200) : Gray(100, 180);

    /// <summary>Subtle horizontal/vertical gridlines behind the plot.</summary>
    public static SolidColorBrush ChartGrid =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).Foreground)
        : _isDarkTheme ? Gray(200, 50) : Gray(128, 50);

    /// <summary>Solid fill matching the chart's surrounding card — use for gap strokes between colored slices (pie / sunburst / icicle).</summary>
    public static SolidColorBrush ChartSurface =>
        _isDarkTheme ? Gray(32) : Gray(255);

    /// <summary>Translucent surface — for layered ridge fills or separators that blend with the card.</summary>
    public static SolidColorBrush ChartSurfaceAlpha(byte alpha) =>
        _isDarkTheme ? Gray(32, alpha) : Gray(255, alpha);

    /// <summary>Slightly elevated neutral surface — non-leaf tree fills, alternating rows.</summary>
    public static SolidColorBrush ChartSubtleFill =>
        _isDarkTheme ? Gray(60) : Gray(225);

    /// <summary>Subtle neutral stroke — baselines, separators, non-accented borders.</summary>
    public static SolidColorBrush ChartSubtleStroke =>
        _isDarkTheme ? Gray(90) : Gray(185);

    /// <summary>Selection highlight brush — Highlight in forced-colors, blue otherwise.</summary>
    public static SolidColorBrush ChartSelection =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).Highlight)
        : Brush("#4285f4");

    /// <summary>Selection text — HighlightText in forced-colors, white otherwise.</summary>
    public static SolidColorBrush ChartSelectionText =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).HighlightText)
        : new SolidColorBrush(Microsoft.UI.Colors.White);

    /// <summary>Disabled element brush — GrayText in forced-colors, gray otherwise.</summary>
    public static SolidColorBrush ChartDisabled =>
        _isForcedColors ? new SolidColorBrush((_forcedColorsTheme ?? ForcedColorsTheme.Default).GrayText)
        : Gray(160);

    public static string Fmt(double v) =>
        Math.Abs(v) >= 1e6 ? (v / 1e6).ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture) + "M" :
        Math.Abs(v) >= 1e3 ? (v / 1e3).ToString("0.#", global::System.Globalization.CultureInfo.InvariantCulture) + "k" :
        v == Math.Floor(v) ? v.ToString("F0", global::System.Globalization.CultureInfo.InvariantCulture) : v.ToString("G4", global::System.Globalization.CultureInfo.InvariantCulture);

    // ── Canvas ──────────────────────────────────────────────────────────

    /// <summary>Creates a Canvas element with the given dimensions and children.</summary>
    public static CanvasElement D3Canvas(double width, double height, params Element?[] children) =>
        Canvas(children) with
        {
            Width = width,
            Height = height,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
        };

    // ── Primitive shapes ────────────────────────────────────────────────

    /// <summary>Creates a positioned rectangle on a Canvas.</summary>
    public static RectangleElement D3Rect(double x, double y, double width, double height) =>
        Rectangle()
            .Size(Math.Max(0, width), Math.Max(0, height))
            .Canvas(x, y);

    /// <summary>Creates a circle (ellipse) positioned at center (cx, cy) with radius r.</summary>
    public static EllipseElement D3Circle(double cx, double cy, double r) =>
        Ellipse()
            .Size(r * 2, r * 2)
            .Canvas(cx - r, cy - r);

    /// <summary>Creates a line between two points.</summary>
    public static LineElement D3Line(double x1, double y1, double x2, double y2)
    {
        // LineElement is descriptor-generated (spec 058 §15 / P5.4): the Pattern-A
        // static cctor self-registers on this `new`, so no explicit Reg<> touch is
        // needed (constructing the record fires registration).
        return new() { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 };
    }

    /// <summary>Creates a path from SVG path data string.  Accepts null pathData gracefully (renders nothing).</summary>
    public static PathElement D3Path(string? pathData, Brush? stroke = null, Brush? fill = null, double strokeWidth = 1.5)
    {
        return new()
        {
            PathDataString = pathData,
            Stroke = stroke,
            Fill = fill,
            StrokeThickness = strokeWidth,
        };
    }

    /// <summary>Creates a path from SVG path data with a translate transform.  Accepts null pathData gracefully (renders nothing).</summary>
    public static PathElement D3PathTranslated(string? pathData, double translateX, double translateY, Brush? stroke = null, Brush? fill = null, double strokeWidth = 1.5)
    {
        return new()
        {
            PathDataString = pathData,
            Stroke = stroke,
            Fill = fill,
            StrokeThickness = strokeWidth,
            RenderTransform = new TranslateTransform { X = translateX, Y = translateY },
        };
    }

    // ── Text ────────────────────────────────────────────────────────────

    /// <summary>Creates a positioned text label on a Canvas.</summary>
    public static TextBlockElement Text(double x, double y, string text, double fontSize = 10, Brush? foreground = null) =>
        TextBlock(text)
            .FontSize(fontSize)
            .Foreground(foreground ?? ChartMutedForeground)
            .Canvas(x, y);

    /// <summary>Creates a positioned text label with right alignment and explicit width (for Y axis labels).</summary>
    public static TextBlockElement TextRight(double x, double y, string text, double width, double fontSize = 10, Brush? foreground = null) =>
        TextBlock(text)
            .FontSize(fontSize)
            .Foreground(foreground ?? ChartMutedForeground)
            .Width(width)
            .TextAlignment(TextAlignment.Right)
            .Canvas(x, y);

    /// <summary>Creates a positioned text label with center alignment and explicit width.</summary>
    public static TextBlockElement TextCenter(double x, double y, string text, double width, double fontSize = 10, Brush? foreground = null) =>
        TextBlock(text)
            .FontSize(fontSize)
            .Foreground(foreground ?? ChartMutedForeground)
            .Width(width)
            .TextAlignment(TextAlignment.Center)
            .Canvas(x, y);

    // ── Generator helpers (functional one-shot wrappers) ──────────────

    /// <summary>Creates a line path element directly from data, collapsing LineGenerator + Generate + D3Path into one expression.</summary>
    public static PathElement D3LinePath<T>(IReadOnlyList<T> data, Func<T, double> x, Func<T, double> y,
        Brush? stroke = null, double strokeWidth = 1.5,
        CurveFactory? curve = null, Func<T, int, bool>? defined = null)
    {
        var gen = LineGenerator.Create(x, y);
        if (curve != null) gen.SetCurve(curve);
        if (defined != null) gen.SetDefined(defined);
        return D3Path(gen.Generate(data), stroke: stroke, strokeWidth: strokeWidth);
    }

    /// <summary>Creates an area path element directly from data, collapsing AreaGenerator + Generate + D3Path into one expression.</summary>
    public static PathElement D3AreaPath<T>(IReadOnlyList<T> data, Func<T, double> x, Func<T, double> y0, Func<T, double> y1,
        Brush? fill = null, Brush? stroke = null, double strokeWidth = 1.5)
    {
        var gen = AreaGenerator.Create(x, y0, y1);
        return D3Path(gen.Generate(data), stroke: stroke, fill: fill, strokeWidth: strokeWidth);
    }

    /// <summary>Creates an arc sector path element at (cx, cy), collapsing ArcGenerator + Generate + D3PathTranslated into one expression.</summary>
    public static PathElement D3ArcPath(double startAngle, double endAngle, double cx, double cy,
        double innerRadius = 0, double outerRadius = 100,
        double padAngle = 0, Brush? fill = null, Brush? stroke = null, double strokeWidth = 1.5)
    {
        var pathData = new ArcGenerator()
            .SetInnerRadius(innerRadius)
            .SetOuterRadius(outerRadius)
            .Generate(startAngle, endAngle, padAngle);
        return D3PathTranslated(pathData, cx, cy, stroke: stroke, fill: fill, strokeWidth: strokeWidth);
    }

    /// <summary>Creates pie/donut slice elements directly from data, collapsing PieGenerator + ArcGenerator + iteration into one expression.</summary>
    /// <param name="data">Source data items, one per slice.</param>
    /// <param name="value">Selector returning the magnitude for each item.</param>
    /// <param name="cx">Center X coordinate (slices are translated into place).</param>
    /// <param name="cy">Center Y coordinate.</param>
    /// <param name="outerRadius">Outer radius of the pie/donut.</param>
    /// <param name="innerRadius">Inner radius — non-zero produces a donut.</param>
    /// <param name="padAngle">Angular padding between slices, in radians.</param>
    /// <param name="sort">When true, slices are sorted by descending value.</param>
    /// <param name="stroke">Optional stroke brush for slice borders.</param>
    /// <param name="strokeWidth">Stroke thickness.</param>
    /// <param name="palette">
    /// Optional color palette. When null or empty, falls back to <see cref="Palette"/>
    /// (D3 Category10). Callers that want slice colors to match an external label
    /// computation should pass the same palette here that they use for those labels.
    /// </param>
    public static Element[] D3Pie<T>(IReadOnlyList<T> data, Func<T, double> value, double cx, double cy,
        double outerRadius = 150, double innerRadius = 0,
        double padAngle = 0, bool sort = true,
        Brush? stroke = null, double strokeWidth = 1.5,
        IReadOnlyList<D3Color>? palette = null)
    {
        var arcs = PieGenerator.Generate(data, value, sort, padAngle);
        var arc = new ArcGenerator().SetOuterRadius(outerRadius).SetInnerRadius(innerRadius);
        var resolved = palette is { Count: > 0 } p ? p : Palette;
        return arcs.Select((a, i) =>
            (Element)D3PathTranslated(arc.Generate(a), cx, cy,
                fill: Brush(resolved[i % resolved.Count]),
                stroke: stroke,
                strokeWidth: strokeWidth)
        ).ToArray();
    }

    // ── Composite chart helpers ─────────────────────────────────────────

    /// <summary>Creates a vertical bezier tree link path between two points (parent to child).</summary>
    public static PathElement D3Link(double x1, double y1, double x2, double y2, Brush? stroke = null, double strokeWidth = 1.5)
    {
        double my = (y1 + y2) / 2;
        var pb = new PathBuilder(3);
        pb.MoveTo(x1, y1);
        pb.BezierCurveTo(x1, my, x2, my, x2, y2);
        return D3Path(pb.ToString(), stroke, null, strokeWidth);
    }

    /// <summary>Creates a legend as rect+text pairs laid out vertically.</summary>
    public static Element[] D3Legend(double x, double y, IEnumerable<(string label, SolidColorBrush color)> items, double fontSize = 11)
    {
        return items.SelectMany((item, i) => new Element[]
        {
            D3Rect(x, y + i * 22, 14, 14) with { Fill = item.color, RadiusX = 2, RadiusY = 2 },
            Text(x + 20, y + i * 22, item.label, fontSize, ChartMutedForeground),
        }).ToArray();
    }


    /// <summary>Creates X and Y axis lines with tick labels as a flat array of Elements.</summary>
    /// <param name="xs">Scale that maps domain values to X-axis pixel positions.</param>
    /// <param name="ys">Scale that maps domain values to Y-axis pixel positions.</param>
    /// <param name="left">X coordinate of the plot area's left edge.</param>
    /// <param name="top">Y coordinate of the plot area's top edge.</param>
    /// <param name="width">Plot area width.</param>
    /// <param name="height">Plot area height.</param>
    /// <param name="xTicks">Approximate number of ticks to generate on the X axis.</param>
    /// <param name="yTicks">Approximate number of ticks to generate on the Y axis.</param>
    /// <param name="xTickLabel">
    /// Optional custom renderer for X-axis tick labels. Receives the tick value and returns
    /// any <see cref="Element"/>; the chart anchors it horizontally centered on the tick mark.
    /// When null, a built-in numeric <c>TextBlock</c> is rendered.
    /// </param>
    /// <param name="yTickLabel">
    /// Optional custom renderer for Y-axis tick labels. The returned element is right-anchored
    /// to the axis edge and vertically centered on the tick. When null, a built-in numeric
    /// <c>TextBlock</c> is rendered.
    /// </param>
    /// <param name="xTickName">
    /// Optional accessible-name projection applied as the X tick element's <c>AutomationName</c>.
    /// Only observable when <paramref name="xTickInteractive"/> is true.
    /// </param>
    /// <param name="yTickName">As <paramref name="xTickName"/>, for the Y axis.</param>
    /// <param name="xTickInteractive">
    /// When true, the custom X tick element keeps its peers/focus — caller owns a11y (issue #162).
    /// When false (default), the whole realized subtree is forced to <c>AccessibilityView.Raw</c>
    /// and removed from the keyboard tab order.
    /// </param>
    /// <param name="yTickInteractive">As <paramref name="xTickInteractive"/>, for the Y axis.</param>
    public static Element[] D3Axes(LinearScale xs, LinearScale ys,
        double left, double top, double width, double height, int xTicks = 6, int yTicks = 5,
        Func<double, Element>? xTickLabel = null,
        Func<double, Element>? yTickLabel = null,
        Func<double, string>? xTickName = null,
        Func<double, string>? yTickName = null,
        bool xTickInteractive = false,
        bool yTickInteractive = false)
        => D3AxesCore(xs.Ticks(xTicks), xs.Map, ys, left, top, width, height, yTicks,
            xTickLabel, yTickLabel, xTickName, yTickName, xTickInteractive, yTickInteractive);

    internal static Element[] D3AxesCore(IEnumerable<double> xValues, Func<double, double> xPosition,
        LinearScale ys, double left, double top, double width, double height, int yTicks = 5,
        Func<double, Element>? xTickLabel = null,
        Func<double, Element>? yTickLabel = null,
        Func<double, string>? xTickName = null,
        Func<double, string>? yTickName = null,
        bool xTickInteractive = false,
        bool yTickInteractive = false,
        bool centerXLabels = false)
    {
        var ab = ChartAxis;
        double bot = top + height;
        var elements = new List<Element>
        {
            (D3Line(left, bot, left + width, bot) with { Stroke = ab, StrokeThickness = 1 })
                .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw),
            (D3Line(left, top, left, bot) with { Stroke = ab, StrokeThickness = 1 })
                .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw),
        };

        int xi = 0;
        foreach (var t in xValues)
        {
            if (xTickLabel is null)
            {
                var label = Text(xPosition(t) - 12, bot + 4, Fmt(t), 10, ab);
                if (centerXLabels)
                    label = label.Canvas(xPosition(t), bot + 4, anchorX: 0.5, anchorY: 0);
                elements.Add(label
                    .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw));
            }
            else
            {
                var el = xTickLabel(t).Canvas(xPosition(t), bot + 4, anchorX: 0.5, anchorY: 0);
                if (xTickName is not null)
                    el = el.AutomationName(xTickName(t));
                // Issue #162: key by the interactive flag so toggling it forces a remount
                // (the hide is a mount-time side effect; in-place update can't undo it).
                el = el.WithKey($"__xtick{xi}_{(xTickInteractive ? 1 : 0)}");
                elements.Add(xTickInteractive
                    ? el
                    : el
                        // Default: hide the whole realized subtree from UIA + focus.
                        // OnUpdateAdd re-asserts on in-place update (M1); OnUnmountAdd
                        // clears the deferred-hide sentinel to keep pool reuse clean (L1).
                        .OnMountAdd(Accessibility.ChartLabelA11y.HideSubtreeOnMount)
                        .OnUpdateAdd(Accessibility.ChartLabelA11y.HideSubtreeOnUpdate)
                        .OnUnmountAdd(Accessibility.ChartLabelA11y.ClearPendingHide)
                        .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw));
            }
            xi++;
        }

        int yi = 0;
        foreach (var t in ys.Ticks(yTicks))
        {
            if (yTickLabel is null)
            {
                elements.Add(TextRight(0, ys.Map(t) - 7, Fmt(t), left - 6, 10, ab)
                    .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw));
            }
            else
            {
                var el = yTickLabel(t).Canvas(left - 6, ys.Map(t), anchorX: 1.0, anchorY: 0.5);
                if (yTickName is not null)
                    el = el.AutomationName(yTickName(t));
                // Issue #162: key by the interactive flag so toggling it forces a remount.
                el = el.WithKey($"__ytick{yi}_{(yTickInteractive ? 1 : 0)}");
                elements.Add(yTickInteractive
                    ? el
                    : el
                        // Default: hide the whole realized subtree from UIA + focus.
                        // OnUpdateAdd re-asserts on in-place update (M1); OnUnmountAdd
                        // clears the deferred-hide sentinel to keep pool reuse clean (L1).
                        .OnMountAdd(Accessibility.ChartLabelA11y.HideSubtreeOnMount)
                        .OnUpdateAdd(Accessibility.ChartLabelA11y.HideSubtreeOnUpdate)
                        .OnUnmountAdd(Accessibility.ChartLabelA11y.ClearPendingHide)
                        .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw));
            }
            yi++;
        }

        return elements.ToArray();
    }

    /// <summary>Creates horizontal grid lines as a flat array of Elements. Auto-set to AccessibilityView.Raw.</summary>
    public static Element[] D3Grid(LinearScale ys, double left, double width, int ticks = 5)
    {
        var gb = ChartGrid;
        return ys.Ticks(ticks)
            .Select(t => (Element)(D3Line(left, ys.Map(t), left + width, ys.Map(t)) with { Stroke = gb, StrokeThickness = 1 })
                .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw))
            .ToArray();
    }
}

/// <summary>
/// Holds the actual system high-contrast colors queried from
/// <see cref="global::Windows.UI.ViewManagement.UISettings.GetColorValue"/>.
/// The host populates this each render cycle so chart brushes adapt to the
/// user's chosen high-contrast theme (including custom themes).
/// </summary>
public sealed class ForcedColorsTheme
{
    /// <summary>System foreground (CanvasText / WindowText).</summary>
    public global::Windows.UI.Color Foreground { get; init; }

    /// <summary>System background (Canvas / Window).</summary>
    public global::Windows.UI.Color Background { get; init; }

    /// <summary>System highlight / accent.</summary>
    public global::Windows.UI.Color Highlight { get; init; }

    /// <summary>Text on highlighted background.</summary>
    public global::Windows.UI.Color HighlightText { get; init; }

    /// <summary>Disabled / secondary text (GrayText).</summary>
    public global::Windows.UI.Color GrayText { get; init; }

    /// <summary>Hyperlink text color.</summary>
    public global::Windows.UI.Color Hotlight { get; init; }

    /// <summary>
    /// Distinct colors for chart series, derived from system HC colors.
    /// Cycles through Foreground, Highlight, Hotlight, GrayText.
    /// </summary>
    public global::Windows.UI.Color[] SeriesColors { get; init; } = [];

    /// <summary>
    /// Safe fallback when system colors cannot be queried (headless / unit tests).
    /// Uses standard HC Black theme colors.
    /// </summary>
    public static readonly ForcedColorsTheme Default = new()
    {
        Foreground = global::Windows.UI.Color.FromArgb(255, 255, 255, 255),
        Background = global::Windows.UI.Color.FromArgb(255, 0, 0, 0),
        Highlight = global::Windows.UI.Color.FromArgb(255, 0, 255, 255),
        HighlightText = global::Windows.UI.Color.FromArgb(255, 0, 0, 0),
        GrayText = global::Windows.UI.Color.FromArgb(255, 128, 128, 128),
        Hotlight = global::Windows.UI.Color.FromArgb(255, 255, 255, 0),
        // Series colors maximize visual distinction on black HC backgrounds.
        // Green (not GrayText gray) is used for series[3] for better contrast.
        SeriesColors =
        [
            global::Windows.UI.Color.FromArgb(255, 255, 255, 255), // White (Foreground)
            global::Windows.UI.Color.FromArgb(255, 0, 255, 255),   // Cyan (Highlight)
            global::Windows.UI.Color.FromArgb(255, 255, 255, 0),   // Yellow (Hotlight)
            global::Windows.UI.Color.FromArgb(255, 0, 128, 0),     // Green (distinct from gray)
        ],
    };

    /// <summary>
    /// Queries the current system high-contrast colors from <see cref="global::Windows.UI.ViewManagement.UISettings"/>.
    /// Returns <see cref="Default"/> if the query fails (headless environment).
    /// </summary>
    public static ForcedColorsTheme FromSystem()
    {
        try
        {
            var s = new global::Windows.UI.ViewManagement.UISettings();
            var fg = s.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Foreground);
            var bg = s.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Background);
            var accent = s.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.Accent);
            var accentDark = s.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.AccentDark1);
            var accentLight = s.GetColorValue(global::Windows.UI.ViewManagement.UIColorType.AccentLight1);
            // Complement is not always available; fall back to GrayText-like dim foreground
            var grayText = global::Windows.UI.Color.FromArgb(255,
                (byte)(fg.R / 2 + bg.R / 2),
                (byte)(fg.G / 2 + bg.G / 2),
                (byte)(fg.B / 2 + bg.B / 2));

            return new ForcedColorsTheme
            {
                Foreground = fg,
                Background = bg,
                Highlight = accent,
                HighlightText = bg, // text on accent is typically background color
                GrayText = grayText,
                Hotlight = accentLight,
                SeriesColors = [fg, accent, accentLight, grayText],
            };
        }
        catch
        {
            return Default;
        }
    }
}
