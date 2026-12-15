using Microsoft.UI.Reactor.Cli.Pack;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Tooling;

public sealed class CiTestProjectCoverageTests(ITestOutputHelper output)
{
    [Fact]
    public void Every_test_project_has_a_pull_request_CI_test_command()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        var projects = CiTestProjectCoverage.TestProjects(root);
        Assert.NotEmpty(projects);
        output.WriteLine($"Discovered {projects.Length} test projects:\n{string.Join("\n", projects)}");
        var unwired = CiTestProjectCoverage.UnwiredProjects(root, projects);
        Assert.True(unwired.Length == 0,
            $"Test projects without a proven PR CI test entry:\n{string.Join("\n", unwired)}\n"
            + "Add a direct single-command dotnet test step with a supported PR condition (see TESTING.md). "
            + "A missing entry or unsupported script/condition both fail this wiring contract; this is not a claim that an unsupported script never executes.");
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
    public void Item_metadata_and_extension_data_are_not_project_declarations(string contents)
    {
        using var repo = new TestRepository();
        repo.Write("Library.csproj", $"<Project>{contents}</Project>");
        Assert.Empty(CiTestProjectCoverage.TestProjects(repo.Root));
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

    [Fact]
    public void A_continued_command_and_quoted_filter_are_one_invocation()
    {
        using var repo = ProofRepository();
        repo.Workflow("# test invocation\ndotnet test --no-restore `\n --project tests/Proof/Proof.csproj --filter \"Name=A|Name=B\"");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("workflow_dispatch", "")]
    [InlineData("pull_request", "if: false")]
    [InlineData("pull_request", "continue-on-error: true")]
    [InlineData("pull_request", "continue-on-error: ${{true}}")]
    public void Manual_disabled_or_failure_ignoring_steps_do_not_count(string trigger, string stepOption)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", trigger, stepOption: stepOption);
        Assert.Single(repo.Unwired());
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
    [InlineData(false)]
    [InlineData(true)]
    public void Manual_only_jobs_or_steps_in_a_PR_workflow_do_not_count(bool onStep)
    {
        using var repo = ProofRepository();
        const string condition = "if: github.event_name == 'workflow_dispatch'";
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", "pull_request, workflow_dispatch",
            stepOption: onStep ? condition : "", jobOption: onStep ? "" : condition);
        Assert.Single(repo.Unwired());
    }

    [Theory]
    [InlineData("github.event_name == 'schedule'")]
    [InlineData("${{ false }}")]
    [InlineData("matrix.run_tests")]
    [InlineData("needs.other.outputs.tests == 'true'")]
    public void Unproven_conditions_do_not_establish_coverage(string condition)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", jobOption: "if: " + condition);
        Assert.Single(repo.Unwired());
    }

    [Theory]
    [InlineData("${{ !cancelled() }}")]
    [InlineData("github.event_name == 'pull_request'")]
    [InlineData("needs.changes.outputs.non-md == 'true'")]
    [InlineData("needs.changes.outputs.non-md == 'true' || needs.changes.outputs.compiled-docs == 'true'")]
    public void Supported_PR_conditions_establish_coverage(string condition)
    {
        using var repo = ProofRepository();
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", jobOption: "if: " + condition);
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

    [Theory]
    [InlineData("github.event_name == 'workflow_dispatch'", "prepare", "true", false)]
    [InlineData("github.event_name == 'workflow_dispatch'", "[prepare]", "true", false)]
    [InlineData("true", "prepare", "true", true)]
    [InlineData("true", "[prepare]", "true", true)]
    [InlineData("github.event_name == 'workflow_dispatch'", "prepare", "always()", true)]
    [InlineData("github.event_name == 'workflow_dispatch'", "prepare", "!cancelled()", true)]
    [InlineData("github.event_name == 'workflow_dispatch'", "prepare", "success()", false)]
    [InlineData("true", "missing", "true", false)]
    [InlineData("true", "test", "true", false)]
    [InlineData("true", "${{ matrix.prepare }}", "true", false)]
    [InlineData("true", "[prepare, missing]", "true", false)]
    [InlineData("true", "[prepare, { invalid: true }]", "true", false)]
    [InlineData("true", "missing", "always()", false)]
    public void Dependencies_must_be_known_and_PR_reachable(string prepareCondition, string needs, string condition, bool covered)
    {
        using var repo = ProofRepository();
        var prepareExpression = "${{ " + prepareCondition + " }}";
        var testExpression = "${{ " + condition + " }}";
        repo.Write(".github/workflows/ci.yml", $$"""
            on: [pull_request, workflow_dispatch]
            jobs:
              prepare:
                if: {{prepareExpression}}
                runs-on: windows-latest
                steps:
                  - run: echo ready
              test:
                needs: {{needs}}
                if: {{testExpression}}
                runs-on: windows-latest
                steps:
                  - run: dotnet test tests/Proof/Proof.csproj
            """);
        Assert.Equal(covered ? [] : new[] { "tests/Proof/Proof.csproj" }, repo.Unwired());
    }

    [Fact]
    public void A_manual_only_dependency_is_rejected_through_multiple_jobs()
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
              middle:
                needs: prepare
                runs-on: windows-latest
                steps:
                  - run: echo ready
              test:
                needs: middle
                runs-on: windows-latest
                steps:
                  - run: dotnet test tests/Proof/Proof.csproj
            """);
        Assert.Single(repo.Unwired());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Change_output_conditions_require_the_declared_dependency(bool onStep)
    {
        using var repo = ProofRepository();
        const string condition = "if: needs.changes.outputs.non-md == 'true'";
        repo.Workflow("dotnet test tests/Proof/Proof.csproj", jobOption: onStep ? "" : condition,
            stepOption: onStep ? condition : "", dependencies: "[]");
        Assert.Single(repo.Unwired());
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
    // inventory so command/condition checks have an independent project oracle.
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

        internal void Workflow(string command, string trigger = "pull_request", string workingDirectory = ".", string stepOption = "", string jobOption = "", string? triggerDeclaration = null, string dependencies = "changes") =>
            Write(".github/workflows/ci.yml", $"""
                on: {triggerDeclaration ?? $"[{trigger}]"}
                jobs:
                  changes:
                    runs-on: windows-latest
                    outputs:
                      non-md: 'true'
                      compiled-docs: 'true'
                    steps:
                      - run: echo ready
                  test:
                    needs: {dependencies}
                    runs-on: windows-latest
                    {jobOption}
                    steps:
                      - name: dotnet test tests/Proof/Proof.csproj
                        working-directory: {workingDirectory}
                        {stepOption}
                        run: |
                          {command.Replace("\n", "\n          ", StringComparison.Ordinal)}
                """);

        internal string[] Unwired() => CiTestProjectCoverage.UnwiredProjects(Root,
            CheckWiringOnly ? _declaredProjects : CiTestProjectCoverage.TestProjects(Root));

        public void Dispose()
        {
            Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetDirectoryName(Path.GetFullPath(Root)), StringComparer.OrdinalIgnoreCase);
            Assert.StartsWith("reactor-ci-coverage-", Path.GetFileName(Root));
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
