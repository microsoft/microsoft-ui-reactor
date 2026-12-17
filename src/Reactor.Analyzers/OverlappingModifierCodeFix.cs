using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Code fix for <see cref="OverlappingModifierAnalyzer"/> (<c>REACTOR_MOD_004</c>): deletes the
/// replaced call, so <c>TextBlock("t").Width(100).Width(50)</c> becomes
/// <c>TextBlock("t").Width(50)</c>.
/// </summary>
/// <remarks>
/// The call's value never takes effect, so removing it changes nothing unless evaluating its
/// arguments does. The fix withholds itself when an argument isn't provably side-effect-free (the
/// purity check <see cref="DuplicateAtomicModifierCodeFix"/> uses, plus no user-defined conversion
/// or operator anywhere in it, including the conversion to the parameter type, no <c>dynamic</c>
/// value, no string concatenation that calls <c>ToString()</c> on a non-string, and no read of a
/// non-constant static field, which can run its type's static constructor), when the removed
/// text carries a comment, or when the statement has preprocessor directives. The diagnostic still
/// fires in those cases.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(OverlappingModifierCodeFix))]
[Shared]
public sealed class OverlappingModifierCodeFix : CodeFixProvider
{
    internal const string EquivalenceKey = OverlappingModifierAnalyzer.DiagnosticId + "_Remove";

    public override ImmutableArray<string> FixableDiagnosticIds =>
        ImmutableArray.Create(OverlappingModifierAnalyzer.DiagnosticId);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root is null || model is null)
            return;

        foreach (var diagnostic in context.Diagnostics)
        {
            var span = diagnostic.Location.SourceSpan;
            var invocation = root.FindNode(span, getInnermostNodeForTie: true).FirstAncestorOrSelf<InvocationExpressionSyntax>(
                n => n.Expression is MemberAccessExpressionSyntax access
                    && access.OperatorToken.SpanStart == span.Start
                    && n.Span.End == span.End);
            if (invocation is null || !CanRemove(invocation, model, context.CancellationToken))
                continue;

            var name = ((MemberAccessExpressionSyntax)invocation.Expression).Name.Identifier.ValueText;
            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Remove the overridden '.{name}(...)'",
                    ct => RemoveAsync(context.Document, invocation, ct),
                    EquivalenceKey),
                diagnostic);
        }
    }

    private static bool CanRemove(InvocationExpressionSyntax invocation, SemanticModel model, CancellationToken ct)
    {
        var access = (MemberAccessExpressionSyntax)invocation.Expression;
        // The receiver's trailing trivia is replaced by the call's, so a comment there would go too.
        var removed = access.Expression.GetTrailingTrivia()
            .Concat(access.OperatorToken.LeadingTrivia)
            .Concat(access.OperatorToken.TrailingTrivia)
            .Concat(access.Name.GetLeadingTrivia())
            .Concat(access.Name.GetTrailingTrivia())
            .Concat(invocation.ArgumentList.DescendantTrivia());
        if (removed.Any(PoolResetSetCodeFix.IsComment))
            return false;

        // An explicit type argument (`.Width<Element>(100)`) can widen the chain's static type, and
        // removing the call would change how later calls and the enclosing expression bind.
        var receiverType = model.GetTypeInfo(access.Expression, ct).Type;
        if (receiverType is null
            || !SymbolEqualityComparer.Default.Equals(receiverType, model.GetTypeInfo(invocation, ct).Type))
            return false;

        // Removing text inside #if/#endif can unbalance it, and which call wins depends on the build.
        var scope = invocation.Ancestors().FirstOrDefault(n =>
            n is StatementSyntax or ArrowExpressionClauseSyntax or EqualsValueClauseSyntax) ?? invocation;
        if (scope.ContainsDirectives)
            return false;

        if (!invocation.ArgumentList.Arguments.All(a =>
                DuplicateAtomicModifierCodeFix.IsSideEffectFreeExpression(a.Expression, model, ct)))
            return false;

        // The syntactic check doesn't see user code run by a conversion or an operator.
        if (model.GetOperation(invocation, ct) is not IInvocationOperation operation)
            return false;
        foreach (var argument in operation.Arguments.Where(a => a.Syntax is ArgumentSyntax))
        {
            if (argument.InConversion.IsUserDefined || RunsUserOperator(argument.Value))
                return false;
        }
        return true;
    }

    private static bool RunsUserOperator(IOperation operation) =>
        operation.DescendantsAndSelf().Any(o => o.Type?.TypeKind == TypeKind.Dynamic || o switch
        {
            IFieldReferenceOperation field => field.Field.IsStatic && !field.Field.IsConst,
            IConversionOperation conversion => conversion.Conversion.IsUserDefined
                || conversion.Operand.Type?.TypeKind == TypeKind.Dynamic,
            IBinaryOperation binary => binary.OperatorMethod is not null
                || (binary.Type?.SpecialType == SpecialType.System_String
                    && (binary.LeftOperand.Type?.SpecialType != SpecialType.System_String
                        || binary.RightOperand.Type?.SpecialType != SpecialType.System_String)),
            IUnaryOperation unary => unary.OperatorMethod is not null,
            _ => false,
        });

    private static async Task<Document> RemoveAsync(Document document, InvocationExpressionSyntax invocation, CancellationToken ct)
    {
        var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
        if (root is null)
            return document;

        // Keep the receiver with the trivia after the call, so a line break before the removed
        // `.Name(...)` isn't doubled; the next call keeps its own indent.
        var receiver = ((MemberAccessExpressionSyntax)invocation.Expression).Expression;
        var replacement = receiver.WithTrailingTrivia(invocation.GetTrailingTrivia());
        return document.WithSyntaxRoot(root.ReplaceNode(invocation, replacement));
    }
}
