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
    [InlineData("tests/Ordinary/Ordinary.csproj", "xunit.v3", "Fact")]
    [InlineData("tests/external_proof/Proof/Proof.csproj", "MSTest.TestFramework", "TestMethod")]
    [InlineData("other/deeper/still/Proof.csproj", "NUnit", "TestCase(1)")]
    public void New_projects_at_any_depth_fail_until_they_are_wired(string path, string framework, string attribute)
    {
        using var repo = new TestRepository();
        repo.Project(path, framework, $"class Tests {{ [{attribute}] public void Check() {{ }} }}");
        repo.Workflow("dotnet build Reactor.slnx");
        Assert.Equal([path], repo.Unwired());
        repo.Workflow($"dotnet test {path}");
        Assert.Empty(repo.Unwired());
    }

    [Theory]
    [InlineData("class Host { }")]
    [InlineData("// [Fact] public void NotATest() { }")]
    [InlineData("class Host { string sample = \"[Fact] public void NotATest() { }\"; }")]
    public void Framework_references_without_real_test_methods_do_not_count(string source)
    {
        using var repo = new TestRepository();
        repo.Project("tests/Host/Host.csproj", "MSTest.TestFramework", source);
        Assert.Empty(CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void Perf_harnesses_without_a_test_framework_do_not_count()
    {
        using var repo = new TestRepository();
        repo.Project("tests/perf/Bench/Bench.csproj", "BenchmarkDotNet", "class Bench { [Fact] public void Check() { } }");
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
        repo.Project("tests/group/New/New.csproj", "xunit.v3", "class Tests { [Theory] public void Check() { } }");
        Assert.Equal(["tests/group/New/New.csproj"], repo.Unwired());
    }

    [Fact]
    public void Literal_linked_test_sources_are_discovered()
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include='xunit.v3' /><Compile Include='../../shared/Tests.cs' /></ItemGroup></Project>");
        repo.Write("shared/Tests.cs", "class Tests { [Xunit.FactAttribute] public void Check() { } }");
        Assert.Equal(["tests/Proof/Proof.csproj"], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Imported_framework_references_are_evaluated(bool explicitImport)
    {
        using var repo = new TestRepository();
        var props = "<Project><ItemGroup><PackageReference Include='xunit.v3' /></ItemGroup></Project>";
        repo.Write(explicitImport ? "SharedTests.props" : "Directory.Build.props", props);
        var import = explicitImport ? "<Import Project='../../SharedTests.props' />" : "";
        repo.Write("tests/Proof/Proof.csproj", $"<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>{import}</Project>");
        repo.Write("tests/Proof/Tests.cs", "class Tests { [Fact] public void Check() { } }");
        repo.Workflow("dotnet build Reactor.slnx");
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired());
        repo.Workflow("dotnet test tests/Proof/Proof.csproj");
        Assert.Empty(repo.Unwired());
    }

    [Fact]
    public void Wildcard_linked_test_sources_are_discovered()
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include='xunit.v3' /><Compile Include='../../shared/*.cs' /></ItemGroup></Project>");
        repo.Write("shared/Tests.cs", "class Tests { [Fact] public void Check() { } }");
        repo.Workflow("dotnet build Reactor.slnx");
        Assert.Equal(["tests/Proof/Proof.csproj"], repo.Unwired());
    }

    [Theory]
    [InlineData("<ItemGroup><Compile Remove='Tests.cs' /></ItemGroup>")]
    [InlineData("<PropertyGroup><EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup>")]
    public void Uncompiled_sources_do_not_make_a_host_a_test_project(string exclusion)
    {
        using var repo = new TestRepository();
        repo.Project("tests/Host/Host.csproj", "xunit.v3", "class Tests { [Fact] public void Check() { } }");
        var path = Path.Join(repo.Root, "tests/Host/Host.csproj");
        File.WriteAllText(path, File.ReadAllText(path).Replace("</Project>", exclusion + "</Project>", StringComparison.Ordinal));
        Assert.Empty(CiTestProjectCoverage.TestProjects(repo.Root));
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

    [Theory]
    [InlineData("net10.0", "NET10_0", false)]
    [InlineData("net10.0", "NET10_0_OR_GREATER", false)]
    [InlineData("net10.0-windows10.0.22621.0", "WINDOWS", false)]
    [InlineData("net10.0", "NET10_0", true)]
    [InlineData("net10.0", "NET10_0_OR_GREATER", true)]
    [InlineData("net10.0-windows10.0.22621.0", "WINDOWS", true)]
    public void SDK_preprocessor_symbols_match_compilation(string framework, string symbol, bool disabled)
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>{framework}</TargetFramework>
                <DisableImplicitFrameworkDefines>{disabled.ToString().ToLowerInvariant()}</DisableImplicitFrameworkDefines>
              </PropertyGroup>
              <ItemGroup><PackageReference Include="xunit.v3" /></ItemGroup>
            </Project>
            """);
        repo.Write("tests/Proof/Tests.cs", $"#if {symbol}\nclass Tests {{ [Fact] public void Check() {{ }} }}\n#endif");
        Assert.Equal(disabled ? [] : new[] { "tests/Proof/Proof.csproj" }, CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void Conditional_inner_framework_and_release_inputs_are_discovered()
    {
        using var repo = new TestRepository();
        repo.Write("tests/Proof/Proof.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFrameworks>net9.0;net10.0</TargetFrameworks></PropertyGroup>
              <ItemGroup Condition="'$(TargetFramework)' == 'net10.0' and '$(Configuration)' == 'Release'">
                <PackageReference Include="xunit.v3" />
                <Compile Include="../../shared/Tests.cs" />
              </ItemGroup>
            </Project>
            """);
        repo.Write("shared/Tests.cs", "class Tests { [Fact] public void Check() { } }");
        Assert.Equal(["tests/Proof/Proof.csproj"], CiTestProjectCoverage.TestProjects(repo.Root));
    }

    [Fact]
    public void Invalid_import_fails_instead_of_removing_a_project()
    {
        using var repo = new TestRepository();
        repo.Write("Proof.csproj", "<Project Sdk='Microsoft.NET.Sdk'><Import Project='Missing.props' /></Project>");
        var error = Assert.Throws<InvalidOperationException>(() => CiTestProjectCoverage.TestProjects(repo.Root));
        Assert.Contains("Missing.props", error.Message, StringComparison.Ordinal);
    }

    private static TestRepository ProofRepository()
    {
        var repo = new TestRepository { CheckWiringOnly = true };
        repo.Project("tests/Proof/Proof.csproj", "xunit.v3", "class Tests { [Fact] public void Check() { } }");
        return repo;
    }

    // Metadata fixtures use real SDK evaluation. Workflow-only fixtures supply a
    // declared inventory: testing shell/condition recognition needs no SDK process.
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

        internal void Project(string path, string framework, string source)
        {
            _declaredProjects.Add(path);
            Write(path, $"<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include='{framework}' /></ItemGroup></Project>");
            Write(Path.Join(Path.GetDirectoryName(path)!, "Tests.cs"), source);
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
