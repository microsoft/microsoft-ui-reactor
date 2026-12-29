using CpuArchitecture = System.Runtime.InteropServices.Architecture;
using Microsoft.UI.Reactor.Cli.Loc;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Localization;

/// <summary>
/// How <c>mur loc translate</c> finds its Copilot runtime when <c>mur</c> may have been
/// built without one bundled (issue #1133).
/// </summary>
public class CopilotRuntimeLocatorTests
{
    private const string BaseDir = @"C:\tools\mur";
    private const string LocalAppData = @"C:\Users\u\AppData\Local";
    private const string ProgramFiles = @"C:\Program Files";

    private static readonly string NativeX64 = global::System.IO.Path.Join(BaseDir, "runtimes", "win-x64", "native");
    private static readonly string GhManaged = global::System.IO.Path.Join(LocalAppData, "GitHub CLI", "copilot", "copilot.exe");
    private static readonly string WinGetUser = global::System.IO.Path.Join(LocalAppData, "Microsoft", "WinGet", "Links", "copilot.exe");
    private static readonly string WinGetMachine = global::System.IO.Path.Join(ProgramFiles, "WinGet", "Links", "copilot.exe");

    private static CopilotRuntimeResolution Resolve(
        IEnumerable<string> existing,
        string? environmentPath = null,
        CpuArchitecture architecture = CpuArchitecture.X64)
    {
        var files = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        return CopilotRuntimeLocator.Resolve(BaseDir, environmentPath, architecture, LocalAppData, ProgramFiles, files.Contains);
    }

    private static string[] BundledPair(string native) =>
        [global::System.IO.Path.Join(native, "copilot-runtime.exe"), global::System.IO.Path.Join(native, "runtime.node")];

    [Fact]
    public void BundledRuntimePair_IsUsedWithoutAnExplicitPath()
    {
        var result = Resolve([.. BundledPair(NativeX64), WinGetUser]);

        Assert.Equal(CopilotRuntimeSource.Bundled, result.Source);
        Assert.Equal(NativeX64, result.Path);
        Assert.Null(result.ExplicitCliPath);
    }

    [Fact]
    public void BundledRuntime_FollowsTheOsArchitecture()
    {
        // Resolve() passes RuntimeInformation.OSArchitecture, matching the SDK's GetPortableRid.
        var nativeArm64 = global::System.IO.Path.Join(BaseDir, "runtimes", "win-arm64", "native");

        Assert.Equal(CopilotRuntimeSource.Bundled, Resolve(BundledPair(nativeArm64), architecture: CpuArchitecture.Arm64).Source);
        Assert.Equal(CopilotRuntimeSource.Missing, Resolve(BundledPair(nativeArm64), architecture: CpuArchitecture.X64).Source);
    }

    [Fact]
    public void BundledExplicitCli_CountsAsBundled()
    {
        var result = Resolve([
            global::System.IO.Path.Join(NativeX64, ".copilot-explicit-cli"),
            global::System.IO.Path.Join(NativeX64, "copilot.exe"),
        ]);

        Assert.Equal(CopilotRuntimeSource.Bundled, result.Source);
    }

    [Theory]
    [InlineData("copilot-runtime.exe")]
    [InlineData("runtime.node")]
    public void ExplicitCliNextToHalfARuntimePair_IsNotBundled(string halfOfPair)
    {
        // The SDK would fail on the incomplete pair, so a usable installed CLI must win.
        var result = Resolve([
            global::System.IO.Path.Join(NativeX64, ".copilot-explicit-cli"),
            global::System.IO.Path.Join(NativeX64, "copilot.exe"),
            global::System.IO.Path.Join(NativeX64, halfOfPair),
            WinGetUser,
        ]);

        Assert.Equal(CopilotRuntimeSource.Installed, result.Source);
    }

    [Fact]
    public void IncompleteBundle_FallsBackToAnInstalledCli()
    {
        // copilot.exe alone, without the explicit-CLI marker, is not something the SDK launches.
        var result = Resolve([
            global::System.IO.Path.Join(NativeX64, "copilot-runtime.exe"),
            global::System.IO.Path.Join(NativeX64, "copilot.exe"),
            WinGetUser,
        ]);

        Assert.Equal(CopilotRuntimeSource.Installed, result.Source);
        Assert.Equal(WinGetUser, result.ExplicitCliPath);
    }

    [Fact]
    public void InstalledCli_PrefersGhManaged_ThenWinGetUser_ThenWinGetMachine()
    {
        Assert.Equal(GhManaged, Resolve([GhManaged, WinGetUser, WinGetMachine]).Path);
        Assert.Equal(WinGetUser, Resolve([WinGetUser, WinGetMachine]).Path);
        Assert.Equal(WinGetMachine, Resolve([WinGetMachine]).Path);
    }

    [Fact]
    public void EnvironmentVariable_WinsOverBundledAndInstalled()
    {
        const string custom = @"D:\copilot\copilot.exe";
        var result = Resolve([.. BundledPair(NativeX64), WinGetUser, custom], environmentPath: $"  {custom} ");

        Assert.Equal(CopilotRuntimeSource.Environment, result.Source);
        Assert.Equal(custom, result.ExplicitCliPath);
    }

    [Fact]
    public void EnvironmentVariable_PointingNowhere_IsReported_NotReplaced()
    {
        var result = Resolve([.. BundledPair(NativeX64), WinGetUser], environmentPath: @"D:\gone\copilot.exe");

        Assert.Equal(CopilotRuntimeSource.Missing, result.Source);
        Assert.Contains(@"D:\gone\copilot.exe", result.Problem);
        Assert.Contains(@"D:\gone\copilot.exe", CopilotRuntimeLocator.FormatMissing(result));
    }

    [Fact]
    public void EmptyEnvironmentVariable_CountsAsUnset()
    {
        Assert.Equal(CopilotRuntimeSource.Bundled, Resolve(BundledPair(NativeX64), environmentPath: "").Source);
    }

    [Fact]
    public void BlankEnvironmentVariable_IsReported()
    {
        // The SDK treats only an empty value as unset and would try to launch "   ".
        var result = Resolve([.. BundledPair(NativeX64), WinGetUser], environmentPath: "   ");

        Assert.Equal(CopilotRuntimeSource.Missing, result.Source);
        Assert.Contains("blank", result.Problem);
    }

    [Theory]
    [InlineData("copilot.exe")]
    [InlineData(@"tools\copilot.exe")]
    [InlineData("copilot")]
    public void RelativeEnvironmentVariable_IsReported_EvenWhenItExists(string relative)
    {
        // Relative to the project being localized, so a checked-in copilot.exe could be launched.
        var result = Resolve([relative, .. BundledPair(NativeX64)], environmentPath: relative);

        Assert.Equal(CopilotRuntimeSource.Missing, result.Source);
        Assert.Contains("not a full path", result.Problem);
    }

    [Fact]
    public void NothingFound_SearchesOnlyTheFixedLocations_AndSaysHowToFixIt()
    {
        var result = Resolve([]);

        Assert.Equal(CopilotRuntimeSource.Missing, result.Source);
        // A fixed list, never PATH: an unrelated copilot.exe on PATH must not be launched.
        Assert.Equal([NativeX64, GhManaged, WinGetUser, WinGetMachine], result.Searched);

        var message = CopilotRuntimeLocator.FormatMissing(result);
        Assert.Contains("winget install GitHub.Copilot", message);
        Assert.Contains(CopilotRuntimeLocator.EnvironmentVariable, message);
        Assert.All(result.Searched, path => Assert.Contains(path, message));
    }

    [Fact]
    public void ExpectedVersion_IsTheRuntimeVersionTheSdkBundles()
    {
        // Stamped from the SDK's $(CopilotCliVersion) by Reactor.Cli.csproj.
        Assert.Matches(@"^\d+\.\d+\.\d+", CopilotRuntimeLocator.ExpectedVersion);
    }

    [Fact]
    public void StartFailureAdvice_DependsOnWhereTheRuntimeCameFrom()
    {
        var error = new InvalidOperationException("protocol version mismatch");
        string Advice(CopilotRuntimeSource source) => CopilotRuntimeLocator.FormatStartFailure(
            new CopilotRuntimeResolution(source, @"C:\cli\copilot.exe", []), error, "1.2.3");

        // COPILOT_CLI_PATH overrides the bundled runtime, so rebuilding mur cannot help.
        Assert.Contains("unset it", Advice(CopilotRuntimeSource.Environment));
        Assert.DoesNotContain("rebuild", Advice(CopilotRuntimeSource.Environment), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Copilot CLI 1.2.3", Advice(CopilotRuntimeSource.Installed));
        Assert.Contains("If you build mur from source", Advice(CopilotRuntimeSource.Installed));
        Assert.DoesNotContain("1.2.3", Advice(CopilotRuntimeSource.Bundled));
    }
}

/// <summary>The <c>mur doctor</c> line for the runtime <c>mur loc translate</c> uses (issue #1133).</summary>
public class DoctorTranslateRuntimeCheckTests
{
    [Fact]
    public void Missing_WarnsWithAFix()
    {
        var (ok, detail) = Microsoft.UI.Reactor.Cli.Doctor.DoctorCommand.TranslateRuntimeCheck(
            new CopilotRuntimeResolution(CopilotRuntimeSource.Missing, null, []), "1.2.3");

        Assert.False(ok);
        Assert.Contains("winget install GitHub.Copilot", detail);
    }

    [Fact]
    public void BadEnvironmentVariable_WarnsWithTheProblemAndAFix()
    {
        var (ok, detail) = Microsoft.UI.Reactor.Cli.Doctor.DoctorCommand.TranslateRuntimeCheck(
            new CopilotRuntimeResolution(CopilotRuntimeSource.Missing, null, [], "COPILOT_CLI_PATH is set to 'x'."), "1.2.3");

        Assert.False(ok);
        Assert.StartsWith("COPILOT_CLI_PATH is set to 'x'.", detail);
        Assert.Contains("unset it", detail);
    }

    [Fact]
    public void InstalledCli_NamesTheVersionMurWasBuiltFor_BundledDoesNot()
    {
        var installed = Microsoft.UI.Reactor.Cli.Doctor.DoctorCommand.TranslateRuntimeCheck(
            new CopilotRuntimeResolution(CopilotRuntimeSource.Installed, @"C:\cli\copilot.exe", []), "1.2.3");
        var bundled = Microsoft.UI.Reactor.Cli.Doctor.DoctorCommand.TranslateRuntimeCheck(
            new CopilotRuntimeResolution(CopilotRuntimeSource.Bundled, @"C:\mur\runtimes\win-x64\native", []), "1.2.3");

        Assert.True(installed.Ok);
        Assert.Contains(@"C:\cli\copilot.exe", installed.Detail);
        Assert.Contains("built for Copilot runtime 1.2.3", installed.Detail);
        Assert.True(bundled.Ok);
        Assert.DoesNotContain("1.2.3", bundled.Detail);
    }
}

/// <summary>
/// <c>mur loc translate</c> reports a missing or unstartable Copilot runtime once, up front,
/// instead of once per batch (issue #1133).
/// </summary>
[Collection("ConsoleTests")]
public class TranslateCommandRuntimeTests : IDisposable
{
    private readonly string _root = global::System.IO.Path.Join(
        global::System.IO.Path.GetTempPath(), "mur-translate-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;

    public TranslateCommandRuntimeTests()
    {
        _source = global::System.IO.Path.Join(_root, "Strings", "en-US");
        Directory.CreateDirectory(_source);
        foreach (var ns in new[] { "Resources", "Errors" })
        {
            File.WriteAllText(global::System.IO.Path.Join(_source, ns + ".resw"), """
                <?xml version="1.0" encoding="utf-8"?>
                <root>
                  <data name="Greeting" xml:space="preserve"><value>Hello</value></data>
                </root>
                """);
        }
    }

    public void Dispose()
    {
        // Best-effort cleanup of a temp folder: a leftover one must not fail the test.
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException ex) { TestContext.Current.SendDiagnosticMessage($"Could not delete {_root}: {ex.Message}"); }
    }

    [Fact]
    public void MissingRuntime_FailsOnceBeforeTranslatingAnything()
    {
        var missing = new CopilotRuntimeResolution(CopilotRuntimeSource.Missing, null, [@"C:\nowhere"]);
        var created = 0;

        var (exitCode, _, stderr) = Capture(() => TranslateCommand.Run(
            ["--source", _source, "--target", "fr-FR,de-DE"], () => missing,
            (_, _) => { created++; return new MockTranslationProvider(); }));

        Assert.Equal(1, exitCode);
        Assert.Equal(0, created);
        Assert.Single(stderr.Split('\n'), line => line.Contains("none was found"));
        Assert.DoesNotContain(
            Directory.GetFiles(global::System.IO.Path.Join(_root, "Strings"), "*.resw", SearchOption.AllDirectories),
            f => !f.StartsWith(_source, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NothingToTranslate_SucceedsWithoutARuntime()
    {
        // A no-op run (here --missing-only against a fully translated locale) never needs Copilot.
        var target = global::System.IO.Path.Join(_root, "Strings", "fr-FR");
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(_source))
            File.Copy(file, global::System.IO.Path.Join(target, global::System.IO.Path.GetFileName(file)));
        var resolved = 0;

        var (exitCode, _, stderr) = Capture(() => TranslateCommand.Run(
            ["--source", _source, "--target", "fr-FR", "--missing-only"],
            () => { resolved++; return new CopilotRuntimeResolution(CopilotRuntimeSource.Missing, null, []); }));

        Assert.Equal(0, exitCode);
        Assert.Equal(0, resolved);
        Assert.DoesNotContain("none was found", stderr);
    }

    [Fact]
    public void RuntimeThatWillNotStart_IsReportedOnce_AndStopsTheRun()
    {
        var calls = 0;
        var provider = new ThrowingProvider(() =>
        {
            calls++;
            throw new CopilotRuntimeStartException(new InvalidOperationException("protocol version mismatch"));
        });
        var installed = new CopilotRuntimeResolution(CopilotRuntimeSource.Installed, @"C:\cli\copilot.exe", []);
        var sourceFiles = ReswReader.ReadLocale(_source);

        var (exitCode, _, stderr) = Capture(() => TranslateCommand.RunAsync(
            provider, sourceFiles, "en-US", ["fr-FR", "de-DE"], global::System.IO.Path.Join(_root, "Strings"),
            missingOnly: false, installed).GetAwaiter().GetResult());

        Assert.Equal(1, exitCode);
        Assert.Equal(1, calls);
        Assert.Single(stderr.Split('\n'), line => line.Contains("could not start the Copilot runtime"));
        Assert.Contains("protocol version mismatch", stderr);
        Assert.Contains(CopilotRuntimeLocator.EnvironmentVariable, stderr);
    }

    [Fact]
    public void UnavailableModel_IsReportedOnce_AndStopsTheRun()
    {
        var calls = 0;
        var provider = new ThrowingProvider(() =>
        {
            calls++;
            throw new CopilotModelUnavailableException("gpt-5.4-mini", "COPILOT_MODEL");
        });
        var bundled = new CopilotRuntimeResolution(CopilotRuntimeSource.Bundled, @"C:\mur", []);

        var (exitCode, _, stderr) = Capture(() => TranslateCommand.RunAsync(
            provider, ReswReader.ReadLocale(_source), "en-US", ["fr-FR", "de-DE"],
            global::System.IO.Path.Join(_root, "Strings"), missingOnly: false, bundled).GetAwaiter().GetResult());

        Assert.Equal(1, exitCode);
        Assert.Equal(1, calls);
        var line = Assert.Single(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("gpt-5.4-mini", line);
        Assert.Contains("--model", line);
    }

    [Theory]
    [InlineData("Execution failed: Model \"gpt-5.4-mini\" is not available.", true)]
    [InlineData("Execution failed: Model \"other\" is not available.", false)]
    [InlineData("Service is not available.", false)]
    [InlineData(null, false)]
    public void UnavailableModel_IsRecognizedFromCopilotsMessage(string? message, bool expected) =>
        Assert.Equal(expected, CopilotModelUnavailableException.Matches(message, "gpt-5.4-mini"));

    [Theory]
    [InlineData("Installed", @"C:\cli\copilot.exe", @"C:\cli\copilot.exe")]
    [InlineData("Environment", @"D:\copilot.exe", @"D:\copilot.exe")]
    [InlineData("Bundled", @"C:\mur\runtimes\win-x64\native", null)]
    public void ProviderIsGivenTheResolvedCli_OnlyWhenNotBundled(string source, string path, string? expected)
    {
        var resolution = new CopilotRuntimeResolution(Enum.Parse<CopilotRuntimeSource>(source), path, []);
        string? given = "unset";

        var (exitCode, _, _) = Capture(() => TranslateCommand.Run(
            ["--source", _source, "--target", "fr-FR"], () => resolution,
            (_, cliPath) => { given = cliPath; return new MockTranslationProvider(); }));

        Assert.Equal(0, exitCode);
        Assert.Equal(expected, given);
    }

    [Fact]
    public async Task Provider_WrapsAFailedStart_AndLaunchesTheCliItWasGiven()
    {
        var missingCli = global::System.IO.Path.Join(_root, "no-such-dir", "copilot.exe");
        var provider = new CopilotTranslationProvider(cliPath: missingCli);
        var batch = new TranslationBatch
        {
            SourceLocale = "en-US",
            TargetLocale = "fr-FR",
            Entries = [new TranslationEntry { Key = "Greeting", Value = "Hello" }],
        };

        var ex = await Assert.ThrowsAsync<CopilotRuntimeStartException>(() => provider.TranslateAsync(batch, TestContext.Current.CancellationToken));
        Assert.Contains(missingCli, ex.InnerException!.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StartOrModelFailureAfterABatchRan_KeepsTheFinishedTranslations(bool modelUnavailable)
    {
        // 26 keys make two batches per locale; only the first locale's second batch fails.
        var bigSource = global::System.IO.Path.Join(_root, "Big", "en-US");
        Directory.CreateDirectory(bigSource);
        var data = string.Concat(Enumerable.Range(0, 26).Select(i =>
            $"<data name=\"Key{i:00}\" xml:space=\"preserve\"><value>Text {i}</value></data>"));
        File.WriteAllText(global::System.IO.Path.Join(bigSource, "Resources.resw"),
            $"<?xml version=\"1.0\" encoding=\"utf-8\"?><root>{data}</root>");
        var calls = 0;
        Exception failure = modelUnavailable
            ? new CopilotModelUnavailableException("gpt-6-luna", "the default")
            : new CopilotRuntimeStartException(new InvalidOperationException("spawn timed out"));
        var flaky = new MockTranslationProvider(batch => ++calls != 2
            ? new TranslationResult { Translations = batch.Entries.ToDictionary(e => e.Key, e => "translated " + e.Value) }
            : throw failure);
        var bundled = new CopilotRuntimeResolution(CopilotRuntimeSource.Bundled, @"C:\mur", []);
        var stringsDir = global::System.IO.Path.Join(_root, "Big");

        var (exitCode, _, stderr) = Capture(() => TranslateCommand.RunAsync(
            flaky, ReswReader.ReadLocale(bigSource), "en-US", ["fr-FR", "de-DE"], stringsDir,
            missingOnly: false, bundled).GetAwaiter().GetResult());

        Assert.Equal(1, exitCode);
        Assert.Equal(4, calls);
        Assert.DoesNotContain("could not start the Copilot runtime", stderr);
        Assert.Contains(failure.Message, stderr);
        Assert.Equal(25, Assert.Single(ReswReader.ReadLocale(global::System.IO.Path.Join(stringsDir, "fr-FR"))).Entries.Count);
        Assert.Equal(26, Assert.Single(ReswReader.ReadLocale(global::System.IO.Path.Join(stringsDir, "de-DE"))).Entries.Count);
    }

    private sealed class ThrowingProvider(Func<TranslationResult> translate) : ITranslationProvider
    {
        public string Name => "Throwing";

        public Task<TranslationResult> TranslateAsync(TranslationBatch batch, CancellationToken ct = default) =>
            Task.FromResult(translate());
    }

    private static (int ExitCode, string Stdout, string Stderr) Capture(Func<int> action)
    {
        var origOut = Console.Out;
        var origErr = Console.Error;
        using var outWriter = new StringWriter();
        using var errWriter = new StringWriter();
        Console.SetOut(outWriter);
        Console.SetError(errWriter);
        try
        {
            var exitCode = action();
            return (exitCode, outWriter.ToString(), errWriter.ToString());
        }
        finally
        {
            Console.SetOut(origOut);
            Console.SetError(origErr);
        }
    }
}
