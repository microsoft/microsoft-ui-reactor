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

    // MSBuild reads environment variables as properties, and these rows assert defaults.
    static readonly string[] InheritedKnobs = ["Configuration", "ReactorSourceMap", "ReactorDiagnostics"];

    [Theory]
    // The reported case: an app that references Reactor and wires nothing itself, built with no
    // configuration, as a plain `dotnet build` or `dotnet run` does.
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", null, null, null, true)]
    // A library: most of chat's components, and so their call sites, live in Chat.UI.
    [InlineData("samples/apps/chat/Chat.UI/Chat.UI.csproj", "Debug", null, null, true)]
    // Used to wire the generator by hand; still exactly one reference.
    [InlineData("samples/apps/source-map-explorer/SourceMapExplorer.csproj", "Debug", null, null, true)]
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", "Release", null, null, false)]
    // What winapp passes for a Release or Native AOT DevTools run.
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", "Release", "ReactorDiagnostics=true", null, true)]
    // The same opt-in from the sample's project file, which this repo imports Reactor.targets
    // too early to see.
    [InlineData("samples/apps/minesweeper/Minesweeper.csproj", "Release", null, "ReactorDiagnostics=true", true)]
    // The XAML-only control app's opt-out holds even for a DevTools build, so no generated
    // module initializer loads Reactor.
    [InlineData("samples/TransitionComparison.Xaml/TransitionComparison.Xaml.csproj", "Release", "ReactorDiagnostics=true", null, false)]
    public void Generator_IsWiredTogetherWithItsConstant(
        string project, string? configuration, string? globalProperty, string? projectProperty, bool wired)
    {
        var (properties, generatorRefs) = Evaluate(project, configuration, globalProperty, projectProperty);

        if (projectProperty is not null)
        {
            // Positive control: the stand-in for the project file was imported.
            var (name, value) = Split(projectProperty);
            Assert.Equal(value, properties[name]);
        }
        Assert.Equal(wired ? 1 : 0, generatorRefs.Count);
        Assert.All(generatorRefs, r =>
        {
            Assert.Equal("Analyzer", r.OutputItemType);
            Assert.Equal("false", r.ReferenceOutputAssembly);
        });
        Assert.Equal(wired, properties["DefineConstants"].Split(';').Contains("REACTOR_SOURCEMAP"));
        Assert.Equal(wired, properties["InterceptorsNamespaces"].Split(';').Contains("Microsoft.UI.Reactor.Generated"));
    }

    static (Dictionary<string, string> Properties, List<(string OutputItemType, string ReferenceOutputAssembly)> GeneratorRefs)
        Evaluate(string project, string? configuration, string? globalProperty, string? projectProperty)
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
        foreach (var knob in InheritedKnobs) psi.Environment.Remove(knob);
        psi.ArgumentList.Add("msbuild");
        psi.ArgumentList.Add(Path.Join(root, project));
        psi.ArgumentList.Add("-nologo");
        if (configuration is not null) psi.ArgumentList.Add($"-p:Configuration={configuration}");
        psi.ArgumentList.Add("-p:Platform=x64");
        if (globalProperty is not null) psi.ArgumentList.Add($"-p:{globalProperty}");

        List<string> names = ["DefineConstants", "InterceptorsNamespaces"];
        string? standIn = null;
        if (projectProperty is not null)
        {
            // MSBuild imports CustomBeforeDirectoryBuildTargets after the project body and before
            // Directory.Build.targets, so a property set there behaves like one in the project file.
            var (name, value) = Split(projectProperty);
            standIn = Path.Join(Path.GetTempPath(), $"reactor-samples-sourcemap-{Guid.NewGuid():N}.targets");
            File.WriteAllText(standIn, $"<Project><PropertyGroup><{name}>{value}</{name}></PropertyGroup></Project>");
            psi.ArgumentList.Add($"-p:CustomBeforeDirectoryBuildTargets={standIn}");
            names.Add(name);
        }
        foreach (var name in names) psi.ArgumentList.Add($"-getProperty:{name}");
        psi.ArgumentList.Add("-getItem:ProjectReference");

        string stdout;
        try
        {
            using var process = Process.Start(psi)!;
            var stderr = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
            stdout = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            Assert.True(process.ExitCode == 0, $"dotnet msbuild failed ({process.ExitCode}):\n{stdout}\n{stderr.Result}");
        }
        finally
        {
            if (standIn is not null) File.Delete(standIn);
        }

        using var json = JsonDocument.Parse(stdout);
        var evaluated = json.RootElement.GetProperty("Properties");
        var properties = names.ToDictionary(static n => n, n => evaluated.GetProperty(n).GetString() ?? "");
        var generatorRefs = json.RootElement.GetProperty("Items").TryGetProperty("ProjectReference", out var references)
            ? references.EnumerateArray()
                .Where(static r => r.GetProperty("Identity").GetString()!.EndsWith(GeneratorProject, StringComparison.OrdinalIgnoreCase))
                .Select(static r => (Metadata(r, "OutputItemType"), Metadata(r, "ReferenceOutputAssembly")))
                .ToList()
            : [];
        return (properties, generatorRefs);
    }

    static (string Name, string Value) Split(string property)
    {
        var equals = property.IndexOf('=');
        return (property[..equals], property[(equals + 1)..]);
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
