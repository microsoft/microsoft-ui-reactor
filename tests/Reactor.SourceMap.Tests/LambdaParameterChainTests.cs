using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Diagnostics;
using Xunit;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.SourceMap.Tests;

/// <summary>
/// Spec 010 — in a compilation with wrapper records, a DSL call inside a lambda is stamped
/// only after the generator proves that nothing the lambda's parameter comes from depends on
/// a wrapper. A call taking two implicitly typed lambdas (<c>Plot(data, d => d.X, d => d.Y)</c>)
/// makes their parameters' sources lead into each other, so that proof meets cycles. Each
/// answer is still final once its walk ends, and a later chained call must reuse it rather
/// than walk the chain again until the depth bound gives up on it.
/// </summary>
[Collection("SourceMap")]
public sealed class LambdaParameterChainTests : IDisposable
{
    public LambdaParameterChainTests() => ReactorSourceMap.Enabled = true;

    public void Dispose() => ReactorSourceMap.Enabled = false;

    private sealed record Point(double X, double Y);

    [Fact]
    public void EveryTickViewInAChainOfLambdaTakingCalls_IsStamped()
    {
        Point[] data = [new(0, 10), new(1, 20)];

        var plot = PlotChain.Plot(data, d => d.X, d => d.Y)
            .XTicks(t => TextBlock("X" + t), name: t => "X" + t, interactive: true)
            .YTicks(t => TextBlock("Y" + t), name: t => "Y" + t, interactive: true);

        Assert.NotNull(plot.XView!(1).CallSite);
        Assert.NotNull(plot.YView!(1).CallSite);
    }
}

internal static class PlotChain
{
    internal sealed class Chain<T>
    {
        public Func<double, Element>? XView { get; set; }
        public Func<double, Element>? YView { get; set; }
    }

    internal static Chain<T> Plot<T>(T[] data, Func<T, double> x, Func<T, double> y) => new();

    internal static Chain<T> XTicks<T>(this Chain<T> plot, Func<double, Element> view, Func<double, string>? name = null, bool interactive = false)
    {
        plot.XView = view;
        return plot;
    }

    internal static Chain<T> YTicks<T>(this Chain<T> plot, Func<double, Element> view, Func<double, string>? name = null, bool interactive = false)
    {
        plot.YView = view;
        return plot;
    }
}
