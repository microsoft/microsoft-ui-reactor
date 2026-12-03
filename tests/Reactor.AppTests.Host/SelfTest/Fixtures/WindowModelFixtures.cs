using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

/// <summary>
/// Selftest coverage for the spec-036 window model — lifecycle events,
/// the new hooks, multi-window topology, taskbar progress / overlay /
/// thumbnail-toolbar shell COM, persistence-scope isolation, and tray
/// icon registration. Each fixture spawns a secondary
/// <see cref="ReactorWindow"/> via <see cref="ReactorApp.OpenWindow"/> so
/// the live UI-thread surface is exercised; cleanup closes every window
/// and unregisters every tray icon so the next fixture starts clean.
/// </summary>
internal static partial class WindowModelFixtures
{
    /// <summary>
    /// Capture the UI dispatcher on the harness window once. The selftest
    /// runner constructs its `Window` directly (not via
    /// <see cref="ReactorApp.Run"/>), so <see cref="ReactorApp.UIDispatcher"/>
    /// would otherwise stay null and the public mutators would silently
    /// skip the threading invariant.
    /// </summary>
    private static void EnsureUIDispatcher()
    {
        if (ReactorApp.UIDispatcher is null)
            ReactorApp.UIDispatcher = DispatcherQueue.GetForCurrentThread();
        // The selftest harness owns the long-lived host window directly (not
        // through ReactorApp.OpenWindow), so any secondary ReactorWindow we
        // open here would land in the registry as the *only* known window —
        // closing it under the default `OnPrimaryWindowClosed` policy would
        // call `Application.Exit` and kill the harness mid-fixture. Pin to
        // `Explicit` so window close is purely a registry event.
        ReactorApp.ShutdownPolicy = ShutdownPolicy.Explicit;
    }

    private static async Task<ReactorWindow> OpenAndSettle(WindowSpec spec, Func<Component> root)
    {
        var win = ReactorApp.OpenWindow(spec, root);
        await win.Host.WaitForIdleAsync();
        return win;
    }

    private static async Task CloseAndSettle(ReactorWindow win)
    {
        try { win.Close(); } catch { }
        // Allow the close cascade to finish.
        await Task.Delay(50);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Lifecycle events — Activated / Deactivated / Closed fire correctly
    // ════════════════════════════════════════════════════════════════════

    private sealed class StubComponent : Component
    {
        public override Element Render() => TextBlock("ok");
    }

    internal class WindowLifecycleEvents(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            int activated = 0, closed = 0;
            var win = await OpenAndSettle(
                new WindowSpec { Title = "Lifecycle Test", Width = 320, Height = 240 },
                () => new StubComponent());
            try
            {
                win.Activated += (_, _) => activated++;
                win.Closed += (_, _) => closed++;

                // Re-activate to fire the event at least once.
                win.Activate();
                await Harness.Render();
                H.Check("Window_Spec_Title_Set", win.Spec.Title == "Lifecycle Test");
                H.Check("Window_Id_Allocated", !string.IsNullOrEmpty(win.Id) && win.Id.StartsWith("win-"));
                H.Check("Window_PrimaryWindow_NotNull", ReactorApp.PrimaryWindow is not null);
                H.Check("Window_Windows_Snapshot_Contains", ReactorApp.Windows.Contains(win));
            }
            finally
            {
                await CloseAndSettle(win);
            }

            H.Check("Window_Closed_Event_Fired", closed >= 1);
            H.Check("Window_Removed_From_Snapshot", !ReactorApp.Windows.Contains(win));
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Window icon — issue #1143
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Verifies that a declared <see cref="WindowSpec.Icon"/> reaches the live window's
    /// Win32 <c>HICON</c> — the handle the caption and Alt-Tab read. (In an unpackaged
    /// process, which this host is, the taskbar button and Task Manager read it too; in a
    /// packaged app those two come from package identity instead, which is why this
    /// fixture cannot speak for them.)
    /// </summary>
    /// <remarks>
    /// <para>The oracle is differential rather than a bare non-null check. This host ships
    /// no <c>&lt;ApplicationIcon&gt;</c> and no <c>Assets\AppIcon.ico</c>, so a window with
    /// no declared icon has nothing to fall back to and reports <c>HICON == 0</c>. That
    /// zero is the control: it proves the probe can observe the broken state, so the
    /// non-zero readings are measurements rather than tautologies.</para>
    /// <para>The convention-fallback checks create <c>Assets\AppIcon.ico</c> at runtime and
    /// delete it afterwards, so they differ from the control by exactly one variable. The
    /// asset is created rather than shipped precisely so the control stays zero;
    /// <c>WindowIcon_Convention_Asset_Absent_Precondition</c> fails loudly if a future
    /// change ships one and silently makes the control vacuous.</para>
    /// </remarks>
    internal partial class WindowIconApplied(Harness h) : SelfTestFixtureBase(h)
    {
        private const uint WM_GETICON = 0x007F;
        private const int ICON_BIG = 1;

        // Source-generated interop rather than [DllImport]: no managed API exposes a
        // window's HICON, so the native probe is required, but the generated stub keeps
        // the boundary analyzable and blittable.
        [global::System.Runtime.InteropServices.LibraryImport("user32.dll")]
        private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

        [global::System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static nint IconOf(ReactorWindow win) => SendMessageW(win.Hwnd, WM_GETICON, ICON_BIG, 0);

        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // Control — no declared icon, and nothing for the fallback to find.
            var bare = await OpenAndSettle(
                new WindowSpec { Title = "Icon Control", Width = 200, Height = 160 },
                () => new StubComponent());
            nint bareIcon;
            try { bareIcon = IconOf(bare); }
            finally { await CloseAndSettle(bare); }

            H.Check("WindowIcon_Control_NoIcon_IsZero", bareIcon == 0);

            // FromPath — the ordinary unpackaged spelling.
            var byPath = await OpenAndSettle(
                new WindowSpec
                {
                    Title = "Icon FromPath",
                    Width = 200,
                    Height = 160,
                    Icon = WindowIcon.FromPath("Assets/SelfTestWindowIcon.ico"),
                },
                () => new StubComponent());
            try
            {
                H.Check("WindowIcon_FromPath_Sets_HICON", IconOf(byPath) != 0);

                // Removing an explicit icon must not strand its native handle. This host has
                // no fallback source, so a successful clear is observable as zero.
                byPath.Update(byPath.Spec with { Icon = null });
                H.Check("WindowIcon_Removing_Explicit_Icon_Clears_HICON", IconOf(byPath) == 0);
            }
            finally { await CloseAndSettle(byPath); }

            // An icon the app set imperatively (the pre-#1143 `configure:` pattern, and
            // anything else calling AppWindow.SetIcon directly) must survive an unrelated
            // chrome update. Reactor only takes down icons it applied itself, so a window
            // that never had a declared icon must not be cleared out from under the app.
            var imperative = await OpenAndSettle(
                new WindowSpec { Title = "Icon Imperative", Width = 200, Height = 160 },
                () => new StubComponent());
            try
            {
                // Same starting point as the zero control, so the reading below can only
                // come from the SetIcon call.
                H.Check("WindowIcon_Imperative_Starts_Zero", IconOf(imperative) == 0);

                var wid = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(imperative.Hwnd);
                Microsoft.UI.Windowing.AppWindow.GetFromWindowId(wid).SetIcon(
                    global::System.IO.Path.Join(
                        AppContext.BaseDirectory, "Assets", "SelfTestWindowIcon.ico"));
                H.Check("WindowIcon_Imperative_Set_HICON", IconOf(imperative) != 0);

                // Touch an unrelated field. Icon is still null in the spec, and no
                // fallback source exists, so the pre-fix code cleared the icon here.
                imperative.Update(imperative.Spec with { Title = "Icon Imperative (updated)" });
                H.Check("WindowIcon_Imperative_Survives_Unrelated_Update", IconOf(imperative) != 0);
            }
            finally { await CloseAndSettle(imperative); }

            // FromResource — the packaged spelling. The platform resolves the ms-appx URI
            // itself, including MRT qualifiers; Reactor passes it through untouched.
            var byResource = await OpenAndSettle(
                new WindowSpec
                {
                    Title = "Icon FromResource",
                    Width = 200,
                    Height = 160,
                    Icon = WindowIcon.FromResource("ms-appx:///Assets/SelfTestWindowIcon.ico"),
                },
                () => new StubComponent());
            nint resourceIcon;
            try { resourceIcon = IconOf(byResource); }
            finally { await CloseAndSettle(byResource); }

            H.Check("WindowIcon_FromResource_Sets_HICON", resourceIcon != 0);

            // ── Convention fallback ─────────────────────────────────────────
            // Everything above ran with no Assets\AppIcon.ico present, so the two
            // checks below differ from the zero control by exactly one variable: the
            // existence of that file. Creating it at runtime (rather than shipping it)
            // is what keeps the control genuinely zero.
            var conventionPath = global::System.IO.Path.Join(
                AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            var sourcePath = global::System.IO.Path.Join(
                AppContext.BaseDirectory, "Assets", "SelfTestWindowIcon.ico");

            if (global::System.IO.File.Exists(conventionPath))
            {
                // The zero control above would have been vacuous. Fail loudly.
                H.Check("WindowIcon_Convention_Asset_Absent_Precondition", false);
                return;
            }

            try
            {
                global::System.IO.File.Copy(sourcePath, conventionPath);

                // No declared icon at all — this is the exact spec that produced 0 above.
                // A non-zero reading now can only come from LoadConventionAssetIcon.
                var conventionWin = await OpenAndSettle(
                    new WindowSpec { Title = "Icon Convention", Width = 200, Height = 160 },
                    () => new StubComponent());
                nint conventionIcon;
                nint afterImperativeOverride;
                try
                {
                    conventionIcon = IconOf(conventionWin);

                    // With the fallback already applied, an app that then sets its own
                    // icon imperatively must keep it: a later chrome update must not
                    // re-apply the cached fallback handle over the top.
                    var cwid = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(conventionWin.Hwnd);
                    Microsoft.UI.Windowing.AppWindow.GetFromWindowId(cwid).SetIcon(sourcePath);
                    var overridden = IconOf(conventionWin);

                    conventionWin.Update(conventionWin.Spec with { Title = "Icon Convention (updated)" });
                    afterImperativeOverride = IconOf(conventionWin);

                    // Compare against the imperative icon, not against zero: both the
                    // healthy and broken states are non-zero here, so only the identity
                    // of the handle distinguishes them.
                    H.Check("WindowIcon_Imperative_Override_Survives_Update",
                        overridden != 0 && afterImperativeOverride == overridden);
                }
                finally { await CloseAndSettle(conventionWin); }

                H.Check("WindowIcon_ConventionAsset_Sets_HICON", conventionIcon != 0);

                // Removing a declared icon must hand the window back to the fallback,
                // not strand the declared one. The sequence matters: the fallback has
                // to run *first* (no declared icon at mount) for it to cache a handle,
                // and it is that cached handle going stale under a later declared icon
                // that the bug turns on. Opening straight onto a declared icon never
                // populates the cache and so cannot reach this.
                //
                // Note the oracle: with the convention asset present, both the healthy
                // and the broken outcome are non-zero, so `!= 0` alone would be a
                // tautology — only the identity of the handle separates "fallback
                // re-applied" from "declared icon never taken down".
                var reverting = await OpenAndSettle(
                    new WindowSpec { Title = "Icon Revert", Width = 200, Height = 160 },
                    () => new StubComponent());
                try
                {
                    var fallbackIcon = IconOf(reverting);

                    reverting.Update(reverting.Spec with
                    {
                        Icon = WindowIcon.FromPath("Assets/SelfTestWindowIcon.ico"),
                    });
                    var declaredIcon = IconOf(reverting);

                    reverting.Update(reverting.Spec with { Icon = null });
                    var revertedIcon = IconOf(reverting);

                    // The declared icon must actually have displaced the fallback, or
                    // the removal below proves nothing.
                    H.Check("WindowIcon_Declared_Displaces_Fallback",
                        fallbackIcon != 0 && declaredIcon != 0 && declaredIcon != fallbackIcon);

                    H.Check("WindowIcon_Removing_Declared_Reverts_To_Fallback",
                        revertedIcon != 0 && revertedIcon != declaredIcon);
                }
                finally { await CloseAndSettle(reverting); }

                // A declared icon that does not exist must not leave the window worse off
                // than declaring nothing: Apply reports failure and the fallback runs.
                // With the convention asset present this is now a real assertion — it
                // fails if ReactorWindow stops calling TryApplyExeIconFallback after a
                // failed Apply.
                var missing = await OpenAndSettle(
                    new WindowSpec
                    {
                        Title = "Icon Missing",
                        Width = 200,
                        Height = 160,
                        Icon = WindowIcon.FromPath("Assets/DoesNotExist.ico"),
                    },
                    () => new StubComponent());
                nint missingIcon;
                try { missingIcon = IconOf(missing); }
                finally { await CloseAndSettle(missing); }

                H.Check("WindowIcon_MissingDeclared_Falls_Back_To_Convention", missingIcon != 0);

                // Same, for the resource spelling: a declared icon whose URI names no
                // asset must not leave the window worse off than declaring nothing.
                //
                // Be clear about what this does and does not prove. It reddens if
                // ReactorWindow stops running the fallback after a failed resource
                // Apply. It does *not* discriminate the "unmappable URI must report
                // failure" fix: measured by mutation, it passes with and without it,
                // because in this unpackaged host SetIcon rejects the bad URI anyway
                // and Apply returns false by the other route. The behaviour that fix
                // targets — SetIcon *succeeding* on a URI while applying a default
                // icon — only exists in a packaged process, which no tier here can
                // reach (see #1148).
                var missingResource = await OpenAndSettle(
                    new WindowSpec
                    {
                        Title = "Icon Missing Resource",
                        Width = 200,
                        Height = 160,
                        Icon = WindowIcon.FromResource("ms-appx:///Assets/DoesNotExist.ico"),
                    },
                    () => new StubComponent());
                nint missingResourceIcon;
                try { missingResourceIcon = IconOf(missingResource); }
                finally { await CloseAndSettle(missingResource); }

                H.Check("WindowIcon_MissingResource_Falls_Back_To_Convention", missingResourceIcon != 0);
            }
            finally
            {
                try { global::System.IO.File.Delete(conventionPath); }
                catch (global::System.Exception ex) when (ex is global::System.IO.IOException
                                                             or global::System.UnauthorizedAccessException)
                {
                    // Leaving the asset behind only affects a subsequent run in the same
                    // output directory, where the precondition check reports it. Logged
                    // rather than swallowed so that run's failure is explicable.
                    global::System.Diagnostics.Debug.WriteLine(
                        $"[selftest] could not delete '{conventionPath}': {ex.Message}");
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Closing event cancels the close (event subscriber path)
    //
    //  Note: the UseClosingGuard *hook* path resolves the owning window
    //  via ReactorApp.ActiveHostInternal in Phase 3 — fine for the legacy
    //  single-window app, but in this selftest the harness owns a separate
    //  raw-Window-backed host so a hook-resolved window would point at the
    //  wrong place. The Phase-9 multi-window selftest pass needs to refactor
    //  the hook resolution onto the per-host owning-window before the hook
    //  shape can be exercised live. The unit tests already cover the hook
    //  fallback semantics, so here we exercise the equivalent event path —
    //  which already uses the correct per-window state machine.
    // ════════════════════════════════════════════════════════════════════

    internal class WindowClosingEventCancels(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(
                new WindowSpec { Title = "Close Event Test", Width = 200, Height = 200 },
                () => new StubComponent());

            // Closing-event subscriber wires up the same way as a hook
            // would. We don't assert the event fires on a programmatic
            // Close() — WinUI's AppWindow.Closing isn't guaranteed to fire
            // on programmatic close paths (only on user-initiated close
            // chrome / Alt+F4). The unit-level WindowHookFallbackTests +
            // ReactorWindow.OnAppWindowClosing logic both prove the
            // cancellation flow under direct event invocation; this
            // fixture just verifies the surface is wired and Close()
            // itself completes.
            int closingCalls = 0;
            EventHandler<WindowClosingEventArgs> handler = (_, args) => closingCalls++;
            win.Closing += handler;
            H.Check("Closing_Subscribe_NoThrow", true);

            win.Closing -= handler;
            H.Check("Closing_Unsubscribe_NoThrow", true);

            win.Close();
            await Task.Delay(80);
            H.Check("Programmatic_Close_Removes_Window",
                !ReactorApp.Windows.Contains(win));
            // closingCalls is informational — we don't assert on it because
            // the platform may bypass AppWindow.Closing on programmatic
            // close. Document the count for future investigation.
            Console.WriteLine($"# Closing event count on programmatic Close(): {closingCalls}");
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  TaskbarProgress lazy-init + state round-trip on a real HWND
    // ════════════════════════════════════════════════════════════════════

    internal class TaskbarProgressLiveCom(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(
                new WindowSpec { Title = "Progress Test", Width = 200, Height = 200 },
                () => new StubComponent());
            try
            {
                var progress = win.TaskbarItem.Progress;
                progress.State = TaskbarProgressState.Indeterminate;
                H.Check("Progress_State_Indeterminate", progress.State == TaskbarProgressState.Indeterminate);

                progress.Value = 0.42;
                H.Check("Progress_Value_Roundtrip", Math.Abs(progress.Value - 0.42) < 0.0001);

                progress.State = TaskbarProgressState.Paused;
                H.Check("Progress_State_Paused", progress.State == TaskbarProgressState.Paused);

                progress.Clear();
                H.Check("Progress_Cleared_State", progress.State == TaskbarProgressState.None);
                H.Check("Progress_Cleared_Value", progress.Value == 0);
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Thumbnail toolbar — add then clear without crashing on a real HWND
    // ════════════════════════════════════════════════════════════════════

    internal class ThumbnailToolbarLiveCom(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var win = await OpenAndSettle(
                new WindowSpec { Title = "Thumb Test", Width = 200, Height = 200 },
                () => new StubComponent());
            try
            {
                int aClicks = 0;
                var btnA = new ThumbnailToolbarButton(
                    Id: "a",
                    Icon: WindowIcon.FromPath("nonexistent.ico"),
                    Tooltip: "Action A",
                    OnClick: () => aClicks++);
                var btnB = new ThumbnailToolbarButton(
                    Id: "b",
                    Icon: WindowIcon.FromPath("nonexistent.ico"),
                    Tooltip: "Action B",
                    OnClick: () => { });

                win.TaskbarItem.SetThumbnailToolbar(new[] { btnA, btnB });
                await Task.Delay(20);
                H.Check("ThumbnailToolbar_Add_NoThrow", true);

                // Update path: replace with one button, then clear.
                win.TaskbarItem.SetThumbnailToolbar(new[] { btnA });
                await Task.Delay(20);
                H.Check("ThumbnailToolbar_Update_NoThrow", true);

                win.TaskbarItem.ClearThumbnailToolbar();
                H.Check("ThumbnailToolbar_Clear_NoThrow", true);

                // Validation invariants — > 7 buttons rejected, duplicate id rejected.
                bool tooMany = false;
                try
                {
                    win.TaskbarItem.SetThumbnailToolbar(Enumerable.Range(0, 8)
                        .Select(i => new ThumbnailToolbarButton(
                            Id: $"x{i}",
                            Icon: WindowIcon.FromPath("x.ico"),
                            Tooltip: "x",
                            OnClick: () => { }))
                        .ToArray());
                }
                catch (ArgumentException) { tooMany = true; }
                H.Check("ThumbnailToolbar_Rejects_GT7", tooMany);

                bool duplicate = false;
                try
                {
                    win.TaskbarItem.SetThumbnailToolbar(new[] { btnA, btnA });
                }
                catch (ArgumentException) { duplicate = true; }
                H.Check("ThumbnailToolbar_Rejects_Duplicate_Id", duplicate);
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Per-window persistence scope isolation
    // ════════════════════════════════════════════════════════════════════

    private sealed class CounterComponent : Component
    {
        public override Element Render()
        {
            // UsePersisted bound to PersistedScope.Window — independent
            // values across the two windows.
            var (count, setCount) = UsePersisted("counter", 0, PersistedScope.Window);
            return VStack(
                TextBlock($"Count: {count}"),
                Button("Inc", () => setCount(count + 1)));
        }
    }

    internal class WindowPersistedScopeIsolated(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            var winA = await OpenAndSettle(
                new WindowSpec { Title = "Counter A", Width = 200, Height = 200 },
                () => new CounterComponent());
            var winB = await OpenAndSettle(
                new WindowSpec { Title = "Counter B", Width = 200, Height = 200 },
                () => new CounterComponent());

            try
            {
                H.Check("Two_Windows_Open", ReactorApp.Windows.Count >= 2);
                H.Check("Distinct_PersistedScope_Instances",
                    !ReferenceEquals(winA.PersistedScope, winB.PersistedScope));
                H.Check("Distinct_Window_Ids", winA.Id != winB.Id);
            }
            finally
            {
                await CloseAndSettle(winA);
                await CloseAndSettle(winB);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Tray icon — NIM_ADD then NIM_DELETE on a real Shell_NotifyIcon path
    // ════════════════════════════════════════════════════════════════════

    internal class TrayIconRoundTrip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            ReactorTrayIcon? icon = null;
            try
            {
                // Use a path that won't load — LoadImageW fails gracefully and the
                // shell registration still succeeds with a null HICON.
                var spec = new TrayIconSpec(
                    Icon: WindowIcon.FromPath("definitely-not-a-real-icon.ico"),
                    Tooltip: "Reactor Selftest",
                    Key: WindowKey.Of("selftest-tray"));
                icon = ReactorApp.OpenTrayIcon(spec);
                await Task.Delay(50);

                H.Check("TrayIcon_Registered", ReactorApp.TrayIcons.Contains(icon));
                H.Check("TrayIcon_FindByKey", ReactorApp.FindTrayIcon(WindowKey.Of("selftest-tray")) == icon);
                H.Check("TrayIcon_Spec_Tooltip_Set", icon.Tooltip == "Reactor Selftest");

                // Mutating Tooltip flows through NIM_MODIFY without throwing.
                icon.Tooltip = "Updated Tooltip";
                H.Check("TrayIcon_Update_Tooltip", icon.Tooltip == "Updated Tooltip");

                // Hide / show via IsVisible flag.
                icon.IsVisible = false;
                H.Check("TrayIcon_IsVisible_False", icon.IsVisible == false);
                icon.IsVisible = true;
                H.Check("TrayIcon_IsVisible_True", icon.IsVisible == true);
            }
            finally
            {
                if (icon is not null)
                {
                    icon.Close();
                    await Task.Delay(50);
                    H.Check("TrayIcon_Closed_Removed", !ReactorApp.TrayIcons.Contains(icon));
                }
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Tray icon — a binary source really reaches the shell as an HICON
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Issue #1185 — a <c>WindowIcon.FromRgba</c> / <c>FromBytes</c> tray icon is loaded
    /// rather than skipped.
    /// </summary>
    /// <remarks>
    /// The headless tier already proves that the assembled bytes turn into a real
    /// <c>HICON</c>. What it cannot reach is the wiring: whether
    /// <c>ReactorTrayIcon.LoadHIcon</c> routes the new kind to that path at all, and
    /// whether the handle survives the <c>Shell_NotifyIcon</c> round-trip. So this fixture
    /// asserts on the handle the tray is actually holding.
    /// <para>Both arms run against the same live shell, and the unusable-path arm is what
    /// makes the binary arm mean something: a check that only ever said "non-zero" would
    /// pass just as well if every tray icon in the process were loading. Here one source
    /// yields a handle and the other does not, in the same fixture, one line apart.</para>
    /// </remarks>
    internal class TrayIconBinarySource(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // 16x16 opaque magenta — small enough to build inline, and the tray asks for
            // roughly this size, so no rescale is involved.
            var pixels = new byte[16 * 16 * 4];
            for (int i = 0; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;      // R
                pixels[i + 1] = 0;    // G
                pixels[i + 2] = 255;  // B
                pixels[i + 3] = 255;  // A
            }

            ReactorTrayIcon? binary = null;
            ReactorTrayIcon? unusable = null;
            try
            {
                binary = ReactorApp.OpenTrayIcon(new TrayIconSpec(
                    Icon: WindowIcon.FromRgba(pixels, 16, 16),
                    Tooltip: "Reactor Selftest (binary)",
                    Key: WindowKey.Of("selftest-tray-binary")));
                await Task.Delay(50);

                unusable = ReactorApp.OpenTrayIcon(new TrayIconSpec(
                    Icon: WindowIcon.FromPath("definitely-not-a-real-icon.ico"),
                    Tooltip: "Reactor Selftest (unusable)",
                    Key: WindowKey.Of("selftest-tray-unusable")));
                await Task.Delay(50);

                H.Check("TrayIcon_BinarySource_Loads_HIcon", binary.CurrentHIcon != 0);
                H.Check("TrayIcon_UnusableSource_Loads_No_HIcon", unusable.CurrentHIcon == 0);

                // Swapping the source must reload rather than strand the old bitmap.
                // Comparing handle values would not prove that: Win32 is free to hand back
                // the same numeric HICON once DestroyIcon has freed the old one, so an
                // "it changed" check can fail on a correct reload. Drive the same icon
                // through a source the loader refuses instead — non-zero to zero and back
                // is a transition no stale handle can produce.
                binary.Icon = WindowIcon.FromPath("definitely-not-a-real-icon.ico");
                var afterUnusable = binary.CurrentHIcon;

                binary.Icon = WindowIcon.FromRgba(pixels, 16, 16);
                var afterReload = binary.CurrentHIcon;

                H.Check("TrayIcon_BinarySource_Reloads_On_Swap",
                    afterUnusable == 0 && afterReload != 0);
            }
            finally
            {
                if (binary is not null) binary.Close();
                if (unusable is not null) unusable.Close();
                await Task.Delay(50);
            }
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  UseOpenWindow keyed reuse — same key returns same handle
    // ════════════════════════════════════════════════════════════════════

    private sealed class OpenerComponent : Component
    {
        public static ReactorWindow? LastOpened;
        public static int RenderCount;

        public override Element Render()
        {
            RenderCount++;
            var win = UseOpenWindow(
                WindowKey.Of("opener-child"),
                new WindowSpec { Title = "Child", Width = 240, Height = 180 },
                () => new StubComponent());
            LastOpened = win;
            return TextBlock("opener");
        }
    }

    internal class UseOpenWindowReusesByKey(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();
            OpenerComponent.LastOpened = null;
            OpenerComponent.RenderCount = 0;

            var parent = await OpenAndSettle(
                new WindowSpec { Title = "Parent", Width = 320, Height = 240 },
                () => new OpenerComponent());

            try
            {
                await Harness.Render();
                var firstChild = OpenerComponent.LastOpened;
                H.Check("UseOpenWindow_Opened_Child", firstChild is not null);
                H.Check("UseOpenWindow_Child_In_Snapshot", firstChild is not null && ReactorApp.Windows.Contains(firstChild));

                // Lookup by key from anywhere returns the same handle.
                var byKey = ReactorApp.FindWindow(WindowKey.Of("opener-child"));
                H.Check("UseOpenWindow_FindByKey_Matches", ReferenceEquals(byKey, firstChild));

                // Re-mount the parent's root tree to trigger a fresh render. The
                // keyed slot must hand back the same window handle. Mounting a
                // new component drops the old hooks (the spec calls for explicit
                // close-on-cleanup), but FindWindow still resolves by the live
                // registry so we use that as the canonical handle check.
                parent.Mount(new OpenerComponent());
                await Harness.Render();
                H.Check("UseOpenWindow_Same_Handle_From_Registry",
                    ReferenceEquals(ReactorApp.FindWindow(WindowKey.Of("opener-child")), firstChild));
            }
            finally
            {
                // Close the child first so the parent unmount doesn't try to
                // re-resolve the keyed slot.
                var child = ReactorApp.FindWindow(WindowKey.Of("opener-child"));
                if (child is not null) await CloseAndSettle(child);
                await CloseAndSettle(parent);
            }
        }
    }

    internal class WindowMutatorsOwnerAndGuards(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            var parent = await OpenAndSettle(
                new WindowSpec
                {
                    Title = "Owner Window",
                    Width = 260,
                    Height = 180,
                    MinWidth = 120,
                    MinHeight = 90,
                    MaxWidth = 640,
                    MaxHeight = 480,
                    ActivateOnOpen = false,
                    StartPosition = WindowStartPosition.Manual,
                    ManualPosition = (20, 20),
                },
                () => new StubComponent());

            ReactorWindow? child = null;
            try
            {
                child = await OpenAndSettle(
                    new WindowSpec
                    {
                        Title = "Owned Child",
                        Width = 220,
                        Height = 150,
                        Owner = parent,
                        ActivateOnOpen = false,
                        StartPosition = WindowStartPosition.CenterOnOwner,
                        Key = WindowKey.Of("owned-child-coverage"),
                    },
                    () => new StubComponent());

                H.Check("WindowMut_OwnedRegistered", parent.OwnedWindows.Contains(child));
                H.Check("WindowMut_FindByKey", ReferenceEquals(ReactorApp.FindWindow(WindowKey.Of("owned-child-coverage")), child));

                var guard = (IDisposable)typeof(ReactorWindow)
                    .GetMethod("RegisterClosingGuard", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(child, [new Func<bool>(() => true)])!;
                guard.Dispose();
                guard.Dispose();
                H.Check("WindowMut_GuardTokenIdempotent", true);

                child.Hide();
                await Task.Delay(20);
                child.Show();
                child.SetSize(240, 160);
                child.SetPosition(40, 60);
                child.CenterOnScreen();

                bool rejectedSize = false;
                try { child.SetSize(0, 1); }
                catch (ArgumentOutOfRangeException) { rejectedSize = true; }
                H.Check("WindowMut_SetSizeRejectsInvalid", rejectedSize);

                child.Update(child.Spec with
                {
                    Title = "Owned Child Updated",
                    Width = 250,
                    Height = 170,
                    ResizeMode = WindowResizeMode.NoResize,
                    IsMinimizable = false,
                    IsMaximizable = false,
                    Level = WindowLevel.AlwaysOnTop,
                    ExtendsContentIntoTitleBar = true,
                });
                H.Check("WindowMut_UpdateSpec", child.Spec.Title == "Owned Child Updated");

                child.Mount(ctx => TextBlock("window-render-root"));
                await child.Host.WaitForIdleAsync();
                H.Check("WindowMut_MountRenderFunc", child.NativeWindow.Content is not null);
            }
            finally
            {
                if (child is not null) await CloseAndSettle(child);
                await CloseAndSettle(parent);
            }

            H.Check("WindowMut_OwnedRemoved", child is null || !parent.OwnedWindows.Contains(child));
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  Layered-window attrs — Opacity / NoActivate / IgnorePointerInput
    //
    //  Verifies the Win32 WS_EX_LAYERED / WS_EX_NOACTIVATE / WS_EX_TRANSPARENT
    //  extended-style bits flip via WindowSpec at construction and via the
    //  runtime mutators (SetOpacity / SetNoActivate / SetIgnorePointerInput).
    //  Each fixture reads GWL_EXSTYLE directly to confirm the OS-level flag
    //  is set; the managed spec mirror is exercised in parallel so the next
    //  Update() diff sees the live values. (spec 045 §2.6 tear-off
    //  foundation primitives.)
    // ════════════════════════════════════════════════════════════════════

    private static class WindowAttrInterop
    {
        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_LAYERED = 0x00080000;
        public const long WS_EX_NOACTIVATE = 0x08000000;
        public const long WS_EX_TRANSPARENT = 0x00000020;

        public static nint GetWindowLongPtr(nint hWnd, int nIndex)
            => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : GetWindowLong32(hWnd, nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
        private static extern int GetWindowLong32(nint hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
        private static extern nint GetWindowLongPtr64(nint hWnd, int nIndex);

        public static long ExStyle(nint hwnd) => (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
        public static bool HasFlag(nint hwnd, long flag) => (ExStyle(hwnd) & flag) != 0;
    }

    private static nint HwndOf(ReactorWindow win) =>
        WinRT.Interop.WindowNative.GetWindowHandle(win.NativeWindow);

    internal class WindowOpacityRoundTrip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // Spec-set opacity at construction → WS_EX_LAYERED on.
            var win = await OpenAndSettle(
                new WindowSpec { Title = "Opacity Test", Width = 320, Height = 200, Opacity = 0.5 },
                () => new StubComponent());
            try
            {
                var hwnd = HwndOf(win);
                H.Check("WindowAttr_Opacity_SpecValue", Math.Abs(win.Spec.Opacity - 0.5) < 0.0001);
                H.Check("WindowAttr_Opacity_LayeredOnAtSpec",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_LAYERED));

                // Mutator round-trip to 0.25 → still layered, spec updated.
                win.SetOpacity(0.25);
                await Harness.Render();
                H.Check("WindowAttr_Opacity_SpecAfterMutator", Math.Abs(win.Spec.Opacity - 0.25) < 0.0001);
                H.Check("WindowAttr_Opacity_LayeredOnAfterMutator",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_LAYERED));

                // 1.0 strips WS_EX_LAYERED (compositor fast-path restored).
                win.SetOpacity(1.0);
                await Harness.Render();
                H.Check("WindowAttr_Opacity_LayeredOffAt1",
                    !WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_LAYERED));

                // Out-of-range throws.
                bool threw = false;
                try { win.SetOpacity(1.5); }
                catch (ArgumentOutOfRangeException) { threw = true; }
                H.Check("WindowAttr_Opacity_OutOfRangeThrows", threw);
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    /// <summary>
    /// Cross-field invariant: <c>IgnorePointerInput=true</c> with
    /// <c>Opacity&gt;=1.0</c> is rejected by <c>WindowSpec.Validate</c>
    /// (the OS only honors WS_EX_TRANSPARENT on layered windows). And
    /// <c>SetOpacity(1.0)</c> on a window that had IgnorePointerInput
    /// enabled must strip both WS_EX_LAYERED and WS_EX_TRANSPARENT so
    /// the extended-style bits don't stay in an inconsistent combo.
    /// </summary>
    internal class WindowOpacityIgnorePointerInvariants(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // Validate() rejects the invalid combo before any HWND is built.
            bool specThrew = false;
            try
            {
                new WindowSpec { IgnorePointerInput = true, Opacity = 1.0 }.Validate();
            }
            catch (ArgumentException) { specThrew = true; }
            H.Check("WindowAttr_Invariant_SpecValidateThrows", specThrew);

            // Live path: open layered + transparent, then drive Opacity
            // back to 1.0 and confirm BOTH bits cleared and _spec mirrored.
            var win = await OpenAndSettle(
                new WindowSpec
                {
                    Title = "Invariants Test",
                    Width = 320,
                    Height = 200,
                    Opacity = 0.5,
                    IgnorePointerInput = true,
                },
                () => new StubComponent());
            try
            {
                var hwnd = HwndOf(win);
                H.Check("WindowAttr_Invariant_LayeredAndTransparentAtSpec",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_LAYERED)
                    && WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));

                win.SetOpacity(1.0);
                await Harness.Render();
                H.Check("WindowAttr_Invariant_LayeredClearedAt1",
                    !WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_LAYERED));
                H.Check("WindowAttr_Invariant_TransparentClearedAt1",
                    !WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));
                H.Check("WindowAttr_Invariant_SpecIgnorePointerFalse",
                    !win.Spec.IgnorePointerInput);

                // Now SetIgnorePointerInput(true) on the now-opaque window
                // must throw — layered is gone.
                bool mutatorThrew = false;
                try { win.SetIgnorePointerInput(true); }
                catch (InvalidOperationException) { mutatorThrew = true; }
                H.Check("WindowAttr_Invariant_MutatorThrowsWhenNotLayered", mutatorThrew);

                // Re-layer, then SetIgnorePointerInput(true) should succeed.
                win.SetOpacity(0.5);
                win.SetIgnorePointerInput(true);
                H.Check("WindowAttr_Invariant_MutatorWorksAfterRelayer",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    internal class WindowNoActivateRoundTrip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // Spec-set NoActivate → flag on at first show.
            var win = await OpenAndSettle(
                new WindowSpec { Title = "NoActivate Test", Width = 320, Height = 200, NoActivate = true },
                () => new StubComponent());
            try
            {
                var hwnd = HwndOf(win);
                H.Check("WindowAttr_NoActivate_SpecValue", win.Spec.NoActivate);
                H.Check("WindowAttr_NoActivate_FlagOnAtSpec",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_NOACTIVATE));

                // Mutator off → flag clears, spec mirrors.
                win.SetNoActivate(false);
                H.Check("WindowAttr_NoActivate_SpecAfterMutator", !win.Spec.NoActivate);
                H.Check("WindowAttr_NoActivate_FlagOffAfterMutator",
                    !WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_NOACTIVATE));

                // Mutator back on → flag returns.
                win.SetNoActivate(true);
                H.Check("WindowAttr_NoActivate_FlagOnAgain",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_NOACTIVATE));
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    internal class WindowIgnorePointerInputRoundTrip(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // Spec-set IgnorePointerInput together with Opacity<1.0 (the OS
            // only honors transparent on layered windows).
            var win = await OpenAndSettle(
                new WindowSpec
                {
                    Title = "IgnorePointer Test",
                    Width = 320,
                    Height = 200,
                    Opacity = 0.5,
                    IgnorePointerInput = true,
                },
                () => new StubComponent());
            try
            {
                var hwnd = HwndOf(win);
                H.Check("WindowAttr_IgnorePointer_SpecValue", win.Spec.IgnorePointerInput);
                H.Check("WindowAttr_IgnorePointer_FlagOnAtSpec",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));

                win.SetIgnorePointerInput(false);
                H.Check("WindowAttr_IgnorePointer_SpecAfterMutator", !win.Spec.IgnorePointerInput);
                H.Check("WindowAttr_IgnorePointer_FlagOffAfterMutator",
                    !WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));

                win.SetIgnorePointerInput(true);
                H.Check("WindowAttr_IgnorePointer_FlagOnAgain",
                    WindowAttrInterop.HasFlag(hwnd, WindowAttrInterop.WS_EX_TRANSPARENT));
            }
            finally
            {
                await CloseAndSettle(win);
            }
        }
    }

    /// <summary>
    /// Spec 036 §4.1 — <see cref="WindowSpec.Width"/> / <see cref="WindowSpec.Height"/>
    /// default to null, meaning "let the OS size the window". The oracle is a bare
    /// WinUI <c>Window</c> that nobody resizes: a null-size Reactor window must land
    /// on exactly that extent, while an explicitly sized spec must not. The
    /// half-specified case proves the per-axis fallback (requested width, OS height).
    /// </summary>
    internal class WindowDefaultSizeDefersToOs(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            EnsureUIDispatcher();

            // OS baseline — a plain WinUI window Reactor never touches. It is
            // activated and allowed to settle first so it goes through the same
            // show path as the Reactor windows below (which activate by default
            // via WindowSpec.ActivateOnOpen); reading AppWindow.Size on a window
            // that was never shown could return a pre-show placeholder extent.
            var baseline = new Window();
            baseline.Activate();
            await Harness.Render(50);
            var osSize = baseline.AppWindow.Size;

            // Guards the oracle itself: if the baseline reported 0x0, every
            // comparison below would be comparing garbage.
            H.Check("WindowSize_OsBaseline_IsRealExtent", osSize.Width > 0 && osSize.Height > 0);

            ReactorWindow? unsized = null, sized = null, widthOnly = null;
            try
            {
                unsized = await OpenAndSettle(
                    new WindowSpec { Title = "OS Default Size" },
                    () => new StubComponent());
                sized = await OpenAndSettle(
                    new WindowSpec { Title = "Explicit Size", Width = 420, Height = 260 },
                    () => new StubComponent());
                widthOnly = await OpenAndSettle(
                    new WindowSpec { Title = "Width Only", Width = 420 },
                    () => new StubComponent());
                await Harness.Render();

                var unsizedSize = unsized.AppWindow.Size;
                var sizedSize = sized.AppWindow.Size;
                var widthOnlySize = widthOnly.AppWindow.Size;

                H.Check("WindowSize_NullSpec_MatchesOsDefault",
                    unsizedSize.Width == osSize.Width && unsizedSize.Height == osSize.Height);

                // Differential isolation: if the resize path were skipped for
                // *every* spec, this check fails.
                H.Check("WindowSize_ExplicitSpec_OverridesOsDefault",
                    sizedSize.Width != osSize.Width || sizedSize.Height != osSize.Height);

                H.Check("WindowSize_WidthOnly_AppliesWidth",
                    widthOnlySize.Width == sizedSize.Width);
                H.Check("WindowSize_WidthOnly_KeepsOsHeight",
                    widthOnlySize.Height == osSize.Height);
            }
            finally
            {
                if (unsized is not null) await CloseAndSettle(unsized);
                if (sized is not null) await CloseAndSettle(sized);
                if (widthOnly is not null) await CloseAndSettle(widthOnly);
                try
                {
                    baseline.Close();
                }
                catch (COMException ex)
                {
                    // Teardown-only. Swallowed so a failed close on the throwaway
                    // oracle window can't mask the real fixture result, but logged
                    // so it is not silent.
                    global::System.Diagnostics.Debug.WriteLine(
                        $"[selftest] WindowDefaultSizeDefersToOs baseline close failed: {ex}");
                }
            }
        }
    }
}
