---
title: "0.1.0-preview.19"
type: changelog
date: 2026-12-23
changelog:
  version: "0.1.0-preview.19"
description: "25 added, 43 changed, 1 deprecated, 17 removed, 97 fixed and 3 security fixes."
---

## Added

- **`ControlDescriptor.ElementSlot(ElementSlotOptions)` — one runtime primitive for owned
  text-or-element slots (spec 058, issue [#1801](https://github.com/microsoft/microsoft-ui-reactor/issues/1801)).** The options say where a slot's values are
  (`GetChild`, `GetIcon` for an icon slot, `GetText`, `GetProperty`, `Read`, `Write`); Reactor mounts the child,
  reconciles it in place, tears it down, and gives back the local value it wrote over. The
  `[WrapElementSlot]` generator, inferred slots and the built-in button family's `Content` all use
  it, so generated wrappers emit one call per slot instead of the slot's mount, update and
  unmount code. A wrapper library
  regenerated once against this release then gets later fixes to slot behavior with a Reactor
  update, without another rebuild; a library compiled earlier keeps its own generated slot code,
  which still runs. `ElementSlotOptions` only grows through optional init properties, and
  `GeneratedCodeContractTests` freezes the Reactor members that representative generated wrappers
  bind to, including those code from earlier releases calls.

- `RenderContext.UseAnimatedValue(target, AnimatedValueOptions? options)` (also on `Component`)
  returns a `double` that eases toward `target` once per rendered frame, re-rendering until it
  lands, so layout properties the compositor can't animate (`Width`, `Height`, a `FitParent`
  container's size) glide instead of jump and the content around them follows every frame. The
  motion is a frame-rate-independent exponential approach (`TimeConstant`, 70 ms default) that
  retargets mid-flight, stops its frame subscription once within `Tolerance` (0.5 default), and
  returns the target directly on the first render and while the user prefers reduced motion
  (unless `RespectReducedMotion` is `false`). See the animation guide.

- `Factories.FitParent((w, h) => ..., FitParentOptions? options)` renders size-baked content
  (charts, `D3Canvas` drawings, hand-built shape paths) at its parent's size, rebuilding after
  a debounced resize (`FitParentOptions.Debounce`, 150 ms default, clamped to 10 s) and scaling
  the previous content in between (`ScaleDuringResize`). An opt-in `FitParentOptions.Throttle`
  also rebuilds periodically while a resize continues, so content can follow a drag at a bounded
  cost. A resize renders only the FitParent: it calls the last builder with the new size, and
  the enclosing components don't render. Chart builders gain a matching
  `.FitParent()` extension for `PieChart`, `LineChart`/`BarChart`/`AreaChart`, `TreeChart` and
  `ForceGraph`; a `ForceGraph` builder under `.FitParent()` re-centres its free nodes on
  resize instead of re-seeding (without `.FitParent()`, a size change leaves the nodes as they
  are). See the layout and charting guides ([#174](https://github.com/microsoft/microsoft-ui-reactor/issues/174)).

- **Three FitParent analyzers catch silent misuses ([#174](https://github.com/microsoft/microsoft-ui-reactor/issues/174)).** `REACTOR_LAYOUT_001` warns when
  `FitParent(...)` or a chart's `.FitParent()` is passed directly to a `VStack`/`HStack` with no
  size on the stacking axis, where it stays an empty placeholder and never renders.
  `REACTOR_CHART_001` warns when an axis `.Margin(l, t, r, b)` is chained after a line/bar/area
  chart's `.FitParent()`, where it binds to the wrapper's layout margin and the axis margins
  revert to their defaults (also through layout modifiers such as `.FitParent().Height(300)`;
  quiet when the builder already sets axis margins). For the `.FitParent()` extension call, a
  code fix moves the call before `.FitParent()` when that can't reorder side effects.
  `REACTOR_LAYOUT_002` (Info) flags a FitParent builder that reads a local the parent computed
  from `ActualWidth`, `ActualHeight`, `ActualSize` or `RenderSize`, as in
  `bool wide = panel.ActualWidth > 450;`. A resize reruns only the builder, so that local keeps
  its old value; there is no code fix, since the measured element may deliberately differ from
  the slot. `mur check` mirrors them with `FitParentUnsizedStackRule`, `FitParentChartMarginRule`
  and `FitParentMeasuredCaptureRule`.

- **`REACTOR_MOD_004` flags a property modifier that a later declaration replaces (issue [#1784](https://github.com/microsoft/microsoft-ui-reactor/issues/1784)).**
  An Info hint, like `REACTOR_MOD_001`, for dead values such as the `100` in
  `TextBlock(t).Width(100).Width(50)`. It also covers a shared target, where a flyout or keyed
  `Memo(key, …)` wrapper applies its modifiers last on the control of the element it wraps:
  `Flyout(TextBlock(t).Width(100), menu).Width(50)` is 50 (with the update-time precedence fix for
  the same issue). A call is reported only when everything it sets is replaced, so a
  `.MarginInlineStart(…)` laid over a `.Margin(…)` isn't, a later `null` replaces nothing, and
  handlers, `.Ref()`, reference modifiers and `.WithToolTip()`/`.WithFlyout()` content never are.
  It covers the common property modifiers, including the shorthands `.HAlign`, `.VAlign`,
  `.Center`, `.Size` and `.WithBorder`. A code fix removes the dead call. `mur check` mirrors the
  hint with `OverlappingModifierRule` when a project raises it to a warning, since builds don't
  print Info diagnostics.

- **Render-purity analyzers for code that relied on ancestors re-rendering (issue [#1924](https://github.com/microsoft/microsoft-ui-reactor/issues/1924)).** A
  setter now re-renders only the component that owns it ([#1921](https://github.com/microsoft/microsoft-ui-reactor/issues/1921)), so code that reads shared mutable
  data during render, or changes data it doesn't own and then calls an unrelated setter, stops
  refreshing. These rules point at it. `REACTOR_STATE_002` warns when a component changes an object it received
  through `Props`. `REACTOR_STATE_003` warns when a handler changes a static another component
  renders, or a context value, in place and then calls a setter for other state.
  `REACTOR_STATE_004` (Info) notes render reading a static that other code changes.
  `REACTOR_STATE_005` warns about a component field that render reads and a handler or effect
  writes, and `REACTOR_STATE_007` about a local that a handler writes and render reads.
  `REACTOR_STATE_006` (Info) notes a propless `ShouldUpdate()` that always returns `true`, and
  `REACTOR_STATE_008` warns that a parameterless `ShouldUpdate()` override on a
  `Component<TProps>` is never called. `mur check` mirrors each one.

- **`Markdown(...)` renders GitHub alerts (issue [#1864](https://github.com/microsoft/microsoft-ui-reactor/issues/1864)).** A block quote whose first line is
  exactly `[!NOTE]`, `[!TIP]`, `[!IMPORTANT]`, `[!WARNING]` or `[!CAUTION]` (case-insensitive)
  now renders as a styled alert with an icon, a title and a theme-colored inline-start border,
  instead of a quote showing the marker as literal text. This ports md4c 0.6.0's admonitions
  extension as `MarkdownParserFlags.Admonitions`, which is part of `DialectGitHub` and so on by
  default. Clear the flag to keep the old quote rendering. While it is set, alert quotes no longer
  reach a `MarkdownOptions.BlockQuote` override. The parser reports these blocks as
  `MarkdownBlockType.Admonition` with a `MarkdownBlockAdmonitionDetail`,
  `MarkdownOptions.Admonition` overrides the rendering with a `MarkdownAdmonition` carrying the
    type, title, parsed body and default element. The titles are built-in strings
    (`ReactorStringKeys.MarkdownAlert*`), so `Reactor.resw` or `ReactorStrings.Resolver` translates
    them.

- **`[NamesContentFrom("Header")]` tells `REACTOR_A11Y_003` that a container names its content
  (spec 058 §8.5, issue [#1505](https://github.com/microsoft/microsoft-ui-reactor/issues/1505)).** Put it on an element record, or on a factory method, when the
  control gives the element passed as its content an accessible name from a string label at
  runtime, as the Community Toolkit's `SettingsCard` and `SettingsExpander` do from a string
  `Header`. A form field passed as that content is then not reported while the label is a non-null
  string, and is reported again when an element form such as `headerContent:` (passed to the
  factory, or set later with `with { ... }` or the fluent modifier) replaces it. `FormField` declares
  `[NamesContentFrom("label")]`. A Toolkit `SettingsCard` wrapper record needs
  `[NamesContentFrom("Header")]` for its fields to count as labeled.

- **Reactor's built-in end-user strings can be translated (Global Readiness review).** Text Reactor
  renders into an app, such as the DataGrid's "Loading..." and "No data to display", the
  `ContentDialog` "OK" default, `StandardCommand` labels, `Validate.*` messages, the neutral
  render-error text, and the screen-reader names and announcements of charts, PropertyGrid and
  docking, now resolves through `ReactorStrings`. An app that copies its `.resw` files to the output
  for `ReswResourceProvider` gets them translated by adding `Strings/<locale>/Reactor.resw`, and
  `ReactorStrings.Resolver` overrides them in code. `ReactorStringKeys` and `DockingStringKeys` list
  the keys and `ReactorStrings.Defaults` the English text, which is unchanged. Docking strings now
  fall back to `Reactor.resw` after `DockingStrings.Resolver`. The `Loc` generator and
  `mur loc prune` leave `Reactor.resw` alone. See the Localization guide.

- **`TreeView<T>` takes `.Set(...)` (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** `TreeView<T>(...).Set(tv => ...)` configures
  the native `TreeView` on mount and on every update, as `ListView<T>`, `GridView<T>` and the
  node-mode `TreeView` already do.

- **Generated wrappers of `ButtonBase`-derived controls take a Reactor `Command` (spec 058 §8.5,
  issue [#1793](https://github.com/microsoft/microsoft-ui-reactor/issues/1793)).** `[GenerateReactorWrapper]` on a control such as the Toolkit `SettingsCard` now
  surfaces `Command? Command`, a `command:` factory parameter and a `.Command(cmd)` modifier. A click runs the command (an
  `OnClick` callback takes precedence, and a command that can't run never runs), the control is
  disabled while `Command.IsEnabled` is false, and the description, accelerator and access key are
  applied, as with `Button(Command)`. A command with an action also turns on the click's gating
  bool, so `SettingsCard(command: save)` is clickable as with `onClick`. The label shows only where
  `[WrapCommand]` maps it:
  `[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]` fills those
  control properties from the command when the element leaves them unset, and `REACTORGEN024`
  reports a target it can't map. The building blocks are public on `CommandBindings`
  (`Invoke`, `EffectiveCallback` and the `BindCommand` descriptor entry), so hand-written
  descriptors get the same behaviour.

- **A generated wrapper's event turns on the bool that gates it (spec 058 §8, issue [#1794](https://github.com/microsoft/microsoft-ui-reactor/issues/1794)).** When
  a wrapped control has a surfaced `{Event}` and a settable `bool Is{Event}Enabled`, setting
  `On{Event}` writes `Is{Event}Enabled = true` while the element leaves it unset, so the Toolkit
  `SettingsCard(onClick: …)` is clickable without `isClickEnabled: true`. An explicit value still
  wins, and dropping the callback clears a DP-backed property back to the control or style default.
  `[WrapEvent("E", Enables = "Prop")]` names a bool that doesn't follow the convention (and works in
  descriptor-only mode), `Enables = ""` turns the pairing off, `REACTORGEN020` reports an
  `Enables` that isn't a public settable `bool`, and `REACTORGEN021` warns when an explicit `Enables`
  pairs nothing.

- **Wrapper generator: text-or-element slots and descriptor-mode metadata registration (spec 058).**
  `[WrapElementSlot("HeaderContent", ControlProperty = "Header", TextProperty = "Header")]` writes the
  string while the element is null, so an `object` property such as a Toolkit `Header` keeps its
  native string behavior (`REACTORGEN017` rejects a non-`object` target, `REACTORGEN018` a
  non-`string` text member, one that is the slot itself, or an undeclared one on a descriptor-only
  record). `[GenerateReactorDescriptor(..., RegisterAssembly = true)]` registers a third-party
  control's XAML metadata, including for a library's own subclass of that control, and
  `REACTORGEN019` warns when such a descriptor sets neither value. A descriptor for a non-public
  control is generated `internal`, and a nullable `Items` record member maps to an empty list
  (issue [#1505](https://github.com/microsoft/microsoft-ui-reactor/issues/1505)).

- **Wrapper generator: icon slots take `IconData` (spec 058, issue [#1795](https://github.com/microsoft/microsoft-ui-reactor/issues/1795)).** A
  `[WrapElementSlot]` on an `IconElement` property, such as a Toolkit `SettingsCard.HeaderIcon`,
  is now `IconData?` on the record and factory, so callers write `headerIcon: FontIcon("\uE701")`
  instead of `headerIcon: Icon(FontIcon("\uE701"))`. The generator mounts `Icon(data)` with the
  slot's usual in-place reconcile, ownership and release rules, and equal icon data keeps the
  mounted icon. A property typed as a concrete icon such as `FontIcon` stays an element slot. A slot member the record declares decides the type, so a full wrapper that needs a
  custom icon element declares `public Element? HeaderIcon { get; init; }`, and a
  `[GenerateReactorDescriptor]` record opts in by declaring it `IconData?`. Existing full wrappers
  that passed an element to an `IconElement` slot need one of the two changes.

- **Generated wrappers get fluent modifiers (spec 058 §5.5, issue [#1792](https://github.com/microsoft/microsoft-ui-reactor/issues/1792)).** A
  `[GenerateReactorWrapper]` record now also gets a type-preserving modifier per surfaced value
  property, element slot, controlled change callback and event, in a generated
  `static partial class {Element}Extensions`, so `SettingsCard(header: "Wi-Fi").Description("On").Click(onClick)`
  reads like a built-in. Events use the bare event name (`Click`), not `OnClick`, which is the record's
  delegate property. A name that is already a core modifier for every element (`Width`, `Margin`,
  `IsEnabled`, …) or a member of the record is skipped and reported as `REACTORGEN022` (Info), and a
  conflicting `{Element}Extensions` type is reported as `REACTORGEN023`. `GenerateModifiers = false`
  turns them off. Upgrading: if you already hand-wrote modifiers in a non-partial
  `{Element}Extensions` class, make it `static partial` (same-named members in it win) or set
  `GenerateModifiers = false`.

- **`.TransformOrigin(x, y)` sets a size-relative pivot for `.Scale()` and `.Rotation()` (spec 066
  §8, issue [#773](https://github.com/microsoft/microsoft-ui-reactor/issues/773)).** `(0.5f, 0.5f)` is the centre. The pivot is a compositor expression on the
  element's visual size, so it follows resizes, and hit-testing and UI Automation bounds honour it. It
  works with `.InteractionStates`, `.Keyframes`, `.Transition` and navigation, and `x` is
  flow-relative (`0` is the right edge in a right-to-left layout). A `.CenterPoint()` on the same
  element becomes a pixel offset added to the origin, and animating it (`.Animate()`, `WithAnimation`)
  animates that offset. The default pivot is still the leading top corner. Navigation's DrillIn now uses the same
  binding, and puts back a page's own origin when it ends.

- **The `Microsoft-UI-Reactor-Perf` trace now says whether a render was worth it (spec 023
  §10.3–10.4, issue [#1538](https://github.com/microsoft/microsoft-ui-reactor/issues/1538)).** Schema revision 3 appends `memoMiss` to `ComponentRender` Start,
  `changes` and `ownStateSets` to `ComponentRender` Stop and `ownStateSets` to `Effects` Stop, and adds
  a `ComponentSkip` event (id 13) for each memo hit. `changes` is `0` for a render that changed
  nothing on screen, and `ownStateSets` counts the state writes a component's render and effects
  made (spec 023's setState fan-out check). Everything is at level 4 under the `Pass` and
  `Component` keywords that `winapp perf` records, and only appends fields or adds an id, so
  existing decoders keep working. See `docs/reference/perf-trace-events.md`.

- `REACTOR_PERF_001` suggests combining adjacent `Width`/`Height` calls on built-in
  element construction with `Size`. The code fix preserves argument evaluation order
  and only rewrites calls that bind to Reactor's combined modifier (spec 034 §A).

- **A Toolkit compatibility harness checks the wct-controls sample's wrappers.**
  `tests/ToolkitCompatibility` can run the 25 Windows Community Toolkit controls the sample
  wraps under JIT and NativeAOT, each unpackaged, as a registered loose layout and as an
  installed MSIX (x64). When the OS text scale is already above 100%, it also measures text
  fit in `SettingsCard` and eleven other header, item and panel controls. Checks it can't
  complete, such as the high-contrast appearance review, are reported as blocked instead of
  passed, and it changes no desktop settings (issues [#1504](https://github.com/microsoft/microsoft-ui-reactor/issues/1504), [#1602](https://github.com/microsoft/microsoft-ui-reactor/issues/1602)).

- **`REACTOR_ANIM_004` (warning) catches facade transforms written through `.Set` on an
  element that uses the composition visual (spec 066 §9.1, issue [#1642](https://github.com/microsoft/microsoft-ui-reactor/issues/1642)).** It warns when
  `.Set` writes `Rotation`, `Scale`, `CenterPoint`, `RotationAxis`, `TransformMatrix` or one
  of the `*Transition` properties, or calls `StartAnimation`, on a chain that also uses
  `.Animate`, `.InteractionStates`, `.Transition`, `.Keyframes`,
  `.LayoutAnimation`/`.SpringLayoutAnimation`, `.ScrollLinked`, an `.OpacityTransition`,
  `.ScaleTransition`, `.RotationTransition` or `.TranslationTransition`, or a transform
  modifier (`.Scale`, `.Rotation`, `.Translation`, `.CenterPoint`, `.TransformOrigin`). Those
  modifiers take the visual, and WinUI then throws on facade writes. A code fix rewrites a
  single-assignment `.Set` of `Rotation`, `Scale`, `CenterPoint` or a `*Transition` property
  to the matching modifier. The rule also flags a `.Set` `Translation` write next to
  `.Translation(…)`, which WinUI ignores once translation is enabled on the visual. That case
  has its own message and no fix. The rule checks `.Set` only, so a facade write in
  `.OnMount(...)` surfaces at run time.

- **New and rewritten pages in the user guide.** Get started has a new Installation page, a
  step-by-step "Your first app" tutorial (it replaces "Getting started"), and a rewritten
  "Thinking in Reactor". "Reactor vs. XAML" is merged into "Coming from XAML", and its old URL
  redirects.
  Tools has new pages for hot reload and live preview, Devtools, the analyzers (one section
  per `REACTOR_*` ID), the `mur` CLI, and building with AI agents. New guides cover Native
  AOT, the sample apps, services and dependency injection, and desktop integration (tray
  icons, the taskbar, launch activation, file pickers, the clipboard, and drag and drop)
  (PR [#1692](https://github.com/microsoft/microsoft-ui-reactor/issues/1692)).

- **The API reference covers the whole public API.** It used to list only the hooks. The
  generator now writes a page for every public hook, component, element, factory group,
  modifier group and type in `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced`, from
  the XML docs and the built DLLs. Pages are grouped into 22 categories, such as Hosting and
  windows, Theming, Data, Animation, Validation, Charting, Docking, Markdown and Win2D canvas,
  and every Advanced page says which package it comes from.
  Each entry shows its signature, a parameter table with defaults, examples and links to the
  matching guide. Links from the guides go to the right section of the right page. Run
  `compile --reference-only` to regenerate only the reference, and add
  `--reference-nav-out <path>` to also write its `nav.json` groups. A `--ci` compile fails if
  either package's build is missing. The old per-hook pages redirect to their new sections
  (PR [#1691](https://github.com/microsoft/microsoft-ui-reactor/issues/1691), issue [#1721](https://github.com/microsoft/microsoft-ui-reactor/issues/1721)).

- **The docs site has a Changelog page.** `/changelog` lists every release with its date,
  and each release has its own page with the Added, Changed and Fixed notes from
  `CHANGELOG.md`, plus an RSS feed at `/changelog/rss.xml`. The site build generates it, so
  links to guide pages become site links and `#1234` references link to GitHub. The header
  and the footer link to it (PR [#1692](https://github.com/microsoft/microsoft-ui-reactor/issues/1692)).

- **Guide pages can use tabs, steps and copyable prompts.** Templates mark them with
  `<!-- tabs -->`, `<!-- steps -->` and `<!-- prompt -->` comments, so `docs/guide` still reads
  as plain Markdown on GitHub, and the site turns them into Blume's Tabs, Steps and Prompt
  components. Installation, Build with AI, the Visual Studio extension and Hot reload use them,
  for example one tab each for `winapp`, `dotnet new` and a coding agent. The markers are
  described in `docs/_pipeline/ai-author-skill.md` (PR [#1692](https://github.com/microsoft/microsoft-ui-reactor/issues/1692)).

- **The user guide has a Security page.** [Security](/microsoft-ui-reactor/0.1.0-preview.19/guides/security), under "Ship your
  app", collects the guidance for apps built with Reactor in one place: keeping
  `Microsoft.UI.Reactor.Devtools` and the `Reactor.DevtoolsSupport` switch out of shipped builds
  and how the preview server is protected, setting a `RenderErrorHandler`, rendering untrusted
  Markdown, treating `.resw` strings as trusted content, getting signed packages,
  and reporting vulnerabilities through `SECURITY.md`. The Devtools and Packaging pages and the
  [threat model](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/security/threat-model.md) link to it (PR [#1880](https://github.com/microsoft/microsoft-ui-reactor/issues/1880)).

## Changed

- **A nested component's effects run after the commit (spec 009, [#1918](https://github.com/microsoft/microsoft-ui-reactor/issues/1918)).** `UseEffect` callbacks and
  cleanups of a component below the root ran right after its `Render()`, before its output reached
  WinUI, so an effect that read a control saw the previous render. They now run once the whole pass
  is applied and attached, in the order the components rendered, with the root's effects last as
  before. **Behavior change:** a component's children now render and mount before its effects run.
  A value they read while rendering can't be prepared in an effect any more: compute it during
  render (`UseMemo`), or set state. An effect that subscribes to a source should read it once more
  after subscribing, in case a child changed it, or use `UseExternalStore`. `UseObservable`,
  `UseCollection`, `UseValidationContext`, `Pending` and the window hooks still subscribe right after
  the render. The effects of a component that an `ErrorBoundary` discards before the commit no
  longer run. In the `Microsoft-UI-Reactor-Perf` trace nested effects have their own `Effects`
  spans, and `ComponentRendered` no longer counts their time.

- **A state change renders only the component that owns it ([#1921](https://github.com/microsoft/microsoft-ui-reactor/issues/1921)).** Before, a setter in
  any component also re-rendered every component above it and the root, and each of them
  reconciled all of its children, even when their props were unchanged. Now only the
  component that set state renders. The pass still starts at the root, but an ancestor
  whose own render can be skipped (unchanged props or memo dependencies, or an element it
  was handed again unchanged, including a function component or a `ShouldUpdate` that
  always returns true) walks down its existing output to the component instead of
  rendering. When only components asked for a pass, the root's `Render()` is skipped too, and
  a list whose children array is unchanged visits only the children that lead to the change.
  Ancestors' effects don't run. **Behavior change:** a parent or root `Render()` that read
  shared mutable state and relied on a child's setState to refresh it won't run for that
  update any more. Move that value into state or a context. A component in flyout or popup
  content, which isn't in the root's visual tree, still makes its ancestors render. Those
  ancestors, and the root, now report the new render reason `escalated` instead of `state`
  on `ComponentRendered` and the perf provider's `ComponentRender`, as does one that retries
  its render while it shows an error fallback.

- **Breaking: DataGrid's client-side sort and filter use declared column accessors instead of
  reflection (spec 020 §11.3, issue [#1873](https://github.com/microsoft/microsoft-ui-reactor/issues/1873)).** Hidden and computed columns participate through
  `FieldDescriptor.GetValue`, removing the two trimming suppressions from this path. A sort or
  filter field that does not name a declared column is ignored by the grid's fallback, even
  when a public CLR property has that name; requests handled by the data source are unchanged.
  **Migration:** declare a column whose `GetValue` reads that property, then hide the column
  with `HideColumn` if it should not be displayed. Hidden columns remain available to the fallback.

- **A Context provider no longer slows down skipped children (spec 009, [#1920](https://github.com/microsoft/microsoft-ui-reactor/issues/1920)).** While any
  provider was active, every child the reconciler skipped paid a native read plus a walk of its
  subtree to look for a consumer whose value changed, even in passes where no provided value
  changed. That check now runs only below a provider (or `RequestedTheme`) that changed in the
  current pass, or in a subtree coming back after missing such a pass (a cached navigation page,
  list rows whose refresh was deferred). It also applies the skipped child's own provided values
  first, so a child that overrides a context no longer takes the full update path. On the
  `contexts` stress workload from [#1916](https://github.com/microsoft/microsoft-ui-reactor/issues/1916) (1,000 leaves under 16 providers) a one-leaf update went
  from about 4.2 ms to 0.7 ms, on par with having no providers. Values a custom handler pushes
  through `MountContext.PushContext` / `UpdateContext.PushContext` have no previous value to
  compare, so they keep the previous check below them, and that handler's next update counts as
  a provider change.

- **A component's own state change costs less in a large tree (spec 009, [#1921](https://github.com/microsoft/microsoft-ui-reactor/issues/1921)).** Reactor used to
  scan every mounted component to find the ones that asked for a render. It now keeps a list of
  them. A panel on the way to the change whose children array is unchanged no longer looks for
  keys among its children.

- **Fewer allocations when updating mounted controls (spec 047 §3).** A control
  carrying `ReactorState` now keeps its managed WinRT wrapper until unmount, detach
  or pool return, so reading it back from a panel reuses the wrapper instead of
  building a new one. On the StocksGrid stress harness at 50% updates this cut
  allocations per render by about 22%, cut gen0/gen1 GCs by about a third and
  halved gen2 GCs. A subtree app code removes without Reactor unmounting it is
  collected at the next full GC rather than earlier.

- **Fewer allocations when elements are built and compared (spec 034 Component A,
  spec 067 §7).** Rarely used modifiers, such as event handlers, gestures, tooltips, flyouts,
  transforms, borders and inline insets, now live in small shared groups that are allocated only
  when set. Common layout and text properties take less space, an element whose only extra is an
  attached property such as `.Grid(row, column)` uses a small holder, and an element without
  animations shares one empty declaration (PRs [#1900](https://github.com/microsoft/microsoft-ui-reactor/issues/1900) and [#1974](https://github.com/microsoft/microsoft-ui-reactor/issues/1974)). An element whose own properties
  changed is found to differ before its modifiers and attached properties are compared, and an
  update without gestures, drag and drop or reference modifiers no longer allocates for them (PR
  [#1899](https://github.com/microsoft/microsoft-ui-reactor/issues/1899)). The check that skips an unchanged element no longer allocates for its theme bindings,
  context values or resource overrides, and a repeated single theme brush finds its cached style
  without building a key string (PR [#1972](https://github.com/microsoft/microsoft-ui-reactor/issues/1972)). `UseMemoCellsByIndex` no longer reads or copies the
  whole item list when only some items changed. On the StocksGrid stress harness at 50% updates,
  [#1900](https://github.com/microsoft/microsoft-ui-reactor/issues/1900), [#1899](https://github.com/microsoft/microsoft-ui-reactor/issues/1899) and [#1974](https://github.com/microsoft/microsoft-ui-reactor/issues/1974) cut allocations per render by about 25%, 10% and 17%, each measured
  against the code just before it. Components, `Memo` and error boundaries also skip an internal
  lock on every mount and update in an app that hasn't used a templated list, a lazy stack,
  `ItemsRepeater` or `ItemsView` (issue [#1922](https://github.com/microsoft/microsoft-ui-reactor/issues/1922)).

- **Input formatting, Markdown and charts allocate less (PR [#1972](https://github.com/microsoft/microsoft-ui-reactor/issues/1972)).** The phone and currency
  formatters, input masks, hex colors, padded grid track strings, Markdown link labels and D3 path
  building no longer create temporary strings and arrays. Parsing 100 Markdown paragraphs with
  reference links allocates about half as much, and a 100-point natural spline about 60% less. The
  output is unchanged.

- **`Microsoft.UI.Reactor` now depends on `Microsoft.Extensions.Logging.Abstractions` 11.0.1 (was
  10.0.14).** It still targets `net10.0`. An app or library that references an older version of
  that package directly gets restore error `NU1605`, so update the reference to 11.0.1 or later,
  or remove it. The `System.Drawing.Common` minimum moves from 10.0.14 to 10.0.16. The Windows App
  SDK, WinUI and Win2D minimums are unchanged (PRs [#1521](https://github.com/microsoft/microsoft-ui-reactor/issues/1521), [#1881](https://github.com/microsoft/microsoft-ui-reactor/issues/1881) and [#1937](https://github.com/microsoft/microsoft-ui-reactor/issues/1937)).

- **A Grid keeps its row and column definitions when the tracks are unchanged (spec 033 §1).**
  `Grid(columns, rows, ...)` builds a new `GridDefinition` every render, and the definitions were
  compared by instance, so every render cleared and re-added all `RowDefinitions` and
  `ColumnDefinitions` (140 native objects per render on the 70x70 StocksGrid stress harness). They
  are now compared by track value, so an imperative edit to those definition objects survives a
  re-render that leaves the tracks unchanged. Treat the track arrays as immutable once passed.

- **Grid, Canvas and VariableSizedWrapGrid no longer rewrite every child's attached props on each
  update (spec 047 §14).** The panel post-pass used to read every child back from the panel and
  rewrite its `Grid.Row`/`Column` or `Canvas.Left`/`Top` after each update, which made a large grid
  that changes a few cells pay for all of them (about a fifth of the reconcile time on the
  4,900-cell StocksGrid stress harness). When a pass keeps every control in place, only children
  whose attached hints changed, or whose own `.Set(...)` setters ran, are rewritten now. Third-party
  `Panel<>` strategies opt in with the new `Panel<>.PerChildAttachedReadsAttachedOnly` (or
  `[WrapPanelChildren(ReadsAttachedOnly = true)]`); without it, their `PerChildAttached` hook still
  runs for every child. A write to one of those attached DPs from a ref or effect is no longer
  overwritten on every render, only when the hook next runs for that child.

- **Button-family `Content` follows the element-slot rules (spec 058, issue [#1801](https://github.com/microsoft/microsoft-ui-reactor/issues/1801)).** On
  `Button`, `HyperlinkButton`, `RepeatButton`, `ToggleButton`, `ThreeStateToggleButton`,
  `DropDownButton`, `SplitButton`, `ToggleSplitButton`, `CheckBox`, `ThreeStateCheckBox` and
  `RadioButton`:
  - A `.Set(c => c.Content = ...)` setter now wins over a declared `ContentElement`, as it already
    did over the label. The declared child stays mounted, is updated in place and is torn down once.
    The default automation name still comes from the declared element or label, so set
    `.AutomationName(...)` when a setter shows something else.
  - When neither an element nor a label is declared any more (a `CheckBox` without a label, say),
    `Content` is cleared, so a style value shows, instead of set to a local `null`. Removing the
    element while a label is declared shows the label, as before.

- **`DataGrid` always pages through `UseDataSource` / `UseInfiniteResource` (spec 020 §11.3,
  issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** The hook path that `ReactorFeatureFlags.UseHookBasedPaging` turned on is now the
  only one, and it does what the old default did: a sort or filter the source can't run
  server-side (no `ServerSort` or `ServerFilter`) loads the rows in one request, capped by
  `DataGridState<T>.MaxClientFallbackPageSize`, and sorts or filters them in the grid. Differences
  you can see:
  - In that client-side mode, `TotalCount` is the number of rows the grid shows, also when only a
    sort runs client-side (it was the source's count).
  - `DataGridState<T>.LoadDataAsync` loads through the same `InfiniteResource<T>`, now exposed as
    `RowsResource`, and completes once the first page is in. A failed first page throws and shows
    as `LoadState.Error` on `RowsResource`. It used to throw only while the grid sorted or filtered
    on its side; a source that pages on the server failed silently into the page cache. A load that
    a newer one replaces completes instead of waiting for its rows.
  - Shift-click selects the range without a `visibleOrder` whenever every row is loaded, for example
    a `ListDataSource` that fits in one page. It used to only for client-side sorted or filtered
    rows.

- **`UseInfiniteResource` no longer allocates a row array the size of `TotalCount` on every page
  change (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** `InfiniteResource<T>.Items` is now a view over the loaded pages, so a
  source that reports millions of rows costs no more than the pages it has loaded. A page dropped
  by `MaxLoadedPages` also releases its `QueryCache` entry, which the cache then evicts after
  `CacheTime` instead of holding every page the resource loaded.

- **Modifier brushes and font families are compared by value before they're written (spec 067 §6.6,
  §13 Q5).** `.Background()`, `.BorderBrush()`, `.Foreground()` and `.FontFamily()` used to write a
  fresh brush or font family every time an element updated for another reason, even when the colour
  or family was the same, which marked the control for redraw. That hit any element declaring a hex
  or named colour string (`.Foreground("Red")` allocates a new brush per render) or a new
  `SolidColorBrush`. Now an equal solid-colour brush or font family is skipped, and the control
  keeps the instance it already has, so to change a brush in place mutate the one on the control or
  declare a different value. Gradient and other brushes still compare by instance, and so does the
  foreground of a control with `.InteractionStates()`. On a 4,800-cell grid whose updates leave the
  colours alone, updates per second rose 5% when the text changed and 156% when only an automation
  id did, and they didn't change when every colour changed. A `TextBlock`'s `.FontFamily(family)`
  modifier now also wins over its record `FontFamily` on every update, as it already did at mount,
  and removing the modifier shows the record font again. A modifier a flyout declares on its target
  now wins over the target's record `Background` or `BorderBrush` (Border, Canvas) or
  `FontFamily` (TextBlock) on every update too, and when the flyout drops that
  modifier the target's record shows again instead of the property being cleared. When an update
  changes or removes the `Background` or `BorderBrush` of an interaction state that is showing, the
  new brush (or the normal one) shows right away instead of at the next pointer change.

- **`ContentDialog(...)`'s `primaryButtonText` defaults to `null`, meaning "OK" or its translation
  (Global Readiness review).** Passing text works as before, and an explicit `null` now also gives
  "OK". `ReswResourceProvider` now also
  remembers a missing `.resw`, so a file added after the first lookup is picked up only by a new
  provider.

- **The built-in render-error fallback shows exception details only in Debug builds or under a
  debugger (issue [#1291](https://github.com/microsoft/microsoft-ui-reactor/issues/1291)).** With no `RenderErrorHandler` configured (or one that returns
  `null`), a render failure used to show the full exception text, stack trace included, in
  every build, so a shipped app could disclose it to end users. It now does so only when the
  app was built in Debug or a debugger is attached (checked when the error happens). A Release
  build without a debugger shows a neutral "Something went wrong." message. App-configured
  handlers work as before, and the `--devtools run` preview always shows the details. The new
  `ReactorRenderErrorDetails` MSBuild property overrides the configuration default: `false`
  hides the details in Debug too (an attached debugger still shows them), and `true` restores
  the old behaviour in Release (don't ship that). The exception is logged through `ReactorApp.AppLogger` (or the host's own logger)
  when one is configured; none is by default, so set one to keep a record. The DataGrid's
  default load-error placeholder follows the same rule: its exception type and message show
  only when details are on.

- **`TreeView<T>` keeps the nodes a user expanded or collapsed across re-renders (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).**
  The `IsExpanded` selector is written to a node when the node is created, and again only when
  the value it declares for that item changes. Before, every update wrote it back, so any
  re-render or `Theme.NotifyResourcesChanged` collapsed what the user had expanded. To drive
  expansion from state, change what the selector returns for that item.

- **`mur loc translate` leaves regional conventions to the target locale tag (spec 005 §10.2).**
  The Spanish and Portuguese prompt hints now ask for the spelling, vocabulary and forms of
  address conventional for the target locale instead of prescribing a variant, and the Chinese
  hint picks the script only from a `Hans`/`Hant` script subtag. A `zh-Hant`/`zh-HK` target no
  longer gets a Simplified Chinese hint.

- **A generated wrapper of a `ButtonBase`-derived control no longer surfaces the native
  `ICommand Command` (spec 058 §8.5, issue [#1793](https://github.com/microsoft/microsoft-ui-reactor/issues/1793)).** The name now holds the Reactor `Command`.
  **Migration:** wrap an MVVM command with `command: CommandInterop.FromCommand(vm.SaveCommand, "Save")`
  to keep the new behaviour. To keep the native `ICommand`, set it with `.Set(c => c.Command = myCommand)`,
  or keep it as a property under another name with `[WrapAlias("NativeCommand", "Command")]`.
  `Exclude = new[] { "Command" }` opts out of the Reactor command.

- **Breaking: wrapper generator full wrappers infer element and text-or-element slots (spec 058
  §8.4, issue [#1797](https://github.com/microsoft/microsoft-ui-reactor/issues/1797)).** A `UIElement`-typed property other than the content slot
  (`SettingsExpander.ItemsHeader`) becomes an `Element?` slot instead of being dropped, or an
  `IconData?` icon slot when typed exactly `IconElement` (`SettingsCard.HeaderIcon` and
  `ActionIcon`). A content-like `object` property (`Header`, `Description`, `Footer`, `Title`,
  `Subtitle`, `Placeholder*`, `*Header`, `*Footer`, `*Content`, or one with a `{Prop}Template`
  companion) becomes a `string?` plus an `Element?` `{Prop}Content` (`{Prop}Element` when the
  name already ends in `Content`), so a bare `[GenerateReactorWrapper(typeof(SettingsCard))]`
  needs no `[WrapElementSlot]`. Data properties (`CommandParameter`, `Tag`, `ItemsSource`,
  `SelectedItem`, `Value`) stay `object?` values. Strings, null and positional calls keep
  working: the converted parameter keeps its place and new ones go after the events. What
  breaks is passing any other value to a converted property, and passing a string to a
  `Content` that is not the content slot (an items host's `SettingsExpander.Content`), which is
  now element-only. To keep the old `object?` shape, add `[WrapOneWay("Header")]` or set
  `ObjectProperties = ObjectPropertyMode.Value`. A DP-backed slot now reads its property through
  `GetValue`, so a style value of another type (the glyph string an earlier Toolkit preview
  gave `ActionIcon`) can't throw.

- **A concrete brush modifier now wins over the record brush on every update, as it already did at
  mount (spec 047 §6.2, issues [#1780](https://github.com/microsoft/microsoft-ui-reactor/issues/1780), [#1781](https://github.com/microsoft/microsoft-ui-reactor/issues/1781)).** This covers a `Border`'s `.Background(brush)`
  and `.BorderBrush(brush)` against its record `Background` and `BorderBrush`, and a `Canvas`'s
  `.Background(brush)` against its record `Background`. Before, whichever of the two had changed
  last won. Removing the modifier shows the record brush, and setting the record to `null` with no
  modifier releases the property, so a `.Background(Theme.X)` or `.BorderBrush(Theme.X)` brush,
  which still yields to the record, shows again.

- **Wrapper generator: element slots track the child they mounted and give back the
  control's default (spec 058, issue [#1796](https://github.com/microsoft/microsoft-ui-reactor/issues/1796)).** A `[WrapElementSlot]` now reconciles, unmounts
  and releases only the child it put in the control property. A value written there by a
  `.Set(...)` setter or an `OnUnmount` callback is left alone, and the slot's own child is
  still torn down. When the element is removed or the control unmounts, a slot backed by a
  dependency property no longer writes null: it puts back the local value the property held
  before the slot first wrote it, such as the chevron some Toolkit versions set on
  `SettingsCard.ActionIcon` in the constructor. With no such value the property is cleared,
  so a style value shows. A `null` slot means the control's default, and `Empty()`
  suppresses it.

- ReactorGallery now looks closer to WinUI Gallery. Category labels are sentence case
  ("Date & time"), every card has an image, the nav uses WinUI Gallery's category glyphs, and
  page titles use the regular title weight. Category keys, deep-link slugs and the search index
  are unchanged.

- **`.Scale()`, `.Rotation()`, `.Translation()`, `.CenterPoint()` and the
  `.OpacityTransition()`, `.ScaleTransition()`, `.RotationTransition()` and
  `.TranslationTransition()` modifiers always use the composition visual (spec 066 §9 rows 1
  to 4, issue [#1630](https://github.com/microsoft/microsoft-ui-reactor/issues/1630)).** A non-identity transform or any of the four transitions takes the
  element's visual the first time it is applied. An identity value (`.Scale(1)`,
  `.Rotation(0)`) on a control whose visual wasn't taken writes nothing. On such an element:
  - `fe.Scale`, `fe.Rotation` and `fe.CenterPoint` read back identity. Read
    `ElementCompositionPreview.GetElementVisual(fe)` instead.
  - WinUI rejects a `.Set(...)` or `.OnMount(...)` that writes `Rotation`, `Scale`,
    `CenterPoint`, `RotationAxis`, `TransformMatrix` or a XAML `*Transition` property after
    the visual was taken. A `.Set` write of `Rotation`, `Scale` or `CenterPoint` still works
    on mount (the value moves to the visual), but not on a later render.
  - WinUI ignores `fe.Translation` writes once the element declares `.Translation()`.

  **Migration:** move the write into the modifier, for example
  `.Set(fe => fe.Rotation = 45).Scale(2)` becomes `.Rotation(45).Scale(2)`. The new
  `REACTOR_ANIM_004` flags the `.Set` form at build time, and a `DiagnosticLog` warning names
  the modifier when WinUI rejects a `.Set` or `.OnMount` write, or when a property user code
  set keeps Reactor from taking the visual. Taking the visual costs about 0.1 ms per element
  the first time, and the pool reuses such controls with their visual.
  `ReactorDiagnostics.GetAppliedProperties` reports the four transform modifiers as
  `Visual.Scale`, `Visual.RotationAngle`, `Visual.Translation` and `Visual.CenterPoint`
  instead of `UIElement.*`.

- **Breaking: each package's main assembly is now named after the package (issue [#1664](https://github.com/microsoft/microsoft-ui-reactor/issues/1664)).**
  `Reactor.dll` is now `Microsoft.UI.Reactor.dll` and `Reactor.Advanced.dll` is now
  `Microsoft.UI.Reactor.Advanced.dll`, matching the `Microsoft.UI.Reactor` and
  `Microsoft.UI.Reactor.Advanced` package ids (`Microsoft.UI.Reactor.Devtools.dll` already
  matched). The bundled helper `Reactor.Wrappers.Abstractions.dll` keeps its name. Namespaces and
  package ids don't change, but upgrade `Microsoft.UI.Reactor`, `Microsoft.UI.Reactor.Advanced` and
  `Microsoft.UI.Reactor.Devtools` together: an older Advanced or Devtools package references the
  `Reactor` assembly and fails to load next to the new core. Also update anything that names the
  files or the assembly, such as assembly-qualified type names (`"…, Reactor"`),
  `InternalsVisibleTo`, `TrimmerRootAssembly`, signing or coverage filters, and
  `ms-appx:///Reactor/…` paths, which are now `ms-appx:///Microsoft.UI.Reactor/…`. A file-based app
  saved as `reactor.cs` no longer collides with Reactor. `mur --create` now refuses the
  name `Reactor`, because its generated solution already has a project with that name.

- **`.Animate(curve, properties)` animates only the properties it names (spec 066 §5.3).** A
  `.Scale()`, `.Rotation()`, `.Translation()` or `.CenterPoint()` change on an element whose
  `.Animate(...)` excludes that property used to animate with its curve anyway. It now jumps, or
  follows the element's transition for that property.

- Opt-in Markdown text selection supports double-click to select a word and
  triple-click to select a text surface, including drag extension by either unit.
  A selection drag can now start on a release-mode custom link button without
  activating the link, and clicking outside a message's text clears its selection
  (PR [#1631](https://github.com/microsoft/microsoft-ui-reactor/issues/1631)).

- Mixed keyed/unkeyed panel reorders match unkeyed middle children by position
  without allocating fallback key strings. Explicit keys resembling the legacy
  fallback format retain their existing collision behavior (spec 042 §2).

- Layout fluent modifiers copy the existing layout bucket directly instead of
  constructing a temporary delta to merge. Chained sizing, spacing, alignment,
  visibility, and theme updates preserve immutable snapshots and last-write
  precedence with fewer allocations. D3 rectangle/circle builders and PropertyGrid
  array-item buttons also combine width/height updates with `Size`, avoiding an
  intermediate layout, modifier, and element copy per shape/button (spec 034 §A).

- `VirtualList` with default positional keys no longer projects every key on
  unchanged-count updates; realized content and callbacks still refresh. Its memoized
  index source is now an immutable range instead of an allocated integer list, reducing
  mount/count-change storage. Custom key selectors retain keyed reconciliation (spec 042 §4).

- A keyed `LazyVStack` / `LazyHStack` / `ItemsRepeater<T>` list that reverses or sorts most of
  its rows now applies the reorder as one collection `Reset` that keeps every row, instead of
  one `Move` per row. Rebuilding a keyed list's rows (mount, or the churn and duplicate-key
  bailouts) also raises one `Reset` instead of one event per row. After a `Reset`, these lists
  keep the rows they had realized: a row still in view keeps its control without being
  re-measured, and reordering back finds most rows' own containers instead of re-rendering
  them. Keyboard focus comes back to the element that had it when its row stays on screen, and
  otherwise goes to the nearest visible row. On the light-UI benchmark, reversing 1,000 rows
  takes about an eighth of the reconcile time it did (~13 ms to ~1.7 ms), allocates ~24 KB
  instead of ~500 KB, and re-renders about 8 rows. `ListView`, `GridView` and `ItemsView` keep
  per-row moves so their scroll position survives, and so do reorders inside an `Animate(...)`
  (spec 042 §4, issues [#1919](https://github.com/microsoft/microsoft-ui-reactor/issues/1919) and [#1950](https://github.com/microsoft/microsoft-ui-reactor/issues/1950)).

- A keyed list now moves only the rows that change place in a reorder: the rows on a longest
  increasing subsequence of their old positions stay put (spec 042 §4, issue [#1949](https://github.com/microsoft/microsoft-ui-reactor/issues/1949)). Moving one
  row to the other end of the list is one `Move` instead of one per row it passes. On a live
  1,000-row `ListView` that took ~370 ms and now takes ~7 ms, and on a `LazyVStack` it now takes
  ~0.8 ms. Under `Animate(...)`, every row the reorder displaced still gets the
  move animation. On a `LazyVStack`, when a row moves from above the viewport to below it, the
  visible rows now stay in place instead of shifting up a slot. If that row had focus while
  scrolled out of view, focus goes to a visible row rather than following it below the viewport.

- `UseState` setters and both `UseReducer` callbacks defer marshaling closures
  until an off-thread call needs the UI dispatcher. UI-thread and `threadSafe: true`
  invocations avoid those allocations, including unchanged values; callback identity,
  equality checks, and cross-thread dispatch behavior are unchanged (issue [#659](https://github.com/microsoft/microsoft-ui-reactor/issues/659)).

- `UsePersisted` setters also defer marshaling closures until an off-thread call
  needs the UI dispatcher. UI-thread writes avoid these allocations without changing
  equality checks, callback identity, or save-on-unmount scope behavior (issue [#659](https://github.com/microsoft/microsoft-ui-reactor/issues/659)).

- Avoid redundant element copies when assigning keys in built-in component factories,
  DataGrid rows, and resize grips. `WithKey` reuses an immutable element when the
  supplied key is already the same string reference. Different key references still
  produce a copy, and key values and formatting are unchanged (spec 042 §5).

- **`REACTOR_A11Y_003` now covers `ComboBox` and `ToggleSwitch` (issue [#1007](https://github.com/microsoft/microsoft-ui-reactor/issues/1007)).** A bare
  `ComboBox(...)` or `ToggleSwitch(...)` has no UIA name, so screen readers announce an
  unnamed control, but the form-field label rule only checked `TextBox`, `NumberBox`,
  `PasswordBox` and `AutoSuggestBox`. Both are now checked. A `ToggleSwitch` is also labeled by
  its on/off content, which WinUI uses as its name. A `ComboBox` placeholder is not, because
  WinUI only exposes `PlaceholderText` as help text. Projects that build with warnings as errors
  may see new `REACTOR_A11Y_003` errors on unlabeled combo boxes and switches; add `.Header(...)`
  or `.AutomationName(...)`. A label on an enclosing container (`Expander(field).Header(...)`)
  no longer counts for the field inside it. The runtime `AccessibilityScanner` A11Y_003 check
  (devtools) covers the same two controls.

- **The `rotation:` parameter of `.InteractionStates(...)` and `.Keyframes(...)` is now in
  degrees, like `.Rotation()` (issue [#1615](https://github.com/microsoft/microsoft-ui-reactor/issues/1615)).** It used to be passed to the compositor as
  radians, which was never documented. An existing value written in radians now turns
  about 57 times less (π, a half turn, becomes about 3°), so multiply it by 180/π (for
  example `rotation: 0.1f` becomes about `rotation: 6f`). `InteractionStateValues.Rotation`
  and `KeyframeDef.Rotation` follow the same unit.

- **Path markup no longer goes through `XamlReader` or a Reactor parser.** `PathIcon(...)`
  data and `PathElement.PathDataString` (and so `D3Path`/`D3PathTranslated`) are converted
  by WinUI's native path-markup converter via `XamlBindingHelper.ConvertValue`, the same
  converter a XAML `Data="..."` attribute uses. This works under NativeAOT. `D3Path` no
  longer parses its path eagerly on every render. In a local Release benchmark, mounting a
  200-point D3 line dropped from about 39 ms to 0.24 ms (2,000 points: about 600 ms to
  1.8 ms), and path icons converted at least as fast as before. `PathElement`'s `XamlReader`
  strategy always failed (the loaded geometry can't be re-parented), so paths rendered from
  a partial managed parser; relative commands and `S`/`T` now render as XAML does.
  `PathElement` applies its `FillRule` to every new geometry, so it is no longer lost when
  the path changes, and clearing `PathDataString` (to `null` or `""`) now clears the drawn
  path. Data-driven markup the platform rejects, in practice a `NaN` or `Infinity`
  coordinate from corrupt chart data, is not drawn and emits a warning on the
  `Microsoft-UI-Reactor` ETW event source; it used to draw the bad point at (0,0). The
  `Chart()` builder's line and area charts skip non-finite points, leaving a gap.
  Malformed `PathIcon(...)` markup still throws, as before (PR [#1622](https://github.com/microsoft/microsoft-ui-reactor/issues/1622)).

- **The documentation site is now built with Blume instead of MkDocs.** Material for MkDocs
  is no longer developed, so the site at <https://microsoft.github.io/microsoft-ui-reactor/>
  moves to [Blume](https://www.npmjs.com/package/blume), built from the new `docs/_website`
  project. The pages are still generated from `docs/_pipeline/templates` into `docs/guide`.
  Old page URLs redirect to their new location, and links to a section go to where that
  section is now, even if it moved to another page or was renamed. Versions
  published before the move stay MkDocs sites until they are backfilled with `Publish docs`;
  a backfill rebuilds them with Blume, the new version menu and a banner that links to the latest release. `docs/_website/scripts/publish.mjs`
  replaces mike, and the PR docs check now runs a strict Blume build. Contributors preview
  the site with `npm run dev` in `docs/_website` (Node 22.23.4 or newer) instead of Python.

- **Guide pages now open with their title and a one-sentence summary.** Each page in `docs/guide`
  starts with its `#` title, then a short summary that the site shows under the title, then the
  longer overview. Before, many pages put the overview above the title, and 16 pages opened with
  the WinUI reference note; that note now sits just before the first section. Lint rule `TIER_008`
  now counts the overview between the title and the first `##` heading. The site build fails a
  page whose opening paragraph can't be shown as its summary (it has a link or runs over 420
  characters).

- **The docs site has a new home page, a Showcase page and a clearer structure.** The home
  page opens with a banner for the latest Reactor post on the Windows developer blog, links to
  the new Showcase page, and explains that Reactor builds native WinUI apps in C# next to a
  live counter example. It then leads into
  Get started, the developer tools, Guides, Controls, Recipes, API reference and How it works.
  Showcase lists sample apps in the repo, each with a screenshot and a link to its source, and
  a "Submit your app" link opens a new Showcase issue form for open-source apps. The site tabs
  are now Get started, Guides, Controls, Tools, API reference and How it works (it was "Under
  the Hood"). Get started also holds the cheat sheet and the rules of Reactor. Guides is grouped
  into Core concepts, Layout and styling, Building apps, Ship your app, Recipes, and Interop
  and migration. Tools collects hot reload, Devtools, the Visual Studio and VS Code
  extensions, AI agent support, the analyzers, the `mur` CLI and diagnostics.
  The site header and social cards show the WinUI logo next to the Reactor name, and the
  browser tab shows the Reactor icon.

- **The Windows Community Toolkit sample and test pin moves to the stable `8.3.261208`
  (issue [#1599](https://github.com/microsoft/microsoft-ui-reactor/issues/1599)).** It replaces `8.3.260402-preview2` for the wct-controls sample and the selftest
  hosts. `8.3.261203` is skipped because it ships Windows
  assets only for `windows10.0.26100`, which `net10.0-windows10.0.22621.0` apps can't use. The
  sample's `Segmented` now exposes the UIA Selection and SelectionItem patterns, and
  `SettingsCard`'s chevron is a `FontIcon` set in its constructor, which an `actionIcon:` slot
  restores when removed. The shipped Reactor packages don't reference the Toolkit and are unchanged.

## Deprecated

- **The `Microsoft.UI.Reactor.Devtools` package is deprecated** in favour of the WinUI DevTools in
  the winapp CLI (`winapp run . --devtools on`), which need no package. A project that references
  it outside Debug gets build warning `REACTOR_DEVTOOLS_001` (suppress with
  `<NoWarn>$(NoWarn);REACTOR_DEVTOOLS_001</NoWarn>` or
  `<ReactorSuppressDevtoolsDeprecationWarning>true</ReactorSuppressDevtoolsDeprecationWarning>`).
  The package still works and **stays until winapp has its own previewer**: its in-app component
  preview host (`winapp run . --devtools on -- --devtools run <Name>`) and capture server run the
  VS Code live preview panel and the Visual Studio embedded preview, which have no winapp
  equivalent yet. Keep it Debug-only (which does not warn) if you use component previews or either
  editor preview. The `Reactor.DevtoolsSupport` switch is **not** deprecated: `ReactorDiagnostics`
  (on by default in Debug) turns it on, and the WinUI DevTools need it to read C# call sites
  (`ReactorSource`). Reactor keeps its library diagnostics: source mapping, `ReactorTrace` / the
  `Microsoft-UI-Reactor` EventSource, and hot reload.

## Removed

- **`mur devtools` has been removed.** Reactor's developer tools are the WinUI DevTools in the
  winapp CLI 0.9.0 or later: `winapp run . --devtools on` (`--watch` for hot reload with automatic re-attach); agents
  use the winapp CLI with `--json` and the `winui-devtools` skill — the MCP client, `--print-config`
  and `call` are not carried over. The supervisor/launcher, every named verb, `session list/clean`,
  the lockfile reader, endpoint discovery, port ownership and the MCP client are gone. Every
  `mur devtools …` invocation — including bare `mur devtools` and `--help` — now only prints the
  winapp equivalent to stderr and **exits 1** (`mur devtools --help` prints the full table), for
  example `mur devtools tree` → `winapp devtools inspect`, `fire` →
  `winapp devtools invoke-handler <selector> <event>`, `logs` → `winapp devtools logs [--follow]`,
  `--component <Name>` → `winapp run . --devtools on -- --devtools run <Name>` (needs the package).
  `windows.close`, `shutdown` and the `docking.*` tools have no tool equivalent (app behavior).
  There is no opt-out. `mur --create` now points at `winapp run . --devtools on`.

- **The in-app MCP server and the in-app dev menu have been removed from
  `Microsoft.UI.Reactor.Devtools`** (breaking). Inspect, edit and automate a running app with the
  WinUI DevTools instead (`winapp run . --devtools on`; agents: the winapp CLI with `--json` and the
  `winui-devtools` skill). What went:
  - the MCP server (HTTP `/mcp` and stdio), its per-project lockfile under
    `%TEMP%\reactor-devtools\`, its call log and log capture, and the `reload` / `docking.*` /
    UI-automation / property / state / `fire` tools;
  - the `--mcp-port`, `--mcp-transport`, `--devtools-log-level`, `--devtools-logs`,
    `--devtools-logs-capacity` and `--devtools-project` flags (now ignored), and the
    `--devtools app`, `--devtools screenshot` and `--devtools tree` verbs. `--devtools app` is
    ignored with a notice pointing at `winapp run . --devtools on`, and the app runs normally, so
    a launch profile that still passes it keeps working; `screenshot` and `tree` print the winapp
    command (`winapp ui screenshot`, `winapp devtools inspect`) and exit 2, as does winapp's own
    `--devtools on|off|headless` when it is passed to the app instead of to `winapp run`;
  - the public `Factories.DevtoolsMenu(...)`, `RenderContext.UseDevtools()` and
    `IReactorDevtoolsHost.BuildDevtoolsMenu(...)` APIs, the
    `DevtoolsSubverb.App` / `Screenshot` / `Tree` values, the `McpTransport` enum, and the
    corresponding `DevtoolsCliOptions` members (`McpPort`, `Transport`, `LogLevel`,
    `ScreenshotOutputPath`, `ProjectIdentifier`, `LogsDisabled` and `LogsCapacityMb`).

  **Migrating off the dev menu:** use the DevTools overlay toolbar for inspection. For
  app-specific switches, build an ordinary menu (`DropDownButton("Dev", MenuItems(...))`) inside
  `#if DEBUG`; replace `ctx.UseDevtools()` with `#if DEBUG` (or `ReactorApp.DevtoolsEnabled`, which
  is now true only under the in-app preview host); turn on the reconcile-highlight overlay with
  `ReactorFeatureFlags.HighlightReconcileChanges = true`; read keyed-list warnings from
  `ReactorDiagnostics.RecentKeyedListWarnings`. **What stays:** the component preview host, the
  preview capture server (`/frame`, `/status`, `/focus`, `/components`, `/preview`,
  `/references`) and the Visual Studio `--embed` handshake, which the VS Code live preview and
  the Visual Studio embedded preview need — unchanged. The `McpCallStart` / `McpCallStop` ETW
  events stay declared but are no longer emitted. The package no longer depends on
  `Microsoft.UI.Reactor.Advanced`, `Microsoft.Extensions.Logging.Abstractions` or `MessageFormat`.

- **`ReactorFeatureFlags.FocusRevalidation` is removed, so `ResourceOptions.RefetchOnWindowFocus =
  true` no longer needs a second switch (spec 020 §15 Q1, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** The window-focus refetch
  used to need both the per-resource option and this global flag, but the guides and skills only
  taught the option, and following them gave no refetch and no warning. The option still defaults
  to `false`, so the feature stays opt-in. A resource that sets it now refetches when any
  `ReactorHost` window is activated and the entry is past `StaleTime`, at most once per
  `FocusRevalidationService.ThrottleWindow` (30 seconds by default, shared by every host). This
  covers resources on the default `QueryCache`. A host also stops sweeping once disposed, and
  `FocusRevalidationService.OnWindowActivated` is now public so an app hosting Reactor in a
  `ReactorHostControl` can forward its own window's `Activated` event to it. **Migration:** delete
  any `ReactorFeatureFlags.FocusRevalidation = true` line. If you set `RefetchOnWindowFocus = true`
  without the flag and don't want the refetch, drop the option. To sweep on your own schedule
  instead, provide your own `FocusRevalidationService` through `AppContexts.FocusRevalidation` at
  the root of each host (every `ReactorWindow` and `ReactorHostControl`) and call `RevalidateNow()`
  yourself, since hosts only sweep the default one.

- **`ModifiedElement` is removed (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It was a wrapper record kept for code written
  before modifiers were stored on the element, and nothing in Reactor has produced it since
  before the first preview. The fluent modifiers (`.Margin()`, `.Background()`, `.OnMount()` and
  the rest) already store modifiers on `Element.Modifiers`, so only code that built one by hand
  breaks. Replace `new ModifiedElement(inner, mods)` with the fluent modifiers, or with
  `inner with { Modifiers = inner.Modifiers?.Merge(mods) ?? mods }`. The reconciler,
  source publishing and keyed-list diagnostics no longer look through the wrapper.

- **`DataPageCache<T>`, `CacheBlock<T>`, `BlockStatus`, `ReactorFeatureFlags.UseHookBasedPaging`, and
  `DataGridState<T>.PageCache` and `RowKeyCache` are removed (spec 020 §11.3, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** They
  belonged to the DataGrid paging path that `UseDataSource` replaced. `DataGridState<T>.HookResource`
  is renamed `RowsResource`, and `SetHookResource` is now internal: only the rendered grid attaches
  its hook's resource. **Migration:** drop any assignment to `UseHookBasedPaging`. Replace a
  `DataPageCache<T>` with `UseDataSource(source, request)`, as the "Migrating from a
  DataPageCache-Style Cache" section of the async resources guide walks through. On a
  `DataGridState<T>`:
  - `PageCache.TotalCount` → `TotalCount`, `PageCache.IsLoaded(row)` → `IsItemLoaded(row)`,
    `PageCache.PeekItem(row)` → `GetItemAt(row)`.
  - `PageCache.RequestBlock` and `GetBlockAsync` → `EnsureRangeLoaded(first, last)`, with
    `StateChanged` (or `RowsResource`) to see the rows land. `BlockLoaded` → `StateChanged`.
  - `PageCache.Invalidate` and `SetState` → `LoadDataAsync()`, which reloads with the current sort,
    filter and search.
  - `RowKeyCache[row]` → `GetRowKeyAt(row)`, and `HookResource` → `RowsResource`.

- **Breaking: `DockableContent` is abstract, and its positional constructor is removed (spec 045
  §5.3.1, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** Every pane is now a `Document` or a `ToolWindow`, and no other type can
  derive from `DockableContent`. Replace
  `new DockableContent("Title", content, Key: key)` with
  `new Document { Title = "Title", Content = content, Key = key }`, or a `ToolWindow` for a
  tool pane. A pane in `LeftSide`, `TopSide`, `RightSide` or `BottomSide` should become a
  `ToolWindow`, because only tool windows are pinned panes. A record that derived from
  `DockableContent` now derives from `Document`. A `Document` is closable by default, where the
  old pane wasn't, so add `CanClose = false` to keep a pane open. The old pane had no role, so
  role-aware docking (spec 046) let it go anywhere. As a `Document` it follows the document
  rules:
  - It can't be dropped into or split beside a `DockGroupRole.ToolWindowStrip` group, and those
    drop targets dim while it's dragged.
  - Dragging it to a split or an edge creates a `DocumentArea` group instead of a `General` one.
    That group rejects tool windows, and the last empty document area stays on screen instead of
    collapsing.
  - A floating window holding only documents uses a `DocumentArea` group, so tool windows can't
    be dropped into it.
  - `Dock(content, DockTarget.Center)`, and show-from-history when the remembered group is
    gone, prefer a `DocumentArea` group, then the first `General` or `DocumentArea` group.
    Tool-window strips are skipped. In a layout of only strips it falls back to the leftmost
    group and reports a routing diagnostic.
  - `IDockLayoutStrategy.BeforeInsertDocument` and `AfterInsertDocument` now run for it.

  Nothing replaces a pane that docks anywhere (`Document.CanDockAsToolWindow` and
  `ToolWindow.CanDockAsDocument` are saved with the layout but don't affect routing). To keep
  panes free to move between groups, leave those groups at the default `DockGroupRole.General`.

  Saved layouts that hold the old `"dockableContent"` role still load. Those panes come back as
  documents that keep the old not-closable default, and saving writes them as `"document"`.
  `DockSnapshotBuilder` reports such a pane as `"document"` rather than `"content"`.

- **`TreeViewNodeData.ContentElement` is removed (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It was obsolete since [#453](https://github.com/microsoft/microsoft-ui-reactor/issues/453)
  (the fix for [#447](https://github.com/microsoft/microsoft-ui-reactor/issues/447)), and nodes that used it rendered blank once WinUI recycled their
  containers. For rich node content, use the typed
  `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)`, where `viewBuilder` returns
  each node's element and can `switch` on the item for different node shapes. `OnItemInvoked`,
  `OnExpanding`, `SelectionMode`, `CanDragItems`, `AllowDrop`, `CanReorderItems` and `.Set(...)`
  match the node-mode ones, and the callbacks hand back your own item. A node's `IsExpanded`
  becomes a selector on the tree, `with { IsExpanded = item => ... }`. Node views mount when
  WinUI realizes their rows and unmount when the rows are recycled, as in `ListView<T>`, so an
  effect that has to run for collapsed nodes belongs in the component that owns the tree. Text
  trees built with `TreeView(TreeNode(...))` work as before.

- **`ReactorApp.ActiveHost` is removed (spec 036 §12.4, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It had been
  `[Obsolete]` since the window model landed ([#215](https://github.com/microsoft/microsoft-ui-reactor/issues/215)). Use `ReactorApp.PrimaryWindow?.Host` for the
  main window's host, pick a window from `ReactorApp.Windows`, keep the `ReactorWindow` returned
  by `OpenWindow`, or call `UseWindow()` inside a component to reach the window it renders in.
  `UseWindow()` returns null for content rendered by a host you build with `new ReactorHost(window)`.
  If components there need that host or its `Window`, provide it with a `Context<T>` and
  `.Provide(...)` where you construct the host, and read it with `UseContext`. Tray-flyout content
  also gets null from `UseWindow()`, and its host and window are internal. Content there can get its
  window id from one of its own controls once it is loaded, by subscribing to `Loaded` in
  `.OnMount(...)` and reading `XamlRoot.ContentIslandEnvironment.AppWindowId` there. `ActiveHost`
  was never reliable in either case, since constructing any
  other host repointed it and disposing any host cleared it. `PickFileAsync` already finds the
  right window for both. Hot reload, charting activation and devtools keep using the internal host
  tracking they used before.

- **`IDockBehavior` and `DockManager.Behavior` are removed (spec 045 §5.3.5, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** Both
  were `[Obsolete]` since docking Phase 2, and the docking host never called the interface, so
  setting `Behavior` had no effect. Move the handlers to the per-event props on `DockManager`.
  `OnDocked(src, target)` becomes `OnContentDocked = e => …` with `e.Content` and `e.Target`, and
  `OnFloating(content)` becomes `OnContentFloated` (or `OnContentFloating`, which can cancel the
  tear-out) with `e.Content`.

- **`Redraw` is removed from `ChartHandle<T>`, `PieChartHandle<T>` and `TreeChartHandle`
  (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It has been `[Obsolete]` and empty since charts became native element
  trees, so calling it already did nothing. Delete the call and update the chart through
  state instead, for example `setData(newData)` or `setRoot(newRoot)`. The handles and
  `OnReady` stay, and still expose the chart's `Canvas`.

- **`REACTOR_POOL_001` is retired (spec 067 §13 Q4, issues [#1193](https://github.com/microsoft/microsoft-ui-reactor/issues/1193) and [#1195](https://github.com/microsoft/microsoft-ui-reactor/issues/1195)).** It warned that a
  `.Set` write to a property `ElementPool` clears is lost when the control is reused. It isn't:
  the pool clears a control when it is returned, and the next mount and every update run the
  `.Set` callback again. The writes it reported, such as `Margin`, `Width`, `Padding`,
  `Background`, `IsEnabled` and the `AutomationProperties.*` setters, now report
  `REACTOR_MOD_002` (Info), with the same modifier suggestion and code fix. A build that treated
  the old warning as an error no longer fails on these writes. Suppressions of
  `REACTOR_POOL_001` can be removed. To keep failing the build on them, raise
  `dotnet_diagnostic.REACTOR_MOD_002.severity` instead, which also covers the writes that already
  reported `REACTOR_MOD_002`.

- **`PathDataParser` is removed.** It only handled the absolute `M L A Q C Z` and relative
  `h v` commands that D3's `PathBuilder` emits, and silently skipped anything else. For that
  subset, WinUI's native converter produces the same geometry. To build a `Geometry` from
  markup, set `PathElement.PathDataString`, or call
  `XamlBindingHelper.ConvertValue(typeof(Geometry), data)`. Unlike `Parse`, it throws on
  markup the platform rejects (including `NaN` coordinates), and its result is a
  `PathGeometry` whose figures can't be read back from code. Its SharpFuzz target is removed
  with it (PR [#1622](https://github.com/microsoft/microsoft-ui-reactor/issues/1622)).

- **The Visual Studio extension (Reactor Preview VSIX) no longer supports Visual Studio
  2022 (issue [#1557](https://github.com/microsoft/microsoft-ui-reactor/issues/1557)).** Its manifest now targets Visual Studio 2026 (`[18.0,19.0)`), the only
  toolchain CI builds it with. `Build-Vsix.ps1` and `Reinstall-Vsix.ps1` only use Visual
  Studio 2026 instances, and `bootstrap.ps1` skips the extension when the newest instance is
  Visual Studio 2022. The build's fallback to the `Microsoft.VSSDK.BuildTools`
  package targets now follows the restored package instead of a hardcoded version.

- **The obsolete fluent modifier aliases are removed (issues [#268](https://github.com/microsoft/microsoft-ui-reactor/issues/268), [#260](https://github.com/microsoft/microsoft-ui-reactor/issues/260) and [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** They were
  one-line forwarders, marked `[Obsolete]` before `v0.1.0-preview.1`. Each replacement takes the
  same receiver, and all but `.Disabled` take the same argument. `.Disabled` inverts it, so don't
  rename `.Disabled(x)` to `.IsEnabled(x)` by search and replace: that compiles with the opposite
  meaning.

  | Removed | Use instead |
  | --- | --- |
  | `.Visible(x)` | `.IsVisible(x)` |
  | `.Disabled()` / `.Disabled(x)` | `.IsEnabled(false)` / `.IsEnabled(!x)` |
  | `.DisabledFocusable(x)` (Button) | `.IsDisabledFocusable(x)` |
  | `.Selectable(x)` (TextBlock) | `.IsTextSelectionEnabled(x)` |
  | `.ReadOnly(x)` (TextBox, RatingControl) | `.IsReadOnly(x)` |
  | `.Editable(x)` (ComboBox) | `.IsEditable(x)` |
  | `.Closable(x)` (InfoBar) | `.IsClosable(x)` |
  | `.Active(x)` (ProgressRing) | `.IsActive(x)` |
  | `.IsAddButtonVisible(x)`, `.ShowAddButton(x)` (TabView) | `.IsAddTabButtonVisible(x)` |
  | `.LightDismiss(x)` (Popup) | `.IsLightDismissEnabled(x)` |
  | `.AccessKeyDisplayRequested(h)` | `.OnAccessKeyDisplayRequested(h)` |

- **The `--preview` and `--preview-list` devtools flags are removed (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** They were
  renamed before the first public preview, and every published package already accepts the new
  names. Use `--devtools run [Component]` for `--preview [Component]` and `--devtools list
  [file]` for `--preview-list [file]`. The other switches (`--vscode`, `--fps`, `--width`,
  `--height`, `--x`, `--y`) work the same after `--devtools run`. An app started with
  `--preview` now runs as a normal launch with no devtools. The
  `DevtoolsCliOptions.UsedDeprecatedPreview` and `PreviewAndDevtoolsConflict` positional
  parameters go with them, so update `Microsoft.UI.Reactor.Devtools` to the same version as
  `Microsoft.UI.Reactor`. The VS Code extension no longer falls back to `--preview --vscode`
  for pre-rename Reactor packages and no longer logs the `reactor_preview_launch` telemetry
  event, and the docs screenshot pipeline launches doc apps with `--devtools run --vscode`.

- **The taskbar shortcuts on `ReactorWindow` are removed, and `TaskbarItem` is the only taskbar
  surface (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** `window.Progress`, `window.Overlay`, `window.SetThumbnailToolbar(...)`
  and `window.ClearThumbnailToolbar()` move to `window.TaskbarItem.Progress`,
  `window.TaskbarItem.Overlay`, `window.TaskbarItem.SetThumbnailToolbar(...)` and
  `window.TaskbarItem.ClearThumbnailToolbar()`. From a component, that's
  `UseWindow()!.TaskbarItem`. Behavior is unchanged. Each feature is still allocated on first use,
  thumbnail-toolbar clicks still reach `OnClick` on the UI thread, and the toolbar's icons and
  click handlers are still released when the window is disposed.

- **`ItemsHostOptions` is removed (spec 047, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** The empty record was left over
  from an experimental `ItemsHost` shape that was replaced before any preview shipped, and no
  API accepts it. Code that only names the type should delete the reference.

## Fixed

- **A `FlexPanel` child that flex-shrink makes smaller is measured at its final size (issue
  [#1888](https://github.com/microsoft/microsoft-ui-reactor/issues/1888)).** The child kept the size it was first measured at, and WinUI doesn't arrange an element
  below that size, so it ran past its slot and was clipped. In
  `FlexColumn(TitleBar(...), ScrollViewer(...))`, or with a `NavigationHost` as the body, the end
  of the content could not be scrolled into view, by about the height of the title bar. `Flex`,
  `FlexRow` and `FlexColumn` now measure such a child again. Differences of up to one physical
  pixel are still ignored, so a width resize doesn't make heights wobble.

- **Controls that used `.InteractionStates()` or `.Keyframes()` no longer stay in memory after
  their window closes (spec 014, Features 5 and 8).** Reactor tracked them in two process-wide
  tables and removed a control only when it was unmounted. Closing a window, or disposing a
  `ReactorHostControl`, drops the tree without unmounting it, so those controls stayed referenced
  until the app exited. The tracking now lives on each control (PR [#1713](https://github.com/microsoft/microsoft-ui-reactor/issues/1713)).

- **Removing a whole `ListView`, `GridView`, `ItemsView` or `ItemsRepeater` unmounts its rows (issue [#1970](https://github.com/microsoft/microsoft-ui-reactor/issues/1970)).**
  WinUI recycles a container when its item leaves a list that stays, but not when the list itself goes
  away, so the rows' effect cleanups never ran and their components stayed in memory until the host was
  disposed.

- **A state change under a reused element isn't lost outside the visual tree (spec 009, [#1964](https://github.com/microsoft/microsoft-ui-reactor/issues/1964)).**
  A component in flyout, tooltip, popup or dialog content kept showing its old state when the
  control holding that content, or an element between two components in it, was the same instance as
  in the previous render (`UseMemo`, a cached element, `Memo(key, …)`). So did one in a collapsed
  `Expander`, an unselected `TabView` tab or `Pivot` item, or a control not laid out yet. The pass
  now finds a path to it. Content its control hasn't put in the visual tree, including an overlay
  on a control in such content, takes a second pass for its first update.

- **A keyed `ListView<T>` or `GridView<T>` keeps its selection when the list is reordered or
  filtered ([#1955](https://github.com/microsoft/microsoft-ui-reactor/issues/1955), spec 042 §4).** WinUI clears the whole selection on any `CollectionChanged`
  `Move`, even when the moved row isn't selected. Reactor now reads the selected rows by key before
  the keyed diff and selects them again after it. The item-list `SelectionChanged` callback stays
  quiet while the same rows are selected; `SelectedIndexChanged` reports the selected row's new
  index, and a selected row that leaves the list is reported once, after the diff. A controlled
  `SelectedIndex` still wins, so pass the new index back. `ItemsView` is unchanged.

- **A `Popup` that mounts with `isOpen: true` opens instead of crashing ([#1963](https://github.com/microsoft/microsoft-ui-reactor/issues/1963)).** WinUI throws
  `XamlRoot must be explicitly set for unparented popup` when a popup opens before it is in a
  window, so `show ? Popup(..., isOpen: true) : null` showed the render error page. The popup now
  opens once it has loaded, unless a later render closed or removed it first.

- **An expanded docking side pane no longer closes and reopens on every re-render ([#1963](https://github.com/microsoft/microsoft-ui-reactor/issues/1963)).**

- `--devtools run <Name>` in a `ReactorApp.Run<T>()` app now mounts `<Name>`.
  The preview host used `Run<T>`'s own root factory whenever there was one, so it mounted `T` while
  the window title said `<Name>`. `Run<T>`'s root, and its mount site, are used only when no
  component is named or the named one is `T`.

- `--devtools run` now exits with code 2 when `Microsoft.UI.Reactor.Devtools` and
  `Microsoft.UI.Reactor` come from different releases. The package used to check this itself: it
  printed both versions and exited with code 0, and a package from preview.12 or earlier could fail
  with a `MissingMethodException` before its check ran. The check is now in `Microsoft.UI.Reactor`.
  A Devtools package from preview.18 or earlier can't load next to this release, so
  `--devtools run` reports it as missing. Update both packages together.

- **A context change reaches its consumers below a component that skips its render ([#1917](https://github.com/microsoft/microsoft-ui-reactor/issues/1917)).**
  A `Component<TProps>` or `Memo` between a provider and its consumers with unchanged props
  skipped its whole subtree, so the consumers kept the old value until something else rendered
  that component. The skipped component now walks down to them, whether the provider sits on its
  element or on a wrapper above it (spec 009, "context changes must bypass memoization").
  That includes consumers in content a control holds outside its children: `.WithFlyout`,
  `.WithContextFlyout`, `.WithToolTip(element)`, `Flyout(...)`, a drop-down or split button's
  `flyout:`, `Popup` and an open `ContentDialog` ([#1927](https://github.com/microsoft/microsoft-ui-reactor/issues/1927)). It also includes every element slot of a
  control, such as a `NavigationView` or `TitleBar` header, tab and `FlipView` pages, `ScrollView`
  content, inline UI in a `RichTextBlock` and the items of `ListView(elements)` ([#1965](https://github.com/microsoft/microsoft-ui-reactor/issues/1965)).

- **A component in a control slot runs its effect cleanups when the control is unmounted ([#1965](https://github.com/microsoft/microsoft-ui-reactor/issues/1965)).**
  In a `NavigationView`, `TitleBar`, `InfoBar`, `Pivot`, `SemanticZoom`, `ParallaxView` or
  `ItemContainer` with no callbacks and no key, in a typed `FlipView`, and in the inline UI of a
  `RichTextBlock` with a key, they never ran.

- **A context change also reaches consumers below a `Memo(key, …)` whose key is unchanged ([#1927](https://github.com/microsoft/microsoft-ui-reactor/issues/1927)).**

- **A drop-down or split button's `flyout:` content is updated in place ([#1927](https://github.com/microsoft/microsoft-ui-reactor/issues/1927)).** `flyout:` written
  inline is a new element every render, and each one built a new flyout: an open flyout or menu
  stopped updating, and components in it lost their state. It now behaves like `.WithFlyout`.
  Dropping `flyout:` removes the flyout, which used to stay.

- **Context flyout, element tooltip and button `flyout:` content is unmounted when it is replaced,
  dropped or its control goes away ([#1927](https://github.com/microsoft/microsoft-ui-reactor/issues/1927)).** It used to be left without running effect cleanups or
  `.OnUnmount`, and its components stayed registered until the window closed. Changing a
  `.WithFlyout` or `.WithContextFlyout` between content and `MenuItems(...)` now replaces the
  flyout, and `.ToolTip("text")` comes back when a `.WithToolTip(element)` over it is dropped.
  An open flyout or menu is closed when it is replaced by another kind, dropped or its control is removed.

- Line/Bar/Area and Tree charts whose size is at or below their own margins (40/20 by 20/30
  for line, bar and area charts; 40 on every side for trees) draw an empty canvas instead of
  reversed or overflowing geometry, as `PieChart` already did when its radius no longer fits.
  All three now raise `OnReady` for that empty canvas too. It matters most for `.FitParent()`
  charts in a small slot, but applies to fixed `.Width`/`.Height` too ([#174](https://github.com/microsoft/microsoft-ui-reactor/issues/174)).

- **The source-map generator no longer slows down builds of projects that declare
  `[GenerateReactorWrapper]` records (spec 010).** In such a project it checks that every DSL call
  inside a lambda binds the same once the wrappers' generated code exists. That check walked the
  same code again for every reference to an implicitly typed lambda parameter, because the
  parameters of two lambdas passed to one call (`LineChart(data, d => d.X, d => d.Y)`) lead back
  into each other and those answers were never cached. A call that the repeated walk gave up on at
  its depth bound, such as the second of two chained `TextBlock` tick views, is now stamped like
  the first one.

- **User text in any script survives Reactor's text paths, and search and sort follow the user's
  culture (Global Readiness, GB18030).**
  - `InputFormatter.MaxLength` no longer cuts a surrogate pair (emoji, CJK Extension B-G and other
    GB18030 4-byte characters) or separates a character from its combining marks; a character whose
    marks don't fit is dropped whole. `AllowOnly`/`DenyOnly` keep or drop a pair as a whole, and the
    caret stays after the text it followed.
  - `UpperCase`, `LowerCase` and `TitleCase` use `CultureInfo.CurrentCulture` casing instead of the
    invariant culture, so Turkish `i` uppercases to `İ`. For codes that must stay ASCII, use
    `InputFormatter.Custom(s => s.ToUpperInvariant(), s => s)`.
  - `ListDataSource` search and its `Contains`/`StartsWith`/`EndsWith` filters, the DataGrid
    client-side `Contains` filter and search highlight, and the `PropertyGrid` search match with the
    current culture instead of `OrdinalIgnoreCase`: case-insensitive by its rules (Turkish `izm`
    finds `İzmir`), and canonically equivalent text such as `é` and `e` + U+0301 matches. A query that
    ends before a vowel sign or tone mark (`कित` in `किताब`) still matches. String sorts in
    `ListDataSource` and the DataGrid use the current culture's collation (pinyin for `zh-CN`)
    instead of the culture that was current when `Comparer.Default` was first used. A new
    `DataRequest.Culture` carries the culture with a query, and the DataGrid sets it, so every
    page of a sorted or searched grid (including pages a cache refetches) uses one culture even if
    the app switches language mid-paging; `ListDataSource` uses it, falling back to the current
    culture.
    `LocaleProvider` doesn't change `CultureInfo.CurrentCulture`, and under `InvariantGlobalization`
    all of this falls back to ordinal and invariant rules.
  - `RtlHelper.IsRtlLocale` honours script subtags (`pa-Arab-PK`, `ku-Arab-IQ`, `ur-Aran-PK` and
    `uz-Arab-AF` are RTL, `ha-Latn-NG` and `sd-Deva-IN` are LTR) and regions whose usual script
    differs from the language's (`pa-PK`, `uz-AF`, `az-IR`, `ha-CM` and `ku-LB` are RTL, `sd-IN` is
    LTR), knows `ckb`, `iw`, `ji`, `prs`, `pnb`, `mzn`, `nqo` and `arc`, and treats bare `ku` and `ha`
    as LTR, matching CLDR's default Latin script for Kurmanji and Hausa.
  - The default UIA name taken from a caption, the tray icon and thumbnail toolbar tooltips, the
    accessibility-scanner text, and `mur check` trace and telemetry fields no longer end in half a
    surrogate pair or separate a letter from its combining marks. Diagnostics value text, which
    already kept surrogate pairs whole, no longer separates a letter from its marks either.
  - `mur loc extract` keeps a source file's byte order mark and encoding when it rewrites it. A file
    with no byte order mark that isn't valid UTF-8 (saved in a legacy code page such as GBK) is
    reported as an error, left untouched, and makes the command exit 1, instead of being decoded to
    U+FFFD and written back.

- **`DataGrid` shows its error template when the first page fails (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It used to show
  the empty template, as if the source had no rows. An observable source's `DataChanged` raised off
  the UI thread now reloads on the UI thread. Two more fixes apply to apps that had turned
  `ReactorFeatureFlags.UseHookBasedPaging` on: rows that scroll into view after a click or another
  state change fill in instead of staying placeholders, and a failed first page no longer leaves a
  page of placeholder rows instead of the error.

- **A page whose fetch the source cancels on its own, such as an HTTP timeout, fails instead of
  staying in flight (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** `UseInfiniteResource` treated any cancelled fetch as its own,
  so the page never loaded, never errored and was never requested again. It now shows as
  `LoadState.Error`, and `Retry()` or scrolling back to it requests it again. A failed first page
  also no longer leaves a page of placeholder rows in `InfiniteResource<T>.Items`.

- **`InfiniteResource<T>.Refresh()` keeps the known `TotalCount` while the first page reloads, as
  documented (issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** It used to start from an empty list, so a `DataGrid` over an
  asynchronous observable source showed the loading template on every `DataChanged` and lost its
  scroll position. The grid now also reloads the rows in view after a refresh.

- **A flyout's `.Background(brush)` or `.BorderBrush(brush)` no longer covers its target's own
  hover brush while the target's record brush changes (issue [#1814](https://github.com/microsoft/microsoft-ui-reactor/issues/1814)).** With
  `Flyout(Canvas() with { Background = … }.InteractionStates(…), …).Background(brush)`, an update
  that cleared or changed the target's record `Background` while the pointer was over it wrote the
  flyout's brush over the hover brush. `Border` did the same for `Background` and `BorderBrush`.
  The hover brush now stays until the pointer leaves, and then the flyout's brush shows. A flyout
  brush that changes still replaces the hover brush right away, and a changed `.BorderBrush(brush)`
  no longer comes back as the old brush when the pointer leaves.

- **An element whose showing interaction state stops declaring a foreground shows its normal
  foreground at once (spec 067 §6.6, issue [#1821](https://github.com/microsoft/microsoft-ui-reactor/issues/1821)).** When an update kept `.InteractionStates()` but
  the state showing (under the pointer, pressed or focused) no longer declared a `foreground:`, the
  state's brush stayed on screen until the next transition. That hit, for example, a `TextBlock`
  that kept the same `.Foreground(brush)` instance across the update. The foreground the update
  leaves (the record, a modifier, or the style's) now shows straight away, as it now does for a
  withdrawn state `background:` or `borderBrush:`, and a `.Set(...)` writing the foreground in that
  update still wins. A state foreground that changes to another brush still shows the old one until
  the next transition.

- **Moving the only document out of the only document area no longer leaves an empty one behind
  (spec 046 §6.5, issue [#1819](https://github.com/microsoft/microsoft-ui-reactor/issues/1819)).** Dragging that document to split a group, docking it there with
  `DockHostModel.Dock`, or tearing it out and dropping it back as a split kept the emptied area as
  the reserved well, then added a new document area next to it, so repeating the move kept adding
  empty wells. A move, or docking a document as a split beside the empty area, now drops every
  empty document area once another one holds a document, the same rule closing a document already
  followed. That includes an empty area the app declared without `ShowWhenEmpty`; set
  `ShowWhenEmpty = true` to keep one.

- **The `Microsoft.UI.Reactor.Devtools` package readme no longer says its server has no
  authentication.** The preview capture server, the only server left in the package, requires a
  per-launch bearer token, checks the `Host` and `Origin` headers, and listens on `127.0.0.1` only.
  The readme and `INTERNALS.md` now say so, and `INTERNALS.md` says that processes running as the
  same Windows user can still read the token
  ([threat model §6](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/security/threat-model.md#6-trust-boundaries), PR [#1880](https://github.com/microsoft/microsoft-ui-reactor/issues/1880)).

- **`RichMessage` shows `<` and `>` in string arguments as typed, and no longer turns `&` into
  `&amp;`.** Arguments were HTML-escaped so they couldn't create a tag, but the escapes were
  never decoded, so a name like `A & B` showed as `A &amp; B`. Reactor now masks only `<` and `>`
  in arguments and restores them after the tags are split, so arguments still can't form a tag,
  and entity text written in the pattern is left as written (PR [#1880](https://github.com/microsoft/microsoft-ui-reactor/issues/1880)).

- **On a shared target, the wrapper's modifier keeps winning after an update, as it does at mount
  (spec 067 §6.3, issue [#1784](https://github.com/microsoft/microsoft-ui-reactor/issues/1784)).** A flyout decorator or keyed `Memo` puts its modifiers on the
  control of the element it wraps, and both can declare the same property. The wrapper applies last
  at mount, so its value showed. But an update that changed only the inner value wrote it over the
  wrapper's unchanged one: `Flyout(TextBlock(t).Width(100 → 200), …).Width(50)` went from 50 to
  200. Removing the wrapper's value cleared the property instead of bringing back the inner one.
  This applied to every property modifier, including brushes on a `Border`, whose descriptor writes
  the modifier background itself. Now each layer skips the property fields a wrapper declares, a
  wrapper never clears a field the inner element declares, and a field the wrapper drops is
  written from the element underneath. An active interaction-state brush on the wrapper survives
  an update that changes only the inner element. Inside a composite family such as `.Margin()`
  with its inline edges, a wrapper's inline edge still lays over the target's margin, as at mount.
  Handlers, callbacks, `.Ref()`, reference edges and
  `.WithToolTip()` / `.WithFlyout()` / `.WithContextFlyout()` content still apply per layer.

- **A `Border`'s `BorderBrush` and a `Canvas`'s `Background` no longer lose their brush on an
  update (spec 047 §6.2, issue [#1781](https://github.com/microsoft/microsoft-ui-reactor/issues/1781)).** With a modifier that reused one brush instance, an
  unrelated update switched to the record brush. Removing the modifier cleared the property even
  while the record still declared a brush, and setting the record to `null` left the old brush in
  place. A hover state now exits to whichever brush wins, and keeps showing while a removed
  modifier hands the property to the record.

- **Reusing a brush instance no longer leaves a hover brush on screen, or lets a `Border`'s record
  `Background` replace its `.Background(brush)` modifier (issue [#1780](https://github.com/microsoft/microsoft-ui-reactor/issues/1780)).** The modifier apply arms
  skipped a brush that was the same instance as last render, so these bugs only showed up for a cached
  brush, not a fluent `.Background("Blue")`:
  - Removing `.InteractionStates()` while hovered left the hover `Background` or `BorderBrush`
    in place.
  - The same happened to the foreground of a flyout's target when only the target dropped its
    states and the flyout wrapper declared `.Foreground(brush)`.
  - `Border(child).Background(brush) with { Background = record }` mounted with the modifier
    colour, but an unrelated update could switch it to the record colour.

  An update that drops the states now puts the captured normal brush back wherever a state's
  brush still shows. A brush the update changes is still written over it, and a normal brush
  declared while a state is showing becomes the one the state restores, even when it is the
  state's own brush instance.

- RichTextBlock scroll anchors discard unreachable intent after a bounded recovery
  episode that overlapping edits cannot extend. Expiry is checked before rearming or
  restoring, so later growth after a quiet period cannot replay an old offset.
  Deferred work from older arms or pooled renters cannot alter the current arm.
  Fresh arms refresh their offset/extent baseline; active overlapping arms retain
  clamp-filtered intent (issue [#718](https://github.com/microsoft/microsoft-ui-reactor/issues/718)). See the
  [design and validation notes](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/research/rich-text-scroll-anchor-hardening.md).

- Samples built from source now compile Reactor source mapping whenever an app using the
  package would, which by default means Debug builds, so DevTools shows the C# line that
  created each element (spec 010). `samples/Directory.Build.targets` wires
  `Reactor.SourceMap.Generator` and `REACTOR_SOURCEMAP` for every sample. Before, only
  ReactorGallery and source-map-explorer wired them, so `winapp devtools inspect` recorded no
  C# locations for the other samples.

- `mur` builds from source without network access. When the Copilot runtime download
  fails, the build skips it with warning `REACTORCLI001` instead of failing with `MSB3923`.
  `mur loc translate` no longer needs the bundled runtime either, which the release builds
  of `mur` never included: it uses the full path in `COPILOT_CLI_PATH` or a Copilot CLI
  installed with `winget install GitHub.Copilot`. If it has no runtime, or the runtime
  fails to start, it reports that once with how to fix it, instead of failing every batch.
  `COPILOT_CLI_PATH` must now be a full path. `mur doctor` shows which runtime the command
  uses (issue [#1133](https://github.com/microsoft/microsoft-ui-reactor/issues/1133)).

- A pooled `TextBlock`, `Border`, `Grid`, `StackPanel`, `Image` or other non-Button control
  no longer keeps the previous renter's `.WithFlyout(...)` flyout. On any control, including a
  `Button`, dropping `.WithFlyout(...)` on an update now removes the flyout instead of leaving it
  attached, and when the control unmounts the flyout's content is unmounted with it, so
  components inside it run their effect cleanups. `REACTOR_MOD_002` now also reports
  `.Set(c => FlyoutBase.SetAttachedFlyout(c, ...))` on a non-Button control and suggests
  `.WithFlyout(element)`, with no code fix (issue [#1753](https://github.com/microsoft/microsoft-ui-reactor/issues/1753)).

- `bootstrap.ps1` preserves the downloaded Copilot runtime's dot-files when packing
  `mur`, instead of failing Release packaging with NU5119 (issue [#1507](https://github.com/microsoft/microsoft-ui-reactor/issues/1507)).

- Theme brushes that Reactor resolves itself now follow a Windows contrast theme being turned
  on or off while the app runs: `.Resources(...)` overrides with `Theme` tokens,
  `ThemeRef.Resolve` in a render, and validation styling, memoized subtrees included. Each
  `ReactorHost` and `ReactorHostControl` now hears WinUI apply the contrast theme and
  re-renders then. Before, a window without a chart never re-rendered for it, and an embedded
  host re-rendered on the system notification, before WinUI had switched ([#1506](https://github.com/microsoft/microsoft-ui-reactor/issues/1506)).

- `bootstrap.ps1` now installs the Windows App SDK template pack from the NuGet mirror or
  `-NuGetConfig` it selected, like its other steps. Before, the template step ran from the repo
  root, where `dotnet new install` reads the repo `nuget.config` (nuget.org only), so it failed
  on networks that block nuget.org. With a selected feed the step now runs from a temporary
  folder outside the repo; without one nothing changes ([#1508](https://github.com/microsoft/microsoft-ui-reactor/issues/1508)).

- Rebuilding an equivalent normal foreground brush preserves an unchanged active interaction
  foreground on Flyout targets while its tracker survives the update, and updates the brush
  restored when the state ends ([#1727](https://github.com/microsoft/microsoft-ui-reactor/issues/1727)).

- Dropping `.Padding(x)` and `.PaddingInlineStart(y)` or `.PaddingInlineEnd(y)` in
  the same render now releases the padding. Before, the control kept `x` as a
  local value, so a `Button` never got its themed padding back (issue [#1749](https://github.com/microsoft/microsoft-ui-reactor/issues/1749)).

- Replacing a `Win2DCanvas`, `Win2DAnimatedCanvas` or `Win2DVirtualCanvas` with an
  element of another type no longer removes the following sibling, or throws
  `ArgumentOutOfRangeException` when the canvas was the last child. This covers a
  direct child, a `Flyout` target, and a component whose root changes type. The
  Win2D unmount detaches the control from its panel, and the reconciler then
  replaced by a stale index.

- The docs screenshot pipeline no longer writes a frame that shows Reactor's
  render-error panel. The preview host reports, on `/status` (`renderError`), the
  first render error since the last component switch, or that the switch has not
  rendered yet. Capture then fails with `REACTOR_DOC_SHOT_003`, leaving the
  existing image untouched.

- **A pooled control no longer keeps the previous renter's `.RequestedTheme(...)` (issue [#1717](https://github.com/microsoft/microsoft-ui-reactor/issues/1717)).**
  The pool never cleared `RequestedTheme` when a control returned to it, and a mount doesn't clear
  modifiers the new element doesn't declare. So a control that had rendered with
  `.RequestedTheme(ElementTheme.Dark)` and was then reused by an element without that modifier kept
  rendering its whole subtree in the dark theme. The pool now clears it, like every other modifier
  value.

- `RichTextBlock` and all `IconElement` types, including `AnimatedIcon`, now
  support common `.Foreground(brush)` modifiers and interaction-state foreground
  overrides. `.Foreground(ThemeRef)` uses the same receiver lookup, and
  `REACTOR_MOD_003` now accepts the supported `.Foreground(...)` calls (issue [#1674](https://github.com/microsoft/microsoft-ui-reactor/issues/1674)).

- Flyout, MenuFlyout, and CommandBarFlyout retain the shared interaction tracker
  when their target removes its own states while the outer state remains active.
  Foreground updates follow the same equivalent-brush and active-state checks as
  plain targets. Saved `Foreground`, `Background`, and `BorderBrush` restore values
  stay current, including typed brush writes, without changing setter order.
  Releasing foreground overrides avoids restoring removed or replaced brushes ([#1728](https://github.com/microsoft/microsoft-ui-reactor/issues/1728)).

- Changing `.Opacity()` preserves playback progress when the current keyframe entry
  animates opacity and its trigger stays the same. Removing the looping entry or
  finishing a one-shot applies the latest declared opacity ([#1651](https://github.com/microsoft/microsoft-ui-reactor/issues/1651), [#1660](https://github.com/microsoft/microsoft-ui-reactor/issues/1660)).

- **Changing only `.XYFocusKeyboardNavigation(...)` now updates the control (spec 067 §14).** The
  reconciler's skip check never compared this modifier, so an element whose only change was its
  XY focus keyboard navigation mode skipped the update and kept the old mode.

- **`WindowLevel.AlwaysOnTop` refused by Windows is now reapplied (spec 054, issue [#1707](https://github.com/microsoft/microsoft-ui-reactor/issues/1707)).** Windows
  can decline a runtime topmost request from an app that doesn't own the foreground, for example
  while the workstation is locked. The call reports success but the window never becomes topmost, and
  Reactor never retried, so `Spec.Level` said `AlwaysOnTop` while the window wasn't. Reactor now checks
  the result, logs a `DiagnosticLog` warning once, and reapplies the level the next time the app is
  activated, either by gaining the foreground or by one of its windows activating.

- `.LayoutAnimation()` uses linear easing for position and optional size changes in
  non-spring mode ([#1652](https://github.com/microsoft/microsoft-ui-reactor/issues/1652)).

- **Unmount clears a `.Ref` declared on a keyed `Memo` (issue [#1659](https://github.com/microsoft/microsoft-ui-reactor/issues/1659)).** A keyed Memo
  mounts no control of its own, so the ref points at the control its child mounted, and
  unmount only cleared refs declared on that control's own element and its decorators. The ref kept
  pointing at the control after it left the tree, and after an unrelated element rented it from the
  pool. Unmount now clears every ref the reconciler pointed at the control, whichever layer declared
  it.

- **An exit `.Transition()` declared on a keyed `Memo(key, …)` now plays when the Memo is removed or
  its key changes (issues [#1663](https://github.com/microsoft/microsoft-ui-reactor/issues/1663) and [#1665](https://github.com/microsoft/microsoft-ui-reactor/issues/1665)).** The control used to leave the tree at once, while the
  same exit declared on the element itself kept it
  until the exit finished. A Memo that adds or drops its exit on a render that keeps its key is
  honoured too.

- An enter fade (`.Transition(Transition.Fade)`, and the default enter under
  `Animations.Animate(...)`) on an element with its own opacity (a `.Opacity(x)` modifier or a
  style setter) now fades in, and ends at that opacity instead of 1.
  XAML writes the element's opacity to the visual when it first renders it, which stopped the fade,
  so `Border(...).Opacity(0.4).Transition(Transition.Fade)` snapped to 0.4. A pooled control that
  gets no such write faded to 1 and stayed there. Reactor now restarts the fade once after that
  first frame, keeping the element hidden until then, unless a modifier or `.Set(...)` changed the
  opacity in between (spec 066 §3, issue [#1680](https://github.com/microsoft/microsoft-ui-reactor/issues/1680)).

- An opacity `.Keyframes(...)` animation that starts before XAML has rendered the element's own
  `Opacity` (a `.Opacity(x)` modifier or a style setter, for example at mount) now keeps playing.
  XAML writes that value to the visual when it first renders it, which stopped the animation, so
  `Border(...).Opacity(0.4).Keyframes("fade", ...)` never animated. Reactor restarts the keyframe
  once after that frame unless an intervening write, such as a `.Set(...)` callback, has taken
  over opacity. A `.Opacity(...)` update is deferred while the keyframe still owns opacity.
  A later style change to `Opacity` still stops a running opacity keyframe (spec 066 §3, issue [#1669](https://github.com/microsoft/microsoft-ui-reactor/issues/1669)).

- Reordering a `LazyVStack`, `LazyHStack`, `ItemsRepeater` or `ItemsView` no longer
  corrupts rows. The next re-render used to paint one row twice, with one copy frozen,
  and drop another row, because WinUI's `ItemsRepeater` doesn't update its element
  indices for a move and Reactor looked rows up by index. Reactor now tracks realized
  rows by key. A focused row that moved or was removed while scrolled out of view no
  longer comes back showing the wrong item. Focus moves to a nearby row instead, so the
  repeater recycles the stale control. WinUI's own indices are still stale after a move,
  so `ItemsView` click and selection right after a reorder, and app code that calls
  `ItemsRepeater.TryGetElement`, can still land on the wrong row (spec 042 §4,
  microsoft/microsoft-ui-xaml#12659).

- Markdown selection skips offscreen glyph queries during drag growth for single-run
  printable-ASCII left-to-right paragraphs with positive axis-aligned 2D transforms.
  Right-to-left Runs and other layouts retain the reference geometry path; offscreen
  text remains selected for copy, UI Automation and scrolling (PR [#1698](https://github.com/microsoft/microsoft-ui-reactor/issues/1698)).

- **A `UIElement.Translation` drag keeps working on an element with `.InteractionStates(...)`
  (spec 066 §4.3, issue [#1642](https://github.com/microsoft/microsoft-ui-reactor/issues/1642)).** Returning to the normal state enabled translation on the
  composition visual even when no state sets `translation:`, after which WinUI ignored every
  later `fe.Translation` write. A card dragged by writing `fe.Translation` from a handler
  stopped moving after the first time the pointer left it. Reactor now enables translation
  only for a declared `.Translation()`, `translation:` keyframe or `.InteractionStates`
  translation. Don't write `fe.Translation` on an element that declares one of those.

- **A pooled control no longer hands its previous renter's local values to the next renter
  (spec 066 §7, issue [#1662](https://github.com/microsoft/microsoft-ui-reactor/issues/1662)).** A `TextBlock` or control mounted where one with `.Foreground(...)`
  was removed kept the old brush, and so did a `RichTextBlock` a custom handler rented itself. A
  `Button`, `TextBox` or `ToggleSwitch` kept
  a previous `.FontSize(...)`, `.FontFamily(...)`, `.FontWeight(...)`, `.TabIndex(...)` or
  `.SoundMode(...)`, any element kept `.XYFocusKeyboardNavigation(...)` and `.TabNavigation(...)`,
  and a `.Set(c => c.Clip = …)` clipped the next renter. The pool now clears
  them all on return, so a renter shows its own values or the defaults.

- Idle Markdown text-selection scopes no longer enumerate native text or compute
  transforms on unrelated window layout passes. Input and automation access refresh
  stale documents lazily; active selections retain layout tracking and streaming
  endpoint remapping. One scope per message remains supported (PR [#1617](https://github.com/microsoft/microsoft-ui-reactor/issues/1617)).

- `RichTextBlock(...).Foreground(ThemeRef)` now uses the theme resource for the
  block's default text brush and updates it when the block's effective theme
  changes (issue [#1002](https://github.com/microsoft/microsoft-ui-reactor/issues/1002)).

- **`.LayoutAnimation()`, `.Animate()` and the implicit transitions no longer remove each
  other's animations, and removing a transition modifier removes the transition (spec 066 §6,
  issues [#1625](https://github.com/microsoft/microsoft-ui-reactor/issues/1625) and [#1626](https://github.com/microsoft/microsoft-ui-reactor/issues/1626)).** They all install implicit animations on the element's composition
  visual, and now claim and release them per property through one owner. Applying or removing
  `.LayoutAnimation()` replaced the whole collection, so an `.OpacityTransition()`,
  `.ScaleTransition()` or `.RotationTransition()` installed on the compositor (after another
  feature took the visual) stopped animating. Dropping `.OpacityTransition()`,
  `.ScaleTransition()`, `.RotationTransition()` or `.TranslationTransition()` on a later render
  now clears it, so the property jumps again. When two features animate the same property, the
  winner keeps the rule it had (`.LayoutAnimation()` over `.Animate()` over a transition), and
  removing the winner brings the other back instead of leaving no animation.

- **`.OpacityTransition()`, `.ScaleTransition()`, `.RotationTransition()` and
  `.TranslationTransition()` work with every compositor feature (spec 066 §5, issue [#1623](https://github.com/microsoft/microsoft-ui-reactor/issues/1623)).**
  They set WinUI's XAML transitions, which block the composition visual, so combining one with
  `.LayoutAnimation()`, `.Animate()`, `.Transition()`, `.InteractionStates()` or `.Keyframes()`
  threw `UnauthorizedAccessException`. They now run on the visual with WinUI's own curve,
  cubic-bezier (0.8, 0, 0.2, 1), instead of the default ease-out the compositor fallback used,
  and keep a `Vector3Transition`'s `Components` axis mask. They still jump when the Windows
  "Animation effects" setting is off, as WinUI's do, and follow a change of that setting.
  `.TranslationTransition()` now animates `.Translation()` changes, as WinUI's does, instead of
  layout moves, which the fallback animated by mistake; use `.LayoutAnimation()` for those. On
  an update, adding or removing a transition applies to values changed in the same render.

- **The pool no longer hands a renter the previous renter's `.BackgroundTransition()` or
  `OpacityTransition` (spec 066 §5.6 and §7.4, issue [#1624](https://github.com/microsoft/microsoft-ui-reactor/issues/1624)).** Both lanes clear a panel's
  `BackgroundTransition`, and dropping `.BackgroundTransition()` on a later render clears it too
  (the Background arm of [#1626](https://github.com/microsoft/microsoft-ui-reactor/issues/1626)). `.OpacityTransition()` no longer sets WinUI's XAML transition, so its
  control is pooled in the visual lane, and a control whose `OpacityTransition` a `.Set` wrote is
  dropped, because that transition locks its `RenderTransform` as the transform transitions do.

- **Controls whose composition visual Reactor took are pooled again, and the pool no longer hands a
  renter the previous renter's theme transitions or a taken visual (spec 066 §7, issues [#1624](https://github.com/microsoft/microsoft-ui-reactor/issues/1624),
  [#1639](https://github.com/microsoft/microsoft-ui-reactor/issues/1639) and [#1643](https://github.com/microsoft/microsoft-ui-reactor/issues/1643)).** `.Animate()`, `.Transition()`, `.InteractionStates()`, `.Keyframes()`,
  `.LayoutAnimation()` and `.ScrollLinked()` take the element's visual for good, which made the
  control unpoolable, so every remove and remount built a new control and took its visual again.
  The pool now keeps those controls in a second lane, reset to a fresh control's pixels (animations
  stopped, implicit animations dropped, identity transforms), and hands them only to an element that
  takes the visual at mount and has no `.Set` setter or `.OnMount` callback, so user code never meets a
  control whose `Rotation` or `Scale` write would throw. The marker that picks the lane now lives on
  the native control and is set on every handoff, so a staggered panel's children no longer reach a
  plain renter, where a `.Set(b => b.Rotation = …)` threw `UnauthorizedAccessException` ([#1643](https://github.com/microsoft/microsoft-ui-reactor/issues/1643)). Both
  lanes clear `ChildrenTransitions`, `ChildTransitions` and `ContentTransitions`, so a pooled panel,
  border or button no longer plays the previous renter's `.WithTransitions(...)` ([#1639](https://github.com/microsoft/microsoft-ui-reactor/issues/1639)).

- An app whose assembly name matches one of its references no longer crashes at startup. In
  preview.18, a file-based app saved as `reactor.cs` failed with a `TypeLoadException` for
  `ReactorStaticInfoBuilder`: assembly names are case-insensitive, so the app loaded in place of
  `Reactor.dll`. That name now works, because Reactor's assembly is `Microsoft.UI.Reactor.dll` (see
  Changed). Any other match now fails the build with `REACTOR_BUILD_001`; set
  `ReactorSkipAssemblyNameCollisionCheck=true` to opt out. `mur --create` also rejects project
  names that collide with Reactor's assemblies (issue [#1664](https://github.com/microsoft/microsoft-ui-reactor/issues/1664)).

- Removing a `.Keyframes(...)` animation, or unmounting its element, now stops a running
  `rotation:` channel when the keyframes never used `translation:`. The cleanup stopped every
  channel inside one `try`, and stopping `Translation` throws when translation was never
  enabled, so the rotation stop was skipped and the animation kept running on the control.
  Each stop is now independent, and `Translation` is stopped only when the property exists.
  When an update removes keyframes, or some of their entries, from a control that stays
  mounted, it stops a channel only while the animation running there is still one a removed
  entry started, and it does so before the control's handler and modifiers run. Animations
  that other features started, including a Flyout target's own keyframes and modifier
  animations, keep running (spec 066 §7.3, issue [#1641](https://github.com/microsoft/microsoft-ui-reactor/issues/1641)).

- **Resolving a theme resource for the theme the app is not using returns that theme's
  brush and no longer changes the brush for the whole app (issue [#1534](https://github.com/microsoft/microsoft-ui-reactor/issues/1534)).** WinUI creates a
  theme dictionary entry the first time it is read, using the app's theme. Reactor read the
  entries from code, so in a Light app `ThemeRef.Resolve("ControlFillColorSecondaryBrush",
  isDark: true)` returned the Light color, and every Dark element using that key showed the
  Light color from then on. Most theme keys were affected in both directions. The same lookup
  backed `.Resources(...)` overrides with theme tokens under an element with the other
  `RequestedTheme`, and validation styling in such a subtree. Reactor now asks WinUI to resolve
  the key on an element in the requested theme, as a `{ThemeResource}` reference does, and
  only reads the dictionaries itself when WinUI cannot find the key for that theme, never
  reading WinUI's own `XamlControlsResources` that way.

- `ThemeRef` modifiers that go through the synthesized `{ThemeResource}` Style, ported from
  the `SetThemeResourceBinding` work in PR [#1618](https://github.com/microsoft/microsoft-ui-reactor/issues/1618) so they don't wait for a new Windows App SDK
  (PR [#1636](https://github.com/microsoft/microsoft-ui-reactor/issues/1636)):
  - `SplitView(...).PaneBackground(ThemeRef)` themes the pane background. It used to do
    nothing, and replacing a `.PaneBackground(brush)` with it left the old brush in place.
    Removing `.PaneBackground(brush)` now also restores the default pane background instead
    of keeping the last brush. A loaded `SplitView` no longer crashes with
    `ArgumentException` (E_INVALIDARG) when a `ThemeRef` modifier is added or removed on
    re-render: the themed Style is built on `DefaultSplitViewStyle`.
  - `.InteractionStates()` no longer freezes a `ThemeRef` `Background` or `Foreground`.
    Leaving a state wrote back a brush captured at setup, which pinned the theme it had
    then, and even an opacity-only state did so. Now a property is restored only when a
    state wrote over it. An explicit `.Background(brush)` comes back as the element carries
    it when the states end, including a brush a re-render set during a hover, and a themed
    property is cleared so it follows the theme again.
  - A `ThemeRef` modifier keeps the control's own `Style` (`.Set(c => c.Style = s)`,
    `.ApplyStyle(...)`, `.AccentButton()`, `.SubtleButton()`, `.TextLink()`, `Title(...)`
    and the other typography factories). The themed Style is built `BasedOn` it instead of
    replacing it, and dropping the `ThemeRef` restores it (issue [#522](https://github.com/microsoft/microsoft-ui-reactor/issues/522) path). A Style whose
    `TargetType` is a third-party control type can't be a `BasedOn` of the WinUI type, so
    there the themed Style still replaces it, and a warning is logged once. Direct callers
    of `Reconciler.ApplyThemeBindings` get the same behaviour.
  - A `ThemeRef` key containing a comma, brace, `=`, `|`, quote, space or backslash now
    works. The key used to be written unquoted, so the Style failed to parse and every
    `ThemeRef` on that element silently did nothing. A key that cannot be written at all
    (both quote characters, a tab or line break) skips only that property and logs a
    warning.

- Removing a pooled control (`Border`, `TextBlock`, `StackPanel`, …) that has a
  non-identity `.Rotation()`, `.Scale()`, `.Translation()` or `.CenterPoint()`, or a
  `.ScaleTransition()`, `.RotationTransition()` or `.TranslationTransition()`, no
  longer throws during reconcile and replaces the host content with the error
  fallback. The pool now resets those transforms to identity before the control is
  reused, and drops a control whose `RenderTransform` stays locked because a
  `.Set(...)` wrote one of WinUI's own `ScaleTransition`, `RotationTransition` or
  `TranslationTransition` properties (issue [#1614](https://github.com/microsoft/microsoft-ui-reactor/issues/1614)).

- `.CenterPoint()`, `.Rotation()`, `.Scale()` and `.Translation()` no longer throw when
  combined with `.InteractionStates()`, `.Transition()`, `.Keyframes()`, `.Animate()`,
  `.LayoutAnimation()` or `.ScrollLinked()`. Previously a non-default `CenterPoint`,
  `Rotation` or `Scale` made those features throw `UnauthorizedAccessException`, either at
  mount or from the pointer handler on hover, and an animated child insert or move of such
  an element didn't animate. Leaving an interaction state also returns to the element's own
  transform values instead of identity (state values are still absolute targets), and
  `Transition.Scale` scales relative to the element's `.Scale()` (issue [#1613](https://github.com/microsoft/microsoft-ui-reactor/issues/1613)).

- `VirtualList.OnVisibleRangeChanged` now observes the current callback, item height
  (or estimate), and spacing after rerenders. Removing and re-adding the callback
  preserves the native viewer and its single subscription, which is detached when
  the component unmounts (spec 017, VirtualList).

- Tight Markdown list items keep their leading text before child lists, headings,
  blockquotes, and code blocks. Ordered numbering is preserved across nesting
  levels, including in cross-block text selection (PR [#1628](https://github.com/microsoft/microsoft-ui-reactor/issues/1628)).

- Markdown selection drag autoscroll uses the enclosing scroll viewport's edges,
  not individual message boundaries. Dragging above or below a message while still
  inside the enclosing `ScrollView`/`ScrollViewer` no longer causes autoscroll
  (PR [#1631](https://github.com/microsoft/microsoft-ui-reactor/issues/1631), openclaw/openclaw-windows-node#1844).

- Markdown edge-drag autoscroll tries the next enclosing scroller when a nested
  `ScrollView` or `ScrollViewer` cannot move farther in the drag direction or
  declines the request, but only if the pointer is beyond the enclosing
  scroller's visible edge (PR [#1500](https://github.com/microsoft/microsoft-ui-reactor/issues/1500), follow-up to [#1475](https://github.com/microsoft/microsoft-ui-reactor/issues/1475)).

- Removing the last `.Scale()`, `.Rotation()`, `.Translation()` or `.CenterPoint()`
  declaration restores its identity value and releases modifier-owned composition
  animations. Removing `.Opacity()` also releases its compositor override so styles
  take effect again; surviving declarations on shared-control wrappers are preserved
  (issue [#1001](https://github.com/microsoft/microsoft-ui-reactor/issues/1001)).

- `.Rotation()` is now degrees when it animates, as it already was for static
  writes. With `.Animate()` or `AnimationScope.WithAnimation(...)` the value was sent to the
  compositor's radian channel, so `.Rotation(90)` settled at about 116.6° (issue [#1615](https://github.com/microsoft/microsoft-ui-reactor/issues/1615)).

- Changing only an animation or transition declaration on an otherwise unchanged element
  now takes effect. The check that skips unchanged elements ignored `.Animate()`,
  `.LayoutAnimation()`, `.OpacityTransition()` and the other implicit transitions,
  `.WithTransitions()`, `.Transition()`, `.InteractionStates()`, `.Keyframes()`,
  `.ScrollLinked()`, `.Stagger()` and `.ConnectedAnimation()`, so the control kept the old
  configuration, and `.Keyframes()` didn't play when only its trigger changed. The
  declarations compare by value (keyframes, scroll expressions with the same
  `ScrollViewer`, transition durations and settings, solid brushes by color and opacity),
  so an element whose declarations didn't change still skips its update (issues [#1536](https://github.com/microsoft/microsoft-ui-reactor/issues/1536) and
  [#1702](https://github.com/microsoft/microsoft-ui-reactor/issues/1702); spec 014).

- Generated wrapper callbacks now resolve the subscribed outer control when native events
  forward an inner control, null, or unrelated sender. Current callbacks, original event
  arguments, echo suppression, and native-identity subscription gates are preserved
  (spec 058 §8.3, issue [#1573](https://github.com/microsoft/microsoft-ui-reactor/issues/1573)).

- The Toolkit `TabbedCommandBar` sample now composes its document below the native
  ribbon instead of assigning the inherited `Content` property, which the Toolkit
  template does not display. Native tabs and commands remain intact, with visible
  command feedback that stays current across rerenders (issue [#1577](https://github.com/microsoft/microsoft-ui-reactor/issues/1577)).

- The Toolkit sample's GridSplitter panes and HeaderedContentControl card use
  `Theme.CardBackground` instead of a hardcoded pale background, adapting to the app
  theme and avoiding `REACTOR_THEME_001` errors in package consumers with warnings
  treated as errors (issue [#1578](https://github.com/microsoft/microsoft-ui-reactor/issues/1578)).

- **A button whose content is an element no longer remounts that content after a garbage
  collection.** `Button`, `ToggleButton`, `HyperlinkButton`, `CheckBox`, `RadioButton` and the
  rest of the button family remembered which child they owned by the control's managed wrapper.
  When a collection replaced that wrapper between renders, the next update mounted a second copy
  of the content instead of updating it, which dropped its state (an `AnimatedIcon`'s visual
  state, focus, caret) and leaked the old copy without unmounting it. The record now lives on the
  native control. Found through the intermittent `AnimIconInButton_*ContentUpdatedInPlace`
  selftest failures.

- **Generated wrappers preserve their control library's XAML metadata under
  trimming/NativeAOT (issue [#1565](https://github.com/microsoft/microsoft-ui-reactor/issues/1565), spec 058 §9a).** A unique publicly constructible
  metadata provider is now registered through a static reference when the wrapper
  is first used, fixing code-only Toolkit SettingsCard/SettingsExpander consumers
  without rooting whole assemblies. Provider-free controls and explicit registration
  remain supported; `REACTORGEN016` warns about ambiguous or nonconstructible providers.

- The Toolkit RangeSelector sample now controls both endpoints through the shared
  native event. It demonstrates pointer-driven parent acceptance/rejection, independent callback
  counts and echo-free parent resets instead of calling one-way values controlled
  (issue [#1566](https://github.com/microsoft/microsoft-ui-reactor/issues/1566); depends on [#1564](https://github.com/microsoft/microsoft-ui-reactor/issues/1564)). The pinned Toolkit's missing keyboard change
  notifications are documented as an unsupported mapping scenario.

- Generated wrappers now support multiple controlled properties, including range endpoints
  sharing one native event, without losing callbacks or notifying unchanged endpoints.
  Controlled bindings also coexist with ordinary events, reassert parent values, and
  suppress synchronous, deferred, silent-setter and coercion echoes. The obsolete
  `REACTORGEN012` warning is retired (spec 058 §8.2, issue [#1564](https://github.com/microsoft/microsoft-ui-reactor/issues/1564)).

- The Toolkit sample passes `SettingsCard` and `SettingsExpander` headers, descriptions,
  icons and the expander's header-row content as reconciled Element slots or as text. A string
  header stays native, so the Toolkit keeps its own accessible names.
  Explicit wrapper factory calls keep the sample on actual Toolkit controls
  rather than similarly named built-ins (issues [#1504](https://github.com/microsoft/microsoft-ui-reactor/issues/1504), [#1566](https://github.com/microsoft/microsoft-ui-reactor/issues/1566), spec 058 §8.4).

- The Toolkit ContentSizer sample explicitly targets the advertised sibling
  instead of resizing its containing stack. The target is connected on mount and
  cleared on unmount, including when navigating away and back (issue [#1567](https://github.com/microsoft/microsoft-ui-reactor/issues/1567)).

- The Toolkit `SwitchPresenter` sample now populates native `SwitchCases` and
  drives `Value` declaratively, demonstrating matching, default and no-match
  transitions without replacing Toolkit's selected content with a Reactor
  switch expression (issue [#1568](https://github.com/microsoft/microsoft-ui-reactor/issues/1568)).

- The Toolkit `TokenizingTextBox` sample filters suggestions as advertised, using
  case-insensitive substring matching while preserving native token creation and
  removal (issue [#1569](https://github.com/microsoft/microsoft-ui-reactor/issues/1569)).

- **The Toolkit `RichSuggestBox` sample now filters and commits suggestions (issue [#1570](https://github.com/microsoft/microsoft-ui-reactor/issues/1570)).**
  Typing a mention filters the sample names case-insensitively; choosing a suggestion
  inserts the full name instead of the query text. The page shows the last chosen name
  and selection count while leaving token management to the Toolkit control.

- The Toolkit `CameraPreview` sample now waits for startup before stopping playback
  and awaiting capture/frame-reader cleanup on unmount, including after native
  retries from a failed preview. Re-entry, including a replacement mounted before
  its predecessor unmounts, waits for the preceding cleanup,
  and lifecycle failures are reported rather than swallowed (issue [#1571](https://github.com/microsoft/microsoft-ui-reactor/issues/1571)).

- The analyzers and source generators in the `Microsoft.UI.Reactor` package are
  now built against Roslyn 5.0, so they load in Visual Studio 2026 18.0+ and with
  the .NET 10.0.100+ SDK. Preview.14 through preview.18 were built against Roslyn 5.9 and
  failed with CS8032 on anything older than VS 18.9 / SDK 10.0.400, which also
  broke generator-dependent code. Visual Studio 2022 remains unsupported ([#1558](https://github.com/microsoft/microsoft-ui-reactor/issues/1558)).

- **The `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced` packages now include
  `ThirdPartyNoticeText.txt` (issue [#1535](https://github.com/microsoft/microsoft-ui-reactor/issues/1535)).** Both packages contain code ported from other
  open-source projects, but only shipped Reactor's own license.
  Each package now carries a notice file at its root that lists only the code it ports: Yoga and
  WinUIEx in `Microsoft.UI.Reactor`, and md4c, D3 and WinUI.Dock in
  `Microsoft.UI.Reactor.Advanced`. The package workflows fail if it is missing or out of date.
  The WinUIEx credit is new: window-placement persistence and the Win32 message monitor are
  adapted from it. Docs that claimed Reactor reads placements saved by WinUIEx were also
  corrected. It never did, because Reactor uses its own settings container and keys. Behavior
  and the stored format are unchanged (spec 022 §5, spec 036 §5.1 and §8, issue [#184](https://github.com/microsoft/microsoft-ui-reactor/issues/184)).

- **`REACTOR_A11Y_003` no longer flags fields that are already labeled (issue [#1007](https://github.com/microsoft/microsoft-ui-reactor/issues/1007)).** It now
  accepts a header passed positionally (`TextBox(v, set, "placeholder", "Email")`) or set with
  `with { Header = ... }`, a field wrapped in `FormField(field, label: ...)` (the fix the rule's
  own guidance recommends), and a field passed to a helper declared in the project that applies
  `.AutomationName`, `.Header` or `.LabeledBy` to it, such as a `SettingsRow(label, control)`
  row helper.

- Interaction-state borders on Control, Border, Grid, StackPanel, and RelativePanel
  restore null normal brushes and the latest normal value, including border modifier
  changes during an active interaction (issue [#1501](https://github.com/microsoft/microsoft-ui-reactor/issues/1501)).

- Removing `.Animate()` or narrowing its property flags releases the dropped
  implicit channels before handlers and modifiers run, preventing setters from
  retriggering outgoing animations. Retained layout Offset and transitions
  reapplied during the update are preserved (spec 014, Feature 3).

- Reconcile-highlight overlay lifecycle selftests wait for actual expiry completion
  and use controlled schedules to verify refresh lifetimes, removing fixed-delay
  assertion races on contended runners. Coverage includes stale callbacks after
  refresh and disposal (issue [#995](https://github.com/microsoft/microsoft-ui-reactor/issues/995); [testing guide](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/TESTING.md#timer-lifetime-tests)).

- **Release docs go live without a manual re-run (issue [#1268](https://github.com/microsoft/microsoft-ui-reactor/issues/1268)).** On 0.1.0-preview.16,
  .17 and .18 the release tag's `Publish docs` deployment reported success but was never
  served, so the new version's docs stayed missing until someone dispatched the workflow on
  `main`. GitHub Pages accepts a deployment made from a tag ref for a commit it is already
  serving and keeps serving the previous artifact (also reported upstream in
  actions/deploy-pages#383); a release tag always points at the merge commit the `main` push
  has just deployed. A tag run now publishes its version to `gh-pages` and hands the
  deployment to a `Publish docs` run it dispatches on `main`, whose `verify` job also probes
  the handed-off release directories.

- **Inline margin, padding and border edges no longer keep the previous render's value
  (issue [#965](https://github.com/microsoft/microsoft-ui-reactor/issues/965)).** With no physical value declared, `.MarginInlineStart`/`End`,
  `.PaddingInlineStart`/`End` and `.BorderInlineStart` took the edges they do not set from
  the control, which on an update still held the previous render's inline edge. Swapping
  `.PaddingInlineStart(8)` for `.PaddingInlineEnd(4)` gave `8,0,4,0` instead of `0,0,4,0`,
  and flipping `FlowDirection` under an unchanged `.PaddingInlineStart(8)` gave `8,0,8,0`
  instead of `0,0,8,0`. A flip back to left-to-right with a declared physical value could
  also skip the write and leave the right-to-left value on the control.

- **`Curve.Linear` animates at constant speed (spec 066 §16, issue [#1640](https://github.com/microsoft/microsoft-ui-reactor/issues/1640)).** Its compositor
  keyframes had no easing function, so the compositor's default ease-out applied and a
  linear animation was already about two-thirds of the way at 30% of its duration. Every linear
  path now passes a linear easing function: `.Animate(Curve.Linear(...))`,
  `AnimationScope.WithAnimation(Curve.Linear(...))`, `.InteractionStates(..., Curve.Linear(...))`
  and `.Transition(..., Curve.Linear(...))` enter and exit animations.

- ReactorGallery search keeps complete samples that contain ellipses in comments
  or display text, restoring the Pan and `OpacityTransition` examples in
  `winapp find-ui --source reactor`. Code elisions, map-token fill-ins, and placeholders
  in URI-shaped string literals are filtered, including Image and MediaPlayerElement
  sources and displayed URI templates. An independent coverage check catches missing
  cards even after index regeneration
  ([issue #1020](https://github.com/microsoft/microsoft-ui-reactor/issues/1020),
  [spec 064 §3.2](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/specs/064-search-index-framework-concepts.md#32-every-clean-card-is-emitted)).

- The doc pipeline's `render-diagrams` and `new-diagram` commands now reject
  rooted topics and topics that resolve outside `docs/_pipeline/diagrams`.
  Rendering a topic with a trailing directory separator keeps its SVGs under
  that topic's image directory. `new-diagram` also rejects IDs that are rooted
  or would place the `.mmd` outside the topic directory. Both commands report
  path errors on stderr and return exit code `1`
  ([issue #1034](https://github.com/microsoft/microsoft-ui-reactor/issues/1034),
  [spec 041 §10.3](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/specs/041-docs-comprehensive-uplift.md#103-image-and-diagram-pipeline-changes)).

## Security

- **GitHub Releases now carry the signed build (spec 022 amendment, issue [#1865](https://github.com/microsoft/microsoft-ui-reactor/issues/1865)).** After the OneBranch
  official pipeline's approved nuget.org publish, `tools/Publish-GitHubRelease.ps1` creates a draft
  GitHub Release from that run's signed `Microsoft.UI.Reactor`, `Advanced` and `Devtools`
  packages, `reactor-skill-kit-<version>.zip`, whose `mur` binaries and installer script are
  signed, and `Reactor.VsExtension.vsix`, which is now built in OneBranch with Visual Studio 2026
  and has a signed VSIX package and extension assembly. The script verifies every signature
  before attaching anything. GitHub Actions no longer creates releases: it used a third-party
  action to attach its own unsigned builds. A tag build now also fails before publishing when its
  package version, the tag and `<ReactorPublicVersion>` disagree. `OneBranch.CI.Reactor.yml`
  can now build the real VSIX and run both VSIX test projects, and the three VSIX projects build inert
  under Azure DevOps only through the overridable `ReactorVsixInertMode` property (issue [#599](https://github.com/microsoft/microsoft-ui-reactor/issues/599)).
  A stable release's VSIX gets version `X.Y.Z.65535`, so Visual Studio updates it over that
  version's previews.

- **Release builds no longer show render-error details to end users (issue [#1291](https://github.com/microsoft/microsoft-ui-reactor/issues/1291)).** Without a
  `RenderErrorHandler`, the built-in render-error fallback and the DataGrid's default
  load-error placeholder showed exception text (the fallback included the stack trace) in every
  build. They now show it only in a Debug build or under a debugger. See the Changed entry
  above and [threat model §7.8](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/security/threat-model.md#78-built-in-render-error-fallback).

- **`PathIcon(...)` data is no longer interpolated into XAML.** It used to be spliced
  unescaped into a `<Geometry>` document passed to `XamlReader.Load`, so icon data could
  inject markup. It is now passed as a single value to WinUI's path-markup converter (see
  [threat model §7.5](https://github.com/microsoft/microsoft-ui-reactor/blob/v0.1.0-preview.19/docs/security/threat-model.md#75-path-markup), PR [#1622](https://github.com/microsoft/microsoft-ui-reactor/issues/1622)).
