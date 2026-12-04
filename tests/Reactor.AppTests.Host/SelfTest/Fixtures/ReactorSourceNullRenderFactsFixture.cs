using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using static Microsoft.UI.Reactor.Factories;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Its own file: ReactorSource_StaleFactsDropped makes ITS file's facts unattributable for the
// rest of the process, which must not decide whether this fixture's name= is published.
internal static class NullRenderFactsView
{
    public static Element Body()
    {
        var nullTitle = TextBlock("null-render-title");
        return VStack(nullTitle);
    }
}

/// <summary>
/// A root that re-renders to null keeps its content, and nothing re-publishes it. Static facts
/// that went stale in the meantime (here: a hot-reload update) must still be dropped from that
/// retained content, in both hosts.
/// </summary>
internal class ReactorSource_NullRenderDropsStaleFacts(Harness h) : SelfTestFixtureBase(h)
{
    private static Action<bool>? s_setShown;

    private static Element? Root(RenderContext ctx)
    {
        var (shown, set) = ctx.UseState(true);
        s_setShown = set;
        return shown ? NullRenderFactsView.Body() : null;
    }

    private string? Title()
        => H.FindControl<WinUI.TextBlock>(t => t.Text == "null-render-title") is { } tb ? ReactorDiagnostics.GetSource(tb) : null;

    // Only called in a host that stamps call sites (see RunAsync), so a missing at= or name=
    // is a publication failure.
    private async Task RunPath(string name, Func<Task> mount, Func<Task> render, Action dispose)
    {
        await mount();
        var before = Title();
        Console.WriteLine($"# {name}, before: {before}");
        bool published = before?.Contains("|at=", StringComparison.Ordinal) == true
            && before.Contains("|name=nullTitle", StringComparison.Ordinal);
        H.Check($"{name}_NamePublished", published);
        if (!published)
        {
            dispose();
            return;
        }
        try
        {
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.InvalidateStaticFactsForHotReload();
            s_setShown!(false);
            await render();
            var after = Title();
            Console.WriteLine($"# {name}, after a null render: {after}");
            H.Check($"{name}_RetainedContentDropsStaleName",
                after is not null && !after.Contains("|name=", StringComparison.Ordinal));
        }
        finally
        {
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.ResetHotReloadInvalidationForTests();
            dispose();
        }
    }

    public override async Task RunAsync()
    {
        if (!ReactorSourcePublisher.IsSupported)
        {
            H.Skip("ReactorSource_NullRenderDropsStaleFacts", "Reactor.DevtoolsSupport is off in this host");
            return;
        }

        var (previous, mapped) = (ReactorSourcePublisher.IsEnabled, Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled);
        try
        {
            ReactorSourcePublisher.IsEnabled = true;
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled = true;
            // Decided independently of the published values under test.
            if (TextBlock("null-render-stamp-probe").CallSite is null)
            {
                H.Skip("ReactorSource_NullRenderDropsStaleFacts", "call sites are not stamped in this host");
                return;
            }

            Microsoft.UI.Reactor.Hosting.ReactorHost? host = null;
            await RunPath("ReactorSource_NullRender_Host",
                mount: async () =>
                {
                    host = H.CreateHost();
                    host.Mount(ctx => Root(ctx)!);
                    await Harness.Render();
                },
                render: async () => { await Harness.Render(); await Harness.Render(); },
                dispose: () => { host?.Dispose(); H.SetContent(null); });

            Microsoft.UI.Reactor.Hosting.ReactorHostControl? control = null;
            await RunPath("ReactorSource_NullRender_HostControl",
                mount: async () =>
                {
                    control = new Microsoft.UI.Reactor.Hosting.ReactorHostControl();
                    control.Mount(ctx => Root(ctx)!);
                    H.SetContent(new WinUI.Border { Child = control });
                    // A standalone ReactorHostControl isn't a host Harness.Render() drains: poll its loop.
                    await Harness.WaitFor(() => Title() is not null, maxPasses: 32, perPassMs: 10);
                },
                render: async () =>
                {
                    await Harness.WaitFor(() => Title() is { } v && !v.Contains("|name=", StringComparison.Ordinal),
                        maxPasses: 32, perPassMs: 10);
                    await Harness.Render();
                },
                dispose: () => { control?.Dispose(); H.SetContent(null); });
        }
        finally
        {
            ReactorSourcePublisher.IsEnabled = previous;
            Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled = mapped;
        }
    }
}
