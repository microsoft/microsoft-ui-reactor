// Mirror of the REACTOR_CHART_001 analyzer (FitParentChartMarginAnalyzer), issue #174.
//
// A four-argument .Margin(l, t, r, b) chained after a line/bar/area chart's .FitParent() compiles,
// so there's no compiler error to hang this on. Like OverlappingModifierRule, the rule anchors on
// the analyzer's own diagnostic ID: `dotnet build` (which `mur check` wraps) runs the shipped
// Reactor.Analyzers bundle and REACTOR_CHART_001 (a Warning) lands in the parsed output.
//
// The analyzer has already found the misplaced call and quotes it at the start of its message,
// so the rule lifts it out rather than re-deriving it, and can't disagree with the IDE code fix,
// which makes the same move.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class FitParentChartMarginRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_CHART_001";
    const string ElementExtensionsFqn = "Microsoft.UI.Reactor.ElementExtensions";

    public string Name => "FitParentChartMarginRule";
    public string Provenance => "analyzer:REACTOR_CHART_001";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { ElementExtensionsFqn };

    // `'.Margin(40, 10, 10, 30)' after '.FitParent()' sets the layout margin of …`
    [GeneratedRegex(@"^'(?<call>\.Margin\(.*?\))' after '\.FitParent\(\)'", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        return new RuleSuggestion(
            Text: $"move {match.Groups["call"].Value} before .FitParent()",
            Confidence: 0.95,
            Evidence: "after .FitParent() it is the wrapper's layout margin");
    }
}
