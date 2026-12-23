using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Diagnostics;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Reactor.Tests.Shared;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Component-scoped re-render (issues #1921, #1917). A state setter renders only the component
/// that owns it: the ancestors (class components with or without a custom ShouldUpdate, function
/// components, the root) skip their renders and the pass descends through the output they already
/// have. A context change reaches its consumers below a component that skipped its render.
/// </summary>
internal static class ComponentScopedRenderFixtures
{
    private sealed class Log
    {
        public int Root, RootEffects, PropsParent, PropsParentEffects, AlwaysParent, Func, Leaf, LeafEffects, Sibling;
        public Action<int>? SetLeaf;
        public int LeafValue = -1;
    }

    private sealed record LogProps(Log Log);

    private sealed class PropsParent : Component<LogProps>
    {
        public override Element Render()
        {
            Props.Log.PropsParent++;
            UseEffect(() => { Props.Log.PropsParentEffects++; }, Props.Log.PropsParent);
            return VStack(Component<AlwaysParent, LogProps>(Props), Component<Sibling, LogProps>(Props));
        }
    }

    // Opts back into every parent render; an unchanged element still skips it.
    private sealed class AlwaysParent : Component<LogProps>
    {
        protected internal override bool ShouldUpdate(LogProps? oldProps, LogProps? newProps) => true;

        public override Element Render()
        {
            Props.Log.AlwaysParent++;
            var log = Props.Log;
            return RenderEachTime(_ =>
            {
                log.Func++;
                return Border(Component<Leaf, LogProps>(new LogProps(log)));
            });
        }
    }

    private sealed class Leaf : Component<LogProps>
    {
        public override Element Render()
        {
            var log = Props.Log;
            log.Leaf++;
            var (count, setCount) = UseState(0);
            log.SetLeaf = setCount;
            log.LeafValue = count;
            UseEffect(() => { log.LeafEffects++; }, log.Leaf);
            return VStack(TextBlock($"scoped-leaf:{count}"), Button("scoped-leaf+", () => setCount(count + 1)));
        }
    }

    private sealed class Sibling : Component<LogProps>
    {
        public override Element Render()
        {
            Props.Log.Sibling++;
            return TextBlock("scoped-sibling");
        }
    }

    private static string Describe(Log log, Reconciler reconciler) =>
        $"root={log.Root} rootFx={log.RootEffects} props={log.PropsParent} propsFx={log.PropsParentEffects} " +
        $"always={log.AlwaysParent} func={log.Func} leaf={log.Leaf} leafFx={log.LeafEffects} sibling={log.Sibling} " +
        $"misses={reconciler.DebugScopedRenderMisses}";

    /// <summary>
    /// Clicking the leaf's own button renders the leaf and nothing above or beside it, and runs
    /// only the leaf's effect.
    /// </summary>
    internal sealed class ChildStateRendersOnlyChild(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                log.Root++;
                ctx.UseEffect(() => { log.RootEffects++; }, log.Root);
                return Component<PropsParent, LogProps>(new LogProps(log));
            });
            await Harness.Render();
            H.Check("ScopedRender_Mount", H.FindText("scoped-leaf:0") is not null
                && (log.Root, log.PropsParent, log.AlwaysParent, log.Func, log.Leaf, log.Sibling) == (1, 1, 1, 1, 1, 1),
                Describe(log, host.Reconciler));

            var before = (log.Root, log.RootEffects, log.PropsParent, log.PropsParentEffects, log.AlwaysParent, log.Func, log.Sibling);
            for (int click = 1; click <= 2; click++)
            {
                H.ClickButton("scoped-leaf+");
                await Harness.Render();
                H.Check($"ScopedRender_Click{click}_LeafRendered", H.FindText($"scoped-leaf:{click}") is not null
                    && log.Leaf == 1 + click && log.LeafEffects == 1 + click, Describe(log, host.Reconciler));
            }

            H.Check("ScopedRender_AncestorsAndSiblingSkipped",
                (log.Root, log.RootEffects, log.PropsParent, log.PropsParentEffects, log.AlwaysParent, log.Func, log.Sibling) == before,
                Describe(log, host.Reconciler));
            H.Check("ScopedRender_NoMisses", host.Reconciler.DebugScopedRenderMisses == 0, Describe(log, host.Reconciler));
        }
    }

    private static readonly Context<int> Value = new(0);

    // Counts its renders in the array its props carry (same array, so the props stay equal).
    private sealed record MiddleProps(string Label, int[] Renders);

    private sealed class Middle : Component<MiddleProps>
    {
        public override Element Render()
        {
            Props.Renders[0]++;
            return Component<Consumer>();
        }
    }

    private sealed class Consumer : Component
    {
        public override Element Render() => TextBlock($"ctx-value:{UseContext(Value)}");
    }

    private static async Task CheckContextReachesConsumer(Harness h, string prefix, Func<int, MiddleProps, Element> wrap)
    {
        var renders = new int[1];
        Action<int>? setValue = null;
        Action<string>? setLabel = null;
        var host = h.CreateHost();
        host.Mount(ctx =>
        {
            var (n, setN) = ctx.UseState(0);
            setValue = setN;
            var (label, setL) = ctx.UseState("same props every render");
            setLabel = setL;
            return wrap(n, new MiddleProps(label, renders));
        });
        await Harness.Render();
        h.Check($"{prefix}_Mount", h.FindText("ctx-value:0") is not null && renders[0] == 1, $"middle={renders[0]}");

        int passes = 0;
        host.OnRenderComplete = (_, _, _) => passes++;
        for (int n = 1; n <= 2; n++)
        {
            setValue!(n);
            await host.WaitForIdleAsync();
            h.Check($"{prefix}_Bump{n}_ConsumerUpdated", h.FindText($"ctx-value:{n}") is not null && passes == n,
                $"passes={passes} middle={renders[0]}");
        }
        h.Check($"{prefix}_MiddleSkipped", renders[0] == 1, $"middle={renders[0]}");

        // Then an unrelated re-render of the memoized component: the consumer keeps the latest value.
        setLabel!("other props");
        await host.WaitForIdleAsync();
        h.Check($"{prefix}_LaterRenderKeepsValue", renders[0] == 2 && h.FindText("ctx-value:2") is not null,
            $"middle={renders[0]}");
    }

    /// <summary>
    /// #1917: the provider sits on the memo-skipped component's own element; the consumer below
    /// it updates in the same pass.
    /// </summary>
    internal sealed class ContextOnSkippedComponent(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckContextReachesConsumer(H, "ScopedRender_CtxOnComponent",
            (n, props) => Component<Middle, MiddleProps>(props).Provide(Value, n));
    }

    /// <summary>#1917: the provider sits on a wrapper element above the memo-skipped component.</summary>
    internal sealed class ContextOnWrapper(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckContextReachesConsumer(H, "ScopedRender_CtxOnWrapper",
            (n, props) => Border(Component<Middle, MiddleProps>(props)).Provide(Value, n));
    }

    private sealed class PanelMiddle : Component<MiddleProps>
    {
        public override Element Render()
        {
            Props.Renders[0]++;
            return VStack(TextBlock("panel-middle"), Component<Consumer>());
        }
    }

    /// <summary>
    /// #1917 through a panel: the memo-skipped component's output is a panel whose children array
    /// is reused, so the dirty-only child pass must not run while a provider changed (nothing is
    /// self-triggered, and the consumer is found only by the full walk's context check).
    /// </summary>
    internal sealed class ContextThroughReusedPanel(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var renders = new int[1];
            Action<int>? setValue = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (n, setN) = ctx.UseState(0);
                setValue = setN;
                return Component<PanelMiddle, MiddleProps>(new MiddleProps("same", renders)).Provide(Value, n);
            });
            await Harness.Render();
            setValue!(3);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_CtxPanel_ConsumerUpdated", H.FindText("ctx-value:3") is not null && renders[0] == 1,
                $"middle={renders[0]}");
        }
    }

    private sealed class CountedChild : Component<int[]>
    {
        public override Element Render()
        {
            Props[0]++;
            return TextBlock("counted-child");
        }
    }

    /// <summary>
    /// A forced pass (hot reload) that also walks a memoized children array toward a component
    /// that set state must still re-render the siblings, so the dirty-only child pass must not
    /// skip them.
    /// </summary>
    internal sealed class ForcedPassReachesMemoizedChildren(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var renders = new int[1];
            var log = new Log();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var children = ctx.UseMemo(() => new Element[]
                {
                    Component<FlyoutCounter, LogProps>(new LogProps(log)),
                    Component<CountedChild, int[]>(renders),
                }, Array.Empty<object>());
                return VStack(children);
            });
            await host.WaitForIdleAsync();
            int before = renders[0];
            log.SetLeaf!(1);
            host.RequestRender(force: true);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_Forced_MemoizedChildRendered", renders[0] > before && log.LeafValue == 1,
                $"renders={renders[0] - before} value={log.LeafValue}");
        }
    }

    private sealed record RowProps(int Index, int[] Renders);

    private sealed class Row : Component<RowProps>
    {
        public override Element Render()
        {
            Props.Renders[Props.Index]++;
            var (count, setCount) = UseState(0);
            return Button($"row-{Props.Index}:{count}", () => setCount(count + 1));
        }
    }

    /// <summary>
    /// A keyed list owned by a component that skips its render: clicking one row visits only that
    /// row (the dirty-only child pass), renders it alone, and no sibling renders.
    /// </summary>
    internal sealed class KeyedListVisitsOnlyDirtyRow(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            const int Count = 50;
            var renders = new int[Count];
            var host = H.CreateHost();
            host.Mount(_ => VStack(Enumerable.Range(0, Count)
                .Select(i => (Element)Component<Row, RowProps>(new RowProps(i, renders)).WithKey($"row{i}"))
                .ToArray()));
            await Harness.Render();
            H.Check("ScopedRender_Keyed_Mount", renders.All(r => r == 1) && H.FindText("row-17:0") is not null);

            int before = host.Reconciler.DebugDirtyOnlyChildPasses;
            H.ClickButton("row-17:0");
            await Harness.Render();
            H.Check("ScopedRender_Keyed_RowUpdated", H.FindText("row-17:1") is not null && renders[17] == 2,
                $"row17={renders[17]}");
            H.Check("ScopedRender_Keyed_SiblingsSkipped", renders.Where((_, i) => i != 17).All(r => r == 1),
                $"rendered={string.Join(",", renders.Select((r, i) => (r, i)).Where(p => p.r != 1).Select(p => p.i))}");
            H.Check("ScopedRender_Keyed_DirtyOnlyPass", host.Reconciler.DebugDirtyOnlyChildPasses > before,
                $"passes={host.Reconciler.DebugDirtyOnlyChildPasses - before}");
        }
    }

    private sealed record LazyHostElement(Element Child, bool NeverReconcile) : Element;

    // Reconciles its child only when its own element changes, so a pass that reuses the element
    // never reaches a component below it: the safety net has to catch that.
    private sealed class LazyHostHandler : IElementHandler<LazyHostElement, Microsoft.UI.Xaml.Controls.Border>
    {
        public Microsoft.UI.Xaml.Controls.Border Mount(MountContext ctx, LazyHostElement element)
            => new() { Child = ctx.MountChild(element.Child) };

        public void Update(UpdateContext ctx, LazyHostElement oldEl, LazyHostElement newEl, Microsoft.UI.Xaml.Controls.Border control)
        {
            if (ReferenceEquals(oldEl, newEl) || newEl.NeverReconcile) return;
            var next = ctx.ReconcileChild(oldEl.Child, newEl.Child, control.Child);
            if (!ReferenceEquals(next, control.Child)) control.Child = next;
        }
    }

    private sealed class EchoCounter : Component<LogProps>
    {
        public override Element Render()
        {
            var log = Props.Log;
            log.Leaf++;
            var (count, setCount) = UseState(0);
            var (echo, setEcho) = UseState(0);
            log.SetLeaf = setCount;
            log.LeafValue = count;
            // Sets its own state again after each render, so the node is marked again during the
            // pass that reached it: that is not a miss.
            UseEffect(() => { if (echo != count) setEcho(count); }, count, echo);
            return TextBlock($"echo:{count}/{echo}");
        }
    }

    private static async Task<(int Passes, int Misses, Log Log, ReactorHost Host)> RunMiss(Harness h, bool neverReconcile)
    {
        var log = new Log();
        var host = h.CreateHost();
        host.Reconciler.RegisterHandler<LazyHostElement, Microsoft.UI.Xaml.Controls.Border>(new LazyHostHandler());
        host.Mount(_ => new LazyHostElement(
            Component<FlyoutCounter, LogProps>(new LogProps(log)),
            neverReconcile));
        await host.WaitForIdleAsync();
        int passes = 0, misses = host.Reconciler.DebugScopedRenderMisses;
        host.OnRenderComplete = (_, _, _) => passes++;
        log.SetLeaf!(1);
        await host.WaitForIdleAsync();
        await Harness.Render();
        return (passes, host.Reconciler.DebugScopedRenderMisses - misses, log, host);
    }

    /// <summary>
    /// A container that never walks down to a component the pass set out to reach: the pass
    /// misses it, its ancestors are marked, and one more full pass delivers the update. A
    /// container that never reconciles its child is escalated once, not in a loop.
    /// </summary>
    internal sealed class MissedComponentGetsOneFullPass(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var (passes, misses, log, _) = await RunMiss(H, neverReconcile: false);
            H.Check("ScopedRender_Miss_Delivered", log.LeafValue == 1 && misses == 1 && passes == 2,
                $"passes={passes} misses={misses} value={log.LeafValue}");

            (passes, misses, log, var host) = await RunMiss(H, neverReconcile: true);
            H.Check("ScopedRender_Miss_EscalatedOnce", misses == 1 && passes == 2 && host.IsIdle && log.LeafValue == 0,
                $"passes={passes} misses={misses} value={log.LeafValue}");

            // A later, independent state change on the still-missed component gets its own recovery.
            int missesBefore = host.Reconciler.DebugScopedRenderMisses, passesAgain = 0;
            host.OnRenderComplete = (_, _, _) => passesAgain++;
            log.SetLeaf!(2);
            await host.WaitForIdleAsync();
            await Harness.Render();
            H.Check("ScopedRender_Miss_FreshRequestRecoversAgain",
                host.Reconciler.DebugScopedRenderMisses - missesBefore == 1 && passesAgain == 2,
                $"passes={passesAgain} misses={host.Reconciler.DebugScopedRenderMisses - missesBefore}");
        }
    }

    /// <summary>
    /// Negative control for the safety net: a component the pass reached, whose effect sets its
    /// own state again during that pass, is not counted as a miss.
    /// </summary>
    internal sealed class ReMarkedComponentIsNotAMiss(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            host.Mount(_ => VStack(Component<EchoCounter, LogProps>(new LogProps(log))));
            await host.WaitForIdleAsync();
            int misses = host.Reconciler.DebugScopedRenderMisses;
            log.SetLeaf!(1);
            await host.WaitForIdleAsync();
            await Harness.Render();
            H.Check("ScopedRender_ReMarked_NotAMiss", H.FindText("echo:1/1") is not null
                && host.Reconciler.DebugScopedRenderMisses == misses,
                $"misses={host.Reconciler.DebugScopedRenderMisses - misses}");
        }
    }

    private sealed class FlyoutCounter : Component<LogProps>
    {
        public override Element Render()
        {
            var log = Props.Log;
            log.Leaf++;
            var (count, setCount) = UseState(0);
            log.SetLeaf = setCount;
            log.LeafValue = count;
            return TextBlock($"flyout-count:{count}");
        }
    }

    /// <summary>
    /// A component in a closed flyout has no visual path to the root control, so the pass can't
    /// walk down to it. Its ancestors are marked before the pass (as every request did before
    /// component-scoped rendering) and it still updates in that one pass.
    /// </summary>
    internal sealed class ClosedFlyoutContent(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                log.Root++;
                return Memo(_ => Border(TextBlock("flyout-carrier"))
                    .WithFlyout(Component<FlyoutCounter, LogProps>(new LogProps(log))));
            });
            await Harness.Render();
            H.Check("ScopedRender_Flyout_Mount", log.SetLeaf is not null && log.LeafValue == 0, Describe(log, host.Reconciler));

            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            log.SetLeaf!(1);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_Flyout_Updated", log.LeafValue == 1 && passes == 1
                && host.Reconciler.DebugScopedRenderMisses == 0,
                $"passes={passes} {Describe(log, host.Reconciler)}");
        }
    }

    // ── What the pass reports (ComponentRendered and the perf provider) ──────────────────

    // Setters the trace components below hand out, by component name.
    private sealed class TraceProbe
    {
        public Dictionary<string, Action<int>> Set { get; init; } = new();
        public required Func<TraceProbe, Element> Content;
        public required Func<TraceProbe, Element> MiddleContent;
        public Action<int>? InEffect;

        // Unequal to this probe (compared by reference) but sharing its setters: changed props.
        public TraceProbe Copy() => new() { Set = Set, Content = Content, MiddleContent = MiddleContent };
    }

    private sealed class TraceRoot(TraceProbe probe) : Component
    {
        public override Element Render()
        {
            var (n, setN) = UseState(0);
            probe.Set[nameof(TraceRoot)] = setN;
            return VStack(TextBlock($"trace-root:{n}"), probe.Content(probe)).Provide(Value, n);
        }
    }

    private sealed class TraceMiddle : Component<TraceProbe>
    {
        public override Element Render()
        {
            var (_, setN) = UseState(0);
            Props.Set[nameof(TraceMiddle)] = setN;
            return Props.MiddleContent(Props);
        }
    }

    private sealed class TraceTicker : Component<TraceProbe>
    {
        public override Element Render()
        {
            var (n, setN) = UseState(0);
            Props.Set[nameof(TraceTicker)] = setN;
            // A new array each time: equal content, but the child's memo gate sees a change.
            return VStack(TextBlock($"trace-ticker:{n}"), Component<TraceCard, int[]>([1, 2]));
        }
    }

    private sealed class TraceCard : Component<int[]>
    {
        public override Element Render() => TextBlock($"trace-card:{Props.Length}");
    }

    private sealed class CachedConsumer : Component
    {
        public override Element Render() => TextBlock($"cached:{UseContext(Value)}");
    }

    private sealed class FreshConsumer : Component
    {
        public override Element Render() => TextBlock($"fresh:{UseContext(Value)}");
    }

    private static string PerfName(CapturedEtwEvent e) => (string)e.Fields["name"];

    /// <summary>
    /// Only a memo gate writes a hit or a miss. A state change in Ticker walks through
    /// Root &gt; Middle &gt; function component without a gate running, so those write no
    /// <c>ComponentSkip</c>, while Ticker's child, handed a new array, is a miss each time. The
    /// same for a reused element that renders because of a context. A root render, which creates
    /// Middle's element again, is the control: its gate runs and the skip is written.
    /// </summary>
    internal sealed class TraceCountsOnlyMemoGates(Harness h) : SelfTestFixtureBase(h)
    {
        private const int Ticks = 5;

        public override async Task RunAsync()
        {
            var cached = Component<CachedConsumer>();
            var probe = new TraceProbe
            {
                Content = p => VStack(Component<TraceMiddle, TraceProbe>(p), cached, Component<FreshConsumer>()),
                MiddleContent = p => RenderEachTime(_ => Border(Component<TraceTicker, TraceProbe>(p))),
            };
            ReactorHost? host = null;
            var run = await PerfTraceScenario.CaptureAsync(H, level: 4, ReactorPerfTrace.Keywords.Component,
                async () =>
                {
                    host = H.CreateHost();
                    host.Mount(new TraceRoot(probe));
                    await host.WaitForIdleAsync();
                    for (int i = 1; i <= Ticks; i++)
                    {
                        probe.Set[nameof(TraceTicker)](i);
                        await host.WaitForIdleAsync();
                    }
                    H.Check("ScopedRender_Trace_Ticked", H.FindText($"trace-ticker:{Ticks}") is not null);
                    probe.Set[nameof(TraceRoot)](1);
                    await host.WaitForIdleAsync();
                    H.Check("ScopedRender_Trace_ContextDelivered",
                        H.FindText("cached:1") is not null && H.FindText("fresh:1") is not null);
                },
                () => host?.Dispose());
            if (run is null)
            {
                foreach (var check in new[] { "WalkedThroughIsNoSkip", "GateSkipIsWritten", "NewPropsAreMisses", "ReusedElementIsNoMiss" })
                    H.Skip("ScopedRender_Trace_" + check, PerfTraceScenario.SkipReason);
                return;
            }

            var skips = run.Value.Events.Where(e => e.Name == "ComponentSkip").OrderBy(e => e.Timestamp).ToList();
            var updates = run.Value.Events.Where(e => e.Name == "ComponentRender" && e.Opcode == 1
                && (string)e.Fields["reason"] != "mount").ToList();
            var rootRender = updates.Single(e => PerfName(e) == nameof(TraceRoot));
            string detail = "skips=" + string.Join(",", skips.Select(PerfName)) + " renders="
                + string.Join(",", updates.Select(e => $"{PerfName(e)}:{e.Fields["reason"]}:{e.Fields["memoMiss"]}"));

            H.Check("ScopedRender_Trace_WalkedThroughIsNoSkip", skips.All(e => e.Timestamp > rootRender.Timestamp), detail);
            H.Check("ScopedRender_Trace_GateSkipIsWritten",
                skips.Select(PerfName).SequenceEqual([nameof(TraceMiddle)]), detail);
            var card = updates.Where(e => PerfName(e) == nameof(TraceCard)).ToList();
            H.Check("ScopedRender_Trace_NewPropsAreMisses",
                card.Count == Ticks && card.All(e => (bool)e.Fields["memoMiss"]), detail);
            // Both consumers render for the context; only the one whose element is new had a gate.
            H.Check("ScopedRender_Trace_ReusedElementIsNoMiss",
                updates.Where(e => PerfName(e) is nameof(CachedConsumer) or nameof(FreshConsumer))
                    .Select(e => (PerfName(e), (string)e.Fields["reason"], (bool)e.Fields["memoMiss"]))
                    .SequenceEqual([(nameof(CachedConsumer), "context", false), (nameof(FreshConsumer), "context", true)]),
                detail);
        }
    }

    /// <summary>
    /// Ancestors rendered for a change below them report <c>escalated</c> and no memo miss, on both
    /// providers and both hosts: for closed flyout content (marked before the pass), for a
    /// component a pass missed (marked for the recovery pass), and for a component or root that
    /// shows an app error fallback and retries. One that set its own state too reports <c>state</c>.
    /// </summary>
    internal sealed class EscalatedAncestorsSaySo(Harness h) : SelfTestFixtureBase(h)
    {
        private const string Root = nameof(TraceRoot), Middle = nameof(TraceMiddle), Ticker = nameof(TraceTicker);

        // Each round sets these components' state in one batch.
        private static readonly string[][] Requests = [[Ticker], [Middle, Ticker], [Root, Ticker]];

        private sealed record Shape(string Name, Func<TraceProbe, Element>? RootContent, Func<TraceProbe, Element> MiddleContent, string[] Expected);

        private static Element Throw(TraceProbe _) => throw new InvalidOperationException("trace boom");

        private static readonly Shape[] Shapes =
        [
            new("Flyout", null, p => Border(TextBlock("trace-carrier")).WithFlyout(Component<TraceTicker, TraceProbe>(p)),
            [
                $"{Root}:escalated {Middle}:escalated {Ticker}:state",
                $"{Root}:escalated {Middle}:state {Ticker}:state",
                $"{Root}:state {Middle}:escalated {Ticker}:state",
            ]),
            // The miss recovers in a second pass. When Middle set state itself, its render creates
            // the container's element again, so the first pass reaches the ticker. When only the
            // root did, Middle's memo gate skips, so the ticker is still missed.
            new("Miss", null, p => new LazyHostElement(Component<TraceTicker, TraceProbe>(p), NeverReconcile: false),
            [
                $"{Root}:escalated {Middle}:escalated {Ticker}:state",
                $"{Middle}:state {Ticker}:state",
                $"{Root}:state {Root}:escalated {Middle}:escalated {Ticker}:state",
            ]),
            // Middle always throws and the ticker sits in its fallback.
            new("Fallback", null, Throw,
            [
                $"{Middle}:escalated {Ticker}:state",
                $"{Middle}:state {Ticker}:state",
                $"{Root}:state {Middle}:escalated {Ticker}:state",
            ]),
            // The same, but each root render passes Middle new props: its memo gate lets that retry
            // through, so it keeps the gate's reason and counts as a miss.
            new("FallbackNewProps", p => Component<TraceMiddle, TraceProbe>(p.Copy()), Throw,
            [
                $"{Middle}:escalated {Ticker}:state",
                $"{Middle}:state {Ticker}:state",
                $"{Root}:state {Middle}:props:miss {Ticker}:state",
            ]),
            // The root throws, so there is no Middle.
            new("RootFallback", Throw, Throw,
            [
                $"{Root}:escalated {Ticker}:state",
                $"{Root}:escalated {Ticker}:state",
                $"{Root}:state {Ticker}:state",
            ]),
        ];

        public override async Task RunAsync()
        {
            foreach (var shape in Shapes)
            {
                await Run(shape, "Host", hostControl: false);
                await Run(shape, "HostControl", hostControl: true);
            }
        }

        private async Task Run(Shape shape, string hostName, bool hostControl)
        {
            var probe = new TraceProbe
            {
                Content = shape.RootContent ?? (p => Component<TraceMiddle, TraceProbe>(p)),
                MiddleContent = shape.MiddleContent,
            };
            RenderErrorHandler fallback = _ => Component<TraceTicker, TraceProbe>(probe);
            var events = new List<string>();
            var rounds = new List<string>();
            using var subscription = ReactorTrace.Subscribe(
                e =>
                {
                    if (e.EventName == nameof(ReactorEventSource.ComponentRendered)
                        && (string)e.Payload[0]! is nameof(TraceRoot) or nameof(TraceMiddle) or nameof(TraceTicker))
                        lock (events) events.Add($"{e.Payload[0]}:{e.Payload[2]}");
                },
                global::System.Diagnostics.Tracing.EventLevel.Verbose,
                ReactorEventSource.Keywords.RenderDetail);
            bool eventSource = ComponentRenderTrace.IsEnabled;

            string Take()
            {
                lock (events)
                {
                    var taken = string.Join(" ", events);
                    events.Clear();
                    return taken;
                }
            }

            Action? dispose = null;
            async Task Drive()
            {
                Func<Task> idle;
                Reconciler reconciler;
                if (hostControl)
                {
                    var control = new ReactorHostControl { RenderErrorHandler = fallback };
                    (idle, reconciler, dispose) = (() => control.WaitForIdleAsync(), control.Reconciler, control.Dispose);
                    reconciler.RegisterHandler<LazyHostElement, Microsoft.UI.Xaml.Controls.Border>(new LazyHostHandler());
                    control.Mount(new TraceRoot(probe));
                    H.SetContent(control);
                }
                else
                {
                    var host = H.CreateHost();
                    host.RenderErrorHandler = fallback;
                    (idle, reconciler, dispose) = (() => host.WaitForIdleAsync(), host.Reconciler, host.Dispose);
                    reconciler.RegisterHandler<LazyHostElement, Microsoft.UI.Xaml.Controls.Border>(new LazyHostHandler());
                    host.Mount(new TraceRoot(probe));
                }
                await Harness.WaitFor(() => probe.Set.ContainsKey(nameof(TraceTicker)), maxPasses: 32, perPassMs: 10);
                await idle();
                Take();

                for (int i = 0; i < Requests.Length; i++)
                {
                    foreach (var name in Requests[i].Where(probe.Set.ContainsKey)) probe.Set[name](i + 1);
                    await idle();
                    await Harness.Render();
                    rounds.Add(Take());
                }
            }

            string prefix = $"ScopedRender_Escalated_{shape.Name}_{hostName}";
            var run = await PerfTraceScenario.CaptureAsync(H, level: 4, ReactorPerfTrace.Keywords.Component, Drive, () => dispose?.Invoke());
            if (run is null)
            {
                try { await Drive(); }
                finally { dispose?.Invoke(); H.SetContent(null); }
            }

            string detail = string.Join(" | ", rounds);
            if (eventSource)
                H.Check(prefix + "_EventSource", rounds.SequenceEqual(shape.Expected.Select(e => e.Replace(":miss", ""))), detail);
            else
                H.Skip(prefix + "_EventSource", "EventSource disabled (NativeAOT)");

            if (run is null)
            {
                H.Skip(prefix + "_Perf", PerfTraceScenario.SkipReason);
                return;
            }
            var perf = string.Join(" ", run.Value.Events
                .Where(e => e.Name == "ComponentRender" && e.Opcode == 1 && (string)e.Fields["reason"] != "mount"
                    && PerfName(e) is nameof(TraceRoot) or nameof(TraceMiddle) or nameof(TraceTicker))
                .OrderBy(e => e.Timestamp).Select(e => $"{PerfName(e)}:{e.Fields["reason"]}{((bool)e.Fields["memoMiss"] ? ":miss" : "")}"));
            H.Check(prefix + "_Perf", perf == string.Join(" ", shape.Expected), perf);
        }
    }

    // Runs the probe's action from its effect after each state change, so during the pass.
    private sealed class EffectRequester : Component<TraceProbe>
    {
        public override Element Render()
        {
            var (n, setN) = UseState(0);
            var (other, setOther) = UseState(0);
            Props.Set[nameof(EffectRequester)] = setN;
            Props.Set["other"] = setOther;
            UseEffect(() => { if (n > 0) Props.InEffect!(n); }, n);
            return TextBlock($"effect-requester:{n}/{other}");
        }
    }

    /// <summary>
    /// A request already pending when a pass finds it missed a component: the recovery still
    /// renders the root, which creates the container's element again, and the component updates.
    /// The root reports <c>escalated</c> beside a component's request and <c>state</c> beside its own.
    /// </summary>
    internal sealed class MissRecoveryJoinsPendingRequest(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            await Run("Component", "other", "effect-requester:1/1", ComponentRenderTrace.Reasons.Escalated);
            await Run("Root", nameof(TraceRoot), "trace-root:1", ComponentRenderTrace.Reasons.State);
        }

        private async Task Run(string label, string effectTarget, string pendingText, string rootReason)
        {
            var log = new Log();
            var probe = new TraceProbe
            {
                Content = p => VStack(Component<EffectRequester, TraceProbe>(p),
                    new LazyHostElement(Component<FlyoutCounter, LogProps>(new LogProps(log)), NeverReconcile: false)),
                MiddleContent = _ => Empty(),
            };
            probe.InEffect = n => probe.Set[effectTarget](n);
            var rootReasons = new List<string>();
            using var subscription = ReactorTrace.Subscribe(
                e =>
                {
                    if (e.EventName == nameof(ReactorEventSource.ComponentRendered) && (string)e.Payload[0]! == nameof(TraceRoot))
                        lock (rootReasons) rootReasons.Add((string)e.Payload[2]!);
                },
                global::System.Diagnostics.Tracing.EventLevel.Verbose,
                ReactorEventSource.Keywords.RenderDetail);

            using var host = H.CreateHost();
            host.Reconciler.RegisterHandler<LazyHostElement, Microsoft.UI.Xaml.Controls.Border>(new LazyHostHandler());
            host.Mount(new TraceRoot(probe));
            await host.WaitForIdleAsync();
            lock (rootReasons) rootReasons.Clear();

            probe.Set[nameof(EffectRequester)](1);
            log.SetLeaf!(1);
            await host.WaitForIdleAsync();
            await Harness.Render();

            H.Check($"ScopedRender_MissJoins{label}_Delivered",
                log.LeafValue == 1 && host.Reconciler.DebugScopedRenderMisses == 1,
                $"value={log.LeafValue} misses={host.Reconciler.DebugScopedRenderMisses}");
            H.Check($"ScopedRender_MissJoins{label}_PendingApplied", H.FindText(pendingText) is not null);
            if (ComponentRenderTrace.IsEnabled)
                H.Check($"ScopedRender_MissJoins{label}_RootReason", rootReasons.SequenceEqual([rootReason]), string.Join(",", rootReasons));
            else
                H.Skip($"ScopedRender_MissJoins{label}_RootReason", "EventSource disabled (NativeAOT)");
        }
    }

    private sealed record CounterProps(string Name, Dictionary<string, Action<int>> Setters, List<string> Rendered, Element? Below = null);

    private sealed class Counter : Component<CounterProps>
    {
        public override Element Render()
        {
            var (count, setCount) = UseState(0);
            Props.Setters[Props.Name] = setCount;
            Props.Rendered.Add($"{Props.Name}:{count}");
            return VStack(TextBlock($"{Props.Name}:{count}"), Props.Below);
        }
    }

    /// <summary>
    /// Several components set state before one pass: a parent and a child on one path (either
    /// order), two in an open flyout one above the other, and one in the tree. All of them render
    /// in that pass, whichever was marked first, and nothing stays queued afterwards. Only the
    /// flyout's components, which are not under the root control, make the root render.
    /// </summary>
    internal sealed class SeveralRequestsInOnePass(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var setters = new Dictionary<string, Action<int>>();
            var rendered = new List<string>();
            Element Make(string name, Element? below = null) =>
                Component<Counter, CounterProps>(new CounterProps(name, setters, rendered, below));
            var inner = Make("inner");
            var outer = Make("outer", Border(inner));
            var flyInner = Make("fly-inner");
            var flyOuter = Make("fly-outer", Border(flyInner));

            var host = H.CreateHost();
            Microsoft.UI.Xaml.Controls.Border? carrier = null;
            int roots = 0;
            host.Mount(_ =>
            {
                roots++;
                return VStack(outer,
                    Border(TextBlock("carrier")).Set(b => carrier = b).WithFlyout(flyOuter), Make("last"));
            });
            await host.WaitForIdleAsync();
            Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.ShowAttachedFlyout(carrier!);
            await Harness.Render();
            await host.WaitForIdleAsync();
            var flyout = Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.GetAttachedFlyout(carrier!);
            H.Check("ScopedRender_Several_FlyoutOpen", flyout.IsOpen);

            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            string[][] orders =
            [
                ["inner", "outer"],
                ["outer", "inner"],
                ["last", "fly-outer", "fly-inner"],
                ["fly-inner", "fly-outer", "inner"],
            ];
            for (int i = 0; i < orders.Length; i++)
            {
                rendered.Clear();
                passes = roots = 0;
                int expectedRoots = orders[i].Any(name => name.StartsWith("fly", StringComparison.Ordinal)) ? 1 : 0;
                foreach (var name in orders[i]) setters[name](i + 1);
                await host.WaitForIdleAsync();
                H.Check($"ScopedRender_Several_{string.Join("_", orders[i])}",
                    orders[i].All(name => rendered.Contains($"{name}:{i + 1}")) && passes == 1 && roots == expectedRoots
                        && host.Reconciler.DebugScopedRenderMisses == 0 && host.Reconciler.SelfTriggeredCountForTest == 0,
                    $"passes={passes} roots={roots} rendered={string.Join(",", rendered)} misses={host.Reconciler.DebugScopedRenderMisses} " +
                    $"queued={host.Reconciler.SelfTriggeredCountForTest}");
            }
            flyout.Hide();
        }
    }

    /// <summary>
    /// A component that sets state and is removed by the pass that follows is not kept as pending,
    /// and neither is one whose setter is called after it unmounted.
    /// </summary>
    internal sealed class RemovedComponentIsNotKeptPending(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var setters = new Dictionary<string, Action<int>>();
            var rendered = new List<string>();
            Action<bool>? setShown = null;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (shown, set) = ctx.UseState(true);
                setShown = set;
                return VStack(TextBlock("kept"),
                    shown ? Component<Counter, CounterProps>(new CounterProps("removed", setters, rendered)) : null);
            });
            await host.WaitForIdleAsync();

            setters["removed"](1);
            setShown!(false);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_RemovedWhilePending", H.FindText("removed:0") is null && H.FindText("removed:1") is null
                && host.Reconciler.SelfTriggeredCountForTest == 0, $"queued={host.Reconciler.SelfTriggeredCountForTest}");

            setters["removed"](2);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_SetAfterUnmount", !rendered.Contains("removed:2")
                && host.Reconciler.SelfTriggeredCountForTest == 0, $"queued={host.Reconciler.SelfTriggeredCountForTest}");

            host.Mount(_ => Component<Counter, CounterProps>(new CounterProps("disposed", setters, rendered)));
            await host.WaitForIdleAsync();
            setters["disposed"](1);
            H.Check("ScopedRender_PendingBeforeDispose", host.Reconciler.SelfTriggeredCountForTest == 1);
            host.Dispose();
            int atDispose = host.Reconciler.SelfTriggeredCountForTest;
            setters["disposed"](2);
            H.Check("ScopedRender_NotKeptAfterDispose", atDispose == 0 && host.Reconciler.SelfTriggeredCountForTest == 0,
                $"atDispose={atDispose} later={host.Reconciler.SelfTriggeredCountForTest}");
        }
    }

    /// <summary>
    /// The owner of a closed flyout is one reused element, which a full render skips: its component
    /// inside the flyout still updates in one pass, through the ancestors the pass marked.
    /// </summary>
    internal sealed class ClosedFlyoutUnderReusedOwner(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var log = new Log();
            var owner = Border(Memo(_ => Border(TextBlock("reused-carrier"))
                .WithFlyout(Component<FlyoutCounter, LogProps>(new LogProps(log)))));
            var host = H.CreateHost();
            host.Mount(_ => VStack(TextBlock("header"), owner));
            await host.WaitForIdleAsync();

            int passes = 0;
            host.OnRenderComplete = (_, _, _) => passes++;
            log.SetLeaf!(1);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_FlyoutReusedOwner", log.LeafValue == 1 && passes == 1
                && host.Reconciler.DebugScopedRenderMisses == 0, $"passes={passes} {Describe(log, host.Reconciler)}");
        }
    }

    /// <summary>
    /// The cleanup of a component a pass removes sets the state of a sibling that pass has already
    /// gone by: the request outlives the pass and the next one renders the sibling.
    /// </summary>
    internal sealed class RequestMadeWhileThePassRuns(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var setters = new Dictionary<string, Action<int>>();
            var rendered = new List<string>();
            Action<bool>? setShown = null;
            var stays = Component<Counter, CounterProps>(new CounterProps("stays", setters, rendered));
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (shown, set) = ctx.UseState(true);
                setShown = set;
                return VStack(stays, shown
                    ? Memo(leaving =>
                    {
                        leaving.UseEffect(() => () => setters["stays"](5), Array.Empty<object>());
                        return TextBlock("leaving");
                    })
                    : null);
            });
            await host.WaitForIdleAsync();
            setShown!(false);
            await host.WaitForIdleAsync();
            H.Check("ScopedRender_RequestDuringPass", H.FindText("stays:5") is not null && H.FindText("leaving") is null
                && host.Reconciler.SelfTriggeredCountForTest == 0,
                $"rendered={string.Join(",", rendered)} queued={host.Reconciler.SelfTriggeredCountForTest}");
        }
    }
}
