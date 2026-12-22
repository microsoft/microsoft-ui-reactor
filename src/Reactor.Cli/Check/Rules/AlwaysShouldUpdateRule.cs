// Mirror of the REACTOR_STATE_006 analyzer (RenderPurityAnalyzer, issue #1924): a propless
// component whose ShouldUpdate() always returns true. At its default Info severity the compiler
// leaves it out of command-line build output, so the rule only sees it when a project raises it
// (`dotnet_diagnostic.REACTOR_STATE_006.severity = warning` in .editorconfig).
//
// The pattern compiles and runs, so there's no compiler error to hang this on. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID and lifts the names
// out of its message rather than re-deriving them, so it can't disagree with the IDE.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class AlwaysShouldUpdateRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_STATE_006";

    public string Name => "AlwaysShouldUpdateRule";
    public string Provenance => "analyzer:REACTOR_STATE_006";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { "Microsoft.UI.Reactor.Core.Component" };

    [GeneratedRegex(@"^'(?<type>[^']+)' overrides ShouldUpdate\(\) to always return true", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        // Removing the override first could leave the component stale, so the move comes first.
        var type = match.Groups["type"].Value;
        return new RuleSuggestion(
            Text: $"move what '{type}' reads into state, a context or an observable, then remove ShouldUpdate()",
            Confidence: 0.6,
            Evidence: Truncate($"'{type}' skips its update check"));
    }

    static string Truncate(string s) => s.Length <= 64 ? s : s[..61] + "...";
}
