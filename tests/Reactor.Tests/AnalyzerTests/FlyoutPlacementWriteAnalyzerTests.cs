using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.UI.Reactor.Analyzers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Semantic native-write and DP-reference guards for issue #964.
/// Stubs mirror the projected DP's static-property shape; a separate test uses WinUI metadata.
/// </summary>
public class FlyoutPlacementWriteAnalyzerTests
{
    private const string Stubs = """
        using FB = Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase;
        using Native = Microsoft.UI.Xaml.Controls.Flyout;
        using Mode = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode;
        using Microsoft.UI.Xaml;
        using static Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase;
        namespace Microsoft.UI.Xaml
        {
            public class DependencyProperty { public static DependencyProperty Other { get; } = new(); }
            public class DependencyObject
            {
                public void SetValue(DependencyProperty dp, object value) { }
                public void ClearValue(DependencyProperty dp) { }
                public object ReadLocalValue(DependencyProperty dp) => new object();
            }
        }
        namespace Microsoft.UI.Xaml.Controls.Primitives
        {
            public enum FlyoutPlacementMode { Top, Bottom, Auto = 13 }
            public class FlyoutBase : DependencyObject
            {
                public FlyoutPlacementMode Placement { get; set; }
                public static DependencyProperty PlacementProperty { get; } = new();
            }
        }
        namespace Microsoft.UI.Xaml.Controls { public class Flyout : FB { } }
        namespace Other { class FlyoutBase { public static DependencyProperty PlacementProperty => DependencyProperty.Other; } }
        namespace Cases
        {
            class OddName : FB { }
            class Generic<T> : FB { }
            class Hidden : FB { public new int Placement { get; set; } }
            class HiddenDp : FB { public new static DependencyProperty PlacementProperty => DependencyProperty.Other; }
            record Description { public Mode Placement { get; init; } }
            class UnrelatedFlyout { public Mode Placement { get; set; } }
            class UnrelatedWriter
            {
                public void SetValue(DependencyProperty dp, object value) { }
                public void ClearValue(DependencyProperty dp) { }
            }
        }
        """;

    private static string Method(string body, string extraParameter = "") => Stubs +
        "\nnamespace Cases { class Sample { void M(FB flyout, bool flag" +
        (extraParameter.Length == 0 ? "" : ", " + extraParameter) + ") {\n" + body + "\n} } }";

    private static Task Verify(string source, string path = "Test.cs", bool winUI = false, params DiagnosticResult[] expected)
        => VerifyWithCancellation(source, path, winUI, expected, TestContext.Current.CancellationToken);

    private static async Task VerifyWithCancellation(string source, string path, bool winUI, DiagnosticResult[] expected, CancellationToken cancellationToken)
    {
        var test = new CSharpAnalyzerTest<FlyoutPlacementWriteAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };
        test.TestState.Sources.Add((path, source));
        test.ExpectedDiagnostics.AddRange(expected);
        test.SolutionTransforms.Add((solution, id) => solution.WithProjectParseOptions(id, new CSharpParseOptions(LanguageVersion.Preview)));
        if (winUI)
        {
            test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(global::System.IO.Path.Combine(AppContext.BaseDirectory, "Microsoft.WinUI.dll")));
            test.TestState.AdditionalReferences.Add(MetadataReference.CreateFromFile(global::System.IO.Path.Combine(AppContext.BaseDirectory, "WinRT.Runtime.dll")));
        }
        await test.RunAsync(cancellationToken);
    }

    [Theory]
    [InlineData("{|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Bottom;")]
    [InlineData("{|REACTOR_FLYOUT_001:flyout.Placement|} += 1;")]
    [InlineData("{|REACTOR_FLYOUT_001:flyout.Placement|}++;")]
    [InlineData("int x; ({|REACTOR_FLYOUT_001:flyout.Placement|}, x) = (Mode.Bottom, 1);")]
    [InlineData("var native = new Native { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };")]
    [InlineData("Native native = new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Auto };")]
    [InlineData("Native? native = new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };")]
    [InlineData("var native = new OddName { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };")]
    [InlineData("var native = new Generic<int> { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };")]
    [InlineData("Native[] natives = [new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom }];")]
    [InlineData("System.Collections.Generic.List<Native> natives = new() { new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom } };")]
    [InlineData("flyout = new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };")]
    public Task Native_Writes_Are_Diagnostics(string body) => Verify(Method(body));

    [Theory]
    [InlineData("flyout.SetValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|}, Mode.Auto);")]
    [InlineData("flyout.SetValue(value: Mode.Bottom, dp: {|REACTOR_FLYOUT_001:PlacementProperty|});")]
    [InlineData("((DependencyObject)flyout).ClearValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|});")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|};")]
    [InlineData("var local = flyout.ReadLocalValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|});")]
    [InlineData("var name = nameof({|REACTOR_FLYOUT_001:FB.PlacementProperty|});")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:Native.PlacementProperty|};")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:OddName.PlacementProperty|};")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:global::Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase.PlacementProperty|};")]
    [InlineData("var other = new UnrelatedWriter(); other.SetValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|}, Mode.Auto); other.ClearValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|});")]
    public Task Dp_References_Including_Reads_Are_Diagnostics(string body) => Verify(Method(body));

    [Theory]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.SetValue(dp, Mode.Bottom);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; var copy = dp; dp = DependencyProperty.Other; flyout.ClearValue(copy);")]
    [InlineData("var dp = DependencyProperty.Other; dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue(dp);")]
    [InlineData("var dp = DependencyProperty.Other; if (flag) dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.SetValue(dp, Mode.Bottom);")]
    [InlineData("var dp = flag ? {|REACTOR_FLYOUT_001:FB.PlacementProperty|} : DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = DependencyProperty.Other; while (flag) { dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flag = false; } flyout.ClearValue(dp);")]
    [InlineData("var dp = DependencyProperty.Other; for (int i = 0; i < 2; i++) dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue(dp);")]
    [InlineData("void Local() { var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue(dp); } Local();")]
    [InlineData("System.Action action = () => { var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue(dp); }; action();")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.SetValue(dp, dp = DependencyProperty.Other); flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; if (false) dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("object dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue((DependencyProperty)dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; var copy = dp ?? DependencyProperty.Other; flyout.ClearValue(copy);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; if (true) dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; if (flag) dp = DependencyProperty.Other; else dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = DependencyProperty.Other; { var copy = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; } flyout.ClearValue(dp);")]
    public Task Local_Dp_Origins_Are_Diagnostics_Even_If_They_Are_Overwritten(string body) => Verify(Method(body));

    [Theory]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; try { flyout.ClearValue(dp); } catch { }")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; try { } finally { flyout.ClearValue(dp); }")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; try { } catch (System.Exception) when (flag) { flyout.ClearValue(dp); }")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; switch (flag) { case true: flyout.ClearValue(dp); break; }")]
    [InlineData("var dp = flag switch { true => {|REACTOR_FLYOUT_001:FB.PlacementProperty|}, false => DependencyProperty.Other }; flyout.ClearValue(dp);")]
    [InlineData("if ({|REACTOR_FLYOUT_001:FB.PlacementProperty|} is DependencyProperty dp) flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; int count; (dp, count) = (DependencyProperty.Other, 1); flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; void Reset(ref DependencyProperty value) => value = DependencyProperty.Other; Reset(ref dp); flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; void Reset(out DependencyProperty value) => value = DependencyProperty.Other; Reset(out dp); flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; ref var alias = ref dp; alias = DependencyProperty.Other; flyout.ClearValue(dp);")]
    public Task Complex_Bodies_Keep_Both_Native_Write_And_Dp_Reference_Guards(string body) => Verify(Method(body +
        " {|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Auto; flyout.ClearValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|});"));

    [Theory]
    [InlineData("var pair = ({|REACTOR_FLYOUT_001:FB.PlacementProperty|}, 0); flyout.ClearValue(pair.Item1);")]
    [InlineData("var pair = (({|REACTOR_FLYOUT_001:FB.PlacementProperty|}, 0), 0); flyout.ClearValue(pair.Item1.Item1);")]
    [InlineData("object boxed = ({|REACTOR_FLYOUT_001:FB.PlacementProperty|}, 0); var pair = ((DependencyProperty, int))boxed; flyout.ClearValue(pair.Item1);")]
    [InlineData("var values = new[] { {|REACTOR_FLYOUT_001:FB.PlacementProperty|} }; flyout.ClearValue(values[0]);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; System.Action reset = () => dp = DependencyProperty.Other; reset(); flyout.ClearValue(dp);")]
    [InlineData("var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; void Write() => flyout.ClearValue(dp); Write();")]
    [InlineData("DependencyProperty Key() => {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; flyout.ClearValue(Key());")]
    [InlineData("void Write(DependencyProperty key) => flyout.ClearValue(key); Write({|REACTOR_FLYOUT_001:FB.PlacementProperty|});")]
    public Task Tuple_Heap_And_Cross_Body_Dp_Origins_Are_Diagnostics(string body) => Verify(Method(body));

    [Theory]
    [InlineData("var description = new Description { Placement = Mode.Auto }; var copy = description with { Placement = Mode.Bottom };")]
    [InlineData("Description description = new() { Placement = Mode.Auto };")]
    [InlineData("Description description = new(); description = new() { Placement = Mode.Auto }; Description[] items = [new() { Placement = Mode.Bottom }];")]
    [InlineData("var unrelated = new UnrelatedFlyout { Placement = Mode.Auto }; unrelated.Placement = Mode.Bottom;")]
    [InlineData("var hidden = new Hidden { Placement = 3 }; hidden.Placement++;")]
    [InlineData("var value = flyout.Placement;")]
    [InlineData("flyout.SetValue(DependencyProperty.Other, Mode.Auto); flyout.ClearValue(DependencyProperty.Other);")]
    [InlineData("flyout.SetValue(Other.FlyoutBase.PlacementProperty, Mode.Auto);")]
    [InlineData("flyout.ClearValue(HiddenDp.PlacementProperty);")]
    [InlineData("var other = new UnrelatedWriter(); other.SetValue(DependencyProperty.Other, Mode.Auto);")]
    [InlineData("var values = new int[20]; values[(int)flyout.Placement] = 1;")]
    public Task Descriptions_Placement_Reads_And_Unrelated_Dps_Are_Allowed(string body) => Verify(Method(body));

    [Fact]
    public Task Target_Typed_Return_And_Nested_Initializers_Use_Their_Property_Symbols() => Verify(Stubs + """
        namespace Cases
        {
            class Holder { public Native Existing { get; } = new(); public UnrelatedFlyout Other { get; } = new(); }
            class Sample
            {
                Native Build() => new() { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom };
                Holder Nested() => new() { Existing = { {|REACTOR_FLYOUT_001:Placement|} = Mode.Bottom }, Other = { Placement = Mode.Bottom } };
            }
        }
        """);

    [Fact]
    public Task Only_The_Exact_Apply_Method_Is_Exempt() => Verify(Stubs + """
        namespace Microsoft.UI.Reactor.Core
        {
            static class FlyoutPlacement
            {
                internal static void Apply(FB flyout, Mode placement)
                {
                    var dp = FB.PlacementProperty;
                    var local = flyout.ReadLocalValue(dp);
                    flyout.ClearValue(dp);
                    flyout.Placement = placement;
                    void Nested() { var key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                    Nested();
                    System.Action action = () => { var key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; };
                    action();
                }
                internal static void Apply(FB flyout) { var key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; {|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Bottom; }
                internal static void Apply<T>(FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                internal static void Apply(ref FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                internal static void Other(FB flyout) { flyout.ClearValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|}); }
            }
        }
        namespace Other
        {
            static class FlyoutPlacement
            {
                internal static void Apply(FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; var key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|}; }
            }
        }
        """, "src/Reactor/Core/FlyoutPlacement.cs");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Dp_References_In_Initializers_And_Helper_Returns_Are_Guarded(bool field)
    {
        var stubs = Stubs;
        if (field)
        {
            stubs = stubs.Replace("public static DependencyProperty PlacementProperty { get; } = new();",
                "public static readonly DependencyProperty PlacementProperty = new();", StringComparison.Ordinal);
            Assert.Contains("public static readonly DependencyProperty PlacementProperty = new();", stubs);
        }
        return Verify(stubs + """
            namespace Microsoft.UI.Reactor.Core
            {
                static class FlyoutPlacement
                {
                    internal static void Apply(FB flyout, Mode placement) { flyout.ClearValue(FB.PlacementProperty); }
                }
            }
            namespace Cases
            {
                class FieldReferences
                {
                    static readonly DependencyProperty Key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|};
                    DependencyProperty KeyProperty { get; } = {|REACTOR_FLYOUT_001:PlacementProperty|};
                    DependencyProperty Read() => {|REACTOR_FLYOUT_001:FB.PlacementProperty|};
                    string Name() => nameof({|REACTOR_FLYOUT_001:FB.PlacementProperty|});
                }
            }
            """);
    }

    [Fact]
    public Task A_Decoy_File_And_Generated_Code_Cannot_Grant_An_Exemption() => Verify(
        "// <auto-generated/>\n" + Method("{|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Bottom; var key = {|REACTOR_FLYOUT_001:FB.PlacementProperty|};"),
        "src/Reactor/Flex/Core/FlyoutPlacement.g.cs");

    [Theory]
    [InlineData("class Unrelated { public int Placement { get; set; } }")]
    [InlineData("namespace Other { class FlyoutPlacement { } }")]
    public Task Missing_WinUI_References_Without_The_Framework_Helper_Are_Allowed(string source) => Verify(source);

    [Theory]
    [InlineData("FlyoutBase", true)]
    [InlineData("Placement", true)]
    [InlineData("PlacementProperty", true)]
    [InlineData("FlyoutBase", false)]
    [InlineData("Placement", false)]
    [InlineData("PlacementProperty", false)]
    public Task Missing_Native_Symbols_Fail_Only_When_The_Framework_Helper_Is_Defined(string missing, bool helper)
    {
        var source = """
            namespace Microsoft.UI.Xaml.Controls.Primitives
            {
                class FlyoutBase
                {
                    public int Placement { get; set; }
                    public static object PlacementProperty { get; } = new();
                }
            }
            """;
        var declaration = missing switch
        {
            "FlyoutBase" => "class FlyoutBase",
            "Placement" => "int Placement",
            _ => "object PlacementProperty",
        };
        Assert.Contains(declaration, source);
        source = source.Replace(declaration, declaration + "Missing", StringComparison.Ordinal);
        source += helper
            ? "\nnamespace Microsoft.UI.Reactor.Core { class {|#0:FlyoutPlacement|} { } }"
            : "\nclass Unrelated { }";
        const string nativeName = "Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase";
        return Verify(source, expected: helper
            ? [new DiagnosticResult("REACTOR_FLYOUT_002", DiagnosticSeverity.Error).WithLocation(0)
                .WithArguments(missing == "FlyoutBase" ? nativeName : nativeName + "." + missing)]
            : []);
    }

    [Fact]
    public Task A_Helper_Without_Apply_Still_Diagnoses_Writes_Instead_Of_Initialization_Failure() => Verify(Stubs + """
        namespace Microsoft.UI.Reactor.Core
        {
            static class FlyoutPlacement
            {
                internal static void Other(FB flyout)
                {
                    {|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Auto;
                    flyout.ClearValue({|REACTOR_FLYOUT_001:FB.PlacementProperty|});
                }
            }
        }
        """);

    [Theory]
    [InlineData(false, "nowarn")]
    [InlineData(false, "compiler-warning")]
    [InlineData(false, "editorconfig-none")]
    [InlineData(false, "editorconfig-warning")]
    [InlineData(false, "pragma")]
    [InlineData(true, "nowarn")]
    [InlineData(true, "compiler-warning")]
    [InlineData(true, "editorconfig-none")]
    [InlineData(true, "editorconfig-warning")]
    [InlineData(true, "pragma")]
    public async Task Flyout_Diagnostics_Cannot_Be_Disabled_Or_Downgraded(bool initialization, string configuration)
    {
        var id = initialization ? "REACTOR_FLYOUT_002" : "REACTOR_FLYOUT_001";
        var source = initialization
            ? "namespace Microsoft.UI.Reactor.Core { class {|#0:FlyoutPlacement|} { } }"
            : Method("{|#0:flyout.Placement|} = Mode.Auto;");
        if (configuration == "pragma") source = $"#pragma warning disable {id}\n" + source;

        var test = new CSharpAnalyzerTest<FlyoutPlacementWriteAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };
        test.TestState.Sources.Add(("/src/FlyoutGuard.cs", source));
        var expected = new DiagnosticResult(id, DiagnosticSeverity.Error).WithLocation(0);
        if (initialization) expected = expected.WithArguments("Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase");
        test.ExpectedDiagnostics.Add(expected);
        test.SolutionTransforms.Add((solution, projectId) =>
        {
            solution = solution.WithProjectParseOptions(projectId, new CSharpParseOptions(LanguageVersion.Preview));
            if (configuration is "nowarn" or "compiler-warning")
            {
                var options = solution.GetProject(projectId)!.CompilationOptions!;
                var severity = configuration == "nowarn" ? ReportDiagnostic.Suppress : ReportDiagnostic.Warn;
                solution = solution.WithProjectCompilationOptions(projectId,
                    options.WithSpecificDiagnosticOptions(options.SpecificDiagnosticOptions.SetItem(id, severity)));
            }
            return solution;
        });
        if (configuration.StartsWith("editorconfig-", StringComparison.Ordinal))
        {
            var severity = configuration["editorconfig-".Length..];
            test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig",
                $"root = true\n\n[*.cs]\ndotnet_diagnostic.{id}.severity = {severity}\n"));
        }
        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task Actual_WinUI_Projection_Resolves_Placement_And_The_Static_Dp_Property() => Verify("""
        using FB = Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase;
        class Sample
        {
            void M(FB flyout, bool flag)
            {
                {|REACTOR_FLYOUT_001:flyout.Placement|} = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom;
                var dp = {|REACTOR_FLYOUT_001:FB.PlacementProperty|};
                flyout.ClearValue(dp);
                var copy = dp;
                flyout.SetValue(copy, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Auto);
            }
        }
        """, winUI: true);
}
