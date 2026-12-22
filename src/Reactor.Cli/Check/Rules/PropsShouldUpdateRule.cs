// Mirror of the REACTOR_STATE_008 analyzer (RenderPurityAnalyzer, issue #1924): a parameterless
// ShouldUpdate() override on a Component<TProps>, which the reconciler never calls. The analyzer
// names the props type, so the rule spells out the overload to override.
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class PropsShouldUpdateRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_008";

    public string Name => "PropsShouldUpdateRule";
    public string Provenance => "analyzer:REACTOR_STATE_008";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component`1" };

    // The analyzer spells out the parameter type, `P?` for a reference type and `P` for a value type,
    // and says to move the logic when the props-aware override already exists. The type can itself
    // contain ` oldProps,` (a tuple), so the match runs to the end and both halves must agree.
    [GeneratedRegex(@"^'(?<type>[^']+)' is a Component<.+?>, so Reactor calls ShouldUpdate\(oldProps, newProps\) and never this parameterless override\. (?<verb>Override|Move this logic into) ShouldUpdate\((?<parameter>.+) oldProps, \k<parameter> newProps\) instead\.$", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var parameter = match.Groups["parameter"].Value;
        var overload = $"ShouldUpdate({parameter} oldProps, {parameter} newProps)";
        return new RuleSuggestion(
            Text: match.Groups["verb"].Value == "Override"
                ? $"override {overload} instead"
                : $"move this logic into the existing {overload}",
            Confidence: 0.95,
            Evidence: "the parameterless ShouldUpdate() is never called");
    }
}
