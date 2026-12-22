using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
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

    // A subtree dropped without an unmount keeps a native -> state -> wrapper -> native
    // cycle. Only a full GC runs the reference-tracker walk that breaks it, so these
    // collections are full ones, retried off the dispatcher for WinRT finalizers.
    private static async Task CollectAsync(Func<bool>? collected = null)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            await Task.Run(static () =>
            {
                GC.Collect(); // CodeQL[cs/call-to-gc]: the fixture asserts collectibility.
                GC.WaitForPendingFinalizers();
                GC.Collect(); // CodeQL[cs/call-to-gc]: the fixture asserts collectibility.
            });
            await Harness.Render();
            if (collected is null || collected()) break;
        }
    }

    // A raw weak handle observes the original projection rather than a replacement
    // that WinRT can resolve through the native weak reference.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private GCHandle DisposeHost()
    {
        var target = new WinUI.Border();
        using var host = new ReactorHost(H.Window) { ContentTarget = target };
        host.Mount(static _ => VStack(Border(TextBlock("leaf").WithKey("leaf")).WithKey("parent")));
        var parent = (WinUI.Border)((WinUI.StackPanel)host.CurrentControl!).Children[0];
        var leaf = (WinUI.TextBlock)parent.Child;
        var state = Reconciler.GetOrCreateReactorState(leaf);
        H.Check("StateWrapper_HostLeafRetained", ReferenceEquals(state.Wrapper, leaf));
        host.Dispose();
        target.Child = null;
        // The host drops its tree without unmounting it, so it releases the wrappers itself.
        H.Check("StateWrapper_HostDisposeReleases", state.Wrapper is null);
        return GCHandle.Alloc(leaf, GCHandleType.Weak);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private GCHandle FailMount(Reconciler reconciler)
    {
        var failure = new InvalidOperationException("failed mount");
        GCHandle handle = default;
        var child = TextBlock("completed").WithKey("child").OnMount(fe =>
        {
            H.Check("StateWrapper_FailedMountChildRetained",
                ReferenceEquals(Reconciler.GetOrCreateReactorState(fe).Wrapper, fe));
            handle = GCHandle.Alloc(fe, GCHandleType.Weak);
        });
        try
        {
            reconciler.Mount(VStack(child).OnMount(_ => throw failure), static () => { });
        }
        catch (InvalidOperationException ex) when (ReferenceEquals(ex, failure))
        {
            // Expected: the parent's OnMount fails after the child mounted.
        }
        return handle;
    }

    private async Task CheckCollectedAsync(string name, GCHandle handle)
    {
        try
        {
            await CollectAsync(() => handle.Target is null);
            H.Check($"StateWrapper_{name}_CollectedByFullGC", handle.IsAllocated && handle.Target is null);
        }
        finally { if (handle.IsAllocated) handle.Free(); }
    }

    public override async Task RunAsync()
    {
        await CheckCollectedAsync("DisposedHost", DisposeHost());
        // A failed mount's subtree still holds its wrapper: collected by the tracker walk.
        using (var failing = new Reconciler())
            await CheckCollectedAsync("FailedMount", FailMount(failing));

        using var reconciler = new Reconciler();
        static Element Tree(string text) => VStack(Border(TextBlock(text).WithKey("child")).WithKey("parent"));
        var initial = Tree("initial");
        var panel = (WinUI.StackPanel)reconciler.Mount(initial, static () => { })!;
        var seen = new ConditionalWeakTable<FrameworkElement, object>();
        var detached = Mark(panel, seen);
        await CollectAsync();
        H.Check("StateWrapper_UntrackedCollected", !seen.TryGetValue((FrameworkElement)panel.Children[1], out _));
        panel.Children.RemoveAt(1);
        var updated = Tree("updated");
        reconciler.Update(initial, updated, panel, static () => { });
        await CollectAsync();
        H.Check("StateWrapper_RetainedAcrossUpdate", Seen(panel, seen));

        panel.Children.RemoveAt(0);
        var external = new WinUI.Border { Child = new WinUI.TextBlock { Text = "external" } };
        panel.Children.Insert(0, external);
        using var second = new Reconciler();
        var unmounted = Unmount(second, initial);
        await CollectAsync(() => !detached.Parent.TryGetTarget(out _) && !detached.Child.TryGetTarget(out _)
            && !unmounted.TryGetTarget(out _));
        H.Check("StateWrapper_ExternalRemovalCollectible",
            !detached.Parent.TryGetTarget(out _) && !detached.Child.TryGetTarget(out _));
        H.Check("StateWrapper_UnmountedTreeCollectible", !unmounted.TryGetTarget(out _));
        reconciler.Update(updated, Tree("new"), panel, static () => { });
        H.Check("StateWrapper_LiveReplacement", external.Child is WinUI.TextBlock { Text: "new" });
        Reconciler.TryGetReactorState(external, out var live);
        H.Check("StateWrapper_Attached", live is not null && ReferenceEquals(live.Wrapper, external));
        reconciler.UnmountChild(panel);
        H.Check("StateWrapper_UnmountDropsWrapper", live is not null && live.Wrapper is null);

        var single = Cells(TextBlock("pooled").Grid(row: 0).WithKey("pooled"));
        var owner = (WinUI.Grid)reconciler.Mount(single, static () => { })!;
        var pooled = (WinUI.TextBlock)owner.Children[0];
        Reconciler.TryGetReactorState(pooled, out var state);
        H.Check("StateWrapper_RetainedBeforeReturn", state is not null && ReferenceEquals(state.Wrapper, pooled));
        owner.Children.Clear();
        reconciler.ReturnControl(pooled);
        H.Check("StateWrapper_ReturnDropsWrapper", state is not null && state.Wrapper is null);
        // A mount that rents the pooled control keeps its surviving state and must re-arm
        // the wrapper on it, or every pooled control loses the reuse.
        var rerented = reconciler.Mount(TextBlock("new owner").WithKey("owner"), static () => { });
        H.Check("StateWrapper_RentedMountRearms", ReferenceEquals(rerented, pooled)
            && Reconciler.TryGetReactorState(pooled, out var rented) && ReferenceEquals(rented, state)
            && ReferenceEquals(rented.Wrapper, pooled));
        Reconciler.DetachReactorState(pooled);
        H.Check("StateWrapper_Detach", state is not null && state.Wrapper is null);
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
