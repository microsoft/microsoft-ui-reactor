// Tests for FitParentChartMarginRule, FitParentUnsizedStackRule and FitParentMeasuredCaptureRule,
// the `mur check` mirrors of REACTOR_CHART_001, REACTOR_LAYOUT_001 (issue #174) and REACTOR_LAYOUT_002. The diagnostics come from the real
// analyzers over the live Reactor and Reactor.Advanced assemblies, and reach the rules the way
// `mur check` reads them: printed as MSBuild output lines and parsed back with
// CheckCommand.ParseDiagnostics. So each rule is checked against the messages it will actually parse.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.UI.Reactor.Analyzers;
using Microsoft.UI.Reactor.Cli.Check;
using Microsoft.UI.Reactor.Cli.Check.Rules;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.CheckCommandTests.Rules;

public class FitParentRulesTests
{
    [Fact]
    public async Task Chart_margin_rule_suggests_moving_the_quoted_call()
    {
        var (diags, c) = await AnalyzeAsync("LineChart(Data, p => p.X, p => p.Y).FitParent().Margin(40, 10, 10, 30)");
        var diag = Assert.Single(diags);
        Assert.Equal(FitParentChartMarginAnalyzer.DiagnosticId, diag.Code);

        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal("FitParentChartMarginRule", s!.SuggesterName);
        Assert.True(s.IsRule);
        Assert.Equal("move .Margin(40, 10, 10, 30) before .FitParent()", s.Text);
        Assert.Contains("analyzer:REACTOR_CHART_001", s.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Chart_margin_rule_survives_a_multi_line_argument_list()
    {
        var (diags, c) = await AnalyzeAsync("LineChart(Data, p => p.X, p => p.Y).FitParent().Margin(40,\n            10, 10, 30)");
        var s = RunRule(Assert.Single(diags), c);
        Assert.Equal("move .Margin(40, 10, 10, 30) before .FitParent()", s!.Text);
    }

    [Fact]
    public async Task Chart_margin_rule_survives_a_literal_that_spans_lines()
    {
        var (diags, c) = await AnalyzeAsync("LineChart(Data, p => p.X, p => p.Y).FitParent().Margin(double.Parse(@\"40\n\"), 10, 10, 30)");
        var s = RunRule(Assert.Single(diags), c);
        Assert.Equal("move .Margin(..., 10, 10, 30) before .FitParent()", s!.Text);
    }

    [Theory]
    [InlineData("VStack(TextBlock(\"t\"), FitParent((w, h) => TextBlock(\"x\")))", "add .Height(...) after FitParent", "VStack gives it an unbounded height")]
    [InlineData("HStack(PieChart(Shares, s => s.Value, s => s.Name).FitParent())", "add .Width(...) after FitParent", "HStack gives it an unbounded width")]
    public async Task Unsized_stack_rule_names_the_missing_axis(string expression, string text, string evidence)
    {
        var (diags, c) = await AnalyzeAsync(expression);
        var diag = Assert.Single(diags);
        Assert.Equal(FitParentUnsizedStackAnalyzer.DiagnosticId, diag.Code);

        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal("FitParentUnsizedStackRule", s!.SuggesterName);
        Assert.Equal(text, s.Text);
        Assert.Contains(evidence, s.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_rules_are_silent_on_other_codes_and_unrecognised_messages()
    {
        var (margin, c) = await AnalyzeAsync("LineChart(Data, p => p.X, p => p.Y).FitParent().Margin(1, 2, 3, 4)");
        var (stack, _) = await AnalyzeAsync("VStack(FitParent((w, h) => TextBlock(\"x\")))");
        foreach (var diag in new[] { Assert.Single(margin), Assert.Single(stack) })
        {
            Assert.NotNull(RunRule(diag, c));   // positive control
            Assert.Null(RunRule(diag with { Code = "REACTOR_MOD_001" }, c));
            Assert.Null(RunRule(diag with { Message = "something else entirely" }, c));
        }
    }

    [Fact]
    public async Task Valid_code_produces_no_diagnostic_for_either_rule()
    {
        var (diags, _) = await AnalyzeAsync(
            "VStack(LineChart(Data, p => p.X, p => p.Y).Margin(40, 10, 10, 30).FitParent().Height(320))");
        Assert.Empty(diags);
    }

    // The diagnostic is Info by default, so `mur check` only parses it when a project raises its
    // severity; the harness prints every diagnostic as a warning, which is what that looks like.
    [Theory]
    [InlineData("ActualWidth > 450", "use the builder's width argument 'w' for 'wide'", "'wide' reads ActualWidth outside the builder")]
    [InlineData("ActualHeight > 300", "use the builder's height argument 'h' for 'wide'", "'wide' reads ActualHeight outside the builder")]
    [InlineData("ActualWidth / panel.ActualHeight > 1", "use the builder's width argument 'w' and height argument 'h' for 'wide'", "'wide' reads ActualHeight and ActualWidth outside the builder")]
    [InlineData("ActualSize.X > 450", "use the builder's width argument 'w' for 'wide'", "'wide' reads ActualSize outside the builder")]
    [InlineData("ActualWidth > 450", "use the builder's width argument for 'wide'", "'wide' reads ActualWidth outside the builder", "(_, _)")]
    public async Task Measured_capture_rule_names_the_builder_argument(string measure, string text, string evidence, string parameters = "(w, h)")
    {
        var (diags, c) = await AnalyzeMembersAsync($$"""
            static Element M(FrameworkElement panel)
            {
                bool wide = panel.{{measure}};
                return FitParent({{parameters}} => wide ? TextBlock("wide") : TextBlock("compact"));
            }
            """);
        var diag = Assert.Single(diags);
        Assert.Equal(FitParentMeasuredCaptureAnalyzer.DiagnosticId, diag.Code);

        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal("FitParentMeasuredCaptureRule", s!.SuggesterName);
        Assert.Equal(text, s.Text);
        Assert.Contains(evidence, s.Evidence, StringComparison.Ordinal);
        Assert.Contains("analyzer:REACTOR_LAYOUT_002", s.Evidence, StringComparison.Ordinal);

        Assert.Null(RunRule(diag with { Code = "REACTOR_MOD_001" }, c));
        Assert.Null(RunRule(diag with { Message = "something else entirely" }, c));
    }

    [Fact]
    public async Task Measured_capture_fires_with_options_against_live_reactor()
    {
        var (diags, c) = await AnalyzeMembersAsync("""
            static Element M(FrameworkElement panel)
            {
                bool wide = panel.ActualWidth > 450;
                return FitParent((w, h) => wide ? TextBlock("wide") : TextBlock("compact"), new FitParentOptions { ScaleDuringResize = true });
            }
            """);
        var diag = Assert.Single(diags);
        Assert.Equal(FitParentMeasuredCaptureAnalyzer.DiagnosticId, diag.Code);
        Assert.Equal("use the builder's width argument 'w' for 'wide'", RunRule(diag, c)!.Text);
    }

    private static Suggestion? RunRule(CheckCommand.Diag diag, CSharpCompilation c)
    {
        var registry = RuleRegistry.Of(new IRulePattern[] { new FitParentChartMarginRule(), new FitParentUnsizedStackRule(), new FitParentMeasuredCaptureRule() });
        return new SuggesterOrchestrator(rules: registry).SuggestAgainst(diag, c);
    }

    private static Task<(CheckCommand.Diag[] Diags, CSharpCompilation Compilation)> AnalyzeAsync(string expression) =>
        AnalyzeMembersAsync($"static object M() => {expression};");

    private static async Task<(CheckCommand.Diag[] Diags, CSharpCompilation Compilation)> AnalyzeMembersAsync(string members)
    {
        // The live compilation references every loaded assembly; make sure the charting and WinUI ones are.
        _ = typeof(Microsoft.UI.Reactor.Charting.Charts).Assembly;
        _ = typeof(Microsoft.UI.Xaml.FrameworkElement).Assembly;

        var source = CSharpSyntaxTree.ParseText($@"
using System;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Charting.Charts;

record Point(double X, double Y);
record Share(string Name, double Value);

static class Probe
{{
    static readonly Point[] Data = [new(1, 2)];
    static readonly Share[] Shares = [new(""a"", 1)];
    {members}
}}", path: "Probe.cs", cancellationToken: TestContext.Current.CancellationToken);

        var compilation = RuleTargetResolutionTests.BuildLiveReactorCompilation().AddSyntaxTrees(source);
        var errors = compilation.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree == source)
            .ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors.Select(e => e.ToString())));

        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(
            new FitParentChartMarginAnalyzer(), new FitParentUnsizedStackAnalyzer(), new FitParentMeasuredCaptureAnalyzer());
        var diagnostics = await compilation.WithAnalyzers(analyzers)
            .GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        // The shape csc prints: `file(line,col): warning ID: message [project]`, one per line.
        var output = string.Join("\n", diagnostics.Select(d =>
        {
            var span = d.Location.GetLineSpan();
            return $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1}): warning {d.Id}: " +
                d.GetMessage(global::System.Globalization.CultureInfo.InvariantCulture) + " [C:\\app\\App.csproj]";
        }));
        var parsed = CheckCommand.ParseDiagnostics(output).ToArray();
        Assert.Equal(diagnostics.Length, parsed.Length);
        return (parsed, compilation);
    }
}
