namespace Microsoft.UI.Reactor.Core;

/// <summary>Options for <see cref="RenderContext.UseAnimatedValue(double, AnimatedValueOptions?)"/>.</summary>
public sealed record AnimatedValueOptions
{
    /// <summary>Shared default instance (TimeConstant 70 ms, Tolerance 0.5, RespectReducedMotion true).</summary>
    public static AnimatedValueOptions Default { get; } = new();

    /// <summary>
    /// How quickly the value follows its target. Each frame closes the gap by
    /// <c>1 - e^(-elapsed / TimeConstant)</c>, so after one time constant the value has covered
    /// about 63% of the way and after five about 99%. The curve depends on elapsed time, not on
    /// the frame rate. <see cref="TimeSpan.Zero"/> or less turns the animation off: the hook
    /// returns its target. Values above 10 seconds are clamped to 10 seconds; nothing throws.
    /// </summary>
    public TimeSpan TimeConstant { get; init; } = TimeSpan.FromMilliseconds(70);

    /// <summary>
    /// Distance from the target, in the value's own units, at which the value lands on the target
    /// and the animation stops. The default of 0.5 suits sizes and offsets in DIPs; lower it for
    /// small ranges such as an opacity between 0 and 1, where a 0.5 tolerance would jump most of
    /// the way at once. Negative or NaN values are treated as 0. Even at 0 the value lands once it
    /// is within one millionth of its magnitude (or of 1, whichever is larger), so the animation
    /// always ends; nothing throws.
    /// </summary>
    public double Tolerance { get; init; } = 0.5;

    /// <summary>
    /// When <c>true</c> (the default), the hook returns its target with no animation while the user
    /// prefers reduced motion (see <see cref="RenderContext.UseReducedMotion"/>).
    /// </summary>
    public bool RespectReducedMotion { get; init; } = true;
}
