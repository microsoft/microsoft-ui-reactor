using System.Diagnostics;
using System.Text.Json;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Tooling;

/// <summary>
/// <c>$(ReactorRenderErrorDetails)</c> in <c>build/Reactor.targets</c> (issue #1291): the
/// <c>Reactor.RenderErrorDetails</c> runtime switch that lets the built-in render-error
/// fallback show the exception text without a debugger. Evaluates the real targets file in a
/// throwaway project with <c>dotnet msbuild -getItem</c>, so what is asserted is exactly the
/// item the SDK writes into <c>runtimeconfig.json</c> and hands ILC as a feature setting.
///
/// <para>The project-set property is placed BEFORE the import (a PackageReference consumer:
/// NuGet imports the targets after the project body) and AFTER it (an in-repo project, which
/// imports them from Directory.Build.props): the explicit value must win in both orders.</para>
/// </summary>
public sealed class ReactorRenderErrorDetailsTargetsTests : IDisposable
{
    private readonly string _dir = global::System.IO.Path.Join(
        global::System.IO.Path.GetTempPath(), $"reactor-render-error-targets-{Guid.NewGuid():N}");

    public ReactorRenderErrorDetailsTargetsTests() => global::System.IO.Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            global::System.IO.Directory.Delete(_dir, recursive: true);
        }
        catch (global::System.IO.IOException)
        {
            // Best-effort temp cleanup: a file still held by the build must not fail the test.
        }
    }

    private static string TargetsPath()
    {
        var dir = new global::System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !global::System.IO.File.Exists(global::System.IO.Path.Join(dir.FullName, "Reactor.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return global::System.IO.Path.Join(dir!.FullName, "src", "Reactor", "build", "Reactor.targets");
    }

    // Returns every Reactor.RenderErrorDetails item as (Value, Trim).
    private List<(string Value, string Trim)> Evaluate(
        string configuration, string? bodyValue = null, bool bodyAfterImport = false, string? globalValue = null,
        string? bodyItemValue = null)
    {
        var body = bodyValue is null
            ? string.Empty
            : $"<PropertyGroup><ReactorRenderErrorDetails>{bodyValue}</ReactorRenderErrorDetails></PropertyGroup>";
        if (bodyItemValue is not null)
            body += $"""<ItemGroup><RuntimeHostConfigurationOption Include="Reactor.RenderErrorDetails" Value="{bodyItemValue}" Trim="true" /></ItemGroup>""";
        var project = $"""
            <Project>
              {(bodyAfterImport ? string.Empty : body)}
              <Import Project="{TargetsPath()}" />
              {(bodyAfterImport ? body : string.Empty)}
            </Project>
            """;
        var path = global::System.IO.Path.Join(_dir, $"p{Guid.NewGuid():N}.proj");
        global::System.IO.File.WriteAllText(path, project);

        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = _dir,
        };
        psi.ArgumentList.Add("msbuild");
        psi.ArgumentList.Add(path);
        psi.ArgumentList.Add("-nologo");
        psi.ArgumentList.Add($"-p:Configuration={configuration}");
        if (globalValue is not null) psi.ArgumentList.Add($"-p:ReactorRenderErrorDetails={globalValue}");
        psi.ArgumentList.Add("-getItem:RuntimeHostConfigurationOption");

        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"dotnet msbuild failed ({process.ExitCode}):\n{stdout}\n{stderr}");

        using var json = JsonDocument.Parse(stdout);
        return json.RootElement.GetProperty("Items").GetProperty("RuntimeHostConfigurationOption")
            .EnumerateArray()
            .Where(static i => i.GetProperty("Identity").GetString() == "Reactor.RenderErrorDetails")
            .Select(static i => (i.GetProperty("Value").GetString() ?? "", i.TryGetProperty("Trim", out var t) ? t.GetString() ?? "" : ""))
            .ToList();
    }

    [Fact]
    public void Debug_DefaultsOn() => Assert.Equal([("true", "true")], Evaluate("Debug"));

    [Fact]
    public void Release_DefaultsOff() => Assert.Equal([("false", "true")], Evaluate("Release"));

    [Fact]
    public void Release_ExplicitTrue_TurnsItOn() =>
        Assert.Equal([("true", "true")], Evaluate("Release", globalValue: "true"));

    [Fact]
    public void Debug_ExplicitFalse_TurnsItOff() =>
        Assert.Equal([("false", "true")], Evaluate("Debug", globalValue: "false"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectBodyValue_Wins_In_Either_Import_Order(bool bodyAfterImport)
    {
        Assert.Equal([("true", "true")], Evaluate("Release", bodyValue: "true", bodyAfterImport: bodyAfterImport));
        Assert.Equal([("false", "true")], Evaluate("Debug", bodyValue: "false", bodyAfterImport: bodyAfterImport));
    }

    // The SDK keeps the LAST item with a given identity, so the project's own item must be the
    // last one (imported first) or the only one (imported last).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectDeclaredItem_Wins_In_Either_Import_Order(bool bodyAfterImport)
    {
        Assert.Equal("true", Evaluate("Release", bodyAfterImport: bodyAfterImport, bodyItemValue: "true")[^1].Value);
        Assert.Equal("false", Evaluate("Debug", bodyAfterImport: bodyAfterImport, bodyItemValue: "false")[^1].Value);
    }
}
