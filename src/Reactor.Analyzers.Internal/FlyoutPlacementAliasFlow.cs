using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.FlowAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>Finite scalar-local DP origins for the internal flyout write guard.</summary>
/// <remarks>
/// Tracks declarations, copies and overwrites through ordinary branches and loops.
/// Bodies with exception regions, switch/pattern, deconstruction or ref/out operations
/// are outside alias inference. Tuple values, heap storage, captured locals and calls'
/// return values are not tracked. Direct symbol-based writes remain guarded everywhere.
/// </remarks>
internal static class FlyoutPlacementAliasFlow
{
    internal static bool IsDirectPlacement(IOperation value, ISymbol dp) => Read(value, dp, new State());

    internal static bool ReachesPlacement(IInvocationOperation call, ISymbol dp, CancellationToken cancellationToken)
    {
        IOperation root = call;
        while (root.Parent is { } parent) root = parent;
        if (!root.DescendantsAndSelf().Any(o => IsSource(o, dp))) return false;
        var graph = root switch
        {
            IMethodBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
            IConstructorBodyOperation body => ControlFlowGraph.Create(body, cancellationToken),
            IBlockOperation body => ControlFlowGraph.Create(body, cancellationToken),
            IFieldInitializerOperation body => ControlFlowGraph.Create(body, cancellationToken),
            IPropertyInitializerOperation body => ControlFlowGraph.Create(body, cancellationToken),
            _ => null
        };
        if (graph is null) return false;
        graph = ContainingGraph(graph, call, cancellationToken);
        if (HasExceptionRegions(graph.Root) || Operations(graph).Any(OutsideScope)) return false;

        var owner = call.SemanticModel?.GetEnclosingSymbol(call.Syntax.SpanStart, cancellationToken);
        var captured = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (var nested in graph.OriginalOperation.Descendants().Where(o => o is IAnonymousFunctionOperation or ILocalFunctionOperation))
        {
            var symbol = nested is IAnonymousFunctionOperation lambda ? lambda.Symbol : ((ILocalFunctionOperation)nested).Symbol;
            foreach (var reference in nested.Descendants().OfType<ILocalReferenceOperation>())
                if (!Equal(reference.Local.ContainingSymbol, symbol)) captured.Add(reference.Local);
        }
        var locations = Operations(graph).OfType<IFlowCaptureOperation>().GroupBy(c => c.Id)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single().Value);
        var inputs = new Dictionary<int, State>();
        var pending = new Queue<int>();
        Enqueue(0, new State());
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var block = graph.Blocks[pending.Dequeue()];
            if (!block.IsReachable) continue;
            var state = inputs[block.Ordinal].Copy();
            var walker = new Walker(dp, state, call, owner, captured, locations);
            foreach (var operation in block.Operations) walker.Visit(operation);
            walker.Visit(block.BranchValue);
            if (walker.Found) return true;
            if (block.ConditionKind != ControlFlowConditionKind.None
                && block.BranchValue?.ConstantValue is { HasValue: true, Value: bool condition })
                Follow(condition == (block.ConditionKind == ControlFlowConditionKind.WhenTrue)
                    ? block.ConditionalSuccessor : block.FallThroughSuccessor);
            else
            {
                Follow(block.FallThroughSuccessor);
                Follow(block.ConditionalSuccessor);
            }
            void Follow(ControlFlowBranch? branch)
            {
                if (branch?.Destination is { } next) Enqueue(next.Ordinal, state);
            }
        }
        return false;

        void Enqueue(int block, State state)
        {
            if (inputs.TryGetValue(block, out var existing))
            {
                if (!existing.Merge(state)) return;
            }
            else inputs.Add(block, state.Copy());
            pending.Enqueue(block);
        }
        bool OutsideScope(IOperation operation) => operation is IIsPatternOperation or IDeconstructionAssignmentOperation
            or ILocalReferenceOperation { Local.RefKind: not RefKind.None }
            or IArgumentOperation { Parameter.RefKind: RefKind.Ref or RefKind.Out }
            || operation.Syntax.AncestorsAndSelf().TakeWhile(n => graph.OriginalOperation.Syntax.Span.Contains(n.Span))
                .Any(n => n is SwitchExpressionSyntax or SwitchStatementSyntax);
    }

    private static bool Equal(ISymbol? left, ISymbol? right) => SymbolEqualityComparer.Default.Equals(left, right);
    private static bool IsSource(IOperation value, ISymbol dp) =>
        value is IPropertyReferenceOperation property && Equal(property.Property.OriginalDefinition, dp)
        || value is IFieldReferenceOperation field && Equal(field.Field.OriginalDefinition, dp);

    private static IEnumerable<IOperation> Operations(ControlFlowGraph graph) => graph.Blocks
        .SelectMany(b => b.BranchValue is { } branch ? b.Operations.Add(branch) : b.Operations)
        .SelectMany(o => o.DescendantsAndSelf());

    private static bool HasExceptionRegions(ControlFlowRegion region) =>
        region.Kind is ControlFlowRegionKind.Try or ControlFlowRegionKind.Catch or ControlFlowRegionKind.Filter or ControlFlowRegionKind.Finally
        || region.NestedRegions.Any(HasExceptionRegions);

    private static ControlFlowGraph ContainingGraph(ControlFlowGraph graph, IInvocationOperation call, CancellationToken cancellationToken)
    {
        foreach (var local in graph.LocalFunctions.Where(f => f.DeclaringSyntaxReferences.Any(r => r.Span.Contains(call.Syntax.Span))))
            return ContainingGraph(graph.GetLocalFunctionControlFlowGraph(local, cancellationToken), call, cancellationToken);
        foreach (var lambda in Operations(graph).OfType<IFlowAnonymousFunctionOperation>().Where(f => f.Syntax.Span.Contains(call.Syntax.Span)))
            return ContainingGraph(graph.GetAnonymousFunctionControlFlowGraph(lambda, cancellationToken), call, cancellationToken);
        return graph;
    }

    private sealed class State
    {
        internal readonly HashSet<ILocalSymbol> Locals = new(SymbolEqualityComparer.Default);
        internal readonly HashSet<CaptureId> Captures = new();
        internal State Copy() { var copy = new State(); copy.Merge(this); return copy; }
        internal bool Merge(State other)
        {
            int count = Locals.Count + Captures.Count;
            Locals.UnionWith(other.Locals);
            Captures.UnionWith(other.Captures);
            return count != Locals.Count + Captures.Count;
        }
    }

    private static bool Read(IOperation value, ISymbol dp, State state, Dictionary<IOperation, bool>? evaluated = null)
    {
        if (evaluated is not null && evaluated.TryGetValue(value, out var snapshot)) return snapshot;
        if (IsSource(value, dp)) return true;
        if (value.Type is INamedTypeSymbol { IsTupleType: true }) return false;
        return value switch
        {
            IConversionOperation conversion when conversion.OperatorMethod is null => Read(conversion.Operand, dp, state, evaluated),
            IParenthesizedOperation parentheses => Read(parentheses.Operand, dp, state, evaluated),
            ILocalReferenceOperation local => state.Locals.Contains(local.Local),
            IFlowCaptureReferenceOperation capture => state.Captures.Contains(capture.Id),
            IConditionalOperation { Condition.ConstantValue: { HasValue: true, Value: bool condition } } conditional =>
                (condition ? conditional.WhenTrue : conditional.WhenFalse) is { } selected && Read(selected, dp, state, evaluated),
            IConditionalOperation conditional => Read(conditional.WhenTrue, dp, state, evaluated)
                || conditional.WhenFalse is { } other && Read(other, dp, state, evaluated),
            ICoalesceOperation coalesce => Read(coalesce.Value, dp, state, evaluated) || Read(coalesce.WhenNull, dp, state, evaluated),
            ISimpleAssignmentOperation assignment => Read(assignment.Value, dp, state, evaluated),
            _ => false
        };
    }

    private sealed class Walker(ISymbol dp, State state, IInvocationOperation target, ISymbol? owner,
        HashSet<ILocalSymbol> captured, Dictionary<CaptureId, IOperation> locations) : OperationWalker
    {
        internal bool Found { get; private set; }
        private readonly Dictionary<IOperation, bool> _evaluated = new();
        private bool ReadValue(IOperation value) => Read(value, dp, state, _evaluated);
        public override void Visit(IOperation? operation)
        {
            base.Visit(operation);
            if (operation is not null) _evaluated[operation] = ReadValue(operation);
        }
        public override void VisitSimpleAssignment(ISimpleAssignmentOperation operation)
        {
            base.VisitSimpleAssignment(operation);
            var location = operation.Target;
            for (int remaining = locations.Count; remaining > 0 && location is IFlowCaptureReferenceOperation capture
                && locations.TryGetValue(capture.Id, out var source); remaining--) location = source;
            if (location is not ILocalReferenceOperation local) return;
            if (local.Local.RefKind == RefKind.None && Equal(local.Local.ContainingSymbol, owner)
                && !captured.Contains(local.Local) && ReadValue(operation.Value)) state.Locals.Add(local.Local);
            else state.Locals.Remove(local.Local);
        }
        public override void VisitFlowCapture(IFlowCaptureOperation operation)
        {
            base.VisitFlowCapture(operation);
            if (ReadValue(operation.Value)) state.Captures.Add(operation.Id);
            else state.Captures.Remove(operation.Id);
        }
        public override void VisitInvocation(IInvocationOperation operation)
        {
            base.VisitInvocation(operation);
            if (operation.Syntax.SyntaxTree == target.Syntax.SyntaxTree && operation.Syntax.Span == target.Syntax.Span)
                Found |= ReadValue(operation.Arguments.First(a => a.Parameter?.Ordinal == 0).Value);
        }
        public override void VisitAnonymousFunction(IAnonymousFunctionOperation operation) { }
        public override void VisitLocalFunction(ILocalFunctionOperation operation) { }
    }
}