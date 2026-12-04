using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Keeps writes to the native FlyoutBase.Placement dependency property inside
/// Microsoft.UI.Reactor.Core.FlyoutPlacement.Apply (issue #964).
/// </summary>
/// <remarks>
/// Symbol identity distinguishes native properties from immutable Element descriptions.
/// Scalar local DP aliases are followed through ordinary assignments, branches and loops.
/// Exception, switch/pattern, deconstruction and ref/out bodies skip alias inference;
/// tuple/heap storage, captured locals, parameters and helper returns are not tracked.
/// Direct native symbols remain guarded. This detects bypass writes, not missing Apply calls:
/// the positive routing guard and live per-branch fixtures remain necessary.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FlyoutPlacementWriteAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_FLYOUT_001";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Route native flyout placement writes through FlyoutPlacement.Apply",
        "Write FlyoutBase.Placement through FlyoutPlacement.Apply so Auto clears the dependency property",
        "Reactor.Internal",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Native flyout placement has one write entry point. Writing Auto directly can terminate the process when the flyout is shown.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var flyout = start.Compilation.GetTypeByMetadataName("Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase");
            var dependencyObject = start.Compilation.GetTypeByMetadataName("Microsoft.UI.Xaml.DependencyObject");
            var placement = flyout?.GetMembers("Placement").OfType<IPropertySymbol>().SingleOrDefault();
            var dp = flyout?.GetMembers("PlacementProperty").SingleOrDefault();
            if (placement is null || dp is null || dependencyObject is null) return;

            var apply = start.Compilation.Assembly.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.FlyoutPlacement")?
                .GetMembers("Apply").OfType<IMethodSymbol>().SingleOrDefault(m =>
                    m.IsStatic && m.Arity == 0 && m.ReturnsVoid && m.Parameters.Length == 2
                    && m.Parameters.All(p => p.RefKind == RefKind.None)
                    && Equal(m.Parameters[0].Type, flyout) && Equal(m.Parameters[1].Type, placement.Type));
            var writers = dependencyObject.GetMembers().OfType<IMethodSymbol>()
                .Where(m => !m.IsStatic && (m.Name == "SetValue" && m.Parameters.Length == 2
                    || m.Name == "ClearValue" && m.Parameters.Length == 1))
                .ToImmutableArray();

            bool Allowed(IOperation operation) => apply is not null && Equal(
                operation.SemanticModel?.GetEnclosingSymbol(operation.Syntax.SpanStart, start.CancellationToken), apply);

            start.RegisterOperationAction(c =>
            {
                var target = c.Operation is IAssignmentOperation assignment ? assignment.Target
                    : ((IIncrementOrDecrementOperation)c.Operation).Target;
                foreach (var property in WriteTargets(target)
                    .Where(p => Equal(p.Property.OriginalDefinition, placement.OriginalDefinition)))
                {
                    if (Allowed(c.Operation)) return;
                    c.ReportDiagnostic(Diagnostic.Create(Rule, property.Syntax.GetLocation()));
                }
            }, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment, OperationKind.CoalesceAssignment,
                OperationKind.DeconstructionAssignment, OperationKind.Increment, OperationKind.Decrement);

            start.RegisterOperationAction(c =>
            {
                var call = (IInvocationOperation)c.Operation;
                if (!writers.Any(m => Equal(m, call.TargetMethod.OriginalDefinition)) || Allowed(call)) return;
                var value = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                if (value is null) return;
                if (FlyoutPlacementAliasFlow.IsDirectPlacement(value, dp) || FlyoutPlacementAliasFlow.ReachesPlacement(call, dp, c.CancellationToken))
                    c.ReportDiagnostic(Diagnostic.Create(Rule, call.Syntax.GetLocation()));
            }, OperationKind.Invocation);
        });
    }

    private static bool Equal(ISymbol? left, ISymbol? right) => SymbolEqualityComparer.Default.Equals(left, right);

    private static IEnumerable<IPropertyReferenceOperation> WriteTargets(IOperation target)
    {
        if (target is IPropertyReferenceOperation property) yield return property;
        else if (target is ITupleOperation tuple)
            foreach (var item in tuple.Elements.SelectMany(WriteTargets)) yield return item;
    }

}
