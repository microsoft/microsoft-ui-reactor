using Microsoft.UI.Reactor.Core;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Core;

/// <summary>
/// <see cref="RenderContext.UseAnimatedValue(double, AnimatedValueOptions?)"/> driven by a fake
/// frame clock, so each step is exact and the frame subscription is observable.
/// </summary>
public sealed class UseAnimatedValueTests
{
    private sealed class FakeFrames : IAnimationFrameSource
    {
        private readonly List<Action<TimeSpan>> _subscribers = new();
        public int Subscriptions;
        public TimeSpan Now;

        public int Active => _subscribers.Count;

        public Action Subscribe(Action<TimeSpan> onFrame)
        {
            Subscriptions++;
            _subscribers.Add(onFrame);
            return () => _subscribers.Remove(onFrame);
        }

        public void Tick(double ms = 16)
        {
            Now += TimeSpan.FromMilliseconds(ms);
            foreach (var s in _subscribers.ToArray()) s(Now);
        }
    }

    private sealed class Rig
    {
        public readonly FakeFrames Frames = new();
        public readonly RenderContext Ctx;
        public int RerenderRequests;
        public AnimatedValueOptions? Options;

        public Rig(bool reducedMotion = false)
        {
            Ctx = new RenderContext { AnimationFrames = Frames, ReducedMotionForTest = reducedMotion };
        }

        public double Render(double target)
        {
            Ctx.BeginRender(() => RerenderRequests++);
            var value = Ctx.UseAnimatedValue(target, Options);
            Ctx.FlushEffects();
            return value;
        }
    }

    private static double FirstStep(double from, double to, double timeConstantMs = 70) =>
        from + (to - from) * (1 - Math.Exp(-AnimatedValueMath.FirstFrame.TotalMilliseconds / timeConstantMs));

    [Fact]
    public void FirstRender_ReturnsTarget_WithoutSubscribing()
    {
        var rig = new Rig();

        Assert.Equal(100, rig.Render(100));
        Assert.Equal(0, rig.Frames.Subscriptions);
    }

    [Fact]
    public void NewTarget_EasesOncePerFrame_ThenLandsAndUnsubscribes()
    {
        var rig = new Rig();
        rig.Render(0);

        // The render that changes the target still shows the old value; the motion starts on the next frame.
        Assert.Equal(0, rig.Render(100));
        Assert.Equal(1, rig.Frames.Active);

        rig.Frames.Tick();
        Assert.Equal(1, rig.RerenderRequests);
        var first = rig.Render(100);
        Assert.Equal(FirstStep(0, 100), first, 9);

        rig.Frames.Tick(16);
        var second = rig.Render(100);
        Assert.Equal(first + (100 - first) * (1 - Math.Exp(-16 / 70.0)), second, 9);

        var previous = second;
        for (int i = 0; i < 100 && rig.Frames.Active > 0; i++)
        {
            rig.Frames.Tick();
            var value = rig.Render(100);
            Assert.True(value > previous, $"frame {i}: {value} did not move past {previous}");
            previous = value;
        }

        Assert.Equal(100, previous);
        Assert.Equal(0, rig.Frames.Active);

        var requests = rig.RerenderRequests;
        rig.Frames.Tick();
        Assert.Equal(requests, rig.RerenderRequests);
    }

    [Fact]
    public void Steps_DependOnElapsedTime_NotOnFrameCount()
    {
        var oneFrame = AnimatedValueMath.Step(0, 100, 32, 70, 0);
        var twoFrames = AnimatedValueMath.Step(AnimatedValueMath.Step(0, 100, 16, 70, 0), 100, 16, 70, 0);

        Assert.Equal(oneFrame, twoFrames, 9);
    }

    [Fact]
    public void OppositeSignEndpoints_NearTheDoubleRange_StayFinite()
    {
        var next = AnimatedValueMath.Step(-1e308, 1e308, 16, 70, 0.5);

        Assert.True(double.IsFinite(next), $"{next}");
        Assert.InRange(next, -1e308, 1e308);
        Assert.NotEqual(-1e308, next);
    }

    [Fact]
    public void ZeroTolerance_StillLands()
    {
        var value = 0.0;
        int steps = 0;
        while (value != 100 && steps < 10_000)
        {
            value = AnimatedValueMath.Step(value, 100, 16, 70, 0);
            steps++;
        }

        Assert.Equal(100, value);
    }

    [Fact]
    public void ZeroTolerance_TowardZero_LandsWithinASecondAndUnsubscribes()
    {
        var rig = new Rig { Options = new() { Tolerance = 0 } };
        rig.Render(1);
        rig.Render(0);

        int frames = 0;
        while (rig.Frames.Active > 0 && frames < 1000)
        {
            rig.Frames.Tick();
            rig.Render(0);
            frames++;
        }

        // ln(1e6) / (16 / 70) ≈ 61 frames to reach the landing floor; without it this takes ~3,100.
        Assert.InRange(frames, 1, 70);
        Assert.Equal(0, rig.Render(0));
        Assert.Equal(0, rig.Frames.Active);
    }

    [Fact]
    public void RetargetMidFlight_ContinuesFromTheShownValue_OnTheSameSubscription()
    {
        var rig = new Rig();
        rig.Render(0);
        rig.Render(100);
        rig.Frames.Tick();
        var shown = rig.Render(100);

        var retargeted = rig.Render(-50);
        Assert.Equal(shown, retargeted);

        rig.Frames.Tick(16);
        var next = rig.Render(-50);
        Assert.Equal(shown + (-50 - shown) * (1 - Math.Exp(-16 / 70.0)), next, 9);
        Assert.Equal(1, rig.Frames.Subscriptions);
        Assert.Equal(1, rig.Frames.Active);
    }

    [Fact]
    public void ReducedMotion_ReturnsTheTarget()
    {
        var rig = new Rig(reducedMotion: true);
        rig.Render(0);

        Assert.Equal(100, rig.Render(100));
        Assert.Equal(0, rig.Frames.Subscriptions);
    }

    [Fact]
    public void ReducedMotion_CanBeIgnored()
    {
        var rig = new Rig(reducedMotion: true) { Options = new() { RespectReducedMotion = false } };
        rig.Render(0);

        Assert.Equal(0, rig.Render(100));
        Assert.Equal(1, rig.Frames.Active);
    }

    [Fact]
    public void ReducedMotionTurningOnMidFlight_LandsWithoutAnotherRerender()
    {
        var rig = new Rig();
        rig.Render(0);
        rig.Render(100);
        rig.Frames.Tick();
        rig.Render(100);

        rig.Ctx.ReducedMotionForTest = true;
        Assert.Equal(100, rig.Render(100));

        var requests = rig.RerenderRequests;
        rig.Frames.Tick();
        Assert.Equal(requests, rig.RerenderRequests);
        Assert.Equal(0, rig.Frames.Active);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void NonPositiveTimeConstant_ReturnsTheTarget(int ms)
    {
        var rig = new Rig { Options = new() { TimeConstant = TimeSpan.FromMilliseconds(ms) } };
        rig.Render(0);

        Assert.Equal(100, rig.Render(100));
        Assert.Equal(0, rig.Frames.Subscriptions);
    }

    [Fact]
    public void ChangeWithinTolerance_LandsImmediately()
    {
        var rig = new Rig();
        rig.Render(10);

        Assert.Equal(10.4, rig.Render(10.4));
        Assert.Equal(0, rig.Frames.Subscriptions);
    }

    [Fact]
    public void NonFiniteTarget_IsReturned_AndDoesNotPoisonTheNextTarget()
    {
        var rig = new Rig();
        rig.Render(0);

        Assert.True(double.IsNaN(rig.Render(double.NaN)));
        Assert.Equal(100, rig.Render(100));
        Assert.Equal(0, rig.Frames.Subscriptions);
    }

    [Fact]
    public void Unmount_StopsTheFrameSubscription()
    {
        var rig = new Rig();
        rig.Render(0);
        rig.Render(100);
        Assert.Equal(1, rig.Frames.Active);

        rig.Ctx.RunCleanups();

        Assert.Equal(0, rig.Frames.Active);
    }
}
