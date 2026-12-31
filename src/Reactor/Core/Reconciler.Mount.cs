using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core.Internal;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Reactor.Hooks;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinShapes = Microsoft.UI.Xaml.Shapes;
namespace Microsoft.UI.Reactor.Core;

// AI-HINT: Reconciler.Mount.cs — creates real WinUI controls from Element descriptions.
// Mount() dispatches through the V1 protocol: each element type resolves to a
// registered ControlDescriptor/IElementHandler (see ControlRegistry), which owns
// creation and property application. There is no longer a switch over Element
// subtypes and no MountXxx() methods — spec 048 removed that dispatch path; what
// remains here is the dispatch entry point plus the composition-primitive handlers.
// A handler allocates (or rents from pool) a WinUI control, sets properties, and
// wires event handlers that look up the current Element via the ReactorAttached
// DP (see Reconciler.SetElementTag), so handlers are wired once and survive
// element recycling — the trampoline re-reads the current Element on each fire.
// Context values are pushed/popped around child processing.

public sealed partial class Reconciler
{
    /// <summary>
    /// Creates a WinUI control tree from an Element tree. Returns null for EmptyElement.
    /// </summary>
    // <snippet:mount-phase>
    public UIElement? Mount(Element element, Action requestRerender)
    {
        // Component effects run once the outermost entry has applied the whole tree.
        bool outermost = _entryDepth == 0 && _effectHold == 0;
        var control = MountTree(element, requestRerender);
        if (outermost) RunQueuedEffects();
        return control;
    }

    private UIElement? MountTree(Element element, Action requestRerender)
    {
        ElementModifiers? modifiers = element.Modifiers;
        // </snippet:mount-phase>

        // A direct Mount from outside is an outermost frame for render-error propagation
        // (issue #1291), like a top-level Reconcile; recursive mounts just count.
        using var entryFrame = EnterFrame(Diagnostics.ReactorPerfTrace.ReconcileEntries.Mount, element);
        int mountFrame = ++_mountFrames;
        // Where this mount's completed roots start, while an ErrorBoundary records them.
        int boundaryRootsStart = _boundaryMountRoots?.Count ?? -1;

        // Push context values onto scope before processing children
        var ctxValues = element.ContextValues;
        int ctxCount = 0;
        if (ctxValues is { Count: > 0 })
        {
            _contextScope.Push(ctxValues);
            ctxCount = ctxValues.Count;
        }

        // Compute the ancestor-aware effective theme for ThemeRef-backed ResourceOverrides
        // resolution (mount-theme bug). The element's own RequestedTheme wins; otherwise
        // the subtree inherits the ambient threaded from its ancestors. Saved here so the
        // finally can restore the parent's value; the field itself is written INSIDE the
        // try below so an exception during child mount can't leak it to siblings.
        var prevAmbientTheme = _ambientRequestedTheme;
        var effectiveTheme = (modifiers?.RequestedTheme is { } ownTheme && ownTheme != ElementTheme.Default)
            ? ownTheme : prevAmbientTheme;

        UIElement? control;
        // Issue #965 — whether the control was created for this element (see ApplyModifiers).
        bool ownsControl = false;
        // A per-host RegisterType callback may return the control it mounted for a child
        // element; that control already describes the child (see ForwardsAnotherElement).
        bool registeredType = false;
        // Push stagger scope if this element has StaggerConfig — children mounted
        // inside MountXxx will consume stagger indices for their enter transitions.
        bool pushedStagger = element.StaggerConfig is not null;
        if (pushedStagger)
            PushStaggerScope(element.StaggerConfig!.Delay);
        var prevReconcilingElement = _reconcilingElement;
        var outerRent = _rentContext;
        _rentContext = ForMount(element, modifiers, outerRent);
        var outerVisualLaneRental = _visualLaneRental;
        _visualLaneRental = null;
        FrameworkElement? visualLaneRental = null;
        // A keyed Memo or flyout decorator mounts what it wraps one layer deeper on the same
        // control; anything else starts the elements it mounts at depth 0 (see FlyoutLayer).
        int sharedLayerDepth = _sharedLayerDepth;
        _sharedLayerDepth = WrapsSharedLayer(element) ? sharedLayerDepth + 1 : 0;
        // The outermost layer on a control collects the motion of the layers it wraps.
        bool motionWaits = _motionWaits;
        _motionWaits = false;
        var outerPendingMotion = _pendingMotion;
        if (!motionWaits) _pendingMotion = null;
        try
        {
        // The innermost element being mounted owns any virtualized-host context capture
        // its handler registers (see CaptureContextForHost).
        _reconcilingElement = element;
        // Publish the effective theme for the subtree — INSIDE the try so the finally
        // restores it on every exit (including an exception during child mount below).
        // Children mounted inside MountXxx and this element's own ApplyResourceOverrides
        // resolve ThemeRef ResourceOverrides against it.
        _ambientRequestedTheme = effectiveTheme;

        // Spec 048 §8 — four-arm dispatch precedence:
        //   (1) per-host `_v1Handlers` (explicit RegisterHandler + cached
        //       global registry hits),
        //   (2) per-host `_typeRegistry` (legacy RegisterType callbacks),
        //   (3) global `ControlRegistry` (lazy factory-as-registration table),
        //   (4) composition-primitive switch (Func/Memo/Error boundary…).
        // Arm 1 is the fast steady-state path; arm 3 caches into
        // _v1Handlers on first hit so arm 1 catches it next time.
        if (_v1Handlers.TryGet(element.GetType(), out var v1Entry))
        {
            // A keyed Memo is transparent only through the built-in arm 4. A handler registered for
            // one is app code that may write a facade on the control its child rents.
            if ((_rentContext.Candidate && MayUseAppHandler(element.GetType())) || _rentContext.Transparent)
                _rentContext = _rentContext with { Candidate = false, Transparent = false };
            control = MountV1Tracked(v1Entry, element, requestRerender);
            ownsControl = v1Entry.OwnsControl(element);
        }
        // Registered types checked first
        else if (_typeRegistry.TryGetValue(element.GetType(), out var reg))
        {
            _rentContext = _rentContext with { Candidate = false, Transparent = false };
            control = reg.Mount(element, requestRerender, this);
            registeredType = true;
        }
        else if (TryResolveFromControlRegistry(element.GetType(), out v1Entry))
        {
            if ((_rentContext.Candidate && MayUseAppHandler(element.GetType())) || _rentContext.Transparent)
                _rentContext = _rentContext with { Candidate = false, Transparent = false };
            control = MountV1Tracked(v1Entry, element, requestRerender);
            ownsControl = v1Entry.OwnsControl(element);
        }
        else
        {
        control = element switch
        {
            ErrorBoundaryElement eb => MountErrorBoundary(eb, requestRerender),
            ComponentElement comp => MountComponent(comp, requestRerender),
            FuncElement func => MountFuncComponent(func, requestRerender),
            MemoElement memo => MountMemoComponent(memo, requestRerender),
            // Issue #327 (Option A): a KeyedMemoElement that reaches Mount directly was used
            // OUTSIDE a virtualized ElementFactory (which resolves it to its inner element in
            // BuildOrCache before mounting). Treat it as a TRANSPARENT wrapper — mount its
            // factory output directly (no extra control, no cache). A later update is keyed:
            // CanUpdate skips when the MemoKey is unchanged and replaces (remounts the new
            // factory output) when it changes, so the mounted inner is never re-derived from
            // the old factory. Any modifiers on the wrapper itself are applied by the
            // post-dispatch ApplyModifiers below, exactly like any other element.
            KeyedMemoElement km => MountKeyedMemo(km, requestRerender),
            // EmptyElement is a no-op sentinel — callers (Reconcile, panel
            // children loops, ChildReconciler) already filter it before
            // reaching Mount, but MountContext.MountChild does not, so a V1
            // handler that forwards an EmptyElement child must still land
            // here as null rather than tripping the unregistered-type throw.
            EmptyElement => null,
            _ => ThrowNoHandlerRegistered(element),
        };
        // Composition primitives mount their own Border wrapper; a keyed memo is transparent.
        ownsControl = element is ErrorBoundaryElement or ComponentElement or FuncElement or MemoElement;
        }
        _sharedLayerDepth = sharedLayerDepth;

        if (control is not null)
        {
            DebugUIElementsCreated++;
            // Count only a control created for this element: a transparent keyed Memo, a
            // flyout decorator wrapping its target, or a RegisterType callback forwarding a
            // child hands back a control its inner Mount already counted. Forwarding is only
            // detectable while source publishing is on; guarded inline (as below) so ILC folds
            // the publisher out of a build without Reactor.DevtoolsSupport.
            if (Diagnostics.ReactorPerfTrace.ComponentEnabled
                && (ownsControl || registeredType
                    && !(global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported
                        && Diagnostics.ReactorSourcePublisher.IsEnabled
                        && ForwardsAnotherElement(control, element))))
                Diagnostics.ComponentPerfTally.AddChanges(1);
            // Highlight capture is gated by the flag, not just by list
            // existence: the list is allocated lazily on first flag-on and
            // never freed afterward, so a non-null check would keep
            // appending forever once the user toggles the flag off.
            if (ReactorFeatureFlags.HighlightReconcileChanges
                && _highlightMounted is not null)
                _highlightMounted.Add(control);
            if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
                && !(registeredType && ForwardsAnotherElement(control, element)))
                PublishSource(control, element);
        }

        // Issue #345 — one-time debug warning for HStack/VStack collapsing to 0×0 inside a
        // Grid Auto track. Gated so Release builds with the flag off pay a single flag read.
        if (global::Microsoft.UI.Reactor.Diagnostics.LayoutFootgunDetector.AlwaysOnInDebug || ReactorFeatureFlags.WarnLayoutFootguns)
            global::Microsoft.UI.Reactor.Diagnostics.LayoutFootgunDetector.Inspect(element);

        if (control is WinUI.TitleBar preModCtl)
        {
            global::Microsoft.UI.Reactor.Core.V1Protocol.TitleBarIconDefault
                .ObserveAfterSetters(preModCtl);
        }

        // Apply inline modifiers after mounting
        if (modifiers is not null && control is FrameworkElement fe)
            ApplyModifiers(fe, modifiers, requestRerender, ownsControl);
        if (control is FrameworkElement dragFe)
            ApplyDragAttached(dragFe, element.GetAttached<DragAttached>());
        // Issue #1262 — bind a `.Validate(field, value, …)` verdict to the control's
        // lifetime so it is withdrawn when the control leaves the tree. Gated on the
        // validation attachment specifically, not on `Attached is not null`: every
        // Grid/Canvas/Flex-positioned element carries attached metadata, and routing
        // those through here cost an attached-state DP read per mount for nothing.
        if (element.GetAttached<ValidationAttached>() is { } mountValidation
            && control is FrameworkElement valFe)
            V1Protocol.CompositeLifecycle.TrackElementValidation(valFe, mountValidation);

        // Re-apply the TitleBar's caption-derived height after modifiers so a
        // .Tall() without an explicit .Height(...) still sizes the control.
        // (issue #917)
        // Height sync is element-specific; the icon observation is not. A transparent
        // Component/Memo wrapper whose native control is a TitleBar still has its own
        // modifiers applied to that control, so gating the observer on the element would
        // leave a wrapper-level .OnMount(...) icon write unrecorded — and therefore
        // clobberable — while the pre-modifier observation above (gated on the control)
        // already saw it.
        if (control is WinUI.TitleBar tbCtl)
        {
            if (element is TitleBarElement tbEl)
                TitleBarElement.SyncControlHeightAfterModifiers(tbCtl, tbEl, TitleBarElement.WindowFor(this, tbCtl));

            // Anything that changed since the pre-modifier observation came from a
            // modifier; whether it recurs depends on the phase.
            global::Microsoft.UI.Reactor.Core.V1Protocol.TitleBarIconDefault
                .ObserveAfterModifiers(tbCtl, isMount: true);
        }

        // After modifiers + setters have had a chance to set an explicit
        // AutomationName, fall back to the control's visible caption so UIA
        // clients that read AutomationProperties.Name directly don't see an
        // empty string on a Button("Save", …). Author-supplied names win.
        if (control is FrameworkElement captionFe)
            ApplyDefaultAutomationName(captionFe, AccessibilityApplier.ResolveCaptionForElement(element));

        // Apply theme-resource bindings (ThemeRef → resolved Brush from WinUI resources)
        if (element.ThemeBindings is not null && control is FrameworkElement thFe)
            ApplyThemeBindings(thFe, element.ThemeBindings);

        // Apply per-control resource overrides (lightweight styling)
        if (element.ResourceOverrides is not null && control is FrameworkElement resFe)
            ApplyResourceOverrides(resFe, null, element.ResourceOverrides, _ambientRequestedTheme);

        // The stagger scope belongs to this mount, so its index is taken here even when the enter waits.
        var (staggerIdx, staggerDly) = control is not null && element.ElementTransition is not null
            ? ConsumeStaggerIndex() : default;
        // A keyed Memo shares its factory output's control and tag, so the exit paths read its
        // declaration from the control's state (#1663).
        if (control is not null && element is KeyedMemoElement && element.ElementTransition?.GetExitTransition() is not null)
        {
            var memoState = GetOrCreateReactorState(control);
            memoState.MemoTransition = element.ElementTransition;
            // Layers mount inside out, so a flyout already recorded on the shared control is inside the Memo.
            memoState.MemoWrapsDecorator = memoState.DecoratorElement is not null;
        }

        // A flyout that records itself after a keyed Memo's exit wraps that Memo.
        if (IsFlyoutDecorator(element)
            && control?.GetValue(ReactorAttached.StateProperty) is ReactorState { MemoTransition: not null } wrappedMemo
            && ReferenceEquals(wrappedMemo.DecoratorElement, element))
            wrappedMemo.MemoWrapsDecorator = false;

        // The layers above a shared target still have modifiers to write on this control, so motion waits
        // for them. A layer without motion joins a waiting chain too, and so does one whose .OnMount
        // already started the chain, because it has to shift the claims made under it.
        if (motionWaits)
        {
            if (control is not null && (DeclaresMotion(element) || _pendingMotion is { Count: > 0 }
                || _lastClaimFrame > mountFrame))
                (_pendingMotion ??= []).Add(new(control, element, mountFrame, staggerIdx, staggerDly));
        }
        else
        {
            StartPendingMotion();
            if (control is not null)
                StartMountMotion(new(control, element, mountFrame, staggerIdx, staggerDly));
        }

        // Queue connected animation start if a prepared animation exists with this key
        if (control is not null && element.ConnectedAnimationKey is not null)
            QueueConnectedAnimationStart(control, element.ConnectedAnimationKey);

        }
        finally
        {
            _reconcilingElement = prevReconcilingElement;
            _sharedLayerDepth = sharedLayerDepth;
            if (!motionWaits) _pendingMotion = outerPendingMotion;
            _rentContext = outerRent;
            visualLaneRental = _visualLaneRental;
            _visualLaneRental = outerVisualLaneRental;
            if (pushedStagger)
                PopStaggerScope();
            if (ctxCount > 0)
                _contextScope.Pop(ctxCount);
            _ambientRequestedTheme = prevAmbientTheme;
        }

        NoteMountCompleted(boundaryRootsStart, control);
        if (visualLaneRental is not null) ElementPool.SyncOpacityWhenLoaded(visualLaneRental);
        if (control is not null && _modifierMountParent is not null
            && ReferenceEquals(prevReconcilingElement, _modifierMountParent))
            (_modifierMounts ??= []).Add((control, element));
        return control;
    }

    // Issue #1920: records whether the handler pushed context values through MountContext.
    private UIElement MountV1Tracked(IV1HandlerEntry entry, Element element, Action requestRerender)
    {
        var dispatch = BeginHandlerDispatch(null);
        UIElement? control = null;
        try { return control = entry.Mount(element, requestRerender, this); }
        finally { EndHandlerDispatch(dispatch, control); }
    }

    /// <summary>A mounted layer whose animations wait for the layers sharing its control.</summary>
    /// <remarks>
    /// <c>Replaced</c> marks a layer whose update got a new control from the layers it wraps.
    /// <c>Frame</c> is then the last mount frame before that update.
    /// </remarks>
    private readonly record struct MountMotion(UIElement Control, Element Element, int Frame, int StaggerIndex,
        TimeSpan StaggerDelay, bool Replaced = false);

    // The motion of the layers under the outermost layer of the control being mounted or updated,
    // innermost first. Null when none declared any.
    private List<MountMotion>? _pendingMotion;

    // Set for the next Mount or Update, which consumes it: a layer above shares its control. Flyout
    // content never sets it, so its motion starts with its own mount.
    private bool _motionWaits;

    /// <summary>
    /// Mounts the element a keyed <c>Memo</c> or flyout decorator wraps. Its motion starts once the
    /// outermost layer on the control has written its modifiers.
    /// </summary>
    internal UIElement? MountSharedTarget(Element target, Action requestRerender)
    {
        _motionWaits = true;
        return Mount(target, requestRerender);
    }

    /// <summary>Updates the element a keyed <c>Memo</c> or flyout decorator wraps, see <see cref="MountSharedTarget"/>.</summary>
    internal UIElement? UpdateSharedTarget(Element oldTarget, Element newTarget, UIElement control, Action requestRerender)
    {
        _motionWaits = true;
        return Update(oldTarget, newTarget, control, requestRerender);
    }

    private static bool DeclaresMotion(Element element) =>
        element.ImplicitTransitions is not null || element.ThemeTransitions is not null
        || element.LayoutAnimation is not null || element.AnimationConfig is not null
        || element.ElementTransition is not null || element.InteractionStates is not null
        || element.KeyframeAnimations is not null || element.ScrollAnimation is not null
        || element.StaggerConfig is not null;

    private void StartPendingMotion()
    {
        if (_pendingMotion is not { } pending) return;
        _pendingMotion = null;
        foreach (var motion in pending) StartMountMotion(motion);
    }

    /// <summary>
    /// Starts what a mounted element declares about motion. Runs once every layer sharing the control
    /// has written its modifiers. An implicit key published earlier would animate those writes, and a
    /// running enter transition would be stopped by them.
    /// </summary>
    private void StartMountMotion(in MountMotion motion)
    {
        var (control, element, mountFrame, staggerIndex, staggerDelay, replaced) = motion;

        // A transparent layer (a keyed Memo, a flyout over its target) mounts over the control its
        // inner element just claimed implicit keys on. Those claims move one slot inward, so the
        // outermost layer is slot 0, as Update counts it (spec 066 §6.1).
        if (replaced)
        {
            int frame = ++_mountFrames;
            ShiftForwardedClaims(control, mountFrame, layer: element, self: element, stampFrame: frame);
            mountFrame = frame;
        }
        else ShiftForwardedClaims(control, mountFrame, layer: element);

        if (element.ImplicitTransitions is not null || element.ThemeTransitions is not null)
            ApplyTransitions(control, null, element.ImplicitTransitions, element.ThemeTransitions);

        // Composition-layer layout animation (implicit Offset/Size animation on Visual)
        if (element.LayoutAnimation is not null)
            ApplyLayoutAnimation(control, element.LayoutAnimation);

        if (element.AnimationConfig is not null)
            ApplyPropertyAnimation(control, element.AnimationConfig);

        if (element.ImplicitTransitions is not null || element.LayoutAnimation is not null
            || element.AnimationConfig is not null)
            StampImplicitClaims(control, mountFrame, element);

        // An update never plays a layer's own enter.
        if (element.ElementTransition is not null && !replaced)
            ApplyEnterTransition(control, element.ElementTransition, staggerIndex, staggerDelay, this);

        if (element.InteractionStates is not null)
            InteractionStateApplier.ApplyInteractionStates(control, element.InteractionStates);

        if (element.KeyframeAnimations is not null)
            ApplyKeyframeAnimations(control, element.KeyframeAnimations, this);

        if (element.ScrollAnimation is not null)
            ApplyScrollAnimation(control, element.ScrollAnimation);

        // Stagger delays go to the children, whose own motion has started by now.
        if (element.StaggerConfig is not null)
            ApplyStaggerDelays(control, element.StaggerConfig);
    }

    private UIElement? MountKeyedMemo(KeyedMemoElement memo, Action requestRerender)
    {
        var inner = WithWrapperKey(memo.Factory() ?? EmptyElement.Instance, memo.Key);
        var control = MountSharedTarget(inner, requestRerender);
        if (control is not null) RecordModifierTarget(control, memo, inner);
        return control;
    }

    /// <summary>
    /// Gives the factory output of a transparent <see cref="KeyedMemoElement"/> the wrapper's
    /// <see cref="Element.Key"/>.
    /// </summary>
    /// <remarks>
    /// The wrapper mounts no control of its own, so the inner control stands for it in the
    /// parent's child list while carrying the inner element's tag.
    /// <c>ChildReconciler.ReconcileKeyedMiddle</c> finds each surviving child by the key on
    /// that tag. Without the wrapper's key there, a keyed <c>Memo(key, …)</c> survivor is never
    /// found, so it stays unpatched at its old index while its siblings are placed around it,
    /// and a Grid parent then gives it another child's row and column.
    /// <para>The wrapper's key replaces an explicit key on the inner element. The parent diffs
    /// on the wrapper's key, and the inner element is never diffed against a different one: an
    /// unchanged <see cref="KeyedMemoElement.MemoKey"/> skips it (or, when a component inside it
    /// updated its own state, walks a fresh factory output against itself to reach that
    /// component), and a changed one remounts it.</para>
    /// </remarks>
    private static Element WithWrapperKey(Element inner, string? wrapperKey) =>
        wrapperKey is null || inner is EmptyElement || inner.Key == wrapperKey
            ? inner
            : inner with { Key = wrapperKey };

    /// <summary>
    /// Final dispatch arm: the four resolution arms in <see cref="Mount"/>
    /// (per-host <c>_v1Handlers</c>, per-host <c>_typeRegistry</c>, global
    /// <see cref="V1Protocol.ControlRegistry"/>, and the composition-primitive
    /// switch) have all missed. Throw with an actionable message instead of
    /// silently returning null — silent-null lets a misconfigured tree mount
    /// as if the element didn't exist, which is one of the hardest classes of
    /// Reactor bugs to diagnose.
    /// </summary>
    /// <remarks>
    /// Spec 062 §10 — with lazy self-registration the norm, this is reframed around
    /// what actually causes it rather than around a registration call most apps never
    /// make. It survives for a factory-carried control constructed by raw <c>new</c>
    /// that bypassed the factory trigger, a third-party control or handler override
    /// that was never registered, or a bespoke app-local element that was never
    /// registered on the host's reconciler via
    /// <see cref="Reconciler.RegisterHandler{TElement,TControl}"/> /
    /// <see cref="Reconciler.RegisterType{TElement,TControl}"/> (§8).
    /// <para>A <c>[GenerateReactorWrapper]</c> element is deliberately NOT listed as a
    /// cause: the generator emits a static constructor on the element type that calls
    /// <c>ControlRegistry.Register</c> (spec 058), and constructing an instance runs it —
    /// so by the time there is an instance to mount, registration has already happened.
    /// Listing it would send a wrapper author chasing a cause that cannot produce this.</para>
    /// See issue
    /// <see href="https://github.com/microsoft/microsoft-ui-reactor/issues/486"/>
    /// for the original trade-off discussion.
    /// </remarks>
    [global::System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static UIElement? ThrowNoHandlerRegistered(Element element)
    {
        // Reflection-light and AOT-safe by construction: the message names only
        // element.GetType() (plus its generic arguments), never a member walk or an
        // assembly scan.
        var elementType = element.GetType();
        var friendlyName = FriendlyTypeName(elementType);
        // FullName is the precise identifier (and keeps `Outer+Inner` nesting), but for a
        // closed generic it is an assembly-qualified monster —
        // `Foo`1[[System.Int32, System.Private.CoreLib, Version=…]]` — so generics use the
        // readable C# form instead. Non-generic output is unchanged.
        var elementTypeName = elementType.IsGenericType
            ? (string.IsNullOrEmpty(elementType.Namespace)
                ? friendlyName
                : elementType.Namespace + "." + friendlyName)
            : (elementType.FullName ?? elementType.Name);
        throw new InvalidOperationException(
            $"No handler is registered for element type '{elementTypeName}', so the " +
            "reconciler does not know how to mount it.\n\n" +
            "Registration is lazy: an element becomes mountable as a side effect of " +
            "the code that introduces it. One of these is missing:\n\n" +
            $"  (1) Create it through its factory. Built-in and factory-registered " +
            $"controls self-register on the factory call, so `new {friendlyName}(...)` " +
            "on its own never registers anything. Call the factory (e.g. " +
            "`Factories.TextBlock(\"\")`) at least once, then the direct-record idiom " +
            "is safe for the hot path.\n" +
            "  (2) To register a third-party control or override a built-in handler " +
            "globally at startup, use (in Microsoft.UI.Reactor.Core.V1Protocol) " +
            $"`ControlRegistry.Register<{friendlyName}, TControl>(static () => " +
            "new YourHandler())` — or " +
            $"`ControlRegistry.RegisterDecorator<{friendlyName}>(static () => new " +
            "YourDecoratorHandler())` for a " +
            "decorator-backed element that wraps a child instead of owning a leaf " +
            "control.\n" +
            "  (3) For a bespoke app-local control, register it on the host's " +
            $"reconciler before first mount: `reconciler.RegisterHandler<{friendlyName}, " +
            "TControl>(new YourHandler())` (or `RegisterType`).\n" +
            "  (4) As a blunt opt-in for the whole built-in catalog, call " +
            "`Microsoft.UI.Reactor.ReactorApp.RegisterAllBuiltIns()` at startup — this " +
            "makes every built-in element record mountable regardless of how it was " +
            "constructed, at the cost of rooting the catalog for the trimmer.\n\n" +
            "Authoring guide: docs/guide/extending-reactor-controls.md");
    }

    /// <summary>
    /// Formats a type for a copy-pasteable C# snippet: <c>DataGridElement`1</c> — the raw
    /// metadata name — becomes <c>DataGridElement&lt;T&gt;</c>, and a nested type keeps its
    /// declaring chain in C# form (<c>Outer.Inner&lt;T&gt;</c>) so the name stays
    /// unambiguous. Reflection-light (name, generic arguments, declaring type), so it stays
    /// AOT- and trim-safe.
    /// </summary>
    private static string FriendlyTypeName(Type type)
    {
        var sb = new global::System.Text.StringBuilder();
        var args = type.GetGenericArguments();
        AppendFriendlyTypeName(sb, type, args, args.Length);
        return sb.ToString();
    }

    /// <remarks>
    /// <paramref name="args"/> is the flat generic-argument list of the type being printed,
    /// which for a nested type is the whole chain outermost-first — so
    /// <c>Outer&lt;int&gt;.Inner&lt;string&gt;</c> reports <c>[int, string]</c> on the inner
    /// type. Each level therefore renders only <c>args[start..end]</c>: the declaring chain
    /// consumes its own prefix, and the arguments are not duplicated onto the nested name.
    /// </remarks>
    private static void AppendFriendlyTypeName(
        global::System.Text.StringBuilder sb, Type type, Type[] args, int end)
    {
        var declaring = type.IsNested ? type.DeclaringType : null;
        var start = declaring is { IsGenericType: true }
            ? declaring.GetGenericArguments().Length
            : 0;

        if (declaring is not null)
        {
            AppendFriendlyTypeName(sb, declaring, args, start);
            sb.Append('.');
        }

        var name = type.Name;
        var tick = name.IndexOf('`');
        sb.Append(name, 0, tick >= 0 ? tick : name.Length);

        if (end <= start) return;

        sb.Append('<');
        for (int i = start; i < end; i++)
        {
            if (i > start) sb.Append(", ");
            var nested = args[i].GetGenericArguments();
            AppendFriendlyTypeName(sb, args[i], nested, nested.Length);
        }
        sb.Append('>');
    }

    // Spec 047 §14 Phase 3-final Batch B — widened to internal static so
    // NumberBoxDescriptor can register the same captured-free trampolines
    // via the .Immediate entry shape.
    internal static readonly Microsoft.UI.Xaml.DependencyPropertyChangedCallback NumberBoxImmediateTextChanged =
        (sender, _) =>
        {
            if (sender is not WinUI.NumberBox box) return;
            HandleNumberBoxImmediateTextChanged(box, box.Text);
        };

    internal static void NumberBoxLoadedEnsureImmediateTextBox(object sender, RoutedEventArgs _)
    {
        if (sender is not WinUI.NumberBox box) return;
        if (EnsureNumberBoxImmediateTextBoxWiring(box))
            box.Loaded -= NumberBoxLoadedEnsureImmediateTextBox;
    }

    internal static bool EnsureNumberBoxImmediateTextBoxWiring(WinUI.NumberBox box)
    {
        var payload = ModifierEvents.GetOrCreateControlEventPayload<V1Protocol.NumberBoxEventPayload>(box);
        if (payload.ImmediateInnerWired) return true;

        box.ApplyTemplate();
        var input = FindDescendant<TextBox>(box);
        if (input is null) return false;

        payload.ImmediateInnerWired = true;
        input.TextChanged += (_, _) => HandleNumberBoxImmediateTextChanged(box, input.Text);
        return true;
    }

    internal static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        int count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            var nested = FindDescendant<T>(child);
            if (nested is not null) return nested;
        }
        return null;
    }

    internal static void HandleNumberBoxImmediateTextChanged(WinUI.NumberBox box, string text)
    {
        if (GetElementTag(box) is not NumberBoxElement el) return;
        if (el.OnValueChanged is null) return;
        if (el.GetAttached<Microsoft.UI.Reactor.Controls.Validation.ImmediateValueAttached>() is null) return;
        if (!double.TryParse(text,
            global::System.Globalization.NumberStyles.Float,
            global::System.Globalization.CultureInfo.CurrentCulture, out var parsed)) return;
        // Reject NaN/±Infinity — double.TryParse accepts the literal strings
        // "NaN"/"Infinity" by default, and NaN comparisons are never equal,
        // so the sync-guard below would let them through.
        if (!double.IsFinite(parsed)) return;
        if (parsed < el.Minimum || parsed > el.Maximum) return;
        if (el.Value.HasValue && AreNumberBoxValuesEquivalent(parsed, el.Value.Value)) return; // already in sync; suppresses post-programmatic-write callback
        if (CanSynchronizeNumberBoxImmediateValueWithoutReformat(el, text, parsed)
            && !AreNumberBoxValuesEquivalent(box.Value, parsed))
        {
            ChangeEchoSuppressor.BeginSuppress(box);
            box.Value = parsed;
        }
        el.OnValueChanged.Invoke(parsed);
    }








    private static WinUI.NavigationViewItem CreateNavItem(NavigationViewItemData data)
    {
        var item = new WinUI.NavigationViewItem { Content = data.Content, Tag = data.Tag ?? data.Content };
        var icon = IconResolver.ResolveIcon(data.IconElement, data.Icon);
        if (icon is not null) item.Icon = icon;
        if (data.Children is not null)
            foreach (var child in data.Children) item.MenuItems.Add(CreateNavItem(child));
        return item;
    }



    // Spec 045 §2.2 — pin button for ToolWindow tabs. When IsPinnable is
    // true the header becomes a StackPanel { TextBlock(title) , pin Button };
    // otherwise the existing string header path is preserved verbatim so
    // tabs without pin affordance are visually identical to baseline.
    // A composite header costs the tab its accessible name (see
    // SyncTabAutomationName), so callers pair the two.
    internal static object BuildTabHeader(TabViewItemData tabItem)
    {
        if (!tabItem.IsPinnable) return tabItem.Header;
        var sp = new WinUI.StackPanel
        {
            Orientation = WinUI.Orientation.Horizontal,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
        };
        var text = new WinUI.TextBlock
        {
            Text = tabItem.Header,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
        };
        sp.Children.Add(text);
        sp.Children.Add(BuildPinButton(tabItem));
        return sp;
    }

    /// <summary>
    /// Keeps a tab's UI Automation name equal to its title. WinUI's
    /// <c>TabViewItem</c> automation peer derives a Name only from a string
    /// <c>Header</c>, so the composite header <see cref="BuildTabHeader"/>
    /// builds for a pinnable tab would otherwise leave the tab unnamed for
    /// assistive technology. The title is mirrored onto
    /// <c>AutomationProperties.Name</c> while the header is composite, and
    /// the local value is released once the tab reverts to a plain string
    /// header, from which WinUI derives the name itself. Pass
    /// <paramref name="oldTab"/> as null for a freshly created container.
    /// </summary>
    internal static void SyncTabAutomationName(
        WinUI.TabViewItem tabViewItem,
        TabViewItemData? oldTab,
        TabViewItemData newTab)
    {
        if (newTab.IsPinnable)
        {
            if (oldTab is not { IsPinnable: true } || oldTab.Header != newTab.Header)
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tabViewItem, newTab.Header);
        }
        else if (oldTab is { IsPinnable: true })
        {
            tabViewItem.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
        }
    }

    /// <summary>
    /// In-place refresh of a pinnable tab header built by
    /// <see cref="BuildTabHeader"/>. Updates the embedded TextBlock + pin
    /// Button's Tag (so the captured Click handler resolves to the new
    /// OnPinRequested closure) + the FontIcon glyph for IsPinned state.
    /// Returns <c>false</c> when the existing StackPanel doesn't match
    /// the expected shape — the caller should fall back to a full
    /// rebuild. Spec 045 §2.2; called by <c>UpdateTabView</c>.
    /// </summary>
    internal static bool TryUpdatePinHeaderInPlace(
        WinUI.StackPanel existing,
        TabViewItemData oldTab,
        TabViewItemData newTab)
    {
        if (existing.Children.Count != 2) return false;
        if (existing.Children[0] is not WinUI.TextBlock label) return false;
        if (existing.Children[1] is not WinUI.Button pinBtn) return false;
        if (pinBtn.Content is not WinUI.FontIcon icon) return false;

        if (label.Text != newTab.Header) label.Text = newTab.Header;

        // Tag carries the live TabViewItemData; the Click handler reads
        // .OnPinRequested off the Tag. Swapping the Tag swaps the
        // closure without touching the visual tree.
        pinBtn.Tag = newTab;

        var newGlyph = newTab.IsPinned ? "" : "";
        if (icon.Glyph != newGlyph) icon.Glyph = newGlyph;

        if (oldTab.PinAutomationName != newTab.PinAutomationName)
        {
            if (!string.IsNullOrEmpty(newTab.PinAutomationName))
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(pinBtn, newTab.PinAutomationName);
                Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(pinBtn, newTab.PinAutomationName);
            }
            else
            {
                pinBtn.ClearValue(Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
                Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(pinBtn, null);
            }
        }
        if (oldTab.PinAutomationId != newTab.PinAutomationId
            && !string.IsNullOrEmpty(newTab.PinAutomationId))
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(pinBtn, newTab.PinAutomationId);
        }
        return true;
    }

    private static WinUI.Button BuildPinButton(TabViewItemData tabItem)
    {
        var btn = new WinUI.Button
        {
            Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Microsoft.UI.Xaml.Thickness(0),
            Padding = new Microsoft.UI.Xaml.Thickness(4, 0, 4, 0),
            Margin = new Microsoft.UI.Xaml.Thickness(6, 0, 0, 0),
            MinWidth = 0,
            MinHeight = 0,
            Content = new WinUI.FontIcon
            {
                FontFamily = WinRTCache.GetFontFamily(IconResolver.SymbolFontFallback),
                Glyph = tabItem.IsPinned ? "" : "",
                FontSize = 12,
            },
        };
        if (!string.IsNullOrEmpty(tabItem.PinAutomationName))
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, tabItem.PinAutomationName);
            Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(btn, tabItem.PinAutomationName);
        }
        if (!string.IsNullOrEmpty(tabItem.PinAutomationId))
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(btn, tabItem.PinAutomationId);
        // Tag with the TabViewItemData so updates can re-resolve the live
        // OnPinRequested closure (handler is captured at mount; if the
        // closure changes between renders the tag-based lookup picks up
        // the new one via the Header rebuild path).
        btn.Tag = tabItem;
        btn.Click += (s, _) =>
        {
            if (s is WinUI.Button b && b.Tag is TabViewItemData td)
                td.OnPinRequested?.Invoke();
        };
        return btn;
    }

    // ── Typed, data-driven TreeView<T> ───────────────────────────────────
    // Mount/Update bodies relocated to Reconciler.TemplatedTree.cs (spec 047 §14).

    /// <summary>
    /// Shared ContainerContentChanging handler for all templated items controls.
    /// On materialize: calls viewBuilder, mounts element, stores in ContentControl.
    /// On recycle: unmounts child, clears content.
    /// </summary>
    // Internal so the V1-owned TemplatedListLifecycle can wire it as the shared
    // realize/recycle handler; also reused 1:1 by Reconciler.KeyedItemsBinding.cs.
    internal void HandleTemplatedContainerContentChanging(object sender, ContainerContentChangingEventArgs args, Action requestRerender)
    {
        // A container recycled or re-realized for another row drops its previous row's pending
        // ambient-enter check, so it isn't left concealed or replays that row's fade (#1680).
        CancelOpacityRestart(args.ItemContainer);
        if (args.InRecycleQueue)
        {
            // Issue #951 — drop any name this container carried for its
            // previous row before WinUI hands the container to a new one.
            PropagateItemAutomationName(args.ItemContainer, null);
            if (args.ItemContainer.ContentTemplateRoot is ContentControl oldCc)
                UnmountItemView(oldCc, clearContent: true);
            return;
        }

        args.Handled = true;
        if (AreListRowsUnmounted((WinUI.ListViewBase)sender)) return;
        // §14 Phase 3 close-out: prefer the descriptor-stashed view source
        // (TemplatedItems<> strategy path) over the legacy element-based
        // fallback. The two implementations are interchangeable through
        // IItemViewSource — only the resolution order matters here.
        Internal.IItemViewSource? viewSource = GetItemViewSource((UIElement)sender!)
            ?? GetElementTag((UIElement)sender!) as TemplatedListElementBase;
        if (viewSource is not null && args.ItemIndex >= 0 && args.ItemIndex < viewSource.ItemCount
            && args.ItemContainer.ContentTemplateRoot is ContentControl cc)
        {
            // Realization runs from layout, outside the traversal — replay the
            // host's provider stack so the row sees its ancestors' context.
            using var realization = EnterRealization((UIElement)sender!);
            using var realizationTheme = EnterRealizationTheme(args.ItemContainer);
            // WinUI can re-realize a container without first raising the recycle event
            // for its previous row; unmount that row's view or its components leak.
            UnmountItemView(cc, clearContent: false);
            var itemElement = BuildKeyedItemView(viewSource, args.ItemIndex);
            var ctrl = Mount(itemElement, requestRerender);
            EnsureItemIdentity(ctrl, itemElement);
            cc.Content = ctrl;
            SetElementTag(cc, itemElement); // Store for later reconciliation

            PropagateItemAutomationName(args.ItemContainer, ctrl);

            // Spec 042 §6 — if this container is materializing a row that
            // the keyed diff tagged as inserted under an active
            // Animations.Animate transaction, fire a one-shot enter
            // animation on the realized container and clear the tag so the
            // next recycle/materialize cycle doesn't replay it.
            if (args.Item is ReactorRow row && row.PendingEnterAnimation is { } kind)
            {
                row.PendingEnterAnimation = null;
                ApplyAmbientEnterAnimation(args.ItemContainer, kind, this);
            }
        }
    }

    /// <summary>
    /// Unmounts the item view a templated items control's container hosts. The container's
    /// element tag marks the view as live: a sweep of parked containers
    /// (<see cref="SweepParkedContainers"/>) unmounts a view but leaves its visuals in
    /// place for a delete transition, and clears the tag so no path unmounts it twice.
    /// </summary>
    internal void UnmountItemView(ContentControl cc, bool clearContent)
    {
        if (GetElementTag(cc) is not null)
        {
            if (cc.Content is UIElement view)
                UnmountChild(view);
            ClearElementTag(cc);
        }
        if (clearContent)
            cc.Content = null;
    }
    /// <summary>
    /// Issue #951 — forwards an author-declared automation name from the item
    /// view's root onto its generated <c>ListViewItem</c> / <c>GridViewItem</c>.
    /// </summary>
    /// <remarks>
    /// WinUI exposes each row of a templated items control through an
    /// <c>ItemAutomationPeer</c> built from the <em>data item</em>, and that peer
    /// resolves its UIA <c>Name</c> as: the container peer's name when non-empty,
    /// otherwise the data item's string representation. The container peer in turn
    /// composes a name only from plain text at the root of the realized item view —
    /// a bare <c>TextBlock</c> works, a composite (stack / border / card) does not,
    /// and an <c>AutomationProperties.Name</c> set on the item view's root is not
    /// consulted at all. So without this forwarding an author has no way to name a
    /// row: <c>.AutomationName(...)</c> on the item view lands on an element WinUI
    /// never reads for the list item.
    /// <para>Nothing is invented here — the name is copied only when the author set
    /// one, and the container's local value is cleared otherwise so a recycled
    /// container can't announce the previous row's name.</para>
    /// </remarks>
    internal static void PropagateItemAutomationName(WinPrim.SelectorItem container, UIElement? itemRoot)
    {
        var name = itemRoot is null
            ? null
            : global::Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(itemRoot);

        if (string.IsNullOrEmpty(name))
            container.ClearValue(global::Microsoft.UI.Xaml.Automation.AutomationProperties.NameProperty);
        else
            global::Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(container, name);
    }

    /// <summary>
    /// Spec 042 §6 — apply a default fade-up enter animation to a
    /// container freshly realized under an <see cref="Animations.Animate"/>
    /// transaction. Uses the same per-container Composition path resolved
    /// by Q4 (not the shared <c>ListView.ItemContainerTransitions</c>
    /// collection) so concurrent transactions don't clobber each other. The element
    /// developer's <c>.Transition(...)</c> modifier still wins when set —
    /// this only fires when no per-element transition has been declared.
    /// </summary>
    internal static void ApplyAmbientEnterAnimation(UIElement container, AnimationKind kind, Reconciler? owner)
    {
        var curve = AnimationKindMap.ToCurve(kind);
        if (curve is null) return;
        // The fade takes the opacity channel, so a pending opacity restart must not replace it (#1669).
        CancelOpacityRestart(container);

        try
        {
            var visual = AnimationHelper.GetElementVisual(container);
            var compositor = visual.Compositor;

            // Set initial state, then animate to final. Opacity carries the
            // fade-in, to the container's own opacity like .Transition(Fade);
            // a small Y offset carries the slide-up so the row
            // visibly emerges rather than just appearing. Both targets use
            // the same curve so they stay phase-locked.
            var prevOffset = visual.Offset;
            visual.Offset = new global::System.Numerics.Vector3(prevOffset.X, prevOffset.Y + 12f, prevOffset.Z);

            StartEnterFade(container, visual, compositor, curve, TimeSpan.Zero, owner);

            var offsetAnim = AnimationHelper.CreateVector3TargetAnimation(compositor, prevOffset, curve);
            visual.StartAnimation("Offset", offsetAnim);
        }
        catch
        {
            // Composition can throw in headless / disposing contexts.
            // Animation is non-critical — correctness is preserved.
        }
    }

    private UIElement MountErrorBoundary(ErrorBoundaryElement eb, Action requestRerender)
    {
        var wrapper = new Border();
        Element renderedElement;
        Exception? caughtEx = null;

        var record = BeginBoundaryMount();
        // Whether the wrapper ended up with a child (the real one or the fallback); only a
        // mount that escapes before then leaves something to discard in the finally.
        bool settled = false;
        var node = new ErrorBoundaryNode();
        var previousBoundary = EnterBoundary(node, eb, wrapper, requestRerender);
        try
        {
            renderedElement = eb.Child;
            wrapper.Child = Mount(eb.Child, requestRerender);
            settled = true;
        }
        // An exception the app declined via RenderError.Propagate() is on its way out (issue
        // #1291); no boundary, including the internal guard around an app fallback, takes it.
        catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
        {
            _logger?.LogWarning(ex, "ErrorBoundary caught render error");
            caughtEx = ex;
            // The partly mounted child is discarded: run its effect cleanups now (issue
            // #1291), then mount the fallback under the enclosing record.
            _boundaryMountJournal = record.OuterJournal;
            RollBackBoundaryMount(record, attachedChild: null);
            _currentBoundary = node.Outer;
            renderedElement = eb.Fallback(ex);
            wrapper.Child = Mount(renderedElement, requestRerender);
            settled = true;
        }
        finally
        {
            ExitBoundary(node, previousBoundary);
            // An exception escaping the boundary (a declined propagation, or a failing
            // fallback) discards what it left as well. Best effort: the escaping exception wins.
            if (!settled && HasBoundaryMountLeftovers(record))
                RollBackDiscardedBoundaryMount(record, attachedChild: null);
            EndBoundaryMount(record);
        }

        node.ChildElement = eb.Child;
        node.RenderedElement = renderedElement;
        node.CaughtException = caughtEx;
        node.Fallback = eb.Fallback;
        _errorBoundaryNodes[wrapper] = node;
        _boundaryMountJournal?.Add(wrapper);

        // Spec 010 — composition wrappers carry the DSL call site too. Without this
        // an intercepted ErrorBoundary(...) has a non-null Element.CallSite that
        // ReactorSourceMap.GetSource can never reach, because the Border it mounts
        // is the realized control an inspector actually hits. Costs nothing when
        // unstamped: NeedsTag is false for a callback-free, key-free, extras-free
        // element, so no ReactorState is allocated.
        SetElementTagIfNeeded(wrapper, eb);
        return wrapper;
    }

    private UIElement MountComponent(ComponentElement compElement, Action requestRerender)
    {
        var component = compElement.CreateInstance();

        if (compElement.Props is not null && component is IPropsReceiver receiver)
            receiver.SetProps(compElement.Props);

        // Each component gets its own Border wrapper as an identity anchor
        // in _componentNodes, preventing key collisions when components nest.
        var wrapper = new Border();
        var node = new ComponentNode
        {
            Component = component, RenderedElement = null, Element = compElement,
            PreviousProps = compElement.Props,
        };
        node.Wrapper = wrapper;
        _componentNodes[wrapper] = node;
        _boundaryMountJournal?.Add(wrapper);
        // Perf span: Render() and the subtree mount (spans close on every exit).
        using var perfSpan = BeginPerfComponentSpan(node, compElement, Diagnostics.ComponentRenderTrace.Reasons.Mount);

        // Children are mounted with the component's own rerender callback, which marks only
        // the component that set state (see Reconciler.ScopedRender.cs).
        var componentRerender = CreateComponentRerender(node, requestRerender);

        bool traceRendered = Diagnostics.ComponentRenderTrace.IsEnabled;
        long renderedStart = traceRendered ? global::System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        bool renderReported = false;
        Element childElement;
        bool inEffects = false;
        int render = BeginNodeRender(node);
        try
        {
            component.Context.BeginRender(componentRerender, _contextScope, Owner);
            using (ValidationRenderScope.Begin(ReadContext(ValidationContexts.Current)))
            {
                childElement = ValidationRenderScope.ApplyProvide(component.Render());
            }
            inEffects = true;
            component.Context.FlushRenderEffects();
            QueueEffects(node, render);
        }
        // Inside an ErrorBoundary — or a fatal exception the fallback arm below won't take:
        // name the failing component, then rethrow unchanged (see ReconcileComponent). An
        // exception the app declined via RenderError.Propagate() was already reported where
        // it was thrown, so it passes through unreported (issue #1291).
        catch (Exception ex) when ((_errorBoundaryDepth > 0 || ex is OutOfMemoryException or StackOverflowException)
            && !RenderErrorDispatch.IsPropagating(ex))
        {
            // The render still happened: report it, as the trailing arm does for the rest.
            if (traceRendered)
                EmitComponentRendered(node, null, compElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            EmitRenderError(Diagnostics.ComponentNames.For(component, compElement), ex);
            throw;
        }
        catch (Exception ex) when (_errorBoundaryDepth == 0 && ex is not OutOfMemoryException and not StackOverflowException && !RenderErrorDispatch.IsPropagating(ex))
        {
            // Report before building the fallback: its time is not this render's, and a
            // fallback that throws must not swallow the event.
            if (traceRendered)
            {
                EmitComponentRendered(node, null, compElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
                renderReported = true;
            }
            var failedName = Diagnostics.ComponentNames.For(component, compElement);
            _logger?.LogError(ex, "Component Render() threw during mount: {ComponentName}", failedName);
            // Before the fallback: the app's handler may call Propagate(), which throws.
            EmitRenderError(failedName, ex);
            childElement = BuildInTreeFallback(ex, inEffects, component.GetType().Name);
        }
        // Every other exception propagates (to an enclosing ErrorBoundary, or a fatal one
        // to the host); the render still happened, so report it (the wrapper is
        // discarded, so no registry entry) and rethrow.
        catch (Exception) when (traceRendered)
        {
            EmitComponentRendered(node, null, compElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            throw;
        }
        if (traceRendered && !renderReported)
            EmitComponentRendered(node, null, compElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
        UIElement? childControl = global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
            ? MountUnderOwner(childElement, componentRerender, Diagnostics.ReactorSourceFormat.ComponentName(component, compElement))
            : Mount(childElement, componentRerender);

        wrapper.Child = childControl;
        // Map the id only once the subtree has mounted: a descendant that throws into an
        // enclosing ErrorBoundary discards this wrapper without unmounting it.
        if (traceRendered)
            TrackMountedComponent(node, wrapper);
        node.RenderedElement = childElement;
        // Spec 010 - see MountErrorBoundary: the wrapper is the realized control an
        // inspector hits, so it has to carry the call site. Free when unstamped.
        SetElementTagIfNeeded(wrapper, compElement);
        return wrapper;
    }

    private UIElement MountFuncComponent(FuncElement funcElement, Action requestRerender)
    {
        var ctx = new RenderContext();
        var wrapper = new Border();
        var node = new ComponentNode
        {
            Context = ctx, RenderedElement = null, Element = funcElement,
        };
        node.Wrapper = wrapper;
        _componentNodes[wrapper] = node;
        _boundaryMountJournal?.Add(wrapper);
        // Perf span: Render() and the subtree mount (spans close on every exit).
        using var perfSpan = BeginPerfComponentSpan(node, funcElement, Diagnostics.ComponentRenderTrace.Reasons.Mount);

        // Children are mounted with the component's own rerender callback, which marks only
        // the component that set state (see Reconciler.ScopedRender.cs).
        var componentRerender = CreateComponentRerender(node, requestRerender);

        bool traceRendered = Diagnostics.ComponentRenderTrace.IsEnabled;
        long renderedStart = traceRendered ? global::System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        bool renderReported = false;
        Element childElement;
        bool inEffects = false;
        int render = BeginNodeRender(node);
        try
        {
            ctx.BeginRender(componentRerender, _contextScope, Owner);
            using (ValidationRenderScope.Begin(ReadContext(ValidationContexts.Current)))
            {
                childElement = ValidationRenderScope.ApplyProvide(funcElement.RenderFunc(ctx));
            }
            inEffects = true;
            ctx.FlushRenderEffects();
            QueueEffects(node, render);
        }
        // Inside an ErrorBoundary — or a fatal exception the fallback arm below won't take:
        // name the failing component, then rethrow unchanged (see ReconcileComponent). An
        // exception the app declined via RenderError.Propagate() was already reported where
        // it was thrown, so it passes through unreported (issue #1291).
        catch (Exception ex) when ((_errorBoundaryDepth > 0 || ex is OutOfMemoryException or StackOverflowException)
            && !RenderErrorDispatch.IsPropagating(ex))
        {
            if (traceRendered)
                EmitComponentRendered(node, null, funcElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            EmitRenderError(Diagnostics.ComponentNames.For(null, funcElement), ex);
            throw;
        }
        catch (Exception ex) when (_errorBoundaryDepth == 0 && ex is not OutOfMemoryException and not StackOverflowException && !RenderErrorDispatch.IsPropagating(ex))
        {
            // Report before building the fallback: its time is not this render's, and a
            // fallback that throws must not swallow the event.
            if (traceRendered)
            {
                EmitComponentRendered(node, null, funcElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
                renderReported = true;
            }
            _logger?.LogError(ex, "FuncComponent Render() threw during mount");
            // Before the fallback: the app's handler may call Propagate(), which throws.
            EmitRenderError(Diagnostics.ComponentNames.For(null, funcElement), ex);
            childElement = BuildInTreeFallback(ex, inEffects, componentName: null);
        }
        // Every other exception propagates (to an enclosing ErrorBoundary, or a fatal one
        // to the host); the render still happened, so report it (the wrapper is
        // discarded, so no registry entry) and rethrow.
        catch (Exception) when (traceRendered)
        {
            EmitComponentRendered(node, null, funcElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            throw;
        }
        if (traceRendered && !renderReported)
            EmitComponentRendered(node, null, funcElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
        UIElement? childControl = global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
            ? MountUnderOwner(childElement, componentRerender, nameof(FuncElement))
            : Mount(childElement, componentRerender);

        wrapper.Child = childControl;
        // Map the id only once the subtree has mounted: a descendant that throws into an
        // enclosing ErrorBoundary discards this wrapper without unmounting it.
        if (traceRendered)
            TrackMountedComponent(node, wrapper);
        node.RenderedElement = childElement;
        // Spec 010 - see MountErrorBoundary: the wrapper is the realized control an
        // inspector hits, so it has to carry the call site. Free when unstamped.
        SetElementTagIfNeeded(wrapper, funcElement);
        return wrapper;
    }

    private UIElement MountMemoComponent(MemoElement memoElement, Action requestRerender)
    {
        var ctx = new RenderContext();
        var wrapper = new Border();
        var node = new ComponentNode
        {
            Context = ctx, RenderedElement = null, Element = memoElement,
            MemoDependencies = memoElement.Dependencies,
        };
        node.Wrapper = wrapper;
        _componentNodes[wrapper] = node;
        _boundaryMountJournal?.Add(wrapper);
        // Perf span: Render() and the subtree mount (spans close on every exit).
        using var perfSpan = BeginPerfComponentSpan(node, memoElement, Diagnostics.ComponentRenderTrace.Reasons.Mount);

        // Children are mounted with the component's own rerender callback, which marks only
        // the component that set state (see Reconciler.ScopedRender.cs).
        var componentRerender = CreateComponentRerender(node, requestRerender);

        bool traceRendered = Diagnostics.ComponentRenderTrace.IsEnabled;
        long renderedStart = traceRendered ? global::System.Diagnostics.Stopwatch.GetTimestamp() : 0;

        bool renderReported = false;
        Element childElement;
        bool inEffects = false;
        int render = BeginNodeRender(node);
        try
        {
            ctx.BeginRender(componentRerender, _contextScope, Owner);
            using (ValidationRenderScope.Begin(ReadContext(ValidationContexts.Current)))
            {
                childElement = ValidationRenderScope.ApplyProvide(memoElement.RenderFunc(ctx));
            }
            inEffects = true;
            ctx.FlushRenderEffects();
            QueueEffects(node, render);
        }
        // Inside an ErrorBoundary — or a fatal exception the fallback arm below won't take:
        // name the failing component, then rethrow unchanged (see ReconcileComponent). An
        // exception the app declined via RenderError.Propagate() was already reported where
        // it was thrown, so it passes through unreported (issue #1291).
        catch (Exception ex) when ((_errorBoundaryDepth > 0 || ex is OutOfMemoryException or StackOverflowException)
            && !RenderErrorDispatch.IsPropagating(ex))
        {
            if (traceRendered)
                EmitComponentRendered(node, null, memoElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            EmitRenderError(Diagnostics.ComponentNames.For(null, memoElement), ex);
            throw;
        }
        catch (Exception ex) when (_errorBoundaryDepth == 0 && ex is not OutOfMemoryException and not StackOverflowException && !RenderErrorDispatch.IsPropagating(ex))
        {
            // Report before building the fallback: its time is not this render's, and a
            // fallback that throws must not swallow the event.
            if (traceRendered)
            {
                EmitComponentRendered(node, null, memoElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
                renderReported = true;
            }
            _logger?.LogError(ex, "MemoComponent Render() threw during mount");
            // Before the fallback: the app's handler may call Propagate(), which throws.
            EmitRenderError(Diagnostics.ComponentNames.For(null, memoElement), ex);
            childElement = BuildInTreeFallback(ex, inEffects, componentName: null);
        }
        // Every other exception propagates (to an enclosing ErrorBoundary, or a fatal one
        // to the host); the render still happened, so report it (the wrapper is
        // discarded, so no registry entry) and rethrow.
        catch (Exception) when (traceRendered)
        {
            EmitComponentRendered(node, null, memoElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
            throw;
        }
        if (traceRendered && !renderReported)
            EmitComponentRendered(node, null, memoElement, Diagnostics.ComponentRenderTrace.Reasons.Mount, renderedStart);
        UIElement? childControl = global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
            ? MountUnderOwner(childElement, componentRerender, nameof(MemoElement))
            : Mount(childElement, componentRerender);

        wrapper.Child = childControl;
        // Map the id only once the subtree has mounted: a descendant that throws into an
        // enclosing ErrorBoundary discards this wrapper without unmounting it.
        if (traceRendered)
            TrackMountedComponent(node, wrapper);
        node.RenderedElement = childElement;
        // Spec 010 - see MountErrorBoundary: the wrapper is the realized control an
        // inspector hits, so it has to carry the call site. Free when unstamped.
        SetElementTagIfNeeded(wrapper, memoElement);
        return wrapper;
    }

    // ── ItemsView ───────────────────────────────────────────────────────

    /// <summary>
    /// Translate the user-facing layout-kind enum to a real WinUI
    /// <see cref="WinUI.Layout"/>. All three layouts live under
    /// <c>Microsoft.UI.Xaml.Controls</c>; <c>StackLayout</c> here is the
    /// virtualizing layout (not the panel of the same name).
    /// </summary>
    private static WinUI.Layout BuildItemsViewLayout(ItemsViewLayoutKind kind) => kind switch
    {
        ItemsViewLayoutKind.LinedFlowLayout => new WinUI.LinedFlowLayout
        {
            LineSpacing = 4,
            MinItemSpacing = 4,
        },
        // Leave MinItemWidth / MinItemHeight at the WinUI default of 0.
        // The layout then measures the first realized item and applies
        // that size uniformly to the rest — far less likely to clip
        // user content than picking arbitrary minimums. Users who want
        // explicit cell sizing can override via .Set(iv => iv.Layout =
        // new UniformGridLayout { MinItemWidth = ..., MinItemHeight = ... }).
        ItemsViewLayoutKind.UniformGridLayout => new WinUI.UniformGridLayout
        {
            MinRowSpacing = 4,
            MinColumnSpacing = 4,
        },
        _ => new WinUI.StackLayout { Spacing = 4 },
    };

    // ── RelativePanel ───────────────────────────────────────────────────


    // ── MediaPlayerElement ──────────────────────────────────────────────


    private static void DispatchToElement<TElement>(FrameworkElement fe, Action<TElement> body)
        where TElement : Element
    {
        var dispatcher = fe.DispatcherQueue;
        if (dispatcher is null) return;
        dispatcher.TryEnqueue(() =>
        {
            if (GetElementTag(fe) is TElement el) body(el);
        });
    }

    // ── AnnotatedScrollBar ──────────────────────────────────────────────


    // ── Popup ───────────────────────────────────────────────────────────


    // ── SwipeControl ──────────────────────────────────────────────────


    private static SwipeItem CreateSwipeItem(SwipeItemData data)
    {
        var si = new SwipeItem
        {
            Text = data.Text,
            BehaviorOnInvoked = data.BehaviorOnInvoked,
        };
        if (data.IconSource is not null) si.IconSource = data.IconSource;
        if (data.Background is not null) si.Background = data.Background;
        if (data.Foreground is not null) si.Foreground = data.Foreground;
        if (data.OnInvoked is not null) si.Invoked += (s, e) => data.OnInvoked();
        return si;
    }


}
