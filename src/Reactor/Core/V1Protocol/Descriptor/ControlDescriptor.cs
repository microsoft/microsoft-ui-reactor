using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml;

namespace Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;

/// <summary>
/// Spec 047 §14 Phase 3 prelude (Engine A1) — post-children mount callback
/// signature for <see cref="ControlDescriptor{TElement,TControl}.AfterChildrenMount"/>.
/// Invoked by <see cref="V1HandlerAdapter{TElement,TControl}"/> after the
/// descriptor's children strategy has mounted/bound every child, so a
/// descriptor can wire events that must subscribe strictly after children-add
/// (e.g. <c>TabView.SelectionChanged</c>). Takes <see cref="MountContext"/> by
/// <c>in</c> to preserve the allocation-free ref-struct contract.
/// </summary>
public delegate void AfterChildrenMountCallback<TElement, TControl>(
    in MountContext ctx, TElement element, TControl control)
    where TElement : Element
    where TControl : FrameworkElement;

/// <summary>
/// Teardown callback signature for <see cref="ControlDescriptor{TElement,TControl}.OnUnmount"/>.
/// Invoked by <see cref="DescriptorHandler{TElement,TControl}"/> from the engine's
/// <see cref="IElementHandler{TElement,TControl}.Unmount"/> dispatch, so a descriptor can
/// invalidate control-scoped state it set up during mount — pending deferred writes, one-shot
/// lifecycle subscriptions, disposables. Takes <see cref="UnmountContext"/> by <c>in</c> to
/// preserve the allocation-free ref-struct contract.
/// </summary>
/// <remarks>
/// The engine still runs the pool reset contract afterwards; this hook is for state the reset
/// contract cannot see, such as a <c>Loaded</c> handler the descriptor attached itself.
/// </remarks>
public delegate void DescriptorUnmountCallback<TControl>(in UnmountContext ctx, TControl control)
    where TControl : FrameworkElement;

/// <summary>
/// Spec 047 §6 / §14 Phase 2 (Q1 spike) — declarative control description.
///
/// <para>A descriptor is the data-driven alternative to a hand-coded
/// <see cref="IElementHandler{TElement,TControl}"/>. Authors declare
/// property bindings (<c>OneWay</c>, <see cref="InitialOnly{TValue}"/>,
/// <see cref="Controlled{TValue,TArgs}"/>), an optional children strategy,
/// and an optional factory; the interpreter
/// (<see cref="DescriptorHandler{TElement,TControl}"/>) executes them
/// against the same v1 protocol surface a hand-coded handler would use.</para>
///
/// <para><b>Phase 2 measurement gate (§13 Q1):</b> the descriptor and the
/// hand-coded handler shapes are evaluated head-to-head on the same M1 /
/// M2 / M5 / M7 / M10 micro-benches and the L4 / L9 macros, then the §13 Q1
/// decision matrix determines which surface ships as the primary author
/// path. See <c>docs/specs/047-extensible-control-model.md</c> §13 Q1.</para>
///
/// <para><b>Echo suppression (issue #206).</b> A <c>.Controlled</c> /
/// <c>.HandCodedControlled</c> entry suppresses the echo of its own
/// programmatic write automatically — the interpreter wraps the write in the
/// public <see cref="Microsoft.UI.Reactor.Core.ReactorBinding"/> <c>WriteSuppressed</c> primitive
/// (or arms a value-diff predicate when <c>valueDiffEcho</c> is set),
/// so a framework-driven write never echoes back into the user's
/// <c>OnChanged</c> callback. Descriptor authors therefore never touch the
/// suppressor directly; hand-coded <see cref="IElementHandler{TElement,TControl}"/>
/// authors call <c>WriteSuppressed</c> themselves. See
/// <c>docs/guide/extending-reactor-controls.md</c>.</para>
///
/// <para><b>Fluent author pattern:</b>
/// <code>
/// public record ToggleSwitchElement(Optional&lt;bool&gt; IsOn = default) : Element;
///
/// public static readonly ControlDescriptor&lt;ToggleSwitchElement, ToggleSwitch&gt; Descriptor =
///     new ControlDescriptor&lt;ToggleSwitchElement, ToggleSwitch&gt;()
///         .OneWay(e => e.OnContent, (c, v) => c.OnContent = v)
///         .OneWayConditional(e => e.Header, (c, v) => c.Header = v, e => e.Header is not null)
///         .Controlled&lt;bool, RoutedEventArgs&gt;(
///             get:          e => e.IsOn,
///             set:          (c, v) => c.IsOn = v,
///             subscribe:    (fe, h) => ((ToggleSwitch)fe).Toggled += (s, e) => h(s, e),
///             unsubscribe:  (fe, h) => { /* trampoline lives for control lifetime */ },
///             callback:     e => e.OnIsOnChanged,
///             readBack:     c => c.IsOn);
/// </code></para>
/// </summary>
public sealed class ControlDescriptor<TElement, TControl>
    where TElement : Element
    where TControl : FrameworkElement, new()
{
    private readonly List<PropEntry<TElement, TControl>> _properties = new();
    private int _referenceSlotCount;

    /// <summary>Optional factory the engine invokes when the pool is empty
    /// or <see cref="PoolPolicy"/> opts out. Defaults to <c>new TControl()</c>
    /// via the <c>new()</c> constraint.</summary>
    public Func<TControl>? Factory { get; init; }

    /// <summary>Optional pool policy. When null the engine uses the default
    /// (poolable if the control type opts in via <c>PoolableTypes</c>).</summary>
    public PoolPolicy<TControl>? PoolPolicy { get; init; }

    /// <summary>Optional children strategy. Engine dispatches through it via
    /// <see cref="V1HandlerAdapter{TElement,TControl}"/> after each Mount /
    /// Update body returns. Defaults to <c>null</c> (treated as
    /// <see cref="None{TElement,TControl}"/> by the adapter).</summary>
    public ChildrenStrategy<TElement, TControl>? Children { get; set; }

    /// <summary>Spec 047 §14 Phase 3 prelude (Engine A1) — optional post-children
    /// mount hook. The interpreter (<see cref="DescriptorHandler{TElement,TControl}"/>)
    /// surfaces it through <see cref="IElementHandler{TElement,TControl}.AfterChildrenMount"/>,
    /// which the adapter invokes after every child has mounted. Use for events
    /// that must subscribe after children-add (TabView SelectionChanged), or for
    /// imperative work that must run strictly after the prop loop AND the event
    /// subscriptions (FrameElement's mount-time navigation, which would otherwise
    /// complete before its own Navigated/NavigationFailed handlers exist).
    /// Defaults to <c>null</c> (no hook). Set it from an object initializer, or —
    /// from a generated descriptor's <c>Customize</c> hook, which receives an
    /// already-constructed descriptor — via
    /// <see cref="WithAfterChildrenMount"/>.</summary>
    public AfterChildrenMountCallback<TElement, TControl>? AfterChildrenMount
    {
        get => _afterChildrenMount;
        init => _afterChildrenMount = value;
    }

    private AfterChildrenMountCallback<TElement, TControl>? _afterChildrenMount;

    /// <summary>Fluent form of <see cref="AfterChildrenMount"/>, for authors whose
    /// descriptor is already constructed by the time they can customize it (the
    /// <c>[WrapManual]</c> <c>Customize</c> hook is handed a built descriptor, so
    /// the init-only property is out of reach there).</summary>
    public ControlDescriptor<TElement, TControl> WithAfterChildrenMount(
        AfterChildrenMountCallback<TElement, TControl> callback)
    {
        _afterChildrenMount = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    /// <summary>Optional teardown hook. The interpreter
    /// (<see cref="DescriptorHandler{TElement,TControl}"/>) surfaces it through
    /// <see cref="IElementHandler{TElement,TControl}.Unmount"/>, which the engine invokes when
    /// the control leaves the tree. Use it to invalidate control-scoped state the descriptor
    /// created during mount and that the pool reset contract cannot see — a pending deferred
    /// write, a one-shot <c>Loaded</c> subscription, a disposable. Defaults to <c>null</c>
    /// (no hook). Set it from an object initializer, or — from a generated descriptor's
    /// <c>Customize</c> hook, which receives an already-constructed descriptor — via
    /// <see cref="WithUnmount"/>.
    ///
    /// <para>Not for event trampolines: those anchor to the control's lifetime by design (see
    /// the <c>unsubscribe</c> no-op contract on <see cref="Controlled{TValue,TArgs}"/>).</para>
    ///
    /// <para>Declaring this hook makes <see cref="DescriptorHandler{TElement,TControl}"/> force
    /// the control's <c>ReactorState</c> into existence at mount, because the engine's unmount
    /// dispatch is tag-gated. That costs one small allocation per mounted control of this type,
    /// so declare it only when there is real teardown to do.</para></summary>
    public DescriptorUnmountCallback<TControl>? OnUnmount
    {
        get => _onUnmount;
        init => _onUnmount = value;
    }

    private DescriptorUnmountCallback<TControl>? _onUnmount;

    /// <summary>Fluent form of <see cref="OnUnmount"/>, for authors whose descriptor is already
    /// constructed by the time they can customize it (the <c>[WrapManual]</c> <c>Customize</c>
    /// hook is handed a built descriptor, so the init-only property is out of reach there).</summary>
    public ControlDescriptor<TElement, TControl> WithUnmount(
        DescriptorUnmountCallback<TControl> callback)
    {
        _onUnmount = callback ?? throw new ArgumentNullException(nameof(callback));
        return this;
    }

    /// <summary><c>Setters</c> selector — the descriptor needs an opaque way
    /// to pull the element's <c>Action&lt;TControl&gt;[]</c> setters chain
    /// because each element subclass declares its own <c>Setters</c> property
    /// (no common base interface). Authors register
    /// <c>e =&gt; e.Setters</c>; the interpreter passes the result to
    /// <c>Reconciler.ApplySetters</c> after the property entries have run.
    /// Defaults to "no setters" if not configured.</summary>
    public Func<TElement, Action<TControl>[]>? GetSetters { get; init; }

    /// <summary>Read-only view of the property entries declared on this
    /// descriptor (in declaration order).</summary>
    public IReadOnlyList<PropEntry<TElement, TControl>> Properties => _properties;

    // ── Fluent builders ──────────────────────────────────────────────────

    /// <summary>Add a one-way property binding (write on Mount, diff-and-write
    /// on Update). Engine never subscribes to a change event for this prop.
    /// Use for control props the framework writes but the user never
    /// subscribes to (Header text, brushes, layout values).</summary>
    public ControlDescriptor<TElement, TControl> OneWay<TValue>(
        Func<TElement, TValue> get,
        Action<TControl, TValue> set,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new OneWayPropEntry<TElement, TControl, TValue>(get, set, comparer));
        return this;
    }

    /// <summary>Add a one-way property binding for an <see cref="Optional{T}"/>
    /// element value backed by a dependency property. Explicit values write via
    /// <paramref name="set"/>; unset values call <see cref="DependencyObject.ClearValue(DependencyProperty)"/>
    /// for <paramref name="dp"/> so WinUI value precedence can fall back.</summary>
    public ControlDescriptor<TElement, TControl> OneWay<TValue>(
        Func<TElement, Optional<TValue>> get,
        Action<TControl, TValue> set,
        DependencyProperty dp,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new OneWayClearValuePropEntry<TElement, TControl, TValue>(get, set, dp, comparer));
        return this;
    }

    /// <summary>Add a one-way property with a "should I write?" predicate.
    /// The write is skipped when the predicate returns false — useful for
    /// nullable props where leaving the control at its default is the
    /// intent (e.g. <c>Border.Background</c> when the element has no
    /// background set).</summary>
    public ControlDescriptor<TElement, TControl> OneWayConditional<TValue>(
        Func<TElement, TValue> get,
        Action<TControl, TValue> set,
        Func<TElement, bool> shouldWrite,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new OneWayConditionalPropEntry<TElement, TControl, TValue>(get, set, shouldWrite, comparer));
        return this;
    }

    /// <summary>Add an initial-only property binding (write on Mount, never
    /// on Update). Use for seed-only props (e.g. <c>TextBox.InitialText</c>).</summary>
    public ControlDescriptor<TElement, TControl> Initial<TValue>(
        Func<TElement, TValue> get,
        Action<TControl, TValue> set)
    {
        _properties.Add(new InitialPropEntry<TElement, TControl, TValue>(get, set));
        return this;
    }

    /// <summary>Add an initial-only property binding (write on Mount, never
    /// on Update). Use for default-value-style props where the control owns
    /// the value after its initial seed.</summary>
    public ControlDescriptor<TElement, TControl> InitialOnly<TValue>(
        Func<TElement, TValue> get,
        Action<TControl, TValue> set)
    {
        _properties.Add(new InitialOnlyPropEntry<TElement, TControl, TValue>(get, set));
        return this;
    }

    /// <summary>
    /// Add a reference property binding. The control property is written from
    /// the referenced cell at mount and whenever the cell changes.
    /// </summary>
    public ControlDescriptor<TElement, TControl> Reference<TTarget>(
        Func<TElement, Microsoft.UI.Reactor.Input.ElementRef<TTarget>?> get,
        Action<TControl, TTarget?> set)
        where TTarget : FrameworkElement
    {
        _properties.Add(new ReferencePropEntry<TElement, TControl, TTarget>(get, set, _referenceSlotCount++));
        return this;
    }

    /// <summary>
    /// CR-004 untyped reference binding: accepts an element-record slot that stores an
    /// untyped <see cref="Microsoft.UI.Reactor.Input.ElementRef"/> (so authors can supply
    /// any <c>ElementRef&lt;TConcrete&gt;</c>). The resolved target is surfaced as a
    /// <see cref="FrameworkElement"/>.
    /// </summary>
    public ControlDescriptor<TElement, TControl> Reference(
        Func<TElement, Microsoft.UI.Reactor.Input.ElementRef?> get,
        Action<TControl, FrameworkElement?> set)
    {
        _properties.Add(new UntypedReferencePropEntry<TElement, TControl>(get, set, _referenceSlotCount++));
        return this;
    }

    /// <summary>
    /// Add a list-valued reference binding. The control list is rebuilt from
    /// currently-resolved targets, preserving the author's declaration order.
    /// </summary>
    public ControlDescriptor<TElement, TControl> ReferenceList<TTarget>(
        Func<TElement, IReadOnlyList<Microsoft.UI.Reactor.Input.ElementRef<TTarget>>?> get,
        Action<TControl, IReadOnlyList<TTarget>> apply)
        where TTarget : FrameworkElement
    {
        _properties.Add(new ReferenceListPropEntry<TElement, TControl, TTarget>(get, apply, _referenceSlotCount++));
        return this;
    }

    // Spec 050 Phase 2 intentionally removes the plain-T Controlled overload.
    // Existing plain-T descriptor getters can still compile through the implicit
    // T -> Optional<T> conversion; the broad build break starts when Phase 3
    // changes element-record prop types to Optional<T>.
    /// <summary>Add a controlled (two-way) property binding. The engine
    /// writes from element state when <paramref name="get"/> returns a value
    /// and leaves the control authoritative when it returns <see cref="Optional{T}.Unset"/>;
    /// writes use echo suppression on Update. The control raises
    /// <paramref name="subscribe"/>'s event on user interaction; the trampoline
    /// invokes the element's <paramref name="callback"/> with <paramref name="readBack"/>'s value.
    ///
    /// <para><b>Callback gating:</b> if <paramref name="callback"/> returns
    /// <c>null</c> on the element passed at Mount, no subscription happens
    /// at all — mirrors the hand-coded <c>Ensure*Wiring</c> gate.</para>
    /// </summary>
    public ControlDescriptor<TElement, TControl> Controlled<TValue, TArgs>(
        Func<TElement, Optional<TValue>> get,
        Action<TControl, TValue> set,
        Action<FrameworkElement, EventHandler<TArgs>> subscribe,
        Action<FrameworkElement, EventHandler<TArgs>> unsubscribe,
        Func<TElement, Action<TValue>?> callback,
        Func<TControl, TValue> readBack,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new ControlledPropEntry<TElement, TControl, TValue, TArgs>(
            get, set, subscribe, unsubscribe, callback, readBack, comparer));
        return this;
    }

    /// <summary><c>Controlled</c> for an element whose <paramref name="callback"/> selector builds a
    /// delegate. Mount and Update ask <paramref name="hasCallback"/> instead, so the delegate is
    /// created only when the control raises its event. The two must agree on whether there is a
    /// callback.</summary>
    internal ControlDescriptor<TElement, TControl> ControlledWithCallbackGate<TValue, TArgs>(
        Func<TElement, Optional<TValue>> get,
        Action<TControl, TValue> set,
        Action<FrameworkElement, EventHandler<TArgs>> subscribe,
        Action<FrameworkElement, EventHandler<TArgs>> unsubscribe,
        Func<TElement, Action<TValue>?> callback,
        Func<TElement, bool> hasCallback,
        Func<TControl, TValue> readBack)
    {
        _properties.Add(new ControlledPropEntry<TElement, TControl, TValue, TArgs>(
            get, set, subscribe, unsubscribe, callback, readBack, comparer: null, hasCallback));
        return this;
    }

    /// <summary>§14 Phase 3 (3.0.1) — escape-hatch builder for controlled
    /// (two-way) props on a control that needs a hand-authored trampoline
    /// against a user-supplied per-control event payload
    /// (<typeparamref name="TPayload"/>). Required for multi-event controls
    /// (e.g. <c>TextBox.Text</c> alongside <c>SelectionChanged</c>) where
    /// the single-event fast-path <c>DescriptorControlledPayload</c> would
    /// collide if two controlled entries shared the same closed generic.
    ///
    /// <para>The payload type is typically reused from
    /// <c>ControlEventPayloads.cs</c> (e.g. <c>TextBoxEventPayload</c>)
    /// which already has a slot per event.
    /// <paramref name="slotIsNull"/> + <paramref name="setSlot"/> address
    /// the specific slot on the payload this entry owns;
    /// <paramref name="subscribe"/> wires the user-supplied native
    /// <typeparamref name="TDelegate"/> directly to the control's event
    /// (no <c>EventHandler&lt;TArgs&gt;</c> bridge closure).</para>
    ///
    /// <para>Mount/Update prop-write semantics are identical to
    /// <see cref="Controlled{TValue,TArgs}"/>: unset skips writes, set values
    /// perform a bare initial write and a suppressed write on control drift.
    /// Subscription is gated on <paramref name="callback"/> returning non-null
    /// on the mounted element.</para>
    ///
    /// <para><paramref name="valueDiffEcho"/> replaces the Update write's
    /// suppress-counter token with the spec 047 §8 value-diff arm, which the
    /// trampoline consumes on the next change event and which drops that event
    /// only when its readback matches the written value.
    /// <paramref name="armOnMount"/> (requires <paramref name="valueDiffEcho"/>)
    /// arms the Mount write too. Set it when the control raises its change
    /// event after the write returns (e.g. <c>RichEditBox</c>'s
    /// <c>Document.SetText</c>) and the trampoline cannot tell that echo apart
    /// on its own: the echo lands after the trampoline is wired and would
    /// otherwise reach the callback. The <paramref name="set"/> lambda stays a
    /// plain write; the entry does the arming.</para></summary>
    public ControlDescriptor<TElement, TControl> HandCodedControlled<TPayload, TValue, TDelegate>(
        Func<TElement, Optional<TValue>> get,
        Action<TControl, TValue> set,
        Func<TControl, TValue> readBack,
        Action<TControl, TDelegate> subscribe,
        Func<TElement, Action<TValue>?> callback,
        TDelegate trampoline,
        Func<TPayload, bool> slotIsNull,
        Action<TPayload, TDelegate> setSlot,
        IEqualityComparer<TValue>? comparer = null,
        bool valueDiffEcho = false,
        bool armOnMount = false)
        where TPayload : class, new()
        where TDelegate : Delegate
    {
        _properties.Add(new HandCodedControlledPropEntry<TElement, TControl, TPayload, TValue, TDelegate>(
            get, set, readBack, subscribe, callback, trampoline, slotIsNull, setSlot, comparer, valueDiffEcho, armOnMount));
        return this;
    }

    /// <summary>§14 Phase 3 (3.0.1) — escape-hatch builder for
    /// fire-and-forget control-intrinsic events that do not round-trip a DP
    /// (e.g. <c>TextBox.SelectionChanged</c>, <c>Image.ImageOpened</c>).
    /// Authors supply a per-control payload type and a native trampoline
    /// delegate; the entry wires subscription with the same payload-slot
    /// gating shape as <see cref="HandCodedControlled{TPayload,TValue,TDelegate}"/>
    /// but performs no Mount/Update prop writes.
    ///
    /// <para>Subscription is gated on <paramref name="callbackPresent"/>
    /// returning non-null — the element's callback shape can be anything
    /// (e.g. <c>Action&lt;string, int, int&gt;</c>) so the gate is checked
    /// against the untyped <c>Delegate</c>.</para></summary>
    public ControlDescriptor<TElement, TControl> HandCodedEvent<TPayload, TDelegate>(
        Action<TControl, TDelegate> subscribe,
        Func<TElement, Delegate?> callbackPresent,
        TDelegate trampoline,
        Func<TPayload, bool> slotIsNull,
        Action<TPayload, TDelegate> setSlot)
        where TPayload : class, new()
        where TDelegate : Delegate
    {
        _properties.Add(new HandCodedEventPropEntry<TElement, TControl, TPayload, TDelegate>(
            subscribe, callbackPresent, trampoline, slotIsNull, setSlot));
        return this;
    }

    /// <summary>Add a one-way property whose write may coerce a sibling
    /// controlled prop's value (e.g. <c>Slider.Minimum</c> coercing
    /// <c>Slider.Value</c>). When <paramref name="coercesController"/>
    /// returns true the write is wrapped in
    /// <c>ReactorBinding.WriteSuppressed</c> so the coercion-driven change
    /// event is dropped.
    ///
    /// <para>Declarative replacement for the imperative
    /// <c>if (ctrl.Value &lt; n.Min) WriteSuppressed(...)</c> pattern in the
    /// hand-coded <c>SliderHandler</c>. Encodes the §8 audit's
    /// "coercion-tolerance" treatment for the 8 audited coercion sites
    /// (NumberBox / Slider Min/Max etc.) as a single declarative entry.</para>
    /// </summary>
    public ControlDescriptor<TElement, TControl> CoercingOneWay<TValue>(
        Func<TElement, TValue> get,
        Action<TControl, TValue> set,
        Func<TControl, TValue, bool> coercesController,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new CoercingOneWayPropEntry<TElement, TControl, TValue>(get, set, coercesController, comparer));
        return this;
    }

    /// <summary>§14 Phase 3 finish — Engine (4). Escape hatch entry that
    /// receives <paramref name="mount"/>+(<paramref name="update"/> with
    /// BOTH old and new TElement, so the entry can express a diff the
    /// per-value get/set lambdas of <see cref="OneWayConditional{TValue}"/>
    /// can't: comparing one element field while writing a derived value
    /// elsewhere, or multi-source error context like
    /// <c>Path.PathDataString</c>'s path-markup converter/pre-built Geometry branches.
    ///
    /// <para><b>When to reach for it:</b> only when the standard entries
    /// can't express the diff or the write. Imperative entries skip the
    /// engine's value-comparer fast-path, so a misused Imperative entry
    /// re-runs on every render. The other entry shapes
    /// (<c>OneWay</c>, <see cref="OneWayConditional{TValue}"/>,
    /// <see cref="CoercingOneWay{TValue}"/>, <see cref="HandCodedControlled"/>)
    /// still cover the 95% case.</para>
    ///
    /// <para><b>Distinct from</b>
    /// <see cref="Imperative{TElement,TControl}"/> (a
    /// <see cref="ChildrenStrategy{TElement,TControl}"/> that drives the
    /// whole CHILD subtree imperatively) — this is a property-level escape
    /// hatch that participates in the normal prop loop.</para></summary>
    public ControlDescriptor<TElement, TControl> Imperative(
        Action<TControl, TElement> mount,
        Action<TControl, TElement, TElement> update)
    {
        _properties.Add(new ImperativePropEntry<TElement, TControl>(mount, update));
        return this;
    }

    /// <summary>§14 Phase 3 finish — Engine (2). Bridged variant of
    /// <see cref="Imperative"/> — the lambdas receive the
    /// <see cref="MountContext"/> / <see cref="UpdateContext"/> so they can
    /// call engine-internal helpers for bindings without owned child lifetime.
    ///
    /// <para>For a control property that shows an owned child element (optionally
    /// falling back to a string), use <see cref="ElementSlot"/>. For other bindings
    /// that own a child, use
    /// <see cref="ImperativeBridged(Action{MountContext,TControl,TElement},Action{UpdateContext,TControl,TElement,TElement},Action{UnmountContext,TControl})"/>
    /// so the mounted child also receives terminal teardown. This overload
    /// is for bindings that do not own child lifetime.</para>
    ///
    /// <para>Same no-fast-path warning as <see cref="Imperative"/> — the
    /// Update lambda runs on every render. Reach for the standard
    /// shapes when they fit.</para></summary>
    public ControlDescriptor<TElement, TControl> ImperativeBridged(
        Action<MountContext, TControl, TElement> mount,
        Action<UpdateContext, TControl, TElement, TElement> update)
    {
        _properties.Add(new ImperativeBridgedPropEntry<TElement, TControl>(mount, update));
        return this;
    }

    /// <summary>Engine-bridged entry with terminal teardown, for bindings that own a
    /// child element. A plain text-or-element slot is simpler as <see cref="ElementSlot"/>,
    /// which owns its child's lifetime for you. Unmount the child while it is still parented, then detach it.
    /// The callback runs before, and independently of, the descriptor's
    /// <see cref="OnUnmount"/> hook. Declaring this callback roots a ReactorState
    /// per control, including keyless controls without element callbacks.
    /// For example, Expander.HeaderContent owns a secondary Element child while
    /// the primary children strategy owns Content. Pair it with OneWayConditional
    /// for a string Header fallback when the Element slot is null.</summary>
    public ControlDescriptor<TElement, TControl> ImperativeBridged(
        Action<MountContext, TControl, TElement> mount,
        Action<UpdateContext, TControl, TElement, TElement> update,
        Action<UnmountContext, TControl> unmount)
    {
        _properties.Add(new ImperativeBridgedPropEntry<TElement, TControl>(mount, update, unmount));
        return this;
    }

    /// <summary>Adds an owned element slot: a control property that shows a Reactor child element,
    /// optionally falling back to a string when no element is declared. The slot mounts, reconciles
    /// and tears down its child, and releases only values it wrote. See
    /// <see cref="ElementSlotOptions{TElement,TControl}"/> for the rules.
    /// <code>
    /// descriptor.ElementSlot(new ElementSlotOptions&lt;MyElement, MyControl&gt;
    /// {
    ///     GetChild    = static e =&gt; e.HeaderContent,
    ///     GetText     = static e =&gt; e.Header,
    ///     GetProperty = static () =&gt; MyControl.HeaderProperty,
    ///     Write       = static (c, v) =&gt; c.Header = v,
    /// });
    /// </code>
    /// <para>The <c>[WrapElementSlot]</c> generator emits this call. A control only pays for what
    /// its slot uses: an attached property holding the slot's own child, and another holding the
    /// value to give back, each written only when there is one. Declare <see cref="Factory"/> or
    /// <see cref="PoolPolicy"/> before calling this (both are init-only, so an object initializer
    /// always does).</para></summary>
    public ControlDescriptor<TElement, TControl> ElementSlot(ElementSlotOptions<TElement, TControl> options)
    {
        _properties.Add(new ElementSlotPropEntry<TElement, TControl>(
            options, reactorCreatesControl: Factory is null && PoolPolicy is null));
        return this;
    }

    /// <summary>§14 Phase 3-final — engine-bridged one-way property. Same
    /// diff-and-write contract as <see cref="OneWayConditional{TValue}"/>,
    /// but the set lambda receives the <see cref="Reconciler"/> and the
    /// rerender callback so it can call engine-internal helpers. For a
    /// binding that must see the previous value too, use
    /// <see cref="ImperativeBridged(Action{MountContext, TControl, TElement}, Action{UpdateContext, TControl, TElement, TElement})"/>.</summary>
    public ControlDescriptor<TElement, TControl> OneWayBridged<TValue>(
        Func<TElement, TValue> get,
        OneWayBridgedSetter<TControl, TValue> set,
        Func<TElement, bool> shouldWrite,
        IEqualityComparer<TValue>? comparer = null)
    {
        _properties.Add(new OneWayBridgedPropEntry<TElement, TControl, TValue>(get, set, shouldWrite, comparer));
        return this;
    }

    /// <summary>§14 Phase 3-final — <c>.Immediate</c> entry. Pure subscription
    /// wiring for the "observed-DP callback + Loaded → inner template-part
    /// trampoline" pattern. The control's primary DP round-trip stays on a
    /// sibling <c>.HandCodedControlled</c> entry. See
    /// <see cref="ImmediatePropEntry{TElement,TControl,TPayload}"/> for the
    /// shape contract (NumberBox is the canonical proof point). Pass
    /// <paramref name="loadedHook"/> as <c>null</c> when the DP observation is
    /// the whole subscription and there is no template part to walk.</summary>
    public ControlDescriptor<TElement, TControl> Immediate<TPayload>(
        Func<TElement, Delegate?> callbackGate,
        Microsoft.UI.Xaml.DependencyProperty observeProperty,
        Microsoft.UI.Xaml.DependencyPropertyChangedCallback observeCallback,
        Func<TPayload, bool> observeSlotIsNull,
        Action<TPayload, Microsoft.UI.Xaml.DependencyPropertyChangedCallback> setObserveSlot,
        Microsoft.UI.Xaml.RoutedEventHandler? loadedHook)
        where TPayload : class, new()
    {
        _properties.Add(new ImmediatePropEntry<TElement, TControl, TPayload>(
            callbackGate, observeProperty, observeCallback,
            observeSlotIsNull, setObserveSlot, loadedHook));
        return this;
    }

    /// <summary>§14 Phase 3-final — <c>.CollectionDiffControlled</c>. Two-way
    /// bound prop whose value is an <see cref="IReadOnlyList{TItem}"/> on the
    /// element side and an <c>IList&lt;TItem&gt;</c> on the control side.
    /// Each Update applies a keyed hash-set diff and emits per-element
    /// <c>Add</c>/<c>Remove</c> ops inside
    /// <c>ChangeEchoSuppressor.BeginSuppress</c>. Used by CalendarView for
    /// <c>SelectedDates</c>; reusable for any control with a typed
    /// <c>IObservableVector&lt;T&gt;</c> two-way slot.</summary>
    public ControlDescriptor<TElement, TControl> CollectionDiffControlled<TPayload, TItem, TKey, TDelegate>(
        Func<TElement, IReadOnlyList<TItem>> get,
        Func<TControl, IList<TItem>> getVector,
        Func<TItem, TKey> key,
        Action<TControl, TDelegate> subscribe,
        Func<TElement, Delegate?> callbackPresent,
        TDelegate trampoline,
        Func<TPayload, bool> slotIsNull,
        Action<TPayload, TDelegate> setSlot,
        IEqualityComparer<TKey>? keyComparer = null)
        where TPayload : class, new()
        where TKey : notnull
        where TDelegate : Delegate
    {
        _properties.Add(new CollectionDiffControlledPropEntry<TElement, TControl, TPayload, TItem, TKey, TDelegate>(
            get, getVector, key, subscribe, callbackPresent, trampoline, slotIsNull, setSlot, keyComparer));
        return this;
    }
}
