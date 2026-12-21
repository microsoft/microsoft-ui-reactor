using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// <c>REACTOR_LAYOUT_002</c>: a <c>FitParent</c> builder reads a local that the parent render
/// computed from a live element measurement (<c>ActualWidth</c>, <c>ActualHeight</c>,
/// <c>ActualSize</c> or <c>RenderSize</c>).
/// </summary>
/// <remarks>
/// A resize reruns only the FitParent's last builder with the new size. It doesn't rerun the
/// parent's render code, so a value the parent measured before the resize stays as it was:
/// <code>
/// bool wide = panel.ActualWidth &gt; 450;
/// return FitParent((w, h) =&gt; wide ? WideChart() : CompactChart());
/// </code>
/// The suggestion is to measure with the builder's own width or height argument. There's no code
/// fix, because the measured element can deliberately be something other than the slot.
///
/// Built for precision over recall. It only fires when every one of these holds:
/// <list type="bullet">
/// <item>The call binds to <c>Factories.FitParent</c>, with or without options, and its builder
/// is an inline lambda.</item>
/// <item>The builder reads a local declared outside it, which the builder never writes, and some
/// value assigned to that local reads one of the measurement properties of a WinUI
/// <c>UIElement</c>, directly or through other locals. Values assigned inside lambdas, <c>ref</c>
/// and <c>out</c> writes, and deconstruction make the local unknown, so it isn't flagged.</item>
/// </list>
/// Measuring inside the builder (<c>panel.ActualWidth</c> read when the builder runs) is live, so
/// it isn't flagged. Neither are captured data, colors, or fields.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FitParentMeasuredCaptureAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_LAYOUT_002";

    private const string FactoriesTypeName = "Microsoft.UI.Reactor.Factories";
    private const string UIElementTypeName = "Microsoft.UI.Xaml.UIElement";
    private const string FrameworkElementTypeName = "Microsoft.UI.Xaml.FrameworkElement";
    private const int MaxDepth = 4;

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "FitParent builder reads a size measured by the parent render",
        "'{0}' is computed from {1} outside this FitParent builder. A resize reruns only the builder, not that code, so '{0}' keeps its old value. If it should measure this slot, use the builder's {2} instead.",
        "Reactor.Layout",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "A resize reruns only the FitParent's last builder with the new width and height, not the " +
                     "parent's render code. A local the parent computed from ActualWidth, ActualHeight, ActualSize " +
                     "or RenderSize keeps the value it had before the resize. If it is meant to measure the " +
                     "FitParent slot, compute it inside the builder from the width or height argument. Keep it if " +
                     "it intentionally measures a different element.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var factories = start.Compilation.GetTypeByMetadataName(FactoriesTypeName);
            var uiElement = start.Compilation.GetTypeByMetadataName(UIElementTypeName);
            var frameworkElement = start.Compilation.GetTypeByMetadataName(FrameworkElementTypeName);
            if (factories is null || uiElement is null || frameworkElement is null)
                return;
            var types = new KnownTypes(factories, uiElement, frameworkElement);
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, types), SyntaxKind.InvocationExpression);
        });
    }

    private sealed class KnownTypes
    {
        public KnownTypes(INamedTypeSymbol factories, INamedTypeSymbol uiElement, INamedTypeSymbol frameworkElement)
        {
            Factories = factories;
            UIElement = uiElement;
            FrameworkElement = frameworkElement;
        }

        public INamedTypeSymbol Factories { get; }
        public INamedTypeSymbol UIElement { get; }
        public INamedTypeSymbol FrameworkElement { get; }
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx, KnownTypes types)
    {
        var invocation = (InvocationExpressionSyntax)ctx.Node;
        var name = invocation.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            _ => null,
        };
        if (name != "FitParent" || invocation.ArgumentList.Arguments.Count == 0)
            return;

        var model = ctx.SemanticModel;
        var ct = ctx.CancellationToken;
        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method
            || !SymbolEqualityComparer.Default.Equals(method.ContainingType, types.Factories)
            || method.Parameters.Length == 0)
            return;

        var render = ArgumentFor(invocation, method, 0)?.Expression;
        if (render is not (ParenthesizedLambdaExpressionSyntax or AnonymousMethodExpressionSyntax))
            return;

        var lambda = (AnonymousFunctionExpressionSyntax)render;
        if (model.GetSymbolInfo(lambda, ct).Symbol is not IMethodSymbol { Parameters.Length: 2 } builder)
            return;

        foreach (var (local, read) in LambdaCaptures.ReadOuterLocals(model, lambda, ct))
        {
            var measure = new Measurement();
            var visited = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
            MeasureLocal(local, model, types, measure, visited, depth: 0, ct);
            if (measure.Properties.Count == 0)
                continue;
            ctx.ReportDiagnostic(Diagnostic.Create(
                Rule, read.GetLocation(), local.Name,
                string.Join(" and ", measure.Properties),
                Suggestion(measure, builder.Parameters[0].Name, builder.Parameters[1].Name)));
        }
    }

    private static string Suggestion(Measurement measure, string width, string height)
    {
        var parts = new List<string>(2);
        if (measure.Width)
            parts.Add(Argument("width", width));
        if (measure.Height)
            parts.Add(Argument("height", height));
        return string.Join(" and ", parts);

        static string Argument(string axis, string name) =>
            name is "" or "_" ? axis + " argument" : $"{axis} argument '{name}'";
    }

    private static ArgumentSyntax? ArgumentFor(InvocationExpressionSyntax invocation, IMethodSymbol method, int ordinal)
    {
        var parameterName = method.Parameters[ordinal].Name;
        var args = invocation.ArgumentList.Arguments;
        foreach (var arg in args)
        {
            if (arg.NameColon is { } nameColon && nameColon.Name.Identifier.ValueText == parameterName)
                return arg;
        }
        return ordinal < args.Count && args[ordinal].NameColon is null ? args[ordinal] : null;
    }

    // ── Measurements ──────────────────────────────────────────────────────

    private sealed class Measurement
    {
        public bool Width { get; set; }
        public bool Height { get; set; }
        public SortedSet<string> Properties { get; } = new(System.StringComparer.Ordinal);
    }

    private static void MeasureLocal(
        ILocalSymbol local, SemanticModel model, KnownTypes types, Measurement measure,
        HashSet<ILocalSymbol> visited, int depth, CancellationToken ct)
    {
        if (depth > MaxDepth || !visited.Add(local)
            || !LambdaCaptures.TryGetAssignedValues(local, model, ct, out var values))
            return;
        foreach (var value in values)
            MeasureExpression(value, model, types, measure, visited, depth, ct);
    }

    /// <summary>
    /// Adds the measurement properties <paramref name="expr"/> reads, directly or through locals.
    /// It doesn't look inside lambdas, local functions or query bodies, which may run later, or
    /// <c>nameof</c> operands, which never run.
    /// </summary>
    private static void MeasureExpression(
        ExpressionSyntax expr, SemanticModel model, KnownTypes types, Measurement measure,
        HashSet<ILocalSymbol> visited, int depth, CancellationToken ct)
    {
        // A query's first `from` source is evaluated now. Its body is deferred like a lambda.
        var ids = expr.DescendantNodesAndSelf(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax or QueryBodySyntax))
            .OfType<IdentifierNameSyntax>()
            .Where(id => !LambdaCaptures.IsInsideNameof(id, model, ct));
        foreach (var id in ids)
        {
            switch (model.GetSymbolInfo(id, ct).Symbol)
            {
                case IPropertySymbol property when !property.IsStatic && IsWinUIMeasurementOwner(property.ContainingType, types):
                    switch (property.Name)
                    {
                        case "ActualWidth":
                            measure.Width = true;
                            measure.Properties.Add(property.Name);
                            break;
                        case "ActualHeight":
                            measure.Height = true;
                            measure.Properties.Add(property.Name);
                            break;
                        case "ActualSize":
                        case "RenderSize":
                            MeasureVector(id, measure);
                            measure.Properties.Add(property.Name);
                            break;
                    }
                    break;
                case ILocalSymbol local:
                    MeasureLocal(local, model, types, measure, visited, depth + 1, ct);
                    break;
            }
        }
    }

    /// <summary><c>ActualSize.X</c> / <c>RenderSize.Width</c> measure one axis; the whole value measures both.</summary>
    private static void MeasureVector(IdentifierNameSyntax id, Measurement measure)
    {
        SyntaxNode node = id.Parent is MemberAccessExpressionSyntax access && access.Name == id ? access
            : id.Parent is MemberBindingExpressionSyntax binding ? binding
            : id;
        var component = node.Parent switch
        {
            MemberAccessExpressionSyntax outer when outer.Expression == node => outer.Name.Identifier.ValueText,
            ConditionalAccessExpressionSyntax conditional when conditional.Expression == node
                && conditional.WhenNotNull is MemberBindingExpressionSyntax next => next.Name.Identifier.ValueText,
            _ => null,
        };
        switch (component)
        {
            case "X" or "Width":
                measure.Width = true;
                break;
            case "Y" or "Height":
                measure.Height = true;
                break;
            default:
                measure.Width = true;
                measure.Height = true;
                break;
        }
    }

    // WinUI declares these properties on UIElement and FrameworkElement themselves. A same-named
    // property a subclass declares with `new` can return anything, so it isn't a measurement.
    private static bool IsWinUIMeasurementOwner(INamedTypeSymbol? type, KnownTypes types) =>
        SymbolEqualityComparer.Default.Equals(type, types.UIElement)
        || SymbolEqualityComparer.Default.Equals(type, types.FrameworkElement);
}
