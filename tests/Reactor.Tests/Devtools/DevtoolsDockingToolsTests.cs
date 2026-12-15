using System.Text.Json;
using Microsoft.UI.Reactor.Docking;
using Microsoft.UI.Reactor.Docking.Native;
using Microsoft.UI.Reactor.Hosting.Devtools;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Devtools;

/// <summary>
/// Pure-payload coverage for the spec 045 §2.26 docking.* MCP tools. The
/// live dispatcher hop + the JSON-RPC transport are out of scope here —
/// these tests drive <c>BuildListPayload</c> / <c>BuildSnapshotPayload</c> /
/// <c>BuildDockPayload</c> directly so the contract is testable without
/// spinning up an MCP server.
/// </summary>
[Collection("DockingGlobals")]
public class DevtoolsDockingToolsTests : IDisposable
{
    public DevtoolsDockingToolsTests() => DockHostRegistry.ResetForTest();
    public void Dispose() => DockHostRegistry.ResetForTest();

    [Fact]
    public void BuildListPayload_EmptyRegistry_ReturnsEmptyHosts()
    {
        var result = DevtoolsDockingTools.BuildListPayload();
        Assert.Empty(HostsArray(result));
    }

    [Fact]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Test-only: reflects public properties of the concrete docking-host payload record the tool returns. Intentional and JIT-only (this host is never trimmed) — not claimed trim-safe; behaviour-neutral (neither preserves nor prunes members, so it cannot cause the DAM-narrowing regression noted in issue #70).")]
    public void BuildListPayload_OneHost_IncludesIdAndPaneCount()
    {
        var manager = new DockManager
        {
            Layout = new DockTabGroup(new DockableContent[]
            {
                new Document { Title = "Alpha", Key = "a" },
                new Document { Title = "Beta",  Key = "b" },
            }),
        };
        DockHostRegistry.Register(manager);

        var result = DevtoolsDockingTools.BuildListPayload();
        var hosts = HostsArray(result);
        Assert.Single(hosts);
        var props = hosts[0].GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(hosts[0]));
        Assert.Equal("dh:1", props["Id"]);
        Assert.Equal(2, props["PaneCount"]);
    }

    /// <summary>
    /// Spec 045 §2.25. An app that builds a new <see cref="DockManager"/> every
    /// render hands its host a new element each time; the host used to register
    /// each one, so <c>docking.list</c> showed one host per render and the id an
    /// agent had just read went stale.
    /// </summary>
    [Fact]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Test-only: reflects public properties of the concrete docking-host payload record the tool returns. Intentional and JIT-only (this host is never trimmed) — not claimed trim-safe; behaviour-neutral (neither preserves nor prunes members, so it cannot cause the DAM-narrowing regression noted in issue #70).")]
    public void BuildListPayload_HostThatRenderedSeveralElements_IsListedOnceUnderItsFirstId()
    {
        var host = new DockHostIdentity();
        var rendered = new List<DockManager>();
        for (int i = 0; i < 3; i++)
        {
            var manager = new DockManager { Layout = new DockTabGroup(new DockableContent[] { new Document { Title = "A", Key = "a" } }) };
            host.Bind(manager);
            DockHostRegistry.Register(manager);
            rendered.Add(manager);
        }

        var hosts = HostsArray(DevtoolsDockingTools.BuildListPayload());

        var only = Assert.Single(hosts);
        var props = only.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(only));
        Assert.Equal("dh:1", props["Id"]);
        Assert.Same(rendered[^1], DockHostRegistry.Get("dh:1")?.Manager);
    }

    [Fact]
    public void BuildSnapshotPayload_UnknownHost_Throws()
    {
        using var doc = JsonDocument.Parse("""{"hostId":"dh:999"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildSnapshotPayload(doc.RootElement));
        Assert.Contains("dh:999", ex.Message);
    }

    [Fact]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test-only: reflection-based System.Text.Json serialization of a devtools/MCP snapshot payload (no source-gen context). Issue #70 documents this devtools JSON surface as RUC/RDC-by-design and not-yet-AOT-clean; standard `dotnet test` is JIT. Behaviour-neutral.")]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Test-only: reflection-based System.Text.Json serialization of a devtools/MCP payload (see IL2026). JIT only, not AOT-compiled. Behaviour-neutral.")]
    public void BuildSnapshotPayload_LiveHost_ReturnsTreeShape()
    {
        var manager = new DockManager
        {
            Layout = new DockTabGroup(new DockableContent[]
            {
                new Document   { Title = "Main.cs", Key = "m" },
                new ToolWindow { Title = "Output",  Key = "o" },
            }),
        };
        var record = DockHostRegistry.Register(manager);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}"}""");
        var result = DevtoolsDockingTools.BuildSnapshotPayload(doc.RootElement);

        var props = result.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(result));
        Assert.Equal(record.Id, props["HostId"]);
        Assert.NotNull(props["Root"]);

        // Round-trip the payload through the JSON serializer so a
        // shape regression — e.g. a snapshot that drops pane keys, or a
        // tree-builder that emits an empty root — surfaces here rather
        // than as a silent gap in MCP consumers.
        var json = JsonSerializer.Serialize(result);
        Assert.Contains("\"m\"", json);
        Assert.Contains("\"o\"", json);
        // §2.26 — the snapshot exposes a discriminator field describing
        // the node kind (leaf / tabGroup / split). Both panes carry a
        // role marker; the root tabGroup carries one too. We don't pin
        // the exact role string (interface evolution) but we require at
        // least one role discriminator key to be present.
        Assert.Contains("role", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildDockPayload_UnknownHost_Throws()
    {
        using var doc = JsonDocument.Parse("""{"hostId":"dh:999","paneKey":"x","action":"activate"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildDockPayload(doc.RootElement));
        Assert.Contains("unknown", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void BuildDockPayload_UnknownPane_Throws()
    {
        var manager = new DockManager { Layout = new DockTabGroup(new DockableContent[] { new Document { Title = "A", Key = "a" } }) };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"missing","action":"activate"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildDockPayload(doc.RootElement));
        Assert.Contains("missing", ex.Message);
    }

    [Fact]
    public void BuildDockPayload_ActivateAction_QueuesActivateMutation()
    {
        var manager = new DockManager { Layout = new DockTabGroup(new DockableContent[] { new Document { Title = "A", Key = "a" } }) };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"a","action":"activate"}""");
        var result = DevtoolsDockingTools.BuildDockPayload(doc.RootElement);

        var props = result.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(result));
        Assert.Equal(true, props["Ok"]);
        Assert.Single(model.Pending);
    }

    [Fact]
    public void BuildDockPayload_DockAction_RequiresTarget()
    {
        var manager = new DockManager { Layout = new DockTabGroup(new DockableContent[] { new Document { Title = "A", Key = "a" } }) };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"a","action":"dock"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildDockPayload(doc.RootElement));
        Assert.Contains("target", ex.Message);
    }

    [Fact]
    public void BuildDockPayload_PinToSide_RequiresToolWindow()
    {
        // Documents can't be pinned — pass a Document and expect a clear refusal.
        var manager = new DockManager
        {
            Layout = new DockTabGroup(new DockableContent[]
            {
                new Document { Title = "Main.cs", Key = "m" },
            }),
        };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"m","action":"pinToSide"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildDockPayload(doc.RootElement));
        Assert.Contains("ToolWindow", ex.Message);
    }

    [Fact]
    public void BuildDockPayload_PinToSide_OnToolWindow_QueuesPinMutation()
    {
        var manager = new DockManager
        {
            Layout = new DockTabGroup(new DockableContent[]
            {
                new ToolWindow { Title = "Output", Key = "o" },
            }),
        };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"o","action":"pinToSide","side":"Bottom"}""");
        var result = DevtoolsDockingTools.BuildDockPayload(doc.RootElement);

        var props = result.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(result));
        Assert.Equal(true, props["Ok"]);
        Assert.Single(model.Pending);
    }

    [Fact]
    public void BuildDockPayload_UnknownAction_Throws()
    {
        var manager = new DockManager { Layout = new DockTabGroup(new DockableContent[] { new Document { Title = "A", Key = "a" } }) };
        var record = DockHostRegistry.Register(manager);
        var model = new DockHostModel { Root = manager.Layout };
        DockHostModelBridge.Set(manager, model);

        using var doc = JsonDocument.Parse($$"""{"hostId":"{{record.Id}}","paneKey":"a","action":"teleport"}""");
        var ex = Assert.Throws<McpToolException>(
            () => DevtoolsDockingTools.BuildDockPayload(doc.RootElement));
        Assert.Contains("teleport", ex.Message);
    }

    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Test-only helper: reflects the Hosts property on the concrete docking payload record the tool returns. Intentional and JIT-only (this host is never trimmed) — not claimed trim-safe; behaviour-neutral (neither preserves nor prunes members, so it cannot cause the DAM-narrowing regression noted in issue #70).")]
    private static object[] HostsArray(object payload)
    {
        var prop = payload.GetType().GetProperty("Hosts")!;
        return (object[])prop.GetValue(payload)!;
    }
}
