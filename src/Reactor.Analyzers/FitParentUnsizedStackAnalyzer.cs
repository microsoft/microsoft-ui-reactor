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
/// <c>REACTOR_LAYOUT_001</c>: a <c>FitParent(...)</c> (or a chart's <c>.FitParent()</c>) passed
/// directly to <c>VStack</c>/<c>HStack</c> with no size on the stack's main axis (issue #174).
/// </summary>
/// <remarks>
/// A stack measures each child with infinite space on its main axis. FitParent's content sits
/// in a zero-desired-size layer, so on that axis it measures 0, stays an empty placeholder, and
/// never calls its render function. The fix is a size on that axis, which has no correct
/// default, so there is no code fix.
///
/// Kept conservative so it stays quiet on valid code. It only looks at <em>direct positional
/// arguments</em> of <c>Factories.VStack</c>/<c>Factories.HStack</c> (bound through the semantic
/// model) whose fluent chain roots at a call bound to <c>Factories.FitParent</c> or any
/// <c>Charts.FitParent</c> overload. Variables, method calls, conditionals, wrapper elements such
/// as <c>Border(FitParent(...))</c>, and modifiers other than Reactor's own <c>ElementExtensions</c>
/// (a user extension can wrap and size the element) are opaque and skipped. So are Reactor modifiers
/// that can size the wrapper indirectly: <c>.ApplyStyle(...)</c> and any that take a callback, such as
/// <c>.OnMount(fe =&gt; fe.Height = 300)</c>. <c>FlexRow</c>/<c>FlexColumn</c>
/// are skipped too, because a grow factor gives the child a definite size.
///
/// A <c>.Height</c>, <c>.MinHeight</c> or <c>.Size</c> chained <em>after</em> the FitParent root
/// suppresses it for a <c>VStack</c>, and the width forms for an <c>HStack</c>. A size set on a
/// chart builder before <c>.FitParent()</c> doesn't count, because FitParent replaces it with
/// the slot size. (<c>.Set</c> isn't available on the plain <c>Element</c> FitParent returns.) A stack
/// whose own chain may override its orientation (<c>with { Orientation = … }</c>, a <c>.Set</c> or other
/// callback, <c>.ApplyStyle</c>, or a user helper) is skipped, because its stacking axis may no longer
/// be the one its name implies. Passing the stack to a Reactor factory (<c>Border(VStack(...))</c>)
/// keeps it a candidate; passing it to any other method makes it opaque.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FitParentUnsizedStackAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_LAYOUT_001";

    private const string FactoriesTypeName = "Microsoft.UI.Reactor.Factories";
    private const string ChartsTypeName = "Microsoft.UI.Reactor.Charting.Charts";
    private const string ElementExtensionsTypeName = "Microsoft.UI.Reactor.ElementExtensions";

    private static readonly HashSet<string> VerticalSizeModifiers = new(System.StringComparer.Ordinal) { "Height", "MinHeight", "Size" };
    private static readonly HashSet<string> HorizontalSizeModifiers = new(System.StringComparer.Ordinal) { "Width", "MinWidth", "Size" };

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "FitParent in a stack needs a size on the stacking axis",
        "FitParent is a direct child of '{0}' with no .{1}(...), so the stack measures it with an unbounded {2} and it stays an empty placeholder that never renders its content. Give it a {2} after FitParent, for example .{1}(300), or place it in a Grid star track or a Flex child with grow.",
        "Reactor.Layout",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A VStack measures its children with unbounded height, and an HStack with unbounded width. " +
                     "FitParent needs a finite size on both axes, so on the stacking axis it measures 0, stays an " +
                     "empty placeholder and never calls its render function. Size that axis on the element " +
                     "FitParent returns (.Height for a VStack, .Width for an HStack), or move it into a Grid star " +
                     "track or a Flex child with grow.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var factories = start.Compilation.GetTypeByMetadataName(FactoriesTypeName);
            if (factories is null)
                return;
            var extensions = start.Compilation.GetTypeByMetadataName(ElementExtensionsTypeName);
            if (extensions is null)
                return;
            var charts = start.Compilation.GetTypeByMetadataName(ChartsTypeName);
            start.RegisterSyntaxNodeAction(ctx => Analyze(ctx, factories, extensions, charts), SyntaxKind.InvocationExpression);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext ctx, INamedTypeSymbol factories, INamedTypeSymbol extensions, INamedTypeSymbol? charts)
    {
        var invocation = (InvocationExpressionSyntax)ctx.Node;
        var stackName = invocation.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax mae => mae.Name.Identifier.ValueText,
            _ => null,
        };
        if (stackName is not ("VStack" or "HStack") || invocation.ArgumentList.Arguments.Count == 0)
            return;

        if (ctx.SemanticModel.GetSymbolInfo(invocation, ctx.CancellationToken).Symbol is not IMethodSymbol stack
            || !SymbolEqualityComparer.Default.Equals(stack.ContainingType, factories))
            return;

        var vertical = stackName == "VStack";
        if (MayOverrideOrientation(invocation, ctx.SemanticModel, extensions, ctx.CancellationToken))
            return;
        var unsized = invocation.ArgumentList.Arguments
            .Select(arg => TryGetUnsizedFitParent(arg.Expression, vertical, ctx.SemanticModel, factories, extensions, charts, ctx.CancellationToken))
            .Where(fitParent => fitParent is not null);
        foreach (var fitParent in unsized)
        {
            // Underline the FitParent name, not a render lambda that can span many lines.
            var name = fitParent!.Expression is MemberAccessExpressionSyntax member ? (SyntaxNode)member.Name : fitParent.Expression;
            ctx.ReportDiagnostic(Diagnostic.Create(
                Rule, name.GetLocation(), stackName, vertical ? "Height" : "Width", vertical ? "height" : "width"));
        }
    }

    /// <summary>
    /// Peels the fluent chain from the outside in to its FitParent root. Returns the root call when
    /// no main-axis size is chained after it, and <see langword="null"/> for a sized, opaque or
    /// non-FitParent child.
    /// </summary>
    private static InvocationExpressionSyntax? TryGetUnsizedFitParent(
        ExpressionSyntax expr, bool vertical, SemanticModel model,
        INamedTypeSymbol factories, INamedTypeSymbol extensions, INamedTypeSymbol? charts, CancellationToken ct)
    {
        var sizeModifiers = vertical ? VerticalSizeModifiers : HorizontalSizeModifiers;
        var current = expr;
        while (current is InvocationExpressionSyntax invocation)
        {
            string name;
            switch (invocation.Expression)
            {
                case IdentifierNameSyntax id:
                    name = id.Identifier.ValueText;
                    break;
                case GenericNameSyntax generic:
                    name = generic.Identifier.ValueText;
                    break;
                case MemberAccessExpressionSyntax member:
                    name = member.Name.Identifier.ValueText;
                    break;
                default:
                    return null;
            }

            if (name == "FitParent")
                return IsFitParent(invocation, model, factories, charts, ct) ? invocation : null;

            // Only member-access calls can be fluent modifiers on the child. A bare call is some
            // other factory (a wrapper such as Border(...)) and is not a candidate.
            if (invocation.Expression is not MemberAccessExpressionSyntax access)
                return null;

            if (sizeModifiers.Contains(name))
                return null;

            // Look through Reactor's own element-preserving modifiers only. A user extension can wrap
            // the element (and size the wrapper), so any other call makes the child opaque.
            if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol { ReducedFrom: { } modifier } reduced
                || !SymbolEqualityComparer.Default.Equals(modifier.ContainingType, extensions))
                return null;

            // A callback (`.OnMount(fe => fe.Height = 300)`) or a style can size the wrapper too.
            if (name == "ApplyStyle" || reduced.Parameters.Any(p => p.Type.TypeKind == TypeKind.Delegate))
                return null;

            current = access.Expression;
        }

        return null;
    }

    /// <summary>
    /// True unless the stack's own chain provably keeps its orientation. A <c>with</c> that assigns
    /// <c>Orientation</c>, a <c>.Set</c> or other callback modifier (<c>.OnMount</c>), <c>.ApplyStyle</c>,
    /// and any call that isn't one of Reactor's <c>ElementExtensions</c> (a user helper) can change
    /// the stacking axis, so the factory name no longer says which axis is unbounded.
    /// </summary>
    private static bool MayOverrideOrientation(
        InvocationExpressionSyntax stack, SemanticModel model, INamedTypeSymbol extensions, CancellationToken ct)
    {
        SyntaxNode node = stack;
        while (true)
        {
            switch (node.Parent)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    node = parenthesized;
                    continue;
                case WithExpressionSyntax with when with.Expression == node:
                    if (with.Initializer.Expressions.OfType<AssignmentExpressionSyntax>()
                        .Any(a => a.Left is IdentifierNameSyntax { Identifier.ValueText: "Orientation" }))
                        return true;
                    node = with;
                    continue;
                case MemberAccessExpressionSyntax access when access.Expression == node
                    && access.Parent is InvocationExpressionSyntax call:
                    if (MayChangeStack(call, access.Name.Identifier.ValueText, model, extensions, ct))
                        return true;
                    node = call;
                    continue;
                // The stack passed to a call: a Reactor factory (Border(VStack(...))) leaves its
                // orientation alone; a static extension call is checked like the fluent form, whatever
                // the argument's position or name; any other method (a user helper) is opaque.
                case ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax consumer } }:
                    if (model.GetSymbolInfo(consumer, ct).Symbol is not IMethodSymbol target)
                        return true;
                    if (target.IsExtensionMethod && target.ReducedFrom is null)
                    {
                        if (MayChangeStack(consumer, target.Name, model, extensions, ct))
                            return true;
                        node = consumer;
                        continue;
                    }
                    return !IsReactorType(target.ContainingType);
                default:
                    return false;
            }
        }
    }

    private static bool IsReactorType(INamedTypeSymbol type)
    {
        for (var ns = type.ContainingNamespace; ns is { IsGlobalNamespace: false }; ns = ns.ContainingNamespace)
        {
            if (ns.Name == "Reactor" && ns.ContainingNamespace is { Name: "UI" } ui
                && ui.ContainingNamespace is { Name: "Microsoft", ContainingNamespace.IsGlobalNamespace: true })
                return true;
        }
        return false;
    }

    /// <summary>
    /// True when a modifier applied to the stack may change its orientation: <c>.Set</c>,
    /// <c>.ApplyStyle</c>, a callback modifier, or anything that isn't one of Reactor's
    /// <c>ElementExtensions</c>.
    /// </summary>
    private static bool MayChangeStack(
        InvocationExpressionSyntax call, string name, SemanticModel model, INamedTypeSymbol extensions, CancellationToken ct)
    {
        if (name is "Set" or "ApplyStyle"
            || model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol method)
            return true;
        var definition = method.ReducedFrom ?? method;
        return !SymbolEqualityComparer.Default.Equals(definition.ContainingType, extensions)
            || definition.Parameters.Any(p => p.Type.TypeKind == TypeKind.Delegate);
    }
    private static bool IsFitParent(
        InvocationExpressionSyntax call, SemanticModel model,
        INamedTypeSymbol factories, INamedTypeSymbol? charts, CancellationToken ct)
    {
        if (model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol method)
            return false;
        var definition = method.ReducedFrom ?? method;
        return definition.Name == "FitParent"
            && (SymbolEqualityComparer.Default.Equals(definition.ContainingType, factories)
                || (charts is not null && SymbolEqualityComparer.Default.Equals(definition.ContainingType, charts)));
    }
}
