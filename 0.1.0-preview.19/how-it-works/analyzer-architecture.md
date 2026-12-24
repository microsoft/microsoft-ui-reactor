---
title: "Analyzer Architecture"
description: "This page walks through the Reactor analyzer pipeline end-to-end: how a diagnostic descriptor wires into the C# compilation, what happens on each InvocationExpression, and how to add your own rule."
sidebar:
  label: "Analyzer architecture"
---

Microsoft.UI.Reactor (Reactor) ships a small Roslyn analyzer suite that catches mistakes the
type system can't — conditional hook calls, missing list keys,
hardcoded colors, icon buttons with no accessible name, stale closure
captures in `UseMemoCells`, and missing XML docs on public API. The
analyzers run inside the C# compiler on every build, so a violation
shows up as a red squiggle in the editor before you ever run the app.
They're written to be cheap: each one starts with a syntactic gate
(does this invocation even mention the method name we care about?)
before consulting the [`SemanticModel`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor), which is
where the expensive type resolution lives. The most common mistake is
authoring a new analyzer that hits `SemanticModel.GetSymbolInfo` on
every `InvocationExpression` — that single change can double build
time on a large solution.

The user-facing catalog of diagnostics lives on the [Rules of
Reactor](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) page; this is the contributor view. The
analyzers sit in
[`src/Reactor.Analyzers/`](https://github.com/microsoft/reactor) and reach
every Reactor consumer because `Reactor.Analyzers.dll` is packed into the
`Microsoft.UI.Reactor` NuGet package under `analyzers/dotnet/cs`, which the
SDK loads automatically.

## The rule pipeline [#the-rule-pipeline]

![Reactor analyzer rule pipeline — SyntaxNode → invocation filter → fast-path name check → semantic model → diagnostic / code fix](/microsoft-ui-reactor/0.1.0-preview.19/images/analyzer-architecture/rule-pipeline.svg)

Every analyzer is a `DiagnosticAnalyzer` that registers one or more
syntax-node actions in `Initialize`. The host (Roslyn) hands the
analyzer a `SyntaxNodeAnalysisContext` per matching node; the analyzer
inspects the node, optionally walks the [`SemanticModel`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor)
to resolve symbols, and calls `context.ReportDiagnostic` when it finds a
violation. Reactor's analyzers all match on `SyntaxKind.InvocationExpression`
because every diagnostic in the catalog fires on a method call — a hook,
a factory, a modifier, a LINQ `Select`.

```csharp
public override void Initialize(AnalysisContext context)
{
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeSetterStaleRead, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeMutateThenSet, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeMemo, SyntaxKind.InvocationExpression);
}

private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;
    var methodName = GetInvokedMethodName(invocation);
    if (methodName is null) return;
    if (!LooksLikeHook(methodName)) return;
    if (!IsLikelyReactorHook(context, invocation)) return;
```

The four cheap calls at the top do the heavy lifting on cost:
`GetInvokedMethodName` reads the syntax tree only, `LooksLikeHook`
matches a `Use` prefix on the bare string, and `IsLikelyReactorHook`
short-circuits on `using` directives so a third-party method named
`UseSomething` doesn't trip the rule. Only after all three pass does
the rule body run. The same fast-path / slow-path layering shows up in
every analyzer in the suite — it's the difference between a rule that
costs microseconds per file and one that re-walks the symbol graph on
every invocation.

> **Caveat:** `SemanticModel.GetSymbolInfo` is allocation-heavy and not free even on a
> single call. Don't reach for it inside the syntax callback unless a
> cheaper syntactic check has already filtered the node down to plausible
> candidates. The `MissingWithKeyAnalyzer` is the extreme: every syntactic
> gate runs before any semantic call. Its `REACTOR_DSL_001` arm decides with
> a substring check for `.WithKey(` in the lambda body and a by-name walk to
> a layout factory, and only the few candidates that survive pay for
> `GetTypeInfo` on the projection and, for `ForEach`, `GetSymbolInfo` on the
> callee. Its `REACTOR_DSL_002` arm (non-stable
> keys) stays syntactic for the key itself: it walks the key
> expression and matches lambda parameter names and well-known per-render
> calls (`Guid.NewGuid()`, `DateTime.Now`, …) by name.

## Diagnostic descriptors [#diagnostic-descriptors]

Every diagnostic is described by a `DiagnosticDescriptor` — the id, the
title, the message format, the category, the severity, and the help URL
(when one exists). The descriptor is `static readonly` so Roslyn can
deduplicate it across analyzer instances.

```csharp
private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;

    // Match: Button(expr, action) as a factory call (IdentifierNameSyntax, not member access)
    if (invocation.Expression is not IdentifierNameSyntax identifier)
        return;
    if (identifier.Identifier.Text != "Button")
        return;

    var args = invocation.ArgumentList.Arguments;
    if (args.Count != 2)
        return;

    // If the first argument is a string literal, it's a text button — no diagnostic needed
    var firstArg = args[0].Expression;
    if (firstArg is LiteralExpressionSyntax literal
        && literal.IsKind(SyntaxKind.StringLiteralExpression))
        return;

    // Check the fluent chain for .AutomationName()
    if (HasModifierInChain(invocation, "AutomationName"))
        return;

    // Button(string label, action) is a text button even when the label is not a
    // literal (for example a localized resource lookup); its content names it.
    if (IsStringTyped(firstArg, context))
        return;

    context.ReportDiagnostic(Diagnostic.Create(
        Rule,
        invocation.GetLocation()));
}

private static bool IsStringTyped(ExpressionSyntax expression, SyntaxNodeAnalysisContext context)
{
    // ConvertedType covers a label type with an implicit conversion to string that
    // binds to the Button(string, ...) overload.
    var info = context.SemanticModel.GetTypeInfo(expression, context.CancellationToken);
    return info.Type?.SpecialType == SpecialType.System_String
        || info.ConvertedType?.SpecialType == SpecialType.System_String;
}
```

`AnalyzeInvocation` here is the rule body for [`REACTOR_A11Y_001`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor):
it matches `Button(expr, action)` as an `IdentifierNameSyntax`-rooted
call (not a member access — that filter alone rejects most invocations
in a typical codebase), then walks back up the fluent chain looking for
a `.AutomationName(...)` modifier. The walk caps at the enclosing
statement so a chain that wanders into another statement doesn't
falsely satisfy the rule. The `HasModifierInChain` helper is the same
shape every analyzer that needs to look at trailing modifiers uses.
Only after those cheap syntactic filters does it ask the semantic model
for the first argument's type: a `string`-typed label (a localized
resource lookup, a variable) is a text button and needs no extra name.

## The current diagnostic set [#the-current-diagnostic-set]

These are the rules shipping out of
[`src/Reactor.Analyzers/`](https://github.com/microsoft/reactor) today.
Severity is the default; consumers can promote or suppress per project
via `.editorconfig`. Contributor-only entries listed here —
`REACTOR_DOC_001`, `REACTOR_FLYOUT_001` and `REACTOR_FLYOUT_002` — live in the sibling
`src/Reactor.Analyzers.Internal/` project and are not shipped to consumers.
See [The doc-system analyzer](#the-doc-system-analyzer) for the documentation rule.
The flyout rules guard native placement writes and DP references in `src/Reactor`,
and report missing native guard symbols.

| Id | Severity | Title | Source |
|---|---|---|---|
| `REACTOR_THEME_001` | Warning | Use ThemeRef instead of hard-coded color | `UseThemeRefAnalyzer.cs` |
| `REACTOR_THEME_002` | Info | Consider lightweight styling for visual-state overrides | `UseLightweightStylingAnalyzer.cs` |
| `REACTOR_THEME_003` | Info | RequestedTheme modifier available | `RequestedThemeSetAnalyzer.cs` |
| `REACTOR_THEME_004` | Warning | Hard-coded Brush/Color object bypasses theme tokens | `UseThemeRefAnalyzer.cs` |
| `REACTOR_HOOKS_001` | Warning | Hook called conditionally | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_004` | Warning | Hook deps contains freshly allocated value | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_005` | Warning | Hook called outside Render or custom-hook method | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_006` | Info | UseResource fetcher looks non-idempotent (use UseMutation for writes) | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_007` | Warning | Builder closure capture missing from dependencies | `UseMemoCellsAnalyzer.cs` |
| `REACTOR_HOOKS_008` | Info | State variable read after its setter was called in the same synchronous handler (stale read) | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_009` | Warning | Command.DebounceMs is inert unless the command is routed through UseCommand | `CommandDebounceAnalyzer.cs` |
| `REACTOR_HOOKS_011` | Warning | Controlled input has a state-derived value but an inert change callback | `ControlledInputAnalyzer.cs` |
| `REACTOR_A11Y_001` | Warning | Icon-only button needs an accessible name | `AccessibilityAnalyzers.cs` |
| `REACTOR_A11Y_002` | Warning | Image needs alt text or AccessibilityHidden | `AccessibilityAnalyzers.cs` |
| `REACTOR_A11Y_003` | Warning | Form field needs a label | `AccessibilityAnalyzers.cs` |
| `REACTOR_A11Y_004` | Warning | Clickable container (.OnTapped) is not keyboard-reachable; add .IsTabStop(true) | `AccessibilityAnalyzers.cs` |
| `REACTOR_REF_001` | Warning | Use descriptor.Reference/binding.Reference instead of assigning ElementRef.Current to reference properties | `ReferenceCurrentReadAnalyzer.cs` |
| `REACTOR_DSL_001` | Warning | Dynamic list item missing .WithKey | `MissingWithKeyAnalyzer.cs` |
| `REACTOR_DSL_002` | Info | Non-stable .WithKey (index / Guid.NewGuid / DateTime.Now) | `MissingWithKeyAnalyzer.cs` |
| `REACTOR_DSL_003` | Warning | Typed collection keySelector never keys by item (returns constant/null or ignores the item), forcing a keyed-diff bailout | `ConstantKeySelectorAnalyzer.cs` |
| `REACTOR_DSL_004` | Info | Redundant .WithKey inside a ForEach over IReactorKeyed items; the factory already supplies that exact key | `MissingWithKeyAnalyzer.cs` |
| `REACTOR_DOCK_001` | Warning | OnLiveLayoutChanged feeds the live layout back into state | `OnLiveLayoutRoundTripAnalyzer.cs` |
| `REACTOR_DOC_001` | Warning | Public API missing XML doc summary | `XmlDocSummaryAnalyzer.cs` |
| `REACTOR_FLYOUT_001` | Error | Route native flyout placement writes through FlyoutPlacement.Apply | `FlyoutPlacementWriteAnalyzer.cs` |
| `REACTOR_FLYOUT_002` | Error | Resolve native flyout placement symbols | `FlyoutPlacementWriteAnalyzer.cs` |
| `REACTOR_EVENT_001` | Warning | Event wired via .Set(+=/-=) re-subscribes every render; use a declarative On* modifier or .OnMountAdd/.OnUnmountAdd | `SetEventSubscriptionAnalyzer.cs` |
| `REACTOR_ITEMS_001` | Warning | .Set(ItemsSource=...) on a Reactor-owned collection | `SetOwnedItemsSourceAnalyzer.cs` |
| `REACTOR_ITEMS_002` | Warning | ItemsView viewBuilder returns a statically non-ItemContainer root (mount-time InvalidOperationException); wrap it with ItemContainer(...) | `ItemsViewContainerRootAnalyzer.cs` |
| `REACTOR_CTRL_001` | Warning | .Set(SelectedItem/SelectedValue) fights controlled SelectedIndex | `SetSelectedItemAnalyzer.cs` |
| `REACTOR_VIS_001` | Warning | Imperative .Set(Visibility=...) instead of .IsVisible(...) | `PoolResetSetAnalyzer.cs` |
| `REACTOR_WIN2D_001` | Error | Win2D canvas draws UseCanvasResources output without .UseSharedDevice() (fatal cross-device draw) | `Win2DSharedDeviceAnalyzer.cs` |
| `REACTOR0050` | Warning | Optional<T> OneWay descriptor entries should provide dp: for ClearValue fallback | `OneWayClearValueAnalyzer.cs` |
| `REACTOR_PERSIST_001` | Warning | 2-arg UsePersisted defaults to Application scope; specify scope | `UsePersistedScopeAnalyzer.cs` |
| `REACTOR_DESC_001` | Warning | ControlRegistry.Register* lambda should be static (trim hygiene) | `StaticRegisterLambdaAnalyzer.cs` |
| `REACTOR_STATE_001` | Warning | INotifyPropertyChanged on a Component is invisible to the render loop | `ComponentInpcAnalyzer.cs` |
| `REACTOR_STATE_002` | Warning | Component mutates an object it received through `Props` (a mutator call, member or indexer assignment, followed through single-value locals and `foreach` variables; observable and Reactor-owned objects are skipped) | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_003` | Warning | A handler mutates a shared object in place and then calls an unrelated setter: a static another component reads during render, or a `UseContext` value. Reported at compilation end, once every render-time reader is known | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_004` | Info | Render reads a static that other code assigns or mutates in place outside render and static constructors (values passed straight to a `Use*` hook and `Context<T>` tokens are skipped). Reported at compilation end | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_005` | Warning | Component field read during render and written in a handler, an effect, or a method group passed to a Reactor API | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_006` | Info | Propless component's `ShouldUpdate()` always returns `true` | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_007` | Warning | Local written by a handler and read during render (a fresh collection mutated in place counts as a write) | `RenderPurityAnalyzer.cs` |
| `REACTOR_STATE_008` | Warning | Parameterless `ShouldUpdate()` override on a `Component<TProps>`, which the reconciler never calls | `RenderPurityAnalyzer.cs` |
| `REACTOR_THREAD_002` | Warning | Blocking a Task (.Result/.Wait) in Render/effect | `BlockingTaskAnalyzer.cs` |
| `REACTOR_OPT_001` | Info | Selection sentinel literal force-asserts instead of Optional<T>.Unset | `OptionalSentinelAnalyzer.cs` |
| `REACTOR_CMD_001` | Info | Raw-init Command + own click callback both set (callback wins; command never runs) | `RawCommandCallbackAnalyzer.cs` |
| `REACTOR_ICON_001` | Warning | `WindowIcon` source kind the target surface silently skips (`FromResource` on tray/overlay/thumbnail; `FromBytes`/`FromRgba` on the window caption or a jump list) | `WindowIconSurfaceAnalyzer.cs` |
| `REACTOR_THREAD_001` | Warning | UI-thread-only mutator called on a background thread | `UIThreadAffinityAnalyzer.cs` |
| `REACTOR_HOOKS_002` | Info | Hook after an early-return guard | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_003` | Warning | async-void UseEffect body | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_010` | Warning | Mutate-then-set reference state (same ref re-passed to setter) | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_012` | Warning | Memo dependency lacks value equality | `HookRulesAnalyzer.cs` |
| `REACTOR_HOOKS_013` | Warning | UseState/UsePersisted initial value allocated every render | `HookRulesAnalyzer.cs` |
| `REACTOR_CTX_001` | Info | Context value re-allocated each render (reference-equality type) | `ContextProvideAnalyzer.cs` |
| `REACTOR_GRID_001` | Warning | Declared Grid column/row that no child occupies (unused track) | `UnusedGridTrackAnalyzer.cs` |
| `REACTOR_INPUT_001` | Warning | Ctrl/Alt chord on .OnKeyDown is focus-scoped; use a Command accelerator | `OnKeyDownChordAnalyzer.cs` |
| `REACTOR_PERF_FUNCREF` | Info | Command constructed inline in the render path is re-allocated every render; wrap it in UseMemo | `MemoizeCommandAnalyzer.cs` |
| `REACTOR_PERF_001` | Info | Adjacent `Width`/`Height` calls on built-in element construction can use `Size` to avoid an intermediate layout, modifier, and element copy (ships a code fix) | `CombinedSizeModifierAnalyzer.cs` |
| `REACTOR_ANIM_002` | Info | Unstable .Keyframes trigger (DateTime.Now / Guid.NewGuid / per-render allocation) restarts the animation every render | `KeyframeTriggerAnalyzer.cs` |
| `REACTOR_INPUT_002` | Warning | Unsafe TryGetFiles in .OnDrop returns UNC/reparse/virtual files; use TryGetSafeLocalFiles | `UnsafeDropFilesAnalyzer.cs` |
| `REACTOR_NAV_001` | Warning | UseNavigation handle captured into a static field or property outlives the page and pins its dispatcher | `StaticNavigationHandleAnalyzer.cs` |
| `REACTOR_DIALOG_001` | Warning | Imperative ContentDialog.ShowAsync escapes the render tree; use the controlled ContentDialog(...) element with IsOpen | `ImperativeContentDialogAnalyzer.cs` |
| `REACTOR_MOD_001` | Info | Same atomic-replace placement modifier (.Grid/.Canvas/.RelativePanel/.Flex) applied twice in one chain; last-wins overwrite drops earlier args (ships a merge fix) | `DuplicateAtomicModifierAnalyzer.cs` |
| `REACTOR_MOD_002` | Info | `.Set(...)` assigns a property with a first-class fluent modifier — either `fe.PROP = v` or `Owner.SetPROP(fe, v)`. Callbacks run during mount and update. Reusing an element or its setter array can still allow structural skipping. Removing the callback alone leaves its write in place, while a declarative modifier can overwrite or clear the property (ships a chain-rewrite fix). | `PoolResetSetAnalyzer.cs` |
| `REACTOR_MOD_003` | Warning | The selected generic modifier overload compiles, but the reconciler discards its value on the mounted control. For example, `.Background(...)` on a `Rectangle` has no effect. The rule offers a fix to `.Fill(...)` or `.Stroke(...)` for shapes. | `NoOpModifierAnalyzer.cs` |
| `REACTOR_MOD_004` | Info | A later declaration of a property modifier replaces this one, in the same chain (`.Width(100).Width(50)`) or on a flyout or keyed `Memo` wrapper that shares the control (`Flyout(TextBlock(t).Width(100), menu).Width(50)`). The layered slots and the modifier-to-slot map (each slot's `FluentNames`, inverted) come from `ModifierSchema`, and a test checks that map against the `ElementExtensions` source. Ships a removal fix. | `OverlappingModifierAnalyzer.cs` |
| `REACTOR_MEDIA_001` | Info | WebView2 is a direct child of an auto-layout stack (HStack/VStack/FlexRow/FlexColumn) without explicit .Width/.Height | `UnsizedWebViewInStackAnalyzer.cs` |
| `REACTOR_LAYOUT_001` | Warning | `FitParent(...)` or a chart's `.FitParent()` is a direct child of `VStack`/`HStack` with no `.Height`/`.Width` on the stacking axis after it, so it measures 0 and never renders. The stack and the FitParent root bind through the semantic model, and opaque children (variables, calls, wrappers) are skipped | `FitParentUnsizedStackAnalyzer.cs` |
| `REACTOR_LAYOUT_002` | Info | A `FitParent` builder reads an outer local computed from `ActualWidth`/`ActualHeight`/`ActualSize`/`RenderSize`. A resize reruns only the builder, not the parent's render code, so the local is stale. Applies with or without options. Locals are followed through their initializers and assignments, and anything unknown stays quiet. No code fix | `FitParentMeasuredCaptureAnalyzer.cs`, `LambdaCaptures.cs` |
| `REACTOR_CHART_001` | Warning | Four-argument `.Margin(l, t, r, b)` chained after the `ChartElement<T>` overload of `Charts.FitParent` (directly or through generic layout modifiers) binds to the generic layout margin on the wrapper, so the axis margins revert to their defaults. Quiet when the builder chain already calls `ChartElement<T>.Margin`. Ships a fix that moves the call before `.FitParent()`, offered only when the move can't reorder side effects | `FitParentChartMarginAnalyzer.cs` |
| `REACTOR_ANIM_003` | Warning | async lambda to WithAnimation loses the ThreadStatic scope after await | `AnimationScopeAsyncAnalyzer.cs` |
| `REACTOR_ANIM_004` | Warning | `.Set` writes a `UIElement` transform facade (`Rotation`, `Scale`, `CenterPoint`, `RotationAxis`, `TransformMatrix`, the `*Transition` properties) or calls `StartAnimation` on an element whose chain uses a modifier that takes the composition visual (`ModifierTable.VisualOwningModifiers`), so WinUI rejects the write. Since spec 066 layer 4 that includes a non-identity `.Scale`/`.Rotation`/`.Translation`/`.CenterPoint`, and since layer 5 a `.TransformOrigin` other than `(0, 0)` (a constant identity value doesn't take the visual, unless the `.Set` writes the same facade); also flags a `.Set` `Translation` write that conflicts with `.Translation(...)` (#1642). Ships a fix to `.Rotation`/`.Scale`/`.CenterPoint` and to the `.XxxTransition()` modifiers, which run on the visual since spec 066 layer 2 (spec 066 §9.1) | `FacadeTransformSetAnalyzer.cs` |
| `REACTOR_LIFECYCLE_002` | Warning | UseEffect(Action) allocates a timer/subscription/event with no returned cleanup | `EffectCleanupAnalyzer.cs` |
| `REACTOR_LIFECYCLE_003` | Warning | A custom control updates its hosted child with Reconciler.UpdateChild, which skips the element-type check and leaves a replaced control mounted; use Reconcile (ships a rewrite fix) | `ReconcilerUpdateChildAnalyzer.cs` |
| `REACTOR_MEMO_001` | Info | Modifiers on a keyed Memo(key,factory) wrapper opt the row out of the recycle cache | `MemoWrapperModifierAnalyzer.cs` |
| `REACTOR_DYM_001` | Warning | Reactor property/field invoked like a method (e.g. `GridSize.Auto()`) | `NonInvocableMemberParensAnalyzer.cs` |
| `REACTOR_DYM_002` | Warning | Invented `Theme.*Background` token (e.g. `Theme.AppBackground`); use `Theme.SolidBackground` (`Theme.LayerBackground` → `Theme.LayerFill`) | `ThemeBackgroundSuffixAnalyzer.cs` |
| `REACTOR_DYM_003` | Warning | Mistyped Reactor factory name in call position (e.g. `Buton(...)`) | `FuzzyFactoryNameAnalyzer.cs` |
| `REACTOR_DYM_004` | Warning | Reactor factory called with too few arguments (CS7036), single unique overload — suggests the parameter shape | `MissingFactoryArgumentAnalyzer.cs` |
| `REACTOR_DYM_005` | Warning | String passed where a Reactor `Element` is expected (CS1503) — wrap it in a text factory | `StringForElementArgumentAnalyzer.cs` |
| `REACTOR_DYM_006` | Warning | Constant color string `BrushHelper` can't parse, so it renders gray (e.g. `.Background("orange")`, `.Foreground("#888")`, a font name under a `*FontFamily` resource key) — suggests the hex value (or `new FontFamily(...)` once that `ResourceBuilder.Set` overload exists) | `ColorStringLiteralAnalyzer.cs` |

`REACTOR_HOOKS_002` and `_003` were the reserved control-flow / data-flow slots
(variable hook counts across early returns, async boundaries inside `UseEffect`);
they now ship — `_002` flags a hook after a single-guard early return, `_003`
flags an `async`-void `UseEffect` body (spec 060 §4.1).

`RenderPurityAnalyzer` (`REACTOR_STATE_002` to `_008`, issue #1924) finds code
that relies on a setter re-rendering more than its own component: code that
changes data it doesn't own, or reads shared mutable data during render.
Since issue #1921 a setter re-renders only its own component, so that code
no longer refreshes. The analyzer works on
`IOperation` and decides when each read or write runs: during render (a
`Render` override or a `RenderContext => Element` render function, seen
through lambdas that return an `Element` and through `WithAnimation` and
`Animate`), in a handler (a lambda that returns `void`, a task or an `Action`
and is passed straight to a Reactor API, or one subscribed to an event with
`+=`), or in an ordinary method. Any other lambda in between makes the timing
unknown, and the rules stay quiet. `_003` needs a setter that runs after the
write on the same path and, for a static, a reader in another type whose
member path overlaps the write. `_003` and `_004` need the whole compilation
(who reads a static during render, and who changes it), so they report at
compilation end and show in the IDE only with full-solution analysis.

`REACTOR_MOD_003` checks `ModifierInfo.ControlGate` for common modifier writes.
When a `ThemeRef` overload has a separate receiver list,
the rule uses `ThemeControlGate`. Generic `Foreground` overloads share a receiver gate for
`Control`, `TextBlock`, `RichTextBlock`, and `IconElement`. The runtime uses
the same dependency-property lookup for common foreground brush modifiers, theme bindings,
and `InteractionStates` foreground overrides.

## Combined sizing without extra copies [#combined-sizing-without-extra-copies]

`REACTOR_PERF_001` is allocation guidance, not a correctness warning or an FPS claim.
For example, `Button("Save").Width(120).Height(32)` becomes
`Button("Save").Size(width: 120, height: 32)`. The fix also handles height-first
chains, keeping the arguments in their original evaluation order with named
arguments, and preserves explicit generic type arguments. Existing argument text
is kept intact, including whitespace observed by nested `CallerArgumentExpression` calls.

The rule binds both calls and the proposed `Size` call to Reactor's
`ElementExtensions`. It only follows built-in factories or direct built-in element
construction, optionally through Reactor's common modifiers. Unknown receivers and
custom element records are excluded because their copy constructors can have side
effects. Object initializers are also excluded because they can supply custom modifier
or layout records. Non-adjacent calls, expression trees, query expressions,
comments/directives in the rewritten portion, missing or shadowed `Size` methods, and incompatible result types are left
alone. The original factory call and handler registration are preserved.

There is no separate `mur check` Tier-3 mirror: those rules augment existing
compiler diagnostics, whereas this pattern is valid C#. The suggestion ships in
the bundled analyzer and can be configured through `.editorconfig`.

## Symbol-grounded matching — the WithKey case [#symbol-grounded-matching-the-withkey-case]

```csharp
static void AnalyzeMissingKey(
    SyntaxNodeAnalysisContext ctx,
    InvocationExpressionSyntax inv,
    int lambdaIndex,
    string projectionName,
    bool confirmReactorFactory = false)
{
    if (inv.ArgumentList.Arguments.Count <= lambdaIndex) return;
    if (inv.ArgumentList.Arguments[lambdaIndex].Expression is not LambdaExpressionSyntax lambda) return;

    var body = lambda.Body;
    if (body is BlockSyntax block) body = ExtractReturnExpression(block) ?? body;
    if (body is not InvocationExpressionSyntax) return;

    // Cheap textual probe — analyzers run hot, so avoid full symbol resolution.
    // If the lambda body mentions ".WithKey(" anywhere, assume it's keyed.
    var bodyText = body.ToString();
    if (bodyText.Contains(".WithKey(")) return;
```

[`REACTOR_DSL_001`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) is the clearest example of
cheap matching done right. It fires on a projection — either
`items.Select(x => Row(x))` or Reactor's own
`ForEach(items, x => Row(x))` — where `Row(...)` doesn't end in
`.WithKey(...)`, and the keyed/unkeyed decision itself is nothing but a
substring check on `body.ToString()`. The follow-on
`IsConsumedAsLayoutChildren` walk filters to
[`VStack`](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout) / `HStack` / `FlexRow` / `Grid` / `WrapGrid`
parents by name. A name match is not enough on its own, because a layout
factory also takes values built with `Select`, such as
`Grid(days.Select(_ => GridSize.Star()).ToArray(), rows, …)`. So the rule
then resolves the projection's type and skips anything that is not a
Reactor `Element`. It accepts the type the body converts to as well as its
own type, so a string or chart builder that `ForEach` converts to an
element still reports. It also follows `where T : Element` constraints.
An unresolved type keeps the syntactic verdict.

The two shapes need different amounts of evidence, and that is the
lesson. `Select` is safe on syntax alone: it is always a member access
on a collection, so a same-named method would have to be an extension
on the same receiver. `ForEach` is not. Under
`using static …Factories` it is a bare `IdentifierNameSyntax` — the
reason it originally slipped past the rule's member-access early return
(issue #1156) — and a bare identifier is exactly what *someone else's*
`using static` also produces. Receiver shape rules out the BCL
`list.ForEach(action)`, `Parallel.ForEach(source, body)`, and any
`X.ForEach(items, lambda)`, but it cannot separate two bare imports. So
`IsReactorForEach` resolves the symbol and checks the namespace,
running last — after the argument shape, the lambda body, the substring
probe and the layout walk have all passed — so the hot path never pays
for it. `REACTOR_DSL_002` calls the same helper, which is what stops the
two rules from disagreeing about what a projection is.

The severity is what justifies the extra evidence: DSL_001 is a
Warning, and an error under `TreatWarningsAsErrors`, so a false
positive breaks a build. DSL_002 is Info, and can afford to be looser.

```csharp
private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;

    if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess)
        return;

    var methodName = memberAccess.Name.Identifier.Text;
    if (!TargetMethods.Contains(methodName))
        return;

    var args = invocation.ArgumentList.Arguments;
    if (args.Count == 0)
        return;

    // Every string literal the first argument can evaluate to -- not just the argument itself.
    // Gating on `firstArg is LiteralExpressionSyntax` let a selected/unselected pair like
    // `.Background(isSelected ? "#E5F1FB" : "#FFFFFF")` through completely unreported, which is
    // still two hard-coded colours and still ignores the reader's theme.
    foreach (var literal in ColorLiterals(args[0].Expression))
        ReportHardCodedColor(context, literal, methodName);
}

/// <summary>
/// The string literals an argument can evaluate to.
/// </summary>
/// <remarks>
/// Only value-<em>selecting</em> shapes are walked — a parenthesis, conditional, null-coalesce,
/// or switch expression. Walking every descendant instead would reach into nested calls and
/// report things that are not colours at all, e.g. the argument of
/// <c>.Background(LookUpBrush("accent-ish"))</c>.
/// </remarks>
private static IEnumerable<LiteralExpressionSyntax> ColorLiterals(ExpressionSyntax? expression)
{
    switch (expression)
    {
        case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
            yield return literal;
            break;

        case ParenthesizedExpressionSyntax parenthesized:
            foreach (var nested in ColorLiterals(parenthesized.Expression)) yield return nested;
            break;

        case ConditionalExpressionSyntax conditional:
            foreach (var nested in ColorLiterals(conditional.WhenTrue)) yield return nested;
            foreach (var nested in ColorLiterals(conditional.WhenFalse)) yield return nested;
            break;

        case BinaryExpressionSyntax coalesce when coalesce.IsKind(SyntaxKind.CoalesceExpression):
            foreach (var nested in ColorLiterals(coalesce.Left)) yield return nested;
            foreach (var nested in ColorLiterals(coalesce.Right)) yield return nested;
            break;

        case SwitchExpressionSyntax switchExpression:
            foreach (var arm in switchExpression.Arms)
                foreach (var nested in ColorLiterals(arm.Expression)) yield return nested;
            break;
    }
}
```

[`REACTOR_THEME_001`](/microsoft-ui-reactor/0.1.0-preview.19/guides/theming-tokens) is a counterpoint: the rule
needs to read the string literals an argument to
`.Background("...")` / `.Foreground("...")` / `.WithBorder("...")` can
evaluate to, and map each one to a suggested theme token. It walks the
value-*selecting* shapes — a conditional, switch, null-coalesce, or
parenthesis — rather than only accepting a bare literal, because
`.Background(isSelected ? "#E5F1FB" : "#FFFFFF")` is still two
hard-coded colours. It deliberately does not walk into nested calls,
where a string is not necessarily a colour at all. The descriptor
message format has a
`{0}` slot for the suggested token, which the analyzer looks up in
`ColorToThemeToken` after the syntactic match. The diagnostic flows
through to a paired `CodeFixProvider` that rewrites the literal to the
matching `Theme.Accent` / `Theme.PrimaryText` member.

## Local-dataflow matching — the DebounceMs case [#local-dataflow-matching-the-debouncems-case]

[`REACTOR_HOOKS_009`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) sits at the other end of the
spectrum from the substring-only WithKey check: it needs a little local
data-flow. `Command.DebounceMs` only takes effect when the command is
routed through `UseCommand` — the leading-edge debounce window lives in
the hook store, and a plain `Command` record reconstructed every render
has nowhere to persist it. So `Button(new Command { … DebounceMs =
1500 })` is silently inert; nothing fails at compile or run time.

`CommandDebounceAnalyzer` anchors on the `new Command { … }` /
`… with { DebounceMs = … }` expression that sets a non-zero
`DebounceMs`, confirms via the semantic model that the type is the
Reactor `Command` / `Command<T>`, then asks one question: does this
value reach a control binding without passing through `UseCommand`?
When the command is assigned to a local, the rule walks every in-scope
reference to that local — if any reference is an argument to
`UseCommand`, the command is correctly routed and the rule stays
silent; if instead it flows into a Reactor binding factory (`Button`,
`MenuItem`, the `.Command(...)` modifier, …) the rule fires. A command
that is merely returned or stored is left alone, so a factory method
like `Command MakeSave() => new Command { … DebounceMs = … }` is not a
false positive. The paired code fix wraps the offending expression in
`UseCommand(...)`.

## Property-bag handoff to the code fix [#property-bag-handoff-to-the-code-fix]

Some rules carry data from the analyzer to the fix provider that isn't
trivial to recover from the diagnostic location alone. The
[`UseMemoCellsAnalyzer`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) does this — when the
builder lambda closes over a variable that isn't in `deps`, the rule
needs to tell the code fix which variable name to add:

```csharp
private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;
    var name = GetInvokedMethodName(invocation);
    if (name is null || !HookNames.Contains(name)) return;

    var model = context.SemanticModel;
    var symbol = model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
    if (symbol is null) return;

    // Match by symbol so user-defined methods named UseMemoCells in
    // unrelated namespaces don't trip the analyzer.
    if (!IsReactorMemoCellsHook(symbol)) return;
```

`CaptureNameProperty` is the contract. The rule body, after walking the
lambda's body for unbound captures, writes the variable name into
`Diagnostic.Properties` keyed by that string. The fix provider reads it
back out and inserts the corresponding argument into the call's
`deps` list. Round-tripping through the property bag is the supported
pattern — embedding the value in the message text would break the
fix the moment the message changes or gets localized.

## One id, two syntactic shapes — the attached-property case [#one-id-two-syntactic-shapes-the-attached-property-case]

Every rule in the `.Set` family starts from an *assignment*:
`SetLambdaHelpers` hands the analyzer the
`AssignmentExpressionSyntax` nodes in the lambda body, and each rule
layers its own member/type check on top. That shape covers instance
properties only. An attached-property write is a static call —
`AutomationProperties.SetName(fe, "Save")` — an
`InvocationExpressionSyntax` with no assignment anywhere in it, so it
was structurally invisible to the whole family:

```csharp
// Both have a modifier. Only the first one was diagnosed before the
// attached shape was added.
.Set(fe => fe.Margin = new Thickness(8))
.Set(fe => AutomationProperties.SetName(fe, "Save"))
```

The advice is identical either way — use the modifier — so both shapes
report the *same* diagnostic id, `REACTOR_MOD_002`, rather than a new
one; only the matching differs. (Both used to report the retired
`REACTOR_POOL_001` on pooled controls, on the premise that the pool
discards a `.Set` write. It does not: every mount and update re-runs
the setters. See spec 067 §13.)

**Keyed by owner, not by property name.** The instance table,
`ModifierTable.Properties`, is keyed by the bare property name, and
attached properties collide there: `AutomationProperties.SetName`
would key as `Name`, which is `FrameworkElement.Name` — a different,
modifier-less property the framework itself writes. Attached entries
therefore live in their own `ModifierTable.AttachedProperties`, keyed
`Owner.Property`. The key uses the *dependency property's* base name
(the `PROP` in `OWNER.PROPProperty`, which is what the consistency
test scans `CleanElement` for), and carries the setter method name
separately, because the two are not always the same —
`FlexPanel.SetMinWidth` writes `FlexMinWidthProperty`.

**Three gates, cheapest first.** The syntactic shape (a two-argument
`Owner.SetPROP` call) is free; the receiver-identity check — the first
argument must be the lambda parameter itself, looking through
parentheses and casts — is the one doing the real work, and mirrors
what `GetAssignedMemberAccess` does for assignments. Without it,
`.Set(panel => Grid.SetRow(panel.Children[0], 1))` would report a
write that never touches the pooled control. Last is a semantic pin on
the owner's namespace, so a user type that happens to be called
`AutomationProperties` stays silent. Owners with nothing in the table —
`Canvas`, `ScrollViewer`, `Grid` — never reach any of it.

**Not everything gets a fix.** An entry is auto-fixable only when the
setter's single value argument can be handed to the modifier verbatim.
`ToolTipService.SetToolTip(b, "x")` → `.ToolTip("x")` qualifies;
`AutomationProperties.SetPositionInSet(fe, 2)` does not, because
`.PositionInSet(position, size)` takes two arguments, and neither do
the eleven `FlexPanel` properties that all funnel into a single
`.Flex(...)` call. Those stay diagnostic-only. That split rides to the
fix provider through a second property-bag key alongside the reported
set, because part of the decision is semantic — whether
`SetToolTip`'s `object` argument really is a `string` — and the
analyzer is the side that already holds a `SemanticModel`.

## The doc-system analyzer [#the-doc-system-analyzer]

Phase 1.8 of [spec 041](https://github.com/microsoft/reactor) added
an analyzer that doesn't fire on application code at all — it fires
on the Reactor SDK's own source to keep the auto-generated reference
docset honest. `REACTOR_DOC_001` flags any public type, method,
property, field, or event without a `<summary>` XML doc comment.

It lives in its own project, `src/Reactor.Analyzers.Internal/`, and that
separation is the point. `Reactor.csproj` references
`Reactor.Analyzers.Internal` with `OutputItemType="Analyzer"` so the rule
runs while the framework itself compiles, and deliberately does *not*
pack that DLL into the nupkg — the rule has no purpose on consumer code
and used to leak there when it was bundled into `Reactor.Analyzers.dll`.
The mirror-image arrangement applies to the customer-facing bundle:
`Reactor.csproj` references `Reactor.Analyzers` with
`ReferenceOutputAssembly="false"` purely so its build output can be
packed to `analyzers/dotnet/cs`, and does *not* register it as an
analyzer over framework internals, where consumer-code rules would fire
spuriously. Today `Reactor.csproj` also carries
`REACTOR_DOC_001` in `NoWarn` alongside `CS1591`, so the framework build
does not currently gate on missing summaries; the wiring stays in place
so any project that wants stricter enforcement can re-enable the rule.
Unresolved `cref="X"` attributes are caught by
the built-in `CS1574` (severity configured in `src/Reactor/.editorconfig`); a
former `REACTOR_DOC_002` analyzer mirrored that same check under a
Reactor-specific id but added no analysis on top, so it was removed.

The doc analyzer registers a `SymbolAction` instead of a
`SyntaxNodeAction` — the question it answers is per-symbol
(is this symbol documented?) rather than per-syntax-node, so the
symbol-level callback is the cheaper and more accurate hook. It is not
alone: `ComponentInpcAnalyzer` (`REACTOR_STATE_001`) and
`StaticNavigationHandleAnalyzer` (`REACTOR_NAV_001`) register symbol
actions too, for the same reason. `FlyoutPlacementWriteAnalyzer` instead
registers operation actions to identify native placement writes and all
`FlyoutBase.PlacementProperty` references by symbol. Its Error diagnostic allows
those writes and DP references only inside the exact `FlyoutPlacement.Apply`
method. Even reads of the native DP must stay in that method, so aliases are
rejected at their source without control-flow analysis. This covers tuples,
heap storage, captured locals, parameters and helper returns as well as ordinary
local aliases. Reads of the native `Placement` property and unrelated DP symbols
remain allowed. If the current assembly defines `FlyoutPlacement` but a required
native type or member cannot be resolved, `REACTOR_FLYOUT_002` reports an Error
at the helper declaration and identifies the missing symbol. Unrelated
compilations without that helper are not diagnosed for missing WinUI symbols.
A missing matching `Apply` method still leaves native writes guarded by
`REACTOR_FLYOUT_001`; it is not an initialization failure.
Both flyout diagnostics are non-configurable Errors: `NoWarn`, editorconfig and
`#pragma` suppression cannot disable them or lower their severity. An MSBuild wiring
test checks that the actual core project includes and enables the internal analyzer;
the normal core build runs it and enforces its diagnostics.
The analyzer cannot detect a deleted call, so the positive routing test and per-branch
live fixtures remain necessary. Choose syntax, symbol or operation callbacks
according to the information the rule needs.

## Patterns [#patterns]

### Authoring a new analyzer [#authoring-a-new-analyzer]

The minimum new-analyzer surface is one descriptor, one registration,
one rule body, and — this one is not optional — one row in the
project's `AnalyzerReleases.Unshipped.md`. Roslyn's own `RS2008`
analyzer fails the build for any id with no release-tracking row, so
skipping it is a compile error, not a style nit; the row migrates to
`AnalyzerReleases.Shipped.md` when the rule ships. Start by writing the
descriptor with a stable id that follows the
`REACTOR_<CATEGORY>_<NNN>` convention:

```csharp
public const string DiagnosticId = "REACTOR_DYM_005";

private static readonly LocalizableString Title =
    "Reactor factory expects an Element, not a string";
private static readonly LocalizableString MessageFormat =
    "'{0}' expects an Element here but a string was supplied — wrap it in a text factory such as TextBlock, Heading or Caption";
private static readonly LocalizableString Description =
    "A string was passed where a Reactor Element is required (compiler CS1503). Wrap it in a text factory such as TextBlock(\"…\").";

private static readonly DiagnosticDescriptor Rule = new(
    DiagnosticId,
    Title,
    MessageFormat,
    "Reactor.DidYouMean",
    DiagnosticSeverity.Warning,
    isEnabledByDefault: true,
    description: Description);
```

Then register the syntax-node action in `Initialize` and write the
rule body. Mirror the layering from
[`HookRulesAnalyzer`](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) — cheapest syntactic check
first, name fast-path second, symbol resolution last, diagnostic
report only after all of those. If the rule wants a code fix, route
the relevant capture into `Diagnostic.Properties` and pair the
analyzer with a `CodeFixProvider` in the same assembly. Add a unit
test under `tests/Reactor.Tests/AnalyzerTests/` for the positive case,
the negative case, and any edge that almost trips the syntactic
fast path — those are the regressions that bite later.
(`tests/Reactor.Compile.Analyzer.Tests/` is the companion project that
proves a rule actually fires through a real `dotnet build`.)

> **Caveat:** `src/Reactor.Analyzers` targets **`netstandard2.0`**, because that is
> the only TFM a Roslyn analyzer can load from in every supported host
> (VS, `dotnet build`, OmniSharp). Nothing from net8+ is available:
> no `FrozenDictionary`, no `System.Text.Json` source-gen, no collection
> expressions over `ImmutableArray` builders you'd get for free in the
> main library. It also **cannot reference `src/Reactor.Cli`** — the
> analyzer assembly must stand alone inside the compiler process. When a
> rule needs logic the CLI already has (the `mur check` mirror of the same
> diagnostic is the usual case), copy it and add a parity test rather than
> introducing the reference.

## Common Mistakes [#common-mistakes]

### Reaching for SemanticModel on every node [#reaching-for-semanticmodel-on-every-node]

```csharp
// Don't:
private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;
    var symbol = context.SemanticModel.GetSymbolInfo(invocation).Symbol;
    if (symbol is not IMethodSymbol m) return;
    if (m.Name != "Button") return;
    // ...
}
```

```csharp
public override void Initialize(AnalysisContext context)
{
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(AnalyzeInvocation, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeSetterStaleRead, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeMutateThenSet, SyntaxKind.InvocationExpression);
    context.RegisterSyntaxNodeAction(AnalyzeMemo, SyntaxKind.InvocationExpression);
}

private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context)
{
    var invocation = (InvocationExpressionSyntax)context.Node;
    var methodName = GetInvokedMethodName(invocation);
    if (methodName is null) return;
    if (!LooksLikeHook(methodName)) return;
    if (!IsLikelyReactorHook(context, invocation)) return;
```

The anti-pattern resolves a full symbol on every invocation in the
compilation — every `.ToString()`, every `string.Format`, every
LINQ method, every method call in every test file. The correct shape
checks the method name syntactically first and only resolves the
symbol after the cheap check passes. On a large solution the
difference is seconds of build time per file.

## Tips [#tips]

**Match `IdentifierNameSyntax` for factories, `MemberAccessExpressionSyntax`
for modifiers.** Reactor factories are imported as
[`using static`](/microsoft-ui-reactor/0.1.0-preview.19/guides/components) so they show up as bare identifiers
(`Button(...)`, `VStack(...)`). Modifiers are always
`.Method(...)` chains, which are member accesses. Splitting on the
expression kind early prunes most of the irrelevant invocations
before any name check runs.

**Use `Diagnostic.Properties` for the fix-provider handoff.** Anything
the fix needs that isn't trivially recoverable from the diagnostic
`Location` goes in the property bag. Re-parsing the message text
breaks the moment the message is touched.

**Run the analyzer against `samples/`.** The Reactor sample apps
collectively cover every modifier and every hook combination the test
suite cares about. A new analyzer that produces zero findings against
`samples/` either over-fits its tests or has a syntactic gate that's
too narrow — both warrant a look before merge.

## Next Steps [#next-steps]

- **[Rules of Reactor](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor)** — User-facing catalog of every diagnostic in the suite.
- **[Theming Tokens](/microsoft-ui-reactor/0.1.0-preview.19/guides/theming-tokens)** — How `REACTOR_THEME_001` plugs into the styling story.
- **[Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility)** — How the `REACTOR_A11Y_*` rules read code.
- **[Hooks Internals](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/hooks-internals)** — Why the hook rules exist; the slot-table invariant they protect.
- **[DevTools Internals](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/devtools-internals)** — Next under-the-hood page.
