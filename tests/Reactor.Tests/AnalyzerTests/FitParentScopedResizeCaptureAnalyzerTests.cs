using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.UI.Reactor.Analyzers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Tests for <see cref="FitParentScopedResizeCaptureAnalyzer"/> (<c>REACTOR_LAYOUT_002</c>): a
/// FitParent builder with <c>ScopedResize = true</c> that reads a local the parent measured. The
/// stubs live in a separate "Reactor" project so the analyzer's symbol checks see Reactor and WinUI
/// types from another assembly, as they would in a real app.
/// </summary>
public class FitParentScopedResizeCaptureAnalyzerTests
{
    private const string ReactorStubs = """
        #nullable enable
        namespace System.Runtime.CompilerServices
        {
            public static class IsExternalInit { }
        }
        namespace Windows.Foundation
        {
            public struct Size { public double Width; public double Height; }
        }
        namespace System.Numerics
        {
            public struct Vector2 { public float X; public float Y; }
        }
        namespace Microsoft.UI.Xaml
        {
            public class UIElement
            {
                public System.Numerics.Vector2 ActualSize => default;
                public Windows.Foundation.Size RenderSize => default;
            }
            public class FrameworkElement : UIElement
            {
                public double ActualWidth => 0;
                public double ActualHeight => 0;
                public double Width { get; set; }
            }
            public class Panel : FrameworkElement { }
        }
        namespace Microsoft.UI.Reactor.Core
        {
            public abstract record Element;
            public sealed record TextBlockElement : Element;
        }
        namespace Microsoft.UI.Reactor
        {
            using System;
            using Microsoft.UI.Reactor.Core;
            public sealed record FitParentOptions
            {
                public static FitParentOptions Default { get; } = new();
                public TimeSpan Debounce { get; init; }
                public bool ScaleDuringResize { get; init; }
                public bool ScopedResize { get; init; }
            }
            public static class Factories
            {
                public static TextBlockElement TextBlock(string text) => new();
                public static Element FitParent(Func<double, double, Element> render, FitParentOptions? options = null) => render(1, 1);
            }
        }
        """;

    private const string Head = """
        #nullable enable
        using System;
        using System.Linq;
        using Microsoft.UI.Reactor;
        using Microsoft.UI.Reactor.Core;
        using Microsoft.UI.Xaml;
        using static Microsoft.UI.Reactor.Factories;
        namespace App
        {
            public class C
            {
                static Element WideChart() => TextBlock("wide");
                static Element CompactChart() => TextBlock("compact");
                static Element Chart(double x) => TextBlock("chart");
                static FitParentOptions Make() => new() { ScopedResize = true };
                static readonly FitParentOptions ScopedField = new() { ScopedResize = true };
                static FitParentOptions ScopedProperty => new FitParentOptions { ScopedResize = true };
                readonly string label = "x";
                Element Render(Panel panel, FrameworkElement other, bool flag, FitParentOptions given, string color, int[] data)
                {

        """;

    private const string Tail = """

                }
            }
        }
        """;

    private static Task Verify(string body, params DiagnosticResult[] expected) =>
        VerifyWithSources(body, [], expected);

    private static Task VerifyWithSources(string body, string[] extraSources, params DiagnosticResult[] expected)
    {
        var test = new CSharpAnalyzerTest<FitParentScopedResizeCaptureAnalyzer, DefaultVerifier>
        {
            TestCode = Head + body + Tail,
        };
        foreach (var source in extraSources)
            test.TestState.Sources.Add(source);
        test.TestState.AdditionalProjects["Reactor"].Sources.Add(ReactorStubs);
        test.TestState.AdditionalProjectReferences.Add("Reactor");
        test.ExpectedDiagnostics.AddRange(expected);
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    private static DiagnosticResult Expect(string local, string measured, string suggestion) =>
        new DiagnosticResult(FitParentScopedResizeCaptureAnalyzer.DiagnosticId, Microsoft.CodeAnalysis.DiagnosticSeverity.Info)
            .WithLocation(0)
            .WithArguments(local, measured, suggestion);

    [Fact]
    public Task Flags_The_Reported_ActualWidth_Capture() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Flags_An_ActualHeight_Capture_And_Names_The_Height_Argument() =>
        Verify("""
            bool tall = panel.ActualHeight > 300;
            return FitParent((width, height) => {|#0:tall|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("tall", "ActualHeight", "height argument 'height'"));

    [Fact]
    public Task Flags_Once_At_The_First_Read_With_Both_Axes() =>
        Verify("""
            double aspect = panel.ActualWidth / panel.ActualHeight;
            return FitParent((w, h) => {|#0:aspect|} > 1 ? Chart(aspect) : Chart(-aspect), new() { ScopedResize = true });
            """,
            Expect("aspect", "ActualHeight and ActualWidth", "width argument 'w' and height argument 'h'"));

    [Theory]
    [InlineData("new FitParentOptions { Debounce = TimeSpan.Zero, ScopedResize = true }")]
    [InlineData("new FitParentOptions() { ScopedResize = (true) }")]
    [InlineData("FitParentOptions.Default with { ScopedResize = true }")]
    [InlineData("new FitParentOptions { ScopedResize = true } with { ScaleDuringResize = true }")]
    [InlineData("ScopedField")]
    [InlineData("ScopedProperty")]
    [InlineData("scoped")]
    [InlineData("scoped!")]
    public Task Flags_Every_Provably_Scoped_Options_Shape(string options) =>
        Verify($$"""
            var scoped = new FitParentOptions { ScopedResize = true };
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), {{options}});
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Follows_Named_Arguments_In_Any_Order() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return FitParent(options: new FitParentOptions { ScopedResize = true }, render: (w, h) => {|#0:wide|} ? WideChart() : CompactChart());
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Follows_Measurements_Through_Other_Locals() =>
        Verify("""
            double width = panel.ActualWidth;
            double half = width / 2;
            bool wide = half > 225;
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Flags_A_Local_Later_Reassigned_From_A_Measurement() =>
        Verify("""
            bool wide = false;
            if (flag) wide = panel.ActualWidth > 450;
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Theory]
    [InlineData("panel.ActualSize.X > 450", "ActualSize", "width argument 'w'")]
    [InlineData("panel.ActualSize.Y > 300", "ActualSize", "height argument 'h'")]
    [InlineData("panel.RenderSize.Width > 450", "RenderSize", "width argument 'w'")]
    [InlineData("panel.RenderSize.Height > 300", "RenderSize", "height argument 'h'")]
    [InlineData("panel.ActualSize.X > panel.ActualSize.Y", "ActualSize", "width argument 'w' and height argument 'h'")]
    public Task Flags_UIElement_Size_Vectors_By_Component(string measure, string measured, string suggestion) =>
        Verify($$"""
            bool wide = {{measure}};
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", measured, suggestion));

    [Fact]
    public Task Names_The_Axis_When_The_Builder_Discards_It() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return FitParent((_, _) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument"));

    [Fact]
    public Task Flags_A_Read_In_A_Lambda_Nested_In_The_Builder() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return FitParent(delegate (double w, double h)
            {
                Func<Element> pick = () => {|#0:wide|} ? WideChart() : CompactChart();
                return pick();
            }, new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Theory]
    // Scoping off or unknown.
    [InlineData("")]
    [InlineData(", null")]
    [InlineData(", default")]
    [InlineData(", FitParentOptions.Default")]
    [InlineData(", new FitParentOptions()")]
    [InlineData(", new FitParentOptions { ScaleDuringResize = true }")]
    [InlineData(", new FitParentOptions { ScopedResize = false }")]
    [InlineData(", new FitParentOptions { ScopedResize = flag }")]
    [InlineData(", FitParentOptions.Default with { ScopedResize = flag }")]
    [InlineData(", new FitParentOptions { ScopedResize = true } with { ScopedResize = false }")]
    [InlineData(", given")]
    [InlineData(", given with { Debounce = TimeSpan.Zero }")]
    [InlineData(", Make()")]
    [InlineData(", flag ? new FitParentOptions { ScopedResize = true } : null")]
    public Task Quiet_When_ScopedResize_Is_Not_Provably_True(string options) =>
        Verify($$"""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => wide ? WideChart() : CompactChart(){{options}});
            """);

    [Fact]
    public Task Quiet_When_A_Local_Options_Value_Is_Reassigned_To_Something_Unknown() =>
        Verify("""
            var options = new FitParentOptions { ScopedResize = true };
            if (flag) options = given;
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), options);
            """);

    [Theory]
    // The builder measures with its own arguments, or reads the element when it runs.
    [InlineData("(w, h) => w > 450 ? WideChart() : CompactChart()")]
    [InlineData("(w, h) => panel.ActualWidth > 450 ? WideChart() : CompactChart()")]
    [InlineData("(w, h) => { bool wide = panel.ActualWidth > 450; return wide ? WideChart() : CompactChart(); }")]
    // Ordinary captures: data, colors, parameters, fields.
    [InlineData("(w, h) => TextBlock(color + label + data.Length + palette)")]
    [InlineData("(w, h) => TextBlock(nameof(wide))")]
    // A capture the builder itself writes is not simply the parent's value.
    [InlineData("(w, h) => { wide = w > 450; return wide ? WideChart() : CompactChart(); }")]
    public Task Quiet_For_Live_Measurements_And_Ordinary_Captures(string builder) =>
        Verify($$"""
            bool wide = panel.ActualWidth > 450;
            string palette = "#FF0000";
            return FitParent({{builder}}, new FitParentOptions { ScopedResize = true });
            """);

    [Theory]
    // Not a measurement read: a settable Width, a non-UIElement look-alike.
    [InlineData("bool wide = panel.Width > 450;")]
    [InlineData("bool wide = new LookAlike().ActualWidth > 450;")]
    [InlineData("bool wide = new Hidden().ActualWidth > 450;")]
    // nameof operands are never evaluated.
    [InlineData("bool wide = nameof(panel.ActualWidth).Length > 5;")]
    [InlineData("double size = panel.ActualWidth; bool wide = nameof(size).Length > 3;")]
    // The local's values can't all be seen.
    [InlineData("bool wide = panel.ActualWidth > 450; Touch(ref wide);")]
    [InlineData("bool wide = false; (wide, _) = (panel.ActualWidth > 450, 0);")]
    [InlineData("bool wide = false; Action set = () => wide = panel.ActualWidth > 450; set();")]
    [InlineData("if (!bool.TryParse(color, out var wide)) wide = panel.ActualWidth > 450;")]
    // A measurement read inside a lambda runs later, not in the parent render.
    [InlineData("Func<double> measure = () => panel.ActualWidth; bool wide = measure() > 450;")]
    public Task Quiet_When_The_Local_Is_Not_Provably_Measured(string declaration) =>
        Verify($$"""
            {{declaration}}
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            }
            static void Touch(ref bool value) { }
            sealed class LookAlike { public double ActualWidth => 0; }
            sealed class Hidden : FrameworkElement { public new double ActualWidth => 42; }
            void Unused()
            {
            """);

    [Fact]
    public Task Quiet_When_The_Local_Is_A_Ref_Extension_Receiver() =>
        VerifyWithSources("""
            bool wide = panel.ActualWidth > 450;
            wide.Reset();
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            [RefExtensions]);

    [Fact]
    public Task Flags_A_By_Value_Extension_Receiver() =>
        VerifyWithSources("""
            bool wide = panel.ActualWidth > 450;
            wide.Peek();
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """,
            [RefExtensions],
            Expect("wide", "ActualWidth", "width argument 'w'"));

    private const string RefExtensions = """
        namespace App
        {
            public static class BoolExtensions
            {
                public static void Reset(this ref bool value) => value = false;
                public static void Peek(this bool value) { }
            }
        }
        """;

    [Fact]
    public Task Quiet_When_A_Switch_Section_Local_Is_Passed_By_Ref_In_Another_Section() =>
        Verify("""
            switch (data.Length)
            {
                case 0:
                    bool wide = panel.ActualWidth > 450;
                    break;
                default:
                    wide = false;
                    Touch(ref wide);
                    return FitParent((w, h) => wide ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            }
            return TextBlock("none");
            }
            static void Touch(ref bool value) { }
            void Unused()
            {
            """);

    [Fact]
    public async Task Quiet_When_A_Top_Level_Local_Is_Passed_By_Ref_In_A_Later_Statement()
    {
        var test = new CSharpAnalyzerTest<FitParentScopedResizeCaptureAnalyzer, DefaultVerifier>
        {
            TestCode = """
                using Microsoft.UI.Reactor;
                using Microsoft.UI.Xaml;
                using static Microsoft.UI.Reactor.Factories;
                var panel = new Panel();
                bool wide = panel.ActualWidth > 450;
                Touch(ref wide);
                _ = FitParent((w, h) => TextBlock(wide ? "wide" : "compact"), new FitParentOptions { ScopedResize = true });
                static void Touch(ref bool value) { }
                """,
        };
        test.TestState.OutputKind = Microsoft.CodeAnalysis.OutputKind.ConsoleApplication;
        test.TestState.AdditionalProjects["Reactor"].Sources.Add(ReactorStubs);
        test.TestState.AdditionalProjectReferences.Add("Reactor");
        await test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("static FitParentOptions P { get; } = new() { ScopedResize = true };")]
    [InlineData("static FitParentOptions P { get; } = new() { ScopedResize = true }; static void Other() { int P = 0; P = 1; }")]
    [InlineData("static readonly FitParentOptions P = new() { ScopedResize = true }; static void Peek(in FitParentOptions o) { } static void Other() => Peek(in P);")]
    [InlineData("static FitParentOptions P { get => new() { ScopedResize = true }; }")]
    public Task Flags_Get_Only_Members_With_A_Known_Value(string members) =>
        Verify($$"""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => {|#0:wide|} ? WideChart() : CompactChart(), P);
            }
            {{members}}
            void Unused()
            {
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Theory]
    // A constructor can replace a readonly field's initializer value.
    [InlineData("readonly FitParentOptions P = new() { ScopedResize = true }; C(FitParentOptions o) { P = o; }")]
    [InlineData("readonly FitParentOptions P = new() { ScopedResize = true }; C() { (P) = FitParentOptions.Default; }")]
    [InlineData("readonly FitParentOptions P = new() { ScopedResize = true }; C() { (this.P, _) = (FitParentOptions.Default, 0); }")]
    [InlineData("readonly FitParentOptions P = new() { ScopedResize = true }; C() { Reset(ref P); } static void Reset(ref FitParentOptions o) => o = FitParentOptions.Default;")]
    [InlineData("readonly FitParentOptions P = new() { ScopedResize = true }; C() { Reset(out P); } static void Reset(out FitParentOptions o) => o = FitParentOptions.Default;")]
    // A derived type can override the body.
    [InlineData("protected virtual FitParentOptions P => new() { ScopedResize = true };")]
    // Anyone can set it.
    [InlineData("static FitParentOptions P { get; set; } = new() { ScopedResize = true };")]
    public Task Quiet_For_Members_Whose_Value_Can_Change(string members) =>
        Verify($$"""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), P);
            }
            {{members}}
            void Unused()
            {
            """);

    [Fact]
    public Task Quiet_For_An_Options_Member_Declared_In_Another_File() =>
        VerifyWithSources("""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), Shared.Options);
            """,
            ["""
            namespace App
            {
                static class Shared
                {
                    internal static readonly Microsoft.UI.Reactor.FitParentOptions Options = new() { ScopedResize = true };
                }
            }
            """]);

    [Fact]
    public Task Quiet_When_A_Local_Options_Value_Has_Disagreeing_Known_Values() =>
        Verify("""
            var options = new FitParentOptions { ScopedResize = false };
            if (flag) options = new FitParentOptions { ScopedResize = true };
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => wide ? WideChart() : CompactChart(), options);
            """);

    [Theory]
    [InlineData("int wide = (int)panel.ActualWidth; wide++;")]
    [InlineData("double wide = 0; (wide) = panel.ActualWidth;")]
    public Task Flags_Parent_Writes_That_Stay_Visible(string declaration) =>
        Verify($$"""
            {{declaration}}
            return FitParent((w, h) => Chart({|#0:wide|}), new FitParentOptions { ScopedResize = true });
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Flags_A_Read_Passed_By_In_Reference() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return FitParent((w, h) => { Peek(in {|#0:wide|}); return WideChart(); }, new FitParentOptions { ScopedResize = true });
            }
            static void Peek(in bool value) { }
            void Unused()
            {
            """,
            Expect("wide", "ActualWidth", "width argument 'w'"));

    [Theory]
    [InlineData("(w, h) => { size++; return Chart(size); }")]
    [InlineData("(w, h) => { (size) = w; return Chart(size); }")]
    public Task Quiet_When_The_Builder_Writes_The_Capture(string builder) =>
        Verify($$"""
            double size = panel.ActualWidth;
            return FitParent({{builder}}, new FitParentOptions { ScopedResize = true });
            """);

    // A query body runs when it's enumerated, which here is inside the builder.
    [Fact]
    public Task Quiet_For_A_Deferred_Query_Body_Enumerated_In_The_Builder() =>
        Verify("""
            var big = from x in data where panel.ActualWidth > x select x;
            return FitParent((w, h) => big.Any() ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            """);

    // The first from source is evaluated in the parent render.
    [Fact]
    public Task Flags_A_Measurement_In_A_Query_Source() =>
        Verify("""
            var sizes = from x in new[] { panel.ActualWidth } select x;
            return FitParent((w, h) => Chart({|#0:sizes|}.First()), new FitParentOptions { ScopedResize = true });
            """,
            Expect("sizes", "ActualWidth", "width argument 'w'"));

    [Fact]
    public Task Quiet_For_A_Method_Group_Builder() =>
        Verify("""
            return FitParent(Build, new FitParentOptions { ScopedResize = true });
            }
            Element Build(double w, double h) => WideChart();
            void Unused()
            {
            """);

    [Fact]
    public Task Quiet_For_A_Look_Alike_FitParent() =>
        Verify("""
            bool wide = panel.ActualWidth > 450;
            return Other.FitParent((w, h) => wide ? WideChart() : CompactChart(), new FitParentOptions { ScopedResize = true });
            }
            static class Other
            {
                public static Element FitParent(Func<double, double, Element> render, FitParentOptions options) => render(1, 1);
            }
            void Unused()
            {
            """);
}
