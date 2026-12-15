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
    static readonly string VsixStepsPath = Path.Join("build", "pipelines", "templates", "reactor-vsix-steps.yml");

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

        // Every attached file comes from the signed build artifacts.
        int assets = Array.FindIndex(lines, release, l => l.Trim() == "assets: |");
        Assert.True(assets >= 0, "The GitHubRelease@1 step no longer lists its assets.");
        Assert.Equal(
            new[]
            {
                "$(Pipeline.Workspace)/drop_build_main/nupkg/*.nupkg",
                "$(Pipeline.Workspace)/drop_build_main/kit/reactor-skill-kit-*.zip",
                "$(Pipeline.Workspace)/drop_build_vsix/vsix/Reactor.VsExtension.vsix",
            },
            Block(lines, assets).Select(l => l.Trim()).Where(l => l.Length > 0));
        Assert.Contains("artifactName: drop_build_main", trimmed[stage..release]);
        Assert.Contains("artifactName: drop_build_vsix", trimmed[stage..release]);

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

    [Fact]
    public void Official_pipeline_builds_and_signs_the_vsix_in_its_own_job()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(OfficialPipelinePath);
        var lines = CodeLines(text);
        int job = Array.FindIndex(lines, l => l.Trim() == "- job: vsix");
        int stage = Array.FindIndex(lines, l => l.Trim() == "- stage: Production_PublishNuGet");
        Assert.True(job >= 0 && job < stage, $"'{path}' has no `vsix` job in the build stage.");
        var block = Block(lines, job).Select(l => l.Trim()).ToArray();

        // The release stage downloads this job's output as drop_build_vsix, and the VSIX is
        // stamped with the version `main` resolved, so it waits for `main`.
        Assert.Contains("dependsOn: [main]", block);
        Assert.Contains("VsixPackageVersion: $[ dependencies.main.outputs['resolveVersion.PackageVersion'] ]", block);
        Assert.Contains("version: '$(VsixPackageVersion)'", block);
        // The VSIX needs desktop MSBuild 18, which only the VS 2026 image has.
        Assert.Contains(block, l => l.StartsWith("WindowsContainerImage: 'onebranch.azurecr.io/windows/ltsc2025/vse2026:", StringComparison.Ordinal));
        Assert.Contains("- template: /build/pipelines/templates/reactor-vsix-steps.yml@self", block);
        Assert.Contains("sign: true", block);

        // GitHubRelease@1 skips an asset pattern that matches nothing, so a VSIX staged anywhere
        // but drop_build_vsix/vsix/ would leave the release without it and nothing would fail.
        // OneBranch uploads ob_outputDirectory as drop_build_vsix; it must be where the template
        // stages (see the steps test below).
        static string Value(string[] block, string key) => block.Single(l => l.StartsWith(key, StringComparison.Ordinal))[key.Length..].Split('#')[0].Trim();
        Assert.Equal("'$(Build.SourcesDirectory)\\out'", Value(block, "ob_outputDirectory:"));
        Assert.Equal(Value(block, "ob_outputDirectory:"), Value(block, "outputDirectory:"));
    }

    [Fact]
    public void Vsix_steps_build_for_real_and_sign_the_assembly_before_the_package()
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(VsixStepsPath);
        var trimmed = CodeLines(text).Select(l => l.Trim()).ToArray();

        int build = Array.IndexOf(trimmed, "displayName: 'Build VSIX (desktop MSBuild)'");
        int check = Array.IndexOf(trimmed, "displayName: 'Check and stage VSIX'");
        int signDll = Array.IndexOf(trimmed, "displayName: 'Sign VSIX assembly (Authenticode)'");
        int putBack = Array.IndexOf(trimmed, "displayName: 'Put signed assembly into VSIX'");
        int checkDlls = Array.IndexOf(trimmed, "displayName: 'Check VSIX assemblies are signed'");
        int signVsix = Array.IndexOf(trimmed, "displayName: 'Sign VSIX package'");
        int verify = Array.IndexOf(trimmed, "displayName: 'Verify VSIX package signature'");
        int[] order = [build, check, signDll, putBack, checkDlls, signVsix, verify];
        Assert.True(order.All(i => i >= 0) && order.Zip(order.Skip(1)).All(p => p.First < p.Second),
            $"'{path}' must build, check, sign the assembly, put it back, check the assemblies, sign the VSIX and verify it, in that order. Step lines: {string.Join(", ", order)}");

        // Without the opt-out, TF_BUILD makes the projects inert and no VSIX is built.
        Assert.Contains("ReactorVsixInertMode: 'false'", trimmed[build..check]);
        Assert.Contains("files_to_sign: 'Reactor.VsExtension.dll'", trimmed[signDll..putBack]);
        Assert.Contains("files_to_sign: 'Reactor.VsExtension.vsix'", trimmed[signVsix..verify]);
        // VSIX packages take an OPC signature (ESRP key code CP-233016), not Authenticode.
        Assert.Contains("\"KeyCode\": \"CP-233016\",", trimmed[signVsix..verify]);
        Assert.Contains("\"OperationCode\": \"OpcSign\",", trimmed[signVsix..verify]);

        // The release attaches drop_build_vsix/vsix/Reactor.VsExtension.vsix, so the VSIX must be
        // staged, signed and verified at <outputDirectory>\vsix\Reactor.VsExtension.vsix. A pwsh
        // step's script comes before its displayName, so each slice ends at the step's displayName.
        Assert.Contains("$out = \"${{ parameters.outputDirectory }}\\vsix\"", trimmed[build..check]);
        Assert.Contains("Copy-Item $vsix (Join-Path $out 'Reactor.VsExtension.vsix') -Force", trimmed[build..check]);
        Assert.Contains("search_root: '${{ parameters.outputDirectory }}\\vsix'", trimmed[signVsix..verify]);
        Assert.Contains("$vsix = \"${{ parameters.outputDirectory }}\\vsix\\Reactor.VsExtension.vsix\"", trimmed[signVsix..verify]);

        // The signer must chain to a trusted root: VerifySignatures checks only the digests, so a
        // self-signed certificate claiming O=Microsoft Corporation would otherwise pass.
        Assert.Contains("[void]$chain.Build($certificate)", trimmed[signVsix..verify]);
        // The stamped manifest version is compared exactly, with the conversion Build-Vsix.ps1 uses.
        Assert.Contains(". \"$(Build.SourcesDirectory)\\src\\vs-reactor\\VsixVersion.ps1\"", trimmed[build..check]);
        Assert.Contains("if ($stamped -ne $expected) { $problems.Add(\"The VSIX manifest version is '$stamped', expected '$expected' for package version '$version'.\") }", trimmed[build..check]);
        var (_, buildVsix) = VersionSingleSourceTests.ReadRepoFile("src/vs-reactor/Build-Vsix.ps1");
        Assert.Contains(". (Join-Path $PSScriptRoot 'VsixVersion.ps1')", buildVsix);
        Assert.DoesNotContain("function Convert-ToVsixVersion", buildVsix);
    }

    [Theory]
    [InlineData("src/vs-reactor/Reactor.VsExtension/Reactor.VsExtension.csproj")]
    [InlineData("src/vs-reactor/Tests/Reactor.VsExtension.Tests/Reactor.VsExtension.Tests.csproj")]
    [InlineData("src/vs-reactor/Tests/Reactor.VsExtension.SdkTests/Reactor.VsExtension.SdkTests.csproj")]
    public void Vsix_projects_gate_inert_mode_on_a_property_the_vsix_job_can_override(string project)
    {
        var (path, text) = VersionSingleSourceTests.ReadRepoFile(project);

        // TF_BUILD only supplies the default. A condition on TF_BUILD itself can't be overridden,
        // so the OneBranch `vsix` job would build an inert project and produce no VSIX.
        const string defaultLine = "<ReactorVsixInertMode Condition=\"'$(ReactorVsixInertMode)' == '' and '$(TF_BUILD)' == 'true'\">true</ReactorVsixInertMode>";
        Assert.Single(Regex.Matches(text, Regex.Escape(defaultLine)));
        Assert.Single(Regex.Matches(text, @"\$\(TF_BUILD\)"));
        Assert.Contains("<TargetFramework Condition=\"'$(ReactorVsixInertMode)' == 'true'\">net10.0</TargetFramework>", text);
        Assert.True(text.IndexOf(defaultLine, StringComparison.Ordinal) < text.IndexOf("<TargetFramework ", StringComparison.Ordinal),
            $"'{path}' must set the ReactorVsixInertMode default before the conditions that read it.");
    }
}
