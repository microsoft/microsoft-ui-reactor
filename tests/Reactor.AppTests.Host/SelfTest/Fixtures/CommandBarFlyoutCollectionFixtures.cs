using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

internal static class CommandBarFlyoutCollectionFixtures
{
    private static async Task CollectAsync()
    {
        await Task.Run(static () =>
        {
            // CodeQL[cs/call-to-gc]: full collections are the stimulus for issue #1957.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        });
        await Harness.Render(50);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Labels(WinUI.CommandBarFlyout flyout)
        => string.Join(",", flyout.PrimaryCommands.Concat(flyout.SecondaryCommands)
            .Select(static item => item switch
            {
                WinUI.AppBarButton button => button.Label,
                WinUI.AppBarToggleButton toggle => toggle.Label,
                _ => "separator",
            }));

    private static async Task CloseAsync(WinPrim.FlyoutBase flyout)
    {
        flyout.Hide();
        await Harness.WaitFor(() => !flyout.IsOpen, maxPasses: 40, perPassMs: 25);
        await Harness.Render(50);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static GCHandle[] MarkCommands(WinUI.CommandBarFlyout flyout)
        => flyout.PrimaryCommands.Concat(flyout.SecondaryCommands)
            .Select(static command => GCHandle.Alloc(command, GCHandleType.Weak)).ToArray();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WinUI.CommandBarFlyout Flyout, GCHandle Command) CreateUntrackedCommand()
    {
        var flyout = new WinUI.CommandBarFlyout();
        var command = new WinUI.AppBarButton { Label = "Untracked" };
        flyout.PrimaryCommands.Add(command);
        return (flyout, GCHandle.Alloc(command, GCHandleType.Weak));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InvokePrimary(WinUI.CommandBarFlyout flyout)
    {
        var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer((WinUI.AppBarButton)flyout.PrimaryCommands[0]);
        var invoke = (Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
            peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke);
        invoke.Invoke();
    }

    internal sealed class ClosedCollection(Harness h, bool allocation) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            // The product case must not retain commands in test locals. The second case
            // explicitly retains them; both also require an unrooted native command to die.
            await CheckClosedAsync(retainCommands: false);
            await CheckClosedAsync(retainCommands: true);
        }

        private async Task CheckClosedAsync(bool retainCommands)
        {
            string name = $"CbfGC_{(allocation ? "Allocation" : "Full")}_{(retainCommands ? "Control" : "Product")}";
            int clicks = 0;
            WinUI.ICommandBarElement[]? retained = null;
            GCHandle[] originalCommands = [];
            using var host = H.CreateHost();
            host.Mount(_ => CommandBarFlyout(Button(name),
                primaryCommands: [AppBarButton("Cut", () => clicks++, "Cut"), AppBarButton("Copy")],
                secondaryCommands: [AppBarButton("More")])
                .Set(flyout =>
                {
                    originalCommands = MarkCommands(flyout);
                    if (retainCommands)
                        retained = flyout.PrimaryCommands.Concat(flyout.SecondaryCommands).ToArray();
                }));
            await Harness.Render();
            var target = H.FindButton(name);
            H.Check(name + "_Loaded", await Harness.WaitFor(() => target?.IsLoaded == true, maxPasses: 40, perPassMs: 25));
            H.Check(name + "_Installed", target?.Flyout is WinUI.CommandBarFlyout);
            if (target?.Flyout is not WinUI.CommandBarFlyout flyout) return;
            H.Check(name + "_InitiallyClosed", !flyout.IsOpen);
            // Keep the plain flyout alive, but only weakly observe its original command
            // wrapper. It must be collected under the very same stimulus as the product.
            var (untrackedFlyout, untrackedCommand) = CreateUntrackedCommand();
            try
            {
                int gen2Before = GC.CollectionCount(2);
                if (allocation)
                {
                    // Limit each case to 1 GB; the untracked command below verifies collection.
                    for (int round = 0; round < 5; round++)
                    {
                        await Task.Run(static () =>
                        {
                            for (int i = 0; i < 100; i++)
                            {
                                var bytes = new byte[2_000_000];
                                bytes[i] = 1;
                                GC.KeepAlive(bytes);
                            }
                        });
                        await Harness.Render(50);
                    }
                }
                else
                {
                    for (int round = 0; round < 5; round++) await CollectAsync();
                }
                int collections = GC.CollectionCount(2) - gen2Before;
                bool untrackedCollected = untrackedCommand.Target is null;
                int liveWrappers = originalCommands.Count(static handle => handle.Target is not null);
                string labels = Labels(flyout);
                Console.WriteLine($"# {name}: gen2 delta={collections}; untracked collected={untrackedCollected}; original wrappers={liveWrappers}/3; labels={labels}");
                H.Check(name + "_Gen2Ran", collections > 0, $"gen2 delta={collections}");
                H.Check(name + "_UntrackedCollected", untrackedCollected, "plain flyout's original command wrapper must be collected");
                H.Check(name + "_WrappersSurvive", liveWrappers == 3, $"live original wrappers={liveWrappers}/3");
                H.Check(name + "_LabelsSurvive", labels == "Cut,Copy,More", labels);
                try
                {
                    // Cover both the explicit API and the target's native click-to-open path.
                    if (allocation) H.ClickButton(name);
                    else flyout.ShowAt(target);
                    H.Check(name + "_Opens", await Harness.WaitFor(() => flyout.IsOpen, maxPasses: 40, perPassMs: 25));
                    if (flyout.IsOpen)
                    {
                        InvokePrimary(flyout);
                        await Harness.Render();
                        H.Check(name + "_CurrentCallback", clicks == 1, $"clicks={clicks}");
                    }
                }
                catch (Exception ex)
                {
                    H.Check(name + "_Opens", false, $"{ex.GetType().Name} 0x{ex.HResult:X8}");
                }
            }
            finally
            {
                GC.KeepAlive(untrackedFlyout);
                untrackedCommand.Free();
                await CloseAsync(flyout);
                GC.KeepAlive(retained);
                foreach (var handle in originalCommands) handle.Free();
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WinUI.Button Target, WeakReference<object> Callback) MountCaptured(Reconciler reconciler)
    {
        var captured = new object();
        var element = CommandBarFlyout(Button("cbfgc-lifetime"),
            primaryCommands: [AppBarButton("Old", () => GC.KeepAlive(captured))],
            secondaryCommands: [AppBarButton("Old secondary")]);
        return ((WinUI.Button)reconciler.Mount(element, static () => { })!, new(captured));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static FrameworkElement UpdateCurrent(Reconciler reconciler, FrameworkElement target, CommandBarFlyoutElement next)
        => (FrameworkElement)(reconciler.Update(Reconciler.GetMountedElement(target)!, next, target, static () => { }) ?? target);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool UpdateUnchangedCommands(Reconciler reconciler, WinUI.Button target)
    {
        var current = (CommandBarFlyoutElement)Reconciler.GetMountedElement(target)!;
        var state = Reconciler.GetOrCreateReactorState(target);
        var retained = state.CommandBarFlyoutCommands;
        UpdateCurrent(reconciler, target, current with { Placement = WinPrim.FlyoutPlacementMode.Bottom });
        return retained is not null && ReferenceEquals(retained, state.CommandBarFlyoutCommands);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Alive(WeakReference<object> reference) => reference.TryGetTarget(out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<object> AbandonTarget(Reconciler reconciler)
        => MountCaptured(reconciler).Callback;

    internal sealed class Updates(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var (target, callback) = MountCaptured(reconciler);
            H.SetContent(target);
            try
            {
                await Harness.Render();
                H.Check("CbfGC_UnchangedCommandsKeepSnapshot", UpdateUnchangedCommands(reconciler, target));
                int clicks = 0;
                var next = CommandBarFlyout(Button("cbfgc-lifetime"),
                    primaryCommands: [AppBarButton("Updated", () => clicks++)],
                    secondaryCommands: [AppBarToggleButton("Checked", true), AppBarSeparator()]);
                var originalFlyout = target.Flyout;
                UpdateCurrent(reconciler, target, next);
                H.Check("CbfGC_UpdateKeepsFlyout", ReferenceEquals(originalFlyout, target.Flyout));
                for (int i = 0; i < 5; i++)
                {
                    await CollectAsync();
                    if (!Alive(callback)) break;
                }
                H.Check("CbfGC_ReplacedCallbackReleased", !Alive(callback));
                var flyout = (WinUI.CommandBarFlyout)target.Flyout;
                H.Check("CbfGC_UpdatedCommandsSurvive", Labels(flyout) == "Updated,Checked,separator", Labels(flyout));
                H.Check("CbfGC_SnapshotContainsOnlyCurrentCommands",
                    Reconciler.GetOrCreateReactorState(target).CommandBarFlyoutCommands is { Items.Count: 3 } retained
                    && retained.Items.SequenceEqual(flyout.PrimaryCommands.Concat(flyout.SecondaryCommands)));
                flyout.ShowAt(target);
                H.Check("CbfGC_UpdatedFlyoutOpens", await Harness.WaitFor(() => flyout.IsOpen, maxPasses: 40, perPassMs: 25));
                if (flyout.IsOpen)
                {
                    InvokePrimary(flyout);
                    await Harness.Render();
                    H.Check("CbfGC_UpdatedCallbackOnly", clicks == 1, $"clicks={clicks}");
                }
                await CloseAsync(flyout);

                UpdateCurrent(reconciler, target, CommandBarFlyout(Button("cbfgc-lifetime")));
                H.Check("CbfGC_ClearedCommandsReleaseSnapshotItems",
                    flyout.PrimaryCommands.Count == 0 && flyout.SecondaryCommands.Count == 0
                    && Reconciler.GetOrCreateReactorState(target).CommandBarFlyoutCommands?.Items.Count == 0);

                // Exercise the update path that has to recreate a missing native flyout.
                target.Flyout = null;
                UpdateCurrent(reconciler, target, next);
                await CollectAsync();
                H.Check("CbfGC_MissingFlyoutRecreatedAndRetained",
                    target.Flyout is WinUI.CommandBarFlyout recreated
                    && !ReferenceEquals(recreated, flyout) && Labels(recreated) == "Updated,Checked,separator");

                var replacement = UpdateCurrent(reconciler, target,
                    CommandBarFlyout(Border(TextBlock("new target")), primaryCommands: [AppBarButton("Replacement")]));
                H.SetContent(replacement);
                await Harness.Render();
                await CollectAsync();
                H.Check("CbfGC_TargetReplacementReleasesOldCommands",
                    !ReferenceEquals(replacement, target) && target.Flyout is null
                    && Reconciler.GetOrCreateReactorState(target).CommandBarFlyoutCommands is null);
                H.Check("CbfGC_TargetReplacementRetainsNewCommands",
                    Reconciler.GetOrCreateReactorState(replacement).CommandBarFlyoutCommands is { } replacementCommands
                    && Labels(replacementCommands.Flyout) == "Replacement");
                reconciler.UnmountChild(replacement);
            }
            finally
            {
                H.SetContent(null);
                reconciler.UnmountChild(target);
            }
        }
    }

    internal sealed class Release(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            foreach (string operation in new[] { "DecoratorRelease", "Unmount", "PoolReturn", "Detach", "ClearTag", "ClearIdentity", "HostDispose" })
            {
                using var reconciler = new Reconciler();
                var (target, callback) = MountCaptured(reconciler);
                var state = Reconciler.GetOrCreateReactorState(target);
                H.Check($"CbfGC_{operation}_InitiallyRetained", state.CommandBarFlyoutCommands?.Items.Count == 2);
                switch (operation)
                {
                    case "DecoratorRelease":
                        Core.V1Protocol.OverlayLifecycle.ReleaseFlyout(reconciler, target, CommandBarFlyout(Button("other")));
                        H.Check("CbfGC_ForeignDecoratorLeavesCommands", state.CommandBarFlyoutCommands?.Items.Count == 2);
                        Core.V1Protocol.OverlayLifecycle.ReleaseFlyout(reconciler, target, Reconciler.GetMountedElement(target));
                        H.Check("CbfGC_DecoratorReleaseDetachesFlyout", target.Flyout is null);
                        break;
                    case "Unmount": reconciler.UnmountChild(target); break;
                    case "PoolReturn": reconciler.ReturnControl(target); break;
                    case "Detach": Reconciler.DetachReactorState(target); break;
                    case "ClearTag": Reconciler.ClearElementTag(target); break;
                    case "ClearIdentity": Reconciler.SetElementTag(target, null); break;
                    case "HostDispose": Reconciler.ReleaseRetainedWrappers(target); break;
                }
                H.Check($"CbfGC_{operation}_ReleasesCommands", state.CommandBarFlyoutCommands is null);
                // Keep the target itself alive: a release check on a collected target cannot
                // detect a stale command snapshot on a pooled or application-owned control.
                GC.KeepAlive(target);
                GC.KeepAlive(callback);
            }

            using (var abandonedOwner = new Reconciler())
            {
                var abandonedCallback = AbandonTarget(abandonedOwner);
                for (int i = 0; i < 5; i++)
                {
                    await CollectAsync();
                    if (!Alive(abandonedCallback)) break;
                }
                H.Check("CbfGC_AbandonedTargetCollectible", !Alive(abandonedCallback));
            }

            using var host = H.CreateHost();
            host.Mount(static _ => CommandBarFlyout(Button("cbfgc-dispose"), primaryCommands: [AppBarButton("Dispose")]));
            await Harness.Render();
            var installed = H.FindButton("cbfgc-dispose")!;
            var installedState = Reconciler.GetOrCreateReactorState(installed);
            H.Check("CbfGC_HostDispose_Installed", installedState.CommandBarFlyoutCommands?.Items.Count == 1);
            host.Dispose();
            H.Check("CbfGC_HostDispose_DropsInstalledCommands", installedState.CommandBarFlyoutCommands is null);
            GC.KeepAlive(installed);
        }
    }
}
