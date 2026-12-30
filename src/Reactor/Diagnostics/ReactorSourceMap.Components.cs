using System.ComponentModel;
using Microsoft.UI.Reactor.Core;
using Component = Microsoft.UI.Reactor.Core.Component;

namespace Microsoft.UI.Reactor.Diagnostics;

// What a generated interceptor calls in place of Factories.Component<T>() and
// Component<T, TProps>(props). A plain comment: an XML one here would replace the public
// type's description in the reference docs.
//
// An interceptor calling those factories has to restate `where T : Component`, and Hot Reload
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
}