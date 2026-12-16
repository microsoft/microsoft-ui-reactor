using Microsoft.UI.Reactor.Cli.Pack;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Tooling;

public sealed class CiTestProjectCoverageTests(ITestOutputHelper output)
{
    // An explicit minimum for the real repository, independent of discovery.
    // Additional test projects are discovered and checked without changing this list.
    private static readonly string[] KnownTestProjects =
    [
        "src/vs-reactor/Tests/Reactor.VsExtension.SdkTests/Reactor.VsExtension.SdkTests.csproj",
        "src/vs-reactor/Tests/Reactor.VsExtension.Tests/Reactor.VsExtension.Tests.csproj",
        "tests/aot_trim_proof/Reactor.AotHelloWorld.Advanced.Positive.TrimAssertions/Reactor.AotHelloWorld.Advanced.Positive.TrimAssertions.csproj",
        "tests/aot_trim_proof/Reactor.AotHelloWorld.Advanced.TrimAssertions/Reactor.AotHelloWorld.Advanced.TrimAssertions.csproj",
        "tests/aot_trim_proof/Reactor.AotHelloWorld.TrimAssertions/Reactor.AotHelloWorld.TrimAssertions.csproj",
        "tests/external_proof/Reactor.External.TestControl.Tests/Reactor.External.TestControl.Tests.csproj",
        "tests/Reactor.Advanced.Tests/Reactor.Advanced.Tests.csproj",
        "tests/Reactor.AppTests/Reactor.AppTests.csproj",
        "tests/Reactor.Compile.Analyzer.Tests/Reactor.Compile.Analyzer.Tests.csproj",
        "tests/Reactor.DocPipeline.Tests/Reactor.DocPipeline.Tests.csproj",
        "tests/Reactor.IntegrationTests/Reactor.IntegrationTests.csproj",
        "tests/Reactor.PackagedTests/Reactor.PackagedTests.csproj",
        "tests/Reactor.SelfTests/Reactor.SelfTests.csproj",
        "tests/Reactor.SourceMap.Tests/Reactor.SourceMap.Tests.csproj",
        "tests/Reactor.Tests/Reactor.Tests.csproj",
        "tests/ToolkitCompatibility.HeadlessTests/ToolkitCompatibility.HeadlessTests.csproj",
    ];

    // Repository-relative csproj path -> why the suite intentionally has no PR CI entry.
    // Keep IsTestProject declared; an entry becomes invalid once PR wiring is added.
    private static readonly Dictionary<string, string> PrTestExemptions = new(StringComparer.OrdinalIgnoreCase)
    {
    };

    [Fact]
    public void Every_test_project_has_a_pull_request_CI_test_command()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        var projects = CiTestProjectCoverage.TestProjects(root);
        output.WriteLine($"Discovered {projects.Length} test projects:\n{string.Join("\n", projects)}");
        var missingKnown = KnownTestProjects.Except(projects, StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.True(missingKnown.Length == 0,
            $"Test project discovery dropped known suites:\n{string.Join("\n", missingKnown)}\n"
            + "Update the minimum inventory only for intentional project renames or removals; keep it independent of discovery.");
        output.WriteLine($"PR test exemptions: {PrTestExemptions.Count}");
        var rejected = new List<string>();
        var unwired = CiTestProjectCoverage.UnwiredProjects(root, projects, rejected, PrTestExemptions);
        Assert.True(unwired.Length == 0,
            $"Test projects without a supported PR CI test entry:\n{string.Join("\n", unwired)}\n"
            + "Add a direct single-command dotnet test step in a PR workflow, or document an intentional exception in PrTestExemptions (see TESTING.md). "
            + "Supported command options are listed in CiTestCommand.cs. "
            + "This structural check does not evaluate if/needs; confirm execution and test counts in CI.\n"
            + (rejected.Count == 0 ? "No rejected test entries were found."
                : "Rejected test entries:\n" + string.Join("\n", rejected)));
    }

    [Fact]
    public void An_intentional_exemption_keeps_the_project_in_the_inventory()
    {
        using var repo = new TestRepository();
        const string project = "tests/Proof/Proof.csproj";
        repo.Project(project, "xunit.v3");
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string> { [project] = "Requires a manually provisioned test environment." };
        Assert.Equal([project], CiTestProjectCoverage.TestProjects(repo.Root));
        Assert.Equal([project], repo.Unwired());
        Assert.Empty(repo.Unwired(exemptions: exemptions));
        Assert.Equal([project], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void An_empty_exemption_list_does_not_allow_unwired_projects()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet build Reactor.slnx");
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(exemptions: new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void Exemptions_require_a_nonempty_reason(string? reason)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string> { ["tests/Proof/Proof.csproj"] = reason! };
        var error = Assert.Throws<InvalidOperationException>(() => repo.Unwired(exemptions: exemptions));
        Assert.Contains("tests/Proof/Proof.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("non-empty reason", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dotnet test tests/Proof/Proof.csproj", "")]
    [InlineData("dotnet test Reactor.slnx", "")]
    [InlineData("dotnet test tests/Proof/Proof.csproj", "if: false")]
    public void Exemptions_must_be_removed_when_PR_test_wiring_is_added(string command, string condition)
    {
        using var repo = ProofRepository();
        repo.Write("Reactor.slnx", "<Solution><Project Path='tests/Proof/Proof.csproj' /></Solution>");
        repo.Workflow(command, jobOption: condition);
        var exemptions = new Dictionary<string, string> { ["tests/Proof/Proof.csproj"] = "Previously manual-only." };
        var error = Assert.Throws<InvalidOperationException>(() => repo.Unwired(exemptions: exemptions));
        Assert.Contains("tests/Proof/Proof.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("already has a supported PR CI test entry", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exemptions_must_name_a_discovered_test_project()
    {
        using var repo = new TestRepository();
        repo.Project("Library.csproj", "BenchmarkDotNet", isTestProject: false);
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string>
        {
            ["Missing.csproj"] = "Removed project.",
            ["Library.csproj"] = "This is not a test suite.",
        };
        var error = Assert.Throws<InvalidOperationException>(() => repo.Unwired(exemptions: exemptions));
        Assert.Contains("Missing.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("Library.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("not a discovered test project", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_exemption_does_not_hide_another_unwired_project()
    {
        using var repo = ProofRepository();
        repo.Project("tests/Other/Other.csproj", "xunit.v3");
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string> { ["tests/Proof/Proof.csproj"] = "Runs manually." };
        Assert.Equal(["tests/Other/Other.csproj"], repo.Unwired(exemptions: exemptions));
    }

    [Fact]
    public void Exemptions_match_project_path_case_and_directory_separators()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string> { ["TESTS\\PROOF\\PROOF.CSPROJ"] = "Runs manually." };
        Assert.Empty(repo.Unwired(exemptions: exemptions));
    }

    [Fact]
    public void Duplicate_exemption_path_aliases_are_rejected()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string>
        {
            ["tests/Proof/Proof.csproj"] = "Runs manually.",
            ["TESTS\\PROOF\\PROOF.CSPROJ"] = "Duplicate spelling.",
        };
        var error = Assert.Throws<InvalidOperationException>(() => repo.Unwired(exemptions: exemptions));
        Assert.Contains("duplicate exemption", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Exemptions_do_not_allow_removing_the_test_project_declaration()
    {
        using var repo = new TestRepository();
        repo.Project("tests/Proof/Proof.csproj", "xunit.v3", isTestProject: false);
        repo.Workflow("dotnet build Reactor.slnx");
        var exemptions = new Dictionary<string, string> { ["tests/Proof/Proof.csproj"] = "Runs manually." };
        var error = Assert.Throws<InvalidOperationException>(() => repo.Unwired(exemptions: exemptions));
        Assert.Contains("must declare <IsTestProject>true</IsTestProject>", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tests/Ordinary/Ordinary.csproj", "xunit.v3")]
    [InlineData("tests/external_proof/Proof/Proof.csproj", "MSTest.TestFramework")]
    [InlineData("other/deeper/still/Proof.csproj", "NUnit")]
    public void New_projects_at_any_depth_fail_until_they_are_wired(string path, string framework)
    {
        using var repo = new TestRepository();
        repo.Project(path, framework);
        repo.Workflow("dotnet build Reactor.slnx");
        Assert.Equal([path], repo.Unwired());
        repo.Workflow($"dotnet test {path}");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("xunit", null)]
    [InlineData("xunit.v3", null)]
    [InlineData("xunit.v3.core", null)]
    [InlineData("xunit.v3.mtp-v1", null)]
    [InlineData("xunit.v3.mtp-v2", null)]
    [InlineData("MSTest.TestFramework", null)]
    [InlineData("NUnit", null)]
    [InlineData("xunit.v3", "false")]
    [InlineData("xunit.v3", "$(TestProject)")]
    public void A_direct_framework_reference_requires_an_explicit_true_declaration(string framework, string? value)
    {
        using var repo = new TestRepository();
        var declaration = value is null ? "" : $"<IsTestProject>{value}</IsTestProject>";
        repo.Write("tests/Proof/Proof.csproj", $"<Project><PropertyGroup>{declaration}</PropertyGroup><ItemGroup><PackageReference Include='{framework}' /></ItemGroup></Project>");
        var error = Assert.Throws<InvalidOperationException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
        Assert.Contains("tests/Proof/Proof.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("<IsTestProject>true</IsTestProject>", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<ItemGroup><ProjectReference Include='Library.csproj'><IsTestProject>true</IsTestProject></ProjectReference></ItemGroup>")]
    [InlineData("<ProjectExtensions><IsTestProject>true</IsTestProject><PackageReference Include='xunit.v3' /></ProjectExtensions>")]
    [InlineData("<ProjectExtensions><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></ProjectExtensions>")]
    [InlineData("<ProjectExtensions><VSIDE><ItemGroup><PackageReference Include='xunit.v3' /></ItemGroup></VSIDE></ProjectExtensions>")]
    public void Item_metadata_and_extension_data_are_not_project_declarations(string contents)
    {
        using var repo = new TestRepository();
        repo.Write("Library.csproj", $"<Project>{contents}</Project>");
        Assert.Empty(CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void A_framework_reference_cannot_be_hidden_by_an_extension_data_marker()
    {
        using var repo = new TestRepository();
        repo.Write("Proof.csproj", """
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <ItemGroup><PackageReference Include="xunit.v3" /></ItemGroup>
              <ProjectExtensions>
                <VSIDE><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></VSIDE>
              </ProjectExtensions>
            </Project>
            """);
        var error = Assert.Throws<InvalidOperationException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
        Assert.Contains("Proof.csproj", error.Message, StringComparison.Ordinal);
        Assert.Contains("must declare <IsTestProject>true</IsTestProject>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_real_declaration_is_preserved_alongside_extension_data()
    {
        using var repo = new TestRepository();
        repo.Write("Proof.csproj", """
            <Project>
              <PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup>
              <ProjectExtensions>
                <PropertyGroup><IsTestProject>false</IsTestProject></PropertyGroup>
                <ItemGroup><PackageReference Include="xunit.v3" /></ItemGroup>
              </ProjectExtensions>
            </Project>
            """);
        Assert.Equal(["Proof.csproj"], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void A_framework_reference_cannot_be_hidden_by_an_item_metadata_marker()
    {
        using var repo = new TestRepository();
        repo.Write("Proof.csproj", "<Project><ItemGroup><PackageReference Include='xunit.v3' /><ProjectReference Include='Library.csproj'><IsTestProject>true</IsTestProject></ProjectReference></ItemGroup></Project>");
        var error = Assert.Throws<InvalidOperationException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
        Assert.Contains("Proof.csproj", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("BenchmarkDotNet")]
    [InlineData("Microsoft.NET.Test.Sdk")]
    [InlineData("xunit.runner.visualstudio")]
    [InlineData("MSTest.TestAdapter")]
    [InlineData("NUnit3TestAdapter")]
    public void Supporting_packages_and_perf_harnesses_do_not_imply_a_test_project(string package)
    {
        using var repo = new TestRepository();
        repo.Project("tests/perf/Host/Host.csproj", package, isTestProject: false);
        Assert.Empty(CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Theory]
    [InlineData("# dotnet test tests/Proof/Proof.csproj")]
    [InlineData("Write-Host 'dotnet test tests/Proof/Proof.csproj'")]
    [InlineData("dotnet build tests/Proof/Proof.csproj")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --list-tests")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --list-tests=json")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --help")]
    [InlineData("<#\ndotnet test tests/Proof/Proof.csproj\n#>")]
    [InlineData("$example = @'\ndotnet test tests/Proof/Proof.csproj\n'@")]
    [InlineData("dotnet test tests/Proof/Proof.csproj\nexit 0")]
    [InlineData("dotnet test tests/Proof/Proof.csproj; exit 0")]
    [InlineData("dotnet test tests/Proof/Proof.csproj || true")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --ignore-exit-code 8")]
    [InlineData("dotnet test --results-directory tests/Proof")]
    public void A_mention_or_build_is_not_test_execution(string command)
    {
        using var repo = ProofRepository();
        repo.Workflow(command);
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired());
    }

    [Theory]
    [InlineData("dotnet test tests/Proof/Proof.csproj --parallel", "option '--parallel' is not supported")]
    [InlineData("dotnet test --unsupported tests/Proof/Proof.csproj", "option '--unsupported' is not supported")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --list-tests", "discovery-only")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --help", "help-only")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --filter", "requires a value")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --project Other.csproj", "multiple project/solution selectors")]
    [InlineData("dotnet test tests/Proof/Proof.csproj `", "unfinished command line continuation")]
    [InlineData("dotnet test \"$env:TEST_ROOT/tests/Proof/Proof.csproj\"", "selector is dynamic")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --ignore-exit-code 8", "exit-code suppression")]
    [InlineData("dotnet test tests/Proof/Proof.csproj\nexit 0", "multiple commands")]
    [InlineData("dotnet test tests/Proof/Proof.csproj; exit 0", "shell syntax")]
    [InlineData("Write-Host 'dotnet test tests/Proof/Proof.csproj'", "direct dotnet test")]
    public void Rejected_test_commands_report_context_project_and_reason(string command, string reason)
    {
        using var repo = ProofRepository();
        repo.Workflow(command);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        var diagnostic = Assert.Single(rejected);
        Assert.Contains(".github/workflows/ci.yml / test / dotnet test tests/Proof/Proof.csproj", diagnostic, StringComparison.Ordinal);
        Assert.Contains("tests/Proof/Proof.csproj", diagnostic, StringComparison.Ordinal);
        Assert.Contains(reason, diagnostic, StringComparison.Ordinal);
        Assert.Contains(command.ReplaceLineEndings(" ").Trim(), diagnostic, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("workflow_dispatch", "", "", ".", "unrestricted pull_request trigger")]
    [InlineData("pull_request", "continue-on-error: true", "", ".", "job continue-on-error")]
    [InlineData("pull_request", "", "continue-on-error: true", ".", "step continue-on-error")]
    [InlineData("pull_request", "", "", "$env:TEST_ROOT", "working-directory is dynamic")]
    public void Rejected_step_settings_report_the_project_and_reason(string trigger, string jobOption, string stepOption, string directory, string reason)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", trigger, directory, stepOption, jobOption);
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        var diagnostic = Assert.Single(rejected);
        Assert.Contains("tests/Proof/Proof.csproj", diagnostic, StringComparison.Ordinal);
        Assert.Contains(reason, diagnostic, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_IGNORE=2")]
    [InlineData("--environment=TESTINGPLATFORM_EXITCODE_IGNORE=")]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_IGNORE=8 -e TESTINGPLATFORM_EXITCODE_IGNORE=")]
    [InlineData("-e testingplatform_exitcode_ignore=8")]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_\"IGNORE\"=8")]
    [InlineData("--environment=TESTINGPLATFORM_EXITCODE_'IGNORE'=")]
    public void Exit_code_ignore_mentions_in_commands_reject_test_wiring(string options)
    {
        using var repo = ProofRepository();
        repo.Workflow($"dotnet test tests/Proof/Proof.csproj {options}");
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("TESTINGPLATFORM_EXITCODE_IGNORE", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_IGNO\\RE=8")]
    [InlineData("-e $'TESTINGPLATFORM_EXITCODE_\\x49GNORE=8'")]
    [InlineData("--environment TESTINGPLATFORM_EXITCODE_IGNO\\RE=8")]
    [InlineData("--environment=$'TESTINGPLATFORM_EXITCODE_\\x49GNORE=8'")]
    public void Bash_environment_name_escapes_do_not_register_test_wiring(string options)
    {
        using var repo = ProofRepository();
        repo.Workflow($"dotnet test tests/Proof/Proof.csproj {options}", stepOption: "shell: bash");
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("shell syntax", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bash", "step")]
    [InlineData("bash", "job")]
    [InlineData("bash", "workflow")]
    [InlineData("sh", "step")]
    [InlineData("sh", "job")]
    [InlineData("sh", "workflow")]
    public void Quoted_continuations_cannot_hide_exit_code_ignore_arguments(string shell, string scope)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj -e \"TESTINGPLATFORM_EXITCODE_IGNO\\\nRE=8\"",
            stepOption: scope == "step" ? "shell: " + shell : "",
            jobOption: scope == "job" ? $"defaults: {{ run: {{ shell: {shell} }} }}" : "",
            workflowOption: scope == "workflow" ? $"defaults: {{ run: {{ shell: {shell} }} }}" : "");
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("TESTINGPLATFORM_EXITCODE_IGNORE", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("step")]
    [InlineData("job")]
    [InlineData("workflow")]
    public void Bash_escapes_in_non_environment_arguments_respect_the_effective_shell(string scope)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj --filter Name=A\\B",
            stepOption: scope == "step" ? "shell: bash" : "",
            jobOption: scope == "job" ? "defaults: { run: { shell: bash } }" : "",
            workflowOption: scope == "workflow" ? "defaults: { run: { shell: bash } }" : "");
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("shell syntax", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ubuntu-latest", "shell syntax")]
    [InlineData("${{ matrix.os }}", "default shell cannot be determined")]
    public void Unspecified_shell_diagnostics_distinguish_unknown_runners_from_unsupported_escapes(string runner, string reason)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj --filter Name=A\\B", runner: runner);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains(reason, Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("windows-latest")]
    [InlineData("ubuntu-24.04-arm")]
    [InlineData("macos-latest")]
    public void Single_hosted_runner_arrays_register_like_scalar_images(string image)
    {
        using var repo = ProofRepository();
        const string command = "dotnet test tests/Proof/Proof.csproj";
        repo.Workflow(command, runner: image);
        Assert.Empty(repo.Unwired());
        repo.Workflow(command, runner: $"[{image}]");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("[windows-latest]")]
    [InlineData("[self-hosted, Windows, ARM64]")]
    [InlineData("[self-hosted, windows, X64]")]
    [InlineData("{ group: windows-build, labels: [Windows, ARM64] }")]
    [InlineData("{ group: windows-build, labels: Windows }")]
    [InlineData("[self-hosted, Windows, '${{ matrix.arch }}']")]
    [InlineData("[self-hosted, ubuntu-cross, Windows, ARM64]")]
    [InlineData("[self-hosted, Windows, ubuntu-cross, ARM64]")]
    [InlineData("{ group: build, labels: [ubuntu-cross, Windows, ARM64] }")]
    [InlineData("windows-11-arm")]
    [InlineData("windows-2025-vs2026")]
    public void Literal_Windows_runner_labels_establish_the_PowerShell_default(string runner)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests\\Proof\\Proof.csproj -e PROOF_HOME=C:\\", runner: runner);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("step")]
    [InlineData("job")]
    [InlineData("workflow")]
    public void Explicit_shell_overrides_conflicting_runner_OS_labels(string scope)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests\\Proof\\Proof.csproj",
            stepOption: scope == "step" ? "shell: pwsh" : "",
            jobOption: scope == "job" ? "defaults: { run: { shell: pwsh } }" : "",
            workflowOption: scope == "workflow" ? "defaults: { run: { shell: pwsh } }" : "",
            runner: "[self-hosted, Windows, Linux, ARM64]");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("step", "pwsh")]
    [InlineData("job", "pwsh")]
    [InlineData("workflow", "pwsh")]
    [InlineData("step", "bash")]
    [InlineData("job", "bash")]
    [InlineData("workflow", "bash")]
    public void Dynamic_runners_use_the_explicit_shell_without_evaluating_the_matrix(string scope, string shell)
    {
        using var repo = ProofRepository();
        var target = shell == "pwsh" ? "tests\\Proof\\Proof.csproj" : "tests/Proof/Proof.csproj";
        repo.Workflow($"dotnet test {target}",
            stepOption: scope == "step" ? "shell: " + shell : "",
            jobOption: scope == "job" ? $"defaults: {{ run: {{ shell: {shell} }} }}" : "",
            workflowOption: scope == "workflow" ? $"defaults: {{ run: {{ shell: {shell} }} }}" : "",
            runner: "${{ matrix.os }}");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("${{ matrix.os }}")]
    [InlineData("[self-hosted, '${{ matrix.os }}', ARM64]")]
    [InlineData("{ group: windows-build, labels: '${{ matrix.labels }}' }")]
    [InlineData("windows-${{ matrix.image }}")]
    [InlineData("[self-hosted, ARM64]")]
    [InlineData("[self-hosted, Windows, Linux, ARM64]")]
    [InlineData("[self-hosted, Linux, Windows, ARM64]")]
    [InlineData("{ group: build, labels: [Linux, macOS, ARM64] }")]
    [InlineData("[self-hosted, windows-build, ARM64]")]
    [InlineData("windows-build")]
    [InlineData("[windows-build]")]
    [InlineData("['${{ matrix.os }}']")]
    [InlineData("[windows-latest, ubuntu-latest]")]
    [InlineData("[self-hosted, windows-latest]")]
    public void Unknown_runner_defaults_request_an_explicit_shell(string runner)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", runner: runner);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        var diagnostic = Assert.Single(rejected);
        Assert.Contains("default shell cannot be determined", diagnostic, StringComparison.Ordinal);
        Assert.Contains("defaults.run.shell", diagnostic, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[self-hosted, Linux, ARM64]")]
    [InlineData("{ group: linux-build, labels: [Linux, X64] }")]
    [InlineData("[self-hosted, macOS, ARM64]")]
    [InlineData("macos-latest")]
    [InlineData("[self-hosted, windows-build, Linux, ARM64]")]
    [InlineData("[self-hosted, Linux, windows-build, ARM64]")]
    [InlineData("{ group: build, labels: [windows-build, Linux, ARM64] }")]
    [InlineData("ubuntu-24.04-arm")]
    [InlineData("[ubuntu-24.04-arm]")]
    [InlineData("[macos-latest]")]
    public void POSIX_runner_defaults_still_reject_Bash_escapes(string runner)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj -e TESTINGPLATFORM_EXITCODE_IGNO\\RE=8", runner: runner);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("shell syntax", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("job")]
    [InlineData("step")]
    public void Effective_PowerShell_overrides_Bash_defaults_for_literal_Windows_paths(string scope)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests\\Proof\\Proof.csproj",
            workflowOption: "defaults: { run: { shell: bash } }",
            jobOption: scope == "job" ? "defaults: { run: { shell: pwsh } }" : "",
            stepOption: scope == "step" ? "shell: pwsh" : "");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData(null, "tests\\Proof\\Proof.csproj", "-e PROOF_HOME=C:\\tools\\Proof")]
    [InlineData(null, "tests\\Proof\\", "-e PROOF_HOME=C:\\")]
    [InlineData("pwsh", "\"tests\\Proof\\Proof.csproj\"", "--environment=PROOF_HOME=C:\\tools\\Proof")]
    [InlineData("powershell", "'tests\\Proof\\Proof.csproj'", "-e \"PROOF_HOME=C:\\tools\\Proof Folder\"")]
    [InlineData("bash", "tests/Proof/Proof.csproj", "-e 'PROOF_HOME=C:\\tools\\Proof'")]
    [InlineData("bash", "tests/Proof/Proof.csproj", "-e 'PROOF_HOME=C:\\'")]
    [InlineData("sh", "tests/Proof/Proof.csproj", "-e 'PROOF_HOME=C:\\'")]
    [InlineData("bash", "tests/Proof/Proof.csproj", "-e 'PROOF_HOME=C:\\Proof Folder\\'")]
    [InlineData("sh", "tests/Proof/Proof.csproj", "-e 'PROOF_HOME=C:\\Proof Folder\\'")]
    [InlineData("bash", "tests/Proof/Proof.csproj", "-e 'PROOF_VALUE=A\\\"B'")]
    [InlineData("sh", "tests/Proof/Proof.csproj", "-e 'PROOF_VALUE=A\\\"B'")]
    [InlineData(null, "\"tests\\Proof\\\"", "-e \"PROOF_HOME=C:\\\"")]
    [InlineData("pwsh", "\"tests\\Proof\\\"", "-e \"PROOF_HOME=C:\\\"")]
    [InlineData("powershell", "'tests\\Proof\\'", "-e 'PROOF_HOME=C:\\'")]
    [InlineData("pwsh", "\"tests\\Proof\\Proof.csproj\"", "-e \"PROOF_HOME=C:\\Program Files\\\"")]
    public void Literal_Windows_project_paths_and_environment_values_keep_backslashes(string? shell, string target, string options)
    {
        using var repo = ProofRepository();
        repo.Workflow($"dotnet test {target} {options}", stepOption: shell is null ? "" : "shell: " + shell);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("env: { TESTINGPLATFORM_EXITCODE_IGNORE: '' }", "", "")]
    [InlineData("env: { \"TESTINGPLATFORM_EXITCODE_\\u0049GNORE\": '8' }", "", "")]
    [InlineData("", "env: { TESTINGPLATFORM_EXITCODE_IGNORE: '' }", "")]
    [InlineData("", "", "env: { TESTINGPLATFORM_EXITCODE_IGNORE: '' }")]
    [InlineData("env: { TESTINGPLATFORM_EXITCODE_IGNORE: '8' }", "env: { TESTINGPLATFORM_EXITCODE_IGNORE: '' }", "")]
    [InlineData("name: TESTINGPLATFORM_EXITCODE_IGNORE check", "", "")]
    public void Exit_code_ignore_mentions_anywhere_in_the_workflow_reject_test_wiring(string workflow, string job, string step)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", workflowOption: workflow, jobOption: job, stepOption: step);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("TESTINGPLATFORM_EXITCODE_IGNORE", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_decoded_command_cannot_hide_an_exit_code_ignore_mention()
    {
        using var repo = ProofRepository();
        repo.Write(".github/workflows/ci.yml", """
            on: pull_request
            jobs:
              test:
                runs-on: windows-latest
                steps:
                  - run: "dotnet test tests/Proof/Proof.csproj -e TESTINGPLATFORM_EXITCODE_\u0049GNORE="
            """);
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        Assert.Contains("TESTINGPLATFORM_EXITCODE_IGNORE", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-e OTHER=8")]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_IGNORE_EXTRA=8")]
    [InlineData("-e TESTINGPLATFORM_EXITCODE_\"IGNORE\"_EXTRA=8")]
    public void Unrelated_environment_variables_do_not_reject_test_wiring(string options)
    {
        using var repo = ProofRepository();
        repo.Workflow($"dotnet test tests/Proof/Proof.csproj {options}",
            workflowOption: "env: { OTHER: '8' }",
            jobOption: "env: { TESTINGPLATFORM_EXITCODE_IGNORE_EXTRA: '8' }",
            stepOption: "env: { OTHER: '${{ matrix.value }}' }");
        Assert.Empty(repo.Unwired());
    }

    [Fact]
    public void An_environment_rejection_does_not_hide_another_supported_entry()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", stepOption: "env: { TESTINGPLATFORM_EXITCODE_IGNORE: '8' }");
        var workflow = File.ReadAllText(Path.Join(repo.Root, ".github/workflows/ci.yml"));
        repo.Write(".github/workflows/valid.yml", workflow.Replace("TESTINGPLATFORM_EXITCODE_IGNORE", "OTHER", StringComparison.Ordinal));
        var rejected = new List<string>();
        Assert.Empty(repo.Unwired(rejected));
        Assert.Contains("TESTINGPLATFORM_EXITCODE_IGNORE", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing.csproj", "does not exist")]
    [InlineData("empty", "contains 0 project/solution files")]
    [InlineData("ambiguous", "contains 2 project/solution files")]
    [InlineData("readme.md", "must be a .csproj or .slnx file")]
    public void Rejected_targets_explain_missing_or_ambiguous_paths(string target, string reason)
    {
        using var repo = ProofRepository();
        repo.Write("empty/readme.md", "empty directory");
        repo.Write("ambiguous/One.csproj", "<Project />");
        repo.Write("ambiguous/Two.csproj", "<Project />");
        repo.Write("readme.md", "not a test target");
        repo.Workflow($"dotnet test {target}");
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        var diagnostic = Assert.Single(rejected);
        Assert.Contains(target, diagnostic, StringComparison.Ordinal);
        Assert.Contains(reason, diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void Unparsed_targets_use_the_original_command_without_guessing_a_project()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test --unsupported tests/Proof/Proof.csproj");
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        Assert.Contains("target: <unresolved>", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void Rejection_diagnostics_use_the_step_number_when_no_name_or_id_exists()
    {
        using var repo = ProofRepository();
        repo.Write(".github/workflows/ci.yml", """
            on: pull_request
            jobs:
              unit-tests:
                runs-on: windows-latest
                steps:
                  - uses: actions/checkout@main
                  - run: dotnet test tests/Proof/Proof.csproj --list-tests
            """);
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        Assert.Contains("unit-tests / step 2", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dotnet build tests/Proof/Proof.csproj")]
    [InlineData("dotnet build tests/Proof/Proof.csproj\n# dotnet test tests/Proof/Proof.csproj")]
    [InlineData("# dotnet test tests/Proof/Proof.csproj")]
    public void Missing_entries_do_not_report_ordinary_build_steps_as_rejected_tests(string command)
    {
        using var repo = ProofRepository();
        repo.Workflow(command);
        var rejected = new List<string>();
        Assert.Single(repo.Unwired(rejected));
        Assert.Empty(rejected);
    }

    [Fact]
    public void Rejected_steps_do_not_override_another_supported_test_entry()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj --list-tests");
        var workflow = File.ReadAllText(Path.Join(repo.Root, ".github/workflows/ci.yml"));
        repo.Write(".github/workflows/valid.yml", workflow.Replace(" --list-tests", "", StringComparison.Ordinal));
        var rejected = new List<string>();
        Assert.Empty(repo.Unwired(rejected));
        Assert.Single(rejected);
    }

    [Theory]
    [InlineData("dotnet test tests/Proof/Proof.csproj --filter=Name\\\" || true #\\\"")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --filter=Name\\' || true #\\'")]
    public void Escaped_quotes_cannot_hide_shell_operators(string command)
    {
        using var repo = ProofRepository();
        foreach (var shell in new[] { "bash", "sh" })
        {
            repo.Workflow(command, stepOption: "shell: " + shell);
            var rejected = new List<string>();
            Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
            Assert.Contains("shell syntax", Assert.Single(rejected), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("--filter=\"Name=`\"\"; cmd /c exit 0 #\"")]
    [InlineData("--filter='Name=A\u2018; cmd /c exit 0 #'")]
    [InlineData("--filter='Name=A\u2019; cmd /c exit 0 #'")]
    [InlineData("--filter=\"Name=A\u201C; cmd /c exit 0 #\"")]
    [InlineData("--filter=\"Name=A\u201D; cmd /c exit 0 #\"")]
    [InlineData("--filter=\"Name=A`B\"")]
    public void Unsupported_PowerShell_quoting_rejects_test_wiring(string options)
    {
        using var repo = ProofRepository();
        foreach (var shell in new[] { "pwsh", "powershell" })
        {
            repo.Workflow($"dotnet test tests/Proof/Proof.csproj {options}", stepOption: "shell: " + shell);
            var rejected = new List<string>();
            Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
            Assert.Contains("shell syntax", Assert.Single(rejected), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("bash")]
    [InlineData("sh")]
    [InlineData("pwsh")]
    [InlineData("powershell")]
    public void Built_in_shells_register_direct_test_commands(string? shell)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", stepOption: shell is null ? "" : "shell: " + shell);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("bash -c true {0}")]
    [InlineData("pwsh -Command {0}")]
    [InlineData("${{ matrix.shell }}")]
    [InlineData("python")]
    [InlineData("cmd")]
    public void Unsupported_shells_are_rejected_at_every_default_scope(string shell)
    {
        using var repo = ProofRepository();
        foreach (var scope in new[] { "step", "job", "workflow" })
        {
            repo.Workflow("dotnet test tests/Proof/Proof.csproj",
                stepOption: scope == "step" ? "shell: " + shell : "",
                jobOption: scope == "job" ? $"defaults: {{ run: {{ shell: '{shell}' }} }}" : "",
                workflowOption: scope == "workflow" ? $"defaults: {{ run: {{ shell: '{shell}' }} }}" : "");
            var rejected = new List<string>();
            Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
            var diagnostic = Assert.Single(rejected);
            Assert.Contains(shell, diagnostic, StringComparison.Ordinal);
            Assert.Contains("supported built-in shell", diagnostic, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("step")]
    [InlineData("job")]
    [InlineData("workflow")]
    public void Cmd_single_quotes_cannot_hide_shell_operators_at_any_scope(string scope)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj --filter='Name=A & exit /b 0 & rem '",
            stepOption: scope == "step" ? "shell: cmd" : "",
            jobOption: scope == "job" ? "defaults: { run: { shell: cmd } }" : "",
            workflowOption: scope == "workflow" ? "defaults: { run: { shell: cmd } }" : "");
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        var diagnostic = Assert.Single(rejected);
        Assert.Contains("shell 'cmd'", diagnostic, StringComparison.Ordinal);
        Assert.Contains("supported built-in shell", diagnostic, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bash", null, null, true)]
    [InlineData("cmd", "pwsh", null, true)]
    [InlineData("bash", "cmd", "pwsh", true)]
    [InlineData("bash -c true {0}", "pwsh", null, true)]
    [InlineData("bash -c true {0}", null, "bash", true)]
    [InlineData("bash -c true {0}", "pwsh", "sh", true)]
    [InlineData("bash", "bash -c true {0}", "pwsh", true)]
    [InlineData("bash", null, "bash -c true {0}", false)]
    [InlineData("bash", "bash -c true {0}", null, false)]
    public void The_effective_shell_respects_step_job_and_workflow_defaults(string workflow, string? job, string? step, bool supported)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj",
            workflowOption: $"defaults: {{ run: {{ shell: '{workflow}' }} }}",
            jobOption: job is null ? "" : $"defaults: {{ run: {{ shell: '{job}' }} }}",
            stepOption: step is null ? "" : "shell: " + step);
        var rejected = new List<string>();
        Assert.Equal(supported ? Array.Empty<string>() : ["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        if (supported) Assert.Empty(rejected);
        else Assert.Contains("supported built-in shell", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tests/Proof")]
    [InlineData("\"tests\\Proof\\Proof.csproj\"")]
    [InlineData("--project tests/Proof/Proof.csproj")]
    [InlineData("Reactor.slnx")]
    [InlineData("--solution Reactor.slnx")]
    [InlineData("--no-restore --project tests/Proof/Proof.csproj")]
    [InlineData("-c Release tests/Proof/Proof.csproj")]
    [InlineData("--configuration Release --solution Reactor.slnx")]
    [InlineData("--project=tests/Proof/Proof.csproj --no-build")]
    [InlineData("--results-directory logs tests/Proof/Proof.csproj")]
    public void Project_directories_and_solution_test_commands_count(string target)
    {
        using var repo = ProofRepository();
        repo.Write("Reactor.slnx", "<Solution><Folder Name='/tests/'><Project Path='tests/Proof/Proof.csproj' /></Folder></Solution>");
        repo.Workflow($"dotnet test {target}");
        Assert.Empty(repo.Unwired());
    }

    [Fact]
    public void Step_working_directory_is_respected()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test Proof.csproj", workingDirectory: "tests/Proof");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData(null, "`", "\"Name=A|Name=B\"")]
    [InlineData("pwsh", "`", "\"Name=A|Name=B\"")]
    [InlineData("powershell", "`", "'Name=A|Name=B'")]
    [InlineData("bash", "\\", "\"Name=A|Name=B\"")]
    [InlineData("sh", "\\", "'Name=A|Name=B'")]
    public void A_continued_command_and_quoted_filter_are_one_invocation(string? shell, string continuation, string filter)
    {
        using var repo = ProofRepository();
        repo.Workflow($"# test invocation\ndotnet test --no-restore {continuation}\n --project tests/Proof/Proof.csproj --filter {filter}",
            stepOption: shell is null ? "" : "shell: " + shell);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("dotnet test tests/Pro\\\nof/Proof.csproj")]
    [InlineData("dotnet test tests/Pro\\\r\nof/Proof.csproj")]
    [InlineData("dotnet test tests/Proof/Proof.csproj\\\n --report-trx")]
    [InlineData("dotnet test tests/Proof/Proof.csproj --report-\\\ntrx")]
    public void POSIX_continuations_preserve_argument_concatenation_and_whitespace(string command)
    {
        using var repo = ProofRepository();
        foreach (var shell in new[] { "bash", "sh" })
        {
            repo.Workflow(command, stepOption: "shell: " + shell);
            Assert.Empty(repo.Unwired());
        }
    }

    [Theory]
    [InlineData("bash", "\\")]
    [InlineData("sh", "\\")]
    [InlineData("pwsh", "`")]
    [InlineData("powershell", "`")]
    public void Whitespace_after_a_continuation_character_does_not_join_commands(string shell, string continuation)
    {
        using var repo = ProofRepository();
        repo.Workflow($"dotnet test tests/Proof/Proof.csproj {continuation}  \n --report-trx",
            stepOption: "shell: " + shell);
        var rejected = new List<string>();
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired(rejected));
        Assert.Contains("multiple commands", Assert.Single(rejected), StringComparison.Ordinal);
    }

    [Fact]
    public void A_manual_only_workflow_does_not_register_PR_test_wiring()
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", trigger: "workflow_dispatch");
        Assert.Single(repo.Unwired());
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("${{ true }}", true)]
    [InlineData("${{ matrix.allow_failure }}", true)]
    [InlineData("false", false)]
    [InlineData("${{ false }}", false)]
    public void Failure_ignoring_jobs_or_steps_do_not_register_test_wiring(string value, bool ignoresFailures)
    {
        using var repo = ProofRepository();
        var option = "continue-on-error: " + value;
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", jobOption: option);
        Assert.Equal(ignoresFailures ? ["tests/Proof/Proof.csproj"] : Array.Empty<string>(), repo.Unwired());
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", stepOption: option);
        Assert.Equal(ignoresFailures ? ["tests/Proof/Proof.csproj"] : Array.Empty<string>(), repo.Unwired());
    }

    [Fact]
    public void A_solution_test_command_does_not_cover_a_project_outside_that_solution()
    {
        using var repo = ProofRepository();
        repo.Write("Reactor.slnx", "<Solution><Project Path='tests/Proof/Proof.csproj' /></Solution>");
        repo.Workflow("dotnet test Reactor.slnx");
        Assert.Empty(repo.Unwired());
        repo.Project("tests/group/New/New.csproj", "xunit.v3");
        Assert.Equal(["tests/group/New/New.csproj"], repo.Unwired());
    }

    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData(" true ")]
    public void Explicit_declarations_need_no_framework_or_source_scan(string value)
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", $"<Project><PropertyGroup><IsTestProject>{value}</IsTestProject></PropertyGroup></Project>");
        Assert.Equal(["tests/Proof/Proof.csproj"], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void Conditional_namespaced_declarations_are_inventoried_without_evaluating_imports()
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", """
            <Project xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <Import Project="Missing.props" />
              <PropertyGroup Condition="'$(TF_BUILD)' != 'true'">
                <IsTestProject>true</IsTestProject>
              </PropertyGroup>
              <ItemGroup Condition="'$(TF_BUILD)' != 'true'">
                <PackageReference Include="xunit.v3" />
              </ItemGroup>
            </Project>
            """);
        Assert.Equal(["tests/Proof/Proof.csproj"], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void Commented_declarations_do_not_hide_a_missing_marker()
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", "<Project><!-- <IsTestProject>true</IsTestProject> --><ItemGroup><PackageReference Include='xunit.v3' /></ItemGroup></Project>");
        Assert.Throws<InvalidOperationException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Theory]
    [InlineData("needs.changes.outputs.non-md == 'true'")]
    [InlineData("needs.changes.outputs.non-md  == 'true'")]
    [InlineData("needs.changes.outputs.non-md == 'true' || needs.changes.outputs.analyzers == 'true'")]
    [InlineData("github.event_name == 'workflow_dispatch'")]
    [InlineData("false")]
    [InlineData("${{ false }}")]
    public void Job_and_step_conditions_are_not_interpreted_by_the_wiring_check(string condition)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", jobOption: "if: " + condition);
        Assert.Empty(repo.Unwired());
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", stepOption: "if: " + condition);
        Assert.Empty(repo.Unwired());
    }

    [Fact]
    public void Reflowed_conditions_do_not_change_test_wiring()
    {
        using var repo = ProofRepository();
        repo.Write(".github/workflows/ci.yml", """
            on: [pull_request, workflow_dispatch]
            jobs:
              changes:
                runs-on: windows-latest
                steps:
                  - run: echo ready
              test:
                needs: changes
                if: >-
                  needs.changes.outputs.non-md  == 'true' ||
                  needs.changes.outputs.analyzers == 'true'
                runs-on: windows-latest
                steps:
                  - if: >-
                      github.event_name == 'pull_request' &&
                      !cancelled()
                    run: dotnet test tests/Proof/Proof.csproj
            """);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("paths: ['docs/**']")]
    [InlineData("paths-ignore: ['tests/**']")]
    [InlineData("branches: ['unrelated']")]
    [InlineData("branches-ignore: ['main']")]
    [InlineData("types: [closed]")]
    public void Restricted_PR_triggers_do_not_establish_coverage(string restriction)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", triggerDeclaration: $"{{ pull_request: {{ {restriction} }} }}");
        Assert.Single(repo.Unwired());
    }

    [Theory]
    [InlineData("pull_request")]
    [InlineData("{ pull_request: null }")]
    [InlineData("{ pull_request: }")]
    [InlineData("{ pull_request: ~ }")]
    [InlineData("{ pull_request: Null }")]
    [InlineData("{ pull_request: NULL }")]
    [InlineData("{ pull_request: {} }")]
    public void Unrestricted_PR_trigger_forms_establish_coverage(string trigger)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", triggerDeclaration: trigger);
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("{ pull_request: 'null' }")]
    [InlineData("{ pull_request: true }")]
    public void Non_mapping_PR_event_configuration_does_not_establish_coverage(string trigger)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", triggerDeclaration: trigger);
        Assert.Single(repo.Unwired());
    }

    [Fact]
    public void Job_dependencies_are_left_to_GitHub_Actions()
    {
        using var repo = ProofRepository();
        repo.Write(".github/workflows/ci.yml", """
            on: [pull_request, workflow_dispatch]
            jobs:
              prepare:
                if: github.event_name == 'workflow_dispatch'
                runs-on: windows-latest
                steps:
                  - run: echo ready
              test:
                needs: prepare
                runs-on: windows-latest
                steps:
                  - run: dotnet test tests/Proof/Proof.csproj
            """);
        // Registered wiring is not proof that GitHub will execute this job on a PR.
        Assert.Empty(repo.Unwired());
    }

    [Fact]
    public void Invalid_project_XML_fails_instead_of_removing_a_project()
    {
        using var repo = new TestRepository();
        repo.Write("Proof.csproj", "<Project>");
        Assert.Throws<global::System.Xml.XmlException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
    }

    private static TestRepository ProofRepository()
    {
        var repo = new TestRepository { CheckWiringOnly = true };
        repo.Project("tests/Proof/Proof.csproj", "xunit.v3");
        return repo;
    }

    // Discovery fixtures read csproj XML. Workflow-only fixtures supply a declared
    // inventory so command registration has an independent project oracle.
    private sealed class TestRepository : IDisposable
    {
        internal string Root { get; } = Path.Join(Path.GetTempPath(), "reactor-ci-coverage-" + Guid.NewGuid().ToString("N"));
        internal bool CheckWiringOnly { get; init; }
        private readonly List<string> _declaredProjects = [];

        internal void Write(string path, string text)
        {
            var fullPath = Path.Join(Root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, text);
        }

        internal void Project(string path, string framework, bool isTestProject = true)
        {
            _declaredProjects.Add(path);
            var declaration = isTestProject ? "<IsTestProject>true</IsTestProject>" : "";
            Write(path, $"<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework>{declaration}</PropertyGroup><ItemGroup><PackageReference Include='{framework}' /></ItemGroup></Project>");
        }

        internal void Workflow(string command, string trigger = "pull_request", string workingDirectory = ".", string stepOption = "", string jobOption = "", string? triggerDeclaration = null, string workflowOption = "", string runner = "windows-latest") =>
            Write(".github/workflows/ci.yml", $"""
                on: {triggerDeclaration ?? $"[{trigger}]"}
                {workflowOption}
                jobs:
                  changes:
                    runs-on: windows-latest
                    outputs:
                      non-md: 'true'
                      compiled-docs: 'true'
                    steps:
                      - run: echo ready
                  test:
                    needs: changes
                    runs-on: {runner}
                    {jobOption}
                    steps:
                      - name: dotnet test tests/Proof/Proof.csproj
                        working-directory: {workingDirectory}
                        {stepOption}
                        run: |
                          {command.Replace("\n", "\n          ", StringComparison.Ordinal)}
                """);

        internal string[] Unwired(ICollection<string>? rejectedSteps = null, IReadOnlyDictionary<string, string>? exemptions = null) => CiTestProjectCoverage.UnwiredProjects(Root,
            CheckWiringOnly ? _declaredProjects : CiTestProjectCoverage.TestProjects(Root), rejectedSteps, exemptions);

        public void Dispose()
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetDirectoryName(Path.GetFullPath(Root)), StringComparer.OrdinalIgnoreCase);
            Assert.StartsWith("reactor-ci-coverage-", Path.GetFileName(Root));
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
