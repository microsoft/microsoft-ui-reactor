// Mirror of the REACTOR_STATE_007 analyzer (RenderPurityAnalyzer, issue #1924): a local that a
// handler writes and render reads. The analyzer names the local.
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class HandlerLocalWriteRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_007";

    public string Name => "HandlerLocalWriteRule";
    public string Provenance => "analyzer:REACTOR_STATE_007";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component" };

    [GeneratedRegex(@"^'(?<local>[^']+)' is a local that this handler changes and render reads\.", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    // The value half of `var (value, setValue) = UseState(…)` names its setter.
    [GeneratedRegex(@"so call '(?<setter>[^']+)' instead", RegexOptions.Singleline)]
    private static partial Regex SetterPattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var message = ctx.Diagnostic.GetMessage();
        var match = MessagePattern().Match(message);
        if (!match.Success) return RuleSuggestion.Silent;

        var local = match.Groups["local"].Value;
        if (SetterPattern().Match(message) is { Success: true } setter)
        {
            return new RuleSuggestion(
                Text: $"call '{setter.Groups["setter"].Value}' instead of assigning '{local}'",
                Confidence: 0.9,
                Evidence: Truncate($"assigning '{local}' doesn't update the state"));
        }

        return new RuleSuggestion(
            Text: $"hold '{local}' in UseState, or UseRef if it isn't rendered",
            Confidence: 0.85,
            Evidence: Truncate(message.Contains("starts again from its initial value", StringComparison.Ordinal)
                ? $"the next render resets '{local}'"
                : $"changing '{local}' doesn't schedule a render"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
