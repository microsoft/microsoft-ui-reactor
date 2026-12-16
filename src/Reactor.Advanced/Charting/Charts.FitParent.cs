// FitParent extensions for the size-baked chart builders (issue #174).

using Microsoft.UI.Reactor.Charting.D3;
using Microsoft.UI.Reactor.Core;

namespace Microsoft.UI.Reactor.Charting;

public static partial class Charts
{
    /// <summary>
    /// Sizes the pie chart to its parent: the chart is rebuilt at the parent's final
    /// width and height (see <see cref="Factories.FitParent(Func{double, double, Element}, FitParentOptions?)"/>).
    /// </summary>
    /// <remarks>
    /// Must be the <b>last</b> builder call, because it returns <see cref="Element"/>.
    /// The parent must give a finite size on both axes. Sharing one builder instance
    /// between two FitParents is unsupported. Any <c>.Width</c>/<c>.Height</c> set on the
    /// builder is replaced by the parent's size; to fix one axis, size the returned element
    /// instead, for example <c>.FitParent().Height(300)</c>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="chart"/> is null.</exception>
    public static Element FitParent<T>(this PieChartElement<T> chart, FitParentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return WithScannerHint(Factories.FitParent((w, h) => (Element)chart.Width(w).Height(h), options), chart.ScannerCanvas());
    }

    /// <summary>
    /// Sizes the line/bar/area chart to its parent: the chart is rebuilt at the parent's
    /// final width and height (see <see cref="Factories.FitParent(Func{double, double, Element}, FitParentOptions?)"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Must be the <b>last</b> builder call, because it returns <see cref="Element"/>.
    /// The parent must give a finite size on both axes. Sharing one builder instance
    /// between two FitParents is unsupported. Any <c>.Width</c>/<c>.Height</c> set on the
    /// builder is replaced by the parent's size; to fix one axis, size the returned element
    /// instead, for example <c>.FitParent().Height(300)</c>.
    /// </para>
    /// <para>
    /// Set axis margins with <see cref="ChartElement{T}.Margin(double, double, double, double)"/>
    /// <b>before</b> calling this. Chained after it, <c>.Margin(l, t, r, b)</c> still compiles
    /// but binds to the generic layout margin on the returned wrapper, so the axis margins
    /// silently revert to their defaults. The <c>REACTOR_CHART_001</c> analyzer flags this,
    /// and its code fix moves the call before <c>.FitParent()</c>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="chart"/> is null.</exception>
    public static Element FitParent<T>(this ChartElement<T> chart, FitParentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return WithScannerHint(Factories.FitParent((w, h) => (Element)chart.Width(w).Height(h), options), chart.ScannerCanvas());
    }

    /// <summary>
    /// Sizes the tree chart to its parent: the chart is rebuilt at the parent's final
    /// width and height (see <see cref="Factories.FitParent(Func{double, double, Element}, FitParentOptions?)"/>).
    /// </summary>
    /// <remarks>
    /// Must be the <b>last</b> builder call, because it returns <see cref="Element"/>.
    /// The parent must give a finite size on both axes. Sharing one builder instance
    /// between two FitParents is unsupported. Any <c>.Width</c>/<c>.Height</c> set on the
    /// builder is replaced by the parent's size; to fix one axis, size the returned element
    /// instead, for example <c>.FitParent().Height(300)</c>.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="chart"/> is null.</exception>
    public static Element FitParent<T>(this TreeChartElement<T> chart, FitParentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return WithScannerHint(Factories.FitParent((w, h) => (Element)chart.Width(w).Height(h), options), chart.ScannerCanvas());
    }

    /// <summary>
    /// Sizes the force graph to its parent: the graph is rebuilt at the parent's final
    /// width and height (see <see cref="Factories.FitParent(Func{double, double, Element}, FitParentOptions?)"/>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Must be the <b>last</b> builder call, because it returns <see cref="Element"/>.
    /// The parent must give a finite size on both axes. Sharing one builder instance
    /// between two FitParents is unsupported. Any <c>.Width</c>/<c>.Height</c> set on the
    /// builder is replaced by the parent's size; to fix one axis, size the returned element
    /// instead, for example <c>.FitParent().Height(300)</c>.
    /// </para>
    /// <para>
    /// <see cref="ForceGraphElement.OnReady(Action{ForceGraphHandle})"/> runs on every
    /// render, so it can fire once per resize commit and must be idempotent. A stable
    /// builder (hoisted to a field or held in <c>UseMemo</c>) keeps its simulation and
    /// re-centres free nodes by half the size change; nodes with
    /// <see cref="ForceNode.Fx"/>/<see cref="ForceNode.Fy"/> set keep their absolute
    /// position on that axis. The caller-owned input nodes are mutated in place. Recreating
    /// an inline builder on a parent render re-seeds the simulation at the new size.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="chart"/> is null.</exception>
    public static Element FitParent(this ForceGraphElement chart, FitParentOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return Factories.FitParent((w, h) =>
        {
            ChartingRuntime.Activate();
            return chart.Width(w).Height(h).ToElement(recenterOnResize: true);
        }, options);
    }

    // The accessibility scanner walks element trees statically and cannot see inside the
    // FitParent FuncElement, so the chart rules (A11Y_CHART_*) would go silent. Attach the same
    // ChartScannerHint the keyboard-navigator wrapper uses, pointing at a geometry-free canvas
    // that carries the chart's metadata, and register the chart rules now: the implicit
    // conversion that normally does that only runs once a size is committed.
    private static Element WithScannerHint(Element fitParent, Core.CanvasElement scannerCanvas)
    {
        ChartingRuntime.Activate();
        return fitParent.SetAttached(new Accessibility.ChartScannerHint(scannerCanvas));
    }
}
