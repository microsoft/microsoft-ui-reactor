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
    public void BundledRuntime_FollowsTheProcessArchitecture()
    {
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
    public void BlankEnvironmentVariable_CountsAsUnset()
    {
        Assert.Equal(CopilotRuntimeSource.Bundled, Resolve(BundledPair(NativeX64), environmentPath: "   ").Source);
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
}

/// <summary>
/// <c>mur loc translate</c> reports a missing or unstartable Copilot runtime once, up front,
/// instead of once per batch (issue #1133).
/// </summary>
[Collection("ConsoleTests")]
public class TranslateCommandRuntimeTests : IDisposable
{
    private readonly string _root = global::System.IO.Path.Combine(
        global::System.IO.Path.GetTempPath(), "mur-translate-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;

    public TranslateCommandRuntimeTests()
    {
        _source = global::System.IO.Path.Combine(_root, "Strings", "en-US");
        Directory.CreateDirectory(_source);
        foreach (var ns in new[] { "Resources", "Errors" })
        {
            File.WriteAllText(global::System.IO.Path.Combine(_source, ns + ".resw"), """
                <?xml version="1.0" encoding="utf-8"?>
                <root>
                  <data name="Greeting" xml:space="preserve"><value>Hello</value></data>
                </root>
                """);
        }
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void MissingRuntime_FailsBeforeTranslatingAnything()
    {
        var missing = new CopilotRuntimeResolution(CopilotRuntimeSource.Missing, null, [@"C:\nowhere"]);

        var (exitCode, _, stderr) = Capture(() =>
            TranslateCommand.Run(["--source", _source, "--target", "fr-FR"], () => missing));

        Assert.Equal(1, exitCode);
        Assert.Contains("none was found", stderr);
        Assert.False(Directory.Exists(global::System.IO.Path.Combine(_root, "Strings", "fr-FR")));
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
            provider, sourceFiles, "en-US", ["fr-FR", "de-DE"], global::System.IO.Path.Combine(_root, "Strings"),
            missingOnly: false, installed).GetAwaiter().GetResult());

        Assert.Equal(1, exitCode);
        Assert.Equal(1, calls);
        Assert.Single(stderr.Split('\n'), line => line.Contains("could not start the Copilot runtime"));
        Assert.Contains("protocol version mismatch", stderr);
        Assert.Contains(CopilotRuntimeLocator.EnvironmentVariable, stderr);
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
