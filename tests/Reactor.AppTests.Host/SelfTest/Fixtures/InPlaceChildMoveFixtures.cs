using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using Point = global::Windows.Foundation.Point;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// A child that stays in its panel is never detached from it: a keyed reorder moves it in
/// place, and a replaced child playing its exit transition keeps its place in the tree.
/// </summary>
internal static class InPlaceChildMoveFixtures
{
    private const double RowHeight = 20;

    /// <summary>
    /// Counts Loaded/Unloaded on the controls it watches. Both are raised after the turn that
    /// caused them. Watch a control before it first loads: WinUI raises Loaded for a handler
    /// added to a control that is already loaded.
    /// </summary>
    private sealed class LifecycleCounter
    {
        public int Loaded { get; private set; }
        public int Unloaded { get; private set; }

        public void Watch(UIElement control)
        {
            var fe = (FrameworkElement)control;
            fe.Loaded += (_, _) => Loaded++;
            fe.Unloaded += (_, _) => Unloaded++;
        }

        /// <summary>
        /// Waits for at least this many events. They can arrive a frame or more after
        /// <see cref="Harness.Render"/> returns, so a check that expects one must wait for it.
        /// </summary>
        public Task<bool> ReachAsync(int loaded, int unloaded) =>
            Harness.WaitForWithin(() => Loaded >= loaded && Unloaded >= unloaded, timeoutMs: 5_000);

        public override string ToString() => $"loaded={Loaded} unloaded={Unloaded}";
    }

    /// <summary>
    /// Adds and removes an extra last child and waits for its own Loaded and Unloaded, so events
    /// already pending for its siblings have arrived too. A check that expects none is only
    /// meaningful after this.
    /// </summary>
    private static async Task<bool> DeliverPendingLifecycleAsync(Panel panel)
    {
        var sentinel = new Border();
        var counter = new LifecycleCounter();
        counter.Watch(sentinel);
        panel.Children.Add(sentinel);
        var loaded = await counter.ReachAsync(1, 0);
        panel.Children.Remove(sentinel);
        return loaded && await counter.ReachAsync(1, 1);
    }

    private static string KeyOf(UIElement child) => ((TextBlock)((Border)child).Child).Text;

    private static string Order(Panel panel) => string.Join(",", panel.Children.Select(KeyOf));

    private static double Top(UIElement child, UIElement panel) =>
        child.TransformToVisual(panel).TransformPoint(new Point(0, 0)).Y;

    private static Element[] Rows(string keys, Func<string, double> height) =>
        [.. keys.Split(',').Select(k => (Element)Border(TextBlock(k)).Height(height(k)).WithKey(k))];

    /// <summary>Keyed reorders through the reconciler, in each kind of panel that lays children out by index.</summary>
    internal class KeyedReorder(Harness h) : SelfTestFixtureBase(h)
    {
        // Each step is a full key list. The last ones mix moves with a removal and insertions.
        private static readonly string[] s_steps =
        [
            "f,e,d,c,b,a", // reversal
            "e,d,c,b,a,f", // first to last
            "f,e,d,c,b,a", // last to first
            "d,f,a,c,e,b", // shuffle
            "d,e,a,c,f,b", // swap
            "x,b,f,c,a,d", // e removed, x inserted, the rest reordered
            "a,y,b,c,d,f,x",
        ];

        public override async Task RunAsync()
        {
            // Heights differ per child, so a layout that pairs a moved child with its old slot shows.
            await RunAsync("Stack", rows => VStack(0, rows), k => RowHeight + k[0] % 8);
            await RunAsync("Flex", rows => FlexColumn(rows), k => RowHeight + k[0] % 8);
            await RunAsync("WrapGrid", rows => WrapGrid(1, rows), _ => RowHeight);
        }

        private async Task RunAsync(string name, Func<Element?[], Element> container, Func<string, double> height)
        {
            using var reconciler = new Reconciler();
            var current = container(Rows("a,b,c,d,e,f", height));
            var panel = (Panel)reconciler.Mount(current, () => { })!;
            // "e" is the one row a step removes. It is counted apart, and may load again because the
            // pool can hand its control to an inserted row.
            LifecycleCounter kept = new(), removed = new();
            foreach (var child in panel.Children) (KeyOf(child) == "e" ? removed : kept).Watch(child);
            H.SetContent(panel);
            try
            {
                await Harness.Render();
                await kept.ReachAsync(5, 0);
                foreach (var step in s_steps)
                    current = await StepAsync(step, current);
                var delivered = await DeliverPendingLifecycleAsync(panel);
                H.Check($"InPlaceMove_{name}_KeptRowsLoadOnce", delivered && kept is { Loaded: 5, Unloaded: 0 }, kept.ToString());
                H.Check($"InPlaceMove_{name}_RemovedRowUnloadsOnce", removed.Unloaded == 1, removed.ToString());

                // Positive control: the same counter sees a child that does leave and come back.
                var first = panel.Children[0];
                panel.Children.RemoveAt(0);
                panel.Children.Insert(0, first);
                await kept.ReachAsync(6, 1);
                H.Check($"InPlaceMove_{name}_PositiveControl_ReattachIsCounted",
                    kept is { Loaded: 6, Unloaded: 1 }, kept.ToString());
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(panel);
            }

            async Task<Element> StepAsync(string step, Element from)
            {
                var before = panel.Children.ToDictionary(KeyOf);
                var next = container(Rows(step, height));
                reconciler.Update(from, next, panel, () => { });
                await Harness.Render();

                H.Check($"InPlaceMove_{name}_{step}_Order", Order(panel) == step, Order(panel));
                H.Check($"InPlaceMove_{name}_{step}_KeepsControls",
                    panel.Children.All(c => !before.TryGetValue(KeyOf(c), out var old) || ReferenceEquals(old, c))
                    && panel.Children.All(c => ReferenceEquals(VisualTreeHelper.GetParent(c), panel)));

                // Every child sits right below the one before it. Measured from that child's actual
                // top, because layout rounding at fractional display scales adds up over the rows.
                double expected = 0;
                var laidOut = true;
                foreach (var child in panel.Children)
                {
                    var top = Top(child, panel);
                    laidOut &= Math.Abs(top - expected) < 1;
                    expected = top + height(KeyOf(child));
                }
                H.Check($"InPlaceMove_{name}_{step}_LaidOutInOrder", laidOut,
                    string.Join(" ", panel.Children.Select(c => $"{KeyOf(c)}@{Top(c, panel):0.#}")));
                return next;
            }
        }
    }

    /// <summary>Every (from, to) pair among five children, against a list that removes and inserts.</summary>
    internal class EveryIndexPair(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var panel = new StackPanel();
            var expected = new List<UIElement>();
            var lifecycle = new LifecycleCounter();
            for (int i = 0; i < 5; i++)
            {
                var child = new Border { Child = new TextBlock { Text = $"{i}" } };
                lifecycle.Watch(child);
                expected.Add(child);
                panel.Children.Add(child);
            }
            H.SetContent(panel);
            await Harness.Render();
            await lifecycle.ReachAsync(5, 0);

            var collection = new PanelChildCollection(panel);
            var mismatches = new List<string>();
            for (int from = 0; from < 5; from++)
            for (int to = 0; to < 5; to++)
            {
                collection.Move(from, to);
                var item = expected[from];
                expected.RemoveAt(from);
                expected.Insert(to, item);
                if (!panel.Children.SequenceEqual(expected)) mismatches.Add($"{from}->{to}");
            }
            var delivered = await DeliverPendingLifecycleAsync(panel);

            H.Check("InPlaceMove_IndexPairs_FinalIndex", mismatches.Count == 0, string.Join(" ", mismatches));
            H.Check("InPlaceMove_IndexPairs_CountsOnlyRealMoves",
                collection is { MoveCount: 20, InsertCount: 0, RemoveCount: 0, ReplaceCount: 0 },
                $"moved={collection.MoveCount}");
            H.Check("InPlaceMove_IndexPairs_NoLoadedOrUnloaded",
                delivered && lifecycle is { Loaded: 5, Unloaded: 0 }, lifecycle.ToString());
            H.SetContent(null);
        }
    }

    /// <summary>
    /// A moved child keeps focus, and what reads the child order (tab navigation, UI
    /// Automation, z-order) follows the move.
    /// </summary>
    internal class FocusAndReadingOrder(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            static Element Tree(string keys) =>
                ScrollViewer(VStack([.. keys.Split(',').Select(k => (Element)Button(k).WithKey(k))]));
            var current = Tree("a,b,c,d");
            var scroller = (ScrollViewer)reconciler.Mount(current, () => { })!;
            H.SetContent(scroller);
            try
            {
                await Harness.Render();
                var target = H.FindButton("a")!;
                H.Check("InPlaceMove_Focus_Taken", target.Focus(FocusState.Programmatic));
                await Harness.Render();
                int got = 0, lost = 0;
                target.GotFocus += (_, _) => got++;
                target.LostFocus += (_, _) => lost++;

                // Only "a" moves: to the end, then back to the middle.
                foreach (var (step, previous, next) in new[] { ("b,c,d,a", "d", null), ("b,a,c,d", "b", "c") })
                {
                    var to = Tree(step);
                    reconciler.Update(current, to, scroller, () => { });
                    current = to;
                    await Harness.Render();

                    var focused = FocusManager.GetFocusedElement(target.XamlRoot);
                    H.Check($"InPlaceMove_Focus_{step}_StaysOnMovedChild",
                        ReferenceEquals(focused, target) && got == 0 && lost == 0,
                        $"focused={(focused as Button)?.Content} got={got} lost={lost}");
                    H.Check($"InPlaceMove_Focus_{step}_PreviousInTabOrder",
                        Neighbor(FocusNavigationDirection.Previous) == previous,
                        $"previous={Neighbor(FocusNavigationDirection.Previous)}");
                    if (next is not null)
                        H.Check($"InPlaceMove_Focus_{step}_NextInTabOrder",
                            Neighbor(FocusNavigationDirection.Next) == next,
                            $"next={Neighbor(FocusNavigationDirection.Next)}");

                    var automation = string.Join(",", FrameworkElementAutomationPeer.CreatePeerForElement(scroller)
                        .GetChildren().Where(p => p.GetAutomationControlType() == AutomationControlType.Button)
                        .Select(p => p.GetName()));
                    H.Check($"InPlaceMove_Focus_{step}_AutomationOrder", automation == step, automation);
                }

                string? Neighbor(FocusNavigationDirection direction) =>
                    (FocusManager.FindNextElement(direction, new FindNextElementOptions { SearchRoot = scroller.XamlRoot.Content }) as Button)
                        ?.Content as string;
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(scroller);
            }

            await RunZOrderAsync();
        }

        private async Task RunZOrderAsync()
        {
            using var reconciler = new Reconciler();
            static Element Tree(string keys) => Grid([GridSize.Px(100)], [GridSize.Px(100)],
                [.. keys.Split(',').Select(k => (Element)Border(TextBlock(k)).Background("#808080").WithKey(k))]);
            var current = Tree("a,b,c");
            var grid = (Grid)reconciler.Mount(current, () => { })!;
            H.SetContent(grid);
            try
            {
                await Harness.Render();
                var next = Tree("b,c,a");
                reconciler.Update(current, next, grid, () => { });
                await Harness.Render();
                var center = grid.TransformToVisual(null).TransformPoint(new Point(50, 50));
                var hit = VisualTreeHelper.FindElementsInHostCoordinates(center, grid).OfType<Border>().Select(KeyOf).ToList();
                H.Check("InPlaceMove_ZOrder_LastChildOnTop", string.Join(",", hit) == "a,c,b", string.Join(",", hit));
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(grid);
            }
        }
    }

    /// <summary>A moved FlexPanel no longer unloads, so it keeps its own layout state across the move.</summary>
    internal class NestedFlexPanel(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            static Element Tree(string keys, double lead) => FlexColumn([.. keys.Split(',').Select(k => (Element)
                FlexRow(Border(TextBlock(k)).Width(lead).Height(20), Border(TextBlock("fill")).Flex(grow: 1))
                    .WithKey(k))]).Width(300);
            var current = Tree("a,b,c", 40);
            var panel = (FlexPanel)reconciler.Mount(current, () => { })!;
            H.SetContent(panel);
            try
            {
                await Harness.Render();
                foreach (var (keys, lead) in new[] { ("c,a,b", 40d), ("c,a,b", 90d), ("b,c,a", 60d) })
                {
                    var next = Tree(keys, lead);
                    reconciler.Update(current, next, panel, () => { });
                    current = next;
                    await Harness.Render();
                    var rows = panel.Children.Cast<FlexPanel>().ToList();
                    H.Check($"InPlaceMove_NestedFlex_{keys}_{lead}",
                        string.Join(",", rows.Select(r => KeyOf(r.Children[0]))) == keys
                        && rows.All(r => Math.Abs(Left(r.Children[1], r) - lead) < 1
                            && Math.Abs(((FrameworkElement)r.Children[1]).ActualWidth - (300 - lead)) < 1),
                        string.Join(" ", rows.Select(r =>
                            $"{KeyOf(r.Children[0])}:{Left(r.Children[1], r)}+{((FrameworkElement)r.Children[1]).ActualWidth}")));
                }
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(panel);
            }

            static double Left(UIElement child, UIElement row) =>
                child.TransformToVisual(row).TransformPoint(new Point(0, 0)).X;
        }
    }

    /// <summary>
    /// A replaced child with an exit transition stays attached behind its replacement until the
    /// exit ends, and only then unloads.
    /// </summary>
    internal class ReplacedChildWithExitStaysAttached(Harness h) : SelfTestFixtureBase(h)
    {
        // Two cases, each waiting up to 15 s for a 3 s exit.
        public override TimeSpan FixtureTimeout => TimeSpan.FromSeconds(60);

        public override async Task RunAsync()
        {
            // A conditional child that goes away in the same pass sends the rest through the slot walk.
            await RunAsync("Positional", conditional: false);
            await RunAsync("Slotted", conditional: true);
        }

        private async Task RunAsync(string name, bool conditional)
        {
            using var reconciler = new Reconciler();
            static Element Tree(bool leading, Element replaced) => VStack(
                leading ? Border(TextBlock("leading")) : Empty(), replaced, Border(TextBlock("later")));
            var initial = Tree(conditional, Button("old").Transition(Animation.Transition.Fade, Curve.Ease(3000)));
            var panel = (StackPanel)reconciler.Mount(initial, () => { })!;
            var old = (Button)panel.Children[^2];
            var later = panel.Children[^1];
            var lifecycle = new LifecycleCounter();
            lifecycle.Watch(old);
            H.SetContent(panel);
            try
            {
                await Harness.Render();
                await lifecycle.ReachAsync(1, 0);
                H.Check($"InPlaceExit_{name}_FocusTaken", old.Focus(FocusState.Programmatic));
                await Harness.Render();

                reconciler.Update(initial, Tree(false, Border(TextBlock("new"))), panel, () => { });
                var exiting = reconciler.IsExiting(old);
                H.Check($"InPlaceExit_{name}_OldFollowsNewWhileExiting",
                    exiting && panel.Children.Count == 3 && KeyOf(panel.Children[0]) == "new"
                    && ReferenceEquals(panel.Children[1], old) && ReferenceEquals(panel.Children[2], later),
                    $"exiting={exiting} count={panel.Children.Count}");
                var delivered = await DeliverPendingLifecycleAsync(panel);
                exiting = reconciler.IsExiting(old);
                H.Check($"InPlaceExit_{name}_OldNotUnloadedWhileExiting",
                    delivered && exiting && lifecycle is { Loaded: 1, Unloaded: 0 },
                    $"delivered={delivered} exiting={exiting} {lifecycle}");
                H.Check($"InPlaceExit_{name}_OldKeepsFocusWhileExiting",
                    exiting && ReferenceEquals(FocusManager.GetFocusedElement(panel.XamlRoot), old));

                var done = await Harness.WaitForWithin(() => !reconciler.HasExitingControls, timeoutMs: 15_000);
                await lifecycle.ReachAsync(1, 1);
                H.Check($"InPlaceExit_{name}_OldUnloadsOnceAfterExit",
                    done && panel.Children.Count == 2 && KeyOf(panel.Children[0]) == "new"
                    && ReferenceEquals(panel.Children[1], later)
                    && lifecycle is { Loaded: 1, Unloaded: 1 },
                    $"done={done} count={panel.Children.Count} {lifecycle}");
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(panel);
            }
        }
    }

    /// <summary>
    /// A replaced child that animates its layout glides from where it was to its place behind the
    /// replacement. Detaching it would lose the old position, so it would jump there instead.
    /// </summary>
    internal class ReplacedChildWithExitGlides(Harness h) : SelfTestFixtureBase(h)
    {
        private static readonly TimeSpan Long = TimeSpan.FromSeconds(5);

        public override async Task RunAsync()
        {
            await RunAsync("LayoutAnimation", static e => e.LayoutAnimation(Long));
            await RunAsync("Animate", static e => e.Animate(Curve.Linear((int)Long.TotalMilliseconds)));
        }

        private async Task RunAsync(string name, Func<BorderElement, BorderElement> animate)
        {
            using var reconciler = new Reconciler();
            var initial = VStack(animate(Border(TextBlock("old")).Height(RowHeight))
                .Transition(Animation.Transition.Fade, Curve.Ease(5000)));
            var panel = (StackPanel)reconciler.Mount(initial, () => { })!;
            var old = panel.Children[0];
            H.SetContent(panel);
            try
            {
                await TransformsMatrixRecorder.Settle();
                var visual = ElementCompositionPreview.GetElementVisual(old);
                var before = TransformsMatrixRecorder.Controller(visual, "Offset") is not null;

                reconciler.Update(initial, VStack(Button("new").Height(RowHeight)), panel, () => { });
                await TransformsMatrixRecorder.Settle(ms: 0);
                var during = TransformsMatrixRecorder.Controller(visual, "Offset") is not null;
                var exiting = reconciler.IsExiting(old);
                H.Check($"InPlaceExit_{name}_GlidesBehindReplacement",
                    !before && during && exiting && ReferenceEquals(panel.Children[1], old),
                    $"before={before} during={during} exiting={exiting}");
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(panel);
            }
        }
    }
}
