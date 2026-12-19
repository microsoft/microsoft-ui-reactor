// Mirror of the REACTOR_STATE_003 analyzer (RenderPurityAnalyzer, issue #1924): a handler that
// changes a shared object in place (a static another component reads during render, or a context
// value) and then calls an unrelated setter. The analyzer names the object and the setter.
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class SharedMutationSetterRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_003";

    public string Name => "SharedMutationSetterRule";
    public string Provenance => "analyzer:REACTOR_STATE_003";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component" };

    [GeneratedRegex(@"^'(?<target>.+?)' is changed in place and then '(?<setter>[^']+)' is called\.", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var message = ctx.Diagnostic.GetMessage();
        var match = MessagePattern().Match(message);
        if (!match.Success) return RuleSuggestion.Silent;

        // A context value already lives in a context, so the fix is in its provider.
        var target = match.Groups["target"].Value;
        return new RuleSuggestion(
            Text: message.Contains("Have the provider keep the whole value", StringComparison.Ordinal)
                ? $"have the provider replace the whole context value instead of changing '{target}'"
                : $"keep '{target}' in state or a context and pass a new value",
            Confidence: 0.75,
            Evidence: Truncate($"'{match.Groups["setter"].Value}' only re-renders its own component"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
