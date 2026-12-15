// Guards for the SDL rules on how releases ship. Everything attached to a GitHub Release must be
// signed, and only the OneBranch official pipeline signs. So GitHub Actions validates builds and
// publishes nothing, the OneBranch pipeline publishes the signed packages to nuget.org, and a
// maintainer creates the GitHub Release from that run's signed artifacts with
// tools/Publish-GitHubRelease.ps1. All of that only runs for a release tag, so these checks are
// the only thing that catches a regression before release day.

using System.Text.RegularExpressions;
using Xunit;

namespace Microsoft.UI.Reactor.Tests;

public sealed class ReleaseWorkflowTests
{
    static readonly string WorkflowPath = Path.Join(".github", "workflows", "release.yml");
    static readonly string OfficialPipelinePath = Path.Join("build", "pipelines", "OneBranch.Official.Reactor.yml");
    static readonly string BuildStepsPath = Path.Join("build", "pipelines", "templates", "reactor-build-steps.yml");
    static readonly string PublishScriptPath = Path.Join("tools", "Publish-GitHubRelease.ps1");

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
    public void Official_pipeline_publishes_signed_packages_and_holds_no_github_credential()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(OfficialPipelinePath);
        var trimmed = CodeLines(text).Select(l => l.Trim()).ToArray();

        // The build stage signs what it packs, and the gated stage pushes that signed output.
        Assert.Contains("sign: true", trimmed);
        int stage = Array.IndexOf(trimmed, "- stage: Production_PublishNuGet");
        int push = Array.IndexOf(trimmed, "- task: NuGetCommand@2");
        Assert.True(stage >= 0 && stage < push, $"'{path}' no longer pushes from the Production_PublishNuGet stage.");
        Assert.Contains("packagesToPush: '$(Pipeline.Workspace)/drop_build_main/nupkg/*.nupkg'", trimmed);

        // The microsoft org caps GitHub tokens at 8 days, so the GitHub release is created by
        // tools/Publish-GitHubRelease.ps1 with a maintainer's own login, not by the pipeline.
        Assert.DoesNotContain(trimmed, l => l.Contains("GitHubRelease@", StringComparison.Ordinal) ||
                                            l.Contains("gitHubConnection", StringComparison.Ordinal));
    }

    [Fact]
    public void Release_script_attaches_only_verified_files_from_a_succeeded_official_tag_run()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(PublishScriptPath);
        var trimmed = CodeLines(text).Select(l => l.Trim()).ToArray();

        // Only the Official pipeline's succeeded run for this tag, built from the tag's commit.
        Assert.Contains("[int] $DefinitionId = 1181,", trimmed);
        Assert.Contains(trimmed, l => l.StartsWith("if ($build.definition.id -ne $DefinitionId) { throw", StringComparison.Ordinal));
        Assert.Contains(trimmed, l => l.StartsWith("if ($build.sourceBranch -ne \"refs/tags/$Tag\") { throw", StringComparison.Ordinal));
        Assert.Contains(trimmed, l => l.StartsWith("if ($build.status -ne 'completed' -or $build.result -ne 'succeeded') {", StringComparison.Ordinal));
        Assert.Contains("if ($build.sourceVersion -ne $tagCommit) {", trimmed);

        // Every asset is signature-checked before the release is created, and it starts as a draft.
        int verify = Array.IndexOf(trimmed, "Assert-ReleaseAssetsSigned $assets");
        int create = Array.IndexOf(trimmed, "$url = (Invoke-Native gh $arguments).Trim()");
        Assert.True(verify >= 0 && create > verify, $"'{path}' must verify the assets before creating the release.");
        Assert.Contains("if (-not $Publish) { $arguments += '--draft' }", trimmed);
        Assert.Contains(trimmed, l => l.Contains("'nuget', 'verify', '--all'", StringComparison.Ordinal));
        Assert.Contains("$signature = Get-AuthenticodeSignature -LiteralPath $path", trimmed);
        Assert.Contains("$microsoftSigner = 'O=Microsoft Corporation'", trimmed);
    }
    [Fact]
    public void Build_steps_check_and_sign_what_the_release_attaches()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(BuildStepsPath);
        var trimmed = CodeLines(text).Select(l => l.Trim()).ToArray();

        // The version outputs later jobs read.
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
