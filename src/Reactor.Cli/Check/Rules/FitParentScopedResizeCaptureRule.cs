// Mirror of the REACTOR_LAYOUT_002 analyzer (FitParentScopedResizeCaptureAnalyzer).
//
// A FitParent builder with ScopedResize = true that reads a local the parent measured
// (`bool wide = panel.ActualWidth > 450;`) compiles and runs. It only goes wrong on a scoped
// resize, which reruns the builder without the parent's code, so `wide` keeps its old value. Like
// OverlappingModifierRule, the rule anchors on the analyzer's own diagnostic ID. At its default Info
// severity the compiler leaves it out of command-line build output, so the rule only sees it when
// a project raises it (`dotnet_diagnostic.REACTOR_LAYOUT_002.severity = warning` in .editorconfig).
//
// The analyzer names the local, what it measured and the builder argument to use instead, so the
// rule lifts them out rather than re-deriving them. The message is truncated for display only, so
// the rule still reads the full text. The suggestion stays a suggestion: the measured element can
// deliberately be something other than the FitParent slot.

using System.Text.RegularExpressions;

namespace Microsoft.UI.Reactor.Cli.Check.Rules;

internal sealed partial class FitParentScopedResizeCaptureRule : IRulePattern
{
    internal const string DiagnosticId = "REACTOR_LAYOUT_002";
    const string FactoriesFqn = "Microsoft.UI.Reactor.Factories";

    public string Name => "FitParentScopedResizeCaptureRule";
    public string Provenance => "analyzer:REACTOR_LAYOUT_002";
    public IReadOnlyList<string> DiagnosticCodes { get; } = new[] { DiagnosticId };
    public IReadOnlyList<string> DeclaredTargets { get; } = new[] { FactoriesFqn };

    // `'wide' is computed from ActualWidth outside this FitParent builder. … use the builder's width argument 'w' instead.`
    [GeneratedRegex(@"^'(?<local>[^']+)' is computed from (?<measured>.+?) outside this FitParent builder\..*use the builder's (?<argument>.+?) instead\.", RegexOptions.Singleline)]
    private static partial Regex MessagePattern();

    public RuleSuggestion TryMatch(in RuleContext ctx)
    {
        if (ctx.Diagnostic.Id != DiagnosticId) return RuleSuggestion.Silent;

        var match = MessagePattern().Match(ctx.Diagnostic.GetMessage());
        if (!match.Success) return RuleSuggestion.Silent;

        var local = match.Groups["local"].Value;
        return new RuleSuggestion(
            Text: $"use the builder's {match.Groups["argument"].Value} for '{local}'",
            Confidence: 0.6,
            Evidence: $"'{local}' reads {match.Groups["measured"].Value} outside the builder, which a scoped resize doesn't rerun");
    }
}
