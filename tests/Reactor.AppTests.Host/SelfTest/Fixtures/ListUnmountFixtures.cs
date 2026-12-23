using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Removing a whole list unmounts the rows it holds (issue #1970). WinUI recycles a container when
/// its item leaves a list that stays, but raises nothing when the list itself goes away.
/// </summary>
internal static class ListUnmountFixtures
{
    private const int RowCount = 5;
    private static readonly int[] s_items = Enumerable.Range(0, RowCount).ToArray();

    private sealed class Log
    {
        public int Mounts, Cleanups, MostCleanupsOfOneRow;
        public Action<int>? SetRowState;
        public Action? OnFirstCleanup;
        public override string ToString() => $"mounts={Mounts} cleanups={Cleanups} mostOfOneRow={MostCleanupsOfOneRow}";
    }

    private sealed record RowProps(Log Log, int Index);

    private sealed class Row : Component<RowProps>
    {
        public override Element Render()
        {
            var (n, setN) = UseState(0);
            var log = Props.Log;
            UseEffect(() =>
            {
                log.Mounts++;
                log.SetRowState = setN;
                int cleanups = 0;
                return () =>
                {
                    log.Cleanups++;
                    log.MostCleanupsOfOneRow = Math.Max(log.MostCleanupsOfOneRow, ++cleanups);
                    var first = log.OnFirstCleanup;
                    log.OnFirstCleanup = null;
                    first?.Invoke();
                };
            }, Array.Empty<object>());
            return TextBlock($"unmount-row {Props.Index}:{n}");
        }
    }

    private static readonly (string Kind, Func<int[], Func<int, Element>, Element> List)[] s_lists =
    [
        ("ListView", static (items, row) => ListView(items.Select(row).ToArray())),
        ("GridView", static (items, row) => GridView(items.Select(row).ToArray())),
        ("TypedListView", static (items, row) => ListView(items, static i => $"{i}", (i, _) => row(i))),
        ("TypedGridView", static (items, row) => GridView(items, static i => $"{i}", (i, _) => row(i))),
        ("ItemsView", static (items, row) => ItemsView(items, static i => $"{i}", (i, _) => ItemContainer(row(i))).Height(400)),
        ("ItemsRepeater", static (items, row) => ItemsRepeater(items, static i => $"{i}", (i, _) => row(i))),
    ];

    private static Func<int, Element> Rows(Log log) => i => Component<Row, RowProps>(new RowProps(log, i));

    private static int LiveComponents(ReactorHost host)
    {
        int count = 0;
        host.Reconciler.ForEachLiveContext(_ => count++);
        return count;
    }

    /// <summary>Every list, removed in each way that reaches its unmount differently.</summary>
    internal sealed class RowsUnmountWithTheList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var way in new[] { "FromPanel", "WithParent", "InUnselectedTab", "AfterUpdates" })
            foreach (var (kind, list) in s_lists)
            {
                string name = $"ListUnmount_{way}_{kind}";
                var log = new Log();
                int rootRenders = 0;
                Action<bool>? setShown = null;
                Action<int>? setTab = null;
                Action<int[]>? setItems = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    rootRenders++;
                    var (shown, setS) = ctx.UseState(true);
                    var (tab, setT) = ctx.UseState(0);
                    var (items, setI) = ctx.UseState(s_items);
                    (setShown, setTab, setItems) = (setS, setT, setI);
                    if (!shown) return VStack(TextBlock("page"));
                    var element = list(items, Rows(log));
                    return VStack(TextBlock("page"), way switch
                    {
                        "WithParent" => Border(element),
                        "InUnselectedTab" => TabView(tab, setT, Tab("list", element), Tab("other", TextBlock("other"))),
                        _ => element,
                    });
                });
                await Harness.WaitFor(() => log.Mounts == RowCount);
                await Harness.Render();
                H.Check($"{name}_Mounted", log is { Mounts: RowCount, Cleanups: 0 }, log.ToString());

                if (way == "InUnselectedTab")
                {
                    setTab!(1);
                    await Harness.Render();
                }
                else if (way == "AfterUpdates")
                {
                    // The last one is removed before its layout pass, so rows can sit in parked containers.
                    setItems!([4, 1, 2, 3, 0]);
                    await Harness.Render();
                    setItems!([2, 1, 4, 3, 0]);
                    await host.WaitForIdleAsync();
                }

                setShown!(false);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_EachRowCleanedUpOnce", log.Cleanups == log.Mounts && log.MostCleanupsOfOneRow == 1, log.ToString());
                H.Check($"{name}_NothingLeft", LiveComponents(host) == 0, $"live={LiveComponents(host)}");

                int before = rootRenders;
                log.SetRowState!(1);
                await host.WaitForIdleAsync();
                H.Check($"{name}_LateStateRendersNothing", rootRenders == before, $"rootRenders={rootRenders - before}");
                host.Dispose();
            }
        }
    }

    /// <summary>
    /// A row's cleanup makes WinUI recycle and realize the list's containers while the list, still in
    /// the tree, is being unmounted: each row is cleaned up once and no new one is mounted.
    /// </summary>
    internal sealed class CleanupChangesTheList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, list) in s_lists.Where(static l => l.Kind.EndsWith("ListView") || l.Kind.EndsWith("GridView")))
            {
                string name = $"ListUnmount_CleanupChangesList_{kind}";
                var log = new Log();
                Action<bool>? setShown = null;
                var host = H.CreateHost();
                host.Mount(ctx =>
                {
                    var (shown, set) = ctx.UseState(true);
                    setShown = set;
                    return Border(shown ? list(s_items, Rows(log)) : TextBlock("gone"));
                });
                await Harness.WaitFor(() => log.Mounts == RowCount);
                await Harness.Render();
                var control = H.FindControl<WinUI.ListViewBase>(static _ => true)!;
                int containerEvents = 0;
                bool inTree = false;
                control.ContainerContentChanging += (_, _) => containerEvents++;
                log.OnFirstCleanup = () =>
                {
                    inTree = control.IsLoaded;
                    control.ItemsSource = Enumerable.Range(0, RowCount).ToList();
                    control.UpdateLayout();
                };

                setShown!(false);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_ContainersChanged", inTree && containerEvents > 0, $"inTree={inTree} events={containerEvents}");
                H.Check($"{name}_EachRowCleanedUpOnce", log is { Mounts: RowCount, Cleanups: RowCount, MostCleanupsOfOneRow: 1 }, log.ToString());
                H.Check($"{name}_NothingLeft", LiveComponents(host) == 0, $"live={LiveComponents(host)}");
                host.Dispose();
            }
        }
    }
}