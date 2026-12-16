using System.Text.RegularExpressions;
using Microsoft.UI.Reactor.Cli.Pack;
using Xunit;
using YamlDotNet.RepresentationModel;

namespace Microsoft.UI.Reactor.Tests.Docs;

public sealed class CiBuildReproductionTests
{
    private const string WorkflowPath = ".github/workflows/ci.yml";

    private static readonly string[] ReproductionDocuments =
    [
        ".github/PULL_REQUEST_TEMPLATE.md",
        "CONTRIBUTING.md",
        "AGENTS.md",
    ];

    public static TheoryData<string> DocumentPaths() => new(ReproductionDocuments);

    [Theory]
    [MemberData(nameof(DocumentPaths))]
    public void Documented_commands_match_the_build_solution_job(string path)
    {
        var root = FindRepoRoot();
        var expected = ReadCiCommands(root).Select(NormalizeCommand).ToArray();
        var markdown = File.ReadAllText(Path.Combine(root, path)).ReplaceLineEndings("\n");
        var documented = path == "CONTRIBUTING.md"
            ? ReadFencedCommands(markdown)
            : ReadInlineCommands(markdown, path);

        Assert.Equal(expected, documented.Select(NormalizeCommand).ToArray());
    }

    [Fact]
    public void Workflow_runs_the_gate_for_markdown_only_changes_to_the_recipes()
    {
        var jobs = ReadCiJobs(FindRepoRoot());
        var changes = Assert.IsType<YamlMappingNode>(jobs["changes"]);
        var outputs = Assert.IsType<YamlMappingNode>(changes["outputs"]);
        Assert.Equal("${{ steps.filter.outputs.ci-build-docs }}", RequiredScalar(outputs, "ci-build-docs"));
        Assert.Equal("${{ steps.filter.outputs.audit-ledger }}", RequiredScalar(outputs, "audit-ledger"));

        var filter = Assert.Single(ReadSteps(changes), step => Scalar(step, "id") == "filter");
        var filterScript = RequiredScalar(filter, "run").ReplaceLineEndings("\n");
        var pathFilter = Regex.Match(filterScript,
            """(?m)^[ \t]*if echo "\$files" \| grep -qE '(?<pattern>[^'\n]+)'; then[ \t]*\n""" +
            """[ \t]*echo "ci-build-docs=true" >> "\$GITHUB_OUTPUT"[ \t]*\n[ \t]*else[ \t]*\n""" +
            """[ \t]*echo "ci-build-docs=false" >> "\$GITHUB_OUTPUT"[ \t]*$""");
        Assert.True(pathFilter.Success, "The change filter must set ci-build-docs from a path match.");
        var pattern = pathFilter.Groups["pattern"].Value;
        foreach (var path in ReproductionDocuments)
        {
            Assert.Matches(pattern, path);
        }
        Assert.DoesNotMatch(pattern, "README.md");

        var job = Assert.IsType<YamlMappingNode>(jobs["md-doc-gates"]);
        Assert.Equal("changes", RequiredScalar(job, "needs"));
        Assert.Equal(
            "needs.changes.outputs.non-md == 'false' && " +
            "(needs.changes.outputs.audit-ledger == 'true' || needs.changes.outputs.ci-build-docs == 'true')",
            ReadCondition(job));

        var steps = ReadSteps(job).ToArray();
        var build = Assert.Single(steps, step => Scalar(step, "id") == "build");
        Assert.StartsWith("dotnet build tests/Reactor.Tests/Reactor.Tests.csproj ", RequiredScalar(build, "run"));
        var testSteps = steps[(Array.IndexOf(steps, build) + 1)..];
        AssertGateStep(testSteps, "Test (swallowed-error audit ledger)",
            "needs.changes.outputs.audit-ledger == 'true'", "SwallowedErrorAudit");
        AssertGateStep(testSteps, "Test (CI build reproduction docs)",
            "!cancelled() && steps.build.outcome == 'success' && needs.changes.outputs.ci-build-docs == 'true'",
            nameof(CiBuildReproductionTests));
    }

    private static string FindRepoRoot()
    {
        var root = RepoRootFinder.FindRepoRoot();
        Assert.NotNull(root);
        return root;
    }

    private static YamlMappingNode ReadCiJobs(string root)
    {
        using var reader = File.OpenText(Path.Combine(root, WorkflowPath));
        var workflow = new YamlStream();
        workflow.Load(reader);

        var workflowRoot = Assert.IsType<YamlMappingNode>(workflow.Documents.Single().RootNode);
        return Assert.IsType<YamlMappingNode>(workflowRoot["jobs"]);
    }

    private static string[] ReadCiCommands(string root)
    {
        var jobs = ReadCiJobs(root);
        var buildJob = Assert.IsType<YamlMappingNode>(jobs["build-solution"]);
        var steps = ReadSteps(buildJob).ToArray();
        var buildSteps = steps
            .Where(step => Scalar(step, "name") is "Restore" or "Build")
            .ToArray();

        Assert.Equal(["Restore", "Build"], buildSteps.Select(step => Scalar(step, "name")).ToArray());

        var interveningRuns = steps
            .SkipWhile(step => Scalar(step, "name") != "Restore")
            .Skip(1)
            .TakeWhile(step => Scalar(step, "name") != "Build")
            .Where(step => step.Children.ContainsKey("run"))
            .Select(step => Scalar(step, "name") ?? "(unnamed step)")
            .ToArray();
        Assert.True(interveningRuns.Length == 0,
            $"Unexpected run step(s) between Restore and Build in {WorkflowPath} ({string.Join(", ", interveningRuns)}).");

        return buildSteps.Select(step =>
        {
            var run = RequiredScalar(step, "run").Trim();
            Assert.True(run.Length > 0 && !run.Contains('\r') && !run.Contains('\n'),
                $"Expected a single command in {WorkflowPath}, build-solution → {Scalar(step, "name")}.");
            return run;
        }).ToArray();
    }

    private static IEnumerable<YamlMappingNode> ReadSteps(YamlMappingNode job) =>
        Assert.IsType<YamlSequenceNode>(job["steps"]).Children.Select(step => Assert.IsType<YamlMappingNode>(step));

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(key, out var value) ? (value as YamlScalarNode)?.Value : null;

    private static string RequiredScalar(YamlMappingNode node, string key)
    {
        var value = Scalar(node, key);
        Assert.True(value is not null, $"Expected a scalar '{key}' in {WorkflowPath}.");
        return value;
    }

    private static string ReadCondition(YamlMappingNode node)
    {
        var condition = RequiredScalar(node, "if").Trim();
        if (condition.StartsWith("${{", StringComparison.Ordinal) && condition.EndsWith("}}", StringComparison.Ordinal))
        {
            condition = condition[3..^2];
        }
        return Regex.Replace(condition.Trim(), @"\s+", " ");
    }

    private static void AssertGateStep(YamlMappingNode[] steps, string name, string condition, string filterClass)
    {
        var step = Assert.Single(steps, step => Scalar(step, "name") == name);
        Assert.Equal(condition, ReadCondition(step));
        var command = RequiredScalar(step, "run");
        Assert.StartsWith("dotnet test tests/Reactor.Tests/Reactor.Tests.csproj ", command);
        Assert.Matches($"""(?:^|\s)--filter-class\s+"\*{filterClass}\*"(?:\s|$)""", command);
    }

    private static IEnumerable<string> ReadInlineCommands(string markdown, string path)
    {
        // The PR template and AGENTS put the instructions in the Build solution bullet.
        // The prose that follows also mentions a one-shot build as a counterexample.
        var bullet = Regex.Matches(markdown, @"(?m)^- [^\n]*(?:\n(?![-+*] |#{1,6} |```|~~~|-->|[ \t]*$)[^\n]+)*")
            .FirstOrDefault(item => Regex.IsMatch(item.Value, """`Build\s+solution`"""));
        Assert.True(bullet is not null, $"Could not find the Build solution bullet in {path}.");

        var spans = Regex.Matches(bullet.Value, """`([^`]+)`""")
            .Select(match => match.Groups[1].Value)
            .ToArray();
        // The first two dotnet spans bound the recipe, including any commands between them.
        var boundaries = spans.Index()
            .Where(span => Regex.IsMatch(span.Item, @"^\s*dotnet\s+\S"))
            .Take(2)
            .Select(span => span.Index)
            .ToArray();
        Assert.True(boundaries.Length == 2, $"Expected two dotnet commands in the Build solution bullet in {path}.");
        return spans[boundaries[0]..(boundaries[1] + 1)];
    }

    private static IEnumerable<string> ReadFencedCommands(string markdown)
    {
        // Stop at the next heading only while looking for the opening fence.
        var block = Regex.Match(markdown,
            @"(?m)^### Reproducing the CI build gate[ \t]*\n" +
            @"(?:^(?!#{1,3}[ \t]|```)[^\n]*\n)*" +
            @"^```[^\n]*\n([\s\S]*?)^```[ \t]*$");
        Assert.True(block.Success, "Could not find the CI build reproduction code block in CONTRIBUTING.md.");
        return block.Groups[1].Value.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#'));
    }

    private static string NormalizeCommand(string command) =>
        // Keep quoted arguments intact. The docs use the short configuration switch.
        Regex.Replace(command.Trim(), """
            "[^"]*"|'[^']*'|\s+|(?<!\S)--configuration(?=\s|$)
            """,
            match => match.Value switch
            {
                "--configuration" => "-c",
                var whitespace when char.IsWhiteSpace(whitespace[0]) => " ",
                var argument => argument,
            });
}
