using Microsoft.UI.Reactor.Hosting;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest;

/// <summary>
/// Settles a <see cref="ReactorHostControl"/> whose root comes from <c>ComponentFactory</c> or
/// <c>ComponentType</c>. That root is created by the control's own <c>Loaded</c> handler, and
/// WinUI raises <c>Loaded</c> asynchronously after the layout pass that inserts the element.
/// Until then the control has no render pending, so <see cref="ReactorHostControl.WaitForIdleAsync"/>
/// returns at once, and on a loaded runner <c>Loaded</c> can land after every
/// <see cref="Harness.Render"/> pass and any fixed delay (issue #1998).
/// </summary>
/// <remarks>
/// Call <see cref="Attach"/> before the control enters the tree, then <see cref="WaitAsync"/>.
/// It waits on wall-clock time for the control to show content (its root, or the
/// activation-error fallback), drains the control's render loop, which <see cref="Harness.Render"/>
/// doesn't, and lays it out. It never fails on its own: the fixture's checks fail if nothing
/// mounts, and <see cref="ToString"/> says which step didn't happen.
/// </remarks>
internal sealed class LoadedRootSettle
{
    private readonly ReactorHostControl _host;
    private bool _loaded;
    private bool _mounted;

    private LoadedRootSettle(ReactorHostControl host) => _host = host;

    public static LoadedRootSettle Attach(ReactorHostControl host)
    {
        var settle = new LoadedRootSettle(host);
        host.Loaded += (_, _) => settle._loaded = true;
        return settle;
    }

    public async Task WaitAsync(int timeoutMs = 10_000)
    {
        _mounted = await Harness.WaitForWithin(() => _host.Content is not null, timeoutMs);
        await _host.WaitForIdleAsync();
        await Harness.Render();
    }

    public override string ToString() => $"loaded={_loaded} mounted={_mounted} idle={_host.IsIdle}";
}
