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
/// builder's own four-double <c>ChartElement&lt;T&gt;.Margin</c>, and every FitParent overload (core, line/bar/area,
/// pie, tree and force graph).
/// </summary>
public class FitParentAnalyzerTests
{
    private const string AllStubs = """
        #nullable enable
        namespace Microsoft.UI.Xaml
        {
            public struct Thickness { public Thickness(double l, double t, double r, double b) { } }
        }
        namespace System.Runtime.CompilerServices
        {
            public static class IsExternalInit { }
        }
        namespace Microsoft.UI.Reactor.Core
        {
            public abstract record Element;
            public sealed record TextBlockElement : Element;
            public sealed record StackElement : Element { public int Orientation { get; init; } }
            public sealed record BorderElement : Element;
            public sealed record SemanticElement : Element;
            // Stand-in for the WinUI StackPanel a `.Set(sp => sp.Orientation = …)` writes to.
            public sealed class StackPanelStub { public int Orientation; }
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
                public static T OnMount<T>(this T el, Action<object> action) where T : Element => el;
                public static T OnMountAdd<T>(this T el, Action<object> action) where T : Element => el;
                public static T ApplyStyle<T>(this T el, string styleName) where T : Element => el;
                public static SemanticElement Semantics<T>(this T el, string label) where T : Element => new();
                public static StackElement Set(this StackElement el, Action<StackPanelStub> configure) => el;
            }
            public static class FlexExtensions
            {
                public static T Flex<T>(this T el, double grow = 0, double basis = double.NaN) where T : Element => el;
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
            public sealed class TreeChartElement<T> { }
            public sealed class ForceGraphElement { }
            public static class Charts
            {
                public static ChartElement<T> LineChart<T>(T[] data) => new();
                public static PieChartElement<T> PieChart<T>(T[] data) => new();
                public static TreeChartElement<T> TreeChart<T>(T root) => new();
                public static ForceGraphElement ForceGraph() => new();
                public static Element FitParent<T>(this ChartElement<T> chart, FitParentOptions? options = null) => new TextBlockElement();
                public static Element FitParent<T>(this PieChartElement<T> chart, FitParentOptions? options = null) => new TextBlockElement();
                public static Element FitParent<T>(this TreeChartElement<T> chart, FitParentOptions? options = null) => new TextBlockElement();
                public static Element FitParent(this ForceGraphElement chart, FitParentOptions? options = null) => new TextBlockElement();
            }
        }
        namespace App
        {
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Charting;
            using Microsoft.UI.Reactor.Core;
            using static Microsoft.UI.Reactor.Factories;
            using static Microsoft.UI.Reactor.Charting.Charts;
            public static class AppExtensions
            {
                // An app-defined, receiver-preserving modifier: opaque to the analyzers.
                public static T Tagged<T>(this T el) where T : Element => el;
            }
            public class C
            {
                private readonly int[] d = { 1, 2, 3 };
                private readonly Element field = new TextBlockElement();
                private Element Make() => FitParent((w, h) => TextBlock("x"));
                private readonly ChartElement<int> chart = LineChart(new[] { 1 }).Margin(60, 20, 20, 40);
                private static ChartElement<int> Builder() => LineChart(new[] { 1 }).Margin(60, 20, 20, 40);
                private static FitParentOptions Opts(out double value) { value = 40; return new FitParentOptions(); }
                private static System.Threading.Tasks.Task<double> Gap() => System.Threading.Tasks.Task.FromResult(40.0);
                public object M() =>
        """;

    // The Reactor stubs compile into their own referenced assembly, as the real Reactor does, so
    // the analyzers' assembly-identity checks can tell Reactor APIs from the app's own helpers.
    private static readonly string ReactorStubs = AllStubs.Substring(0, AllStubs.IndexOf("namespace App", global::System.StringComparison.Ordinal));
    private static readonly string Stubs = "#nullable enable\n" + AllStubs.Substring(AllStubs.IndexOf("namespace App", global::System.StringComparison.Ordinal));

    private static TTest WithReactor<TTest>(TTest test) where TTest : Microsoft.CodeAnalysis.Testing.AnalyzerTest<DefaultVerifier>
    {
        test.TestState.AdditionalProjects["Reactor"].Sources.Add(ReactorStubs);
        test.TestState.AdditionalProjectReferences.Add("Reactor");
        return test;
    }
    private const string Tail = """
        ;
            }
        }
        """;

    private static Task VerifyMargin(string expression, string extraSource = "") =>
        WithReactor(new CSharpAnalyzerTest<FitParentChartMarginAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + expression + Tail + extraSource,
        }).RunAsync(TestContext.Current.CancellationToken);

    private static Task VerifyStack(string expression, string extraSource = "") =>
        WithReactor(new CSharpAnalyzerTest<FitParentUnsizedStackAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + expression + Tail + extraSource,
        }).RunAsync(TestContext.Current.CancellationToken);

    private static Task VerifyMarginFix(string before, string after) =>
        WithReactor(new CSharpCodeFixTest<FitParentChartMarginAnalyzer, FitParentChartMarginCodeFix, DefaultVerifier>
        {
            TestCode = Stubs + before + Tail,
            FixedCode = Stubs + after + Tail,
        }).RunAsync(TestContext.Current.CancellationToken);

    // User-defined look-alikes in their own namespace: an inner-scope extension and same-named
    // members bind ahead of the Reactor ones, so only the semantic gates keep these quiet.
    private const string LookAlikes = """

        namespace App.LookAlike
        {
            using Microsoft.UI.Reactor;
            using Microsoft.UI.Reactor.Core;
            using static Microsoft.UI.Reactor.Charting.Charts;
            public static class UserExtensions
            {
                public static Element Margin(this Element e, double l, double t, double r, double b) => e;
                // A fluent wrapper that supplies the missing size: Border(child).Height(240) in real code.
                public static Element InSizedBorder(this Element child) => Factories.Border(child).Height(240);
                // A helper that turns the stack horizontal.
                public static StackElement Horizontal(this StackElement stack) => stack with { Orientation = 1 };
            }
            public class D
            {
                private readonly int[] d = { 1 };
                private static Element VStack(params Element?[] children) => new TextBlockElement();
                private static Element FitParent(System.Func<double, double, Element> render) => render(1, 1);
                public object UserMargin() => LineChart(d).FitParent().Margin(1, 2, 3, 4);
                public object UserStack() => VStack(Factories.FitParent((w, h) => Factories.TextBlock("x")));
                public object UserFitParent() => Factories.VStack(FitParent((w, h) => Factories.TextBlock("x")));
                public object UserWrapper() => Factories.VStack(Factories.FitParent((w, h) => Factories.TextBlock("x")).InSizedBorder());
                public object UserStackHelper() => Factories.VStack(Factories.FitParent((w, h) => Factories.TextBlock("x"))).Horizontal();
                public object UserStaticStackHelper() => UserExtensions.Horizontal(Factories.VStack(Factories.FitParent((w, h) => Factories.TextBlock("x"))));
                private static StackElement MakeHorizontal(StackElement stack) => stack with { Orientation = 1 };
                public object UserPlainHelper() => MakeHorizontal(Factories.VStack(Factories.FitParent((w, h) => Factories.TextBlock("x"))));
            }
        }
        """;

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

    [Fact]
    public Task Chart_Fires_Through_Layout_Modifiers_After_FitParent() =>
        VerifyMargin("LineChart(d).FitParent().Height(300).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}");

    [Fact]
    public Task Chart_Fires_Through_A_Flex_Modifier() =>
        VerifyMargin("LineChart(d).FitParent().Flex(grow: 1, basis: 0).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}");

    [Fact]
    public Task Chart_Fires_For_A_Qualified_Factory_Root() =>
        VerifyMargin("Charts.LineChart(d).Title(\"t\").FitParent().{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}");

    [Fact]
    public Task Chart_Message_Elides_A_Literal_That_Spans_Lines() =>
        WithReactor(new CSharpAnalyzerTest<FitParentChartMarginAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + "LineChart(d).FitParent().{|#0:Margin(double.Parse(@\"40\n\"), 10, 10, 30)|}" + Tail,
            ExpectedDiagnostics =
            {
                new DiagnosticResult(FitParentChartMarginAnalyzer.DiagnosticId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    .WithLocation(0)
                    .WithArguments(".Margin(..., 10, 10, 30)"),
            },
        }).RunAsync(TestContext.Current.CancellationToken);

    [Fact]
    public Task Chart_Message_Quotes_A_Multi_Line_Call_On_One_Line() =>
        WithReactor(new CSharpAnalyzerTest<FitParentChartMarginAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + "LineChart(d).FitParent().{|#0:Margin(40,\n                    10, 10, 30)|}" + Tail,
            ExpectedDiagnostics =
            {
                new DiagnosticResult(FitParentChartMarginAnalyzer.DiagnosticId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    .WithLocation(0)
                    .WithArguments(".Margin(40, 10, 10, 30)"),
            },
        }).RunAsync(TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("LineChart(d).Margin(40, 10, 10, 30).FitParent()")]
    [InlineData("LineChart(d).Margin(60, 20, 20, 40).FitParent().Margin(4, 8, 12, 16)")]
    [InlineData("chart.FitParent().Margin(4, 8, 12, 16)")]
    [InlineData("Builder().FitParent().Margin(4, 8, 12, 16)")]
    [InlineData("Charts.FitParent(LineChart(d).Margin(60, 20, 20, 40)).Margin(4, 8, 12, 16)")]
    [InlineData("LineChart(d).FitParent().Margin(8)")]
    [InlineData("LineChart(d).FitParent().Margin(8, 4)")]
    [InlineData("LineChart(d).FitParent().Margin(1, 2, 3)")]
    [InlineData("LineChart(d).FitParent().Margin(new Microsoft.UI.Xaml.Thickness(1, 2, 3, 4))")]
    [InlineData("PieChart(d).FitParent().Margin(1, 2, 3, 4)")]
    [InlineData("TreeChart(1).FitParent().Margin(1, 2, 3, 4)")]
    [InlineData("ForceGraph().FitParent().Margin(1, 2, 3, 4)")]
    [InlineData("FitParent((w, h) => TextBlock(\"x\")).Margin(1, 2, 3, 4)")]
    [InlineData("Border(LineChart(d).FitParent()).Margin(1, 2, 3, 4)")]
    [InlineData("LineChart(d).FitParent().Semantics(\"Revenue\").Margin(1, 2, 3, 4)")]
    [InlineData("LineChart(d).FitParent().Tagged().Margin(1, 2, 3, 4)")]
    [InlineData("TextBlock(\"x\").Margin(1, 2, 3, 4)")]
    public Task Chart_Silent_On_Valid_Code(string expression) => VerifyMargin(expression);

    [Fact]
    public Task Chart_Silent_On_A_User_Margin_Extension() => VerifyMargin("null", LookAlikes);

    [Fact]
    public Task Chart_Fix_Moves_Margin_Before_FitParent() =>
        VerifyMarginFix(
            "LineChart(d).Title(\"t\").FitParent(new FitParentOptions()).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}",
            "LineChart(d).Title(\"t\").Margin(40, 10, 10, 30).FitParent(new FitParentOptions())");

    [Fact]
    public Task Chart_Fix_Moves_Margin_Past_Layout_Modifiers() =>
        VerifyMarginFix(
            "LineChart(d).FitParent().Height(300).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}",
            "LineChart(d).Margin(40, 10, 10, 30).FitParent().Height(300)");

    [Fact]
    public Task Chart_Fix_Keeps_Multi_Line_Chain_Layout() =>
        VerifyMarginFix(
            """
            LineChart(d)
                            .Title("t")
                            .FitParent()
                            .Height(300)
                            .{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}
            """,
            """
            LineChart(d)
                            .Title("t")
                            .Margin(40, 10, 10, 30)
                            .FitParent()
                            .Height(300)
            """);

    [Fact]
    public Task Chart_No_Fix_For_Static_FitParent_Call()
    {
        const string code = "Charts.FitParent(LineChart(d)).{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}";
        return VerifyMarginFix(code, code);
    }

    [Fact]
    public Task Chart_No_Fix_When_The_Move_Crosses_An_Await()
    {
        // The calls the margin would move past would then run after the await.
        const string code = "(System.Func<System.Threading.Tasks.Task<object>>)(async () => LineChart(d).FitParent().{|REACTOR_CHART_001:Margin(await Gap(), 10, 10, 30)|})";
        return VerifyMarginFix(code, code);
    }

    [Fact]
    public Task Chart_No_Fix_When_The_Chain_Spans_A_Directive()
    {
        // The #else branch is disabled text; moving it would break the other configuration.
        const string code = """
            LineChart(d)
            #if DEBUG
                            .FitParent(new FitParentOptions())
            #else
                            .FitParent()
            #endif
                            .{|REACTOR_CHART_001:Margin(40, 10, 10, 30)|}
            """;
        return VerifyMarginFix(code, code);
    }

    [Fact]
    public Task Chart_No_Fix_For_An_Explicit_Generic_Margin()
    {
        // ChartElement<T>.Margin is not generic, so the moved call would not compile.
        const string code = "LineChart(d).FitParent().{|REACTOR_CHART_001:Margin<Element>(40, 10, 10, 30)|}";
        return VerifyMarginFix(code, code);
    }

    [Fact]
    public Task Chart_No_Fix_When_The_Move_Could_Reorder_Evaluation()
    {
        // `left` is assigned by the FitParent options call. Moved ahead of it, the margin would read
        // the variable before its declaration.
        const string code = "LineChart(d).FitParent(Opts(out var left)).{|REACTOR_CHART_001:Margin(left, 10, 10, 30)|}";
        return VerifyMarginFix(code, code);
    }

    // ── REACTOR_LAYOUT_001 ─────────────────────────────────────────────────

    [Fact]
    public Task Stack_Fires_For_Core_FitParent_In_VStack() =>
        VerifyStack("VStack(TextBlock(\"t\"), {|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\")))");

    [Fact]
    public Task Stack_Fires_For_HStack_With_Only_A_Cross_Axis_Size() =>
        VerifyStack("HStack(8, {|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\")).Height(100))");

    [Fact]
    public Task Stack_Fires_For_Qualified_VStack() =>
        VerifyStack("Factories.VStack(Factories.{|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\")))");

    [Fact]
    public Task Stack_Fires_For_Chart_FitParent_Sized_Only_On_The_Builder() =>
        VerifyStack("VStack(LineChart(d).Height(200).{|REACTOR_LAYOUT_001:FitParent|}())");

    [Fact]
    public Task Stack_Fires_For_Chart_FitParent_With_Unrelated_Modifiers() =>
        VerifyStack("VStack(PieChart(d).{|REACTOR_LAYOUT_001:FitParent|}().Width(300).Margin(4))");

    [Fact]
    public Task Stack_Fires_For_Tree_And_Force_Graph_FitParent() =>
        VerifyStack("VStack(TreeChart(1).{|REACTOR_LAYOUT_001:FitParent|}(), ForceGraph().{|REACTOR_LAYOUT_001:FitParent|}())");

    [Fact]
    public Task Stack_Fires_When_The_Stack_Chain_Keeps_Its_Orientation() =>
        VerifyStack("VStack({|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\"))).Margin(4) with { }");

    [Fact]
    public Task Stack_Fires_Through_A_Static_Orientation_Preserving_Modifier() =>
        VerifyStack("ElementExtensions.Margin(VStack({|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\"))), 4)");

    [Fact]
    public Task Stack_Fires_When_A_Reactor_Factory_Consumes_The_Stack() =>
        VerifyStack("Border(VStack({|REACTOR_LAYOUT_001:FitParent|}((w, h) => TextBlock(\"x\"))))");

    [Fact]
    public Task Stack_Message_Names_Stack_And_Axis() =>
        WithReactor(new CSharpAnalyzerTest<FitParentUnsizedStackAnalyzer, DefaultVerifier>
        {
            TestCode = Stubs + "HStack({|#0:FitParent|}((w, h) => TextBlock(\"x\")))" + Tail,
            ExpectedDiagnostics =
            {
                new DiagnosticResult(FitParentUnsizedStackAnalyzer.DiagnosticId, Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    .WithLocation(0)
                    .WithArguments("HStack", "Width", "width"),
            },
        }).RunAsync(TestContext.Current.CancellationToken);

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
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).OnMount(fe => { }))")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).OnMountAdd(fe => { }))")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\")).ApplyStyle(\"Tall\"))")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\"))) with { Orientation = 1 }")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\"))).Set(sp => sp.Orientation = 1)")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\"))).OnMount(fe => { })")]
    [InlineData("VStack(FitParent((w, h) => TextBlock(\"x\"))).ApplyStyle(\"Horizontal\")")]
    [InlineData("ElementExtensions.Set(VStack(FitParent((w, h) => TextBlock(\"x\"))), sp => sp.Orientation = 1)")]
    [InlineData("ElementExtensions.Set(configure: sp => sp.Orientation = 1, el: VStack(FitParent((w, h) => TextBlock(\"x\"))))")]
    public Task Stack_Silent_On_Valid_Or_Opaque_Code(string expression) => VerifyStack(expression);

    [Fact]
    public Task Stack_Silent_On_User_Look_Alikes_And_Opaque_Extensions() => VerifyStack("null", LookAlikes);
}