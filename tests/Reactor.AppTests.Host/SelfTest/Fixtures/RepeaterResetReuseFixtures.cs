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
    internal sealed record RowProps(int Key, int Gen, bool EditButton, Dictionary<int, int> Renders);

    internal sealed class Row : Component<RowProps>
    {
        public override Element Render()
        {
            var (key, gen, editButton, renders) = Props;
            renders[key] = renders.GetValueOrDefault(key) + 1;
            var label = Button($"r{key} g{gen}").Height(32);
            return editButton ? HStack(label, Button($"edit r{key}").Height(32)) : label;
        }
    }

    private sealed class Fixture(Harness h, string name, int height = 400, bool editButton = false,
        Func<int, string>? keyOf = null, bool adoptable = true)
    {
        public Dictionary<int, int> Renders { get; } = new();
        public WinXC.ItemsRepeater Repeater { get; private set; } = null!;
        public WinXC.ScrollViewer Viewport { get; private set; } = null!;
        public string Name(string check) => $"ResetReuse_{name}_{check}";

        public async Task<bool> MountAsync(IReadOnlyList<IReadOnlyList<int>> phases)
        {
            var renders = Renders;
            var key = keyOf ?? (k => k.ToString());
            var host = h.CreateHost();
            host.Mount(ctx =>
            {
                var (phase, setPhase) = ctx.UseState(0);
                var (gen, setGen) = ctx.UseState(0);
                var (hidden, setHidden) = ctx.UseState(false);
                return VStack(
                    Button("Next", () => setPhase(phase + 1)),
                    Button("Bump", () => setGen(gen + 1)),
                    Button("Toggle", () => setHidden(!hidden)),
                    Border(LazyVStack(phases[phase % phases.Count], key,
                            (k, _) =>
                            {
                                var row = Component<Row, RowProps>(new RowProps(k, gen, editButton, renders));
                                // A modifier on the row's root keeps the factory from adopting its
                                // container for another row (ElementFactory.CanSafelyAdopt).
                                return adoptable ? row : row.Margin(1);
                            }).Height(height))
                        .Set(b => b.Visibility = hidden ? Visibility.Collapsed : Visibility.Visible));
            });
            await Harness.Render();
            Repeater = h.FindControl<WinXC.ItemsRepeater>(_ => true)!;
            Viewport = h.FindControl<WinXC.ScrollViewer>(v => v.Content is WinXC.ItemsRepeater)!;
            h.Check(Name("Found"), Repeater is not null && Viewport is not null);
            return Repeater is not null && Viewport is not null;
        }

        public async Task ClickAsync(string button)
        {
            h.ClickButton(button);
            await Harness.Render();
        }

        public Task NextAsync() => ClickAsync("Next");
        public Task BumpAsync() => ClickAsync("Bump");

        public async Task ScrollToAsync(double offset, string check)
        {
            Viewport.ChangeView(null, offset, null, disableAnimation: true);
            h.Check(Name(check), await Harness.WaitFor(() => global::System.Math.Abs(Viewport.VerticalOffset - global::System.Math.Min(offset, Viewport.ScrollableHeight)) < 1));
            await Harness.Render();
        }

        public ElementFactory<int>? Factory => Repeater.ItemTemplate as ElementFactory<int>;

        // The repeater children painted in the viewport, top to bottom, with their row labels.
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
            var labels = keys.Select(k => $"r{k} g{gen}").ToList();
            int first = painted.Count == 0 ? 0 : global::System.Math.Max(labels.IndexOf(painted[0]), 0);
            var expected = labels.Skip(first).Take(painted.Count).ToList();
            h.Check(Name(check), painted.Count >= 5 && painted.SequenceEqual(expected),
                $"painted [{string.Join(", ", painted)}], expected [{string.Join(", ", expected)}]");
        }

        public async Task CheckParkedAsync(string check)
        {
            h.Check(Name(check), await Harness.WaitFor(() => Factory is { DebugUnparkedPoolCount: 0 }),
                $"unparked {Factory?.DebugUnparkedPoolCount}");
        }

        public bool InViewport(FrameworkElement element)
        {
            var y = element.TransformToVisual(Viewport).TransformPoint(default).Y;
            return y >= 0 && y + element.ActualHeight <= Viewport.ViewportHeight + 0.5;
        }

        public bool IsInList(DependencyObject? node)
        {
            for (; node is not null; node = VisualTreeHelper.GetParent(node))
                if (ReferenceEquals(node, Repeater)) return true;
            return false;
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

    private static List<int> Keys(int count, int from = 0) => Enumerable.Range(from, count).ToList();

    private static List<int> Reversed(List<int> keys) => keys.AsEnumerable().Reverse().ToList();

    // Reversing the first 16 of 40 rows moves 15 of them: enough for the diff to apply it as one Reset.
    private static List<int> ReverseFirst16(List<int> keys)
    {
        var result = keys.ToList();
        result.Reverse(0, 16);
        return result;
    }

    private static int KeyOf(string label) =>
        int.Parse(label[1..label.IndexOf(' ')], global::System.Globalization.CultureInfo.InvariantCulture);

    // Rows still in view after the reorder keep their controls, and none of those is collapsed on
    // the way: parking and restoring a row would re-measure it.
    private static async Task CheckSurvivorsAsync(Harness h, Fixture f, IReadOnlyList<int> changed, int minSurvivors)
    {
        var before = f.Painted();
        // Every realized row, cache region included (parked containers are collapsed).
        var realizedBefore = new HashSet<int>();
        int childCount = VisualTreeHelper.GetChildrenCount(f.Repeater);
        for (int i = 0; i < childCount; i++)
            if (VisualTreeHelper.GetChild(f.Repeater, i) is FrameworkElement { Visibility: Visibility.Visible } child
                && FirstButton(child) is { Content: string realizedLabel })
                realizedBefore.Add(KeyOf(realizedLabel));
        var rendersBefore = new Dictionary<int, int>(f.Renders);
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
        h.Check(f.Name("SurvivorsInView"), survivors.Count >= minSurvivors, $"{survivors.Count} survivors");
        var moved = survivors.Where(p => !ReferenceEquals(p.Control, beforeByLabel[p.Label])).Select(p => p.Label).ToList();
        h.Check(f.Name("SurvivorsKeepControl"), moved.Count == 0, $"new controls for [{string.Join(", ", moved)}]");
        var collapsed = survivors.Where(p => toggles.GetValueOrDefault(p.Control) > 0).Select(p => p.Label).ToList();
        h.Check(f.Name("SurvivorsNeverCollapsed"), collapsed.Count == 0, $"collapsed and restored [{string.Join(", ", collapsed)}]");
        foreach (var (control, token) in tokens)
            control.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
        // A row realized before the reorder finds its own container again, so it doesn't render.
        var rerendered = realizedBefore.Where(k => f.Renders.GetValueOrDefault(k) != rendersBefore.GetValueOrDefault(k)).OrderBy(k => k).ToList();
        h.Check(f.Name("RealizedRowsNotRerendered"), realizedBefore.Count >= 5 && rerendered.Count == 0,
            $"re-rendered [{string.Join(", ", rerendered)}] of {realizedBefore.Count} realized");

        f.CheckPainted("RowsMatchKeys", changed, 0);
        await f.CheckParkedAsync("LeftoversParked");
        await f.BumpAsync();
        f.CheckPainted("RowsMatchKeysAfterBump", changed, 1);
    }

    internal class SurvivingRowsKeepTheirControlsVisible(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "Surviving");
            var changed = ReverseFirst16(Keys(40));
            if (!await f.MountAsync([Keys(40), changed])) return;
            await CheckSurvivorsAsync(H, f, changed, minSurvivors: 3);
        }
    }

    // The same with the pool already past its base capacity (scrolling filled it with other
    // rows' containers) and new items coming into view: those adopt the containers parked before
    // the Reset, not the ones it just recycled from rows that stay in view.
    internal class SurvivingRowsKeepTheirControlsWithFullPool(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "SurvivingFullPool");
            var initial = Keys(300);
            // Five items never realized go first; the rows in view move down five places; the
            // rest is reversed, so the reorder is a Reset.
            var changed = Keys(5, from: 290).Concat(Keys(100)).Concat(Reversed(Keys(190, from: 100))).Concat(Keys(5, from: 295)).ToList();
            if (!await f.MountAsync([initial, changed])) return;
            for (int i = 1; i <= 4; i++)
                await f.ScrollToAsync(i * 1200d, $"Scrolled{i}");
            await f.ScrollToAsync(0, "ScrolledBack");
            await CheckSurvivorsAsync(H, f, changed, minSurvivors: 3);
        }
    }

    // Reversing a long list shows other items. Those are mounted instead of adopting the rows that
    // just left the view, so reversing back finds each row's own container in the pool and
    // re-renders none of them.
    internal class ReverseAndBack_ReusesRowsWithoutRerendering(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "ReverseAndBack", height: 300);
            var initial = Keys(60);
            var reversed = Reversed(initial);
            if (!await f.MountAsync([initial, reversed])) return;

            var before = f.Painted();
            await f.NextAsync();
            f.CheckPainted("ReversedRowsMatchKeys", reversed, 0);
            await f.CheckParkedAsync("LeftoversParked");

            var rendersBefore = new Dictionary<int, int>(f.Renders);
            await f.NextAsync();
            var after = f.Painted();
            f.CheckPainted("RowsMatchKeysAfterReversingBack", initial, 0);
            var rerendered = after.Select(p => KeyOf(p.Label))
                .Where(k => f.Renders.GetValueOrDefault(k) != rendersBefore.GetValueOrDefault(k))
                .ToList();
            H.Check(f.Name("NoRowRerendered"), after.Count >= 5 && rerendered.Count == 0,
                $"re-rendered [{string.Join(", ", rerendered)}] of {after.Count} painted");
            var beforeByLabel = before.ToDictionary(p => p.Label, p => p.Control);
            H.Check(f.Name("RowsKeepTheirControls"),
                after.All(p => beforeByLabel.TryGetValue(p.Label, out var c) && ReferenceEquals(c, p.Control)));
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", initial, 1);
        }
    }

    // Every Reset brings rows the pool has no container for. New containers are mounted only while
    // the pool has room; after that the Reset adopts, so the repeater's children (which can never
    // be removed) stop growing.
    internal class ResetsToNewItems_ChildrenBounded(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "NewItems");
            var phases = Enumerable.Range(0, 12).Select(i => (IReadOnlyList<int>)Keys(40, from: i * 100)).ToList();
            if (!await f.MountAsync(phases)) return;

            for (int i = 0; i < 4; i++)
                await f.NextAsync();
            int children = VisualTreeHelper.GetChildrenCount(f.Repeater);
            for (int i = 4; i < 11; i++)
                await f.NextAsync();
            int childrenAfter = VisualTreeHelper.GetChildrenCount(f.Repeater);
            H.Check(f.Name("ChildrenBounded"), childrenAfter <= children, $"{children} -> {childrenAfter} repeater children");
            f.CheckPainted("RowsMatchKeys", phases[11], 0);
            await f.CheckParkedAsync("LeftoversParked");
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", phases[11], 1);
        }
    }

    // The same with rows the factory can't adopt for another key: every Reset mounts new
    // containers for them, and the pool (whose containers keep their rows mounted) still stops
    // growing.
    internal class ResetsToNewItems_UnadoptableRows_PoolBounded(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "NewItemsUnadoptable", adoptable: false);
            var phases = Enumerable.Range(0, 12).Select(i => (IReadOnlyList<int>)Keys(40, from: i * 100)).ToList();
            if (!await f.MountAsync(phases)) return;

            for (int i = 0; i < 4; i++)
                await f.NextAsync();
            int pool = f.Factory?.DebugRecyclePoolCount ?? -1;
            for (int i = 4; i < 11; i++)
                await f.NextAsync();
            int poolAfter = f.Factory?.DebugRecyclePoolCount ?? -1;
            H.Check(f.Name("PoolBounded"), pool > 0 && poolAfter <= pool, $"{pool} -> {poolAfter} pooled containers");
            f.CheckPainted("RowsMatchKeys", phases[11], 0);
            await f.CheckParkedAsync("LeftoversParked");
        }
    }

    // A Reset clears the focused row to the factory too, and WinUI then walks focus down the
    // rows the same Reset clears next. Focus has to end up on the element that had it when its
    // row stays on screen, and on an on-screen row of the list when it doesn't.
    private static async Task RunFocusedAsync(Harness h, string name, List<int> initial, List<int> changed,
        string focusLabel, string? expectFocusOn, bool editButton = false, bool whileInactive = false, Func<int, string>? keyOf = null,
        IReadOnlyList<List<int>>? laterChanges = null, bool adoptable = true)
    {
        var f = new Fixture(h, name, editButton: editButton, keyOf: keyOf, adoptable: adoptable);
        var phases = new List<IReadOnlyList<int>> { initial, changed };
        phases.AddRange(laterChanges ?? []);
        if (!await f.MountAsync(phases)) return;
        var final = phases[^1];

        var target = h.FindControl<Button>(b => b.Content as string == focusLabel);
        h.Check(f.Name("FocusTaken"), target?.Focus(FocusState.Programmatic) == true);
        await Harness.Render();
        if (target is null) return;
        var root = target.XamlRoot;

        Window? otherWindow = null;
        nint otherHwnd = 0;
        if (whileInactive)
        {
            otherWindow = new Window { Content = new TextBlock { Text = "other window" } };
            otherWindow.Activate();
            otherHwnd = WinRT.Interop.WindowNative.GetWindowHandle(otherWindow);
            if (!await Harness.WaitFor(() => ForegroundWindow.Get() == otherHwnd))
            {
                // Only possible while this process holds the foreground (an interactive run).
                h.Skip(f.Name("FocusDeferredWhileInactive"), "this process can't take the foreground here, so no window of it is active");
                otherWindow.Close();
                return;
            }
        }

        await f.NextAsync();
        foreach (var _ in laterChanges ?? [])
            await f.NextAsync();

        if (otherWindow is not null)
        {
            // Moving focus would activate the list's window, so the restore has to wait.
            h.Check(f.Name("FocusDeferredWhileInactive"), ForegroundWindow.Get() == otherHwnd);
            otherWindow.Close();
        }

        h.Check(f.Name(expectFocusOn is null ? "FocusOnScreenRow" : "FocusOnElement"), await Harness.WaitFor(() =>
            FocusManager.GetFocusedElement(root) is Button { Content: string label } focused
            && (expectFocusOn is null || label == expectFocusOn)
            && f.IsInList(focused) && f.InViewport(focused), maxPasses: 40, perPassMs: 25),
            $"focused '{(FocusManager.GetFocusedElement(root) as Button)?.Content}'");
        f.CheckPainted("RowsMatchKeys", final, 0);
        await f.CheckParkedAsync("LeftoversParked");
        await f.BumpAsync();
        f.CheckPainted("RowsMatchKeysAfterBump", final, 1);
    }

    internal class FocusedRowAcrossReorderReset_FocusFollows(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "Focused", Keys(40), ReverseFirst16(Keys(40)), "r8 g0", "r8 g0");
    }

    // An empty string is a valid key: the focused row's key is "", and focus still comes back.
    internal class FocusedRowWithEmptyKey_FocusFollows(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedEmptyKey", Keys(40), ReverseFirst16(Keys(40)), "r8 g0", "r8 g0",
            keyOf: k => k == 8 ? "" : k.ToString());
    }

    // The row's second focusable element had focus: it gets it back, not the row's first one.
    internal class FocusedInnerElementAcrossReorderReset_FocusReturns(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedInner", Keys(40), ReverseFirst16(Keys(40)), "edit r8", "edit r8", editButton: true);
    }

    internal class FocusedRowReversedOffScreen_FocusStaysOnScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedOffScreen", Keys(40), Reversed(Keys(40)), "r3 g0", null);
    }

    // Reversing the first 24 rows moves the focused row into the cache region just below the
    // viewport: it's realized there, but focus has to land on a visible row.
    internal class FocusedRowMovedIntoCacheRegion_FocusStaysOnScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var changed = Keys(40);
            changed.Reverse(0, 24);
            return RunFocusedAsync(H, "FocusedIntoCache", Keys(40), changed, "r8 g0", null);
        }
    }

    // Dropping 15 of 40 rows, the focused one among them, is a churn Reset of new rows.
    internal class FocusedRowRemovedByReset_FocusStaysOnScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedRemoved", Keys(40), Keys(25, from: 15), "r8 g0", null);
    }

    // Duplicate keys make the diff rebuild the list as one Reset of new rows.
    internal class FocusedRowWithDuplicateKeys_FocusStaysOnScreen(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync()
        {
            var withDuplicate = Keys(40).Prepend(7).ToList();
            return RunFocusedAsync(H, "FocusedDuplicate", withDuplicate, ReverseFirst16(withDuplicate), "r7 g0", null);
        }
    }

    internal class FocusedRowReorderedWhileWindowInactive_WaitsForActivation(Harness h) : SelfTestFixtureBase(h)
    {
        public override Task RunAsync() => RunFocusedAsync(H, "FocusedInactive", Keys(40), ReverseFirst16(Keys(40)), "r8 g0", "r8 g0", whileInactive: true);
    }

            // A second Reset before the window is activated again keeps the pending restore.
            internal class FocusedRowReorderedTwiceWhileWindowInactive_WaitsForActivation(Harness h) : SelfTestFixtureBase(h)
            {
                public override Task RunAsync() => RunFocusedAsync(H, "FocusedInactiveTwice", Keys(40), ReverseFirst16(Keys(40)), "r8 g0", "r8 g0",
                    whileInactive: true, laterChanges: [Keys(40)]);
            }

            // Resets to new items with rows that can't be adopted push the pool past its limit while the
            // restore waits; the container holding focus must not be evicted (which collapses it).
            internal class FocusedRowWhileInactive_PoolEvicting_WaitsForActivation(Harness h) : SelfTestFixtureBase(h)
            {
                public override Task RunAsync() => RunFocusedAsync(H, "FocusedInactiveEvicting", Keys(40), ReverseFirst16(Keys(40)), "r8 g0", "r8 g0",
                    whileInactive: true, adoptable: false,
                    laterChanges: [.. Enumerable.Range(1, 6).Select(i => Keys(40, from: i * 1000)), ReverseFirst16(Keys(40))]);
            }

            // Resets to new items alternating with ordinary recycles (scrolling): the containers a Reset
            // mounts must leave the ordinary recycles room, or trimming retires one each time and the next
            // Reset mounts a replacement, so the repeater's children (which can never be removed) grow.
            internal class ResetsAlternatingWithScrolling_ChildrenBounded(Harness h) : SelfTestFixtureBase(h)
            {
                public override async Task RunAsync()
                {
                    var f = new Fixture(H, "ResetsAndScrolling");
                    var phases = Enumerable.Range(0, 12).Select(i => (IReadOnlyList<int>)Keys(200, from: i * 1000)).ToList();
                    if (!await f.MountAsync(phases)) return;

                    async Task StepAsync(int i)
                    {
                        await f.NextAsync();
                        await f.ScrollToAsync(400, $"ScrolledDown{i}");
                        await f.ScrollToAsync(0, $"ScrolledUp{i}");
                    }
                    for (int i = 0; i < 4; i++)
                        await StepAsync(i);
                    int children = VisualTreeHelper.GetChildrenCount(f.Repeater);
                    for (int i = 4; i < 11; i++)
                        await StepAsync(i);
                    int childrenAfter = VisualTreeHelper.GetChildrenCount(f.Repeater);
                    H.Check(f.Name("ChildrenBounded"), childrenAfter <= children, $"{children} -> {childrenAfter} repeater children");
                    f.CheckPainted("RowsMatchKeys", phases[11], 0);
                }
            }

    // A Reset while the list is collapsed realizes nothing until it's shown; the containers it
    // recycled are parked once it is, and no stale row is painted.
    internal class ReorderWhileCollapsed_RowsMatchWhenShown(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var f = new Fixture(H, "Collapsed");
            var changed = ReverseFirst16(Keys(40));
            if (!await f.MountAsync([Keys(40), changed])) return;
            await f.ClickAsync("Toggle");
            await f.NextAsync();
            await f.ClickAsync("Toggle");
            f.CheckPainted("RowsMatchKeys", changed, 0);
            await f.CheckParkedAsync("LeftoversParked");
            await f.BumpAsync();
            f.CheckPainted("RowsMatchKeysAfterBump", changed, 1);
        }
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
