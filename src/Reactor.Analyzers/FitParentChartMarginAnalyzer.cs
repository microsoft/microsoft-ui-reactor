using System.Collections.Immutable;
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
/// overload with exactly four arguments, and its receiver must directly be a call bound to
/// the <c>ChartElement&lt;T&gt;</c> overload of <c>Charts.FitParent</c>. The other chart
/// builders have no axis margin, and the one- and two-argument and <c>Thickness</c> overloads
/// can't be the builder call, so none of them fire. An author who wants an outer layout margin
/// with four values can say so with <c>.Margin(new Thickness(l, t, r, b))</c>.
/// <see cref="FitParentChartMarginCodeFix"/> moves the call before <c>.FitParent()</c>.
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
                var callText = ".Margin" + invocation.ArgumentList.ToString();
                ctx.ReportDiagnostic(Diagnostic.Create(Rule, location, callText));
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
    /// Returns the <c>.FitParent()</c> receiver call when <paramref name="invocation"/> is a
    /// four-argument layout <c>.Margin</c> chained directly on a line/bar/area
    /// <c>Charts.FitParent</c>; otherwise <see langword="null"/>.
    /// </summary>
    internal static InvocationExpressionSyntax? Match(
        InvocationExpressionSyntax invocation, SemanticModel model, Symbols symbols, CancellationToken ct)
    {
        // Cheap syntactic gate first: `<receiver call>.Margin(a, b, c, d)`.
        if (invocation.Expression is not MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Margin" } access
            || invocation.ArgumentList.Arguments.Count != 4
            || access.Expression is not InvocationExpressionSyntax receiver)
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

        return IsChartFitParent(receiver, model, symbols, ct) ? receiver : null;
    }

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
}
