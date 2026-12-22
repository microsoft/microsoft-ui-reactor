// Mirror of the REACTOR_LAYOUT_001 analyzer (FitParentUnsizedStackAnalyzer), issue #174.
//
// A FitParent passed straight to a VStack/HStack with no size on the stacking axis compiles and
// runs, but stays an empty placeholder. Like OverlappingModifierRule, the rule anchors on the
// analyzer's own diagnostic ID: `dotnet build` (which `mur check` wraps) runs the shipped
// Reactor.Analyzers bundle and REACTOR_LAYOUT_001 (a Warning) lands in the parsed output.
//
// The analyzer names the stack and the missing modifier at the start of its message, so the rule
// lifts them out. There's no right default size, so the suggestion names the modifier, not a value.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class FitParentUnsizedStackRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_LAYOUT_001";
    const string FactoriesFqn = "Microsoft.UI.Reactor.Factories";

    public string Name => "FitParentUnsizedStackRule";
    public string Provenance => "analyzer:REACTOR_LAYOUT_001";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { FactoriesFqn };

    // `FitParent is a direct child of 'VStack' with no .Height(...), so the stack measures it with an unbounded height …`
    [GeneratedRegex(@"^FitParent is a direct child of '(?<stack>\w+)' with no \.(?<modifier>Height|Width)\(\.\.\.\), so the stack measures it with an unbounded (?<axis>height|width)")]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        return new RuleSuggestion(
            Text: $"add .{match.Groups["modifier"].Value}(...) after FitParent",
            Confidence: 0.85,
            Evidence: $"{match.Groups["stack"].Value} gives it an unbounded {match.Groups["axis"].Value}, so it never renders");
    }
}
