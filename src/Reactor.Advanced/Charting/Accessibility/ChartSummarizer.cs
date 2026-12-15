using K = Microsoft.UI.Reactor.Localization.ReactorStringKeys;
using S = Microsoft.UI.Reactor.Localization.ReactorStrings;

namespace Microsoft.UI.Reactor.Charting.Accessibility;

/// <summary>
/// Auto-generates accessible summaries of chart data for screen readers.
/// Wired to <c>AutomationProperties.FullDescription</c> via the chart automation peer.
/// </summary>
internal static class ChartSummarizer
{
    /// <summary>
    /// Generates a structured summary of the chart's data.
    /// </summary>
    internal static ChartSummary Summarize(IChartAccessibilityData data, string? chartType = null)
    {
        var overview = GenerateOverview(data, chartType);
        var axisRanges = GenerateAxisRanges(data);
        var seriesStats = data.Series.Select(ComputeSeriesStats).ToArray();
        var outliers = data.Series.SelectMany((s, si) => DetectOutliers(s, si)).ToArray();

        return new ChartSummary(
            Overview: overview,
            AxisRanges: axisRanges,
            SeriesStats: seriesStats,
            Outliers: outliers);
    }

    /// <summary>
    /// Formats the full summary as a single string suitable for FullDescription.
    /// </summary>
    internal static string FormatSummary(ChartSummary summary)
    {
        var parts = new List<string> { summary.Overview };

        if (!string.IsNullOrEmpty(summary.AxisRanges))
            parts.Add(summary.AxisRanges);

        foreach (var stats in summary.SeriesStats)
        {
            var min = ("min", FormatValue(stats.Min));
            var max = ("max", FormatValue(stats.Max));
            parts.Add(stats.TrendVerdict switch
            {
                null => S.Format(K.ChartSummarySeriesStats, ("series", stats.SeriesName), min, max),
                var verdict => S.Format(K.ChartSummarySeriesStatsWithTrend, ("series", stats.SeriesName), min, max,
                    ("trend", TrendText(verdict))),
            });
        }

        if (summary.Outliers.Length > 0)
        {
            var outlierDesc = string.Join("; ", summary.Outliers.Select(o =>
                S.Format(K.ChartSummaryOutlier, ("series", o.SeriesName),
                    ("index", (o.PointIndex + 1).ToString()), ("value", FormatValue(o.Value)))));
            parts.Add(S.Format(K.ChartSummaryOutliers, ("outliers", outlierDesc)));
        }

        return string.Join(" ", parts);
    }

    // ── Overview ─────────────────────────────────────────────────────

    private static string GenerateOverview(IChartAccessibilityData data, string? chartType)
    {
        var type = chartType ?? S.Get(K.ChartTypeChart);
        var seriesCount = data.Series.Count;
        if (seriesCount == 0)
            return S.Format(K.ChartSummaryEmpty, ("chartType", type), ("chartTypeLower", type.ToLowerInvariant()));

        var totalPoints = data.Series.Sum(s => s.Points.Count);
        string pointsDesc;
        if (data.Series.Count == 1)
        {
            pointsDesc = S.Format(K.ChartSummaryPoints, ("count", totalPoints.ToString()));
        }
        else
        {
            // For multiple series, report per-series counts if uniform, else total
            var counts = data.Series.Select(s => s.Points.Count).Distinct().ToArray();
            pointsDesc = counts.Length == 1
                ? S.Format(K.ChartSummaryPointsEach, ("count", counts[0].ToString()))
                : S.Format(K.ChartSummaryPointsTotal, ("count", totalPoints.ToString()));
        }

        return S.Format(K.ChartSummaryOverview, ("chartType", type), ("chartTypeLower", type.ToLowerInvariant()),
            ("seriesCount", seriesCount.ToString()), ("points", pointsDesc));
    }

    // ── Axis ranges ──────────────────────────────────────────────────

    private static string GenerateAxisRanges(IChartAccessibilityData data)
    {
        if (data.Axes.Count == 0) return string.Empty;

        var parts = data.Axes.Select(axis =>
        {
            var label = axis.Label ?? (axis.AxisType == ChartAxisType.X ? "X" : "Y");
            var min = ("min", FormatValue(axis.Min));
            var max = ("max", FormatValue(axis.Max));
            return axis.Units is { } units
                ? S.Format(K.ChartSummaryAxisRangeWithUnits, ("label", label), min, max, ("units", units))
                : S.Format(K.ChartSummaryAxisRange, ("label", label), min, max);
        });

        return string.Join(". ", parts) + ".";
    }

    /// <summary>The spoken form of a <see cref="DetectTrend"/> verdict.</summary>
    private static string TrendText(string verdict) => verdict switch
    {
        "increasing" => S.Get(K.ChartSummaryTrendIncreasing),
        "decreasing" => S.Get(K.ChartSummaryTrendDecreasing),
        _ => verdict,
    };

    // ── Series statistics ────────────────────────────────────────────

    private static SeriesStatsResult ComputeSeriesStats(ChartSeriesDescriptor series)
    {
        if (series.Points.Count == 0)
            return new SeriesStatsResult(series.Name, 0, 0, null);

        var values = series.Points.Select(p => p.YValue).ToArray();
        var min = values.Min();
        var max = values.Max();
        var trend = DetectTrend(values);

        return new SeriesStatsResult(series.Name, min, max, trend);
    }

    // ── Mann-Kendall trend detection ─────────────────────────────────

    /// <summary>
    /// Simple Mann-Kendall test for monotonic trend.
    /// Returns "increasing", "decreasing", or null (no clear trend).
    /// </summary>
    internal static string? DetectTrend(double[] values)
    {
        if (values.Length < 3) return null;

        int s = 0;
        int n = values.Length;

        for (int i = 0; i < n - 1; i++)
        {
            for (int j = i + 1; j < n; j++)
            {
                if (values[j] > values[i]) s++;
                else if (values[j] < values[i]) s--;
            }
        }

        // Compute variance for significance test
        double variance = n * (n - 1.0) * (2.0 * n + 5.0) / 18.0;
        double z = variance > 0 ? (s - Math.Sign(s)) / Math.Sqrt(variance) : 0;

        // Significance at α = 0.05 (z > 1.96)
        if (z > 1.96) return "increasing";
        if (z < -1.96) return "decreasing";
        return null;
    }

    // ── Outlier detection ────────────────────────────────────────────

    /// <summary>
    /// Flags points more than 2σ from the series mean.
    /// </summary>
    internal static OutlierResult[] DetectOutliers(ChartSeriesDescriptor series, int seriesIndex)
    {
        if (series.Points.Count < 3) return [];

        var values = series.Points.Select(p => p.YValue).ToArray();
        var mean = values.Average();
        var stdDev = Math.Sqrt(values.Select(v => (v - mean) * (v - mean)).Average());

        if (stdDev < 1e-10) return [];

        return series.Points
            .Select((p, i) => (Point: p, Index: i))
            .Where(t => Math.Abs(t.Point.YValue - mean) > 2 * stdDev)
            .Select(t => new OutlierResult(series.Name, t.Index, t.Point.YValue, seriesIndex))
            .ToArray();
    }

    private static string FormatValue(double value)
    {
        // Current-culture on purpose — this text is surfaced to a screen reader, so a
        // Dutch user should hear "1,50". Guarded by
        // ChartSummarizerTests.FormatSummary_Honors_CurrentCulture_Not_Invariant.
        return value == Math.Truncate(value)
            ? value.ToString("N0")
            : value.ToString("N2");
    }
}

/// <summary>
/// Structured summary of a chart's data for accessibility.
/// </summary>
internal record ChartSummary(
    string Overview,
    string AxisRanges,
    SeriesStatsResult[] SeriesStats,
    OutlierResult[] Outliers);

/// <summary>Per-series min/max and trend verdict.</summary>
internal record SeriesStatsResult(
    string SeriesName,
    double Min,
    double Max,
    string? TrendVerdict);

/// <summary>Describes a detected outlier point.</summary>
internal record OutlierResult(
    string SeriesName,
    int PointIndex,
    double Value,
    int SeriesIndex);
