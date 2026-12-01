// `mur doctor` — diagnose a Reactor developer install.
//
// Verifies the prerequisites and post-bootstrap state that getting-started.md
// depends on. Prints a one-line PASS / WARN / FAIL per check and exits non-zero
// only when there are FAILs — WARNs (e.g. missing-template-enumeration or a
// stale-looking checkout) still exit 0 since the install is usable. Designed
// to be the first thing a confused user runs after `dotnet new reactor`
// fails — every FAIL prints a copy-pasteable next step.
//
// Checks (in order):
//   1. .NET SDK >= 10
//   2. `mur` itself: global-tool install or PATH-resolved bin-mirror; with
//      --verbose, also the resolved version string
//   3. Repo-checkout discovery (warns if not inside a Reactor source checkout,
//      and skips the three `local-nupkgs/` checks below)
//   4. local-nupkgs/Microsoft.UI.Reactor.<ver>.nupkg present (framework)
//   5. local-nupkgs/Microsoft.UI.Reactor.Advanced.<ver>.nupkg present
//      (warn-only — opt-in Win2D canvas package)
//   6. The Windows App SDK `dotnet new` template pack is registered, which is
//      what provides `dotnet new reactor` (always runs — does not depend on
//      the repo checkout being found)
//   7. The Copilot runtime `mur loc translate` will use (warn-only — release
//      builds of mur don't bundle it, and it falls back to an installed CLI)
//   8. Claude plugin at ~/.claude/plugins/reactor (informational only; not
//      every developer uses Claude Code)

using System.Diagnostics;
using Microsoft.UI.Reactor.Cli.Pack;
using Microsoft.UI.Reactor.Cli.Templates;

namespace Microsoft.UI.Reactor.Cli.Doctor;

public static class DoctorCommand
{
    public static int Run(string[] args)
    {
        var verbose = args.Contains("--verbose") || args.Contains("-v");
        var failures = 0;
        var warnings = 0;

        Console.WriteLine("mur doctor — checking your Reactor install");
        Console.WriteLine();

        // 1. .NET SDK
        var sdks = GetDotnetSdks();
        if (sdks is null)
        {
            Fail("dotnet SDK", "`dotnet` not found on PATH. Install .NET 10+: https://dotnet.microsoft.com/download");
            failures++;
        }
        else
        {
            var has10 = sdks.Any(v => v.Major >= 10);
            if (has10)
            {
                var newest = sdks.Max()!;
                Pass(".NET SDK", $"{newest} installed");
            }
            else
            {
                var newest = sdks.Count > 0 ? sdks.Max()!.ToString() : "(none)";
                Fail(".NET SDK", $"latest installed is {newest}; Reactor requires .NET 10+. https://dotnet.microsoft.com/download");
                failures++;
            }
        }

        // 2. mur location and version
        var murCmd = ResolveCommand("mur");
        var globalTool = IsGlobalToolInstalled();
        if (murCmd is null && !globalTool)
        {
            Fail("mur on PATH", "`mur` is not resolvable. Run ./bootstrap.ps1 from the repo root.");
            failures++;
        }
        else
        {
            var kind = globalTool ? "global tool" : "PATH";
            var loc = murCmd ?? "(global tool)";
            Pass("mur installed", $"{kind} — {loc}");
            if (verbose)
            {
                var ver = TryGetMurVersion();
                if (ver is not null) Console.WriteLine($"           version: {ver}");
            }
        }

        // 3. local-nupkgs feed
        var repoRoot = RepoRootFinder.FindRepoRoot(Directory.GetCurrentDirectory())
                    ?? RepoRootFinder.FindRepoRoot();
        if (repoRoot is null)
        {
            Warn("repo checkout", "not running inside a Reactor source checkout — skipping local-feed checks (the `dotnet new` template check below still runs)");
            warnings++;
        }
        else
        {
            var feed = Path.Combine(repoRoot, "local-nupkgs");
            var frameworkNupkg = Path.Combine(feed, $"Microsoft.UI.Reactor.{PackLocalCommand.DefaultLocalVersion}.nupkg");
            // Path.GetFileName guards Path.Combine against accidentally dropping `feed`
            // if the version constant ever picks up a path separator. Today
            // DefaultLocalVersion is the literal "0.0.0-local" so this is purely defensive.
            var advancedFileName = $"Microsoft.UI.Reactor.Advanced.{PackLocalCommand.DefaultLocalVersion}.nupkg";
            var advancedNupkg = Path.Combine(feed, Path.GetFileName(advancedFileName));

            if (!File.Exists(frameworkNupkg))
            {
                Fail("local Reactor nupkg", $"missing {frameworkNupkg}. Run `mur pack-local` (or `mur upgrade`).");
                failures++;
            }
            else
            {
                Pass("local Reactor nupkg", $"{Path.GetFileName(frameworkNupkg)} ({FormatAge(File.GetLastWriteTimeUtc(frameworkNupkg))})");
            }

            // Microsoft.UI.Reactor.Advanced is opt-in (Win2D canvases) — apps that don't
            // reference it restore fine without this nupkg. But `mur pack-local` always
            // produces it alongside the framework, so a missing/stale Advanced nupkg
            // means the local feed is out of sync with what consumers like
            // samples/apps/particle-storm/ expect to resolve.
            if (!File.Exists(advancedNupkg))
            {
                Warn("local Advanced nupkg", $"missing {advancedNupkg}. Run `mur pack-local` if you (or any sample) reference `Microsoft.UI.Reactor.Advanced` for Win2D canvases.");
                warnings++;
            }
            else
            {
                Pass("local Advanced nupkg", $"{Path.GetFileName(advancedNupkg)} ({FormatAge(File.GetLastWriteTimeUtc(advancedNupkg))})");
            }
        }

        // 4. `dotnet new reactor` templates (Windows App SDK template pack).
        //    Probe the template short name, not just the package id: the pack
        //    shipped versions that predate the Reactor templates, so a package-id
        //    check reports PASS while `dotnet new reactor` fails.
        var templatesAvailable = WinAppSdkTemplates.AreTemplatesAvailable();
        if (templatesAvailable is null)
        {
            Warn("dotnet new template", "could not enumerate `dotnet new` templates");
            warnings++;
        }
        else if (templatesAvailable.Value)
        {
            var ver = WinAppSdkTemplates.GetInstalledVersion();
            var detail = ver is null
                ? $"`dotnet new {WinAppSdkTemplates.BlankShortName}` available"
                : $"`dotnet new {WinAppSdkTemplates.BlankShortName}` available ({WinAppSdkTemplates.PackageId} {ver})";
            Pass("dotnet new template", detail);
        }
        else
        {
            // The short name is absent — but is the pack there at all? A null
            // here means the installed-package list could not be read, which is a
            // probe failure, not evidence the pack is missing. Reporting "not
            // registered" then sends the developer to reinstall something that
            // may already be fine. Mirrors TemplatesCommand.StatusExitCode.
            var packageInstalled = WinAppSdkTemplates.IsPackageInstalled();
            if (packageInstalled is null)
            {
                Warn("dotnet new template",
                    $"`dotnet new {WinAppSdkTemplates.BlankShortName}` did not resolve, and the installed-package " +
                    "list could not be read — so whether the pack is present is unknown. Check with `mur templates status`.");
                warnings++;
            }
            else if (packageInstalled.Value)
            {
                // Installed, but this version doesn't carry the Reactor templates.
                // Distinct remediation from "not installed", so say so explicitly.
                var ver = WinAppSdkTemplates.GetInstalledVersion() ?? "(unknown)";
                Fail("dotnet new template",
                    $"{WinAppSdkTemplates.PackageId} {ver} is installed but does not provide `dotnet new {WinAppSdkTemplates.BlankShortName}`. " +
                    $"Update to a version that ships the Reactor templates: `winapp new --list --template-version latest`.");
                failures++;
            }
            else
            {
                Fail("dotnet new template", $"{WinAppSdkTemplates.PackageId} not registered, so `dotnet new {WinAppSdkTemplates.BlankShortName}` is unavailable. Run `./bootstrap.ps1`, or install the pack with `winapp new --list`.");
                failures++;
            }
        }

        // 5. Copilot runtime for `mur loc translate`. Release builds of mur (and ones built
        //    offline) have none bundled, and only that command needs one — so this is a
        //    warning, never a failure (issue #1133).
        var (runtimeOk, runtimeDetail) = TranslateRuntimeCheck(
            Loc.CopilotRuntimeLocator.Resolve(), Loc.CopilotRuntimeLocator.ExpectedVersion);
        if (runtimeOk)
        {
            Pass("loc translate runtime", runtimeDetail);
        }
        else
        {
            Warn("loc translate runtime", runtimeDetail);
            warnings++;
        }

        // 6. Claude plugin (informational only — many devs don't use it)
        var claudePluginDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".claude", "plugins", "reactor");
        if (Directory.Exists(claudePluginDir))
        {
            var pluginJson = Path.Combine(claudePluginDir, "plugin.json");
            if (File.Exists(pluginJson))
                Pass("Claude plugin", $"installed at {claudePluginDir}");
            else
                Warn("Claude plugin", $"{claudePluginDir} exists but missing plugin.json");
        }
        else
        {
            Info("Claude plugin", "not installed (run `mur upgrade` or `./bootstrap.ps1` if you use Claude Code)");
        }

        Console.WriteLine();
        if (failures > 0)
        {
            Console.WriteLine($"  {failures} failure(s), {warnings} warning(s). Fix the FAIL lines above, then re-run `mur doctor`.");
            return 1;
        }
        if (warnings > 0)
        {
            Console.WriteLine($"  OK — {warnings} warning(s). Your install is functional.");
            return 0;
        }
        Console.WriteLine($"  All checks passed. You're ready to `dotnet new {WinAppSdkTemplates.BlankShortName} -n MyApp`.");
        return 0;
    }

    /// <summary>The <c>loc translate runtime</c> line: PASS with where the runtime comes from, or WARN with a fix.</summary>
    internal static (bool Ok, string Detail) TranslateRuntimeCheck(Loc.CopilotRuntimeResolution runtime, string? expectedVersion)
    {
        var variable = Loc.CopilotRuntimeLocator.EnvironmentVariable;
        if (runtime.Source == Loc.CopilotRuntimeSource.Missing)
        {
            return (false, runtime.Problem is not null
                ? $"{runtime.Problem} `mur loc translate` will not run; set it to the full path of a copilot.exe, or unset it."
                : "no Copilot runtime bundled with mur and no Copilot CLI installed, so `mur loc translate` will not run. " +
                  $"Install one with `winget install GitHub.Copilot`, or set {variable} to the full path of a copilot.exe.");
        }
        return (true, runtime.Source == Loc.CopilotRuntimeSource.Bundled || expectedVersion is null
            ? runtime.Describe()
            : $"{runtime.Describe()}; this mur was built for Copilot runtime {expectedVersion}");
    }

    // -----------------------------------------------------------------------
    //  Output formatting
    // -----------------------------------------------------------------------

    static void Pass(string label, string detail) => Line("PASS", label, detail, ConsoleColor.Green);
    static void Warn(string label, string detail) { Line("WARN", label, detail, ConsoleColor.Yellow); }
    static void Fail(string label, string detail) { Line("FAIL", label, detail, ConsoleColor.Red); }
    static void Info(string label, string detail) => Line("info", label, detail, ConsoleColor.Gray);

    static void Line(string status, string label, string detail, ConsoleColor color)
    {
        var prev = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write($"  [{status}]");
        Console.ForegroundColor = prev;
        Console.WriteLine($" {label,-22} {detail}");
    }

    // -----------------------------------------------------------------------
    //  Probes
    // -----------------------------------------------------------------------

    static List<Version>? GetDotnetSdks()
    {
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "--list-sdks" },
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();

            var versions = new List<Version>();
            foreach (var raw in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                var space = line.IndexOf(' ');
                if (space <= 0) continue;
                var verStr = line[..space];
                // Trim preview/RC suffixes — Version.Parse can't eat them.
                var dash = verStr.IndexOf('-');
                if (dash > 0) verStr = verStr[..dash];
                if (Version.TryParse(verStr, out var v)) versions.Add(v);
            }
            return versions;
        }
        catch
        {
            return null;
        }
    }

    static string? ResolveCommand(string command)
    {
        try
        {
            var psi = new ProcessStartInfo(OperatingSystem.IsWindows() ? "where" : "which")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { command },
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            if (proc.ExitCode != 0) return null;
            return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                         .Select(s => s.Trim())
                         .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    static bool IsGlobalToolInstalled()
    {
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "tool", "list", "-g" },
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return output.IndexOf("microsoft.ui.reactor.cli", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            return false;
        }
    }

    static string? TryGetMurVersion()
    {
        try
        {
            var psi = new ProcessStartInfo("mur")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "--version" },
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit();
            return proc.ExitCode == 0 ? output.Trim() : null;
        }
        catch
        {
            return null;
        }
    }

    static string FormatAge(DateTime utc)
    {
        var age = DateTime.UtcNow - utc;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}h ago";
        if (age.TotalDays < 30) return $"{(int)age.TotalDays}d ago";
        return utc.ToLocalTime().ToString("yyyy-MM-dd");
    }
}
