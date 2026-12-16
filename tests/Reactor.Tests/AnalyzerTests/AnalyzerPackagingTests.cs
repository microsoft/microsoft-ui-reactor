using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.UI.Reactor.Analyzers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Regression guard for the analyzer-packaging boundary.
///
/// <para>
/// <c>Reactor.Analyzers.dll</c> is bundled into <c>Microsoft.UI.Reactor.nupkg</c>
/// (see <c>src/Reactor/Reactor.csproj</c>) and therefore runs on every
/// consumer's build. <c>Reactor.Analyzers.Internal.dll</c> hosts the
/// <c>REACTOR_DOC_*</c> public-API XML doc rules (spec 041 §10.4) and the
/// <c>REACTOR_FLYOUT_*</c> native flyout placement guards. These are framework-only
/// rules, and the internal assembly is deliberately NOT packed. The
/// asymmetry is intentional and easily broken: if someone moves
/// <c>XmlDocSummaryAnalyzer</c> back into <c>Reactor.Analyzers</c>, every
/// customer build starts warning about missing summaries on their own types.
/// </para>
///
/// <para>
/// This test reflects over the shipped <c>Reactor.Analyzers.dll</c>,
/// instantiates every <see cref="DiagnosticAnalyzer"/> it exports, and
/// asserts none of them advertise a <c>REACTOR_DOC_*</c> or
/// <c>REACTOR_FLYOUT_*</c> diagnostic ID.
/// </para>
/// </summary>
public class AnalyzerPackagingTests
{
    [Fact]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test-only packaging guard: enumerates the analyzer assembly's types (Assembly.GetTypes) by design. This host is never trimmed. Behaviour-neutral.")]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Test-only packaging guard: instantiates DiagnosticAnalyzer types enumerated by the scan via Activator.CreateInstance; trimming could prune their constructors. Intentional and JIT-only (this host is never trimmed); behaviour-neutral.")]
    public void ShippedAnalyzerAssembly_DoesNotExport_DocCoverageRules()
    {
        // Pick any concrete analyzer that lives in the shipped assembly and
        // use its assembly handle. MissingWithKeyAnalyzer is one of the
        // canonical consumer-facing rules; if it ever moves the test will
        // fail compilation, which is the right signal.
        var shipped = typeof(MissingWithKeyAnalyzer).Assembly;
        Assert.Equal("Reactor.Analyzers", shipped.GetName().Name);

        var leakedIds = shipped
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(t))
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!)
            .SelectMany(a => a.SupportedDiagnostics)
            .Select(d => d.Id)
            .Where(id => id.StartsWith("REACTOR_DOC_", StringComparison.Ordinal)
                || id.StartsWith("REACTOR_FLYOUT_", StringComparison.Ordinal))
            .OrderBy(id => id)
            .ToArray();

        Assert.True(
            leakedIds.Length == 0,
            "Framework-internal documentation and flyout-placement rules must not ship in " +
            "Reactor.Analyzers.dll. Move them to Reactor.Analyzers.Internal (not packed into the " +
            "nupkg). Leaked IDs: " + string.Join(", ", leakedIds));
    }

    [Fact]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Test-only packaging guard: enumerates the analyzer assembly's types (Assembly.GetTypes) by design. This host is never trimmed. Behaviour-neutral.")]
    [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2067", Justification = "Test-only packaging guard: instantiates DiagnosticAnalyzer types enumerated by the scan via Activator.CreateInstance; trimming could prune their constructors. Intentional and JIT-only (this host is never trimmed); behaviour-neutral.")]
    public void InternalAnalyzerAssembly_Hosts_DocCoverageRules()
    {
        // Symmetric companion: ensure REACTOR_DOC_001 still exists
        // (and lives in the internal-only assembly). Catches accidental
        // deletion of the analyzer itself.
        var @internal = typeof(XmlDocSummaryAnalyzer).Assembly;
        Assert.Equal("Reactor.Analyzers.Internal", @internal.GetName().Name);

        var docIds = @internal
            .GetTypes()
            .Where(t => !t.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(t))
            .Select(t => (DiagnosticAnalyzer)Activator.CreateInstance(t)!)
            .SelectMany(a => a.SupportedDiagnostics)
            .Select(d => d.Id)
            .Where(id => id.StartsWith("REACTOR_DOC_", StringComparison.Ordinal))
            .ToHashSet();

        Assert.Contains("REACTOR_DOC_001", docIds);
        Assert.Equal(@internal, typeof(FlyoutPlacementWriteAnalyzer).Assembly);
        Assert.Equal(new[] { "REACTOR_FLYOUT_001", "REACTOR_FLYOUT_002" },
            new FlyoutPlacementWriteAnalyzer().SupportedDiagnostics.Select(d => d.Id).OrderBy(id => id));
    }
}
