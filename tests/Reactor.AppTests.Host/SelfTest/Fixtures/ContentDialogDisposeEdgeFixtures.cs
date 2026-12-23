using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

internal static class ContentDialogDisposeEdgeFixtures
{
    private sealed class EffectProbe
    {
        internal int Effects;
        internal int Cleanups;
    }

    private sealed class EffectfulChild : Component<EffectProbe>
    {
        public override Element Render()
        {
            var probe = Props;
            UseEffect(() =>
            {
                probe.Effects++;
                return () => probe.Cleanups++;
            }, []);
            return TextBlock("effectful child");
        }
    }

    internal sealed class PendingShow(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var opened = 0;
            var closed = 0;
            var nativeOpened = 0;
            WinUI.ContentDialog? dialog = null;
            var element = (ContentDialog("Disposed pending show", TextBlock("content"), "OK") with
            {
                OnOpened = () => opened++,
                OnClosed = _ => closed++,
            }).Set(native =>
            {
                dialog = native;
                native.Opened += (_, _) => nativeOpened++;
            });
            var anchor = (FrameworkElement)reconciler.Mount(element, () => { })!;
            H.SetContent(anchor);
            try
            {
                H.Check("DialogDispose_PendingShowAnchorLoaded", await Harness.WaitFor(() => anchor.IsLoaded));
                reconciler.Reconcile(element, element with { IsOpen = true }, anchor, () => { });
                H.Check("DialogDispose_PendingShowCreated", dialog is not null && opened == 0);
                reconciler.Dispose();
                await Harness.Render(100);
                Console.WriteLine($"# Pending show native Opened={nativeOpened}");
                H.Check("DialogDispose_PendingShowCloses", await ContentDialogProbe.WaitForNoneOpen(H));
                H.Check("DialogDispose_PendingShowDetached", dialog is { Content: null, IsLoaded: false });
                H.Check("DialogDispose_PendingShowNoCallbacks", opened == 0 && closed == 0);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class LateOpened(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var nativeOpened = 0;
            var nativeClosed = 0;
            var opened = 0;
            WinUI.ContentDialog? dialog = null;
            var element = (ContentDialog("Retired before native Opened", TextBlock("content"), "OK") with
            {
                OnOpened = () => opened++,
            }).Set(native =>
            {
                dialog = native;
                native.Opened += (_, _) => nativeOpened++;
                native.Closed += (_, _) => nativeClosed++;
            });
            var anchor = (FrameworkElement)reconciler.Mount(element, () => { })!;
            H.SetContent(anchor);
            try
            {
                H.Check("DialogDispose_LateOpenedAnchorLoaded", await Harness.WaitFor(() => anchor.IsLoaded));
                reconciler.Reconcile(element, element with { IsOpen = true }, anchor, () => { });
                H.Check("DialogDispose_LateOpenedPending", dialog is not null && nativeOpened == 0);
                var lifetime = reconciler.ContentDialogLifetimes!.Single();
                // Isolate the late-Opened guard: this WinUI build cancels ShowAsync if
                // Retire's earlier Hide runs, so mark retirement without that first Hide.
                lifetime.Retired = true;
                Reconciler.ClearElementTag(anchor);
                H.Check("DialogDispose_LateOpenedNativeDelivered", await Harness.WaitFor(() => nativeOpened == 1));
                Console.WriteLine($"# Late native Opened={nativeOpened}; element OnOpened={opened}");
                H.Check("DialogDispose_LateOpenedHidden", await Harness.WaitFor(() => nativeClosed == 1));
                H.Check("DialogDispose_LateOpenedDetached",
                    await Harness.WaitFor(() => dialog is { Content: null, IsLoaded: false }));
                H.Check("DialogDispose_LateOpenedNoCallback", opened == 0);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class Closing(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = new ReactorHostControl();
            Action<bool>? setOpen = null;
            var opened = false;
            var closed = 0;
            WinUI.ContentDialogClosingDeferral? deferral = null;
            var completed = false;
            H.SetContent(host);
            host.Mount(ctx =>
            {
                var (open, set) = ctx.UseState(true);
                setOpen = set;
                return ContentDialog("Disposed while closing", TextBlock("content"), "OK") with
                {
                    IsOpen = open,
                    OnOpened = () => opened = true,
                    OnClosed = _ => closed++,
                };
            });
            var dialog = await ContentDialogProbe.WaitForOpen(H, "Disposed while closing")
                ?? throw new InvalidOperationException("Closing dialog did not open.");
            dialog.Closing += (_, args) => deferral ??= args.GetDeferral();
            try
            {
                if (!await Harness.WaitFor(() => opened))
                    throw new InvalidOperationException("Dialog did not finish opening before the closing probe.");
                setOpen!(false);
                var closing = await Harness.WaitFor(() => deferral is not null);
                H.Check("DialogDispose_ClosingDeferralReached", closing);
                if (!closing) throw new InvalidOperationException("Native closing deferral was not reached.");
                host.Dispose();
                H.Check("DialogDispose_ClosingDetachesImmediately", dialog.Content is null);
                deferral!.Complete();
                completed = true;
                H.Check("DialogDispose_ClosingCompletes", await ContentDialogProbe.WaitForClosed(H, "Disposed while closing"));
                H.Check("DialogDispose_ClosingNoCallback", closed == 0);
            }
            finally
            {
                if (!completed) deferral?.Complete();
                dialog.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class Deferred(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var shows = 0;
            WinUI.ContentDialog? dialog = null;
            var anchor = (FrameworkElement)reconciler.Mount(
                (ContentDialog("Disposed deferred", TextBlock("content"), "OK") with { IsOpen = true })
                    .Set(native => { dialog = native; shows++; }), () => { })!;
            H.Check("DialogDispose_DeferredWasArmed", reconciler.ContentDialogLifetimes?.Count == 1 && anchor.XamlRoot is null);
            reconciler.Dispose();
            H.Check("DialogDispose_DeferredRetired", reconciler.ContentDialogLifetimes is null);
            H.SetContent(anchor);
            try
            {
                H.Check("DialogDispose_DeferredAnchorLoaded", await Harness.WaitFor(() => anchor.IsLoaded));
                H.Check("DialogDispose_DeferredNeverShows", shows == 0 && ContentDialogProbe.FindAnyOpen(H) is null);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class DeferredUnmount(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var reconciler = new Reconciler();
            var shows = 0;
            WinUI.ContentDialog? dialog = null;
            var anchor = (FrameworkElement)reconciler.Mount(
                (ContentDialog("Unmounted deferred", TextBlock("content"), "OK") with { IsOpen = true })
                    .Set(native => { dialog = native; shows++; }), () => { })!;
            H.Check("DialogDispose_UnmountPendingArmed", reconciler.ContentDialogLifetimes?.Count == 1);
            reconciler.UnmountChild(anchor);
            H.Check("DialogDispose_UnmountReleasesPending", reconciler.ContentDialogLifetimes?.Count == 0);
            H.SetContent(anchor);
            try
            {
                H.Check("DialogDispose_UnmountedAnchorLoaded", await Harness.WaitFor(() => anchor.IsLoaded));
                H.Check("DialogDispose_UnmountedNeverShows", shows == 0 && ContentDialogProbe.FindAnyOpen(H) is null);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class WindowHost(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = H.CreateHost();
            var closed = 0;
            host.Mount(_ => ContentDialog("Disposed window host", TextBlock("content"), "OK") with
            {
                IsOpen = true,
                OnClosed = _ => closed++,
            });
            var dialog = await ContentDialogProbe.WaitForOpen(H, "Disposed window host")
                ?? throw new InvalidOperationException("Window host dialog did not open.");
            try
            {
                host.Dispose();
                H.Check("DialogDispose_WindowHostCloses", await ContentDialogProbe.WaitForClosed(H, "Disposed window host"));
                H.Check("DialogDispose_WindowHostDetaches", dialog.Content is null && closed == 0);
                H.Check("DialogDispose_WindowHostKeepsWindow", H.Window.Content is not null);
            }
            finally
            {
                dialog.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
            }
        }
    }

    internal sealed class ThrowingRoot(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = new ReactorHostControl();
            var expected = new InvalidOperationException("root cleanup failure");
            var committed = false;
            var closed = 0;
            H.SetContent(host);
            host.Mount(ctx =>
            {
                ctx.UseEffect(() =>
                {
                    committed = true;
                    return () => throw expected;
                }, []);
                return ContentDialog("Throwing disposal", TextBlock("content"), "OK") with
                {
                    IsOpen = true,
                    OnClosed = _ => closed++,
                };
            });
            var dialog = await ContentDialogProbe.WaitForOpen(H, "Throwing disposal")
                ?? throw new InvalidOperationException("Throwing-root dialog did not open.");
            try
            {
                H.Check("DialogDispose_ThrowingRootCommitted", await Harness.WaitFor(() => committed));
                Exception? caught = null;
                try { host.Dispose(); }
                catch (InvalidOperationException ex) { caught = ex; }
                H.Check("DialogDispose_RootExceptionPreserved", ReferenceEquals(caught, expected));
                H.Check("DialogDispose_ThrowingRootCloses", await ContentDialogProbe.WaitForClosed(H, "Throwing disposal"));
                H.Check("DialogDispose_ThrowingRootDetaches", dialog.Content is null && closed == 0);
            }
            finally
            {
                dialog.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class BeforeShow(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = new ReactorHostControl();
            var setters = 0;
            var opened = 0;
            var nativeOpened = 0;
            WinUI.ContentDialog? dialog = null;
            H.SetContent(host);
            host.Mount(_ => (ContentDialog("Disposed before show", TextBlock("content"), "OK") with
            {
                IsOpen = true,
                OnOpened = () => opened++,
            }).Set(native =>
            {
                dialog = native;
                setters++;
                native.Opened += (_, _) => nativeOpened++;
                host.Dispose();
            }));
            try
            {
                H.Check("DialogDispose_BeforeShowSetterRan", await Harness.WaitFor(() => setters == 1));
                await Harness.Render(100);
                Console.WriteLine($"# Before show native Opened={nativeOpened}");
                H.Check("DialogDispose_BeforeShowNoNativeOpened", nativeOpened == 0);
                H.Check("DialogDispose_BeforeShowNeverOpened", opened == 0 && ContentDialogProbe.FindAnyOpen(H) is null);
                H.Check("DialogDispose_BeforeShowDetached", dialog is { Content: null });
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class OpenSiblingAfterDisposal(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = new ReactorHostControl();
            Action<bool>? setOpen = null;
            var firstSetters = 0;
            var secondSetters = 0;
            var secondNativeOpened = 0;
            WinUI.ContentDialog? first = null;
            WinUI.ContentDialog? second = null;
            H.SetContent(host);
            host.Mount(ctx =>
            {
                var (open, set) = ctx.UseState(false);
                setOpen = set;
                return VStack(
                    (ContentDialog("Dispose before sibling opens", TextBlock("first"), "OK") with { IsOpen = open })
                        .Set(native =>
                        {
                            first = native;
                            firstSetters++;
                            host.Dispose();
                        }),
                    (ContentDialog("Sibling must not open", TextBlock("second"), "OK") with { IsOpen = open })
                        .Set(native =>
                        {
                            second = native;
                            secondSetters++;
                            native.Opened += (_, _) => secondNativeOpened++;
                        }));
            });
            try
            {
                H.Check("DialogDispose_OpenSiblingHostLoaded", await Harness.WaitFor(() => host.IsLoaded && setOpen is not null));
                setOpen!(true);
                H.Check("DialogDispose_OpenSiblingFirstDisposed", await Harness.WaitFor(() => firstSetters == 1));
                await Harness.Render(100);
                Console.WriteLine($"# Sibling setters={secondSetters}; native Opened={secondNativeOpened}");
                H.Check("DialogDispose_OpenSiblingNeverCreated", secondSetters == 0);
                H.Check("DialogDispose_OpenSiblingNeverOpened", secondNativeOpened == 0 && ContentDialogProbe.FindAnyOpen(H) is null);
            }
            finally
            {
                first?.Hide();
                second?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class ThrowingWindowRoot(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = H.CreateHost();
            var expected = new InvalidOperationException("window root cleanup failure");
            var committed = false;
            var closed = 0;
            WinUI.ContentDialog? dialog = null;
            host.Mount(ctx =>
            {
                ctx.UseEffect(() =>
                {
                    committed = true;
                    return () => throw expected;
                }, []);
                return (ContentDialog("Throwing window disposal", TextBlock("content"), "OK") with
                {
                    IsOpen = true,
                    OnClosed = _ => closed++,
                }).Set(native => dialog = native);
            });
            try
            {
                H.Check("DialogDispose_ThrowingWindowOpened",
                    await ContentDialogProbe.WaitForOpen(H, "Throwing window disposal") is not null);
                H.Check("DialogDispose_ThrowingWindowCommitted", await Harness.WaitFor(() => committed));
                Exception? caught = null;
                try { host.Dispose(); }
                catch (InvalidOperationException ex) { caught = ex; }
                H.Check("DialogDispose_ThrowingWindowExceptionPreserved", ReferenceEquals(caught, expected));
                H.Check("DialogDispose_ThrowingWindowCloses", await ContentDialogProbe.WaitForClosed(H, "Throwing window disposal"));
                H.Check("DialogDispose_ThrowingWindowDetaches", dialog is { Content: null } && closed == 0);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
            }
        }
    }

    internal sealed class MountSiblingAfterDisposal(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            using var host = new ReactorHostControl();
            var probe = new EffectProbe();
            WinUI.ContentDialog? dialog = null;
            H.SetContent(host);
            host.Mount(_ =>
                (ContentDialog(
                    "Dispose during content mount",
                    VStack(
                        TextBlock("dispose first").Set(_ => host.Dispose()),
                        Component<EffectfulChild, EffectProbe>(probe)),
                    "OK") with
                { IsOpen = true })
                .Set(native => dialog = native));

            try
            {
                // IsOpen=true at mount defers the dialog to the placeholder's Loaded event, and
                // only then is the content (and the disposing setter) mounted. Loaded rides the
                // next frame tick, which one Harness.Render() (it waits for the primary window's
                // host, not this one) does not always reach — the three checks below then all
                // read the pre-open state. Poll until the content mount has run its course,
                // then settle one more render so a duplicate effect or cleanup still shows up
                // in the exact counts.
                var settled = await Harness.WaitFor(
                    () => dialog is not null && probe.Effects >= 1 && probe.Cleanups >= 1,
                    maxPasses: 40, perPassMs: 25);
                await Harness.Render();
                Console.WriteLine($"# MountSibling settled={settled} dialog={(dialog is null ? "null" : "set")} " +
                                  $"effects={probe.Effects} cleanups={probe.Cleanups}");
                H.Check("DialogDispose_MountSiblingMountedAfterDisposal", probe.Effects == 1);
                H.Check("DialogDispose_MountSiblingCleanupAfterDisposal", probe.Cleanups == 1);
                H.Check("DialogDispose_MountSiblingNotReattached", dialog is { Content: null });
                H.Check("DialogDispose_MountSiblingNeverOpened", ContentDialogProbe.FindAnyOpen(H) is null);
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

    internal sealed class UpdateReplacementAfterDisposal(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            const string title = "Dispose during content update";
            using var host = new ReactorHostControl();
            var probe = new EffectProbe();
            Action<bool>? setReplacement = null;
            WinUI.ContentDialog? dialog = null;
            H.SetContent(host);
            host.Mount(ctx =>
            {
                var (replace, set) = ctx.UseState(false);
                setReplacement = set;
                var content = replace
                    ? (Element)Border(Component<EffectfulChild, EffectProbe>(probe))
                        .Set(_ => host.Dispose())
                    : TextBlock("original content");
                return (ContentDialog(title, content, "OK") with { IsOpen = true })
                    .Set(native => dialog = native);
            });

            try
            {
                var opened = await ContentDialogProbe.WaitForOpen(H, title) is not null;
                H.Check("DialogDispose_UpdateReplacementOpened", opened);
                if (!opened) return;

                setReplacement!(true);
                await Harness.Render();
                var closed = await ContentDialogProbe.WaitForClosed(H, title);
                H.Check("DialogDispose_UpdateReplacementClosed", closed);
                H.Check("DialogDispose_UpdateReplacementNotReattached", dialog is { Content: null });
                // The host is gone before the update commits, so the effect never starts and has
                // nothing to clean up (#1918).
                H.Check("DialogDispose_UpdateReplacementEffectNeverStarted", probe is { Effects: 0, Cleanups: 0 },
                    $"effects={probe.Effects} cleanups={probe.Cleanups}");
            }
            finally
            {
                dialog?.Hide();
                await ContentDialogProbe.WaitForNoneOpen(H);
                H.SetContent(null);
            }
        }
    }

}
