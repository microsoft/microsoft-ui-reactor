using System.Diagnostics;
using Microsoft.UI.Xaml.Media;

namespace Microsoft.UI.Reactor.Core;

public sealed partial class RenderContext
{
    /// <summary>
    /// Frame clock for <see cref="UseAnimatedValue(double, AnimatedValueOptions?)"/>. Defaults to
    /// <see cref="CompositionTarget.Rendering"/>; headless tests inject a fake they step by hand.
    /// </summary>
    internal IAnimationFrameSource AnimationFrames { get; set; } = CompositionTargetFrameSource.Instance;

    /// <summary>Test seam: overrides the reduced-motion preference read by <see cref="UseAnimatedValue(double, AnimatedValueOptions?)"/>.</summary>
    internal bool? ReducedMotionForTest { get; set; }

    /// <summary>
    /// Returns a value that eases toward <paramref name="target"/> once per rendered frame, and
    /// re-renders the component on each step until the value lands on the target.
    /// </summary>
    /// <param name="target">The value to move toward. It can change on any render, including mid-animation.</param>
    /// <param name="options">Speed, landing tolerance and reduced-motion handling; <c>null</c> uses <see cref="AnimatedValueOptions.Default"/>.</param>
    /// <returns>The value to show on this render.</returns>
    /// <remarks>
    /// <para>
    /// Use it when a value that drives layout should glide instead of jump, for example a
    /// container's width and height that follow a slider. Unlike composition animations, the
    /// returned value is real layout input, so everything that depends on it (siblings below a
    /// resized card, a <c>FitParent</c> chart that rebuilds at the new size) moves with it on the
    /// same frame.
    /// </para>
    /// <para>
    /// The motion is an exponential approach: each frame closes the remaining gap by
    /// <c>1 - e^(-elapsed / TimeConstant)</c>, so a new target mid-flight changes course
    /// smoothly instead of restarting. The value lands on the target once it is within
    /// <see cref="AnimatedValueOptions.Tolerance"/>, and the frame subscription stops until the
    /// target changes again.
    /// </para>
    /// <para>
    /// The first render returns <paramref name="target"/> unchanged: there is no animation on
    /// mount. The target is also returned directly when it is NaN or infinite, when
    /// <see cref="AnimatedValueOptions.TimeConstant"/> is zero or less, and, unless
    /// <see cref="AnimatedValueOptions.RespectReducedMotion"/> is <c>false</c>, while the user
    /// prefers reduced motion.
    /// </para>
    /// <para>
    /// While it moves, the component re-renders every frame, so call it in the smallest component
    /// that needs the value and memoize expensive children. Several calls in one component share
    /// a render per frame, because state changes within a frame are batched.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var (width, setWidth) = ctx.UseState(400.0);
    /// var shownWidth = ctx.UseAnimatedValue(width);
    /// return VStack(
    ///     Slider(width, 200, 800, setWidth),
    ///     Border(content).Width(shownWidth));
    /// </code>
    /// </example>
    public double UseAnimatedValue(double target, AnimatedValueOptions? options = null)
    {
        options ??= AnimatedValueOptions.Default;

        // Called unconditionally so the hook count does not depend on the options.
        var reducedMotion = UseReducedMotion();
        if (ReducedMotionForTest is { } forced) reducedMotion = forced;

        var cell = UseRef<AnimatedValueState?>(null);
        var state = cell.Current ??= new AnimatedValueState(target);

        state.Target = target;
        state.TimeConstantMs = AnimatedValueMath.ClampTimeConstantMs(options.TimeConstant);
        state.Tolerance = AnimatedValueMath.ClampTolerance(options.Tolerance);
        state.Frames = AnimationFrames;
        state.Rerender = _requestRerender;

        if (state.TimeConstantMs <= 0
            || (reducedMotion && options.RespectReducedMotion)
            || !double.IsFinite(target)
            || !double.IsFinite(state.Current)
            || Math.Abs(target - state.Current) <= state.Tolerance)
        {
            state.Current = target;
        }

        // Starts or stops the frame subscription once the render commits. The frame handler reads
        // Target live, so a new target mid-flight retargets the running animation.
        UseEffect(state.SyncEffect, target);
        UseEffect(state.CleanupEffect);

        return state.Current;
    }

    private sealed class AnimatedValueState
    {
        public double Current;
        public double Target;
        public double TimeConstantMs;
        public double Tolerance;
        public IAnimationFrameSource? Frames;
        public Action? Rerender;

        public readonly Action SyncEffect;
        public readonly Func<Action> CleanupEffect;

        private readonly Action<TimeSpan> _onFrame;
        private Action? _unsubscribe;
        private TimeSpan? _lastFrame;

        public AnimatedValueState(double initial)
        {
            Current = initial;
            Target = initial;
            _onFrame = OnFrame;
            SyncEffect = Sync;
            Action stop = Stop;
            CleanupEffect = () => stop;
        }

        private void Sync()
        {
            // Equals, not ==, so a NaN target that render already returned does not start frames.
            if (!Current.Equals(Target)) Start();
            else Stop();
        }

        private void Start()
        {
            if (_unsubscribe is not null || Frames is null) return;
            _lastFrame = null;
            _unsubscribe = Frames.Subscribe(_onFrame);
        }

        private void Stop()
        {
            var unsubscribe = _unsubscribe;
            _unsubscribe = null;
            _lastFrame = null;
            unsubscribe?.Invoke();
        }

        private void OnFrame(TimeSpan now)
        {
            if (_unsubscribe is null) return;

            var elapsed = _lastFrame is { } last ? now - last : AnimatedValueMath.FirstFrame;
            _lastFrame = now;
            if (elapsed <= TimeSpan.Zero) return;

            var next = AnimatedValueMath.Step(Current, Target, elapsed.TotalMilliseconds, TimeConstantMs, Tolerance);
            if (next.Equals(Target)) Stop();
            if (!next.Equals(Current))
            {
                Current = next;
                Rerender?.Invoke();
            }
        }
    }
}

/// <summary>The per-frame step of <see cref="RenderContext.UseAnimatedValue(double, AnimatedValueOptions?)"/>.</summary>
internal static class AnimatedValueMath
{
    /// <summary>Elapsed time assumed for the first frame after the animation starts (one 60 Hz frame).</summary>
    internal static readonly TimeSpan FirstFrame = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 60);

    private const double MaxTimeConstantMs = 10_000;

    internal static double ClampTimeConstantMs(TimeSpan timeConstant) =>
        Math.Clamp(timeConstant.TotalMilliseconds, 0, MaxTimeConstantMs);

    internal static double ClampTolerance(double tolerance) =>
        double.IsNaN(tolerance) || tolerance < 0 ? 0 : tolerance;

    /// <summary>
    /// Moves <paramref name="current"/> toward <paramref name="target"/> by the fraction
    /// <c>1 - e^(-elapsed / timeConstant)</c> of the gap, landing on the target within
    /// <paramref name="tolerance"/>, or within <see cref="LandingFloor"/> of the values' magnitude
    /// so a zero tolerance still lands in bounded time.
    /// </summary>
    internal static double Step(double current, double target, double elapsedMs, double timeConstantMs, double tolerance)
    {
        if (timeConstantMs <= 0 || !double.IsFinite(current) || !double.IsFinite(target))
            return target;

        var k = 1 - Math.Exp(-elapsedMs / timeConstantMs);
        // A weighted sum rather than current + (target - current) * k: the difference overflows for
        // finite endpoints of opposite sign near double's range (-1e308 to 1e308).
        var next = current * (1 - k) + target * k;

        // Without the floor, a zero tolerance toward 0 keeps changing the value until it reaches
        // the subnormal range: about 50 s of frames at the default time constant.
        var floor = LandingFloor * Math.Max(1, Math.Max(Math.Abs(current), Math.Abs(target)));
        return Math.Abs(target - next) <= Math.Max(tolerance, floor) || next == current ? target : next;
    }

    /// <summary>Relative distance (to a magnitude of at least 1) below which the value always lands.</summary>
    internal const double LandingFloor = 1e-6;
}

/// <summary>A per-frame callback source; the argument is a monotonic timestamp.</summary>
internal interface IAnimationFrameSource
{
    /// <summary>Calls <paramref name="onFrame"/> once per frame until the returned action is invoked.</summary>
    Action Subscribe(Action<TimeSpan> onFrame);
}

/// <summary>Frames from <see cref="CompositionTarget.Rendering"/> on the calling UI thread.</summary>
internal sealed class CompositionTargetFrameSource : IAnimationFrameSource
{
    public static readonly CompositionTargetFrameSource Instance = new();

    private static readonly long s_origin = Stopwatch.GetTimestamp();

    public Action Subscribe(Action<TimeSpan> onFrame)
    {
        EventHandler<object> handler = (_, _) => onFrame(Stopwatch.GetElapsedTime(s_origin));
        CompositionTarget.Rendering += handler;
        return () => CompositionTarget.Rendering -= handler;
    }
}
