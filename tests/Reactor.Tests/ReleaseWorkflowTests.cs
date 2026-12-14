// Guards for the SDL rules on how releases ship. Everything attached to a GitHub Release must be
// signed, and only the OneBranch official pipeline signs. So GitHub Actions validates builds and
// publishes nothing, and the OneBranch pipeline creates the GitHub Release from its signed build
// output. Those release steps only run on a release tag, so these checks are the only thing that
// catches a regression before release day.

using System.Text.RegularExpressions;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

public sealed class ReleaseWorkflowTests
{
    static readonly string WorkflowPath = Path.Join(".github", "workflows", "release.yml");
    static readonly string OfficialPipelinePath = Path.Join("build", "pipelines", "OneBranch.Official.Reactor.yml");
    static readonly string BuildStepsPath = Path.Join("build", "pipelines", "templates", "reactor-build-steps.yml");

    static string[] CodeLines(string text) => text.Replace("\r\n", "\n").Split('\n')
        .Where(l => !l.TrimStart().StartsWith('#'))
        .ToArray();

    static int Indent(string line) => line.Length - line.TrimStart().Length;

    // The lines nested under `lines[start]`: everything until the next non-blank line indented
    // no deeper than it.
    static List<string> Block(string[] lines, int start)
    {
        var block = new List<string>();
        for (int i = start + 1; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length > 0 && Indent(lines[i]) <= Indent(lines[start])) break;
            block.Add(lines[i]);
        }
        return block;
    }

    [Fact]
    public void Package_workflow_publishes_nothing()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(WorkflowPath);
        var lines = CodeLines(text);

        int top = Array.IndexOf(lines, "permissions:");
        Assert.True(top >= 0, $"'{path}' has no top-level `permissions:` block.");
        Assert.Contains("  contents: read", Block(lines, top));

        // Its builds are unsigned, so no job may get a write token (block or flow mapping), create
        // a release, or run a release action.
        var write = new Regex(@"(permissions:\s*['""]?write-all|[\w-]+:\s*['""]?write['""]?\s*([,}#]|$))");
        Assert.DoesNotContain(lines, l => write.IsMatch(l));
        Assert.DoesNotContain(lines, l => l.Contains("gh release", StringComparison.Ordinal) ||
                                          l.Contains("/releases", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("release", StringComparison.OrdinalIgnoreCase) &&
                                          l.Contains("uses:", StringComparison.Ordinal));
    }

    [Fact]
    public void Package_workflow_uses_only_github_or_microsoft_actions()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(WorkflowPath);
        var actions = CodeLines(text)
            .Select(l => l.Trim())
            .Select(l => l.StartsWith("- ", StringComparison.Ordinal) ? l[2..] : l)
            .Where(l => l.StartsWith("uses:", StringComparison.Ordinal))
            .Select(l => l["uses:".Length..].Trim())
            .ToList();

        Assert.NotEmpty(actions);
        string[] allowedOwners = ["actions/", "github/", "microsoft/"];
        Assert.All(actions, a => Assert.True(
            allowedOwners.Any(o => a.StartsWith(o, StringComparison.Ordinal)),
            $"'{path}' uses '{a}'. Release builds may only use actions published by GitHub or Microsoft."));
    }

    [Fact]
    public void Official_pipeline_creates_the_github_release_from_signed_build_output()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(OfficialPipelinePath);
        var lines = CodeLines(text);
        var trimmed = lines.Select(l => l.Trim()).ToArray();

        // The build stage signs what it packs.
        Assert.Contains("sign: true", trimmed);

        // One release step, in the approval-gated nuget.org push job, after the push.
        Assert.Single(trimmed, l => l == "- task: GitHubRelease@1");
        int stage = Array.IndexOf(trimmed, "- stage: Production_PublishNuGet");
        int push = Array.IndexOf(trimmed, "- task: NuGetCommand@2");
        int release = Array.IndexOf(trimmed, "- task: GitHubRelease@1");
        Assert.True(stage >= 0 && stage < push && push < release,
            $"'{path}': GitHubRelease@1 must follow NuGetCommand@2 in the Production_PublishNuGet stage.");
        Assert.DoesNotContain(trimmed[(stage + 1)..release], l => l.StartsWith("- stage:", StringComparison.Ordinal) ||
                                                                 (l.StartsWith("- job:", StringComparison.Ordinal) && l != "- job: push"));

        // Compiled in only for release tags, and on by default.
        Assert.Equal(
            "- ${{ if and(ne(parameters.gitHubReleaseAlreadyExists, true), startsWith(variables['Build.SourceBranch'], 'refs/tags/v')) }}:",
            trimmed[release - 1]);
        int param = Array.IndexOf(trimmed, "- name: 'gitHubReleaseAlreadyExists'");
        Assert.True(param >= 0, $"'{path}' no longer declares gitHubReleaseAlreadyExists.");
        Assert.Contains("default: false", Block(lines, param).Select(l => l.Trim()));

        // Every attached file comes from the signed build artifact.
        int assets = Array.FindIndex(lines, release, l => l.Trim() == "assets: |");
        Assert.True(assets >= 0, "The GitHubRelease@1 step no longer lists its assets.");
        Assert.Equal(
            new[]
            {
                "$(Pipeline.Workspace)/drop_build_main/nupkg/*.nupkg",
                "$(Pipeline.Workspace)/drop_build_main/kit/reactor-skill-kit-*.zip",
            },
            Block(lines, assets).Select(l => l.Trim()).Where(l => l.Length > 0));

        // The release is named after the version the build stage resolved and signed.
        Assert.Contains("ReleaseVersion: $[ stageDependencies.build.main.outputs['resolveVersion.PackageVersion'] ]", trimmed[stage..release]);
        Assert.Contains("ReleaseIsPrerelease: $[ stageDependencies.build.main.outputs['resolveVersion.IsPrerelease'] ]", trimmed[stage..release]);
        Assert.Contains("dependsOn: build", trimmed[stage..release]);
    }

    [Fact]
    public void Build_steps_check_and_sign_what_the_release_attaches()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(BuildStepsPath);
        var trimmed = CodeLines(text).Select(l => l.Trim()).ToArray();

        // The outputs the release step reads.
        Assert.Contains("name: resolveVersion", trimmed);
        Assert.Contains(trimmed, l => l.Contains("variable=PackageVersion;isOutput=true", StringComparison.Ordinal));
        Assert.Contains(trimmed, l => l.Contains("variable=IsPrerelease;isOutput=true", StringComparison.Ordinal));

        // A tag build fails before publishing unless its version matches the tag and the docs.
        Assert.Contains(trimmed, l => l.StartsWith("throw \"Package version '$version' does not match release tag version", StringComparison.Ordinal));
        Assert.Contains(trimmed, l => l.StartsWith("throw \"Release tag version '$tagVersion' does not match ReactorPublicVersion", StringComparison.Ordinal));

        // The packages are checked, then signed; the kit's contents are signed before zipping.
        int anyCpu = Array.IndexOf(trimmed, "displayName: 'Check packed assemblies are AnyCPU'");
        int layout = Array.IndexOf(trimmed, "displayName: 'Check package lib/ layout'");
        int signNupkg = Array.IndexOf(trimmed, "search_root: '${{ parameters.outputDirectory }}\\nupkg'");
        int signKit = Array.IndexOf(trimmed, "search_root: '${{ parameters.outputDirectory }}\\kit-stage'");
        int zipKit = Array.IndexOf(trimmed, "displayName: 'Zip skill kit'");
        Assert.True(anyCpu >= 0 && layout >= 0, $"'{path}' no longer checks the packed assemblies and lib/ layout.");
        Assert.True(signNupkg > anyCpu && signNupkg > layout, $"'{path}' must check the packages before NuGet-signing them.");
        Assert.True(signKit >= 0 && signKit < zipKit, $"'{path}' must sign the skill-kit contents before zipping them.");
    }
}
