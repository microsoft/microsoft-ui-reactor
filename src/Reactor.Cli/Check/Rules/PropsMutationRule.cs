// Mirror of the REACTOR_STATE_002 analyzer (RenderPurityAnalyzer, issue #1924): a component that
// mutates an object it received through Props. The analyzer quotes the changed expression at the
// start of its message.
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class PropsMutationRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_002";

    public string Name => "PropsMutationRule";
    public string Provenance => "analyzer:REACTOR_STATE_002";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component`1" };

    [GeneratedRegex(@"^'(?<target>.+?)' changes an object received through Props, which belongs to the parent\.", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        // During render the analyzer says to work on a copy; in a handler, to go through the parent.
        var target = match.Groups["target"].Value;
        return new RuleSuggestion(
            Text: ctx.Diagnostic.GetMessage().Contains("work on a copy instead", StringComparison.Ordinal)
                ? $"work on a copy of '{target}' instead of changing it"
                : $"don't change '{target}', ask the parent through a callback prop",
            Confidence: 0.8,
            Evidence: Truncate($"'{target}' belongs to the parent"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
