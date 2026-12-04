// Mirror of the REACTOR_MOD_004 analyzer (OverlappingModifierAnalyzer), issue #1784.
//
// A property modifier that a later declaration replaces compiles and runs, so there's no
// compiler error to hang this on. Like ColorStringLiteralRule, the rule anchors on the analyzer's
// own diagnostic ID: `dotnet build` (which `mur check` wraps) runs the shipped Reactor.Analyzers
// bundle and REACTOR_MOD_004 lands in the parsed output. At its default Info severity the
// compiler leaves it out of command-line build output, so the rule only sees it when a project
// raises it (`dotnet_diagnostic.REACTOR_MOD_004.severity = warning` in .editorconfig), which also
// puts it above the iteration-mode threshold (Ranker/PolicyTable).
//
// The analyzer has already found the dead call and what replaces it, and names both at the start
// of its message. The rule lifts them out rather than re-deriving them, so it can't disagree with
// the IDE. CheckCommand truncates messages to 100 chars, so the winners or the wrapper that shares
// the control can fall off the end; the `→ try:` suffix keeps the action and the reason visible.
// It only ever suggests removing the dead call: a winning call can set more than the overlap
// (`.WithToolTip(content, placement)` also sets the tooltip).
// It deliberately has NO Tier-1 HintFor entry in CheckCommand, which wins ties and would mask it.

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

    // `'<dead>' is overridden by '<w1>'[, '<w2>' and '<w3>'] later in this chain, so …`
    // `'<dead>' is overridden by '<w1>' on the enclosing '<Wrapper>(...)', which shares …`
    [GeneratedRegex(@"^'(?<dead>\..+?)' is overridden by (?<winners>'\..+?'(?:(?:, | and )'\..+?')*) (?:later in this chain,|on the enclosing '(?<wrapper>\w+)\(\.\.\.\)',)", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var dead = match.Groups["dead"].Value;
        var winners = Unquote(match.Groups["winners"].Value);
        var wrapper = match.Groups["wrapper"];
        if (!wrapper.Success)
        {
            return new RuleSuggestion(
                Text: $"remove {dead}",
                Confidence: 0.95,
                Evidence: Truncate($"{winners} later in the chain wins"));
        }

        return new RuleSuggestion(
            Text: wrapper.Value == "Memo"
                ? $"remove {dead}, then move {winners} into the Memo factory"
                : $"remove {dead}",
            Confidence: 0.9,
            Evidence: Truncate($"the {wrapper.Value}(...) wrapper's {winners} wins"));
    }

    // `'.A(…)', '.B(…)' and '.C(…)'` → `.A(…), .B(…) and .C(…)`. Only the delimiters go: an
    // apostrophe inside a call's string literal stays.
    [GeneratedRegex(@"'(?<call>\..+?)'(?=(?:, | and )'\.|$)", RegexOptions.Singleline)]
    private static partial Regex QuotedCall();

    static string Unquote(string quoted)
    {
        var calls = QuotedCall().Matches(quoted).Select(m => m.Groups["call"].Value).ToList();
        return calls.Count <= 1
            ? (calls.Count == 1 ? calls[0] : quoted)
            : string.Join(", ", calls.Take(calls.Count - 1)) + " and " + calls[^1];
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
