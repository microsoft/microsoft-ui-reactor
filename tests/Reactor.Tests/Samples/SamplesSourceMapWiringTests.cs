using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Samples;

/// <summary>
/// Spec 010 source mapping for samples built from source. Samples reference Reactor by
/// project, so the generator a package consumer gets from the nupkg is wired for every sample
/// by <c>samples/Directory.Build.targets</c> instead. CI builds the samples in Release, where
/// source mapping is off, so nothing else notices when that wiring breaks: the samples still
/// build, and DevTools just stops showing which line created each element.
///
/// <para>Evaluates real sample projects with <c>dotnet msbuild -getProperty / -getItem</c>.
/// The generator reference, <c>REACTOR_SOURCEMAP</c> and the interceptor namespace are
/// asserted together, because each is only correct alongside the other two.</para>
/// </summary>
public sealed class SamplesSourceMapWiringTests
{
    const string GeneratorProject = "Reactor.SourceMap.Generator.csproj";

    [Theory]
    // The reported case: an app that references Reactor and wires nothing itself.
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", "Debug", true)]
    // A library: chat's components, and so its call sites, live in Chat.UI.
    [InlineData("samples/apps/chat/Chat.UI/Chat.UI.csproj", "Debug", true)]
    // Used to wire the generator by hand; still exactly one reference.
    [InlineData("samples/apps/source-map-explorer/SourceMapExplorer.csproj", "Debug", true)]
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", "Release", false)]
    // The XAML-only control app opts out, so no generated module initializer loads Reactor.
    [InlineData("samples/TransitionComparison.Xaml/TransitionComparison.Xaml.csproj", "Debug", false)]
    public void Generator_IsWiredTogetherWithItsConstant(string project, string configuration, bool wired)
    {
        var (defineConstants, interceptorsNamespaces, generatorRefs) = Evaluate(project, configuration);

        Assert.Equal(wired ? 1 : 0, generatorRefs.Count);
        Assert.All(generatorRefs, r =>
        {
            Assert.Equal("Analyzer", r.OutputItemType);
            Assert.Equal("false", r.ReferenceOutputAssembly);
        });
        Assert.Equal(wired, defineConstants.Split(';').Contains("REACTOR_SOURCEMAP"));
        Assert.Equal(wired, interceptorsNamespaces.Split(';').Contains("Microsoft.UI.Reactor.Generated"));
    }

    static (string DefineConstants, string InterceptorsNamespaces, List<(string OutputItemType, string ReferenceOutputAssembly)> GeneratorRefs)
        Evaluate(string project, string configuration)
    {
        var root = RepoRoot();
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            // The repo root's global.json selects the SDK the samples build with.
            WorkingDirectory = root,
        };
        psi.ArgumentList.Add("msbuild");
        psi.ArgumentList.Add(Path.Join(root, project));
        psi.ArgumentList.Add("-nologo");
        psi.ArgumentList.Add($"-p:Configuration={configuration}");
        psi.ArgumentList.Add("-p:Platform=x64");
        psi.ArgumentList.Add("-getProperty:DefineConstants");
        psi.ArgumentList.Add("-getProperty:InterceptorsNamespaces");
        psi.ArgumentList.Add("-getItem:ProjectReference");

        using var process = Process.Start(psi)!;
        var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed ({process.ExitCode}):\n{stdout}\n{stderr.Result}");

        using var json = JsonDocument.Parse(stdout);
        var properties = json.RootElement.GetProperty("Properties");
        var generatorRefs = json.RootElement.GetProperty("Items").TryGetProperty("ProjectReference", out var references)
            ? references.EnumerateArray()
                .Where(static r => r.GetProperty("Identity").GetString()!.EndsWith(GeneratorProject, StringComparison.OrdinalIgnoreCase))
                .Select(static r => (Metadata(r, "OutputItemType"), Metadata(r, "ReferenceOutputAssembly")))
                .ToList()
            : [];
        return (
            properties.GetProperty("DefineConstants").GetString() ?? "",
            properties.GetProperty("InterceptorsNamespaces").GetString() ?? "",
            generatorRefs);
    }

    static string Metadata(JsonElement item, string name)
        => item.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Join(dir, "Reactor.slnx"))) return dir;
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("Could not locate repo root (Reactor.slnx) from " + AppContext.BaseDirectory);
    }
}
