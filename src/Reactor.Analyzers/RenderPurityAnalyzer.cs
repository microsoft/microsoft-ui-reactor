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
/// Render-purity rules (issue #1924). A state setter re-renders only the component that owns it
/// (issue #1921), so code that leaned on ancestors re-rendering stops refreshing. These rules
/// point at the code that does that.
/// <list type="bullet">
/// <item><description><c>REACTOR_STATE_002</c> — a component mutates an object it received
///   through <c>Props</c>.</description></item>
/// <item><description><c>REACTOR_STATE_003</c> — a handler mutates a shared object (a static
///   another component reads during render, or a context value) in place and then calls a setter,
///   which re-renders only its own component.</description></item>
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
/// an <c>Element</c> (<c>ForEach</c>, <c>Select</c>) and <c>WithAnimation</c>, which run on the spot.
/// A "handler" is a lambda that returns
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
        "'{0}' changes an object received through Props. The parent owns it and doesn't re-render, so other components that read it keep showing the old value. Ask the parent to make the change through a callback in the props, or copy the value into state.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Props are a read-only snapshot owned by the parent. Adding to, removing from or assigning into an object reached through Props changes the parent's data behind its back: nothing re-renders the parent or the other components that read the same object, and a setter in this component re-renders only this component. Raise the change to the owner with a callback in the props, or copy the value into this component's state.");

    private static readonly DiagnosticDescriptor SharedMutationRule = new(
        SharedMutationId,
        "Shared object mutated before an unrelated setter",
        "'{0}' is changed in place and then '{1}' is called, but a setter re-renders only its own component, so {2} keeps showing the old value. Keep the data in state or a context and pass a new value, or make it observable (UseObservable, UseCollection).",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A handler that changes a static object another component reads during render, or a context value, and then calls a setter for some other piece of state relies on that setter re-rendering the reader. A setter re-renders only the component that owns it, so the reader keeps showing the old value. Keep the data in state or a context and replace it with a new value, or expose it through an observable that the reader subscribes to.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly DiagnosticDescriptor MutableStaticReadRule = new(
        MutableStaticReadId,
        "Render reads a static that changes",
        "Render reads '{0}', which is changed elsewhere. Changing a static doesn't re-render anything, so this output can go stale. Keep the value in state, provide it through a context, or wrap an observable source with UseObservable.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "Render must be a pure function of props, state and context. A static that some other code assigns, or whose object some other code changes in place, is invisible to the reconciler: changing it schedules no render, and a render triggered elsewhere may skip this component. Statics that nothing changes after initialization are not reported, nor are values passed straight to a hook such as UseObservable.",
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
        "'{0}' overrides ShouldUpdate() to always return true, so it re-renders every time its parent does. UseContext already re-renders it when a context value changes. If it depends on other shared data, move that into state, a context or an observable and remove the override.",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true,
        description: "The usual reason to make a propless component re-render with its parent is a value it reads implicitly. Context reads through UseContext are tracked, so they don't need it. Anything else it reads should be state, a context or an observable, so the component re-renders when that value changes rather than whenever its parent happens to.");

    private static readonly DiagnosticDescriptor CapturedLocalWriteRule = new(
        CapturedLocalWriteId,
        "Local written by a handler and read during render",
        "'{0}' is a local that this handler changes and render reads. Changing it doesn't re-render, and the next render starts again from its initial value. Keep it in UseState, or in UseRef if it shouldn't affect the output.",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A local captured by an event handler, effect or callback and read during render behaves like state, but writing it schedules no render, and a render that does happen re-runs the declaration and starts from the initial value again. Hold it with UseState, or with UseRef when it shouldn't affect the output.");

    private static readonly DiagnosticDescriptor DeadShouldUpdateRule = new(
        DeadShouldUpdateId,
        "ShouldUpdate() is never called on a component with props",
        "'{0}' is a Component<{1}>, so Reactor calls ShouldUpdate(oldProps, newProps) and never this parameterless override. Override ShouldUpdate({1}? oldProps, {1}? newProps) instead.",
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

        // A direct write to a field or property: `x = v`, `x += v`, `x ??= v`, `x++`.
        var target = operation switch
        {
            IAssignmentOperation assignment => assignment.Target,
            IIncrementOrDecrementOperation increment => increment.Target,
            _ => null,
        };
        if (target is not null)
            RecordDirectWrite(target, operation, state, typeState, ct);

        var instance = GetMutatedInstance(operation, symbols);
        if (instance is null)
            return;

        var root = ResolveRoot(instance, symbols, ct);
        switch (root.Kind)
        {
            case RootKind.Props:
                context.ReportDiagnostic(Diagnostic.Create(
                    PropsMutationRule, operation.Syntax.GetLocation(), DescribeTarget(operation, instance)));
                break;

            case RootKind.Static:
            case RootKind.Context:
                var where = state.Classify(operation.Syntax, operation.SemanticModel!, ct);
                if (root.Kind == RootKind.Static && where.Kind != ContextKind.Render)
                    state.RecordStaticChange(root.Symbol!);
                if (where.Kind == ContextKind.Deferred
                    && state.FindSetterCall(where.Boundary!, operation.SemanticModel!, ct) is { } setter)
                {
                    state.RecordSharedMutation(new SharedMutation(
                        root.Kind == RootKind.Static ? root.Symbol : null,
                        operation.Syntax.GetLocation(),
                        typeState.Type,
                        DescribeTarget(operation, instance),
                        setter));
                }
                break;

            case RootKind.ThisField when typeState.IsComponent && Unwrap(instance) is IFieldReferenceOperation { Instance: IInstanceReferenceOperation }:
                // `_items.Add(x)` changes the field's value as surely as an assignment does.
                RecordFieldWrite((IFieldSymbol)root.Symbol!, operation, state, typeState, ct);
                break;
        }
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
            case IFieldReferenceOperation { Field: { IsStatic: false } field, Instance: IInstanceReferenceOperation } when typeState.IsComponent:
                RecordFieldWrite(field, write, state, typeState, ct);
                break;
        }
    }

    private static void RecordFieldWrite(IFieldSymbol field, IOperation write, CompilationState state, TypeState typeState, CancellationToken ct)
    {
        if (!SymbolEqualityComparer.Default.Equals(field.ContainingType.OriginalDefinition, typeState.Type.OriginalDefinition))
            return;

        var where = state.Classify(write.Syntax, write.SemanticModel!, ct);
        switch (where.Kind)
        {
            case ContextKind.Deferred:
                typeState.RecordFieldDeferredWrite(field, IsEffect(where.Boundary!, write.SemanticModel!, ct) ? "an effect" : "a handler");
                break;
            case ContextKind.Method:
                typeState.RecordFieldMethodWrite(field, where.Method!);
                break;
        }
    }

    /// <summary>Render-time reads of statics (REACTOR_STATE_003, _004) and of a component's own fields (_005).</summary>
    private static void AnalyzeMemberRead(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var operation = context.Operation;
        if (IsWriteTarget(operation))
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
                member, operation.Syntax.GetLocation(), typeState.Type, where.Boundary!, IsHookArgument(operation, state.Symbols)));
            return;
        }

        if (!typeState.IsComponent
            || ((IFieldReferenceOperation)operation).Instance is not IInstanceReferenceOperation
            || !SymbolEqualityComparer.Default.Equals(member.ContainingType.OriginalDefinition, typeState.Type.OriginalDefinition))
            return;
        // `_items.Add(x)` is a write, not a read (AnalyzeMutation records it).
        if (operation.Parent is IInvocationOperation invocation && invocation.Instance == operation && GetMutatedInstance(invocation, state.Symbols) is not null)
            return;
        if (state.Classify(operation.Syntax, operation.SemanticModel!, context.CancellationToken).Kind == ContextKind.Render)
            typeState.RecordFieldRenderRead((IFieldSymbol)member);
    }

    /// <summary>REACTOR_STATE_007: a local that a handler writes and render reads.</summary>
    private static void AnalyzeLocalReference(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var reference = (ILocalReferenceOperation)context.Operation;
        var local = reference.Local;
        var ct = context.CancellationToken;
        var model = reference.SemanticModel!;

        // `items.Add(x)` only counts when the local holds a collection render created itself, which
        // the next render throws away. One that aliases Props, a static or state is someone else's
        // object, and the other rules cover it.
        bool isWrite = IsWriteTarget(reference)
            || (reference.Parent is IInvocationOperation invocation && invocation.Instance == reference
                && GetMutatedInstance(invocation, state.Symbols) is not null
                && HoldsOnlyFreshAllocations(local, model, ct));

        var where = state.Classify(reference.Syntax, model, ct);
        if (isWrite)
        {
            if (where.Kind != ContextKind.Deferred)
                return;
            // A local declared inside the handler is the handler's own, not captured state.
            var declaration = local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct);
            if (declaration is null || where.Boundary!.Span.Contains(declaration.Span))
                return;
            typeState.RecordLocalHandlerWrite(local, reference.Syntax.GetLocation());
        }
        else if (where.Kind == ContextKind.Render)
        {
            typeState.RecordLocalRenderRead(local);
        }
    }

    private static bool HoldsOnlyFreshAllocations(ILocalSymbol local, SemanticModel model, CancellationToken ct)
        => LambdaCaptures.TryGetAssignedValues(local, model, ct, out var values)
            && values.Count > 0
            && values.All(v => v is BaseObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax
                or ImplicitArrayCreationExpressionSyntax or CollectionExpressionSyntax);

    /// <summary>A method group passed straight to a Reactor API runs as a handler (REACTOR_STATE_005).</summary>
    private static void AnalyzeMethodGroup(OperationAnalysisContext context, CompilationState state, TypeState typeState)
    {
        var reference = (IMethodReferenceOperation)context.Operation;
        IOperation current = reference;
        while (current.Parent is IDelegateCreationOperation or IConversionOperation)
            current = current.Parent;
        if (current.Parent is IArgumentOperation { Parent: { } call } && IsReactorCall(call))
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
            var props = propsType.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat);
            context.ReportDiagnostic(Diagnostic.Create(DeadShouldUpdateRule, location, type.Name, props));
            return;
        }

        if (AlwaysReturnsTrue(method, context.CancellationToken))
            context.ReportDiagnostic(Diagnostic.Create(AlwaysShouldUpdateRule, location, type.Name));
    }

    private static bool AlwaysReturnsTrue(IMethodSymbol method, CancellationToken ct)
    {
        foreach (var reference in method.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(ct) is not MethodDeclarationSyntax declaration)
                continue;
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
    private static IOperation? GetMutatedInstance(IOperation operation, KnownSymbols symbols)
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
        var type = instance.Type;
        if (type is null || type.IsValueType || symbols.IsObservable(type) || symbols.IsReactorType(type))
            return null;
        return instance;
    }

    private enum RootKind { Other, Props, Static, Context, ThisField }

    private readonly struct Root
    {
        public Root(RootKind kind, ISymbol? symbol)
        {
            Kind = kind;
            Symbol = symbol;
        }

        public RootKind Kind { get; }
        public ISymbol? Symbol { get; }
    }

    /// <summary>
    /// Walks a member/element access chain down to what it starts from: <c>Props</c>, a static
    /// member, a <c>UseContext</c> result, or one of the containing type's fields. Follows a local
    /// that is only ever assigned one value (or a <c>foreach</c> variable) to that value, a few hops
    /// deep, so <c>var items = Props.Items; items.Add(x);</c> still reaches <c>Props</c>.
    /// </summary>
    private static Root ResolveRoot(IOperation operation, KnownSymbols symbols, CancellationToken ct)
    {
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
                    return new Root(RootKind.Static, property.Property);
                case IFieldReferenceOperation { Field.IsStatic: true } field:
                    return field.Field.IsConst ? new Root(RootKind.Other, null) : new Root(RootKind.Static, field.Field);
                case IFieldReferenceOperation { Instance: IInstanceReferenceOperation } field:
                    return new Root(RootKind.ThisField, field.Field);
                case IPropertyReferenceOperation { Instance: { } instance and not IInstanceReferenceOperation }:
                    current = instance;
                    continue;
                case IFieldReferenceOperation { Instance: { } instance and not IInstanceReferenceOperation }:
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
                    return new Root(RootKind.Context, null);
                case ILocalReferenceOperation local when aliasHops++ < 3 && TryGetAlias(local, ct) is { } value:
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
        return model.GetOperation(values[0], ct);
    }

    private static IOperation Unwrap(IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation { IsImplicit: true } conversion:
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

    private static bool IsEffect(SyntaxNode handler, SemanticModel model, CancellationToken ct)
        => handler.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call } }
            && model.GetSymbolInfo(call, ct).Symbol is IMethodSymbol { Name: "UseEffect" or "UseLayoutEffect" };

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
        public StaticRead(ISymbol member, Location location, INamedTypeSymbol reader, SyntaxNode scope, bool isHookArgument)
        {
            Member = member;
            Location = location;
            Reader = reader;
            Scope = scope;
            IsHookArgument = isHookArgument;
        }

        public ISymbol Member { get; }
        public Location Location { get; }
        public INamedTypeSymbol Reader { get; }
        public SyntaxNode Scope { get; }
        public bool IsHookArgument { get; }
    }

    private sealed class SharedMutation
    {
        public SharedMutation(ISymbol? staticRoot, Location location, INamedTypeSymbol type, string target, string setter)
        {
            StaticRoot = staticRoot;
            Location = location;
            Type = type;
            Target = target;
            Setter = setter;
        }

        /// <summary>The static the mutated object hangs off, or <see langword="null"/> for a context value.</summary>
        public ISymbol? StaticRoot { get; }
        public Location Location { get; }
        public INamedTypeSymbol Type { get; }
        public string Target { get; }
        public string Setter { get; }
    }

    private sealed class KnownSymbols
    {
        private KnownSymbols(Compilation compilation, INamedTypeSymbol component, INamedTypeSymbol componentOfT)
        {
            Component = component;
            ComponentOfT = componentOfT;
            Render = component.GetMembers("Render").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 0);
            ShouldUpdate = component.GetMembers("ShouldUpdate").OfType<IMethodSymbol>().FirstOrDefault(m => m.Parameters.Length == 0);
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
        private readonly ConcurrentDictionary<SyntaxNode, string> _setterCalls = new();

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
                _changedStatics.Add(member.OriginalDefinition);
        }

        public void RecordSharedMutation(SharedMutation mutation)
        {
            lock (_gate)
                _sharedMutations.Add(mutation);
        }

        /// <summary>
        /// Where <paramref name="node"/> runs: during render, in a handler, in an ordinary method, or
        /// somewhere the analyzer can't tell. Builder lambdas (they return an <c>Element</c>) are
        /// transparent; any other lambda or a local function in between makes it unknown.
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
                                return new Where(ContextKind.Deferred, lambda);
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

            if (Symbols.IsElement(method.ReturnType))
            {
                return method.Parameters.Length == 1 && Symbols.IsRenderContext(method.Parameters[0].Type)
                    ? LambdaKind.RenderFunction
                    : LambdaKind.Transparent;
            }

            if (!Symbols.IsDeferredReturn(method))
                return LambdaKind.Other;

            SyntaxNode parent = lambda.Parent!;
            while (parent is ParenthesizedExpressionSyntax or CastExpressionSyntax)
                parent = parent.Parent!;

            // `control.Event += (s, e) => …`
            if (parent is AssignmentExpressionSyntax assignment
                && assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                && model.GetSymbolInfo(assignment.Left, ct).Symbol is IEventSymbol)
                return LambdaKind.Handler;

            // An argument to a Reactor API: an event callback, a modifier, UseEffect. WithAnimation
            // runs its callback on the spot, so it is transparent rather than a handler.
            if (parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: { } call } }
                && call is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax
                && model.GetSymbolInfo(call, ct).Symbol is IMethodSymbol target
                && IsReactorNamespace(target))
                return target.Name == "WithAnimation" ? LambdaKind.Transparent : LambdaKind.Handler;

            return LambdaKind.Other;
        }

        /// <summary>
        /// The name of a <c>UseState</c>/<c>UsePersisted</c>/<c>UseReducer</c> setter called inside
        /// <paramref name="handler"/>, or <see langword="null"/>.
        /// </summary>
        public string? FindSetterCall(SyntaxNode handler, SemanticModel model, CancellationToken ct)
        {
            var found = _setterCalls.GetOrAdd(handler, h => ComputeSetterCall(h, model, ct) ?? string.Empty);
            return found.Length == 0 ? null : found;
        }

        private string? ComputeSetterCall(SyntaxNode handler, SemanticModel model, CancellationToken ct)
        {
            foreach (var call in handler.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression is IdentifierNameSyntax callee
                    && model.GetSymbolInfo(callee, ct).Symbol is ILocalSymbol local
                    && IsHookSetter(local, model, ct))
                    return local.Name;
            }
            return null;
        }

        private bool IsHookSetter(ILocalSymbol local, SemanticModel model, CancellationToken ct)
        {
            if (local.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(ct) is not SingleVariableDesignationSyntax designation
                || designation.Parent is not ParenthesizedVariableDesignationSyntax pair
                || pair.Variables.Count != 2
                || pair.Variables[1] != designation
                || pair.Parent is not DeclarationExpressionSyntax declaration
                || declaration.Parent is not AssignmentExpressionSyntax assignment
                || assignment.Left != declaration
                || assignment.Right is not InvocationExpressionSyntax hookCall
                || hookCall.SyntaxTree != model.SyntaxTree)
                return false;
            return model.GetSymbolInfo(hookCall, ct).Symbol is IMethodSymbol hook
                && StatePairHooks.Contains(hook.Name)
                && Symbols.IsReactorSymbol(hook);
        }

        public void ReportCompilationEnd(CompilationAnalysisContext context)
        {
            List<StaticRead> reads;
            HashSet<ISymbol> changed;
            List<SharedMutation> mutations;
            lock (_gate)
            {
                reads = new List<StaticRead>(_staticReads);
                changed = new HashSet<ISymbol>(_changedStatics, SymbolEqualityComparer.Default);
                mutations = new List<SharedMutation>(_sharedMutations);
            }

            // REACTOR_STATE_004: once per static per render scope, in source order.
            var reported = new HashSet<(ISymbol, SyntaxNode)>(new MemberScopeComparer());
            foreach (var read in reads.OrderBy(r => r.Location.SourceTree?.FilePath, System.StringComparer.Ordinal).ThenBy(r => r.Location.SourceSpan.Start))
            {
                if (read.IsHookArgument || !changed.Contains(read.Member.OriginalDefinition))
                    continue;
                if (reported.Add((read.Member.OriginalDefinition, read.Scope)))
                    context.ReportDiagnostic(Diagnostic.Create(MutableStaticReadRule, read.Location, read.Member.Name));
            }

            // REACTOR_STATE_003: a static only matters when another component reads it during render.
            foreach (var mutation in mutations)
            {
                string? reader;
                if (mutation.StaticRoot is null)
                {
                    reader = "every other component that reads this context value";
                }
                else
                {
                    var other = reads.FirstOrDefault(r =>
                        SymbolEqualityComparer.Default.Equals(r.Member.OriginalDefinition, mutation.StaticRoot.OriginalDefinition)
                        && !SymbolEqualityComparer.Default.Equals(r.Reader.OriginalDefinition, mutation.Type.OriginalDefinition));
                    if (other is null)
                        continue;
                    reader = $"'{other.Reader.Name}', which reads it during render,";
                }
                context.ReportDiagnostic(Diagnostic.Create(SharedMutationRule, mutation.Location, mutation.Target, mutation.Setter, reader));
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
        private readonly HashSet<IFieldSymbol> _fieldRenderReads = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IFieldSymbol, string> _fieldDeferredWrites = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<IFieldSymbol, List<IMethodSymbol>> _fieldMethodWrites = new(SymbolEqualityComparer.Default);
        private readonly HashSet<IMethodSymbol> _handlerMethods = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ILocalSymbol> _localRenderReads = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ILocalSymbol, Location> _localHandlerWrites = new(SymbolEqualityComparer.Default);

        public TypeState(INamedTypeSymbol type, bool isComponent)
        {
            Type = type;
            IsComponent = isComponent;
        }

        public INamedTypeSymbol Type { get; }
        public bool IsComponent { get; }

        public void RecordFieldRenderRead(IFieldSymbol field)
        {
            lock (_gate)
                _fieldRenderReads.Add(field.OriginalDefinition);
        }

        public void RecordFieldDeferredWrite(IFieldSymbol field, string where)
        {
            lock (_gate)
            {
                if (!_fieldDeferredWrites.ContainsKey(field.OriginalDefinition))
                    _fieldDeferredWrites[field.OriginalDefinition] = where;
            }
        }

        public void RecordFieldMethodWrite(IFieldSymbol field, IMethodSymbol method)
        {
            lock (_gate)
            {
                if (!_fieldMethodWrites.TryGetValue(field.OriginalDefinition, out var methods))
                    _fieldMethodWrites[field.OriginalDefinition] = methods = new List<IMethodSymbol>();
                methods.Add(method);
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

        public void RecordLocalHandlerWrite(ILocalSymbol local, Location location)
        {
            lock (_gate)
            {
                if (!_localHandlerWrites.TryGetValue(local, out var existing) || location.SourceSpan.Start < existing.SourceSpan.Start)
                    _localHandlerWrites[local] = location;
            }
        }

        public void Report(SymbolAnalysisContext context)
        {
            lock (_gate)
            {
                foreach (var field in _fieldRenderReads.OrderBy(f => f.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
                {
                    string? where = _fieldDeferredWrites.TryGetValue(field, out var deferred) ? deferred : null;
                    if (where is null && _fieldMethodWrites.TryGetValue(field, out var methods))
                    {
                        var handler = methods.FirstOrDefault(m => _handlerMethods.Contains(m.OriginalDefinition));
                        if (handler is not null)
                            where = $"'{handler.Name}'";
                    }
                    if (where is not null)
                        context.ReportDiagnostic(Diagnostic.Create(FieldAsStateRule, field.Locations.FirstOrDefault() ?? Location.None, field.Name, where));
                }

                foreach (var pair in _localHandlerWrites.OrderBy(p => p.Value.SourceSpan.Start))
                {
                    if (_localRenderReads.Contains(pair.Key))
                        context.ReportDiagnostic(Diagnostic.Create(CapturedLocalWriteRule, pair.Value, pair.Key.Name));
                }
            }
        }
    }
}
