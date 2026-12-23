using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// A panel's per-child attached-prop hook (<c>Panel&lt;&gt;.PerChildAttached</c>, which writes
/// <c>Grid.Row</c> and friends) used to run for every child after every Update, reading each
/// control back with a COM <c>GetAt</c>, which made a large grid that changes a few cells pay for
/// all of them. A hook declared <c>PerChildAttachedReadsAttachedOnly</c> now reruns only for
/// children whose attached hints changed or whose own setters ran, as long as the pass kept every
/// control in place; any other pass, and any hook that does not opt in, still walks every child.
/// </summary>
internal static class PanelAttachedPostPassFixtures
{
    private sealed record CountingPanelElement(Element[] Items) : Element;

    private static readonly List<string> HookCalls = new();

    private static string Describe(UIElement ui) => ui is TextBlock tb ? tb.Text : ui.GetType().Name;

    private static Panel<CountingPanelElement, StackPanel> Strategy(bool readsAttachedOnly) =>
        new(GetChildren: static e => e.Items, GetCollection: static c => c.Children)
        {
            PerChildAttached = static (_, ui, _) => HookCalls.Add(Describe(ui)),
            PerChildAttachedReadsAttachedOnly = readsAttachedOnly,
        };

    private sealed class CountingPanelHandler : DescriptorHandler<CountingPanelElement, StackPanel>
    {
        public CountingPanelHandler() : base(PanelDescriptor) { }

        private static readonly ControlDescriptor<CountingPanelElement, StackPanel> PanelDescriptor = new()
        {
            Children = new Panel<CountingPanelElement, StackPanel>(
                GetChildren: static e => e.Items,
                GetCollection: static c => c.Children)
            {
                PerChildAttached = static (_, ui, _) => HookCalls.Add(Describe(ui)),
                PerChildAttachedReadsAttachedOnly = true,
            },
        };
    }

    private sealed record FullWalkPanelElement(Element[] Items) : Element;

    private sealed class FullWalkPanelHandler : DescriptorHandler<FullWalkPanelElement, StackPanel>
    {
        public FullWalkPanelHandler() : base(PanelDescriptor) { }

        private static readonly ControlDescriptor<FullWalkPanelElement, StackPanel> PanelDescriptor = new()
        {
            Children = new Panel<FullWalkPanelElement, StackPanel>(
                GetChildren: static e => e.Items,
                GetCollection: static c => c.Children)
            {
                PerChildAttached = static (_, ui, _) => HookCalls.Add(Describe(ui)),
            },
        };
    }

    private static string Calls() => $"calls=[{string.Join(",", HookCalls)}]";

    /// <summary>
    /// An opted-in hook reruns only for a child whose attached hints changed or whose own setters
    /// ran. A content-only change, and an unchanged child, need nothing; an Empty() slot in the children
    /// keeps old and new paired. An insert, or a hot-reload pass, walks every child.
    /// </summary>
    internal sealed class ReadsAttachedOnlyRevisitsChangedHints(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<CountingPanelElement, StackPanel>(static () => new CountingPanelHandler());
            HookCalls.Clear();

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (text, setText) = ctx.UseState(0);
                var (row, setRow) = ctx.UseState(0);
                var (extra, setExtra) = ctx.UseState(false);
                var (setter, setSetter) = ctx.UseState(false);
                var items = new List<Element>();
                for (int i = 0; i < 6; i++)
                {
                    // A hand-built children array may keep an Empty() slot; old and new must still pair up.
                    if (i == 1)
                        items.Add(Empty());
                    Element cell = i switch
                    {
                        2 => TextBlock($"pp-c2:{text}").Grid(row: 2),
                        3 => TextBlock("pp-c3").Grid(row: 3 + row),
                        4 when setter => TextBlock("pp-c4").Grid(row: 4).Set(tb => tb.Tag = "set"),
                        _ => TextBlock($"pp-c{i}").Grid(row: i),
                    };
                    items.Add(cell);
                }
                if (extra)
                    items.Add(TextBlock("pp-extra"));
                return VStack(
                    Button("pp-text+", () => setText(text + 1)),
                    Button("pp-row+", () => setRow(row + 1)),
                    Button("pp-extra+", () => setExtra(true)),
                    Button("pp-setter+", () => setSetter(true)),
                    new CountingPanelElement(items.ToArray()));
            });
            await Harness.Render();
            H.Check("PanelPostPass_MountRunsHookPerChild", HookCalls.Count == 6, Calls());

            HookCalls.Clear();
            H.ClickButton("pp-text+");
            await Harness.Render();
            H.Check("PanelPostPass_ContentChangeRendered", H.FindText("pp-c2:1") is not null);
            H.Check("PanelPostPass_ContentChangeSkipsHook", HookCalls.Count == 0, Calls());

            HookCalls.Clear();
            H.ClickButton("pp-row+");
            await Harness.Render();
            H.Check("PanelPostPass_HintChangeRevisitsThatChildOnly",
                HookCalls.Count == 1 && HookCalls[0] == "pp-c3", Calls());

            HookCalls.Clear();
            HotReloadService.UpdateApplication(null);
            host.RequestRender(force: true);
            await Harness.Render();
            H.Check("PanelPostPass_HotReloadWalksEveryChild", HookCalls.Count == 6, Calls());

            HookCalls.Clear();
            H.ClickButton("pp-setter+");
            await Harness.Render();
            H.Check("PanelPostPass_ChildWithSettersRevisited",
                HookCalls.Count == 1 && HookCalls[0] == "pp-c4", Calls());

            HookCalls.Clear();
            H.ClickButton("pp-extra+");
            await Harness.Render();
            H.Check("PanelPostPass_InsertRendered", H.FindText("pp-extra") is not null);
            H.Check("PanelPostPass_InsertWalksEveryChild", HookCalls.Count == 7, Calls());
        }
    }

    /// <summary>
    /// The pass that goes through the panel to render one component child again doesn't rerun an
    /// opted-in hook for it (a component has no setters of its own), nor for a sibling with setters,
    /// which it doesn't visit. A render of the whole panel reruns it for that sibling only.
    /// </summary>
    internal sealed class ComponentChildIsNotRevisited(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<CountingPanelElement, StackPanel>(static () => new CountingPanelHandler());
            var host = H.CreateHost();
            Action<int>? setChild = null;
            host.Mount(_ => new CountingPanelElement(
            [
                Memo(ctx =>
                {
                    var (n, setN) = ctx.UseState(0);
                    setChild = setN;
                    return TextBlock($"pc-child:{n}");
                }).Grid(row: 1),
                TextBlock("pc-sibling").Set(tb => tb.Tag = "set"),
            ]));
            await Harness.Render();
            HookCalls.Clear();
            setChild!(1);
            await Harness.Render();
            H.Check("PanelPostPass_ComponentChildSkipsHook",
                H.FindText("pc-child:1") is not null && HookCalls.Count == 0, Calls());

            host.RequestRender();
            await Harness.Render();
            H.Check("PanelPostPass_ComponentChildSkippedByFullRender", HookCalls is ["pc-sibling"], Calls());
        }
    }

    /// <summary>A hook that does not opt in keeps running for every child on every Update.</summary>
    internal sealed class DefaultHookWalksEveryChild(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<FullWalkPanelElement, StackPanel>(static () => new FullWalkPanelHandler());
            HookCalls.Clear();

            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (text, setText) = ctx.UseState(0);
                var items = new Element[4];
                for (int i = 0; i < items.Length; i++)
                    items[i] = TextBlock(i == 1 ? $"pf-c1:{text}" : $"pf-c{i}");
                return VStack(
                    Button("pf-text+", () => setText(text + 1)),
                    new FullWalkPanelElement(items));
            });
            await Harness.Render();
            HookCalls.Clear();
            H.ClickButton("pf-text+");
            await Harness.Render();
            H.Check("PanelPostPass_DefaultHookWalksEveryChild",
                H.FindText("pf-c1:1") is not null && HookCalls.Count == 4, Calls());
        }
    }

    /// <summary>
    /// A reused Grid child (the same element instance every render) still updates when a component
    /// inside it updates its own state, and that update reruns the child's setters. A setter that
    /// writes the attached DP the hook owns must not win: the hook reruns for that child too.
    /// </summary>
    internal sealed class ReusedChildWithSettersKeepsPosition(Harness h) : SelfTestFixtureBase(h)
    {
        private sealed class Ticker : Component
        {
            public override Element Render()
            {
                var (n, setN) = UseState(0);
                return Button($"pr-tick:{n}", () => setN(n + 1));
            }
        }

        public override async Task RunAsync()
        {
            var reused = Border(Component<Ticker>())
                .Set(b => Microsoft.UI.Xaml.Controls.Grid.SetRow(b, 0))
                .Grid(row: 1, column: 1);

            var host = H.CreateHost();
            host.Mount(_ => Grid(
                new[] { GridSize.Px(80), GridSize.Px(80) },
                new[] { GridSize.Px(30), GridSize.Px(30) },
                TextBlock("pr-a").Grid(row: 0, column: 0),
                reused));
            await Harness.Render();

            static string Where(FrameworkElement? fe) => fe is null
                ? "missing"
                : $"{Microsoft.UI.Xaml.Controls.Grid.GetRow(fe)},{Microsoft.UI.Xaml.Controls.Grid.GetColumn(fe)}";
            FrameworkElement? Cell() =>
                H.FindText("pr-a") is { } a && Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(a) is Panel grid
                    && grid.Children.Count == 2
                    ? grid.Children[1] as FrameworkElement
                    : null;

            H.Check("PanelPostPass_Reused_MountPosition", Where(Cell()) == "1,1", $"cell={Where(Cell())}");

            H.ClickButton("pr-tick:0");
            await Harness.Render();
            H.Check("PanelPostPass_Reused_ComponentUpdated", H.FindButton("pr-tick:1") is not null);
            H.Check("PanelPostPass_Reused_SetterDoesNotMoveCell", Where(Cell()) == "1,1", $"cell={Where(Cell())}");
        }
    }

    private record WritesRowElement(int Version) : FuncElement(static _ => Empty());

    private sealed record DerivedWritesRowElement(int Version) : WritesRowElement(Version);

    private sealed class WritesRowHandler : DescriptorHandler<WritesRowElement, Microsoft.UI.Xaml.Controls.Border>
    {
        public WritesRowHandler() : base(RowDescriptor) { }

        private static readonly ControlDescriptor<WritesRowElement, Microsoft.UI.Xaml.Controls.Border> RowDescriptor =
            new ControlDescriptor<WritesRowElement, Microsoft.UI.Xaml.Controls.Border>()
                .OneWay(get: static e => e.Version, set: static (b, _) => Microsoft.UI.Xaml.Controls.Grid.SetRow(b, 0));
    }

    /// <summary>
    /// A record derived from a component element can have its own handler, whose update writes the
    /// attached DP the hook owns: the hook still reruns for it, whether the handler was registered
    /// for its type or for its base type.
    /// </summary>
    internal sealed class DerivedComponentElementKeepsPosition(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            ControlRegistry.Register<WritesRowElement, Microsoft.UI.Xaml.Controls.Border>(static () => new WritesRowHandler());
            var host = H.CreateHost();
            host.Reconciler.RegisterHandlerForDerivedTypes<WritesRowElement, Microsoft.UI.Xaml.Controls.Border>(new WritesRowHandler());
            Action<int>? setVersion = null;
            var cells = new Microsoft.UI.Xaml.Controls.Border?[2];
            int version = -1;
            host.Mount(ctx =>
            {
                var (v, set) = ctx.UseState(0);
                setVersion = set;
                version = v;
                return Grid([GridSize.Px(40)], [GridSize.Px(20), GridSize.Px(20)],
                    new WritesRowElement(v).OnMount(fe => cells[0] = (Microsoft.UI.Xaml.Controls.Border)fe).Grid(row: 1),
                    new DerivedWritesRowElement(v).OnMount(fe => cells[1] = (Microsoft.UI.Xaml.Controls.Border)fe).Grid(row: 1));
            });
            string Rows() => string.Join(",", cells.Select(c => c is null ? "none" : Microsoft.UI.Xaml.Controls.Grid.GetRow(c).ToString()));
            await Harness.Render();
            var mounted = Rows();
            setVersion!(1);
            await Harness.Render();
            var updated = Rows();
            H.Check("PanelPostPass_DerivedComponentKeepsPosition", (version, mounted, updated) == (1, "1,1", "1,1"),
                $"version={version} mounted={mounted} updated={updated}");
        }
    }

    /// <summary>
    /// A real <c>Grid</c>: a cell whose content changes keeps its position, a cell whose
    /// position changes moves, the cells the pass skips keep theirs, and a cell replaced by a
    /// control of another type at the same index gets its position.
    /// </summary>
    internal sealed class GridCellsKeepTheirPositions(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (tick, setTick) = ctx.UseState(0);
                var cells = new Element[6];
                cells[5] = Memo(_ => TextBlock("pg-f")).Grid(row: tick == 0 ? 0 : 1, column: tick == 0 ? 2 : 0);
                cells[0] = TextBlock("pg-a").Grid(row: 0, column: 0);
                cells[1] = TextBlock($"pg-b:{tick}").Grid(row: 0, column: 1);
                cells[2] = TextBlock("pg-c").Grid(row: tick == 0 ? 1 : 0, column: tick == 0 ? 0 : 2);
                cells[3] = TextBlock("pg-d").Grid(row: 1, column: 1, columnSpan: 2);
                cells[4] = tick < 2
                    ? TextBlock("pg-e").Grid(row: 1, column: 2)
                    : Button("pg-e-button", () => { }).Grid(row: 1, column: 2);
                return VStack(
                    Button("pg-tick+", () => setTick(tick + 1)),
                    Grid(
                        new[] { GridSize.Px(40), GridSize.Px(40), GridSize.Px(40) },
                        new[] { GridSize.Px(20), GridSize.Px(20) },
                        cells));
            });
            await Harness.Render();

            static string Where(FrameworkElement? fe) => fe is null
                ? "missing"
                : $"{Microsoft.UI.Xaml.Controls.Grid.GetRow(fe)},{Microsoft.UI.Xaml.Controls.Grid.GetColumn(fe)},{Microsoft.UI.Xaml.Controls.Grid.GetColumnSpan(fe)}";
            string All(string b) =>
                $"a={Where(H.FindText("pg-a"))} b={Where(H.FindText(b))} c={Where(H.FindText("pg-c"))} d={Where(H.FindText("pg-d"))}";

            H.Check("PanelPostPass_Grid_MountPositions",
                Where(H.FindText("pg-a")) == "0,0,1" && Where(H.FindText("pg-b:0")) == "0,1,1"
                && Where(H.FindText("pg-c")) == "1,0,1" && Where(H.FindText("pg-d")) == "1,1,2",
                All("pg-b:0"));

            H.ClickButton("pg-tick+");
            await Harness.Render();
            H.Check("PanelPostPass_Grid_UpdatedPositions",
                Where(H.FindText("pg-a")) == "0,0,1" && Where(H.FindText("pg-b:1")) == "0,1,1"
                && Where(H.FindText("pg-c")) == "0,2,1" && Where(H.FindText("pg-d")) == "1,1,2",
                All("pg-b:1"));
            // The component's wrapper is the Grid's child.
            var wrapper = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(H.FindText("pg-f")!) as FrameworkElement;
            H.Check("PanelPostPass_Grid_ComponentCellMoved", Where(wrapper) == "1,0,1", $"f={Where(wrapper)}");

            H.ClickButton("pg-tick+");
            await Harness.Render();
            var replaced = H.FindButton("pg-e-button");
            H.Check("PanelPostPass_Grid_ReplacedCellPositioned", Where(replaced) == "1,2,1",
                $"e={Where(replaced)}");
            H.Check("PanelPostPass_Grid_OthersKeptAfterReplace",
                Where(H.FindText("pg-a")) == "0,0,1" && Where(H.FindText("pg-c")) == "0,2,1",
                All("pg-b:2"));
        }
    }
}
