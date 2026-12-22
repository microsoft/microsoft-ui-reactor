using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Microsoft.UI.Reactor.Analyzers;

/// <summary>
/// Render-purity rules (issue #1924). Code that changes data it doesn't own, or reads shared
/// mutable data during render, used to refresh because a setter also re-rendered the component's
/// ancestors. Since a setter re-renders only its own component (issue #1921), it doesn't.
/// These rules point at that code.
/// <list type="bullet">
/// <item><description><c>REACTOR_STATE_002</c> — a component mutates an object it received
///   through <c>Props</c>.</description></item>
/// <item><description><c>REACTOR_STATE_003</c> — a handler mutates a shared object (a static
///   another component reads during render, or a context value) in place and then calls a setter
///   for other state.</description></item>
/// <item><description><c>REACTOR_STATE_004</c> — render reads a static that is changed
///   elsewhere.</description></item>
/// <item><description><c>REACTOR_STATE_005</c> — a component field is read during render and
///   changed in a handler or effect, so it's state the reconciler never sees.</description></item>
/// <item><description><c>REACTOR_STATE_006</c> — a propless component's <c>ShouldUpdate()</c>
///   always returns <c>true</c>.</description></item>
/// <item><description><c>REACTOR_STATE_007</c> — a local is written by a handler and read during
///   render.</description></item>
/// <item><description><c>REACTOR_STATE_008</c> — a <c>Component&lt;TProps&gt;</c> overrides the
///   parameterless <c>ShouldUpdate()</c>, which the reconciler never calls for it.</description></item>
/// </list>
/// </summary>
/// <remarks>
/// <para>
/// Every rule is bound to symbols, never to names alone. "Render time" means the body of a
/// <c>Component.Render</c> override or of an inline render function (a lambda taking a
/// <c>RenderContext</c> and returning an <c>Element</c>), seen through builder lambdas that return
/// an <c>Element</c> (<c>ForEach</c>, <c>Select</c>) and through <c>WithAnimation</c> and
/// <c>Animate</c>, which run their callback on the spot. A "handler" is a lambda that returns
/// <c>void</c>, a task or an <c>Action</c> and is passed straight to a Reactor API (an event
/// callback, a modifier, <c>UseEffect</c>), or a lambda subscribed to an event with <c>+=</c>.
/// Any other lambda in between makes the timing unknown and the rules stay quiet.
/// </para>
/// <para>
/// <c>REACTOR_STATE_003</c> and <c>REACTOR_STATE_004</c> need to see the whole compilation (who
/// reads a static during render, and who changes it), so they report when the compilation ends.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RenderPurityAnalyzer : DiagnosticAnalyzer
{
    public const string PropsMutationId = "REACTOR_STATE_002";
    public const string SharedMutationId = "REACTOR_STATE_003";
    public const string MutableStaticReadId = "REACTOR_STATE_004";
    public const string FieldAsStateId = "REACTOR_STATE_005";
    public const string AlwaysShouldUpdateId = "REACTOR_STATE_006";
    public const string CapturedLocalWriteId = "REACTOR_STATE_007";
    public const string DeadShouldUpdateId = "REACTOR_STATE_008";

    private const string Category = "Reactor.State";

    private static readonly DiagnosticDescriptor PropsMutationRule = new(
        PropsMutationId,
        "Component mutates its props",
        "'{0}' changes an object received through Props, which belongs to the parent. The change schedules no render, so the parent and other components that read it show the old value until something else re-renders them. {1}.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Props are a read-only snapshot owned by the parent. Adding to, removing from or assigning into an object reached through Props changes the parent's data behind its back. Nothing schedules a render for the parent or the other components that read the same object, and a setter in this component is for this component's own state. In a handler, raise the change to the owner with a callback in the props, or copy the value into this component's state. During render, work on a copy.");

    private static readonly DiagnosticDescriptor SharedMutationRule = new(
        SharedMutationId,
        "Shared object mutated before an unrelated setter",
        "'{0}' is changed in place and then '{1}' is called. The change schedules no render, and a setter re-renders only its own component, so {2} can keep showing the old value. {3}.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A handler that changes a static object another component reads during render, or a context value, and then calls a setter for some other piece of state relies on that setter re-rendering the reader. A setter re-renders only the component that owns it, so the reader can keep showing the old value. Keep the data in state or a context and replace it with a new value, or expose it through an observable that the reader subscribes to.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor MutableStaticReadRule = new(
        MutableStaticReadId,
        "Render reads a static that changes",
        "Render reads '{0}', which is changed elsewhere. Changing a static doesn't re-render anything, so this output can go stale. Keep the value in state, provide it through a context, or wrap an observable source with UseObservable.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "Render must be a pure function of props, state and context. A static that some other code assigns, or whose object some other code changes in place, is invisible to the reconciler: changing it schedules no render, and a render triggered elsewhere may skip this component. Statics that are only set in their initializer or a static constructor are not reported, nor are values passed straight to a hook such as UseObservable.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor FieldAsStateRule = new(
        FieldAsStateId,
        "Component field used as state",
        "Field '{0}' is read during render and changed in {1}. Reactor doesn't track fields, so the change only shows up when something else re-renders this component. Keep it in UseState, or in UseRef if it shouldn't affect the output.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A component field that render reads and a handler, effect or callback writes is state the reconciler never sees. Writing it schedules no render, so the output only catches up when an unrelated state change re-renders this component. Hold it with UseState so the write re-renders, or with UseRef when the value shouldn't affect the output.");

    private static readonly DiagnosticDescriptor AlwaysShouldUpdateRule = new(
        AlwaysShouldUpdateId,
        "ShouldUpdate() always returns true",
        "'{0}' overrides ShouldUpdate() to always return true, so it skips its update check and re-renders whenever its parent's render reaches it. UseContext already re-renders it when a context value changes. Move any other shared data it reads into state, a context or an observable, then remove the override.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "The usual reason to make a propless component re-render with its parent is a value it reads implicitly. Context reads through UseContext are tracked, so they don't need it. Anything else it reads should be state, a context or an observable, so the component re-renders when that value changes rather than whenever its parent happens to.");

    private static readonly DiagnosticDescriptor CapturedLocalWriteRule = new(
        CapturedLocalWriteId,
        "Local written by a handler and read during render",
        "'{0}' is a local that this handler changes and render reads. {1} {2}.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A local captured by an event handler, effect or callback and read during render behaves like state, but writing it schedules no render. A local declared in the render body is also declared again on the next render, which starts from its initial value. Hold it with UseState, or with UseRef when it shouldn't affect the output.");

    private static readonly DiagnosticDescriptor DeadShouldUpdateRule = new(
        DeadShouldUpdateId,
        "ShouldUpdate() is never called on a component with props",
        "'{0}' is a Component<{1}>, so Reactor calls ShouldUpdate(oldProps, newProps) and never this parameterless override. {3} ShouldUpdate({2} oldProps, {2} newProps) instead.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "The reconciler decides whether a Component<TProps> re-renders with its parent by calling ShouldUpdate(oldProps, newProps). The parameterless ShouldUpdate() is consulted only for propless components, so overriding it on a component with props has no effect.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(
            PropsMutationRule, SharedMutationRule, MutableStaticReadRule, FieldAsStateRule,
            AlwaysShouldUpdateRule, CapturedLocalWriteRule, DeadShouldUpdateRule);

    // In-place mutators on a mutable collection. Methods that return a new collection
    // (ImmutableList.Add) are excluded by the receiver check, not by name.
    private static readonly ImmutableHashSet<string> Mutators = ImmutableHashSet.Create(
        "Add", "AddRange", "Insert", "InsertRange", "Remove", "RemoveAt", "RemoveAll", "RemoveRange",
        "Clear", "Sort", "Reverse", "Push", "Pop", "Enqueue", "Dequeue", "TryAdd", "TryRemove",
        "TryPop", "TryDequeue", "AddOrUpdate", "GetOrAdd", "UnionWith", "ExceptWith", "IntersectWith",
        "SymmetricExceptWith", "Move", "AddFirst", "AddLast", "AddBefore", "AddAfter", "RemoveFirst",
        "RemoveLast");

    private static readonly ImmutableHashSet<string> StatePairHooks =
        ImmutableHashSet.Create("UseState", "UsePersisted", "UseReducer");

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(OnCompilationStart);
    }

    private static void OnCompilationStart(CompilationStartAnalysisContext context)
    {
        var symbols = KnownSymbols.Create(context.Compilation);
        if (symbols is null)
            return;

        var state = new CompilationState(symbols);
        context.RegisterSymbolStartAction(typeContext => OnTypeStart(typeContext, state), SymbolKind.NamedType);
        context.RegisterSymbolAction(methodContext => AnalyzeShouldUpdate(methodContext, symbols), SymbolKind.Method);
        context.RegisterCompilationEndAction(state.ReportCompilationEnd);
    }

    // ────────────────────────────────────────────────────────────
    // Per-type analysis
    // ────────────────────────────────────────────────────────────

    private static void OnTypeStart(SymbolStartAnalysisContext context, CompilationState state)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        var typeState = new TypeState(type, state.Symbols.IsComponent(type));

        context.RegisterOperationAction(
            c => AnalyzeMutation(c, state, typeState),
            OperationKind.Invocation, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment,
            OperationKind.CoalesceAssignment, OperationKind.Increment, OperationKind.Decrement);
        context.RegisterOperationAction(c => AnalyzeMemberRead(c, state, typeState), OperationKind.FieldReference, OperationKind.PropertyReference);
        context.RegisterOperationAction(c => AnalyzeLocalReference(c, state, typeState), OperationKind.LocalReference);
        context.RegisterOperationAction(c => AnalyzeMethodGroup(c, state, typeState), OperationKind.MethodReference);
        context.RegisterSymbolEndAction(c => typeState.Report(c));
    }

    /// <summary>
    /// In-place mutations (REACTOR_STATE_002, _003), static assignments (feeding _004) and writes to a
    /// component's own fields (_005).
    /// </summary>
    private static void AnalyzeMutation(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var operation = context.Operation;
        var symbols = state.Symbols;
        var ct = context.CancellationToken;
        var model = operation.SemanticModel!;

        // A direct write to a field or property: `x = v`, `x += v`, `x ??= v`, `x++`.
        var target = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            _ => null,
        };
        if (target is not null)
            RecordDirectWrite(target, operation, state, typeState, ct);

        // Only a write through a value-type receiver (`_box.Position.X = 1`) walks struct fields, so
        // other operations don't allocate the list.
        var structPath = target is not null
            && Unwrap(target) is IFieldReferenceOperation { Instance.Type.IsValueType: true } or IPropertyReferenceOperation { Instance.Type.IsValueType: true }
                ? new List<string>()
                : null;
        var instance = GetMutatedInstance(operation, symbols, structPath);
        if (instance is null)
            return;

        var path = new List<string>();
        var root = ResolveRoot(instance, state, ct, path);
        if (structPath is not null)
            path.AddRange(structPath);
        switch (root.Kind)
        {
            case RootKind.Props:
                var advice = state.Classify(operation.Syntax, model, ct).Kind == ContextKind.Render
                    ? $"Render shouldn't change it, so work on a copy of '{Collapse(instance.Syntax.ToString())}' instead"
                    : "Ask the parent to make the change through a callback in the props, or copy the value into state";
                context.ReportDiagnostic(Diagnostic.Create(
                    PropsMutationRule, operation.Syntax.GetLocation(), DescribeTarget(operation, instance), advice));
                break;

            case RootKind.Static:
            case RootKind.Context:
                var where = state.Classify(operation.Syntax, model, ct);
                if (root.Kind == RootKind.Static && where.Kind != ContextKind.Render && !IsInStaticConstructor(operation))
                    state.RecordStaticChange(root.Symbol!);
                // A setter that passes the mutated object back is HOOKS_010's problem, so look past it.
                if (where.Kind == ContextKind.Deferred
                    && state.FindSetterAfter(operation.Syntax, where.Boundary!, model, ct,
                        accept: s => !SetterHoldsRoot(s, root, path, state, model, ct)) is { } setter)
                {
                    // `cart.Owner = x` changes Owner, not the whole cart.
                    if (Unwrap(target ?? operation) is IPropertyReferenceOperation { Property.IsIndexer: false } assigned)
                        path.Add(assigned.Property.Name);
                    else if (Unwrap(target ?? operation) is IFieldReferenceOperation assignedField)
                        path.Add(assignedField.Field.Name);
                    state.RecordSharedMutation(new SharedMutation(
                        root.Kind == RootKind.Static ? root.Symbol : null,
                        path,
                        operation.Syntax.GetLocation(),
                        typeState.Type,
                        DescribeTarget(operation, instance),
                        setter.Name,
                        setter.Owner));
                }
                break;

            case RootKind.ThisField when typeState.IsComponent:
                // `_items.Add(x)`, or `_cart.Items.Add(x)`, changes what the field shows as surely as
                // an assignment does. _cart.Owner = x changes Owner, not what reads _cart.Items see.
                if (Unwrap(target ?? operation) is IPropertyReferenceOperation { Property.IsIndexer: false } member)
                    path.Add(member.Property.Name);
                else if (Unwrap(target ?? operation) is IFieldReferenceOperation memberField)
                    path.Add(memberField.Field.Name);
                RecordFieldWrite((IFieldSymbol)root.Symbol!, path, operation, state, typeState, ct);
                break;
        }
    }

    /// <summary>
    /// Whether the setter passes back the mutated object itself, or an object that contains it
    /// (<c>setCart(Store.Cart)</c> after <c>Store.Cart.Items.Add(x)</c>). That isn't an unrelated
    /// setter; it's the same-reference problem <c>REACTOR_HOOKS_010</c> describes. A value read off
    /// the object (<c>setTotal(Store.Cart.Items.Count)</c>) is a separate slot and doesn't count.
    /// </summary>
    private static bool SetterHoldsRoot(Setter setter, Root root, List<string> mutationPath, CompilationState state, SemanticModel model, CancellationToken ct)
    {
        if (!setter.TakesNextState || root.Kind is not (RootKind.Static or RootKind.Context) || setter.Call.ArgumentList.Arguments.Count != 1)
            return false;
        if (model.GetOperation(setter.Call.ArgumentList.Arguments[0].Expression, ct) is not { } argument)
            return false;
        var argumentPath = new List<string>();
        var argumentRoot = ResolveRoot(argument, state, ct, argumentPath);
        if (argumentRoot.Kind != root.Kind)
            return false;
        var sameRoot = root.Kind == RootKind.Static
            ? SameStatic(argumentRoot.Symbol!, root.Symbol!)
            : argumentRoot.Origin == root.Origin;
        return sameRoot
            && argumentPath.Count <= mutationPath.Count
            && argumentPath.SequenceEqual(mutationPath.Take(argumentPath.Count));
    }

    private static void RecordDirectWrite(IOperation target, IOperation write, CompilationState state, TypeState typeState, CancellationToken ct)
    {
        target = Unwrap(target);
        switch (target)
        {
            case IFieldReferenceOperation { Field: { IsStatic: true, IsConst: false } field }:
                if (!IsInStaticConstructor(write) && state.Classify(write.Syntax, write.SemanticModel!, ct).Kind != ContextKind.Render)
                    state.RecordStaticChange(field);
                break;
            case IPropertyReferenceOperation { Property: { IsStatic: true } property }:
                if (!IsInStaticConstructor(write) && state.Classify(write.Syntax, write.SemanticModel!, ct).Kind != ContextKind.Render)
                    state.RecordStaticChange(property);
                break;
            case IFieldReferenceOperation { Field.IsStatic: false } field when typeState.IsComponent && StructFieldOwner(field) is { } owner:
                // _count = 1, or _point.X = 1 through a struct field, which writes _point itself.
                RecordFieldWrite(owner, new List<string>(), write, state, typeState, ct);
                break;
        }
    }

    /// <summary>
    /// The component field a field write lands in: the field itself when it's read off <c>this</c>,
    /// or the <c>this</c> field at the end of a chain of struct fields (<c>_point.X</c> writes
    /// <c>_point</c>). Anything else (a class instance, a property's by-value copy) isn't one.
    /// </summary>
    private static IFieldSymbol? StructFieldOwner(IFieldReferenceOperation field)
    {
        var current = field;
        while (true)
        {
            switch (Unwrap(current.Instance!))
            {
                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                    return current.Field;
                case IFieldReferenceOperation { Field.IsStatic: false, Type.IsValueType: true } inner:
                    current = inner;
                    continue;
                default:
                    return null;
            }
        }
    }

    private static void RecordFieldWrite(IFieldSymbol field, List<string> path, IOperation write, CompilationState state, TypeState typeState, CancellationToken ct)
    {
        if (!SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, typeState.Type.OriginalDefinition))
            return;

        var model = write.SemanticModel!;
        var where = state.Classify(write.Syntax, model, ct);
        switch (where.Kind)
        {
            case ContextKind.Deferred:
                // A handler that always calls a setter afterwards re-renders the setter's owner: the
                // whole component (and the RenderEachTime functions it rebuilds, but not a Memo whose
                // deps didn't change), or one inline render function. Report decides whether that
                // covers every place render reads the field.
                var setters = new List<Setter>();
                state.FindSetterAfter(write.Syntax, where.Boundary!, model, ct, mustAlwaysRun: true, accept: s => { setters.Add(s); return false; });
                typeState.RecordFieldDeferredWrite(field, IsEffect(where.Boundary!, model, ct) ? "an effect" : "a handler", write.Syntax.GetLocation(), path, setters.Select(s => s.Owner).ToList());
                break;
            case ContextKind.Method:
                typeState.RecordFieldMethodWrite(field, where.Method!, write.Syntax.GetLocation(), path);
                break;
        }
    }

    /// <summary>Render-time reads of statics (REACTOR_STATE_003, _004) and of a component's own fields (_005).</summary>
    private static void AnalyzeMemberRead(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var operation = context.Operation;
        if (IsWriteTarget(operation) || IsInNameof(operation))
            return;

        ISymbol? member;
        bool isStatic;
        switch (operation)
        {
            case IFieldReferenceOperation { Field: { IsConst: false, IsImplicitlyDeclared: false } field }:
                member = field;
                isStatic = field.IsStatic;
                break;
            case IPropertyReferenceOperation { Property: { IsStatic: true } property }:
                member = property;
                isStatic = true;
                break;
            default:
                return;
        }

        if (isStatic)
        {
            if (!member.Locations.Any(l => l.IsInSource) || state.Symbols.IsContextType(GetMemberType(member)))
                return;
            var where = state.Classify(operation.Syntax, operation.SemanticModel!, context.CancellationToken);
            if (where.Kind != ContextKind.Render)
                return;
            state.RecordStaticRead(new StaticRead(
                member, ReadPath(operation), operation.Syntax.GetLocation(), typeState.Type, where.Boundary!, IsHookArgument(operation, state.Symbols),
                state.RebuiltWithClass(where.Boundary, operation.SemanticModel!, context.CancellationToken)));
            return;
        }

        if (!typeState.IsComponent
            || ((IFieldReferenceOperation)operation).Instance is not IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }
            || !SymbolEqualityComparer.Default.Equals(member.ContainingType.OriginalDefinition, typeState.Type.OriginalDefinition))
            return;
        // `_items.Add(x)` is a write, not a read (AnalyzeMutation records it), and `UseState(_x)` hands
        // the value to a hook rather than rendering it.
        if (operation.Parent is IInvocationOperation invocation && invocation.Instance == operation && GetMutatedInstance(invocation, state.Symbols) is not null)
            return;
        if (IsHookArgument(operation, state.Symbols))
            return;
        var readAt = state.Classify(operation.Syntax, operation.SemanticModel!, context.CancellationToken);
        if (readAt.Kind != ContextKind.Render)
            return;
        var readOwner = readAt.Boundary as AnonymousFunctionExpressionSyntax;
        typeState.RecordFieldRenderRead((IFieldSymbol)member, new FieldRead(readOwner, state.RebuiltWithClass(readOwner, operation.SemanticModel!, context.CancellationToken), ReadPath(operation)));
    }

    /// <summary>
    /// The members read off a static, outermost last: <c>Store.Cart.Items.Count</c> reads <c>Items</c>,
    /// <c>Count</c> of <c>Cart</c>. Conditional access, array elements and indexers are followed
    /// without adding a segment, so <c>Store.Carts[0]?.Owner</c> still reads <c>Owner</c>.
    /// </summary>
    private static List<string> ReadPath(IOperation read)
    {
        var path = new List<string>();
        var current = read;
        while (true)
        {
            switch (current.Parent)
            {
                case IPropertyReferenceOperation property when property.Instance == current:
                    if (!property.Property.IsIndexer)
                        path.Add(property.Property.Name);
                    current = property;
                    continue;
                case IFieldReferenceOperation field when field.Instance == current:
                    path.Add(field.Field.Name);
                    current = field;
                    continue;
                case IArrayElementReferenceOperation element when element.ArrayReference == current:
                    current = element;
                    continue;
                case IConversionOperation { IsImplicit: true } conversion:
                    current = conversion;
                    continue;
                case IConditionalAccessOperation access when access.Operation == current:
                    var instance = access.WhenNotNull.DescendantsAndSelf().OfType<IConditionalAccessInstanceOperation>().FirstOrDefault();
                    if (instance is null)
                        return path;
                    current = instance;
                    continue;
                default:
                    return path;
            }
        }
    }

    /// <summary>REACTOR_STATE_007: a local that a handler writes and render reads.</summary>
    private static void AnalyzeLocalReference(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var reference = (ILocalReferenceOperation)context.Operation;
        if (IsInNameof(reference))
            return;
        var local = reference.Local;
        var ct = context.CancellationToken;
        var model = reference.SemanticModel!;

        var where = state.Classify(reference.Syntax, model, ct);
        if (where.Kind == ContextKind.Render)
        {
            // Seeding a fresh list (`items.Add("initial")`) isn't a read of what render shows.
            if (!IsWriteTarget(reference) && !IsMutatorReceiver(reference, state.Symbols) && !IsElementWriteReceiver(reference))
                typeState.RecordLocalRenderRead(local);
            return;
        }
        if (where.Kind != ContextKind.Deferred)
            return;

        // `items.Add(x)` or `labels[0] = x` only counts when the local holds a collection render
        // created itself, which the next render throws away. One that aliases Props, a static or
        // state is someone else's object, and the other rules cover it.
        bool isWrite = IsWriteTarget(reference)
            || ((IsMutatorReceiver(reference, state.Symbols) || IsElementWriteReceiver(reference))
                && state.HoldsOnlyFreshAllocations(local, model, ct));
        if (!isWrite)
            return;

        // A local declared inside the handler is the handler's own, not captured state.
        var declaration = local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct);
        if (declaration is null || where.Boundary!.Span.Contains(declaration.Span))
            return;

        var advice = state.StateSetterFor(local, model, ct) is { } setter
            ? $"It holds a hook's current value, so call '{setter}' instead"
            : "Keep it in UseState, or in UseRef if it shouldn't affect the output";
        // A local declared in the render body is declared again on the next render; one captured from
        // outside it (a helper that builds a RenderEachTime or Memo) keeps its value but still
        // schedules nothing.
        var effect = state.Classify(declaration, model, ct).Kind == ContextKind.Render
            ? "Changing it doesn't re-render, and the next render starts again from its initial value."
            : "Changing it doesn't schedule a render, so the output only catches up when something else re-renders it.";
        typeState.RecordLocalHandlerWrite(local, reference.Syntax.GetLocation(), effect, advice);
    }

    private static bool IsMutatorReceiver(ILocalReferenceOperation reference, KnownSymbols symbols)
        => reference.Parent is IInvocationOperation invocation && invocation.Instance == reference
            && GetMutatedInstance(invocation, symbols) is not null;

    /// <summary>Whether the local is the collection in an element write: <c>labels[0] = x</c>, <c>map[k] += 1</c>.</summary>
    private static bool IsElementWriteReceiver(ILocalReferenceOperation reference)
        => reference.Parent switch
        {
            IArrayElementReferenceOperation element when element.ArrayReference == reference => IsWriteTarget(element),
            IPropertyReferenceOperation { Property.IsIndexer: true } indexer when indexer.Instance == reference => IsWriteTarget(indexer),
            _ => false,
        };

    /// <summary>
    /// A method group passed straight to a Reactor API as a void/task callback, or subscribed to an
    /// event with <c>+=</c>, runs as a handler (REACTOR_STATE_005). One that returns a value (<c>UseMemo(Build)</c>, <c>ForEach(items, Row)</c>)
    /// runs during render.
    /// </summary>
    private static void AnalyzeMethodGroup(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var reference = (IMethodReferenceOperation)context.Operation;
        if (!state.Symbols.IsDeferredReturn(reference.Method))
            return;
        // other.Increment changes another instance's fields, not this one's.
        if (reference.Instance is not (null or IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }))
            return;
        IOperation current = reference;
        while (current.Parent is IDelegateCreationOperation or IConversionOperation)
            current = current.Parent;
        if ((current.Parent is IArgumentOperation { Parent: { } call } argument && IsReactorCall(call) && !IsSynchronousCallback(call) && !IsStoredValueArgument(argument))
            || (current.Parent is IEventAssignmentOperation { Adds: true } subscription && subscription.HandlerValue == current))
            typeState.RecordHandlerMethod(reference.Method);
    }

    // ────────────────────────────────────────────────────────────
    // REACTOR_STATE_006 / _008 — ShouldUpdate() overrides
    // ────────────────────────────────────────────────────────────

    private static void AnalyzeShouldUpdate(SymbolAnalysisContext context, KnownSymbols symbols)
    {
        var method = (IMethodSymbol)context.Symbol;
        if (method.Name != "ShouldUpdate" || method.Parameters.Length != 0 || !method.IsOverride)
            return;
        if (symbols.ShouldUpdate is null || !Overrides(method, symbols.ShouldUpdate))
            return;

        var location = method.Locations.FirstOrDefault() ?? Location.None;
        var type = method.ContainingType;
        if (symbols.PropsTypeOf(type) is { } propsType)
        {
            // A props-aware override that calls ShouldUpdate() itself does run this one.
            var propsOverride = FindPropsOverride(type, symbols, context.CancellationToken);
            if (propsOverride.Forwards)
                return;
            var props = propsType.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
            // The base is ShouldUpdate(TProps?, TProps?) on an unconstrained TProps, so a value type
            // or an already nullable type takes no extra '?'.
            var parameter = propsType.IsValueType || propsType.NullableAnnotation == NullableAnnotation.Annotated ? props : props + "?";
            var verb = propsOverride.Exists ? "Move this logic into" : "Override";
            context.ReportDiagnostic(Diagnostic.Create(DeadShouldUpdateRule, location, type.Name, props, parameter, verb));
            return;
        }

        if (AlwaysReturnsTrue(method, context.CancellationToken))
            context.ReportDiagnostic(Diagnostic.Create(AlwaysShouldUpdateRule, location, type.Name));
    }

    /// <summary>
    /// Whether <paramref name="type"/> (or a base declared in source) overrides the props-aware
    /// <c>ShouldUpdate(oldProps, newProps)</c>, and whether the override the reconciler actually calls
    /// reaches the parameterless one: by calling it, or by calling <c>base.ShouldUpdate(oldProps,
    /// newProps)</c> on a base override that does. An override that does neither hides the bases.
    /// </summary>
    private static (bool Exists, bool Forwards) FindPropsOverride(INamedTypeSymbol type, KnownSymbols symbols, CancellationToken ct)
    {
        bool exists = false;
        for (var current = type; current is not null && !SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, symbols.ComponentOfT); current = current.BaseType)
        {
            var member = current.GetMembers("ShouldUpdate").OfType<IMethodSymbol>()
                .FirstOrDefault(m => m.IsOverride && symbols.PropsShouldUpdate is not null && Overrides(m, symbols.PropsShouldUpdate));
            if (member is null)
                continue;
            exists = true;
            // A body we can't see (a referenced library) may forward, so don't call the override dead.
            if (member.DeclaringSyntaxReferences.Length == 0)
                return (true, true);
            var calls = member.DeclaringSyntaxReferences
                .Select(r => r.GetSyntax(ct))
                .SelectMany(s => s.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .ToList();
            if (calls.Any(call => call.ArgumentList.Arguments.Count == 0
                    && call.Expression is IdentifierNameSyntax { Identifier.ValueText: "ShouldUpdate" }
                        or MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ShouldUpdate", Expression: ThisExpressionSyntax }))
                return (true, true);
            var callsBase = calls.Any(call => call.ArgumentList.Arguments.Count == 2
                && call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ShouldUpdate", Expression: BaseExpressionSyntax });
            if (!callsBase)
                return (true, false);
        }
        return (exists, false);
    }
    private static bool AlwaysReturnsTrue(IMethodSymbol method, CancellationToken ct)
    {
        foreach (var declaration in method.DeclaringSyntaxReferences.Select(r => r.GetSyntax(ct)).OfType<MethodDeclarationSyntax>())
        {
            var returned = declaration.ExpressionBody?.Expression
                ?? (declaration.Body is { Statements: { Count: 1 } statements } && statements[0] is ReturnStatementSyntax ret ? ret.Expression : null);
            while (returned is ParenthesizedExpressionSyntax parenthesized)
                returned = parenthesized.Expression;
            return returned is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.TrueLiteralExpression);
        }
        return false;
    }

    // ────────────────────────────────────────────────────────────
    // Mutation and root helpers
    // ────────────────────────────────────────────────────────────

    /// <summary>
    /// The object an operation changes in place, or <see langword="null"/>: the receiver of a mutator
    /// on a mutable collection (<c>x.Items.Add(v)</c> → <c>x.Items</c>), or the object whose member or
    /// element is assigned (<c>x.Name = v</c> → <c>x</c>, <c>x.Items[i] = v</c> → <c>x.Items</c>).
    /// Writes to the containing type's own members, value types, and observable objects (which tell
    /// their subscribers) don't count, and neither do Reactor's own types such as <c>Ref&lt;T&gt;</c>.
    /// </summary>
    private static IOperation? GetMutatedInstance(IOperation operation, KnownSymbols symbols, List<string>? structPath = null)
    {
        IOperation? instance;
        switch (operation)
        {
            case IInvocationOperation invocation:
                if (invocation.Instance is null || invocation.TargetMethod.IsStatic || !Mutators.Contains(invocation.TargetMethod.Name))
                    return null;
                if (!symbols.IsMutableCollection(invocation.Instance.Type))
                    return null;
                instance = invocation.Instance;
                break;

            case IAssignmentOperation or IIncrementOrDecrementOperation:
                var target = Unwrap(operation is IAssignmentOperation assignment
                    ? assignment.Target
                    : ((IIncrementOrDecrementOperation)operation).Target);
                instance = target switch
                {
                    IFieldReferenceOperation { Field.IsStatic: false } field => field.Instance,
                    IPropertyReferenceOperation { Property.IsStatic: false } property => property.Instance,
                    IArrayElementReferenceOperation element => element.ArrayReference,
                    _ => null,
                };
                break;

            default:
                return null;
        }

        if (instance is null || Unwrap(instance) is IInstanceReferenceOperation)
            return null;
        // `points[0].X = 1` on an array of structs, or `box.Position.X = 1` through a struct field,
        // writes the owner's storage, not a copy. A struct read through a property is a copy.
        while (instance.Type is { IsValueType: true })
        {
            switch (Unwrap(instance))
            {
                case IArrayElementReferenceOperation element:
                    instance = element.ArrayReference;
                    continue;
                case IFieldReferenceOperation { Field.IsStatic: false, Instance: { } owner } structField:
                    // Keep the struct field's name, so _cart.Position.X still reads as Position.X.
                    structPath?.Insert(0, structField.Field.Name);
                    instance = owner;
                    continue;
            }
            break;
        }
        if (Unwrap(instance) is IInstanceReferenceOperation)
            return null;
        var type = instance.Type;
        if (type is null || type.IsValueType || symbols.IsObservable(type) || symbols.IsReactorType(type))
            return null;
        return instance;
    }

    private enum RootKind { Other, Props, Static, Context, ThisField }

    private readonly struct Root
    {
        public Root(RootKind kind, ISymbol? symbol, SyntaxNode? origin = null)
        {
            Kind = kind;
            Symbol = symbol;
            Origin = origin;
        }

        public RootKind Kind { get; }
        public ISymbol? Symbol { get; }

        /// <summary>For a context value, the <c>UseContext</c> call it came from.</summary>
        public SyntaxNode? Origin { get; }
    }

    /// <summary>
    /// Walks a member/element access chain down to what it starts from: <c>Props</c>, a static
    /// member, a <c>UseContext</c> result, or one of the containing type's fields. Follows a local
    /// that is only ever assigned one value (or a <c>foreach</c> variable) to that value, a few hops
    /// deep, so <c>var items = Props.Items; items.Add(x);</c> still reaches <c>Props</c>. A property
    /// with a hand-written getter stops the walk, since it can return a copy. <paramref name="path"/>
    /// collects the members walked through below the root, outermost last.
    /// </summary>
    private static Root ResolveRoot(IOperation operation, CompilationState state, CancellationToken ct, List<string> path)
    {
        var symbols = state.Symbols;
        int aliasHops = 0;
        var current = operation;
        while (true)
        {
            current = Unwrap(current);
            switch (current)
            {
                case IPropertyReferenceOperation property when symbols.IsPropsProperty(property.Property):
                    return property.Instance is null or IInstanceReferenceOperation
                        ? new Root(RootKind.Props, property.Property)
                        : new Root(RootKind.Other, null);
                case IPropertyReferenceOperation { Property.IsStatic: true } property:
                    // A getter that builds a new object each call isn't shared storage.
                    return IsStorageProperty(property.Property, ct)
                        ? new Root(RootKind.Static, property.Property)
                        : new Root(RootKind.Other, null);
                case IFieldReferenceOperation { Field.IsStatic: true } field:
                    return field.Field.IsConst ? new Root(RootKind.Other, null) : new Root(RootKind.Static, field.Field);
                case IFieldReferenceOperation { Instance: IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance } } field:
                    return new Root(RootKind.ThisField, field.Field);
                case IPropertyReferenceOperation { Instance: { } instance and not IInstanceReferenceOperation } property:
                    if (!IsStorageProperty(property.Property, ct))
                        return new Root(RootKind.Other, null);
                    if (!property.Property.IsIndexer)
                        path.Insert(0, property.Property.Name);
                    current = instance;
                    continue;
                case IFieldReferenceOperation { Instance: { } instance and not IInstanceReferenceOperation } field:
                    path.Insert(0, field.Field.Name);
                    current = instance;
                    continue;
                case IArrayElementReferenceOperation element:
                    current = element.ArrayReference;
                    continue;
                case IConditionalAccessInstanceOperation conditional:
                    if (ConditionalReceiver(conditional) is not { } receiver)
                        return new Root(RootKind.Other, null);
                    current = receiver;
                    continue;
                case IInvocationOperation invocation when symbols.IsUseContext(invocation.TargetMethod):
                    return new Root(RootKind.Context, null, invocation.Syntax);
                case ILocalReferenceOperation local when aliasHops++ < 3 && state.GetAlias(local, ct) is { } value:
                    current = value;
                    continue;
                default:
                    return new Root(RootKind.Other, null);
            }
        }
    }

    private static IOperation? ConditionalReceiver(IConditionalAccessInstanceOperation instance)
    {
        IOperation child = instance;
        for (var parent = instance.Parent; parent is not null; child = parent, parent = parent.Parent)
        {
            if (parent is IConditionalAccessOperation access && access.WhenNotNull == child)
                return access.Operation;
        }
        return null;
    }

    /// <summary>
    /// Whether reading the property hands back what it stores: a property from metadata (a
    /// collection's indexer, <c>Count</c>), an auto-property, a record's positional property, or a
    /// getter that just returns a field (<c>=&gt; _items</c>, <c>=&gt; _items ??= new()</c>). Any
    /// other hand-written getter can return a fresh copy (<c>Items =&gt; new(_items)</c>), so it isn't.
    /// </summary>
    private static bool IsStorageProperty(IPropertySymbol property, CancellationToken ct, int depth = 0)
    {
        foreach (var reference in property.DeclaringSyntaxReferences)
        {
            switch (reference.GetSyntax(ct))
            {
                case ParameterSyntax:
                    continue;
                case PropertyDeclarationSyntax { ExpressionBody: { } body }:
                    if (!ReturnsField(body.Expression))
                        return false;
                    continue;
                case PropertyDeclarationSyntax { AccessorList: { } accessors }:
                    var getter = accessors.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
                    if (getter is null || (getter.Body is null && getter.ExpressionBody is null))
                        continue;
                    var returned = getter.ExpressionBody?.Expression
                        ?? (getter.Body!.Statements.Count == 1 && getter.Body.Statements[0] is ReturnStatementSyntax ret ? ret.Expression : null);
                    if (returned is null || !ReturnsField(returned))
                        return false;
                    continue;
                default:
                    return false;
            }
        }
        return true;

        // The returned name has to be a field of the same type, or another storage property, found by
        // name since there's no semantic model for the declaring tree here. `=> Snapshot` where
        // Snapshot builds a copy is followed and rejected.
        bool ReturnsField(ExpressionSyntax expression)
        {
            while (expression is ParenthesizedExpressionSyntax parenthesized)
                expression = parenthesized.Expression;
            if (expression is AssignmentExpressionSyntax coalesce && coalesce.IsKind(SyntaxKind.CoalesceAssignmentExpression))
                expression = coalesce.Left;
            var name = expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax member } => member.Identifier.ValueText,
                _ => null,
            };
            if (name is null)
                return false;
            foreach (var candidate in property.ContainingType.GetMembers(name))
            {
                switch (candidate)
                {
                    case IFieldSymbol:
                        return true;
                    case IPropertySymbol other when depth < 3 && !SymbolEqualityComparer.Default.Equals(other, property):
                        return IsStorageProperty(other, ct, depth + 1);
                }
            }
            return false;
        }
    }

    private static IOperation? TryGetAlias(ILocalReferenceOperation reference, CancellationToken ct)
    {
        var local = reference.Local;
        var model = reference.SemanticModel;
        if (model is null || local.Type is not { IsReferenceType: true })
            return null;

        var declaration = local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct);
        if (declaration is ForEachStatementSyntax forEach && forEach.SyntaxTree == model.SyntaxTree)
            return model.GetOperation(forEach.Expression, ct);

        if (!LambdaCaptures.TryGetAssignedValues(local, model, ct, out var values) || values.Count != 1)
            return null;
        // List<string> copy = wrapper; through a user-defined conversion may build a new object.
        var value = model.GetOperation(values[0], ct);
        return value?.Parent is IConversionOperation { Conversion.IsUserDefined: true } || value is IConversionOperation { Conversion.IsUserDefined: true }
            ? null
            : value;
    }

    private static IOperation Unwrap(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                // `(IList<string>)Props.Items` is the same object; a user-defined conversion may copy.
                case IConversionOperation conversion when conversion.IsImplicit
                    || (!conversion.Conversion.IsUserDefined && (conversion.Conversion.IsReference || conversion.Conversion.IsIdentity)):
                    operation = conversion.Operand;
                    continue;
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    continue;
                default:
                    return operation;
            }
        }
    }

    private static string DescribeTarget(IOperation operation, IOperation instance)
    {
        var syntax = operation switch
        {
            IAssignmentOperation assignment => assignment.Target.Syntax,
            IIncrementOrDecrementOperation increment => increment.Target.Syntax,
            _ => instance.Syntax,
        };
        return Collapse(syntax.ToString());
    }

    private static string Collapse(string text)
    {
        var parts = text.Split(new[] { ' ', '\t', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
        var joined = string.Join(" ", parts);
        return joined.Length <= 60 ? joined : joined.Substring(0, 57) + "...";
    }

    /// <summary>Whether a field, property or local reference is (only) being written: assigned, incremented, passed by out/ref, or deconstructed into.</summary>
    private static bool IsWriteTarget(IOperation reference)
    {
        var node = reference;
        while (node.Parent is IConversionOperation or IParenthesizedOperation)
            node = node.Parent;
        switch (node.Parent)
        {
            case IAssignmentOperation assignment when assignment.Target == node:
            case IIncrementOrDecrementOperation increment when increment.Target == node:
                return true;
            case IArgumentOperation { Parameter.RefKind: RefKind.Out or RefKind.Ref }:
                return true;
            case ITupleOperation tuple:
                IOperation outer = tuple;
                while (outer.Parent is ITupleOperation)
                    outer = outer.Parent;
                return outer.Parent is IDeconstructionAssignmentOperation deconstruction && deconstruction.Target == outer;
            default:
                return false;
        }
    }

    private static bool IsInStaticConstructor(IOperation operation)
    {
        for (var node = operation.Syntax.Parent; node is not null; node = node.Parent)
        {
            if (node is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)
                return false;
            if (node is ConstructorDeclarationSyntax constructor)
                return constructor.Modifiers.Any(SyntaxKind.StaticKeyword);
            // A static field or property initializer runs as part of type initialization too.
            if (node is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax field } } })
                return field.Modifiers.Any(SyntaxKind.StaticKeyword);
            if (node is EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property })
                return property.Modifiers.Any(SyntaxKind.StaticKeyword);
            if (node is MemberDeclarationSyntax)
                return false;
        }
        return false;
    }

    private static bool IsHookArgument(IOperation operation, KnownSymbols symbols)
    {
        var node = operation;
        while (node.Parent is IConversionOperation or IParenthesizedOperation)
            node = node.Parent;
        return node.Parent is IArgumentOperation { Parent: IInvocationOperation invocation }
            && invocation.TargetMethod.Name.StartsWith("Use", System.StringComparison.Ordinal)
            && symbols.IsReactorSymbol(invocation.TargetMethod);
    }

    private static bool IsReactorCall(IOperation call) => call switch
    {
        IInvocationOperation invocation => IsReactorNamespace(invocation.TargetMethod),
        IObjectCreationOperation creation => creation.Constructor is { } ctor && IsReactorNamespace(ctor),
        _ => false,
    };

    private static bool IsReactorNamespace(ISymbol symbol)
        => CommandDebounceAnalyzer.IsReactorNamespace(symbol.ContainingNamespace?.ToDisplayString());

    /// <summary>
    /// Whether an argument fills a parameter of a generic type (<c>UseRef&lt;T&gt;(T initial)</c>,
    /// <c>UseState&lt;T&gt;(T initial)</c>): a delegate passed there is stored, not called back.
    /// </summary>
    private static bool IsStoredValueArgument(IOperation? argument)
        => argument is IArgumentOperation { Parameter: { } parameter } && parameter.OriginalDefinition.Type is ITypeParameterSymbol;

    /// <summary>Whether the operation sits inside a <c>nameof</c>, which never reads a value.</summary>
    private static bool IsInNameof(IOperation operation)
    {
        for (var current = operation.Parent; current is not null; current = current.Parent)
        {
            if (current is INameOfOperation)
                return true;
        }
        return false;
    }

    // Reactor APIs that run their callback on the spot, so a lambda passed to them is part of
    // whatever context calls them rather than a handler of its own.
    private static readonly ImmutableHashSet<string> SynchronousCallbacks =
        ImmutableHashSet.Create("UseMemo", "Resources", "WithAnimation", "WithAnimationAsync", "Animate");

    private static bool IsSynchronousCallback(IOperation call)
        => call is IInvocationOperation invocation && SynchronousCallbacks.Contains(invocation.TargetMethod.Name);

    private static bool IsEffect(SyntaxNode handler, SemanticModel model, CancellationToken ct)
    {
        // The cleanup an effect returns is part of the effect.
        if (handler.Parent is ReturnStatementSyntax or AnonymousFunctionExpressionSyntax
            && handler.Parent.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>(n => n != handler) is { } effect)
            return IsEffect(effect, model, ct);
        return handler.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } }
            && model.GetSymbolInfo(call, ct).Symbol is IMethodSymbol { Name: "UseEffect" or "UseLayoutEffect" };
    }

    private static bool Overrides(IMethodSymbol method, IMethodSymbol baseMethod)
    {
        for (var current = method; current is not null; current = current.OverriddenMethod)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseMethod))
                return true;
        }
        return false;
    }

    private static ITypeSymbol? GetMemberType(ISymbol member) => member switch
    {
        IFieldSymbol field => field.Type,
        IPropertySymbol property => property.Type,
        _ => null,
    };

    // ────────────────────────────────────────────────────────────
    // State
    // ────────────────────────────────────────────────────────────

    private enum ContextKind { Unknown, Render, Deferred, Method }

    private enum LambdaKind { Other, RenderFunction, Transparent, Handler }

    private readonly struct Where
    {
        public Where(ContextKind kind, SyntaxNode? boundary = null, IMethodSymbol? method = null)
        {
            Kind = kind;
            Boundary = boundary;
            Method = method;
        }

        public ContextKind Kind { get; }

        /// <summary>The render scope (<see cref="ContextKind.Render"/>) or handler lambda (<see cref="ContextKind.Deferred"/>).</summary>
        public SyntaxNode? Boundary { get; }

        public IMethodSymbol? Method { get; }
    }

    private sealed class StaticRead
    {
        public StaticRead(ISymbol member, List<string> path, Location location, INamedTypeSymbol reader, SyntaxNode scope, bool isHookArgument, bool rebuiltWithClass)
        {
            RebuiltWithClass = rebuiltWithClass;
            Member = member;
            Path = path;
            Location = location;
            Reader = reader;
            Scope = scope;
            IsHookArgument = isHookArgument;
        }

        public ISymbol Member { get; }

        /// <summary>The members read off <see cref="Member"/>, outermost last.</summary>
        public List<string> Path { get; }
        public Location Location { get; }
        public INamedTypeSymbol Reader { get; }
        public SyntaxNode Scope { get; }
        public bool IsHookArgument { get; }

        /// <summary>Whether the reading scope re-runs whenever its class's Render() does (not a Memo).</summary>
        public bool RebuiltWithClass { get; }
    }

    /// <summary>A handler or effect write to a component field, and the setter that always follows it.</summary>
    private sealed class FieldWrite
    {
        public FieldWrite(string where, Location write, List<string> path, List<SyntaxNode?> setterOwners)
        {
            Where = where;
            Write = write;
            Path = path;
            SetterOwners = setterOwners;
        }

        public string Where { get; }
        public Location Write { get; }
        public List<string> Path { get; }
        public List<SyntaxNode?> SetterOwners { get; }

        /// <summary>Whether one of the setters re-renders the scope of <paramref name="read"/>.</summary>
        public bool Refreshes(FieldRead read)
            => SetterOwners.Any(owner => owner is null ? read.RebuiltWithClass : read.Owner == owner);
    }

    /// <summary>A render-time read of a component field: where it is, and the members read off it.</summary>
    private sealed class FieldRead
    {
        public FieldRead(SyntaxNode? owner, bool rebuiltWithClass, List<string> path)
        {
            Owner = owner;
            RebuiltWithClass = rebuiltWithClass;
            Path = path;
        }

        /// <summary>The inline render function the read is in, or <see langword="null"/> for the class's Render().</summary>
        public SyntaxNode? Owner { get; }
        public bool RebuiltWithClass { get; }
        public List<string> Path { get; }
    }

    private sealed class SharedMutation
    {
        public SharedMutation(ISymbol? staticRoot, List<string> path, Location location, INamedTypeSymbol type, string target, string setter, SyntaxNode? setterOwner)
        {
            SetterOwner = setterOwner;
            StaticRoot = staticRoot;
            Path = path;
            Location = location;
            Type = type;
            Target = target;
            Setter = setter;
        }

        /// <summary>The static the mutated object hangs off, or <see langword="null"/> for a context value.</summary>
        public ISymbol? StaticRoot { get; }

        /// <summary>The members below the root that the mutation changes, outermost last.</summary>
        public List<string> Path { get; }
        public Location Location { get; }
        public INamedTypeSymbol Type { get; }
        public string Target { get; }
        public string Setter { get; }

        /// <summary>The inline render function the setter belongs to, or <see langword="null"/> for the component's own.</summary>
        public SyntaxNode? SetterOwner { get; }
    }

    private sealed class Setter
    {
        public Setter(string name, SyntaxNode? owner, InvocationExpressionSyntax call, bool takesNextState)
        {
            TakesNextState = takesNextState;
            Name = name;
            Owner = owner;
            Call = call;
        }

        public InvocationExpressionSyntax Call { get; }

        /// <summary>A <c>UseState</c>/<c>UsePersisted</c> setter, whose argument is the next state (not a reducer's updater or action).</summary>
        public bool TakesNextState { get; }

        public string Name { get; }

        /// <summary>The inline render function whose hook this is, or <see langword="null"/> for the component's own.</summary>
        public SyntaxNode? Owner { get; }
    }

    /// <summary>
    /// Whether two references reach the same static storage. <c>Store&lt;int&gt;.Cart</c> and
    /// <c>Store&lt;string&gt;.Cart</c> are separate fields; an access from inside <c>Store&lt;T&gt;</c>
    /// itself can be either, so it matches both.
    /// </summary>
    private static bool SameStatic(ISymbol a, ISymbol b)
    {
        if (SymbolEqualityComparer.Default.Equals(a, b))
            return true;
        return (IsOpenGenericMember(a) || IsOpenGenericMember(b))
            && SymbolEqualityComparer.Default.Equals(a.OriginalDefinition, b.OriginalDefinition);

        static bool IsOpenGenericMember(ISymbol member)
            => member.ContainingType is { IsGenericType: true } && SymbolEqualityComparer.Default.Equals(member, member.OriginalDefinition);
    }

    /// <summary>Whether one member path is a prefix of the other, so the read can see the write.</summary>
    private static bool PathsOverlap(List<string> read, List<string> write)
    {
        int shared = System.Math.Min(read.Count, write.Count);
        for (int i = 0; i < shared; i++)
        {
            if (read[i] != write[i])
                return false;
        }
        return true;
    }

    private sealed class KnownSymbols
    {
        private KnownSymbols(Compilation compilation, INamedTypeSymbol component, INamedTypeSymbol componentOfT)
        {
            Component = component;
            ComponentOfT = componentOfT;
            Render = component.GetMembers("Render").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 0);
            ShouldUpdate = component.GetMembers("ShouldUpdate").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 0);
            PropsShouldUpdate = componentOfT.GetMembers("ShouldUpdate").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 2);
            Props = componentOfT.GetMembers("Props").OfType<IPropertySymbol>().FirstOrDefault();
            RenderContext = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.RenderContext");
            Element = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.Element");
            ContextBase = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.ContextBase");
            Inpc = compilation.GetTypeByMetadataName("System.ComponentModel.INotifyPropertyChanged");
            Incc = compilation.GetTypeByMetadataName("System.Collections.Specialized.INotifyCollectionChanged");
            Collection = compilation.GetTypeByMetadataName("System.Collections.ICollection");
            CollectionOfT = compilation.GetTypeByMetadataName("System.Collections.Generic.ICollection`1");
            Dictionary = compilation.GetTypeByMetadataName("System.Collections.IDictionary");
            Task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            ValueTask = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask");
            ValueTaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1");
            Action = compilation.GetTypeByMetadataName("System.Action");
        }

        public static KnownSymbols? Create(Compilation compilation)
        {
            var component = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.Component");
            var componentOfT = compilation.GetTypeByMetadataName("Microsoft.UI.Reactor.Core.Component`1");
            return component is null || componentOfT is null ? null : new KnownSymbols(compilation, component, componentOfT);
        }

        public INamedTypeSymbol Component { get; }
        public INamedTypeSymbol ComponentOfT { get; }
        public IMethodSymbol? Render { get; }
        public IMethodSymbol? ShouldUpdate { get; }

        /// <summary><c>Component&lt;TProps&gt;.ShouldUpdate(TProps?, TProps?)</c>, the overload the reconciler calls.</summary>
        public IMethodSymbol? PropsShouldUpdate { get; }
        public IPropertySymbol? Props { get; }
        public INamedTypeSymbol? RenderContext { get; }
        public INamedTypeSymbol? Element { get; }
        public INamedTypeSymbol? ContextBase { get; }
        public INamedTypeSymbol? Inpc { get; }
        public INamedTypeSymbol? Incc { get; }
        public INamedTypeSymbol? Collection { get; }
        public INamedTypeSymbol? CollectionOfT { get; }
        public INamedTypeSymbol? Dictionary { get; }
        public INamedTypeSymbol? Task { get; }
        public INamedTypeSymbol? ValueTask { get; }
        public INamedTypeSymbol? ValueTaskOfT { get; }
        public INamedTypeSymbol? Action { get; }

        public bool IsComponent(INamedTypeSymbol type) => DerivesFrom(type, Component);

        /// <summary>The <c>TProps</c> of the <c>Component&lt;TProps&gt;</c> a type derives from, if any.</summary>
        public ITypeSymbol? PropsTypeOf(INamedTypeSymbol type)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, ComponentOfT))
                    return current.TypeArguments[0];
            }
            return null;
        }

        public bool IsPropsProperty(IPropertySymbol property)
            => Props is not null && SymbolEqualityComparer.Default.Equals(property.OriginalDefinition, Props);

        public bool IsRenderOverride(IMethodSymbol method) => Render is not null && Overrides(method, Render);

        public bool IsUseContext(IMethodSymbol method) => method.Name == "UseContext" && IsReactorSymbol(method);

        public bool IsReactorSymbol(ISymbol symbol) => IsReactorNamespace(symbol);

        public bool IsReactorType(ITypeSymbol type)
            => type is INamedTypeSymbol named && IsReactorNamespace(named.OriginalDefinition);

        public bool IsContextType(ITypeSymbol? type) => type is INamedTypeSymbol named && ContextBase is not null && DerivesFromOrIs(named, ContextBase);

        public bool IsElement(ITypeSymbol? type) => type is INamedTypeSymbol named && Element is not null && DerivesFromOrIs(named, Element);

        public bool IsRenderContext(ITypeSymbol? type) => type is INamedTypeSymbol named && RenderContext is not null && DerivesFromOrIs(named, RenderContext);

        public bool IsObservable(ITypeSymbol type) => Implements(type, Inpc) || Implements(type, Incc);

        public bool IsMutableCollection(ITypeSymbol? type)
        {
            if (type is null || type.IsValueType)
                return false;
            var ns = type.OriginalDefinition.ContainingNamespace?.ToDisplayString();
            if (ns is not null && ns.StartsWith("System.Collections.Immutable", System.StringComparison.Ordinal))
                return false;
            return Implements(type, Collection) || Implements(type, CollectionOfT) || Implements(type, Dictionary);
        }

        public bool IsDeferredReturn(IMethodSymbol lambda)
        {
            if (lambda.ReturnsVoid)
                return true;
            var returned = lambda.ReturnType.OriginalDefinition;
            return SymbolEqualityComparer.Default.Equals(returned, Task)
                || SymbolEqualityComparer.Default.Equals(returned, ValueTask)
                || SymbolEqualityComparer.Default.Equals(returned, ValueTaskOfT)
                || (Task is not null && returned is INamedTypeSymbol named && DerivesFrom(named, Task))
                || SymbolEqualityComparer.Default.Equals(returned, Action);
        }

        private static bool Implements(ITypeSymbol type, INamedTypeSymbol? candidate)
        {
            if (candidate is null)
                return false;
            if (SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, candidate))
                return true;
            foreach (var iface in type.AllInterfaces)
            {
                if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, candidate))
                    return true;
            }
            return false;
        }

        private static bool DerivesFromOrIs(INamedTypeSymbol type, INamedTypeSymbol candidate)
            => SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, candidate) || DerivesFrom(type, candidate);

        private static bool DerivesFrom(INamedTypeSymbol type, INamedTypeSymbol candidate)
        {
            for (var current = type.BaseType; current is not null; current = current.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, candidate))
                    return true;
            }
            return false;
        }
    }

    private sealed class CompilationState
    {
        private readonly object _gate = new();
        private readonly List<StaticRead> _staticReads = new();
        private readonly HashSet<ISymbol> _changedStatics = new(SymbolEqualityComparer.Default);
        private readonly List<SharedMutation> _sharedMutations = new();
        private readonly ConcurrentDictionary<SyntaxNode, LambdaKind> _lambdaKinds = new();
        private readonly ConcurrentDictionary<ISymbol, IOperation?> _aliases = new(SymbolEqualityComparer.Default);
        private readonly ConcurrentDictionary<ISymbol, bool> _freshLocals = new(SymbolEqualityComparer.Default);

        public CompilationState(KnownSymbols symbols) => Symbols = symbols;

        public KnownSymbols Symbols { get; }

        public void RecordStaticRead(StaticRead read)
        {
            lock (_gate)
                _staticReads.Add(read);
        }

        public void RecordStaticChange(ISymbol member)
        {
            lock (_gate)
                _changedStatics.Add(member);
        }

        public void RecordSharedMutation(SharedMutation mutation)
        {
            lock (_gate)
                _sharedMutations.Add(mutation);
        }

        /// <summary>
        /// Whether a render scope re-runs whenever the class's own <c>Render()</c> does: the class's
        /// Render itself, or a <c>RenderEachTime</c> function inside it. A <c>Memo</c> function skips
        /// that render when its dependencies didn't change.
        /// </summary>
        public bool RebuiltWithClass(SyntaxNode? scope, SemanticModel model, CancellationToken ct)
        {
            for (int depth = 0; depth < 8; depth++)
            {
                if (scope is not AnonymousFunctionExpressionSyntax lambda)
                    return true;
                if (lambda.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } }
                    || model.GetSymbolInfo(call, ct).Symbol is not IMethodSymbol { Name: "RenderEachTime" } target
                    || !IsReactorNamespace(target))
                    return false;
                var outer = Classify(lambda, model, ct);
                if (outer.Kind != ContextKind.Render)
                    return false;
                scope = outer.Boundary;
            }
            return false;
        }

        /// <summary>
        /// Where <paramref name="node"/> runs: during render, in a handler, in an ordinary method, or
        /// somewhere the analyzer can't tell. Transparent lambdas (builders that return an
        /// <c>Element</c>, and callbacks a Reactor API runs on the spot) are seen through; any other
        /// lambda or a local function in between makes it unknown, even below a handler.
        /// </summary>
        public Where Classify(SyntaxNode node, SemanticModel model, CancellationToken ct)
        {
            bool uncertain = false;
            for (var current = node.Parent; current is not null; current = current.Parent)
            {
                switch (current)
                {
                    case AnonymousFunctionExpressionSyntax lambda:
                        switch (KindOf(lambda, model, ct))
                        {
                            case LambdaKind.RenderFunction:
                                return uncertain ? new Where(ContextKind.Unknown) : new Where(ContextKind.Render, lambda);
                            case LambdaKind.Handler:
                                return uncertain ? new Where(ContextKind.Unknown) : new Where(ContextKind.Deferred, lambda);
                            case LambdaKind.Other:
                                uncertain = true;
                                break;
                        }
                        break;
                    case LocalFunctionStatementSyntax:
                        uncertain = true;
                        break;
                    case MethodDeclarationSyntax method:
                        if (uncertain || model.GetDeclaredSymbol(method, ct) is not { } symbol)
                            return new Where(ContextKind.Unknown);
                        return Symbols.IsRenderOverride(symbol)
                            ? new Where(ContextKind.Render, method)
                            : new Where(ContextKind.Method, method: symbol);
                    case MemberDeclarationSyntax:
                        return new Where(ContextKind.Unknown);
                }
            }
            return new Where(ContextKind.Unknown);
        }

        private LambdaKind KindOf(AnonymousFunctionExpressionSyntax lambda, SemanticModel model, CancellationToken ct)
            => _lambdaKinds.GetOrAdd(lambda, l => ComputeKind((AnonymousFunctionExpressionSyntax)l, model, ct));

        private LambdaKind ComputeKind(AnonymousFunctionExpressionSyntax lambda, SemanticModel model, CancellationToken ct)
        {
            if (model.GetSymbolInfo(lambda, ct).Symbol is not IMethodSymbol method)
                return LambdaKind.Other;

            SyntaxNode parent = lambda.Parent!;
            while (parent is ParenthesizedExpressionSyntax or CastExpressionSyntax)
                parent = parent.Parent!;

            IMethodSymbol? reactorTarget = null;
            if (parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: { } call } } argumentSyntax
                && call is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax
                && model.GetSymbolInfo(call, ct).Symbol is IMethodSymbol target
                && IsReactorNamespace(target))
            {
                // `UseRef<Action>(() => …)` stores the delegate; nothing says when it runs.
                if (IsStoredValueArgument(model.GetOperation(argumentSyntax, ct)))
                    return LambdaKind.Other;
                reactorTarget = target;
            }

            // UseMemo, Resources, WithAnimation and Animate run their callback on the spot,
            // whatever it returns.
            // An async lambda only runs up to its first await on the spot, so it's a handler.
            if (reactorTarget is not null && SynchronousCallbacks.Contains(reactorTarget.Name))
                return method.IsAsync ? LambdaKind.Handler : LambdaKind.Transparent;

            if (Symbols.IsElement(method.ReturnType))
            {
                // A keyed Memo(key, () => …) factory re-runs only when its key changes, so it's a
                // render scope of its own rather than part of the enclosing render.
                if (method.Parameters.Length == 0 && reactorTarget is { Name: "Memo" })
                    return LambdaKind.RenderFunction;
                // A render function counts only when a Reactor API renders it (Memo, RenderEachTime),
                // and a builder only when it's handed to a call (ForEach, Select). One stored in a
                // variable may run whenever.
                if (method.Parameters.Length == 1 && Symbols.IsRenderContext(method.Parameters[0].Type))
                    return reactorTarget is not null ? LambdaKind.RenderFunction : LambdaKind.Other;
                return parent is ArgumentSyntax ? LambdaKind.Transparent : LambdaKind.Other;
            }

            if (!Symbols.IsDeferredReturn(method))
                return LambdaKind.Other;

            // `control.Event += (s, e) => …`
            if (parent is AssignmentExpressionSyntax assignment
                && assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                && model.GetSymbolInfo(assignment.Left, ct).Symbol is IEventSymbol)
                return LambdaKind.Handler;

            // An argument to a Reactor API: an event callback, a modifier, UseEffect.
            if (reactorTarget is not null)
                return LambdaKind.Handler;

            // The cleanup an effect returns (`return () => …;`) runs later, like the effect itself.
            var returnedFrom = parent switch
            {
                ReturnStatementSyntax ret => ret.FirstAncestorOrSelf<SyntaxNode>(n => n is AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax),
                AnonymousFunctionExpressionSyntax outer => outer,
                _ => null,
            };
            if (returnedFrom is AnonymousFunctionExpressionSyntax effect && KindOf(effect, model, ct) == LambdaKind.Handler)
                return LambdaKind.Handler;

            return LambdaKind.Other;
        }

        /// <summary>
        /// A <c>UseState</c>/<c>UsePersisted</c>/<c>UseReducer</c> setter that runs after
        /// <paramref name="write"/> on the same path through <paramref name="handler"/> and that
        /// <paramref name="accept"/> takes, or <see langword="null"/>. The search looks at later
        /// statements of each block that contains the write, sees through callbacks that run on the
        /// spot, and stops at a nested function or at a statement that leaves the block. With
        /// <paramref name="mustAlwaysRun"/>, only a setter that always runs before any early exit, and
        /// that can change the state, counts.
        /// </summary>
        public Setter? FindSetterAfter(SyntaxNode write, SyntaxNode handler, SemanticModel model, CancellationToken ct,
            bool mustAlwaysRun = false, System.Func<Setter, bool>? accept = null)
        {
            // After a `break` or `continue`, scanning resumes past the loop or switch it leaves.
            SyntaxNode? resumeAfter = null;
            for (SyntaxNode? node = write; node is not null && node != handler; node = node.Parent)
            {
                if (node != write && node is LocalFunctionStatementSyntax)
                    return null;
                if (node != write && node is AnonymousFunctionExpressionSyntax lambda && KindOf(lambda, model, ct) != LambdaKind.Transparent)
                    return null;
                if (resumeAfter is not null)
                {
                    if (node != resumeAfter)
                        continue;
                    resumeAfter = null;
                }
                // Leaving a loop after the write (by `continue`, `break` or the last iteration) may
                // first run another iteration, and one that returns never reaches a setter after the loop.
                if (mustAlwaysRun && node != write && IsLoop(node) && LeavesHandler(node))
                    return null;
                if (node is not StatementSyntax statement)
                    continue;
                // A switch section's statements run in order just like a block's.
                SyntaxList<StatementSyntax> statements;
                if (statement.Parent is BlockSyntax block)
                    statements = block.Statements;
                else if (statement.Parent is SwitchSectionSyntax section)
                    statements = section.Statements;
                else
                    continue;

                for (int i = statements.IndexOf(statement) + 1; i < statements.Count; i++)
                {
                    var later = statements[i];
                    if (later is ReturnStatementSyntax or ThrowStatementSyntax or GotoStatementSyntax)
                        return null;
                    if (later is BreakStatementSyntax or ContinueStatementSyntax)
                    {
                        resumeAfter = later.Ancestors().FirstOrDefault(a => IsLoop(a) || (later is BreakStatementSyntax && a is SwitchStatementSyntax));
                        if (resumeAfter is null)
                            return null;
                        break;
                    }

                    if (mustAlwaysRun)
                    {
                        // A setter that must always run has to be reached on every path through the
                        // statement: on its straight path, in both arms of an if/else, and so on.
                        foreach (var guaranteed in Guaranteed(later))
                        {
                            if (accept is null || accept(guaranteed))
                                return guaranteed;
                        }
                        if (ExitsEarly(later))
                            return null;
                        continue;
                    }

                    var calls = CallsIn(later);
                    foreach (var call in calls)
                    {
                        if (SetterCalled(call, model, ct, requireChange: false) is { } setter && (accept is null || accept(setter)))
                            return setter;
                    }
                }
            }
            return null;

            IEnumerable<InvocationExpressionSyntax> CallsIn(StatementSyntax statement)
                => statement
                    .DescendantNodesAndSelf(n => n is not LocalFunctionStatementSyntax
                        && (n is not AnonymousFunctionExpressionSyntax nested || KindOf(nested, model, ct) == LambdaKind.Transparent))
                    .OfType<InvocationExpressionSyntax>();

            // The setters that run, and can change state, on every path through `statement` that
            // completes it or leaves it early. A straight-path call counts, including one inside a
            // callback that runs on the spot (`WithAnimation(null, () => setX(…))`), and so do the
            // owners an if/else, or a switch with a default, calls on every arm.
            List<Setter> Guaranteed(StatementSyntax statement)
            {
                switch (statement)
                {
                    case BlockSyntax block:
                        return GuaranteedInSequence(block.Statements);
                    case IfStatementSyntax { Else: { } elseClause } branch:
                        return OnEveryArm(new[] { Guaranteed(branch.Statement), Guaranteed(elseClause.Statement) });
                    case SwitchStatementSyntax @switch when @switch.Sections.Any(s => s.Labels.Any(l => l is DefaultSwitchLabelSyntax)):
                        return OnEveryArm(@switch.Sections.Select(s => GuaranteedInSequence(s.Statements)).ToList());
                    case TryStatementSyntax { Finally: { } @finally }:
                        return Guaranteed(@finally.Block);
                }
                var setters = new List<Setter>();
                foreach (var call in CallsIn(statement))
                {
                    if (AlwaysRunsWithin(call, statement) && SetterCalled(call, model, ct, requireChange: true) is { } setter)
                        setters.Add(setter);
                }
                return setters;
            }

            List<Setter> GuaranteedInSequence(SyntaxList<StatementSyntax> statements)
            {
                var setters = new List<Setter>();
                foreach (var statement in statements)
                {
                    setters.AddRange(Guaranteed(statement));
                    if (ExitsEarly(statement))
                        break;
                }
                return setters;
            }

            // The first arm's setters whose owner every other arm also re-renders.
            static List<Setter> OnEveryArm(IList<List<Setter>> arms)
                => arms[0].Where(s => arms.All(arm => arm.Any(other => other.Owner == s.Owner))).ToList();

            static bool IsLoop(SyntaxNode node)
                => node is ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax;

            // Whether some path through `loop` leaves the handler rather than the loop.
            static bool LeavesHandler(SyntaxNode loop)
                => loop
                    .DescendantNodes(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                    .Any(n => n is ReturnStatementSyntax or ThrowStatementSyntax or GotoStatementSyntax);

            static bool ExitsEarly(StatementSyntax statement)
                => statement
                    .DescendantNodesAndSelf(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                    .Any(IsExit);

            static bool IsExit(SyntaxNode n)
                => n is ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or GotoStatementSyntax;

            // Whether `call` runs whenever `statement` does: no branch, loop, try or short-circuit
            // between them, and no exit earlier in any block on the way.
            static bool AlwaysRunsWithin(SyntaxNode call, StatementSyntax statement)
            {
                for (SyntaxNode? child = call, parent = call.Parent; parent is not null && child != statement; child = parent, parent = parent.Parent)
                {
                    switch (parent)
                    {
                        case IfStatementSyntax or ElseClauseSyntax or SwitchStatementSyntax or SwitchExpressionSyntax
                            or ConditionalExpressionSyntax or ConditionalAccessExpressionSyntax
                            or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax
                            or TryStatementSyntax or CatchClauseSyntax:
                            return false;
                        case BinaryExpressionSyntax binary when binary.Right == child
                            && (binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression) || binary.IsKind(SyntaxKind.CoalesceExpression)):
                            return false;
                        case BlockSyntax block when child is StatementSyntax inner:
                            if (block.Statements.TakeWhile(s => s != inner).Any(s => s.DescendantNodesAndSelf(n => n is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).Any(IsExit)))
                                return false;
                            break;
                    }
                }
                return true;
            }
        }
        /// <summary>
        /// The hook setter <paramref name="call"/> invokes, or <see langword="null"/>. With
        /// <paramref name="requireChange"/>, a <c>UseState</c>/<c>UsePersisted</c> setter call that
        /// visibly can't change the state (a constant, which stops changing after the first click, or
        /// the current value) doesn't count.
        /// </summary>
        private Setter? SetterCalled(InvocationExpressionSyntax call, SemanticModel model, CancellationToken ct, bool requireChange)
        {
            if (call.Expression is not IdentifierNameSyntax callee
                || model.GetSymbolInfo(callee, ct).Symbol is not ILocalSymbol local
                || StatePair(local, model, ct) is not { Index: 1 } pair)
                return null;
            // Only a UseState/UsePersisted setter takes the next state; a reducer takes an updater or
            // an action, which can change the state every time.
            var takesNextState = model.GetSymbolInfo(pair.HookCall, ct).Symbol is IMethodSymbol { Name: "UseState" or "UsePersisted" };
            if (requireChange && takesNextState && call.ArgumentList.Arguments.Count == 1)
            {
                var argument = call.ArgumentList.Arguments[0].Expression;
                if (model.GetConstantValue(argument, ct).HasValue
                    || (argument is IdentifierNameSyntax { Identifier.ValueText: var name } && name == pair.Partner))
                    return null;
            }
            return new Setter(local.Name, HookOwner(pair.HookCall, model, ct), call, takesNextState);
        }

        /// <summary>
        /// The inline render function whose hooks <paramref name="hookCall"/> uses
        /// (<c>Memo(ctx =&gt; { var (x, setX) = ctx.UseState(0); … })</c>), or <see langword="null"/> for
        /// the component's own hooks.
        /// </summary>
        private static SyntaxNode? HookOwner(InvocationExpressionSyntax hookCall, SemanticModel model, CancellationToken ct)
            => hookCall.Expression is MemberAccessExpressionSyntax access
                && model.GetSymbolInfo(access.Expression, ct).Symbol is IParameterSymbol parameter
                && parameter.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct) is ParameterSyntax declaration
                    ? declaration.FirstAncestorOrSelf<AnonymousFunctionExpressionSyntax>()
                    : null;

        /// <summary>
        /// For a local declared by <c>var (value, setValue) = UseState(…)</c> (or <c>UsePersisted</c>,
        /// <c>UseReducer</c>; the value may be discarded), its position in the pair, the name of the
        /// other half, and the hook call.
        /// </summary>
        private (int Index, string? Partner, InvocationExpressionSyntax HookCall)? StatePair(ILocalSymbol local, SemanticModel model, CancellationToken ct)
        {
            if (local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct) is not SingleVariableDesignationSyntax designation
                || designation.Parent is not ParenthesizedVariableDesignationSyntax pair
                || pair.Variables.Count != 2
                || pair.Parent is not DeclarationExpressionSyntax declaration
                || declaration.Parent is not AssignmentExpressionSyntax assignment
                || assignment.Left != declaration
                || assignment.Right is not InvocationExpressionSyntax hookCall
                || hookCall.SyntaxTree != model.SyntaxTree)
                return null;
            if (model.GetSymbolInfo(hookCall, ct).Symbol is not IMethodSymbol hook
                || !StatePairHooks.Contains(hook.Name)
                || !Symbols.IsReactorSymbol(hook))
                return null;
            int index = pair.Variables.IndexOf(designation);
            var partner = pair.Variables[1 - index] as SingleVariableDesignationSyntax;
            return (index, partner?.Identifier.ValueText, hookCall);
        }

        /// <summary>The setter paired with a hook's value local, or <see langword="null"/>.</summary>
        public string? StateSetterFor(ILocalSymbol local, SemanticModel model, CancellationToken ct)
            => StatePair(local, model, ct) is { Index: 0, Partner: { } setter } ? setter : null;

        /// <summary>The single value a local aliases (see <see cref="TryGetAlias"/>), computed once per local.</summary>
        public IOperation? GetAlias(ILocalReferenceOperation reference, CancellationToken ct)
            => _aliases.GetOrAdd(reference.Local, _ => TryGetAlias(reference, ct));

        /// <summary>Whether every value a local is assigned is a fresh allocation, computed once per local.</summary>
        public bool HoldsOnlyFreshAllocations(ILocalSymbol local, SemanticModel model, CancellationToken ct)
            => _freshLocals.GetOrAdd(local, l => LambdaCaptures.TryGetAssignedValues((ILocalSymbol)l, model, ct, out var values)
                && values.Count > 0
                && values.All(v => v is BaseObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax
                    or ImplicitArrayCreationExpressionSyntax or CollectionExpressionSyntax));

        public void ReportCompilationEnd(CompilationAnalysisContext context)
        {
            List<StaticRead> reads;
            HashSet<ISymbol> changed;
            List<SharedMutation> mutations;
            lock (_gate)
            {
                reads = _staticReads
                    .OrderBy(r => r.Location.SourceTree?.FilePath, System.StringComparer.Ordinal)
                    .ThenBy(r => r.Location.SourceSpan.Start)
                    .ToList();
                changed = new HashSet<ISymbol>(_changedStatics, SymbolEqualityComparer.Default);
                mutations = new List<SharedMutation>(_sharedMutations);
            }

            // Both rules match statics by declaration first, then SameStatic keeps closed generic
            // types apart, so each lookup only compares accesses to the same member.
            var changedByDefinition = changed.ToLookup(c => c.OriginalDefinition, SymbolEqualityComparer.Default);
            var readsByDefinition = reads.ToLookup(r => r.Member.OriginalDefinition, SymbolEqualityComparer.Default);

            // REACTOR_STATE_004: once per static per render scope, in source order.
            var firstReads = reads
                .Where(r => !r.IsHookArgument && changedByDefinition[r.Member.OriginalDefinition].Any(c => SameStatic(c, r.Member)))
                .GroupBy(r => (r.Member, r.Scope), new MemberScopeComparer())
                .Select(g => g.First());
            foreach (var read in firstReads)
                context.ReportDiagnostic(Diagnostic.Create(MutableStaticReadRule, read.Location, read.Member.Name));

            // REACTOR_STATE_003: a static only matters when another component reads, during render,
            // the part of it that changed.
            foreach (var mutation in mutations)
            {
                string reader;
                string advice;
                if (mutation.StaticRoot is null)
                {
                    reader = "other components that read this context value";
                    advice = "Have the provider keep the whole value in state and provide a new one, or make it observable (UseObservable, UseCollection)";
                }
                else
                {
                    var other = readsByDefinition[mutation.StaticRoot.OriginalDefinition].FirstOrDefault(r =>
                        !r.IsHookArgument
                        && SameStatic(r.Member, mutation.StaticRoot)
                        // A reader that the setter re-renders isn't left stale: the class's setter
                        // re-runs its Render() and the RenderEachTime functions in it, and an inline
                        // function's setter re-runs that function.
                        && !(SymbolEqualityComparer.Default.Equals(r.Reader.OriginalDefinition, mutation.Type.OriginalDefinition)
                            && (mutation.SetterOwner is null ? r.RebuiltWithClass : r.Scope == mutation.SetterOwner))
                        && PathsOverlap(r.Path, mutation.Path));
                    if (other is null)
                        continue;
                    reader = $"'{other.Reader.Name}', which reads it during render,";
                    advice = "Keep the data in state or a context and pass a new value, or make it observable (UseObservable, UseCollection)";
                }
                context.ReportDiagnostic(Diagnostic.Create(SharedMutationRule, mutation.Location, mutation.Target, mutation.Setter, reader, advice));
            }
        }

        private sealed class MemberScopeComparer : IEqualityComparer<(ISymbol Member, SyntaxNode Scope)>
        {
            public bool Equals((ISymbol Member, SyntaxNode Scope) x, (ISymbol Member, SyntaxNode Scope) y)
                => SymbolEqualityComparer.Default.Equals(x.Member, y.Member) && x.Scope == y.Scope;

            public int GetHashCode((ISymbol Member, SyntaxNode Scope) obj)
                => (SymbolEqualityComparer.Default.GetHashCode(obj.Member) * 397) ^ obj.Scope.GetHashCode();
        }
    }

    private sealed class TypeState
    {
        private readonly object _gate = new();
        private readonly Dictionary<IFieldSymbol, List<FieldRead>> _fieldRenderReads = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IFieldSymbol, List<FieldWrite>> _fieldDeferredWrites = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IFieldSymbol, List<(IMethodSymbol Method, Location Write, List<string> Path)>> _fieldMethodWrites = new(SymbolEqualityComparer.Default);
        private readonly HashSet<IMethodSymbol> _handlerMethods = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ILocalSymbol> _localRenderReads = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ILocalSymbol, (Location Write, string Effect, string Advice)> _localHandlerWrites = new(SymbolEqualityComparer.Default);

        public TypeState(INamedTypeSymbol type, bool isComponent)
        {
            Type = type;
            IsComponent = isComponent;
        }

        public INamedTypeSymbol Type { get; }
        public bool IsComponent { get; }

        public void RecordFieldRenderRead(IFieldSymbol field, FieldRead read)
        {
            lock (_gate)
            {
                if (!_fieldRenderReads.TryGetValue(field.OriginalDefinition, out var reads))
                    _fieldRenderReads[field.OriginalDefinition] = reads = new List<FieldRead>();
                reads.Add(read);
            }
        }

        /// <summary>
        /// A handler or effect write to the members <paramref name="path"/> below the field, and the
        /// owners of the setters that always run after it: null for the class's own, or an inline
        /// render function.
        /// </summary>
        public void RecordFieldDeferredWrite(IFieldSymbol field, string where, Location write, List<string> path, List<SyntaxNode?> setterOwners)
        {
            lock (_gate)
            {
                if (!_fieldDeferredWrites.TryGetValue(field.OriginalDefinition, out var writes))
                    _fieldDeferredWrites[field.OriginalDefinition] = writes = new List<FieldWrite>();
                writes.Add(new FieldWrite(where, write, path, setterOwners));
            }
        }

        public void RecordFieldMethodWrite(IFieldSymbol field, IMethodSymbol method, Location write, List<string> path)
        {
            lock (_gate)
            {
                if (!_fieldMethodWrites.TryGetValue(field.OriginalDefinition, out var methods))
                    _fieldMethodWrites[field.OriginalDefinition] = methods = new List<(IMethodSymbol, Location, List<string>)>();
                methods.Add((method, write, path));
            }
        }

        public void RecordHandlerMethod(IMethodSymbol method)
        {
            lock (_gate)
                _handlerMethods.Add(method.OriginalDefinition);
        }

        public void RecordLocalRenderRead(ILocalSymbol local)
        {
            lock (_gate)
                _localRenderReads.Add(local);
        }

        public void RecordLocalHandlerWrite(ILocalSymbol local, Location write, string effect, string advice)
        {
            lock (_gate)
            {
                if (!_localHandlerWrites.TryGetValue(local, out var existing) || IsEarlier(write, existing.Write))
                    _localHandlerWrites[local] = (write, effect, advice);
            }
        }

        private static bool IsEarlier(Location a, Location b)
        {
            int byFile = System.StringComparer.Ordinal.Compare(a.SourceTree?.FilePath, b.SourceTree?.FilePath);
            return byFile < 0 || (byFile == 0 && a.SourceSpan.Start < b.SourceSpan.Start);
        }

        public void Report(SymbolAnalysisContext context)
        {
            lock (_gate)
            {
                foreach (var pair in _fieldRenderReads.OrderBy(f => f.Key.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
                {
                    var field = pair.Key;
                    string? where = null;
                    Location? write = null;
                    // A write matters to the reads whose member path overlaps it, and is covered when
                    // its setter re-renders every one of them.
                    var uncovered = _fieldDeferredWrites.TryGetValue(field, out var deferred)
                        ? deferred.Where(w => pair.Value.Any(r => PathsOverlap(r.Path, w.Path) && !w.Refreshes(r))).ToList()
                        : new List<FieldWrite>();
                    if (uncovered.Count > 0)
                    {
                        var first = uncovered.Aggregate((a, b) => IsEarlier(b.Write, a.Write) ? b : a);
                        (where, write) = (first.Where, first.Write);
                    }
                    else if (_fieldMethodWrites.TryGetValue(field, out var methods))
                    {
                        foreach (var (method, location, writePath) in methods)
                        {
                            if (_handlerMethods.Contains(method.OriginalDefinition)
                                && pair.Value.Any(r => PathsOverlap(r.Path, writePath))
                                && (write is null || IsEarlier(location, write)))
                            {
                                where = $"'{method.Name}'";
                                write = location;
                            }
                        }
                    }
                    if (where is not null)
                    {
                        // The field is the place to fix (and to suppress); the write is one click away.
                        context.ReportDiagnostic(Diagnostic.Create(
                            FieldAsStateRule, field.Locations.FirstOrDefault() ?? Location.None,
                            additionalLocations: write is null ? null : new[] { write },
                            field.Name, where));
                    }
                }

                foreach (var pair in _localHandlerWrites.Where(p => _localRenderReads.Contains(p.Key)).OrderBy(p => p.Value.Write.SourceSpan.Start))
                    context.ReportDiagnostic(Diagnostic.Create(CapturedLocalWriteRule, pair.Value.Write, pair.Key.Name, pair.Value.Effect, pair.Value.Advice));
            }
        }
    }
}
