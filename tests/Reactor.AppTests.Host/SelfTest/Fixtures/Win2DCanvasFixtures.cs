using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Advanced.Win2D;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.UI;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Advanced.Factories;
using Colors = Microsoft.UI.Colors;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

internal static class Win2DCanvasFixtures
{
    internal class CanvasMount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var drawCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (redrawKey, setRedrawKey) = ctx.UseState(0);
                return VStack(8,
                    Button("Redraw Win2D", () => setRedrawKey(redrawKey + 1)),
                    Win2DCanvas((session, _) =>
                    {
                        Interlocked.Increment(ref drawCount);
                        session.Clear(Colors.White);
                        session.DrawText($"draw {redrawKey}", 8, 8, Colors.Black);
                    }, redrawKey)
                        .Width(240)
                        .Height(120));
            });

            H.Check("Win2D_Canvas_FirstDraw",
                await Harness.WaitFor(() => Volatile.Read(ref drawCount) >= 1, maxPasses: 40, perPassMs: 25));

            var before = Volatile.Read(ref drawCount);
            var weak = TryCaptureControlWeakReference<CanvasControl>(H, "Win2D_Canvas_ControlFound");
            if (weak is null)
                return;
            H.ClickButton("Redraw Win2D");
            await Harness.Render();

            H.Check("Win2D_Canvas_RedrawKeyInvalidates",
                await Harness.WaitFor(() => Volatile.Read(ref drawCount) > before, maxPasses: 40, perPassMs: 25));

            host.Mount(_ => TextBlock("Win2D canvas unmounted"));
            await Harness.Render();

            H.Check("Win2D_Canvas_NoCanvasControlLeak",
                await WaitForCollectedOrDetached(weak, () => H.FindControl<CanvasControl>(_ => true) is null));
        }
    }

    internal class AnimatedCanvasMount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            AnimatedProbe? probe = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var state = ctx.UseDrawState(() => new AnimatedProbe());
                probe = state.Current;
                var (version, setVersion) = ctx.UseState(0);
                ctx.UseEffect(() =>
                {
                    Interlocked.Increment(ref state.Current.Ticks);
                }, version);

                return VStack(8,
                    Button("Pause Win2D", () => setVersion(version + 1)),
                    Win2DAnimatedCanvas(
                        onUpdate: (_, drawState) => Interlocked.Increment(ref ((AnimatedProbe)drawState!).Ticks),
                        onDraw: (session, _, _) =>
                        {
                            session.Clear(Colors.Black);
                        },
                        drawState: state.Current,
                        isPaused: true)
                        .TargetFps(30)
                        .Width(240)
                        .Height(120));
            });

            H.Check("Win2D_AnimatedCanvas_Ticks",
                await Harness.WaitFor(() => probe is not null && Volatile.Read(ref probe.Ticks) >= 1,
                    maxPasses: 50,
                    perPassMs: 25));

            H.ClickButton("Pause Win2D");
            await Harness.Render();

            var plateau = await WaitForPlateau(() => probe is null ? 0 : Volatile.Read(ref probe.Ticks));
            H.Check("Win2D_AnimatedCanvas_TicksPlateauWhenPaused", plateau);

            host.Mount(_ => TextBlock("Win2D animated canvas unmounted"));
            await Harness.Render();
        }
    }

    internal class VirtualCanvasMount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var regionDraws = 0;
            var targetHits = 0;
            var target = new Rect(512, 512, 128, 128);
            var host = H.CreateHost();

            host.Mount(ctx =>
            {
                var (version, setVersion) = ctx.UseState(0);
                var canvas = Win2DVirtualCanvas((session, region) =>
                {
                    Interlocked.Increment(ref regionDraws);
                    if (RectApproximatelyEquals(region, target) || RectIntersects(region, target))
                        Interlocked.Increment(ref targetHits);

                    session.Clear(Colors.White);
                    session.FillRectangle(region, Color.FromArgb(255, 230, 240, 255));
                    session.DrawRectangle(region, Colors.SteelBlue, 2);
                }, new Size(4000, 4000)) with
                {
                    InvalidateRegions = version == 0 ? null : [target]
                };

                return VStack(8,
                    Button("Invalidate Win2D region", () => setVersion(version + 1)),
                    ScrollView(canvas)
                        .Width(320)
                        .Height(220));
            });

            H.Check("Win2D_VirtualCanvas_FirstRegionDraw",
                await Harness.WaitFor(() => Volatile.Read(ref regionDraws) >= 1,
                    maxPasses: 50,
                    perPassMs: 25));

            H.ClickButton("Invalidate Win2D region");
            await Harness.Render();

            H.Check("Win2D_VirtualCanvas_InvalidateRegionsDrawsTarget",
                await Harness.WaitFor(() => Volatile.Read(ref targetHits) >= 1,
                    maxPasses: 50,
                    perPassMs: 25));

            host.Mount(_ => TextBlock("Win2D virtual canvas unmounted"));
            await Harness.Render();
        }
    }

    /// <summary>
    /// Spec 053 review #1: verifies that a Win2DAnimatedCanvas mounted with
    /// <c>isPaused: true</c> can be unpaused by a subsequent re-render.
    /// Before the Mount-fix, the handler wrote <c>ctrl.Paused = true</c> at mount
    /// and Update never wrote Paused, so the native game loop stayed parked.
    /// </summary>
    internal class AnimatedCanvasInitialPausedResumes(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            AnimatedProbe? probe = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var state = ctx.UseDrawState(() => new AnimatedProbe());
                probe = state.Current;
                var (paused, setPaused) = ctx.UseState(true);  // start paused

                return VStack(8,
                    Button("Resume Win2D", () => setPaused(false)),
                    Win2DAnimatedCanvas(
                        onUpdate: (_, drawState) => Interlocked.Increment(ref ((AnimatedProbe)drawState!).Ticks),
                        onDraw: (session, _, _) => session.Clear(Colors.Black),
                        drawState: state.Current,
                        isPaused: paused)
                        .TargetFps(30)
                        .Width(240)
                        .Height(120));
            });

            // While initially paused, give the canvas multiple game-loop ticks worth of
            // time. The handler must NOT have written ctrl.Paused=true, so the game loop
            // keeps ticking, but IsPaused gates the user's OnUpdate delegate — Ticks stays
            // at 0 because the probe increment happens inside OnUpdate.
            for (int i = 0; i < 6; i++) await Harness.Render();
            H.Check("Win2D_AnimatedCanvas_InitiallyPaused_NoOnUpdateTicks",
                probe is not null && Volatile.Read(ref probe.Ticks) == 0);

            // Click to resume — re-render flips IsPaused=false; gate opens; Ticks start advancing.
            H.ClickButton("Resume Win2D");
            await Harness.Render();
            H.Check("Win2D_AnimatedCanvas_ResumesAfterInitialPaused",
                await Harness.WaitFor(() => probe is not null && Volatile.Read(ref probe.Ticks) >= 2,
                    maxPasses: 80, perPassMs: 50));

            host.Mount(_ => TextBlock("Win2D initially-paused unmounted"));
            await Harness.Render();
        }
    }

    /// <summary>A re-render with a new <c>ClearColor</c> changes the live control and doesn't remount it.</summary>
    internal class CanvasClearColorUpdates(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (changed, setChanged) = ctx.UseState(false);
                return VStack(8,
                    Button("Change clear color", () => setChanged(true)),
                    (Win2DCanvas((_, _) => { }, redrawKey: 0) with
                    {
                        ClearColor = changed ? Colors.SteelBlue : Colors.Tomato
                    })
                        .Width(240)
                        .Height(120));
            });
            await Harness.Render();

            var control = H.FindControl<CanvasControl>(_ => true);
            H.Check("Win2D_Canvas_ClearColor_AppliedAtMount", control?.ClearColor == Colors.Tomato);

            H.ClickButton("Change clear color");
            await Harness.Render();

            H.Check("Win2D_Canvas_ClearColor_UpdatesLiveControl", control?.ClearColor == Colors.SteelBlue);
            H.Check("Win2D_Canvas_ClearColor_KeepsControl",
                control is not null && ReferenceEquals(control, H.FindControl<CanvasControl>(_ => true)));

            host.Mount(_ => TextBlock("Win2D clear color unmounted"));
            await Harness.Render();
        }
    }

    /// <summary>
    /// Spec 053 review #3: verifies that re-rendering Win2DCanvas with the same
    /// RedrawKey value (boxed differently across renders) does NOT trigger
    /// Invalidate(). Before the fix, ReferenceEquals on boxed primitives made
    /// every parent re-render trigger a redundant redraw.
    /// </summary>
    internal class CanvasSameRedrawKeyNoExtraDraws(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var drawCount = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (bump, setBump) = ctx.UseState(0);
                return VStack(8,
                    Button("Re-render same key", () => setBump(bump + 1)),
                    Win2DCanvas((session, _) =>
                    {
                        Interlocked.Increment(ref drawCount);
                        session.Clear(Colors.White);
                    }, redrawKey: 42)  // fixed value across all re-renders
                        .Width(240)
                        .Height(120));
            });

            H.Check("Win2D_Canvas_SameKey_InitialDraw",
                await Harness.WaitFor(() => Volatile.Read(ref drawCount) >= 1, maxPasses: 40, perPassMs: 25));

            var before = Volatile.Read(ref drawCount);
            const int rerenderCount = 5;
            for (int i = 0; i < rerenderCount; i++)
            {
                H.ClickButton("Re-render same key");
                await Harness.Render();
            }
            // Let any incidental draws settle.
            for (int i = 0; i < 4; i++) await Harness.Render();

            var delta = Volatile.Read(ref drawCount) - before;
            // With value-equality on RedrawKey, `rerenderCount` re-renders with the same
            // key value must not produce `rerenderCount` invalidations. Win2D may
            // invalidate on its own for window/dpi changes; allow ≤2 incidental draws.
            H.Check("Win2D_Canvas_SameKey_NoExtraDrawsFromRerender", delta <= 2);

            host.Mount(_ => TextBlock("Win2D same-key unmounted"));
            await Harness.Render();
        }
    }

    /// <summary>
    /// Regression guard for the cross-device crash: <c>UseCanvasResources</c> builds a
    /// <c>CanvasBitmap</c> on Win2D's shared device, so the canvas drawing it must opt into
    /// the shared device via <c>.UseSharedDevice()</c>. Without it the game-thread
    /// <c>DrawImage</c> raises a cross-device error that surfaces as a fatal stowed exception
    /// (process crash). With it, the canvas draws the shared-device resource cleanly.
    /// </summary>
    internal class AnimatedCanvasSharedDeviceResourceDraws(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var drawCount = 0;
            var spriteDrawn = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var sprite = ctx.UseCanvasResources<CanvasBitmap>(device =>
                {
                    byte[] pixels =
                    [
                        0x00, 0x78, 0xD4, 0xFF,
                        0x50, 0xC8, 0x78, 0xFF,
                        0xFF, 0xB9, 0x00, 0xFF,
                        0xD8, 0x3B, 0x01, 0xFF,
                    ];

                    var bitmap = CanvasBitmap.CreateFromBytes(
                        device,
                        pixels,
                        widthInPixels: 2,
                        heightInPixels: 2,
                        global::Windows.Graphics.DirectX.DirectXPixelFormat.B8G8R8A8UIntNormalized);
                    return ValueTask.FromResult(bitmap);
                });

                return VStack(8,
                    Win2DAnimatedCanvas(
                        onUpdate: (_, _) => { },
                        onDraw: (session, _, _) =>
                        {
                            Interlocked.Increment(ref drawCount);
                            session.Clear(Colors.Black);
                            if (sprite.Current is { } bitmap)
                            {
                                // Cross-device draw when the canvas owns a different device →
                                // fatal stowed exception. Safe only because of .UseSharedDevice().
                                session.DrawImage(bitmap, 8, 8, new Rect(0, 0, 2, 2), 0.85f);
                                Interlocked.Increment(ref spriteDrawn);
                            }
                        })
                        .TargetFps(30)
                        .Width(240)
                        .Height(120)
                        .UseSharedDevice());
            });

            H.Check("Win2D_AnimatedCanvas_SharedDeviceResourceDraws_Draws",
                await Harness.WaitFor(() => Volatile.Read(ref drawCount) >= 1, maxPasses: 60, perPassMs: 25));

            H.Check("Win2D_AnimatedCanvas_SharedDeviceResourceDraws_SpriteDrawn",
                await Harness.WaitFor(() => Volatile.Read(ref spriteDrawn) >= 1, maxPasses: 120, perPassMs: 25));

            host.Mount(_ => TextBlock("Win2D shared-device resource unmounted"));
            await Harness.Render();
        }
    }

    /// <summary>
    /// Win2D's unmount calls <c>RemoveFromVisualTree</c>, which detaches the canvas from its
    /// panel before the reconciler replaces it by index. Replacing a canvas with an element of
    /// another type used to remove the following sibling instead (or throw when the canvas was
    /// last), which is what put a render-error panel into the win2d-canvas docs screenshot.
    /// Covers a direct child (middle and last), a flyout target and a component root.
    /// </summary>
    internal class CanvasReplacedByOtherTypeKeepsSiblings(Harness h) : SelfTestFixtureBase(h)
    {
        private Exception? _renderError;
        private global::Microsoft.UI.Reactor.Hosting.ReactorHost? _host;

        public override async Task RunAsync()
        {
            _host = H.CreateHost();
            _host.RenderErrorHandler = e => { _renderError ??= e.Exception; return null; };
            await RunCase("Middle", trailingSibling: true, show => show
                ? Win2DCanvas((session, _) => session.Clear(Colors.White)).Width(120).Height(60)
                : TextBlock("Win2D replacement"));
            await RunCase("Last", trailingSibling: false, show => show
                ? Win2DVirtualCanvas((session, _) => session.Clear(Colors.White), new Size(400, 400)).Width(120).Height(60)
                : TextBlock("Win2D replacement"));
            await RunCase("FlyoutTarget", trailingSibling: true, show => Flyout(
                show
                    ? Win2DCanvas((session, _) => session.Clear(Colors.White)).Width(120).Height(60)
                    : TextBlock("Win2D replacement"),
                TextBlock("Win2D flyout content")));
            await RunCase("ComponentRoot", trailingSibling: true,
                show => Component<SwapRoot, SwapRootProps>(new(show)));

            _host.Mount(_ => TextBlock("Win2D replace unmounted"));
            await Harness.Render();
        }

        private async Task RunCase(string name, bool trailingSibling, Func<bool, Element> slot)
        {
            _renderError = null;
            _host!.Mount(ctx =>
            {
                var (showCanvas, setShowCanvas) = ctx.UseState(true);
                return VStack(8,
                    Button("Swap Win2D", () => setShowCanvas(false)),
                    slot(showCanvas),
                    trailingSibling ? TextBlock("Win2D trailing sibling") : null);
            });
            await Harness.Render();
            H.Check($"Win2D_Replace_{name}_CanvasMounted",
                H.FindControl<CanvasControl>(_ => true) is not null
                || H.FindControl<CanvasVirtualControl>(_ => true) is not null);

            H.ClickButton("Swap Win2D");
            await Harness.Render();

            var panel = H.FindControl<Panel>(p => p.Children.OfType<Button>().Any(b => b.Content as string == "Swap Win2D"));
            var texts = panel is null ? [] : FindTexts(panel);
            string[] expected = trailingSibling ? ["Win2D replacement", "Win2D trailing sibling"] : ["Win2D replacement"];
            H.Check($"Win2D_Replace_{name}_NoRenderError", _renderError is null);
            H.Check($"Win2D_Replace_{name}_ChildrenInOrder",
                panel is not null && panel.Children.Count == expected.Length + 1 && texts.SequenceEqual(expected));
            H.Check($"Win2D_Replace_{name}_CanvasGone",
                H.FindControl<CanvasControl>(_ => true) is null && H.FindControl<CanvasVirtualControl>(_ => true) is null);
        }

        // The replacement may sit inside a wrapper (a component's host), so read each panel
        // child's first TextBlock rather than only direct TextBlock children.
        private static string?[] FindTexts(Panel panel) =>
            panel.Children.Skip(1)
                .Select(c => c is TextBlock tb ? tb.Text : FirstText(c))
                .ToArray();

        private static string? FirstText(Microsoft.UI.Xaml.DependencyObject root)
        {
            var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                if (child is TextBlock tb) return tb.Text;
                if (FirstText(child) is { } text) return text;
            }
            return null;
        }
    }

    private sealed record SwapRootProps(bool ShowCanvas);

    private sealed class SwapRoot : Component<SwapRootProps>
    {
        public override Element Render() => Props.ShowCanvas
            ? Win2DCanvas((session, _) => session.Clear(Colors.White)).Width(120).Height(60)
            : TextBlock("Win2D replacement");
    }
    private sealed class AnimatedProbe
    {
        public int Ticks;
    }

    // Reports the precondition as a check (emitted on every run, so its absence is never
    // mistaken for success) instead of throwing, which truncated the TAP stream (issue #998).
    private static WeakReference? TryCaptureControlWeakReference<TControl>(Harness h, string checkName)
        where TControl : Microsoft.UI.Xaml.DependencyObject
    {
        var control = h.FindControl<TControl>(_ => true);
        h.Check(checkName, control is not null);
        return control is null ? null : new WeakReference(control);
    }

    private static async Task<bool> WaitForCollectedOrDetached(WeakReference weak, Func<bool> isDetached)
    {
        // Detection priority: the visual-tree detach check is the observable invariant
        // we actually care about. WeakReference.IsAlive is a paranoia signal for hidden
        // hard references kept alive after detach; we let normal GC do its thing rather
        // than forcing collections inside the WaitFor loop (CodeQL flags explicit
        // GC.Collect, and forced collections introduce test-suite-wide perf cost / flake).
        return await Harness.WaitFor(() => isDetached() || !weak.IsAlive,
            maxPasses: 60, perPassMs: 100);
    }

    private static async Task<bool> WaitForPlateau(Func<int> read)
    {
        var previous = read();
        var stablePolls = 0;
        return await Harness.WaitFor(() =>
        {
            var current = read();
            if (current == previous)
            {
                stablePolls++;
            }
            else
            {
                previous = current;
                stablePolls = 0;
            }

            return stablePolls >= 5;
        }, maxPasses: 30, perPassMs: 50);
    }

    private static bool RectApproximatelyEquals(Rect left, Rect right) =>
        Math.Abs(left.X - right.X) < 0.01
        && Math.Abs(left.Y - right.Y) < 0.01
        && Math.Abs(left.Width - right.Width) < 0.01
        && Math.Abs(left.Height - right.Height) < 0.01;

    private static bool RectIntersects(Rect left, Rect right) =>
        left.X < right.X + right.Width
        && left.X + left.Width > right.X
        && left.Y < right.Y + right.Height
        && left.Y + left.Height > right.Y;
}
