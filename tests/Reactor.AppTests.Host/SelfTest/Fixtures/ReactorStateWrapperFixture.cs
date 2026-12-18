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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (GCHandle Wrapper, Reconciler.ReactorState State) DisposeHost(Harness harness)
    {
        var target = new WinUI.Border();
        using var host = new ReactorHost(harness.Window) { ContentTarget = target };
        host.Mount(static _ => VStack(Border(TextBlock("leaf").WithKey("leaf")).WithKey("parent")));
        var parent = (WinUI.Border)((WinUI.StackPanel)host.CurrentControl!).Children[0];
        var leaf = (WinUI.TextBlock)parent.Child;
        var state = Reconciler.GetOrCreateReactorState(leaf);
        harness.Check("StateWrapper_HostRetainedBeforeDispose", ReferenceEquals(state.Wrapper, leaf));
        host.Dispose();
        harness.Check("StateWrapper_HostReleasedDescendant", state.Wrapper is null);
        target.Child = null;
        // A raw weak handle observes the original projection, not a replacement
        // resolved by WinRT through its native weak reference.
        return (GCHandle.Alloc(leaf, GCHandleType.Weak), state);
    }

    private static async Task CollectAsync(Func<bool>? collected = null, bool youngOnly = false)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            // Keep the dispatcher free for WinRT finalizers.
            await Task.Run(() =>
            {
                GC.Collect(youngOnly ? 0 : GC.MaxGeneration);
                GC.WaitForPendingFinalizers();
                GC.Collect(youngOnly ? 1 : GC.MaxGeneration);
            });
            await Harness.Render();
            if (collected is null || collected()) break;
        }
    }

    public override async Task RunAsync()
    {
        var (disposed, disposedState) = DisposeHost(H);
        try
        {
            await CollectAsync(() => disposed.Target is null, youngOnly: true);
            H.Check("StateWrapper_DisposedCollectedWithoutFullGC", disposed.Target is null);
            // Keep the state observable: collection of the whole native cycle must
            // not pass this check if disposal forgot to drop its managed wrapper.
            GC.KeepAlive(disposedState);
        }
        finally { disposed.Free(); }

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
        var live = Reconciler.GetOrCreateReactorState(external);
        H.Check("StateWrapper_Attached", ReferenceEquals(live.Wrapper, external));
        reconciler.UnmountChild(panel);
        H.Check("StateWrapper_UnmountDropsWrapper", live.Wrapper is null);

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
        Reconciler.SetElementTag(plain, TextBlock("new owner"));
        H.Check("StateWrapper_Retag", ReferenceEquals(state.Wrapper, plain));
        Reconciler.DetachReactorState(plain);
        H.Check("StateWrapper_Detach", state.Wrapper is null);
        reconciler.ReturnControl(plain);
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
