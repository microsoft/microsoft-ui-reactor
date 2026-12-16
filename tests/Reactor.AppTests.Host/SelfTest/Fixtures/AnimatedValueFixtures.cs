using System.Diagnostics;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinBorder = Microsoft.UI.Xaml.Controls.Border;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// <see cref="RenderContext.UseAnimatedValue(double, AnimatedValueOptions?)"/> against the real
/// <c>CompositionTarget.Rendering</c> clock: a width set from state glides through intermediate
/// layout values, lands exactly on the target, and stops re-rendering once it lands.
/// </summary>
internal static class AnimatedValueFixtures
{
    private const string BarName = "animated-value-bar";

    private sealed class Probe
    {
        public Action<double>? SetTarget;
        public int Renders;
    }

    private static FrameworkElement? FindBar(DependencyObject? root)
    {
        if (root is null) return null;
        if (root is FrameworkElement fe && AutomationProperties.GetName(fe) == BarName) return fe;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            if (FindBar(VisualTreeHelper.GetChild(root, i)) is { } hit) return hit;
        }
        return null;
    }

    /// <summary>
    /// Moves the target from 100 to 300 and samples the mounted control's Width every pass. It must
    /// pass through several values strictly between the two, never move backwards, land on exactly
    /// 300, and then stop re-rendering (the frame subscription is released).
    /// </summary>
    internal sealed class EasesThroughFramesAndLands(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            // Reduced motion is ignored so the result does not depend on the machine's animation setting.
            var options = new AnimatedValueOptions { RespectReducedMotion = false, TimeConstant = TimeSpan.FromMilliseconds(120) };

            var box = new WinBorder
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
            };
            H.SetContent(box);
            var host = H.CreateHost();
            host.ContentTarget = box;
            host.Mount(ctx =>
            {
                var (target, setTarget) = ctx.UseState(100.0);
                probe.SetTarget = setTarget;
                probe.Renders++;
                var shown = ctx.UseAnimatedValue(target, options);
                return Border(TextBlock("bar")).Width(shown).Height(20).AutomationName(BarName);
            });

            try
            {
                var mounted = await Harness.WaitFor(() => FindBar(box) is { Width: 100 });
                H.Check("AnimatedValue_MountsAtTarget", mounted, $"width={FindBar(box)?.Width}");
                if (!mounted) return;

                probe.SetTarget!(300);

                var samples = new List<double>();
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 5000)
                {
                    await Harness.Render();
                    var w = FindBar(box)?.Width ?? double.NaN;
                    if (samples.Count == 0 || samples[^1] != w) samples.Add(w);
                    if (w == 300) break;
                }

                var trace = string.Join(",", samples.Select(s => s.ToString("0.##")));
                var intermediate = samples.Count(s => s > 100 && s < 300);
                H.Check("AnimatedValue_PassesThroughIntermediateWidths", intermediate >= 3, $"samples=[{trace}]");
                H.Check("AnimatedValue_NeverMovesBackwards",
                    samples.Zip(samples.Skip(1)).All(p => p.Second >= p.First), $"samples=[{trace}]");
                H.Check("AnimatedValue_LandsExactlyOnTarget", samples.Count > 0 && samples[^1] == 300, $"samples=[{trace}]");

                var rendersAtLanding = probe.Renders;
                for (int i = 0; i < 5; i++) await Harness.Render(16);
                H.Check("AnimatedValue_StopsRenderingAfterLanding", probe.Renders == rendersAtLanding,
                    $"renders at landing={rendersAtLanding} after={probe.Renders}");
            }
            finally
            {
                host.Dispose();
                H.SetContent(null);
                await Harness.Render();
            }
        }
    }
}
