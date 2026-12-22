using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// <c>REACTOR_CHART_001</c>: a four-argument <c>.Margin(l, t, r, b)</c> chained after a
/// line/bar/area chart's <c>.FitParent()</c> (issue #174).
/// </summary>
/// <remarks>
/// <c>Charts.FitParent(ChartElement&lt;T&gt;)</c> returns a plain <c>Element</c>, so a
/// <c>.Margin(l, t, r, b)</c> after it no longer reaches the builder's axis-margin method
/// <c>ChartElement&lt;T&gt;.Margin(double, double, double, double)</c>. It still compiles
/// because it binds to the generic layout modifier
/// <c>ElementExtensions.Margin&lt;T&gt;(T, double, double, double, double)</c> on the wrapper,
/// and the axis margins silently revert to their defaults.
///
/// Matching is semantic and narrow: the margin call must bind to that four-double layout
/// overload with exactly four arguments, and its receiver chain must reach a call bound to the
/// <c>ChartElement&lt;T&gt;</c> overload of <c>Charts.FitParent</c> through generic layout
/// modifiers only (so <c>.FitParent().Height(300).Margin(...)</c> fires too). The other chart
/// builders have no axis margin, and the one- and two-argument and <c>Thickness</c> overloads
/// can't be the builder call, so none of them fire. When the builder chain before
/// <c>.FitParent()</c> already sets <c>ChartElement&lt;T&gt;.Margin</c>, the axis margins don't
/// revert and the later call reads as a deliberate layout margin, so that stays quiet too. So does
/// a builder whose chain doesn't start at a <c>Charts</c> factory call (a variable or a helper),
/// since it may already set them. An
/// author who wants an outer layout margin with four values can say so with
/// <c>.Margin(new Thickness(l, t, r, b))</c>. <see cref="FitParentChartMarginCodeFix"/> moves
/// the call before <c>.FitParent()</c>.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FitParentChartMarginAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_CHART_001";

    internal const string ChartsTypeName = "Microsoft.UI.Reactor.Charting.Charts";
    internal const string ChartElementTypeName = "Microsoft.UI.Reactor.Charting.ChartElement`1";
    internal const string ElementExtensionsTypeName = "Microsoft.UI.Reactor.ElementExtensions";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Chart axis margin set after .FitParent()",
        "'{0}' after '.FitParent()' sets the layout margin of the FitParent wrapper, not the chart's axis margins, which revert to their defaults. Move it before '.FitParent()', or pass a Thickness if you meant a layout margin.",
        "Reactor.Charting",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Charts.FitParent returns a plain Element, so a .Margin(left, top, right, bottom) chained " +
                     "after it binds to the generic layout margin on the returned wrapper instead of the " +
                     "chart builder's axis margin. The chart keeps its default axis margins. Call .Margin(...) " +
                     "on the builder before .FitParent(), or use .Margin(new Thickness(...)) for a layout margin.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var symbols = Symbols.Resolve(start.Compilation);
            if (symbols is null)
                return;

            start.RegisterSyntaxNodeAction(ctx =>
            {
                var invocation = (InvocationExpressionSyntax)ctx.Node;
                if (Match(invocation, ctx.SemanticModel, symbols, ctx.CancellationToken) is null)
                    return;

                // Underline just `Margin(...)`, not the whole chart chain it hangs off.
                var access = (MemberAccessExpressionSyntax)invocation.Expression;
                var location = Location.Create(
                    invocation.SyntaxTree, TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End));
                ctx.ReportDiagnostic(Diagnostic.Create(Rule, location, CallText(invocation)));
            }, SyntaxKind.InvocationExpression);
        });
    }

    internal sealed class Symbols
    {
        public INamedTypeSymbol Charts { get; }
        public INamedTypeSymbol ChartElement { get; }
        public INamedTypeSymbol ElementExtensions { get; }

        private Symbols(INamedTypeSymbol charts, INamedTypeSymbol chartElement, INamedTypeSymbol extensions)
        {
            Charts = charts;
            ChartElement = chartElement;
            ElementExtensions = extensions;
        }

        public static Symbols? Resolve(Compilation compilation)
        {
            var charts = compilation.GetTypeByMetadataName(ChartsTypeName);
            var chartElement = compilation.GetTypeByMetadataName(ChartElementTypeName);
            var extensions = compilation.GetTypeByMetadataName(ElementExtensionsTypeName);
            return charts is null || chartElement is null || extensions is null
                ? null
                : new Symbols(charts, chartElement, extensions);
        }
    }

    /// <summary>
    /// Returns the <c>.FitParent()</c> call when <paramref name="invocation"/> is a four-argument
    /// layout <c>.Margin</c> chained on a line/bar/area <c>Charts.FitParent</c> (directly, or through
    /// generic layout modifiers) whose builder sets no axis margin; otherwise <see langword="null"/>.
    /// </summary>
    internal static InvocationExpressionSyntax? Match(
        InvocationExpressionSyntax invocation, SemanticModel model, Symbols symbols, CancellationToken ct)
    {
        // Cheap syntactic gate first: `<receiver call>.Margin(a, b, c, d)`.
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Margin" } access
            || invocation.ArgumentList.Arguments.Count != 4
            || access.Expression is not InvocationExpressionSyntax)
            return null;

        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol margin
            || (margin.ReducedFrom ?? margin) is not { } marginDefinition
            || !SymbolEqualityComparer.Default.Equals(marginDefinition.ContainingType, symbols.ElementExtensions)
            || marginDefinition.Parameters.Length != 5)
            return null;
        for (var i = 1; i < 5; i++)
        {
            if (marginDefinition.Parameters[i].Type.SpecialType != SpecialType.System_Double)
                return null;
        }

        // Walk back through generic layout modifiers (`.Height(300)`, `.Flex(...)`, …) to the call
        // that produced the wrapper. Anything else in between makes the receiver opaque.
        var current = access.Expression;
        while (current is InvocationExpressionSyntax call)
        {
            if (IsChartFitParent(call, model, symbols, ct))
                return SetsAxisMargin(BuilderOf(call, model, ct), model, symbols, ct) ? null : call;

            if (call.Expression is not MemberAccessExpressionSyntax inner
                || model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol modifier
                || modifier.ReducedFrom is not { } modifierDefinition
                // Reactor's own extension modifiers (ElementExtensions, FlexExtensions, …), by assembly.
                || !SymbolEqualityComparer.Default.Equals(modifierDefinition.ContainingAssembly, symbols.ElementExtensions.ContainingAssembly)
                // Only modifiers that return their receiver: a wrapper such as `.Semantics(...)` is a new
                // element, and a margin on it is that wrapper's layout margin.
                || !SymbolEqualityComparer.Default.Equals(modifier.ReturnType, model.GetTypeInfo(inner.Expression, ct).Type))
                return null;
            current = inner.Expression;
        }

        return null;
    }

    /// <summary>The message's <c>{0}</c>: the call on one line, so <c>mur check</c> can parse it from build output.</summary>
    internal static string CallText(InvocationExpressionSyntax invocation) =>
        ".Margin(" + string.Join(", ", invocation.ArgumentList.Arguments
            .Select(a => OverlappingModifierAnalyzer.OneLine(a) is var line && line.IndexOfAny(LineBreaks) < 0 ? line : "...")) + ")";

    // A literal that spans lines (a verbatim or raw string) keeps its line break; it shows as "...".
    private static readonly char[] LineBreaks = { '\r', '\n', '\u2028', '\u2029', '\u0085' };

    private static bool IsChartFitParent(
        InvocationExpressionSyntax call, SemanticModel model, Symbols symbols, CancellationToken ct)
    {
        if (model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol method)
            return false;
        var definition = method.ReducedFrom ?? method;
        return definition.Name == "FitParent"
            && SymbolEqualityComparer.Default.Equals(definition.ContainingType, symbols.Charts)
            && definition.Parameters.Length > 0
            && SymbolEqualityComparer.Default.Equals(definition.Parameters[0].Type.OriginalDefinition, symbols.ChartElement);
    }

    /// <summary>The chart builder expression a <c>FitParent</c> call wraps, in either call form.</summary>
    private static ExpressionSyntax? BuilderOf(InvocationExpressionSyntax fitParent, SemanticModel model, CancellationToken ct)
    {
        if (model.GetSymbolInfo(fitParent, ct).Symbol is IMethodSymbol { ReducedFrom: not null }
            && fitParent.Expression is MemberAccessExpressionSyntax access)
            return access.Expression;

        // Static `Charts.FitParent(chart, …)`: the argument bound to `chart`, named or first positional.
        var arguments = fitParent.ArgumentList.Arguments;
        return arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "chart")?.Expression
            ?? (arguments.Count > 0 && arguments[0].NameColon is null ? arguments[0].Expression : null);
    }
    /// <summary>
    /// True unless the builder chain provably sets no axis margin: it must root at a <c>Charts</c>
    /// factory call (<c>LineChart(...)</c>) and contain no <c>ChartElement&lt;T&gt;.Margin</c>. A builder
    /// held in a variable or returned by a helper may already set them, so it counts as set.
    /// </summary>
    private static bool SetsAxisMargin(ExpressionSyntax? builder, SemanticModel model, Symbols symbols, CancellationToken ct)
    {
        var current = builder;
        while (current is InvocationExpressionSyntax call)
        {
            if (model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol method)
                return true;
            if (method.IsStatic && method.ReducedFrom is null
                && SymbolEqualityComparer.Default.Equals(method.ContainingType, symbols.Charts))
                return false;
            if (method.IsStatic
                || !SymbolEqualityComparer.Default.Equals(method.ContainingType.OriginalDefinition, symbols.ChartElement)
                || method.Name == "Margin"
                || call.Expression is not MemberAccessExpressionSyntax access)
                return true;
            current = access.Expression;
        }
        return true;
    }
}