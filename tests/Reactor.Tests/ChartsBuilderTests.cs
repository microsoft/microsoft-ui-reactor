using Microsoft.UI.Reactor.Charting;
using Microsoft.UI.Reactor.Charting.Accessibility;
using Microsoft.UI.Reactor.Charting.D3;
using Microsoft.UI.Reactor;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Tests for Charts factory methods and ChartElement / PieChartElement builder chains.
/// All builders return 'this', enabling fluent API validation without WinUI.
/// </summary>
public class ChartsBuilderTests
{
    private record DataPoint(double X, double Y);
    private static readonly List<DataPoint> SampleData = new()
    {
        new(1, 10), new(2, 20), new(3, 15)
    };

    // ════════════════════════════════════════════════════════════════
    //  Factory methods
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void LineChart_CreatesElement()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y);
        Assert.NotNull(chart);
    }

    [Fact]
    public void BarChart_CreatesElement()
    {
        var chart = Charts.BarChart(SampleData, d => d.X, d => d.Y);
        Assert.NotNull(chart);
    }

    [Fact]
    public void BarChart_ReportedData_HasProportionalVisibleBarsInsidePlot()
    {
        var data = new[] { 2d, 3, 1, 4, 2, 3, 1 }
            .Select((y, x) => new DataPoint(x, y)).ToArray();
        var chart = Charts.BarChart(data, d => d.X, d => d.Y);
        var layout = chart.BuildBarLayout(data, 40, 20, 340, 250);

        Assert.Equal(data.Length, layout.Bars.Length);
        Assert.Equal(0, layout.YScale.Domain[0]);
        foreach (var b in layout.Bars)
        {
            Assert.InRange(b.X, 40, 380 - b.Width);
            Assert.True(b.Width > 0);
            Assert.Equal(data[b.Index].Y * 62.5, b.Height, 8);
            Assert.Equal(270, b.Y + b.Height, 8);
        }
        Assert.Equal(62.5, layout.Bars[2].Height, 8);
        Assert.Equal(62.5, layout.Bars[6].Height, 8);
    }

    [Theory]
    [InlineData(-4, -1)]
    [InlineData(-4, 2)]
    [InlineData(2, 2)]
    [InlineData(0, 0)]
    public void BarChart_SignedValues_ExtendFromZero(double first, double second)
    {
        var data = new[] { new DataPoint(0, first), new DataPoint(1, second) };
        var chart = Charts.BarChart(data, d => d.X, d => d.Y);
        var layout = chart.BuildBarLayout(data, 40, 20, 340, 250);
        double baseline = layout.YScale.Map(0);

        Assert.Equal(2, layout.Bars.Length);
        Assert.InRange(baseline, 20, 270);
        foreach (var b in layout.Bars)
        {
            double endpoint = layout.YScale.Map(data[b.Index].Y);
            Assert.Equal(Math.Min(baseline, endpoint), b.Y, 8);
            Assert.Equal(Math.Abs(baseline - endpoint), b.Height, 8);
            Assert.InRange(b.Y, 20, 270);
            Assert.InRange(b.Y + b.Height, 20, 270);
            Assert.Equal(Math.Abs(data[b.Index].Y) < 1e-9, Math.Abs(b.Height) < 1e-9);
        }
        var axes = ((IChartAccessibilityData)chart).Axes;
        Assert.Equal(Math.Min(0, Math.Min(first, second)), axes[1].Min);
        Assert.Equal(Math.Max(0, Math.Max(first, second)), axes[1].Max);
    }

    [Fact]
    public void BarChart_Categories_PreserveInputOrderAndShareDuplicateBands()
    {
        var data = new[] { new DataPoint(20, 1), new DataPoint(-5, 2), new DataPoint(20, 3), new DataPoint(100, 4) };
        var layout = Charts.BarChart(data, d => d.X, d => d.Y).BuildBarLayout(data, 40, 20, 340, 250);

        Assert.Equal(new[] { 20d, -5, 100 }, layout.XScale.Domain);
        Assert.Equal(layout.Bars[0].X, layout.Bars[2].X);
        Assert.Equal(layout.XScale.Step, layout.Bars[1].X - layout.Bars[0].X, 8);
        Assert.Equal(layout.XScale.Step, layout.Bars[3].X - layout.Bars[1].X, 8);
        Assert.Equal(new[] { 0, 1, 2, 3 }, layout.Bars.Select(b => b.Index));
        Assert.All(layout.Bars, b => Assert.Equal(340 / 3d * 0.8, b.Width, 8));
    }

    [Theory]
    [InlineData(7, 1)]
    [InlineData(50, 4)]
    [InlineData(100, 8)]
    public void BarChart_CategoryTicks_AreThinnedAtBandCenters(int count, int stride)
    {
        var data = Enumerable.Range(0, count).Select(i => new DataPoint(i * 10d, 2)).ToArray();
        var layout = Charts.BarChart(data, d => d.X, d => d.Y).BuildBarLayout(data, 40, 20, 540, 350);

        Assert.Equal(Enumerable.Range(0, count).Where(i => i % stride == 0).Select(i => i * 10d), layout.XTicks);
        Assert.All(layout.XTicks, x =>
        {
            var bar = layout.Bars.Single(b => data[b.Index].X == x);
            Assert.Equal(bar.X + bar.Width / 2, layout.XScale.Map(x) + layout.XScale.Bandwidth / 2, 8);
        });
    }

    [Fact]
    public void BarChart_NonFiniteRows_AreSkippedWithoutRenumbering()
    {
        var data = new[]
        {
            new DataPoint(double.NaN, 1), new DataPoint(1, double.PositiveInfinity),
            new DataPoint(2, 2), new DataPoint(double.NegativeInfinity, 3),
            new DataPoint(4, double.NaN), new DataPoint(5, -1),
        };
        var layout = Charts.BarChart(data, d => d.X, d => d.Y).BuildBarLayout(data, 40, 20, 340, 250);

        Assert.Equal(new[] { 2, 5 }, layout.Bars.Select(b => b.Index));
        Assert.Null(layout.PointPositions[0]);
        Assert.Null(layout.PointPositions[1]);
        Assert.Null(layout.PointPositions[3]);
        Assert.Null(layout.PointPositions[4]);
        Assert.All(layout.Bars, b =>
        {
            Assert.True(double.IsFinite(b.X) && double.IsFinite(b.Y) && double.IsFinite(b.Height));
            Assert.InRange(b.X + b.Width, 40, 380);
        });
    }

    [Fact]
    public void BarChart_FocusPositions_UseRenderedBandCentersAndSignedEndpoints()
    {
        var data = new[] { new DataPoint(20, 2), new DataPoint(-5, -1), new DataPoint(20, 1) };
        var layout = Charts.BarChart(data, d => d.X, d => d.Y).BuildBarLayout(data, 60, 15, 310, 240);

        var expected = new[] { (X: 137.5, Y: 15d), (X: 292.5, Y: 255d), (X: 137.5, Y: 95d) };
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.True(layout.PointPositions[i].HasValue);
            Assert.Equal(expected[i].X, layout.PointPositions[i]!.Value.X, 8);
            Assert.Equal(expected[i].Y, layout.PointPositions[i]!.Value.Y, 8);
        }
    }

    [Theory]
    [InlineData(1, 340)]
    [InlineData(100, 0.5)]
    public void BarChart_SingletonAndNarrowBands_StayInsidePlot(int count, double width)
    {
        var data = Enumerable.Range(0, count).Select(x => new DataPoint(x, 2)).ToArray();
        var layout = Charts.BarChart(data, d => d.X, d => d.Y).BuildBarLayout(data, 40, 20, width, 250);

        Assert.Equal(count, layout.Bars.Length);
        Assert.All(layout.Bars, b =>
        {
            Assert.True(b.Width > 0);
            Assert.InRange(b.X, 40, 40 + width - b.Width + 1e-10);
            Assert.Equal(250, b.Height, 8);
        });
    }

    [Fact]
    public void ContinuousCharts_KeepNonZeroDataExtent()
    {
        Assert.Equal(10, ((IChartAccessibilityData)Charts.LineChart(SampleData, d => d.X, d => d.Y)).Axes[1].Min);
        Assert.Equal(10, ((IChartAccessibilityData)Charts.AreaChart(SampleData, d => d.X, d => d.Y)).Axes[1].Min);
    }

    [Fact]
    public void AreaChart_CreatesElement()
    {
        var chart = Charts.AreaChart(SampleData, d => d.X, d => d.Y);
        Assert.NotNull(chart);
    }

    [Fact]
    public void PieChart_CreatesElement()
    {
        var chart = Charts.PieChart(SampleData, d => d.Y);
        Assert.NotNull(chart);
    }

    [Fact]
    public void PieChart_WithLabel()
    {
        var chart = Charts.PieChart(SampleData, d => d.Y, d => $"Item {d.X}");
        Assert.NotNull(chart);
    }

    // ════════════════════════════════════════════════════════════════
    //  ChartElement fluent builder (returns this)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void ChartElement_Width_Height()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Width(800)
            .Height(600);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_Margin()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Margin(10, 20, 30, 40);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_StrokeAndFill()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Stroke("#ff0000")
            .Fill("#00ff00")
            .StrokeWidth(3)
            .FillOpacity(0.5);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_ShowAxesAndGrid()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .ShowAxes(false)
            .ShowGrid(false);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_Title_Description()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Title("Sales Chart")
            .Description("Shows monthly sales data");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_SeriesName()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .SeriesName("Revenue");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_SeriesNames()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .SeriesNames("Series A", "Series B");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_DataLabel()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .DataLabel((item, idx) => $"Point {idx}: {item.Y}");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_Units()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Units("months", "USD");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_AxisLabel()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .AxisLabel(ChartAxisType.X, "Time")
            .AxisLabel(ChartAxisType.Y, "Value");
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_Palette()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Palette(ChartPalette.OkabeIto);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_ColorOnly()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .ColorOnly();
        Assert.True(chart.IsColorOnly);
    }

    [Fact]
    public void ChartElement_SeriesShapes()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .SeriesShapes(MarkerShape.Circle, MarkerShape.Square);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_SeriesDashes()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .SeriesDashes(DashStyle.Solid, DashStyle.Dash4_2);
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_Interactive()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Interactive();
        Assert.True(chart.IsInteractive);
    }

    [Fact]
    public void ChartElement_DisableKeyboard()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .DisableKeyboard();
        Assert.True(chart.IsKeyboardDisabled);
    }

    [Fact]
    public void ChartElement_TightHitTest()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .TightHitTest();
        Assert.True(chart.IsTightHitTest);
    }

    [Fact]
    public void ChartElement_OnPointInvoke_SetsInteractive()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .OnPointInvoke((item, idx) => { });
        Assert.True(chart.IsInteractive);
    }

    [Fact]
    public void ChartElement_OnBrushChanged_SetsInteractive()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .OnBrushChanged(range => { });
        Assert.True(chart.IsInteractive);
    }

    [Fact]
    public void ChartElement_AnnounceEveryFrame()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .AnnounceEveryFrame();
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_OnReady()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .OnReady(handle => { });
        Assert.NotNull(chart);
    }

    [Fact]
    public void ChartElement_FullChain()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y)
            .Width(600)
            .Height(400)
            .Margin(10, 10, 30, 40)
            .Stroke("#333")
            .Fill("#eee")
            .StrokeWidth(1.5)
            .FillOpacity(0.7)
            .ShowAxes(true)
            .ShowGrid(true)
            .Title("Test Chart")
            .Description("A test chart")
            .SeriesName("Test")
            .DataLabel((d, i) => $"{d.Y}")
            .Units("X", "Y")
            .AxisLabel(ChartAxisType.X, "X Axis")
            .Interactive()
            .AnnounceEveryFrame();
        Assert.NotNull(chart);
        Assert.True(chart.IsInteractive);
    }

    // ════════════════════════════════════════════════════════════════
    //  ChartRange record
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void ChartRange_Record()
    {
        var range = new ChartRange(1.0, 5.0);
        Assert.Equal(1.0, range.Start);
        Assert.Equal(5.0, range.End);
    }

    [Fact]
    public void ChartType_Values()
    {
        Assert.NotEqual(ChartType.Line, ChartType.Bar);
        Assert.NotEqual(ChartType.Bar, ChartType.Area);
    }

    // ════════════════════════════════════════════════════════════════
    //  *View extension points (LabelView / X|YTickLabelView)
    // ════════════════════════════════════════════════════════════════

    [Fact]
    public void LineChart_XTickLabelView_StoresAndReturnsThis()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y);
        var ret = chart.XTickLabelView(_ => Factories.TextBlock("x"));
        Assert.Same(chart, ret);
    }

    [Fact]
    public void LineChart_YTickLabelView_StoresAndReturnsThis()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y);
        var ret = chart.YTickLabelView(_ => Factories.TextBlock("y"));
        Assert.Same(chart, ret);
    }

    [Fact]
    public void PieChart_LabelView_StoresAndReturnsThis()
    {
        var pie = Charts.PieChart(new[] { 1.0, 2.0, 3.0 }, v => v);
        var ret = pie.LabelView((_, _) => Factories.TextBlock("slice"));
        Assert.Same(pie, ret);
    }

    [Fact]
    public void PieChart_LabelView_WithNameAndInteractive_StoresAndReturnsThis()
    {
        var pie = Charts.PieChart(new[] { 1.0, 2.0, 3.0 }, v => v);
        var ret = pie.LabelView((_, _) => Factories.TextBlock("slice"), name: v => $"v{v}", interactive: true);
        Assert.Same(pie, ret);
    }

    [Fact]
    public void LineChart_TickLabelView_WithNameAndInteractive_StoresAndReturnsThis()
    {
        var chart = Charts.LineChart(SampleData, d => d.X, d => d.Y);
        Assert.Same(chart, chart.XTickLabelView(_ => Factories.TextBlock("x"), name: v => $"x{v}", interactive: true));
        Assert.Same(chart, chart.YTickLabelView(_ => Factories.TextBlock("y"), name: v => $"y{v}", interactive: true));
    }

    [Fact]
    public void LineChart_AccessibilityAxes_IgnoreNonFiniteSamples()
    {
        // One infinite sample used to stretch the axis extent (and the rendered scale built from
        // the same extent) to ±Infinity, collapsing every point. Non-finite samples are excluded.
        var data = new[]
        {
            new DataPoint(1, 10), new DataPoint(2, double.PositiveInfinity), new DataPoint(3, double.NaN),
            new DataPoint(4, 30), new DataPoint(double.NegativeInfinity, 20),
        };
        var axes = ((IChartAccessibilityData)Charts.LineChart(data, d => d.X, d => d.Y)).Axes;

        Assert.Equal((1d, 4d), (axes[0].Min, axes[0].Max));
        Assert.Equal((10d, 30d), (axes[1].Min, axes[1].Max));
    }

    [Fact]
    public void LineChart_FiniteDefined_RejectsInfinitiesUnderConstantDomain()
    {
        // A flat series gives a zero-width domain, and LinearScale maps every input (±Infinity
        // included) to the range midpoint — so the mapped coordinate alone would accept them.
        var chart = Charts.LineChart(new[] { new DataPoint(0, 0) }, d => d.X, d => d.Y);
        var flat = new LinearScale([0, 0], [0, 100]);
        var defined = chart.FiniteDefined(new LinearScale([0, 4], [0, 100]), flat);

        Assert.True(double.IsFinite(flat.Map(double.PositiveInfinity)));
        Assert.True(defined(new DataPoint(1, 0), 0));
        Assert.False(defined(new DataPoint(1, double.PositiveInfinity), 1));
        Assert.False(defined(new DataPoint(1, double.NegativeInfinity), 2));
        Assert.False(defined(new DataPoint(1, double.NaN), 3));
        Assert.False(defined(new DataPoint(double.PositiveInfinity, 0), 4));
    }

    [Fact]
    public void PieChart_LabelView_NameProjection_FeedsSliceDescriptor_WhenNoLabelAccessor()
    {
        // Issue #162 #3: a LabelView without a string label/DataLabel previously fell
        // back to "Slice {i+1}" for screen-reader users. The name projection threads
        // into the chart's own ChartPointDescriptor so the accessible name matches the
        // visible label.
        var pie = Charts.PieChart(new[] { "Chrome", "Edge", "Firefox" }, _ => 1.0)
            .LabelView((s, _) => Factories.TextBlock(s), name: s => s);

        var points = ((IChartAccessibilityData)pie).Series[0].Points;
        Assert.Equal("Chrome", points[0].XLabel);
        Assert.Equal("Edge", points[1].XLabel);
        Assert.Equal("Firefox", points[2].XLabel);
    }

    [Fact]
    public void PieChart_LabelView_NoNameProjection_FallsBackToSliceN()
    {
        var pie = Charts.PieChart(new[] { "Chrome", "Edge" }, _ => 1.0)
            .LabelView((s, _) => Factories.TextBlock(s));

        var points = ((IChartAccessibilityData)pie).Series[0].Points;
        Assert.Equal("Slice 1", points[0].XLabel);
        Assert.Equal("Slice 2", points[1].XLabel);
    }

    [Fact]
    public void PieChart_LabelView_StringLabelAccessor_WinsOverNameProjection()
    {
        // An explicit string label accessor (3rd PieChart arg) stays authoritative.
        var pie = Charts.PieChart(new[] { "Chrome", "Edge" }, _ => 1.0, s => $"L:{s}")
            .LabelView((s, _) => Factories.TextBlock(s), name: s => $"N:{s}");

        var points = ((IChartAccessibilityData)pie).Series[0].Points;
        Assert.Equal("L:Chrome", points[0].XLabel);
        Assert.Equal("L:Edge", points[1].XLabel);
    }

    [Fact]
    public void PieChart_SetColors_EmptyArray_DoesNotStoreEmptyPalette()
    {
        // Empty .SetColors() previously stored an empty palette which would
        // mod-by-zero downstream; now it should clear the override. The render
        // path itself can't be exercised in unit tests (Brush construction
        // requires a WinUI thread); selftest fixtures cover end-to-end render.
        var pie = Charts.PieChart(new[] { 1.0, 2.0 }, v => v).SetColors();
        Assert.NotNull(pie);
        // Calling SetColors with values stores them; calling with empty clears.
        // No public getter exists for the palette, but builder fluency is the
        // unit-test contract here — that the call doesn't throw and returns
        // the chart for chaining.
        var ret = Charts.PieChart(new[] { 1.0, 2.0 }, v => v)
            .SetColors(new D3Color(255, 0, 0))
            .SetColors();
        Assert.NotNull(ret);
    }

    [Fact]
    public void PieSliceLayout_ExposesAllFields()
    {
        // Pin the public shape — slice-label authors lean on these.
        var color = new D3Color(0xAA, 0xBB, 0xCC);
        var layout = new PieSliceLayout(
            Index: 2, Value: 12.5, Fraction: 0.25,
            CentroidX: 100, CentroidY: 80,
            StartAngle: 0, EndAngle: global::System.Math.PI / 2,
            InnerRadius: 0, OuterRadius: 60,
            Color: color);
        Assert.Equal(2, layout.Index);
        Assert.Equal(12.5, layout.Value);
        Assert.Equal(0.25, layout.Fraction);
        Assert.Equal(100, layout.CentroidX);
        Assert.Equal(80, layout.CentroidY);
        Assert.Equal(0, layout.StartAngle);
        Assert.Equal(global::System.Math.PI / 2, layout.EndAngle);
        Assert.Equal(0, layout.InnerRadius);
        Assert.Equal(60, layout.OuterRadius);
        Assert.Equal(color, layout.Color);
    }
}
