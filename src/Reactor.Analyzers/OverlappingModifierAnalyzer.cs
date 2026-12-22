using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Microsoft.UI.Reactor.Analyzers.Modifiers;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// REACTOR_MOD_004: a common property modifier whose value a later declaration replaces in the
/// same expression, so the earlier value never takes effect. Two shapes:
/// <list type="bullet">
/// <item>a plain chain, <c>TextBlock("t").Width(100).Width(50)</c> (50 wins);</item>
/// <item>a shared target, <c>Flyout(TextBlock("t").Width(100), menu).Width(50)</c>: a flyout
/// decorator or keyed <c>Memo(key, factory)</c> puts its modifiers on the control of the element it
/// wraps, and the wrapper's declaration wins (issue #1784, spec 067 §6.3).</item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// A nudge, not a correctness rule: the result is well defined, but the earlier value is dead code
/// that reads as if it mattered. Only literal, same-expression cases are visible to an analyzer; a
/// helper returning <c>Card().Padding(8)</c> with the caller adding <c>.Padding(16)</c> is out of
/// reach.
/// </para>
/// <para>
/// <b>Which modifiers.</b> The property slots in <see cref="ModifierSchema.Slots"/> that layer on a
/// shared target: everything but behaviours (handlers, gestures, lifecycle, <c>.Ref</c>), reference
/// edges, and the element-content slots (<c>.WithToolTip</c>/<c>.WithFlyout</c>/<c>.WithContextFlyout</c>),
/// which apply per layer. <see cref="Writers"/> inverts each slot's <c>FluentNames</c>, so a fluent
/// modifier maps to the slots it writes; <c>OverlappingModifierAnalyzerTests</c> checks that map
/// against the <c>ElementExtensions</c> source. Overloads taking a <c>ThemeRef</c> (a theme binding,
/// not a modifier field) or an <c>ElementRef</c> (a reference edge) are skipped.
/// </para>
/// <para>
/// <b>What replaces a value.</b> The modifier merges keep the earlier value when the later one is
/// null (<c>other.X ?? X</c>), so a later call whose reference-typed or nullable argument may be
/// null replaces nothing: a null constant, a maybe-null flow state (after any conversion), a
/// user-defined conversion, or, where nullable analysis is off, anything not known to be non-null.
/// A call is reported only when every field it writes is replaced.
/// </para>
/// <para>
/// <b>Composite families.</b> <c>Margin</c>/<c>Padding</c>/<c>BorderThickness</c> compose with their
/// inline edges. In one chain both land on the same record and the edge overlays the physical value
/// whatever the call order, so only the same field twice is dead. Across layers a wrapper's
/// physical value replaces the target's inline edges too, while a wrapper's inline edge overlays the
/// target's physical value, which stays live.
/// </para>
/// <para>
/// <b>Conservative chain walk.</b> A call is compared only with calls on the same element: the walk
/// crosses the common and attached-placement modifiers (<c>ElementExtensions</c>, <c>.Grid</c>,
/// <c>.Canvas</c>, <c>.RelativePanel</c>, <c>.Flex</c>) that return the element they were given, and
/// stops at anything else: a helper such as <c>.WithErrorStyling(...)</c> can run user code on the
/// element as it is so far, and <c>.Semantics(...)</c> wraps it in a new element. A chain
/// with preprocessor directives isn't analysed: which calls exist depends on the build. Across layers, every chain involved must be free of such
/// stops, and no layer below the winning one may observe the control before the wrapper applies:
/// a callback (<c>.OnMount</c>, <c>.OnMountAdd</c>, <c>.OnUpdateAdd</c>, <c>.Set</c>), a
/// <c>.Ref</c> that other code can read first, or a transition or animation that starts from the
/// earlier value. A target whose root isn't a Reactor factory call that builds a concrete element
/// counts as observed too: a helper that returns <c>Button().OnMount(...)</c>, or a factory such as
/// <c>Expr</c>/<c>If</c>/<c>When</c> that returns the caller's element as <c>Element</c>, can carry a
/// callback the analyzer can't see. An
/// animation on the replacing layer itself starts from the earlier value, so it blocks as well.
/// <c>RequestedTheme</c> is never reported across layers, since the target's theme already decides
/// how its resources resolve, and neither are the composition slots (<c>.Opacity</c>,
/// <c>.Rotation</c>, <c>.Scale</c>, …): a target's non-identity transform takes the composition
/// visual even when the wrapper's value wouldn't (spec 066), which changes the pool lane and later
/// facade writes.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class OverlappingModifierAnalyzer : DiagnosticAnalyzer
{
    public const string DiagnosticId = "REACTOR_MOD_004";

    private const string ReactorNamespace = "Microsoft.UI.Reactor";
    private const string ElementExtensionsName = "ElementExtensions";
    private const string FactoriesName = "Factories";
    private const string KeyedMemoTypeName = "KeyedMemoElement";
    private const string ReactorCoreNamespace = "Microsoft.UI.Reactor.Core";

    /// <summary>The <c>where</c> phrase for a value replaced later in its own chain.</summary>
    internal const string SameChainPhrase = "later in this chain";

    /// <summary>The advice for a value replaced later in its own chain.</summary>
    internal const string SameChainAdvice = "Remove the earlier call";

    /// <summary>The advice for a target value a flyout wrapper replaces.</summary>
    internal const string WrapperAdvice = "Remove it";

    /// <summary>The advice for a target value a keyed <c>Memo</c> wrapper replaces (REACTOR_MEMO_001 also fires on the wrapper's call).</summary>
    internal const string MemoAdvice = "Remove it, then move the wrapper's call into the factory (REACTOR_MEMO_001)";

    /// <summary>
    /// Overloads that write more than the bare name's slots. The key is <c>Name/N</c>, N being the
    /// parameter count after <c>this</c>.
    /// </summary>
    private static readonly Dictionary<string, string[]> ArityOverrides = new(System.StringComparer.Ordinal)
    {
        ["ToolTip/2"] = new[] { "ToolTip", "ToolTipPlacement" },
        ["WithToolTip/2"] = new[] { "RichToolTip", "ToolTipPlacement" },
    };

    /// <summary>
    /// Generic <c>ElementExtensions</c> modifier → the <see cref="ModifierSchema"/> slots it writes,
    /// inverted from each property slot's <c>FluentNames</c> plus <see cref="ArityOverrides"/>. A
    /// <c>Name/N</c> key pins one arity; a bare name covers every overload. Slots outside
    /// <see cref="LayeredSlots"/> may appear (<c>WithToolTip/2</c> writes <c>RichToolTip</c>): such a
    /// call can replace an earlier value but is never reported itself.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> Writers = BuildWriters();

    /// <summary>
    /// The slots a wrapper's declaration wins on a shared target (spec 067 §6.3): every schema slot
    /// but behaviours, reference edges and the element-content slots, which apply per layer.
    /// </summary>
    internal static readonly ImmutableHashSet<string> LayeredSlots = ModifierSchema.Slots
        .Where(s => s.Shape != ApplyShape.Behavior
            && s.Shape != ApplyShape.ReferenceEdge
            && s.ClrType != ReactorCoreNamespace + ".Element")
        .Select(s => s.Name)
        .ToImmutableHashSet(System.StringComparer.Ordinal);

    /// <summary>
    /// Inline edge → the physical slot of its composite family (<c>MarginInlineStart</c> →
    /// <c>Margin</c>). The physical slot is the one that writes its own name's property.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> PhysicalOfInlineEdge = BuildPhysicalOfInlineEdge();

    /// <summary>Modifier names worth a syntactic look, the keys of <see cref="Writers"/> without arity.</summary>
    private static readonly ImmutableHashSet<string> WriterNames = Writers.Keys
        .Select(k => k.IndexOf('/') is var slash && slash >= 0 ? k.Substring(0, slash) : k)
        .ToImmutableHashSet(System.StringComparer.Ordinal);

    /// <summary>Extension classes whose calls only record values on the element, so the walk crosses them.</summary>
    private static readonly ImmutableHashSet<string> NeutralClasses = ImmutableHashSet.Create(
        System.StringComparer.Ordinal,
        ElementExtensionsName, "GridExtensions", "CanvasExtensions", "RelativePanelExtensions", "FlexExtensions");

    /// <summary>
    /// Calls that observe the control once the layer's own modifiers apply, before a wrapper's: a
    /// callback, a reference other code can read, or an animation that starts from the current
    /// value. Names ending in <c>Transition</c> (<c>.RotationTransition</c>, …) count too.
    /// </summary>
    private static readonly ImmutableHashSet<string> ObserverNames = ImmutableHashSet.Create(
        System.StringComparer.Ordinal,
        "OnMount", "OnMountAdd", "OnUpdateAdd", "Set", "Ref",
        "Animate", "Keyframes", "InteractionStates", "LayoutAnimation", "SpringLayoutAnimation",
        "Stagger", "ScrollLinked", "Transition", "WithTransitions");

    private static bool IsObserver(string name) =>
        ObserverNames.Contains(name) || IsAnimation(name);

    /// <summary>The observers that animate from the value on the control when they start.</summary>
    private static readonly ImmutableHashSet<string> AnimationNames = ImmutableHashSet.Create(
        System.StringComparer.Ordinal,
        "Animate", "Keyframes", "InteractionStates", "LayoutAnimation", "SpringLayoutAnimation",
        "Stagger", "ScrollLinked", "WithTransitions");

    private static bool IsAnimation(string name) =>
        AnimationNames.Contains(name) || name.EndsWith("Transition", System.StringComparison.Ordinal);

    /// <summary>
    /// Composition slots (spec 066): a target's value can take the composition visual or seed an
    /// owner restore that the wrapper's value alone wouldn't, so they aren't reported across layers.
    /// </summary>
    private static readonly ImmutableHashSet<string> CompositionSlots = ModifierSchema.Slots
        .Where(s => s.RestorableOwner || s.TakesVisualAtMount)
        .Select(s => s.Name)
        .ToImmutableHashSet(System.StringComparer.Ordinal);

    /// <summary>Shared-target decorator factories on <c>Factories</c>, by their target parameter.</summary>
    private static readonly ImmutableHashSet<string> FlyoutFactories =
        ImmutableHashSet.Create(System.StringComparer.Ordinal, "Flyout", "MenuFlyout", "CommandBarFlyout");

    private const string MemoFactory = "Memo";

    /// <summary>Resolves the layer's theme resources before a wrapper applies, so it isn't dead across layers.</summary>
    private const string ThemeSlot = "RequestedTheme";

    private static readonly LocalizableString Title =
        "A later modifier replaces this one, so its value has no effect";

    private static readonly LocalizableString MessageFormat =
        "'{0}' is overridden by {1} {2}, so it has no effect. {3}.";

    private static readonly LocalizableString Description =
        "A common property modifier keeps one value per element, and the last declaration wins: in " +
        "'TextBlock(t).Width(100).Width(50)' the width is 50. A flyout decorator or keyed " +
        "'Memo(key, factory)' puts its modifiers on the control of the element it wraps, and the " +
        "wrapper's declaration wins, so 'Flyout(TextBlock(t).Width(100), menu).Width(50)' is 50 too. " +
        "The earlier value is dead code. Composite families compose: a later '.MarginInlineStart(...)' " +
        "overlays an earlier '.Margin(...)', so only a declaration the later ones fully replace is reported.";

    private static readonly DiagnosticDescriptor Rule = new(
        DiagnosticId,
        Title,
        MessageFormat,
        "Reactor.Modifier",
        // Info, like REACTOR_MOD_001: the outcome is well defined, so this is a nudge about dead code.
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: Description);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Rule);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    }

    private static Dictionary<string, string[]> BuildWriters()
    {
        var map = new Dictionary<string, List<string>>(System.StringComparer.Ordinal);
        foreach (var slot in ModifierSchema.Slots.Where(s => s.Shape is not (ApplyShape.Behavior or ApplyShape.ReferenceEdge)))
        {
            foreach (var fluent in slot.FluentNames)
            {
                if (!map.TryGetValue(fluent, out var slots))
                    map[fluent] = slots = new List<string>();
                slots.Add(slot.Name);
            }
        }

        var writers = map.ToDictionary(p => p.Key, p => p.Value.ToArray(), System.StringComparer.Ordinal);
        foreach (var pair in ArityOverrides)
            writers[pair.Key] = pair.Value;
        return writers;
    }

    private static Dictionary<string, string> BuildPhysicalOfInlineEdge()
    {
        var map = new Dictionary<string, string>(System.StringComparer.Ordinal);
        foreach (var family in ModifierSchema.Slots.Where(s => s.CompositeFamily is not null).GroupBy(s => s.CompositeFamily))
        {
            var physical = family.Single(s => s.Receivers.Count > 0 && s.Receivers[0].Property == s.Name);
            foreach (var edge in family.Where(s => s != physical))
                map[edge.Name] = physical.Name;
        }
        return map;
    }

    // ── Model ──────────────────────────────────────────────────────────────

    /// <summary>One modifier call in a chain.</summary>
    private sealed class Call
    {
        public Call(InvocationExpressionSyntax node, MemberAccessExpressionSyntax access, string[] slots, bool mayPassNull)
        {
            Node = node;
            Access = access;
            Slots = slots;
            MayPassNull = mayPassNull;
            Reportable = slots.All(LayeredSlots.Contains);
        }

        public InvocationExpressionSyntax Node { get; }
        public MemberAccessExpressionSyntax Access { get; }
        public string[] Slots { get; }

        /// <summary>An argument may be null, which the merge treats as "not set", so the call replaces nothing.</summary>
        public bool MayPassNull { get; }

        /// <summary>Every slot it writes layers, so the call as a whole can be dead.</summary>
        public bool Reportable { get; }

        public bool Reported { get; set; }
    }

    /// <summary>The modifier calls one element carries in a shared-target stack.</summary>
    private sealed class Layer
    {
        public Layer(List<Call> calls, string? wrapper, bool observed, bool animated)
        {
            Calls = calls;
            Wrapper = wrapper;
            Observed = observed;
            Animated = animated;
        }

        public List<Call> Calls { get; }

        /// <summary>The factory that built this layer's element (<c>Flyout</c>, <c>Memo</c>), or null for the target.</summary>
        public string? Wrapper { get; }

        /// <summary>The layer carries a callback that reads the control after its own modifiers apply.</summary>
        public bool Observed { get; }

        /// <summary>The layer animates, starting from whatever the layers below left on the control.</summary>
        public bool Animated { get; }
    }

    private sealed class Chain
    {
        public List<List<Call>> Segments { get; } = new List<List<Call>> { new List<Call>() };
        public ExpressionSyntax Root { get; set; } = null!;
        public bool Observed { get; set; }
        public bool Animated { get; set; }
        public bool Clean => Segments.Count == 1;
    }

    // ── Entry ──────────────────────────────────────────────────────────────

    private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;

        // Start from the top of a chain only; the walk below covers the links under it. A chain
        // with #if/#region directives in it depends on the build, so leave it alone.
        if (IsReceiverOfFluentCall(invocation) || invocation.ContainsDirectives)
            return;

        // Cheap syntactic gate: two candidate modifier names somewhere in the chain or the
        // shared-target chains under it.
        if (CountCandidateNames(invocation, budget: 2) < 2)
            return;

        var model = context.SemanticModel;
        var ct = context.CancellationToken;

        // A chain that is the target of a shared-target wrapper is analysed from the wrapper's chain.
        if (IsTargetOfSharedWrapper(invocation, model, ct))
            return;

        var stack = Collect(invocation, model, context, ct);
        if (stack.Count > 1)
            ReportAcrossLayers(stack, context);
    }

    /// <summary>
    /// Analyses the chain ending at <paramref name="top"/> on its own, recurses into a shared
    /// wrapper's target, and returns the layer stack (innermost first) usable across layers: empty
    /// when this chain has a stop.
    /// </summary>
    private static List<Layer> Collect(ExpressionSyntax top, SemanticModel model, SyntaxNodeAnalysisContext context, System.Threading.CancellationToken ct)
    {
        var chain = ParseChain(top, model, ct);
        foreach (var segment in chain.Segments)
            ReportWithinSegment(segment, context);

        var stack = new List<Layer>();
        string? wrapper = null;
        // A root the analyzer can't see into (a helper call, a variable) may carry an observer.
        var observed = chain.Observed;
        if (TryGetSharedTarget(chain.Root, model, ct, out var target, out var wrapperName))
        {
            var inner = Collect(target, model, context, ct);
            if (chain.Clean)
            {
                stack.AddRange(inner);
                wrapper = wrapperName;
            }
        }
        else if (!IsFactoryCall(chain.Root, model, ct))
        {
            observed = true;
        }

        if (!chain.Clean)
            return new List<Layer>();
        stack.Add(new Layer(chain.Segments[0], wrapper, observed, chain.Animated));
        return stack;
    }

    /// <summary>
    /// A Reactor factory that builds a concrete element. One declared to return the abstract
    /// <c>Element</c> (<c>Expr</c>, <c>If</c>, <c>When</c>) hands back an element the caller built.
    /// </summary>
    private static bool IsFactoryCall(ExpressionSyntax root, SemanticModel model, System.Threading.CancellationToken ct) =>
        root is InvocationExpressionSyntax invocation
        && model.GetSymbolInfo(invocation, ct).Symbol is IMethodSymbol { ContainingType: { Name: FactoriesName } factories } factory
        && IsInReactorNamespace(factories)
        && !factory.ReturnType.IsAbstract;

    // ── Chain walk ─────────────────────────────────────────────────────────

    /// <summary>
    /// Splits the chain ending at <paramref name="top"/> into segments of modifier calls (source
    /// order) separated by stops, and finds its root expression.
    /// </summary>
    private static Chain ParseChain(ExpressionSyntax top, SemanticModel model, System.Threading.CancellationToken ct)
    {
        var chain = new Chain();
        var expr = Unparenthesize(top);
        while (expr is InvocationExpressionSyntax
               {
                   Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access,
               } invocation)
        {
            var method = model.GetSymbolInfo(invocation, ct).Symbol as IMethodSymbol;
            // A static call such as `Factories.Flyout(...)` is the root, not a link.
            if (method is { IsStatic: true, ReducedFrom: null })
                break;

            var linkName = access.Name.Identifier.ValueText;
            if (IsObserver(linkName))
                chain.Observed = true;
            if (IsAnimation(linkName))
                chain.Animated = true;

            switch (Classify(method, access))
            {
                case LinkKind.Modifier:
                    chain.Segments[chain.Segments.Count - 1].Add(
                        new Call(invocation, access, LookupWriters(method!)!, MayPassNull(invocation, model, ct)));
                    break;
                case LinkKind.Stop:
                    chain.Segments.Add(new List<Call>());
                    break;
            }
            expr = Unparenthesize(access.Expression);
        }

        // Walked outermost-first; flip to source order (innermost link first, then outward).
        chain.Segments.Reverse();
        foreach (var segment in chain.Segments)
            segment.Reverse();
        chain.Root = expr;
        return chain;
    }

    private enum LinkKind { Modifier, Neutral, Stop }

    private static LinkKind Classify(IMethodSymbol? method, MemberAccessExpressionSyntax access)
    {
        if (method?.ReducedFrom is not { } extension)
            return LinkKind.Stop;
        // The declaration must return its `this` type (T, or the typed receiver): `.Semantics()`
        // returns a new SemanticElement, which matches only when the receiver already is one.
        var definition = extension.OriginalDefinition;
        if (extension.ContainingType is not { } type
            || !NeutralClasses.Contains(type.Name)
            || type.ContainingNamespace?.ToDisplayString() != ReactorNamespace
            || definition.Parameters.Length == 0
            || !SymbolEqualityComparer.Default.Equals(definition.ReturnType, definition.Parameters[0].Type))
            return LinkKind.Stop;
        if (WriterNames.Contains(access.Name.Identifier.ValueText) && LookupWriters(method) is not null)
            return LinkKind.Modifier;
        return LinkKind.Neutral;
    }

    /// <summary>
    /// True when an argument of a reference or nullable type may be null, as the parameter sees it.
    /// </summary>
    private static bool MayPassNull(InvocationExpressionSyntax invocation, SemanticModel model, System.Threading.CancellationToken ct) =>
        invocation.ArgumentList.Arguments.Any(argument => MayBeNull(argument.Expression, model, ct));

    private static bool MayBeNull(ExpressionSyntax expression, SemanticModel model, System.Threading.CancellationToken ct)
    {
        var info = model.GetTypeInfo(expression, ct);
        var converted = info.ConvertedType;
        if (converted is null)
            return true;
        var nullableValue = converted.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;
        if (!converted.IsReferenceType && !nullableValue)
            return false;

        var constant = model.GetConstantValue(expression, ct);
        if (constant.HasValue)
            return constant.Value is null;
        // A user-defined conversion can return null whatever its input, anywhere inside the value
        // (`On ? (string)token : "G"` flows as non-null).
        if (model.GetConversion(expression, ct).IsUserDefined
            || (model.GetOperation(expression, ct) is { } operation
                && operation.DescendantsAndSelf().Any(o => o is IConversionOperation { Conversion.IsUserDefined: true })))
            return true;
        if (nullableValue)
            return info.Type?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T || info.Type is null;

        switch (info.ConvertedNullability.FlowState)
        {
            case NullableFlowState.MaybeNull:
                return true;
            case NullableFlowState.NotNull:
                return false;
        }

        // Nullable analysis is off here, so only a value that can't be null counts.
        return !IsKnownNonNull(expression, model, ct);
    }

    private static bool IsKnownNonNull(ExpressionSyntax expression, SemanticModel model, System.Threading.CancellationToken ct)
    {
        switch (Unparenthesize(expression))
        {
            case ObjectCreationExpressionSyntax:
            case ImplicitObjectCreationExpressionSyntax:
            case ArrayCreationExpressionSyntax:
            case InterpolatedStringExpressionSyntax:
            case LambdaExpressionSyntax:
            case AnonymousMethodExpressionSyntax:
                return true;
        }

        // A member declared non-null in an annotated library, such as a Reactor factory.
        return model.GetSymbolInfo(expression, ct).Symbol switch
        {
            IMethodSymbol method => method.ReturnNullableAnnotation == NullableAnnotation.NotAnnotated,
            IPropertySymbol property => property.NullableAnnotation == NullableAnnotation.NotAnnotated,
            IFieldSymbol field => field.NullableAnnotation == NullableAnnotation.NotAnnotated,
            _ => false,
        };
    }

    /// <summary>The slots the generic <c>ElementExtensions</c> modifier <paramref name="method"/> writes, or null.</summary>
    internal static string[]? LookupWriters(IMethodSymbol method)
    {
        var extension = method.ReducedFrom ?? method;
        if (!extension.IsGenericMethod
            || extension.ContainingType is not { Name: ElementExtensionsName } type
            || type.ContainingNamespace?.ToDisplayString() != ReactorNamespace)
            return null;

        // A ThemeRef overload records a theme binding, and an ElementRef overload a reference edge:
        // neither is the modifier field the other overloads write.
        foreach (var parameter in method.Parameters)
        {
            var parameterType = parameter.Type is IArrayTypeSymbol array ? array.ElementType : parameter.Type;
            if (parameterType.Name is "ThemeRef" or "ElementRef" && IsInReactorNamespace(parameterType))
                return null;
        }

        return LookupWriters(method.Name, method.Parameters.Length);
    }

    /// <summary>The <see cref="Writers"/> row for <paramref name="name"/> with <paramref name="arity"/> parameters after <c>this</c>.</summary>
    internal static string[]? LookupWriters(string name, int arity) =>
        Writers.TryGetValue(name + "/" + arity, out var exact) ? exact
        : Writers.TryGetValue(name, out var any) ? any
        : null;

    private static bool IsInReactorNamespace(ISymbol symbol)
    {
        var ns = symbol.ContainingNamespace?.ToDisplayString();
        return ns is not null && (ns == ReactorNamespace || ns.StartsWith(ReactorNamespace + ".", System.StringComparison.Ordinal));
    }

    private static bool IsReceiverOfFluentCall(ExpressionSyntax node)
    {
        var current = node;
        while (current.Parent is ParenthesizedExpressionSyntax paren)
            current = paren;
        return current.Parent is MemberAccessExpressionSyntax access
            && access.Expression == current
            && access.Parent is InvocationExpressionSyntax;
    }

    private static ExpressionSyntax Unparenthesize(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax paren)
            expression = paren.Expression;
        return expression;
    }

    // ── Shared targets ─────────────────────────────────────────────────────

    /// <summary>
    /// When <paramref name="root"/> is a shared-target wrapper (<c>Flyout</c>, <c>MenuFlyout</c>,
    /// <c>CommandBarFlyout</c> with its <c>target</c>, or a keyed <c>Memo(key, () =&gt; …)</c> with a
    /// movable factory body), returns the wrapped element's expression.
    /// </summary>
    private static bool TryGetSharedTarget(
        ExpressionSyntax root,
        SemanticModel model,
        System.Threading.CancellationToken ct,
        out ExpressionSyntax target,
        out string wrapper)
    {
        target = null!;
        wrapper = null!;
        if (root is not InvocationExpressionSyntax invocation || CalleeName(invocation) is not { } name)
            return false;

        ExpressionSyntax? candidate = null;
        if (FlyoutFactories.Contains(name))
            candidate = TargetArgument(invocation);
        else if (name == MemoFactory
                 && MemoWrapperModifierAnalyzer.TryGetMovableFactory(invocation, out _, out _, out var body))
            candidate = body;
        if (candidate is null)
            return false;

        if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol factory
            || factory.ContainingType is not { Name: FactoriesName } factories
            || factories.ContainingNamespace?.ToDisplayString() != ReactorNamespace)
            return false;
        if (name == MemoFactory
            && !(factory.ReturnType.Name == KeyedMemoTypeName
                 && factory.ReturnType.ContainingNamespace?.ToDisplayString() == ReactorCoreNamespace))
            return false;

        target = Unparenthesize(candidate);
        wrapper = name;
        return true;
    }

    private static ExpressionSyntax? TargetArgument(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation.ArgumentList.Arguments;
        foreach (var argument in arguments)
        {
            if (argument.NameColon?.Name.Identifier.ValueText == "target")
                return argument.Expression;
        }
        return arguments.Count > 0 && arguments[0].NameColon is null ? arguments[0].Expression : null;
    }

    private static string? CalleeName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        GenericNameSyntax generic => generic.Identifier.ValueText,
        MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
        _ => null,
    };

    private static bool IsTargetOfSharedWrapper(ExpressionSyntax top, SemanticModel model, System.Threading.CancellationToken ct)
    {
        for (var node = top.Parent; node is not null; node = node.Parent)
        {
            if (node is InvocationExpressionSyntax owner && owner.ArgumentList.Span.Contains(top.Span))
            {
                if (CalleeName(owner) is not { } name || !(FlyoutFactories.Contains(name) || name == MemoFactory))
                    return false;
                return TryGetSharedTarget(owner, model, ct, out var target, out _) && target == Unparenthesize(top);
            }
            if (node is StatementSyntax and not ReturnStatementSyntax and not BlockSyntax)
                return false;
        }
        return false;
    }

    // ── Syntactic gate ─────────────────────────────────────────────────────

    private static int CountCandidateNames(ExpressionSyntax top, int budget)
    {
        var count = 0;
        var expr = Unparenthesize(top);
        while (expr is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } invocation)
        {
            if (WriterNames.Contains(access.Name.Identifier.ValueText) && ++count >= budget)
                return count;
            if (access.Expression is not InvocationExpressionSyntax and not ParenthesizedExpressionSyntax)
            {
                expr = invocation;
                break;
            }
            expr = Unparenthesize(access.Expression);
        }

        if (expr is InvocationExpressionSyntax root && CalleeName(root) is { } name)
        {
            ExpressionSyntax? inner = null;
            if (FlyoutFactories.Contains(name))
                inner = TargetArgument(root);
            else if (name == MemoFactory && MemoWrapperModifierAnalyzer.TryGetMovableFactory(root, out _, out _, out var body))
                inner = body;
            if (inner is not null)
                count += CountCandidateNames(inner, budget - count);
        }
        return count;
    }

    // ── Reporting ──────────────────────────────────────────────────────────

    private static void ReportWithinSegment(List<Call> segment, SyntaxNodeAnalysisContext context)
    {
        for (var i = 0; i < segment.Count; i++)
        {
            var call = segment[i];
            if (!call.Reportable)
                continue;

            var winners = new List<Call>();
            var covered = true;
            var from = i + 1;
            foreach (var writer in call.Slots.Select(slot => LastWriter(segment, from, slot)))
            {
                if (writer is null) { covered = false; break; }
                if (!winners.Contains(writer))
                    winners.Add(writer);
            }
            if (!covered || winners.Count == 0)
                continue;

            call.Reported = true;
            Report(context, call, winners, SameChainPhrase, SameChainAdvice);
        }
    }

    private static void ReportAcrossLayers(List<Layer> stack, SyntaxNodeAnalysisContext context)
    {
        for (var layerIndex = 0; layerIndex < stack.Count - 1; layerIndex++)
        {
            var calls = stack[layerIndex].Calls;
            for (var i = 0; i < calls.Count; i++)
            {
                var call = calls[i];
                if (!call.Reportable || call.Reported
                    || System.Array.IndexOf(call.Slots, ThemeSlot) >= 0
                    || call.Slots.Any(CompositionSlots.Contains))
                    continue;

                var winners = new List<Call>();
                string? winnerWrapper = null;
                var covered = true;
                foreach (var slot in call.Slots)
                {
                    if (LastWriter(calls, i + 1, slot) is { } sameLayer)
                    {
                        if (!winners.Contains(sameLayer))
                            winners.Add(sameLayer);
                        continue;
                    }

                    // The nearest layer above that replaces the slot decides what a callback below it
                    // sees; the outermost one is the value that shows.
                    var nearest = -1;
                    Call? outermost = null;
                    for (var j = layerIndex + 1; j < stack.Count; j++)
                    {
                        if (WriterOf(stack[j].Calls, slot) is not { } writer)
                            continue;
                        if (nearest < 0)
                            nearest = j;
                        outermost = writer;
                        winnerWrapper = stack[j].Wrapper;
                    }
                    // Observers below the nearest replacing layer see the earlier value, and so does an
                    // animation on that layer, which starts from what it finds on the control.
                    if (outermost is null || AnyObserved(stack, layerIndex, nearest) || stack[nearest].Animated)
                    {
                        covered = false;
                        break;
                    }
                    if (!winners.Contains(outermost))
                        winners.Add(outermost);
                }
                if (!covered || winnerWrapper is null)
                    continue;

                call.Reported = true;
                Report(context, call, winners,
                    $"on the enclosing '{winnerWrapper}(...)', which shares this control and wins",
                    winnerWrapper == MemoFactory ? MemoAdvice : WrapperAdvice);
            }
        }
    }

    /// <summary>The last call in <paramref name="calls"/> that replaces <paramref name="slot"/>, an inline edge counting its family's physical value.</summary>
    private static Call? WriterOf(List<Call> calls, string slot) =>
        LastWriter(calls, 0, slot)
        ?? (PhysicalOfInlineEdge.TryGetValue(slot, out var physical) ? LastWriter(calls, 0, physical) : null);

    private static bool AnyObserved(List<Layer> stack, int from, int to)
    {
        for (var k = from; k < to; k++)
        {
            if (stack[k].Observed)
                return true;
        }
        return false;
    }

    private static Call? LastWriter(List<Call> calls, int from, string slot)
    {
        for (var k = calls.Count - 1; k >= from; k--)
        {
            if (!calls[k].MayPassNull && System.Array.IndexOf(calls[k].Slots, slot) >= 0)
                return calls[k];
        }
        return null;
    }

    private static void Report(SyntaxNodeAnalysisContext context, Call dead, List<Call> winners, string where, string advice)
    {
        var span = TextSpan.FromBounds(dead.Access.OperatorToken.SpanStart, dead.Node.Span.End);
        context.ReportDiagnostic(Diagnostic.Create(
            Rule,
            Location.Create(dead.Node.SyntaxTree, span),
            CallText(dead.Node, dead.Access),
            QuotedList(winners.OrderBy(w => w.Node.SpanStart).Select(w => CallText(w.Node, w.Access)).ToList()),
            where,
            advice));
    }

    /// <summary><c>'a'</c>, <c>'a' and 'b'</c>, <c>'a', 'b' and 'c'</c>.</summary>
    internal static string QuotedList(IReadOnlyList<string> items)
    {
        var quoted = items.Select(i => "'" + i + "'").ToList();
        return quoted.Count == 1
            ? quoted[0]
            : string.Join(", ", quoted.Take(quoted.Count - 1)) + " and " + quoted[quoted.Count - 1];
    }

    private const int MaxCallText = 40;

    private static readonly char[] LineBreaks = { '\r', '\n', '\u2028', '\u2029', '\u0085' };

    /// <summary>
    /// <c>.Name(args)</c> on one line. An argument whose literal spans lines shows as <c>...</c>.
    /// Past 40 characters the leading arguments give way to <c>...</c> first, then the start of what
    /// remains, so the end of the call (usually the value that differs) stays visible.
    /// </summary>
    internal static string CallText(InvocationExpressionSyntax invocation, MemberAccessExpressionSyntax access)
    {
        var name = "." + access.Name.Identifier.ValueText;
        var arguments = invocation.ArgumentList.Arguments
            .Select(a => OneLine(a) is var line && line.IndexOfAny(LineBreaks) < 0 ? line : "...")
            .ToList();
        var full = name + "(" + string.Join(", ", arguments) + ")";
        if (full.Length <= MaxCallText)
            return full;

        for (var skip = 1; skip < arguments.Count; skip++)
        {
            var shorter = name + "(..., " + string.Join(", ", arguments.Skip(skip)) + ")";
            if (shorter.Length <= MaxCallText)
                return shorter;
        }

        var inner = string.Join(", ", arguments);
        var keep = System.Math.Max(8, MaxCallText - name.Length - 5);
        return name + "(..." + (inner.Length <= keep ? inner : inner.Substring(inner.Length - keep)) + ")";
    }

    /// <summary>The node's tokens on one line: trivia between them becomes one space, and token text, string literals included, is kept as written.</summary>
    internal static string OneLine(SyntaxNode node)
    {
        var result = new StringBuilder();
        SyntaxToken previous = default;
        foreach (var token in node.DescendantTokens())
        {
            var spaced = previous != default && (previous.HasTrailingTrivia || token.HasLeadingTrivia);
            if (spaced
                && previous.Text is not "(" and not "["
                && token.Text is not ")" and not "]" and not ",")
                result.Append(' ');
            result.Append(token.Text);
            previous = token;
        }
        return result.ToString();
    }
}
