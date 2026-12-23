using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// A <c>Popup</c> that mounts with <c>IsOpen: true</c> (issue #1963). WinUI can't open a popup
/// before it is in a window, so the open waits for the popup's wrapper panel to load. The
/// <c>BeforeLoad</c> fixtures hold the wrapper out of the window to pin what happens in between.
/// </summary>
internal static class PopupOpenOnMountFixtures
{
    private static WinPrim.Popup? PopupIn(UIElement? wrapper) =>
        (wrapper as StackPanel)?.Children.OfType<WinPrim.Popup>().FirstOrDefault();

    private static bool ShowsContent(WinPrim.Popup? popup, string text) =>
        popup is { IsOpen: true, Child: TextBlock { IsLoaded: true } content } && content.Text == text;

    internal class FirstRender(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int opened = 0, closed = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (open, setOpen) = ctx.UseState(true);
                return VStack(
                    Button("PopupFirstClose", () => setOpen(false)),
                    Popup(TextBlock("popup-first"), isOpen: open)
                        .Opened(() => opened++)
                        .Closed(() => closed++));
            });
            await Harness.Render();

            var popup = H.FindControl<WinPrim.Popup>(_ => true);
            H.Check("PopupOpenMount_FirstRender_Opens",
                await Harness.WaitFor(() => ShowsContent(popup, "popup-first") && opened > 0));

            H.ClickButton("PopupFirstClose");
            await Harness.Render();
            H.Check("PopupOpenMount_FirstRender_Closes",
                await Harness.WaitFor(() => popup is { IsOpen: false } && closed > 0));
            await Harness.Render(50);
            H.Check("PopupOpenMount_FirstRender_CallbacksOnce", opened == 1 && closed == 1,
                $"opened={opened} closed={closed}");
        }
    }

    internal class AddedByLaterRender(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int opened = 0, closed = 0;
            var host = H.CreateHost();
            host.Mount(ctx =>
            {
                var (show, setShow) = ctx.UseState(false);
                return VStack(
                    Button("PopupLaterToggle", () => setShow(!show)),
                    show
                        ? Popup(TextBlock("popup-later"), isOpen: true)
                            .Opened(() => opened++)
                            .Closed(() => closed++)
                        : null);
            });
            await Harness.Render();
            H.ClickButton("PopupLaterToggle");
            await Harness.Render();

            var popup = H.FindControl<WinPrim.Popup>(_ => true);
            H.Check("PopupOpenMount_Later_Opens",
                await Harness.WaitFor(() => ShowsContent(popup, "popup-later") && opened > 0));

            H.ClickButton("PopupLaterToggle");
            await Harness.Render(50);
            H.Check("PopupOpenMount_Later_UnmountCloses", popup is { IsOpen: false });
            H.Check("PopupOpenMount_Later_OpenedOnceClosedSilent", opened == 1 && closed == 0,
                $"opened={opened} closed={closed}");
        }
    }

    internal class UpdatedBeforeLoad(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            int staleOpened = 0, opened = 0;
            Element first = Popup(TextBlock("pending-0"), isOpen: true).Opened(() => staleOpened++);
            Element closed = Popup(TextBlock("pending-1")).Opened(() => staleOpened++);
            Element last = Popup(TextBlock("pending-2"), isOpen: true).Offset(5, 0).Opened(() => opened++);
            Element moved = Popup(TextBlock("pending-3"), isOpen: true).Offset(9, 0).Opened(() => opened++);

            var wrapper = reconciler.Mount(first, () => { })!;
            // Closing and reopening, then updating while still pending, must leave one open waiting.
            reconciler.UpdateChild(first, closed, wrapper, () => { });
            reconciler.UpdateChild(closed, last, wrapper, () => { });
            reconciler.UpdateChild(last, moved, wrapper, () => { });
            var popup = PopupIn(wrapper);
            H.Check("PopupOpenMount_Pending_NotOpenYet", popup is { IsOpen: false });

            var grid = new Grid { Children = { wrapper } };
            H.SetContent(grid);
            H.Check("PopupOpenMount_Pending_OpensWithLatest",
                await Harness.WaitFor(() => ShowsContent(popup, "pending-3") && opened > 0)
                && popup!.HorizontalOffset == 9);
            await Harness.Render(50);
            H.Check("PopupOpenMount_Pending_LatestCallbackOnce", opened == 1 && staleOpened == 0,
                $"opened={opened} stale={staleOpened}");

            // The deferred open is spent: loading again must not reopen a dismissed popup.
            popup!.IsOpen = false;
            H.SetContent(null);
            await Harness.Render(50);
            H.Check("PopupOpenMount_Pending_WrapperUnloaded", !((FrameworkElement)wrapper).IsLoaded);
            H.SetContent(grid);
            await Harness.WaitFor(() => ((FrameworkElement)wrapper).IsLoaded);
            await Harness.Render(50);
            H.Check("PopupOpenMount_Pending_ReloadStaysDismissed",
                ((FrameworkElement)wrapper).IsLoaded && !popup.IsOpen);

            reconciler.UnmountChild(wrapper);
            H.SetContent(null);
        }

    }

    internal class ClosedOrUnmountedBeforeLoad(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            int events = 0;
            Element Open(string text) => Popup(TextBlock(text), isOpen: true)
                .Opened(() => events++).Closed(() => events++);

            var openA = Open("pending-closed");
            var closedA = Popup(TextBlock("pending-closed")).Opened(() => events++).Closed(() => events++);
            var rerenderedClosed = reconciler.Mount(openA, () => { })!;
            reconciler.UpdateChild(openA, closedA, rerenderedClosed, () => { });

            // Re-rendered while pending: a second subscription would outlive the unmount's cancel.
            var openB = Open("pending-unmounted");
            var unmounted = reconciler.Mount(openB, () => { })!;
            reconciler.UpdateChild(openB, Open("pending-unmounted"), unmounted, () => { });
            var unmountedPopup = PopupIn(unmounted);
            reconciler.UnmountChild(unmounted);

            // A popup that still wants to open proves the wait below is long enough.
            var control = reconciler.Mount(Popup(TextBlock("pending-control"), isOpen: true), () => { })!;
            H.SetContent(new StackPanel { Children = { rerenderedClosed, unmounted, control } });
            H.Check("PopupOpenMount_Cancelled_ControlOpens",
                await Harness.WaitFor(() => ShowsContent(PopupIn(control), "pending-control")));
            await Harness.Render(50);

            H.Check("PopupOpenMount_Cancelled_ClosedStaysClosed",
                ((FrameworkElement)rerenderedClosed).IsLoaded && PopupIn(rerenderedClosed) is { IsOpen: false });
            H.Check("PopupOpenMount_Cancelled_UnmountedStaysClosed",
                ((FrameworkElement)unmounted).IsLoaded && unmountedPopup is { IsOpen: false });
            H.Check("PopupOpenMount_Cancelled_NoCallbacks", events == 0, $"events={events}");

            reconciler.UnmountChild(rerenderedClosed);
            reconciler.UnmountChild(control);
            H.SetContent(null);
        }
    }

    internal class OpenedBeforeLoad(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            Element closed = Popup(TextBlock("rising"));
            Element open = Popup(TextBlock("rising"), isOpen: true);
            var wrapper = reconciler.Mount(closed, () => { })!;
            reconciler.UpdateChild(closed, open, wrapper, () => { });

            H.SetContent(new Grid { Children = { wrapper } });
            H.Check("PopupOpenMount_RisingEdgeBeforeLoad_Opens",
                await Harness.WaitFor(() => ShowsContent(PopupIn(wrapper), "rising")));

            reconciler.UnmountChild(wrapper);
            H.SetContent(null);
        }
    }
}
