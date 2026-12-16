using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.UI.Reactor.Analyzers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Tests for <see cref="FitParentChartMarginAnalyzer"/> (<c>REACTOR_CHART_001</c>), its code fix,
/// and <see cref="FitParentUnsizedStackAnalyzer"/> (<c>REACTOR_LAYOUT_001</c>), issue #174.
/// Both analyzers bind through the semantic model, so the stubs reproduce the real namespaces,
/// type names and overload shapes: the generic layout <c>Margin</c> overloads next to the
/// builder's own four-double <c>ChartElement&lt;T&gt;.Margin</c>, and every FitParent overload.
/// </summary>
public class FitParentAnalyzerTests
{
    private const string Stubs = """
        #nullable enable
        namespace Microsoft.UI.Xaml
        {
            public struct Thickness { public Thickness(double l, double t, double r, double b) { } }
        }
        namespace Microsoft.UI.Reactor.Core
        {
            public abstract class Element { }
            public sealed class TextBlockElement : Element { }
            public sealed class StackElement : Element { }
            public sealed class BorderElement : Element { }
        }
        namespace Microsoft.UI.Reactor
        {
            using System;
            using Microsoft.UI.Reactor.Core;
            public sealed class FitParentOptions { }
            public static class Factories
            {
                public static TextBlockElement TextBlock(string text) => new();
                public static BorderElement Border(Element child) => new();
                public static StackElement VStack(params Element?[] children) => new();
                public static StackElement VStack(double spacing, params Element?[] children) => new();
                public static StackElement HStack(params Element?[] children) => new();
                public static StackElement HStack(double spacing, params Element?[] children) => new();
                public static StackElement FlexColumn(params Element?[] children) => new();
                public static Element FitParent(Func<double, double, Element> render, FitParentOptions? options = null) => render(1, 1);
            }
            public static class ElementExtensions
            {
                public static T Margin<T>(this T el, double uniform) where T : Element => el;
                public static T Margin<T>(this T el, double horizontal, double vertical) where T : Element => el;
                public static T Margin<T>(this T el, double left = 0.0, double top = 0.0, double right = 0.0, double bottom = 0.0) where T : Element => el;
                public static T Margin<T>(this T el, Microsoft.UI.Xaml.Thickness thickness) where T : Element => el;
                public static T Width<T>(this T el, double width) where T : Element => el;
                public static T Height<T>(this T el, double height) where T : Element => el;
                public static T MinWidth<T>(this T el, double w) where T : Element => el;
                public static T MinHeight<T>(this T el, double h) where T : Element => el;
                public static T Size<T>(this T el, double width, double height) where T : Element => el;
            }
        }
        namespace Microsoft.UI.Reactor.Charting
        {
            using System;
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Core;
            public sealed class ChartElement<T>
            {
                public ChartElement<T> Margin(double left, double top, double right, double bottom) => this;
                public ChartElement<T> Height(double height) => this;
                public ChartElement<T> Title(string title) => this;
            }
            public sealed class PieChartElement<T>
            {
                public PieChartElement<T> Width(double width) => this;
            }
            public static class Charts
            {
                public static ChartElement<T> LineChart<T>(T[] data) => new();
                public static PieChartElement<T> PieChart<T>(T[] data) => new();
                public static Element FitParent<T>(this ChartElement<T> chart, FitParentOptions? options = null) => new TextBlockElement();
                public static Element FitParent<T>(this PieChartElement<T> chart, FitParentOptions? options = null) => new TextBlockElement();
            }
        }
        namespace App
        {
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Charting;
            using Microsoft.UI.Reactor.Core;
            using static Microsoft.UI.Reactor.Factories;
            using static Microsoft.UI.Reactor.Charting.Charts;
            public class C
            {
                private readonly int[] d = { 1, 2, 3 };
                private readonly Element field = new TextBlockElement();
                private Element Make() => FitParent((w, h) => TextBlock("x"));
                public object M() =>
        """;

    private const string Tail = """
        ;
            }
        }
        """;

    private static Task VerifyMargin(string expression) =>
        new CSharpAnalyzerTest<FitParentChartMarginAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + expression + Tail,
        }.RunAsync(TestContext.Current.CancellationToken);

    private static Task VerifyStack(string expression) =>
        new CSharpAnalyzerTest<FitParentUnsizedStackAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + expression + Tail,
        }.RunAsync(TestContext.Current.CancellationToken);

    private static Task VerifyMarginFix(string before, string after) =>
        new CSharpCodeFixTest<FitParentChartMarginAnalyzer, FitParentChartMarginCodeFix, DefaultVerifier>
        {
            TestCode = Stubs + before + Tail,
            FixedCode = Stubs + after + Tail,
        }.RunAsync(TestContext.Current.CancellationToken);

    // ── REACTOR_CHART_001 ──────────────────────────────────────────────────

    [Fact]
    public Task Chart_Fires_For_Four_Argument_Margin_After_FitParent() =>
        VerifyMargin("LineChart(d).FitParent().{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}");

    [Fact]
    public Task Chart_Fires_With_Options_And_Named_Arguments() =>
        VerifyMargin("LineChart(d).FitParent(new FitParentOptions()).{|REACTOR_CHART_001:Margin(left: 40, top: 10, right: 10, bottom: 30)|}");

    [Fact]
    public Task Chart_Fires_For_Static_FitParent_Call() =>
        VerifyMargin("Charts.FitParent(LineChart(d)).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}");

    [Theory]
    [InlineData("LineChart(d).Margin(40, 10, 10, 30).FitParent()")]
    [InlineData("LineChart(d).FitParent().Margin(8)")]
    [InlineData("LineChart(d).FitParent().Margin(8, 4)")]
    [InlineData("LineChart(d).FitParent().Margin(1, 2, 3)")]
    [InlineData("LineChart(d).FitParent().Margin(new Microsoft.UI.Xaml.Thickness(1, 2, 3, 4))")]
    [InlineData("LineChart(d).FitParent().Height(300).Margin(1, 2, 3, 4)")]
    [InlineData("PieChart(d).FitParent().Margin(1, 2, 3, 4)")]
    [InlineData("FitParent((w, h) => TextBlock(\"x\")).Margin(1, 2, 3, 4)")]
    [InlineData("TextBlock(\"x\").Margin(1, 2, 3, 4)")]
    public Task Chart_Silent_On_Valid_Code(string expression) => VerifyMargin(expression);

    [Fact]
    public Task Chart_Fix_Moves_Margin_Before_FitParent() =>
        VerifyMarginFix(
            "LineChart(d).Title(\"t\").FitParent(new FitParentOptions()).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}",
            "LineChart(d).Title(\"t\").Margin(40, 10, 10, 30).FitParent(new FitParentOptions())");

    [Fact]
    public Task Chart_Fix_Keeps_Multi_Line_Chain_Layout() =>
        VerifyMarginFix(
            """
            LineChart(d)
                            .Title("t")
                            .FitParent()
                            .{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}
            """,
            """
            LineChart(d)
                            .Title("t")
                            .Margin(40, 10, 10, 30)
                            .FitParent()
            """);

    [Fact]
    public Task Chart_No_Fix_For_Static_FitParent_Call()
    {
        const string code = "Charts.FitParent(LineChart(d)).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}";
        return VerifyMarginFix(code, code);
    }

    // ── REACTOR_LAYOUT_001 ─────────────────────────────────────────────────

    [Fact]
    public Task Stack_Fires_For_Core_FitParent_In_VStack() =>
        VerifyStack("VStack(TextBlock(\"t\"), {|REACTOR_LAYOUT_001:FitParent((w, h) => TextBlock(\"x\"))|})");

    [Fact]
    public Task Stack_Fires_For_HStack_With_Only_A_Cross_Axis_Size() =>
        VerifyStack("HStack(8, {|REACTOR_LAYOUT_001:FitParent((w, h) => TextBlock(\"x\"))|}.Height(100))");

    [Fact]
    public Task Stack_Fires_For_Qualified_VStack() =>
        VerifyStack("Factories.VStack({|REACTOR_LAYOUT_001:Factories.FitParent((w, h) => TextBlock(\"x\"))|})");

    [Fact]
    public Task Stack_Fires_For_Chart_FitParent_Sized_Only_On_The_Builder() =>
        VerifyStack("VStack({|REACTOR_LAYOUT_001:LineChart(d).Height(200).FitParent()|})");

    [Fact]
    public Task Stack_Fires_For_Chart_FitParent_With_Unrelated_Modifiers() =>
        VerifyStack("VStack({|REACTOR_LAYOUT_001:PieChart(d).FitParent()|}.Width(300).Margin(4))");

    [Fact]
    public Task Stack_Message_Names_Stack_And_Axis() =>
        new CSharpAnalyzerTest<FitParentUnsizedStackAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + "HStack({|#0:FitParent((w, h) => TextBlock(\"x\"))|})" + Tail,
            ExpectedDiagnostics =
            {
                new DiagnosticResult(FitParentUnsizedStackAnalyzer.DiagnosticId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    .WithLocation(0)
                    .WithArguments("HStack", "Width", "width"),
            },
        }.RunAsync(TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).Height(240))")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).MinHeight(240))")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).Size(100, 200))")]
    [InlineData("VStack(LineChart(d).FitParent().Height(320))")]
    [InlineData("HStack(FitParent((w, h) => TextBlock(\"x\")).Width(240))")]
    [InlineData("HStack(FitParent((w, h) => TextBlock(\"x\")).MinWidth(240))")]
    [InlineData("VStack(Border(FitParent((w, h) => TextBlock(\"x\"))))")]
    [InlineData("VStack(field)")]
    [InlineData("VStack(Make())")]
    [InlineData("VStack(true ? FitParent((w, h) => TextBlock(\"x\")) : null)")]
    [InlineData("FlexColumn(FitParent((w, h) => TextBlock(\"x\")))")]
    [InlineData("Border(FitParent((w, h) => TextBlock(\"x\")))")]
    [InlineData("VStack(TextBlock(\"t\"), Border(TextBlock(\"u\")).Height(10))")]
    public Task Stack_Silent_On_Valid_Or_Opaque_Code(string expression) => VerifyStack(expression);
}
