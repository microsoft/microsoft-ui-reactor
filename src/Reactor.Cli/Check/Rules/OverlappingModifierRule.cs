// Mirror of the REACTOR_MOD_004 analyzer (OverlappingModifierAnalyzer), issue #1784.
//
// A property modifier that a later declaration replaces compiles and runs, so there's no
// compiler error to hang this on. Like ColorStringLiteralRule, the rule anchors on the analyzer's
// own diagnostic ID: `dotnet build` (which `mur check` wraps) runs the shipped Reactor.Analyzers
// bundle and REACTOR_MOD_004 lands in the parsed output.
//
// The analyzer has already found the dead call and its winner, and names both at the start of its
// message. The rule lifts them out rather than re-deriving them, so it can't disagree with the IDE.
// CheckCommand truncates messages to 100 chars, so a long winner or the wrapper that shares the
// control can fall off the end; the `→ try:` suffix keeps the action and the reason visible.
// It deliberately has NO Tier-1 HintFor entry in CheckCommand, which wins ties and would mask it.
//
// OverlappingModifierAnalyzerTests feeds real analyzer diagnostics through this rule.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class OverlappingModifierRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_MOD_004";
    const string ElementExtensionsFqn = "Microsoft.UI.Reactor.ElementExtensions";

    public string Name => "OverlappingModifierRule";
    public string Provenance => "analyzer:REACTOR_MOD_004";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { ElementExtensionsFqn };

    // `'<dead>' is overridden by '<winner>' later in this chain, so …`
    // `'<dead>' is overridden by '<winner>' on the enclosing '<Wrapper>(...)', which shares …`
    [GeneratedRegex(@"^'(?<dead>\..+?)' is overridden by '(?<winner>\..+?)' (?:later in this chain,|on the enclosing '(?<wrapper>\w+)\(\.\.\.\)',)", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var dead = match.Groups["dead"].Value;
        var winner = match.Groups["winner"].Value;
        var wrapper = match.Groups["wrapper"];
        return wrapper.Success
            ? new RuleSuggestion(
                Text: $"remove {dead} or the {wrapper.Value} wrapper's {winner}",
                Confidence: 0.9,
                Evidence: Truncate($"{wrapper.Value}(...) shares the control and applies last"))
            : new RuleSuggestion(
                Text: $"remove {dead}",
                Confidence: 0.95,
                Evidence: Truncate($"{winner} later in the chain wins"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
