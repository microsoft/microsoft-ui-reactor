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
    public async Task Names_the_wrapper_on_a_shared_target_and_survives_truncation()
    {
        var (diags, c) = await AnalyzeAsync(@"Flyout(TextBlock(""t"").HorizontalContentAlignment(HorizontalAlignment.Left), TextBlock(""f"")).HorizontalContentAlignment(HorizontalAlignment.Right)");
        var diag = Assert.Single(diags);
        var s = RunRule(diag, c);
        Assert.NotNull(s);
        Assert.Equal("remove .HorizontalContentAlignment(Horizont...) or the Flyout wrapper's .HorizontalContentAlignment(Horizont...)", s!.Text);
        Assert.Contains("Flyout(...) shares the control and applies last", s.Evidence, StringComparison.Ordinal);

        // CheckCommand cuts the message before it names the wrapper; the suffix still does.
        var line = diag.Format(s);
        Assert.DoesNotContain("enclosing", line, StringComparison.Ordinal);
        Assert.Contains("→ try: remove .HorizontalContentAlignment(", line, StringComparison.Ordinal);
        Assert.Contains("Flyout wrapper's", line, StringComparison.Ordinal);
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
