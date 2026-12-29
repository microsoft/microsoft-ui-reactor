using System.Runtime.InteropServices;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting.Shell;
using Windows.Graphics;
using Xunit;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Tests.Hosting;

/// <summary>Issue #1978 — the pure parts of the tray icon's native menu.</summary>
public class TrayMenuTests
{
    [Fact]
    public void Callbacks_Run_Only_When_The_Deferral_Releases_Them()
    {
        var log = new List<string>();
        var deferred = new List<Action>();
        var items = TrayMenuItems.DeferCallbacks(
        [
            MenuItem("Open", () => log.Add("open")),
            MenuSubItem("Settings",
                MenuSubItem("Nested",
                    ToggleMenuItem("Toggle", false, on => log.Add($"toggle {on}"))),
                RadioMenuItem("Radio", "group", false, () => log.Add("radio"))),
        ], deferred.Add);

        var settings = Assert.IsType<MenuFlyoutSubItemData>(items[1]);
        var nested = Assert.IsType<MenuFlyoutSubItemData>(settings.Items[0]);
        Assert.IsType<MenuFlyoutItemData>(items[0]).OnClick!();
        Assert.IsType<ToggleMenuFlyoutItemData>(nested.Items[0]).OnIsCheckedChanged!(true);
        Assert.IsType<RadioMenuFlyoutItemData>(settings.Items[1]).OnClick!();

        Assert.Empty(log);
        foreach (var callback in deferred) callback();
        Assert.Equal(["open", "toggle True", "radio"], log);
    }

    [Fact]
    public void Everything_But_The_Callbacks_Is_Preserved()
    {
        MenuFlyoutItemData open = MenuItem("Open", () => { }, "Save") with
        {
            IsEnabled = false,
            AccessKey = "O",
            Description = "Opens it",
        };
        ToggleMenuFlyoutItemData toggle = ToggleMenuItem("Toggle", true, _ => { }, "Pin");
        MenuFlyoutItemBase[] withoutCallbacks =
            [MenuItem("Plain"), ToggleMenuItem("Plain"), RadioMenuItem("Plain", "group"), MenuSeparator()];

        var items = TrayMenuItems.DeferCallbacks([open, toggle, .. withoutCallbacks], _ => { });

        Assert.Equal(open with { OnClick = null }, Assert.IsType<MenuFlyoutItemData>(items[0]) with { OnClick = null });
        Assert.Equal(toggle with { OnIsCheckedChanged = null },
            Assert.IsType<ToggleMenuFlyoutItemData>(items[1]) with { OnIsCheckedChanged = null });
        Assert.Equal(withoutCallbacks, items[2..]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Click_Position_Is_Known_Only_While_Its_Handler_Runs(bool throws)
    {
        TrayIconComInterop.POINT? seen = null;
        var entry = new TrayCallbackEntry();
        entry.OnRightClick = () =>
        {
            seen = entry.Anchor;
            if (throws) throw new InvalidOperationException("handler failed");
        };

        TrayNotificationRouter.DispatchGuarded(entry, TrayCallbackKind.RightClick,
            new TrayIconComInterop.POINT { x = -30, y = 40 });

        Assert.Equal(new TrayIconComInterop.POINT { x = -30, y = 40 }, seen);
        Assert.Null(entry.Anchor);
    }

    [Fact]
    public void A_Nested_Callback_Keeps_The_Position_Of_The_Enclosing_One()
    {
        TrayIconComInterop.POINT? inner = null, afterInner = null;
        bool dispatchingAfterInner = false, innerTouch = true, touchAfterInner = false;
        var entry = new TrayCallbackEntry();
        entry.OnClick = () => (inner, innerTouch) = (entry.Anchor, entry.IsTouch);
        entry.OnRightClick = () =>
        {
            TrayNotificationRouter.DispatchGuarded(entry, TrayCallbackKind.Click, new TrayIconComInterop.POINT { x = 1 });
            afterInner = entry.Anchor;
            dispatchingAfterInner = entry.IsDispatching;
            touchAfterInner = entry.IsTouch;
        };

        TrayNotificationRouter.DispatchGuarded(entry, TrayCallbackKind.RightClick, new TrayIconComInterop.POINT { x = 2 }, isTouch: true);

        Assert.Equal(new TrayIconComInterop.POINT { x = 1 }, inner);
        Assert.Equal(new TrayIconComInterop.POINT { x = 2 }, afterInner);
        Assert.True(dispatchingAfterInner);
        Assert.False(entry.IsDispatching);
        Assert.False(innerTouch);
        Assert.True(touchAfterInner);
        Assert.False(entry.IsTouch);
    }

    [Fact]
    public void Draining_Contacts_Leaves_The_Quit_Message()
    {
        bool found = false;
        int? contact = 0;
        MSG message = default;
        var thread = new Thread(() =>
        {
            PostQuitMessage(7);
            contact = TrayDigitizerInput.TakeWaiting(0);
            found = PeekMessageW(out message, 0, 0, 0, 1);
        });
        thread.Start();
        thread.Join();

        Assert.Null(contact);
        Assert.True(found);
        Assert.Equal((0x0012u, (nuint)7), (message.Id, message.WParam));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public nint Hwnd; public uint Id; public nuint WParam; public nint LParam; public int Time, X, Y; }

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out MSG message, nint hwnd, uint min, uint max, uint remove);

    [Theory]
    [InlineData(null, 1000, false)]
    [InlineData(1000, 1080, true)]
    [InlineData(1000, 990, true)]    // the next contact is already in
    [InlineData(1000, 5000, false)]  // the mouse, after touch
    [InlineData(int.MaxValue - 20, int.MinValue + 20, true)] // the clock wrapped around
    [InlineData(int.MinValue, 0, false)]
    public void A_Tray_Click_Is_Touch_Only_Right_After_A_Contact(int? contact, int callback, bool expected) =>
        Assert.Equal(expected, TrayDigitizerInput.Caused(contact, callback));

    [Theory]
    [InlineData(1010, 1050, 1010, 1050)] // on the icon
    [InlineData(1010, 900, 1010, 900)]   // in the overflow panel above its button
    [InlineData(0, 0, 1012, 1060)]       // nothing usable: the middle of the icon
    [InlineData(-900, 1050, 1012, 1060)]
    public void A_Context_Menu_Position_Counts_Only_Near_The_Icon(int x, int y, int expectedX, int expectedY)
    {
        var icon = new RectInt32(1000, 1040, 24, 40);

        var anchor = TrayPlacement.ContextMenuAnchor(new TrayIconComInterop.POINT { x = x, y = y }, icon);

        Assert.Equal(new TrayIconComInterop.POINT { x = expectedX, y = expectedY }, anchor);
        Assert.Null(TrayPlacement.ContextMenuAnchor(new TrayIconComInterop.POINT { x = x, y = y }, icon: null));
    }

    [Fact]
    public void An_Unset_Context_Menu_Position_Does_Not_Count_Near_The_Origin()
    {
        var anchor = TrayPlacement.ContextMenuAnchor(default, new RectInt32(-60, -40, 24, 40));

        Assert.Equal(new TrayIconComInterop.POINT { x = -48, y = -20 }, anchor);
    }

    [Theory]
    [InlineData(100, 200, 100, 200)]     // fits: opens at the cursor
    [InlineData(1910, 200, 1640, 200)]   // right edge
    [InlineData(100, 1070, 100, 680)]    // bottom edge, below the work area (over the taskbar)
    [InlineData(-50, -50, 0, 0)]         // above and left
    public void Placement_Stays_Inside_The_Work_Area(int x, int y, int expectedX, int expectedY)
    {
        var rect = TrayPlacement.ClampToWorkArea(
            new TrayIconComInterop.POINT { x = x, y = y }, 280, 360, new RectInt32(0, 0, 1920, 1040));

        Assert.Equal(new RectInt32(expectedX, expectedY, 280, 360), rect);
    }

    [Fact]
    public void Placement_Handles_Monitors_At_Negative_Coordinates_And_Oversized_Content()
    {
        var work = new RectInt32(-1920, -1080, 1920, 1040);

        Assert.Equal(new RectInt32(-280, -400, 280, 360), TrayPlacement.ClampToWorkArea(
            new TrayIconComInterop.POINT { x = -5, y = -45 }, 280, 360, work));
        Assert.Equal(new RectInt32(-1920, -1080, 4000, 4000), TrayPlacement.ClampToWorkArea(
            new TrayIconComInterop.POINT { x = -5, y = -45 }, 4000, 4000, work));
    }
}
