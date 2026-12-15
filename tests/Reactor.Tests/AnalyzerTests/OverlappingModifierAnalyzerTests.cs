using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.UI.Reactor.Analyzers;
using Microsoft.UI.Reactor.Analyzers.Modifiers;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.AnalyzerTests;

/// <summary>
/// Tests for <see cref="OverlappingModifierAnalyzer"/> (<c>REACTOR_MOD_004</c>, issue #1784),
/// compiled against the live Reactor assembly so the real modifiers, <c>Flyout</c> and keyed
/// <c>Memo</c> bind.
/// </summary>
public class OverlappingModifierAnalyzerTests
{
    private const string Plain = "later in this chain";

    // ── Plain chains ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(@"TextBlock(""t"").Width(100).Width(50)", ".Width(100)", "'.Width(50)'")]
    [InlineData(@"TextBlock(""t"").Margin(4).Margin(8, 2)", ".Margin(4)", "'.Margin(8, 2)'")]
    [InlineData(@"TextBlock(""t"").Size(1, 2).Width(3).Height(4)", ".Size(1, 2)", "'.Width(3)' and '.Height(4)'")]
    [InlineData(@"TextBlock(""t"").HAlign(HorizontalAlignment.Left).Center()", ".HAlign(HorizontalAlignment.Left)", "'.Center()'")]
    [InlineData(@"Button(""b"").IsEnabled(false).IsEnabled(true)", ".IsEnabled(false)", "'.IsEnabled(true)'")]
    [InlineData(@"Button(""b"").ToolTipPlacement(PlacementMode.Top).WithToolTip(TextBlock(""x""), PlacementMode.Bottom)", ".ToolTipPlacement(PlacementMode.Top)", "'.WithToolTip(..., PlacementMode.Bottom)'")]
    [InlineData(@"Button(""b"").ToolTip(""a"").ToolTip(""b"", PlacementMode.Top)", ".ToolTip(\"a\")", "'.ToolTip(\"b\", PlacementMode.Top)'")]
    [InlineData(@"Button(""b"").Opacity(0.5).OnTapped((s, e) => { }).Opacity(1)", ".Opacity(0.5)", "'.Opacity(1)'")]
    [InlineData(@"Button(""b"").MarginInlineStart(4).MarginInlineStart(8)", ".MarginInlineStart(4)", "'.MarginInlineStart(8)'")]
    [InlineData(@"Button(""b"").Background(""Red"").Background(""Blue"")", ".Background(\"Red\")", "'.Background(\"Blue\")'")]
    [InlineData(@"Button(""b"").Width(1).OnMount(fe => { }).Width(2)", ".Width(1)", "'.Width(2)'")]
    [InlineData(@"Button(""b"").AccessKey(""F"").AccessKey(""G"")", ".AccessKey(\"F\")", "'.AccessKey(\"G\")'")]
    [InlineData(@"Button(""b"").Width(1).Grid(row: 1).Width(2)", ".Width(1)", "'.Width(2)'")]
    [InlineData(@"Observed().Width(1).Width(2)", ".Width(1)", "'.Width(2)'")]
    [InlineData(@"Button(""b"").Rotation(45).Rotation(0)", ".Rotation(45)", "'.Rotation(0)'")]
    [InlineData(@"Button(""b"").RequestedTheme(ElementTheme.Dark).RequestedTheme(ElementTheme.Light)", ".RequestedTheme(ElementTheme.Dark)", "'.RequestedTheme(ElementTheme.Light)'")]
    public async Task Reports_A_Value_Replaced_Later_In_The_Same_Chain(string expression, string dead, string winners)
    {
        var (text, message) = Assert.Single(await AnalyzeAsync(expression));
        Assert.Equal(dead, text);
        Assert.Equal($"'{dead}' is overridden by {winners} {Plain}, so it has no effect. Remove the earlier call.", message);
    }

    [Theory]
    // Only part of the earlier call is replaced.
    [InlineData(@"TextBlock(""t"").Center().HAlign(HorizontalAlignment.Left)")]
    [InlineData(@"TextBlock(""t"").Size(1, 2).Width(3)")]
    [InlineData(@"Button(""b"").ToolTip(""a"", PlacementMode.Top).ToolTip(""b"")")]
    // In one chain an inline edge overlays the physical value whatever the order.
    [InlineData(@"Button(""b"").Margin(8).MarginInlineStart(4)")]
    [InlineData(@"Button(""b"").MarginInlineStart(4).Margin(8)")]
    [InlineData(@"Button(""b"").BorderInlineStart(new Thickness(1)).BorderThickness(2)")]
    // A theme binding isn't the modifier field.
    [InlineData(@"Button(""b"").Background(""Red"").Background(Theme.Accent)")]
    [InlineData(@"Button(""b"").Background(Theme.Accent).Background(""Red"")")]
    // Behaviours, refs, reference edges and element content are not property overwrites.
    [InlineData(@"Button(""b"").OnTapped((s, e) => { }).OnTapped((s, e) => { })")]
    [InlineData(@"Button(""b"").OnMount(fe => { }).OnMount(fe => { })")]
    [InlineData(@"Button(""b"").Ref(R1).Ref(R2)")]
    [InlineData(@"Button(""b"").XYFocusUp(R1).XYFocusUp(R2)")]
    [InlineData(@"Button(""b"").LabeledBy(""label"").LabeledBy(R1)")]
    [InlineData(@"Button(""b"").WithToolTip(TextBlock(""a"")).WithToolTip(TextBlock(""b""))")]
    [InlineData(@"Button(""b"").WithFlyout(TextBlock(""a"")).WithFlyout(TextBlock(""b""))")]
    // A user helper between the calls may read the earlier value.
    [InlineData(@"Button(""b"").Width(1).Custom().Width(2)")]
    // .Semantics() wraps the element in a new one, even when the receiver is already wrapped.
    [InlineData(@"TextBlock(""t"").Semantics().Width(100).Semantics().Width(50)")]
    // Different properties.
    [InlineData(@"Button(""b"").Width(1).Height(2).MinWidth(3)")]
    // A null later value keeps the earlier one (the merges are `other.X ?? X`).
    [InlineData(@"Button(""b"").AccessKey(""F"").AccessKey(null)")]
    [InlineData(@"Button(""b"").ToolTip(""a"").ToolTip(null)")]
    [InlineData(@"Button(""b"").Background(""Red"").Background(On ? ""Blue"" : null)")]
    [InlineData(@"Button(""b"").IsDragRegion(true).IsDragRegion(Flag)")]
    // A user-defined conversion can produce null.
    [InlineData(@"Button(""b"").AccessKey(""F"").AccessKey(Tok)")]
    [InlineData(@"Button(""b"").AccessKey(""F"").AccessKey(On ? (string)Tok : ""G"")")]
    // A helper that runs user code on the element so far stops the walk.
    [InlineData(@"Button(""b"").Width(100).WithErrorStyling(Ctx, ""f"").Width(50)")]
    // Which calls exist depends on the build.
    [InlineData("Button(\"b\")\n#if true\n            .Width(100)\n#endif\n            .Width(50)")]
    public async Task Ignores_Values_That_Still_Take_Effect(string expression) =>
        Assert.Empty(await AnalyzeAsync(expression));

    // ── Shared targets ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(@"Flyout(TextBlock(""t"").Width(100), TextBlock(""f"")).Width(50)", ".Width(100)", ".Width(50)", "Flyout")]
    [InlineData(@"Flyout(TextBlock(""t"").Width(100), TextBlock(""f"")).Width(50).OnMount(fe => { })", ".Width(100)", ".Width(50)", "Flyout")]
    [InlineData(@"Flyout(flyoutContent: TextBlock(""f""), target: TextBlock(""t"").Width(100)).Width(50)", ".Width(100)", ".Width(50)", "Flyout")]
    [InlineData(@"MenuFlyout(Button(""b"").Foreground(""Red""), MenuItem(""x"")).Foreground(""Blue"")", ".Foreground(\"Red\")", ".Foreground(\"Blue\")", "MenuFlyout")]
    [InlineData(@"Flyout(Flyout(TextBlock(""t"").Width(1), TextBlock(""f"")), TextBlock(""g"")).Width(3)", ".Width(1)", ".Width(3)", "Flyout")]
    // A wrapper's physical value replaces the target's inline edge.
    [InlineData(@"Flyout(Button(""b"").MarginInlineStart(4), TextBlock(""f"")).Margin(8)", ".MarginInlineStart(4)", ".Margin(8)", "Flyout")]
    [InlineData(@"Flyout(Button(""b"").PaddingInlineEnd(4), TextBlock(""f"")).Padding(8)", ".PaddingInlineEnd(4)", ".Padding(8)", "Flyout")]
    [InlineData(@"Flyout(Button(""b"").BorderInlineStart(new Thickness(1)), TextBlock(""f"")).BorderThickness(2)", ".BorderInlineStart(new Thickness(1))", ".BorderThickness(2)", "Flyout")]
    public async Task Reports_A_Target_Value_The_Wrapper_Replaces(string expression, string dead, string winner, string wrapper)
    {
        var (text, message) = Assert.Single(await AnalyzeAsync(expression));
        Assert.Equal(dead, text);
        Assert.Equal(
            $"'{dead}' is overridden by '{winner}' on the enclosing '{wrapper}(...)', which shares this control and wins, so it has no effect. Remove it.",
            message);
    }

    [Theory]
    [InlineData(@"Memo(1, () => TextBlock(""t"").Padding(4)).Padding(8)")]
    [InlineData(@"Memo(1, () => { return TextBlock(""t"").Padding(4); }).Padding(8)")]
    public async Task On_A_Keyed_Memo_Says_To_Move_The_Wrapper_Call_Into_The_Factory(string expression)
    {
        var (text, message) = Assert.Single(await AnalyzeAsync(expression));
        Assert.Equal(".Padding(4)", text);
        Assert.Equal(
            "'.Padding(4)' is overridden by '.Padding(8)' on the enclosing 'Memo(...)', which shares this control and wins, so it has no effect. "
            + "Remove it, then move the wrapper's call into the factory (REACTOR_MEMO_001).",
            message);
    }

    [Theory]
    // A wrapper's inline edge overlays the target's physical value.
    [InlineData(@"Flyout(Button(""b"").Margin(2), TextBlock(""f"")).MarginInlineStart(8)")]
    [InlineData(@"Flyout(Button(""b"").MarginInlineEnd(2), TextBlock(""f"")).MarginInlineStart(8)")]
    // Element content and handlers apply per layer.
    [InlineData(@"Flyout(Button(""b"").WithToolTip(TextBlock(""a"")), TextBlock(""f"")).WithToolTip(TextBlock(""b""))")]
    [InlineData(@"Flyout(Button(""b"").OnTapped((s, e) => { }), TextBlock(""f"")).OnTapped((s, e) => { })")]
    // The flyout content is not the target.
    [InlineData(@"Flyout(Button(""b""), TextBlock(""f"").Width(1)).Width(2)")]
    // A non-keyed Memo is a component with its own control.
    [InlineData(@"Memo(ctx => TextBlock(""t"").Padding(4)).Padding(8)")]
    // A stop on either chain hides what reaches the shared control.
    [InlineData(@"Flyout(TextBlock(""t"").Width(1), TextBlock(""f"")).Custom().Width(2)")]
    [InlineData(@"Flyout(TextBlock(""t"").Width(1).Custom(), TextBlock(""f"")).Width(2)")]
    [InlineData(@"Flyout(Wrap(TextBlock(""t"").Width(1)), TextBlock(""f"")).Width(2)")]
    // A target callback runs before the wrapper applies, so it sees the target value.
    [InlineData(@"Flyout(Button(""b"").Width(100).OnMount(fe => { }), TextBlock(""f"")).Width(50)")]
    [InlineData(@"Flyout(Flyout(Button(""b"").Width(100), TextBlock(""f"")).OnMountAdd(fe => { }), TextBlock(""g"")).Width(50)")]
    [InlineData(@"Flyout(Button(""b"").Width(100).Set(b => { }), TextBlock(""f"")).Width(50)")]
    // Flyout content mounts after the target, so it can read the target's width through a ref.
    [InlineData(@"Flyout(Button(""b"").Width(100).Ref(R1), TextBlock(""f"")).Width(50)")]
    // The target's transition starts from its own value.
    [InlineData(@"Flyout(Button(""b"").Rotation(45).RotationTransition(TimeSpan.FromSeconds(1)), TextBlock(""f"")).Rotation(90)")]
    // The target's theme decides how its resources resolve before the wrapper's lands.
    [InlineData(@"Flyout(Button(""b"").RequestedTheme(ElementTheme.Dark), TextBlock(""f"")).RequestedTheme(ElementTheme.Light)")]
    // A target's composition value can take the visual even when the wrapper's value wouldn't.
    [InlineData(@"Flyout(Button(""b"").Rotation(45), TextBlock(""f"")).Rotation(0)")]
    [InlineData(@"Flyout(Button(""b"").Opacity(0.5), TextBlock(""f"")).Opacity(1)")]
    // A helper's result may already carry a callback that reads the target value.
    [InlineData(@"Flyout(Observed().Width(100), TextBlock(""f"")).Width(50)")]
    [InlineData(@"Flyout(Expr(() => Button(""b"").OnMount(fe => { })).Width(100), TextBlock(""f"")).Width(50)")]
    // The replacing layer's animation starts from the target value.
    [InlineData(@"Flyout(Button(""b"").Width(100), TextBlock(""f"")).Width(50).LayoutAnimation()")]
    // Element content is per layer, so a call that also sets it isn't dead.
    [InlineData(@"Flyout(Button(""b"").WithToolTip(TextBlock(""a""), PlacementMode.Top), TextBlock(""f"")).WithToolTip(TextBlock(""b""), PlacementMode.Bottom)")]
    // A null wrapper value doesn't replace the target's.
    [InlineData(@"Flyout(Button(""b"").ToolTip(""a""), TextBlock(""f"")).ToolTip(null)")]
    public async Task Ignores_Target_Values_That_Still_Take_Effect(string expression) =>
        Assert.Empty(await AnalyzeAsync(expression));

    [Fact]
    public async Task Reports_Each_Dead_Call_Once()
    {
        // Width(1) dies in its own chain and Width(2) under the wrapper; nested chains are analysed
        // from the outermost one, so neither is reported twice.
        var diagnostics = await AnalyzeAsync(@"Flyout(TextBlock(""t"").Width(1).Width(2), TextBlock(""f"")).Width(3)");
        Assert.Equal(new[] { ".Width(1)", ".Width(2)" }, diagnostics.Select(d => d.Text));
        Assert.Contains(Plain, diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("on the enclosing 'Flyout(...)'", diagnostics[1].Message, StringComparison.Ordinal);

        // A target whose wrapper chain has a stop still gets its own-chain hint.
        diagnostics = await AnalyzeAsync(@"Flyout(TextBlock(""t"").Width(1).Width(2), TextBlock(""f"")).Custom()");
        Assert.Equal(new[] { ".Width(1)" }, diagnostics.Select(d => d.Text));

        // Inner fields the wrapper replaces die together.
        diagnostics = await AnalyzeAsync(@"Flyout(Button(""b"").Margin(2).MarginInlineStart(4), TextBlock(""f"")).Margin(8)");
        Assert.Equal(new[] { ".Margin(2)", ".MarginInlineStart(4)" }, diagnostics.Select(d => d.Text));
    }

    [Fact]
    public async Task Ignores_A_Same_Named_Method_Outside_Reactor()
    {
        Assert.Empty(await AnalyzeAsync(@"new Other.Box().Width(1).Width(2)"));
        Assert.Single(await AnalyzeAsync(@"TextBlock(""t"").Width(1).Width(2)"));   // positive control
    }

    [Fact]
    public async Task Without_Nullable_Analysis_Only_A_Known_Non_Null_Value_Replaces()
    {
        // Positive controls: a constant and an annotated Reactor factory result still count.
        Assert.Single(await AnalyzeAsync(@"Button(""b"").AccessKey(""F"").AccessKey(""G"")", nullable: false));
        Assert.Single(await AnalyzeAsync(@"Button(""b"").ToolTipPlacement(PlacementMode.Top).WithToolTip(TextBlock(""x""), PlacementMode.Bottom)", nullable: false));
        // A plain string field could hold null, and the merge would then keep "F".
        Assert.Empty(await AnalyzeAsync(@"Button(""b"").AccessKey(""F"").AccessKey(Name)", nullable: false));
    }

    // ── The modifier map ───────────────────────────────────────────────────

    [Fact]
    public void Layered_Slots_Come_From_The_Schema()
    {
        var layered = OverlappingModifierAnalyzer.LayeredSlots;
        Assert.Contains("Width", layered);
        Assert.Contains("ToolTip", layered);
        Assert.Contains("Opacity", layered);
        Assert.DoesNotContain("RichToolTip", layered);
        Assert.DoesNotContain("AttachedFlyout", layered);
        Assert.DoesNotContain("XYFocusUpRef", layered);
        Assert.DoesNotContain("OnTapped", layered);
        Assert.DoesNotContain("Ref", layered);

        Assert.Equal(
            new[]
            {
                "BorderInlineStart=BorderThickness", "MarginInlineEnd=Margin", "MarginInlineStart=Margin",
                "PaddingInlineEnd=Padding", "PaddingInlineStart=Padding",
            },
            OverlappingModifierAnalyzer.PhysicalOfInlineEdge.Select(p => $"{p.Key}={p.Value}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Writers_Match_The_ElementExtensions_Source()
    {
        var overloads = ElementExtensionsOverloads();
        Assert.Contains(overloads, o => o.Name == "Width" && o.Writes.SetEquals(new[] { "Width" }));    // positive controls:
        Assert.Contains(overloads, o => o.Name == "HorizontalAlignment" && o.Writes.SetEquals(new[] { "HorizontalAlignment" })); // forwarded,
        Assert.Contains(overloads, o => o.Name == "OpacityTransition" && o.Foreign);                       // and foreign

        var problems = new List<string>();
        foreach (var o in overloads.Where(o => !o.Skipped))
        {
            var writers = OverlappingModifierAnalyzer.LookupWriters(o.Name, o.Arity);
            var pure = !o.Foreign && o.Writes.All(w => ModifierSchema.Find(w) is not null);
            if (pure && (writers is not null || o.Writes.Any(OverlappingModifierAnalyzer.LayeredSlots.Contains)))
            {
                // A pure modifier writing a layered slot must be mapped, and a mapped one exactly.
                if (writers is null || !o.Writes.SetEquals(writers))
                    problems.Add($"{o.Signature} writes [{string.Join(", ", o.Writes.Order(StringComparer.Ordinal))}], Writers has [{string.Join(", ", writers ?? Array.Empty<string>())}]");
            }
            else if (writers is not null)
            {
                problems.Add($"{o.Signature} is not a pure property modifier ([{string.Join(", ", o.Writes)}], foreign: {o.Foreign}) but Writers maps it");
            }
        }

        foreach (var key in OverlappingModifierAnalyzer.Writers.Keys)
        {
            var name = key.Split('/')[0];
            int? arity = key.Contains('/') ? int.Parse(key.Split('/')[1], global::System.Globalization.CultureInfo.InvariantCulture) : null;
            if (!overloads.Any(o => o.Name == name && (arity is null || o.Arity == arity) && !o.Skipped))
                problems.Add($"Writers row '{key}' matches no generic ElementExtensions overload");
        }

        problems.AddRange(OverlappingModifierAnalyzer.Writers.Values.SelectMany(v => v).Distinct()
            .Where(slot => ModifierSchema.Find(slot) is null)
            .Select(slot => $"Writers names '{slot}', which is not a ModifierSchema slot"));

        Assert.True(problems.Count == 0,
            "OverlappingModifierAnalyzer.Writers is out of step with src/Reactor/Elements/ElementExtensions*.cs:\n  "
            + string.Join("\n  ", problems));
    }

    [Theory]
    [InlineData(@"TextBlock(""t"").Width( 100 )", ".Width(100)")]
    [InlineData("TextBlock(\"t\").Margin(\n    left: 1,\n    top: 2)", ".Margin(left: 1, top: 2)")]
    [InlineData(@"TextBlock(""t"").ToolTip(""a very long tooltip text that goes on"")", ".ToolTip(... tooltip text that goes on\")")]
    [InlineData(@"TextBlock(""t"").WithToolTip(TextBlock(""x""), PlacementMode.Bottom)", ".WithToolTip(..., PlacementMode.Bottom)")]
    [InlineData(@"TextBlock(""t"").HorizontalContentAlignment(HorizontalAlignment.Left)", ".HorizontalContentAlignment(...ent.Left)")]
    [InlineData(@"TextBlock(""t"").ToolTip(""two  spaces"")", ".ToolTip(\"two  spaces\")")]
    [InlineData("TextBlock(\"t\").ToolTip(@\"two\nlines\")", ".ToolTip(...)")]
    public void Call_Text_Is_One_Short_Line(string expression, string expected)
    {
        var invocation = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(expression);
        Assert.Equal(expected, OverlappingModifierAnalyzer.CallText(invocation, (MemberAccessExpressionSyntax)invocation.Expression));
    }

    // ── Code fix ───────────────────────────────────────────────────────────

    private const string FixStubs = @"
namespace System.Runtime.CompilerServices { public static class IsExternalInit { } }
namespace Microsoft.UI.Reactor.Core
{
    public abstract record Element { }
    public sealed record TextBlockElement(string Text) : Element { }
    public sealed record FlyoutElement(Element Target, Element Content) : Element { }
}
namespace Microsoft.UI.Reactor
{
    using Microsoft.UI.Reactor.Core;
    public static class Factories
    {
        public static TextBlockElement TextBlock(string s) => new(s);
        public static FlyoutElement Flyout(Element target, Element flyoutContent) => new(target, flyoutContent);
    }
    public static class ElementExtensions
    {
        public static T Width<T>(this T el, double width) where T : Element => el;
        public static T Height<T>(this T el, double height) where T : Element => el;
        public static T ToolTip<T>(this T el, string tip) where T : Element => el;
    }
}
namespace App
{
    public static class Defaults
    {
        public static readonly double Width = 100;
        static Defaults() { }
    }
    public struct Money
    {
        public static implicit operator double(Money m) => 1;
        public static double operator +(Money a, Money b) => 2;
    }
}
namespace App
{
    using Microsoft.UI.Reactor;
    using Microsoft.UI.Reactor.Core;
    using static Microsoft.UI.Reactor.Factories;
    public static class C
    {
        static double Compute() => 1;
        static readonly Money Amount = default;
        static readonly dynamic Loose = 1.0;
        static readonly object Thing = new object();
        public static Element Build() =>
";

    private static string FixSource(string expression) => FixStubs + "            " + expression + ";\n    }\n}\n";

    [Theory]
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width(100)|}.Width(50)", @"TextBlock(""t"").Width(50)")]
    [InlineData("TextBlock(\"t\")\n                {|REACTOR_MOD_004:.Width(100)|}\n                .Height(2)\n                .Width(50)", "TextBlock(\"t\")\n                .Height(2)\n                .Width(50)")]
    [InlineData(@"Flyout(TextBlock(""t""){|REACTOR_MOD_004:.Width(100)|}, TextBlock(""f"")).Width(50)", @"Flyout(TextBlock(""t""), TextBlock(""f"")).Width(50)")]
    public async Task CodeFix_Removes_The_Replaced_Call(string before, string after)
    {
        await new CSharpCodeFixTest<OverlappingModifierAnalyzer, OverlappingModifierCodeFix, DefaultVerifier>
        {
            TestCode = FixSource(before),
            FixedCode = FixSource(after),
            CodeActionEquivalenceKey = OverlappingModifierCodeFix.EquivalenceKey,
        }.RunAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    // Removing the call would skip evaluating its argument.
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width(Compute())|}.Width(50)")]
    // The removed text carries a comment.
    [InlineData("TextBlock(\"t\")\n                // wide on purpose\n                {|REACTOR_MOD_004:.Width(100)|}\n                .Width(50)")]
    // A user-defined conversion or operator runs user code the syntactic check can't see.
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width(Amount)|}.Width(50)")]
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width(Amount + Amount)|}.Width(50)")]
    // A dynamic cast picks its conversion at run time, and concatenation calls ToString().
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width((double)Loose)|}.Width(50)")]
    // An explicit type argument widens the chain's static type.
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width<Element>(100)|}.Width(50)")]
    // Reading a static field can run its type's static constructor.
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.Width(Defaults.Width)|}.Width(50)")]
    [InlineData(@"TextBlock(""t""){|REACTOR_MOD_004:.ToolTip(""old: "" + Thing)|}.ToolTip(""new"")")]
    public async Task CodeFix_Is_Withheld_When_Removal_Could_Lose_Something(string source)
    {
        await new CSharpCodeFixTest<OverlappingModifierAnalyzer, OverlappingModifierCodeFix, DefaultVerifier>
        {
            TestCode = FixSource(source),
            FixedCode = FixSource(source),
        }.RunAsync(TestContext.Current.CancellationToken);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    internal static async Task<(string Text, string Message)[]> AnalyzeAsync(string expression, bool nullable = true)
    {
        var (diagnostics, _) = await AnalyzeRawAsync(expression, nullable);
        return diagnostics
            .Select(d => (d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan), d.GetMessage(global::System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
    }

    internal static async Task<(Diagnostic[] Diagnostics, CSharpCompilation Compilation)> AnalyzeRawAsync(string expression, bool nullable = true)
    {
        var source = CSharpSyntaxTree.ParseText($@"
using System;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using static Microsoft.UI.Reactor.Factories;

static class Probe
{{
    static readonly ElementRef R1 = new();
    static readonly ElementRef R2 = new();
    static readonly bool On = true;
    static readonly bool? Flag = null;
    static readonly string Name = ""name"";
    static readonly Token Tok = default;
    static readonly ValidationContext Ctx = new();
    static Element Wrap(Element e) => e;
    static ButtonElement Observed() => Button(""b"").OnMount(fe => {{ }});
    static object M() => {expression};
}}

struct Token
{{
    public static implicit operator string(Token t) => null!;
}}

static class UserExtensions
{{
    public static T Custom<T>(this T el) where T : Element => el;
}}

namespace Other
{{
    public sealed class Box
    {{
        public Box Width(double w) => this;
    }}
}}", path: "Probe.cs", cancellationToken: TestContext.Current.CancellationToken);

        var live = Microsoft.UI.Reactor.Tests.CheckCommandTests.Rules.RuleTargetResolutionTests.BuildLiveReactorCompilation();
        // Nullable on, as in a new Reactor app, so a maybe-null argument is visible as one.
        var compilation = live
            .WithOptions(live.Options.WithNullableContextOptions(nullable ? NullableContextOptions.Enable : NullableContextOptions.Disable))
            .AddSyntaxTrees(source);
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == source)
            .ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));

        var found = await compilation
            .WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new OverlappingModifierAnalyzer()))
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        return (found.Where(d => d.Id == OverlappingModifierAnalyzer.DiagnosticId).OrderBy(d => d.Location.SourceSpan.Start).ToArray(), compilation);
    }

    private sealed record Overload(string Name, int Arity, string Signature, HashSet<string> Writes, bool Foreign, bool Skipped);

    /// <summary>
    /// Every generic <c>X&lt;T&gt;(this T el, …)</c> in the <c>ElementExtensions</c> partials, with the
    /// modifier fields its body assigns, following forwarders such as <c>.HorizontalAlignment</c> → <c>.HAlign</c>.
    /// A write anywhere else on the element (<c>el with { ImplicitTransitions = … }</c>, a theme
    /// binding, an attached value) is foreign.
    /// </summary>
    private static List<Overload> ElementExtensionsOverloads()
    {
        var root = Microsoft.UI.Reactor.Cli.Pack.RepoRootFinder.FindRepoRoot()!;
        var methods = global::System.IO.Directory.GetFiles(global::System.IO.Path.Join(root, "src", "Reactor"), "*.cs", global::System.IO.SearchOption.AllDirectories)
            .SelectMany(file => CSharpSyntaxTree.ParseText(global::System.IO.File.ReadAllText(file), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(m => m.Parent is ClassDeclarationSyntax { Identifier.Text: "ElementExtensions" }
                && m.TypeParameterList?.Parameters.Count == 1
                && m.ParameterList.Parameters.FirstOrDefault() is { } first
                && first.Modifiers.Any(SyntaxKind.ThisKeyword)
                && first.Type?.ToString() == m.TypeParameterList.Parameters[0].Identifier.Text)
            .ToList();
        Assert.True(methods.Count > 100, $"Found only {methods.Count} generic ElementExtensions methods.");
        var byName = methods.ToLookup(m => m.Identifier.Text, StringComparer.Ordinal);
        string[] buckets = ["LayoutModifiers", "VisualModifiers", "AccessibilityModifiers", "ElementModifiers"];
        string[] containers = ["Layout", "Visual", "Accessibility", "Modifiers"];
        string[] bucketWriters = ["Modify", "WithLayout", "ModifyVisual", "ModifyA11y"];

        IEnumerable<string> AssignedNames(InitializerExpressionSyntax init) =>
            init.Expressions.OfType<AssignmentExpressionSyntax>()
                .Select(a => a.Left is IdentifierNameSyntax id ? id.Identifier.Text : null)
                .OfType<string>()
                .Where(name => !containers.Contains(name));

        (HashSet<string> Writes, bool Foreign) Walk(MethodDeclarationSyntax method, ImmutableHashSet<MethodDeclarationSyntax> visiting)
        {
            visiting = visiting.Add(method);
            var writes = new HashSet<string>(StringComparer.Ordinal);
            var foreign = false;
            SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
            if (body is null)
                return (writes, true);
            var self = method.ParameterList.Parameters[0].Identifier.Text;
            foreach (var node in body.DescendantNodes())
            {
                switch (node)
                {
                    case ObjectCreationExpressionSyntax { Initializer: { } init } creation when buckets.Contains(creation.Type.ToString()):
                        writes.UnionWith(AssignedNames(init));
                        break;
                    case WithExpressionSyntax with when with.Expression.ToString() == self:
                        foreign |= with.Initializer.Expressions.OfType<AssignmentExpressionSyntax>()
                            .Any(a => a.Left is IdentifierNameSyntax { Identifier.Text: not "Modifiers" });
                        break;
                    case WithExpressionSyntax with:
                        writes.UnionWith(AssignedNames(with.Initializer));
                        break;
                    case InvocationExpressionSyntax invocation:
                        string? callee = null;
                        var args = invocation.ArgumentList.Arguments.Count;
                        if (invocation.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } access && receiver.Identifier.Text == self)
                            callee = access.Name.Identifier.Text;
                        else if (invocation.Expression is IdentifierNameSyntax name && invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression.ToString() == self)
                        {
                            callee = name.Identifier.Text;
                            args--;
                        }
                        if (callee is null || bucketWriters.Contains(callee))
                            break;
                        var targets = byName[callee].Where(t => t.ParameterList.Parameters.Count - 1 >= args).ToList();
                        if (targets.Count == 0)
                        {
                            foreign = true;
                            break;
                        }
                        foreach (var target in targets.Where(t => !visiting.Contains(t)))
                        {
                            var (w, f) = Walk(target, visiting);
                            writes.UnionWith(w);
                            foreign |= f;
                        }
                        break;
                }
            }
            return (writes, foreign);
        }

        return methods.Select(m =>
        {
            var parameters = m.ParameterList.Parameters.Skip(1).ToList();
            var (writes, foreign) = Walk(m, ImmutableHashSet<MethodDeclarationSyntax>.Empty);
            var skipped = parameters.Any(p => p.Type?.ToString() is { } t && (t.Contains("ThemeRef", StringComparison.Ordinal) || t.Contains("ElementRef", StringComparison.Ordinal)));
            var signature = $"{m.Identifier.Text}({string.Join(", ", parameters.Select(p => p.Type?.ToString()))})";
            return new Overload(m.Identifier.Text, parameters.Count, signature, writes, foreign, skipped);
        }).ToList();
    }
}
