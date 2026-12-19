using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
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

    private sealed class Middle : Component<string>
    {
        public static int Renders;

        public override Element Render()
        {
            Renders++;
            return Component<Consumer>();
        }
    }

    private sealed class Consumer : Component
    {
        public override Element Render() => TextBlock($"ctx-value:{UseContext(Value)}");
    }

    private static async Task CheckContextReachesConsumer(Harness h, string prefix, Func<int, string, Element> wrap)
    {
        Middle.Renders = 0;
        Action<int>? setValue = null;
        Action<string>? setLabel = null;
        var host = h.CreateHost();
        host.Mount(ctx =>
        {
            var (n, setN) = ctx.UseState(0);
            setValue = setN;
            var (label, setL) = ctx.UseState("same props every render");
            setLabel = setL;
            return wrap(n, label);
        });
        await Harness.Render();
        h.Check($"{prefix}_Mount", h.FindText("ctx-value:0") is not null && Middle.Renders == 1, $"middle={Middle.Renders}");

        int passes = 0;
        host.OnRenderComplete = (_, _, _) => passes++;
        for (int n = 1; n <= 2; n++)
        {
            setValue!(n);
            await host.WaitForIdleAsync();
            h.Check($"{prefix}_Bump{n}_ConsumerUpdated", h.FindText($"ctx-value:{n}") is not null && passes == n,
                $"passes={passes} middle={Middle.Renders}");
        }
        h.Check($"{prefix}_MiddleSkipped", Middle.Renders == 1, $"middle={Middle.Renders}");

        // Then an unrelated re-render of the memoized component: the consumer keeps the latest value.
        setLabel!("other props");
        await host.WaitForIdleAsync();
        h.Check($"{prefix}_LaterRenderKeepsValue", Middle.Renders == 2 && h.FindText("ctx-value:2") is not null,
            $"middle={Middle.Renders}");
    }

    /// <summary>
    /// #1917: the provider sits on the memo-skipped component's own element; the consumer below
    /// it updates in the same pass.
    /// </summary>
    internal sealed class ContextOnSkippedComponent(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckContextReachesConsumer(H, "ScopedRender_CtxOnComponent",
            (n, label) => Component<Middle, string>(label).Provide(Value, n));
    }

    /// <summary>#1917: the provider sits on a wrapper element above the memo-skipped component.</summary>
    internal sealed class ContextOnWrapper(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => CheckContextReachesConsumer(H, "ScopedRender_CtxOnWrapper",
            (n, label) => Border(Component<Middle, string>(label)).Provide(Value, n));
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
}
