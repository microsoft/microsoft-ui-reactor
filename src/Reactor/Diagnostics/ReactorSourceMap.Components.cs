using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.UI.Reactor.Core;
using Component = Microsoft.UI.Reactor.Core.Component;

namespace Microsoft.UI.Reactor.Diagnostics;

// What a generated interceptor uses in place of Factories.Component<T>(),
// Component<T, TProps>(props) and the key selector ListView<T>, LazyVStack<T>, … supply when
// T is IReactorKeyed, and to call an app's own constrained [ReactorSourceTransparent] helper.
// A plain comment: an XML one here would replace the public type's description in the
// reference docs.
//
// An interceptor calling those factories has to restate their constraint on T, and Hot Reload
// loses that constraint when it adds the interceptor to a running app: Roslyn writes it onto an
// unrelated type parameter (dotnet/roslyn#73448), so the call throws VerificationException.
// `new()` is a flag on the type parameter and survives. The intercepted call already satisfied
// the factory's own constraint, so the casts can't fail.
public static partial class ReactorSourceMap
{
    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. Same result as <c>Factories.Component&lt;T&gt;()</c>.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ComponentElement CreateComponent<T>() where T : new() =>
        new(typeof(T)) { _factory = static () => (Component)(object)new T()! };

    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. Same result as <c>Factories.Component&lt;T, TProps&gt;(props)</c>.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ComponentElement<TProps> CreateComponent<T, TProps>(TProps props) where T : new() =>
        new(typeof(T), props) { _factory = static () => (Component)(object)new T()! };

    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. The key selector the <c>where T : IReactorKeyed</c> factories use.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static Func<T, string> KeySelector<T>() => static item => ((IReactorKeyed)(object)item!).Key;

    // The rest is for a helper called with a type argument generated code can't name, such as a
    // private type. An unconstrained T can't call the helper in C#, so the interceptor looks it up
    // and calls a delegate. The lookup itself stays in the interceptor, where the trimmer and the
    // Native AOT compiler can see which method it finds.

    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. The delegate <c>AddForwarder</c> stored for a method, or null.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TDelegate? FindForwarder<TDelegate, TTypeArguments>(Type owner, string method) where TDelegate : Delegate =>
        Forwarders<TDelegate, TTypeArguments>.ByOwner.TryGetValue(owner, out var forwarders)
            && forwarders.TryGetValue(method, out var forwarder) ? forwarder : null;

    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. Stores the delegate that calls a method with one set of type arguments.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static TDelegate AddForwarder<TDelegate, TTypeArguments>(Type owner, string method, TDelegate forwarder) where TDelegate : Delegate =>
        Forwarders<TDelegate, TTypeArguments>.ByOwner.GetValue(owner, static _ => new()).GetOrAdd(method, forwarder);

    /// <summary>
    /// Infrastructure for generated source-map interceptors; not intended to be called
    /// directly. An array of a method's own type parameter, for looking that method up.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The element is a signature type, which only describes a parameter to GetMethod. No array of it is created.")]
    public static Type SignatureArray(Type element, int rank) =>
        rank == 1 ? element.MakeArrayType() : element.MakeArrayType(rank);

    // Weak on the owner, because the type arguments may all be the host's: Number<int> in a
    // collectible plug-in must not keep the plug-in from unloading.
    private static class Forwarders<TDelegate, TTypeArguments> where TDelegate : Delegate
    {
        internal static readonly ConditionalWeakTable<Type, ConcurrentDictionary<string, TDelegate>> ByOwner = new();
    }
}