using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting.Shell;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>Spec 054 Phase 6 fixtures for the TaskbarItem facade.</summary>
internal static partial class Phase6WindowingFixtures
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
                H.Check("TaskbarItem_Lazy_NotAllocatedOnOpen", win.TaskbarItemIfCreated is null);

                var item = win.TaskbarItem;
                H.Check("TaskbarItem_SameInstance", ReferenceEquals(item, win.TaskbarItem));
                H.Check("TaskbarItem_Lazy_ProgressNotAllocated", item.ProgressIfCreated is null);
                H.Check("TaskbarItem_Lazy_OverlayNotAllocated", item.OverlayIfCreated is null);
                H.Check("TaskbarItem_Lazy_ToolbarNotAllocated", item.ThumbnailToolbarIfCreated is null);

                var firstProgress = item.Progress;
                H.Check("TaskbarItem_Progress_SameInstance", ReferenceEquals(firstProgress, item.Progress));
                var firstOverlay = item.Overlay;
                H.Check("TaskbarItem_Overlay_SameInstance", ReferenceEquals(firstOverlay, item.Overlay));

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
            try
            {
                var btnA = new ThumbnailToolbarButton("a", WindowIcon.FromPath("nonexistent.ico"), "A", () => aClicks++);
                var btnB = new ThumbnailToolbarButton("b", WindowIcon.FromPath("nonexistent.ico"), "B", () => bClicks++);

                // The guards moved here from ReactorWindow along with the implementation.
                var offThreadSet = await Task.Run(() => Throws<InvalidOperationException>(() => item.SetThumbnailToolbar(new[] { btnA })));
                H.Check("TaskbarItem_SetThumbnailToolbar_OffThread_Throws", offThreadSet);
                var offThreadClear = await Task.Run(() => Throws<InvalidOperationException>(item.ClearThumbnailToolbar));
                H.Check("TaskbarItem_ClearThumbnailToolbar_OffThread_Throws", offThreadClear);

                item.SetThumbnailToolbar(new[] { btnA, btnB });
                var state = item.ThumbnailToolbarIfCreated;
                H.Check("TaskbarItem_ThumbnailToolbar_Allocated", state is not null);
                if (state is null) return;

                // The shell fills the click map only once it accepts the buttons. When it
                // doesn't (no taskbar button on this desktop), seed the map so the window's
                // WM_COMMAND routing is still checked; the shell-dependent legs are skipped.
                bool accepted = state.IsInitialized;
                if (!accepted)
                    state.SeedSlotsForTest(new[] { btnA, btnB });

                _ = SendMessageW(hwnd, WM_COMMAND, 1, 0);
                H.Check("TaskbarItem_ThumbnailClick_RoutesToSlot", aClicks == 0 && bClicks == 1, $"a={aClicks} b={bClicks} shell={accepted}");

                _ = SendMessageW(hwnd, WM_COMMAND, 5, 0);
                H.Check("TaskbarItem_ThumbnailClick_UnusedSlotIgnored", aClicks == 0 && bClicks == 1, $"a={aClicks} b={bClicks} shell={accepted}");

                if (accepted)
                {
                    item.ClearThumbnailToolbar();
                    _ = SendMessageW(hwnd, WM_COMMAND, 0, 0);
                    H.Check("TaskbarItem_ThumbnailClick_ClearedNotRouted", aClicks == 0, $"a={aClicks}");

                    item.SetThumbnailToolbar(new[] { btnA });
                    _ = SendMessageW(hwnd, WM_COMMAND, 0, 0);
                    H.Check("TaskbarItem_ThumbnailClick_AfterReplace", aClicks == 1, $"a={aClicks}");
                }
                else
                {
                    const string reason = "shell rejected ThumbBarAddButtons (no taskbar button on this desktop)";
                    H.Skip("TaskbarItem_ThumbnailClick_ClearedNotRouted", reason);
                    H.Skip("TaskbarItem_ThumbnailClick_AfterReplace", reason);
                }
            }
            finally { await CloseAndSettle(win); }

            H.Check("TaskbarItem_WindowDisposed", win.IsClosingOrDisposed);

            // Dispose must drop the click map so a late WM_COMMAND can't reach a released handler.
            int aBefore = aClicks, bBefore = bClicks;
            bool dispatched0 = item.TryDispatchThumbnailClick(0);
            bool dispatched1 = item.TryDispatchThumbnailClick(1);
            bool dispatched = dispatched0 || dispatched1;
            H.Check("TaskbarItem_ThumbnailToolbar_ReleasedOnDispose", !dispatched && aClicks == aBefore && bClicks == bBefore,
                $"dispatched={dispatched} a={aClicks} b={bClicks}");

            H.Check("TaskbarItem_SetThumbnailToolbar_AfterDispose_Throws",
                Throws<ObjectDisposedException>(() => item.SetThumbnailToolbar(Array.Empty<ThumbnailToolbarButton>())));
            H.Check("TaskbarItem_ClearThumbnailToolbar_AfterDispose_NoOp", !Throws<Exception>(item.ClearThumbnailToolbar));

            // Writes after dispose don't throw and keep the managed state.
            var progress = item.Progress;
            progress.Value = 0.5;
            H.Check("TaskbarItem_Progress_AfterDispose_KeepsState", progress.State == TaskbarProgressState.Normal && Math.Abs(progress.Value - 0.5) < 1e-9);
        }

        private static bool Throws<T>(Action action) where T : Exception
        {
            try { action(); return false; }
            catch (T) { return true; }
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nuint wParam, nint lParam);
}