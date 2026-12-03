using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting.Shell;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>Spec 054 Phase 6 fixtures for the TaskbarItem facade.</summary>
internal static class Phase6WindowingFixtures
{
    private static void EnsureUIDispatcher()
    {
        if (ReactorApp.UIDispatcher is null)
            ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
        ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
    }

    private sealed class StubComponent : Component
    {
        public override Element Render() => TextBlock("ok");
    }

    private static async Task<ReactorWindow> OpenAndSettle(WindowSpec spec)
    {
        var win = ReactorApp.OpenWindow(spec, () => new StubComponent());
        await win.Host.WaitForIdleAsync();
        await Harness.Render(80);
        return win;
    }

    private static async Task CloseAndSettle(params ReactorWindow?[] windows)
    {
        foreach (var win in windows)
        {
            if (win is null) continue;
            try { win.Close(); } catch { }
        }
        await Task.Delay(100);
    }

    internal class TaskbarItemDescriptionRoundTrip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(new WindowSpec { Title = "Taskbar Description", Width = 220, Height = 160 });
            try
            {
                var item = win.TaskbarItem;
                item.Description = "tip";
                H.Check("TaskbarItem_Description_RoundTrip_Set", item.Description == "tip");

                item.Description = null;
                H.Check("TaskbarItem_Description_RoundTrip_ClearNull", item.Description is null);

                item.Description = string.Empty;
                H.Check("TaskbarItem_Description_RoundTrip_ClearEmpty", item.Description == string.Empty);
            }
            finally { await CloseAndSettle(win); }
        }
    }

    internal class TaskbarItemProgressRegression(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(new WindowSpec { Title = "Taskbar Progress Facade", Width = 220, Height = 160 });
            try
            {
                // Lazy allocation: an app that never touches the taskbar allocates nothing,
                // and reading TaskbarItem allocates none of the features on it.
                H.Check("TaskbarItem_Lazy_NotAllocatedOnOpen", WindowTaskbarItem(win) is null);

                var item = win.TaskbarItem;
                H.Check("TaskbarItem_SameInstance", ReferenceEquals(item, win.TaskbarItem));
                H.Check("TaskbarItem_Lazy_ProgressNotAllocated", ItemProgress(item) is null);
                H.Check("TaskbarItem_Lazy_OverlayNotAllocated", ItemOverlay(item) is null);
                H.Check("TaskbarItem_Lazy_ToolbarNotAllocated", ItemToolbar(item) is null);

                H.Check("TaskbarItem_Progress_SameInstance", ReferenceEquals(item.Progress, item.Progress));
                H.Check("TaskbarItem_Overlay_SameInstance", ReferenceEquals(item.Overlay, item.Overlay));

                var progress = item.Progress;
                progress.State = TaskbarProgressState.Indeterminate;
                H.Check("TaskbarItem_Progress_StateIndeterminate", progress.State == TaskbarProgressState.Indeterminate);

                progress.Value = 0.42;
                H.Check("TaskbarItem_Progress_ValueRoundTrip", Math.Abs(progress.Value - 0.42) < 0.0001);

                progress.State = TaskbarProgressState.Paused;
                H.Check("TaskbarItem_Progress_StatePaused", progress.State == TaskbarProgressState.Paused);

                progress.Clear();
                H.Check("TaskbarItem_Progress_ClearedState", progress.State == TaskbarProgressState.None);
                H.Check("TaskbarItem_Progress_ClearedValue", Math.Abs(progress.Value) < 1e-9);
            }
            finally { await CloseAndSettle(win); }
        }
    }

    /// <summary>
    /// Thumbnail-toolbar clicks arrive at the owning window as <c>WM_COMMAND</c> and must
    /// reach the button set through <see cref="TaskbarItem"/>. After the window is
    /// disposed, the toolbar rejects new buttons, clearing stays a no-op and a late
    /// <c>WM_COMMAND</c> can't reach the released handlers.
    /// </summary>
    internal class TaskbarItemThumbnailToolbarLifetime(Harness h) : SelfTestFixtureBase(h)
    {
        private const uint WM_COMMAND = 0x0111;

        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(new WindowSpec { Title = "Taskbar Thumbnail Toolbar", Width = 220, Height = 160 });
            var item = win.TaskbarItem;
            var hwnd = win.Hwnd;
            int aClicks = 0, bClicks = 0;
            bool accepted = false;
            try
            {
                var btnA = new ThumbnailToolbarButton("a", WindowIcon.FromPath("nonexistent.ico"), "A", () => aClicks++);
                var btnB = new ThumbnailToolbarButton("b", WindowIcon.FromPath("nonexistent.ico"), "B", () => bClicks++);
                item.SetThumbnailToolbar(new[] { btnA, btnB });

                // The click map is only populated once the shell accepted the buttons, so
                // the routing checks are meaningful only when ThumbBarAddButtons succeeded.
                var state = ItemToolbar(item);
                accepted = state is not null && ToolbarInitialized(state);
                Console.WriteLine($"# TaskbarItem thumbnail toolbar accepted by shell: {accepted}");
                if (accepted)
                {
                    _ = SendMessageW(hwnd, WM_COMMAND, 1, 0);
                    H.Check("TaskbarItem_ThumbnailClick_RoutesToSlot", aClicks == 0 && bClicks == 1, $"a={aClicks} b={bClicks}");

                    _ = SendMessageW(hwnd, WM_COMMAND, 5, 0);
                    H.Check("TaskbarItem_ThumbnailClick_UnusedSlotIgnored", aClicks == 0 && bClicks == 1, $"a={aClicks} b={bClicks}");

                    item.ClearThumbnailToolbar();
                    _ = SendMessageW(hwnd, WM_COMMAND, 0, 0);
                    H.Check("TaskbarItem_ThumbnailClick_ClearedNotRouted", aClicks == 0, $"a={aClicks}");

                    item.SetThumbnailToolbar(new[] { btnA });
                    _ = SendMessageW(hwnd, WM_COMMAND, 0, 0);
                    H.Check("TaskbarItem_ThumbnailClick_AfterReplace", aClicks == 1, $"a={aClicks}");
                }
            }
            finally { await CloseAndSettle(win); }

            H.Check("TaskbarItem_WindowDisposed", WindowDisposed(win));

            bool threw = false;
            try { item.SetThumbnailToolbar(Array.Empty<ThumbnailToolbarButton>()); }
            catch (ObjectDisposedException) { threw = true; }
            H.Check("TaskbarItem_SetThumbnailToolbar_AfterDispose_Throws", threw);

            bool clearThrew = false;
            try { item.ClearThumbnailToolbar(); }
            catch (Exception) { clearThrew = true; }
            H.Check("TaskbarItem_ClearThumbnailToolbar_AfterDispose_NoOp", !clearThrew);

            if (accepted)
            {
                // The last accepted set held one button. Dispose must drop it so a late
                // WM_COMMAND can't reach a released handler.
                H.Check("TaskbarItem_ThumbnailToolbar_ReleasedOnDispose", !item.TryDispatchThumbnailClick(0) && aClicks == 1, $"a={aClicks}");
            }

            // Writes after dispose keep managed state and skip the shell.
            var progress = item.Progress;
            progress.Value = 0.5;
            H.Check("TaskbarItem_Progress_AfterDispose_KeepsState", progress.State == TaskbarProgressState.Normal && Math.Abs(progress.Value - 0.5) < 1e-9);
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_taskbarItem")]
    private static extern ref TaskbarItem? WindowTaskbarItem(ReactorWindow window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_disposed")]
    private static extern ref bool WindowDisposed(ReactorWindow window);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_progress")]
    private static extern ref TaskbarProgress? ItemProgress(TaskbarItem item);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_overlay")]
    private static extern ref TaskbarOverlay? ItemOverlay(TaskbarItem item);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_thumbnailToolbar")]
    private static extern ref ThumbnailToolbarState? ItemToolbar(TaskbarItem item);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_initialized")]
    private static extern ref bool ToolbarInitialized(ThumbnailToolbarState state);

    [DllImport("user32.dll")]
    private static extern nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);
}
