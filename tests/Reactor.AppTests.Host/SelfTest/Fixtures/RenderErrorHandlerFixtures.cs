using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1291 — app-replaceable render-error fallback. Each fixture pairs a positive check
/// (the app's fallback is shown / the handler saw the right <see cref="RenderErrorSource"/>)
/// with a negative one (the built-in "Render error" text is absent), so deleting the dispatch
/// at any site reddens it: the built-in fallback would reappear and the handler would not run.
/// </summary>
internal static class RenderErrorHandlerFixtures
{
    // Both built-in surfaces contain this: the in-tree placeholder ("⚠ Render error: …") and the
    // host panel header ("Render error: …").
    private const string BuiltInMarker = "Render error";

    private sealed class ThrowingComponent : Component
    {
        public override Element Render() => throw new InvalidOperationException("child render boom");
    }

    private sealed class ThrowingEffectComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => throw new InvalidOperationException("child effect boom"));
            return TextBlock("EffectChildRendered");
        }
    }

    private sealed class ThrowingCleanupComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => () => throw new InvalidOperationException("child cleanup boom"));
            return TextBlock("CleanupChild");
        }
    }

    private sealed class TwoThrowingCleanupsComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => () => throw new InvalidOperationException("child cleanup 1"));
            UseEffect(() => () => throw new InvalidOperationException("child cleanup 2"));
            return TextBlock("TwoCleanups");
        }
    }

    private sealed class CleanupFlagComponent : Component
    {
        public static int CleanupRuns;

        public override Element Render()
        {
            UseEffect(() => () => CleanupRuns++);
            return TextBlock("CleanupFlagChild");
        }
    }

    // Window to host the nested work in, and where to hand the created host back to the
    // fixture for disposal.
    private sealed record NestedRenderProps(Window Window, List<ReactorHost> Created);

    // Starts nested Reactor work during its own render: a host whose first (inline) render
    // fails and propagates.
    private sealed class NestedPropagatingRenderComponent : Component<NestedRenderProps>
    {
        public override Element Render()
        {
            var nested = new ReactorHost(Props.Window) { RenderErrorHandler = e => { e.Propagate(); return null; } };
            Props.Created.Add(nested);
            nested.Mount(_ => throw new InvalidOperationException("nested render declined in boundary"));
            return TextBlock("Unreachable");
        }
    }

    private sealed class RootEffectComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => throw new InvalidOperationException("root component effect boom"));
            return TextBlock("RootEffectComponentRendered");
        }
    }

    // Throws the same exception instance on every render.
    private sealed class SameInstanceThrower : Component
    {
        public static readonly InvalidOperationException Instance = new("same instance boom");

        public override Element Render() => throw Instance;
    }

    private sealed class SameInstanceEffectThrower : Component
    {
        public override Element Render()
        {
            UseEffect(() => throw SameInstanceThrower.Instance);
            return TextBlock("SameInstanceEffect");
        }
    }

    // Counts live instances via mount/unmount effects.
    private sealed class CountingFallback : Component
    {
        public static int Mounts, Unmounts;

        public override Element Render()
        {
            UseEffect(() => { Mounts++; return () => Unmounts++; }, Array.Empty<object>());
            return TextBlock("CountingFallback");
        }
    }

    // Cleanup is app code that synchronously mounts another host whose first render fails
    // and whose handler propagates; the app declines it.
    private sealed class NestedPropagatingHostCleanupComponent : Component<Window>
    {
        public static ReactorHost? NestedHost;

        public override Element Render()
        {
            UseEffect(() => () =>
            {
                var nested = new ReactorHost(Props) { RenderErrorHandler = e => { e.Propagate(); return null; } };
                NestedHost = nested;
                nested.Mount(_ => throw new InvalidOperationException("nested render declined"));
            });
            return TextBlock("NestedPropagatingCleanup");
        }
    }

    // First cleanup propagates; second is app code that synchronously mounts another host,
    // whose first render runs the render loop inline (a nested Reactor frame).
    private sealed class NestedHostCleanupComponent : Component<Window>
    {
        public static ReactorHost? NestedHost;

        public override Element Render()
        {
            UseEffect(() => () => throw new InvalidOperationException("cleanup before nested host"));
            UseEffect(() => () =>
            {
                var nested = new ReactorHost(Props);
                nested.Mount(_ => TextBlock("NestedHostContent"));
                NestedHost = nested;
            });
            return TextBlock("NestedCleanups");
        }
    }

    private static RenderErrorHandler Recording(List<RenderError> log, Func<RenderError, Element?> reply) =>
        e => { log.Add(e); return reply(e); };

    // Every fixture that touches the process-wide default resets it, so a failure cannot leak
    // a handler into unrelated fixtures (which would hide the built-in fallback they assert on).
    private static async Task WithDefault(RenderErrorHandler? handler, Func<Task> body)
    {
        var previous = ReactorApp.DefaultRenderErrorHandler;
        ReactorApp.DefaultRenderErrorHandler = handler;
        try { await body(); }
        finally { ReactorApp.DefaultRenderErrorHandler = previous; }
    }

    private static async Task WithUnhandledCallback(Func<Exception, bool>? callback, Func<Task> body)
    {
        var previous = ReactorApplication.OnUnhandledException;
        ReactorApplication.OnUnhandledException = callback;
        try { await body(); }
        finally { ReactorApplication.OnUnhandledException = previous; }
    }

    private static WinUI.TextBlock? FindTextIn(DependencyObject? root, string substring)
    {
        if (root is null) return null;
        if (root is WinUI.TextBlock tb && tb.Text?.Contains(substring) == true) return tb;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var hit = FindTextIn(VisualTreeHelper.GetChild(root, i), substring);
            if (hit is not null) return hit;
        }
        return null;
    }

    private static string Sources(List<RenderError> log) =>
        log.Count == 0 ? "(none)" : string.Join(",", log.Select(e => $"{e.Source}/{(e.IsHostLevel ? "host" : "tree")}"));

    // ── In-tree: child Render() ─────────────────────────────────────────────

    internal class ChildRender_CustomFallback(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            host.Mount(_ => VStack(Component<ThrowingComponent>(), TextBlock("Sibling")));
            await Harness.Render();

            H.Check("RenderErrorHandler_ChildRender_CustomShown",
                H.FindText("Custom:ComponentRender") is not null, Sources(log));
            H.Check("RenderErrorHandler_ChildRender_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
            H.Check("RenderErrorHandler_ChildRender_SiblingIntact", H.FindText("Sibling") is not null);
            H.Check("RenderErrorHandler_ChildRender_Context",
                log.Count >= 1 && !log[0].IsHostLevel && log[0].ComponentName == nameof(ThrowingComponent)
                && log[0].Exception.Message == "child render boom", Sources(log));
        }
    }

    // ── Default fallback unchanged ──────────────────────────────────────────

    internal class NullReturn_KeepsBuiltIn(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, _ => null);
            host.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render();

            H.Check("RenderErrorHandler_NullReturn_HandlerRan", log.Count >= 1, Sources(log));
            H.Check("RenderErrorHandler_NullReturn_BuiltInShown", H.FindTextContaining("\u26A0 Render error") is not null);
        }
    }

    // ── Built-in fallback with details hidden ───────────────────────────────
    // The test hosts build with ReactorRenderErrorDetails=true (tests/Directory.Build.props), so
    // the detailed fallback is the default for every other fixture; these force it off to pin
    // the shipped default (a Release build with no debugger attached): no handler (or a null
    // return) shows only the neutral message. Each ends with the same fault under details-on as
    // a positive control, so a probe that cannot see the exception text cannot pass the
    // "no details" checks vacuously.

    internal class DetailsHidden_InTreeHidesDetails(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(null, async () =>
        {
            using (ErrorFallback.OverrideDetails(false))
            {
                var host = H.CreateHost();
                host.Mount(_ => VStack(Component<ThrowingComponent>(), TextBlock("Sibling")));
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_InTree_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
                H.Check("RenderErrorHandler_DetailsHidden_InTree_NoDetails",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("child render boom") is null);
                H.Check("RenderErrorHandler_DetailsHidden_InTree_SiblingIntact", H.FindText("Sibling") is not null);

                var log = new List<RenderError>();
                var nullReturn = H.CreateHost();
                nullReturn.RenderErrorHandler = Recording(log, _ => null);
                nullReturn.Mount(_ => VStack(Component<ThrowingComponent>()));
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_NullReturn_HandlerRan", log.Count >= 1, Sources(log));
                H.Check("RenderErrorHandler_DetailsHidden_NullReturn_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
                H.Check("RenderErrorHandler_DetailsHidden_NullReturn_NoDetails",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("child render boom") is null);
            }

            using (ErrorFallback.OverrideDetails(true))
            {
                var detailed = H.CreateHost();
                detailed.Mount(_ => VStack(Component<ThrowingComponent>()));
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_InTree_DetailsOnShowsDetails",
                    H.FindTextContaining("child render boom") is not null && H.FindText(ErrorFallback.SafeMessage) is null);
            }
        });
    }

    internal class DetailsHidden_HostHidesDetails(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(null, async () =>
        {
            using (ErrorFallback.OverrideDetails(false))
            {
                var host = H.CreateHost();
                host.Mount(_ => throw new InvalidOperationException("root boom"));
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_Root_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
                H.Check("RenderErrorHandler_DetailsHidden_Root_NoDetails",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("root boom") is null);

                var control = new ReactorHostControl();
                H.SetContent(control);
                control.Mount(_ => throw new InvalidOperationException("control root boom"));
                await Harness.Render(50);

                H.Check("RenderErrorHandler_DetailsHidden_HostControl_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
                H.Check("RenderErrorHandler_DetailsHidden_HostControl_NoDetails",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("control root boom") is null);
                H.SetContent(null);
                control.Dispose();

                // The handler stops supplying a fallback after an app fallback was shown: the
                // built-in panel that replaces (and releases) it is the neutral one too.
                CountingFallback.Mounts = CountingFallback.Unmounts = 0;
                bool useAppFallback = true;
                var switching = H.CreateHost();
                switching.RenderErrorHandler = _ => useAppFallback ? Component<CountingFallback>() : null;
                switching.Mount(_ => throw new InvalidOperationException("switching fallback boom"));
                await Harness.Render();
                useAppFallback = false;
                switching.RequestRender();
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_AfterApp_AppFallbackReleased",
                    CountingFallback.Mounts == 1 && CountingFallback.Unmounts == 1,
                    $"mounts={CountingFallback.Mounts} unmounts={CountingFallback.Unmounts}");
                H.Check("RenderErrorHandler_DetailsHidden_AfterApp_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
                H.Check("RenderErrorHandler_DetailsHidden_AfterApp_NoDetails",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("switching fallback boom") is null);
            }

            using (ErrorFallback.OverrideDetails(true))
            {
                var detailed = H.CreateHost();
                detailed.Mount(_ => throw new InvalidOperationException("root boom"));
                await Harness.Render();

                H.Check("RenderErrorHandler_DetailsHidden_Root_DetailsOnShowsDetails",
                    H.FindTextContaining("root boom") is not null && H.FindText(ErrorFallback.SafeMessage) is null);
            }
        });
    }

    internal class ThrowingHandler_FailsClosed(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => throw new InvalidOperationException("handler bug");
            host.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render();

            // A configured handler means "keep exception text off screen": its failure must
            // not fall back to the detailed built-in placeholder.
            H.Check("RenderErrorHandler_ThrowingHandler_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
            H.Check("RenderErrorHandler_ThrowingHandler_NoDetails",
                H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("child render boom") is null);

            var root = H.CreateHost();
            root.RenderErrorHandler = e => { e.Propagate(); throw new InvalidOperationException("handler bug"); };
            root.Mount(_ => throw new InvalidOperationException("root boom"));
            await Harness.Render();

            // Propagate() followed by a throw is cancelled: neutral panel, no crash.
            H.Check("RenderErrorHandler_ThrowingHandler_Root_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
            H.Check("RenderErrorHandler_ThrowingHandler_Root_NoDetails",
                H.FindTextContaining(BuiltInMarker) is null && H.FindTextContaining("root boom") is null);
        }
    }

    internal class ThrowingFallback_FailsClosed(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            // The app's fallback itself throws: it must degrade to the neutral placeholder
            // instead of re-entering the handler (which would loop) or showing details.
            host.RenderErrorHandler = Recording(log, _ => Component<ThrowingComponent>());
            host.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render();

            H.Check("RenderErrorHandler_ThrowingFallback_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
            H.Check("RenderErrorHandler_ThrowingFallback_NoDetails", H.FindTextContaining(BuiltInMarker) is null);
            H.Check("RenderErrorHandler_ThrowingFallback_HandlerCalledOnce", log.Count == 1, Sources(log));

            log.Clear();
            var root = H.CreateHost();
            root.RenderErrorHandler = Recording(log, _ => Component<ThrowingComponent>());
            root.Mount(_ => throw new InvalidOperationException("root boom"));
            await Harness.Render();

            H.Check("RenderErrorHandler_ThrowingFallback_Root_NeutralShown", H.FindText(ErrorFallback.SafeMessage) is not null);
            H.Check("RenderErrorHandler_ThrowingFallback_Root_NoDetails", H.FindTextContaining(BuiltInMarker) is null);
            H.Check("RenderErrorHandler_ThrowingFallback_Root_HandlerCalledOnce", log.Count == 1, Sources(log));
        }
    }

    // ── In-tree: RenderEachTime / Memo children (their own mount catch sites) ──

    internal class FuncAndMemoChildren(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}:{e.Exception.Message}"));
            host.Mount(_ => VStack(
                RenderEachTime(_ => throw new InvalidOperationException("func boom")),
                Memo(_ => throw new InvalidOperationException("memo boom"), "dep"),
                RenderEachTime(ctx =>
                {
                    ctx.UseEffect(() => throw new InvalidOperationException("func effect boom"));
                    return TextBlock("FuncEffectRendered");
                })));
            await Harness.Render();

            H.Check("RenderErrorHandler_FuncChild_CustomShown",
                H.FindText("Custom:ComponentRender:func boom") is not null, Sources(log));
            H.Check("RenderErrorHandler_MemoChild_CustomShown",
                H.FindText("Custom:ComponentRender:memo boom") is not null, Sources(log));
            H.Check("RenderErrorHandler_FuncChildEffect_CustomShown",
                H.FindText("Custom:Effects:func effect boom") is not null, Sources(log));
            H.Check("RenderErrorHandler_FuncMemo_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
        }
    }

    // ── Host level: reconcile phase ─────────────────────────────────────────

    internal class Reconcile_SourceReconcile(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            // The root render succeeds; mounting its element throws inside Reconcile.
            host.Mount(_ => TextBlock("NeverShown").Set(_ => throw new InvalidOperationException("reconcile boom")));
            await Harness.Render();

            H.Check("RenderErrorHandler_Reconcile_CustomShown",
                H.FindText("Custom:Reconcile") is not null, Sources(log));
            H.Check("RenderErrorHandler_Reconcile_HostLevel",
                log.Count >= 1 && log[0].IsHostLevel && log[0].Exception.Message == "reconcile boom", Sources(log));
            H.Check("RenderErrorHandler_Reconcile_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
        }
    }

    // ── Host level: overlay wrapper path ────────────────────────────────────

    internal class OverlayWrapper_TakesFallback(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var prev = ReactorFeatureFlags.HighlightReconcileChanges;
            try
            {
                ReactorFeatureFlags.HighlightReconcileChanges = true;
                bool shouldThrow = false;
                var host = H.CreateHost();
                host.RenderErrorHandler = e => TextBlock($"Custom:{e.Source}");
                host.Mount(_ => shouldThrow ? throw new InvalidOperationException("overlay boom") : TextBlock("OverlayHealthy"));
                await Harness.Render();
                H.Check("RenderErrorHandler_Overlay_WrapperInstalled", host.ContentTarget?.Child is WinUI.Grid,
                    host.ContentTarget?.Child?.GetType().Name ?? "null");

                shouldThrow = true;
                host.RequestRender();
                await Harness.Render();

                H.Check("RenderErrorHandler_Overlay_CustomShown", H.FindText("Custom:RootRender") is not null);
                // The fallback went into the wrapper's content slot, not over the wrapper.
                H.Check("RenderErrorHandler_Overlay_WrapperKept", host.ContentTarget?.Child is WinUI.Grid,
                    host.ContentTarget?.Child?.GetType().Name ?? "null");
            }
            finally
            {
                ReactorFeatureFlags.HighlightReconcileChanges = prev;
            }
        }
    }

    // ── In-tree: child update ───────────────────────────────────────────────

    private sealed class ToggleThrowComponent : Component<bool>
    {
        public override Element Render() =>
            Props ? throw new InvalidOperationException("child update boom") : TextBlock("ChildHealthy");
    }

    // Exercises the update-path catch (Reconciler.ReconcileComponent), not the mount one:
    // the child mounts healthy and only throws when re-rendered with new props.
    internal class ChildUpdate_CustomFallback(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            bool shouldThrow = false;
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            host.Mount(_ => VStack(
                Component<ToggleThrowComponent, bool>(shouldThrow),
                Button("Break", () => { shouldThrow = true; host.RequestRender(); })));
            await Harness.Render();
            H.Check("RenderErrorHandler_ChildUpdate_InitiallyHealthy",
                H.FindText("ChildHealthy") is not null && log.Count == 0, Sources(log));

            H.ClickButton("Break");
            await Harness.Render();

            H.Check("RenderErrorHandler_ChildUpdate_CustomShown",
                H.FindText("Custom:ComponentRender") is not null, Sources(log));
            H.Check("RenderErrorHandler_ChildUpdate_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
            H.Check("RenderErrorHandler_ChildUpdate_Context",
                log.Count == 1 && log[0].ComponentName == nameof(ToggleThrowComponent)
                && log[0].Exception.Message == "child update boom", Sources(log));
        }
    }

    // ── In-tree: child effect ───────────────────────────────────────────────

    internal class ChildEffect_SourceEffects(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            host.Mount(_ => VStack(Component<ThrowingEffectComponent>()));
            await Harness.Render();

            H.Check("RenderErrorHandler_ChildEffect_CustomShown",
                H.FindText("Custom:Effects") is not null, Sources(log));
            H.Check("RenderErrorHandler_ChildEffect_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
        }
    }

    // ── Host level: root render, root effect, recovery ──────────────────────

    internal class RootRender_CustomFallbackAndRecovery(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            bool shouldThrow = true;
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => VStack(
                TextBlock($"Custom:{e.Source}"),
                Button("Retry", () => { shouldThrow = false; host.RequestRender(); })));
            host.Mount(_ => shouldThrow
                ? throw new InvalidOperationException("root boom")
                : TextBlock("Healthy"));
            await Harness.Render();

            H.Check("RenderErrorHandler_RootRender_CustomShown",
                H.FindText("Custom:RootRender") is not null, Sources(log));
            H.Check("RenderErrorHandler_RootRender_HostLevel", log.Count >= 1 && log[0].IsHostLevel, Sources(log));
            H.Check("RenderErrorHandler_RootRender_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);

            // The app fallback is a live Reactor tree: its Button works, and the next good
            // render reconciles away from it.
            H.ClickButton("Retry");
            await Harness.Render();

            H.Check("RenderErrorHandler_RootRender_Recovered", H.FindText("Healthy") is not null);
            H.Check("RenderErrorHandler_RootRender_FallbackGone", H.FindText("Custom:RootRender") is null);
        }
    }

    internal class RootEffect_SourceEffects(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            host.Mount(ctx =>
            {
                ctx.UseEffect(() => throw new InvalidOperationException("root effect boom"));
                return TextBlock("RootRendered");
            });
            await Harness.Render();

            H.Check("RenderErrorHandler_RootEffect_CustomShown",
                H.FindText("Custom:Effects") is not null, Sources(log));
            H.Check("RenderErrorHandler_RootEffect_HostLevel",
                log.Count >= 1 && log[0].IsHostLevel && log[0].Source == RenderErrorSource.Effects, Sources(log));
            H.Check("RenderErrorHandler_RootEffect_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);
        }
    }

    // ── Resolution: app default vs host override ────────────────────────────

    internal class AppDefault_And_HostOverride(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(_ => TextBlock("FromDefault"), async () =>
        {
            var host = H.CreateHost();
            H.Check("RenderErrorHandler_Default_Effective", host.EffectiveRenderErrorHandler is not null);
            host.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render();
            H.Check("RenderErrorHandler_Default_Used", H.FindText("FromDefault") is not null);
            H.Check("RenderErrorHandler_Default_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);

            var overridden = H.CreateHost();
            overridden.RenderErrorHandler = _ => TextBlock("FromHost");
            overridden.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render();
            H.Check("RenderErrorHandler_Override_Wins", H.FindText("FromHost") is not null);
            H.Check("RenderErrorHandler_Override_DefaultNotUsed", H.FindText("FromDefault") is null);
        });
    }

    internal class HostControl_Override(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(_ => TextBlock("FromDefault"), async () =>
        {
            var control = new ReactorHostControl();
            control.RenderErrorHandler = e => TextBlock($"FromControl:{e.Source}");
            H.SetContent(control);
            control.Mount(_ => VStack(Component<ThrowingComponent>()));
            await Harness.Render(50);

            H.Check("RenderErrorHandler_HostControl_OverrideShown",
                H.FindText("FromControl:ComponentRender") is not null);
            H.Check("RenderErrorHandler_HostControl_NoBuiltIn", H.FindTextContaining(BuiltInMarker) is null);

            control.RenderErrorHandler = null;
            control.Mount(_ => throw new InvalidOperationException("control root boom"));
            await Harness.Render(50);
            H.Check("RenderErrorHandler_HostControl_FallsBackToDefault", H.FindText("FromDefault") is not null);
            H.SetContent(null);
            control.Dispose();

            // Root effect (host-level Effects source) and dispose cleanups on the control.
            var log = new List<RenderError>();
            var effectControl = new ReactorHostControl { RenderErrorHandler = Recording(log, e => TextBlock($"FromControl:{e.Source}")) };
            H.SetContent(effectControl);
            effectControl.Mount(ctx =>
            {
                ctx.UseEffect(() => throw new InvalidOperationException("control effect boom"));
                return TextBlock("ControlEffectRendered");
            });
            await Harness.Render(50);
            H.Check("RenderErrorHandler_HostControl_RootEffect",
                H.FindText("FromControl:Effects") is not null && log.Count >= 1 && log[0].IsHostLevel, Sources(log));
            H.SetContent(null);
            effectControl.Dispose();

            log.Clear();
            var cleanupControl = new ReactorHostControl { RenderErrorHandler = Recording(log, _ => null) };
            H.SetContent(cleanupControl);
            cleanupControl.Mount(ctx =>
            {
                ctx.UseEffect(() => () => throw new InvalidOperationException("control cleanup boom"));
                return VStack(Component<ThrowingCleanupComponent>());
            });
            await Harness.Render(50);
            H.SetContent(null);
            Exception? escaped = null;
            try { cleanupControl.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }
            H.Check("RenderErrorHandler_HostControl_Dispose_NoThrow", escaped is null, escaped?.Message ?? "");
            H.Check("RenderErrorHandler_HostControl_Dispose_BothReported",
                log.Any(e => e.Source == RenderErrorSource.Cleanup && e.IsHostLevel && e.Exception.Message == "control cleanup boom")
                && log.Any(e => e.Source == RenderErrorSource.Cleanup && !e.IsHostLevel && e.Exception.Message == "child cleanup boom"),
                Sources(log));
        });
    }

    // ── Propagate ───────────────────────────────────────────────────────────

    internal class Propagate_HandledByApp(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var unhandled = new List<Exception>();
            return WithUnhandledCallback(ex => { unhandled.Add(ex); return true; }, async () =>
            {
                var host = H.CreateHost();
                host.RenderErrorHandler = e => { e.Propagate(); return TextBlock("IgnoredBecausePropagated"); };
                host.Mount(_ => VStack(Component<ThrowingComponent>(), TextBlock("PropagateSibling")));
                await Harness.Render();

                H.Check("RenderErrorHandler_Propagate_InTree_Reported",
                    unhandled.Count == 1 && unhandled[0].Message == "child render boom", $"count={unhandled.Count}");
                H.Check("RenderErrorHandler_Propagate_InTree_NoFallback",
                    H.FindTextContaining(BuiltInMarker) is null && H.FindText("IgnoredBecausePropagated") is null);
                H.Check("RenderErrorHandler_Propagate_InTree_SiblingIntact", H.FindText("PropagateSibling") is not null);

                // A child's effect runs after the commit, and its failure still goes the same way.
                unhandled.Clear();
                host.Mount(_ => VStack(Component<ThrowingEffectComponent>(), TextBlock("PropagateEffectSibling")));
                await Harness.Render();
                H.Check("RenderErrorHandler_Propagate_ChildEffect",
                    unhandled.Count == 1 && unhandled[0].Message == "child effect boom"
                    && H.FindText("EffectChildRendered") is null && H.FindText("IgnoredBecausePropagated") is null
                    && H.FindText("PropagateEffectSibling") is not null, $"count={unhandled.Count}");

                unhandled.Clear();
                var root = H.CreateHost();
                root.RenderErrorHandler = e => { e.Propagate(); return null; };
                root.Mount(_ => throw new InvalidOperationException("root propagate boom"));
                await Harness.Render();

                H.Check("RenderErrorHandler_Propagate_Root_Reported",
                    unhandled.Count == 1 && unhandled[0].Message == "root propagate boom", $"count={unhandled.Count}");
                H.Check("RenderErrorHandler_Propagate_Root_NoFallback", H.FindTextContaining(BuiltInMarker) is null);
            });
        }
    }

    // ── Theme listener follows the fallback ─────────────────────────────────

    // A ThemeRef-bound fallback must re-render on theme changes, so the fallback that replaces
    // a successfully rendered root has to take over the ActualThemeChanged subscription. Each
    // re-render re-runs the throwing root, so the handler's call count is the oracle: with the
    // listener left on the detached old root, flipping the theme re-renders nothing.
    internal class FallbackTakesThemeListener(Harness h) : SelfTestFixtureBase(h)
    {
        private static ElementTheme Opposite(FrameworkElement fe) =>
            fe.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;

        public override async Task RunAsync()
        {
            // ReactorHostControl
            int controlCalls = 0;
            var control = new ReactorHostControl { RenderErrorHandler = _ => { controlCalls++; return TextBlock("ControlThemedFallback"); } };
            H.SetContent(control);
            control.Mount(_ => TextBlock("ControlThemeHealthy"));
            await Harness.Render(50);
            control.Mount(_ => throw new InvalidOperationException("control theme boom"));
            await Harness.Render(50);
            H.Check("RenderErrorHandler_Theme_HostControl_FallbackShown",
                H.FindText("ControlThemedFallback") is not null && controlCalls == 1, $"calls={controlCalls}");

            control.RequestedTheme = Opposite(control);
            await Harness.Render(100);
            H.Check("RenderErrorHandler_Theme_HostControl_Rerendered", controlCalls >= 2, $"calls={controlCalls}");
            H.SetContent(null);
            control.Dispose();

            // ReactorHost (renders into the harness's shared ContentTarget; restore its theme)
            var target = H.CreateHost().ContentTarget;
            var previousTheme = target?.RequestedTheme ?? ElementTheme.Default;
            try
            {
                int hostCalls = 0;
                bool shouldThrow = false;
                var host = H.CreateHost();
                host.RenderErrorHandler = _ => { hostCalls++; return TextBlock("HostThemedFallback"); };
                host.Mount(_ => shouldThrow ? throw new InvalidOperationException("host theme boom") : TextBlock("HostThemeHealthy"));
                await Harness.Render();
                shouldThrow = true;
                host.RequestRender();
                await Harness.Render();
                H.Check("RenderErrorHandler_Theme_Host_FallbackShown",
                    H.FindText("HostThemedFallback") is not null && hostCalls == 1, $"calls={hostCalls}");

                if (target is not null)
                {
                    target.RequestedTheme = Opposite(target);
                    await Harness.Render(100);
                }
                H.Check("RenderErrorHandler_Theme_Host_Rerendered", hostCalls >= 2, $"calls={hostCalls}");
            }
            finally
            {
                if (target is not null) target.RequestedTheme = previousTheme;
            }
        }
    }

    // ── Dispose cleanups ────────────────────────────────────────────────────

    internal class DisposeCleanup_Reported(Harness h) : SelfTestFixtureBase(h)
    {
        private static async Task<(Window Window, ReactorHost Host)> MountOnOwnWindow(RenderErrorHandler? handler)
        {
            // Own window so disposing the host leaves the harness host alone (see HostDispose).
            var window = new Window { Title = "RenderErrorHandler Dispose" };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            window.Activate();
            var host = new ReactorHost(window) { RenderErrorHandler = handler };
            host.Mount(ctx =>
            {
                ctx.UseEffect(() => () => throw new InvalidOperationException("root cleanup boom"));
                return VStack(Component<ThrowingCleanupComponent>());
            });
            await Task.Delay(150);
            await Harness.Render();
            return (window, host);
        }

        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var (window, host) = await MountOnOwnWindow(Recording(log, _ => TextBlock("ignored")));
            Exception? escaped = null;
            try { host.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }
            window.Close();

            H.Check("RenderErrorHandler_Dispose_NoThrow", escaped is null, escaped?.Message ?? "");
            H.Check("RenderErrorHandler_Dispose_RootCleanupReported",
                log.Any(e => e.Source == RenderErrorSource.Cleanup && e.IsHostLevel
                    && e.Exception.Message == "root cleanup boom"), Sources(log));
            H.Check("RenderErrorHandler_Dispose_ChildCleanupReported",
                log.Any(e => e.Source == RenderErrorSource.Cleanup && !e.IsHostLevel
                    && e.Exception.Message == "child cleanup boom"), Sources(log));

            // Differential: with no handler anywhere the pre-#1291 behavior (escape) is kept.
            await WithDefault(null, async () =>
            {
                var (window2, host2) = await MountOnOwnWindow(null);
                Exception? escaped2 = null;
                try { host2.Dispose(); } catch (InvalidOperationException ex) { escaped2 = ex; }
                window2.Close();
                H.Check("RenderErrorHandler_Dispose_NoHandler_Escapes", escaped2?.Message == "root cleanup boom",
                    escaped2?.Message ?? "(nothing escaped)");
            });

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterRenderErrorDispose"));
            await Harness.Render();
            H.Check("RenderErrorHandler_Dispose_NewHostWorks", H.FindText("AfterRenderErrorDispose") is not null);
        }
    }

    // ── Dispose: several propagating cleanups ───────────────────────────────

    // Two cleanups in one child both propagate and the app declines both. Disposal must leave
    // with the first one *and* finish tearing the host down: only one exception is rethrown,
    // and the rest of Dispose must still run.
    internal class Dispose_TwoPropagatingCleanups(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithUnhandledCallback(_ => false, async () =>
        {
            var window = new Window { Title = "RenderErrorHandler Two Cleanups" };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            window.Activate();
            var reported = new List<string>();
            var host = new ReactorHost(window)
            {
                RenderErrorHandler = e => { reported.Add(e.Exception.Message); e.Propagate(); return null; },
            };
            host.Mount(_ => VStack(Component<TwoThrowingCleanupsComponent>()));
            await Task.Delay(150);
            await Harness.Render();

            Exception? escaped = null;
            try { host.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }
            window.Close();

            H.Check("RenderErrorHandler_TwoCleanups_BothReported",
                reported.SequenceEqual(new[] { "child cleanup 1", "child cleanup 2" }), string.Join(",", reported));
            H.Check("RenderErrorHandler_TwoCleanups_FirstRethrown", escaped?.Message == "child cleanup 1",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_TwoCleanups_TeardownCompleted", host.CurrentControl is null,
                host.CurrentControl?.GetType().Name ?? "null");

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterTwoCleanups"));
            await Harness.Render();
            H.Check("RenderErrorHandler_TwoCleanups_NewHostWorks", H.FindText("AfterTwoCleanups") is not null);
        });
    }

    // A root cleanup propagates (the app declines it). The reconciler must still be disposed,
    // so every child cleanup runs, before the host rethrows. Both host kinds.
    internal class Dispose_RootPropagationStillRunsChildCleanups(Harness h) : SelfTestFixtureBase(h)
    {
        private static Element Root(RenderContext ctx)
        {
            ctx.UseEffect(() => () => throw new InvalidOperationException("root cleanup propagates"));
            return VStack(Component<CleanupFlagComponent>());
        }

        public override Task RunAsync() => WithUnhandledCallback(_ => false, async () =>
        {
            RenderErrorHandler propagate = e => { e.Propagate(); return null; };

            // ReactorHost
            var window = new Window { Title = "RenderErrorHandler Root Propagation" };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            window.Activate();
            CleanupFlagComponent.CleanupRuns = 0;
            var host = new ReactorHost(window) { RenderErrorHandler = propagate };
            host.Mount(Root);
            await Task.Delay(150);
            await Harness.Render();
            Exception? escaped = null;
            try { host.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }
            window.Close();
            H.Check("RenderErrorHandler_RootPropagation_Host_Rethrown", escaped?.Message == "root cleanup propagates",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_RootPropagation_Host_ChildCleanupRan", CleanupFlagComponent.CleanupRuns == 1,
                $"runs={CleanupFlagComponent.CleanupRuns}");

            // ReactorHostControl
            CleanupFlagComponent.CleanupRuns = 0;
            var control = new ReactorHostControl { RenderErrorHandler = propagate };
            H.SetContent(control);
            control.Mount(Root);
            await Harness.Render(50);
            H.SetContent(null);
            Exception? escaped2 = null;
            try { control.Dispose(); } catch (InvalidOperationException ex) { escaped2 = ex; }
            H.Check("RenderErrorHandler_RootPropagation_Control_Rethrown", escaped2?.Message == "root cleanup propagates",
                escaped2?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_RootPropagation_Control_ChildCleanupRan", CleanupFlagComponent.CleanupRuns == 1,
                $"runs={CleanupFlagComponent.CleanupRuns}");

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterRootPropagation"));
            await Harness.Render();
            H.Check("RenderErrorHandler_RootPropagation_NewHostWorks", H.FindText("AfterRootPropagation") is not null);
        });
    }

    // A declined exception from a nested frame started by an outer cleanup is not caught by
    // the outer host's cleanup isolation and re-reported as its own; it still escapes Dispose.
    internal class Dispose_NestedDeclinedPassesOuterIsolation(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithUnhandledCallback(_ => false, async () =>
        {
            var window = new Window { Title = "RenderErrorHandler Nested Declined Outer" };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            window.Activate();
            var nestedWindow = new Window { Title = "RenderErrorHandler Nested Declined Inner" };
            nestedWindow.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            nestedWindow.Activate();
            NestedPropagatingHostCleanupComponent.NestedHost = null;
            var outerLog = new List<string>();
            // Report-only outer handler: it would swallow a cleanup failure it is handed.
            var host = new ReactorHost(window) { RenderErrorHandler = e => { outerLog.Add(e.Exception.Message); return null; } };
            host.Mount(_ => VStack(Component<NestedPropagatingHostCleanupComponent, Window>(nestedWindow)));
            await Task.Delay(150);
            await Harness.Render();

            Exception? escaped = null;
            try { host.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }

            H.Check("RenderErrorHandler_NestedDeclined_NotReportedByOuter", outerLog.Count == 0, string.Join(",", outerLog));
            H.Check("RenderErrorHandler_NestedDeclined_Escapes", escaped?.Message == "nested render declined",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_NestedDeclined_TeardownCompleted", host.CurrentControl is null,
                host.CurrentControl?.GetType().Name ?? "null");

            NestedPropagatingHostCleanupComponent.NestedHost?.Dispose();
            NestedPropagatingHostCleanupComponent.NestedHost = null;
            window.Close();
            nestedWindow.Close();

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterNestedDeclined"));
            await Harness.Render();
            H.Check("RenderErrorHandler_NestedDeclined_NewHostWorks", H.FindText("AfterNestedDeclined") is not null);
        });
    }

    // ── Host fallback lifecycle ─────────────────────────────────────────────

    // A user ErrorBoundary does not take an exception the app already declined via
    // Propagate() in nested Reactor work; it keeps going out. The outer host's first render
    // runs inline, so the escape is observable at Mount.
    internal class Boundary_DoesNotCatchDeclinedPropagation(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithUnhandledCallback(_ => false, async () =>
        {
            var nestedWindow = new Window { Title = "RenderErrorHandler Boundary Nested" };
            nestedWindow.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            nestedWindow.Activate();
            var created = new List<ReactorHost>();
            var host = H.CreateHost();
            Exception? escaped = null;
            try
            {
                host.Mount(_ => ErrorBoundary(
                    Component<NestedPropagatingRenderComponent, NestedRenderProps>(new NestedRenderProps(nestedWindow, created)),
                    TextBlock("BoundaryCaughtDeclined")));
            }
            catch (InvalidOperationException ex) { escaped = ex; }
            await Harness.Render();

            H.Check("RenderErrorHandler_Boundary_DeclinedEscapes", escaped?.Message == "nested render declined in boundary",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_Boundary_FallbackNotShown", H.FindText("BoundaryCaughtDeclined") is null);

            foreach (var nested in created)
                nested.Dispose();
            nestedWindow.Close();

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterBoundaryDeclined"));
            await Harness.Render();
            H.Check("RenderErrorHandler_Boundary_NewHostWorks", H.FindText("AfterBoundaryDeclined") is not null);
        });
    }

    // Outcomes that show no Reactor tree move the theme listener off the released root: onto
    // the neutral panel (so a theme flip re-renders and the root can recover), or nowhere
    // when there is no content.
    internal class HostFallback_NoTreeOutcomesMoveThemeListener(Harness h) : SelfTestFixtureBase(h)
    {
        private static ElementTheme Opposite(FrameworkElement fe) =>
            fe.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;

        public override Task RunAsync() => WithUnhandledCallback(_ => true, async () =>
        {
            // ReactorHostControl, throwing handler: listener moves to the neutral panel.
            int calls = 0;
            var control = new ReactorHostControl { RenderErrorHandler = _ => { calls++; throw new InvalidOperationException("handler bug"); } };
            H.SetContent(control);
            control.Mount(_ => TextBlock("ControlListenerHealthy"));
            await Harness.Render(50);
            var healthyRoot = control.ThemeListenerElement;
            control.Mount(_ => throw new InvalidOperationException("control listener boom"));
            await Harness.Render(50);
            H.Check("RenderErrorHandler_Listener_Control_MovedOffReleasedRoot",
                control.ThemeListenerElement is not null && !ReferenceEquals(control.ThemeListenerElement, healthyRoot)
                && H.FindText(ErrorFallback.SafeMessage) is not null,
                control.ThemeListenerElement?.GetType().Name ?? "null");
            control.RequestedTheme = Opposite(control);
            await Harness.Render(100);
            H.Check("RenderErrorHandler_Listener_Control_NeutralPanelRerenders", calls >= 2, $"calls={calls}");
            H.SetContent(null);
            control.Dispose();

            // ReactorHostControl, handled Propagate(): no content, listener detached.
            var propagating = new ReactorHostControl { RenderErrorHandler = e => { e.Propagate(); return null; } };
            H.SetContent(propagating);
            propagating.Mount(_ => TextBlock("PropagateListenerHealthy"));
            await Harness.Render(50);
            propagating.Mount(_ => throw new InvalidOperationException("propagate listener boom"));
            await Harness.Render(50);
            H.Check("RenderErrorHandler_Listener_Control_DetachedOnPropagate", propagating.ThemeListenerElement is null,
                propagating.ThemeListenerElement?.GetType().Name ?? "null");
            H.SetContent(null);
            propagating.Dispose();

            // ReactorHost, handled Propagate(): listener detached as well.
            bool shouldThrow = false;
            var host = H.CreateHost();
            host.RenderErrorHandler = e => { e.Propagate(); return null; };
            host.Mount(_ => shouldThrow ? throw new InvalidOperationException("host listener boom") : TextBlock("HostListenerHealthy"));
            await Harness.Render();
            shouldThrow = true;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_Listener_Host_DetachedOnPropagate", host.ThemeListenerElement is null,
                host.ThemeListenerElement?.GetType().Name ?? "null");
        });
    }

    // A failed OpenWindow (its synchronous first render propagates and the app declines)
    // cleans the window up before rethrowing. That cleanup must not clear the "already
    // offered" mark, so Application.UnhandledException would not ask the app a second time.
    internal class OpenWindow_FailedOpenKeepsDeclinedMark(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            if (ReactorApp.UIDispatcher is null)
                ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
            int offered = 0;
            await WithUnhandledCallback(_ => { offered++; return false; }, () =>
            {
                Exception? escaped = null;
                try
                {
                    ReactorApp.OpenWindow(
                        new WindowSpec
                        {
                            Title = "RenderErrorHandler Failed Open",
                            Width = 300,
                            Height = 200,
                            RenderErrorHandler = e => { e.Propagate(); return null; },
                        },
                        (Func<RenderContext, Element>)(_ => throw new InvalidOperationException("failed open declined")));
                }
                catch (InvalidOperationException ex) { escaped = ex; }

                H.Check("RenderErrorHandler_FailedOpen_Rethrown", escaped?.Message == "failed open declined",
                    escaped?.Message ?? "(nothing escaped)");
                H.Check("RenderErrorHandler_FailedOpen_OfferedOnce", offered == 1, $"offered={offered}");
                H.Check("RenderErrorHandler_FailedOpen_MarkPreserved",
                    escaped is not null && RenderErrorDispatch.TryConsumeDeclined(escaped));
                return Task.CompletedTask;
            });
            await Task.Delay(80);
        }
    }

    // A child window opened by UseOpenWindow whose first render propagates (declined) is not
    // swallowed by the hook's "no XAML application" fallback; it keeps going out. The outer
    // host's first render runs inline, so the escape is observable at Mount.
    internal class UseOpenWindow_DoesNotSwallowDeclinedPropagation(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            if (ReactorApp.UIDispatcher is null)
                ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
            await WithUnhandledCallback(_ => false, async () =>
            {
                var spec = new WindowSpec
                {
                    Title = "RenderErrorHandler UseOpenWindow",
                    Width = 300,
                    Height = 200,
                    RenderErrorHandler = e => { e.Propagate(); return null; },
                };
                var host = H.CreateHost();
                Exception? escaped = null;
                try
                {
                    host.Mount(ctx =>
                    {
                        var opened = ctx.UseOpenWindow(new WindowKey("render-error-use-open-window"), spec,
                            () => new ThrowingComponent());
                        return TextBlock(opened is null ? "UseOpenWindowSwallowed" : "UseOpenWindowOpened");
                    });
                }
                catch (InvalidOperationException ex) { escaped = ex; }
                await Harness.Render();

                H.Check("RenderErrorHandler_UseOpenWindow_DeclinedEscapes", escaped?.Message == "child render boom",
                    escaped?.Message ?? "(nothing escaped)");
                H.Check("RenderErrorHandler_UseOpenWindow_NotSwallowed", H.FindText("UseOpenWindowSwallowed") is null);

                var next = H.CreateHost();
                next.Mount(_ => TextBlock("AfterUseOpenWindow"));
                await Harness.Render();
                H.Check("RenderErrorHandler_UseOpenWindow_NewHostWorks", H.FindText("AfterUseOpenWindow") is not null);
            });
        }
    }

    // A root *component*'s effect failure carries its name, like a child effect failure.
    internal class RootEffect_ReportsComponentName(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new List<RenderError>();
            var host = H.CreateHost();
            host.RenderErrorHandler = Recording(log, e => TextBlock($"Custom:{e.Source}"));
            host.Mount(new RootEffectComponent());
            await Harness.Render();

            H.Check("RenderErrorHandler_RootEffect_ComponentName",
                log.Count >= 1 && log[0].Source == RenderErrorSource.Effects && log[0].IsHostLevel
                && log[0].ComponentName == nameof(RootEffectComponent), Sources(log) + " name=" + (log.Count > 0 ? log[0].ComponentName : ""));
        }
    }

    // Outcomes that show no Reactor tree (a handled Propagate(), a throwing handler) still
    // unmount the tree they replace, so its components and effect cleanups are not retained.
    internal class HostFallback_NoTreeOutcomesReleaseCurrentTree(Harness h) : SelfTestFixtureBase(h)
    {
        private async Task<int> CleanupRunsAfterFailure(string label, RenderErrorHandler handler)
        {
            CleanupFlagComponent.CleanupRuns = 0;
            bool shouldThrow = false;
            var host = H.CreateHost();
            host.RenderErrorHandler = handler;
            host.Mount(_ => shouldThrow ? throw new InvalidOperationException("release boom") : VStack(Component<CleanupFlagComponent>()));
            await Harness.Render();
            shouldThrow = true;
            host.RequestRender();
            await Harness.Render();
            int runs = CleanupFlagComponent.CleanupRuns;

            // Recovery mounts a fresh tree; the released one is not unmounted a second time.
            shouldThrow = false;
            host.RequestRender();
            await Harness.Render();
            H.Check($"RenderErrorHandler_Release_{label}_RecoveryNoDoubleUnmount", CleanupFlagComponent.CleanupRuns == runs
                && H.FindText("CleanupFlagChild") is not null, $"runs={CleanupFlagComponent.CleanupRuns}");
            return runs;
        }

        public override Task RunAsync() => WithUnhandledCallback(_ => true, async () =>
        {
            int afterHandledPropagate = await CleanupRunsAfterFailure("HandledPropagate", e => { e.Propagate(); return null; });
            H.Check("RenderErrorHandler_Release_HandledPropagate", afterHandledPropagate == 1, $"runs={afterHandledPropagate}");

            int afterThrowingHandler = await CleanupRunsAfterFailure("ThrowingHandler", _ => throw new InvalidOperationException("handler bug"));
            H.Check("RenderErrorHandler_Release_ThrowingHandler", afterThrowingHandler == 1, $"runs={afterThrowingHandler}");
        });
    }

    // A standalone Reconciler (no host render loop) is its own outermost frame: a declined
    // propagation must not leave markers that make a later throw of the same instance
    // bypass the handler.
    internal class StandaloneReconcile_DoesNotLeakPropagation(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithUnhandledCallback(_ => false, () =>
        {
            int handled = 0;
            return WithDefault(e => { handled++; e.Propagate(); return null; }, () =>
            {
                for (int pass = 1; pass <= 2; pass++)
                {
                    using var reconciler = new Reconciler();
                    Exception? escaped = null;
                    try { reconciler.Reconcile(null, VStack(Component<SameInstanceThrower>()), null, () => { }); }
                    catch (InvalidOperationException ex) { escaped = ex; }
                    H.Check($"RenderErrorHandler_Standalone_Pass{pass}_Propagated",
                        ReferenceEquals(escaped, SameInstanceThrower.Instance), escaped?.Message ?? "(nothing escaped)");
                }
                H.Check("RenderErrorHandler_Standalone_HandlerSawBothPasses", handled == 2, $"handled={handled}");

                // The public Mount entry point is an outermost frame too: two direct mounts of
                // the same throwing instance, with an unrelated Dispose in between, must each
                // reach the handler.
                handled = 0;
                using (var direct = new Reconciler())
                {
                    for (int pass = 1; pass <= 2; pass++)
                    {
                        Exception? escaped = null;
                        try { direct.Mount(VStack(Component<SameInstanceThrower>()), () => { }); }
                        catch (InvalidOperationException ex) { escaped = ex; }
                        H.Check($"RenderErrorHandler_StandaloneMount_Pass{pass}_Propagated",
                            ReferenceEquals(escaped, SameInstanceThrower.Instance), escaped?.Message ?? "(nothing escaped)");
                        if (pass == 1)
                            new Reconciler().Dispose();
                    }
                }
                H.Check("RenderErrorHandler_StandaloneMount_HandlerSawBothPasses", handled == 2, $"handled={handled}");

                // From an effect, which runs after the entry's own frame has closed.
                handled = 0;
                using (var effects = new Reconciler())
                {
                    int escapes = 0;
                    for (int pass = 1; pass <= 2; pass++)
                    {
                        try { effects.Mount(VStack(Component<SameInstanceEffectThrower>()), () => { }); }
                        catch (InvalidOperationException ex) when (ReferenceEquals(ex, SameInstanceThrower.Instance)) { escapes++; }
                    }
                    H.Check("RenderErrorHandler_StandaloneEffect_HandlerSawBothPasses", handled == 2 && escapes == 2,
                        $"handled={handled} escapes={escapes}");
                }
                return Task.CompletedTask;
            });
        });
    }

    // A component whose first effect opens a "subscription" and whose second effect throws:
    // it fails part-way through mounting, after a live resource exists.
    private sealed class PartialEffectComponent : Component
    {
        public static int LiveSubscriptions;

        public override Element Render()
        {
            UseEffect(() => { LiveSubscriptions++; return () => LiveSubscriptions--; }, Array.Empty<object>());
            UseEffect(() => throw new InvalidOperationException("second effect boom"), Array.Empty<object>());
            return TextBlock("PartialEffect");
        }
    }

    // A boundary child that fails part-way is discarded without ever being attached, so its
    // components must be rolled back (effect cleanups run) rather than left alive. Covers the
    // internal guard around an app fallback (host level, retried on every render) and an
    // ordinary user ErrorBoundary (mount, then retries on update).
    internal class Boundary_FailedChildIsRolledBack(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // App fallback that itself fails part-way, shown for a failing root.
            PartialEffectComponent.LiveSubscriptions = 0;
            bool shouldThrow = true;
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => Component<PartialEffectComponent>();
            host.Mount(_ => shouldThrow ? throw new InvalidOperationException("root boom") : TextBlock("RollbackRecovered"));
            await Harness.Render();
            H.Check("RenderErrorHandler_Rollback_Guard_FirstFailure", PartialEffectComponent.LiveSubscriptions == 0
                && H.FindText(ErrorFallback.SafeMessage) is not null,
                $"live={PartialEffectComponent.LiveSubscriptions}");

            for (int i = 0; i < 3; i++)
            {
                host.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_Rollback_Guard_RetriesDoNotAccumulate", PartialEffectComponent.LiveSubscriptions == 0,
                $"live={PartialEffectComponent.LiveSubscriptions}");

            shouldThrow = false;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_Rollback_Guard_Recovery", PartialEffectComponent.LiveSubscriptions == 0
                && H.FindText("RollbackRecovered") is not null,
                $"live={PartialEffectComponent.LiveSubscriptions}");

            // Ordinary user ErrorBoundary: mount, then retries on every re-render.
            PartialEffectComponent.LiveSubscriptions = 0;
            int renders = 0;
            var boundaryHost = H.CreateHost();
            boundaryHost.Mount(_ =>
            {
                renders++;
                return ErrorBoundary(Component<PartialEffectComponent>(), TextBlock($"BoundaryFallback{renders}"));
            });
            await Harness.Render();
            H.Check("RenderErrorHandler_Rollback_Boundary_Mount", PartialEffectComponent.LiveSubscriptions == 0
                && H.FindTextContaining("BoundaryFallback") is not null,
                $"live={PartialEffectComponent.LiveSubscriptions}");

            for (int i = 0; i < 3; i++)
            {
                boundaryHost.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_Rollback_Boundary_RetriesDoNotAccumulate",
                PartialEffectComponent.LiveSubscriptions == 0 && renders >= 4,
                $"live={PartialEffectComponent.LiveSubscriptions} renders={renders}");
        }
    }

    // Native-side counterpart of PartialEffectComponent: a control that starts a resource in
    // .OnMount and stops it in .OnUnmount, followed by a sibling component that throws.
    private static int s_nativeResources;
    private static void StartNativeResource(FrameworkElement _) => s_nativeResources++;
    private static void StopNativeResource(FrameworkElement _) => s_nativeResources--;

    private static Element NativeResourceThenThrow() => VStack(
        TextBlock("NativeResource").OnMount(StartNativeResource).OnUnmount(StopNativeResource),
        Component<ThrowingComponent>());

    // Rolling back a failed boundary child also stops native resources its completed controls
    // started (.OnUnmount), not only component effects.
    internal class Boundary_RollbackRunsOnUnmount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // App fallback for a failing root (the internal guard), first failure plus retries.
            s_nativeResources = 0;
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => NativeResourceThenThrow();
            host.Mount(_ => throw new InvalidOperationException("root boom"));
            await Harness.Render();
            H.Check("RenderErrorHandler_NativeRollback_Guard_FirstFailure", s_nativeResources == 0,
                $"live={s_nativeResources}");
            for (int i = 0; i < 3; i++)
            {
                host.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_NativeRollback_Guard_Retries", s_nativeResources == 0,
                $"live={s_nativeResources}");

            // Ordinary user ErrorBoundary, mount plus retries.
            s_nativeResources = 0;
            var boundaryHost = H.CreateHost();
            boundaryHost.Mount(_ => ErrorBoundary(NativeResourceThenThrow(), TextBlock("NativeBoundaryFallback")));
            await Harness.Render();
            for (int i = 0; i < 3; i++)
            {
                boundaryHost.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_NativeRollback_Boundary", s_nativeResources == 0
                && H.FindText("NativeBoundaryFallback") is not null,
                $"live={s_nativeResources}");
        }
    }

    // A finished control with interaction states (a registration only unmount removes)
    // followed by a sibling component that throws.
    private static Element InteractiveThenThrow() => VStack(
        Border(TextBlock("Interactive")).InteractionStates(s => s.PointerOver(opacity: 0.85f)),
        Component<ThrowingComponent>());

    // Rolling back a failed boundary child unmounts the subtrees that did finish, so every
    // native registration they made goes too, not only the ones the rollback record lists.
    // Interaction states live in a process-wide table, so a leak there grows with each retry.
    internal class Boundary_RollbackUnmountsCompletedSubtrees(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int baseline = InteractionStateApplier.InteractionTrackerCountForTests;

            // App fallback for a failing root (the internal guard), first failure plus retries.
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => InteractiveThenThrow();
            host.Mount(_ => throw new InvalidOperationException("root boom"));
            await Harness.Render();
            for (int i = 0; i < 3; i++)
            {
                host.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_SubtreeRollback_Guard", InteractionStateApplier.InteractionTrackerCountForTests == baseline,
                $"baseline={baseline} now={InteractionStateApplier.InteractionTrackerCountForTests}");

            // Ordinary user ErrorBoundary: mount, then retries (the update path, where the
            // failed retry is a fresh subtree, not part of the boundary's attached child).
            var boundaryHost = H.CreateHost();
            boundaryHost.Mount(_ => ErrorBoundary(InteractiveThenThrow(), TextBlock("InteractiveBoundaryFallback")));
            await Harness.Render();
            for (int i = 0; i < 3; i++)
            {
                boundaryHost.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_SubtreeRollback_Boundary",
                InteractionStateApplier.InteractionTrackerCountForTests == baseline && H.FindText("InteractiveBoundaryFallback") is not null,
                $"baseline={baseline} now={InteractionStateApplier.InteractionTrackerCountForTests}");

            // Retry that grows the attached child: the new control lands inside it, so the
            // boundary's own unmount of that child covers it and it is torn down exactly once.
            s_nativeResources = 0;
            bool fail = false;
            var growHost = H.CreateHost();
            growHost.Mount(_ => ErrorBoundary(
                fail
                    ? VStack(
                        TextBlock("GrowStable"),
                        Border(TextBlock("GrowNew")).InteractionStates(s => s.PointerOver(opacity: 0.85f))
                            .OnMount(StartNativeResource).OnUnmount(StopNativeResource),
                        Component<ThrowingComponent>())
                    : VStack(TextBlock("GrowStable")),
                TextBlock("GrowFallback")));
            await Harness.Render();
            fail = true;
            growHost.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_SubtreeRollback_AttachedOnce",
                InteractionStateApplier.InteractionTrackerCountForTests == baseline && s_nativeResources == 0
                    && H.FindText("GrowFallback") is not null,
                $"baseline={baseline} now={InteractionStateApplier.InteractionTrackerCountForTests} live={s_nativeResources}");
        }
    }

    // The fallback a boundary installs after its child failed is live content: rolling back
    // the failed child must not take it too. Its .OnUnmount (the oracle) runs only when it is
    // actually replaced, on mount and on update.
    internal class Boundary_RollbackKeepsInstalledFallback(Harness h) : SelfTestFixtureBase(h)
    {
        private static Element Fallback() =>
            TextBlock("KeptFallback").OnMount(StartNativeResource).OnUnmount(StopNativeResource);

        public override async Task RunAsync()
        {
            // Mount path: the child fails on first mount.
            s_nativeResources = 0;
            bool shouldThrow = true;
            var host = H.CreateHost();
            host.Mount(_ => ErrorBoundary(
                shouldThrow ? Component<ThrowingComponent>() : Border(TextBlock("KeptRecovered")), Fallback()));
            await Harness.Render();
            H.Check("RenderErrorHandler_KeepFallback_Mount", s_nativeResources == 1 && H.FindText("KeptFallback") is not null,
                $"live={s_nativeResources}");
            shouldThrow = false;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_KeepFallback_Mount_RecoveryReleases",
                s_nativeResources == 0 && H.FindText("KeptRecovered") is not null, $"live={s_nativeResources}");

            // Update path: a healthy child fails on a later render, then keeps failing.
            s_nativeResources = 0;
            shouldThrow = false;
            var updateHost = H.CreateHost();
            updateHost.Mount(_ => ErrorBoundary(
                shouldThrow ? Component<ThrowingComponent>() : TextBlock("KeptHealthy"), Fallback()));
            await Harness.Render();
            shouldThrow = true;
            updateHost.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_KeepFallback_Update", s_nativeResources == 1 && H.FindText("KeptFallback") is not null,
                $"live={s_nativeResources}");
            updateHost.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_KeepFallback_Update_Retry", s_nativeResources == 1, $"live={s_nativeResources}");
        }
    }
    // A fallback that replaces the tree also becomes the window's content for its
    // background-drag hook, which otherwise stays on the released root.
    internal class HostFallback_WindowFollowsContent(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            if (ReactorApp.UIDispatcher is null)
                ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;

            bool shouldThrow = false;
            bool propagate = false;
            RenderErrorHandler handler = e =>
            {
                if (propagate) { e.Propagate(); return null; }
                return TextBlock("WindowDragFallback");
            };
            var win = ReactorApp.OpenWindow(
                new WindowSpec
                {
                    Title = "RenderErrorHandler Drag", Width = 320, Height = 200,
                    IsMovableByBackground = true, RenderErrorHandler = handler,
                },
                (Func<RenderContext, Element>)(_ => shouldThrow
                    ? throw new InvalidOperationException("window drag boom")
                    : TextBlock("WindowDragHealthy")));
            try
            {
                await win.Host.WaitForIdleAsync();
                await Harness.Render(50);
                var healthyRoot = win.Host.CurrentControl;
                H.Check("RenderErrorHandler_WindowContent_Precondition",
                    healthyRoot is not null && ReferenceEquals(win.BackgroundDragRootForTests, healthyRoot));

                shouldThrow = true;
                win.Host.RequestRender();
                await win.Host.WaitForIdleAsync();
                await Harness.Render(50);
                var fallback = win.Host.CurrentControl;
                H.Check("RenderErrorHandler_WindowContent_FallbackTakesDrag",
                    fallback is not null && !ReferenceEquals(fallback, healthyRoot)
                        && ReferenceEquals(win.BackgroundDragRootForTests, fallback),
                    win.BackgroundDragRootForTests?.GetType().Name ?? "null");

                // Handled propagation: the tree is released with nothing shown in its place.
                await WithUnhandledCallback(_ => true, async () =>
                {
                    propagate = true;
                    win.Host.RequestRender();
                    await win.Host.WaitForIdleAsync();
                    await Harness.Render(50);
                });
                H.Check("RenderErrorHandler_WindowContent_ReleasedDetaches",
                    win.Host.CurrentControl is null && win.BackgroundDragRootForTests is null,
                    win.BackgroundDragRootForTests?.GetType().Name ?? "null");
            }
            finally
            {
                try { win.Close(); }
                catch (global::System.Runtime.InteropServices.COMException ex) { global::System.Diagnostics.Debug.WriteLine($"[RenderErrorHandler] window close failed: {ex.Message}"); }
                catch (ObjectDisposedException ex) { global::System.Diagnostics.Debug.WriteLine($"[RenderErrorHandler] window close failed: {ex.Message}"); }
                await Task.Delay(80);
            }
        }
    }

    // Where a StatefulFallback hands out its state setter.
    private sealed class CountSetterSink
    {
        public Action<int>? Set;
    }

    // A fallback with its own state, so a re-render it requests is observable.
    private sealed class StatefulFallback : Component<CountSetterSink>
    {
        public override Element Render()
        {
            var (count, setCount) = UseState(0);
            Props.Set = setCount;
            return TextBlock($"StatefulFallback:{count}");
        }
    }

    // A ReactorHostControl whose Loaded-time root creation fails has no root to render, but
    // the app's fallback must still re-render when its own state changes.
    internal class HostControl_ActivationFailureFallbackRerenders(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var sink = new CountSetterSink();
            var log = new List<RenderError>();
            var control = new ReactorHostControl
            {
                ComponentFactory = () => throw new InvalidOperationException("activation boom"),
                RenderErrorHandler = Recording(log, _ => Component<StatefulFallback, CountSetterSink>(sink)),
            };
            var settle = LoadedRootSettle.Attach(control);
            H.SetContent(control);
            await settle.WaitAsync();
            H.Check("RenderErrorHandler_Activation_FallbackShown",
                H.FindText("StatefulFallback:0") is not null && log.Count == 1
                    && log[0].Source == RenderErrorSource.RootRender && log[0].Exception.Message == "activation boom",
                $"{Sources(log)} {settle}");

            sink.Set?.Invoke(1);
            await Harness.Render(50);
            H.Check("RenderErrorHandler_Activation_FallbackRerenders",
                H.FindText("StatefulFallback:1") is not null, $"handled={log.Count}");

            // A later Mount supplies a root and ends the activation-failure state.
            control.Mount(_ => TextBlock("ActivationRecovered"));
            await Harness.Render(50);
            H.Check("RenderErrorHandler_Activation_MountRecovers", H.FindText("ActivationRecovered") is not null);
            H.SetContent(null);
            control.Dispose();
        }
    }

    // Content whose root cleanup throws only when armed, so the flyout window's own
    // light-dismiss (on deactivation) tears it down quietly.
    private static bool s_flyoutCleanupThrows;

    private static Element FlyoutContent() => Component<FlyoutCleanupComponent>();

    private sealed class FlyoutCleanupComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => () =>
            {
                if (s_flyoutCleanupThrows) throw new InvalidOperationException("flyout cleanup boom");
            }, Array.Empty<object>());
            return TextBlock("FlyoutContent");
        }
    }

    // A declined propagation escaping the tray flyout's host teardown must not strand the
    // flyout: Hide still forgets the disposed host, and Dispose still closes the window.
    internal class TrayFlyout_DeclinedPropagationFinishesTeardown(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(e => { e.Propagate(); return null; }, () =>
            WithUnhandledCallback(_ => false, async () =>
            {
                global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
                s_flyoutCleanupThrows = false;
                try
                {
                    var flyout = global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate();
                    flyout.Show(FlyoutContent());
                    await Harness.Render(50);
                    // Show is idempotent about the host: showing again replaces it.
                    if (!flyout.IsShowingForTests) flyout.Show(FlyoutContent());
                    await Harness.Render(20);
                    H.Check("RenderErrorHandler_TrayFlyout_Precondition",
                        flyout.IsShowingForTests && flyout.HostForTests is not null);

                    s_flyoutCleanupThrows = true;
                    Exception? hideEscaped = null;
                    try { flyout.Hide(); } catch (InvalidOperationException ex) { hideEscaped = ex; }
                    s_flyoutCleanupThrows = false;
                    H.Check("RenderErrorHandler_TrayFlyout_HideForgetsHost",
                        hideEscaped?.Message == "flyout cleanup boom" && flyout.HostForTests is null,
                        hideEscaped?.Message ?? "(nothing escaped)");

                    flyout.Show(FlyoutContent());
                    await Harness.Render(50);
                    if (!flyout.IsShowingForTests) flyout.Show(FlyoutContent());
                    await Harness.Render(20);
                    bool closed = false;
                    flyout.WindowForTests.Closed += (_, _) => closed = true;

                    s_flyoutCleanupThrows = true;
                    Exception? disposeEscaped = null;
                    try { global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests(); }
                    catch (InvalidOperationException ex) { disposeEscaped = ex; }
                    s_flyoutCleanupThrows = false;
                    H.Check("RenderErrorHandler_TrayFlyout_DisposeClosesWindow",
                        disposeEscaped?.Message == "flyout cleanup boom" && closed && flyout.HostForTests is null,
                        $"escaped={disposeEscaped?.Message ?? "(nothing)"} closed={closed}");
                    H.Check("RenderErrorHandler_TrayFlyout_SingletonReset",
                        !ReferenceEquals(global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate(), flyout));
                }
                finally
                {
                    s_flyoutCleanupThrows = false;
                    global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
                }
            }));
    }

    private static int s_replacedCleanups;
    private static bool s_effectThrows;
    private static bool s_replacementSawCleanup;

    private sealed class ReplacesItselfComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() =>
            {
                global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate()
                    .Show(Component<ReplacementComponent>());
                return () => s_replacedCleanups++;
            }, Array.Empty<object>());
            UseEffect(() =>
            {
                if (s_effectThrows) throw new InvalidOperationException("later effect boom");
            }, Array.Empty<object>());
            return TextBlock("Replaced");
        }
    }

    private static bool s_updateHides;
    private static bool s_updatePumps;
    private static bool s_endsDuringUpdate;
    private static Action<int>? s_update;

    private static bool s_pumped;

    [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MSG { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }

    [global::System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: global::System.Runtime.InteropServices.MarshalAs(global::System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool PeekMessage(out MSG message, nint hwnd, uint min, uint max, uint remove);

    [global::System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(in MSG message);

    /// <summary>A nested message loop, like a modal dialog's, that ends once the work queued so far has run.</summary>
    internal static void PumpQueuedWork()
    {
        const uint PM_REMOVE = 1;
        bool done = false;
        global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()
            .TryEnqueue(global::Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => done = true);
        var clock = global::System.Diagnostics.Stopwatch.StartNew();
        while (!done && clock.ElapsedMilliseconds < 5000)
        {
            if (PeekMessage(out var message, 0, 0, 0, PM_REMOVE)) _ = DispatchMessage(message);
            else Thread.Sleep(1);
        }
        s_pumped = done;
    }

    private sealed class LeavesInAnUpdateComponent : Component
    {
        public override Element Render()
        {
            var (count, setCount) = UseState(0);
            s_update = setCount;
            UseEffect(() =>
            {
                if (count == 0) return () => { };
                var flyout = global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate();
                if (s_updateHides) flyout.Hide();
                else flyout.Show(Component<ReplacementComponent>());
                if (s_updatePumps) PumpQueuedWork();
                if (s_endsDuringUpdate) flyout.EndHost();
                return () => s_replacedCleanups++;
            }, count);
            return TextBlock("Updated");
        }
    }

    private sealed class ReplacementComponent : Component
    {
        public override Element Render()
        {
            s_replacementSawCleanup = s_replacedCleanups == 1;
            return TextBlock("Replacement");
        }
    }

    private sealed class ShowsAndThrowsInCleanupComponent : Component
    {
        public override Element Render()
        {
            UseEffect(() => () =>
            {
                global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate()
                    .Show(Component<ReplacementComponent>());
                throw new InvalidOperationException("cleanup boom");
            }, Array.Empty<object>());
            return TextBlock("Replaced");
        }
    }

    // A flyout replaced by its own first effect is torn down before the replacement mounts on the same
    // window, whether or not its mount succeeds.
    internal class TrayFlyout_ReplacedWhileMounting(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => WithDefault(e => { e.Propagate(); return null; }, () =>
            WithUnhandledCallback(_ => false, async () =>
            {
                try
                {
                    await Run("Mounted", throws: false);
                    await Run("MountFailed", throws: true);
                    await RunCleanupFailure();
                    await RunUpdate("ReplacedByUpdate", hides: false);
                    await RunUpdate("HiddenByUpdate", hides: true);
                    await RunUpdate("ReplacedByModalUpdate", hides: false, pumps: true);
                    await RunUpdate("HiddenByModalUpdate", hides: true, pumps: true);
                    // Stands in for a render that another thread queued ahead of EndHost.
                    s_endsDuringUpdate = true;
                    await RunUpdate("ReplacedWithEndHostInTheUpdate", hides: false);
                    await RunUpdate("HiddenWithEndHostInTheUpdate", hides: true);
                }
                finally
                {
                    s_effectThrows = false;
                    s_endsDuringUpdate = false;
                    s_update = null;
                    global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
                }
            }));

        private async Task RunCleanupFailure()
        {
            global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
            s_effectThrows = false;
            var flyout = global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate();
            flyout.Show(Component<ShowsAndThrowsInCleanupComponent>());
            if (!flyout.IsShowingForTests)
            {
                H.Skip("RenderErrorHandler_TrayFlyout_CleanupFailed", "the flyout was dismissed before it could be hidden");
                return;
            }
            Exception? escaped = null;
            try { flyout.Hide(); }
            catch (InvalidOperationException ex) { escaped = ex; }
            H.Check("RenderErrorHandler_TrayFlyout_CleanupFailed_Error", escaped?.Message == "cleanup boom",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_TrayFlyout_CleanupFailed_ReplacementShows", await Harness.WaitForWithin(
                () => FindTextIn(flyout.WindowForTests.Content, "Replacement") is not null, 5000));
        }

        // An effect of a flyout already on screen: what it returns must still be cleaned up.
        private async Task RunUpdate(string name, bool hides, bool pumps = false)
        {
            global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
            s_replacedCleanups = 0;
            s_replacementSawCleanup = false;
            s_updateHides = hides;
            s_updatePumps = pumps;
            s_pumped = false;
            var flyout = global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate();
            flyout.Show(Component<LeavesInAnUpdateComponent>());
            if (!flyout.IsShowingForTests)
            {
                H.Skip($"RenderErrorHandler_TrayFlyout_{name}", "the flyout was dismissed before it could update");
                return;
            }
            s_update!(1);
            bool cleaned = await Harness.WaitForWithin(() => s_replacedCleanups > 0, 5000);
            bool replaced = hides || await Harness.WaitForWithin(
                () => FindTextIn(flyout.WindowForTests.Content, "Replacement") is not null, 5000);
            H.Check($"RenderErrorHandler_TrayFlyout_{name}",
                cleaned && s_replacedCleanups == 1 && replaced && (hides || s_replacementSawCleanup) && s_pumped == pumps,
                $"pumped={s_pumped} cleanups={s_replacedCleanups} replaced={replaced} sawCleanup={s_replacementSawCleanup}");
        }

        private async Task Run(string name, bool throws)
        {
            global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.ResetForTests();
            s_replacedCleanups = 0;
            s_replacementSawCleanup = false;
            s_effectThrows = throws;
            var flyout = global::Microsoft.UI.Reactor.Hosting.Shell.TrayFlyoutHostWindow.GetOrCreate();
            Exception? escaped = null;
            try { flyout.Show(Component<ReplacesItselfComponent>()); }
            catch (InvalidOperationException ex) { escaped = ex; }
            H.Check($"RenderErrorHandler_TrayFlyout_{name}_Error",
                escaped?.Message == (throws ? "later effect boom" : null), escaped?.Message ?? "(nothing escaped)");
            H.Check($"RenderErrorHandler_TrayFlyout_{name}_ReplacementMounts", await Harness.WaitForWithin(
                () => FindTextIn(flyout.WindowForTests.Content, "Replacement") is not null, 5000));
            H.Check($"RenderErrorHandler_TrayFlyout_{name}_TornDownFirst",
                s_replacementSawCleanup && s_replacedCleanups == 1,
                $"sawCleanup={s_replacementSawCleanup} cleanups={s_replacedCleanups}");
        }
    }

    // Replacing or releasing a failed tree finishes its teardown even when one cleanup throws:
    // the host forgets that tree afterwards, so a cleanup skipped here would leak for good.
    // Covers replacement by an app fallback and release on a handled Propagate().
    internal class HostFallback_TeardownIsolatesThrowingCleanups(Harness h) : SelfTestFixtureBase(h)
    {
        private async Task RunCase(string label, RenderErrorHandler handler, string? expectedFallback)
        {
            CleanupFlagComponent.CleanupRuns = 0;
            bool shouldThrow = false;
            var host = H.CreateHost();
            host.RenderErrorHandler = handler;
            host.Mount(_ => shouldThrow
                ? throw new InvalidOperationException($"{label} boom")
                : VStack(Component<ThrowingCleanupComponent>(), Component<CleanupFlagComponent>()));
            await Harness.Render();

            shouldThrow = true;
            host.RequestRender();
            await Harness.Render();
            // The first sibling's cleanup throws; the second's must still have run.
            H.Check($"RenderErrorHandler_Teardown_{label}_SiblingCleanupRan", CleanupFlagComponent.CleanupRuns == 1,
                $"runs={CleanupFlagComponent.CleanupRuns}");
            if (expectedFallback is not null)
                H.Check($"RenderErrorHandler_Teardown_{label}_OutcomeKept", H.FindText(expectedFallback) is not null);

            // Recovery mounts a fresh tree; nothing from the old one runs again.
            shouldThrow = false;
            host.RequestRender();
            await Harness.Render();
            H.Check($"RenderErrorHandler_Teardown_{label}_Recovery",
                CleanupFlagComponent.CleanupRuns == 1 && H.FindText("CleanupFlagChild") is not null,
                $"runs={CleanupFlagComponent.CleanupRuns}");
        }

        public override Task RunAsync() => WithUnhandledCallback(_ => true, async () =>
        {
            await RunCase("Replace", _ => TextBlock("TeardownFallback"), "TeardownFallback");
            await RunCase("Release", e => { e.Propagate(); return null; }, expectedFallback: null);
        });
    }

    // A later failure that falls back to the built-in panel (handler removed, or now returning
    // null) releases an app fallback shown earlier; an ordinary pre-error tree keeps the
    // pre-#1291 behavior (not unmounted).
    internal class HostFallback_BuiltInAfterAppFallbackReleasesIt(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            CountingFallback.Mounts = CountingFallback.Unmounts = 0;
            bool useAppFallback = true;
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => useAppFallback ? Component<CountingFallback>() : null;
            host.Mount(_ => throw new InvalidOperationException("switching fallback boom"));
            await Harness.Render();
            var fallbackRoot = host.ThemeListenerElement;
            H.Check("RenderErrorHandler_BuiltInAfterApp_AppFallbackShown",
                CountingFallback.Mounts == 1 && H.FindText("CountingFallback") is not null,
                $"mounts={CountingFallback.Mounts}");

            useAppFallback = false;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_BuiltInAfterApp_AppFallbackReleased", CountingFallback.Unmounts == 1,
                $"unmounts={CountingFallback.Unmounts}");
            H.Check("RenderErrorHandler_BuiltInAfterApp_BuiltInShown", H.FindTextContaining(BuiltInMarker) is not null);
            H.Check("RenderErrorHandler_BuiltInAfterApp_ListenerMoved",
                host.ThemeListenerElement is not null && !ReferenceEquals(host.ThemeListenerElement, fallbackRoot),
                host.ThemeListenerElement?.GetType().Name ?? "null");

            // Negative control: no handler, ordinary tree → built-in panel, tree not unmounted.
            CleanupFlagComponent.CleanupRuns = 0;
            bool shouldThrow = false;
            var plain = H.CreateHost();
            plain.Mount(_ => shouldThrow ? throw new InvalidOperationException("plain boom") : VStack(Component<CleanupFlagComponent>()));
            await Harness.Render();
            shouldThrow = true;
            plain.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_BuiltInAfterApp_LegacyTreeUntouched",
                CleanupFlagComponent.CleanupRuns == 0 && H.FindTextContaining(BuiltInMarker) is not null,
                $"cleanups={CleanupFlagComponent.CleanupRuns}");
        }
    }

    // Repeated host-level failures reuse the fallback (reconciled in place) instead of
    // mounting a fresh one each time, and the good tree it replaces is unmounted, not leaked.
    internal class HostFallback_ReconciledNotAccumulated(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            CountingFallback.Mounts = CountingFallback.Unmounts = 0;
            CleanupFlagComponent.CleanupRuns = 0;
            bool shouldThrow = false;
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => Component<CountingFallback>();
            host.Mount(_ => shouldThrow ? throw new InvalidOperationException("repeated root boom") : VStack(Component<CleanupFlagComponent>()));
            await Harness.Render();

            shouldThrow = true;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_FallbackLifecycle_GoodTreeUnmounted", CleanupFlagComponent.CleanupRuns == 1,
                $"cleanups={CleanupFlagComponent.CleanupRuns}");

            for (int i = 0; i < 3; i++)
            {
                host.RequestRender();
                await Harness.Render();
            }
            H.Check("RenderErrorHandler_FallbackLifecycle_NotAccumulated",
                CountingFallback.Mounts == 1 && CountingFallback.Unmounts == 0,
                $"mounts={CountingFallback.Mounts} unmounts={CountingFallback.Unmounts}");
            H.Check("RenderErrorHandler_FallbackLifecycle_Shown", H.FindText("CountingFallback") is not null);

            shouldThrow = false;
            host.RequestRender();
            await Harness.Render();
            H.Check("RenderErrorHandler_FallbackLifecycle_RecoveryUnmountsFallback",
                CountingFallback.Unmounts == 1 && H.FindText("CleanupFlagChild") is not null,
                $"mounts={CountingFallback.Mounts} unmounts={CountingFallback.Unmounts}");
        }
    }

    // Reentrancy: a nested Reactor frame started from app cleanup code (a new host's inline
    // first render) must not disturb the disposing host's pending propagation.
    internal class Dispose_NestedFrameInCleanup(Harness h) : SelfTestFixtureBase(h)
    {
        private static Window NewWindow(string title)
        {
            var window = new Window { Title = title };
            window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(300, 200));
            window.Activate();
            return window;
        }

        public override Task RunAsync() => WithUnhandledCallback(_ => false, async () =>
        {
            var window = NewWindow("RenderErrorHandler Nested Outer");
            var nestedWindow = NewWindow("RenderErrorHandler Nested Inner");
            NestedHostCleanupComponent.NestedHost = null;
            var reported = new List<string>();
            var host = new ReactorHost(window)
            {
                RenderErrorHandler = e => { reported.Add(e.Exception.Message); e.Propagate(); return null; },
            };
            host.Mount(_ => VStack(Component<NestedHostCleanupComponent, Window>(nestedWindow)));
            await Task.Delay(150);
            await Harness.Render();

            Exception? escaped = null;
            try { host.Dispose(); } catch (InvalidOperationException ex) { escaped = ex; }
            var nested = NestedHostCleanupComponent.NestedHost;

            H.Check("RenderErrorHandler_NestedFrame_NestedHostRendered",
                nested?.CurrentControl is not null, nested?.CurrentControl?.GetType().Name ?? "null");
            H.Check("RenderErrorHandler_NestedFrame_PendingRethrown", escaped?.Message == "cleanup before nested host",
                escaped?.Message ?? "(nothing escaped)");
            H.Check("RenderErrorHandler_NestedFrame_TeardownCompleted", host.CurrentControl is null,
                host.CurrentControl?.GetType().Name ?? "null");
            H.Check("RenderErrorHandler_NestedFrame_Reported",
                reported.SequenceEqual(new[] { "cleanup before nested host" }), string.Join(",", reported));

            nested?.Dispose();
            NestedHostCleanupComponent.NestedHost = null;
            window.Close();
            nestedWindow.Close();

            var next = H.CreateHost();
            next.Mount(_ => TextBlock("AfterNestedFrame"));
            await Harness.Render();
            H.Check("RenderErrorHandler_NestedFrame_NewHostWorks", H.FindText("AfterNestedFrame") is not null);
        });
    }

    // ── WindowSpec seeding ──────────────────────────────────────────────────

    internal class WindowSpec_SeedsHost(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            if (ReactorApp.UIDispatcher is null)
                ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;

            var log = new List<RenderError>();
            RenderErrorHandler handler = Recording(log, e => TextBlock($"FromSpec:{e.Source}"));
            var win = ReactorApp.OpenWindow(
                new WindowSpec { Title = "RenderErrorHandler Spec", Width = 320, Height = 200, RenderErrorHandler = handler },
                (Func<RenderContext, Element>)(_ => throw new InvalidOperationException("spec root boom")));
            try
            {
                await win.Host.WaitForIdleAsync();
                await Harness.Render(50);

                H.Check("RenderErrorHandler_WindowSpec_AppliedToHost", ReferenceEquals(win.Host.RenderErrorHandler, handler));
                H.Check("RenderErrorHandler_WindowSpec_FirstRenderHandled",
                    log.Count >= 1 && log[0].Source == RenderErrorSource.RootRender, Sources(log));
                H.Check("RenderErrorHandler_WindowSpec_CustomShown",
                    FindTextIn(win.NativeWindow.Content, "FromSpec:RootRender") is not null);
                H.Check("RenderErrorHandler_WindowSpec_NoBuiltIn",
                    FindTextIn(win.NativeWindow.Content, BuiltInMarker) is null);

                // Update() re-seeds the handler on the host (and clearing it restores fall-through).
                win.NativeWindow.Title = "Changed natively";
                win.Update(win.Spec with { RenderErrorHandler = null });
                H.Check("RenderErrorHandler_WindowSpec_UpdateClears", win.Host.RenderErrorHandler is null);
                // A handler-only update must not re-apply chrome (which rewrites the title) ...
                H.Check("RenderErrorHandler_WindowSpec_HandlerOnlyUpdate_NoChrome",
                    win.NativeWindow.Title == "Changed natively", win.NativeWindow.Title);
                // ... while a real chrome change still does (differential control).
                win.Update(win.Spec with { Title = "RenderErrorHandler Spec 2", RenderErrorHandler = handler });
                H.Check("RenderErrorHandler_WindowSpec_ChromeUpdate_Applies",
                    win.NativeWindow.Title == "RenderErrorHandler Spec 2" && ReferenceEquals(win.Host.RenderErrorHandler, handler),
                    win.NativeWindow.Title);
            }
            finally
            {
                // Best-effort teardown: a window the fixture already lost must not mask the
                // assertion that failed, but the reason is still logged.
                try { win.Close(); }
                catch (global::System.Runtime.InteropServices.COMException ex) { global::System.Diagnostics.Debug.WriteLine($"[RenderErrorHandler] window close failed: {ex.Message}"); }
                catch (ObjectDisposedException ex) { global::System.Diagnostics.Debug.WriteLine($"[RenderErrorHandler] window close failed: {ex.Message}"); }
                await Task.Delay(80);
            }
        }
    }
}
