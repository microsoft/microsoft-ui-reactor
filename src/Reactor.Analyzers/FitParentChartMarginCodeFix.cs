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
/// Fix for <c>REACTOR_CHART_001</c>: moves <c>chart.FitParent(o)[.Height(h)].Margin(l, t, r, b)</c> to
/// <c>chart.Margin(l, t, r, b).FitParent(o)[.Height(h)]</c>, so the call reaches the builder's axis margin.
/// </summary>
/// <remarks>
/// Only the extension-call form is rewritten. The call segments move as text, which keeps the
/// line breaks and indentation of a multi-line chain. A static <c>Charts.FitParent(chart)</c>
/// call gets no fix, and neither does an explicit-generic <c>Margin&lt;T&gt;(...)</c>, a chain that spans a
/// preprocessor directive or an <c>await</c>, or a move that could reorder side effects: it needs every margin
/// argument, or every argument it moves ahead of, to be a constant.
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
                // An explicit `Margin<Element>(...)` has no generic counterpart on ChartElement<T>.
                || marginAccess.Name is GenericNameSyntax
                || FitParentChartMarginAnalyzer.Match(margin, model, symbols, context.CancellationToken) is not { } fitParent
                || fitParent.Expression is not MemberAccessExpressionSyntax fitParentAccess
                || model.GetSymbolInfo(fitParent, context.CancellationToken).Symbol is not IMethodSymbol { ReducedFrom: not null })
                continue;

            // Moving `.Margin(...)` ahead of `.FitParent(o)` (and any layout modifiers after it) changes
            // which arguments evaluate first, so only do it when that can't matter: every margin
            // argument is a constant, or every argument it moves ahead of is.
            if (!AllConstant(margin.ArgumentList, model, context)
                && !AllConstant(SkippedArgumentLists(marginAccess, fitParent), model, context))
                continue;

            // `<receiver>.FitParent(o)<calls><gap>.Margin(...)` -> `<receiver>.Margin(...)<gap>.FitParent(o)<calls>`.
            var start = fitParentAccess.OperatorToken.SpanStart;
            var moved = TextSpan.FromBounds(start, margin.Span.End);

            // Text inside an inactive #if branch isn't syntax here, so moving it could break the
            // other configuration. Leave chains that span a directive alone. Never move code across
            // an `await` either: the calls it moves past would run after the await instead of before.
            if (root.DescendantTrivia(moved).Any(t => t.IsDirective || t.IsKind(SyntaxKind.DisabledTextTrivia))
                || root.DescendantNodes(moved).OfType<AwaitExpressionSyntax>().Any(a => moved.Contains(a.Span)))
                continue;

            var previousEnd = marginAccess.Expression.Span.End;
            var skipped = text.ToString(TextSpan.FromBounds(start, previousEnd));
            var gap = text.ToString(TextSpan.FromBounds(previousEnd, marginAccess.OperatorToken.SpanStart));
            var marginSegment = text.ToString(TextSpan.FromBounds(marginAccess.OperatorToken.SpanStart, margin.Span.End));
            var change = new TextChange(moved, marginSegment + gap + skipped);
            context.RegisterCodeFix(
                CodeAction.Create(
                    Title,
                    _ => Task.FromResult(context.Document.WithText(text.WithChanges(change))),
                    equivalenceKey: FitParentChartMarginAnalyzer.DiagnosticId),
                diagnostic);
        }
    }

    /// <summary>The argument lists of <c>.FitParent(o)</c> and of each call between it and <c>.Margin</c>.</summary>
    private static System.Collections.Generic.IEnumerable<ArgumentListSyntax> SkippedArgumentLists(
        MemberAccessExpressionSyntax marginAccess, InvocationExpressionSyntax fitParent)
    {
        var current = marginAccess.Expression;
        while (current is InvocationExpressionSyntax call)
        {
            yield return call.ArgumentList;
            if (call == fitParent || call.Expression is not MemberAccessExpressionSyntax access)
                yield break;
            current = access.Expression;
        }
    }

    private static bool AllConstant(ArgumentListSyntax list, SemanticModel model, CodeFixContext context) =>
        list.Arguments.All(a => model.GetConstantValue(a.Expression, context.CancellationToken).HasValue);

    private static bool AllConstant(System.Collections.Generic.IEnumerable<ArgumentListSyntax> lists, SemanticModel model, CodeFixContext context) =>
        lists.All(list => AllConstant(list, model, context));
}