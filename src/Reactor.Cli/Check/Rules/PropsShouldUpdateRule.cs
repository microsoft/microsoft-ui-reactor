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

    [GeneratedRegex(@"^'(?<type>[^']+)' is a Component<(?<props>.+?)>, so Reactor calls ShouldUpdate\(oldProps, newProps\)", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var props = match.Groups["props"].Value;
        return new RuleSuggestion(
            Text: $"override ShouldUpdate({props}? oldProps, {props}? newProps) instead",
            Confidence: 0.95,
            Evidence: "the parameterless ShouldUpdate() is never called");
    }
}
