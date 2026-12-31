using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.SourceMap.Generator;

/// <summary>
/// Spec 010 Route B — stamps <c>Element.CallSite</c> onto every Reactor DSL call
/// site using C# interceptors (stable in C# 14 / .NET 10). (The spec proposes
/// <c>Element.Source</c>; that name does not compile, because several element
/// records already declare an incompatible positional <c>Source</c> member.)
///
/// <para>The generator runs in the <em>consumer's</em> compilation and, for each
/// <c>Microsoft.UI.Reactor.Factories.*</c> invocation that returns an
/// <c>Element</c>, emits a same-signature interceptor that calls the original
/// factory and then stamps the call site's file, line and column. No factory signature
/// changes and no call site is edited — which is the whole point of this route,
/// and the only way to cover the 39 <c>params Element?[] children</c> factories
/// (C# forbids a trailing optional parameter after <c>params</c>, so
/// <c>[CallerLineNumber]</c> structurally cannot reach them).</para>
///
/// <para><b>Opt-in.</b> Emitting an interceptor into a project that has not
/// listed the interceptor namespace in <c>&lt;InterceptorsNamespaces&gt;</c> is a
/// hard <c>CS9137</c> build error, not a silent no-op. The generator therefore
/// emits nothing unless the consumer set <c>ReactorSourceMap=true</c>, which is
/// the same condition under which <c>Microsoft.UI.Reactor.targets</c> appends
/// the namespace. The two must stay welded together.</para>
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed partial class SourceMapInterceptorGenerator : IIncrementalGenerator
{
    internal const string InterceptorNamespace = SourceMapPositions.InterceptorNamespace;
    private const string FactoriesMetadataName = "Microsoft.UI.Reactor.Factories";
    private const string ElementMetadataName = "Microsoft.UI.Reactor.Core.Element";
    private const string ReactorSourceMapMetadataName = "Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap";
    private const string ReactorKeyedMetadataName = "Microsoft.UI.Reactor.Core.IReactorKeyed";
    private const string EmptyElementMetadataName = "Microsoft.UI.Reactor.Core.EmptyElement";
    private const string MenuFlyoutItemBaseMetadataName = "Microsoft.UI.Reactor.Core.MenuFlyoutItemBase";
    private const string AppBarItemBaseMetadataName = "Microsoft.UI.Reactor.Core.AppBarItemBase";

    /// <summary>
    /// The opt-in marker for helper-method attribution (mechanism 1). Matched by
    /// display string rather than <c>GetTypeByMetadataName</c> so a consumer that
    /// somehow sees two copies of the type still gets consistent treatment.
    /// </summary>
    internal const string TransparentAttributeMetadataName =
        ReactorSourceTransparency.TransparentAttributeMetadataName;

    /// <summary>
    /// Reported when <c>[ReactorSourceTransparent]</c> is applied to a method the
    /// generator cannot emit a forwarding interceptor for.
    ///
    /// <para>The alternative — doing nothing — would make the attribute a silent
    /// no-op on exactly the shape people reach for first (a <c>private static</c>
    /// helper inside a component), with no signal that the intended attribution
    /// never happened.</para>
    /// </summary>
    internal static readonly DiagnosticDescriptor UnusableTransparentAnnotation = new(
        "REACTOR_SOURCEMAP_001",
        "[ReactorSourceTransparent] cannot be honoured on this method",
        "'{0}' is marked [ReactorSourceTransparent], but source attribution cannot be deferred to its "
        + "callers because {1}. Elements it returns keep reporting its own line.",
        "Reactor.SourceMap",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description:
        "The source-map generator honours [ReactorSourceTransparent] by emitting an interceptor that "
        + "forwards to the annotated method and stamps the caller's line. That is only possible for a "
        + "static, Element-returning, ordinary method that generated code in the same compilation can "
        + "name - so public or internal, not private, not a local function, and not nested in a "
        + "file-local or generic type. When the annotation cannot be honoured the generator leaves the "
        + "method's own call sites stamped as usual, so attribution is never worse than it would be "
        + "without the attribute.");

    /// <summary>
    /// DSL factories that return an element the CALLER supplied rather than one they
    /// built: <c>When</c>/<c>If</c> return <c>then()</c>, <c>Expr</c> returns
    /// <c>render()</c>. See the rationale at the use site in <c>TryDescribe</c>.
    ///
    /// <para><c>internal</c> so PassThroughFactoryDriftTests compares the DISCOVERED
    /// pass-through set against this one directly. A hand-copied list in the test would
    /// only guard the DSL surface, and would stay green if this set were edited.</para>
    /// </summary>
    internal static readonly ImmutableHashSet<string> PassThroughFactories =
        ImmutableHashSet.Create(StringComparer.Ordinal, "When", "If", "Expr");

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // ── Opt-in gate ───────────────────────────────────────────────────
        var enabled = context.AnalyzerConfigOptionsProvider.Select(static (p, _) =>
            p.GlobalOptions.TryGetValue("build_property.ReactorSourceMap", out var v)
            && v.Equals("true", StringComparison.OrdinalIgnoreCase));

        // Whether the BCL already declares InterceptsLocationAttribute. As of
        // .NET 10 it does NOT (verified: CS0234), so the polyfill below is the
        // live path — but probe rather than assume, so a future BCL that adds it
        // does not produce a duplicate-definition break.
        var needsPolyfill = context.CompilationProvider.Select(static (c, _) =>
            c.GetTypeByMetadataName("System.Runtime.CompilerServices.InterceptsLocationAttribute") is null);

        // PathMap, so the emitted literal matches what [CallerFilePath] would
        // produce under DeterministicSourcePaths (Directory.Build.props:117-119
        // turns that on when CI=true). The compiler rewrites CallerFilePath, but
        // it does NOT rewrite a string literal a generator emitted — we have to
        // apply the map ourselves or Route B leaks local disk paths into CI
        // binaries that Route A would have normalized.
        var pathMap = context.CompilationProvider.Select(static (c, _) =>
            (c.Options.SourceReferenceResolver as SourceFileResolver)?.PathMap
            ?? ImmutableArray<KeyValuePair<string, string>>.Empty);

        var callSites = context.SyntaxProvider.CreateSyntaxProvider(
                predicate: static (node, _) => node is InvocationExpressionSyntax,
                transform: static (ctx, ct) => TryDescribe(ctx, ct))
            .Where(static x => x is not null)
            .Collect();

        // Spec 010 — mechanism 1's failure mode. `[ReactorSourceTransparent]` is opt-in,
        // so the only feedback a consumer gets is whether attribution moved; on an
        // annotation the generator cannot honour, nothing moves and nothing says why.
        // This pass reports that case instead. It reads the ANNOTATED DECLARATIONS
        // rather than the call sites, so a method that is annotated but never called
        // still warns.
        var annotationProblems = context.SyntaxProvider.ForAttributeWithMetadataName(
                TransparentAttributeMetadataName,
                predicate: static (_, _) => true,
                transform: static (ctx, ct) => DescribeAnnotationProblem(ctx, ct))
            .Where(static x => x is not null)
            .Collect();

        var input = callSites.Combine(enabled).Combine(needsPolyfill).Combine(pathMap);

        context.RegisterSourceOutput(input, static (spc, tuple) =>
        {
            var (((sites, isEnabled), polyfill), map) = tuple;
            // Wrapper-factory sites carry no signature: another generator intercepts them.
            if (!isEnabled || !sites.Any(static s => s?.Signature is not null)) return;
            spc.AddSource("ReactorSourceMap.Interceptors.g.cs", Emit(sites!, polyfill, map));
        });

        // Root mount sites: ReactorApp.Run / ReactorApp.OpenWindow / ReactorWindow.Mount /
        // ReactorHost.Mount / ReactorHostControl.Mount. A root is not an element, so there
        // is nothing to stamp; the interceptor instead brackets the call with a scope that
        // the intercepted method claims as its first statement and hands down to the host
        // it mounts (see ReactorSourceMap.RootMount.cs). A separate pass with a
        // syntactic NAME pre-filter, so the overwhelming majority of invocations never
        // reach the semantic model a second time.
        var rootMountSites = context.SyntaxProvider.CreateSyntaxProvider(
                predicate: static (node, _) => IsRootMountCandidate(node),
                transform: static (ctx, ct) => TryDescribeRootMount(ctx, ct))
            .Where(static x => x is not null)
            .Collect();

        // Declared names and hook names: a module initializer, separate from the
        // interceptors so a compilation with hooks but no factory calls still gets one.
        // Root mount sites take part in the per-file fingerprints (a hook-free root too).
        InitializeStaticInfo(context, enabled, pathMap, callSites, rootMountSites);

        // Gated on the same opt-in as the interceptors: in a compilation where the
        // generator emits nothing, the attribute is inert by design and a warning about
        // it would be noise.
        context.RegisterSourceOutput(annotationProblems.Combine(enabled), static (spc, tuple) =>
        {
            var (problems, isEnabled) = tuple;
            if (!isEnabled) return;
            foreach (var problem in problems)
            {
                spc.ReportDiagnostic(problem!.ToDiagnostic());
            }
        });


        context.RegisterSourceOutput(rootMountSites.Combine(enabled).Combine(needsPolyfill).Combine(pathMap), static (spc, tuple) =>
        {
            var (((sites, isEnabled), polyfill), map) = tuple;
            if (!isEnabled || sites.IsDefaultOrEmpty) return;
            spc.AddSource("ReactorSourceMap.RootMounts.g.cs", EmitRootMounts(sites!, polyfill, map));
        });
    }

    // ── Root mount sites ──────────────────────────────────────────────────

    private const string ReactorAppMetadataName = "Microsoft.UI.Reactor.ReactorApp";
    private const string ReactorHostMetadataName = "Microsoft.UI.Reactor.Hosting.ReactorHost";
    private const string ReactorHostControlMetadataName = "Microsoft.UI.Reactor.Hosting.ReactorHostControl";
    private const string ReactorWindowMetadataName = "Microsoft.UI.Reactor.ReactorWindow";
    private const string ReactorAppContextMetadataName = "Microsoft.UI.Reactor.ReactorAppContext";

    private static bool IsRootMountCandidate(SyntaxNode node)
    {
        if (node is not InvocationExpressionSyntax invocation) return false;
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
            // `host?.Mount(root)`: inside a conditional access the invoked expression is a
            // member binding, not a member access. Interceptors can intercept it; the
            // interceptor then only runs when the receiver is non-null.
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            GenericNameSyntax generic => generic.Identifier.ValueText,
            _ => null,
        };
        return name is "Run" or "OpenWindow" or "Mount";
    }

    private static RootMountSite? TryDescribeRootMount(GeneratorSyntaxContext ctx, System.Threading.CancellationToken ct)
    {
        var invocation = (InvocationExpressionSyntax)ctx.Node;
        if (ctx.SemanticModel.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method) return null;
        if (method.MethodKind != MethodKind.Ordinary) return null;

        // Same open-definition rule as TryDescribe: the interceptor restates the
        // declared signature, never the caller's substituted type arguments (except where
        // EmittableForm closes a constrained one).
        var bound = method;
        method = method.OriginalDefinition;

        var owner = method.ContainingType?.ToDisplayString();
        bool isRoot = method.DeclaredAccessibility == Accessibility.Public && owner switch
        {
            ReactorAppMetadataName => method.IsStatic && method.Name is "Run" or "OpenWindow",
            ReactorHostMetadataName or ReactorHostControlMetadataName or ReactorWindowMetadataName => !method.IsStatic && method.Name == "Mount",
            _ => false,
        };
        if (!isRoot) return null;

        // Run(Action<ReactorAppContext>) mounts no root of its own; its startup callback
        // opens windows, each through its own (intercepted) OpenWindow. Bracketing it
        // would leave a site open for the app's lifetime that the first window opened
        // through an UNintercepted path (a library, framework-created windows) would
        // claim — a confidently wrong answer instead of "unknown".
        if (method.Parameters.Any(p => p.Type is INamedTypeSymbol { IsGenericType: true } t
                && t.TypeArguments.Any(a => a.ToDisplayString() == ReactorAppContextMetadataName)))
        {
            return null;
        }

        if (method.Parameters.Any(p => p.RefKind != RefKind.None)) return null;
        if (method.IsGenericMethod && method.TypeParameters.Any(HasUnrenderableConstraint)) return null;

        var compilation = ctx.SemanticModel.Compilation;
        if (compilation.GetTypeByMetadataName(ElementMetadataName) is not { } elementSymbol) return null;

        var location = ctx.SemanticModel.GetInterceptableLocation(invocation, ct);
        if (location is null) return null;

        // Same position rule as element call sites: the line follows the argument list's
        // opening paren (what [CallerLineNumber] would report) and the column is the
        // method name's (the paren's when the two sit on different lines).
        var parenSpan = invocation.ArgumentList.OpenParenToken.Span;
        var lineSpan = invocation.SyntaxTree.GetMappedLineSpan(parenSpan, ct);

        return new RootMountSite(
            attribute: location.GetInterceptsLocationAttributeSyntax(),
            filePath: ResolveMappedPath(lineSpan, invocation.SyntaxTree.FilePath),
            line: lineSpan.StartLinePosition.Line + 1,
            column: CallSiteColumn(invocation, lineSpan, ct),
            member: SourceMapPositions.EnclosingMember(ctx.SemanticModel, invocation, ct),
            signature: Signature.From(EmittableForm(bound, ctx.SemanticModel, invocation), method, elementSymbol, emptyElementSymbol: null),
            isInstance: !method.IsStatic,
            returnsVoid: method.ReturnsVoid);
    }

    /// <summary>
    /// A type argument written out here repeats any mismatch with its constraint's nullability.
    /// The compiler already reports that at the user's call, where it can be suppressed.
    /// </summary>
    private static void AppendConstraintWarningSuppression(StringBuilder sb)
        => sb.AppendLine("#pragma warning disable CS8631, CS8634, CS8714");

    private static string EmitRootMounts(
        ImmutableArray<RootMountSite?> sites,
        bool needsPolyfill,
        ImmutableArray<KeyValuePair<string, string>> pathMap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("// Reactor source map — root mount call sites (ReactorApp.Run / OpenWindow, ReactorWindow / ReactorHost / ReactorHostControl.Mount).");
        sb.AppendLine("#nullable enable");
        AppendConstraintWarningSuppression(sb);
        sb.AppendLine();

        if (needsPolyfill)
        {
            sb.AppendLine("namespace System.Runtime.CompilerServices");
            sb.AppendLine("{");
            sb.AppendLine("    [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]");
            sb.AppendLine("    file sealed class InterceptsLocationAttribute : global::System.Attribute");
            sb.AppendLine("    {");
            sb.AppendLine("        public InterceptsLocationAttribute(int version, string data) { _ = version; _ = data; }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        sb.AppendLine($"namespace {InterceptorNamespace}");
        sb.AppendLine("{");
        sb.AppendLine("    file static class ReactorSourceMapRootMountInterceptors");
        sb.AppendLine("    {");

        var names = new InterceptorNames();
        foreach (var site in sites.Where(static s => s is not null))
        {
            var sig = site!.Signature;
            var mapped = ApplyPathMap(site.FilePath, pathMap);
            var name = names.Next("__ReactorRoot_", sig.InterceptedName, site.Member, sig.Shape);
            var parameters = site.IsInstance
                ? (sig.ParameterList.Length == 0 ? $"this {sig.OwnerType} __self" : $"this {sig.OwnerType} __self, {sig.ParameterList}")
                : sig.ParameterList;
            var target = site.IsInstance
                ? $"__self.{sig.MethodName}{sig.TypeArgumentList}({sig.ArgumentList})"
                : $"{sig.OwnerType}.{sig.MethodName}{sig.TypeArgumentList}({sig.ArgumentList})";

            sb.AppendLine($"        {site.Attribute}");
            sb.AppendLine($"        public static {sig.ReturnType} {name}{sig.TypeParameterList}({parameters})");
            foreach (var clause in sig.ConstraintClauses)
                sb.AppendLine($"            {clause}");
            sb.AppendLine("        {");
            sb.AppendLine($"            var __scope = global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.EnterRootMountSite({Literal(mapped)}, {site.Line}, {site.Column});");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine(site.ReturnsVoid ? $"                {target};" : $"                return {target};");
            sb.AppendLine("            }");
            sb.AppendLine("            finally");
            sb.AppendLine("            {");
            sb.AppendLine("                global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.ExitRootMountSite(__scope);");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    // ── Call-site discovery ───────────────────────────────────────────────

    private static CallSite? TryDescribe(GeneratorSyntaxContext ctx, System.Threading.CancellationToken ct)
    {
        var invocation = (InvocationExpressionSyntax)ctx.Node;

        var symbolInfo = ctx.SemanticModel.GetSymbolInfo(invocation, ct);
        var method = symbolInfo.Symbol as IMethodSymbol;

        // A call to a factory Reactor.Wrappers.Generator emits binds to nothing here (no
        // generator sees another's output). That generator intercepts the call itself; all
        // this one records is the site, so the static facts (declared name, per-file
        // fingerprint) cover it like any other element.
        var wrappersInPlay = WrappersInPlay(ctx.SemanticModel, invocation, ct);
        if (method is null
            && symbolInfo.CandidateSymbols.IsEmpty
            && wrappersInPlay
            && WrapperFactoryCalls.ResolveUnboundCall(ctx.SemanticModel, invocation, ct) is not null)
        {
            return DescribeWrapperFactorySite(ctx, invocation, ct);
        }

        // A generated factory that is invisible here may be the better overload in the real
        // compilation (`Card(x)` binds to an imported hand-written `Card` here, to the
        // generated one there); an interceptor for either could be the wrong one. Neither
        // generator claims such a call.
        if (HasSourceWrappers(ctx.SemanticModel.Compilation)
            && (WrapperFactoryCalls.InvisibleFactoryOwners(ctx.SemanticModel, invocation, ct) is not null
                || IsWrapperConstrainedCall(ctx.SemanticModel, invocation, ct)
                || WrapperFactoryCalls.GeneratedMemberMayWin(ctx.SemanticModel, invocation, ct)))
        {
            return null;
        }

        // A call whose ARGUMENTS include one of those invisible factories — `VStack(8,
        // SettingsCard(...))` — fails overload resolution here, or binds against an error
        // type, even though it is perfectly well-formed in the real compilation. Bind it
        // again as if each wrapper value were already an Element (the record's generated
        // `: Element` base is invisible here too), and accept the result only where that
        // cannot differ from the real binding — see BindAroundWrapperFactoryCalls.
        var speculative = false;
        if (method is null)
        {
            // Only worth the extra binding when the call could be one this generator
            // intercepts; a genuinely broken call stays unrecorded, as before.
            if (!wrappersInPlay || !symbolInfo.CandidateSymbols.Any(static c => c is IMethodSymbol { IsStatic: true } m
                    && (m.ContainingType?.ToDisplayString() == FactoriesMetadataName || IsTransparent(m))))
            {
                return null;
            }

            if (BindAroundWrapperFactoryCalls(ctx.SemanticModel, invocation, ct) is not { Changed: true, Method: { } rebound })
                return null;
            method = rebound;
            speculative = true;
        }

        if (!method.IsStatic) return null;
        if (method.MethodKind != MethodKind.Ordinary) return null;

        // GetSymbolInfo on a generic call returns the CONSTRUCTED method, whose
        // Parameters carry SUBSTITUTED types (e.g. `TProps` already replaced by
        // the caller's `ProbeProps`). Rendering those while also declaring
        // `<T, TProps>` produces an interceptor that mixes an open signature with
        // closed parameter types — which fails to bind, and additionally leaks the
        // caller's type arguments into the interceptor's signature (CS0122 when
        // one of them is a private nested type). Everything about the SIGNATURE
        // must come from the open definition; only the call site comes from the
        // constructed symbol.
        //
        // Argument stamping is bound to the SIGNATURE, not to the call, and therefore
        // also uses the open definition — see CouldHaveConvertedArguments. A reviewer
        // read that as a missed case (`Wrap<Element>("x")` really does have a constructed
        // `Element` parameter and a genuine user-defined conversion, both confirmed
        // against Roslyn 5.9) and it is not: the emitted interceptor declares that
        // parameter as `T __a0`, so writing an `Element?` back into it is
        // `CS1503: cannot convert from 'T' to 'Element?'`. Measured — switching the
        // filter to the constructed method makes the consumer's build fail. Declining
        // to stamp is what keeps the emitted code compiling; the element still gets a
        // location from the interceptor's own return-path stamp.
        // Type arguments naming a wrapper record (`Select<FooElement>(...)`, or inferred from a
        // record-typed argument) are checked against constraints the record does not satisfy
        // yet, so the candidate set here can differ from the real one. Declined, not guessed.
        if (wrappersInPlay && method.TypeArguments.Any(t => MentionsIncompleteWrapper(t, ctx.SemanticModel.Compilation))) return null;
        // Kept for EmittableForm, the one place the signature may use the call's own type
        // arguments: to avoid restating a constraint.
        var bound = method;
        method = method.OriginalDefinition;

        // Only the Reactor DSL surface, plus (spec 010 mechanism 1) any static
        // Element-returning method the author explicitly marked
        // `[ReactorSourceTransparent]`.
        //
        // Deliberately NOT widened to "any static that returns an Element". The factories
        // Reactor.Wrappers.Generator emits onto the element type (`FooElement.Foo(...)`)
        // are covered differently: Roslyn runs every source generator against the SAME
        // input compilation, so this generator normally cannot see them at all, and the
        // wrapper generator intercepts those calls itself (WrapperGenerator.SourceMap.cs).
        // In a compilation where such a factory IS visible — a project shape that compiles
        // twice and feeds the first pass's generated files to the second — the call binds,
        // the wrapper generator leaves it alone, and it is accepted here instead, so
        // coverage does not vary with project shape. WrapperFactoryInterceptionTests.
        // Corollary of the same filter: element-producing entry points that live
        // OUTSIDE Factories are likewise unstamped unless annotated —
        // `PendingFactory.Pending(...)` builds its element by calling
        // `Factories.Component<,>` from inside Reactor's own assembly, where there is no
        // call site in the consumer's compilation to intercept, and instance members such
        // as `IntlAccessor.RichMessage(...)` are already excluded by the IsStatic check
        // above. Both report no location rather than a framework line, and are pinned by
        // NonFactoriesEntryPointTests.
        //
        // The annotation is what makes the widening safe: it is a per-method assertion by
        // the author that the method's own line carries no information, so intercepting
        // the CALL to it is the attribution they want. Without it there is no way to tell
        // a thin forwarder from a `Render()` body, where the body line is correct.
        var compilation = ctx.SemanticModel.Compilation;
        var isFactory = IsDslFactory(method, compilation, out var isWrapperFactory);
        var isTransparentTarget = IsTransparent(method);

        if (!isFactory && !isTransparentTarget) return null;

        // The other half of the wrapper-factory case: Roslyn can also RESOLVE a call whose
        // argument has an error type (it treats the error as convertible to anything), and
        // then the overload it picked is a guess the real compilation need not share. An
        // interceptor for a different overload than the one finally bound is a hard build
        // error, so the guess is re-checked against the arguments' real types. Asked only
        // here, after the cheap filters, so non-DSL calls never pay for it.
        if (!speculative && wrappersInPlay && HasUnresolvedArgument(ctx.SemanticModel, invocation, ct))
        {
            var again = BindAroundWrapperFactoryCalls(ctx.SemanticModel, invocation, ct);
            if (again.Changed)
            {
                if (again.Method is not { IsStatic: true, MethodKind: MethodKind.Ordinary } rebound) return null;
                method = rebound.OriginalDefinition;
                isFactory = IsDslFactory(method, compilation, out isWrapperFactory);
                isTransparentTarget = IsTransparent(method);
                if (!isFactory && !isTransparentTarget) return null;
                speculative = true;
            }
        }

        // Resolved once per candidate, and only AFTER the cheap filters above, so an
        // ordinary invocation never pays for it. Every "is this an Element" question below
        // goes through these symbols rather than a rendered type name — see ReturnsElement.
        if (compilation.GetTypeByMetadataName(ElementMetadataName) is not { } elementSymbol) return null;

        // Pass-throughs are never stamped, because they did not create the element.
        // When/If/Expr return `then()` / `render()` verbatim, so the returned element
        // belongs to whatever call site built it. Stamping here would name the `When(`
        // line as the creator.
        //
        // A first-stamp-wins guard in the emitted body is NOT sufficient on its own:
        // it only defers when the inner element already carries a location, and an
        // element built while mapping was disabled (or pulled from a memo cache) has
        // none — so the pass-through would happily claim it. Declining to intercept
        // these at all keeps "unknown" rather than inventing a confident wrong answer.
        //
        // This list is name-based and therefore driftable. PassThroughFactoryDriftTests
        // in Reactor.Tests reflects over Factories and fails if the set of
        // base-Element-returning factories that take a Func<...Element...> ever stops
        // matching it, so a fourth pass-through is a loud failure rather than a silent
        // misattribution.
        if (isFactory && !isWrapperFactory && PassThroughFactories.Contains(method.Name)) return null;

        // Mechanism 1 rule 2. An annotated method is only worth intercepting if the
        // emitted interceptor can actually forward to it by name; the diagnostic pass
        // reports the ones that cannot, so silence here is never the whole story.
        if (!isFactory && !IsForwardable(method, compilation, elementSymbol)) return null;

        // Generic factories (Component<T>, Component<T,TProps>, ForEach<T>, Memo<TKey>,
        // ListView<T>, …). Roslyn accepts a generic interceptor (proven by
        // GenericFactoryInterceptorTests), so they are emitted rather than skipped. A type
        // constraint is only restated as a last resort, because Hot Reload cannot add a
        // method that has one; see EmittableForm.
        if (method.IsGenericMethod && method.TypeParameters.Any(HasUnrenderableConstraint))
            return null;

        // The interceptor has to be able to call the original with exactly the
        // arguments it received; by-ref parameters would need matching ref kinds
        // on both sides. Nothing in the DSL uses them today — bail rather than
        // emit something subtly wrong if that changes.
        if (method.Parameters.Any(p => p.RefKind != RefKind.None)) return null;

        // Must return something we can stamp: an Element, or (from Factories only) a menu or
        // command-bar item record — MenuItem(...), AppBarButton(...) — which carries a CallSite
        // of its own so the item a flyout realizes can be mapped back to C#.
        if (!ReturnsElement(method.ReturnType, elementSymbol)
            && !(isFactory && ReturnsStampableItem(method.ReturnType, compilation)))
            return null;

        // Mechanism 1 rule 1, and the whole of rule 3. A call written INSIDE a
        // transparent method is not stamped at all, because the element it produces
        // belongs to whoever called that method. Rule 2 then stamps it at that outer
        // call site. Applying this to transparent-target calls as well as factory calls
        // is what makes the behaviour recursive: transparent calling transparent keeps
        // deferring outward until it reaches a caller that is not annotated.
        //
        // Conditioned on the enclosing method being FORWARDABLE, not merely annotated:
        // if no rule-2 interceptor will exist to re-stamp at the caller, suppressing here
        // would trade today's "the helper's line" for "no line at all". An annotation the
        // generator cannot honour must never make attribution worse than no annotation.
        if (IsInsideTransparentMethod(ctx.SemanticModel, invocation, compilation, elementSymbol, ct)) return null;

        var location = ctx.SemanticModel.GetInterceptableLocation(invocation, ct);
        if (location is null) return null;

        // MAPPED span, and a mapped path resolved the way Roslyn resolves it.
        //
        // Tooling that emits C# on a developer's behalf (T4, Razor, custom codegen)
        // marks its output with #line so positions resolve back to the file the
        // developer actually edits; [CallerLineNumber], [CallerFilePath] and the
        // debugger all honour it. GetLineSpan does not, so reading the unmapped span
        // would report a position in generated .cs that nobody edits and break the
        // CallerInfo parity this route claims.
        //
        // The subtlety is the path. A directive names its file relatively
        // (`#line 5000 "virtual-source.cs"`), and [CallerFilePath] reports it RESOLVED
        // against the directory of the physical file, not as the bare relative name.
        // Emitting FileLinePositionSpan.Path verbatim yields "virtual-source.cs" where
        // CallerInfo yields "...\\ProjectDir\\virtual-source.cs" — same file, different
        // string, and consumers compare these as strings. LineDirectiveParityTests pins
        // both halves against live CallerInfo probes under a real directive.
        //
        // The position within that file is the argument list's OPENING PAREN, not the
        // start of the invocation. Roslyn derives [CallerLineNumber] from the open paren,
        // so for a call split across lines the two disagree: in
        //     Factories
        //         .TextBlock("x")
        // the invocation starts on the `Factories` line while CallerInfo reports the
        // `.TextBlock(` line. Measured both shapes against live CallerInfo probes,
        // including `Fact.TextBlock\n    ("y")` where the name and the paren land on
        // different lines and CallerInfo follows the PAREN, not the name.
        // MultilineCallSiteTests pins it.
        var parenSpan = invocation.ArgumentList.OpenParenToken.Span;
        var lineSpan = invocation.SyntaxTree.GetMappedLineSpan(parenSpan, ct);

        // A speculative binding stood wrapper records in for Element, so its type arguments
        // may not be the real ones.
        var form = EmittableForm(speculative ? method : bound, ctx.SemanticModel, invocation);
        // Still open and constrained: nothing else could stand in for it. Without the constraint
        // it has to be reached by lookup, and where even that is impossible the call is left
        // alone. No location is better than an app that breaks when the call is added.
        var byLookup = IsOpenDefinition(form) && HasTypeConstraint(form) && HasForwarderCache(compilation);
        if (byLookup && !CanForwardByLookup(form)) return null;

        return new CallSite(
            attribute: location.GetInterceptsLocationAttributeSyntax(),
            filePath: ResolveMappedPath(lineSpan, invocation.SyntaxTree.FilePath),
            line: lineSpan.StartLinePosition.Line + 1,
            column: CallSiteColumn(invocation, lineSpan, ct),
            declaredName: DeclaredNameOf(invocation, ctx.SemanticModel, elementSymbol, ct),
            member: SourceMapPositions.EnclosingMember(ctx.SemanticModel, invocation, ct),
            signature: Signature.From(
                form, method, elementSymbol, compilation.GetTypeByMetadataName(EmptyElementMetadataName), byLookup),
            argumentStamps: speculative
                ? DescribeArgumentStampsWithoutOperation(ctx.SemanticModel, invocation, method, elementSymbol, ct)
                : DescribeArgumentStamps(ctx, invocation, method, elementSymbol, ct));
    }

    // ── Hot Reload ────────────────────────────────────────────────────────

    /// <summary>
    /// The method an interceptor for a call to <paramref name="bound"/> forwards to: the open
    /// definition, unless that has a type constraint.
    ///
    /// <para>Hot Reload adds an interceptor for every call added while the app runs, and
    /// Roslyn writes an added type parameter's constraints onto an unrelated one
    /// (dotnet/roslyn#73448). The interceptor's own <c>T</c> ends up unconstrained, so calling
    /// the constrained factory throws <c>VerificationException</c>. Only constraints that name
    /// a type are affected (<c>struct</c> included: it is stored as <c>ValueType</c>);
    /// <c>class</c> and <c>new()</c> are flags. Three ways to avoid one:</para>
    /// <list type="bullet">
    ///   <item><c>Component&lt;T&gt;</c> and <c>Component&lt;T, TProps&gt;</c> go through
    ///   <c>ReactorSourceMap.CreateComponent</c>, which needs only <c>new()</c>.</item>
    ///   <item>A <c>where T : IReactorKeyed</c> factory (<c>ListView</c>, <c>LazyVStack</c>, …)
    ///   goes through its unconstrained <c>keySelector</c> overload. Like components, its item
    ///   types are often private, so generated code cannot name them.</item>
    ///   <item>Anything else is intercepted by a non-generic method with the call's own type
    ///   arguments written out, when generated code can do that.</item>
    /// </list>
    /// <para>What remains (a constrained helper called with a private type) comes back as the
    /// open definition. An element call site then reaches it by lookup instead of restating the
    /// constraint; see <c>CanForwardByLookup</c>. A root mount does restate it, because adding
    /// <c>Run</c> to an app that is already running has no use.</para>
    /// </summary>
    private static IMethodSymbol EmittableForm(IMethodSymbol bound, SemanticModel model, InvocationExpressionSyntax invocation)
    {
        var definition = bound.OriginalDefinition;
        if (!HasTypeConstraint(definition)) return definition;

        var compilation = model.Compilation;
        if (definition.ContainingType?.ToDisplayString() == FactoriesMetadataName
            && compilation.GetTypeByMetadataName(ReactorSourceMapMetadataName) is { } sourceMap)
        {
            if (definition.Name == "Component"
                && sourceMap.GetMembers("CreateComponent").OfType<IMethodSymbol>()
                    .FirstOrDefault(m => m.Arity == definition.Arity && m.Parameters.Length == definition.Parameters.Length) is { } create)
            {
                return create;
            }

            if (!sourceMap.GetMembers("KeySelector").IsEmpty && KeySelectorOverload(definition) is { } keyed) return keyed;
        }

        return CanWriteTypeArguments(bound, model, invocation) ? bound : definition;
    }

    private static bool HasTypeConstraint(IMethodSymbol method) => method.TypeParameters.Any(HasTypeConstraint);

    private static bool HasTypeConstraint(ITypeParameterSymbol tp)
        => !tp.ConstraintTypes.IsEmpty || tp.HasValueTypeConstraint || tp.HasUnmanagedTypeConstraint;

    private static bool IsOpenDefinition(IMethodSymbol method)
        => SymbolEqualityComparer.Default.Equals(method, method.OriginalDefinition);

    /// <summary>Where the keyed factories' overloads take the key selector: right after the items.</summary>
    private const int KeySelectorOrdinal = 1;

    /// <summary>
    /// The overload of a <c>where T : IReactorKeyed</c> factory that takes the key selector the
    /// constrained one supplies itself, or null when <paramref name="keyed"/> isn't one.
    /// </summary>
    private static IMethodSymbol? KeySelectorOverload(IMethodSymbol keyed)
    {
        if (keyed.Arity != 1
            || keyed.TypeParameters[0].ConstraintTypes.Length != 1
            || keyed.TypeParameters[0].ConstraintTypes[0].ToDisplayString() != ReactorKeyedMetadataName)
        {
            return null;
        }

        return keyed.ContainingType.GetMembers(keyed.Name).OfType<IMethodSymbol>().FirstOrDefault(m =>
            m.IsStatic && m.Arity == 1 && !HasTypeConstraint(m)
            && m.Parameters.Length == keyed.Parameters.Length + 1
            && m.Parameters[KeySelectorOrdinal].Type is INamedTypeSymbol { Name: "Func", TypeArguments.Length: 2 } selector
            && SymbolEqualityComparer.Default.Equals(selector.TypeArguments[0], m.TypeParameters[0])
            && selector.TypeArguments[1].SpecialType == SpecialType.System_String
            && m.Parameters.RemoveAt(KeySelectorOrdinal).Select(static p => p.Type.ToDisplayString())
                .SequenceEqual(keyed.Parameters.Select(static p => p.Type.ToDisplayString())));
    }

    /// <summary>
    /// Whether a generated file can call <paramref name="bound"/> with its type arguments
    /// written out. Binding the exact call it would contain settles what cannot be told from
    /// the types alone: a name two references both declare, one that is not a C# identifier or
    /// is reachable only through an extern alias, or an overload that becomes ambiguous once
    /// the type parameters are substituted. Any of those would break the user's build.
    /// </summary>
    private static bool CanWriteTypeArguments(IMethodSymbol bound, SemanticModel model, InvocationExpressionSyntax invocation)
    {
        if (!bound.TypeArguments.All(a => CanBeNamedByGeneratedCode(a, model.Compilation))) return false;

        var call = SyntaxFactory.ParseExpression(Signature.ForwardingCall(bound));
        return !call.ContainsDiagnostics
            && SymbolEqualityComparer.Default.Equals(
                model.GetSpeculativeSymbolInfo(invocation.SpanStart, call, SpeculativeBindingOption.BindAsExpression).Symbol,
                bound);
    }

    /// <summary>
    /// The part of <see cref="CanWriteTypeArguments"/> that binding at the call site gets wrong,
    /// because the user's code can name more there than a generated file can.
    /// </summary>
    private static bool CanBeNamedByGeneratedCode(ITypeSymbol type, Compilation compilation)
    {
        switch (type)
        {
            case IArrayTypeSymbol array:
                return CanBeNamedByGeneratedCode(array.ElementType, compilation);
            case INamedTypeSymbol { TypeKind: not TypeKind.Error, IsAnonymousType: false } named:
                for (var t = named; t is not null; t = t.ContainingType)
                {
                    if (t.IsFileLocal || !t.TypeArguments.All(a => CanBeNamedByGeneratedCode(a, compilation))) return false;
                    // Naming one of these is a diagnostic of its own, which the user may have
                    // suppressed at the call but cannot suppress in a generated file.
                    if (t.GetAttributes().Any(IsUsageDiagnostic)) return false;
                }
                return compilation.IsSymbolAccessibleWithin(named, compilation.Assembly)
                    && named.ContainingAssembly?.GetAttributes().Any(IsUsageDiagnostic) != true;
            default:
                return false;
        }

        static bool IsUsageDiagnostic(AttributeData attribute) => attribute.AttributeClass?.ToDisplayString() is
            "System.ObsoleteAttribute" or "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";
    }
    /// <summary>
    /// The 1-based column to stamp alongside the paren-derived line: the first character
    /// of the invoked method's NAME, because that is what tells <c>Button("a")</c> and
    /// <c>Button("b")</c> apart on one line and is where a reader's eye (and an editor's
    /// "go to") lands. It is the same token <c>[InterceptsLocation]</c> anchors on.
    ///
    /// <para>The line is NOT moved to the name: it follows the open paren for
    /// <c>[CallerLineNumber]</c> parity (see the comment above). So when the name and
    /// the paren are on different mapped lines — <c>Fact.TextBlock\n    ("y")</c> — the
    /// paren's own column is reported instead, keeping (line, column) a position that
    /// actually exists on the reported line rather than a column borrowed from another
    /// line.</para>
    /// </summary>
    private static int CallSiteColumn(
        InvocationExpressionSyntax invocation,
        FileLinePositionSpan parenLineSpan,
        System.Threading.CancellationToken ct)
        => SourceMapPositions.CallSiteColumn(invocation, parenLineSpan, ct);

    // ── Mechanism 2: argument-position stamping ───────────────────────────

    /// <summary>
    /// Finds the arguments of this call that reached their <c>Element</c> parameter
    /// through an implicit <em>user-defined</em> conversion, and records the line each
    /// one was written on.
    ///
    /// <para><b>Why this exists.</b> <c>Element.cs</c> declares
    /// <c>implicit operator Element(string text) =&gt; Factories.TextBlock(text)</c>, so
    /// in <c>VStack("hi")</c> the child element is built by a <c>TextBlock</c> call
    /// inside Reactor's own assembly. That call site is not in the consumer's
    /// compilation, and it cannot be reached any other way: per the interceptors spec,
    /// "interception can only occur for calls to ordinary member methods — not
    /// constructors, delegates, properties, local functions, <em>operators</em>", and
    /// the operator's body is already compiled into Microsoft.UI.Reactor.dll. The one place the
    /// consumer's line number is still available is the ENCLOSING call, which the
    /// generator is already intercepting — so the interceptor stamps the converted
    /// argument on its way past.</para>
    ///
    /// <para><b>Per argument, not per call.</b> The line recorded is the argument
    /// expression's own start line, so
    /// <code>
    /// VStack(
    ///     "a",   // reports this line
    ///     "b");  // and this one
    /// </code>
    /// does not collapse both children onto the <c>VStack(</c> line.</para>
    ///
    /// <para><b>Only compiler-built arrays are touched.</b> A <c>params</c> argument in
    /// expanded form is an array the compiler materialized at this call site, so the
    /// interceptor owns it and may write back into its slots. In normal form
    /// (<c>VStack(myArray)</c>) the array belongs to the caller — and, being an array of
    /// already-converted elements, carries no per-element conversions anyway — so
    /// nothing is emitted for it and no caller-visible array is ever mutated.</para>
    /// </summary>
    private static ImmutableArray<ArgumentStamp> DescribeArgumentStamps(
        GeneratorSyntaxContext ctx,
        InvocationExpressionSyntax invocation,
        IMethodSymbol method,
        INamedTypeSymbol elementSymbol,
        System.Threading.CancellationToken ct)
    {
        // Symbol-only pre-check before touching the operation tree. GetOperation binds a
        // full IOperation graph for the invocation, which is markedly more work than the
        // GetSymbolInfo this generator already does — and the overwhelming majority of DSL
        // calls (every `TextBlock(string)`, every modifier-shaped factory) have no
        // Element-typed parameter for a conversion to land on. Skipping those keeps the
        // per-call-site generation cost where layer 1 measured it.
        if (!CouldHaveConvertedArguments(method, elementSymbol))
            return ImmutableArray<ArgumentStamp>.Empty;

        if (ctx.SemanticModel.GetOperation(invocation, ct) is not IInvocationOperation operation)
            return ImmutableArray<ArgumentStamp>.Empty;

        ImmutableArray<ArgumentStamp>.Builder? builder = null;

        foreach (var argument in operation.Arguments.Where(static a => a.Parameter is not null))
        {
            // Non-null by the filter above; the compiler cannot see through Where.
            var ordinal = argument.Parameter!.Ordinal;

            if (argument.ArgumentKind == ArgumentKind.ParamArray)
            {
                // Expanded form. `IsImplicit` on the array creation is the load-bearing
                // check: it is what distinguishes the array the compiler built for THIS
                // call site (safe to write into) from one the caller handed over.
                if (argument.Value is not IArrayCreationOperation { Initializer: { } initializer } creation
                    || !creation.IsImplicit
                    || creation.Type is not IArrayTypeSymbol arrayType
                    || !IsElementItself(arrayType.ElementType, elementSymbol))
                {
                    continue;
                }

                for (int i = 0; i < initializer.ElementValues.Length; i++)
                {
                    if (TryDescribeConvertedArgument(initializer.ElementValues[i], ordinal, i, elementSymbol, ct) is { } stamp)
                    {
                        (builder ??= ImmutableArray.CreateBuilder<ArgumentStamp>()).Add(stamp);
                    }
                }
            }
            else if (argument.ArgumentKind == ArgumentKind.Explicit
                     && IsElementItself(argument.Parameter.Type, elementSymbol)
                     && TryDescribeConvertedArgument(argument.Value, ordinal, arrayIndex: -1, elementSymbol, ct) is { } single)
            {
                (builder ??= ImmutableArray.CreateBuilder<ArgumentStamp>()).Add(single);
            }
        }

        return builder is null ? ImmutableArray<ArgumentStamp>.Empty : builder.ToImmutable();
    }

    /// <summary>
    /// True when at least one parameter could receive an implicitly converted
    /// <c>Element</c>. Purely a cost filter for
    /// <see cref="DescribeArgumentStamps"/> — the per-argument analysis re-checks
    /// everything it depends on.
    ///
    /// <para>Deliberately asked of the OPEN definition. The emitted interceptor declares
    /// its parameters from the open signature, so a generic parameter is rendered as
    /// <c>T __a0</c> even when the call substitutes <c>T = Element</c>; stamping it would
    /// emit <c>CS1503: cannot convert from 'T' to 'Element?'</c> into the consumer's
    /// build. Answering from the constructed method therefore looks more thorough and is
    /// actively wrong — verified by building the suite with it switched over.</para>
    /// </summary>
    private static bool CouldHaveConvertedArguments(IMethodSymbol method, INamedTypeSymbol elementSymbol)
    {
        foreach (var parameter in method.Parameters)
        {
            if (IsElementItself(parameter.Type, elementSymbol)) return true;
            if (parameter.Type is IArrayTypeSymbol array && IsElementItself(array.ElementType, elementSymbol))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Describes one argument if — and only if — it reached <c>Element</c> through an
    /// implicit user-defined conversion. An argument that was already an
    /// element (<c>VStack(TextBlock("a"))</c>) is left alone: its own call site is
    /// intercepted directly and is the more precise answer.
    /// </summary>
    private static ArgumentStamp? TryDescribeConvertedArgument(
        IOperation value,
        int parameterOrdinal,
        int arrayIndex,
        INamedTypeSymbol elementSymbol,
        System.Threading.CancellationToken ct)
    {
        if (value is not IConversionOperation conversion) return null;
        if (!conversion.Conversion.IsUserDefined) return null;
        if (conversion.OperatorMethod is null) return null;

        // The operator's RESULT has to be exactly Element, because the emitted helper is
        // typed `Element?` in and `Element?` out and its return value is written back
        // into the argument slot. A hypothetical operator producing a derived record
        // would not round-trip through it.
        if (!IsElementItself(conversion.Type, elementSymbol)) return null;

        var operand = conversion.Operand;
        var tree = operand.Syntax.SyntaxTree;
        var lineSpan = tree.GetMappedLineSpan(operand.Syntax.Span, ct);

        return new ArgumentStamp(
            parameterOrdinal,
            arrayIndex,
            ResolveMappedPath(lineSpan, tree.FilePath),
            lineSpan.StartLinePosition.Line + 1,
            lineSpan.StartLinePosition.Character + 1);
    }

    /// <summary>
    /// True for <c>Element</c> exactly, false for a derived element record.
    ///
    /// <para>Compares SYMBOLS, not rendered names, for the reason spelled out on
    /// <see cref="ReturnsElement"/>: a <c>params Element?[]</c> parameter reports its
    /// element type as <c>Microsoft.UI.Reactor.Core.Element?</c>, and a string comparison
    /// against the bare metadata name silently misses every one of them.</para>
    /// </summary>
    private static bool IsElementItself(ITypeSymbol? type, INamedTypeSymbol elementSymbol)
        => type is not null && SymbolEqualityComparer.Default.Equals(type, elementSymbol);

    // ── Mechanism 1: transparent helpers ──────────────────────────────────

    private static bool IsTransparent(IMethodSymbol method)
        => ReactorSourceTransparency.IsTransparent(method);

    private static bool IsForwardable(IMethodSymbol method, Compilation compilation, INamedTypeSymbol elementSymbol)
        => ForwardabilityProblem(method, compilation, elementSymbol) is null;

    /// <summary>
    /// Why an interceptor cannot be emitted for calls to <paramref name="method"/>, or
    /// null when one can. The string is the tail of the
    /// <c>REACTOR_SOURCEMAP_001</c> message, so it reads as "…because {0}".
    ///
    /// <para>Shared by the discovery pass (which needs the boolean) and the diagnostic
    /// pass (which needs the reason), so the rule that silences the attribute and the
    /// rule that explains the silence cannot drift apart.</para>
    /// </summary>
    private static string? ForwardabilityProblem(
        IMethodSymbol method, Compilation compilation, INamedTypeSymbol elementSymbol)
        => ReactorSourceTransparency.ForwardabilityProblem(method, compilation, elementSymbol);

    /// <summary>
    /// True when <paramref name="node"/> sits inside a transparent method whose calls
    /// the generator will actually intercept.
    ///
    /// <para>Walks the SYMBOL chain rather than the syntax tree so lambdas and local
    /// functions defer outward for free: the enclosing symbol of a call inside
    /// <c>() =&gt; TextBlock("x")</c> is the lambda, whose containing symbol is the
    /// method that declared it. The walk stops at the type boundary, which is where
    /// "inside a method" stops meaning anything.</para>
    /// </summary>
    private static bool IsInsideTransparentMethod(
        SemanticModel model,
        SyntaxNode node,
        Compilation compilation,
        INamedTypeSymbol elementSymbol,
        System.Threading.CancellationToken ct)
        => ReactorSourceTransparency.IsInsideTransparentMethod(model, node, compilation, elementSymbol, ct);

    private static AnnotationProblem? DescribeAnnotationProblem(
        GeneratorAttributeSyntaxContext ctx,
        System.Threading.CancellationToken ct)
    {
        if (ctx.TargetSymbol is not IMethodSymbol method) return null;

        var compilation = ctx.SemanticModel.Compilation;
        if (compilation.GetTypeByMetadataName(ElementMetadataName) is not { } elementSymbol) return null;
        if (ForwardabilityProblem(method, compilation, elementSymbol) is not { } problem) return null;

        // Point at the attribute rather than the whole method: it is the attribute that
        // has no effect, and squiggling an entire method body would be disproportionate.
        //
        // A real syntax-tree Location, not Location.Create(path, span, lineSpan): only a
        // location that maps back into a tree in this compilation can be turned off with
        // `#pragma warning disable REACTOR_SOURCEMAP_001`. An external-file location would
        // produce a warning the consumer cannot suppress — and, because Release treats
        // warnings as errors, an unsuppressible build break on code that is deliberately
        // shaped that way. Holding a Location keeps its tree alive in the incremental
        // cache, which is the accepted cost; this pass yields nothing at all in the normal
        // case.
        var reference = ctx.Attributes.Length > 0 ? ctx.Attributes[0].ApplicationSyntaxReference : null;
        var location = reference is not null
            ? reference.GetSyntax(ct).GetLocation()
            : ctx.TargetNode.GetLocation();

        return new AnnotationProblem(location, method.Name, problem);
    }

    /// <summary>
    /// The path <c>[CallerFilePath]</c> would report for a position: the syntax tree's
    /// own path normally, or a <c>#line</c> directive's file resolved against that
    /// tree's directory when one is in effect.
    /// </summary>
    private static string ResolveMappedPath(FileLinePositionSpan span, string treePath)
        => SourceMapPositions.ResolveMappedPath(span, treePath);

    /// <summary>
    /// A type parameter whose constraints reference ANOTHER type parameter of the
    /// same method (e.g. <c>Component&lt;T, TProps&gt;</c>'s
    /// <c>where T : Component&lt;TProps&gt;</c>) is still renderable — the names
    /// are in scope on the interceptor too. This hook exists for constraint
    /// shapes that genuinely cannot be restated; today only an unexpected
    /// nullability form on a `class` constraint qualifies, and nothing in the
    /// Reactor DSL hits it.
    /// </summary>
    private static bool HasUnrenderableConstraint(ITypeParameterSymbol tp)
        => ReactorSourceTransparency.HasUnrenderableConstraint(tp);

    /// <summary>
    /// True when <paramref name="type"/> is <c>Element</c> or derives from it.
    ///
    /// <para><b>Compares symbols, deliberately.</b> The obvious implementation walks
    /// <c>BaseType</c> comparing <c>ToDisplayString()</c> against the metadata name, and
    /// it is subtly wrong: the default display format <em>renders nullability</em>, so a
    /// method declared to return exactly <c>Element?</c> reports
    /// <c>Microsoft.UI.Reactor.Core.Element?</c>, never matches, and — because
    /// <c>Element</c>'s base is <c>object</c> — the walk goes straight past the answer.
    /// Such a method would be silently skipped. Measured directly against Roslyn 5.9:
    /// <c>Element?.BaseType</c> is <c>object</c>, while
    /// <c>SymbolEqualityComparer.Default.Equals(Element?, Element)</c> is <c>true</c>
    /// (<c>IncludeNullability</c> is <c>false</c>, which is the pair that proves Default
    /// ignores annotations rather than the two simply being the same symbol).</para>
    ///
    /// <para>A nullable DERIVED type is unaffected either way — <c>TextBlockElement?</c>
    /// has an unannotated <c>BaseType</c> — which is exactly why the bug stayed latent:
    /// no factory in the DSL returns bare <c>Element?</c> today. It stops being latent
    /// with <c>[ReactorSourceTransparent]</c>, where a consumer's conditional helper
    /// returning <c>Element?</c> is an entirely natural shape.</para>
    /// </summary>
    private static bool ReturnsElement(ITypeSymbol type, INamedTypeSymbol elementSymbol)
        => ReactorSourceTransparency.ReturnsElement(type, elementSymbol);

    /// <summary>
    /// The menu / command-bar item records (<c>MenuFlyoutItemBase</c>, <c>AppBarItemBase</c>
    /// and their derived records). They are not elements — a flyout builds their controls
    /// itself — but carry the same <c>CallSite</c> init property, so the emitted
    /// <c>with { CallSite = … }</c> stamp applies unchanged.
    /// </summary>
    private static bool ReturnsStampableItem(ITypeSymbol type, Compilation compilation)
    {
        var menuItem = compilation.GetTypeByMetadataName(MenuFlyoutItemBaseMetadataName);
        var appBarItem = compilation.GetTypeByMetadataName(AppBarItemBaseMetadataName);
        if (menuItem is null && appBarItem is null) return false;
        for (var t = type; t is not null; t = t.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(t, menuItem)
                || SymbolEqualityComparer.Default.Equals(t, appBarItem))
                return t.GetMembers("CallSite").Any(static m => m is IPropertySymbol);
        }
        return false;
    }

    // ── Emit ──────────────────────────────────────────────────────────────

    private static string Emit(
        ImmutableArray<CallSite?> sites,
        bool needsPolyfill,
        ImmutableArray<KeyValuePair<string, string>> pathMap)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated/>");
        sb.AppendLine("// Spec 010 Route B — Reactor source-map interceptors.");
        sb.AppendLine("#nullable enable");
        AppendConstraintWarningSuppression(sb);
        sb.AppendLine();

        if (needsPolyfill)
        {
            sb.AppendLine("namespace System.Runtime.CompilerServices");
            sb.AppendLine("{");
            sb.AppendLine("    // Not present in the .NET 10 BCL; the compiler recognizes this");
            sb.AppendLine("    // declaration by full name, so every interceptor generator has to");
            sb.AppendLine("    // supply its own copy.");
            sb.AppendLine("    [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]");
            sb.AppendLine("    file sealed class InterceptsLocationAttribute : global::System.Attribute");
            sb.AppendLine("    {");
            sb.AppendLine("        public InterceptsLocationAttribute(int version, string data) { _ = version; _ = data; }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            sb.AppendLine();
        }

        sb.AppendLine($"namespace {InterceptorNamespace}");
        sb.AppendLine("{");
        sb.AppendLine("    file static class ReactorSourceMapInterceptors");
        sb.AppendLine("    {");

        var names = new InterceptorNames();
        var needsArgumentHelper = sites.Any(static s => s is { ArgumentStamps.IsEmpty: false });

        foreach (var site in sites.Where(static s => s?.Signature is not null))
        {
            var sig = site!.Signature!;
            var mapped = ApplyPathMap(site.FilePath, pathMap);
            var name = names.Next("__Reactor_", sig.InterceptedName, site.Member, sig.Shape);
            var stamps = site.ArgumentStamps;
            var callee = sig.Forwarder ?? $"{sig.OwnerType}.{sig.MethodName}{sig.TypeArgumentList}";

            sb.AppendLine($"        {site.Attribute}");
            if (sig.DropsValueTypeConstraint)
                sb.AppendLine("        [global::System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(\"Trimming\", \"IL2091\", Justification = \"The type argument is a value type, which needs no constructor.\")]");
            sb.AppendLine($"        public static {sig.ReturnType} {name}{sig.TypeParameterList}({sig.ParameterList})");
            foreach (var clause in sig.ConstraintClauses)
                sb.AppendLine($"            {clause}");
            sb.AppendLine("        {");

            if (stamps.IsEmpty)
            {
                sb.AppendLine($"            {sig.ReturnType} __e = {callee}({sig.ArgumentList});");
                sb.AppendLine("            if (!global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled) return __e;");
            }
            else
            {
                // Arguments have to be stamped BEFORE the factory runs, because the
                // factory copies them into the element it builds — afterwards the array
                // slot is no longer what anyone reads. That forces the flag to be read
                // up front, and caching it in a local is not just tidier: the flag is a
                // mutable process-global, so two separate reads could straddle a write
                // and stamp the arguments of a call whose result is then left unstamped.
                sb.AppendLine("            var __on = global::Microsoft.UI.Reactor.Diagnostics.ReactorSourceMap.Enabled;");
                sb.AppendLine("            if (__on)");
                sb.AppendLine("            {");
                foreach (var stamp in stamps)
                {
                    var target = stamp.ArrayIndex < 0
                        ? $"__a{stamp.ParameterOrdinal}"
                        : $"__a{stamp.ParameterOrdinal}[{stamp.ArrayIndex}]";
                    var stampPath = ApplyPathMap(stamp.FilePath, pathMap);
                    sb.AppendLine(
                        $"                {target} = __ReactorStampArgument({target}, {Literal(stampPath)}, {stamp.Line}, {stamp.Column})!;");
                }
                sb.AppendLine("            }");
                sb.AppendLine($"            {sig.ReturnType} __e = {callee}({sig.ArgumentList});");
                sb.AppendLine("            if (!__on) return __e;");
            }

            // The null guard is emitted only for a nullable-annotated return; on a
            // non-nullable one it would be dead code the nullable analysis flags.
            if (sig.ReturnsNullable)
            {
                sb.AppendLine("            if (__e is null) return __e;");
            }
            // Defence in depth. Pass-throughs (When/If/Expr) are excluded from
            // interception entirely in TryDescribe, because a guard here cannot save
            // them: an element built while mapping was off carries no location, so
            // "first stamp wins" would let the wrapper claim it. This guard still
            // earns its place for a factory that returns a CACHED element it did not
            // build on this call (a memo hit), where the existing stamp is the right
            // answer and this call site is not. It is also what keeps a transparent
            // helper from overwriting a location its own caller-supplied argument
            // already carries.
            sb.AppendLine("            if (__e.CallSite is not null) return __e;");
            // EmptyElement is a shared singleton (EmptyElement.Instance) that Mount
            // filters out before it ever becomes a control, so a location stamped here
            // could never be read back. Cloning it would be pure cost: it breaks the
            // singleton's reference identity AND materializes a 152-byte extras bucket
            // on every conditional-empty render — a hot path for Empty(), and for any
            // factory that yields the sentinel when switched off.
            //
            // Emitted ONLY where the declared return type could actually be one. For a
            // factory returning a concrete record (TextBlockElement, …) the compiler
            // proves the test is always false and reports CS0184, which Release
            // promotes to an error via TreatWarningsAsErrors.
            if (sig.CanReturnEmpty)
            {
                sb.AppendLine("            if (__e is global::Microsoft.UI.Reactor.Core.EmptyElement) return __e;");
            }
            sb.AppendLine("            return __e with");
            sb.AppendLine("            {");
            sb.AppendLine($"                CallSite = new global::Microsoft.UI.Reactor.Core.SourceLocation({Literal(mapped)}, {site.Line}, {site.Column})");
            sb.AppendLine("            };");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        if (needsArgumentHelper)
        {
            // Emitted only when something calls it, so a project with no implicit
            // conversions in argument position gets a byte-identical file to before.
            sb.AppendLine("        /// <summary>Stamps an argument that reached its Element parameter through an implicit user-defined conversion.</summary>");
            sb.AppendLine("        private static global::Microsoft.UI.Reactor.Core.Element? __ReactorStampArgument(");
            sb.AppendLine("            global::Microsoft.UI.Reactor.Core.Element? __value, string __file, int __line, int __column)");
            sb.AppendLine("        {");
            sb.AppendLine("            if (__value is null) return __value;");
            // First stamp wins, exactly as on the return path: an argument that already
            // knows where it came from is never relabelled by the call it is passed to.
            sb.AppendLine("            if (__value.CallSite is not null) return __value;");
            // Same singleton reasoning as the return path — and here it is not merely a
            // cost question: EmptyElement.Instance is shared process-wide, so cloning it
            // into an argument slot would hand a different instance to code that compares
            // by reference.
            sb.AppendLine("            if (__value is global::Microsoft.UI.Reactor.Core.EmptyElement) return __value;");
            sb.AppendLine("            return __value with");
            sb.AppendLine("            {");
            sb.AppendLine("                CallSite = new global::Microsoft.UI.Reactor.Core.SourceLocation(__file, __line, __column)");
            sb.AppendLine("            };");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>
    /// Applies the compiler's <c>PathMap</c> to a source path so the emitted
    /// literal matches what <c>[CallerFilePath]</c> would have produced.
    ///
    /// <para>Prefix substitution alone is NOT enough: Roslyn also rewrites the
    /// separators of the remainder to match the separator used by the
    /// replacement value, so a Windows path mapped to <c>/_/</c> comes out fully
    /// forward-slashed. Verified against a live <c>[CallerFilePath]</c> under
    /// <c>CI=true</c> — without this normalization the two source-map providers
    /// disagree on the path string (<c>/_/tests\Foo\Bar.cs</c> vs
    /// <c>/_/tests/Foo/Bar.cs</c>), which would make a "go to source" consumer
    /// behave differently depending on which provider is wired in.</para>
    /// <para>Comparison is <see cref="StringComparison.Ordinal"/>, matching Roslyn's
    /// <c>PathUtilities.NormalizePathPrefix</c> — which backs <c>SourceFileResolver</c>
    /// and therefore <c>[CallerFilePath]</c> — and whose own comment reads "we expect
    /// the client to use consistent capitalization; we use ordinal (case-sensitive)
    /// comparisons". Case-INSENSITIVE matching here would be a silent divergence: given
    /// a PathMap key whose casing differs from the real path, this generator would
    /// rewrite the literal while the compiler left <c>[CallerFilePath]</c> alone, and
    /// the two providers would disagree on where the code lives.</para>
    /// </summary>
    internal static string ApplyPathMap(string path, ImmutableArray<KeyValuePair<string, string>> pathMap)
        => SourceMapPositions.ApplyPathMap(path, pathMap);

    private static string Literal(string value) => SourceMapPositions.Literal(value);

    // ── Models ────────────────────────────────────────────────────────────

    /// <summary>One intercepted root mount call (<c>Run</c> / <c>OpenWindow</c> / <c>Mount</c>).</summary>
    private sealed class RootMountSite : IEquatable<RootMountSite>
    {
        public RootMountSite(string attribute, string filePath, int line, int column, string member, Signature signature, bool isInstance, bool returnsVoid)
        {
            Attribute = attribute;
            FilePath = filePath;
            Line = line;
            Column = column;
            Member = member;
            Signature = signature;
            IsInstance = isInstance;
            ReturnsVoid = returnsVoid;
        }

        public string Attribute { get; }
        public string FilePath { get; }
        public int Line { get; }

        /// <summary>1-based column; see <c>CallSiteColumn</c>.</summary>
        public int Column { get; }

        /// <summary>The member containing the call; part of the interceptor's name.</summary>
        public string Member { get; }
        public Signature Signature { get; }
        public bool IsInstance { get; }
        public bool ReturnsVoid { get; }

        public bool Equals(RootMountSite? other)
            => other is not null
               && Attribute == other.Attribute
               && FilePath == other.FilePath
               && Line == other.Line
               && Column == other.Column
               && Member == other.Member
               && Signature.Equals(other.Signature)
               && IsInstance == other.IsInstance
               && ReturnsVoid == other.ReturnsVoid;

        public override bool Equals(object? obj) => Equals(obj as RootMountSite);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Attribute.GetHashCode();
                h = (h * 397) ^ FilePath.GetHashCode();
                h = (h * 397) ^ Line;
                h = (h * 397) ^ Column;
                h = (h * 397) ^ Signature.GetHashCode();
                h = (h * 397) ^ (IsInstance ? 1 : 0);
                return (h * 397) ^ (ReturnsVoid ? 1 : 0);
            }
        }
    }

    private sealed class CallSite : IEquatable<CallSite>
    {
        public CallSite(string attribute, string filePath, int line, int column, string? declaredName, string member,
                        Signature? signature, ImmutableArray<ArgumentStamp> argumentStamps)
        {
            Attribute = attribute;
            FilePath = filePath;
            Line = line;
            Column = column;
            DeclaredName = declaredName;
            Member = member;
            Signature = signature;
            ArgumentStamps = argumentStamps;
        }

        public string Attribute { get; }
        public string FilePath { get; }
        public int Line { get; }

        /// <summary>
        /// 1-based column; see <c>CallSiteColumn</c>. Part of equality so an edit that only
        /// shifts a call sideways still regenerates the stamped literal.
        /// </summary>
        public int Column { get; }

        /// <summary>The identifier the element is assigned to; see <c>DeclaredNameOf</c>.</summary>
        public string? DeclaredName { get; }

        /// <summary>The member containing the call; part of the interceptor's name.</summary>
        public string Member { get; }

        /// <summary>
        /// The intercepted method, or null for a call to a wrapper-generated factory: that
        /// call is intercepted by Reactor.Wrappers.Generator (the only generator that knows
        /// the factory's signature), and is recorded here for the static facts alone.
        /// </summary>
        public Signature? Signature { get; }

        /// <summary>
        /// Arguments of this call that need stamping in place before the real factory
        /// runs. Empty for the overwhelming majority of call sites.
        /// </summary>
        public ImmutableArray<ArgumentStamp> ArgumentStamps { get; }

        public bool Equals(CallSite? other)
            => other is not null
               && Attribute == other.Attribute
               && FilePath == other.FilePath
               && Line == other.Line
               && Column == other.Column
               && DeclaredName == other.DeclaredName
               && Member == other.Member
               && object.Equals(Signature, other.Signature)
               && ArgumentStamps.SequenceEqual(other.ArgumentStamps);

        public override bool Equals(object? obj) => Equals(obj as CallSite);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Attribute.GetHashCode();
                h = (h * 397) ^ FilePath.GetHashCode();
                h = (h * 397) ^ Line;
                h = (h * 397) ^ Column;
                h = (h * 397) ^ (Signature?.GetHashCode() ?? 0);
                foreach (var stamp in ArgumentStamps) h = (h * 397) ^ stamp.GetHashCode();
                return h;
            }
        }
    }

    /// <summary>
    /// One argument of an intercepted call that reached its <c>Element</c> parameter
    /// through an implicit user-defined conversion, plus the position it was written at.
    ///
    /// <para><see cref="ArrayIndex"/> is <c>-1</c> for an ordinary parameter and a slot
    /// index for a <c>params</c> argument in expanded form; the two render as
    /// <c>__a2</c> and <c>__a0[1]</c> respectively.</para>
    /// </summary>
    private sealed class ArgumentStamp : IEquatable<ArgumentStamp>
    {
        public ArgumentStamp(int parameterOrdinal, int arrayIndex, string filePath, int line, int column)
        {
            ParameterOrdinal = parameterOrdinal;
            ArrayIndex = arrayIndex;
            FilePath = filePath;
            Line = line;
            Column = column;
        }

        public int ParameterOrdinal { get; }
        public int ArrayIndex { get; }
        public string FilePath { get; }
        public int Line { get; }

        /// <summary>1-based column of the argument expression's first character.</summary>
        public int Column { get; }

        public bool Equals(ArgumentStamp? other)
            => other is not null
               && ParameterOrdinal == other.ParameterOrdinal
               && ArrayIndex == other.ArrayIndex
               && FilePath == other.FilePath
               && Line == other.Line
               && Column == other.Column;

        public override bool Equals(object? obj) => Equals(obj as ArgumentStamp);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = ParameterOrdinal;
                h = (h * 397) ^ ArrayIndex;
                h = (h * 397) ^ FilePath.GetHashCode();
                h = (h * 397) ^ Line;
                return (h * 397) ^ Column;
            }
        }
    }

    /// <summary>
    /// A <c>[ReactorSourceTransparent]</c> annotation the generator cannot honour.
    /// </summary>
    private sealed class AnnotationProblem : IEquatable<AnnotationProblem>
    {
        public AnnotationProblem(Location location, string methodName, string reason)
        {
            Location = location;
            MethodName = methodName;
            Reason = reason;
        }

        public Location Location { get; }
        public string MethodName { get; }
        public string Reason { get; }

        public Diagnostic ToDiagnostic()
            => Diagnostic.Create(UnusableTransparentAnnotation, Location, MethodName, Reason);

        public bool Equals(AnnotationProblem? other)
            => other is not null
               && Location.Equals(other.Location)
               && MethodName == other.MethodName
               && Reason == other.Reason;

        public override bool Equals(object? obj) => Equals(obj as AnnotationProblem);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = Location.GetHashCode();
                h = (h * 397) ^ MethodName.GetHashCode();
                return (h * 397) ^ Reason.GetHashCode();
            }
        }
    }

    /// <summary>
    /// The pieces of the intercepted method's signature that the interceptor has
    /// to restate verbatim. Parameters are emitted WITHOUT default values on
    /// purpose: interception happens after overload resolution, so the compiler
    /// has already materialized any omitted optional argument. <c>params</c> IS
    /// restated because an expanded-form call site binds the array at the call
    /// site and the interceptor must accept it in the same form.
    /// </summary>
    private sealed class Signature : IEquatable<Signature>
    {
        private static readonly SymbolDisplayFormat s_typeFormat =
            SymbolDisplayFormat.FullyQualifiedFormat
                .WithMiscellaneousOptions(
                    SymbolDisplayMiscellaneousOptions.UseSpecialTypes
                    | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
                    | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

        private Signature(string ownerType, string methodName, string interceptedName, string returnType, string parameterList, string argumentList, bool returnsNullable,
                          bool canReturnEmpty,
                          string typeParameterList, string typeArgumentList, ImmutableArray<string> constraintClauses,
                          string? forwarder, bool dropsValueTypeConstraint)
        {
            Forwarder = forwarder;
            DropsValueTypeConstraint = dropsValueTypeConstraint;
            CanReturnEmpty = canReturnEmpty;
            OwnerType = ownerType;
            MethodName = methodName;
            InterceptedName = interceptedName;
            ReturnType = returnType;
            ParameterList = parameterList;
            ArgumentList = argumentList;
            ReturnsNullable = returnsNullable;
            TypeParameterList = typeParameterList;
            TypeArgumentList = typeArgumentList;
            ConstraintClauses = constraintClauses;
        }

        /// <summary>
        /// Fully-qualified type that declares the intercepted factory. Usually
        /// <c>Microsoft.UI.Reactor.Factories</c>, but the wrapper generator emits
        /// its factory as a static ON the element type, so the forwarding call
        /// has to name the real owner rather than assume <c>Factories</c>.
        /// </summary>
        public string OwnerType { get; }

        /// <summary>The method the interceptor calls; see <c>EmittableForm</c>.</summary>
        public string MethodName { get; }

        /// <summary>The method the user called. Differs from <see cref="MethodName"/> only for <c>Component</c>.</summary>
        public string InterceptedName { get; }

        /// <summary>What tells two interceptors' signatures apart; see <see cref="InterceptorNames"/>.</summary>
        public IEnumerable<string> Shape
            => new[] { OwnerType, MethodName, ReturnType, TypeParameterList, TypeArgumentList, ParameterList }.Concat(ConstraintClauses);

        public string ReturnType { get; }
        public string ParameterList { get; }
        public string ArgumentList { get; }
        public bool ReturnsNullable { get; }

        /// <summary>
        /// True when the declared return type could actually be an <c>EmptyElement</c> —
        /// i.e. the base <c>Element</c> or <c>EmptyElement</c> itself. A concrete element
        /// record cannot be, and testing for it would be CS0184 (error in Release).
        /// </summary>
        public bool CanReturnEmpty { get; }

        /// <summary><c>&lt;T, TProps&gt;</c> on the interceptor declaration, or empty.</summary>
        public string TypeParameterList { get; }

        /// <summary>
        /// <c>&lt;T, TProps&gt;</c> on the forwarding call, or empty; the call's own type
        /// arguments when the interceptor is not generic.
        /// </summary>
        public string TypeArgumentList { get; }

        /// <summary>One rendered <c>where …</c> clause per constrained type parameter.</summary>
        public ImmutableArray<string> ConstraintClauses { get; }

        /// <summary>
        /// The expression to call instead of naming the method, when its type constraints
        /// can't be restated; see <c>ForwarderExpression</c>.
        /// </summary>
        public string? Forwarder { get; }

        /// <summary>True when <see cref="Forwarder"/> stands in for a <c>struct</c> or <c>unmanaged</c> constraint.</summary>
        public bool DropsValueTypeConstraint { get; }

        /// <summary>
        /// The interceptor for a call to <paramref name="intercepted"/> that forwards to
        /// <paramref name="method"/>, which <c>EmittableForm</c> chose. With
        /// <paramref name="byLookup"/> it drops the type constraints and calls a <see cref="Forwarder"/>.
        /// </summary>
        public static Signature From(
            IMethodSymbol method, IMethodSymbol intercepted, INamedTypeSymbol elementSymbol, INamedTypeSymbol? emptyElementSymbol,
            bool byLookup = false)
        {
            var parameters = new List<string>(method.Parameters.Length);
            var arguments = new List<string>(method.Parameters.Length);

            for (int i = 0; i < method.Parameters.Length; i++)
            {
                var p = method.Parameters[i];
                if (i == KeySelectorOrdinal && method.Parameters.Length > intercepted.Parameters.Length)
                {
                    arguments.Add($"global::{ReactorSourceMapMetadataName}.KeySelector<{method.TypeParameters[0].Name}>()");
                    continue;
                }
                // The ordinal in the method the user called, which argument stamps go by.
                var name = "__a" + parameters.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var type = p.Type.ToDisplayString(s_typeFormat);
                var prefix = p.IsParams ? "params " : string.Empty;
                parameters.Add($"{prefix}{type} {name}");
                arguments.Add(name);
            }

            var typeParams = string.Empty;
            var typeArgs = string.Empty;
            var constraints = ImmutableArray<string>.Empty;
            if (method.IsGenericMethod && !IsOpenDefinition(method))
            {
                typeArgs = TypeArguments(method);
            }
            else if (method.IsGenericMethod)
            {
                typeParams = typeArgs = "<" + string.Join(", ", method.TypeParameters.Select(tp => tp.Name)) + ">";
                constraints = method.TypeParameters
                    .Select(tp => RenderConstraintClause(tp, flagsOnly: byLookup))
                    .Where(c => c is not null)
                    .Select(c => c!)
                    .ToImmutableArray();
            }

            // Only the base Element (or EmptyElement itself) can hold an EmptyElement at
            // runtime; a concrete element record provably cannot, and testing for it is
            // CS0184 — a warning that Release turns into a build error.
            //
            // Symbol comparison, for the same reason ReturnsElement uses it: a return type
            // of exactly `Element?` renders as "…Element?" and would miss a name match, so
            // a nullable-Element-returning factory would lose its EmptyElement guard and
            // clone the shared singleton.
            var returnType = method.ReturnType.OriginalDefinition;
            var canReturnEmpty = SymbolEqualityComparer.Default.Equals(returnType, elementSymbol)
                || (emptyElementSymbol is not null
                    && SymbolEqualityComparer.Default.Equals(returnType, emptyElementSymbol));

            var owner = method.ContainingType.ToDisplayString(s_typeFormat);
            var returns = method.ReturnType.ToDisplayString(s_typeFormat);
            return new Signature(
                owner,
                method.Name,
                intercepted.Name,
                returns,
                string.Join(", ", parameters),
                string.Join(", ", arguments),
                method.ReturnType.NullableAnnotation == NullableAnnotation.Annotated,
                canReturnEmpty,
                typeParams,
                typeArgs,
                constraints,
                byLookup ? ForwarderExpression(method, owner, method.Parameters.Select(static p => p.Type.ToDisplayString(s_typeFormat)), returns) : null,
                byLookup && method.TypeParameters.Any(static tp => tp.HasValueTypeConstraint));
        }

        /// <summary>
        /// The call an interceptor closed over <paramref name="bound"/>'s type arguments makes,
        /// with a <c>default</c> of the right type for each argument.
        /// </summary>
        public static string ForwardingCall(IMethodSymbol bound)
            => $"{bound.ContainingType.ToDisplayString(s_typeFormat)}.{bound.Name}{TypeArguments(bound)}("
                + string.Join(", ", bound.Parameters.Select(static p => $"default({p.Type.ToDisplayString(s_typeFormat)})!")) + ")";

        private static string TypeArguments(IMethodSymbol bound)
            => "<" + string.Join(", ", bound.TypeArguments.Select(static a => a.ToDisplayString(s_typeFormat))) + ">";
        /// <summary>
        /// Renders <c>where T : …</c> for one type parameter, or null when it is
        /// unconstrained. Order is fixed by the language: the primary constraint
        /// (<c>class</c> / <c>struct</c> / <c>unmanaged</c> / <c>notnull</c>)
        /// first, then base and interface types, then <c>new()</c> last.
        /// Constraint types are printed fully qualified WITH nullable
        /// annotations, so a constraint that names another type parameter of the
        /// same method — <c>where T : Component&lt;TProps&gt;</c> — round-trips:
        /// <c>TProps</c> is in scope on the interceptor under the same name.
        /// <paramref name="flagsOnly"/> leaves out the ones Hot Reload loses.
        /// </summary>
        private static string? RenderConstraintClause(ITypeParameterSymbol tp, bool flagsOnly)
        {
            var parts = new List<string>();

            if (flagsOnly && tp.HasValueTypeConstraint) return null;
            if (tp.HasUnmanagedTypeConstraint) parts.Add("unmanaged");
            else if (tp.HasValueTypeConstraint) parts.Add("struct");
            else if (tp.HasReferenceTypeConstraint)
                parts.Add(tp.ReferenceTypeConstraintNullableAnnotation == NullableAnnotation.Annotated ? "class?" : "class");
            else if (tp.HasNotNullConstraint) parts.Add("notnull");

            for (int i = 0; i < tp.ConstraintTypes.Length && !flagsOnly; i++)
            {
                var ct = tp.ConstraintTypes[i];
                var rendered = ct.ToDisplayString(s_typeFormat);
                // A value-type constraint already implies non-nullability; only a
                // reference constraint carries a meaningful '?' here.
                if (i < tp.ConstraintNullableAnnotations.Length
                    && tp.ConstraintNullableAnnotations[i] == NullableAnnotation.Annotated
                    && !ct.IsValueType
                    && !rendered.EndsWith("?", StringComparison.Ordinal))
                {
                    rendered += "?";
                }
                parts.Add(rendered);
            }

            if (tp.HasConstructorConstraint) parts.Add("new()");

            return parts.Count == 0 ? null : $"where {tp.Name} : {string.Join(", ", parts)}";
        }

        public bool Equals(Signature? other)
            => other is not null
               && OwnerType == other.OwnerType
               && MethodName == other.MethodName
               && ReturnType == other.ReturnType
               && ParameterList == other.ParameterList
               && InterceptedName == other.InterceptedName
               && TypeParameterList == other.TypeParameterList
               && TypeArgumentList == other.TypeArgumentList
               && Forwarder == other.Forwarder
               && DropsValueTypeConstraint == other.DropsValueTypeConstraint
               && ConstraintClauses.SequenceEqual(other.ConstraintClauses);

        public override bool Equals(object? obj) => Equals(obj as Signature);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = OwnerType.GetHashCode();
                h = (h * 397) ^ MethodName.GetHashCode();
                h = (h * 397) ^ ReturnType.GetHashCode();
                h = (h * 397) ^ ParameterList.GetHashCode();
                h = (h * 397) ^ TypeParameterList.GetHashCode();
                h = (h * 397) ^ TypeArgumentList.GetHashCode();
                foreach (var c in ConstraintClauses) h = (h * 397) ^ c.GetHashCode();
                return h;
            }
        }
    }
}




