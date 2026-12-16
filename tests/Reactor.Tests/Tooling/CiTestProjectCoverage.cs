using System.Text.RegularExpressions;
using System.Xml.Linq;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>
/// A structural check for supported test commands in PR workflows.
/// GitHub evaluates conditions and dependencies; CI results and MTP's zero-test
/// failure policy must establish actual test execution.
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
            // MSBuild ignores ProjectExtensions, including nested project-shaped data.
            var elements = XDocument.Load(project).Descendants()
                .Where(element => !element.Ancestors()
                    .Any(parent => parent.Name.LocalName == "ProjectExtensions"))
                .ToArray();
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

    internal static string[] UnwiredProjects(string root, IEnumerable<string> projects, ICollection<string>? rejectedSteps = null, IReadOnlyDictionary<string, string>? exemptions = null)
    {
        var inventory = projects.ToArray();
        var covered = CoveredProjects(root, rejectedSteps);
        var unwired = inventory.Where(project => !covered.Contains(project)).ToArray();
        if (exemptions is null) return unwired;

        var discovered = inventory.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var exemptPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid = new List<string>();
        foreach (var (key, reason) in exemptions)
        {
            var project = key.Replace('\\', '/');
            if (!exemptPaths.Add(project)) invalid.Add($"{project}: duplicate exemption.");
            if (string.IsNullOrWhiteSpace(reason)) invalid.Add($"{project}: exemption requires a non-empty reason.");
            if (!discovered.Contains(project)) invalid.Add($"{project}: not a discovered test project; remove the exemption.");
            else if (covered.Contains(project)) invalid.Add($"{project}: already has a supported PR CI test entry; remove the exemption.");
        }
        if (invalid.Count != 0)
            throw new InvalidOperationException("Invalid PR test exemptions:\n" + string.Join("\n", invalid));
        // Apply only after validating the full inventory and wiring. A stale or
        // misspelled entry must fail even when no other projects are unwired.
        return unwired.Where(project => !exemptPaths.Contains(project)).ToArray();
    }

    private static HashSet<string> CoveredProjects(string root, ICollection<string>? rejectedSteps)
    {
        var covered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Directory.EnumerateFiles(Path.Join(root, ".github", "workflows"))
                     .Where(path => Path.GetExtension(path) is ".yml" or ".yaml"))
        {
            var workflowText = File.ReadAllText(file);
            var stream = new YamlStream();
            using var reader = new StringReader(workflowText);
            stream.Load(reader);
            var document = stream.Documents.Single();
            var workflow = (YamlMappingNode)document.RootNode;
            var mentionsExitCodeIgnore = CiTestCommand.MentionsExitCodeIgnore(workflowText)
                || document.AllNodes.OfType<YamlScalarNode>()
                    .Any(node => CiTestCommand.MentionsExitCodeIgnore(node.Value ?? ""));
            var supportsPR = HasPullRequestTrigger(workflow);
            var jobs = (YamlMappingNode)workflow["jobs"];
            foreach (var entry in jobs.Children)
            {
                if (entry.Value is not YamlMappingNode job || !job.Children.TryGetValue("steps", out var steps)) continue;
                var stepNumber = 0;
                foreach (var step in ((YamlSequenceNode)steps).Children.OfType<YamlMappingNode>())
                {
                    stepNumber++;
                    if (Scalar(step, "run") is not { } run) continue;
                    var shell = Scalar(step, "shell") ?? DefaultRunSetting(job, "shell") ?? DefaultRunSetting(workflow, "shell") ?? DefaultShell(job);
                    var parsed = CiTestCommand.TryGetTarget(run, shell, out var argument, out var reason);
                    // Mentions only select diagnostic candidates; they never establish coverage.
                    if (!parsed)
                    {
                        var candidateText = string.Join(" ", run.Split('\n').Select(line => line.Trim())
                            .Where(line => !line.StartsWith('#')).Select(line => line.TrimEnd('`', '\\')));
                        if (!Regex.IsMatch(candidateText, @"\bdotnet\s+test\b", RegexOptions.IgnoreCase)) continue;
                    }
                    var context = $"{Relative(root, file)} / {entry.Key} / {Scalar(step, "name") ?? Scalar(step, "id") ?? $"step {stepNumber}"}";
                    void Reject(string rejection) => rejectedSteps?.Add(
                        $"{context}: {rejection}\n  target: {(argument.Length == 0 ? "<unresolved>" : argument)}\n  command: {run.ReplaceLineEndings(" ").Trim()}");
                    if (mentionsExitCodeIgnore)
                    {
                        Reject($"workflow or command mentions {CiTestCommand.ExitCodeIgnoreVariable}; exit-code suppression is not accepted");
                        continue;
                    }
                    if (shell is null)
                    {
                        Reject("default shell cannot be determined from runs-on; declare a literal shell or defaults.run.shell");
                        continue;
                    }
                    if (!parsed) { Reject(reason); continue; }
                    if (!supportsPR) { Reject("workflow has no unrestricted pull_request trigger"); continue; }
                    // Registration remains independent of job/step if expressions and needs.
                    if (IgnoresFailures(job)) { Reject("job continue-on-error must be absent or false"); continue; }
                    if (IgnoresFailures(step)) { Reject("step continue-on-error must be absent or false"); continue; }
                    // cmd has different quoting rules from the command tokenizer.
                    if (shell is not ("bash" or "sh" or "pwsh" or "powershell"))
                    {
                        Reject($"shell '{shell}' is not a supported built-in shell (bash, sh, pwsh, powershell)");
                        continue;
                    }
                    var cwd = Scalar(step, "working-directory") ?? DefaultRunSetting(job, "working-directory") ?? DefaultRunSetting(workflow, "working-directory") ?? ".";
                    if (cwd.Contains('$')) { Reject($"working-directory is dynamic: {cwd}"); continue; }
                    var directory = FullPath(root, cwd);
                    var target = FullPath(directory, argument);
                    if (Directory.Exists(target))
                    {
                        var candidates = Directory.EnumerateFiles(target)
                            .Where(path => Path.GetExtension(path) is ".csproj" or ".slnx").ToArray();
                        if (candidates.Length != 1)
                        {
                            Reject($"directory target contains {candidates.Length} project/solution files; expected exactly one");
                            continue;
                        }
                        target = candidates[0];
                    }
                    if (!File.Exists(target)) { Reject($"test target does not exist: {Relative(root, target)}"); continue; }
                    if (Path.GetExtension(target) == ".csproj") covered.Add(Relative(root, target));
                    else if (Path.GetExtension(target) == ".slnx")
                    {
                        foreach (var project in XDocument.Load(target).Descendants("Project"))
                            if ((string?)project.Attribute("Path") is { } path)
                                covered.Add(Relative(root, FullPath(Path.GetDirectoryName(target)!, path)));
                    }
                    else Reject("test target must be a .csproj or .slnx file");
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

    private static bool IgnoresFailures(YamlMappingNode node) =>
        Literal(node, "continue-on-error") is not (null or "false");

    private static string? Literal(YamlMappingNode node, string key)
    {
        var value = Scalar(node, key)?.Trim();
        return value?.StartsWith("${{", StringComparison.Ordinal) == true && value.EndsWith("}}", StringComparison.Ordinal)
            ? value[3..^2].Trim() : value;
    }

    // Read literal OS labels only; expressions and group names do not establish a default.
    private static string? DefaultShell(YamlMappingNode job)
    {
        if (!job.Children.TryGetValue("runs-on", out var runner)) return null;
        var hostedImage = runner switch
        {
            YamlScalarNode scalar => scalar.Value,
            YamlSequenceNode { Children: [YamlScalarNode scalar] } => scalar.Value,
            _ => null,
        };
        if (runner is YamlMappingNode mapping)
        {
            if (!mapping.Children.TryGetValue("labels", out var labelsNode)) return null;
            runner = labelsNode;
        }
        IEnumerable<YamlScalarNode> labels = runner switch
        {
            YamlScalarNode scalar => [scalar],
            YamlSequenceNode sequence => sequence.Children.OfType<YamlScalarNode>(),
            _ => [],
        };
        string? os = null;
        foreach (var label in labels)
        {
            var value = label.Value;
            if (value is null
                || !(value.Equals("windows", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("linux", StringComparison.OrdinalIgnoreCase)
                    || value.Equals("macOS", StringComparison.OrdinalIgnoreCase))) continue;
            if (os is not null && !os.Equals(value, StringComparison.OrdinalIgnoreCase)) return null;
            os = value;
        }
        if (os is not null) return os.Equals("windows", StringComparison.OrdinalIgnoreCase) ? "pwsh" : "bash";
        // Only a scalar or single-item runs-on array can establish a hosted image.
        const string images = @"\A(?:windows-(?:latest|\d+(?:-vs\d+)?)(?:-arm)?|"
            + @"ubuntu-(?:latest|slim|\d+\.\d+)(?:-arm)?|"
            + @"macos-(?:latest|\d+)(?:-(?:intel|large|xlarge))?)\z";
        if (hostedImage is not null && Regex.IsMatch(hostedImage, images, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            return hostedImage.StartsWith("windows-", StringComparison.OrdinalIgnoreCase) ? "pwsh" : "bash";
        return null;
    }

    private static string? DefaultRunSetting(YamlMappingNode node, string key) =>
        node.Children.TryGetValue("defaults", out var defaults)
        && ((YamlMappingNode)defaults).Children.TryGetValue("run", out var run)
            ? Scalar((YamlMappingNode)run, key) : null;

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
