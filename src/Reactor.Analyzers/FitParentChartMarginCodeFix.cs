using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Fix for <c>REACTOR_CHART_001</c>: swaps <c>chart.FitParent(o).Margin(l, t, r, b)</c> into
/// <c>chart.Margin(l, t, r, b).FitParent(o)</c>, so the call reaches the builder's axis margin.
/// </summary>
/// <remarks>
/// Only the extension-call form is rewritten. The two call segments swap as text, which keeps
/// the line breaks and indentation of a multi-line chain. A static <c>Charts.FitParent(chart)</c>
/// call gets no fix.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(FitParentChartMarginCodeFix))]
[Shared]
public sealed class FitParentChartMarginCodeFix : CodeFixProvider
{
    private const string Title = "Move .Margin(...) before .FitParent()";

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(FitParentChartMarginAnalyzer.DiagnosticId);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null) return;
        var symbols = FitParentChartMarginAnalyzer.Symbols.Resolve(model.Compilation);
        if (symbols is null) return;
        var text = await context.Document.GetTextAsync(context.CancellationToken).ConfigureAwait(false);

        foreach (var diagnostic in context.Diagnostics)
        {
            var margin = root.FindToken(diagnostic.Location.SourceSpan.Start).Parent?
                .AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault();
            if (margin is null
                || margin.Expression is not MemberAccessExpressionSyntax marginAccess
                || FitParentChartMarginAnalyzer.Match(margin, model, symbols, context.CancellationToken) is not { } fitParent
                || fitParent.Expression is not MemberAccessExpressionSyntax fitParentAccess
                || model.GetSymbolInfo(fitParent, context.CancellationToken).Symbol is not IMethodSymbol { ReducedFrom: not null })
                continue;

            // `<receiver>.FitParent(o)<gap>.Margin(...)` -> `<receiver>.Margin(...)<gap>.FitParent(o)`.
            var fitParentSegment = text.ToString(TextSpan.FromBounds(fitParentAccess.OperatorToken.SpanStart, fitParent.Span.End));
            var gap = text.ToString(TextSpan.FromBounds(fitParent.Span.End, marginAccess.OperatorToken.SpanStart));
            var marginSegment = text.ToString(TextSpan.FromBounds(marginAccess.OperatorToken.SpanStart, margin.Span.End));
            var change = new TextChange(
                TextSpan.FromBounds(fitParentAccess.OperatorToken.SpanStart, margin.Span.End),
                marginSegment + gap + fitParentSegment);

            context.RegisterCodeFix(
                CodeAction.Create(
                    Title,
                    _ => Task.FromResult(context.Document.WithText(text.WithChanges(change))),
                    equivalenceKey: FitParentChartMarginAnalyzer.DiagnosticId),
                diagnostic);
        }
    }
}
