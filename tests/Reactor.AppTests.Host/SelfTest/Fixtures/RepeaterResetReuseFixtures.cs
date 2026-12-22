using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using WinXC = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1950: a large reorder reaches a <c>LazyVStack</c> as one <c>Reset</c>, which hands every
/// realized row back to the element factory. The factory pools those containers without parking
/// them, takes only exact matches from the pool until the following layout has run, and parks
/// what that layout didn't realize again. These fixtures read the rows the list actually paints.
/// </summary>
internal static class RepeaterResetReuseFixtures
{
    internal sealed record RowProps(int Key, int Gen, Dictionary<int, int> Renders);

    internal sealed class Row : Component<RowProps>
    {
        public override Element Render()
        {
            var (key, gen, renders) = Props;
            renders[key] = renders.GetValueOrDefault(key) + 1;
            return Button($"r{key} g{gen}").Height(32);
        }
    }

    private sealed class Fixture(Harness h, string name, int height = 400)
    {
        public Dictionary<int, int> Renders { get; } = new();
        public WinXC.ItemsRepeater Repeater { get; private set; } = null!;
        public WinXC.ScrollViewer Viewport { get; private set; } = null!;
        public string Name(string check) => $"ResetReuse_{name}_{check}";

        public async Task<bool> MountAsync(IReadOnlyList<IReadOnlyList<int>> phases)
        {
            var renders = Renders;
            var host = h.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var (gen, setGen) = ctx.UseState(0);
                return VStack(
                    Button("Next", () => setPhase(phase + 1)),
                    Button("Bump", () => setGen(gen + 1)),
                    LazyVStack(phases[phase % phases.Count], k => k.ToString(),
                        (k, _) => Component<Row, RowProps>(new RowProps(k, gen, renders))).Height(height));
            });
            await Harness.Render();
            Repeater = h.FindControl<WinXC.ItemsRepeater>(_ => true)!;
            Viewport = h.FindControl<WinXC.ScrollViewer>(v => v.Content is WinXC.ItemsRepeater)!;
            h.Check(Name("Found"), Repeater is not null && Viewport is not null);
            return Repeater is not null && Viewport is not null;
        }

        public async Task NextAsync()
        {
            h.ClickButton("Next");
            await Harness.Render();
        }

        public async Task BumpAsync()
        {
            h.ClickButton("Bump");
            await Harness.Render();
        }

        public ElementFactory<int>? Factory => Repeater.ItemTemplate as ElementFactory<int>;

        // The repeater children painted in the viewport, top to bottom, with their button labels.
        public List<(string Label, FrameworkElement Control)> Painted()
        {
            var rows = new List<(double Y, string Label, FrameworkElement Control)>();
            int n = VisualTreeHelper.GetChildrenCount(Repeater);
            for (int i = 0; i < n; i++)
            {
                if (VisualTreeHelper.GetChild(Repeater, i) is not FrameworkElement { Visibility: Visibility.Visible } row) continue;
                if (FirstButton(row) is not { Content: string label }) continue;
                var y = row.TransformToVisual(Viewport).TransformPoint(default).Y;
                if (y >= 0 && y < Viewport.ViewportHeight)
                    rows.Add((y, label, row));
            }
            return rows.OrderBy(r => r.Y).Select(r => (r.Label, r.Control)).ToList();
        }

        public void CheckPainted(string check, IReadOnlyList<int> keys, int gen)
        {
            var painted = Painted().Select(p => p.Label).ToList();
            // Offset-independent: the rows from the first painted one on, in list order.
            int first = painted.Count == 0 ? 0 : keys.Select(k => $"r{k} g{gen}").ToList().IndexOf(painted[0]);
            var expected = keys.Skip(global::System.Math.Max(first, 0)).Take(painted.Count).Select(k => $"r{k} g{gen}").ToList();
            h.Check(Name(check), painted.Count >= 5 && painted.SequenceEqual(expected),
                $"painted [{string.Join(", ", painted)}], expected [{string.Join(", ", expected)}]");
        }

        public async Task CheckParkedAsync(string check)
        {
            h.Check(Name(check), await Harness.WaitFor(() => Factory is { DebugUnparkedPoolCount: 0 }),
                $"unparked {Factory?.DebugUnparkedPoolCount}");
        }
    }

    private static Button? FirstButton(DependencyObject node)
    {
        if (node is Button b) return b;
        int n = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < n; i++)
            if (FirstButton(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }

    private static List<int> Keys(int count) => Enumerable.Range(0, count).ToList();

    // Reversing the first 16 of 40 rows moves 15 of them: enough for the diff to apply it as one Reset.
    private static List<int> ReverseFirst16(List<int> keys)
    {
        var result = keys.ToList();
        result.Reverse(0, 16);
        return result;
    }

    // A row still in view after a reorder Reset keeps its control, and the control is never
    // collapsed on the way: parking and restoring it would re-measure the whole row.
    internal class SurvivingRowsKeepTheirControlsVisible(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "Surviving");
            var initial = Keys(40);
            var changed = ReverseFirst16(initial);
            if (!await f.MountAsync([initial, changed])) return;

            var before = f.Painted();
            var toggles = new Dictionary<FrameworkElement, int>(ReferenceEqualityComparer.Instance);
            var tokens = new List<(FrameworkElement Control, long Token)>();
            foreach (var (_, control) in before)
            {
                toggles[control] = 0;
                tokens.Add((control, control.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,
                    (sender, _) => toggles[(FrameworkElement)sender]++)));
            }

            await f.NextAsync();

            var after = f.Painted();
            var beforeByLabel = before.ToDictionary(p => p.Label, p => p.Control);
            var survivors = after.Where(p => beforeByLabel.ContainsKey(p.Label)).ToList();
            H.Check(f.Name("SurvivorsInView"), survivors.Count >= 3, $"{survivors.Count} survivors");
            var moved = survivors.Where(p => !ReferenceEquals(p.Control, beforeByLabel[p.Label])).Select(p => p.Label).ToList();
            H.Check(f.Name("SurvivorsKeepControl"), moved.Count == 0, $"new controls for [{string.Join(", ", moved)}]");
            var collapsed = survivors.Where(p => toggles.GetValueOrDefault(p.Control) > 0).Select(p => p.Label).ToList();
            H.Check(f.Name("SurvivorsNeverCollapsed"), collapsed.Count == 0, $"collapsed and restored [{string.Join(", ", collapsed)}]");
            foreach (var (control, token) in tokens)
                control.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);

            f.CheckPainted("RowsMatchKeys", changed, 0);
            await f.CheckParkedAsync("LeftoversParked");
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", changed, 1);
        }
    }

    // Reversing a long list shows other items. Those are mounted instead of adopting the rows that
    // just left the view, so reversing back finds each row's own container in the pool and
    // re-renders none of them; the repeater's children stay bounded across many reversals.
    internal class ReverseAndBack_ReusesRowsWithoutRerendering(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "ReverseAndBack", height: 300);
            var initial = Keys(60);
            var reversed = initial.AsEnumerable().Reverse().ToList();
            if (!await f.MountAsync([initial, reversed])) return;

            var before = f.Painted();
            await f.NextAsync();
            f.CheckPainted("ReversedRowsMatchKeys", reversed, 0);
            await f.CheckParkedAsync("LeftoversParked");

            var rendersBefore = new Dictionary<int, int>(f.Renders);
            await f.NextAsync();
            var after = f.Painted();
            f.CheckPainted("RowsMatchKeysAfterReversingBack", initial, 0);
            var rerendered = after
                .Select(p => int.Parse(p.Label[1..p.Label.IndexOf(' ')], global::System.Globalization.CultureInfo.InvariantCulture))
                .Where(k => f.Renders.GetValueOrDefault(k) != rendersBefore.GetValueOrDefault(k))
                .ToList();
            H.Check(f.Name("NoRowRerendered"), after.Count >= 5 && rerendered.Count == 0,
                $"re-rendered [{string.Join(", ", rerendered)}] of {after.Count} painted");
            var beforeByLabel = before.ToDictionary(p => p.Label, p => p.Control);
            H.Check(f.Name("RowsKeepTheirControls"),
                after.All(p => beforeByLabel.TryGetValue(p.Label, out var c) && ReferenceEquals(c, p.Control)));

            int children = VisualTreeHelper.GetChildrenCount(f.Repeater);
            for (int i = 0; i < 8; i++)
                await f.NextAsync();
            int childrenAfter = VisualTreeHelper.GetChildrenCount(f.Repeater);
            H.Check(f.Name("ChildrenBounded"), childrenAfter <= children, $"{children} -> {childrenAfter} repeater children");
            f.CheckPainted("RowsMatchKeysAfterManyReversals", initial, 0);
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", initial, 1);
        }
    }

    // A Reset clears the focused row to the factory too, and WinUI then walks focus down the
    // rows the same Reset clears next. Focus has to end up on the focused item's row when the
    // reorder leaves it on screen, and on an on-screen row of the list when it doesn't.
    private static async Task RunFocusedAsync(Harness h, string name, List<int> initial, List<int> changed, int focusKey, bool expectOnItem)
    {
        var f = new Fixture(h, name);
        if (!await f.MountAsync([initial, changed])) return;

        string label = $"r{focusKey} g0";
        var target = h.FindControl<Button>(b => b.Content as string == label);
        h.Check(f.Name("FocusTaken"), target?.Focus(FocusState.Programmatic) == true);
        await Harness.Render();
        if (target is null) return;

        await f.NextAsync();

        bool InViewport(FrameworkElement element)
        {
            var y = element.TransformToVisual(f.Viewport).TransformPoint(default).Y;
            return y >= 0 && y + element.ActualHeight <= f.Viewport.ViewportHeight + 0.5;
        }
        bool IsDescendantOf(DependencyObject? node, DependencyObject ancestor)
        {
            for (; node is not null; node = VisualTreeHelper.GetParent(node))
                if (ReferenceEquals(node, ancestor)) return true;
            return false;
        }
        h.Check(f.Name(expectOnItem ? "FocusOnItem" : "FocusOnScreenRow"), await Harness.WaitFor(() =>
            FocusManager.GetFocusedElement(target.XamlRoot) is Button { Content: string focusedLabel } focused
            && (!expectOnItem || focusedLabel == label)
            && IsDescendantOf(focused, f.Repeater) && InViewport(focused)),
            $"focused '{(FocusManager.GetFocusedElement(target.XamlRoot) as Button)?.Content}'");
        f.CheckPainted("RowsMatchKeys", changed, 0);
        await f.CheckParkedAsync("LeftoversParked");
        await f.BumpAsync();
        f.CheckPainted("RowsMatchKeysAfterBump", changed, 1);
    }

    internal class FocusedRowAcrossReorderReset_FocusFollows(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "Focused", Keys(40), ReverseFirst16(Keys(40)), focusKey: 8, expectOnItem: true);
    }

    internal class FocusedRowReversedOffScreen_FocusStaysOnScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedOffScreen", Keys(40), Keys(40).AsEnumerable().Reverse().ToList(), focusKey: 3, expectOnItem: false);
    }

    // Duplicate keys make the diff rebuild the list as one Reset of new rows. The rows realized
    // after it, and after reorders on either side of it, must each show their own item.
    internal class DuplicateKeyAcrossReorders_RowsMatch(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "DuplicateKey");
            var initial = Keys(40);
            var withDuplicate = initial.Prepend(7).ToList();
            var duplicateReordered = ReverseFirst16(withDuplicate);
            var reordered = ReverseFirst16(initial);
            if (!await f.MountAsync([initial, withDuplicate, duplicateReordered, reordered])) return;

            await f.NextAsync();
            f.CheckPainted("DuplicateRowsMatch", withDuplicate, 0);
            await f.NextAsync();
            f.CheckPainted("ReorderedDuplicateRowsMatch", duplicateReordered, 0);
            await f.NextAsync();
            f.CheckPainted("ReorderedRowsMatch", reordered, 0);
            await f.CheckParkedAsync("LeftoversParked");
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", reordered, 1);
        }
    }
}
