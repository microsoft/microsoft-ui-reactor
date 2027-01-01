using Microsoft.UI.Reactor.Animation;
using Microsoft.UI.Reactor.Controls.Validation;
using Microsoft.UI.Reactor.Core.Internal;
using Microsoft.UI.Reactor.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media.Imaging;
using WinUI = Microsoft.UI.Xaml.Controls;
using WinPrim = Microsoft.UI.Xaml.Controls.Primitives;
using WinShapes = Microsoft.UI.Xaml.Shapes;
using WinDocs = Microsoft.UI.Xaml.Documents;
using Windows.UI.WebUI;

namespace Microsoft.UI.Reactor.Core;

// AI-HINT: Reconciler.Update.cs — patches existing WinUI controls to match new Elements.
// Update() diffs old vs new Element and mutates the existing control in-place.
// Critical optimization: Element.ShallowEquals short-circuits when nothing changed.
// Returns null if existing control was patched; returns a new UIElement if the
// control type changed (caller must swap). Each UpdateXxx method mirrors its
// MountXxx counterpart but only touches properties that differ.

public sealed partial class Reconciler
{
    // The depth of the layer being updated in its control's shared-target chain, 0 for the
    // outermost (spec 066 §6.1). It names that layer's implicit animation claims.
    private int _implicitSlot;
    // Set when a layer of the control being updated deferred an implicit key's restore.
    private bool _implicitDeferred;
    private bool _retainsFlyoutInteractionStates;
    // Set by an inner layer that applied interaction states on the control being updated, so the
    // outermost layer refreshes the showing state's brushes once (RefreshShowingStateBrushes).
    private bool _statesRefreshPending;
    // The control whose interaction states a layer of the current update is dropping, so a layer
    // underneath that hands a record back knows the state's restore value is about to go away.
    private UIElement? _statesEndingOn;
    private InteractionStatesConfig? _updatingInteractionStates;
    private (UIElement? Control, InteractionStatesConfig? Config, bool WritesForegroundAfterSetters) _pendingFlyoutForegroundRelease;
    // Mount frames are numbered as they start, so a frame nested in another has a higher number.
    // A control whose claims were made by a deeper frame was forwarded to this layer by its
    // handler (a keyed Memo, a flyout, any decorator, even one that reports it owns the control),
    // so those claims move one slot inward before this layer claims. Each Mount that handles the
    // claims then records itself as their outermost owner.
    private int _mountFrames, _lastClaimFrame;

    private void StampImplicitClaims(UIElement control, int frame, Element element)
    {
        if (ImplicitAnimationSlots.Claims(control) is not { } claims) return;
        Stamp(claims, frame, element);
    }

    private void Stamp(ImplicitAnimationClaims claims, int frame, Element element)
    {
        claims.MountFrame = frame;
        if (claims.MountOwner is null) claims.MountOwner = new(element);
        else claims.MountOwner.SetTarget(element);
        if (frame > _lastClaimFrame) _lastClaimFrame = frame;
    }

    // In Mount, `layer` is the element being mounted: it shifts and becomes the owner. In
    // Update's replaced-control path, `self` is the updating element: when its own Mount is
    // the outermost owner, that Mount already numbered the claims. `stampFrame` is the frame the
    // layer records as the claims' owner (Mount's own frame, or a fresh one for a replacement).
    private void ShiftForwardedClaims(UIElement control, int frame, Element? layer = null, Element? self = null,
        int stampFrame = 0)
    {
        if (_lastClaimFrame <= frame || ImplicitAnimationSlots.Claims(control) is not { } claims
            || claims.MountFrame <= frame) return;
        if (self is not null && claims.MountOwner?.TryGetTarget(out var owner) == true && ReferenceEquals(owner, self)) return;
        claims.ShiftInward();
        if (layer is not null) Stamp(claims, stampFrame > 0 ? stampFrame : frame, layer);
    }

    internal void ReleaseDeferredFlyoutForeground(UIElement control, bool writesForegroundAfterSetters = false,
        bool restoresExplicitForeground = false)
    {
        var pending = _pendingFlyoutForegroundRelease;
        if (!ReferenceEquals(pending.Control, control)) return;

        _pendingFlyoutForegroundRelease = default;
        // #1687's explicit fallback is prepared before the target's setters.
        InteractionStateApplier.ReleaseRemovedInteractionForeground(control, pending.Config,
            !restoresExplicitForeground && (writesForegroundAfterSetters || pending.WritesForegroundAfterSetters));
    }

    /// <summary>
    /// Diffs oldEl vs newEl and patches the existing control. Returns null if patched in-place,
    /// or a replacement UIElement if the control type changed at runtime.
    /// </summary>
    internal UIElement? Update(Element oldEl, Element newEl, UIElement control, Action requestRerender)
    {
        DebugElementsDiffed++;
        bool motionWaits = _motionWaits;
        _motionWaits = false;
        int mountMark = _mountFrames;
        var modifierParent = ReferenceEquals(ModifierUpdate.Control, control) ? _reconcilingElement : null;
        int implicitSlot = modifierParent is null ? 0 : _implicitSlot + 1;
        var mountedModifierTarget = modifierParent is null ? null : RecordModifierTarget(control, modifierParent, newEl);
        ElementModifiers? oldModifiers = oldEl.Modifiers;
        ElementModifiers? modifiers = newEl.Modifiers;
        bool sharesModifierTarget = RefreshModifierTarget(control, mountedModifierTarget ?? oldEl, newEl);

        // Compute the ancestor-aware effective theme for ThemeRef-backed ResourceOverrides
        // resolution (mount-theme bug): the element's own RequestedTheme wins, else the
        // subtree inherits the ambient threaded from its ancestors. Kept as a LOCAL here;
        // the shallow-skip arm below passes it directly. The _ambientRequestedTheme FIELD
        // (read by children recursed inside UpdateXxx / fresh subtrees this Update mounts)
        // is written ONLY on the non-skip path inside the try/finally below, so the
        // early-returning skip arm can never leak it to callers/siblings on an exception.
        var prevAmbientTheme = _ambientRequestedTheme;
        var effectiveTheme = (modifiers?.RequestedTheme is { } ownTheme && ownTheme != ElementTheme.Default)
            ? ownTheme : prevAmbientTheme;

        // Short-circuit: if old and new elements are structurally identical,
        // skip all WinUI property access. This is the critical optimization for
        // large grids where only a fraction of elements change each frame.
        // Theme note (narrowed per #758): this element-level shallow-skip arm still
        // re-applies a ThemeRef-backed ResourceOverride — its CONCRETE brush depends on
        // the effective theme, which can change independently of the element tree (e.g.
        // a parent RequestedTheme toggle), so it must be re-resolved. ThemeBindings are
        // ALSO re-applied here but no longer strictly need to be: their live theme-resource
        // bindings self-heal natively (which is why the CHILD-level CanSkipUpdate /
        // container-skip gates no longer decline for them) — the re-apply is a no-op while
        // the binding is still in place, retained for the element-level path.
        // ReferenceEquals would fail constantly because fluent chains like
        // .Width(200).Margin(10) produce a fresh ElementModifiers each render —
        // identical values, new instance. Use structural equality so we skip
        // when nothing actually changed.
        //
        // Callback-presence (oldEl.HasCallbacks == newEl.HasCallbacks) must
        // also match: ShallowEquals ignores delegate identity, so a null→non-null
        // OnClick transition would otherwise be skipped and the lazy-wire path
        // in UpdateXxx never gets to attach the WinRT event. If presence
        // changes, force Update so EnsureXxxWiring (poolable) or the diff-based
        // null→non-null checks (non-poolable) can subscribe.
        // Context-consumer subtree check is placed LAST in the skip predicate so
        // the recursive HasConsumedContextChangedInSubtree walk only runs after the
        // cheap structural gates pass (via && short-circuiting). Elements that can't
        // be skipped (e.g. ShallowEquals false) never pay for the subtree traversal,
        // and MayHaveChangedContext short-circuits it away entirely unless a provider or
        // RequestedTheme on the current path changed in this pass (issue #1920).
        // Issue #1784: whether this element is a layer of a shared target (its parent on the control
        // published its layer state). What the layers above declare is read only for a layer, after the skip.
        bool sharedLayer = modifierParent is not null && ReferenceEquals(_sharedLayerHost, modifierParent);
        // ShallowEquals already compares these modifier buckets, including WinUI brush values.
        bool shallowEqual = Element.ShallowEquals(oldEl, newEl);
        if (shallowEqual
            && oldEl.HasCallbacks == newEl.HasCallbacks
            && !ForceRenderThroughWrapper(newEl)
            && !IsOnDirtyAncestorPath(control)
            && !ShouldDeclineSkip(control, newEl)
            // A layer above dropped a property: one declared here (or below) takes it over and must be written.
            && !(sharedLayer && SharedLayerAboveDroppedProperty()))
        {
            DebugElementsSkipped++;
            // Refresh live callbacks and native flyout ownership. Inert display
            // leaves (TextBlock, Image, Border, etc.) still avoid the DP write.
            if ((newEl.HasCallbacks || IsFlyoutDecorator(newEl)) && control is FrameworkElement tagFeSE)
                RefreshElementTagOnSkip(tagFeSE, oldEl, newEl);
            else if (CallSiteChangedOnSkip(oldEl, newEl) && control is FrameworkElement srcFeSE)
                RefreshElementTagOnSkip(srcFeSE, oldEl, newEl);   // spec 010 — keep the reported line live
            if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
                && CallSiteChangedOnSkip(oldEl, newEl))
                PublishSourceOnSkip(control, newEl);
            if (newEl.ThemeBindings is not null && control is FrameworkElement thFeSE)
                ThemeBindingApplier.ApplyThemeBindings(thFeSE, newEl.ThemeBindings, modifiers, _resourceRefreshActive);
            // Re-resolve ThemeRef-based resource overrides on theme change, against the
            // ancestor-aware effective theme (lag-free vs. fe's own ActualTheme view).
            if (newEl.ResourceOverrides is { ThemeRefs.Count: > 0 } && control is FrameworkElement resFeSE)
                ApplyResourceOverrides(resFeSE, newEl.ResourceOverrides, newEl.ResourceOverrides, effectiveTheme);
            // #721 — refresh the cached gesture/drag dispatch closures so a skipped
            // element whose only change is a per-render gesture/drag closure dispatches
            // the latest closure (not a stale capture) without re-arming the trampolines.
            if ((GestureDispatch.HasGestureOrDragSlots(modifiers) || GestureDispatch.HasGestureOrDragSlots(oldModifiers))
                && control is FrameworkElement gestFeSE)
                GestureDispatch.RefreshGestureDragStateOnSkip(gestFeSE, oldModifiers, modifiers);
            // A virtualized host's own skipped element re-snapshots here at its own depth
            // (no-op for every other control or a decorator sharing it, and
            // allocation-free when nothing changed).
            RefreshContextCaptureOnSkip(control, newEl, effectiveTheme);
            RetargetKeyframeOwnersOnSkip(control, oldEl, newEl);
            // No validation refresh here, deliberately (issue #1262). A `.Validate()`
            // verdict is republished only by a component that re-rendered, and that
            // component's output is on the dirty ancestor path, which this arm declines
            // — so an element whose claim moved never reaches the skip. Instrumenting
            // this arm across the whole selftest corpus produced zero validated hits.
            // No _ambientRequestedTheme restore here: the field is written only on the
            // non-skip path inside the try below, never on this early-return arm (which
            // reads the LOCAL effectiveTheme at line ~109), so it cannot leak.
            // Finish a shared-target release before a forwarding handler continues after its skipped child.
            ReleaseDeferredFlyoutForeground(control);
            if (sharedLayer) ReportSkippedSharedLayer(newEl, modifiers, control);
            return null; // null = keep existing control as-is
        }

        return UpdateChanged(oldEl, newEl, control, requestRerender, mountMark, modifierParent, implicitSlot,
            mountedModifierTarget, oldModifiers, modifiers, sharesModifierTarget, prevAmbientTheme, effectiveTheme,
            sharedLayer, shallowEqual, motionWaits);
    }

    // The rest of Update, for an element the shallow skip declined. Out of line so the skip path, the reconciler's
    // hottest, runs in a small frame whose callees the JIT still inlines.
    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private UIElement? UpdateChanged(Element oldEl, Element newEl, UIElement control, Action requestRerender, int mountMark,
        Element? modifierParent, int implicitSlot, Element? mountedModifierTarget, ElementModifiers? oldModifiers,
        ElementModifiers? modifiers, bool sharesModifierTarget, ElementTheme prevAmbientTheme, ElementTheme effectiveTheme,
        bool sharedLayer, bool shallowEqual, bool motionWaits)
    {
        // An element reconciled against itself (a component that skipped its render descending
        // into its existing output toward a self-triggered descendant) was not built again.
        bool reusedElement = ReferenceEquals(oldEl, newEl);
        // Issue #1784: what the layers above this one on a shared target declare (old and new render).
        var layersAbove = sharedLayer ? SharedLayersDeclared() : default;
        // The foreground this layer writes, as LayeredModifiers will hand it to ApplyModifiers.
        var ownOldForeground = layersAbove.Old?.Foreground is null && layersAbove.New?.Foreground is null ? oldModifiers?.Foreground : null;
        var ownForeground = layersAbove.New?.Foreground is null ? modifiers?.Foreground : null;

        // Issue #522 — when the element drops some or all of its ThemeBindings,
        // clear the theme bindings we installed for them on the previous render.
        // Without this, e.g. the red Foreground from .Foreground(ThemeRef(
        // "SystemFillColorCriticalBrush")) on an AsyncValue Error arm bleeds
        // into the next Loading / Data arm on the recycled control. This runs
        // before the handler, so a setter or element property that writes a
        // brush in place of the dropped ThemeRef keeps it.
        //
        // Ownership is tracked on the control's ReactorState (the properties
        // and keys we bound); we deliberately avoid ConditionalWeakTable
        // per-FrameworkElement tracking (fragile under RCW churn) and we avoid
        // forcing a fresh Mount (would needlessly lose subtree state for
        // container elements like .Background(ThemeRef(...)) on a VStack).
        ThemeBindingApplier.ThemeBindingSnapshot themeSnapshot = default;
        if (oldEl.ThemeBindings is not null && control is FrameworkElement clearThFe)
        {
            ThemeBindingApplier.ClearDroppedThemeBindings(clearThFe, oldEl.ThemeBindings, newEl.ThemeBindings);
            // What the surviving bindings hold before this render's setters and element
            // properties run, so a binding one of them replaces can be handed over.
            if (newEl.ThemeBindings is not null)
                themeSnapshot = ThemeBindingApplier.SnapshotThemeBindings(clearThFe);
        }
        DebugUIElementsModified++;

        // Issue #345 — re-run the Grid Auto-track stack collapse check on update so dynamic,
        // state-driven placements that a static analyzer cannot see still warn: a `columns:`
        // collection computed to Auto, a state change that moves an HStack into an Auto track, or
        // an explicit size being dropped on an already-mounted stack. We are past the
        // structural-equality short-circuit above, so this only runs when something actually
        // changed; the emit-once dedup keyed on element identity prevents repeat spam.
        if (global::Microsoft.UI.Reactor.Diagnostics.LayoutFootgunDetector.AlwaysOnInDebug || ReactorFeatureFlags.WarnLayoutFootguns)
            global::Microsoft.UI.Reactor.Diagnostics.LayoutFootgunDetector.Inspect(newEl);

        // Push context values onto scope before processing children
        var ctxValues = newEl.ContextValues;
        int ctxCount = 0;
        if (ctxValues is { Count: > 0 })
        {
            _contextScope.Push(ctxValues);
            ctxCount = ctxValues.Count;
        }
        bool providerChanged = !Element.ContextValuesEqual(oldEl.ContextValues, ctxValues);
        if (providerChanged)
            EnterProviderChange();
        bool themeChanged = (oldModifiers?.RequestedTheme ?? ElementTheme.Default)
            != (modifiers?.RequestedTheme ?? ElementTheme.Default);
        if (themeChanged)
            EnterThemeChange();

        // Virtualized hosts realize rows outside this traversal; keep their provider
        // snapshot current (no-op for every other control, and for a decorator that
        // shares the host's control — the host element's own Update refreshes it).
        RefreshContextCapture(control, newEl, effectiveTheme);

        var prevReconcilingElement = _reconcilingElement;
        _reconcilingElement = newEl;
        var previousModifierUpdate = ModifierUpdate;
        // Pass a Flyout's retained tracker through every layer on the same native target.
        bool previouslyRetainedInteractionStates = _retainsFlyoutInteractionStates;
        bool outerRetainsInteractionStates = modifierParent is not null && previouslyRetainedInteractionStates;
        bool dropsInteractionStates = oldEl.InteractionStates is not null && newEl.InteractionStates is null;
        bool clearsInteractionStates = dropsInteractionStates && !outerRetainsInteractionStates;
        if (!ReferenceEquals(ModifierUpdate.Control, control))
            ModifierUpdate = (control, newEl, modifiers, clearsInteractionStates);
        else if (clearsInteractionStates)
            ModifierUpdate.ClearsInteractionStates = true;
        _retainsFlyoutInteractionStates = outerRetainsInteractionStates;
        var previousInteractionStates = _updatingInteractionStates;
        // The outermost configured layer is the one whose config remains on the shared tracker.
        _updatingInteractionStates = (modifierParent is null ? null : previousInteractionStates) ?? newEl.InteractionStates;
        var previousImplicitSlot = _implicitSlot;
        _implicitSlot = implicitSlot;
        var previousUpdateStagger = _updateStagger;
        // Each control's outermost layer scopes the deferred releases of its whole chain.
        var previousImplicitDeferred = _implicitDeferred;
        if (modifierParent is null) _implicitDeferred = false;
        // A keyed Memo or flyout decorator updates what it wraps one layer deeper on the same
        // control; anything else starts the elements it updates at depth 0 (see FlyoutLayer).
        int sharedLayerDepth = _sharedLayerDepth;
        _sharedLayerDepth = WrapsSharedLayer(newEl) ? sharedLayerDepth + 1 : 0;
        // The outermost layer on a control collects the motion of a target remounted under it.
        var outerPendingMotion = _pendingMotion;
        if (!motionWaits) _pendingMotion = null;

        UIElement? result;
        bool registeredType = false;
        // Issue #965 — whether the control was created for this element (see ApplyModifiers).
        bool ownsControl = false;
        bool v1Found = _v1Handlers.TryGet(newEl.GetType(), out var v1Entry);
        // Issue #1784: a control-owning handler doesn't update another element on its control, so unless it is a
        // layer itself it neither publishes layer state nor reads any. Everything else (components, keyed Memos,
        // decorators, registered types) may wrap a layer.
        bool hostsLayers = !v1Found || v1Entry.PreservesTargetTag || !v1Entry.OwnsControl(newEl);
        bool tracksLayers = sharedLayer || hostsLayers;
        // What this layer's built-in descriptor writes from its record.
        var descriptorWrites = DescriptorWrites.None;
        bool fontFamilyRemovalHandled = false;
        var savedStatesRefreshPending = _statesRefreshPending;
        var savedStatesEndingOn = _statesEndingOn;
        if (tracksLayers) EnterSharedLayer(newEl, layersAbove, oldModifiers, modifiers);
        try
        {
        // An inner layer on this control marks it; another control's update keeps its own.
        if (modifierParent is null) _statesRefreshPending = false;
        if (clearsInteractionStates) _statesEndingOn = control;
        if (clearsInteractionStates)
            InteractionStateApplier.ReleaseRemovedInteractionBrushes(control);
        // Whether a state's brush shows before a layer underneath writes over it: only then does a rewrite of this
        // layer's Background or BorderBrush put the state's brush back (KeepActiveBackground below).
        bool stateShowedBackground = hostsLayers && control is FrameworkElement stateFe
            && InteractionStateApplier.ShowsInteractionBackground(stateFe);
        bool stateShowedBorderBrush = hostsLayers && control is FrameworkElement stateBorderFe
            && InteractionStateApplier.ShowsInteractionBorderBrush(stateBorderFe);
        // Publish the effective theme for the subtree now that we're committed to the
        // non-skip path — INSIDE the try so the finally restores it on every exit
        // (including an exception in the recursion below). Children recursed inside
        // UpdateXxx (and any fresh subtree this Update mounts) resolve ThemeRef
        // ResourceOverrides against it.
        _ambientRequestedTheme = effectiveTheme;

        // Setters and nested targets run inside handlers, before ApplyModifiers.
        // Release outgoing implicit channels before any of them can write a value.
        // A key another feature still claims (layout keeps Offset) stays with that feature, and a
        // claim that takes a released key over returns once the outermost layer sharing this
        // control has written its values (FlushDeferred below).
        if (oldEl.AnimationConfig is { } previousAnimation)
        {
            var properties = previousAnimation.Properties & ~(newEl.AnimationConfig?.Properties ?? default);
            if (properties != default)
            {
                ClearPropertyAnimation(control, properties, implicitSlot);
                _implicitDeferred = true;
            }
        }
        // A departing layout channel goes before setters too, or a setter's Offset write would
        // still animate with it (the release after setters below then finds nothing). That covers
        // removing the layout animation and turning one of its channels off.
        bool offsetDeparts = oldEl.LayoutAnimation?.AnimateOffset == true && newEl.LayoutAnimation?.AnimateOffset != true;
        bool sizeDeparts = oldEl.LayoutAnimation?.AnimateSize == true && newEl.LayoutAnimation?.AnimateSize != true;
        if (offsetDeparts || sizeDeparts)
        {
            if (offsetDeparts) ImplicitAnimationSlots.Release(control, "Offset", ImplicitFeature.Layout, implicitSlot, deferRestore: true);
            if (sizeDeparts) ImplicitAnimationSlots.Release(control, "Size", ImplicitFeature.Layout, implicitSlot, deferRestore: true);
            _implicitDeferred = true;
        }

        var keyframes = newEl.KeyframeAnimations;
        bool targetCanAdvanceTrigger = keyframes is not null
            && (sharesModifierTarget || (IsFlyoutDecorator(newEl)
                && _v1Handlers.TryGet(newEl.GetType(), out var keyframeHandler) && keyframeHandler.PreservesTargetTag));
        // Release removed declarations before setters. A shared target can change a
        // retained name's trigger before the decorator reaches its own playback.
        if (oldEl.KeyframeAnimations is { } oldKeyframes && !ReferenceEquals(oldKeyframes, keyframes))
        {
            // Stop removed entries before the handler and modifiers run, so the cleanup cannot
            // cancel an animation a shared target or a changed modifier starts in this update
            // (#1641). It runs first because the release below forgets removed names. A
            // decorator sharing this control shares its (control, name) slots, so a name the
            // decorator still declares is retained.
            var retainedKeyframes = keyframes;
            if (modifierParent is not null)
                retainedKeyframes = WithSharedKeyframes(WithSharedKeyframes(retainedKeyframes,
                    modifierParent.KeyframeAnimations), ModifierUpdate.Root?.KeyframeAnimations);
            ClearKeyframeAnimations(control, oldKeyframes, ownedOnly: true, retained: retainedKeyframes);
            ReleaseRemovedKeyframeChannels(control, oldKeyframes, keyframes, targetCanAdvanceTrigger
                ? KeyframeReleaseStage.BeforeSharedTarget : KeyframeReleaseStage.BeforeHandler);
        }

        if (control is FrameworkElement departingModifiers)
            ClearRemovedTransformModifiers(departingModifiers, oldModifiers, modifiers);

        // Spec 066 §6.3: the transition policy (releases, new claims and the reduced-motion gate)
        // runs before setters and modifier writes, so a value changed in the same reconcile moves
        // as the new declaration says, and a removed transition doesn't animate it. A replaced
        // control gets the transitions again below, as on mount.
        bool transitionsApplied = true;
        // The children's transition keys keep a stagger's delays across renders, so a dropped
        // .Stagger() releases them before the children write this update's values.
        if (oldEl.StaggerConfig is not null && newEl.StaggerConfig is null)
            ClearStaggerDelays(control);
        // A kept .Stagger() gives each child its delay at its new position before the child writes.
        RefreshStaggerDelay(control);
        if (newEl.StaggerConfig is { } stagger && !ReferenceEquals(_updateStagger?.Panel, control))
            _updateStagger = new UpdateStaggerScope(control, stagger.Delay);
        if (oldEl.ImplicitTransitions is not null || newEl.ImplicitTransitions is not null)
        {
            try { ApplyImplicitTransitions(control, oldEl.ImplicitTransitions, newEl.ImplicitTransitions, implicitSlot); }
            catch (UnauthorizedAccessException)
            {
                // User code blocked this control's visual. A decorator may be about to replace it,
                // in which case the new control gets the transitions below; otherwise they apply
                // again after the update and the error surfaces there.
                transitionsApplied = false;
            }
        }

        // A keyed Memo's update can hand back a replaced control; keep the old control's layer order for it.
        bool memoWrappedDecorator = newEl is KeyedMemoElement
            && control.GetValue(ReactorAttached.StateProperty) is ReactorState { MemoWrapsDecorator: true };

        var foregroundUpdate = ForegroundModifier.UpdateAction.None;
        bool restoresOwnInteractionForeground = !outerRetainsInteractionStates && (oldEl.InteractionStates is not null
            // A layer that takes the states over from one below can withdraw the showing foreground too (issue #1821).
            || (newEl.InteractionStates is not null && InteractionStateApplier.HasInteractionTracker(control)));
        // Set when this layer told a deferred release it writes its foreground after setters. The
        // release then dropped the hover bookkeeping, and a nested update can remove the tracker
        // before this layer's modifiers run, which would turn the instance compare into a value
        // compare and skip the promised write.
        bool promisedForegroundWrite = false;

        bool WritesCommonForegroundAfterSetters() => foregroundUpdate == ForegroundModifier.UpdateAction.None
            && !ForegroundModifier.Unchanged(control, ownOldForeground, ownForeground);

        void ReleaseDeferredTargetForeground() => ReleaseDeferredFlyoutForeground(control, WritesCommonForegroundAfterSetters(),
            restoresExplicitForeground: foregroundUpdate == ForegroundModifier.UpdateAction.RemovalRestorePrepared);

        // A showing state whose foreground the final config withdraws puts the normal brush back before the
        // handler's setters run, as a removed state's does, so a setter's brush stands (issue #1821). When this
        // layer writes its foreground after setters, the release only drops the hover bookkeeping, so that write
        // is promised, as a flyout's deferred release does: a nested update can remove the tracker first.
        void ReleaseWithdrawnForeground()
        {
            if (clearsInteractionStates || _updatingInteractionStates is not { } finalStates || !InteractionStateApplier.AnyTrackers)
                return;
            bool writesAfterSetters = WritesCommonForegroundAfterSetters();
            if (InteractionStateApplier.ReleaseRemovedInteractionForeground(control, finalStates, writesAfterSetters) && writesAfterSetters)
                promisedForegroundWrite = true;
        }

        // A same-key Memo that leaves its target alone runs no handler, so it releases here, before its own
        // modifiers and update callbacks run.
        UIElement? SkipUnchangedKeyedMemo()
        {
            ReleaseWithdrawnForeground();
            return null;
        }

        // Issue #1920: tracks whether the handler pushes context values through UpdateContext.
        UIElement? UpdateV1Tracked(IV1HandlerEntry entry)
        {
            var dispatch = BeginHandlerDispatch(control);
            UIElement? updated = null;
            try { return updated = UpdateWithV1Handler(entry); }
            finally { EndHandlerDispatch(dispatch, updated ?? control); }
        }

        UIElement UpdateFlyoutWithDeferredForegroundRelease(IV1HandlerEntry entry)
        {
            var previousRelease = _pendingFlyoutForegroundRelease;
            promisedForegroundWrite = WritesCommonForegroundAfterSetters();
            _pendingFlyoutForegroundRelease = (control, _updatingInteractionStates, promisedForegroundWrite);
            try
            {
                var updated = entry.Update(oldEl, newEl, control, requestRerender, this);
                // A decorator whose child is a separate control, or that left its child alone, never handed the release
                // to a target. Finish it before this layer's setters and update callbacks run. A replaced control is
                // already gone, so it is left alone.
                if (ReferenceEquals(updated, control)) ReleaseDeferredFlyoutForeground(control);
                return updated;
            }
            finally { _pendingFlyoutForegroundRelease = previousRelease; }
        }

        // V1 Update returns the UIElement to install in the parent's
        // slot. Standard handlers always return `control` unchanged
        // (§13 Q12 — no substitution on the public author surface);
        // decorator-style handlers (§14 Phase 3 completion) may return
        // a different instance (target-wrapping decorators whose
        // Target changed type). When the returned instance equals
        // `control`, return null so callers preserve identity.
        UIElement? UpdateWithV1Handler(IV1HandlerEntry entry)
        {
            bool sharedFlyout = entry.PreservesTargetTag;
            if (sharedFlyout && oldEl.InteractionStates is not null && newEl.InteractionStates is not null)
                _retainsFlyoutInteractionStates = true;
            var oldForeground = ownOldForeground;
            var foreground = ownForeground;
            bool preserveInteractionBrushes = outerRetainsInteractionStates && newEl.InteractionStates is null;
            // A record write while the states stay (retained by a flyout, or this element's own) is the
            // new normal brush a state's exit restores.
            bool refreshesRestoreValues = preserveInteractionBrushes || newEl.InteractionStates is not null;
            // Border's and Canvas's descriptors pair the record brush with the modifier (issues #1780,
            // #1781).
            if (refreshesRestoreValues && control is WinUI.Border border
                && oldEl is BorderElement oldBorder && newEl is BorderElement newBorder
                && entry is V1Protocol.V1HandlerAdapter<BorderElement, WinUI.Border> borderAdapter
                && borderAdapter.IsBackedByDescriptor(BorderElement.Descriptor))
            {
                // Border's descriptor writes its record/modifier fallback before setters. A layer above that
                // declares the brush owns it, so its restore value stays the layer above's (issue #1784).
                if (layersAbove.New?.Background is null && (!Equals(oldBorder.Background, newBorder.Background)
                    || !Equals(oldBorder.Modifiers?.Background, newBorder.Modifiers?.Background)))
                    InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(border,
                        (object?)newBorder.Modifiers?.Background ?? newBorder.Background ?? DependencyProperty.UnsetValue);
                // BorderBrush pairs the same way (issue #1781).
                if (layersAbove.New?.BorderBrush is null && (!Equals(oldBorder.BorderBrush, newBorder.BorderBrush)
                    || !Equals(oldBorder.Modifiers?.BorderBrush, newBorder.Modifiers?.BorderBrush)))
                    InteractionStateApplier.UpdateInteractionBorderBrushRestoreValue(border,
                        newBorder.Modifiers?.BorderBrush ?? newBorder.BorderBrush);
            }
            else if (refreshesRestoreValues && control is WinUI.Canvas canvas
                && oldEl is CanvasElement oldCanvas && newEl is CanvasElement newCanvas
                && entry is V1Protocol.V1HandlerAdapter<CanvasElement, WinUI.Canvas> canvasAdapter
                && canvasAdapter.IsBackedByDescriptor(CanvasElement.Descriptor)
                && layersAbove.New?.Background is null
                && (!Equals(oldCanvas.Background, newCanvas.Background)
                    || !Equals(oldCanvas.Modifiers?.Background, newCanvas.Modifiers?.Background)))
                InteractionStateApplier.UpdateInteractionBackgroundRestoreValue(canvas,
                    (object?)newCanvas.Modifiers?.Background ?? newCanvas.Background ?? DependencyProperty.UnsetValue);
            if (sharedLayer)
            {
                descriptorWrites = DescriptorWritesOf(entry, oldEl, newEl);
                if (layersAbove.Old is { } aboveOld && !ReferenceEquals(aboveOld, layersAbove.New))
                    descriptorWrites |= RestoreRecordsDroppedAbove(entry, control, newEl, aboveOld, layersAbove.New,
                        foregroundStatesEnding: clearsInteractionStates || ReferenceEquals(_statesEndingOn, control)
                            || (ReferenceEquals(_pendingFlyoutForegroundRelease.Control, control)
                                && InteractionStateApplier.StateForegroundEnds(control, _pendingFlyoutForegroundRelease.Config)));
            }
            // TextBlock's descriptor writes its record FontFamily when the modifier goes away; the
            // removal is handled there, so the modifier's arm must not clear it (setters still win).
            if (oldModifiers?.FontFamily is not null && modifiers?.FontFamily is null && layersAbove.New?.FontFamily is null
                && newEl is TextBlockElement { FontFamily: not null } && IsBuiltIn(entry, TextBlockElement.Descriptor))
                fontFamilyRemovalHandled = true;
            // Issue #1784: a layer above dropped Background. The Border's descriptor writes its fallback (its
            // modifier, else its record) only when that changes, so it goes back on here, before setters run, or
            // becomes the brush a showing state's exit restores.
            if (layersAbove.Old?.Background is not null && layersAbove.New?.Background is null
                && control is WinUI.Border droppedBorder && newEl is BorderElement { Background: { } record } droppedRecordBorder
                && entry is V1Protocol.V1HandlerAdapter<BorderElement, WinUI.Border> droppedAdapter
                && droppedAdapter.IsBackedByDescriptor(BorderElement.Descriptor))
                InteractionStateApplier.WriteNormalBackground(droppedBorder, droppedRecordBorder.Modifiers?.Background ?? record);
            if (oldForeground is not null || foreground is not null || refreshesRestoreValues)
                foregroundUpdate = ForegroundModifier.PrepareUpdate(entry, control, oldEl, newEl, oldForeground, foreground,
                    refreshesRestoreValues);
            bool hasDeferredRelease = ReferenceEquals(_pendingFlyoutForegroundRelease.Control, control);
            // Another forwarding decorator that keeps the states defers the release to its target the same way, so
            // the target releases before its setters, or in its skip, before the decorator's own code continues.
            bool defersRelease = sharedFlyout || (newEl.InteractionStates is not null && !entry.OwnsControl(newEl));
            UIElement v1Result;
            if (defersRelease && restoresOwnInteractionForeground && !hasDeferredRelease)
                v1Result = UpdateFlyoutWithDeferredForegroundRelease(entry);
            else
            {
                // A shared target prepares its normal brush before releasing the override and running setters.
                if (hasDeferredRelease)
                {
                    if (!entry.PreservesTargetTag && entry.OwnsControl(newEl))
                        ReleaseDeferredTargetForeground();
                    else if (WritesCommonForegroundAfterSetters())
                        _pendingFlyoutForegroundRelease.WritesForegroundAfterSetters = promisedForegroundWrite = true;
                }
                else if (clearsInteractionStates
                    && (foregroundUpdate == ForegroundModifier.UpdateAction.RemovalRestorePrepared
                        || (modifierParent is null && foreground is not null
                            && ForegroundModifier.Unchanged(control, oldForeground, foreground) && entry.OwnsControl(newEl))))
                    InteractionStateApplier.ReleaseRemovedInteractionForeground(control, config: null);
                else if (!entry.PreservesTargetTag && entry.OwnsControl(newEl))
                    ReleaseWithdrawnForeground();
                v1Result = entry.Update(oldEl, newEl, control, requestRerender, this);
            }
            ownsControl = entry.OwnsControl(newEl);
            return ReferenceEquals(v1Result, control) ? null : v1Result;
        }

        // A handler's own opacity write (a descriptor such as Button's IsDisabledFocusable dimming)
        // replaces a pending opacity restart as a modifier's does (#1669). Free when none is pending.
        var opacityProbe = new OpacityRestartProbe(control);

        // Spec 048 §8 — four-arm dispatch precedence (matches Mount):
        //   (1) per-host `_v1Handlers`, (2) per-host `_typeRegistry`,
        //   (3) global `ControlRegistry`, (4) composition-primitive switch.
        if (v1Found)
        {
            result = UpdateV1Tracked(v1Entry);
        }
        // Registered types checked first
        else if (_typeRegistry.TryGetValue(newEl.GetType(), out var reg))
        {
            ReleaseDeferredTargetForeground();
            ReleaseWithdrawnForeground();
            result = reg.Update(oldEl, newEl, control, requestRerender, this);
            registeredType = true;
        }
        else if (TryResolveFromControlRegistry(newEl.GetType(), out v1Entry))
        {
            result = UpdateV1Tracked(v1Entry);
        }
        else
        {
        ReleaseDeferredTargetForeground();
        result = (oldEl, newEl, control) switch
        {
            (ErrorBoundaryElement oldEb, ErrorBoundaryElement newEb, Border)
                => UpdateErrorBoundary(oldEb, newEb, control, requestRerender),
            (ComponentElement, ComponentElement, _)
                => UpdateComponent(oldEl, newEl, control, requestRerender),
            (FuncElement, FuncElement, _)
                => UpdateComponent(oldEl, newEl, control, requestRerender),
            (MemoElement, MemoElement, _)
                => UpdateComponent(oldEl, newEl, control, requestRerender),
            // Issue #327 (Option A) — a KeyedMemoElement reconciled directly (used OUTSIDE a
            // virtualized ElementFactory, which resolves it to its inner element in BuildOrCache
            // before mounting). CanUpdate only routes here when the MemoKey is UNCHANGED, so by
            // the purity contract the factory output is identical to what is already mounted —
            // skip the inner diff entirely (return null = keep the existing control). A CHANGED
            // key returns false from CanUpdate and takes the standard replace path (unmount old +
            // mount the new factory output), so the OLD factory is never re-invoked at update
            // time to reconstruct the old tree (which would diff against the wrong "old" if the
            // factory reads mutable state by reference). Wrapper modifiers are still applied by
            // the post-dispatch ApplyModifiers below.
            // The exceptions are a component inside the subtree that updated its own state or reads
            // a context that changed, and a resource-refresh pass (Theme.NotifyResourcesChanged), which must reach every
            // Theme.Ref value inside: returning null would leave them stale, so the pass walks the
            // subtree instead.
            (KeyedMemoElement, KeyedMemoElement memo, _) when _resourceRefreshActive || IsOnDirtyAncestorPath(control)
                || ShouldDeclineSkip(control)
                => UpdateKeyedMemoTowardDirtyDescendant(memo, control, requestRerender),
            // Issue #1784: a Memo (or a layer above it) dropping a property hands it to the element the
            // Memo wraps, so that element is reconciled (and declines its skip) to write what it declares.
            (KeyedMemoElement oldMemo, KeyedMemoElement memo, _) when SharedLayersDeclared() is var declared
                && declared.Old?.DeclaresPropertiesNotIn(declared.New) == true
                => UpdateKeyedMemoForDroppedModifiers(oldMemo, memo, control, requestRerender),
            (KeyedMemoElement, KeyedMemoElement, _) => SkipUnchangedKeyedMemo(),
            _ => Mount(newEl, requestRerender),
        };
        // Composition primitives own their Border wrapper; a keyed memo is transparent.
        ownsControl = newEl is ErrorBoundaryElement or ComponentElement or FuncElement or MemoElement;
        }
        _sharedLayerDepth = sharedLayerDepth;
        if (result is null) opacityProbe.Complete();

        // A transparent layer (a keyed Memo, a flyout wrapping its target) shares its inner
        // element's control. When the inner update hands back a different control (a target whose
        // type changed, a handler that always remounts), that control is new to this layer too, so
        // its own modifiers apply with mount semantics (all written, OnMount runs) rather than as an
        // old->new diff. Nested layers each see the same different control and do the same.
        if (result is not null && !ReferenceEquals(result, control)
            && newEl is KeyedMemoElement or FlyoutElement or MenuFlyoutElement or CommandBarFlyoutElement)
            oldModifiers = null;

        // Apply inline modifiers after update. When old modifiers existed but new
        // modifiers are null, pass an empty instance so ApplyModifiers can clear
        // stale values (same principle as the flex attached-property fix).
        var target = result ?? control;
        // Mount recorded a keyed Memo's exit on the control it shares (#1663); keep it current when
        // the Memo declares, retimes or drops one under an unchanged key.
        if (newEl is KeyedMemoElement)
        {
            bool newExit = newEl.ElementTransition?.GetExitTransition() is not null;
            bool oldExit = oldEl.ElementTransition?.GetExitTransition() is not null;
            if (newExit || oldExit)
            {
                var memoState = GetOrCreateReactorState(target);
                memoState.MemoTransition = newExit ? newEl.ElementTransition : null;
                // The layer order holds while the Memo keeps its exit (a resource refresh passes the
                // same Memo as old and new), and a replaced control, whose state starts fresh, takes
                // the order the old control had. A new exit sits over a flyout on the control only
                // when no outer layer is updating the control.
                if (!newExit) memoState.MemoWrapsDecorator = false;
                else if (!oldExit)
                    memoState.MemoWrapsDecorator = modifierParent is null && memoState.DecoratorElement is not null;
                else if (result is not null)
                    memoState.MemoWrapsDecorator = memoWrappedDecorator;
            }
        }
        // A nested update can replace the control or introduce its first
        // restorable inner declaration. Publish the edge before outer restoration.
        if (modifierParent is not null && (result is not null || mountedModifierTarget is null))
            RecordModifierTarget(target, modifierParent, newEl);
        if (result is not null) ModifierUpdate.Control = target;
        // Re-publish only when the value can change: a replaced control (its mount already
        // published, but a handler may have swapped it without Mount) or a new call site /
        // key / kind. An in-place update of an unchanged element keeps its published value.
        if (global::Microsoft.UI.Reactor.Hosting.ReactorFeatures.DevtoolsSupported && Diagnostics.ReactorSourcePublisher.IsEnabled
            && (result is not null || Diagnostics.ReactorSourcePublisher.IdentityChanged(oldEl, newEl))
            // A RegisterType callback that forwards to a child: the control describes the child
            // (compared with the element whose value it would carry: the new one for a
            // replacement, the old one for an in-place update).
            && !(registeredType && ForwardsAnotherElement(target, result is not null ? newEl : oldEl)))
            PublishSource(target, newEl);

        // Record the control for highlight overlay only when the element's own
        // WinUI properties were actually updated (not just children recursed).
        // Containers whose only change is children references are excluded — the
        // individual children will be captured if they change.
        if (result is null && ReactorFeatureFlags.HighlightReconcileChanges
            && _highlightModified is not null
            && (!Element.OwnPropsEqual(oldEl, newEl) || !Element.ModifiersEqual(oldModifiers, modifiers)))
            _highlightModified.Add(control);
        // The same rule feeds the perf ComponentRender spans' `changes` (a replacement was
        // counted by its Mount, and the control it replaces by its unmount).
        if (result is null && Diagnostics.ReactorPerfTrace.ComponentEnabled
            && PerfUpdateChanged(oldEl, newEl, oldModifiers, modifiers, shallowEqual))
            Diagnostics.ComponentPerfTally.AddChanges(1);
        if (target is WinUI.TitleBar preModCtl)
        {
            // Setters have already run (inside the descriptor handler) but modifiers have
            // not, so a divergence observed here is a setter's by construction.
            global::Microsoft.UI.Reactor.Core.V1Protocol.TitleBarIconDefault
                .ObserveAfterSetters(preModCtl);
        }

        // Hand over the theme bindings this render's setters or element properties wrote over.
        // Checked before ApplyModifiers, which can change this control's RequestedTheme and so
        // re-resolve a binding without anyone having taken it over.
        if (themeSnapshot.HasValues && ReferenceEquals(target, control) && target is FrameworkElement handOverFe)
            ThemeBindingApplier.ReleaseReplacedThemeBindings(handOverFe, themeSnapshot);

        // Set by the built-in Border and Canvas descriptors when they already released or replaced a
        // removed Background or BorderBrush modifier before native setters ran; clearing here would
        // discard both.
        var removalHandled = ModifierRemovalHandled.None;
        if (_modifierRemovalHandled.Count > 0 && _modifierRemovalHandled.Remove(control, out var handled) && ReferenceEquals(target, control))
            removalHandled = handled;
        var (applyOld, applyNew, releaseFamilies, rewritten) = tracksLayers
            ? LayeredModifiers(oldModifiers, modifiers, layersAbove)
            : (oldModifiers, modifiers, ModifierFamilies.None, DescriptorWrites.None);
        if (fontFamilyRemovalHandled && ReferenceEquals(target, control) && applyOld?.FontFamily is not null)
            applyOld = applyOld with { FontFamily = null };
        if (releaseFamilies != ModifierFamilies.None && target is FrameworkElement releaseFe)
            ReleaseModifierFamilies(releaseFe, releaseFamilies);
        if ((applyNew is not null || applyOld is not null) && target is FrameworkElement fe)
            ApplyModifiers(fe, applyOld, applyNew ?? new ElementModifiers(), requestRerender,
                keepRemovedBackground: (removalHandled & ModifierRemovalHandled.Background) != 0,
                keepRemovedBorderBrush: (removalHandled & ModifierRemovalHandled.BorderBrush) != 0,
                ownsControl: ownsControl && result is null,
                foregroundUpdate: !ReferenceEquals(target, control) ? ForegroundModifier.UpdateAction.NewTarget
                    : promisedForegroundWrite ? ForegroundModifier.UpdateAction.Reapply : foregroundUpdate,
                preserveInteractionBrushes: result is null && outerRetainsInteractionStates && newEl.InteractionStates is null);
        // Only while the states survive this update (else they are being cleared and the normal brush stays),
        // whichever layer on the control owns them (issue #1814), and only when this layer still declares the
        // brush (else the restore value underneath stands) and didn't change it: a changed brush displaces the
        // state's, as it does without a layer below. Compared by value, as the apply arms compare it (spec 067 Q5).
        if (rewritten != DescriptorWrites.None && !clearsInteractionStates && target is FrameworkElement keepFe)
        {
            if ((rewritten & DescriptorWrites.Background) != 0 && stateShowedBackground
                && applyNew?.Background is { } rewrittenBackground
                && BrushHelper.BrushesEqual(oldModifiers?.Background, modifiers?.Background))
                InteractionStateApplier.KeepActiveBackground(keepFe, rewrittenBackground);
            if ((rewritten & DescriptorWrites.BorderBrush) != 0 && stateShowedBorderBrush
                && applyNew?.BorderBrush is { } rewrittenBorderBrush
                && BrushHelper.BrushesEqual(oldModifiers?.BorderBrush, modifiers?.BorderBrush))
                InteractionStateApplier.KeepActiveBorderBrush(keepFe, rewrittenBorderBrush);
        }
        if (target is FrameworkElement dragFe)
            ApplyDragAttached(dragFe, newEl.GetAttached<DragAttached>());
        // Issue #1262 — re-bind (or withdraw) the attached verdict. The old element is
        // consulted too: dropping `.Validate()` from a control that stays mounted has to
        // retract just as surely as the control going away. Both sides are tested for the
        // validation attachment specifically rather than for any attached metadata, so a
        // Grid/Canvas/Flex-positioned element does not pay an attached-state DP read on
        // every update for a verdict it never had.
        var newValidation = newEl.GetAttached<ValidationAttached>();
        // A reused element did not run .Validate() again. Its existing binding still
        // owns the verdict; asking for a fresh claim would withdraw it instead.
        if ((newValidation is not null || oldEl.GetAttached<ValidationAttached>() is not null)
            && target is FrameworkElement valFe
            && !(reusedElement && ReferenceEquals(control, target)))
            V1Protocol.CompositeLifecycle.TrackElementValidation(valFe, newValidation);

        // Re-apply the TitleBar's caption-derived height after modifiers so
        // removing an explicit .Height(...) from a still-tall TitleBar falls
        // back to the implied tall height rather than to auto. (issue #917)
        // Height sync is element-specific; the icon observation is not — see the matching
        // note in Reconciler.Mount.cs.
        if (target is WinUI.TitleBar tbCtl)
        {
            if (newEl is TitleBarElement tbEl)
                TitleBarElement.SyncControlHeightAfterModifiers(tbCtl, tbEl, TitleBarElement.WindowFor(this, tbCtl));

            // Anything that changed since the pre-modifier observation came from a
            // modifier; whether it recurs depends on the phase.
            global::Microsoft.UI.Reactor.Core.V1Protocol.TitleBarIconDefault
                .ObserveAfterModifiers(tbCtl, isMount: false);
        }

        // Re-apply the caption-derived default after modifiers have run so a
        // label change ("+ 1" → "+ 2") updates UIA Name when the author never
        // set an explicit name. No-ops when the author did.
        if (target is FrameworkElement captionFe && modifiers?.AutomationName is null)
            UpdateDefaultAutomationName(
                captionFe,
                AccessibilityApplier.ResolveCaptionForElement(oldEl),
                AccessibilityApplier.ResolveCaptionForElement(newEl));

        // Apply theme-resource bindings (ThemeRef → live {ThemeResource}-equivalent binding).
        // After modifiers and setters, which it must not override (see ApplyThemeBindings).
        if (newEl.ThemeBindings is not null && target is FrameworkElement thFe)
            ThemeBindingApplier.ApplyThemeBindings(thFe, newEl.ThemeBindings, modifiers, _resourceRefreshActive);

        // Apply per-control resource overrides (lightweight styling)
        if ((newEl.ResourceOverrides is not null || oldEl.ResourceOverrides is not null) && target is FrameworkElement resFe)
            ApplyResourceOverrides(resFe, oldEl.ResourceOverrides, newEl.ResourceOverrides, effectiveTheme);

        // Theme transitions apply after the update. Implicit transitions already ran before the
        // setters (spec 066 §6.3). A replaced control is new to this layer: its inner layers just
        // mounted it, so this layer claims as Mount does, at slot 0 above their claims (§6.1).
        bool replacedControl = result is not null && !ReferenceEquals(result, control);
        if (!motionWaits) StartPendingMotion();
        else if (replacedControl)
        {
            // The layers above write their modifiers on the new control first, as on mount.
            (_pendingMotion ??= []).Add(new(target, newEl, mountMark, 0, default, Replaced: true));
            return result;
        }
        // A layer on a replaced control numbers its claims as a Mount layer does, under a frame
        // newer than every outer layer's mark, so the layers above shift them in turn.
        int replacedFrame = 0;
        if (replacedControl)
        {
            implicitSlot = 0;
            replacedFrame = ++_mountFrames;
            ShiftForwardedClaims(target, mountMark, layer: newEl, self: newEl, stampFrame: replacedFrame);
            if (newEl.ImplicitTransitions is not null)
                ApplyImplicitTransitions(target, null, newEl.ImplicitTransitions, implicitSlot);
        }
        else if (!transitionsApplied)
        {
            ApplyImplicitTransitions(target, oldEl.ImplicitTransitions, newEl.ImplicitTransitions, implicitSlot);
        }
        if (newEl.ThemeTransitions is not null)
            ApplyThemeTransitions(target, newEl.ThemeTransitions);

        // Apply or clear Composition-layer layout animation
        if (newEl.LayoutAnimation is not null)
            ApplyLayoutAnimation(target, newEl.LayoutAnimation, implicitSlot);
        else if (oldEl.LayoutAnimation is not null && !replacedControl)
            ClearLayoutAnimation(target, implicitSlot);

        // Apply compositor property animation (.Animate() modifier)
        if (newEl.AnimationConfig is not null)
            ApplyPropertyAnimation(target, newEl.AnimationConfig, implicitSlot);
        if (replacedControl && (newEl.ImplicitTransitions is not null || newEl.LayoutAnimation is not null
            || newEl.AnimationConfig is not null))
            StampImplicitClaims(target, replacedFrame, newEl);
        if (modifierParent is null && _implicitDeferred && !replacedControl)
            ImplicitAnimationSlots.FlushDeferred(target);

        // Apply or clear interaction states (.InteractionStates() modifier)
        if (newEl.InteractionStates is not null)
            InteractionStateApplier.ApplyInteractionStates(target, newEl.InteractionStates);
        else if (clearsInteractionStates)
            InteractionStateApplier.ClearInteractionStatesForUpdate(target,
                restoreUnchangedForeground: modifierParent is not null
                    && BrushHelper.BrushesEqual(oldModifiers?.Foreground, modifiers?.Foreground)
                    // The RichTextBlock descriptor writes its typed foreground whenever the instance changes.
                    && Equals((oldEl as RichTextBlockElement)?.Foreground, (newEl as RichTextBlockElement)?.Foreground));
        else if (outerRetainsInteractionStates && !replacedControl)
            InteractionStateApplier.PreserveUpdatedBorderBrush(target);
        // Layers on one control share its tracker, so a showing state's brushes are refreshed once,
        // by the outermost layer, against the final config.
        if (newEl.InteractionStates is not null || _statesRefreshPending)
        {
            if (modifierParent is not null) _statesRefreshPending = true;
            else
            {
                _statesRefreshPending = false;
                InteractionStateApplier.RefreshShowingStateBrushes(target);
            }
        }

        // Apply keyframe animations (.Keyframes() modifier)
        if (keyframes is not null)
        {
            if (targetCanAdvanceTrigger && result is null)
                ReleaseRemovedKeyframeChannels(target, keyframes, keyframes, KeyframeReleaseStage.BeforePlayback);
            ApplyKeyframeAnimations(target, keyframes, this);
        }
        // Apply or clear scroll-linked expression animations (.ScrollLinked() modifier)
        if (newEl.ScrollAnimation is not null)
            ApplyScrollAnimation(target, newEl.ScrollAnimation);
        else if (oldEl.ScrollAnimation is not null)
            ClearScrollAnimation(target, oldEl.ScrollAnimation);

        // Apply stagger delays to children (.Stagger() modifier)
        if (newEl.StaggerConfig is not null)
            ApplyStaggerDelays(target, newEl.StaggerConfig);

        }
        finally
        {
            ModifierUpdate = previousModifierUpdate;
            if (tracksLayers) ExitSharedLayer(sharedLayer, oldEl, newEl, oldModifiers, modifiers, descriptorWrites);
            _retainsFlyoutInteractionStates = previouslyRetainedInteractionStates;
            if (modifierParent is null) _statesRefreshPending = savedStatesRefreshPending;
            _statesEndingOn = savedStatesEndingOn;
            _updatingInteractionStates = previousInteractionStates;
            _implicitSlot = previousImplicitSlot;
            _updateStagger = previousUpdateStagger;
            if (modifierParent is null)
            {
                // An update that threw after a deferred release still restores the keys it held
                // back, or a later claim on them would wait for a flush that never comes.
                if (_implicitDeferred)
                {
                    try { ImplicitAnimationSlots.FlushDeferred(control); }
                    catch { /* Don't mask the exception that ended the update. */ }
                }
                _implicitDeferred = previousImplicitDeferred;
            }
            _reconcilingElement = prevReconcilingElement;
            _sharedLayerDepth = sharedLayerDepth;
            if (!motionWaits) _pendingMotion = outerPendingMotion;
            if (themeChanged)
                ExitThemeChange();
            if (providerChanged)
                ExitProviderChange();
            if (ctxCount > 0)
                _contextScope.Pop(ctxCount);
            _ambientRequestedTheme = prevAmbientTheme;
            // A throw between the descriptor's mark and its consumption above must not leave
            // the set holding this control.
            if (_modifierRemovalHandled.Count > 0)
                _modifierRemovalHandled.Remove(control);
        }

        return result;
    }

    private Microsoft.UI.Xaml.Documents.Inline MountInline(RichTextInline inline, Action requestRerender)
    {
        switch (inline)
        {
            case RichTextRun run:
                var r = new WinDocs.Run { Text = run.Text };
                ApplyRunProperties(r, run);
                return r;
            case RichTextHyperlink link:
                var hl = new WinDocs.Hyperlink();
                if (link.OnClick is not null)
                {
                    // Issue #479 click mode: fire delegate, suppress platform
                    // navigation by leaving NavigateUri unset.
                    s_hyperlinkClickActions.AddOrUpdate(hl, link.OnClick);
                    hl.Click += OnHyperlinkClick;
                }
                else
                {
                    var l = link.NavigateUri ?? new Uri("about:blank");
                    if (l.ToString().Length < 1) l = new Uri("about:blank");
                    try { hl.NavigateUri = l; } catch { hl.NavigateUri = new Uri("about:blank"); }
                }
                ApplyInlineTextProperties(hl, link);
                ApplyHyperlinkProperties(hl, link);
                var linkRun = new WinDocs.Run { Text = link.Text ?? "" };
                ApplyInlineTextProperties(linkRun, link);
                hl.Inlines.Add(linkRun);
                return hl;
            case RichTextLineBreak:
                var lb = new WinDocs.LineBreak();
                ApplyInlineTextProperties(lb, inline);
                return lb;
            case RichTextInlineUIContainer iuc:
                var container = MountInlineUIContainer(iuc, requestRerender);
                ApplyInlineTextProperties(container, iuc);
                return container;
            default:
                return new WinDocs.Run { Text = "" };
        }
    }

    /// <summary>
    /// Issue #480 — mount a <see cref="RichTextInlineUIContainer"/> as a real
    /// WinUI <see cref="Microsoft.UI.Xaml.Documents.InlineUIContainer"/>.
    /// Route A: <c>Child</c> is mounted through the reconciler so descendant
    /// hooks (UseState/UseEffect) and event wiring run normally. Route B:
    /// <c>Factory</c> produces a raw native <see cref="FrameworkElement"/>
    /// scoped to this rebuild. The mounted <c>UIElement</c> reference is
    /// stashed on the container so the surrounding RichTextBlock's unmount /
    /// rebuild paths can walk and tear it down before <c>Blocks.Clear()</c>.
    /// </summary>
    private WinDocs.InlineUIContainer MountInlineUIContainer(
        RichTextInlineUIContainer iuc, Action requestRerender)
    {
        var container = new WinDocs.InlineUIContainer();
        UIElement? mounted = null;
        if (iuc.Child is not null)
        {
            mounted = Mount(iuc.Child, requestRerender);
        }
        else if (iuc.Factory is not null)
        {
            try { mounted = iuc.Factory(); }
            catch { mounted = null; }
        }
        if (mounted is not null)
        {
            container.Child = mounted;
            // Mark the mounted control so RichTextBlock teardown knows whether
            // to dispatch the reactor unmount path (Route A) or just drop the
            // reference (Route B = factory). RichTextBlock has no Reactor
            // element of its own per inline UI, so we encode the route here.
            if (iuc.Child is not null && mounted is FrameworkElement childFe)
                childFe.SetValue(s_inlineUIRouteAProperty, true);
        }
        return container;
    }

    // Attached DP used by RichTextBlock teardown / rebuild to distinguish
    // Reactor-mounted inline UI children (Route A — needs UnmountChild) from
    // raw native factory results (Route B — just drop the reference; GC
    // reclaims). Booleans on a DP avoid an extra CWT just for this.
    private static readonly DependencyProperty s_inlineUIRouteAProperty =
        DependencyProperty.RegisterAttached(
            "ReactorInlineUIRouteA",
            typeof(bool),
            typeof(Reconciler),
            new PropertyMetadata(false));

    /// <summary>
    /// Walks an existing <see cref="WinUI.RichTextBlock"/>'s blocks and
    /// unmounts any Reactor-managed (Route A) inline UI children before the
    /// caller clears <c>Blocks</c>. No-op for blocks that contain only
    /// regular runs / hyperlinks / line breaks, or for Route B (native
    /// factory) inline UI children.
    /// </summary>
    internal void UnmountInlineUIChildren(WinUI.RichTextBlock rtb)
    {
        foreach (var block in rtb.Blocks)
        {
            if (block is Microsoft.UI.Xaml.Documents.Paragraph para)
                UnmountInlineUIChildrenInInlines(para.Inlines);
        }
    }

    /// <summary>
    /// Visits the Reactor-managed (Route A) inline UI children of a
    /// <see cref="WinUI.RichTextBlock"/>: the same set <see cref="UnmountInlineUIChildren"/>
    /// tears down, which a logical walk must reach before the document is realized.
    /// </summary>
    internal static void VisitInlineUIChildren(WinUI.RichTextBlock rtb, Action<UIElement> visit)
    {
        foreach (var para in global::System.Linq.Enumerable.OfType<Microsoft.UI.Xaml.Documents.Paragraph>(rtb.Blocks))
            VisitInlineUIChildrenInInlines(para.Inlines, visit);
    }

    private static void VisitInlineUIChildrenInInlines(
        Microsoft.UI.Xaml.Documents.InlineCollection inlines, Action<UIElement> visit)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case WinDocs.InlineUIContainer { Child: FrameworkElement childFe } when (bool)childFe.GetValue(s_inlineUIRouteAProperty):
                    visit(childFe);
                    break;
                case WinDocs.Span span:
                    VisitInlineUIChildrenInInlines(span.Inlines, visit);
                    break;
            }
        }
    }

    private void UnmountInlineUIChildrenInInlines(
        Microsoft.UI.Xaml.Documents.InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case WinDocs.InlineUIContainer iuc:
                    if (iuc.Child is FrameworkElement childFe
                        && (bool)childFe.GetValue(s_inlineUIRouteAProperty))
                    {
                        UnmountChild(iuc.Child);
                    }
                    iuc.Child = null;
                    break;
                case WinDocs.Span span:
                    UnmountInlineUIChildrenInInlines(span.Inlines);
                    break;
            }
        }
    }

    private WinDocs.Paragraph MountParagraph(RichTextParagraph para, Action requestRerender)
    {
        var p = new WinDocs.Paragraph();
        ApplyParagraphProperties(p, para);
        foreach (var inline in para.Inlines)
            p.Inlines.Add(MountInline(inline, requestRerender));
        return p;
    }

    // Spec 047 §14 Phase 3-final Batch B — widened to internal so the
    // legacy MountRichTextBlock arm AND RichTextBlockDescriptor's bridged
    // set lambda call the same rebuild path. Issue #480 widened the
    // signature to take a rerender callback so InlineUIContainer Route A
    // children can be mounted through the reconciler.
    internal void RebuildRichTextBlocks(RichTextBlockElement n, WinUI.RichTextBlock rtb, Action requestRerender)
    {
        // Tear down any Route A inline UI children before clearing the
        // block collection — otherwise their Reactor state (hooks, event
        // trampolines, pooled descendants) leaks when WinUI silently
        // drops the InlineUIContainer references.
        UnmountInlineUIChildren(rtb);
        rtb.Blocks.Clear();
        if (n.Paragraphs is not null)
        {
            foreach (var para in n.Paragraphs)
                rtb.Blocks.Add(MountParagraph(para, requestRerender));
            // Only a rebuild can add inline UI: the incremental path keeps the document's shape.
            if (HasInlineUi(n))
                NoteSlotChildren(rtb, static (c, visit) => VisitInlineUIChildren((WinUI.RichTextBlock)c, visit));
        }
        else
        {
            var p = new Microsoft.UI.Xaml.Documents.Paragraph();
            p.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = n.Text });
            rtb.Blocks.Add(p);
        }
    }

    /// <summary>
    /// Issue #480 follow-up — incremental update path for RichTextBlock that
    /// preserves WinUI document identity AND embedded Reactor child state
    /// (e.g. Slider drag position, Button click identity) across re-renders
    /// where the parent paragraph array reference changes but the document
    /// shape is the same. Falls back to <see cref="RebuildRichTextBlocks"/>
    /// when the shape changed.
    ///
    /// <para><b>Why this exists:</b> the previous always-rebuild path tore
    /// down + remounted every <see cref="RichTextInlineUIContainer"/> child
    /// on every state change of the owning component. That made inline
    /// interactive controls effectively unusable (drag canceled, focus
    /// lost) and defeated the reconcile-highlight overlay (the whole RTB
    /// flashed instead of just the changed run).</para>
    /// </summary>
    internal void UpdateRichTextBlocks(
        WinUI.RichTextBlock rtb,
        RichTextBlockElement prev,
        RichTextBlockElement next,
        Action requestRerender)
    {
        if (TryIncrementalUpdateRichTextBlocks(rtb, prev, next, requestRerender, out bool mutated))
        {
            // Issues #487 + #717 — only an actual document mutation triggers WinUI's
            // asynchronous inline-UI re-measure (RemoveEmbeddedElements + desiredSize=0),
            // which silently clamps an ancestor scroll host's offset (#487) and transiently
            // collapses the extent (#717). A no-op / property-only update never re-measures,
            // so skip BOTH the scroll anchor and the extent pin for it. The re-measure is
            // deferred past this synchronous reconcile, so arming here — after the text
            // write but before the dispatcher yield — still captures the real pre-clamp
            // offset / extent.
            if (mutated)
            {
                PreserveScrollAroundInlineUiMutation(rtb, next);
                PinExtentAcrossInlineUiMutation(rtb, next);
            }
            return;
        }
        RebuildRichTextBlocks(next, rtb, requestRerender);
        // A rebuild always re-creates the document (and therefore re-measures any inline UI
        // from scratch), so arm the anchor + pin the extent unconditionally when inline UI
        // is present.
        PreserveScrollAroundInlineUiMutation(rtb, next);
        PinExtentAcrossInlineUiMutation(rtb, next);
    }

    private bool TryIncrementalUpdateRichTextBlocks(
        WinUI.RichTextBlock rtb,
        RichTextBlockElement prev,
        RichTextBlockElement next,
        Action requestRerender,
        out bool mutated)
    {
        mutated = false;

        // Case A — both .Paragraphs null: text-only fallback path.
        if (prev.Paragraphs is null && next.Paragraphs is null)
        {
            if (rtb.Blocks.Count != 1) return false;
            if (rtb.Blocks[0] is not WinDocs.Paragraph p1) return false;
            if (p1.Inlines.Count != 1) return false;
            if (p1.Inlines[0] is not WinDocs.Run r1) return false;
            if (string.Equals(prev.Text, next.Text, global::System.StringComparison.Ordinal))
                return true;
            r1.Text = next.Text ?? string.Empty;
            mutated = true;
            MarkRichTextBlockModified(rtb);
            return true;
        }

        // Mode mismatch (text → paragraphs or vice-versa) → full rebuild.
        if (prev.Paragraphs is null || next.Paragraphs is null) return false;

        var prevPs = prev.Paragraphs;
        var nextPs = next.Paragraphs;
        if (prevPs.Length != nextPs.Length) return false;
        if (rtb.Blocks.Count != prevPs.Length) return false;

        // Preflight pass — validate the entire tree is incrementally
        // updatable BEFORE mutating anything. Avoids partial Reactor child
        // update churn (running component updates, scheduling effects,
        // etc.) only to discover later we have to tear everything down.
        for (int pi = 0; pi < nextPs.Length; pi++)
        {
            if (rtb.Blocks[pi] is not WinDocs.Paragraph winPara)
                return false;
            var prevInlines = prevPs[pi].Inlines;
            var nextInlines = nextPs[pi].Inlines;
            if (prevInlines.Length != nextInlines.Length) return false;
            if (winPara.Inlines.Count != prevInlines.Length) return false;
            for (int ii = 0; ii < nextInlines.Length; ii++)
            {
                if (!CanUpdateInlineInPlace(prevInlines[ii], nextInlines[ii], winPara.Inlines[ii]))
                    return false;
            }
        }

        // Mutation pass.
        bool anyMutation = false;
        for (int pi = 0; pi < nextPs.Length; pi++)
        {
            var prevPara = prevPs[pi];
            var nextPara = nextPs[pi];
            var winPara = (WinDocs.Paragraph)rtb.Blocks[pi];
            if (ReferenceEquals(prevPara, nextPara))
            {
                // Paragraph object is unchanged at the structural level, but
                // a Route A InlineUIContainer inside it may still own an
                // inner Reactor Component whose state has updated since
                // the last reconcile. Walk just those — every other inline
                // (Run / Hyperlink / LineBreak) is a pure value type and has
                // no out-of-band update path.
                for (int ii = 0; ii < nextPara.Inlines.Length; ii++)
                {
                    if (nextPara.Inlines[ii] is RichTextInlineUIContainer rinl
                        && rinl.Child is not null
                        && winPara.Inlines[ii] is WinDocs.InlineUIContainer wc)
                    {
                        if (UpdateInlineUIContainerInPlace(rinl, rinl, wc, requestRerender))
                            anyMutation = true;
                    }
                }
                continue;
            }
            if (UpdateParagraphProperties(prevPara, nextPara, winPara))
                anyMutation = true;
            for (int ii = 0; ii < nextPara.Inlines.Length; ii++)
            {
                var prevInline = prevPara.Inlines[ii];
                var nextInline = nextPara.Inlines[ii];
                // Always recurse for Route A InlineUIContainer — the embedded
                // Reactor child may have its own state that wants to render
                // even when the parent inline record is structurally equal.
                if (prevInline is not RichTextInlineUIContainer && prevInline.Equals(nextInline))
                    continue;
                if (UpdateInlineInPlace(prevInline, nextInline, winPara.Inlines[ii], requestRerender))
                    anyMutation = true;
            }
        }

        if (anyMutation)
            MarkRichTextBlockModified(rtb);
        mutated = anyMutation;
        return true;
    }

    private static bool CanUpdateInlineInPlace(
        RichTextInline prev,
        RichTextInline next,
        WinDocs.Inline existing)
    {
        return (prev, next, existing) switch
        {
            (RichTextRun, RichTextRun, WinDocs.Run) => true,
            (RichTextHyperlink, RichTextHyperlink, WinDocs.Hyperlink hl)
                => hl.Inlines.Count == 1 && hl.Inlines[0] is WinDocs.Run,
            (RichTextLineBreak, RichTextLineBreak, WinDocs.LineBreak) => true,
            (RichTextInlineUIContainer p, RichTextInlineUIContainer n, WinDocs.InlineUIContainer)
                => CanUpdateInlineUIContainerInPlace(p, n),
            _ => false,
        };
    }

    private static bool CanUpdateInlineUIContainerInPlace(
        RichTextInlineUIContainer prev,
        RichTextInlineUIContainer next)
    {
        bool prevRouteA = prev.Child is not null;
        bool nextRouteA = next.Child is not null;
        // Route swap (A↔B) or null swap → full rebuild for clarity.
        if (prevRouteA != nextRouteA) return false;
        if (!prevRouteA)
        {
            // Both Route B: factory swap or null → handled in mutation pass
            // (just re-invoke). Both null is a no-op.
            return true;
        }
        // Both Route A. The reconciler's ReconcileV1Child handles either
        // structural Update (CanUpdate true) or unmount-and-mount (CanUpdate
        // false), so we can always claim incremental success here.
        return true;
    }

    private bool UpdateInlineInPlace(
        RichTextInline prev,
        RichTextInline next,
        WinDocs.Inline existing,
        Action requestRerender)
    {
        switch (prev, next, existing)
        {
            case (RichTextRun p, RichTextRun n, WinDocs.Run wr):
                return UpdateRunInPlace(p, n, wr);
            case (RichTextHyperlink p, RichTextHyperlink n, WinDocs.Hyperlink wh):
                return UpdateHyperlinkInPlace(p, n, wh);
            case (RichTextLineBreak p, RichTextLineBreak n, WinDocs.LineBreak wb):
                return UpdateInlineTextProperties(p, n, wb);
            case (RichTextInlineUIContainer p, RichTextInlineUIContainer n,
                  WinDocs.InlineUIContainer wc):
            {
                var any = UpdateInlineUIContainerInPlace(p, n, wc, requestRerender);
                if (UpdateInlineTextProperties(p, n, wc))
                    any = true;
                return any;
            }
            default:
                return false; // unreachable per preflight
        }
    }

    private static bool UpdateRunInPlace(RichTextRun prev, RichTextRun next, WinDocs.Run wr)
    {
        bool any = false;
        if (!string.Equals(prev.Text, next.Text, global::System.StringComparison.Ordinal))
        {
            wr.Text = next.Text ?? string.Empty;
            any = true;
        }
        if (UpdateInlineTextProperties(prev, next, wr, includeFontShape: false))
            any = true;

        var oldWeight = EffectiveFontWeight(prev);
        var newWeight = EffectiveFontWeight(next);
        if (oldWeight != newWeight)
        {
            if (newWeight.HasValue) wr.FontWeight = newWeight.Value;
            else wr.ClearValue(WinDocs.TextElement.FontWeightProperty);
            any = true;
        }

        var oldStyle = EffectiveFontStyle(prev);
        var newStyle = EffectiveFontStyle(next);
        if (oldStyle != newStyle)
        {
            if (newStyle.HasValue) wr.FontStyle = newStyle.Value;
            else wr.ClearValue(WinDocs.TextElement.FontStyleProperty);
            any = true;
        }

        var oldDecorations = EffectiveTextDecorations(prev);
        var newDecorations = EffectiveTextDecorations(next);
        if (oldDecorations != newDecorations)
        {
            if (newDecorations.HasValue) wr.TextDecorations = newDecorations.Value;
            else wr.ClearValue(WinDocs.TextElement.TextDecorationsProperty);
            any = true;
        }

        if (prev.FlowDirection != next.FlowDirection)
        {
            if (next.FlowDirection.HasValue) wr.FlowDirection = next.FlowDirection.Value;
            else wr.ClearValue(WinDocs.Run.FlowDirectionProperty);
            any = true;
        }
        return any;
    }

    private static bool UpdateHyperlinkInPlace(
        RichTextHyperlink prev,
        RichTextHyperlink next,
        WinDocs.Hyperlink wh)
    {
        bool any = false;
        // Issue #479 — handle OnClick attach/detach + NavigateUri transitions.
        bool prevControlled = prev.OnClick is not null;
        bool nextControlled = next.OnClick is not null;
        if (nextControlled)
        {
            // AddOrUpdate keeps the existing static event subscription pointing
            // at the latest delegate without detach/attach churn — important
            // because authors typically pass a fresh closure per render.
            s_hyperlinkClickActions.AddOrUpdate(wh, next.OnClick!);
            if (!prevControlled)
            {
                wh.Click += OnHyperlinkClick;
                // Clear any URI from navigate mode so the platform does not
                // also fire its own navigation on the same click.
                wh.ClearValue(Microsoft.UI.Xaml.Documents.Hyperlink.NavigateUriProperty);
                any = true;
            }
        }
        else
        {
            if (prevControlled)
            {
                wh.Click -= OnHyperlinkClick;
                s_hyperlinkClickActions.Remove(wh);
                any = true;
            }
            if (prevControlled || prev.NavigateUri != next.NavigateUri)
            {
                // Mirror MountInline's normalization: fall back to about:blank
                // on null/empty/invalid URIs. The fallback assignment is not
                // wrapped — `about:blank` always parses and a `NavigateUri =`
                // assignment for it should never throw; if it ever did, that
                // is a real bug we want to surface, not silently swallow.
                var uri = next.NavigateUri ?? new Uri("about:blank");
                if (uri.ToString().Length < 1) uri = new Uri("about:blank");
                try { wh.NavigateUri = uri; }
                catch { wh.NavigateUri = new Uri("about:blank"); }
                any = true;
            }
        }
        var innerRun = wh.Inlines.Count > 0
            ? wh.Inlines[0] as WinDocs.Run
            : null;

        if (!string.Equals(prev.Text, next.Text, global::System.StringComparison.Ordinal))
        {
            if (innerRun is not null)
            {
                innerRun.Text = next.Text ?? string.Empty;
                any = true;
            }
        }
        if (UpdateInlineTextProperties(prev, next, wh))
            any = true;
        if (innerRun is not null && UpdateInlineTextProperties(prev, next, innerRun))
            any = true;
        if (UpdateHyperlinkProperties(prev, next, wh))
            any = true;
        return any;
    }

    private static void ApplyParagraphProperties(WinDocs.Paragraph target, RichTextParagraph paragraph)
    {
        if (paragraph.Margin.HasValue) target.Margin = paragraph.Margin.Value;
        if (paragraph.TextIndent.HasValue) target.TextIndent = paragraph.TextIndent.Value;
        if (paragraph.TextAlignment.HasValue) target.TextAlignment = paragraph.TextAlignment.Value;
        if (paragraph.HorizontalTextAlignment.HasValue) target.HorizontalTextAlignment = paragraph.HorizontalTextAlignment.Value;
        if (paragraph.LineHeight.HasValue) target.LineHeight = paragraph.LineHeight.Value;
        if (paragraph.LineStackingStrategy.HasValue) target.LineStackingStrategy = paragraph.LineStackingStrategy.Value;
        ApplyParagraphTextProperties(target, paragraph);
    }

    private static bool UpdateParagraphProperties(
        RichTextParagraph prev,
        RichTextParagraph next,
        WinDocs.Paragraph target)
    {
        bool any = false;
        if (UpdateNullableStruct(prev.Margin, next.Margin, target, WinDocs.Block.MarginProperty, v => target.Margin = v)) any = true;
        if (UpdateNullableStruct(prev.TextIndent, next.TextIndent, target, WinDocs.Paragraph.TextIndentProperty, v => target.TextIndent = v)) any = true;
        if (UpdateNullableStruct(prev.TextAlignment, next.TextAlignment, target, WinDocs.Block.TextAlignmentProperty, v => target.TextAlignment = v)) any = true;
        if (UpdateNullableStruct(prev.HorizontalTextAlignment, next.HorizontalTextAlignment, target, WinDocs.Block.HorizontalTextAlignmentProperty, v => target.HorizontalTextAlignment = v)) any = true;
        if (UpdateNullableStruct(prev.LineHeight, next.LineHeight, target, WinDocs.Block.LineHeightProperty, v => target.LineHeight = v)) any = true;
        if (UpdateNullableStruct(prev.LineStackingStrategy, next.LineStackingStrategy, target, WinDocs.Block.LineStackingStrategyProperty, v => target.LineStackingStrategy = v)) any = true;
        if (UpdateParagraphTextProperties(prev, next, target)) any = true;
        return any;
    }

    private static void ApplyParagraphTextProperties(WinDocs.TextElement target, RichTextParagraph paragraph)
    {
        if (paragraph.FontSize.HasValue) target.FontSize = paragraph.FontSize.Value;
        if (paragraph.FontFamily is not null) target.FontFamily = WinRTCache.GetFontFamily(paragraph.FontFamily);
        if (paragraph.FontWeight.HasValue) target.FontWeight = paragraph.FontWeight.Value;
        if (paragraph.FontStyle.HasValue) target.FontStyle = paragraph.FontStyle.Value;
        if (paragraph.FontStretch.HasValue) target.FontStretch = paragraph.FontStretch.Value;
        if (paragraph.Foreground is not null) target.Foreground = paragraph.Foreground;
        if (paragraph.CharacterSpacing.HasValue) target.CharacterSpacing = paragraph.CharacterSpacing.Value;
        if (paragraph.TextDecorations.HasValue) target.TextDecorations = paragraph.TextDecorations.Value;
        if (paragraph.IsTextScaleFactorEnabled.HasValue) target.IsTextScaleFactorEnabled = paragraph.IsTextScaleFactorEnabled.Value;
        if (paragraph.Language is not null) target.Language = paragraph.Language;
    }

    private static bool UpdateParagraphTextProperties(
        RichTextParagraph prev,
        RichTextParagraph next,
        WinDocs.TextElement target)
    {
        bool any = false;
        if (UpdateNullableStruct(prev.FontSize, next.FontSize, target, WinDocs.TextElement.FontSizeProperty, v => target.FontSize = v)) any = true;
        if (UpdateFontFamily(prev.FontFamily, next.FontFamily, target)) any = true;
        if (UpdateNullableStruct(prev.FontWeight, next.FontWeight, target, WinDocs.TextElement.FontWeightProperty, v => target.FontWeight = v)) any = true;
        if (UpdateNullableStruct(prev.FontStyle, next.FontStyle, target, WinDocs.TextElement.FontStyleProperty, v => target.FontStyle = v)) any = true;
        if (UpdateNullableStruct(prev.FontStretch, next.FontStretch, target, WinDocs.TextElement.FontStretchProperty, v => target.FontStretch = v)) any = true;
        if (UpdateReference(prev.Foreground, next.Foreground, target, WinDocs.TextElement.ForegroundProperty, v => target.Foreground = v)) any = true;
        if (UpdateNullableStruct(prev.CharacterSpacing, next.CharacterSpacing, target, WinDocs.TextElement.CharacterSpacingProperty, v => target.CharacterSpacing = v)) any = true;
        if (UpdateNullableStruct(prev.TextDecorations, next.TextDecorations, target, WinDocs.TextElement.TextDecorationsProperty, v => target.TextDecorations = v)) any = true;
        if (UpdateNullableStruct(prev.IsTextScaleFactorEnabled, next.IsTextScaleFactorEnabled, target, WinDocs.TextElement.IsTextScaleFactorEnabledProperty, v => target.IsTextScaleFactorEnabled = v)) any = true;
        if (UpdateString(prev.Language, next.Language, target, WinDocs.TextElement.LanguageProperty, v => target.Language = v)) any = true;
        return any;
    }

    private static void ApplyRunProperties(WinDocs.Run target, RichTextRun run)
    {
        ApplyInlineTextProperties(target, run, includeFontShape: false);

        var weight = EffectiveFontWeight(run);
        if (weight.HasValue) target.FontWeight = weight.Value;

        var style = EffectiveFontStyle(run);
        if (style.HasValue) target.FontStyle = style.Value;

        var decorations = EffectiveTextDecorations(run);
        if (decorations.HasValue) target.TextDecorations = decorations.Value;

        if (run.FlowDirection.HasValue) target.FlowDirection = run.FlowDirection.Value;
    }

    private static void ApplyInlineTextProperties(
        WinDocs.TextElement target,
        RichTextInline inline,
        bool includeFontShape = true)
    {
        if (inline.FontSize.HasValue) target.FontSize = inline.FontSize.Value;
        if (inline.FontFamily is not null) target.FontFamily = WinRTCache.GetFontFamily(inline.FontFamily);
        if (includeFontShape && inline.FontWeight.HasValue) target.FontWeight = inline.FontWeight.Value;
        if (includeFontShape && inline.FontStyle.HasValue) target.FontStyle = inline.FontStyle.Value;
        if (inline.FontStretch.HasValue) target.FontStretch = inline.FontStretch.Value;
        if (inline.Foreground is not null) target.Foreground = inline.Foreground;
        if (inline.CharacterSpacing.HasValue) target.CharacterSpacing = inline.CharacterSpacing.Value;
        if (includeFontShape && inline.TextDecorations.HasValue) target.TextDecorations = inline.TextDecorations.Value;
        if (inline.IsTextScaleFactorEnabled.HasValue) target.IsTextScaleFactorEnabled = inline.IsTextScaleFactorEnabled.Value;
        if (inline.Language is not null) target.Language = inline.Language;
    }

    private static bool UpdateInlineTextProperties(
        RichTextInline prev,
        RichTextInline next,
        WinDocs.TextElement target,
        bool includeFontShape = true)
    {
        bool any = false;
        if (UpdateNullableStruct(prev.FontSize, next.FontSize, target, WinDocs.TextElement.FontSizeProperty, v => target.FontSize = v)) any = true;
        if (UpdateFontFamily(prev.FontFamily, next.FontFamily, target)) any = true;
        if (includeFontShape && UpdateNullableStruct(prev.FontWeight, next.FontWeight, target, WinDocs.TextElement.FontWeightProperty, v => target.FontWeight = v)) any = true;
        if (includeFontShape && UpdateNullableStruct(prev.FontStyle, next.FontStyle, target, WinDocs.TextElement.FontStyleProperty, v => target.FontStyle = v)) any = true;
        if (UpdateNullableStruct(prev.FontStretch, next.FontStretch, target, WinDocs.TextElement.FontStretchProperty, v => target.FontStretch = v)) any = true;
        if (UpdateReference(prev.Foreground, next.Foreground, target, WinDocs.TextElement.ForegroundProperty, v => target.Foreground = v)) any = true;
        if (UpdateNullableStruct(prev.CharacterSpacing, next.CharacterSpacing, target, WinDocs.TextElement.CharacterSpacingProperty, v => target.CharacterSpacing = v)) any = true;
        if (includeFontShape && UpdateNullableStruct(prev.TextDecorations, next.TextDecorations, target, WinDocs.TextElement.TextDecorationsProperty, v => target.TextDecorations = v)) any = true;
        if (UpdateNullableStruct(prev.IsTextScaleFactorEnabled, next.IsTextScaleFactorEnabled, target, WinDocs.TextElement.IsTextScaleFactorEnabledProperty, v => target.IsTextScaleFactorEnabled = v)) any = true;
        if (UpdateString(prev.Language, next.Language, target, WinDocs.TextElement.LanguageProperty, v => target.Language = v)) any = true;
        return any;
    }

    private static void ApplyHyperlinkProperties(WinDocs.Hyperlink target, RichTextHyperlink link)
    {
        if (link.UnderlineStyle.HasValue) target.UnderlineStyle = link.UnderlineStyle.Value;
        if (link.IsTabStop.HasValue) target.IsTabStop = link.IsTabStop.Value;
        if (link.TabIndex.HasValue) target.TabIndex = link.TabIndex.Value;
    }

    private static bool UpdateHyperlinkProperties(
        RichTextHyperlink prev,
        RichTextHyperlink next,
        WinDocs.Hyperlink target)
    {
        bool any = false;
        if (UpdateNullableStruct(prev.UnderlineStyle, next.UnderlineStyle, target, WinDocs.Hyperlink.UnderlineStyleProperty, v => target.UnderlineStyle = v)) any = true;
        if (UpdateNullableStruct(prev.IsTabStop, next.IsTabStop, target, WinDocs.Hyperlink.IsTabStopProperty, v => target.IsTabStop = v)) any = true;
        if (UpdateNullableStruct(prev.TabIndex, next.TabIndex, target, WinDocs.Hyperlink.TabIndexProperty, v => target.TabIndex = v)) any = true;
        return any;
    }

    private static global::Windows.UI.Text.FontWeight? EffectiveFontWeight(RichTextRun run)
        => run.FontWeight ?? (run.IsBold ? Microsoft.UI.Text.FontWeights.Bold : null);

    private static global::Windows.UI.Text.FontStyle? EffectiveFontStyle(RichTextRun run)
        => run.FontStyle ?? (run.IsItalic ? global::Windows.UI.Text.FontStyle.Italic : null);

    private static global::Windows.UI.Text.TextDecorations? EffectiveTextDecorations(RichTextRun run)
        => run.TextDecorations
            ?? (run.IsStrikethrough ? global::Windows.UI.Text.TextDecorations.Strikethrough : null);

    private static bool UpdateNullableStruct<T>(
        T? prev,
        T? next,
        DependencyObject target,
        DependencyProperty property,
        Action<T> set)
        where T : struct
    {
        if (EqualityComparer<T?>.Default.Equals(prev, next))
            return false;

        if (next.HasValue) set(next.Value);
        else target.ClearValue(property);
        return true;
    }

    private static bool UpdateReference<T>(
        T? prev,
        T? next,
        DependencyObject target,
        DependencyProperty property,
        Action<T> set)
        where T : class
    {
        if (ReferenceEquals(prev, next))
            return false;

        if (next is not null) set(next);
        else target.ClearValue(property);
        return true;
    }

    private static bool UpdateString(
        string? prev,
        string? next,
        DependencyObject target,
        DependencyProperty property,
        Action<string> set)
    {
        if (string.Equals(prev, next, global::System.StringComparison.Ordinal))
            return false;

        if (next is not null) set(next);
        else target.ClearValue(property);
        return true;
    }

    private static bool UpdateFontFamily(
        string? prev,
        string? next,
        WinDocs.TextElement target)
    {
        if (string.Equals(prev, next, global::System.StringComparison.Ordinal))
            return false;

        if (next is not null) target.FontFamily = WinRTCache.GetFontFamily(next);
        else target.ClearValue(WinDocs.TextElement.FontFamilyProperty);
        return true;
    }

    // Issue #479 — backing storage for the static Click handler. CWT keys are
    // weak references so entries die when the WinUI Hyperlink is collected
    // (e.g. after RichTextBlock.Blocks.Clear() during a full rebuild). Using
    // one static handler + a per-Hyperlink action mapping means OnClick swaps
    // across renders are a cheap dictionary update, never an event detach +
    // re-attach.
    private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<
        WinDocs.Hyperlink, Action> s_hyperlinkClickActions = new();

    private static void OnHyperlinkClick(
        WinDocs.Hyperlink sender,
        WinDocs.HyperlinkClickEventArgs args)
    {
        if (s_hyperlinkClickActions.TryGetValue(sender, out var action))
            action?.Invoke();
    }

    private bool UpdateInlineUIContainerInPlace(
        RichTextInlineUIContainer prev,
        RichTextInlineUIContainer next,
        WinDocs.InlineUIContainer container,
        Action requestRerender)
    {
        // Route A both (preflight already confirmed Child ↔ Child).
        if (prev.Child is not null && next.Child is not null)
        {
            var existing = container.Child;
            var replacement = ReconcileV1Child(prev.Child, next.Child, existing, requestRerender);
            if (!ReferenceEquals(replacement, existing))
            {
                container.Child = replacement;
                if (replacement is FrameworkElement newFe)
                    newFe.SetValue(s_inlineUIRouteAProperty, true);
                return true;
            }
            return false; // child reconciled in place; no container-level mutation
        }
        // Route B / empty branches. Preflight (CanUpdateInlineUIContainerInPlace)
        // accepts any combination of {Factory, null} for both sides as "same
        // shape" so we must handle every transition here — otherwise a
        // factory→empty leaves the old child attached and an empty→factory
        // never mounts the new child.
        if (prev.Factory is null && next.Factory is null)
            return false; // both empty — nothing to do
        if (prev.Factory is not null && next.Factory is null)
        {
            container.Child = null;
            return true;
        }
        if (prev.Factory is null && next.Factory is not null)
        {
            UIElement? mounted = null;
            try { mounted = next.Factory(); }
            catch { mounted = null; }
            container.Child = mounted;
            return true;
        }
        // Both factories non-null — re-invoke only when the delegate identity
        // changes (factories are opaque; reference equality is the closest
        // signal authors have to "the inline UI source actually changed").
        if (ReferenceEquals(prev.Factory, next.Factory)) return false;
        UIElement? rebuilt = null;
        try { rebuilt = next.Factory!(); }
        catch { rebuilt = null; }
        container.Child = rebuilt;
        return true;
    }

    private void MarkRichTextBlockModified(WinUI.RichTextBlock rtb)
    {
        // WinUI Run / Hyperlink / LineBreak are TextElement, not UIElement,
        // so the highlight overlay can't paint them directly. Mark the
        // containing RichTextBlock so authors still see *something* flash
        // when inline mutations occur — matches the existing reconciler
        // convention of recording per-control modifications.
        if (ReactorFeatureFlags.HighlightReconcileChanges && _highlightModified is not null)
            _highlightModified.Add(rtb);
    }





    private static bool CanSynchronizeNumberBoxImmediateValueWithoutReformat(NumberBoxElement el, string text, double value)
    {
        if (el.NumberFormatter is not null) return false;
        var canonical = value.ToString("G", global::System.Globalization.CultureInfo.CurrentCulture);
        return string.Equals(text, canonical, StringComparison.Ordinal);
    }

    private static bool AreNumberBoxValuesEquivalent(double left, double right)
    {
        var tolerance = 1e-12 * global::System.Math.Max(
            1.0,
            global::System.Math.Max(global::System.Math.Abs(left), global::System.Math.Abs(right)));
        return global::System.Math.Abs(left - right) <= tolerance;
    }






    private static object? FindNavItemByTag(global::System.Collections.IEnumerable items, string? selectedTag)
    {
        if (selectedTag is null) return null;
        foreach (var item in items)
        {
            if (item is WinUI.NavigationViewItem nvi)
            {
                if ((nvi.Tag as string) == selectedTag) return nvi;
                var child = FindNavItemByTag(nvi.MenuItems, selectedTag);
                if (child is not null) return child;
            }
        }
        return null;
    }


    internal void ReconcileChild(Element? oldChild, Element? newChild,
        Func<UIElement?> getControl, Action<UIElement> setControl, Action clearControl,
        Action requestRerender)
    {
        if (newChild is not null && oldChild is not null
            && getControl() is UIElement existing && CanUpdate(oldChild, newChild))
        {
            var replacement = UpdateHostedChild(oldChild, newChild, existing, requestRerender);
            if (replacement is not null) setControl(replacement);
        }
        else if (newChild is not null)
        {
            if (getControl() is UIElement old) Unmount(old);
            var mounted = Mount(newChild, requestRerender);
            if (mounted is not null) setControl(mounted);
        }
        else if (newChild is null && getControl() is UIElement stale)
        {
            Unmount(stale);
            clearControl();
        }
    }



    /// <summary>
    /// Walks visible (realized) containers and reconciles each item's Element
    /// using the stored reactor element (attached DP) as the old element.
    /// Iterates the realized panel children directly rather than calling
    /// ContainerFromIndex(i) for every i in 0..ItemCount — on a virtualized
    /// list with thousands of items but a small viewport, that loop would do
    /// thousands of cross-WinRT lookups per parent re-render and discard
    /// most as null. Children of the realized panel IS the realized set, so
    /// iterating it is O(realized) instead of O(total).
    /// </summary>
    // Internal so the V1-owned TemplatedListLifecycle can drive per-row content
    // reconciliation; also reused 1:1 by Reconciler.KeyedItemsBinding.cs.
    internal void RefreshRealizedContainers(WinUI.ListViewBase listViewBase, Internal.IItemViewSource viewSource, Action requestRerender)
    {
        var panel = listViewBase.ItemsPanelRoot;
        if (panel is null) return;

        // Snapshot first — Update may indirectly mount new controls and modifying
        // Children during enumeration throws (WinUI's UIElementCollection enforces
        // this). Counts are small (one viewport's worth) so the copy is cheap.
        var realized = new List<UIElement>(panel.Children.Count);
        foreach (var child in panel.Children) realized.Add(child);

        foreach (var child in realized)
        {
            // Cast to SelectorItem so both ListView (ListViewItem) and GridView
            // (GridViewItem) containers are handled — both derive from SelectorItem
            // and share the same ContentTemplateRoot pattern.
            if (child is not Microsoft.UI.Xaml.Controls.Primitives.SelectorItem container) continue;
            if (container.ContentTemplateRoot is not ContentControl cc) continue;

            var index = listViewBase.IndexFromContainer(container);
            if (index < 0)
            {
                UnmountOrphanedContainer(listViewBase, container, cc);
                continue;
            }
            if (index >= viewSource.ItemCount) continue;

            var oldItemElement = GetMountedElement(cc);
            var newItemElement = BuildKeyedItemView(viewSource, index);

            // ReconcileV1Child updates in place when it can and remounts otherwise, and either way
            // unmounts a control it replaced (e.g. a same-key Memo whose output changed shape
            // during a resource refresh), so the old item's effects and refs are cleaned up.
            // Untagged content was already unmounted by an orphan or parked-container sweep: replace it,
            // never unmount it again.
            var priorKey = cc.Content is FrameworkElement priorFe ? GetMountedElement(priorFe)?.Key : null;
            var next = ReconcileV1Child(oldItemElement, newItemElement,
                oldItemElement is null ? null : cc.Content as UIElement, requestRerender);
            EnsureItemIdentity(next, newItemElement, priorKey, updated: true);
            if (!ReferenceEquals(cc.Content, next))
                cc.Content = next;
            SetElementTag(cc, newItemElement);

            // Issue #951 — the container survives re-renders, so its automation
            // name has to track the row it now shows. Without this a reorder or
            // a renamed item would keep announcing the previous row's name.
            PropagateItemAutomationName(container, cc.Content as UIElement);
        }

        // The layout pass a structural change triggers can park a container offscreen without
        // raising its recycle ContainerContentChanging, so check the containers once it completes.
        if (GetListState(listViewBase) is { StructureChanged: true } list)
        {
            list.StructureChanged = false;
            SchedulePostLayoutSweep(listViewBase, list);
        }
    }

    /// <summary>
    /// Runs <see cref="SweepParkedContainers"/> once, after the next layout pass that lays the
    /// list out.
    /// </summary>
    private void SchedulePostLayoutSweep(WinUI.ListViewBase listViewBase, Internal.ReactorListState list)
    {
        if (list.PostLayoutSweep is not null || list.ShownWatch is not null || list.LoadedWatch is not null) return;
        list.PostLayoutSweep = (_, _) => SweepParkedContainers(listViewBase, list);
        listViewBase.LayoutUpdated += list.PostLayoutSweep;
    }

    /// <summary>
    /// Unmounts the item view of every container a completed layout pass left unlinked from
    /// any item (<c>IndexFromContainer</c> is -1). WinUI normally raises a recycle
    /// <c>ContainerContentChanging</c> for such a container, but under insert / remove / move
    /// churn it can park one offscreen in the items panel without ever doing so — a row moved
    /// twice, a row realized into a second container, a row moved out of the realized range —
    /// which left the row's components mounted: effects never cleaned up, and diagnostics
    /// writes were accepted but never rendered, because no pass reaches a container the list
    /// no longer shows. Only the components are torn down — the visuals stay, so a delete
    /// transition still fades the row out. The check has to wait for the layout pass because
    /// that is when WinUI parks the container: when the update that moved the row runs, the
    /// container is still linked to it. No pass lays a list out while it is out of the tree (a
    /// TabView tab not selected) or while it or an ancestor is collapsed, so a sweep that finds
    /// it so waits, on the list's own <c>Loaded</c> or <c>EffectiveViewportChanged</c> rather than
    /// on every layout pass in the window, and then sweeps after the next layout pass: a list
    /// inserted into the tree is laid out, and its container parked, before <c>Loaded</c>.
    /// </summary>
    private void SweepParkedContainers(WinUI.ListViewBase listViewBase, Internal.ReactorListState list)
    {
        listViewBase.LayoutUpdated -= list.PostLayoutSweep;
        list.PostLayoutSweep = null;
        if (!ReferenceEquals(GetListState(listViewBase), list) || listViewBase.ItemsPanelRoot is not { } panel) return;
        if (!listViewBase.IsLoaded)
        {
            RoutedEventHandler loadedWatch = null!;
            loadedWatch = (_, _) =>
            {
                listViewBase.Loaded -= loadedWatch;
                list.LoadedWatch = null;
                SchedulePostLayoutSweep(listViewBase, list);
            };
            list.LoadedWatch = loadedWatch;
            listViewBase.Loaded += loadedWatch;
            return;
        }
        if (IsCollapsedInTree(listViewBase))
        {
            global::Windows.Foundation.TypedEventHandler<FrameworkElement, EffectiveViewportChangedEventArgs> shownWatch = null!;
            shownWatch = (_, _) =>
            {
                listViewBase.EffectiveViewportChanged -= shownWatch;
                list.ShownWatch = null;
                SchedulePostLayoutSweep(listViewBase, list);
            };
            list.ShownWatch = shownWatch;
            listViewBase.EffectiveViewportChanged += shownWatch;
            return;
        }
        NoteParkedContainerSweep();
        // Runs from a WinUI event after the sweep unsubscribed, so a throwing cleanup must not
        // stop it: every parked view is unmounted, and failures go to the RenderErrorHandler as
        // Cleanup (with none, the first is rethrown once the sweep is done), as on disposal. The
        // propagation scope spans the unmounts too, so an exception a cleanup's nested Reactor
        // work already declined (RenderError.Propagate) keeps going out instead of being
        // reported to this list's handler again.
        List<Exception>? failures = null;
        using (RenderErrorDispatch.EnterPropagationScope())
        {
            using (IsolateUnmountCleanupFailures(ex => (failures ??= new()).Add(ex)))
            {
                var children = panel.Children;
                for (int i = 0; i < children.Count; i++)
                {
                    if (children[i] is WinPrim.SelectorItem container
                        && container.ContentTemplateRoot is ContentControl cc
                        && GetElementTag(cc) is not null
                        && listViewBase.IndexFromContainer(container) < 0)
                        UnmountItemView(cc, clearContent: false);
                }
            }
            if (failures is not null)
                RenderErrorDispatch.ReportCleanupFailures(failures, ResolveRenderErrorHandler, isHostLevel: false, _logger)?.Throw();
        }
    }

    // Test-only seam (InternalsVisibleTo Reactor.AppTests.Host): sweeps run.
    internal static int ParkedContainerSweepCount;

    private static void NoteParkedContainerSweep() => ParkedContainerSweepCount++;

    /// <summary>
    /// Drops an unmounted list's pending sweep, so no handler outlives the list.
    /// </summary>
    private static void CancelPostLayoutSweep(UIElement control)
    {
        if (control is not WinUI.ListViewBase listViewBase || GetListState(listViewBase) is not { } list) return;
        if (list.PostLayoutSweep is { } sweep)
        {
            listViewBase.LayoutUpdated -= sweep;
            list.PostLayoutSweep = null;
        }
        if (list.ShownWatch is { } watch)
        {
            listViewBase.EffectiveViewportChanged -= watch;
            list.ShownWatch = null;
        }
        if (list.LoadedWatch is { } loaded)
        {
            listViewBase.Loaded -= loaded;
            list.LoadedWatch = null;
        }
    }

    private static bool IsCollapsedInTree(UIElement element)
    {
        for (DependencyObject? node = element; node is not null; node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
            if (node is UIElement { Visibility: Visibility.Collapsed })
                return true;
        return false;
    }

    /// <summary>
    /// Unmounts the item view of a container WinUI has unlinked from its item
    /// (<c>IndexFromContainer</c> is -1) once its item was cleared or that view's row is gone:
    /// removed from the list, or shown by another container. WinUI normally raises a recycle
    /// <c>ContainerContentChanging</c> for such a container, but under rapid insert / remove
    /// churn it can park one offscreen in the items panel without ever doing so, which left the
    /// row's components mounted: effects never cleaned up and diagnostics writes were accepted
    /// but never rendered. Only the components are torn down — the visuals stay, so a delete
    /// transition still fades the row out. A container unlinked for a row still in the list and
    /// owned by no other container keeps its view: defensively, in case WinUI relinks it on a
    /// later layout pass without realizing it again (it defers container realignment for a
    /// move to the next layout pass; in practice it has re-realized moved rows).
    /// </summary>
    internal void UnmountOrphanedContainer(WinUI.ListViewBase listViewBase, WinPrim.SelectorItem container, ContentControl cc)
    {
        if (GetMountedElement(cc) is null) return;
        if (container.Content is ReactorRow row)
        {
            bool inList = GetListState(listViewBase) is { } state
                && state.ByKey.TryGetValue(row.Key, out var current) && ReferenceEquals(current, row);
            if (inList)
            {
                var owner = listViewBase.ContainerFromItem(row);
                if (owner is null || ReferenceEquals(owner, container)) return;
            }
        }
        else if (container.Content is not null) return;
        UnmountItemView(cc, clearContent: false);
    }

    private readonly struct ItemsRepeaterKeyAdapter : IReadOnlyList<ItemsRepeaterKeyAdapter.KeyOnly>
    {
        private readonly ItemsRepeaterElementBase _el;
        public ItemsRepeaterKeyAdapter(ItemsRepeaterElementBase el) => _el = el;
        public KeyOnly this[int index] => new(((Internal.IKeyedItemSource)_el).GetKeyAt(index) ?? $"__null_{index}");
        public int Count => _el.ItemCount;
        public IEnumerator<KeyOnly> GetEnumerator()
        {
            for (int i = 0; i < _el.ItemCount; i++) yield return this[i];
        }
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public readonly record struct KeyOnly(string Key);
    }

    // ── ItemContainer ───────────────────────────────────────────────────


    // ── ItemsView ───────────────────────────────────────────────────────



    private readonly struct ItemsViewKeyAdapter : IReadOnlyList<ItemsViewKeyAdapter.KeyOnly>
    {
        private readonly ItemsViewElementBase _el;
        public ItemsViewKeyAdapter(ItemsViewElementBase el) => _el = el;
        public KeyOnly this[int index] => new(_el.GetKeyAt(index) ?? $"__null_{index}");
        public int Count => _el.ItemCount;
        public IEnumerator<KeyOnly> GetEnumerator()
        {
            for (int i = 0; i < _el.ItemCount; i++) yield return this[i];
        }
        global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public readonly record struct KeyOnly(string Key);
    }


    /// <summary>
    /// Spec 042 §6 — per-container offset animation for ListView/GridView
    /// survivors that moved index inside an active <see cref="Animations.Animate"/>
    /// transaction. WinUI's <c>ListViewBase.ContainerFromItem</c>
    /// returns the live container for a realized row (null for virtualized
    /// ones, which is fine — the realize path attaches the animation when
    /// they come back into view).
    /// </summary>
    // Internal so the V1-owned TemplatedListLifecycle can drive the keyed-move
    // offset animation; kept here next to the shared StartMoveOffsetAnimation primitive.
    internal void ApplyMoveAnimations(WinUI.ListViewBase lvb, IReadOnlyList<ReactorRow> moved, AnimationKind kind)
    {
        var curve = AnimationKindMap.ToCurve(kind);
        if (curve is null) return;

        // WinUI's container realignment for OC.Move events runs on the
        // next layout pass — calling ContainerFromIndex synchronously
        // here returns null even for items whose containers are realized,
        // because the lookup is keyed on the pre-move position the
        // ListView hasn't reconciled yet. Defer to the next dispatcher
        // turn so the lookup runs after layout. Implicit-Offset attached
        // *after* the position change still animates subsequent layout
        // shifts on the same container, which is the right shape for
        // continued reordering inside one Animate block.
        var dq = global::Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        Action attach = () =>
        {
            for (int i = 0; i < moved.Count; i++)
            {
                var row = moved[i];
                try
                {
                    var container = lvb.ContainerFromIndex(row.Index) as UIElement
                                  ?? lvb.ContainerFromItem(row) as UIElement;
                    if (container is not null)
                        StartMoveOffsetAnimation(container, curve);
                }
                catch { /* best-effort */ }
            }
        };
        if (dq is not null) dq.TryEnqueue(global::Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => attach());
        else attach();
    }

    /// <summary>
    /// Spec 042 §6 — same as <see cref="ApplyMoveAnimations"/> but routed
    /// through <see cref="WinUI.ItemsRepeater.TryGetElement"/> because
    /// ItemsRepeater doesn't expose <c>ContainerFromItem</c>. Row.Index is
    /// the post-move target position, which is what TryGetElement keys on.
    /// </summary>
    // Internal so V1-owned lifecycle classes (LazyStackLifecycle and the templated
    // families) can reuse the shared repeater move-animation helper.
    internal void ApplyMoveAnimationsRepeater(WinUI.ItemsRepeater repeater, IReadOnlyList<ReactorRow> moved, AnimationKind kind)
    {
        var curve = AnimationKindMap.ToCurve(kind);
        if (curve is null) return;
        for (int i = 0; i < moved.Count; i++)
        {
            try
            {
                var container = repeater.TryGetElement(moved[i].Index);
                if (container is not null)
                    StartMoveOffsetAnimation(container, curve);
            }
            catch { /* best-effort */ }
        }
    }

    /// <summary>
    /// One-shot Composition offset animation: snap the visual to its
    /// previous offset and animate to zero so the row visibly slides into
    /// its new layout slot. The expression keyframe form is required so
    /// the spring/ease curve picks the *current* visual.Offset as the
    /// starting value — WinUI has already moved the layout slot under us
    /// by the time we attach. (spec 042 §6, Q4 — per-container.)
    /// </summary>
    private static void StartMoveOffsetAnimation(UIElement container, Curve curve)
    {
        var visual = AnimationHelper.GetElementVisual(container);
        var compositor = visual.Compositor;
        var anim = AnimationHelper.CreateVector3ImplicitAnimation(compositor, "Offset", curve);
        // Implicit animations fire automatically when WinUI assigns the
        // new Offset on layout; attaching here means the next layout pass
        // animates instead of snapping. We deliberately don't pre-set
        // Offset — letting the implicit animation observe WinUI's own
        // assignment is what makes the move read correctly without us
        // racing the layout pass.
        ImplicitAnimationSlots.Claim(container, "Offset", ImplicitFeature.Move, 0, anim);
    }

    // ── Typed, data-driven TreeView<T> ───────────────────────────────────
    // Mount/Update bodies relocated to Reconciler.TemplatedTree.cs (spec 047 §14).

    private UIElement? UpdateErrorBoundary(
        ErrorBoundaryElement oldEb, ErrorBoundaryElement newEb,
        UIElement control, Action requestRerender,
        global::System.Runtime.ExceptionServices.ExceptionDispatchInfo? effectFailure = null)
    {
        if (!_errorBoundaryNodes.TryGetValue(control, out var node))
            return Mount(newEb, requestRerender);

        var wrapper = (Border)control;
        var existingChild = wrapper.Child;

        // Always retry the child on re-render (error recovery).
        Element newRendered;
        Exception? caughtEx = null;

        var record = BeginBoundaryMount();
        // See MountErrorBoundary: set once the wrapper holds the child or the fallback.
        bool settled = false;
        var previousBoundary = EnterBoundary(node, newEb, wrapper, requestRerender);
        try
        {
            // An effect inside threw after the pass (issue #1918): straight to the fallback.
            effectFailure?.Throw();
            newRendered = newEb.Child;
            var newControl = Reconcile(node.RenderedElement, newEb.Child, existingChild, requestRerender);
            if (newControl != existingChild)
                wrapper.Child = newControl;
            settled = true;
        }
        // See MountErrorBoundary: a declined RenderError.Propagate() is not caught (issue #1291).
        catch (Exception ex) when (!RenderErrorDispatch.IsPropagating(ex))
        {
            _logger?.LogWarning(ex, "ErrorBoundary caught render error during update");
            caughtEx = ex;
            if (existingChild is not null)
                Unmount(existingChild);
            // What the failed retry mounted but never attached is out of reach of that
            // Unmount; tear it down too (issue #1291). Without this every failing retry
            // leaks another set of live subscriptions and native registrations.
            _boundaryMountJournal = record.OuterJournal;
            RollBackBoundaryMount(record, existingChild);
            _currentBoundary = node.Outer;
            newRendered = newEb.Fallback(ex);
            wrapper.Child = Mount(newRendered, requestRerender);
            settled = true;
        }
        finally
        {
            ExitBoundary(node, previousBoundary);
            if (!settled && HasBoundaryMountLeftovers(record))
                RollBackDiscardedBoundaryMount(record, existingChild);
            EndBoundaryMount(record);
        }

        node.ChildElement = newEb.Child;
        node.RenderedElement = newRendered;
        node.CaughtException = caughtEx;
        node.Fallback = newEb.Fallback;

        // Spec 010 — same refresh as UpdateComponent: the wrapper survives, so its
        // back-pointer must name the current element or GetSource reports a stale line.
        SetElementTagIfNeeded(wrapper, newEb);
        return null;
    }

    private UIElement? UpdateComponent(Element oldEl, Element newEl, UIElement control, Action requestRerender)
    {
        ReconcileComponent(oldEl, newEl, control, requestRerender);
        // Spec 010 — the wrapper survives the update, so refresh the back-pointer or
        // it keeps naming the previous render's element and GetSource reports a stale
        // call site. Same hazard the skip arms handle via CallSiteChangedOnSkip.
        if (control is FrameworkElement fe)
            SetElementTagIfNeeded(fe, newEl);
        return null;
    }

    /// <summary>
    /// A same-key <c>Memo(key, …)</c> whose subtree holds a component that updated its own
    /// state or reads a changed context, or any same-key memo during a resource-refresh pass (nothing skips there, so the
    /// whole subtree is walked and its Theme.Ref values applied again; a brush the factory
    /// resolved eagerly is equal on both sides and stays as it is, as the styling guide documents).
    /// The mounted inner element is not kept, so re-run the factory — pure by contract,
    /// so its output describes what is mounted — and reconcile that output against itself.
    /// Old and new are the same instances all the way down, so every branch skips by reference
    /// except the dirty-ancestor path, which descends to the component. Nothing is compared
    /// against a different key's output, and nothing off the path is touched.
    /// </summary>
    private UIElement? UpdateKeyedMemoTowardDirtyDescendant(KeyedMemoElement memo, UIElement control, Action requestRerender)
    {
        var inner = WithWrapperKey(memo.Factory() ?? EmptyElement.Instance, memo.Key);
        return inner is EmptyElement ? null : UpdateSharedTarget(inner, inner, control, requestRerender);
    }

    /// <summary>
    /// Issue #1784: a same-key Memo that drops a property modifier hands the field to the element it
    /// wraps, which has to write its own declaration. A recorded shared edge already names that
    /// element; otherwise the factory runs once more (pure by contract, as on a resource refresh).
    /// </summary>
    private UIElement? UpdateKeyedMemoForDroppedModifiers(KeyedMemoElement oldMemo, KeyedMemoElement memo, UIElement control,
        Action requestRerender)
    {
        if (_hasModifierTargets && control.GetValue(ReactorAttached.StateProperty) is ReactorState { ModifierTargets: { } targets })
            foreach (var (parent, target) in targets)
                if (ReferenceEquals(parent, oldMemo) || ReferenceEquals(parent, memo))
                    return UpdateSharedTarget(target, target, control, requestRerender);
        return UpdateKeyedMemoTowardDirtyDescendant(memo, control, requestRerender);
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "…";


}
