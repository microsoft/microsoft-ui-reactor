using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WinUI = Microsoft.UI.Xaml.Controls;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Issue #1978 — <c>ReactorTrayIcon.ShowFlyout(MenuItems(...))</c> opens a native <c>MenuFlyout</c>.
/// Checks that need the foreground are skipped on a desktop that does not grant it.
/// </summary>
internal static class TrayMenuFixtures
{
    internal abstract class TrayMenuFixture(Harness h) : SelfTestFixtureBase(h)
    {
        [StructLayout(LayoutKind.Sequential)]
        protected struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        protected static extern bool GetWindowRect(nint hWnd, out RECT rect);

        protected static TrayMenuHostWindow Host => TrayMenuHostWindow.GetOrCreate();

        public override async Task RunAsync()
        {
            ReactorApp.UIDispatcher ??= DispatcherQueue.GetForCurrentThread();
            ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
            TrayMenuHostWindow.ResetForTests();
            TrayFlyoutHostWindow.ResetForTests();
            TrayMenuHostWindow.IsTouchForTests = false;
            // What ReactorApp.Run sets. This host doesn't use it, and the anchor is reused only then.
            var shutdownMode = Application.Current.DispatcherShutdownMode;
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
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
                TrayMenuHostWindow.IsTouchForTests = null;
                Application.Current.DispatcherShutdownMode = shutdownMode;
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
        protected static Task<WinUI.MenuFlyout?> Open(ReactorTrayIcon tray, params MenuFlyoutItemBase[] items) =>
            Open(tray, FlyoutPlacementMode.Auto, items);

        protected static async Task<WinUI.MenuFlyout?> Open(
            ReactorTrayIcon tray, FlyoutPlacementMode placement, params MenuFlyoutItemBase[] items)
        {
            WinUI.MenuFlyout? menu = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                tray.ShowFlyout(MenuItems(placement, items));
                menu = Host.MenuForTests;
                if (await Harness.WaitForWithin(() => menu is { IsOpen: true, Items: [FrameworkElement { ActualHeight: > 0 }, ..] }, 2000)) break;
            }
            return menu;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(nint hWnd);

        /// <summary>Waits until the anchor is gone, and <paramref name="hwnd"/> with it: an open window keeps the app running.</summary>
        protected static Task<bool> WaitUntilReleased(nint hwnd, int timeout) =>
            Harness.WaitForWithin(() => !TrayMenuHostWindow.ExistsForTests && !IsWindow(hwnd), timeout);

        protected static Task<bool> WaitUntilHidden() =>
            Harness.WaitForWithin(() => Host.MenuForTests is null && !Host.IsAnchorVisibleForTests, 5000);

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

            TrayMenuHostWindow.IsTouchForTests = true;
            var touch = await Open(tray, MenuItem("Open"), MenuSubItem("Settings", MenuItem("Nested")));
            TrayMenuHostWindow.IsTouchForTests = false;
            // The heights set here, not just the result: WinUI may pick the tall layout by itself.
            H.Check("TrayMenu_TouchItemsAreTall", touch is { Items: [WinUI.MenuFlyoutItem { MinHeight: 40, ActualHeight: >= 39 },
                WinUI.MenuFlyoutSubItem { MinHeight: 40, Items: [{ MinHeight: 40 }] }] });
            first = await Open(tray, MenuItem("First"));

            // Showing again replaces the open menu, and the first menu's late Closed leaves it alone.
            var second = await Open(tray, MenuItem("Second"));
            await Harness.WaitForWithin(() => first?.IsOpen != true, 5000);
            await Harness.Render(100);
            H.Check("TrayMenu_ReplacesOpenMenu", first?.IsOpen == false && second?.IsOpen == true
                && ReferenceEquals(Host.MenuForTests, second) && Host.IsAnchorVisibleForTests);

            tray.HideFlyout();
            H.Check("TrayMenu_HideFlyoutCloses", await WaitUntilHidden() && second?.IsOpen == false);

        }
    }

    internal class AnchorAndPlacement(Harness h) : TrayMenuFixture(h)
    {
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLayeredWindowAttributes(nint hwnd, out uint key, out byte alpha, out uint flags);

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            bool hasCursor = TrayIconComInterop.GetCursorPos(out var before); // not on a locked desktop
            tray.ShowFlyout(MenuItems(MenuItem("Default")));
            TrayIconComInterop.GetCursorPos(out var cursor);
            GetWindowRect(Host.HwndForTests, out var rect);
            var work = TrayPlacement.WorkAreaAt(cursor);
            H.Check("TrayMenu_Anchor_IsOnePixel", rect.Right - rect.Left == 1 && rect.Bottom - rect.Top == 1,
                $"{rect.Right - rect.Left}x{rect.Bottom - rect.Top}");
            H.Check("TrayMenu_Anchor_IsTransparent",
                GetLayeredWindowAttributes(Host.HwndForTests, out _, out var alpha, out _) && alpha == 0);
            if (hasCursor && before.x == cursor.x && before.y == cursor.y)
            {
                var expected = TrayPlacement.ClampToWorkArea(cursor, 1, 1, work);
                H.Check("TrayMenu_Anchor_IsAtTheCursor", rect.Left == expected.X && rect.Top == expected.Y,
                    $"anchor {rect.Left},{rect.Top} expected {expected.X},{expected.Y}");
            }
            else H.Skip("TrayMenu_Anchor_IsAtTheCursor", "there is no cursor, or it moved while the menu was being shown");

            // Room for the menu on both sides of the anchor, so neither position gets flipped.
            const int Room = 600;
            if (rect.Left - work.X < Room || work.X + work.Width - rect.Left < Room)
            {
                H.Skip("TrayMenu_Placement", "the cursor is too close to a screen edge");
                return;
            }
            var menu = await Open(tray, MenuItem("Default"));
            H.Check("TrayMenu_Placement_DefaultOpensRightOfTheCursor", menu is { IsOpen: true } && Left(menu) >= 0);
            menu = await Open(tray, FlyoutPlacementMode.LeftEdgeAlignedTop, MenuItem("Left"));
            H.Check("TrayMenu_Placement_IsHonored", menu is { IsOpen: true } && Left(menu) < 0,
                $"left={(menu is { IsOpen: true } ? Left(menu) : double.NaN)}");
        }

        /// <summary>Where the first item starts, relative to the anchor.</summary>
        private static double Left(WinUI.MenuFlyout menu) =>
            menu.Items[0].TransformToVisual(null).TransformPoint(default).X;
    }

    internal class OpensWhereTheIconWasClicked(Harness h) : TrayMenuFixture(h)
    {
        private const uint NIN_SELECT = 0x0400;
        private const uint WM_CONTEXTMENU = 0x007B;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            // A touch or keyboard activation leaves the cursor elsewhere, so the shell's position is used.
            TrayIconComInterop.GetCursorPos(out var cursor);
            var work = TrayPlacement.WorkAreaAt(cursor);
            var clicked = new TrayIconComInterop.POINT
            {
                x = work.X + (cursor.x < work.X + work.Width / 2 ? work.Width - 200 : 200),
                y = work.Y + work.Height / 2,
            };
            Element content = MenuItems(MenuItem("Menu"));
            tray.Click += (_, _) => tray.ShowFlyout(content);
            tray.RightClick += (_, _) => tray.ShowFlyout(content);

            Post(NIN_SELECT);
            H.Check("TrayMenu_Clicked_MenuOpensThere", await Harness.WaitForWithin(
                () => Host.MenuForTests is not null && IsAt(Host.HwndForTests, clicked), 5000));

            content = TextBlock("content");
            Post(NIN_SELECT);
            H.Check("TrayMenu_Clicked_FlyoutOpensThere", await Harness.WaitForWithin(
                () => IsAt(WinRT.Interop.WindowNative.GetWindowHandle(TrayFlyoutHostWindow.GetOrCreate().WindowForTests), clicked,
                    TrayFlyoutHostWindow.GetOrCreate().WindowForTests.AppWindow.Size, work), 5000));

            // The shell does not document a position for a context menu, so one far from the icon is not used.
            if (TrayIconComInterop.GetIconRect(TrayHiddenWindow.GetOrCreate().Hwnd, tray.ShellIconIdForTests) is not { } icon)
                H.Skip("TrayMenu_ContextMenu_IgnoresAFarPosition", "the shell doesn't report where the icon is");
            else
            {
                var center = new TrayIconComInterop.POINT { x = icon.X + icon.Width / 2, y = icon.Y + icon.Height / 2 };
                var expected = TrayPlacement.ClampToWorkArea(center, 1, 1, TrayPlacement.WorkAreaAt(center));
                clicked.x = icon.X + (icon.X > 0 ? -20 : 20) * icon.Width;
                clicked.y = icon.Y;
                content = MenuItems(MenuItem("Context menu"));
                Post(WM_CONTEXTMENU);
                H.Check("TrayMenu_ContextMenu_IgnoresAFarPosition", await Harness.WaitForWithin(
                    () => Host.MenuForTests is { Items: [WinUI.MenuFlyoutItem { Text: "Context menu" }] }
                        && IsAt(Host.HwndForTests, new TrayIconComInterop.POINT { x = expected.X, y = expected.Y }), 5000));
            }

            void Post(uint notification) => PostMessageW(TrayHiddenWindow.GetOrCreate().Hwnd, TrayHiddenWindow.TrayCallbackMessage,
                (nint)(uint)(((clicked.y & 0xFFFF) << 16) | (clicked.x & 0xFFFF)),
                (nint)((tray.ShellIconIdForTests << 16) | notification));
        }

        private static bool IsAt(nint hwnd, TrayIconComInterop.POINT point) =>
            GetWindowRect(hwnd, out var rect) && rect.Left == point.x && rect.Top == point.y;

        private static bool IsAt(nint hwnd, TrayIconComInterop.POINT point,
            global::Windows.Graphics.SizeInt32 size, global::Windows.Graphics.RectInt32 work)
        {
            var expected = TrayPlacement.ClampToWorkArea(point, size.Width, size.Height, work);
            return GetWindowRect(hwnd, out var rect) && rect.Left == expected.X && rect.Top == expected.Y;
        }
    }

    internal class TouchIsKnownFromTheDigitizer(Harness h) : TrayMenuFixture(h)
    {
        private const uint WM_INPUT = 0x00FF;
        private const uint NIN_SELECT = 0x0400;
        private const ushort Digitizers = 0x0D;
        private const ushort Touch = 0x04;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE { public ushort UsagePage; public ushort Usage; public uint Flags; public nint Target; }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RegisterRawInputDevices(in RAWINPUTDEVICE device, uint count, uint size);

        /// <summary>Registers as an app would, for touch screens or for all digitizers. A zero <paramref name="hwnd"/> removes it.</summary>
        private static bool RegisterForApp(bool all, nint hwnd)
        {
            const uint RIDEV_REMOVE = 0x01, RIDEV_PAGEONLY = 0x20, RIDEV_INPUTSINK = 0x100;
            var device = new RAWINPUTDEVICE
            {
                UsagePage = Digitizers,
                Usage = all ? (ushort)0 : Touch,
                Flags = (all ? RIDEV_PAGEONLY : 0) | (hwnd == 0 ? RIDEV_REMOVE : RIDEV_INPUTSINK),
                Target = hwnd,
            };
            return RegisterRawInputDevices(device, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var hidden = TrayHiddenWindow.GetOrCreate().Hwnd;
            bool registered = IsRegistered();
            var second = ReactorApp.OpenTrayIcon(new TrayIconSpec(WindowIcon.FromPath("definitely-not-a-real-icon.ico"), "Second"));
            second.Close();
            bool keptForFirst = IsRegistered();
            tray.Close();
            bool removed = !IsRegistered();

            var app = WinRT.Interop.WindowNative.GetWindowHandle(H.Window);
            foreach (bool all in (bool[])[false, true])
            {
                bool set = RegisterForApp(all, app);
                try
                {
                    ReactorApp.OpenTrayIcon(new TrayIconSpec(WindowIcon.FromPath("definitely-not-a-real-icon.ico"), "App input")).Close();
                    H.Check($"TrayMenu_Digitizer_LeavesTheAppsRegistration_{(all ? "All" : "Touch")}",
                        set && TrayDigitizerInput.TryGetTargets(out var touch, out var whole)
                        && touch == (all ? (nint?)null : app) && whole == (all ? app : (nint?)null), $"set={set}");
                    var icon = ReactorApp.OpenTrayIcon(new TrayIconSpec(WindowIcon.FromPath("definitely-not-a-real-icon.ico"), "App input"));
                    H.Check($"TrayMenu_Digitizer_DoesNotCompete_{(all ? "All" : "Touch")}", !IsRegistered());
                    icon.Close();
                }
                finally { RegisterForApp(all, 0); }
            }

            tray = ReactorApp.OpenTrayIcon(new TrayIconSpec(WindowIcon.FromPath("definitely-not-a-real-icon.ico"), "Third"));
            H.Check("TrayMenu_Digitizer_IsRegisteredWithAnIcon", registered && keptForFirst && removed && IsRegistered(),
                $"registered={registered} keptForFirst={keptForFirst} removed={removed} again={IsRegistered()}");
            try { await RunClicks(tray, hidden); }
            finally { tray.Close(); }

            bool IsRegistered() => TrayDigitizerInput.TryGetTargets(out var target, out _) && target == hidden;
        }

        private async Task RunClicks(ReactorTrayIcon tray, nint hidden)
        {

            TrayMenuHostWindow.IsTouchForTests = null;
            tray.Click += (_, _) => tray.ShowFlyout(MenuItems(MenuItem("Menu")));
            if (TrayIconComInterop.IsCursorSuppressed())
            {
                H.Skip("TrayMenu_Digitizer_ContactMakesItemsTall", "the cursor already says touch, as without a mouse");
                return;
            }

            // The cursor still says mouse, as over Remote Desktop.
            PostMessageW(hidden, WM_INPUT, 1, 0);
            var item = await Click();
            H.Check("TrayMenu_Digitizer_ContactMakesItemsTall", item?.MinHeight == 40, $"minHeight={item?.MinHeight}");

            await Harness.Render(TrayDigitizerInput.MaxDelay + 200);
            item = await Click();
            if (TrayIconComInterop.IsCursorSuppressed())
                H.Skip("TrayMenu_Digitizer_MouseAfterTouchIsCompact", "the screen was touched during the test");
            else
                H.Check("TrayMenu_Digitizer_MouseAfterTouchIsCompact", item?.MinHeight < 40, $"minHeight={item?.MinHeight}");

            async Task<WinUI.MenuFlyoutItemBase?> Click()
            {
                PostMessageW(hidden, TrayHiddenWindow.TrayCallbackMessage, 0, (nint)((tray.ShellIconIdForTests << 16) | NIN_SELECT));
                await Harness.WaitForWithin(() => Host.MenuForTests is not null, 5000);
                var clicked = Host.MenuForTests?.Items[0];
                tray.HideFlyout();
                await WaitUntilHidden();
                return clicked;
            }
        }
    }

    internal class HideWhileOpeningOrClosing(Harness h) : TrayMenuFixture(h)
    {
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            // The host is new, so its window has not loaded and the menu cannot be open yet.
            int opened = 0;
            Show("BeforeLoad");
            bool waiting = Host.MenuForTests?.IsOpen == false;
            tray.HideFlyout();
            await Harness.Render(200);
            H.Check("TrayMenu_Hide_BeforeFirstLoad", waiting && opened == 0 && await WaitUntilHidden(),
                $"waiting={waiting} opened={opened}");

            // Replacing: WinUI is still closing the first menu when the second one is hidden.
            var first = await Open(tray, MenuItem("First"));
            H.Check("TrayMenu_Hide_Precondition", first?.IsOpen == true);
            Show("Replacement");
            tray.HideFlyout();
            H.Check("TrayMenu_Hide_ReplacementHides", await WaitUntilHidden());
            await Harness.Render(300);
            H.Check("TrayMenu_Hide_ReplacementNeverOpens", opened == 0 && first?.IsOpen == false, $"opened={opened}");

            // Closing: the clicked item's callback is still waiting for Closed.
            int calls = 0;
            var menu = await Open(tray, MenuItem("Go", () => calls++));
            if (menu is { IsOpen: true }) Invoke(menu);
            tray.HideFlyout();
            await WaitUntilHidden();
            H.Check("TrayMenu_Hide_KeepsClickedCallback", calls == 1, $"calls={calls}");

            void Show(string text)
            {
                tray.ShowFlyout(MenuItems(MenuItem(text)));
                Host.MenuForTests!.Opened += (_, _) => opened++;
            }
        }
    }

    internal class ReleasesTheAnchorForLastWindowClose(Harness h) : TrayMenuFixture(h)
    {
        // The mode of a XAML app hosting ReactorHostControl. The harness window stays open throughout.
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            await Open(tray, MenuItem("Explicit"));
            var anchor = Host.HwndForTests;
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(100);
            H.Check("TrayMenu_LastWindow_KeptOtherwise", TrayMenuHostWindow.ExistsForTests && Host.HwndForTests == anchor);

            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
            int released = 0;
            for (int i = 0; i < 2; i++)
            {
                var menu = await Open(tray, MenuItem("Last window"));
                if (menu is not { IsOpen: true }) break;
                var hwnd = Host.HwndForTests;
                tray.HideFlyout();
                if (await WaitUntilReleased(hwnd, 5000)) released++;
            }
            H.Check("TrayMenu_LastWindow_ReleasedEachTime", released == 2, $"released={released}");

            // The menu cannot be built, so no session ever ends.
            bool threw = false;
            try { tray.ShowFlyout(new MenuFlyoutContentElement(null!)); }
            catch (Exception) { threw = true; }
            H.Check("TrayMenu_LastWindow_ReleasedAfterAFailedShow", threw
                && await WaitUntilReleased(Host.HwndForTests, 5000), $"threw={threw}");
        }
    }

    internal class ReleasesTheAnchorAfterTheQueue(Harness h) : TrayMenuFixture(h)
    {
        // With a time limit this long, only a menu that left the queue can release the anchor in time.
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var timeout = TrayMenuHostWindow.QueueTimeout;
            TrayMenuHostWindow.QueueTimeout = TimeSpan.FromMinutes(5);
            try
            {
                await RunQueued("Opened", tray, async menu =>
                {
                    bool opened = await Harness.WaitForWithin(() => menu.IsOpen, 5000);
                    tray.HideFlyout();
                    return opened;
                });
                await RunQueued("Dismissed", tray, menu =>
                {
                    tray.HideFlyout();
                    return Task.FromResult(true);
                });
            }
            finally
            {
                TrayMenuHostWindow.QueueTimeout = timeout;
                H.SetContent(null);
            }
        }

        private async Task RunQueued(string name, ReactorTrayIcon tray, Func<WinUI.MenuFlyout, Task<bool>> act)
        {
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
            await Open(tray, MenuItem("Load the anchor"));
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(100);
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;

            var target = new WinUI.Button { Content = "target" };
            H.SetContent(target);
            await Harness.WaitForWithin(() => target.IsLoaded, 5000);
            var flyout = new WinUI.Flyout { Content = new WinUI.TextBlock { Text = "app flyout" } };
            flyout.ShowAt(target);
            await Harness.WaitForWithin(() => flyout.IsOpen, 5000);
            flyout.Hide();
            tray.ShowFlyout(MenuItems(MenuItem(name)));
            var menu = Host.MenuForTests!;
            bool queued = !menu.IsOpen;
            var hwnd = Host.HwndForTests;
            bool acted = await act(menu);
            H.Check($"TrayMenu_AfterQueue_{name}_AnchorIsReleased", queued && acted
                && await WaitUntilReleased(hwnd, 10000), $"queued={queued} acted={acted}");
        }
    }

    internal class HideOrReplaceFromAnAppFlyout(Harness h) : TrayMenuFixture(h)
    {
        // Showing the menu closes the app's flyout, whose Closing handler runs inside ShowAt.
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            await Open(tray, MenuItem("Load the anchor"));
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(100);

            var target = new WinUI.Button { Content = "target" };
            H.SetContent(target);
            await Harness.WaitForWithin(() => target.IsLoaded, 5000);
            try
            {
                await RunClosing("Hide", target, tray, () => tray.HideFlyout(), replaces: false);
                await RunClosing("Replace", target, tray, () => tray.ShowFlyout(MenuItems(MenuItem("Replacement"))), replaces: true);
                await RunClosing("ReplaceAndHide", target, tray, () =>
                {
                    tray.ShowFlyout(MenuItems(MenuItem("Replacement")));
                    tray.HideFlyout();
                }, replaces: false);

                // The same with a modal loop in the handler, which must not release the anchor WinUI is using.
                bool? kept = null;
                await RunClosing("ReplaceAndHideModally", target, tray, () =>
                {
                    Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
                    tray.ShowFlyout(MenuItems(MenuItem("Replacement")));
                    tray.HideFlyout();
                    RenderErrorHandlerFixtures.PumpQueuedWork();
                    kept = TrayMenuHostWindow.ExistsForTests;
                    Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
                }, replaces: false);
                if (kept is { } value) H.Check("TrayMenu_FromAppFlyout_AnchorIsKeptWhileOpening", value);
                else H.Skip("TrayMenu_FromAppFlyout_AnchorIsKeptWhileOpening", "this WinUI does not close the flyout inside ShowAt");
            }
            finally { H.SetContent(null); }
        }

        private async Task RunClosing(string name, WinUI.Button target, ReactorTrayIcon tray, Action act, bool replaces)
        {
            var flyout = new WinUI.Flyout { Content = new WinUI.TextBlock { Text = "app flyout" } };
            flyout.ShowAt(target);
            await Harness.WaitForWithin(() => flyout.IsOpen, 5000);
            bool acted = false, ignore = false;
            flyout.Closing += (_, args) =>
            {
                if (acted || ignore) return;
                // Activating the anchor can close it too, before the menu is shown.
                if (!Host.IsOpeningForTests) { args.Cancel = true; return; }
                acted = true;
                act();
            };
            tray.ShowFlyout(MenuItems(MenuItem("First")));
            ignore = true;
            if (!acted)
            {
                H.Skip($"TrayMenu_FromAppFlyout_{name}", "this WinUI does not close the flyout inside ShowAt");
                flyout.Hide();
                tray.HideFlyout();
                await WaitUntilHidden();
                await Harness.Render(200);
                return;
            }
            bool settled = replaces
                ? await Harness.WaitForWithin(() => Host.MenuForTests is { IsOpen: true } open
                    && open.Items[0] is WinUI.MenuFlyoutItem { Text: "Replacement" }, 5000)
                : await WaitUntilHidden() && Host.MenuForTests is null;
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(300);
            var next = await Open(tray, MenuItem("Next"));
            H.Check($"TrayMenu_FromAppFlyout_{name}", settled && next?.IsOpen == true, $"settled={settled} next={next?.IsOpen}");
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(100);
        }
    }

    internal class HideBehindAnAppFlyout(Harness h) : TrayMenuFixture(h)
    {
        // WinUI may queue a menu while another flyout on the same thread is closing.
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var timeout = TrayMenuHostWindow.QueueTimeout;
            TrayMenuHostWindow.QueueTimeout = TimeSpan.FromSeconds(1);
            try { await RunQueuedAsync(tray); }
            finally { TrayMenuHostWindow.QueueTimeout = timeout; }
        }

        private async Task RunQueuedAsync(ReactorTrayIcon tray)
        {
            await Open(tray, MenuItem("Load the anchor"));
            tray.HideFlyout();
            await WaitUntilHidden();

            var target = new WinUI.Button { Content = "target" };
            H.SetContent(target);
            await Harness.WaitForWithin(() => target.IsLoaded, 5000);
            var flyout = new WinUI.Flyout { Content = new WinUI.TextBlock { Text = "app flyout" } };
            flyout.ShowAt(target);
            await Harness.WaitForWithin(() => flyout.IsOpen, 5000);
            H.Check("TrayMenu_BehindAppFlyout_Precondition", flyout.IsOpen);

            flyout.Hide();
            tray.ShowFlyout(MenuItems(MenuItem("Hidden at once")));
            var menu = Host.MenuForTests!;
            bool opened = false;
            menu.Opened += (_, _) => opened = true;
            H.Check("TrayMenu_BehindAppFlyout_IsQueued", !menu.IsOpen);
            tray.HideFlyout();
            await Harness.Render(500);
            H.Check("TrayMenu_BehindAppFlyout_StaysHidden", await WaitUntilHidden() && !menu.IsOpen && !opened, $"opened={opened}");

            menu = await Open(tray, MenuItem("Next"));
            H.Check("TrayMenu_BehindAppFlyout_CanShowAgain", menu?.IsOpen == true);
            tray.HideFlyout();
            await WaitUntilHidden();

            // The second menu takes the first one's place in WinUI's queue, and the first gets no events.
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
            flyout.ShowAt(target);
            await Harness.WaitForWithin(() => flyout.IsOpen, 5000);
            flyout.Hide();
            tray.ShowFlyout(MenuItems(MenuItem("Superseded")));
            tray.ShowFlyout(MenuItems(MenuItem("Hidden as well")));
            var hwnd = Host.HwndForTests;
            tray.HideFlyout();
            H.Check("TrayMenu_BehindAppFlyout_AnchorIsReleased", await WaitUntilReleased(hwnd, 15000));

            // An app flyout takes the menu's place instead, and nothing else is asked of the tray.
            // The new anchor has to be loaded and kept for this one, or the menu would not be queued.
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
            await Open(tray, MenuItem("Load the new anchor"));
            tray.HideFlyout();
            await WaitUntilHidden();
            await Harness.Render(100);
            Application.Current.DispatcherShutdownMode = DispatcherShutdownMode.OnLastWindowClose;
            var second = new WinUI.Flyout { Content = new WinUI.TextBlock { Text = "second app flyout" } };
            flyout.ShowAt(target);
            await Harness.WaitForWithin(() => flyout.IsOpen, 5000);
            flyout.Hide();
            tray.ShowFlyout(MenuItems(MenuItem("Superseded by the app")));
            H.Check("TrayMenu_BehindAppFlyout_IsQueuedAgain", Host.MenuForTests is { IsOpen: false });
            hwnd = Host.HwndForTests;
            second.ShowAt(target);
            H.Check("TrayMenu_BehindAppFlyout_AnchorIsReleasedWithoutAnotherCall", await WaitUntilReleased(hwnd, 15000));
            second.Hide();
            await Harness.WaitForWithin(() => !second.IsOpen, 5000);
            H.SetContent(null);
        }
    }

    internal class ForegroundDecidesDismissal(Harness h) : TrayMenuFixture(h)
    {
        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            int canceled = 0;
            Host.Show(MenuItems(MenuItem("Cancel me")), canceled: () => canceled++);
            await Harness.WaitForWithin(() => Host.MenuForTests is { IsOpen: true }, 5000);
            bool foreground = ForegroundWindow.Get() == Host.HwndForTests;
            Host.MenuForTests?.Hide(); // the way WinUI closes it for Esc, not through the host
            await WaitUntilHidden();
            if (foreground) H.Check("TrayMenu_Foreground_CancelIsReported", canceled == 1, $"canceled={canceled}");
            else H.Skip("TrayMenu_Foreground_CancelIsReported", "this process can't take the foreground here");

            // An item without a callback closes the menu too.
            Host.Show(MenuItems(MenuItem("No callback")), canceled: () => canceled += 100);
            await Harness.WaitForWithin(() => Host.MenuForTests is { IsOpen: true, Items: [FrameworkElement { ActualHeight: > 0 }] }, 5000);
            if (Host.MenuForTests is { IsOpen: true } plain && ForegroundWindow.Get() == Host.HwndForTests)
            {
                bool clicked = false;
                ((WinUI.MenuFlyoutItem)plain.Items[0]).Click += (_, _) => clicked = true;
                Invoke(plain);
                bool closed = await WaitUntilHidden() && !plain.IsOpen;
                H.Check("TrayMenu_Foreground_SelectingIsNotACancel", clicked && closed && canceled < 100,
                    $"clicked={clicked} closed={closed} canceled={canceled}");
            }
            else
            {
                H.Skip("TrayMenu_Foreground_SelectingIsNotACancel", "this process can't take the foreground here");
                tray.HideFlyout();
                await WaitUntilHidden();
            }

            Host.Show(MenuItems(MenuItem("Alt+F4")), canceled: () => canceled++);
            await Harness.WaitForWithin(() => Host.MenuForTests is { IsOpen: true }, 5000);
            foreground = ForegroundWindow.Get() == Host.HwndForTests;
            canceled = 0;
            AnchorSurvivesClose.PressAltF4();
            await WaitUntilHidden();
            if (foreground) H.Check("TrayMenu_Foreground_AltF4IsACancel", canceled == 1, $"canceled={canceled}");
            else H.Skip("TrayMenu_Foreground_AltF4IsACancel", "this process can't take the foreground here");

            Host.Show(MenuItems(MenuItem("Hide me")), canceled: () => canceled += 10);
            await Harness.WaitForWithin(() => Host.MenuForTests is { IsOpen: true }, 5000);
            tray.HideFlyout();
            await WaitUntilHidden();
            H.Check("TrayMenu_HideFlyout_IsNotACancel", canceled < 10, $"canceled={canceled}");

            var menu = await Open(tray, MenuSubItem("More", MenuItem("Nested")), MenuItem("Other"));
            if (menu is not { IsOpen: true } || ForegroundWindow.Get() != Host.HwndForTests)
            {
                H.Skip("TrayMenu_Foreground", "this process can't take the foreground here");
                return;
            }
            // Opening a submenu this way deactivates the anchor window for a moment.
            var sub = (WinUI.MenuFlyoutSubItem)menu.Items[0];
            var expand = (IExpandCollapseProvider)FrameworkElementAutomationPeer.CreatePeerForElement(sub)
                .GetPattern(PatternInterface.ExpandCollapse);
            expand.Expand();
            await Harness.WaitForWithin(() => sub.Items[0] is WinUI.MenuFlyoutItem { ActualHeight: > 0 }, 5000);
            await Harness.Render(200);
            H.Check("TrayMenu_Foreground_SubmenuKeepsMenuOpen", menu.IsOpen && ReferenceEquals(Host.MenuForTests, menu)
                && expand.ExpandCollapseState == ExpandCollapseState.Expanded);

            var other = new Window { Title = "Tray menu selftest" };
            try
            {
                other.Activate();
                var hwnd = global::WinRT.Interop.WindowNative.GetWindowHandle(other);
                if (await Harness.WaitForWithin(() => ForegroundWindow.Get() == hwnd, 5000))
                    H.Check("TrayMenu_Foreground_LosingItClosesMenu", await WaitUntilHidden() && !menu.IsOpen);
                else
                    H.Skip("TrayMenu_Foreground_LosingItClosesMenu", "the other window didn't become the foreground window");
            }
            finally
            {
                other.Close();
            }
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

        internal static void PressAltF4() => PostMessageW(Host.HwndForTests, WM_SYSCOMMAND, SC_CLOSE, 0);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PostMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            var menu = await Open(tray, MenuItem("First"));
            H.Check("TrayMenu_AltF4_Precondition", menu?.IsOpen == true);

            PressAltF4();
            H.Check("TrayMenu_AltF4_ClosesMenu", await WaitUntilHidden() && menu?.IsOpen == false);

            menu = await Open(tray, MenuItem("Second"));
            H.Check("TrayMenu_AltF4_CanShowAgain", menu?.IsOpen == true);
        }
    }

    internal class ReplacedOrFailedShow(Harness h) : TrayMenuFixture(h)
    {
        private static int s_cleanups;

        private sealed record ReplaceProps(ReactorTrayIcon Tray, Element Replacement);

        // Its cleanup hides the flyout, which must not reach the replacement.
        private sealed class ReplacesItselfWhenMounted : Component<ReplaceProps>
        {
            public override Element Render()
            {
                UseEffect(() =>
                {
                    Props.Tray.ShowFlyout(Props.Replacement);
                    return () =>
                    {
                        s_cleanups++;
                        Props.Tray.HideFlyout();
                    };
                }, Array.Empty<object>());
                return TextBlock("content");
            }
        }

        private static bool? s_mountedDuringTeardown;

        private sealed class SeesTeardown : Component
        {
            public override Element Render()
            {
                s_mountedDuringTeardown = TrayFlyoutHostWindow.IsTearingDown;
                return TextBlock("From the cleanup");
            }
        }

        private sealed record CleanupProps(Action Cleanup);

        private sealed class RunsWhenUnmounted : Component<CleanupProps>
        {
            public override Element Render()
            {
                UseEffect(() => () => Props.Cleanup(), Array.Empty<object>());
                return TextBlock("content");
            }
        }

        /// <summary>Shows content with that cleanup, then calls <paramref name="replace"/> and checks the result in the same turn.</summary>
        private async Task FromCleanup(string name, ReactorTrayIcon tray, Action cleanup, Action replace, Func<bool> expected)
        {
            tray.ShowFlyout(Component<RunsWhenUnmounted, CleanupProps>(new(cleanup)));
            if (!TrayFlyoutHostWindow.GetOrCreate().IsShowingForTests)
                H.Skip(name, "the flyout was dismissed before it could be replaced");
            else
            {
                replace();
                H.Check(name, expected());
            }
            tray.HideFlyout();
            await WaitUntilHidden();
        }

        protected override async Task RunAsync(ReactorTrayIcon tray)
        {
            s_cleanups = 0;
            tray.ShowFlyout(TextBlock("visible content being replaced"));
            tray.ShowFlyout(Component<ReplacesItselfWhenMounted, ReplaceProps>(new(tray, MenuItems(MenuItem("From the effect")))));
            var flyout = TrayFlyoutHostWindow.GetOrCreate();
            H.Check("TrayMenu_FromFirstEffect_ReplacesContent",
                await Harness.WaitForWithin(() => Host.MenuForTests is not null, 5000)
                && !flyout.IsShowingForTests && flyout.HostForTests is null && !flyout.WindowForTests.AppWindow.IsVisible);
            H.Check("TrayMenu_FromFirstEffect_RunsItsCleanup", s_cleanups == 1, $"cleanups={s_cleanups}");
            tray.HideFlyout();
            await WaitUntilHidden();

            tray.ShowFlyout(Component<ReplacesItselfWhenMounted, ReplaceProps>(new(tray, TextBlock("From the effect"))));
            H.Check("TrayMenu_FromFirstEffect_ContentReplacesContent", flyout.IsShowingForTests && flyout.HostForTests is not null);
            Exception? rejected = null;
            try { tray.ShowFlyout(MenuItems((FlyoutPlacementMode)99, MenuItem("Never opens"))); }
            catch (ArgumentOutOfRangeException ex) { rejected = ex; }
            H.Check("TrayMenu_FailedShow_KeepsTheOpenFlyout", rejected is not null && flyout.IsShowingForTests);
            bool failed = false;
            try { tray.ShowFlyout(new MenuFlyoutContentElement(null!)); }
            catch (Exception) { failed = true; }
            H.Check("TrayMenu_FailedMenu_KeepsTheOpenFlyout", failed && flyout.IsShowingForTests && flyout.HostForTests is not null);
            tray.HideFlyout();
            await WaitUntilHidden();

            await FromCleanup("TrayMenu_FromCleanup_AMenuThatFailsIsNotNewer", tray,
                () =>
                {
                    try { tray.ShowFlyout(new MenuFlyoutContentElement(null!)); }
                    catch (Exception) { }
                },
                () => tray.ShowFlyout(MenuItems(MenuItem("Valid"))),
                () => Host.MenuForTests is { Items: [WinUI.MenuFlyoutItem { Text: "Valid" }] });

            // A cleanup's HideFlyout is for its own flyout, unless the cleanup has shown another one.
            await FromCleanup("TrayMenu_FromCleanup_HidesTheMenuItShowed", tray,
                () => { tray.ShowFlyout(MenuItems(MenuItem("From the cleanup"))); tray.HideFlyout(); },
                () => tray.ShowFlyout(TextBlock("Replaced as well")),
                () => Host.MenuForTests is null && !flyout.IsShowingForTests);
            await FromCleanup("TrayMenu_FromCleanup_HidesTheContentItShowed", tray,
                () => { tray.ShowFlyout(TextBlock("From the cleanup")); tray.HideFlyout(); },
                () => tray.ShowFlyout(MenuItems(MenuItem("Replaced as well"))),
                () => Host.MenuForTests is null && !flyout.IsShowingForTests);
            tray.HideFlyout();
            await WaitUntilHidden();

            // What a cleanup shows is the newer request, whichever surface it replaces.
            await FromCleanup("TrayMenu_FromCleanup_MenuReplacesContent", tray,
                cleanup: () => tray.ShowFlyout(MenuItems(MenuItem("From the cleanup"))),
                replace: () => tray.ShowFlyout(TextBlock("superseded")),
                expected: () => Host.MenuForTests is { Items: [WinUI.MenuFlyoutItem { Text: "From the cleanup" }] }
                    && !flyout.IsShowingForTests && flyout.HostForTests is null);
            bool shown = false;
            await FromCleanup("TrayMenu_FromCleanup_ContentReplacesMenu", tray,
                cleanup: () => { if (!shown) { shown = true; tray.ShowFlyout(TextBlock("From the cleanup")); } },
                replace: () => tray.ShowFlyout(MenuItems(MenuItem("superseded"))),
                expected: () => Host.MenuForTests is null && flyout.IsShowingForTests);
            // Two hosts never share the window: the new content mounts after the old one is disposed.
            shown = false;
            s_mountedDuringTeardown = null;
            await FromCleanup("TrayMenu_FromCleanup_ContentWaitsForTeardown", tray,
                cleanup: () => { if (!shown) { shown = true; tray.ShowFlyout(Component<SeesTeardown>()); } },
                replace: () => tray.ShowFlyout(TextBlock("superseded")),
                expected: () => s_mountedDuringTeardown == false && flyout.IsShowingForTests);
            // What it hides is its own content.
            await FromCleanup("TrayMenu_FromCleanup_HideKeepsNewContent", tray,
                cleanup: tray.HideFlyout,
                replace: () => tray.ShowFlyout(TextBlock("new content")),
                expected: () => flyout.IsShowingForTests && flyout.HostForTests is not null);
            await FromCleanup("TrayMenu_FromCleanup_HideKeepsNewMenu", tray,
                cleanup: tray.HideFlyout,
                replace: () => tray.ShowFlyout(MenuItems(MenuItem("new menu"))),
                expected: () => Host.MenuForTests is { Items: [WinUI.MenuFlyoutItem { Text: "new menu" }] });

            // Rejected before it replaces anything, even while the open menu would delay the new one.
            var open = await Open(tray, MenuItem("Open"));
            Exception? thrown = null;
            try { tray.ShowFlyout(MenuItems((FlyoutPlacementMode)99, MenuItem("Never opens"))); }
            catch (ArgumentOutOfRangeException ex) { thrown = ex; }
            H.Check("TrayMenu_FailedShow_Throws", thrown is not null);
            H.Check("TrayMenu_FailedShow_KeepsTheOpenMenu", ReferenceEquals(Host.MenuForTests, open));
            var next = await Open(tray, MenuItem("Next"));
            H.Check("TrayMenu_FailedShow_CanShowAgain", next?.IsOpen == true);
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

            // The end state only: the content flyout also closes itself when the menu takes the foreground.
            var flyout = TrayFlyoutHostWindow.GetOrCreate();
            tray.ShowFlyout(ContentFlyout(TextBlock("unwrapped")));
            H.Check("TrayMenu_MenuReplacesContent_Precondition", flyout.IsShowingForTests);
            await Harness.Render(50);
            H.Check("TrayMenu_ContentFlyoutIsUnwrapped", HasText(flyout.WindowForTests.Content, "unwrapped"));
            if (!flyout.IsShowingForTests) tray.ShowFlyout(TextBlock("content"));
            tray.ShowFlyout(MenuItems(MenuItem("Menu")));
            H.Check("TrayMenu_MenuReplacesContent", !flyout.IsShowingForTests && flyout.HostForTests is null);
        }

        private static bool HasText(DependencyObject? root, string text)
        {
            if (root is null) return false;
            if (root is WinUI.TextBlock block && block.Text == text) return true;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                if (HasText(VisualTreeHelper.GetChild(root, i), text)) return true;
            return false;
        }
    }
}
