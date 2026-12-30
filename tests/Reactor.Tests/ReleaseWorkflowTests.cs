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
    static readonly string VsixStepsPath = Path.Join("build", "pipelines", "templates", "reactor-vsix-steps.yml");
    static readonly string PublishScriptPath = Path.Join("tools", "Publish-GitHubRelease.ps1");
    static readonly string SignatureChecksPath = Path.Join("tools", "SignatureChecks.ps1");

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
        var lines = CodeLines(text);
        var trimmed = lines.Select(l => l.Trim()).ToArray();

        // The build stage's main job signs what it packs (the vsix job signs too, so look in
        // main's own block), and the gated stage pushes that signed output.
        int main = Array.FindIndex(lines, l => l.Trim() == "- job: main");
        Assert.True(main >= 0, $"'{path}' has no `main` job.");
        Assert.Contains("sign: true", Block(lines, main).Select(l => l.Trim()));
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

        // Only the Official pipeline's succeeded run for this tag, built from the tag's commit,
        // and only once its nuget.org publish stage has succeeded, or with -ManualNuGetUpload once
        // nuget.org's packages are shown to be that run's. Assert-OfficialBuild and
        // Assert-PublishStageSucceeded are behaviour-tested in
        // tests/vs_reactor/ci/PublishGitHubRelease.Tests.ps1.
        Assert.Contains("[int] $DefinitionId = 1181,", trimmed);
        int get = Array.IndexOf(trimmed, "function Get-OfficialBuild($headers) {");
        int getEnd = Array.IndexOf(trimmed, "function Assert-OfficialBuild($build) {");
        Assert.True(get >= 0 && getEnd > get, $"'{path}' no longer has Get-OfficialBuild followed by Assert-OfficialBuild.");
        Assert.Contains("Assert-OfficialBuild $build", trimmed[get..getEnd]);
        Assert.Contains("Assert-PublishStageSucceeded $build $timeline", trimmed[get..getEnd]);
        Assert.Contains("if ($build.sourceVersion -ne $tagCommit) {", trimmed);

        // Every asset is signature-checked before the release is created, and it is always a draft.
        int verify = Array.IndexOf(trimmed, "Assert-ReleaseAssetsSigned $assets $run");
        int create = Array.IndexOf(trimmed, "$url = (Invoke-Native gh $arguments).Trim()");
        Assert.True(verify >= 0 && create > verify, $"'{path}' must verify the assets before creating the release.");
        int compare = Array.IndexOf(trimmed, "Assert-PackagesOnNuGetOrg $assets $run");
        Assert.True(compare > verify && create > compare, $"'{path}' must compare hand-uploaded packages with the run's before creating the release.");
        Assert.Equal("if ($ManualNuGetUpload) {", trimmed[compare - 2]);
        Assert.Contains("$arguments = @('release', 'create', $Tag, '--repo', $Repository, '--verify-tag', '--draft',", trimmed);
        Assert.DoesNotContain(trimmed, l => l.Contains("$Publish", StringComparison.Ordinal));
        Assert.Contains("} elseif ($PSCmdlet.ShouldProcess(\"$Repository $Tag\", 'Create draft GitHub release')) {", trimmed);
        Assert.Contains(". (Join-Path $PSScriptRoot 'SignatureChecks.ps1')", trimmed);

        // The packages, kit and VSIX each go through the shared checks in SignatureChecks.ps1,
        // which are behaviour-tested in tests/vs_reactor/ci/SignatureChecks.Tests.ps1. The VSIX
        // also needs its OPC package signature checked, which Authenticode can't see.
        int nupkgBranch = Array.IndexOf(trimmed, "if ($name -like '*.nupkg') {");
        Assert.True(nupkgBranch >= 0, $"'{path}' doesn't verify .nupkg assets.");
        Assert.Equal("Assert-MicrosoftNuGetAuthor $asset $name", trimmed[nupkgBranch + 1]);
        Assert.Equal("$count = Assert-SignedContents $asset $scratch", trimmed[nupkgBranch + 2]);
        int zipBranch = Array.IndexOf(trimmed, "} elseif ($name -like '*.zip') {");
        Assert.True(zipBranch >= 0, $"'{path}' doesn't verify .zip assets.");
        Assert.Equal("$count = Assert-SignedContents $asset $scratch -Scripts", trimmed[zipBranch + 1]);
        Assert.Contains("$vsixDrop = Save-BuildArtifact $headers $build 'drop_build_vsix' $artifacts", trimmed);
        Assert.Contains("$vsix = Join-Path $vsixDrop 'vsix/Reactor.VsExtension.vsix'", trimmed);
        int vsixBranch = Array.IndexOf(trimmed, "} elseif ($name -like '*.vsix') {");
        Assert.True(vsixBranch >= 0, $"'{path}' doesn't verify .vsix assets.");
        Assert.Equal("Assert-MicrosoftOpcSignature $asset $name | ForEach-Object { Write-Host \"  $_\" }", trimmed[vsixBranch + 1]);
        Assert.Equal("$count = Assert-SignedContents $asset $scratch", trimmed[vsixBranch + 2]);

        // Every .dll/.exe in an archive is checked: no folder (such as runtimes/) is exempt.
        var (checksPath, checks) = VersionSingleSourceTests.ReadRepoFile(SignatureChecksPath);
        Assert.Contains("$files = @(Get-ChildItem $extract -Recurse -File | Where-Object { $_.Name -match $pattern })", CodeLines(checks).Select(l => l.Trim()));
        Assert.DoesNotContain("runtimes", checks, StringComparison.Ordinal);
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
        // The guard is tools/ReleaseChecks.ps1, behaviour-tested in tests/vs_reactor/ci/ReleaseChecks.Tests.ps1.
        Assert.Contains(". \"$env:BUILD_SOURCESDIRECTORY\\tools\\ReleaseChecks.ps1\"", trimmed);
        Assert.Contains("$released = Assert-ReleaseVersion $env:BUILD_SOURCEBRANCH $version $channel (Join-Path $env:BUILD_SOURCESDIRECTORY 'Directory.Build.props')", trimmed);
        // Queue-time parameters reach the script through env, never spliced into its text.
        Assert.Contains("REACTOR_VERSION_PARAMETER: ${{ parameters.version }}", trimmed);
        Assert.DoesNotContain(trimmed, l => l.Contains("'${{ parameters.version }}'", StringComparison.Ordinal));

        // The packages are checked, then signed; the kit's contents are signed before zipping.
        int checkStep = Array.IndexOf(trimmed, "displayName: 'Check packed assemblies and lib/ layout'");
        int anyCpu = Array.IndexOf(trimmed, "$checked = Assert-PackagesAnyCpu $nupkgDir");
        int layout = Array.IndexOf(trimmed, "$count = Assert-PackageLayout $nupkgDir");
        int signNupkg = Array.IndexOf(trimmed, "search_root: '${{ parameters.outputDirectory }}\\nupkg'");
        int signKit = Array.IndexOf(trimmed, "search_root: '${{ parameters.outputDirectory }}\\kit-stage'");
        int zipKit = Array.IndexOf(trimmed, "displayName: 'Zip skill kit'");
        Assert.True(anyCpu >= 0 && layout >= 0 && checkStep > layout, $"'{path}' no longer checks the packed assemblies and lib/ layout.");
        Assert.True(signNupkg > checkStep, $"'{path}' must check the packages before NuGet-signing them.");
        Assert.True(signKit >= 0 && signKit < zipKit, $"'{path}' must sign the skill-kit contents before zipping them.");

        // The public validation build runs the same shared checks, so the two can't drift.
        var (workflowPath, workflow) = VersionSingleSourceTests.ReadRepoFile(WorkflowPath);
        var steps = CodeLines(workflow).Select(l => l.Trim()).ToArray();
        int step = Array.IndexOf(steps, "- name: Check packed assemblies and lib/ layout");
        Assert.True(step >= 0, $"'{workflowPath}' no longer checks the packed assemblies and lib/ layout.");
        Assert.Contains(". ./tools/ReleaseChecks.ps1", steps[step..]);
        Assert.Contains("$checked = Assert-PackagesAnyCpu artifacts/nupkg", steps[step..]);
        Assert.Contains("$count = Assert-PackageLayout artifacts/nupkg", steps[step..]);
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

        // The release script downloads this job's output as drop_build_vsix, and the VSIX is
        // stamped with the version `main` resolved, so it waits for `main`.
        Assert.Contains("dependsOn: [main]", block);
        Assert.Contains("VsixPackageVersion: $[ dependencies.main.outputs['resolveVersion.PackageVersion'] ]", block);
        Assert.Contains("version: '$(VsixPackageVersion)'", block);
        // The VSIX needs desktop MSBuild 18, which only the VS 2026 image has.
        Assert.Contains(block, l => l.StartsWith("WindowsContainerImage: 'onebranch.azurecr.io/windows/ltsc2025/vse2026:", StringComparison.Ordinal));
        Assert.Contains("- template: /build/pipelines/templates/reactor-vsix-steps.yml@self", block);
        Assert.Contains("sign: true", block);

        // The release script reads drop_build_vsix/vsix/Reactor.VsExtension.vsix. OneBranch
        // uploads ob_outputDirectory as drop_build_vsix, so it must be where the template stages
        // (see the steps test below); otherwise the release can't be created without the VSIX.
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

        // The verify step runs the same shared check as the release script: digests, coverage of
        // every part, a Microsoft organization and a trusted chain (a self-signed certificate
        // claiming O=Microsoft Corporation must fail). The assemblies use the same publisher check.
        Assert.Contains(". \"$(Build.SourcesDirectory)\\tools\\SignatureChecks.ps1\"", trimmed[signVsix..verify]);
        Assert.Contains("Assert-MicrosoftOpcSignature $vsix $vsix | ForEach-Object { Write-Host $_ }", trimmed[signVsix..verify]);
        Assert.Contains(". \"$(Build.SourcesDirectory)\\tools\\SignatureChecks.ps1\"", trimmed[putBack..checkDlls]);
        Assert.Contains("$count = Assert-SignedContents $vsix \"$(Agent.TempDirectory)\"", trimmed[putBack..checkDlls]);
        // The version parameter reaches the scripts through env, never spliced into their text.
        Assert.DoesNotContain(trimmed, l => l.Contains("'${{ parameters.version }}'", StringComparison.Ordinal));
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
