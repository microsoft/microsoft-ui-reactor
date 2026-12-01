using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
    [InlineData(@"TextBlock(""t"").Width(100).Width(50)", ".Width(100)", ".Width(50)")]
    [InlineData(@"TextBlock(""t"").Margin(4).Margin(8, 2)", ".Margin(4)", ".Margin(8, 2)")]
    [InlineData(@"TextBlock(""t"").Size(1, 2).Width(3).Height(4)", ".Size(1, 2)", ".Width(3)")]
    [InlineData(@"TextBlock(""t"").HAlign(HorizontalAlignment.Left).Center()", ".HAlign(HorizontalAlignment.Left)", ".Center()")]
    [InlineData(@"Button(""b"").IsEnabled(false).Disabled()", ".IsEnabled(false)", ".Disabled()")]
    [InlineData(@"Button(""b"").ToolTipPlacement(PlacementMode.Top).WithToolTip(TextBlock(""x""), PlacementMode.Bottom)", ".ToolTipPlacement(PlacementMode.Top)", ".WithToolTip(TextBlock(\"x\"), Placeme...)")]
    [InlineData(@"Button(""b"").ToolTip(""a"").ToolTip(""b"", PlacementMode.Top)", ".ToolTip(\"a\")", ".ToolTip(\"b\", PlacementMode.Top)")]
    [InlineData(@"Button(""b"").Opacity(0.5).OnTapped((s, e) => { }).Opacity(1)", ".Opacity(0.5)", ".Opacity(1)")]
    [InlineData(@"Button(""b"").MarginInlineStart(4).MarginInlineStart(8)", ".MarginInlineStart(4)", ".MarginInlineStart(8)")]
    [InlineData(@"Button(""b"").Background(""Red"").Background(""Blue"")", ".Background(\"Red\")", ".Background(\"Blue\")")]
    public async Task Reports_A_Value_Replaced_Later_In_The_Same_Chain(string expression, string dead, string winner)
    {
        var (text, message) = Assert.Single(await AnalyzeAsync(expression));
        Assert.Equal(dead, text);
        Assert.Equal($"'{dead}' is overridden by '{winner}' {Plain}, so it has no effect. Remove the earlier call.", message);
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
    // Different properties.
    [InlineData(@"Button(""b"").Width(1).Height(2).MinWidth(3)")]
    public async Task Ignores_Values_That_Still_Take_Effect(string expression) =>
        Assert.Empty(await AnalyzeAsync(expression));

    // ── Shared targets ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(@"Flyout(TextBlock(""t"").Width(100), TextBlock(""f"")).Width(50)", ".Width(100)", ".Width(50)", "Flyout")]
    [InlineData(@"Flyout(flyoutContent: TextBlock(""f""), target: TextBlock(""t"").Width(100)).Width(50)", ".Width(100)", ".Width(50)", "Flyout")]
    [InlineData(@"Memo(1, () => TextBlock(""t"").Padding(4)).Padding(8)", ".Padding(4)", ".Padding(8)", "Memo")]
    [InlineData(@"Memo(1, () => { return TextBlock(""t"").Padding(4); }).Padding(8)", ".Padding(4)", ".Padding(8)", "Memo")]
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
            $"'{dead}' is overridden by '{winner}' on the enclosing '{wrapper}(...)', which shares this control and applies last, so it has no effect. Remove one of the two calls.",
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
        Assert.Contains(overloads, o => o.Name == "Visible" && o.Writes.SetEquals(new[] { "IsVisible" })); // forwarded,
        Assert.Contains(overloads, o => o.Name == "OpacityTransition" && o.Foreign);                       // and foreign

        var problems = new List<string>();
        foreach (var o in overloads)
        {
            if (o.Skipped)
                continue;
            var writers = OverlappingModifierAnalyzer.LookupWriters(o.Name, o.Arity);
            var pure = !o.Foreign && o.Writes.All(w => ModifierSchema.Find(w) is not null);
            if (pure && o.Writes.Any(OverlappingModifierAnalyzer.LayeredSlots.Contains))
            {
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

        foreach (var slot in OverlappingModifierAnalyzer.Writers.Values.SelectMany(v => v).Distinct())
        {
            if (ModifierSchema.Find(slot) is null)
                problems.Add($"Writers names '{slot}', which is not a ModifierSchema slot");
        }

        Assert.True(problems.Count == 0,
            "OverlappingModifierAnalyzer.Writers is out of step with src/Reactor/Elements/ElementExtensions*.cs:\n  "
            + string.Join("\n  ", problems));
    }

    [Theory]
    [InlineData(@"TextBlock(""t"").Width( 100 )", ".Width(100)")]
    [InlineData("TextBlock(\"t\").Margin(\n    left: 1,\n    top: 2)", ".Margin(left: 1, top: 2)")]
    [InlineData(@"TextBlock(""t"").ToolTip(""a very long tooltip text that goes on"")", ".ToolTip(\"a very long tooltip text t...)")]
    public void Call_Text_Is_One_Short_Line(string expression, string expected)
    {
        var invocation = (InvocationExpressionSyntax)SyntaxFactory.ParseExpression(expression);
        Assert.Equal(expected, OverlappingModifierAnalyzer.CallText(invocation, (MemberAccessExpressionSyntax)invocation.Expression));
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    internal static async Task<(string Text, string Message)[]> AnalyzeAsync(string expression)
    {
        var (diagnostics, _) = await AnalyzeRawAsync(expression);
        return diagnostics
            .Select(d => (d.Location.SourceTree!.GetText().ToString(d.Location.SourceSpan), d.GetMessage(global::System.Globalization.CultureInfo.InvariantCulture)))
            .ToArray();
    }

    internal static async Task<(Diagnostic[] Diagnostics, CSharpCompilation Compilation)> AnalyzeRawAsync(string expression)
    {
        var source = CSharpSyntaxTree.ParseText($@"
using System;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using static Microsoft.UI.Reactor.Factories;

static class Probe
{{
    static readonly ElementRef R1 = new();
    static readonly ElementRef R2 = new();
    static Element Wrap(Element e) => e;
    static object M() => {expression};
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

        var compilation = Microsoft.UI.Reactor.Tests.CheckCommandTests.Rules.RuleTargetResolutionTests
            .BuildLiveReactorCompilation()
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
    /// modifier fields its body assigns, following forwarders such as <c>.Visible</c> → <c>.IsVisible</c>.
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
                        foreach (var a in init.Expressions.OfType<AssignmentExpressionSyntax>())
                            if (a.Left is IdentifierNameSyntax id && !containers.Contains(id.Identifier.Text))
                                writes.Add(id.Identifier.Text);
                        break;
                    case WithExpressionSyntax with when with.Expression.ToString() == self:
                        foreach (var a in with.Initializer.Expressions.OfType<AssignmentExpressionSyntax>())
                            if (a.Left is IdentifierNameSyntax { Identifier.Text: not "Modifiers" })
                                foreign = true;
                        break;
                    case WithExpressionSyntax with:
                        foreach (var a in with.Initializer.Expressions.OfType<AssignmentExpressionSyntax>())
                            if (a.Left is IdentifierNameSyntax id && !containers.Contains(id.Identifier.Text))
                                writes.Add(id.Identifier.Text);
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
