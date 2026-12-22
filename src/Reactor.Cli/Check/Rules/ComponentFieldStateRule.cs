// Mirror of the REACTOR_STATE_005 analyzer (RenderPurityAnalyzer, issue #1924): a component field
// that render reads and a handler, effect or callback writes. The analyzer names the field and
// where it is written.
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class ComponentFieldStateRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_005";

    public string Name => "ComponentFieldStateRule";
    public string Provenance => "analyzer:REACTOR_STATE_005";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component" };

    [GeneratedRegex(@"^Field '(?<field>[^']+)' is read during render and changed in (?<where>.+?)\. ", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var field = match.Groups["field"].Value;
        return new RuleSuggestion(
            Text: $"hold '{field}' in UseState, or UseRef if it isn't rendered",
            Confidence: 0.8,
            Evidence: Truncate($"'{field}' changes in {match.Groups["where"].Value} without a re-render"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
