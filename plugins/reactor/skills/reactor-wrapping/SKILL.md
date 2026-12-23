---
name: reactor-wrapping
description: "Turn ANY WinUI control — a vendor/third-party control, your own custom Control, or a Windows Community Toolkit one — into a first-class declarative Reactor element with the [GenerateReactorWrapper] source generator, zero hand-written wrapper code. Covers auto-inference (props, content, two-way pairs, panel/items children, events), the [Wrap*] annotation cheat-sheet, imperative-lifecycle controls, diagnostics, and when to fall back to a hand-written ControlDescriptor."
---

# Reactor — Wrapping Arbitrary Controls (source generator)

Use this skill when the app needs a control Reactor has **no built-in factory
for** — a Windows Community Toolkit control, a third-party vendor control, or the
app's own custom `Control` subclass. The `Reactor.Wrappers.Generator` source
generator turns the control into a first-class declarative element (init-props +
`ControlDescriptor` + Pattern-A registration + a parameterized factory named after
the control) from a single annotated partial record. **No hand-written wrapper,
handler, or registration code.**

> Canonical worked example: `samples/apps/wct-controls/` (declarations in
> `WctControls.cs`, usage in `Program.cs`). Design spec: `docs/specs/058-control-wrapper-generator.md`.
> For controls the generator still can't express, drop to the hand-written
> `ControlDescriptor` / `IElementHandler` path in `docs/guide/extending-reactor-controls.md`.

## The whole feature in one example

> `SettingsCard` and `SettingsExpander` already ship in `Microsoft.UI.Reactor.Advanced`
> (`using static Microsoft.UI.Reactor.Advanced.Factories;`): use those rather than wrapping them
> again. The example below shows the generator on the same control.

```csharp
using Microsoft.UI.Reactor.Wrappers;   // the [Wrap*] authoring attributes

namespace MyApp;

// 1. Declare an empty partial record, annotated with the control to wrap.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsCard))]
public partial record SettingsCardElement;
```

```csharp
// 2. Consume the generated factory via `using static` (named after the control).
//    Import the namespace too: it holds the generated fluent modifiers.
using MyApp;
using static MyApp.SettingsCardElement;

SettingsCard(
    header: "Wi-Fi",
    description: wifiOn ? "Connected" : "Disconnected",
    content: ToggleSwitch(isOn: wifiOn, onIsOnChanged: setWifiOn))  // a Reactor child INSIDE a WCT control
```

The generator fills the rest of that partial: one init-property per surfaced
control property, the single-content/children slot, `On{Event}` callbacks, the
`ControlDescriptor`, the trim-rooting `static` cctor registration, and the
`SettingsCard(...)` factory. `Setters` is always emitted as an escape hatch
(`.Set(c => c.Foo = …)`) for anything not surfaced. It also emits a fluent
modifier per surfaced member (see [Fluent modifiers](#fluent-modifiers)).

The generator emits `ReactorApp.TryRegisterControlAssembly(typeof(X).Assembly)`
in the element's static constructor to discover a control library's metadata
before first realization (spec 058 §9a). The `Try` call quietly returns `false`
if the provider has been trimmed; a `0xC000027B` crash when the wrapped control
is first realized is a symptom that explicit registration may be needed.

For code-only Native AOT apps, implicit discovery of the toolkit provider can be
trimmed. Explicitly construct and register its generated `XamlMetaDataProvider`
before realization when needed; see `docs/aot-support.md`. The observable Items
collection's generated WinRT exposure does not root toolkit metadata.

## Requirements & setup

- Reference `Microsoft.UI.Reactor` (carries the generator in `analyzers/dotnet/cs/`
  and the authoring attributes in `Reactor.Wrappers.Abstractions.dll`).
- Reference the control's own package (e.g. the WCT
  `CommunityToolkit.WinUI.Controls.*` packages).
- The target must be a **non-static `FrameworkElement`** with a **public
  parameterless constructor** (else `REACTORGEN001`).
- Keep the record `partial` (the generator fills the other half) and in a
  namespace you control.

## What is auto-inferred (zero config)

The generator walks members from the most-derived type **up to but excluding**
`Control`/`FrameworkElement` (Reactor already models that layout plumbing via
generic modifiers like `.Margin()`, `.Width()`):

| Control shape | Becomes |
|---|---|
| Settable value prop (`string`, data `object`s like `ItemsSource`/`CommandParameter`/`Tag`, `bool`/`int`/`double`/enum, structs like `Thickness`/`Color`, `Brush`/`FontFamily`, `bool?`/`DateTimeOffset?` tri-state) | a nullable / `Optional<T>` **one-way** init-prop (skipped when unset) |
| A content-like `object` prop (`Header`, `Description`, `Footer`, `Title`, `Subtitle`, `*Header`, `*Footer`, `*Content`, `Placeholder*`, or any `P` with a `{P}Template` companion) | a **text-or-element** pair: `string? P` (written natively) plus `Element? PContent` (`PElement` when `P` ends in `Content`). Opt out per prop with `[WrapOneWay("P")]`, or for the record with `ObjectProperties = ObjectPropertyMode.Value`. |
| A `UIElement`-derived prop other than the content slot (`SettingsCard.HeaderIcon`/`ActionIcon`, `NavigationView.PaneFooter`) | an **`Element?` slot** under its own name, or an `IconData?` icon slot when typed exactly `IconElement` (`headerIcon: FontIcon("\uE701")`). References to other controls (`*Target*`, `*Owner`, `*Parent`, `*Source`) are skipped. A converted prop keeps its factory position; new slot parameters go after the events. |
| Value prop `P` **paired with** a `{P}Changed` event | a **two-way controlled** `Optional<T>` prop + `On{P}Changed` callback, with echo suppression |
| The control's `[ContentProperty]` (a `UIElement` child, or `object` named exactly `Content`) | the single **`content:`** child slot |
| A public `Children` of `UIElementCollection` (a `Panel`) | a `params Element[]` children slot |
| A public `Items` whose type is/implements `IList<object>` (an `ItemsControl`) | a `params object[] items` slot; incremental reconciliation, `.WithKey(...)` preserves state across reorders, and writable `IList<object>` sinks get an observable list on mount |
| A fire-and-forget `RoutedEventHandler` / `TypedEventHandler<,>` / `EventHandler<A>` event | an `On{Event}` callback (typed events auto-surface the whole args as `Action<A>`) |
| An event `E` plus a settable `bool Is{E}Enabled` (`SettingsCard.Click` + `IsClickEnabled`) | setting `on{E}` writes `Is{E}Enabled = true` when you leave it unset, so `onClick` alone makes the card clickable. An explicit value wins |
| A control deriving from `ButtonBase` (`SettingsCard`, `HyperlinkButton`, …) | a Reactor `Command? Command` + `command:` parameter + `.Command(cmd)` modifier, as `Button(Command)`: a click runs it (`OnClick` wins; a command that can't run never runs), the control is disabled while `Command.IsEnabled` is false, and its description/accelerator/access key apply. The label shows only where `[WrapCommand]` maps it. Replaces the native `ICommand Command` (adapt MVVM commands with `CommandInterop.FromCommand`; `.Set(c => c.Command = …)` still reaches the native one) |

Two-way auto-pairing keys **strictly on the `{P}Changed` name**. Controls whose
change event breaks that convention (`ToggleSwitch.IsOn`↔`Toggled`,
`Segmented.SelectedIndex`↔`SelectionChanged`) stay one-way until you add
`[WrapControlled]`.

## Fluent modifiers

Every surfaced member also gets a type-preserving modifier, generated into
`static partial class {Element}Extensions` in the record's namespace. Import that
namespace (`using MyApp;`): `using static` on the record brings in the factory only,
and a modifier call then fails with CS1955 on the property of the same name.

```csharp
SettingsCard(header: "Wi-Fi")
    .Description(wifiOn ? "Connected" : "Disconnected")  // value prop P → .P(value)
    .Content(ToggleSwitch(isOn: wifiOn, onIsOnChanged: setWifiOn))  // content / [WrapElementSlot] → .Slot(element)
    // a text-or-element slot (TextProperty = "T") also gets .T("text")
    .Click(() => setClicks(clicks + 1))                  // event E → .E(handler), never .OnE(...)
    .Margin(8);                                          // core modifiers still chain
// controlled P also gets .PChanged(handler), e.g. expander.IsExpandedChanged(setOpen)
```

- A name that is already a core modifier for every element (`Width`, `Margin`,
  `IsEnabled`, `Background`, `Opacity`, …), a member of the record, or an extension
  you already wrote for the record is **not**
  generated, and `REACTORGEN022` (Info) says so. The core modifier keeps working;
  set the wrapper's own prop through the factory or `with { … }`, rename a value prop
  with `[WrapAlias]` to get a modifier, or write one in your half of the class.
- Add your own modifiers in a `static partial class {Element}Extensions`; it merges
  with the generated one. Any other type of that name blocks them (`REACTORGEN023`).
- `GenerateModifiers = false` on `[GenerateReactorWrapper]` turns them off, for
  example when you hand-write the same extensions.
- Panel `Children` and `Items` get no modifier (they stay `params` factory
  arguments), and `[WrapPolymorphic]` / `[WrapDecorator]` wrappers and nested or
  generic records get none.

## Annotation cheat-sheet (opt-in, when inference isn't enough)

All live in `Microsoft.UI.Reactor.Wrappers`. All are repeatable unless noted.

| Attribute | Use it to… |
|---|---|
| `[GenerateReactorWrapper(typeof(T), Exclude/Include/AutoDiscover)]` | wrap `T`; prune noisy inherited props (`Exclude = new[]{ "CommandParameter" }`) or switch to explicit opt-in (`AutoDiscover = false, Include = new[]{ … }`). `GenerateModifiers = false` skips the fluent modifiers. |
| `[WrapControlled("P", ChangedEvent = "…")]` | make `P` two-way when its event isn't `{P}Changed`. Use `Events = new[]{ "Checked","Unchecked" }` for multi-event values (read back after any fire). Multiple controlled properties may share an event: each gets its own `On{P}Changed` callback, and unchanged properties do not notify. No `Deferred` workaround is needed; `REACTORGEN012` is retired. For an isolated controlled value, `Deferred = true` selects the suppress-counter path for coercing/deferred boxes such as `PasswordBox.Password`; merged echoes can still strand a counter token on that path. The built-in `AutoSuggestBox` and `RichEditBox` use the value-diff arm instead. Composite bindings track native readback and handle deferred echoes without that counter. |
| `[WrapOneWay("P")]` | opt a prop **out** of two-way auto-pairing (display-only despite a `{P}Changed`, e.g. `ProgressBar.Value`), or keep a content-like `object` prop a plain `object?` value instead of a text-or-element pair. |
| `[WrapAlias("FriendlyName", "ControlProperty")]` | surface a control prop under a nicer name (`"Min"`→`"Minimum"`). Aliasing the content property turns it into a string value prop (no child slot). |
| `[WrapContent("Prop")]` | override which property is the `content:` child slot. |
| `[WrapConvert("Prop")]` | surface a struct prop (`CornerRadius`, `Thickness`) as an ergonomic scalar via its single-arg constructor (`double?` → `new CornerRadius(v)`). |
| `[WrapEvent("Foo", Arg = "ErrorMessage")]` | project event args into a typed `On{Event}(args.Arg)` callback; `Args = new[]{ … }` for multi-param. |
| `[WrapEvent("Foo", Enables = "IsFooOn")]` | name the bool that must be on for `Foo` to fire when it isn't `Is{Foo}Enabled`; `Enables = ""` turns the pairing off. On its own it doesn't change the callback's signature. |
| `[WrapLifecycle(nameof(Start), OnUnmounted = nameof(Stop))]` | run a `static void M(TControl)` on mount/unmount for imperative controls (`CameraPreview.StartAsync`) — **no call-site boilerplate**. |
| `[WrapPanelChildren(PerChild = …)]` | wire per-child attached props (`Grid.SetRow`, `Canvas.SetLeft`) onto a panel; `AfterAll` for two-pass (RelativePanel). Add `ReadsAttachedOnly = true` when the hook reads nothing but the child's `Attached` hints, so an update rewrites only children whose hints changed instead of every child. |
| `[WrapManual("P")]` + `static partial Customize(d)` | hand-chain one entry the generator can't infer while it still generates the rest. |
| `[WrapElementSlot("Prop", ControlProperty = "…")]` | declare a **secondary single-element slot** that inference doesn't cover (a descriptor-only record, a renamed slot, a non-content-like `object` such as `TabView.TabStripHeader`; full wrappers already infer `UIElement` props, `IconElement` icon slots and content-like `object` props) — the generator emits one `.ElementSlot(...)` call, and Reactor's runtime mounts the child, reconciles it in place (keeping descendant state) and unmounts it before detaching it, independently of the descriptor author's `OnUnmount`, so a Reactor update fixes slot behavior without regenerating the wrapper. A `.Set(...)` that writes the same property runs after the slot and wins. When no slot element is declared, the control's constructor default is left untouched, and when a slot element is removed (or the control unmounts) a dependency-property-backed slot puts back the local value the property had before the slot wrote it (a constructor default such as a Toolkit `ActionIcon` chevron), or clears it so a style value shows. A value someone else wrote meanwhile is left alone, so no hand-written restore subclass is needed. A `null` slot means "the control's default"; pass `Empty()` to suppress that default. Use `ControlProperty=` when the element-facing name differs from the control property. The control property must be public-settable and `object`/`UIElement`-typed. For the **primary** child use `[WrapContent]`. For a slot that shares an `object` control prop with a string (`Badge.Label`), add `TextProperty = "Label"`: the element wins, otherwise the string is written natively, so the control keeps its own string-only behavior (accessible names). Full-wrapper mode declares the text property and a factory parameter for it. A control property typed exactly `IconElement` (`SettingsCard.HeaderIcon`) is an **icon slot**: it takes `IconData?` (`headerIcon: FontIcon("\uE701")`) and mounts `Icon(data)`. To mount a custom icon element instead, declare the slot yourself as `public Element? HeaderIcon { get; init; }`; a member you declare decides the slot's type, so a `[GenerateReactorDescriptor]` record opts in by declaring it `IconData?`. |
| `[GenerateReactorDescriptor(typeof(T), RegisterAssembly = true)]` | keep a **hand-written** record (your own API and factories) and generate only its descriptor and registration. `RegisterAssembly = true` registers a third-party control's XAML metadata, also when `T` is your own subclass of that control (the descriptor is then `internal` if `T` is). A full `[GenerateReactorWrapper]` of such an internal subclass keeps its control-typed members (`Setters`, `.Set(...)`, the factory) internal too, so a library can ship its own public factories over it, as Microsoft.UI.Reactor.Advanced's `SettingsCard` does. |
| `[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]` | fill control properties from the bound `Command` when the element leaves them unset (`ButtonBase`-derived controls). Targets: a one-way `string`/`object` prop, the content slot, or an element slot (declared or inferred) whose property can hold the fallback (text renders as a `TextBlock`, icons as `Icon(...)`; text onto a `TextProperty` slot is written as the native string). A mapped `Description` means the command sets no tooltip. `.IsEnabled(...)` set or changed after the command wins, exactly as on `Button(Command)`, so put extra conditions in `CanExecute` instead. Opt out of the command with `Exclude = new[]{ "Command" }`. |
| `[NamesContentFrom("Header")]` | the control gives its content an accessible name from a string label at runtime (the Toolkit's `SettingsCard` and `SettingsExpander` do this from a string `Header`). `REACTOR_A11Y_003` then treats a field passed as the record's factory `content:` as labeled while the label is a non-null string and no `headerContent:` element replaces it. `Content = "Body"` names a different content parameter. When the label's element form is a slot declared under another name with `[WrapElementSlot(..., TextProperty = ...)]`, name it with `ElementLabel = "…"` (it defaults to `{Label}Content`). Declare it only when the control really does this, since the analyzer takes it on trust. Also valid on a single factory method. |
| `[WrapPolymorphic(nameof(Resolve))]` / `[WrapDecorator(nameof(Create))]` | controls whose concrete type is chosen at runtime, or that need a fully custom mount/update/unmount lifecycle (emit an `IDecoratorElementHandler`, not a descriptor). |

### Imperative control (lifecycle) — paste-ready

```csharp
// CameraPreview must be StartAsync'd after mount and Stop'd on unmount. Declared
// ONCE here, so every call site is a plain declarative `CameraPreview(...)`.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.CameraPreview))]
[WrapEvent("PreviewFailed", Arg = "Error")]
[WrapLifecycle(nameof(StartPreview), OnUnmounted = nameof(StopPreview))]
public partial record CameraPreviewElement
{
    private static async void StartPreview(CommunityToolkit.WinUI.Controls.CameraPreview cp)
    {
        try { await cp.StartAsync(cp.CameraHelper); } catch { /* surfaced via PreviewFailed */ }
    }
    private static void StopPreview(CommunityToolkit.WinUI.Controls.CameraPreview cp)
    {
        try { cp.Stop(); } catch { /* already torn down */ }
    }
}
```

### Non-conventional two-way event

```csharp
// SelectedIndex changes through SelectionChanged, not SelectedIndexChanged.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.Segmented))]
[WrapControlled("SelectedIndex", ChangedEvent = "SelectionChanged")]
public partial record SegmentedElement;
// → Segmented(selectedIndex: idx, onSelectedIndexChanged: setIdx, items: …)
```

### Command-driven card — paste-ready

```csharp
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsCard))]
[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]
[NamesContentFrom("Header")]   // the Toolkit names the content from a string header
public partial record SettingsCardElement;

var save = UseCommand(new Command { Label = "Save", Description = "Saves the file",
    Icon = new SymbolIconData("Save"), Execute = Save, CanExecute = isDirty });
SettingsCard(command: save)   // header, description, icon from the command; clickable like onClick
```

## Hand-tuning a single generated member

Write the member yourself in your half of the partial; the generator skips any
member you declare and writes nothing for it, so pair it with a `[WrapManual]`
entry in `Customize`. For rich header content, don't declare `Element? Header`
(it would never mount). A content-like `Header` is already inferred as a
text-or-element pair (`header:` / `headerContent:`); for any other `object` prop,
declare the slot:

```csharp
[GenerateReactorWrapper(typeof(MyLib.Badge))]
[WrapElementSlot("LabelContent", ControlProperty = "Label", TextProperty = "Label")]
public partial record BadgeElement;
// Badge(label: "New") or Badge(labelContent: HStack(...))
```

## Diagnostics

`REACTORGEN001` (target isn't a non-static `FrameworkElement` with a public
parameterless ctor) · `…002` (bad Include/Exclude name) · `…003`/`…004`
(WrapControlled property / change-event) · `…005` (WrapAlias control property) ·
`…006` (WrapOneWay) · `…007` (WrapContent) · `…008` (WrapConvert) ·
`…009`/`…010` (WrapEvent target / arg) · `…011` (WrapLifecycle method) · `…012` (two
controlled props share one control) · `…013` (WrapElementSlot control property
missing/not-settable — set `ControlProperty=`) · `…014` (WrapElementSlot control
property not `UIElement`-assignable) · `…015` (WrapElementSlot slot or text name not a valid
identifier) · `…016` (XAML metadata provider needs explicit registration) · `…017`
(WrapElementSlot `TextProperty` on a control property that is not `object`) · `…018`
(WrapElementSlot `TextProperty` not a separate `string` member) · `…019` (a descriptor for a
third-party control with XAML metadata doesn't set `RegisterAssembly`) · `…020` (WrapEvent
`Enables` isn't a public settable `bool`) · `…021` (warning: an explicit `Enables` paired
nothing) · `…022` (Info: a fluent modifier was skipped, its name is a core modifier, a record
member or your own extension) · `…023` (a non-static-partial `{Element}Extensions` type blocks
the modifiers) · `…024` (WrapCommand target can't be mapped, or the element has no Reactor
`Command`). They surface as build diagnostics, including under `mur check <path>`.

## When to drop to a hand-written descriptor

The generator targets the common case. Reach for the manual
`ControlDescriptor` / `IElementHandler` path (`docs/guide/extending-reactor-controls.md`,
registered via `ControlRegistry.RegisterHandler`) only when a control's contract
is something the attributes above can't yet express — and prefer adding a reusable
`[Wrap*]` capability over a one-off handler when the shape is general. A hand-written
descriptor for a command-capable control gets `Button(Command)` behaviour from the public
`CommandBindings` helpers (`BindCommand`, `EffectiveCallback`, `Invoke`).
