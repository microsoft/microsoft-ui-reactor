using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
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
        public readonly HashSet<int> CleanedUpRows = new();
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
                    log.CleanedUpRows.Add(Props.Index);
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
        ("DescriptorListView", static (items, row) => new DescriptorListElement(items.Select(i => (i, row)).ToArray())),
    ];

    /// <summary>A control of an app's own that declares its rows with <c>TemplatedItems</c>.</summary>
    private sealed record DescriptorListElement((int Index, Func<int, Element> Row)[] Items) : Element;

    private static ReactorHost CreateHost(Harness h)
    {
        var host = h.CreateHost();
        host.Reconciler.RegisterHandler(new DescriptorHandler<DescriptorListElement, WinUI.ListView>(new()
        {
            Children = new TemplatedItems<(int Index, Func<int, Element> Row), DescriptorListElement, WinUI.ListView>(
                static e => e.Items, static (item, _) => $"{item.Index}", static (item, _) => item.Row(item.Index)),
        }));
        return host;
    }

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
                var host = CreateHost(H);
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
                    // The list goes right after a reorder, with no render between them.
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
    /// A row's cleanup makes WinUI recycle and realize the list's rows while the list, still in the
    /// tree, is being unmounted: each row is cleaned up once and no new one is mounted.
    /// </summary>
    internal sealed class CleanupChangesTheList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, list) in s_lists)
            {
                string name = $"ListUnmount_CleanupChangesList_{kind}";
                var log = new Log();
                Action<bool>? setShown = null;
                var host = CreateHost(H);
                host.Mount(ctx =>
                {
                    var (shown, set) = ctx.UseState(true);
                    setShown = set;
                    return Border(shown ? list(s_items, Rows(log)) : TextBlock("gone"));
                });
                await Harness.WaitFor(() => log.Mounts == RowCount);
                await Harness.Render();
                int realized = 0;
                bool inTree = false;
                FrameworkElement control;
                Action<object> setSource;
                if (H.FindControl<WinUI.ListViewBase>(static _ => true) is { } listView)
                {
                    listView.ContainerContentChanging += (_, e) => { if (!e.InRecycleQueue) realized++; };
                    (control, setSource) = (listView, source => listView.ItemsSource = source);
                }
                else
                {
                    var repeater = H.FindControl<WinUI.ItemsRepeater>(static _ => true)!;
                    repeater.ElementPrepared += (_, _) => realized++;
                    var itemsView = H.FindControl<WinUI.ItemsView>(static _ => true);
                    (control, setSource) = (repeater, source =>
                    {
                        if (itemsView is not null) itemsView.ItemsSource = source;
                        else repeater.ItemsSource = source;
                    });
                }
                log.OnFirstCleanup = () =>
                {
                    inTree = control.IsLoaded;
                    setSource(Enumerable.Range(0, RowCount).ToList());
                    control.UpdateLayout();
                };

                setShown!(false);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_RowsRealizedAgain", inTree && realized > 0, $"inTree={inTree} realized={realized}");
                H.Check($"{name}_EachRowCleanedUpOnce", log is { Mounts: RowCount, Cleanups: RowCount, MostCleanupsOfOneRow: 1 }, log.ToString());
                H.Check($"{name}_NothingLeft", LiveComponents(host) == 0, $"live={LiveComponents(host)}");
                host.Dispose();
            }
        }
    }

    /// <summary>
    /// A row's cleanup throws as the list is replaced. The error fallback tears the page down again, and
    /// that reaches the rows the first attempt didn't.
    /// </summary>
    internal sealed class CleanupThrows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var (kind, list) in s_lists)
            {
                string name = $"ListUnmount_CleanupThrows_{kind}";
                var log = new Log();
                int errors = 0;
                Action<bool>? setShown = null;
                var host = CreateHost(H);
                host.RenderErrorHandler = _ =>
                {
                    errors++;
                    return TextBlock("error");
                };
                host.Mount(ctx =>
                {
                    var (shown, set) = ctx.UseState(true);
                    setShown = set;
                    return Border(shown ? list(s_items, Rows(log)) : TextBlock("gone"));
                });
                await Harness.WaitFor(() => log.Mounts == RowCount);
                await Harness.Render();
                log.OnFirstCleanup = static () => throw new InvalidOperationException("row cleanup");

                setShown!(false);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_Reported", errors > 0, $"errors={errors}");
                // The cleanup that threw is retried.
                H.Check($"{name}_EveryRowCleanedUp", log is { CleanedUpRows.Count: RowCount, Cleanups: RowCount + 1 }, $"rows={log.CleanedUpRows.Count} {log}");
                H.Check($"{name}_NothingLeft", LiveComponents(host) == 0, $"live={LiveComponents(host)}");
                host.Dispose();
            }
        }
    }

    /// <summary>A repeater keeps the rows scrolled out of view mounted, to use again. They go with it too.</summary>
    internal sealed class ScrolledOutRows(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (var kind in new[] { "ItemsView", "ItemsRepeater" })
            {
                string name = $"ListUnmount_ScrolledOut_{kind}";
                var log = new Log();
                var items = Enumerable.Range(0, 200).ToArray();
                var row = Rows(log);
                Action<bool>? setShown = null;
                var host = CreateHost(H);
                host.Mount(ctx =>
                {
                    var (shown, set) = ctx.UseState(true);
                    setShown = set;
                    if (!shown) return VStack(TextBlock("page"));
                    return VStack(TextBlock("page"), kind == "ItemsView"
                        ? ItemsView(items, static i => $"{i}", (i, _) => ItemContainer(row(i).Height(40))).Height(200)
                        : ScrollViewer(ItemsRepeater(items, static i => $"{i}", (i, _) => row(i).Height(40))).Height(200));
                });
                await Harness.WaitFor(() => log.Mounts > 0);
                await Harness.Render();
                var repeater = H.FindControl<WinUI.ItemsRepeater>(static _ => true)!;
                if (H.FindControl<WinUI.ItemsView>(static _ => true) is { } itemsView)
                    itemsView.StartBringItemIntoView(100, new BringIntoViewOptions { AnimationDesired = false });
                else
                    H.FindControl<WinUI.ScrollViewer>(v => ReferenceEquals(v.Content, repeater))!.ChangeView(null, 4000, null, true);
                int ScrolledOut() => Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(repeater))
                    .Count(i => repeater.GetElementIndex((UIElement)VisualTreeHelper.GetChild(repeater, i)) < 0);
                await Harness.WaitFor(() => ScrolledOut() > 0);
                await Harness.Render();
                int scrolledOut = ScrolledOut();
                H.Check($"{name}_HoldsRecycledRows", scrolledOut > 0, $"scrolledOut={scrolledOut} {log}");

                setShown!(false);
                await host.WaitForIdleAsync();
                await Harness.Render();
                H.Check($"{name}_EachRowCleanedUpOnce", log.Cleanups == log.Mounts && log.MostCleanupsOfOneRow == 1, log.ToString());
                H.Check($"{name}_NothingLeft", LiveComponents(host) == 0, $"live={LiveComponents(host)}");
                host.Dispose();
            }
        }
    }
}
