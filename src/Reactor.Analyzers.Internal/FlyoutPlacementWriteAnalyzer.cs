using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Keeps native FlyoutBase.Placement writes and all PlacementProperty references inside
/// Microsoft.UI.Reactor.Core.FlyoutPlacement.Apply (issue #964).
/// </summary>
/// <remarks>
/// Symbol identity distinguishes native properties from immutable Element descriptions.
/// Rejecting DP references at their source also covers reads and aliases in any context,
/// without following local data flow. This detects bypasses, not missing Apply calls:
/// the positive routing guard and live per-branch fixtures remain necessary.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class FlyoutPlacementWriteAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_FLYOUT_001";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        "Route native flyout placement writes through FlyoutPlacement.Apply",
        "Write FlyoutBase.Placement and reference PlacementProperty only inside FlyoutPlacement.Apply",
        "Reactor.Internal",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Native placement writes and all PlacementProperty references belong inside FlyoutPlacement.Apply. Writing Auto directly can terminate the process when the flyout is shown.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var flyout = start.Compilation.GetTypeByMetadataName("Microsoft.UI.Xaml.Controls.Primitives.FlyoutBase");
            var placement = flyout?.GetMembers("Placement").OfType<IPropertySymbol>().SingleOrDefault();
            var dp = flyout?.GetMembers("PlacementProperty").SingleOrDefault();
            if (placement is null || dp is null) return;

            var apply = start.Compilation.Assembly.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.FlyoutPlacement")?
                .GetMembers("Apply").OfType<IMethodSymbol>().SingleOrDefault(m =>
                    m.IsStatic && m.Arity == 0 && m.ReturnsVoid && m.Parameters.Length == 2
                    && m.Parameters.All(p => p.RefKind == RefKind.None)
                    && Equal(m.Parameters[0].Type, flyout) && Equal(m.Parameters[1].Type, placement.Type));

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
                ISymbol referenced = c.Operation is IPropertyReferenceOperation property
                    ? property.Property : ((IFieldReferenceOperation)c.Operation).Field;
                if (Equal(referenced.OriginalDefinition, dp.OriginalDefinition) && !Allowed(c.Operation))
                    c.ReportDiagnostic(Diagnostic.Create(Rule, c.Operation.Syntax.GetLocation()));
            }, OperationKind.PropertyReference, OperationKind.FieldReference);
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
