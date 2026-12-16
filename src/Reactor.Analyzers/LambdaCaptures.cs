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
    /// each with its first read. A local the lambda (or a function nested in it) also writes is left
    /// out: its value inside the lambda isn't simply the one it was captured with. Parameters of the
    /// enclosing method, fields and <c>this</c> are never included.
    /// </summary>
    public static List<(ILocalSymbol Local, IdentifierNameSyntax FirstRead)> ReadOuterLocals(
        SemanticModel model, AnonymousFunctionExpressionSyntax lambda, CancellationToken ct)
    {
        var reads = new List<(ILocalSymbol, IdentifierNameSyntax)>();
        var written = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        var seen = new HashSet<ILocalSymbol>(SymbolEqualityComparer.Default);
        foreach (var id in lambda.Body.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
        {
            if (model.GetSymbolInfo(id, ct).Symbol is not ILocalSymbol local
                || IsDeclaredWithin(local, lambda)
                || IsInsideNameof(id, model, ct))
                continue;
            if (ClassifyWrite(id) != WriteKind.None)
            {
                written.Add(local);
                continue;
            }
            if (seen.Add(local))
                reads.Add((local, id));
        }
        reads.RemoveAll(r => written.Contains(r.Item1));
        return reads;
    }

    /// <summary>
    /// Collects every expression <paramref name="local"/> is assigned in its scope: the declaration's
    /// initializer plus later simple or compound assignments. Returns <see langword="false"/> when the
    /// values can't all be seen: a local not declared by a plain declarator (a pattern, <c>out var</c>,
    /// <c>foreach</c>), one passed by <c>ref</c>/<c>out</c> or deconstructed into, or one assigned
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

        foreach (var id in declaration.Parent.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (id.Identifier.ValueText != local.Name
                || !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(id, ct).Symbol, local))
                continue;
            var kind = ClassifyWrite(id);
            if (kind == WriteKind.None)
                continue;
            if (kind == WriteKind.Opaque || IsInsideNestedFunction(id, declaration.Parent))
                return false;
            if (kind == WriteKind.Assignment)
                values.Add(((AssignmentExpressionSyntax)id.Parent!).Right);
        }
        return true;
    }

    private enum WriteKind { None, Assignment, Increment, Opaque }

    private static WriteKind ClassifyWrite(IdentifierNameSyntax id)
    {
        switch (id.Parent)
        {
            case AssignmentExpressionSyntax assignment when assignment.Left == id:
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

    private static bool IsDeclaredWithin(ILocalSymbol local, SyntaxNode node)
    {
        foreach (var reference in local.DeclaringSyntaxReferences)
        {
            if (reference.SyntaxTree == node.SyntaxTree && node.Span.Contains(reference.Span))
                return true;
        }
        return false;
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

    private static bool IsInsideNameof(SyntaxNode node, SemanticModel model, CancellationToken ct)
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
