using System.Runtime.InteropServices;

namespace Microsoft.UI.Reactor.Cli.Loc;

/// <summary>Where <see cref="CopilotRuntimeLocator"/> found the Copilot runtime.</summary>
internal enum CopilotRuntimeSource
{
    /// <summary>Bundled next to <c>mur</c> by GitHub.Copilot.SDK at build time.</summary>
    Bundled,
    /// <summary>The <c>COPILOT_CLI_PATH</c> environment variable.</summary>
    Environment,
    /// <summary>A standalone Copilot CLI in one of its fixed install locations.</summary>
    Installed,
    /// <summary>Nothing usable was found.</summary>
    Missing,
}

/// <param name="Source">Where the runtime came from.</param>
/// <param name="Path">The bundled runtime folder, or the CLI to launch; <c>null</c> when missing.</param>
/// <param name="Searched">Every location that was checked, for the missing-runtime diagnostic.</param>
/// <param name="Problem">Why an explicit <c>COPILOT_CLI_PATH</c> could not be used, if it could not.</param>
internal sealed record CopilotRuntimeResolution(
    CopilotRuntimeSource Source,
    string? Path,
    IReadOnlyList<string> Searched,
    string? Problem = null)
{
    /// <summary>The CLI to pass to the SDK explicitly, or <c>null</c> to let it use the bundled runtime.</summary>
    public string? ExplicitCliPath => Source is CopilotRuntimeSource.Environment or CopilotRuntimeSource.Installed ? Path : null;

    public string Describe() => Source switch
    {
        CopilotRuntimeSource.Bundled => $"bundled with mur ({Path})",
        CopilotRuntimeSource.Environment => $"{CopilotRuntimeLocator.EnvironmentVariable} ({Path})",
        CopilotRuntimeSource.Installed => $"installed Copilot CLI ({Path})",
        _ => "not found",
    };
}

/// <summary>
/// Finds the Copilot runtime that <c>mur loc translate</c> runs on (issue #1133).
/// </summary>
/// <remarks>
/// <para>
/// A <c>mur</c> built without network access, or with <c>CopilotSkipCliDownload=true</c> (as the
/// release pipelines do), has no runtime bundled under <c>runtimes/&lt;rid&gt;/native</c>. The SDK
/// then fails every request with "Copilot runtime wrapper not found". Resolving the runtime once,
/// up front, lets <c>mur</c> fall back to an installed Copilot CLI or fail with one actionable message.
/// </para>
/// <para>
/// Order: <c>COPILOT_CLI_PATH</c> (which the SDK itself also prefers over the bundled runtime), the
/// bundled runtime, then a standalone Copilot CLI in its fixed install locations. <c>PATH</c> is
/// never searched, so an unrelated <c>copilot.exe</c> earlier on <c>PATH</c> cannot be launched.
/// </para>
/// <para>
/// samples/apps/widget-creator/Services/CopilotSdkClient.cs has its own copy of the install
/// locations; keep the two in step when the SDK's layout or the Copilot CLI's install paths change.
/// </para>
/// </remarks>
internal static class CopilotRuntimeLocator
{
    public const string EnvironmentVariable = "COPILOT_CLI_PATH";

    // GitHub.Copilot.SDK's bundled layout (GetBundledRuntimeLaunch in the SDK's Client.cs).
    private const string RuntimeWrapper = "copilot-runtime.exe";
    private const string RuntimeNode = "runtime.node";
    private const string ExplicitCliMarker = ".copilot-explicit-cli";
    private const string CliBinary = "copilot.exe";

    public static CopilotRuntimeResolution Resolve() => Resolve(
        AppContext.BaseDirectory,
        System.Environment.GetEnvironmentVariable(EnvironmentVariable),
        // The SDK's GetPortableRid picks the bundled folder from the OS architecture, not the
        // process's, so an x64 mur under emulation on ARM64 still looks in win-arm64.
        RuntimeInformation.OSArchitecture,
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles),
        File.Exists);

    internal static CopilotRuntimeResolution Resolve(
        string baseDirectory,
        string? environmentPath,
        Architecture osArchitecture,
        string? localAppData,
        string? programFiles,
        Func<string, bool> fileExists)
    {
        // An explicit COPILOT_CLI_PATH is the user's choice, so a wrong one is reported
        // rather than silently replaced by whatever else happens to be installed. Only an
        // empty value counts as unset, as in the SDK, which would otherwise launch it as-is.
        if (!string.IsNullOrEmpty(environmentPath))
        {
            var path = environmentPath.Trim();
            string? problem = null;
            if (path.Length == 0)
                problem = $"{EnvironmentVariable} is set but blank.";
            // A relative value would resolve against the project being localized, so a
            // copilot.exe checked into that project could be launched.
            else if (!System.IO.Path.IsPathFullyQualified(path))
                problem = $"{EnvironmentVariable} is set to '{path}', which is not a full path.";
            else if (!fileExists(path))
                problem = $"{EnvironmentVariable} is set to '{path}', which does not exist.";

            return problem is null
                ? new(CopilotRuntimeSource.Environment, path, [path])
                : new(CopilotRuntimeSource.Missing, null, [path], problem);
        }

        var searched = new List<string>();
        var rid = osArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        var native = System.IO.Path.Join(baseDirectory, "runtimes", rid, "native");
        searched.Add(native);
        var hasWrapper = fileExists(System.IO.Path.Join(native, RuntimeWrapper));
        var hasRuntimeNode = fileExists(System.IO.Path.Join(native, RuntimeNode));
        // The SDK launches the marked explicit CLI only when neither runtime-pair file exists;
        // with just one of them it fails on the incomplete pair instead.
        var hasExplicitCli = !hasWrapper && !hasRuntimeNode
            && fileExists(System.IO.Path.Join(native, ExplicitCliMarker))
            && fileExists(System.IO.Path.Join(native, CliBinary));
        if ((hasWrapper && hasRuntimeNode) || hasExplicitCli)
            return new(CopilotRuntimeSource.Bundled, native, searched);

        foreach (var candidate in InstalledCliPaths(localAppData, programFiles))
        {
            searched.Add(candidate);
            if (fileExists(candidate))
                return new(CopilotRuntimeSource.Installed, candidate, searched);
        }

        return new(CopilotRuntimeSource.Missing, null, searched);
    }

    /// <summary>
    /// The standalone Copilot CLI's fixed install locations: the gh-managed copy, then the
    /// WinGet <c>GitHub.Copilot</c> command links (user scope, then machine scope).
    /// </summary>
    internal static IEnumerable<string> InstalledCliPaths(string? localAppData, string? programFiles)
    {
        if (!string.IsNullOrEmpty(localAppData))
        {
            yield return System.IO.Path.Join(localAppData, "GitHub CLI", "copilot", CliBinary);
            yield return System.IO.Path.Join(localAppData, "Microsoft", "WinGet", "Links", CliBinary);
        }
        if (!string.IsNullOrEmpty(programFiles))
            yield return System.IO.Path.Join(programFiles, "WinGet", "Links", CliBinary);
    }

    /// <summary>The message printed when the runtime was found but would not start.</summary>
    public static string FormatStartFailure(CopilotRuntimeResolution resolution, Exception error, string? expectedVersion)
    {
        var lines = new List<string>
        {
            $"Error: could not start the Copilot runtime ({resolution.Describe()}): {error.Message}",
        };
        var version = expectedVersion is null ? "" : $" {expectedVersion}";
        switch (resolution.Source)
        {
            case CopilotRuntimeSource.Environment:
                lines.Add($"  This mur was built for Copilot runtime{version}, and a Copilot CLI of another");
                lines.Add($"  version may not be compatible. Point {EnvironmentVariable} at a Copilot CLI{version},");
                lines.Add("  or unset it to use the runtime bundled with mur or an installed Copilot CLI.");
                break;
            case CopilotRuntimeSource.Installed:
                lines.Add($"  This mur was built for Copilot runtime{version}, and a Copilot CLI of another");
                lines.Add($"  version may not be compatible. Set {EnvironmentVariable} to the full path of a");
                lines.Add($"  Copilot CLI{version}. If you build mur from source, rebuilding it with network");
                lines.Add("  access bundles the matching runtime.");
                break;
        }
        return string.Join(System.Environment.NewLine, lines);
    }

    /// <summary>The Copilot runtime version this <c>mur</c> was built against, if recorded.</summary>
    public static string? ExpectedVersion =>
        typeof(CopilotRuntimeLocator).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), inherit: false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "CopilotCliVersion")?.Value;

    /// <summary>The one message <c>mur loc translate</c> prints when it has no runtime to run on.</summary>
    public static string FormatMissing(CopilotRuntimeResolution resolution)
    {
        var lines = new List<string>
        {
            "Error: mur loc translate needs the GitHub Copilot runtime, and none was found.",
        };
        if (resolution.Problem is not null)
        {
            lines.Add($"  {resolution.Problem}");
            lines.Add($"  Set {EnvironmentVariable} to the full path of a copilot.exe, or unset it to use the");
            lines.Add("  runtime bundled with mur or an installed Copilot CLI.");
        }
        else
        {
            lines.Add("  Release builds of mur don't bundle it, and neither does a mur built from source");
            lines.Add("  without network access. Fix it with one of:");
            lines.Add("    - Install the GitHub Copilot CLI: winget install GitHub.Copilot");
            lines.Add($"    - Set {EnvironmentVariable} to the full path of a copilot.exe");
            lines.Add("    - If you build mur from source, rebuild it with network access to bundle the runtime");
        }
        lines.Add("  Looked in:");
        lines.AddRange(resolution.Searched.Select(p => $"    {p}"));
        return string.Join(System.Environment.NewLine, lines);
    }
}
