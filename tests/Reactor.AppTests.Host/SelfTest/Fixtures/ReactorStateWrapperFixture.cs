using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

internal sealed class ReactorStateWrapperFixture(Harness h) : SelfTestFixtureBase(h)
{
    private static GridElement Cells(params Element[] cells)
        => Grid([GridSize.Star()], [GridSize.Star(), GridSize.Star()], cells);

    // A WinRT WeakReference can resolve to a fresh wrapper. Measure managed
    // identity with a CWT, without keeping a cell local across the GC.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<Reconciler.ReactorState> Parent, WeakReference<Reconciler.ReactorState> Child)
        Mark(WinUI.StackPanel panel, ConditionalWeakTable<FrameworkElement, object> seen)
    {
        var parent = (WinUI.Border)panel.Children[0];
        var child = (WinUI.TextBlock)parent.Child;
        seen.Add(parent, new object());
        seen.Add(child, new object());
        var plain = new WinUI.TextBlock();
        panel.Children.Add(plain);
        seen.Add(plain, new object());
        return (new(Reconciler.GetOrCreateReactorState(parent)), new(Reconciler.GetOrCreateReactorState(child)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Seen(WinUI.StackPanel panel, ConditionalWeakTable<FrameworkElement, object> seen)
        => panel.Children[0] is WinUI.Border { Child: WinUI.TextBlock child } parent
            && child.Text == "updated" && seen.TryGetValue(parent, out _) && seen.TryGetValue(child, out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<Reconciler.ReactorState> Unmount(Reconciler reconciler, Element element)
    {
        var panel = (WinUI.StackPanel)reconciler.Mount(element, static () => { })!;
        var state = Reconciler.GetOrCreateReactorState(panel.Children[0]);
        reconciler.UnmountChild(panel);
        return new(state);
    }

    private readonly record struct Probe(GCHandle Wrapper, Reconciler.ReactorState State, IDisposable Owner);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe DisposeAndMark(string name, IDisposable owner, FrameworkElement leaf)
    {
        var state = Reconciler.GetOrCreateReactorState(leaf);
        H.Check($"StateWrapper_{name}_Retained", ReferenceEquals(state.Wrapper, leaf));
        owner.Dispose();
        H.Check($"StateWrapper_{name}_Released", state.Wrapper is null);
        // A raw weak handle observes the original projection rather than a
        // replacement resolved by WinRT through its native weak reference.
        return new(GCHandle.Alloc(leaf, GCHandleType.Weak), state, owner);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe DisposeHost()
    {
        var target = new WinUI.Border();
        using var host = new ReactorHost(H.Window) { ContentTarget = target };
        host.Mount(static _ => VStack(Border(TextBlock("leaf").WithKey("leaf")).WithKey("parent")));
        var parent = (WinUI.Border)((WinUI.StackPanel)host.CurrentControl!).Children[0];
        var probe = DisposeAndMark("Host", host, (WinUI.TextBlock)parent.Child);
        target.Child = null;
        return probe;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe DisposeStandalone(string name, Element element, Func<UIElement, FrameworkElement> select)
    {
        using var reconciler = new Reconciler();
        var root = reconciler.Mount(element, static () => { })!;
        return DisposeAndMark(name, reconciler, select(root));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe ReleaseLeaf(Reconciler reconciler, string name, Action<FrameworkElement> release)
    {
        var leaf = (FrameworkElement)reconciler.Mount(TextBlock(name).WithKey(name), static () => { })!;
        var state = Reconciler.GetOrCreateReactorState(leaf);
        H.Check($"StateWrapper_{name}_Retained", ReferenceEquals(state.Wrapper, leaf));
        release(leaf);
        H.Check($"StateWrapper_{name}_Released", state.Wrapper is null);
        return new(GCHandle.Alloc(leaf, GCHandleType.Weak), state, reconciler);
    }

    private async Task CheckDialogAsync()
    {
        using var reconciler = new Reconciler();
        WinUI.ContentDialog? dialog = null;
        var closed = ContentDialog("Wrapper lifetime", TextBlock("body").WithKey("body"), "OK")
            .Set(native => dialog = native);
        var anchor = (FrameworkElement)reconciler.Mount(closed, static () => { })!;
        H.SetContent(anchor);
        try
        {
            H.Check("StateWrapper_DialogLoaded", await Harness.WaitFor(() => anchor.IsLoaded));
            reconciler.Reconcile(closed, closed with { IsOpen = true }, anchor, static () => { });
            var probe = DisposeAndMark("Dialog", reconciler, (FrameworkElement)dialog!.Content);
            H.Check("StateWrapper_DialogRetired", dialog.Content is null);
            await CheckCollectedAsync("Dialog", probe);
        }
        finally
        {
            dialog?.Hide();
            await ContentDialogProbe.WaitForNoneOpen(H);
            H.SetContent(null);
        }
    }

    private static async Task CollectAsync(Func<bool>? collected = null)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            // Keep the dispatcher free for WinRT finalizers.
            await Task.Run(static () =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            });
            await Harness.Render();
            if (collected is null || collected()) break;
        }
    }

    private async Task CheckCollectedAsync(string name, Probe probe)
    {
        try
        {
            await CollectAsync(() => probe.Wrapper.Target is null);
            H.Check($"StateWrapper_{name}_Collected", probe.Wrapper.Target is null);
            GC.KeepAlive(probe.State);
            GC.KeepAlive(probe.Owner);
        }
        finally { probe.Wrapper.Free(); }
    }

    internal sealed class Sweep(Harness h) : SelfTestFixtureBase(h)
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static GCHandle[] ClearExternally(WinUI.StackPanel panel)
        {
            var removed = panel.Children.Select(child => GCHandle.Alloc(child, GCHandleType.Weak)).ToArray();
            panel.Children.Clear();
            return removed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ConditionalWeakTable<UIElement, object> MarkLive(WinUI.StackPanel panel)
        {
            var seen = new ConditionalWeakTable<UIElement, object>();
            foreach (var child in panel.Children) seen.Add(child, new object());
            return seen;
        }

        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            static Element Group(int count) => VStack(Enumerable.Range(0, count)
                .Select(i => (Element)TextBlock($"cell {i}").WithKey(i.ToString())).ToArray());
            var root = (WinUI.StackPanel)reconciler.Mount(VStack(Group(4), Group(48)), static () => { })!;
            var live = (WinUI.StackPanel)root.Children[0];
            var removed = (WinUI.StackPanel)root.Children[1];
            H.SetContent(root);
            try
            {
                H.Check("StateWrapper_Sweep_Loaded", await Harness.WaitFor(() =>
                    ((FrameworkElement)live.Children[0]).IsLoaded && ((FrameworkElement)removed.Children[0]).IsLoaded));
                var seen = MarkLive(live);
                var handles = ClearExternally(removed);
                try
                {
                    await Harness.Render();
                    await CollectAsync();
                    H.Check("StateWrapper_Sweep_RetainedBeforeGrowth",
                        handles.Length == 48 && handles.All(handle => handle.Target is not null));

                    // Separate passes advance the grace generation. Keep the new
                    // batch detached so a stream of orphans cannot inflate the budget.
                    var batch = Group(320);
                    reconciler.Mount(batch, static () => { });
                    await CollectAsync();
                    H.Check("StateWrapper_Sweep_OneSweepGrace", handles.All(handle => handle.Target is not null));
                    for (int i = 0; i < 3; i++)
                        reconciler.Mount(batch, static () => { });
                    await CollectAsync(() => handles.All(handle => handle.Target is null));
                    H.Check("StateWrapper_Sweep_ExternalRemovalCollected", handles.All(handle => handle.Target is null));
                    H.Check("StateWrapper_Sweep_LiveWrappersPreserved",
                        live.Children.Count == 4 && live.Children.All(child => seen.TryGetValue(child, out _)));
                }
                finally
                {
                    foreach (var handle in handles) handle.Free();
                }
            }
            finally { H.SetContent(null); }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe FailMount(Reconciler reconciler, bool sibling)
    {
        var failure = new InvalidOperationException("failed mount");
        Probe probe = default;
        var child = TextBlock("completed").WithKey("child").OnMount(fe =>
            probe = new(GCHandle.Alloc(fe, GCHandleType.Weak), Reconciler.GetOrCreateReactorState(fe), reconciler));
        void Fail(FrameworkElement _)
        {
            H.Check("StateWrapper_FailureAfterChild_" + sibling, probe.State.Wrapper is not null);
            throw failure;
        }

        try
        {
            if (sibling)
                reconciler.Reconcile(null, VStack(child, TextBlock("throw").WithKey("other").OnMount(Fail)), null, static () => { });
            else
                reconciler.Mount(VStack(child).OnMount(Fail), static () => { });
            throw new InvalidOperationException("Mount did not propagate the failure");
        }
        catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure))
        {
            H.Check("StateWrapper_FailedMountReleased_" + sibling, probe.State.Wrapper is null);
            return probe;
        }
    }

    // A ref's CurrentChanged dispatch is deferred to the end-of-commit flush, so a
    // subscriber that throws there fails the pass after every mount has completed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe FailFlush(Reconciler reconciler)
    {
        var failure = new InvalidOperationException("failed flush");
        Probe probe = default;
        var cell = new ElementRef();
        Action<FrameworkElement?> boom = target => { if (target is not null) throw failure; };
        cell.CurrentChanged += boom;
        var child = TextBlock("completed").WithKey("child").OnMount(fe =>
            probe = new(GCHandle.Alloc(fe, GCHandleType.Weak), Reconciler.GetOrCreateReactorState(fe), reconciler));
        try
        {
            reconciler.Reconcile(null, VStack(child, TextBlock("target").WithKey("target").Ref(cell)), null, static () => { });
            throw new InvalidOperationException("Reconcile did not propagate the flush failure");
        }
        catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure))
        {
            H.Check("StateWrapper_FlushFailureReleased", probe.State is not null && probe.State.Wrapper is null);
            return probe;
        }
        finally { cell.CurrentChanged -= boom; }
    }

    private sealed class Row : Component<int>
    {
        public override Element Render() => TextBlock($"row {Props}");
    }

    // Split the same two calls as ElementFactory.RefreshRealizedItems to observe
    // the temporary Border; adding an OnMount to the row would disable adoption.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe AdoptRow(Reconciler reconciler, WinUI.Border realized, Element previous)
    {
        var next = Component<Row, int>(1).WithKey("a:1");
        var replacement = (WinUI.Border)reconciler.Reconcile(previous, next, realized, static () => { })!;
        var discarded = Reconciler.GetOrCreateReactorState(replacement);
        H.Check("StateWrapper_RowReplacementRetained",
            !ReferenceEquals(realized, replacement) && ReferenceEquals(discarded.Wrapper, replacement));
        H.Check("StateWrapper_RowAdopted", reconciler.TryAdoptRealizedReplacement(realized, replacement));
        Reconciler.SetElementTagIfNeeded(realized, next);
        H.Check("StateWrapper_RowTransferred", discarded.Wrapper is null && replacement.Child is null
            && realized.Child is WinUI.TextBlock { Text: "row 1" }
            && ReferenceEquals(Reconciler.GetOrCreateReactorState(realized).Wrapper, realized));
        return new(GCHandle.Alloc(replacement, GCHandleType.Weak), discarded, reconciler);
    }

    private async Task CheckAdoptionAsync()
    {
        using var host = H.CreateHost();
        var previous = Component<Row, int>(0).WithKey("a:0");
        host.Mount(_ => LazyVStack(new[] { "a" }, static id => id, (_, _) => previous).Height(200));
        try
        {
            await Harness.WaitFor(() => H.FindControl<WinUI.ItemsRepeater>(_ => true)?.TryGetElement(0) is WinUI.Border);
            var repeater = H.FindControl<WinUI.ItemsRepeater>(_ => true)!;
            var realized = (WinUI.Border)repeater.TryGetElement(0);
            await CheckCollectedAsync("DiscardedRow", AdoptRow(host.Reconciler, realized, previous));
            H.Check("StateWrapper_RowStillRealized", ReferenceEquals(repeater.TryGetElement(0), realized));
        }
        finally { H.SetContent(null); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Probe CaptureLeaf(IDisposable owner)
    {
        var leaf = H.FindControl<WinUI.TextBlock>(t => t.Text == "healthy 0")!;
        var state = Reconciler.GetOrCreateReactorState(leaf);
        H.Check("StateWrapper_PreErrorRetained", ReferenceEquals(state.Wrapper, leaf));
        return new(GCHandle.Alloc(leaf, GCHandleType.Weak), state, owner);
    }

    private async Task CheckFallbackAsync(bool embedded)
    {
        using var host = embedded ? null : H.CreateHost();
        using var control = embedded ? new ReactorHostControl() : null;
        Action<int>? change = null;
        int errors = 0;
        Element Render(RenderContext ctx)
        {
            var (phase, set) = ctx.UseState(0);
            change = set;
            if (phase == 1) throw new InvalidOperationException("root failure");
            return VStack(TextBlock($"healthy {phase}").WithKey("leaf"));
        }
        RenderErrorHandler builtIn = _ => { errors++; return null; };
        if (control is not null)
        {
            control.RenderErrorHandler = builtIn;
            H.SetContent(control);
            control.Mount(Render);
        }
        else
        {
            host!.RenderErrorHandler = builtIn;
            host.Mount(Render);
        }
        try
        {
            await Harness.Render();
            var probe = CaptureLeaf((IDisposable?)control ?? host!);
            change!(1);
            await Harness.Render();
            H.Check("StateWrapper_DefaultFallback_" + embedded,
                errors == 1 && H.FindText("healthy 0") is null && probe.State.Wrapper is null);
            change(2);
            await Harness.Render();
            H.Check("StateWrapper_Recovery_" + embedded, H.FindText("healthy 2") is not null);
            await CheckCollectedAsync(embedded ? "HostControlFallback" : "HostFallback", probe);
        }
        finally { H.SetContent(null); }
    }

    public override async Task RunAsync()
    {
        using var retry = new Reconciler();
        await CheckCollectedAsync("Detach", ReleaseLeaf(retry, "Detach", Reconciler.DetachReactorState));
        await CheckCollectedAsync("ClearTag", ReleaseLeaf(retry, "ClearTag", Reconciler.ClearElementTag));
        await CheckCollectedAsync("NullTag", ReleaseLeaf(retry, "NullTag", static fe => Reconciler.SetElementTag(fe, null)));
        await CheckCollectedAsync("ThrowingParent", FailMount(retry, sibling: false));
        await CheckCollectedAsync("ThrowingSibling", FailMount(retry, sibling: true));
        await CheckCollectedAsync("ThrowingFlush", FailFlush(retry));
        await CheckAdoptionAsync();
        await CheckFallbackAsync(embedded: false);
        await CheckFallbackAsync(embedded: true);

        await CheckCollectedAsync("Host", DisposeHost());
        await CheckCollectedAsync("Direct", DisposeStandalone("Direct",
            TextBlock("leaf").WithKey("leaf"), static root => (FrameworkElement)root));
        await CheckCollectedAsync("PaneHeader", DisposeStandalone("PaneHeader",
            NavigationView([NavItem("Home")]) with { PaneHeader = TextBlock("header").WithKey("header") },
            static root => (FrameworkElement)((WinUI.NavigationView)root).PaneHeader));
        await CheckCollectedAsync("Flyout", DisposeStandalone("Flyout",
            Flyout(Button("target"), TextBlock("body").WithKey("body")),
            static root => (FrameworkElement)((WinUI.Flyout)((WinUI.Button)root).Flyout).Content));
        await CheckDialogAsync();

        using var externalOwner = new Reconciler();
        static Element Tree(string text) => VStack(Border(TextBlock(text).WithKey("child")).WithKey("parent"));
        var initial = Tree("initial");
        var panel = (WinUI.StackPanel)externalOwner.Mount(initial, static () => { })!;
        var seen = new ConditionalWeakTable<FrameworkElement, object>();
        var detached = Mark(panel, seen);
        await CollectAsync();
        H.Check("StateWrapper_UntrackedCollected", !seen.TryGetValue((FrameworkElement)panel.Children[1], out _));
        panel.Children.RemoveAt(1);
        var updated = Tree("updated");
        externalOwner.Update(initial, updated, panel, static () => { });
        await CollectAsync();
        H.Check("StateWrapper_RetainedAcrossUpdate", Seen(panel, seen));

        panel.Children.RemoveAt(0);
        var external = new WinUI.Border { Child = new WinUI.TextBlock { Text = "external" } };
        panel.Children.Insert(0, external);
        using var second = new Reconciler();
        var unmounted = Unmount(second, initial);
        await CollectAsync(() => !unmounted.TryGetTarget(out _));
        H.Check("StateWrapper_UnmountedTreeCollectible", !unmounted.TryGetTarget(out _));
        externalOwner.Update(updated, Tree("new"), panel, static () => { });
        H.Check("StateWrapper_LiveReplacement", external.Child is WinUI.TextBlock { Text: "new" });
        var live = Reconciler.GetOrCreateReactorState(external);
        H.Check("StateWrapper_Attached", ReferenceEquals(live.Wrapper, external));
        externalOwner.UnmountChild(panel);
        H.Check("StateWrapper_UnmountDropsWrapper", live.Wrapper is null);
        externalOwner.Dispose();
        await CollectAsync(() => !detached.Parent.TryGetTarget(out _) && !detached.Child.TryGetTarget(out _));
        H.Check("StateWrapper_ExternalRemovalCollectibleAfterDispose",
            !detached.Parent.TryGetTarget(out _) && !detached.Child.TryGetTarget(out _));

        using var reconciler = new Reconciler();
        var single = Cells(TextBlock("pooled").Grid(row: 0));
        var owner = (WinUI.Grid)reconciler.Mount(single, static () => { })!;
        var pooled = (WinUI.TextBlock)owner.Children[0];
        var state = Reconciler.GetOrCreateReactorState(pooled);
        H.Check("StateWrapper_RetainedBeforeReturn", ReferenceEquals(state.Wrapper, pooled));
        owner.Children.Clear();
        reconciler.ReturnControl(pooled);
        var plain = reconciler.RentControl<WinUI.TextBlock>();
        H.Check("StateWrapper_SameRenter", ReferenceEquals(pooled, plain));
        H.Check("StateWrapper_RentDropsWrapper", state.Wrapper is null);
        reconciler.ReturnControl(plain);
        var rerented = reconciler.Mount(TextBlock("new owner").WithKey("owner"), static () => { });
        H.Check("StateWrapper_Retag", ReferenceEquals(rerented, plain) && ReferenceEquals(state.Wrapper, plain));
        XamlInterop.Register(second);
        second.Mount(XamlHost(() => plain), static () => { });
        second.Dispose();
        H.Check("StateWrapper_TransferredOwnerReleased", state.Wrapper is null);
        reconciler.UnmountChild(owner);

        var first = Cells(TextBlock("a").Grid(row: 0).WithKey("a"),
            TextBlock("b").Grid(row: 1).WithKey("b").Transition(Animation.Transition.Fade, Curve.Ease(600)));
        var keyed = (WinUI.Grid)reconciler.Mount(first, static () => { })!;
        H.SetContent(keyed);
        try
        {
            await Harness.Render();
            var a = (WinUI.TextBlock)keyed.Children[0];
            var b = (WinUI.TextBlock)keyed.Children[1];
            var swapped = Cells(first.Children[1], first.Children[0]);
            reconciler.Update(first, swapped, keyed, static () => { });
            H.Check("StateWrapper_KeyedMove", ReferenceEquals(keyed.Children[0], b)
                && ReferenceEquals(keyed.Children[1], a));
            var last = Cells(TextBlock("updated").Grid(row: 1).WithKey("a"));
            reconciler.Update(swapped, last, keyed, static () => { });
            H.Check("StateWrapper_Exit", reconciler.IsExiting(b) && b.Text == "b"
                && a.Text == "updated" && WinUI.Grid.GetRow(a) == 1);
            H.Check("StateWrapper_ExitComplete",
                await Harness.WaitFor(() => keyed.Children.Count == 1, maxPasses: 40, perPassMs: 50)
                && ReferenceEquals(keyed.Children[0], a));
        }
        finally
        {
            H.SetContent(null);
            reconciler.UnmountChild(keyed);
        }
    }
}
