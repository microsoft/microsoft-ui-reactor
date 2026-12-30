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

    /// <summary>
    /// Wraps the real <see cref="CompositionTargetFrameSource"/>: counts live subscriptions, and
    /// frames that still arrive after their unsubscribe ran, which is what a leaked
    /// <c>CompositionTarget.Rendering</c> handler looks like.
    /// </summary>
    private sealed class CountingFrames : IAnimationFrameSource
    {
        public int Active;
        public int Subscriptions;
        public int FramesAfterUnsubscribe;

        public Action Subscribe(Action<TimeSpan> onFrame)
        {
            Subscriptions++;
            Active++;
            bool live = true;
            var unsubscribe = CompositionTargetFrameSource.Instance.Subscribe(t =>
            {
                if (!live) FramesAfterUnsubscribe++;
                onFrame(t);
            });
            return () =>
            {
                live = false;
                Active--;
                unsubscribe();
            };
        }

        public override string ToString() =>
            $"active={Active} subscriptions={Subscriptions} framesAfterUnsubscribe={FramesAfterUnsubscribe}";
    }

    private static ReactorHost MountBar(Harness h, WinBorder box, Probe probe, CountingFrames frames, AnimatedValueOptions options)
    {
        h.SetContent(box);
        var host = h.CreateHost();
        host.ContentTarget = box;
        host.Mount(ctx =>
        {
            ctx.AnimationFrames = frames;
            var (target, setTarget) = ctx.UseState(100.0);
            probe.SetTarget = setTarget;
            probe.Renders++;
            var shown = ctx.UseAnimatedValue(target, options);
            return Border(TextBlock("bar")).Width(shown).Height(20).AutomationName(BarName);
        });
        return host;
    }

    private static WinBorder NewBox() => new()
    {
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
    };

    // Reduced motion is ignored so the result does not depend on the machine's animation setting.
    private static readonly AnimatedValueOptions Options = new() { RespectReducedMotion = false, TimeConstant = TimeSpan.FromMilliseconds(120) };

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
    /// 300, and then stop re-rendering with the real <c>CompositionTarget.Rendering</c> handler removed.
    /// </summary>
    internal sealed class EasesThroughFramesAndLands(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var frames = new CountingFrames();
            var box = NewBox();
            // Slow enough that a UI-thread stall of a second still leaves several widths to sample.
            var host = MountBar(H, box, probe, frames, Options with { TimeConstant = TimeSpan.FromMilliseconds(500) });

            try
            {
                var mounted = await Harness.WaitFor(() => FindBar(box) is { Width: 100 });
                H.Check("AnimatedValue_MountsAtTarget", mounted, $"width={FindBar(box)?.Width}");
                if (!mounted) return;

                probe.SetTarget!(300);

                var samples = new List<double>();
                var sw = Stopwatch.StartNew();
                while (sw.ElapsedMilliseconds < 15000)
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
                H.Check("AnimatedValue_ReleasesTheRenderingHandlerAfterLanding",
                    frames.Subscriptions == 1 && frames.Active == 0 && frames.FramesAfterUnsubscribe == 0, frames.ToString());
            }
            finally
            {
                host.Dispose();
                H.SetContent(null);
                await Harness.Render();
            }
        }
    }


    /// <summary>
    /// Disposing the host while the value is still moving must remove the real
    /// <c>CompositionTarget.Rendering</c> handler: no frame may reach it afterwards.
    /// </summary>
    internal sealed class UnmountMidFlightReleasesHandler(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var probe = new Probe();
            var frames = new CountingFrames();
            var box = NewBox();
            var host = MountBar(H, box, probe, frames, Options with { TimeConstant = TimeSpan.FromSeconds(2) });
            bool disposed = false;
            try
            {
                var mounted = await Harness.WaitFor(() => FindBar(box) is { Width: 100 });
                H.Check("AnimatedValue_Unmount_MountsAtTarget", mounted, $"width={FindBar(box)?.Width}");
                if (!mounted) return;

                probe.SetTarget!(300);
                var moving = await Harness.WaitFor(() => FindBar(box) is { Width: > 100 and < 300 });
                H.Check("AnimatedValue_Unmount_IsMovingBeforeDispose", moving && frames.Active == 1,
                    $"width={FindBar(box)?.Width} {frames}");

                host.Dispose();
                disposed = true;
                for (int i = 0; i < 5; i++) await Harness.Render(16);

                H.Check("AnimatedValue_Unmount_ReleasesTheRenderingHandler",
                    frames.Active == 0 && frames.FramesAfterUnsubscribe == 0, frames.ToString());
            }
            finally
            {
                if (!disposed) host.Dispose();
                H.SetContent(null);
                await Harness.Render();
            }
        }
    }
}
