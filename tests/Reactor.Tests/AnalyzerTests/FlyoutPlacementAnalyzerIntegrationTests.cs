using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Reactor.Cli.Pack;
using Xunit;
using IO = global::System.IO;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Checks that the real core project attaches and enables the internal analyzer.
/// The normal core build enforces its non-configurable error diagnostics.
/// </summary>
public sealed class FlyoutPlacementAnalyzerIntegrationTests
{
    [Fact]
    public async Task Real_Core_Project_Attaches_And_Enables_The_Internal_Analyzer()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        var projectDir = IO.Path.Join(root, "src", "Reactor");
        var resultPath = IO.Path.Join(IO.Path.GetTempPath(), $"reactor-flyout-analyzers-{Guid.NewGuid():N}.json");
        try
        {
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            var evaluated = await Run(projectDir, [
                "msbuild", "Reactor.csproj", "-nologo", "-t:ResolveReferences",
                $"-p:Configuration={configuration}", $"-p:Platform={RuntimeInformation.ProcessArchitecture}",
                "-p:BuildProjectReferences=false", "-getItem:Analyzer",
                "-getProperty:RunAnalyzers,RunAnalyzersDuringBuild",
                $"-getResultOutputFile:{resultPath}"
            ]);
            Assert.True(evaluated.ExitCode == 0, evaluated.Output);
            using var inputs = JsonDocument.Parse(IO.File.ReadAllText(resultPath));
            var analyzers = inputs.RootElement.GetProperty("Items").GetProperty("Analyzer")
                .EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!).ToArray();
            Assert.Contains(analyzers, path => string.Equals(IO.Path.GetFileName(path),
                "Reactor.Analyzers.Internal.dll", StringComparison.OrdinalIgnoreCase));
            var properties = inputs.RootElement.GetProperty("Properties");
            var runAnalyzers = properties.GetProperty("RunAnalyzers").GetString();
            var runDuringBuild = properties.GetProperty("RunAnalyzersDuringBuild").GetString();
            // The SDK consults RunAnalyzersDuringBuild only when RunAnalyzers is unset.
            var disabled = string.Equals(runAnalyzers, "false", StringComparison.OrdinalIgnoreCase)
                || (string.IsNullOrEmpty(runAnalyzers) && string.Equals(runDuringBuild, "false", StringComparison.OrdinalIgnoreCase));
            Assert.False(disabled, $"RunAnalyzers='{runAnalyzers}', RunAnalyzersDuringBuild='{runDuringBuild}' disable the internal analyzer.");
        }
        finally
        {
            IO.File.Delete(resultPath);
        }
    }

    private static async Task<(int ExitCode, string Output)> Run(string projectDir, string[] arguments)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = projectDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, await stdout + await stderr);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }
}
