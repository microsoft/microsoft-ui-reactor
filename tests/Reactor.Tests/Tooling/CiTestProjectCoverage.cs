using System.Xml.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>
/// An explicit project inventory and a deliberately bounded CI wiring contract.
/// Unsupported shell/condition forms do not establish coverage; runtime results
/// (including MTP's zero-test failure) remain the execution proof.
/// </summary>
internal static class CiTestProjectCoverage
{
    private static readonly HashSet<string> Frameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "xunit", "xunit.v3", "xunit.v3.core", "xunit.v3.mtp-v1", "xunit.v3.mtp-v2", "MSTest.TestFramework", "NUnit",
    };

    /// <summary>Read explicit test-project declarations without evaluating MSBuild or parsing source files.</summary>
    internal static string[] TestProjects(string root)
    {
        var tests = new List<string>();
        var missingDeclarations = new List<string>();
        foreach (var project in Files(root, "*.csproj"))
        {
            var elements = XDocument.Load(project).Descendants().ToArray();
            // A conditional literal declaration still expresses test intent. This
            // inventory does not evaluate conditions, imports or SDK defaults.
            var isTest = elements.Any(element => element.Parent?.Name.LocalName == "PropertyGroup" && element.Name.LocalName == "IsTestProject"
                && string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));
            var hasFramework = elements.Where(element => element.Parent?.Name.LocalName == "ItemGroup" && element.Name.LocalName == "PackageReference")
                .Any(element => (string?)element.Attribute("Include") is { } name && Frameworks.Contains(name));
            if (isTest) tests.Add(project);
            else if (hasFramework) missingDeclarations.Add(Path.GetRelativePath(root, project).Replace('\\', '/'));
        }

        if (missingDeclarations.Count != 0)
            throw new InvalidOperationException(
                "Projects directly referencing xUnit, MSTest or NUnit must declare <IsTestProject>true</IsTestProject> in their csproj:\n"
                + string.Join("\n", missingDeclarations));
        return tests.Select(path => Relative(root, path)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static string[] UnwiredProjects(string root, IEnumerable<string> projects)
    {
        var covered = CoveredProjects(root);
        return projects.Where(project => !covered.Contains(project)).ToArray();
    }

    private static HashSet<string> CoveredProjects(string root)
    {
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(Path.Join(root, ".github", "workflows"))
                     .Where(path => Path.GetExtension(path) is ".yml" or ".yaml"))
        {
            var stream = new YamlStream();
            using var reader = File.OpenText(file);
            stream.Load(reader);
            var workflow = (YamlMappingNode)stream.Documents.Single().RootNode;
            if (!HasPullRequestTrigger(workflow)) continue;
            var jobs = (YamlMappingNode)workflow["jobs"];
            foreach (var entry in jobs.Children)
            {
                if (entry.Key is not YamlScalarNode { Value: { } id } || entry.Value is not YamlMappingNode job
                    || !JobReachability(id, jobs, new HashSet<string>(StringComparer.Ordinal)).CanRun
                    || !job.Children.TryGetValue("steps", out var steps)) continue;
                var hasChangesDependency = Dependencies(job)!.Contains("changes", StringComparer.Ordinal);
                foreach (var step in ((YamlSequenceNode)steps).Children.OfType<YamlMappingNode>())
                {
                    if (!RunsOnPullRequest(step, hasChangesDependency) || Scalar(step, "run") is not { } run
                        || !CiTestCommand.TryGetTarget(run, out var argument)) continue;
                    var cwd = Scalar(step, "working-directory") ?? DefaultDirectory(job) ?? DefaultDirectory(workflow) ?? ".";
                    if (cwd.Contains('$')) continue;
                    var directory = FullPath(root, cwd);
                    var target = FullPath(directory, argument);
                    if (Directory.Exists(target))
                    {
                        var candidates = Directory.EnumerateFiles(target)
                            .Where(path => Path.GetExtension(path) is ".csproj" or ".slnx").ToArray();
                        if (candidates.Length != 1) continue;
                        target = candidates[0];
                    }
                    if (!File.Exists(target)) continue;
                    if (Path.GetExtension(target) == ".csproj") covered.Add(Relative(root, target));
                    if (Path.GetExtension(target) == ".slnx")
                    {
                        foreach (var project in XDocument.Load(target).Descendants("Project"))
                            if ((string?)project.Attribute("Path") is { } path)
                                covered.Add(Relative(root, FullPath(Path.GetDirectoryName(target)!, path)));
                    }
                }
            }
        }
        return covered;
    }

    private static bool HasPullRequestTrigger(YamlMappingNode workflow) =>
        workflow.Children.TryGetValue("on", out var trigger) && (trigger switch
        {
            YamlScalarNode scalar => scalar.Value == "pull_request",
            YamlSequenceNode sequence => sequence.Children.OfType<YamlScalarNode>().Any(item => item.Value == "pull_request"),
            // A PR key with filters can be unrelated to the project's changes.
            // Only an unrestricted trigger establishes coverage in this contract.
            YamlMappingNode mapping => mapping.Children.TryGetValue("pull_request", out var options)
                && (options is YamlScalarNode { Style: ScalarStyle.Plain, Value: null or "" or "~" or "null" or "Null" or "NULL" }
                    or YamlMappingNode { Children.Count: 0 }),
            _ => false,
        });

    private static (bool ValidGraph, bool CanRun) JobReachability(string id, YamlMappingNode jobs, HashSet<string> active)
    {
        if (!jobs.Children.TryGetValue(id, out var node) || node is not YamlMappingNode job || !active.Add(id))
            return (false, false);
        try
        {
            var needs = Dependencies(job);
            if (needs is null) return (false, false);
            var dependencies = needs.Select(dependency => JobReachability(dependency, jobs, active)).ToArray();
            var validGraph = dependencies.All(dependency => dependency.ValidGraph);
            // Explicit status functions can run after a skipped dependency, but
            // cannot rescue a missing/cyclic/dynamic graph. Keep those facts apart.
            var bypassesSkippedDependencies = Literal(job, "if") is "always()" or "!cancelled()";
            return (validGraph, validGraph && RunsOnPullRequest(job, needs.Contains("changes", StringComparer.Ordinal))
                && (bypassesSkippedDependencies || dependencies.All(dependency => dependency.CanRun)));
        }
        finally { active.Remove(id); }
    }

    private static string[]? Dependencies(YamlMappingNode job) =>
        !job.Children.TryGetValue("needs", out var needs) ? [] : needs switch
        {
            YamlScalarNode { Value: { } id } => [id],
            YamlSequenceNode sequence when sequence.Children.All(item => item is YamlScalarNode { Value: not null }) =>
                sequence.Children.Cast<YamlScalarNode>().Select(item => item.Value!).ToArray(),
            _ => null,
        };

    private static bool RunsOnPullRequest(YamlMappingNode node, bool hasChangesDependency)
    {
        if (Literal(node, "continue-on-error") is not (null or "false")) return false;
        // This is a CI authoring contract, not a GitHub expression interpreter.
        // Admit the repo's existing broad change gates; an unknown predicate
        // cannot prove PR coverage merely because it is not the literal false.
        var condition = Literal(node, "if");
        return condition is null or "true" or "!cancelled()" or "success()" or "always()"
            or "github.event_name == 'pull_request'"
            || (hasChangesDependency && condition is "needs.changes.outputs.non-md == 'true'"
                or "needs.changes.outputs.non-md == 'true' || needs.changes.outputs.compiled-docs == 'true'");
    }

    private static string? Literal(YamlMappingNode node, string key)
    {
        var value = Scalar(node, key)?.Trim();
        return value?.StartsWith("${{", StringComparison.Ordinal) == true && value.EndsWith("}}", StringComparison.Ordinal)
            ? value[3..^2].Trim() : value;
    }

    private static string? DefaultDirectory(YamlMappingNode node) =>
        node.Children.TryGetValue("defaults", out var defaults)
        && ((YamlMappingNode)defaults).Children.TryGetValue("run", out var run)
            ? Scalar((YamlMappingNode)run, "working-directory") : null;

    private static string? Scalar(YamlMappingNode node, string key) =>
        node.Children.TryGetValue(key, out var value) ? (value as YamlScalarNode)?.Value : null;

    private static string FullPath(string root, string path) => Path.GetFullPath(path.Replace('\\', '/'), root);
    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    private static IEnumerable<string> Files(string directory, string pattern)
    {
        foreach (var file in Directory.EnumerateFiles(directory, pattern)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (Path.GetFileName(child).ToLowerInvariant() is "bin" or "obj" or ".git" or "testresults" or "node_modules" or ".vs") continue;
            if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
            foreach (var file in Files(child, pattern)) yield return file;
        }
    }
}
