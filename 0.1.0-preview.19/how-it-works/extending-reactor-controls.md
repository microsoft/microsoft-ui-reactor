---
title: "Extending Reactor with Native Controls"
description: "How to wrap a native Windows control as a Reactor element — a third-party WinUI control, a custom Control subclass, or an existing WinUI control that the built-in catalog has not yet covered."
sidebar:
  label: "Extending Reactor controls"
---

Microsoft.UI.Reactor (Reactor) ships handlers for the built-in WinUI
control gallery, but the protocol that drives them is the same surface
authors use to add their own native controls. The contract you wire
up — an immutable element record, a descriptor or hand-coded handler,
and a factory holder whose static constructor registers the handler
with the global [`ControlRegistry`](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#registration) — gives a custom control
the same lifecycle, the same diff-and-write efficiency, the same pool
reuse, and the same echo-safe two-way binding as `Button`,
[`TextBox`](/microsoft-ui-reactor/0.1.0-preview.19/controls/forms), and `TabView`. The factory holder pattern is
[trim-clean by construction](#step-6-wrap-the-constructor-in-a-factory-holder-then-use-it):
if the app never calls the factory, the handler and the underlying
WinUI control type are unreachable and NativeAOT publishing drops both.
This page is the cookbook for that flow. By the end you will have
added a `StarMeter` element to a Reactor app, wired it to WinUI's
`RatingControl`, and matched the built-in performance bar without
writing a line of imperative interpreter code. Read the reference
companion [The Control Reconciler Protocol](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol)
for the model the steps here plug into.

The walk-through ports `Microsoft.UI.Xaml.Controls.RatingControl` end-to-end
so the shape of every step is concrete; the patterns transfer to anything
that descends from `FrameworkElement`. Cross-reference the built-in
descriptors in `src/Reactor/Core/V1Protocol/Descriptor/Descriptors/` as you
adapt the example — they are the production examples of every shape this
page mentions.

## The four-step playbook [#the-four-step-playbook]

The whole flow is four steps, plus an optional fifth for control
families that need a derived-type registration. The same four steps
cover every leaf control in the built-in catalog; do them in the
listed order — the factory holder in Step 3 *must* exist before
Step 4 can use the element, because that holder's class-init is what
registers the handler.

| Step | What you write | Where it lives |
|---|---|---|
| 1 | An `Element` record subclass with one field per prop and one field per event callback, primary constructor `internal` so callers must reach it through the factory | App code, next to the component that uses it |
| 2 | A `ControlDescriptor<TElement, TControl>` (or `IElementHandler<TElement, TControl>`) wiring each field to a WinUI property or event | A `static class` in the same file or a sibling |
| 3 | A `public static class` factory holder whose **static constructor** calls `ControlRegistry.Register<TElement, TControl>(static () => new MyHandler())` and whose `Of(...)` method is the sole construction path for the element | Co-located with the element record |
| 4 | A component that calls `MyControl.Of(...)` like any other factory in the [DSL](/microsoft-ui-reactor/0.1.0-preview.19/controls) | Anywhere — usage shape is up to you |

A fifth step — `ControlRegistry.RegisterForDerivedTypes` against a
non-generic intermediate base — lets one registration catch every
closed-T variant of a generic element family. It is what the typed
templated-list ports use; you only need it if you are adding a
similar family.

> **Caveat:** **Why a factory holder, not a manual `Register` call at startup?** The
> `static` keyword on the lambda in Step 3 is mandatory, and the
> holder's class-init being the registration trigger is what makes the
> control trim-clean under NativeAOT publishing (see
> [Step 6 — Wrap the constructor in a factory holder, then use it](#step-6-wrap-the-constructor-in-a-factory-holder-then-use-it)).
> If no component ever calls `StarMeter.Of(...)`, the holder is
> unreachable; the trimmer follows that unreachability through the
> cctor to the handler class and the WinUI control type, and removes
> all three from the published binary. A manual
> `reconciler.RegisterHandler<...>` call at app bootstrap roots every
> custom control unconditionally and defeats that story — it is
> documented in [The Control Reconciler Protocol](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#registration)
> as the explicit-override escape hatch for tests and host substitution,
> not the standard authoring path.

## Step 1 — Define the Element record [#step-1-define-the-element-record]

```csharp
// An Element subclass with one controlled prop (Value), three one-way
// props (MaxRating, Caption, IsClearEnabled), and one callback (OnValueChanged).
// Controlled props use Optional<T>: Unset means the WinUI control owns the value.
// Records give the reconciler value-equality for free — two StarMeterElement
// instances with identical fields compare equal and Update becomes a no-op.
//
// The primary constructor is `internal` (spec 048 §6 construction discipline):
// external callers cannot `new StarMeterElement(...)` directly, so the only
// reachable construction path is `StarMeter.Of(...)` below — whose class-init
// installs the global handler registration. Init properties stay `public` so
// `Of(...)` and its callers can configure the optional fields, and `with`
// expressions still work across the assembly boundary.
public sealed record StarMeterElement : Element
{
    public Optional<double> Value { get; init; } = Optional<double>.Unset;
    public int MaxRating { get; init; } = 5;
    public string? Caption { get; init; }
    public bool IsClearEnabled { get; init; } = true;
    public System.Action<double>? OnValueChanged { get; init; }

    internal StarMeterElement(Optional<double> value, System.Action<double>? onValueChanged = null)
    {
        Value = value;
        OnValueChanged = onValueChanged;
    }
}
```

The record encodes everything the element exposes — controlled props,
one-way props, the optional caption, and the user's
`OnValueChanged` callback. The choice of `record` matters: the
reconciler diffs elements with value equality, so two
`StarMeterElement` instances with identical fields compare equal and
the descriptor's Update path becomes a no-op. Reach for `record class`
when the element will be created millions of times per second (so the
sealed-record allocation is the dominant cost); reach for `record
struct` only after profiling shows the heap pressure matters — most
custom controls are well-served by the default sealed-record shape.

The primary constructor is `internal` on purpose: it closes off
`new StarMeterElement(...)` from outside the assembly that owns the
element, leaving `StarMeter.Of(...)` (Step 6) as the sole external
construction path. That is the *construction discipline* spec 048 §6
requires for the [factory-holder trim story](#step-6-wrap-the-constructor-in-a-factory-holder-then-use-it)
to hold — if external callers could bypass `Of`, the holder's class-
init would not be guaranteed to run and the global registration could
be missing when the element reached the reconciler. Init properties
stay `public` so `Of(...)` (and `with` expressions for downstream
authors) can configure the optional fields across the assembly
boundary.

The fields below are the only thing your component author touches.
Every named property maps to one descriptor entry in Step 2.

| Field | Kind | Why |
|---|---|---|
| `Value` | controlled `Optional<double>` | `HasValue` means Reactor force-asserts the value; `Unset` means the WinUI control owns it. |
| `MaxRating` | one-way `int` | Driven by the element, never edited on the WinUI side. |
| `Caption` | optional one-way `string?` | Demo uses an explicit skip predicate; DP-backed fallbacks should prefer `Optional<T>` + `dp:`. |
| `IsClearEnabled` | one-way `bool` | Same as MaxRating — declarative knob. |
| `OnValueChanged` | callback `Action<double>?` | Subscribes only when non-null; the descriptor gates the trampoline on it. |

Inherit from `Element` (not `FrameworkElement`, not `Control`) — this
is the Reactor record, not the WinUI control. The built-in fluent
modifier chain (`.Width(...)`, `.Margin(...)`, `.Foreground(...)`)
applies to the built-in element types it was authored against; a
custom element does not get those modifiers for free. Authors who
want chainable modifiers on their own element add an
`Action<TControl>[] Setters` field and an extension-method namespace
that appends to it, then point the descriptor's `GetSetters` selector
at the field. The
[Modifier System](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/modifier-system) page walks through the chain
shape; keeping the demo focused, the cookbook below omits it.

## Step 2 — Choose a shape (descriptor vs hand-coded) [#step-2-choose-a-shape-descriptor-vs-hand-coded]

Reactor's handler protocol has two surfaces — declarative
([`ControlDescriptor`](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#descriptors-declarative-handlers))
and imperative
([`IElementHandler`](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#the-handler-contract)) — that
land on the same dispatch table. New controls should default to a
descriptor; reach for a hand-coded handler only when the descriptor
escape hatches (`.Imperative`, `.HandCoded…`) still cannot express
the diff.

| Use a descriptor when | Reach for a hand-coded handler when |
|---|---|
| Props map 1:1 to WinUI properties, or jointly through a tuple `get` | Mount has irreducible imperative logic (template-part lookups via `OnApplyTemplate`, multi-control composition) |
| Events follow `subscribe(handler) ↔ readBack(control)` | Events route through non-CLR shapes (raw routed events, native callbacks) |
| The control fits one of the standard `ChildrenStrategy` shapes | The control has a children-realization model the strategy set does not cover (custom virtualization, mixed item types per slot) |
| You want the next reader to skim the spec, not the code | You are wrapping a control whose contract the framework cannot yet express declaratively, and adding a new entry shape would not pay back |

Every built-in port in `src/Reactor/Core/V1Protocol/Descriptor/Descriptors/`
is a descriptor. The few hand-coded `IElementHandler` implementations
in `src/Reactor/Core/V1Protocol/Handlers/` are the ones whose diff
shape genuinely does not fit a declarative entry list — read them as
the bar for "complicated enough to write by hand."

## Step 3 — Wire props [#step-3-wire-props]

```csharp
public static class StarMeterDescriptor
{
    public static readonly ControlDescriptor<StarMeterElement, WinUI.RatingControl> Descriptor =
        new ControlDescriptor<StarMeterElement, WinUI.RatingControl>
        {
            // Leaf control — no children. (See ChildrenStrategy survey for
            // the other shapes: SingleContent, Panel, NamedSlots, ItemsHost…)
            Children = new None<StarMeterElement, WinUI.RatingControl>(),
        }
        // OneWay props: written on Mount, diff-and-written on Update.
        .OneWay(
            get: static e => e.MaxRating,
            set: static (c, v) => c.MaxRating = v)
        .OneWay(
            get: static e => e.IsClearEnabled,
            set: static (c, v) => c.IsClearEnabled = v)
        // OneWayConditional skips the write when the predicate is false —
        // leaves Caption at the control's default for elements that didn't
        // supply one, rather than forcing it to null and losing a style.
        .OneWayConditional(
            get:         static e => e.Caption,
            set:         static (c, v) => c.Caption = v!,
            shouldWrite: static e => e.Caption is not null)
        // Controlled is the two-way binding shape. Its get lambda returns
        // Optional<double>: Unset skips framework writes so the control owns
        // the value; HasValue force-asserts on Mount and Update with echo
        // suppression, then forwards user input through OnValueChanged.
        // Subscription is gated on the callback being non-null.
        .Controlled<double, object>(
            get:         static e => e.Value,
            set:         static (c, v) => c.Value = v,
            subscribe:   static (fe, h) => ((WinUI.RatingControl)fe).ValueChanged += (s, e) => h(s, e!),
            unsubscribe: static (fe, h) => { /* trampoline anchored for control lifetime */ },
            callback:    static e => e.OnValueChanged,
            readBack:    static c => c.Value);

    // The thin `new()`-able handler subclass that the `static` lambda in
    // StarMeter's cctor instantiates. Subclassing DescriptorHandler keeps
    // the descriptor accessible *only* through this handler — the trimmer
    // can drop both if the StarMeter factory is never called.
    internal sealed class Handler : DescriptorHandler<StarMeterElement, WinUI.RatingControl>
    {
        public Handler() : base(StarMeterDescriptor.Descriptor) { }
    }
}
```

Each fluent builder call adds one
[`PropEntry`](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#propentry-shapes-the-prop-binding-vocabulary)
to the descriptor. The interpreter iterates them in declaration order
during Mount and Update. The descriptor above uses three of the
common shapes:

`.OneWay(get, set)` — `MaxRating` and `IsClearEnabled`. The
interpreter writes the value at Mount; on Update it compares the old
element's value against the new and writes only when the values
differ. Use this for **always-write props with no callback**: the
element is authoritative and there is no user edit channel to echo.
The default comparer is `EqualityComparer<TValue>.Default`; pass an
explicit comparer to the optional `comparer` parameter for
floating-point tolerance or custom-type equality.

`.OneWay(get, set, dp:)` — the DP-backed fallback channel. When the
`get` lambda returns `Optional<T>`, `HasValue` writes through `set`
and `Unset` calls `ClearValue(dp)`, releasing the local value so
WinUI's style / template / inherited / default precedence chain can
win. Use this when the authoring question is **one-way with WinUI
fallback** (for example, a themeable brush). If there is no DP or the
predicate is not a simple set-vs-unset choice, keep
`.OneWayConditional(get, set, shouldWrite)` as the explicit skip-write
shape.

`.InitialOnly(get, set)` — the mount-only channel. It writes once at
Mount and never on Update, the same role React's `defaultValue` plays
for uncontrolled inputs. Use it for props that seed a control and then
must hand authority to WinUI forever.

`.Controlled<TValue, TArgs>(...)` — `Value`. Controlled props always
use an `Optional<TValue>` element field and an Optional-returning
`get:` lambda. `Unset` returns early on Mount and Update, meaning the
WinUI control owns the value; `HasValue` force-asserts the element's
value (bare on Mount, echo-suppressed on Update) and user interaction
round-trips through the callback. This is Reactor's C# equivalent of
React's controlled-input split: React can tell `<input>` from
`<input value={x}>` because JSX preserves prop omission, while C#
records cannot distinguish an omitted property from a property set to
its default. `Optional<T>` supplies that missing bit.

Decision tree for descriptor authors:

| Intent | Element prop type | Builder |
|---|---|---|
| Controlled with user authority | `Optional<T>` | `.Controlled(...)` / `.HandCodedControlled(...)` |
| One-way with WinUI fallback | `Optional<T>` | `.OneWay(get, set, dp: SomeControl.SomeProperty)` |
| Mount-only seed | `T` | `.InitialOnly(get, set)` |
| Always write, no callback | `T` | `.OneWay(get, set)` |
| Reference to another realized element | `ElementRef<TTarget>?` | `.Reference<TTarget>(get, set)` |
| Ordered references to several elements | `IReadOnlyList<ElementRef<TTarget>>?` | `.ReferenceList<TTarget>(get, apply)` |

### Values the native control mutates on its own [#values-the-native-control-mutates-on-its-own]

Some control properties are written by the control itself in response to
the user, not just by Reactor: `InfoBar.IsOpen` flips to `false` when the
user clicks the bar's close button, `TeachingTip.IsOpen` flips on a light
dismiss, `SplitView.IsPaneOpen` and `NavigationView.IsPaneOpen` flip on a
light dismiss or an adaptive display-mode change. Reactor's diff compares
the **old element to the new element**, never the live control, so after
one of those native writes the declared value and the control's value
disagree — and nothing re-reconciles them.

That is deliberate. Such a value is **edge-triggered**: the element
declares a *transition*, not a mirror. Reactor writes the control only
when the declared value *changes*, so a re-render that declares the same
value again is a no-op and the user's dismissal stands.

```csharp
var (showBanner, setShowBanner) = UseState(true);

return VStack(
    InfoBar("Saved", "Your changes were saved.").IsClosable() with
    {
        IsOpen  = showBanner,
        // Without this the dismissal never reaches app state, so a later
        // `setShowBanner(true)` is a no-op — it is already true.
        OnClosed = () => setShowBanner(false),
    },
    Button("Show again", () => setShowBanner(true)));
```

Wiring the change callback is what makes the value recoverable: the
dismissal drives the declared value down to `false`, and the later
`false → true` transition is a real edge that re-opens the control.

`OnClosed` also has a fluent form — `.Closed(() => setShowBanner(false))` —
which composes with the rest of the chain when you are not already using a
`with` expression for `IsOpen`. The equivalent hooks on the other three are
`SplitView` / `NavigationView`'s `OnPaneOpenChanged` and `TeachingTip`'s
`OnClosed`.

The alternative — re-asserting the declared value against the live
control on every render — is deliberately **not** what these four do. It
would make a control the user cannot dismiss: `InfoBarElement.IsOpen`,
`SplitViewElement.IsPaneOpen` and `NavigationViewElement.IsPaneOpen` all
default to `true`, so any of them written without a change callback would
snap back open on the next unrelated re-render.

Re-asserting is safe only when the element cannot silently claim
authority it was never given. Two built-ins do re-assert, and both clear
that bar: `Expander.IsExpanded` is an `Optional<bool>` whose *unset*
value means "the control owns this", so the element only wins when the
author explicitly declared it; `Popup.IsOpen` defaults to `false`, which
is also the value a light-dismissed popup rests at, so the re-assert is a
no-op in the direction that would otherwise fight the user.

So, when wrapping a control of your own with a self-mutating property:

- **Default to edge-triggered** — `.OneWay(get, set)` plus the control's
  change event surfaced as a callback on the element record, so callers
  have a sync channel. This is always safe.
- **Only re-assert against the live control** if authority is opt-in
  (an `Optional<T>` prop, unset by default) or the element's default
  equals the value the control rests at after the user acts. A plain
  `bool` defaulting to the "showing" state fails both tests.

#### Mount is not an edge — and a few controls need parenting first [#mount-is-not-an-edge-and-a-few-controls-need-parenting-first]

Edge semantics describe the *steady state*. At mount there is no previous
element, so the declared value is always written. What can still go wrong
is *when*: Reactor configures a control fully before its parent takes it,
and a handful of WinUI controls quietly discard a state change made while
they are unparented.

`TeachingTip` is the built-in that does. An unparented tip holds a pending
open only while nothing else is written to it, and a mount always writes
something afterwards — later prop entries, setters, content slots, common
modifiers. Ordering the entry last does not help, because most of those
writes happen outside the descriptor. So its `IsOpen` entry defers a
mount-time `true` to the control's `Loaded` event, the first moment the
tip is parented into a live tree and an open is guaranteed to stick (issue
949). Post-mount edges are unaffected: by then the control is loaded and
the write goes straight through.

If a control you are wrapping only presents once it is in a live tree, use
the same shape — an `.Imperative` entry that defers to `Loaded`, paired
with `.WithUnmount(...)` so the pending write is dropped if the control
leaves the tree first, and a falling edge that arrives meanwhile disarms
it — rather than trusting mount ordering.

`.WithUnmount(...)` is the descriptor's teardown seam in general: the
engine already dispatched unmount to hand-coded handlers, and this
surfaces the same hook to descriptor authors. Reach for it only for state
the pool reset contract cannot see — a pending deferred write, a one-shot
lifecycle subscription, a disposable. It is explicitly *not* for event
trampolines, which anchor to the control's lifetime by design.

### Reference properties [#reference-properties]

Use reference entries when a native control property points at another
realized `FrameworkElement`: `TeachingTip.Target`, relationship
properties such as automation `LabeledBy`, or custom owner/source slots
on a control. The element record stores an `ElementRef<TTarget>` (or an
ordered list of them). The descriptor declares the edge:

```csharp
descriptor.Reference<FrameworkElement>(
    get: static e => e.Target,
    set: static (c, target) => c.Target = target);

descriptor.ReferenceList<FrameworkElement>(
    get: static e => e.Related,
    apply: static (c, targets) =>
    {
        c.Related.Clear();
        foreach (var target in targets)
            c.Related.Add(target);
    });
```

`.Reference` writes the current target on mount, subscribes to the
cell, and rewrites the property when the target mounts later or
unmounts. `.ReferenceList` rebuilds the target list in author
declaration order and omits unresolved cells. Hand-coded handlers use
`binding.Reference` / `binding.ReferenceList` for the same edge when no
descriptor entry can express the control. **D1 rule:** do not read
`ref.Current` inside a handler and assign it to a reference property;
that is only a snapshot and breaks late binding and clear-on-unmount.
`REACTOR_REF_001` steers that anti-pattern back to a reactive edge.

> **Caveat:** For reference-type optionals, the implicit conversion is deliberate
> but easy to misread: `with { Background = null }` for an
> `Optional<Brush>` property becomes `Optional<Brush>.Of(null)` — an explicit
> force-assert of `null` — **not** `Optional<Brush>.Unset`. Write
> `Optional<Brush>.Unset` when the control should own the value.

The `subscribe` lambda's shape is `(FrameworkElement,
EventHandler<TArgs>) → void`; the engine boxes the control identity
through `FrameworkElement` to keep the entry generic across closed-T
tuples. `TArgs` is whatever the WinUI event carries — for
`RatingControl.ValueChanged` the args type is `object` because WinUI
authors the event with `TypedEventHandler<RatingControl, object>`.
Subscription is **gated on `callback` returning non-null** — if the
element doesn't carry `OnValueChanged`, no trampoline is wired and the
dispatch cost for that prop stays at zero.

> **Caveat:** The `unsubscribe` lambda is intentionally a no-op body — descriptor
> trampolines anchor to the control's lifetime, not the element's. The
> control returns to the pool, the pool reset contract clears the
> trampoline slot on the typed event-payload box, and the next Mount
> finds an empty slot and re-subscribes. Writing a real unsubscribe
> into the lambda double-frees the subscription when the control pools
> and is the most common source of "the event stops firing after a
> re-render" bugs. If your control genuinely needs explicit teardown on
> unmount — a pending deferred write, a one-shot lifecycle subscription,
> a disposable — declare `.WithUnmount(...)` on the descriptor. Reach for
> a hand-coded `IElementHandler.Unmount` only when you also need to
> control the unmount disposition or to see the element.

## Step 4 — Wire events (the non-DP case) [#step-4-wire-events-the-non-dp-case]

`StarMeterElement.Value` is bound to a property and an event together,
so it uses the `.Controlled` shape above. Events that **do not**
round-trip a DP — `Button.Click`, `Image.ImageOpened`,
`TextBox.SelectionChanged` — use a sibling builder:

| Builder | Use when |
|---|---|
| `.HandCodedEvent<TPayload, TDelegate>(subscribe, callbackPresent, trampoline, slotIsNull, setSlot)` | Fire-and-forget event with no associated DP. The `trampoline` is a `static` delegate that closes over no per-instance state; per-control state goes on the `TPayload` slot. |
| `binding.OnCustomEvent<TArgs>(subscribe, unsubscribe, handler)` inside a hand-coded handler | When you have already chosen the hand-coded shape and want the simpler closure-based trampoline. Allocates a closure per Mount instead of reusing a static delegate. |

The `ButtonDescriptor` source (in
`src/Reactor/Core/V1Protocol/Descriptor/Descriptors/ButtonDescriptor.cs`)
is the canonical example of `.HandCodedEvent` — including the
short-circuit for `IsDisabledFocusable` and the
`Reconciler.GetElementTag` tag refresh.

A control that takes a Reactor `Command` binds it like `Button(Command)` with
the public `CommandBindings` helpers: gate the click subscription on
`CommandBindings.EffectiveCallback(el.OnClick, el.Command)`, have the trampoline
call `OnClick` when present and otherwise `CommandBindings.Invoke(command)` when
`command.IsEnabled`, and add `.BindCommand(static e => e.Command)` for the enabled
state, tooltip, accelerator and access key. Pass `applyDescription: false` when
the control already shows the description. Wrappers generated with
`[GenerateReactorWrapper]` emit exactly this for `ButtonBase`-derived controls.

## Step 5 — Declare a child strategy [#step-5-declare-a-child-strategy]

`StarMeterElement` is a leaf, so the descriptor declares
`Children = new None<…>()`. The dispatch surface is the same as the
[ChildrenStrategy survey](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#children-strategies); the
right strategy is whichever matches your WinUI control's structural
contract:

| Your WinUI control's child shape | Strategy |
|---|---|
| No children | `None` |
| One `Content` / `Child` slot | `SingleContent(GetChild, SetChild) { GetCurrentChild = … }` |
| `Children` collection on a `Panel` | `Panel(GetChildren, GetCollection)` |
| Named slots (`Header`, `Content`, `Footer`) | `NamedSlots([NamedSlot("Header", …), …])` |
| Flat items collection (`Items`) of values or pre-built elements | `ItemsHost(GetItems, GetCollection)` |
| Typed templated list with keyed reconcile | `TemplatedItems<TItem, TElement, TControl>(GetItems, KeySelector, BuildItemView)` |
| Hierarchical tree | `TreeChildren(GetNodes)` |
| Tabs / pivots with per-item containers | `TabItemsHost(GetItems, GetCollection, GetContent, CreateContainer)` |

For a writable managed `IList<object> Items` sink, also supply
`ItemsHost.SetCollection = static (c, items) => c.Items = items` so a
non-notifying list becomes an observable collection at mount. Generated
wrappers provide this automatically. Element items reconcile incrementally
and preserve keyed control identity; see
[Dynamic flat items](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#dynamic-flat-items).
A secondary Element slot, or a `Content` that takes either a string or an
element, is an `.ElementSlot(options)` entry; `[WrapElementSlot]` and
inferred slots generate it. Reactor owns the child's lifetime: it mounts and
reconciles it, tears it down on removal or unmount, and releases only values
the slot wrote. Setters run after it, so a `.Set(...)` that writes the same
property wins. An undeclared slot leaves the control's constructor default
untouched, and a slot on a dependency property puts back the local value it
found (such as a constructor default) when it releases. For any other
secondary binding that owns a child, use
`.ImperativeBridged(mount, update, unmount)` and unmount the child while it
is still parented, then detach it.

The standard strategies cover everything in the built-in catalog. The
`Imperative<TElement, TControl>` escape hatch exists for the case
where none of them fit — for example, a control whose children live
on three different non-collection properties that must reconcile
together. Reach for it last; you give up the engine's keyed reconcile
and lose descendant component state across re-renders that touch the
imperative slot. The engine cannot see imperative slots, so set the
strategy's `Unmount` to tear down the children `Reconcile` mounted.
A control without an element tag skips that callback and is torn down
by the engine's generic child walk instead, so keep owned children
where that walk finds them (a `ContentControl`'s `Content`, a panel's
`Children`). That walk also tears down and pools anything else in those
slots, so when a slot can hold UI the handler does not own, tag the
control with `Reconciler.SetElementTag` to keep the callback in charge.
The same holds for context: when a provider changes above a component
that skips its render, Reactor looks for consumers through the standard
strategies, `.ElementSlot` and that generic walk, so a consumer in an
`Imperative` or `.ImperativeBridged` slot anywhere else keeps the old
value until its control is updated for another reason. A `SingleContent`
or `NamedSlot` without `GetCurrentChild` can't be read back either: only
that walk finds its child, for context and for teardown, so set it unless
the slot is one that walk reaches.

## Step 6 — Wrap the constructor in a factory holder, then use it [#step-6-wrap-the-constructor-in-a-factory-holder-then-use-it]

```csharp
// Spec 048 §6 Pattern A — the factory holder *is* the registration trigger.
// The static cctor runs the first time any member of `StarMeter` is touched
// (CLR-guaranteed precise-init), which means the global ControlRegistry
// entry is in place before the first Of() call returns its element.
//
// The `static` keyword on the lambda is MANDATORY (not stylistic): it
// guarantees the delegate is cached in a static field (one allocation,
// ever) and captures nothing. A non-static lambda compiles but allocates
// a closure per Register call AND defeats the trimmer's ability to follow
// the holder→handler→control chain. The static lambda is what makes
// Pattern A trim-clean.
public static class StarMeter
{
    static StarMeter() =>
        ControlRegistry.Register<StarMeterElement, WinUI.RatingControl>(
            static () => new StarMeterDescriptor.Handler());

    // Sole construction path for StarMeterElement (spec §6 construction
    // discipline). Calling Of() guarantees the handler is registered before
    // the returned element is mounted — the cctor above runs before any
    // member of this type, including Of, can be invoked.
    public static StarMeterElement Of(
        double value,
        System.Action<double>? onValueChanged = null,
        int maxRating = 5,
        string? caption = null,
        bool isClearEnabled = true) =>
        Of(Optional<double>.Of(value), onValueChanged, maxRating, caption, isClearEnabled);

    public static StarMeterElement Of(
        Optional<double> value,
        System.Action<double>? onValueChanged = null,
        int maxRating = 5,
        string? caption = null,
        bool isClearEnabled = true) =>
        new(value, onValueChanged)
        {
            MaxRating = maxRating,
            Caption = caption,
            IsClearEnabled = isClearEnabled,
        };
}
```

The `StarMeter` holder is the bridge between your descriptor and the
runtime. The CLR's precise-initialization rules guarantee its static
constructor runs exactly once, immediately before the first member
access — which means the global
[`ControlRegistry.Register`](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#registration)
call lands before `StarMeter.Of(...)` can return. No app bootstrap
code is involved; the registration is co-located with the only
construction path for the element. Multiple components calling
`StarMeter.Of(...)` from different threads are safe — the CLR
serializes class init.

The `static` keyword on the lambda passed to `ControlRegistry.Register`
is **mandatory, not stylistic**:

- A `static` lambda is cached in a compiler-generated static field —
  one delegate allocation, ever, no matter how many times the cctor
  runs (which is one).
- A `static` lambda captures nothing (a capture is a compile error),
  so the trimmer can prove the handler factory does not hold a
  reference to anything outside `MyHandler` itself. That is what lets
  the trimmer drop the entire holder → handler → control chain when
  `StarMeter` is unreachable.
- A non-`static` lambda compiles, allocates a closure object per
  `Register` call, *and* roots whatever it captures (typically
  `this`) — which on a static cctor is nothing useful, but the
  trimmer treats the closure as a generic reference that may hold
  arbitrary types. See
  [Common Mistakes — Passing a non-static lambda to ControlRegistry.Register](#common-mistakes).

```csharp
class ExtendingApp : Component
{
    public override Element Render()
    {
        var (rating, setRating) = UseState(3.5);

        return VStack(16,
            TextBlock("StarMeter — custom element wrapping WinUI RatingControl")
                .FontSize(14).SemiBold(),

            // StarMeter.Of(...) is the sole construction path: it returns a
            // StarMeterElement AND ensures (via its cctor) that the global
            // ControlRegistry has the handler. No reconciler.RegisterHandler
            // call lives anywhere in this app.
            StarMeter.Of(rating, setRating, caption: "Rate this page"),

            TextBlock($"current rating: {rating:0.0}"),

            HStack(8,
                Button("Reset", () => setRating(0)),
                Button("5 stars", () => setRating(5)))
        ).Padding(20);
    }
}
```

![Custom StarMeter element rendered alongside built-in Reactor controls](/microsoft-ui-reactor/0.1.0-preview.19/images/extending-reactor-controls/star-meter.png)

That is the entire path from `setRating(5)` to a frame. The component
calls `StarMeter.Of(rating, setRating, ...)`; the holder's class-init
has already run, so the global `ControlRegistry` carries the entry
for `StarMeterElement`; the reconciler walks the new element tree,
the registered descriptor handler is invoked for `StarMeterElement`,
the interpreter diffs against the previous element (only `Value`
changed), writes through `WriteSuppressed`, the trampoline drains the
suppress counter on the next echo, and the loop ends with the control
at 5 stars. The rest of the app's controls dispatch through the
built-in handlers in lockstep.

**Prove your control trims.** The repo ships a tiny NativeAOT proof
harness at [`tests/aot_trim_proof/`](https://github.com/microsoft/microsoft-ui-reactor/tree/main/tests/aot_trim_proof)
that publishes a Reactor app whose `Render()` references only
`TextBlock` and `Button`, then asserts that the handler class names
and element record names of every other built-in control are *absent*
from the published binary. Copy the same pattern for your control:
publish your app with `dotnet publish -p:PublishAot=true`, then grep
the resulting binary for your custom handler class name. If
`StarMeter.Of(...)` is reachable, the name appears; if no component
references it, the name is gone. That round-trip is the only
authoritative test that Pattern A is wired correctly.

## Explicit registration — the narrow escape hatch [#explicit-registration-the-narrow-escape-hatch]

Everything above self-registers: the holder's static constructor runs
on the only path that can produce the element, so there is nothing to
"wire up" at startup and no `UseMyLibrary()` step. A Reactor app builds
its element tree *before* it reconciles, so construction always
precedes dispatch.

**Two cases genuinely need an explicit call**, because no element
construction triggers them:

1. **A handler for an element you never construct** — typically an
   *override* for a built-in. Constructing a `ButtonElement` runs the
   *owner's* registration, never yours, and registration is
   **first-wins**: whoever gets there first keeps the entry and later
   calls are silently dropped. Register at startup, before the first
   render builds a tree containing that element — the built-in claims
   the entry on the factory call that *constructs* it, so waiting until
   just before the first mount is already too late.
2. **Eager global initialization** — for example merging a XAML
   `ResourceDictionary` into `Application.Current.Resources`. That is
   ordinary WinUI startup work rather than control registration, and
   it is usually too late if deferred to a render pass.

Two paths already exist for this. Pick by scope, not by taste:

| | Global — `ControlRegistry.Register*` | Per-host — `reconciler.RegisterType` / `RegisterHandler` |
|---|---|---|
| Scope | Whole process | One host's reconciler |
| Capture | Must be `static` — captures nothing | May capture host-local state |
| Two implementations of one element | No (first-wins) | Yes — different hosts may differ |
| Compatibility | Part of the frozen protocol seam, so a *shipped* control library rolls forward | Outside the frozen seam — apps recompile anyway |
| Reach for it when | A library-level override, or a reusable control library | A bespoke, app-local control |

**Global.** Registers process-wide, and is the path a redistributable
library should prefer:

```csharp
ControlRegistry.Register<ButtonElement, Microsoft.UI.Xaml.Controls.Button>(
    static () => new MyButtonHandler());
```

`Register` takes a handler **factory**, not an instance. The registration
itself is process-wide, but the factory runs lazily *per reconciler* —
each host that mounts the element builds its own handler instance and
caches it — so a handler must not assume it is a process-wide singleton.
The `static` on the lambda is the same mandate as Step 6 — a capturing
lambda allocates a closure and blunts the trimmer, and
`REACTOR_DESC_001` flags it. The sibling entry points are
`RegisterDecorator<TElement>` for decorator elements, and
`RegisterForDerivedTypes<TBase, TControl>` /
`RegisterDecoratorForDerivedTypes<TBase>` to cover a whole element
family through its base type.

**Per-host.** Registers on one host's reconciler, from the `configure`
callback that runs before the first render:

```csharp
ReactorApp.Run<EditorApp>("Monaco Editor", configure: host =>
{
    host.Reconciler.RegisterType<MonacoEditorElement, MonacoEditor>(
        mount: static (r, el, requestRerender) => new MonacoEditor { Text = el.Text },
        update: static (r, oldEl, newEl, editor, requestRerender) =>
        {
            if (newEl.Text != oldEl.Text) editor.Text = newEl.Text;
            return null;   // null = the same control was patched in place
        },
        unmount: static (r, editor) => editor.Dispose());
});
```

`RegisterType` takes **inline** mount/update/unmount delegates, so a
one-off control needs no `IElementHandler` class at all; `unmount` is
optional. Returning `null` from `update` means "I patched the existing
control", and so does returning the control you were handed — return a
different `UIElement` only when you genuinely replaced it. If you *do*
have a handler class, `RegisterHandler` takes an **instance** of it
instead. This is the shape Reactor's own docking natives and the Monaco
sample use.

Reactor records the element on the control that `mount` or `update`
returns wherever Reactor itself reads it back — keyed reordering, the
`unmount` lookup and `.Ref(...)` cleanup — so the delegates don't call
`Reconciler.SetElementTag` for those. If your own code reads the element
back with `Reconciler.GetElementTag`, from an event handler for example,
keep tagging the control yourself. Return a control your registration
owns: a control Reactor already mounted for another kind of element
keeps that element's identity, so to wrap built-in elements write a
component instead. `unmount` runs when Reactor unmounts the control,
*instead of* Reactor's own walk over the control's children. If your
delegates mount child elements through the reconciler, unmount them
there too (`r.UnmountChild(child)`); without an `unmount` delegate,
Reactor walks the children itself. A control your `update` replaced is
unmounted, and gets `unmount`, wherever Reactor reconciles the slot that
holds it: a panel, a `Border`, a named slot such as `SplitView.Pane`, a
tab's content. A few slots that a control fills by hand still swap it out
without `unmount`, so don't rely on `unmount` for a control your `update`
replaces inside one of them: `CommandBar` content, `Expander` content and
header template, `ContentDialog`, `Flyout` and `Popup` content, content
attached with `.WithFlyout`, `.WithContextFlyout` or
`.WithToolTip(element)`, and the realized item content of `ListView`,
`GridView`, `TreeView<T>` and templated `FlipView`.

To update a child your delegates mounted, pass it to `r.Reconcile` and
put what it returns in the slot when it differs:

```csharp
reconciler.RegisterType<FramedElement, WinUI.Border>(
    mount: static (r, el, requestRerender) =>
        new WinUI.Border { Child = r.Mount(el.Content, requestRerender) },
    update: static (r, oldEl, newEl, frame, requestRerender) =>
    {
        // Patches the child in place, or unmounts it and mounts the new element.
        var next = r.Reconcile(oldEl.Content, newEl.Content, frame.Child, requestRerender);
        if (!ReferenceEquals(next, frame.Child)) frame.Child = next;
        return null;
    });
```

When the new element has the same type and key, `Reconcile` updates the
child, usually in place. If that update builds a new control instead (a
`ValidationVisualizer` remounts on every update, and a `RegisterType`
`update` can return a new control), or the type or key changed,
`Reconcile` unmounts the old control and returns the new one. It returns
`null` when the new child is empty. A handler class gets the same from
`ctx.ReconcileChild(oldChild, newChild, existing)`. Don't use
`r.UpdateChild` here. It skips the type check, so a child that changes
type throws `InvalidCastException` for a built-in control, and it leaves
a control it replaced mounted. `REACTOR_LIFECYCLE_003` flags the call
and offers to switch it to `Reconcile`.

A library that wants eager setup ships an ordinary
`public static void UseAcme(Reconciler reconciler)` over one of these —
Reactor deliberately adds no `IReactorLibrary` interface or
marker-driven discovery scan. Assembly scanning is AOT-hostile, and a
`[ModuleInitializer]` names every handler on first type-load, so the
trimmer can never prove any of it dead — both would forfeit the
pay-for-what-you-use trimming that Step 6 exists to preserve.

## Patterns [#patterns]

A few recurring shapes turn up across most custom-control ports:

**Match a built-in's perf bar without thinking about it.** Use a
descriptor; let `RentControl` pool the WinUI control; let `Controlled`
suppress its own echoes. The interpreter's per-entry diff is a single
equality check against the previous element's value — unchanged
props pay one comparison and zero writes. Pool reuse, echo
suppression, and static trampolines are defaults of the protocol, not
opt-ins.

**Bundle related fields into one prop entry.** A control that
exposes `(Color, IsOn) → Background` is one entry, not two — the
`get` returns a tuple and the `set` reads both fields. The diff fires
exactly when either input changes. This is how the LED indicator in
[the Control Reconciler Protocol reference](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#descriptors-declarative-handlers)
collapses two element fields into one WinUI write.

**Layer in a Reactor-friendly default for an awkward control.** Many
WinUI controls require an initial property write to "behave"
(`TextBox.PlaceholderText`, `RatingControl.MaxRating`). Use
`.InitialOnly(get, set)` to seed those once at Mount without paying the
diff-and-write cost on Update. The interpreter ignores InitialOnly
entries on the Update path.

**Wrap a third-party control whose API is unstable.** Put the
descriptor in a sealed `static class`, mark every reference to the
third-party type `internal`, and re-export an `Element`-typed
factory. Your component authors depend on the element, not the
control. When the third-party control breaks compatibility, you
update one file; every component keeps compiling.

**Pre-flight the perf bar with the bench harness.** The Reactor repo
includes a `perf_bench` project (`tests/perf_bench/`) that exercises
descriptors against the M1 / M2 / M5 / M7 / M10 micro-benches the
spec uses to validate the descriptor model. Drop your descriptor into
the harness and run the relevant bench before locking your port in.

## Common Mistakes [#common-mistakes]

**Subscribing in `Update` instead of `Mount`.** A descriptor's
`Controlled` entry already gates subscription on the
mount-then-subscribe ordering — the interpreter calls
`EnsureSubscribed` once after the Mount loop and again on each Update
to catch null→non-null callback transitions. If you are hand-coding a
handler and forget to centralize subscription in `Mount`, every
re-render double-subscribes the event.

**Forgetting `WriteSuppressed` in a hand-coded `Update`.** A
controlled prop write from `Update` echoes through the trampoline
back into the user's state setter. The descriptor's `Controlled`
entry wraps the write for you; a hand-coded handler must mirror it
with `binding.WriteSuppressed(() => ctrl.Value = newValue)`.
Forgetting it is the single most common cause of "the value snaps
back when I edit it" bugs.

`WriteSuppressed` (`ReactorBinding.WriteSuppressed`, and the
per-binding `ctx.BindFor(ctrl, el).WriteSuppressed(...)`) is **the
supported, RCW-safe public extension point** for custom value-bearing
controls — you never touch the framework's internal echo suppressor
(issue #206). The controlled-control contract is: pair exactly one
`WriteSuppressed` with exactly one programmatic write, and gate it on
a live readback check (`if (ctrl.Value != newEl.Value)`) — comparing
the control's *current* value against the rendered value, exactly as
the engine's `ControlledPropEntry.Update` does. Gating on the live
readback (rather than `oldEl.Value != newEl.Value`) means the write
also fires when the control has drifted from the rendered value even
though the element is unchanged — snapping drift back — while still
ensuring the suppression token is consumed by the engine-provoked echo
and never strands to swallow the user's next real edit. A worked,
external-assembly proof of exactly this lives in
[`tests/external_proof/`](https://github.com/microsoft/microsoft-ui-reactor/tree/main/tests/external_proof)
(`GaugeHandler` — a Slider-shaped `double Value` control authored
against the public surface only).

**Stashing per-control state on the descriptor / handler.** The
descriptor and the handler instance are registered once per host.
Per-control state needs to live on the **control** — either on the
attached state DP (use `Reconciler.SetElementTag` / `GetElementTag`)
or on the typed event payload box (declare it through the
`HandCodedEvent<TPayload, …>` / `HandCodedControlled<TPayload, …>`
descriptor builders, whose `slotIsNull` / `setSlot` pair manages the box). The pool
reset contract clears both on `ReturnControl`; descriptor-level state
survives pool rent and corrupts the next mount.

**Passing a non-`static` lambda to `ControlRegistry.Register`.** The
`static` keyword on the factory lambda is mandatory (see
[Step 6](#step-6-wrap-the-constructor-in-a-factory-holder-then-use-it)).
Writing
`ControlRegistry.Register<MyElement, MyControl>(() => new MyHandler())`
without the `static` modifier compiles, but allocates a closure object
per `Register` call *and* defeats the trimmer's ability to drop the
handler/control chain when the factory holder is unreachable. The
compiler will accept either shape; the `REACTOR_DESC_001` analyzer
(`StaticRegisterLambdaAnalyzer`) is your guard. Always write
`static () => new MyHandler()`.

**Bypassing the factory with `new MyElement(...)`.** The whole reason
the element's primary constructor is `internal` is to make
`new StarMeterElement(...)` from outside the assembly a compile
error. If you also expose the element record from a library, do not
re-export a `public` constructor or a parameter-forwarding `public
StarMeterElement Create(...)` helper that calls the internal ctor —
both bypass the holder's class-init and the first time your library's
element reaches an unregistered reconciler the mount will throw.
`StarMeter.Of(...)` (which triggers the cctor *and* returns the
element) is the only externally-reachable construction path that's
safe.

**Registering on a non-global reconciler when you meant the global
one.** `Reconciler.RegisterHandler<...>` is the per-host escape hatch
documented in [The Control Reconciler Protocol](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol#registration);
it is meant for tests substituting a fake handler, not for shipping
custom controls. If your app has multiple `ReactorHost` instances and
your control is registered through Pattern A on the global
`ControlRegistry`, every host sees it automatically — the four-step
dispatch precedence ends with the global registry, so no per-host
call is needed.

**Capturing the element in a static trampoline.** The static
trampoline pattern works because it reads the live element on every
fire. Capturing the element in the static closure is a contradiction
in terms — there is no closure on a static — but the equivalent
mistake on a hand-coded trampoline that closes over the element
instance does exactly that, and the trampoline observes the element
that existed at Mount forever.

## Tips [#tips]

**Start from the closest built-in descriptor.** Copy the most
similar descriptor in `src/Reactor/Core/V1Protocol/Descriptor/Descriptors/`,
strip what does not apply, and adapt. The built-ins encode the
production patterns for every shape you are likely to need —
including the coercion edge cases (`Slider.Min`, `NumberBox.Max`) and
the multi-event control patterns (`TextBox`'s `Text` +
`SelectionChanged`).

**Keep the element record minimal.** Every field is a public
contract — once consumers depend on it, you cannot drop or rename it
without churn. Add fields as components need them, not preemptively.

**Leave the common modifiers to the framework.** Don't add `Padding`,
`Foreground`, `IsEnabled` or similar fields to your element record, and
don't write them in your descriptor. Consumers chain `.Padding(...)`,
`.Foreground(...)` and the rest on any element, and the reconciler applies,
diffs and releases them for you. Those modifiers are declared once in
Reactor's modifier schema, so adding a new one is a change to Reactor
itself, not to a control.

**Test the round trip with the existing fixture harness.** Add a
fixture in `tests/Reactor.AppTests.Host/SelfTest/Fixtures/` that
drives your control via an automation peer
(`IInvokeProvider`/`IValueProvider`) and asserts the callback fires
the right number of times for the right values. The pattern is
established and the fixture runner gives you a stable stable cross-
process test rig for free.

**Document the perf shape inline.** If your control has non-obvious
performance characteristics — pool opt-out, custom comparer for
floating-point tolerance, deliberately imperative entry — capture
the reason in a comment on the descriptor field, not on the calling
component. The descriptor is where future maintainers will look.

**Read the Control Reconciler Protocol reference once end-to-end.** The
six body sections above are the recipe; [the protocol page](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol) is the
specification it implements. The two pages together are the complete
contract — bookmark both.

**Keep devtools-adjacent hooks out of core.** Control helpers that only
serve the `--devtools run` preview surface belong in the (deprecated)
`Microsoft.UI.Reactor.Devtools` package, not core `Microsoft.UI.Reactor`,
so retail apps never resolve or ship that IL. New inspector hooks go
through the public `ReactorDiagnostics` APIs that the WinUI DevTools read,
gated by `Reactor.DevtoolsSupport`.

## Next Steps [#next-steps]

- [The Control Reconciler Protocol](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol) — the model the steps on this page plug into.
- [Reconciliation](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation) — what happens before the registered handler is invoked, and how Mount vs Update vs Unmount get chosen.
- [Element Pool](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/element-pool) — what `RentControl` actually does, and how the per-type pool keeps `Mount` allocation-free.
- [Modifier System](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/modifier-system) — how the `Setters` chain a descriptor applies after its own prop loop works.
- [Hooks Internals](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/hooks-internals) — how state changes turn into Render calls, which is the upstream half of every loop the protocol on this page is the downstream half of.
