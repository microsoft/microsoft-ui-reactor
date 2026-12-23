using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;
using Component = Microsoft.UI.Reactor.Core.Component;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// When a nested component's effects run (issue #1918): after the whole pass is applied to WinUI
/// and attached, in render order, with the root's effects last. An effect that throws still
/// reaches the enclosing ErrorBoundary or the in-tree fallback before the dispatcher runs
/// anything else.
/// </summary>
internal static class EffectTimingFixtures
{
    private sealed class Log
    {
        public readonly List<string> Entries = new();
        public readonly Dictionary<string, WinUI.TextBlock> Controls = new();
        public Action<int>? SetRoot, SetChild;
        public UIElement? HostContent;

        public string Text(string name) => Controls.TryGetValue(name, out var tb) ? tb.Text : "(none)";

        // Whether the host has attached its content to the surface. A ContentControl's content gets
        // no parent until layout, so there it is enough that the content is set.
        public bool Attached(string name)
        {
            if (HostContent is WinUI.ContentControl control) return control.Content is not null;
            for (DependencyObject? node = Controls.GetValueOrDefault(name); node is not null; node = VisualTreeHelper.GetParent(node))
                if (ReferenceEquals(node, HostContent)) return true;
            return false;
        }

        public string Take()
        {
            var joined = string.Join(" | ", Entries);
            Entries.Clear();
            return joined;
        }
    }

    // The same scenario on either host: each has its own copy of the render loop.
    private sealed class Stage : IDisposable
    {
        public required string Prefix { get; init; }
        public required UIElement Surface { get; init; }
        public required Action<Func<RenderContext, Element>> Mount { get; init; }
        public required Func<Task> Idle { get; init; }
        public required Action<RenderErrorHandler> OnError { get; init; }
        public required IDisposable Host { get; init; }
        public void Dispose() => Host.Dispose();

        public static IEnumerable<Stage> Both(Harness h)
        {
            var border = new WinUI.Border();
            h.SetContent(border);
            var host = new ReactorHost(h.Window) { ContentTarget = border };
            yield return new Stage
            {
                Prefix = "EffectTiming_Host", Surface = border, Host = host,
                Mount = render => host.Mount(render), Idle = () => host.WaitForIdleAsync(),
                OnError = handler => host.RenderErrorHandler = handler,
            };
            var control = new ReactorHostControl();
            h.SetContent(control);
            yield return new Stage
            {
                Prefix = "EffectTiming_HostControl", Surface = control, Host = control,
                Mount = render => control.Mount(render), Idle = () => control.WaitForIdleAsync(),
                OnError = handler => control.RenderErrorHandler = handler,
            };
        }
    }

    private sealed record LogProps(Log Log, int Value);

    private static Element Tracked(Log log, string name, string text) =>
        TextBlock(text).Set(tb => log.Controls[name] = tb);

    private sealed class ClassChild : Component<LogProps>
    {
        public override Element Render()
        {
            var log = Props.Log;
            var (own, setOwn) = UseState(0);
            log.SetChild = setOwn;
            var key = $"{Props.Value}.{own}";
            UseEffect(() =>
            {
                log.Entries.Add($"class {key}: sees {log.Text("class")}, sibling {log.Text("sibling")}, attached {log.Attached("class")}");
                return () => log.Entries.Add($"class {key} cleanup: sees {log.Text("class")}");
            }, key);
            return VStack(Tracked(log, "class", key));
        }
    }

    /// <summary>
    /// On mount, on a parent render and on the component's own state change, a class, function
    /// and memo component's effects read their own and a later sibling's committed text. The
    /// order is render order, then the root.
    /// </summary>
    internal sealed class SeesCommittedOutput(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var stage in Stage.Both(H))
                using (stage)
                    await RunOn(stage);
        }

        private async Task RunOn(Stage stage)
        {
            var log = new Log { HostContent = stage.Surface };
            stage.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                log.SetRoot = setN;
                ctx.UseEffect(() => log.Entries.Add($"root: sees {log.Text("class")}"), n);
                return VStack(
                    Component<ClassChild, LogProps>(new LogProps(log, n)),
                    RenderEachTime(func =>
                    {
                        func.UseEffect(() => log.Entries.Add($"func: sees {log.Text("func")}"), n);
                        return Tracked(log, "func", $"f{n}");
                    }),
                    Memo(memo =>
                    {
                        memo.UseEffect(() => log.Entries.Add($"memo: sees {log.Text("memo")}"), n);
                        return Tracked(log, "memo", $"m{n}");
                    }, n),
                    Tracked(log, "sibling", $"s{n}"));
            });
            await stage.Idle();
            Expect($"{stage.Prefix}_Mount",
                "class 0.0: sees 0.0, sibling s0, attached True | func: sees f0 | memo: sees m0 | root: sees 0.0", log);

            log.SetRoot!(1);
            await stage.Idle();
            Expect($"{stage.Prefix}_ParentRender",
                "class 0.0 cleanup: sees 1.0 | class 1.0: sees 1.0, sibling s1, attached True | func: sees f1 | memo: sees m1 | root: sees 1.0", log);

            log.SetChild!(1);
            await stage.Idle();
            Expect($"{stage.Prefix}_OwnState",
                "class 1.0 cleanup: sees 1.1 | class 1.1: sees 1.1, sibling s1, attached True", log);
        }

        private void Expect(string name, string expected, Log log)
        {
            var actual = log.Take();
            H.Check(name, actual == expected, actual);
        }
    }

    /// <summary>
    /// What a failing effect would need is recorded only until the effects have run: a component
    /// with a mount-only effect doesn't keep a context value its provider has since replaced.
    /// </summary>
    internal sealed class ReleasesContextValues(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly Context<object?> Ambient = new(null);

        private sealed class Payload
        {
            public readonly byte[] Bytes = new byte[64];
        }

        private sealed class MountOnly : Component
        {
            public override Element Render()
            {
                UseEffect(() => { }, Array.Empty<object>());
                return TextBlock("mount only");
            }
        }

        public override async Task RunAsync()
        {
            var values = new List<WeakReference>();
            Action<int>? set = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                set = setN;
                return Border(Component<MountOnly>()).Provide(Ambient, NewValue(values));
            });
            await host.WaitForIdleAsync();
            for (int n = 1; n <= 2; n++)
            {
                set!(n);
                await host.WaitForIdleAsync();
            }

            for (int attempt = 0; attempt < 20 && values[0].IsAlive; attempt++)
            {
                await Harness.Render();
                GC.Collect(); // CodeQL[cs/call-to-gc]: the fixture asserts collectibility.
                GC.WaitForPendingFinalizers();
                GC.Collect(); // CodeQL[cs/call-to-gc]: the fixture asserts collectibility.
            }
            H.Check("EffectTiming_ContextValueReleased", values.Count >= 3 && !values[0].IsAlive && values[^1].IsAlive,
                string.Join(",", values.Select(v => v.IsAlive)));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object NewValue(List<WeakReference> values)
        {
            var value = new Payload();
            values.Add(new WeakReference(value));
            return value;
        }
    }

    private sealed class Source : INotifyPropertyChanged
    {
        private string _value = "initial";
        public string Value
        {
            get => _value;
            set { _value = value; PropertyChanged?.Invoke(this, new(nameof(Value))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
        public int Subscribers => PropertyChanged?.GetInvocationList().Length ?? 0;
    }

    private sealed class Observer : Component<Source>
    {
        public override Element Render()
        {
            var source = UseObservable(Props);
            return VStack(
                TextBlock($"observed:{source.Value}"),
                // The control mounts after this component rendered and before its effects run.
                TextBlock("raiser").OnMount(_ => source.Value = "from mount"));
        }
    }

    private sealed class PendingLeaf : Component
    {
        internal static readonly TaskCompletionSource<string> Gate = new();

        public override Element Render()
        {
            var resource = UseResource(_ => Gate.Task, []);
            return TextBlock(resource is AsyncValue<string>.Data data ? data.Value : "leaf-not-ready");
        }
    }

    /// <summary>
    /// Reactor's own subscriptions start right after the component renders, so a change raised
    /// while its children render or mount re-renders it.
    /// </summary>
    internal sealed class SubscriptionsHearTheirOwnCommit(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var source = new Source();
            var host = H.CreateHost();
            host.Mount(_ => VStack(
                Component<Observer, Source>(source),
                Microsoft.UI.Reactor.Hooks.PendingFactory.Pending(TextBlock("pending-fallback"), Component<PendingLeaf>())));
            await host.WaitForIdleAsync();
            await Harness.Render();
            H.Check("EffectTiming_ObservableRaisedDuringMount", H.FindText("observed:from mount") is not null,
                $"subscribers={source.Subscribers}");
            H.Check("EffectTiming_PendingRegisteredDuringRender",
                H.FindText("pending-fallback") is { Visibility: Visibility.Visible } fallback && IsShown(fallback));
            host.Mount(_ => TextBlock("done"));
            await Harness.Render();
            H.Check("EffectTiming_SubscriptionReleased", source.Subscribers == 0, $"subscribers={source.Subscribers}");
        }

        private static bool IsShown(DependencyObject element)
        {
            for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
                if (node is UIElement { Visibility: Visibility.Collapsed }) return false;
            return true;
        }
    }

    private sealed class Healthy : Component<Log>
    {
        public override Element Render()
        {
            var log = Props;
            UseEffect(() => { log.Entries.Add("effect"); return () => log.Entries.Add("cleanup"); }, Array.Empty<object>());
            Context.UseRenderEffect(() => { log.Entries.Add("acquired"); return () => log.Entries.Add("released"); });
            return TextBlock("healthy");
        }
    }

    private sealed class ThrowsInRender : Component
    {
        public override Element Render() => throw new InvalidOperationException("render boom");
    }

    /// <summary>
    /// A component an ErrorBoundary discards before the commit never runs its effects, and what a
    /// built-in hook acquired while rendering is released.
    /// </summary>
    internal sealed class DiscardedRenderRunsNoEffect(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            FitParentBox? box = null;
            var fitOptions = new FitParentOptions { TestBoxCreated = created => box = created };
            host.Mount(_ => ErrorBoundary(
                VStack(Component<Healthy, Log>(log), FitParent((_, _) => TextBlock("fitted"), fitOptions), Component<ThrowsInRender>()),
                ex => TextBlock($"caught {ex.Message}")));
            await host.WaitForIdleAsync();
            var entries = log.Take();
            H.Check("EffectTiming_DiscardedRender", H.FindText("caught render boom") is not null
                && entries == "acquired | released", entries);
            H.Check("EffectTiming_DiscardedFitParentDisposed", box is { Disposed: true }, $"created={box is not null}");

            // Without the failure both kinds run, the built-in kind first.
            host.Mount(_ => Component<Healthy, Log>(log));
            await host.WaitForIdleAsync();
            entries = log.Take();
            H.Check("EffectTiming_KeptRender", entries == "acquired | effect", entries);
        }
    }

    // Throws from its effect while Mode asks for it. Before that, the effect queues a callback that
    // records what is on screen at the first chance the dispatcher gets.
    private sealed class Failing : Component<Failing.Options>
    {
        internal sealed record Options(string Name, bool SetStateFirst, Action<string> FirstTurn, Func<string> Look);

        public override Element Render()
        {
            var options = Props;
            var (n, setN) = UseState(0);
            var (recovered, setRecovered) = UseState(false);
            UseEffect(() =>
            {
                if (n == 0) return;
                DispatcherQueue.GetForCurrentThread().TryEnqueue(DispatcherQueuePriority.High,
                    () => options.FirstTurn(options.Look()));
                if (options.SetStateFirst) setRecovered(true);
                throw new InvalidOperationException($"{options.Name} effect boom");
            }, n);
            return VStack(
                TextBlock($"{options.Name}:{n}:{(recovered ? "recovered" : "normal")}"),
                Button($"{options.Name}+", () => setN(n + 1)));
        }
    }

    /// <summary>
    /// A failing effect's outcome (the boundary's fallback, or the in-tree one) is shown before the
    /// dispatcher runs anything else, and state the component set first still renders.
    /// </summary>
    internal sealed class FailureShowsBeforeTheDispatcherTurns(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var stage in Stage.Both(H))
                using (stage)
                    await RunOn(stage);
        }

        private async Task RunOn(Stage stage)
        {
            var turns = new Dictionary<string, string>();
            var errors = new List<string>();
            stage.OnError(e =>
            {
                errors.Add($"{e.Source}:{e.ComponentName}:{e.Exception.Message}");
                return TextBlock("app-fallback");
            });
            Failing.Options Make(string name, bool setStateFirst, string fallback) => new(name, setStateFirst,
                seen => turns[name] = seen,
                () => $"{H.FindText(fallback) is not null}/{H.FindText($"{name}:1:normal") is not null}");
            var bounded = Make("bounded", false, "caught bounded effect boom");
            var bare = Make("bare", false, "app-fallback");
            var stateful = Make("stateful", true, "app-fallback");
            stage.Mount(_ => VStack(
                ErrorBoundary(Component<Failing, Failing.Options>(bounded), ex => TextBlock($"caught {ex.Message}")),
                Component<Failing, Failing.Options>(bare),
                Component<Failing, Failing.Options>(stateful)));
            await stage.Idle();
            await Harness.Render();

            H.ClickButton("bounded+");
            await stage.Idle();
            H.Check($"{stage.Prefix}_BoundaryFallbackFirst", turns.GetValueOrDefault("bounded") == "True/False" && errors.Count == 0,
                $"{turns.GetValueOrDefault("bounded")} errors={string.Join(";", errors)}");
            H.Check($"{stage.Prefix}_SiblingUnaffected", H.FindText("bare:0:normal") is not null);

            H.ClickButton("bare+");
            await stage.Idle();
            H.Check($"{stage.Prefix}_InTreeFallbackFirst", turns.GetValueOrDefault("bare") == "True/False"
                && errors is ["Effects:Failing:bare effect boom"],
                $"{turns.GetValueOrDefault("bare")} errors={string.Join(";", errors)}");

            errors.Clear();
            H.ClickButton("stateful+");
            await stage.Idle();
            H.Check($"{stage.Prefix}_StateSetBeforeFailureRenders", H.FindText("stateful:1:recovered") is not null
                && errors is ["Effects:Failing:stateful effect boom"], string.Join(";", errors));
        }
    }

    private sealed record RowProps(int Index, Log Log);

    private sealed class Row : Component<RowProps>
    {
        public override Element Render()
        {
            var (index, log) = Props;
            UseEffect(() =>
            {
                if (index == 1) throw new InvalidOperationException("row boom");
                log.Entries.Add($"row{index} sees {log.Text($"row{index}")}");
            }, index);
            return Tracked(log, $"row{index}", $"row-text-{index}");
        }
    }

    /// <summary>
    /// A row realized during layout, outside any render pass, runs its effects once it is built,
    /// and a failing one shows its fallback without waiting for a pass.
    /// </summary>
    internal sealed class RealizedRow(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => TextBlock("row-fallback");
            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            host.Mount(_ => LazyVStack(new[] { 0, 1, 2 }, i => i.ToString(),
                (i, _) => VStack(Border(Component<Row, RowProps>(new RowProps(i, log))))).Height(300));
            await host.WaitForIdleAsync();
            await Harness.Render();
            var entries = log.Take();
            H.Check("EffectTiming_RowSeesItsText",
                entries.Contains("row0 sees row-text-0", StringComparison.Ordinal)
                && entries.Contains("row2 sees row-text-2", StringComparison.Ordinal), entries);
            H.Check("EffectTiming_RowFallback", H.FindText("row-fallback") is not null
                && H.FindText("row-text-1") is null && passes == 1, $"passes={passes}");
        }
    }

    private sealed record ThrowProps(string Name, Action? Before = null, Func<bool>? When = null);

    // Throws from its mount effect, after running Before.
    private sealed class ThrowsInEffect : Component<ThrowProps>
    {
        public override Element Render()
        {
            var props = Props;
            UseEffect(() =>
            {
                props.Before?.Invoke();
                if (props.When?.Invoke() ?? true) throw new InvalidOperationException($"{props.Name} boom");
            });
            return TextBlock($"{props.Name} output");
        }
    }

    /// <summary>
    /// A boundary's fallback whose own effect throws goes to whatever is outside that boundary, once.
    /// Retrying the boundary's child instead would mount a new fallback, which throws again, forever.
    /// </summary>
    internal sealed class FailingFallbackSettles(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var childFailsInEffect in new[] { false, true })
            {
                var name = childFailsInEffect ? "EffectChild" : "RenderChild";
                int fallbacks = 0, passes = 0;
                var host = H.CreateHost();
                host.OnRenderComplete = (_, _, _) => passes++;
                host.Mount(_ => VStack(
                    ErrorBoundary(
                        ErrorBoundary(
                            childFailsInEffect ? Component<ThrowsInEffect, ThrowProps>(new("child")) : Component<ThrowsInRender>(),
                            _ =>
                            {
                                fallbacks++;
                                return Component<ThrowsInEffect, ThrowProps>(new("fallback"));
                            }),
                        ex => TextBlock($"outer caught {ex.Message}")),
                    TextBlock("outside")));
                await host.WaitForIdleAsync();
                H.Check($"EffectTiming_FailingFallback_{name}", H.FindText("outer caught fallback boom") is not null
                    && H.FindText("outside") is not null && fallbacks == 1 && passes == 1 && host.IsIdle,
                    $"fallbacks={fallbacks} passes={passes} idle={host.IsIdle}");
            }

            // With nothing outside the boundary, only the failed component is replaced. The same for
            // one in a closed flyout, which no walk down from the root reaches.
            foreach (var inFlyout in new[] { false, true })
            {
                var errors = new List<string>();
                int passes = 0;
                var bare = H.CreateHost();
                bare.OnRenderComplete = (_, _, _) => passes++;
                bare.RenderErrorHandler = e =>
                {
                    errors.Add($"{e.IsHostLevel}:{e.Source}:{e.Exception.Message}");
                    return TextBlock("app-fallback");
                };
                bare.Mount(_ => ErrorBoundary(Component<ThrowsInRender>(), _ => inFlyout
                    ? Border(TextBlock("owner")).WithFlyout(Component<ThrowsInEffect, ThrowProps>(new("fallback")))
                    : VStack(TextBlock("owner"), Component<ThrowsInEffect, ThrowProps>(new("fallback")))));
                await bare.WaitForIdleAsync();
                H.Check($"EffectTiming_FailingFallback_NoOuter_Flyout{inFlyout}", H.FindText("owner") is not null
                    && (inFlyout || H.FindText("app-fallback") is not null)
                    && errors is ["False:Effects:fallback boom"] && passes == 1 && bare.IsIdle, $"{string.Join(";", errors)} passes={passes}");
            }
        }
    }

    /// <summary>
    /// A failure during the first mount is delivered before the root's effects, also while the new
    /// content is not in the live tree yet and its elements have no parent to walk up through.
    /// </summary>
    internal sealed class FirstMountFailure(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var stage in Stage.Both(H))
                using (stage)
                {
                    var log = new Log();
                    stage.OnError(e =>
                    {
                        log.Entries.Add($"handler {e.Exception.Message}");
                        return TextBlock("app-fallback");
                    });
                    stage.Mount(ctx =>
                    {
                        ctx.UseEffect(() => log.Entries.Add("root"));
                        return VStack(
                            ErrorBoundary(VStack(Border(Component<ThrowsInEffect, ThrowProps>(new("bounded")))), ex =>
                            {
                                log.Entries.Add($"boundary {ex.Message}");
                                return TextBlock("caught");
                            }),
                            Border(Component<ThrowsInEffect, ThrowProps>(new("bare"))));
                    });
                    await stage.Idle();
                    await Harness.Render();
                    var entries = log.Take();
                    H.Check($"{stage.Prefix}_FirstMountFailure",
                        entries == "boundary bounded boom | handler bare boom | root"
                        && H.FindText("caught") is not null && H.FindText("app-fallback") is not null, entries);
                }
        }
    }

    private static readonly Context<string?> Loaded = new(null);

    private sealed class NeedsContext : Component
    {
        public override Element Render()
        {
            var value = UseContext(Loaded);
            UseEffect(() => { if (value is null) throw new InvalidOperationException("not loaded"); }, value ?? "");
            return TextBlock($"context {value ?? "missing"}");
        }
    }

    private sealed class NeedsProp : Component<string>
    {
        public override Element Render()
        {
            var value = Props;
            UseEffect(() => { if (value.Length == 0) throw new InvalidOperationException("not loaded"); }, value);
            return TextBlock($"prop {value}");
        }
    }

    // Loads in its mount effect, in the same flush in which its children's effects fail for lack
    // of the value.
    private sealed class Loader : Component
    {
        public override Element Render()
        {
            var (value, setValue) = UseState<string?>(null);
            UseEffect(() => setValue("loaded"), []);
            return VStack(
                ErrorBoundary(Component<NeedsProp, string>(value ?? ""), ex => TextBlock($"boundary {ex.Message}")),
                Component<NeedsContext>()).Provide(Loaded, value);
        }
    }

    /// <summary>
    /// State another effect sets in the same flush is applied after the failure, so it still gets
    /// to repair the failed component, and can't remove it before the handler hears of the failure.
    /// </summary>
    internal sealed class LaterStateStillApplies(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var errors = new List<string>();
            var host = H.CreateHost();
            host.RenderErrorHandler = e => { errors.Add(e.Exception.Message); return TextBlock("app-fallback"); };
            host.Mount(_ => Component<Loader>());
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_BoundaryRecoversWithNewProps", H.FindText("prop loaded") is not null,
                H.FindTextContaining("boundary")?.Text ?? "");
            H.Check("EffectTiming_ComponentRecoversWithNewContext", H.FindText("context loaded") is not null
                && H.FindText("app-fallback") is null && errors is ["not loaded"], string.Join(";", errors));

            errors.Clear();
            host.Mount(ctx =>
            {
                var (shown, setShown) = ctx.UseState(true);
                return shown
                    ? VStack(Component<ThrowsInEffect, ThrowProps>(new("leaver", () => setShown(false))))
                    : TextBlock("left");
            });
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_RemovedComponentStillReported", H.FindText("left") is not null
                && errors is ["leaver boom"], string.Join(";", errors));
        }
    }

    /// <summary>The effects of a host-level fallback see it attached, like any other tree's.</summary>
    internal sealed class HostFallbackAttached(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var stage in Stage.Both(H))
                using (stage)
                {
                    var log = new Log { HostContent = stage.Surface };
                    stage.OnError(_ => RenderEachTime(ctx =>
                    {
                        ctx.UseEffect(() => log.Entries.Add($"attached {log.Attached("fallback")}"));
                        return Tracked(log, "fallback", "fallback");
                    }));
                    stage.Mount(_ => throw new InvalidOperationException("root boom"));
                    await stage.Idle();
                    var entries = log.Take();
                    H.Check($"{stage.Prefix}_FallbackAttached", entries == "attached True", entries);
                }
        }
    }

    private sealed class FlyoutBody : Component<Action<Action<int>>>
    {
        public override Element Render()
        {
            var (n, setN) = UseState(0);
            Props(setN);
            UseEffect(() => { if (n == 1) throw new InvalidOperationException("flyout boom"); }, n);
            return TextBlock($"flyout {n}");
        }
    }

    /// <summary>
    /// Content in a closed flyout isn't below the root control. Its failure is still delivered in
    /// the pass that ran the effect, and state that effect set to remove the content can't hide it.
    /// </summary>
    internal sealed class FlyoutContentFailure(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            Action<int>? set = null;
            Action<Action<int>> capture = s => set = s;
            var errors = new List<string>();
            var host = H.CreateHost();
            host.RenderErrorHandler = e => { errors.Add($"{e.Source}:{e.Exception.Message}"); return TextBlock("flyout-fallback"); };
            host.Mount(_ => Memo(_ => Border(TextBlock("flyout-owner"))
                .WithFlyout(Component<FlyoutBody, Action<Action<int>>>(capture))));
            await host.WaitForIdleAsync();
            set!(1);
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_FlyoutFailureReported", errors is ["Effects:flyout boom"]
                && host.Reconciler.DebugScopedRenderMisses == 0 && host.IsIdle,
                $"{string.Join(";", errors)} misses={host.Reconciler.DebugScopedRenderMisses}");

            errors.Clear();
            host.Mount(ctx =>
            {
                var (shown, setShown) = ctx.UseState(true);
                var owner = Border(TextBlock(shown ? "flyout-kept" : "flyout-gone"));
                return shown
                    ? owner.WithFlyout(Component<ThrowsInEffect, ThrowProps>(new("leaver", () => setShown(false))))
                    : owner;
            });
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_RemovedFlyoutStillReported", H.FindText("flyout-gone") is not null
                && errors is ["Effects:leaver boom"], string.Join(";", errors));
        }
    }

    /// <summary>
    /// An effect that forces a layout realizes rows while the queue is running: their effects join
    /// it, and the ones already waiting still run.
    /// </summary>
    internal sealed class LayoutForcedByEffect(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            Action<int>? setCount = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (count, set) = ctx.UseState(0);
                setCount = set;
                return VStack(
                    LazyVStack(Enumerable.Range(10, count).ToList(), i => i.ToString(),
                        (i, _) => Component<Row, RowProps>(new RowProps(i, log))).Height(200),
                    RenderEachTime(forcer =>
                    {
                        forcer.UseEffect(() =>
                        {
                            (H.Window.Content as UIElement)?.UpdateLayout();
                            log.Entries.Add($"forced rows={log.Controls.Count}");
                        }, count);
                        return TextBlock($"forcer {count}");
                    }),
                    RenderEachTime(after =>
                    {
                        after.UseEffect(() => log.Entries.Add("after"), count);
                        return TextBlock($"after {count}");
                    }));
            });
            await host.WaitForIdleAsync();
            log.Take();
            setCount!(2);
            await host.WaitForIdleAsync();
            var entries = log.Take();
            H.Check("EffectTiming_LayoutForcedByEffect",
                entries == "forced rows=2 | after | row10 sees row-text-10 | row11 sees row-text-11", entries);
        }
    }

    /// <summary>
    /// <see cref="Reconciler.UpdateChild"/> outside any pass runs the updated component's effects
    /// before it returns, and shows a failing one's fallback.
    /// </summary>
    internal sealed class UpdateChildOutsideAPass(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var log = new Log();
            using var reconciler = new Reconciler();
            Element At(int index) => Component<Row, RowProps>(new RowProps(index, log)) with { Key = "row" };
            var first = At(5);
            var control = reconciler.Mount(first, static () => { })!;
            H.SetContent(control);
            log.Take();
            var second = At(6);
            reconciler.UpdateChild(first, second, control, static () => { });
            var entries = log.Take();
            H.Check("EffectTiming_UpdateChildSeesOutput", entries == "row6 sees row-text-6", entries);

            reconciler.UpdateChild(second, At(1), control, static () => { });
            H.Check("EffectTiming_UpdateChildFailure", H.FindText("row-text-1") is null
                && (control as WinUI.Border)?.Child is not null, H.FindTextContaining("row")?.Text ?? "");

            // The boundary finishes its own update before the new child's effect runs and fails.
            Element Bounded(Element child) => ErrorBoundary(child, ex => TextBlock($"update caught {ex.Message}"));
            var healthy = Bounded(TextBlock("healthy"));
            var bounded = reconciler.Mount(healthy, static () => { })!;
            H.SetContent(bounded);
            reconciler.UpdateChild(healthy, Bounded(Component<ThrowsInEffect, ThrowProps>(new("updated"))), bounded, static () => { });
            H.Check("EffectTiming_UpdateChildBoundary", H.FindText("update caught updated boom") is not null
                && H.FindText("updated output") is null);
            H.SetContent(null);
            return Task.CompletedTask;
        }
    }

    private sealed class ReadsContext : Component<string>
    {
        public override Element Render() => TextBlock($"{Props} {UseContext(Loaded) ?? "none"}");
    }

    /// <summary>
    /// Fallbacks mounted for a failed effect read the contexts of the place they are shown in: the
    /// boundary's own, not one provided below it, or the failed component's.
    /// </summary>
    internal sealed class FallbackContext(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => Component<ReadsContext, string>("in-tree");
            host.Mount(_ => VStack(
                ErrorBoundary(
                    Border(Component<ThrowsInEffect, ThrowProps>(new("bounded"))).Provide(Loaded, "inside"),
                    _ => Component<ReadsContext, string>("boundary")),
                Border(Component<ThrowsInEffect, ThrowProps>(new("bare"))).Provide(Loaded, "own"))
                .Provide(Loaded, "outside"));
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_BoundaryFallbackContext", H.FindText("boundary outside") is not null,
                H.FindTextContaining("boundary")?.Text ?? "");
            H.Check("EffectTiming_InTreeFallbackContext", H.FindText("in-tree own") is not null,
                H.FindTextContaining("in-tree")?.Text ?? "");
        }
    }

    private sealed record Step(int Number);

    private sealed class ThrowsAfterMount : Component<Step>
    {
        public override Element Render()
        {
            int step = Props.Number;
            UseEffect(() => { if (step > 0) throw new InvalidOperationException($"step {step}"); }, step);
            return TextBlock($"step {step}");
        }
    }

    /// <summary>
    /// A component rendered twice before its effects run is reported once, with the context values
    /// of the render whose effect ran.
    /// </summary>
    internal sealed class RenderedTwiceBeforeEffects(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var caught = new List<string>();
            Element At(int step) => ErrorBoundary(Component<ThrowsAfterMount, Step>(new(step)), ex =>
            {
                caught.Add(ex.Message);
                return Component<ReadsContext, string>("rendered twice");
            }).Provide(Loaded, $"value {step}");

            using var reconciler = new Reconciler();
            Element[] trees = [At(0), At(1), At(2)];
            var control = reconciler.Reconcile(null, trees[0], null, static () => { });
            H.SetContent(control);
            reconciler.HoldEffects();
            control = reconciler.Reconcile(trees[0], trees[1], control, static () => { });
            control = reconciler.Reconcile(trees[1], trees[2], control, static () => { });
            reconciler.RunHeldEffects();
            H.Check("EffectTiming_RenderedTwice", caught is ["step 2"] && H.FindText("rendered twice value 2") is not null,
                $"{string.Join(";", caught)} / {H.FindTextContaining("rendered twice")?.Text}");
            H.SetContent(null);
            return Task.CompletedTask;
        }
    }

    private sealed class CountsUpFromEffect : Component<Log>
    {
        public override Element Render()
        {
            var log = Props;
            var (n, setN) = UseState(0);
            log.SetChild = setN;
            UseEffect(() =>
            {
                log.Entries.Add($"effect {n}");
                if (n == 1) setN(2);
                if (n >= 10) setN(n + 1);
            }, n);
            return TextBlock($"count {n}");
        }
    }

    private sealed class FailsAfterSiblingEffect : Component<Log>
    {
        public override Element Render()
        {
            var log = Props;
            var (n, setN) = UseState(0);
            log.SetChild = setN;
            var value = UseContext(Loaded);
            UseEffect(() => { if (n == 1) log.SetRoot!(2); }, n);
            UseEffect(() =>
            {
                if (value == "value 2") throw new InvalidOperationException("second effect");
            }, value ?? "");
            return TextBlock($"fails {n}");
        }
    }

    /// <summary>
    /// A standalone reconciler whose rerender callback reconciles before it returns: an effect that
    /// sets state still gets the next state's effect.
    /// </summary>
    internal sealed class SynchronousRerender(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var log = new Log();
            using var reconciler = new Reconciler();
            Element tree = Component<CountsUpFromEffect, Log>(log);
            UIElement? control = null;
            void Rerender() => control = reconciler.Reconcile(tree, tree, control, Rerender);
            control = reconciler.Reconcile(null, tree, null, Rerender);
            H.SetContent(control);
            log.SetChild!(1);
            var entries = log.Take();
            H.Check("EffectTiming_SynchronousRerender", entries == "effect 0 | effect 1 | effect 2"
                && H.FindText("count 2") is not null, entries);

            // An effect that always sets state ends in the component's fallback.
            log.SetChild!(10);
            int runs = log.Entries.Count;
            log.Take();
            H.Check("EffectTiming_SynchronousLoopEnds", runs is > 10 and < 200 && H.FindTextContaining("count ") is null,
                $"runs={runs} text={H.FindTextContaining("count ")?.Text}");

            // The first effect provides another value, and the second one fails in the render that
            // reads it: its fallback gets that value, not the one from before.
            var failing = new Log();
            Element At(int value) => ErrorBoundary(Component<FailsAfterSiblingEffect, Log>(failing),
                ex => Component<ReadsContext, string>($"caught {ex.Message}")).Provide(Loaded, $"value {value}");
            using var second = new Reconciler();
            var current = At(1);
            UIElement? shown = null;
            void Again() => shown = second.Reconcile(current, current, shown, Again);
            shown = second.Reconcile(null, current, null, Again);
            H.SetContent(shown);
            failing.SetRoot = value =>
            {
                var next = At(value);
                shown = second.Reconcile(current, next, shown, Again);
                current = next;
            };
            failing.SetChild!(1);
            H.Check("EffectTiming_SynchronousFailureContext", H.FindText("caught second effect value 2") is not null,
                H.FindTextContaining("caught")?.Text ?? H.FindTextContaining("fails")?.Text ?? "nothing");
            H.SetContent(null);
            return Task.CompletedTask;
        }
    }

    private sealed class RendersAgainWhileRendering : Component<LogProps>
    {
        public override Element Render()
        {
            int step = Props.Value;
            var (again, setAgain) = UseState(0);
            Props.Log.Entries.Add($"{step}.{again}");
            Context.UseRenderEffect(() =>
            {
                if (step == 1) setAgain(1);
                return () => { };
            }, step);
            return TextBlock($"inside {step}");
        }
    }

    /// <summary>
    /// A synchronous rerender goes through a boundary that is still being updated. The effects of the
    /// components next to the boundary, which that pass and the one it interrupted render, fail
    /// without reaching the boundary.
    /// </summary>
    internal sealed class BoundaryEnteredTwice(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var log = new Log();
            Element At(int step) => VStack(
                ErrorBoundary(Component<RendersAgainWhileRendering, LogProps>(new(log, step)), ex => TextBlock($"wrong boundary {ex.Message}")),
                Component<ThrowsAfterMount, Step>(new(Math.Min(step, 1))),
                Component<ThrowsAfterMount, Step>(new(step == 2 ? 0 : step)));

            using var reconciler = new Reconciler();
            var current = At(0);
            UIElement? control = null;
            void Again()
            {
                var mounted = current;
                current = At(2);
                control = reconciler.Reconcile(mounted, current, control, Again);
            }
            control = reconciler.Reconcile(null, current, null, Again);
            H.SetContent(control);
            control = reconciler.Reconcile(current, At(1), control, Again);
            var renders = log.Take();
            H.Check("EffectTiming_BoundaryEnteredTwice", renders == "0.0 | 1.0 | 2.1" && H.FindText("inside 1") is not null
                && H.FindTextContaining("wrong boundary") is null && H.FindText("step 1") is null,
                $"{renders} / {H.FindTextContaining("inside")?.Text} / {H.FindTextContaining("wrong boundary")?.Text} / {H.FindTextContaining("step")?.Text}");

            // The interrupting pass also changes the provider around the boundary. A component in the
            // boundary that it renders fails, and the fallback gets the new value.
            Element Provided(int step) => ErrorBoundary(
                VStack(
                    Component<ThrowsAfterMount, Step>(new(step == 2 ? 2 : 0)),
                    Component<RendersAgainWhileRendering, LogProps>(new(log, step))),
                _ => Component<ReadsContext, string>("fallback")).Provide(Loaded, $"value {step}");
            using var second = new Reconciler();
            current = Provided(0);
            void AgainProvided()
            {
                var mounted = current;
                current = Provided(2);
                control = second.Reconcile(mounted, current, control, AgainProvided);
            }
            control = second.Reconcile(null, current, null, AgainProvided);
            H.SetContent(control);
            control = second.Reconcile(current, Provided(1), control, AgainProvided);
            H.Check("EffectTiming_BoundaryEnteredTwiceContext", H.FindText("fallback value 2") is not null,
                H.FindTextContaining("fallback")?.Text ?? H.FindTextContaining("step")?.Text ?? "nothing");
            H.SetContent(null);
            return Task.CompletedTask;
        }
    }

    private sealed class RemovesItselfAndThrows : Component<Log>
    {
        public override Element Render()
        {
            var log = Props;
            var (n, setN) = UseState(0);
            log.SetChild = setN;
            UseEffect(() =>
            {
                if (n == 0) return;
                log.SetRoot!(0);
                throw new InvalidOperationException("removed boom");
            }, n);
            return TextBlock("removes itself");
        }
    }

    /// <summary>
    /// An effect whose synchronous rerender removes its own component and which then throws: the
    /// app's handler gets the failure, and nothing is put back.
    /// </summary>
    internal sealed class FailsAfterRemovingItself(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var log = new Log();
            var errors = new List<string>();
            using var reconciler = new Reconciler
            {
                RenderErrorHandlerProvider = () => e =>
                {
                    errors.Add($"{e.Source}:{e.ComponentName}:{e.Exception.Message}");
                    return TextBlock("handler fallback");
                },
            };
            Element At(bool shown) => VStack(TextBlock("kept"), shown ? Component<RemovesItselfAndThrows, Log>(log) : null);
            var current = At(true);
            UIElement? control = null;
            void Again() => control = reconciler.Reconcile(current, current, control, Again);
            log.SetRoot = _ =>
            {
                var mounted = current;
                current = At(false);
                control = reconciler.Reconcile(mounted, current, control, Again);
            };
            control = reconciler.Reconcile(null, current, null, Again);
            H.SetContent(control);
            log.SetChild!(1);
            H.Check("EffectTiming_RemovedItself", errors is ["Effects:RemovesItselfAndThrows:removed boom"]
                && H.FindText("kept") is not null && H.FindText("removes itself") is null && H.FindText("handler fallback") is null,
                string.Join(";", errors));
            H.SetContent(null);
            return Task.CompletedTask;
        }
    }

    // A standalone reconciler that builds its tree again and reconciles it before Render returns.
    // Version is what the tree reads; app code raises it and calls Render from inside a pass.
    private sealed class SyncRig(Harness h, Func<SyncRig, Element> tree) : IDisposable
    {
        private readonly Reconciler _reconciler = new();
        private Element? _tree;
        private UIElement? _control;

        public int Version;
        public readonly List<string> Errors = new(), Log = new();

        public SyncRig Start()
        {
            _reconciler.RenderErrorHandlerProvider = () => e =>
            {
                Errors.Add($"{e.Source} {e.Exception.Message}");
                return TextBlock($"handled {e.Exception.Message}");
            };
            Render();
            h.SetContent(_control);
            return this;
        }

        public void Render()
        {
            var previous = _tree;
            _tree = tree(this);
            _control = _reconciler.Reconcile(previous, _tree, _control, Render);
        }

        public void RenderVersion(int version)
        {
            Version = version;
            Render();
        }

        public void Dispose()
        {
            h.SetContent(null);
            _reconciler.Dispose();
        }
    }

    /// <summary>
    /// App code that renders the tree again from inside a pass. Effects and failures go with the
    /// render they came from: a newer one replaces them, and an older one never replaces it.
    /// </summary>
    internal sealed class RendersInsideAPass(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            // A fails, then its sibling's effect renders it again without failing.
            using (var rig = new SyncRig(H, rig => VStack(
                RenderEachTime(ctx =>
                {
                    int v = rig.Version;
                    ctx.UseEffect(() => { if (v == 1) throw new InvalidOperationException("stale"); }, v);
                    return TextBlock($"recovered {v}");
                }),
                RenderEachTime(ctx =>
                {
                    int v = rig.Version;
                    ctx.UseEffect(() => { if (v == 1) rig.RenderVersion(2); }, v);
                    return TextBlock("sibling");
                }))).Start())
            {
                rig.RenderVersion(1);
                Check("EffectTiming_FailureOfAnOlderRender", rig, rig.Errors is ["Effects stale"] && H.FindText("recovered 2") is not null);
            }

            // The render that would have run version 2's effect fails.
            using (var rig = new SyncRig(H, rig => VStack(
                RenderEachTime(ctx =>
                {
                    int v = rig.Version;
                    ctx.UseEffect(() => rig.Log.Add($"effect {v}"), v);
                    if (v == 2) throw new InvalidOperationException("render");
                    return TextBlock($"output {v}");
                }),
                TextBlock($"after {rig.Version}").Set(_ => { if (rig.Version == 1) rig.RenderVersion(2); }))).Start())
            {
                rig.RenderVersion(1);
                Check("EffectTiming_FailedRenderRunsNoEffect", rig, rig.Errors is ["ComponentRender render"] && !rig.Log.Contains("effect 2"));
            }

            // The component's own render effect starts the newer render, under another provider value.
            using (var rig = new SyncRig(H, rig => ErrorBoundary(
                RenderEachTime(ctx =>
                {
                    int v = rig.Version;
                    var value = ctx.UseContext(Loaded);
                    ctx.UseRenderEffect(() =>
                    {
                        if (v == 1) rig.RenderVersion(2);
                        return () => { };
                    }, v);
                    ctx.UseEffect(() => { if (value == "value 2") throw new InvalidOperationException("late"); }, value ?? "");
                    return TextBlock($"own {v}");
                }),
                _ => Component<ReadsContext, string>("own fallback")).Provide(Loaded, $"value {rig.Version}")).Start())
            {
                rig.RenderVersion(1);
                Check("EffectTiming_OwnRenderEffectRendersAgain", rig, H.FindText("own fallback value 2") is not null);
            }

            // The boundary's fallback unmounts a component whose cleanup changes one outside it.
            Action<int>? setOutside = null;
            using (var rig = new SyncRig(H, rig => VStack(
                ErrorBoundary(
                    RenderEachTime(ctx =>
                    {
                        int v = rig.Version;
                        ctx.UseEffect(() => () => { if (rig.Version == 1) setOutside!(1); }, Array.Empty<object>());
                        ctx.UseEffect(() => { if (v == 1) throw new InvalidOperationException("inside"); }, v);
                        return TextBlock("inside output");
                    }),
                    ex => TextBlock($"boundary {ex.Message}")),
                RenderEachTime(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setOutside = setN;
                    ctx.UseEffect(() => { if (n == 1) throw new InvalidOperationException("outside"); }, n);
                    return TextBlock($"outside {n}");
                }))).Start())
            {
                rig.RenderVersion(1);
                Check("EffectTiming_CleanupDuringFallback", rig, rig.Errors.Contains("Effects outside")
                    && H.FindText("boundary inside") is not null && H.FindText("boundary outside") is null);
            }

            // A fallback's own effect is not part of the loop it replaces.
            Action<int>? setLooping = null;
            using (var rig = new SyncRig(H, rig => ErrorBoundary(
                Memo(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setLooping = setN;
                    ctx.UseEffect(() => { if (n > 0) setN(n + 1); }, n);
                    return TextBlock($"looping {n}");
                }),
                _ => Memo(ctx =>
                {
                    ctx.UseEffect(() => rig.Log.Add("fallback effect"), Array.Empty<object>());
                    return TextBlock("loop ended");
                }))).Start())
            {
                setLooping!(1);
                Check("EffectTiming_FallbackOfALoop", rig, rig.Log is ["fallback effect"] && H.FindText("loop ended") is not null);
            }
            return Task.CompletedTask;
        }

        private void Check(string name, SyncRig rig, bool condition) =>
            H.Check(name, condition, $"errors={string.Join(";", rig.Errors)} log={string.Join(";", rig.Log)} text={H.FindTextContaining("")?.Text}");
    }

    /// <summary>
    /// Several effects of one pass in a window: each failure reaches the app's handler once, also
    /// when another one's fallback removed the component or an effect disposed the host.
    /// </summary>
    internal sealed class EveryFailureIsReported(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var errors = new List<string>();
            Action<int>? setRoot = null;
            Element Fails(string name, int n, Element? below = null) => RenderEachTime(ctx =>
            {
                ctx.UseEffect(() => { if (n == 1) throw new InvalidOperationException(name); }, n);
                return Border(below ?? TextBlock(name));
            });

            var host = H.CreateHost();
            host.RenderErrorHandler = e => { errors.Add(e.Exception.Message); return TextBlock($"handled {e.Exception.Message}"); };
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setRoot = setN;
                return Fails("parent", n, Fails("child", n));
            });
            await host.WaitForIdleAsync();
            setRoot!(1);
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_ParentAndChildFail", errors is ["parent", "child"]
                && H.FindText("handled parent") is not null && H.FindText("handled child") is null, string.Join(",", errors));

            // The child's own boundary goes away with the parent's output, so it can't show the failure.
            // Two failures in one boundary are one fallback, and the handler hears of neither.
            errors.Clear();
            var bounded = H.CreateHost();
            bounded.RenderErrorHandler = e => { errors.Add(e.Exception.Message); return TextBlock($"handled {e.Exception.Message}"); };
            bounded.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setRoot = setN;
                return VStack(
                    Fails("parent", n, ErrorBoundary(Fails("child", n), ex => TextBlock($"child boundary {ex.Message}"))),
                    ErrorBoundary(VStack(Fails("first", n), Fails("second", n)), ex => TextBlock($"both {ex.Message}")));
            });
            await bounded.WaitForIdleAsync();
            setRoot!(1);
            await bounded.WaitForIdleAsync();
            H.Check("EffectTiming_BoundaryRemovedByParent", errors is ["parent", "child"] && H.FindText("both first") is not null
                && H.FindTextContaining("child boundary") is null, string.Join(",", errors));

            // A boundary's fallback that throws goes to the host, after the sibling's failure is reported.
            errors.Clear();
            var escapes = H.CreateHost();
            escapes.RenderErrorHandler = e => { errors.Add($"{e.IsHostLevel}:{e.Exception.Message}"); return TextBlock($"handled {e.Exception.Message}"); };
            escapes.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setRoot = setN;
                return VStack(
                    ErrorBoundary(Fails("first", n), _ => throw new InvalidOperationException("fallback")),
                    Fails("sibling", n));
            });
            await escapes.WaitForIdleAsync();
            setRoot!(1);
            await escapes.WaitForIdleAsync();
            H.Check("EffectTiming_FallbackThrowsBesideFailure", errors is ["False:sibling", "True:fallback"]
                && H.FindText("handled fallback") is not null, string.Join(",", errors));

            errors.Clear();
            var disposed = H.CreateHost();
            disposed.RenderErrorHandler = e => { errors.Add(e.Exception.Message); return null; };
            disposed.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setRoot = setN;
                return VStack(Fails("before", n), RenderEachTime(last =>
                {
                    last.UseEffect(() => { if (n == 1) disposed.Dispose(); }, n);
                    return TextBlock("last");
                }));
            });
            await disposed.WaitForIdleAsync();
            setRoot!(1);
            await Harness.Render();
            H.Check("EffectTiming_FailureBeforeDispose", errors is ["before"], string.Join(",", errors));

            // The app's own fallback fails and disposes the host: its handler isn't asked again.
            errors.Clear();
            int fallbackRan = 0;
            var guarded = H.CreateHost();
            guarded.RenderErrorHandler = e =>
            {
                errors.Add(e.Exception.Message);
                return VStack(
                    Memo(ctx =>
                    {
                        ctx.UseEffect(() => { fallbackRan++; throw new InvalidOperationException("fallback"); }, Array.Empty<object>());
                        return TextBlock("app fallback");
                    }),
                    Memo(ctx =>
                    {
                        ctx.UseEffect(() => guarded.Dispose(), Array.Empty<object>());
                        return TextBlock("disposes");
                    }));
            };
            guarded.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setRoot = setN;
                return n == 0 ? TextBlock("root") : throw new InvalidOperationException("root");
            });
            await guarded.WaitForIdleAsync();
            setRoot!(1);
            await Harness.Render();
            H.Check("EffectTiming_AppFallbackFailsAndDisposes", errors is ["root"] && fallbackRan == 1,
                $"{string.Join(",", errors)} ran={fallbackRan}");
        }
    }

    /// <summary>
    /// Built-in strings an effect reads are in the locale around its component, as while it renders.
    /// </summary>
    internal sealed class EffectReadsLocale(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            const string Key = Microsoft.UI.Reactor.Localization.ReactorStringKeys.CommandCut;
            string? rendered = null, inEffect = null, outside = null;
            var host = H.CreateHost();
            host.Mount(_ => VStack(
                LocaleProvider("en-US", Memo(ctx =>
                {
                    rendered = Microsoft.UI.Reactor.Localization.ReactorStrings.Get(Key);
                    ctx.UseEffect(() => { inEffect = Microsoft.UI.Reactor.Localization.ReactorStrings.Get(Key); }, Array.Empty<object>());
                    return TextBlock("localized");
                }), pseudoLocalize: true),
                Memo(ctx =>
                {
                    ctx.UseEffect(() => { outside = Microsoft.UI.Reactor.Localization.ReactorStrings.Get(Key); }, Array.Empty<object>());
                    return TextBlock("not localized");
                })));
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_EffectReadsLocale", rendered is not null && rendered == inEffect && outside is not null && outside != rendered,
                $"rendered={rendered} effect={inEffect} outside={outside}");
        }
    }

    private enum Page { First, Second }

    /// <summary>
    /// An effect that navigates and then throws: the failure is reported for the page that threw,
    /// and the navigation still happens.
    /// </summary>
    internal sealed class NavigateThenFail(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var errors = new List<string>();
            var host = H.CreateHost();
            host.RenderErrorHandler = e => { errors.Add($"{e.ComponentName}:{e.Exception.Message}"); return TextBlock("page-fallback"); };
            host.Mount(ctx =>
            {
                var nav = ctx.UseNavigation(Page.First);
                return NavigationHost(nav, page => page == Page.First
                    ? Component<ThrowsInEffect, ThrowProps>(new("page", () => nav.Navigate(Page.Second)))
                    : TextBlock("second page")) with { Transition = Microsoft.UI.Reactor.Navigation.NavigationTransition.None };
            });
            await host.WaitForIdleAsync();
            await Harness.Render();
            H.Check("EffectTiming_NavigateThenFail", errors is ["ThrowsInEffect:page boom"]
                && H.FindText("second page") is not null, string.Join(";", errors));
        }
    }

    private sealed class ThrowsInCleanupAndEffect : Component
    {
        public override Element Render()
        {
            UseEffect(() => () => throw new InvalidOperationException("cleanup boom"));
            UseEffect(() => throw new InvalidOperationException("fallback effect boom"));
            return TextBlock("bad host fallback");
        }
    }

    /// <summary>
    /// A host-level fallback that fails in its effects, with a cleanup that fails too, ends on the
    /// neutral panel. Nothing catches an exception that leaves the host's error path.
    /// </summary>
    internal sealed class FailingHostFallback(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var stage in Stage.Both(H))
                using (stage)
                {
                    var fail = true;
                    Action<int>? set = null;
                    stage.OnError(_ => Component<ThrowsInCleanupAndEffect>());
                    stage.Mount(ctx =>
                    {
                        (_, set) = ctx.UseState(0);
                        return fail ? throw new InvalidOperationException("root boom") : TextBlock("recovered");
                    });
                    await stage.Idle();
                    await Harness.Render();
                    H.Check($"{stage.Prefix}_FailingHostFallback", H.FindText("bad host fallback") is null
                        && H.FindTextContaining("Something went wrong") is not null);

                    fail = false;
                    set!(1);
                    await stage.Idle();
                    await Harness.Render();
                    H.Check($"{stage.Prefix}_FailingHostFallbackRecovers", H.FindText("recovered") is not null);
                }
        }
    }

    /// <summary>
    /// Rows of a list whose items array never changes, realized by an effect's own layout pass: a
    /// failing one shows its fallback though the list has nothing to update.
    /// </summary>
    internal sealed class StableListRow(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            host.RenderErrorHandler = _ => TextBlock("list-row-fallback");
            Element[] items = [Component<Row, RowProps>(new RowProps(0, log)), Component<Row, RowProps>(new RowProps(1, log))];
            host.Mount(_ => VStack(
                ListView(items).Height(200),
                RenderEachTime(forcer =>
                {
                    forcer.UseEffect(() => (H.Window.Content as UIElement)?.UpdateLayout());
                    return TextBlock("list-forcer");
                })));
            await host.WaitForIdleAsync();
            await Harness.Render();
            var entries = log.Take();
            H.Check("EffectTiming_StableListRow", entries == "row0 sees row-text-0"
                && H.FindText("list-row-fallback") is not null && H.FindText("row-text-1") is null, entries);
        }
    }

    // Subscribes and queues an effect, then has a child that fails to mount.
    private sealed class HalfMounted : Component<Source>
    {
        public override Element Render()
        {
            UseObservable(Props);
            UseEffect(() => Props.Value = "effect ran");
            return VStack(Component<ThrowsInRender>());
        }
    }

    /// <summary>
    /// Whatever goes wrong while a boundary shows its fallback, the failed content is torn down in
    /// full: a cleanup that throws doesn't stop the fallback, and a fallback that fails to mount
    /// leaves no subscription and no effect behind.
    /// </summary>
    internal sealed class BoundaryTeardown(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(_ => VStack(
                ErrorBoundary(Component<ThrowsInCleanupAndEffect>(), ex => TextBlock($"caught {ex.Message}")),
                TextBlock("cleanup sibling")));
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_ThrowingCleanupKeepsBoundary", H.FindText("caught fallback effect boom") is not null
                && H.FindText("cleanup sibling") is not null, H.FindTextContaining("caught")?.Text ?? "");

            var source = new Source();
            host.Mount(_ => ErrorBoundary(
                ErrorBoundary(Component<ThrowsInEffect, ThrowProps>(new("child")), _ => Component<HalfMounted, Source>(source)),
                ex => TextBlock($"outer caught {ex.Message}")));
            await host.WaitForIdleAsync();
            H.Check("EffectTiming_FailedFallbackLeavesNothing", H.FindText("outer caught render boom") is not null
                && source.Subscribers == 0 && source.Value == "initial", $"subscribers={source.Subscribers} value={source.Value}");
        }
    }

    /// <summary>The fallback of a row that isn't in the tree yet resolves theme brushes for the list's theme.</summary>
    internal sealed class RowFallbackTheme(Harness h) : SelfTestFixtureBase(h)
    {
        private const string Key = "EffectTimingRowBrush", Target = "EffectTimingRowTarget";

        public override async Task RunAsync()
        {
            var light = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 0, 0, 200));
            var dark = new SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 200, 0, 0));
            var dictionary = new ResourceDictionary();
            dictionary.ThemeDictionaries["Light"] = new ResourceDictionary { [Key] = light };
            dictionary.ThemeDictionaries["Dark"] = new ResourceDictionary { [Key] = dark };
            Application.Current.Resources.MergedDictionaries.Add(dictionary);
            ThemeRef.InvalidateResolutionCache();
            try
            {
                bool appIsDark = Application.Current.RequestedTheme == ApplicationTheme.Dark;
                var host = H.CreateHost();
                host.RenderErrorHandler = _ => TextBlock("themed-fallback").Resources(r => r.Set(Target, Theme.Ref(Key)));
                host.Mount(_ => VStack(LazyVStack(new[] { 0 }, i => i.ToString(),
                        (_, _) => Component<ThrowsInEffect, ThrowProps>(new("row"))).Height(100))
                    .RequestedTheme(appIsDark ? ElementTheme.Light : ElementTheme.Dark));
                await host.WaitForIdleAsync();
                await Harness.Render();
                var expected = appIsDark ? light : dark;
                var shown = H.FindText("themed-fallback");
                H.Check("EffectTiming_RowFallbackTheme", shown is not null
                    && shown.Resources.TryGetValue(Target, out var brush) && ReferenceEquals(brush, expected));
            }
            finally
            {
                Application.Current.Resources.MergedDictionaries.Remove(dictionary);
                ThemeRef.InvalidateResolutionCache();
            }
        }
    }
}
