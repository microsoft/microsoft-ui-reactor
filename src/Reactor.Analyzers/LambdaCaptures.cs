using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Shared closure helpers: which outer locals a lambda reads, and every value an outer local can
/// hold. Both answer conservatively, so an analyzer built on them stays quiet when it can't see
/// the whole story.
/// </summary>
internal static class LambdaCaptures
{
    /// <summary>
    /// The locals declared outside <paramref name="lambda"/> that its body reads, in source order,
    /// each with its first read, from Roslyn data flow. A local the lambda (or a function nested in
    /// it) also writes is left out: its value inside the lambda isn't simply the one it was captured
    /// with. Parameters of the enclosing method, fields, <c>this</c> and <c>nameof</c> operands are
    /// never included.
    /// </summary>
    public static List<(ILocalSymbol Local, IdentifierNameSyntax FirstRead)> ReadOuterLocals(
        SemanticModel model, AnonymousFunctionExpressionSyntax lambda, CancellationToken ct)
    {
        var reads = new List<(ILocalSymbol, IdentifierNameSyntax)>();
        var flow = model.AnalyzeDataFlow(lambda);
        if (flow is null || !flow.Succeeded)
            return reads;
        var candidates = new HashSet<ILocalSymbol>(flow.ReadInside.OfType<ILocalSymbol>(), SymbolEqualityComparer.Default);
        candidates.ExceptWith(flow.WrittenInside.OfType<ILocalSymbol>());
        candidates.ExceptWith(flow.VariablesDeclared.OfType<ILocalSymbol>());
        if (candidates.Count == 0)
            return reads;

        // Data flow gives the set; one syntax pass finds each local's first read for the location.
        // Lazy, so each read sees the removals made for earlier ones.
        var firstReads = lambda.Body.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Select(id => (id, local: model.GetSymbolInfo(id, ct).Symbol as ILocalSymbol))
            .Where(r => r.local is not null && candidates.Contains(r.local) && !IsInsideNameof(r.id, model, ct));
        foreach (var (id, local) in firstReads)
        {
            candidates.Remove(local!);
            reads.Add((local!, id));
        }
        return reads;
    }

    /// <summary>
    /// Collects every expression <paramref name="local"/> is assigned in its scope: the declaration's
    /// initializer plus later simple or compound assignments. Returns <see langword="false"/> when the
    /// values can't all be seen: a local not declared by a plain declarator (a pattern, <c>out var</c>,
    /// <c>foreach</c>), one passed by <c>ref</c>/<c>out</c>, deconstructed into or used as a
    /// <c>this ref</c> extension receiver, or one assigned
    /// inside a lambda or local function.
    /// </summary>
    public static bool TryGetAssignedValues(
        ILocalSymbol local, SemanticModel model, CancellationToken ct, out List<ExpressionSyntax> values)
    {
        values = new List<ExpressionSyntax>();
        if (local.DeclaringSyntaxReferences.Length != 1
            || local.DeclaringSyntaxReferences[0].GetSyntax(ct) is not VariableDeclaratorSyntax declarator
            || declarator.SyntaxTree != model.SyntaxTree
            || declarator.Parent?.Parent is not LocalDeclarationStatementSyntax declaration
            || declaration.Parent is null)
            return false;
        if (declarator.Initializer is { } initializer)
            values.Add(initializer.Value);

        // A switch-section local is scoped to the whole switch block and a top-level-statement local
        // to the whole file, so scan those instead of the declaring section or global statement.
        var scope = declaration.Parent switch
        {
            SwitchSectionSyntax section => section.Parent ?? section,
            GlobalStatementSyntax global => global.Parent ?? global,
            var parent => parent,
        };
        var references = scope.DescendantNodes().OfType<IdentifierNameSyntax>()
            .Where(id => id.Identifier.ValueText == local.Name
                && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(id, ct).Symbol, local));
        foreach (var id in references)
        {
            var kind = ClassifyWrite(id, out var assignment);
            if (kind == WriteKind.None && IsRefExtensionReceiver(id, model, ct))
                return false;
            if (kind == WriteKind.None)
                continue;
            if (kind == WriteKind.Opaque || IsInsideNestedFunction(id, scope))
                return false;
            if (kind == WriteKind.Assignment)
                values.Add(assignment!.Right);
        }
        return true;
    }

    private enum WriteKind { None, Assignment, Increment, Opaque }

    /// <summary>
    /// Whether <paramref name="id"/> is the receiver of a <c>this ref</c> extension method call, which
    /// can write it with no assignment syntax (<c>wide.Reset()</c>).
    /// </summary>
    private static bool IsRefExtensionReceiver(IdentifierNameSyntax id, SemanticModel model, CancellationToken ct)
    {
        ExpressionSyntax node = id;
        while (node.Parent is ParenthesizedExpressionSyntax parenthesized)
            node = parenthesized;
        return node.Parent is MemberAccessExpressionSyntax access
            && access.Expression == node
            && model.GetSymbolInfo(access, ct).Symbol is IMethodSymbol { ReducedFrom: { Parameters.Length: > 0 } extension }
            && extension.Parameters[0].RefKind == RefKind.Ref;
    }

    /// <summary>
    /// Whether <paramref name="id"/> is written where it appears: assigned (also through
    /// parentheses or <c>this.</c>), incremented, deconstructed into, or passed by <c>ref</c>/<c>out</c>.
    /// </summary>
    public static bool IsWrite(IdentifierNameSyntax id) => ClassifyWrite(id, out _) != WriteKind.None;

    private static WriteKind ClassifyWrite(IdentifierNameSyntax id, out AssignmentExpressionSyntax? assignmentTarget)
    {
        assignmentTarget = null;
        // `(x) = …` and `(x)++` write x too, as does `this.x = …`.
        ExpressionSyntax node = id.Parent is MemberAccessExpressionSyntax access && access.Name == id ? access : id;
        while (node.Parent is ParenthesizedExpressionSyntax parenthesized)
            node = parenthesized;
        switch (node.Parent)
        {
            case AssignmentExpressionSyntax assignment when assignment.Left == node:
                assignmentTarget = assignment;
                return WriteKind.Assignment;
            case PrefixUnaryExpressionSyntax prefix when prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression):
                return WriteKind.Increment;
            case PrefixUnaryExpressionSyntax address when address.IsKind(SyntaxKind.AddressOfExpression):
                return WriteKind.Opaque;
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression):
                return WriteKind.Increment;
            case RefExpressionSyntax:
                return WriteKind.Opaque;
            case ArgumentSyntax argument when !argument.RefKindKeyword.IsKind(SyntaxKind.None) && !argument.RefKindKeyword.IsKind(SyntaxKind.InKeyword):
                return WriteKind.Opaque;
            case ArgumentSyntax { Parent: TupleExpressionSyntax } argument when IsDeconstructionTarget(argument):
                return WriteKind.Opaque;
            default:
                return WriteKind.None;
        }
    }

    private static bool IsDeconstructionTarget(ArgumentSyntax argument)
    {
        SyntaxNode node = argument;
        while (node.Parent is TupleExpressionSyntax or ArgumentSyntax)
            node = node.Parent;
        return node.Parent is AssignmentExpressionSyntax assignment && assignment.Left == node;
    }

    private static bool IsInsideNestedFunction(SyntaxNode node, SyntaxNode scope)
    {
        for (var current = node.Parent; current is not null && current != scope; current = current.Parent)
        {
            if (current is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
                return true;
        }
        return false;
    }

    /// <summary>Whether <paramref name="node"/> sits inside a <c>nameof</c> operand, which is never evaluated.</summary>
    public static bool IsInsideNameof(SyntaxNode node, SemanticModel model, CancellationToken ct)
    {
        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (current is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } nameofCall
                && model.GetSymbolInfo(nameofCall, ct).Symbol is null)
                return true;
            if (current is StatementSyntax or AnonymousFunctionExpressionSyntax)
                return false;
        }
        return false;
    }
}
