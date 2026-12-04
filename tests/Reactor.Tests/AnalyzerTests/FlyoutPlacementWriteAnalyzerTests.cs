using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.UI.Reactor.Analyzers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Semantic write detection and bounded local DP-alias propagation for issue #964.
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

    private static Task Verify(string source, string path = "Test.cs", bool winUI = false)
        => VerifyWithCancellation(source, path, winUI, TestContext.Current.CancellationToken);

    private static async Task VerifyWithCancellation(string source, string path, bool winUI, CancellationToken cancellationToken)
    {
        var test = new CSharpAnalyzerTest<FlyoutPlacementWriteAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = ReferenceAssemblies.Net.Net80,
        };
        test.TestState.Sources.Add((path, source));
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
    [InlineData("{|REACTOR_FLYOUT_001:flyout.SetValue(FB.PlacementProperty, Mode.Auto)|};")]
    [InlineData("{|REACTOR_FLYOUT_001:flyout.SetValue(value: Mode.Bottom, dp: PlacementProperty)|};")]
    [InlineData("{|REACTOR_FLYOUT_001:((DependencyObject)flyout).ClearValue(FB.PlacementProperty)|};")]
    public Task Native_Writes_Are_Diagnostics(string body) => Verify(Method(body));

    [Theory]
    [InlineData("var dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.SetValue(dp, Mode.Bottom)|};")]
    [InlineData("var dp = FB.PlacementProperty; var copy = dp; dp = DependencyProperty.Other; {|REACTOR_FLYOUT_001:flyout.ClearValue(copy)|};")]
    [InlineData("var dp = DependencyProperty.Other; dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};")]
    [InlineData("var dp = DependencyProperty.Other; if (flag) dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.SetValue(dp, Mode.Bottom)|};")]
    [InlineData("var dp = flag ? FB.PlacementProperty : DependencyProperty.Other; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};")]
    [InlineData("var dp = DependencyProperty.Other; while (flag) { dp = FB.PlacementProperty; flag = false; } {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};")]
    [InlineData("var dp = DependencyProperty.Other; for (int i = 0; i < 2; i++) dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};")]
    [InlineData("void Local() { var dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|}; } Local();")]
    [InlineData("System.Action action = () => { var dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|}; }; action();")]
    [InlineData("var dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.SetValue(dp, dp = DependencyProperty.Other)|}; flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; if (false) dp = DependencyProperty.Other; {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};")]
    [InlineData("object dp = FB.PlacementProperty; {|REACTOR_FLYOUT_001:flyout.ClearValue((DependencyProperty)dp)|};")]
    [InlineData("var dp = FB.PlacementProperty; var copy = dp ?? DependencyProperty.Other; {|REACTOR_FLYOUT_001:flyout.ClearValue(copy)|};")]
    public Task Scalar_Local_Dp_Aliases_Are_Followed(string body) => Verify(Method(body));

    // These are deliberate coverage limits, not claims that the bypass is safe.
    // A direct native write must still be diagnosed in every excluded body.
    [Theory]
    [InlineData("var dp = FB.PlacementProperty; try { flyout.ClearValue(dp); } catch { }")]
    [InlineData("var dp = FB.PlacementProperty; try { } finally { flyout.ClearValue(dp); }")]
    [InlineData("var dp = FB.PlacementProperty; try { } catch (System.Exception) when (flag) { flyout.ClearValue(dp); }")]
    [InlineData("var dp = FB.PlacementProperty; switch (flag) { case true: flyout.ClearValue(dp); break; }")]
    [InlineData("var dp = flag switch { true => FB.PlacementProperty, false => DependencyProperty.Other }; flyout.ClearValue(dp);")]
    [InlineData("if (FB.PlacementProperty is DependencyProperty dp) flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; int count; (dp, count) = (DependencyProperty.Other, 1); flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; void Reset(ref DependencyProperty value) => value = DependencyProperty.Other; Reset(ref dp); flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; void Reset(out DependencyProperty value) => value = DependencyProperty.Other; Reset(out dp); flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; ref var alias = ref dp; alias = DependencyProperty.Other; flyout.ClearValue(dp);")]
    public Task Complex_Bodies_Do_Not_Infer_Aliases_But_Keep_Direct_Symbol_Guards(string body) => Verify(Method(body +
        " {|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Auto; {|REACTOR_FLYOUT_001:flyout.ClearValue(FB.PlacementProperty)|};"));

    [Theory]
    [InlineData("var pair = (FB.PlacementProperty, 0); flyout.ClearValue(pair.Item1);")]
    [InlineData("var pair = ((FB.PlacementProperty, 0), 0); flyout.ClearValue(pair.Item1.Item1);")]
    [InlineData("object boxed = (FB.PlacementProperty, 0); var pair = ((DependencyProperty, int))boxed; flyout.ClearValue(pair.Item1);")]
    [InlineData("var values = new[] { FB.PlacementProperty }; flyout.ClearValue(values[0]);")]
    [InlineData("var dp = FB.PlacementProperty; System.Action reset = () => dp = DependencyProperty.Other; reset(); flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; void Write() => flyout.ClearValue(dp); Write();")]
    [InlineData("DependencyProperty Key() => FB.PlacementProperty; flyout.ClearValue(Key());")]
    [InlineData("void Write(DependencyProperty key) => flyout.ClearValue(key); Write(FB.PlacementProperty);")]
    public Task Tuple_Heap_And_Cross_Body_Origins_Are_Not_Inferred(string body) => Verify(Method(body));

    [Theory]
    [InlineData("var description = new Description { Placement = Mode.Auto }; var copy = description with { Placement = Mode.Bottom };")]
    [InlineData("Description description = new() { Placement = Mode.Auto };")]
    [InlineData("Description description = new(); description = new() { Placement = Mode.Auto }; Description[] items = [new() { Placement = Mode.Bottom }];")]
    [InlineData("var unrelated = new UnrelatedFlyout { Placement = Mode.Auto }; unrelated.Placement = Mode.Bottom;")]
    [InlineData("var hidden = new Hidden { Placement = 3 }; hidden.Placement++;")]
    [InlineData("var value = flyout.Placement; var dp = FB.PlacementProperty; var local = flyout.ReadLocalValue(dp);")]
    [InlineData("flyout.SetValue(DependencyProperty.Other, Mode.Auto); flyout.ClearValue(DependencyProperty.Other);")]
    [InlineData("flyout.SetValue(Other.FlyoutBase.PlacementProperty, Mode.Auto);")]
    [InlineData("var other = new UnrelatedWriter(); other.SetValue(FB.PlacementProperty, Mode.Auto); other.ClearValue(FB.PlacementProperty);")]
    [InlineData("var dp = FB.PlacementProperty; dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; if (true) dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = FB.PlacementProperty; if (flag) dp = DependencyProperty.Other; else dp = DependencyProperty.Other; flyout.ClearValue(dp);")]
    [InlineData("var dp = DependencyProperty.Other; { var copy = FB.PlacementProperty; } flyout.ClearValue(dp);")]
    [InlineData("var values = new int[20]; values[(int)flyout.Placement] = 1;")]
    public Task Descriptions_Reads_And_Unrelated_Writes_Are_Allowed(string body) => Verify(Method(body));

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
                    flyout.ClearValue(FB.PlacementProperty);
                    flyout.Placement = placement;
                    void Nested() { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                    Nested();
                }
                internal static void Apply(FB flyout) { {|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Bottom; }
                internal static void Apply<T>(FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                internal static void Apply(ref FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
                internal static void Other(FB flyout) { {|REACTOR_FLYOUT_001:flyout.ClearValue(FB.PlacementProperty)|}; }
            }
        }
        namespace Other
        {
            static class FlyoutPlacement
            {
                internal static void Apply(FB flyout, Mode placement) { {|REACTOR_FLYOUT_001:flyout.Placement|} = placement; }
            }
        }
        """, "src/Reactor/Core/FlyoutPlacement.cs");

    [Fact]
    public Task A_Decoy_File_And_Generated_Code_Cannot_Grant_An_Exemption() => Verify(
        "// <auto-generated/>\n" + Method("{|REACTOR_FLYOUT_001:flyout.Placement|} = Mode.Bottom;"),
        "src/Reactor/Flex/Core/FlyoutPlacement.g.cs");

    [Fact]
    public Task Missing_WinUI_References_Do_Not_Produce_Diagnostics() => Verify("class Unrelated { public int Placement { get; set; } }");

    [Fact]
    public Task Actual_WinUI_Projection_Resolves_Placement_And_The_Static_Dp_Property() => Verify("""
        using FB = Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase;
        class Sample
        {
            void M(FB flyout, bool flag)
            {
                {|REACTOR_FLYOUT_001:flyout.Placement|} = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom;
                var dp = FB.PlacementProperty;
                {|REACTOR_FLYOUT_001:flyout.ClearValue(dp)|};
                var copy = dp;
                {|REACTOR_FLYOUT_001:flyout.SetValue(copy, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Auto)|};
            }
        }
        """, winUI: true);
}
