using System.Diagnostics;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>Collect evaluated SDK inputs in one MSBuild invocation, without restoring or building projects.</summary>
internal static class CiTestProjectMetadata
{
    private static readonly HashSet<string> Frameworks = new(StringComparer.OrdinalIgnoreCase)
    {
        "xunit", "xunit.v3", "xunit.v3.core", "xunit.v3.mtp-v1", "xunit.v3.mtp-v2", "MSTest.TestFramework", "NUnit",
    };

    // Inject only a metadata-returning target through the SDK's standard extension
    // hooks. No Build/Restore target or ProjectReference build is executed. Batching is
    // important: starting an SDK process for each project exceeded CI's hang budget.
    private const string Collector = """
        <Project>
          <PropertyGroup>
            <!-- Generate SDK symbols only in an inner framework. These lightweight
                 property targets avoid PrepareForBuild and respect an explicit opt-out. -->
            <_ReactorCiConstantsTarget Condition="'$(TargetFrameworks)' == '' or '$(TargetFramework)' != ''">AddImplicitDefineConstants</_ReactorCiConstantsTarget>
          </PropertyGroup>
          <Target Name="CollectReactorCiMetadata" DependsOnTargets="$(_ReactorCiConstantsTarget)" Returns="@(_CiMetadata)">
            <ItemGroup Condition="'$(TargetFrameworks)' != '' and '$(TargetFramework)' == ''">
              <_CiFramework Include="$(TargetFrameworks)" />
            </ItemGroup>
            <MSBuild Condition="'@(_CiFramework)' != ''" Projects="$(MSBuildProjectFullPath)"
                     Targets="CollectReactorCiMetadata" Properties="TargetFramework=%(_CiFramework.Identity)" BuildInParallel="true">
              <Output TaskParameter="TargetOutputs" ItemName="_CiMetadata" />
            </MSBuild>
            <ItemGroup Condition="'@(_CiFramework)' == ''">
              <_CiMetadata Include="@(Compile)">
                <SourcePath>%(Compile.FullPath)</SourcePath>
                <ProjectPath>$(MSBuildProjectFullPath)</ProjectPath>
                <Frameworks>@(PackageReference)</Frameworks>
                <IsTestProject>$(IsTestProject)</IsTestProject>
                <Constants>$(DefineConstants)</Constants>
              </_CiMetadata>
            </ItemGroup>
          </Target>
        </Project>
        """;

    internal static string[] TestProjects(IEnumerable<string> projects, string root)
    {
        var metadata = Evaluate(projects, root);
        return metadata.GetProperty("TargetResults").GetProperty("Collect").GetProperty("Items").EnumerateArray()
            .GroupBy(item => item.GetProperty("ProjectPath").GetString()!, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Any(HasTestMethod)).Select(group => group.Key).ToArray();
    }

    private static bool HasTestMethod(JsonElement item)
    {
        if (!string.Equals(item.GetProperty("IsTestProject").GetString(), "true", StringComparison.OrdinalIgnoreCase)
            && !item.GetProperty("Frameworks").GetString()!.Split(';').Any(Frameworks.Contains)) return false;
        var path = item.GetProperty("SourcePath").GetString()!;
        if (!File.Exists(path)) return false; // generated inputs may not exist before a build
        var symbols = item.GetProperty("Constants").GetString()!
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview).WithPreprocessorSymbols(symbols);
        return CSharpSyntaxTree.ParseText(File.ReadAllText(path), options).GetRoot()
            .DescendantNodes().OfType<MethodDeclarationSyntax>()
            .SelectMany(method => method.AttributeLists.SelectMany(list => list.Attributes))
            .Any(attribute => attribute.Name.GetLastToken().ValueText.Replace("Attribute", "", StringComparison.Ordinal)
                is "Fact" or "Theory" or "TestMethod" or "DataTestMethod" or "Test" or "TestCase" or "TestCaseSource"
                or "VsFact" or "VsTheory" or "StaFact" or "WpfFact");
    }

    private static JsonElement Evaluate(IEnumerable<string> projects, string root)
    {
        // These two uniquely named files live in obj (excluded from inventory and
        // default Compile globs); delete only these files, never the shared directory.
        var prefix = Path.Join(root, "obj", "ci-test-inventory-" + Guid.NewGuid().ToString("N"));
        var driver = prefix + ".proj";
        var collector = prefix + ".targets";
        Directory.CreateDirectory(Path.GetDirectoryName(prefix)!);
        try
        {
            File.WriteAllText(collector, Collector);
            new XDocument(new XElement("Project",
                new XElement("ItemGroup", projects.SelectMany(project => new[] { "Debug", "Release" }.Select(configuration =>
                    new XElement("_CiProject", new XAttribute("Include", project),
                        new XElement("AdditionalProperties", "Configuration=" + configuration))))),
                new XElement("Target", new XAttribute("Name", "Collect"), new XAttribute("Returns", "@(_Result)"),
                    new XElement("MSBuild", new XAttribute("Projects", "@(_CiProject)"),
                        new XAttribute("Targets", "CollectReactorCiMetadata"), new XAttribute("BuildInParallel", "true"),
                        new XElement("Output", new XAttribute("TaskParameter", "TargetOutputs"), new XAttribute("ItemName", "_Result"))))))
                .Save(driver);
            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var argument in new[]
                     {
                         "msbuild", driver, "-nologo", "-verbosity:quiet", "-maxCpuCount:4", "-nodeReuse:false", "-getTargetResult:Collect",
                         "-p:CustomAfterMicrosoftCommonTargets=" + collector,
                         "-p:CustomAfterMicrosoftCommonCrossTargetingTargets=" + collector,
                     }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start SDK metadata evaluation.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(120_000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                throw new InvalidOperationException("MSBuild test inventory timed out. No projects were silently excluded.");
            }
            var output = stdout.GetAwaiter().GetResult();
            var error = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Cannot evaluate test inventory:\n{output}\n{error}");
            // Quiet MSBuild can still print warnings before its structured result.
            var jsonStart = output.IndexOf('{');
            if (jsonStart < 0) throw new InvalidOperationException($"SDK returned no inventory metadata: {output}\n{error}");
            using var json = JsonDocument.Parse(output[jsonStart..]);
            return json.RootElement.Clone();
        }
        finally
        {
            File.Delete(driver);
            File.Delete(collector);
        }
    }
}
