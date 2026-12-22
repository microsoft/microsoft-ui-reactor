// Mirror of the REACTOR_STATE_004 analyzer (RenderPurityAnalyzer, issue #1924): render reading a
// static that other code assigns or changes in place. At its default Info severity the compiler
// leaves it out of command-line build output, so the rule only sees it when a project raises it
// (`dotnet_diagnostic.REACTOR_STATE_004.severity = warning` in .editorconfig).
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class MutableStaticReadRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_004";

    public string Name => "MutableStaticReadRule";
    public string Provenance => "analyzer:REACTOR_STATE_004";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component" };

    [GeneratedRegex(@"^Render reads '(?<member>[^']+)', which is changed elsewhere\.", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var member = match.Groups["member"].Value;
        return new RuleSuggestion(
            Text: $"move '{member}' into state, a context or UseObservable",
            Confidence: 0.6,
            Evidence: Truncate($"'{member}' changes without a re-render"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
