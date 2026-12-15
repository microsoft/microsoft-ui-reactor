using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Reactor.Cli.Pack;
using Xunit;
using IO = global::System.IO;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Exercises the real core project's compiler inputs, analyzer attachment and diagnostic
/// configuration. The renamed Apply copy is the positive control for a silent guard.
/// </summary>
public sealed class FlyoutPlacementAnalyzerIntegrationTests
{
    [Fact]
    public async Task Real_Core_Compilation_Enables_The_Guard_And_Exempts_Only_Apply()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        var projectDir = IO.Path.Join(root, "src", "Reactor");
        // Stay under the project's editorconfig scope, but outside its Compile glob.
        var temp = IO.Path.Join(projectDir, "obj", $"flyout-guard-{Guid.NewGuid():N}");
        IO.Directory.CreateDirectory(temp);
        try
        {
            var inputsPath = IO.Path.Join(temp, "inputs.json");
#if DEBUG
            const string configuration = "Debug";
#else
            const string configuration = "Release";
#endif
            var evaluated = await Run(projectDir, [
                "msbuild", "Reactor.csproj", "-nologo", "-t:ResolveReferences;MarkupCompilePass1;Compile",
                $"-p:Configuration={configuration}", $"-p:Platform={RuntimeInformation.ProcessArchitecture}",
                "-p:BuildProjectReferences=false", "-p:SkipCompilerExecution=true",
                "-p:ProvideCommandLineArgs=true", "-p:SkipSignaturesGen=true", "-p:SkipReactorApiGen=true",
                // Force fresh compiler arguments even when the normal build is up to date.
                $"-p:NonExistentFile={IO.Path.Join(temp, "force-compile")}",
                "-getItem:CscCommandLineArgs", "-getProperty:RoslynTargetsPath",
                $"-getResultOutputFile:{inputsPath}"
            ]);
            Assert.True(evaluated.ExitCode == 0, evaluated.Output);
            using var inputs = JsonDocument.Parse(IO.File.ReadAllText(inputsPath));
            var arguments = inputs.RootElement.GetProperty("Items").GetProperty("CscCommandLineArgs")
                .EnumerateArray().Select(item => item.GetProperty("Identity").GetString()!).ToArray();
            Assert.Contains(arguments, arg => arg.StartsWith("/analyzer:", StringComparison.OrdinalIgnoreCase)
                && arg.TrimEnd('"').EndsWith("Reactor.Analyzers.Internal.dll", StringComparison.OrdinalIgnoreCase));
            var helperArgument = Assert.Single(arguments, arg => !arg.StartsWith('/')
                && IO.Path.GetFileName(arg.Trim('"')) == "FlyoutPlacement.cs");
            var helperPath = IO.Path.GetFullPath(helperArgument.Trim('"'), projectDir);
            var source = IO.File.ReadAllText(helperPath);
            var lines = IO.File.ReadAllLines(helperPath);
            var compiler = IO.Path.Join(inputs.RootElement.GetProperty("Properties")
                .GetProperty("RoslynTargetsPath").GetString(), "bincore", "csc.dll");

            var healthy = await Compile(arguments);
            Assert.True(healthy.ExitCode == 0, healthy.Output);
            Assert.Empty(healthy.ErrorLines);

            var probeSource = source.Replace("void Apply(", "void ApplyWithoutExemption(", StringComparison.Ordinal);
            Assert.NotEqual(source, probeSource);
            // Mirror paths and local configs so file-specific suppression applies to the copy too.
            var probeRoot = IO.Path.Join(temp, "source");
            var probePath = IO.Path.Join(probeRoot, IO.Path.GetRelativePath(root, helperPath));
            IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(probePath)!);
            IO.File.WriteAllText(probePath, probeSource);
            var probeArguments = arguments.Select(arg => arg == helperArgument ? $"\"{probePath}\"" : arg).ToList();
            foreach (var argument in arguments.Where(arg => arg.StartsWith("/analyzerconfig:", StringComparison.OrdinalIgnoreCase)))
            {
                var config = IO.Path.GetFullPath(argument["/analyzerconfig:".Length..].Trim('"'), projectDir);
                if (IO.Path.GetFileName(config) != ".editorconfig") continue;
                var relative = IO.Path.GetRelativePath(root, config);
                if (relative == ".." || relative.StartsWith(".." + IO.Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                var copy = IO.Path.Join(probeRoot, relative);
                IO.Directory.CreateDirectory(IO.Path.GetDirectoryName(copy)!);
                IO.File.Copy(config, copy);
                probeArguments.Add($"/analyzerconfig:\"{copy}\"");
            }
            var probe = await Compile(probeArguments);
            Assert.NotEqual(0, probe.ExitCode);
            Assert.Equal(2, probe.ErrorLines.Length);
            Assert.Contains(probe.ErrorLines, line => line.Contains("ClearValue(", StringComparison.Ordinal));
            Assert.Contains(probe.ErrorLines, line => line.Contains("flyout.Placement =", StringComparison.Ordinal));

            async Task<(int ExitCode, string Output, string[] ErrorLines)> Compile(IEnumerable<string> args)
            {
                var report = IO.Path.Join(temp, "diagnostics.sarif");
                // Redirect emissions only. Preserve actual references, generators, analyzers,
                // source files, NoWarn, editorconfig and skip-analyzer switches.
                string[] outputs = ["/out:", "/refout:", "/doc:", "/pdb:", "/errorlog:", "/generatedfilesout:"];
                var redirected = args.Where(arg => arg != "/noconfig"
                    && !outputs.Any(option => arg.StartsWith(option, StringComparison.OrdinalIgnoreCase))).ToList();
                redirected.Add($"/out:\"{IO.Path.Join(temp, "Microsoft.UI.Reactor.dll")}\"");
                redirected.Add($"/doc:\"{IO.Path.Join(temp, "Microsoft.UI.Reactor.xml")}\"");
                redirected.Add($"/errorlog:\"{report}\",version=2.1");
                var response = IO.Path.Join(temp, "compile.rsp");
                IO.File.WriteAllLines(response, redirected);
                var result = await Run(projectDir, ["exec", compiler, "/noconfig", "@" + response]);
                Assert.True(IO.File.Exists(report), result.Output);
                using var json = JsonDocument.Parse(IO.File.ReadAllText(report));
                var errors = json.RootElement.GetProperty("runs").EnumerateArray()
                    .SelectMany(run => run.GetProperty("results").EnumerateArray())
                    .Where(error => error.GetProperty("ruleId").GetString() == "REACTOR_FLYOUT_001"
                        && error.GetProperty("level").GetString() == "error"
                        && (!error.TryGetProperty("suppressions", out var suppressions) || suppressions.GetArrayLength() == 0))
                    .Select(error =>
                    {
                        var location = error.GetProperty("locations")[0].GetProperty("physicalLocation");
                        Assert.EndsWith("/FlyoutPlacement.cs", location.GetProperty("artifactLocation").GetProperty("uri").GetString());
                        return lines[location.GetProperty("region").GetProperty("startLine").GetInt32() - 1];
                    }).ToArray();
                return (result.ExitCode, result.Output, errors);
            }
        }
        finally
        {
            IO.Directory.Delete(temp, recursive: true);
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
