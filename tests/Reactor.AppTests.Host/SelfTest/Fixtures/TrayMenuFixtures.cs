using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1978 — <c>ReactorTrayIcon.ShowFlyout(MenuItems(...))</c> opens a native <c>MenuFlyout</c>.
/// Outside-click dismissal is not covered: it needs the foreground, which a CI desktop may not grant.
/// </summary>
internal static class TrayMenuFixtures
{
    internal abstract class TrayMenuFixture(Harness h) : SelfTestFixtureBase(h)
    {
        protected static TrayMenuHostWindow Host => TrayMenuHostWindow.GetOrCreate();

        public override async Task RunAsync()
        {
            ReactorApp.UIDispatcher ??= DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
            TrayMenuHostWindow.ResetForTests();
            TrayFlyoutHostWindow.ResetForTests();
            var tray = ReactorApp.OpenTrayIcon(new TrayIconSpec(
                WindowIcon.FromPath("definitely-not-a-real-icon.ico"), "Reactor tray menu selftest"));
            try
            {
                await RunAsync(tray);
            }
            finally
            {
                tray.HideFlyout();
                await Harness.WaitForWithin(() => Host.MenuForTests is null, 5000);
                tray.Close();
                TrayMenuHostWindow.ResetForTests();
                TrayFlyoutHostWindow.ResetForTests();
            }
        }

        protected abstract Task RunAsync(ReactorTrayIcon tray);

        /// <summary>
        /// Shows the menu and waits until its items are laid out. The menu closes when another window
        /// takes the foreground, which a desktop in use can do at any time, so a dismissed one is
        /// shown again.
        /// </summary>
        protected static async Task<WinUI.MenuFlyout?> Open(ReactorTrayIcon tray, params MenuFlyoutItemBase[] items)
        {
            WinUI.MenuFlyout? menu = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                tray.ShowFlyout(MenuItems(items));
                menu = Host.MenuForTests;
                if (await Harness.WaitForWithin(() => menu is { IsOpen: true } && Height(menu) > 0, 2000)) break;
            }
            return menu;
        }

        protected static Task<bool> WaitUntilHidden() =>
            Harness.WaitForWithin(() => Host.MenuForTests is null && !Host.IsAnchorVisibleForTests, 5000);

        protected static double Height(WinUI.MenuFlyout menu) => ((WinUI.MenuFlyoutItem)menu.Items[0]).ActualHeight;

        protected static void Invoke(WinUI.MenuFlyout menu) =>
            ((IInvokeProvider)FrameworkElementAutomationPeer.CreatePeerForElement(menu.Items[0])
                .GetPattern(PatternInterface.Invoke)).Invoke();
    }

    internal class OpensNativeMenu(Harness h) : TrayMenuFixture(h)
    {
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var first = await Open(tray, MenuItem("Open"), MenuSubItem("Settings", ToggleMenuItem("Start at sign-in", true)),
                MenuSeparator(), MenuItem("Quit"));
            H.Check("TrayMenu_Opened", first?.IsOpen == true);
            H.Check("TrayMenu_Items", first is { Items: [WinUI.MenuFlyoutItem { Text: "Open" },
                WinUI.MenuFlyoutSubItem { Text: "Settings", Items: [WinUI.ToggleMenuFlyoutItem { IsChecked: true }] },
                WinUI.MenuFlyoutSeparator, WinUI.MenuFlyoutItem { Text: "Quit" }] });
            // The resulting height only differs in a process that has seen no input, so it is measured
            // by ShutdownPolicyProcessLifetimeTests. This covers the submenu items too.
            var compact = (Thickness)Application.Current.Resources["MenuFlyoutItemThemePaddingNarrow"];
            H.Check("TrayMenu_ItemsUseCompactPadding", first is { Items: [var open, WinUI.MenuFlyoutSubItem sub, ..] }
                && open.Padding == compact && sub.Padding == compact && sub.Items[0].Padding == compact);

            // Showing again replaces the open menu, and the first menu's late Closed leaves it alone.
            var second = await Open(tray, MenuItem("Second"));
            await Harness.WaitForWithin(() => first?.IsOpen != true, 5000);
            await Harness.Render(100);
            H.Check("TrayMenu_ReplacesOpenMenu", first?.IsOpen == false && second?.IsOpen == true
                && ReferenceEquals(Host.MenuForTests, second) && Host.IsAnchorVisibleForTests);

            tray.HideFlyout();
            H.Check("TrayMenu_HideFlyoutCloses", await WaitUntilHidden() && second?.IsOpen == false);

            tray.ShowFlyout(MenuItems(FlyoutPlacementMode.BottomEdgeAlignedLeft, MenuItem("Placed")));
            H.Check("TrayMenu_PlacementReachesTheMenu",
                Host.MenuForTests?.Placement == FlyoutPlacementMode.BottomEdgeAlignedLeft);
        }
    }

    internal class CallbackRunsAfterClose(Harness h) : TrayMenuFixture(h)
    {
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            WinUI.MenuFlyout? menu = null;
            int calls = 0;
            bool closed = false, closedFirst = false, anchorVisible = false;
            menu = await Open(tray, MenuItem("Go", () =>
            {
                calls++;
                closedFirst = closed && menu?.IsOpen == false;
                anchorVisible = Host.IsAnchorVisibleForTests;
            }));
            if (menu is not { IsOpen: true })
            {
                H.Check("TrayMenu_Callback_MenuOpened", false);
                return;
            }
            menu.Closed += (_, _) => closed = true;

            Invoke(menu);
            H.Check("TrayMenu_Callback_NotDuringClick", calls == 0);
            H.Check("TrayMenu_Callback_MenuHides", await WaitUntilHidden());
            H.Check("TrayMenu_Callback_OnceAfterClose", calls == 1 && closedFirst, $"calls={calls} closedFirst={closedFirst}");
            // The anchor holds the foreground for a window the callback may open.
            H.Check("TrayMenu_Callback_AnchorStillShown", anchorVisible);

            // An item can show the next menu.
            menu = await Open(tray, MenuItem("Again", () => tray.ShowFlyout(MenuItems(MenuItem("Next")))));
            if (menu is { IsOpen: true }) Invoke(menu);
            H.Check("TrayMenu_Callback_CanShowNextMenu", await Harness.WaitForWithin(
                () => Host.MenuForTests is { IsOpen: true, Items: [WinUI.MenuFlyoutItem { Text: "Next" }] }, 5000));
        }
    }

    internal class CallbackExceptionReachesTheApp(Harness h) : TrayMenuFixture(h)
    {
        // Unreported, the exception escapes a dispatcher callback and takes this process down.
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var previous = ReactorApplication.OnUnhandledException;
            Exception? seen = null;
            ReactorApplication.OnUnhandledException = ex => { seen = ex; return true; };
            try
            {
                var menu = await Open(tray, MenuItem("Throw", () => throw new InvalidOperationException("tray item boom")));
                if (menu is { IsOpen: true }) Invoke(menu);
                H.Check("TrayMenu_Exception_ReachesTheApp",
                    await Harness.WaitForWithin(() => seen is { Message: "tray item boom" }, 5000));
                H.Check("TrayMenu_Exception_MenuHides", await WaitUntilHidden());
            }
            finally
            {
                ReactorApplication.OnUnhandledException = previous;
            }
        }
    }

    internal class AnchorSurvivesClose(Harness h) : TrayMenuFixture(h)
    {
        private const uint WM_SYSCOMMAND = 0x0112;
        private const nint SC_CLOSE = 0xF060;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var menu = await Open(tray, MenuItem("First"));
            H.Check("TrayMenu_AltF4_Precondition", menu?.IsOpen == true);

            PostMessageW(Host.HwndForTests, WM_SYSCOMMAND, SC_CLOSE, 0); // what Alt+F4 sends
            H.Check("TrayMenu_AltF4_ClosesMenu", await WaitUntilHidden() && menu?.IsOpen == false);

            menu = await Open(tray, MenuItem("Second"));
            H.Check("TrayMenu_AltF4_CanShowAgain", menu?.IsOpen == true);
        }
    }

    internal class OtherContentKeepsTheFlyoutWindow(Harness h) : TrayMenuFixture(h)
    {
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var menu = await Open(tray, MenuItem("Menu"));
            tray.ShowFlyout(TextBlock("content"));
            H.Check("TrayMenu_ContentUsesFlyoutWindow", TrayFlyoutHostWindow.GetOrCreate().HostForTests is not null);
            H.Check("TrayMenu_ContentReplacesMenu", await WaitUntilHidden() && menu?.IsOpen == false);

            tray.ShowFlyout(MenuItems(MenuItem("Menu")));
            H.Check("TrayMenu_MenuReplacesContent", !TrayFlyoutHostWindow.GetOrCreate().IsShowingForTests);
        }
    }
}
