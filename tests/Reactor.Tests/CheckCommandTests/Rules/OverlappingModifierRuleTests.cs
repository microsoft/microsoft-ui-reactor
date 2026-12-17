// Tests for OverlappingModifierRule, the `mur check` mirror of REACTOR_MOD_004 (issue #1784). The
// diagnostics come from the real analyzer over the live Reactor assembly, so the rule is checked
// against the messages it will actually parse.

using Microsoft.UI.Reactor.Cli.Check;
using Microsoft.UI.Reactor.Cli.Check.Rules;
using Microsoft.UI.Reactor.Tests.AnalyzerTests;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.CheckCommandTests.Rules;

public class OverlappingModifierRuleTests
{
    [Fact]
    public async Task Suggests_removing_the_earlier_call_in_a_plain_chain()
    {
        var s = await RunAsync(@"TextBlock(""t"").Width(100).Width(50)");
        Assert.NotNull(s);
        Assert.Equal("OverlappingModifierRule", s!.SuggesterName);
        Assert.True(s.IsRule);
        Assert.Equal("remove .Width(100)", s.Text);
        Assert.Contains(".Width(50) later in the chain wins", s.Evidence, StringComparison.Ordinal);
        Assert.Contains("analyzer:REACTOR_MOD_004", s.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Names_every_call_that_replaces_a_multi_value_modifier()
    {
        var s = await RunAsync(@"TextBlock(""t"").Size(1, 2).Width(3).Height(4)");
        Assert.Equal("remove .Size(1, 2)", s!.Text);
        Assert.Contains(".Width(3) and .Height(4) later in the chain wins", s.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_flyout_only_suggests_removing_the_target_call_and_survives_truncation()
    {
        // The wrapper's call can set more than the overlap (here the tooltip itself), so the rule
        // never suggests removing it.
        var (diags, c) = await AnalyzeAsync(@"Flyout(TextBlock(""t"").ToolTipPlacement(PlacementMode.Top), TextBlock(""f"")).WithToolTip(TextBlock(""help text""), PlacementMode.Bottom)");
        var diag = Assert.Single(diags);
        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal("remove .ToolTipPlacement(PlacementMode.Top)", s!.Text);
        Assert.Contains("Flyout(...) wrapper's .WithToolTip(", s.Evidence, StringComparison.Ordinal);

        // CheckCommand cuts the message before it names the wrapper; the suffix still does.
        var line = diag.Format(s);
        Assert.DoesNotContain("enclosing", line, StringComparison.Ordinal);
        Assert.Contains("→ try: remove .ToolTipPlacement(PlacementMode.Top)", line, StringComparison.Ordinal);
        Assert.Contains("Flyout(...) wrapper's", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task On_a_keyed_Memo_suggests_moving_the_wrapper_call_into_the_factory()
    {
        var s = await RunAsync(@"Memo(1, () => TextBlock(""t"").Padding(4)).Padding(8)");
        Assert.Equal("remove .Padding(4), then move .Padding(8) into the Memo factory", s!.Text);
    }

    [Fact]
    public async Task Keeps_apostrophes_inside_the_calls()
    {
        var s = await RunAsync(@"Memo(1, () => Button(""b"").ToolTip(""old"")).ToolTip(""don't"")");
        Assert.Equal(@"remove .ToolTip(""old""), then move .ToolTip(""don't"") into the Memo factory", s!.Text);
    }

    [Fact]
    public async Task Silent_on_other_codes_and_unrecognised_messages()
    {
        var (diags, c) = await AnalyzeAsync(@"TextBlock(""t"").Width(100).Width(50)");
        var diag = Assert.Single(diags);
        Assert.NotNull(RunRule(diag, c));   // positive control
        Assert.Null(RunRule(diag with { Code = "REACTOR_MOD_001" }, c));
        Assert.Null(RunRule(diag with { Message = "something else entirely" }, c));
    }

    private static async Task<Suggestion?> RunAsync(string expression)
    {
        var (diags, c) = await AnalyzeAsync(expression);
        return RunRule(Assert.Single(diags), c);
    }

    private static async Task<(CheckCommand.Diag[] Diags, Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compilation)> AnalyzeAsync(string expression)
    {
        var (diagnostics, c) = await OverlappingModifierAnalyzerTests.AnalyzeRawAsync(expression);
        return (diagnostics.Select(d =>
        {
            var span = d.Location.GetLineSpan();
            return new CheckCommand.Diag(
                span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1,
                "info", d.Id, d.GetMessage(global::System.Globalization.CultureInfo.InvariantCulture));
        }).ToArray(), c);
    }

    private static Suggestion? RunRule(CheckCommand.Diag diag, Microsoft.CodeAnalysis.CSharp.CSharpCompilation c)
    {
        var registry = RuleRegistry.Of(new IRulePattern[] { new OverlappingModifierRule() });
        return new SuggesterOrchestrator(rules: registry).SuggestAgainst(diag, c);
    }
}
