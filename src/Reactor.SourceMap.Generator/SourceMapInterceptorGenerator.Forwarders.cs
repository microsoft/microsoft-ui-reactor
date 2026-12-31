using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Microsoft.UI.Reactor.SourceMap.Generator;

// Issue #2014. The last resort of EmittableForm: an interceptor that can neither restate the
// target's type constraint (Hot Reload loses it, dotnet/roslyn#73448) nor write the call's type
// arguments out (a private type, say). C# won't let an unconstrained T call the target, so the
// interceptor looks it up by reflection and calls it through a delegate.
//
// The lookup is written out in the interceptor, not hidden in a runtime helper, because the
// trimmer and the Native AOT compiler only follow typeof(X).GetMethod("Y").MakeGenericMethod(
// typeof(T)) when it is all in one method. It uses no generated type or field, because Hot
// Reload can't delete those, and undoing the edit would restart the app.
public sealed partial class SourceMapInterceptorGenerator
{
    /// <summary>The number of parameters <c>Func</c> has overloads for, and type arguments <c>Action</c> has.</summary>
    private const int MaxDelegateArity = 16;

    /// <summary>For <c>typeof</c>, which allows neither a nullable reference type nor a tuple with an open element.</summary>
    private static readonly SymbolDisplayFormat s_typeofFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.ExpandValueTuple);

    /// <summary>False when the app references a Reactor from before the cache was added.</summary>
    private static bool HasForwarderCache(Compilation compilation)
        => compilation.GetTypeByMetadataName(ReactorSourceMapMetadataName)?.GetMembers("FindForwarder").IsEmpty == false;

    /// <summary>
    /// The trimmer goes by name alone, so it checks the interceptor's type parameters against
    /// every overload. What the right one needs is on them already (see
    /// <see cref="LookupTypeParameter"/>), which leaves only what the others need to warn about.
    /// </summary>
    private static void AppendLookupSuppressions(StringBuilder sb)
    {
        foreach (var id in new[] { "IL2060", "IL2091" })
            sb.AppendLine($"        [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(\"Trimming\", \"{id}\", Justification = \"Reported for overloads the lookup does not select.\")]");
    }

    /// <summary>
    /// Whether an interceptor can declare <paramref name="method"/>'s signature without its type
    /// constraints and reach it through a delegate.
    /// </summary>
    private static bool CanForwardByLookup(IMethodSymbol method)
        => method.Parameters.Length <= MaxDelegateArity
            && method.Arity <= MaxDelegateArity
            && !method.Parameters.Any(static p => NeedsConstraint(p.Type))
            && !NeedsConstraint(method.ReturnType)
            && !AnyOverloadHasTrimAnnotations(method);

    /// <summary>
    /// Whether finding <paramref name="method"/> by name would give the trimmer something to warn
    /// about that calling it doesn't: an overload marked <c>[RequiresUnreferencedCode]</c>, or
    /// one with <c>[DynamicallyAccessedMembers]</c>.
    /// </summary>
    private static bool AnyOverloadHasTrimAnnotations(IMethodSymbol method)
    {
        for (var type = method.ContainingType; type is not null; type = type.BaseType)
        {
            if (type.GetMembers(method.Name).OfType<IMethodSymbol>().Any(static m => m.GetAttributes()
                .Concat(m.GetReturnTypeAttributes())
                .Concat(m.Parameters.SelectMany(static p => p.GetAttributes()))
                .Concat(m.TypeParameters.SelectMany(static t => t.GetAttributes()))
                .Any(IsTrimAnnotation)))
            {
                return true;
            }
        }
        return false;

        static bool IsTrimAnnotation(AttributeData attribute) => attribute.AttributeClass?.ToDisplayString() is
            "System.Diagnostics.CodeAnalysis.RequiresUnreferencedCodeAttribute"
            or "System.Diagnostics.CodeAnalysis.RequiresDynamicCodeAttribute"
            or "System.Diagnostics.CodeAnalysis.RequiresAssemblyFilesAttribute"
            or "System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembersAttribute";
    }

    /// <summary>
    /// A type parameter of an interceptor that drops <paramref name="parameter"/>'s constraint. A
    /// <c>struct</c> constraint also makes the trimmer keep the constructor <c>new T()</c> runs,
    /// so that part is said another way.
    /// </summary>
    private static string LookupTypeParameter(ITypeParameterSymbol parameter)
        => parameter.HasValueTypeConstraint
            ? "[global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(global::System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] " + parameter.Name
            : parameter.Name;

    /// <summary>
    /// Whether <paramref name="type"/> is only valid because of a constraint the interceptor
    /// drops: <c>Grid&lt;T&gt;</c> where <c>Grid</c> has the constraint too, or <c>T?</c> for a
    /// struct. Errs towards true, which costs the element its location but never the build.
    /// </summary>
    private static bool NeedsConstraint(ITypeSymbol type)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return NeedsConstraint(array.ElementType);
            case IPointerTypeSymbol or IFunctionPointerTypeSymbol:
                return true; // Not a constraint, but no Func can take one.
            case INamedTypeSymbol named:
                return TypeArgumentsOf(named).Any(static a =>
                    NeedsConstraint(a.Argument)
                    || (ContainsTypeParameter(a.Argument)
                        && (HasTypeConstraint(a.Parameter)
                            || (a.Argument is ITypeParameterSymbol t
                                && ((a.Parameter.HasReferenceTypeConstraint && !t.HasReferenceTypeConstraint)
                                    || (a.Parameter.HasConstructorConstraint && !t.HasConstructorConstraint))))));
            default:
                return false;
        }
    }

    /// <summary>Every type argument of <paramref name="type"/>, those of the types it is nested in first.</summary>
    private static IEnumerable<(ITypeSymbol Argument, ITypeParameterSymbol Parameter)> TypeArgumentsOf(INamedTypeSymbol type)
    {
        type = type.TupleUnderlyingType ?? type;
        var own = type.TypeArguments.Zip(type.TypeParameters, static (a, p) => (a, p));
        return type.ContainingType is { } outer ? TypeArgumentsOf(outer).Concat(own) : own;
    }

    /// <summary>
    /// The expression an interceptor calls to reach <paramref name="method"/>, an open generic
    /// definition, without satisfying its type constraints. <c>ReactorSourceMap</c> keeps the
    /// delegate, so the lookup happens once for each method and set of type arguments.
    /// </summary>
    private static string ForwarderExpression(
        IMethodSymbol method, string owner, IEnumerable<string> parameterTypes, string returnType)
    {
        const string SourceMap = "global::" + ReactorSourceMapMetadataName;
        const string Flags = "global::System.Reflection.BindingFlags.";

        var types = string.Join(", ", method.TypeParameters.Select(static t => t.Name));
        var typeofs = string.Join(", ", method.TypeParameters.Select(static t => $"typeof({t.Name})"));
        var signature = $"global::System.Func<{string.Join(", ", parameterTypes.Concat(new[] { returnType }))}>";
        // The delegate type alone doesn't identify the call: it needn't mention every type
        // parameter, and two overloads can come out the same once T is known.
        var cached = $"<{signature}, global::System.Action<{types}>>";
        var key = $"typeof({owner}), {Literal(method.GetDocumentationCommentId() ?? method.ToDisplayString())}";
        var lookup = string.Join(", ", method.Parameters.Select(static p => LookupType(p.Type)));

        return $"({SourceMap}.FindForwarder{cached}({key})"
            + $" ?? {SourceMap}.AddForwarder{cached}({key}, typeof({owner})"
            + $".GetMethod({Literal(method.Name)}, {method.Arity}, {Flags}Static | {Flags}Public | {Flags}NonPublic, new global::System.Type[] {{ {lookup} }})!"
            + $".MakeGenericMethod({typeofs}).CreateDelegate<{signature}>()))";
    }

    /// <summary>The <c>System.Type</c> that selects an overload by a parameter of type <paramref name="type"/>.</summary>
    private static string LookupType(ITypeSymbol type)
    {
        switch (type)
        {
            case ITypeParameterSymbol parameter:
                return $"global::System.Type.MakeGenericMethodParameter({parameter.Ordinal})";
            case IDynamicTypeSymbol:
                return "typeof(object)";
            case IArrayTypeSymbol array when ContainsTypeParameter(array):
                return $"global::{ReactorSourceMapMetadataName}.SignatureArray({LookupType(array.ElementType)}, {array.Rank})";
            case INamedTypeSymbol named when ContainsTypeParameter(named):
                var definition = (named.TupleUnderlyingType ?? named).ConstructUnboundGenericType();
                return $"global::System.Type.MakeGenericSignatureType(typeof({definition.ToDisplayString(s_typeofFormat)}), "
                    + string.Join(", ", TypeArgumentsOf(named).Select(static a => LookupType(a.Argument))) + ")";
            default:
                return $"typeof({type.ToDisplayString(s_typeofFormat)})";
        }
    }
}
