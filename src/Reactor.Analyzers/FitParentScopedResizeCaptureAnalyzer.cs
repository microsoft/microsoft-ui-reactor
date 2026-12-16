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
/// <c>REACTOR_LAYOUT_002</c>: a <c>FitParent</c> builder with <c>ScopedResize = true</c> reads a
/// local that the parent render computed from a live element measurement (<c>ActualWidth</c>,
/// <c>ActualHeight</c>, <c>ActualSize</c> or <c>RenderSize</c>).
/// </summary>
/// <remarks>
/// A scoped resize commit calls the last builder again with the new size and doesn't rerun the
/// parent's render code, so a value the parent measured before the resize stays as it was:
/// <code>
/// bool wide = panel.ActualWidth &gt; 450;
/// return FitParent((w, h) =&gt; wide ? WideChart() : CompactChart(),
///     new FitParentOptions { ScopedResize = true });
/// </code>
/// The suggestion is to measure with the builder's own width or height argument. There's no code
/// fix, because the measured element can deliberately be something other than the slot.
///
/// Built for precision over recall. It only fires when every one of these holds:
/// <list type="bullet">
/// <item>The call binds to <c>Factories.FitParent</c> and its builder is an inline lambda.</item>
/// <item>The options provably set <c>ScopedResize</c> to the constant <c>true</c>: an inline
/// <c>new FitParentOptions { ... }</c> or <c>with { ... }</c> (looking through to the record it
/// copies), or a local, read-only field or get-only property whose only value is one of those.
/// Anything else (a parameter, a method call, a non-constant value) counts as unknown.</item>
/// <item>The builder reads a local declared outside it, which the builder never writes, and some
/// value assigned to that local reads one of the measurement properties of a WinUI
/// <c>UIElement</c>, directly or through other locals. Values assigned inside lambdas, <c>ref</c>
/// and <c>out</c> writes, and deconstruction make the local unknown, so it isn't flagged.</item>
/// </list>
/// Measuring inside the builder (<c>panel.ActualWidth</c> read when the builder runs) is live, so
/// it isn't flagged. Neither are captured data, colors, or fields.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FitParentScopedResizeCaptureAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_LAYOUT_002";

    private const string FactoriesTypeName = "Microsoft.UI.Reactor.Factories";
    private const string OptionsTypeName = "Microsoft.UI.Reactor.FitParentOptions";
    private const string UIElementTypeName = "Microsoft.UI.Xaml.UIElement";
    private const string FrameworkElementTypeName = "Microsoft.UI.Xaml.FrameworkElement";
    private const string ScopedResizeName = "ScopedResize";
    private const int MaxDepth = 4;

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Scoped FitParent builder reads a size measured by the parent render",
        "'{0}' is computed from {1} outside this FitParent builder. With ScopedResize, a resize reruns the builder without that code, so '{0}' keeps its old value. If it should measure this slot, use the builder's {2} instead.",
        "Reactor.Layout",
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "With FitParentOptions.ScopedResize = true, a size-only commit calls the last FitParent builder " +
                     "with the new width and height without rerunning the parent's render code. A local the parent " +
                     "computed from ActualWidth, ActualHeight, ActualSize or RenderSize keeps the value it had before " +
                     "the resize. If it is meant to measure the FitParent slot, compute it inside the builder from the " +
                     "width or height argument. Keep it if it intentionally measures a different element.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var factories = start.Compilation.GetTypeByMetadataName(FactoriesTypeName);
            var options = start.Compilation.GetTypeByMetadataName(OptionsTypeName);
            var uiElement = start.Compilation.GetTypeByMetadataName(UIElementTypeName);
            var frameworkElement = start.Compilation.GetTypeByMetadataName(FrameworkElementTypeName);
            if (factories is null || options is null || uiElement is null || frameworkElement is null)
                return;
            var types = new KnownTypes(factories, options, uiElement, frameworkElement);
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, types), SyntaxKind.InvocationExpression);
        });
    }

    private sealed class KnownTypes
    {
        public KnownTypes(INamedTypeSymbol factories, INamedTypeSymbol options, INamedTypeSymbol uiElement, INamedTypeSymbol frameworkElement)
        {
            Factories = factories;
            Options = options;
            UIElement = uiElement;
            FrameworkElement = frameworkElement;
        }

        public INamedTypeSymbol Factories { get; }
        public INamedTypeSymbol Options { get; }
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
        if (name != "FitParent" || invocation.ArgumentList.Arguments.Count < 2)
            return;

        var model = ctx.SemanticModel;
        var ct = ctx.CancellationToken;
        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method
            || !SymbolEqualityComparer.Default.Equals(method.ContainingType, types.Factories)
            || method.Parameters.Length != 2)
            return;

        var render = ArgumentFor(invocation, method, 0)?.Expression;
        var options = ArgumentFor(invocation, method, 1)?.Expression;
        if (render is not (ParenthesizedLambdaExpressionSyntax or AnonymousMethodExpressionSyntax)
            || options is null
            || ScopedResizeValue(options, model, types, depth: 0, ct) != true)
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

    // ── ScopedResize ──────────────────────────────────────────────────────

    /// <summary>
    /// The constant <c>ScopedResize</c> value <paramref name="expr"/> provably produces, or
    /// <see langword="null"/> when it can't be told.
    /// </summary>
    private static bool? ScopedResizeValue(ExpressionSyntax expr, SemanticModel model, KnownTypes types, int depth, CancellationToken ct)
    {
        if (depth > MaxDepth)
            return null;
        expr = Unwrap(expr);
        switch (expr)
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NullLiteralExpression):
            case LiteralExpressionSyntax defaultLiteral when defaultLiteral.IsKind(SyntaxKind.DefaultLiteralExpression):
                return false;
            case BaseObjectCreationExpressionSyntax creation:
                if (!IsOptions(model.GetTypeInfo(creation, ct).Type, types))
                    return null;
                return FindScopedResizeAssignment(creation.Initializer, model, types, ct) is { } set
                    ? ConstantBool(set.Right, model, ct)
                    : false;
            case WithExpressionSyntax with:
                if (!IsOptions(model.GetTypeInfo(with, ct).Type, types))
                    return null;
                if (FindScopedResizeAssignment(with.Initializer, model, types, ct) is { } assigned)
                    return ConstantBool(assigned.Right, model, ct);
                return ScopedResizeValue(with.Expression, model, types, depth + 1, ct);
        }

        switch (model.GetSymbolInfo(expr, ct).Symbol)
        {
            case IPropertySymbol property when SymbolEqualityComparer.Default.Equals(property.ContainingType, types.Options)
                && property.IsStatic && property.Name == "Default":
                return false;
            case ILocalSymbol local:
                if (!LambdaCaptures.TryGetAssignedValues(local, model, ct, out var values) || values.Count == 0)
                    return null;
                return Agree(values.Select(v => ScopedResizeValue(v, model, types, depth + 1, ct)));
            case IFieldSymbol field when field.IsReadOnly:
                return MemberInitializerValue(field, model, types, depth, ct);
            case IPropertySymbol property when property.SetMethod is null && !property.IsIndexer && !IsOverridable(property):
                return MemberInitializerValue(property, model, types, depth, ct);
            default:
                return null;
        }
    }

    private static AssignmentExpressionSyntax? FindScopedResizeAssignment(
        InitializerExpressionSyntax? initializer, SemanticModel model, KnownTypes types, CancellationToken ct)
    {
        if (initializer is null)
            return null;
        foreach (var assignment in initializer.Expressions.OfType<AssignmentExpressionSyntax>())
        {
            if (assignment.Left is IdentifierNameSyntax { Identifier.ValueText: ScopedResizeName } left
                && model.GetSymbolInfo(left, ct).Symbol is IPropertySymbol property
                && SymbolEqualityComparer.Default.Equals(property.ContainingType, types.Options))
                return assignment;
        }
        return null;
    }

    /// <summary>
    /// A read-only field or get-only property declared in this file whose initializer (or
    /// expression body) is the only value it can hold. Any syntactic assignment to its name in the
    /// declaring type, for example in a constructor, makes it unknown.
    /// </summary>
    private static bool? MemberInitializerValue(ISymbol member, SemanticModel model, KnownTypes types, int depth, CancellationToken ct)
    {
        if (member.DeclaringSyntaxReferences.Length != 1
            || member.ContainingType.DeclaringSyntaxReferences.Any(r => r.SyntaxTree != model.SyntaxTree))
            return null;
        var declaration = member.DeclaringSyntaxReferences[0].GetSyntax(ct);
        var value = declaration switch
        {
            VariableDeclaratorSyntax { Initializer: { } init } => init.Value,
            PropertyDeclarationSyntax { ExpressionBody: { } body } => body.Expression,
            PropertyDeclarationSyntax { Initializer: { } init, AccessorList: { } accessors }
                when accessors.Accessors.All(a => a.Body is null && a.ExpressionBody is null) => init.Value,
            PropertyDeclarationSyntax { AccessorList: { } accessors }
                when accessors.Accessors.Count == 1 && accessors.Accessors[0].ExpressionBody is { } getter => getter.Expression,
            _ => null,
        };
        if (value is null)
            return null;

        // Any write in the declaring type (a constructor assignment, a deconstruction, a ref/out
        // escape) can replace the initializer value. A name that doesn't bind counts as the member.
        foreach (var reference in member.ContainingType.DeclaringSyntaxReferences)
        {
            foreach (var id in reference.GetSyntax(ct).DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (id.Identifier.ValueText != member.Name || !LambdaCaptures.IsWrite(id))
                    continue;
                var bound = model.GetSymbolInfo(id, ct).Symbol;
                if (bound is null || SymbolEqualityComparer.Default.Equals(bound.OriginalDefinition, member.OriginalDefinition))
                    return null;
            }
        }
        return ScopedResizeValue(value, model, types, depth + 1, ct);
    }

    // A derived type can return a different value from an overridable property's body.
    private static bool IsOverridable(IPropertySymbol property) =>
        property.ContainingType.TypeKind == TypeKind.Interface
        || (!property.ContainingType.IsSealed
            && (property.IsVirtual || property.IsAbstract || (property.IsOverride && !property.IsSealed)));

    private static bool? Agree(IEnumerable<bool?> values)
    {
        bool? result = null;
        foreach (var value in values)
        {
            if (value is null || (result is { } prior && prior != value))
                return null;
            result = value;
        }
        return result;
    }

    private static bool? ConstantBool(ExpressionSyntax expr, SemanticModel model, CancellationToken ct) =>
        model.GetConstantValue(expr, ct) is { HasValue: true, Value: bool value } ? value : null;

    private static bool IsOptions(ITypeSymbol? type, KnownTypes types) =>
        SymbolEqualityComparer.Default.Equals(type, types.Options);

    private static ExpressionSyntax Unwrap(ExpressionSyntax expr)
    {
        while (true)
        {
            switch (expr)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    expr = parenthesized.Expression;
                    continue;
                case PostfixUnaryExpressionSyntax suppress when suppress.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expr = suppress.Operand;
                    continue;
                default:
                    return expr;
            }
        }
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
            .OfType<IdentifierNameSyntax>();
        foreach (var id in ids)
        {
            if (LambdaCaptures.IsInsideNameof(id, model, ct))
                continue;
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
