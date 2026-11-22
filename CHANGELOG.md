# Changelog

All notable changes to Reactor will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html)
once a `1.0.0` release is cut. While the project is pre-1.0 and labeled experimental,
the public API surface may change between releases without notice.

<!--
Conventions for contributors:

  * Use the standard Keep-a-Changelog buckets: Added / Changed / Deprecated /
    Removed / Fixed / Security. Group entries under those buckets, not under
    per-spec or per-phase headings.
  * Focus on significant or breaking changes — not every micro-feature. Per-task
    detail belongs in the originating spec, linked from each entry.
  * Cross-reference the originating spec on every line, e.g. "(spec 033 §1)",
    so readers can navigate from changelog → design rationale.
  * Within a bucket, prefer ordering by spec/section number for predictable
    reading.
  * Cutting a release: rename `## [Unreleased]` to `## [x.y.z] — YYYY-MM-DD`
    and add a fresh empty `## [Unreleased]` block (with all six bucket
    sub-headings) above it.
-->

## [Unreleased]

### Added

- **`ReactorTrayIcon.ShowFlyout(MenuItems(...))` opens a native `MenuFlyout` (spec 036
  §11.4, issue #1978).** It has submenus, keyboard navigation and menu roles, and sizes to its items;
  before, it showed a render error. Item callbacks run after the menu has closed. Other elements still
  open in the flyout window.

### Changed

- **Reordering keyed children no longer raises `Unloaded` and `Loaded` on them (spec 042).** `VStack`,
  `FlexColumn`, `Grid` and the other panels now move a child in place instead of removing it and adding
  it back, so it also keeps keyboard focus. The same goes for a replaced child with an exit
  `.Transition(...)`, which now stays loaded until its exit ends. If that child also has
  `.LayoutAnimation()` or `.Animate()`, it glides to its place behind the replacement while it exits,
  where it used to jump there. If native code counted on those events to notice a reorder, it needs
  another signal.

### Deprecated

### Removed

### Fixed

- **Hot Reload edits that add or remove elements no longer break the app or its source mapping
  (spec 010, issue #1999).** Adding anything before a `Component<T>()` call, or adding one,
  replaced the window with a `VerificationException` error screen, and next to a
  `Component<T, TProps>()` call it restarted the app. `ListView`, `LazyVStack` and the other
  factories that take `IReactorKeyed` items failed the same way. An edit could also make
  components it didn't touch report the wrong source line. Hot Reload loses type constraints on
  methods it adds ([dotnet/roslyn#73448](https://github.com/dotnet/roslyn/issues/73448)), so the
  generated interceptors avoid them, and an edit now leaves other members' interceptors alone.
- **Hot Reload can add a call to a constrained `[ReactorSourceTransparent]` helper with a private type
  (spec 010, issue #2014).** With `Row<T>(T item) where T : IRow`, adding `Row(new Item())` for a
  private `Item` replaced the window with a `VerificationException` error screen. File-local types and
  the caller's own type parameter failed the same way. If the helper's signature itself needs the
  constraint, such as `Row<T>(Box<T> box)`, these calls no longer get a source location; see known
  limitations in the source-mapping guide. A `[ReactorSourceTransparent]` helper with a `dynamic`
  parameter no longer breaks the build when source mapping is on.
- **Modifiers on a flyout or keyed `Memo` no longer disturb the wrapped element's animations on mount.**
  With `Flyout(child.Transition(...), ...).Scale(1.2f)` the enter transition was lost, and a child's
  `.ScaleTransition()` animated the wrapper's initial value in. The child's animations now start after
  the wrapper's modifiers are written (spec 066 §6.3).

- `ReactorTrayIcon.ShowFlyout` opens where the icon was tapped or activated with the keyboard, not at
  the mouse cursor, which those leave where it was (spec 036 §11.4, issue #1978).
- **Closed `CommandBarFlyout` commands survive garbage collection (issue #1957).**
  A full or allocation-driven gen2 collection while the flyout was closed could
  clear command labels and make `ShowAt` fail with `COMException` 0x80004005.
  The target now retains its generated primary and secondary command controls
  while the flyout is installed, including while closed. Command updates replace
  the retained controls, and flyout release and target teardown drop the references
  so old commands and their callbacks do not accumulate.

- **`BarChart` draws nonzero minimum values and keeps edge bars inside the plot.**
  Bars now use a zero baseline and equally spaced category bands, including negative values.
  Category labels stay centered and thin out on dense charts ([#1986](https://github.com/microsoft/microsoft-ui-reactor/issues/1986)).

- **The component dropdown in the Visual Studio extension works.** Picking a component now switches
  the preview, and the pick survives an app restart. The dropdown also shows the running component
  instead of going blank, the preview follows the active file again, and a switch that fails says why
  ([#1975](https://github.com/microsoft/microsoft-ui-reactor/issues/1975), spec 056).

- **`mur loc translate` works again without `--model`.** Its default model, `gpt-5.4-mini`, was
  retired from Copilot, so every run that didn't pick a model failed. The default is now
  `gpt-6-luna`; `--model` and `COPILOT_MODEL` still override it. A model Copilot doesn't serve is
  now reported once, with where it came from and how to pick another, instead of once per string
  (spec 005).

### Security

## [0.1.0-preview.19] — 2026-12-23

### Added

- **`ControlDescriptor.ElementSlot(ElementSlotOptions)` — one runtime primitive for owned
  text-or-element slots (spec 058, issue #1801).** The options say where a slot's values are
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
  are). See the layout and charting guides (#174).

- **Three FitParent analyzers catch silent misuses (#174).** `REACTOR_LAYOUT_001` warns when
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

- **`REACTOR_MOD_004` flags a property modifier that a later declaration replaces (issue #1784).**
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

- **Render-purity analyzers for code that relied on ancestors re-rendering (issue #1924).** A
  setter now re-renders only the component that owns it (#1921), so code that reads shared mutable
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

- **`Markdown(...)` renders GitHub alerts (issue #1864).** A block quote whose first line is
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
  (spec 058 §8.5, issue #1505).** Put it on an element record, or on a factory method, when the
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

- **`TreeView<T>` takes `.Set(...)` (issue #1819).** `TreeView<T>(...).Set(tv => ...)` configures
  the native `TreeView` on mount and on every update, as `ListView<T>`, `GridView<T>` and the
  node-mode `TreeView` already do.

- **Generated wrappers of `ButtonBase`-derived controls take a Reactor `Command` (spec 058 §8.5,
  issue #1793).** `[GenerateReactorWrapper]` on a control such as the Toolkit `SettingsCard` now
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

- **A generated wrapper's event turns on the bool that gates it (spec 058 §8, issue #1794).** When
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
  (issue #1505).

- **Wrapper generator: icon slots take `IconData` (spec 058, issue #1795).** A
  `[WrapElementSlot]` on an `IconElement` property, such as a Toolkit `SettingsCard.HeaderIcon`,
  is now `IconData?` on the record and factory, so callers write `headerIcon: FontIcon("\uE701")`
  instead of `headerIcon: Icon(FontIcon("\uE701"))`. The generator mounts `Icon(data)` with the
  slot's usual in-place reconcile, ownership and release rules, and equal icon data keeps the
  mounted icon. A property typed as a concrete icon such as `FontIcon` stays an element slot. A slot member the record declares decides the type, so a full wrapper that needs a
  custom icon element declares `public Element? HeaderIcon { get; init; }`, and a
  `[GenerateReactorDescriptor]` record opts in by declaring it `IconData?`. Existing full wrappers
  that passed an element to an `IconElement` slot need one of the two changes.

- **Generated wrappers get fluent modifiers (spec 058 §5.5, issue #1792).** A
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
  §8, issue #773).** `(0.5f, 0.5f)` is the centre. The pivot is a compositor expression on the
  element's visual size, so it follows resizes, and hit-testing and UI Automation bounds honour it. It
  works with `.InteractionStates`, `.Keyframes`, `.Transition` and navigation, and `x` is
  flow-relative (`0` is the right edge in a right-to-left layout). A `.CenterPoint()` on the same
  element becomes a pixel offset added to the origin, and animating it (`.Animate()`, `WithAnimation`)
  animates that offset. The default pivot is still the leading top corner. Navigation's DrillIn now uses the same
  binding, and puts back a page's own origin when it ends.

- **The `Microsoft-UI-Reactor-Perf` trace now says whether a render was worth it (spec 023
  §10.3–10.4, issue #1538).** Schema revision 3 appends `memoMiss` to `ComponentRender` Start,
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
  passed, and it changes no desktop settings (issues #1504, #1602).

- **`REACTOR_ANIM_004` (warning) catches facade transforms written through `.Set` on an
  element that uses the composition visual (spec 066 §9.1, issue #1642).** It warns when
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
  (PR #1692).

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
  (PR #1691, issue #1721).

- **The docs site has a Changelog page.** `/changelog` lists every release with its date,
  and each release has its own page with the Added, Changed and Fixed notes from
  `CHANGELOG.md`, plus an RSS feed at `/changelog/rss.xml`. The site build generates it, so
  links to guide pages become site links and `#1234` references link to GitHub. The header
  and the footer link to it (PR #1692).

- **Guide pages can use tabs, steps and copyable prompts.** Templates mark them with
  `<!-- tabs -->`, `<!-- steps -->` and `<!-- prompt -->` comments, so `docs/guide` still reads
  as plain Markdown on GitHub, and the site turns them into Blume's Tabs, Steps and Prompt
  components. Installation, Build with AI, the Visual Studio extension and Hot reload use them,
  for example one tab each for `winapp`, `dotnet new` and a coding agent. The markers are
  described in `docs/_pipeline/ai-author-skill.md` (PR #1692).

- **The user guide has a Security page.** [Security](docs/guide/security.md), under "Ship your
  app", collects the guidance for apps built with Reactor in one place: keeping
  `Microsoft.UI.Reactor.Devtools` and the `Reactor.DevtoolsSupport` switch out of shipped builds
  and how the preview server is protected, setting a `RenderErrorHandler`, rendering untrusted
  Markdown, treating `.resw` strings as trusted content, getting signed packages,
  and reporting vulnerabilities through `SECURITY.md`. The Devtools and Packaging pages and the
  [threat model](docs/security/threat-model.md) link to it (PR #1880).

### Changed

- **A nested component's effects run after the commit (spec 009, #1918).** `UseEffect` callbacks and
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

- **A state change renders only the component that owns it (#1921).** Before, a setter in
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
  reflection (spec 020 §11.3, issue #1873).** Hidden and computed columns participate through
  `FieldDescriptor.GetValue`, removing the two trimming suppressions from this path. A sort or
  filter field that does not name a declared column is ignored by the grid's fallback, even
  when a public CLR property has that name; requests handled by the data source are unchanged.
  **Migration:** declare a column whose `GetValue` reads that property, then hide the column
  with `HideColumn` if it should not be displayed. Hidden columns remain available to the fallback.

- **A Context provider no longer slows down skipped children (spec 009, #1920).** While any
  provider was active, every child the reconciler skipped paid a native read plus a walk of its
  subtree to look for a consumer whose value changed, even in passes where no provided value
  changed. That check now runs only below a provider (or `RequestedTheme`) that changed in the
  current pass, or in a subtree coming back after missing such a pass (a cached navigation page,
  list rows whose refresh was deferred). It also applies the skipped child's own provided values
  first, so a child that overrides a context no longer takes the full update path. On the
  `contexts` stress workload from #1916 (1,000 leaves under 16 providers) a one-leaf update went
  from about 4.2 ms to 0.7 ms, on par with having no providers. Values a custom handler pushes
  through `MountContext.PushContext` / `UpdateContext.PushContext` have no previous value to
  compare, so they keep the previous check below them, and that handler's next update counts as
  a provider change.

- **A component's own state change costs less in a large tree (spec 009, #1921).** Reactor used to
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
  animations shares one empty declaration (PRs #1900 and #1974). An element whose own properties
  changed is found to differ before its modifiers and attached properties are compared, and an
  update without gestures, drag and drop or reference modifiers no longer allocates for them (PR
  #1899). The check that skips an unchanged element no longer allocates for its theme bindings,
  context values or resource overrides, and a repeated single theme brush finds its cached style
  without building a key string (PR #1972). `UseMemoCellsByIndex` no longer reads or copies the
  whole item list when only some items changed. On the StocksGrid stress harness at 50% updates,
  #1900, #1899 and #1974 cut allocations per render by about 25%, 10% and 17%, each measured
  against the code just before it. Components, `Memo` and error boundaries also skip an internal
  lock on every mount and update in an app that hasn't used a templated list, a lazy stack,
  `ItemsRepeater` or `ItemsView` (issue #1922).

- **Input formatting, Markdown and charts allocate less (PR #1972).** The phone and currency
  formatters, input masks, hex colors, padded grid track strings, Markdown link labels and D3 path
  building no longer create temporary strings and arrays. Parsing 100 Markdown paragraphs with
  reference links allocates about half as much, and a 100-point natural spline about 60% less. The
  output is unchanged.

- **`Microsoft.UI.Reactor` now depends on `Microsoft.Extensions.Logging.Abstractions` 11.0.1 (was
  10.0.14).** It still targets `net10.0`. An app or library that references an older version of
  that package directly gets restore error `NU1605`, so update the reference to 11.0.1 or later,
  or remove it. The `System.Drawing.Common` minimum moves from 10.0.14 to 10.0.16. The Windows App
  SDK, WinUI and Win2D minimums are unchanged (PRs #1521, #1881 and #1937).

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

- **Button-family `Content` follows the element-slot rules (spec 058, issue #1801).** On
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
  issue #1819).** The hook path that `ReactorFeatureFlags.UseHookBasedPaging` turned on is now the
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
  change (issue #1819).** `InfiniteResource<T>.Items` is now a view over the loaded pages, so a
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
  debugger (issue #1291).** With no `RenderErrorHandler` configured (or one that returns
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

- **`TreeView<T>` keeps the nodes a user expanded or collapsed across re-renders (issue #1819).**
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
  `ICommand Command` (spec 058 §8.5, issue #1793).** The name now holds the Reactor `Command`.
  **Migration:** wrap an MVVM command with `command: CommandInterop.FromCommand(vm.SaveCommand, "Save")`
  to keep the new behaviour. To keep the native `ICommand`, set it with `.Set(c => c.Command = myCommand)`,
  or keep it as a property under another name with `[WrapAlias("NativeCommand", "Command")]`.
  `Exclude = new[] { "Command" }` opts out of the Reactor command.

- **Breaking: wrapper generator full wrappers infer element and text-or-element slots (spec 058
  §8.4, issue #1797).** A `UIElement`-typed property other than the content slot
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
  mount (spec 047 §6.2, issues #1780, #1781).** This covers a `Border`'s `.Background(brush)`
  and `.BorderBrush(brush)` against its record `Background` and `BorderBrush`, and a `Canvas`'s
  `.Background(brush)` against its record `Background`. Before, whichever of the two had changed
  last won. Removing the modifier shows the record brush, and setting the record to `null` with no
  modifier releases the property, so a `.Background(Theme.X)` or `.BorderBrush(Theme.X)` brush,
  which still yields to the record, shows again.

- **Wrapper generator: element slots track the child they mounted and give back the
  control's default (spec 058, issue #1796).** A `[WrapElementSlot]` now reconciles, unmounts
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
  to 4, issue #1630).** A non-identity transform or any of the four transitions takes the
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

- **Breaking: each package's main assembly is now named after the package (issue #1664).**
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
  (PR #1631).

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
  (spec 042 §4, issues #1919 and #1950).

- A keyed list now moves only the rows that change place in a reorder: the rows on a longest
  increasing subsequence of their old positions stay put (spec 042 §4, issue #1949). Moving one
  row to the other end of the list is one `Move` instead of one per row it passes. On a live
  1,000-row `ListView` that took ~370 ms and now takes ~7 ms, and on a `LazyVStack` it now takes
  ~0.8 ms. Under `Animate(...)`, every row the reorder displaced still gets the
  move animation. On a `LazyVStack`, when a row moves from above the viewport to below it, the
  visible rows now stay in place instead of shifting up a slot. If that row had focus while
  scrolled out of view, focus goes to a visible row rather than following it below the viewport.

- `UseState` setters and both `UseReducer` callbacks defer marshaling closures
  until an off-thread call needs the UI dispatcher. UI-thread and `threadSafe: true`
  invocations avoid those allocations, including unchanged values; callback identity,
  equality checks, and cross-thread dispatch behavior are unchanged (issue #659).

- `UsePersisted` setters also defer marshaling closures until an off-thread call
  needs the UI dispatcher. UI-thread writes avoid these allocations without changing
  equality checks, callback identity, or save-on-unmount scope behavior (issue #659).

- Avoid redundant element copies when assigning keys in built-in component factories,
  DataGrid rows, and resize grips. `WithKey` reuses an immutable element when the
  supplied key is already the same string reference. Different key references still
  produce a copy, and key values and formatting are unchanged (spec 042 §5).

- **`REACTOR_A11Y_003` now covers `ComboBox` and `ToggleSwitch` (issue #1007).** A bare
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
  degrees, like `.Rotation()` (issue #1615).** It used to be passed to the compositor as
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
  Malformed `PathIcon(...)` markup still throws, as before (PR #1622).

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
  (issue #1599).** It replaces `8.3.260402-preview2` for the wct-controls sample and the selftest
  hosts. `8.3.261203` is skipped because it ships Windows
  assets only for `windows10.0.26100`, which `net10.0-windows10.0.22621.0` apps can't use. The
  sample's `Segmented` now exposes the UIA Selection and SelectionItem patterns, and
  `SettingsCard`'s chevron is a `FontIcon` set in its constructor, which an `actionIcon:` slot
  restores when removed. The shipped Reactor packages don't reference the Toolkit and are unchanged.

- **`ThemeRef` modifiers (`.Background(ThemeRef)`, `.Foreground(ThemeRef)`, `.BorderBrush(ThemeRef)`,
  `.WithBorder(ThemeRef)`, `SplitView(...).PaneBackground(ThemeRef)`) bind each property with
  `FrameworkElement.SetThemeResourceBinding` instead of a synthesized `{ThemeResource}` Style.**
  The binding is the code equivalent of `{ThemeResource}`, so it follows Light/Dark, high
  contrast and an ancestor `RequestedTheme` as before, and the PR #1636 fixes carry over.
  Reactor no longer writes `Style`, so the app's own Style always stays, including a Style for
  a third-party control type, which the themed Style used to replace with a warning. A key is
  passed as is, so one with both quote characters, a tab or a line break now binds instead of
  being skipped. An explicit brush (`.Background(brush)`, a `.Set` setter, an element property)
  still wins over the ThemeRef. A key that changes to one WinUI can't find now clears the
  property instead of keeping the previous key's brush. The bound value is a local value, so
  `ReadLocalValue` reports the resolved brush where it used to report unset. Requires the
  experimental Windows App SDK channel, like #1125 (winui3-integration proposal #22, issue #522).

### Deprecated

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

### Removed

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
  true` no longer needs a second switch (spec 020 §15 Q1, issue #1819).** The window-focus refetch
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

- **`ModifiedElement` is removed (issue #1819).** It was a wrapper record kept for code written
  before modifiers were stored on the element, and nothing in Reactor has produced it since
  before the first preview. The fluent modifiers (`.Margin()`, `.Background()`, `.OnMount()` and
  the rest) already store modifiers on `Element.Modifiers`, so only code that built one by hand
  breaks. Replace `new ModifiedElement(inner, mods)` with the fluent modifiers, or with
  `inner with { Modifiers = inner.Modifiers?.Merge(mods) ?? mods }`. The reconciler,
  source publishing and keyed-list diagnostics no longer look through the wrapper.

- **`DataPageCache<T>`, `CacheBlock<T>`, `BlockStatus`, `ReactorFeatureFlags.UseHookBasedPaging`, and
  `DataGridState<T>.PageCache` and `RowKeyCache` are removed (spec 020 §11.3, issue #1819).** They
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
  §5.3.1, issue #1819).** Every pane is now a `Document` or a `ToolWindow`, and no other type can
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

- **`TreeViewNodeData.ContentElement` is removed (issue #1819).** It was obsolete since #453
  (the fix for #447), and nodes that used it rendered blank once WinUI recycled their
  containers. For rich node content, use the typed
  `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)`, where `viewBuilder` returns
  each node's element and can `switch` on the item for different node shapes. `OnItemInvoked`,
  `OnExpanding`, `SelectionMode`, `CanDragItems`, `AllowDrop`, `CanReorderItems` and `.Set(...)`
  match the node-mode ones, and the callbacks hand back your own item. A node's `IsExpanded`
  becomes a selector on the tree, `with { IsExpanded = item => ... }`. Node views mount when
  WinUI realizes their rows and unmount when the rows are recycled, as in `ListView<T>`, so an
  effect that has to run for collapsed nodes belongs in the component that owns the tree. Text
  trees built with `TreeView(TreeNode(...))` work as before.

- **`ReactorApp.ActiveHost` is removed (spec 036 §12.4, issue #1819).** It had been
  `[Obsolete]` since the window model landed (#215). Use `ReactorApp.PrimaryWindow?.Host` for the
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

- **`IDockBehavior` and `DockManager.Behavior` are removed (spec 045 §5.3.5, issue #1819).** Both
  were `[Obsolete]` since docking Phase 2, and the docking host never called the interface, so
  setting `Behavior` had no effect. Move the handlers to the per-event props on `DockManager`.
  `OnDocked(src, target)` becomes `OnContentDocked = e => …` with `e.Content` and `e.Target`, and
  `OnFloating(content)` becomes `OnContentFloated` (or `OnContentFloating`, which can cancel the
  tear-out) with `e.Content`.

- **`Redraw` is removed from `ChartHandle<T>`, `PieChartHandle<T>` and `TreeChartHandle`
  (issue #1819).** It has been `[Obsolete]` and empty since charts became native element
  trees, so calling it already did nothing. Delete the call and update the chart through
  state instead, for example `setData(newData)` or `setRoot(newRoot)`. The handles and
  `OnReady` stay, and still expose the chart's `Canvas`.

- **`REACTOR_POOL_001` is retired (spec 067 §13 Q4, issues #1193 and #1195).** It warned that a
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
  with it (PR #1622).

- **The Visual Studio extension (Reactor Preview VSIX) no longer supports Visual Studio
  2022 (issue #1557).** Its manifest now targets Visual Studio 2026 (`[18.0,19.0)`), the only
  toolchain CI builds it with. `Build-Vsix.ps1` and `Reinstall-Vsix.ps1` only use Visual
  Studio 2026 instances, and `bootstrap.ps1` skips the extension when the newest instance is
  Visual Studio 2022. The build's fallback to the `Microsoft.VSSDK.BuildTools`
  package targets now follows the restored package instead of a hardcoded version.

- **The obsolete fluent modifier aliases are removed (issues #268, #260 and #1819).** They were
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

- **The `--preview` and `--preview-list` devtools flags are removed (issue #1819).** They were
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
  surface (issue #1819).** `window.Progress`, `window.Overlay`, `window.SetThumbnailToolbar(...)`
  and `window.ClearThumbnailToolbar()` move to `window.TaskbarItem.Progress`,
  `window.TaskbarItem.Overlay`, `window.TaskbarItem.SetThumbnailToolbar(...)` and
  `window.TaskbarItem.ClearThumbnailToolbar()`. From a component, that's
  `UseWindow()!.TaskbarItem`. Behavior is unchanged. Each feature is still allocated on first use,
  thumbnail-toolbar clicks still reach `OnClick` on the UI thread, and the toolbar's icons and
  click handlers are still released when the window is disposed.

- **`ItemsHostOptions` is removed (spec 047, issue #1819).** The empty record was left over
  from an experimental `ItemsHost` shape that was replaced before any preview shipped, and no
  API accepts it. Code that only names the type should delete the reference.

### Fixed

- **A `FlexPanel` child that flex-shrink makes smaller is measured at its final size (issue
  #1888).** The child kept the size it was first measured at, and WinUI doesn't arrange an element
  below that size, so it ran past its slot and was clipped. In
  `FlexColumn(TitleBar(...), ScrollViewer(...))`, or with a `NavigationHost` as the body, the end
  of the content could not be scrolled into view, by about the height of the title bar. `Flex`,
  `FlexRow` and `FlexColumn` now measure such a child again. Differences of up to one physical
  pixel are still ignored, so a width resize doesn't make heights wobble.

- **Controls that used `.InteractionStates()` or `.Keyframes()` no longer stay in memory after
  their window closes (spec 014, Features 5 and 8).** Reactor tracked them in two process-wide
  tables and removed a control only when it was unmounted. Closing a window, or disposing a
  `ReactorHostControl`, drops the tree without unmounting it, so those controls stayed referenced
  until the app exited. The tracking now lives on each control (PR #1713).

- **Removing a whole `ListView`, `GridView`, `ItemsView` or `ItemsRepeater` unmounts its rows (issue #1970).**
  WinUI recycles a container when its item leaves a list that stays, but not when the list itself goes
  away, so the rows' effect cleanups never ran and their components stayed in memory until the host was
  disposed.

- **A state change under a reused element isn't lost outside the visual tree (spec 009, #1964).**
  A component in flyout, tooltip, popup or dialog content kept showing its old state when the
  control holding that content, or an element between two components in it, was the same instance as
  in the previous render (`UseMemo`, a cached element, `Memo(key, …)`). So did one in a collapsed
  `Expander`, an unselected `TabView` tab or `Pivot` item, or a control not laid out yet. The pass
  now finds a path to it. Content its control hasn't put in the visual tree, including an overlay
  on a control in such content, takes a second pass for its first update.

- **A keyed `ListView<T>` or `GridView<T>` keeps its selection when the list is reordered or
  filtered (#1955, spec 042 §4).** WinUI clears the whole selection on any `CollectionChanged`
  `Move`, even when the moved row isn't selected. Reactor now reads the selected rows by key before
  the keyed diff and selects them again after it. The item-list `SelectionChanged` callback stays
  quiet while the same rows are selected; `SelectedIndexChanged` reports the selected row's new
  index, and a selected row that leaves the list is reported once, after the diff. A controlled
  `SelectedIndex` still wins, so pass the new index back. `ItemsView` is unchanged.

- **A `Popup` that mounts with `isOpen: true` opens instead of crashing (#1963).** WinUI throws
  `XamlRoot must be explicitly set for unparented popup` when a popup opens before it is in a
  window, so `show ? Popup(..., isOpen: true) : null` showed the render error page. The popup now
  opens once it has loaded, unless a later render closed or removed it first.

- **An expanded docking side pane no longer closes and reopens on every re-render (#1963).**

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

- **A context change reaches its consumers below a component that skips its render (#1917).**
  A `Component<TProps>` or `Memo` between a provider and its consumers with unchanged props
  skipped its whole subtree, so the consumers kept the old value until something else rendered
  that component. The skipped component now walks down to them, whether the provider sits on its
  element or on a wrapper above it (spec 009, "context changes must bypass memoization").
  That includes consumers in content a control holds outside its children: `.WithFlyout`,
  `.WithContextFlyout`, `.WithToolTip(element)`, `Flyout(...)`, a drop-down or split button's
  `flyout:`, `Popup` and an open `ContentDialog` (#1927). It also includes every element slot of a
  control, such as a `NavigationView` or `TitleBar` header, tab and `FlipView` pages, `ScrollView`
  content, inline UI in a `RichTextBlock` and the items of `ListView(elements)` (#1965).

- **A component in a control slot runs its effect cleanups when the control is unmounted (#1965).**
  In a `NavigationView`, `TitleBar`, `InfoBar`, `Pivot`, `SemanticZoom`, `ParallaxView` or
  `ItemContainer` with no callbacks and no key, in a typed `FlipView`, and in the inline UI of a
  `RichTextBlock` with a key, they never ran.

- **A context change also reaches consumers below a `Memo(key, …)` whose key is unchanged (#1927).**

- **A drop-down or split button's `flyout:` content is updated in place (#1927).** `flyout:` written
  inline is a new element every render, and each one built a new flyout: an open flyout or menu
  stopped updating, and components in it lost their state. It now behaves like `.WithFlyout`.
  Dropping `flyout:` removes the flyout, which used to stay.

- **Context flyout, element tooltip and button `flyout:` content is unmounted when it is replaced,
  dropped or its control goes away (#1927).** It used to be left without running effect cleanups or
  `.OnUnmount`, and its components stayed registered until the window closed. Changing a
  `.WithFlyout` or `.WithContextFlyout` between content and `MenuItems(...)` now replaces the
  flyout, and `.ToolTip("text")` comes back when a `.WithToolTip(element)` over it is dropped.
  An open flyout or menu is closed when it is replaced by another kind, dropped or its control is removed.

- Line/Bar/Area and Tree charts whose size is at or below their own margins (40/20 by 20/30
  for line, bar and area charts; 40 on every side for trees) draw an empty canvas instead of
  reversed or overflowing geometry, as `PieChart` already did when its radius no longer fits.
  All three now raise `OnReady` for that empty canvas too. It matters most for `.FitParent()`
  charts in a small slot, but applies to fixed `.Width`/`.Height` too (#174).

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

- **`DataGrid` shows its error template when the first page fails (issue #1819).** It used to show
  the empty template, as if the source had no rows. An observable source's `DataChanged` raised off
  the UI thread now reloads on the UI thread. Two more fixes apply to apps that had turned
  `ReactorFeatureFlags.UseHookBasedPaging` on: rows that scroll into view after a click or another
  state change fill in instead of staying placeholders, and a failed first page no longer leaves a
  page of placeholder rows instead of the error.

- **A page whose fetch the source cancels on its own, such as an HTTP timeout, fails instead of
  staying in flight (issue #1819).** `UseInfiniteResource` treated any cancelled fetch as its own,
  so the page never loaded, never errored and was never requested again. It now shows as
  `LoadState.Error`, and `Retry()` or scrolling back to it requests it again. A failed first page
  also no longer leaves a page of placeholder rows in `InfiniteResource<T>.Items`.

- **`InfiniteResource<T>.Refresh()` keeps the known `TotalCount` while the first page reloads, as
  documented (issue #1819).** It used to start from an empty list, so a `DataGrid` over an
  asynchronous observable source showed the loading template on every `DataChanged` and lost its
  scroll position. The grid now also reloads the rows in view after a refresh.

- **A flyout's `.Background(brush)` or `.BorderBrush(brush)` no longer covers its target's own
  hover brush while the target's record brush changes (issue #1814).** With
  `Flyout(Canvas() with { Background = … }.InteractionStates(…), …).Background(brush)`, an update
  that cleared or changed the target's record `Background` while the pointer was over it wrote the
  flyout's brush over the hover brush. `Border` did the same for `Background` and `BorderBrush`.
  The hover brush now stays until the pointer leaves, and then the flyout's brush shows. A flyout
  brush that changes still replaces the hover brush right away, and a changed `.BorderBrush(brush)`
  no longer comes back as the old brush when the pointer leaves.

- **An element whose showing interaction state stops declaring a foreground shows its normal
  foreground at once (spec 067 §6.6, issue #1821).** When an update kept `.InteractionStates()` but
  the state showing (under the pointer, pressed or focused) no longer declared a `foreground:`, the
  state's brush stayed on screen until the next transition. That hit, for example, a `TextBlock`
  that kept the same `.Foreground(brush)` instance across the update. The foreground the update
  leaves (the record, a modifier, or the style's) now shows straight away, as it now does for a
  withdrawn state `background:` or `borderBrush:`, and a `.Set(...)` writing the foreground in that
  update still wins. A state foreground that changes to another brush still shows the old one until
  the next transition.

- **Moving the only document out of the only document area no longer leaves an empty one behind
  (spec 046 §6.5, issue #1819).** Dragging that document to split a group, docking it there with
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
  ([threat model §6](docs/security/threat-model.md#6-trust-boundaries), PR #1880).

- **`RichMessage` shows `<` and `>` in string arguments as typed, and no longer turns `&` into
  `&amp;`.** Arguments were HTML-escaped so they couldn't create a tag, but the escapes were
  never decoded, so a name like `A & B` showed as `A &amp; B`. Reactor now masks only `<` and `>`
  in arguments and restores them after the tags are split, so arguments still can't form a tag,
  and entity text written in the pattern is left as written (PR #1880).

- **On a shared target, the wrapper's modifier keeps winning after an update, as it does at mount
  (spec 067 §6.3, issue #1784).** A flyout decorator or keyed `Memo` puts its modifiers on the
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
  update (spec 047 §6.2, issue #1781).** With a modifier that reused one brush instance, an
  unrelated update switched to the record brush. Removing the modifier cleared the property even
  while the record still declared a brush, and setting the record to `null` left the old brush in
  place. A hover state now exits to whichever brush wins, and keeps showing while a removed
  modifier hands the property to the record.

- **Reusing a brush instance no longer leaves a hover brush on screen, or lets a `Border`'s record
  `Background` replace its `.Background(brush)` modifier (issue #1780).** The modifier apply arms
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
  clamp-filtered intent (issue #718). See the
  [design and validation notes](docs/research/rich-text-scroll-anchor-hardening.md).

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
  uses (issue #1133).

- A pooled `TextBlock`, `Border`, `Grid`, `StackPanel`, `Image` or other non-Button control
  no longer keeps the previous renter's `.WithFlyout(...)` flyout. On any control, including a
  `Button`, dropping `.WithFlyout(...)` on an update now removes the flyout instead of leaving it
  attached, and when the control unmounts the flyout's content is unmounted with it, so
  components inside it run their effect cleanups. `REACTOR_MOD_002` now also reports
  `.Set(c => FlyoutBase.SetAttachedFlyout(c, ...))` on a non-Button control and suggests
  `.WithFlyout(element)`, with no code fix (issue #1753).

- `bootstrap.ps1` preserves the downloaded Copilot runtime's dot-files when packing
  `mur`, instead of failing Release packaging with NU5119 (issue #1507).

- Theme brushes that Reactor resolves itself now follow a Windows contrast theme being turned
  on or off while the app runs: `.Resources(...)` overrides with `Theme` tokens,
  `ThemeRef.Resolve` in a render, and validation styling, memoized subtrees included. Each
  `ReactorHost` and `ReactorHostControl` now hears WinUI apply the contrast theme and
  re-renders then. Before, a window without a chart never re-rendered for it, and an embedded
  host re-rendered on the system notification, before WinUI had switched (#1506).

- `bootstrap.ps1` now installs the Windows App SDK template pack from the NuGet mirror or
  `-NuGetConfig` it selected, like its other steps. Before, the template step ran from the repo
  root, where `dotnet new install` reads the repo `nuget.config` (nuget.org only), so it failed
  on networks that block nuget.org. With a selected feed the step now runs from a temporary
  folder outside the repo; without one nothing changes (#1508).

- Rebuilding an equivalent normal foreground brush preserves an unchanged active interaction
  foreground on Flyout targets while its tracker survives the update, and updates the brush
  restored when the state ends (#1727).

- Dropping `.Padding(x)` and `.PaddingInlineStart(y)` or `.PaddingInlineEnd(y)` in
  the same render now releases the padding. Before, the control kept `x` as a
  local value, so a `Button` never got its themed padding back (issue #1749).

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

- **A pooled control no longer keeps the previous renter's `.RequestedTheme(...)` (issue #1717).**
  The pool never cleared `RequestedTheme` when a control returned to it, and a mount doesn't clear
  modifiers the new element doesn't declare. So a control that had rendered with
  `.RequestedTheme(ElementTheme.Dark)` and was then reused by an element without that modifier kept
  rendering its whole subtree in the dark theme. The pool now clears it, like every other modifier
  value.

- `RichTextBlock` and all `IconElement` types, including `AnimatedIcon`, now
  support common `.Foreground(brush)` modifiers and interaction-state foreground
  overrides. `.Foreground(ThemeRef)` uses the same receiver lookup, and
  `REACTOR_MOD_003` now accepts the supported `.Foreground(...)` calls (issue #1674).

- Flyout, MenuFlyout, and CommandBarFlyout retain the shared interaction tracker
  when their target removes its own states while the outer state remains active.
  Foreground updates follow the same equivalent-brush and active-state checks as
  plain targets. Saved `Foreground`, `Background`, and `BorderBrush` restore values
  stay current, including typed brush writes, without changing setter order.
  Releasing foreground overrides avoids restoring removed or replaced brushes (#1728).

- Changing `.Opacity()` preserves playback progress when the current keyframe entry
  animates opacity and its trigger stays the same. Removing the looping entry or
  finishing a one-shot applies the latest declared opacity (#1651, #1660).

- **Changing only `.XYFocusKeyboardNavigation(...)` now updates the control (spec 067 §14).** The
  reconciler's skip check never compared this modifier, so an element whose only change was its
  XY focus keyboard navigation mode skipped the update and kept the old mode.

- **`WindowLevel.AlwaysOnTop` refused by Windows is now reapplied (spec 054, issue #1707).** Windows
  can decline a runtime topmost request from an app that doesn't own the foreground, for example
  while the workstation is locked. The call reports success but the window never becomes topmost, and
  Reactor never retried, so `Spec.Level` said `AlwaysOnTop` while the window wasn't. Reactor now checks
  the result, logs a `DiagnosticLog` warning once, and reapplies the level the next time the app is
  activated, either by gaining the foreground or by one of its windows activating.

- `.LayoutAnimation()` uses linear easing for position and optional size changes in
  non-spring mode (#1652).

- **Unmount clears a `.Ref` declared on a keyed `Memo` (issue #1659).** A keyed Memo
  mounts no control of its own, so the ref points at the control its child mounted, and
  unmount only cleared refs declared on that control's own element and its decorators. The ref kept
  pointing at the control after it left the tree, and after an unrelated element rented it from the
  pool. Unmount now clears every ref the reconciler pointed at the control, whichever layer declared
  it.

- **An exit `.Transition()` declared on a keyed `Memo(key, …)` now plays when the Memo is removed or
  its key changes (issues #1663 and #1665).** The control used to leave the tree at once, while the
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
  opacity in between (spec 066 §3, issue #1680).

- An opacity `.Keyframes(...)` animation that starts before XAML has rendered the element's own
  `Opacity` (a `.Opacity(x)` modifier or a style setter, for example at mount) now keeps playing.
  XAML writes that value to the visual when it first renders it, which stopped the animation, so
  `Border(...).Opacity(0.4).Keyframes("fade", ...)` never animated. Reactor restarts the keyframe
  once after that frame unless an intervening write, such as a `.Set(...)` callback, has taken
  over opacity. A `.Opacity(...)` update is deferred while the keyframe still owns opacity.
  A later style change to `Opacity` still stops a running opacity keyframe (spec 066 §3, issue #1669).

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
  text remains selected for copy, UI Automation and scrolling (PR #1698).

- **A `UIElement.Translation` drag keeps working on an element with `.InteractionStates(...)`
  (spec 066 §4.3, issue #1642).** Returning to the normal state enabled translation on the
  composition visual even when no state sets `translation:`, after which WinUI ignored every
  later `fe.Translation` write. A card dragged by writing `fe.Translation` from a handler
  stopped moving after the first time the pointer left it. Reactor now enables translation
  only for a declared `.Translation()`, `translation:` keyframe or `.InteractionStates`
  translation. Don't write `fe.Translation` on an element that declares one of those.

- **A pooled control no longer hands its previous renter's local values to the next renter
  (spec 066 §7, issue #1662).** A `TextBlock` or control mounted where one with `.Foreground(...)`
  was removed kept the old brush, and so did a `RichTextBlock` a custom handler rented itself. A
  `Button`, `TextBox` or `ToggleSwitch` kept
  a previous `.FontSize(...)`, `.FontFamily(...)`, `.FontWeight(...)`, `.TabIndex(...)` or
  `.SoundMode(...)`, any element kept `.XYFocusKeyboardNavigation(...)` and `.TabNavigation(...)`,
  and a `.Set(c => c.Clip = …)` clipped the next renter. The pool now clears
  them all on return, so a renter shows its own values or the defaults.

- Idle Markdown text-selection scopes no longer enumerate native text or compute
  transforms on unrelated window layout passes. Input and automation access refresh
  stale documents lazily; active selections retain layout tracking and streaming
  endpoint remapping. One scope per message remains supported (PR #1617).

- `RichTextBlock(...).Foreground(ThemeRef)` now uses the theme resource for the
  block's default text brush and updates it when the block's effective theme
  changes (issue #1002).

- **`.LayoutAnimation()`, `.Animate()` and the implicit transitions no longer remove each
  other's animations, and removing a transition modifier removes the transition (spec 066 §6,
  issues #1625 and #1626).** They all install implicit animations on the element's composition
  visual, and now claim and release them per property through one owner. Applying or removing
  `.LayoutAnimation()` replaced the whole collection, so an `.OpacityTransition()`,
  `.ScaleTransition()` or `.RotationTransition()` installed on the compositor (after another
  feature took the visual) stopped animating. Dropping `.OpacityTransition()`,
  `.ScaleTransition()`, `.RotationTransition()` or `.TranslationTransition()` on a later render
  now clears it, so the property jumps again. When two features animate the same property, the
  winner keeps the rule it had (`.LayoutAnimation()` over `.Animate()` over a transition), and
  removing the winner brings the other back instead of leaving no animation.

- **`.OpacityTransition()`, `.ScaleTransition()`, `.RotationTransition()` and
  `.TranslationTransition()` work with every compositor feature (spec 066 §5, issue #1623).**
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
  `OpacityTransition` (spec 066 §5.6 and §7.4, issue #1624).** Both lanes clear a panel's
  `BackgroundTransition`, and dropping `.BackgroundTransition()` on a later render clears it too
  (the Background arm of #1626). `.OpacityTransition()` no longer sets WinUI's XAML transition, so its
  control is pooled in the visual lane, and a control whose `OpacityTransition` a `.Set` wrote is
  dropped, because that transition locks its `RenderTransform` as the transform transitions do.

- **Controls whose composition visual Reactor took are pooled again, and the pool no longer hands a
  renter the previous renter's theme transitions or a taken visual (spec 066 §7, issues #1624,
  #1639 and #1643).** `.Animate()`, `.Transition()`, `.InteractionStates()`, `.Keyframes()`,
  `.LayoutAnimation()` and `.ScrollLinked()` take the element's visual for good, which made the
  control unpoolable, so every remove and remount built a new control and took its visual again.
  The pool now keeps those controls in a second lane, reset to a fresh control's pixels (animations
  stopped, implicit animations dropped, identity transforms), and hands them only to an element that
  takes the visual at mount and has no `.Set` setter or `.OnMount` callback, so user code never meets a
  control whose `Rotation` or `Scale` write would throw. The marker that picks the lane now lives on
  the native control and is set on every handoff, so a staggered panel's children no longer reach a
  plain renter, where a `.Set(b => b.Rotation = …)` threw `UnauthorizedAccessException` (#1643). Both
  lanes clear `ChildrenTransitions`, `ChildTransitions` and `ContentTransitions`, so a pooled panel,
  border or button no longer plays the previous renter's `.WithTransitions(...)` (#1639).

- An app whose assembly name matches one of its references no longer crashes at startup. In
  preview.18, a file-based app saved as `reactor.cs` failed with a `TypeLoadException` for
  `ReactorStaticInfoBuilder`: assembly names are case-insensitive, so the app loaded in place of
  `Reactor.dll`. That name now works, because Reactor's assembly is `Microsoft.UI.Reactor.dll` (see
  Changed). Any other match now fails the build with `REACTOR_BUILD_001`; set
  `ReactorSkipAssemblyNameCollisionCheck=true` to opt out. `mur --create` also rejects project
  names that collide with Reactor's assemblies (issue #1664).

- Removing a `.Keyframes(...)` animation, or unmounting its element, now stops a running
  `rotation:` channel when the keyframes never used `translation:`. The cleanup stopped every
  channel inside one `try`, and stopping `Translation` throws when translation was never
  enabled, so the rotation stop was skipped and the animation kept running on the control.
  Each stop is now independent, and `Translation` is stopped only when the property exists.
  When an update removes keyframes, or some of their entries, from a control that stays
  mounted, it stops a channel only while the animation running there is still one a removed
  entry started, and it does so before the control's handler and modifiers run. Animations
  that other features started, including a Flyout target's own keyframes and modifier
  animations, keep running (spec 066 §7.3, issue #1641).

- **Resolving a theme resource for the theme the app is not using returns that theme's
  brush and no longer changes the brush for the whole app (issue #1534).** WinUI creates a
  theme dictionary entry the first time it is read, using the app's theme. Reactor read the
  entries from code, so in a Light app `ThemeRef.Resolve("ControlFillColorSecondaryBrush",
  isDark: true)` returned the Light color, and every Dark element using that key showed the
  Light color from then on. Most theme keys were affected in both directions. The same lookup
  backed `.Resources(...)` overrides with theme tokens under an element with the other
  `RequestedTheme`, and validation styling in such a subtree. Reactor now asks WinUI to resolve
  the key on an element in the requested theme, as a `{ThemeResource}` reference does, and
  only reads the dictionaries itself when WinUI cannot find the key for that theme, never
  reading WinUI's own `XamlControlsResources` that way. The lookup uses
  `FrameworkElement.SetThemeResourceBinding` too, so a key with both quote characters, a tab
  or a line break resolves through WinUI instead of only through the dictionaries (issue #1634).

- `ThemeRef` modifiers that go through the synthesized `{ThemeResource}` Style, ported from
  the `SetThemeResourceBinding` work in PR #1618 so they don't wait for a new Windows App SDK
  (PR #1636):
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
    replacing it, and dropping the `ThemeRef` restores it (issue #522 path). A Style whose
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
  `TranslationTransition` properties (issue #1614).

- `.CenterPoint()`, `.Rotation()`, `.Scale()` and `.Translation()` no longer throw when
  combined with `.InteractionStates()`, `.Transition()`, `.Keyframes()`, `.Animate()`,
  `.LayoutAnimation()` or `.ScrollLinked()`. Previously a non-default `CenterPoint`,
  `Rotation` or `Scale` made those features throw `UnauthorizedAccessException`, either at
  mount or from the pointer handler on hover, and an animated child insert or move of such
  an element didn't animate. Leaving an interaction state also returns to the element's own
  transform values instead of identity (state values are still absolute targets), and
  `Transition.Scale` scales relative to the element's `.Scale()` (issue #1613).

- `VirtualList.OnVisibleRangeChanged` now observes the current callback, item height
  (or estimate), and spacing after rerenders. Removing and re-adding the callback
  preserves the native viewer and its single subscription, which is detached when
  the component unmounts (spec 017, VirtualList).

- Tight Markdown list items keep their leading text before child lists, headings,
  blockquotes, and code blocks. Ordered numbering is preserved across nesting
  levels, including in cross-block text selection (PR #1628).

- Markdown selection drag autoscroll uses the enclosing scroll viewport's edges,
  not individual message boundaries. Dragging above or below a message while still
  inside the enclosing `ScrollView`/`ScrollViewer` no longer causes autoscroll
  (PR #1631, openclaw/openclaw-windows-node#1844).

- Markdown edge-drag autoscroll tries the next enclosing scroller when a nested
  `ScrollView` or `ScrollViewer` cannot move farther in the drag direction or
  declines the request, but only if the pointer is beyond the enclosing
  scroller's visible edge (PR #1500, follow-up to #1475).

- Removing the last `.Scale()`, `.Rotation()`, `.Translation()` or `.CenterPoint()`
  declaration restores its identity value and releases modifier-owned composition
  animations. Removing `.Opacity()` also releases its compositor override so styles
  take effect again; surviving declarations on shared-control wrappers are preserved
  (issue #1001).

- `.Rotation()` is now degrees when it animates, as it already was for static
  writes. With `.Animate()` or `AnimationScope.WithAnimation(...)` the value was sent to the
  compositor's radian channel, so `.Rotation(90)` settled at about 116.6° (issue #1615).

- Changing only an animation or transition declaration on an otherwise unchanged element
  now takes effect. The check that skips unchanged elements ignored `.Animate()`,
  `.LayoutAnimation()`, `.OpacityTransition()` and the other implicit transitions,
  `.WithTransitions()`, `.Transition()`, `.InteractionStates()`, `.Keyframes()`,
  `.ScrollLinked()`, `.Stagger()` and `.ConnectedAnimation()`, so the control kept the old
  configuration, and `.Keyframes()` didn't play when only its trigger changed. The
  declarations compare by value (keyframes, scroll expressions with the same
  `ScrollViewer`, transition durations and settings, solid brushes by color and opacity),
  so an element whose declarations didn't change still skips its update (issues #1536 and
  #1702; spec 014).

- Generated wrapper callbacks now resolve the subscribed outer control when native events
  forward an inner control, null, or unrelated sender. Current callbacks, original event
  arguments, echo suppression, and native-identity subscription gates are preserved
  (spec 058 §8.3, issue #1573).

- The Toolkit `TabbedCommandBar` sample now composes its document below the native
  ribbon instead of assigning the inherited `Content` property, which the Toolkit
  template does not display. Native tabs and commands remain intact, with visible
  command feedback that stays current across rerenders (issue #1577).

- The Toolkit sample's GridSplitter panes and HeaderedContentControl card use
  `Theme.CardBackground` instead of a hardcoded pale background, adapting to the app
  theme and avoiding `REACTOR_THEME_001` errors in package consumers with warnings
  treated as errors (issue #1578).

- **A button whose content is an element no longer remounts that content after a garbage
  collection.** `Button`, `ToggleButton`, `HyperlinkButton`, `CheckBox`, `RadioButton` and the
  rest of the button family remembered which child they owned by the control's managed wrapper.
  When a collection replaced that wrapper between renders, the next update mounted a second copy
  of the content instead of updating it, which dropped its state (an `AnimatedIcon`'s visual
  state, focus, caret) and leaked the old copy without unmounting it. The record now lives on the
  native control. Found through the intermittent `AnimIconInButton_*ContentUpdatedInPlace`
  selftest failures.

- **Generated wrappers preserve their control library's XAML metadata under
  trimming/NativeAOT (issue #1565, spec 058 §9a).** A unique publicly constructible
  metadata provider is now registered through a static reference when the wrapper
  is first used, fixing code-only Toolkit SettingsCard/SettingsExpander consumers
  without rooting whole assemblies. Provider-free controls and explicit registration
  remain supported; `REACTORGEN016` warns about ambiguous or nonconstructible providers.

- The Toolkit RangeSelector sample now controls both endpoints through the shared
  native event. It demonstrates pointer-driven parent acceptance/rejection, independent callback
  counts and echo-free parent resets instead of calling one-way values controlled
  (issue #1566; depends on #1564). The pinned Toolkit's missing keyboard change
  notifications are documented as an unsupported mapping scenario.

- Generated wrappers now support multiple controlled properties, including range endpoints
  sharing one native event, without losing callbacks or notifying unchanged endpoints.
  Controlled bindings also coexist with ordinary events, reassert parent values, and
  suppress synchronous, deferred, silent-setter and coercion echoes. The obsolete
  `REACTORGEN012` warning is retired (spec 058 §8.2, issue #1564).

- The Toolkit sample passes `SettingsCard` and `SettingsExpander` headers, descriptions,
  icons and the expander's header-row content as reconciled Element slots or as text. A string
  header stays native, so the Toolkit keeps its own accessible names.
  Explicit wrapper factory calls keep the sample on actual Toolkit controls
  rather than similarly named built-ins (issues #1504, #1566, spec 058 §8.4).

- The Toolkit ContentSizer sample explicitly targets the advertised sibling
  instead of resizing its containing stack. The target is connected on mount and
  cleared on unmount, including when navigating away and back (issue #1567).

- The Toolkit `SwitchPresenter` sample now populates native `SwitchCases` and
  drives `Value` declaratively, demonstrating matching, default and no-match
  transitions without replacing Toolkit's selected content with a Reactor
  switch expression (issue #1568).

- The Toolkit `TokenizingTextBox` sample filters suggestions as advertised, using
  case-insensitive substring matching while preserving native token creation and
  removal (issue #1569).

- **The Toolkit `RichSuggestBox` sample now filters and commits suggestions (issue #1570).**
  Typing a mention filters the sample names case-insensitively; choosing a suggestion
  inserts the full name instead of the query text. The page shows the last chosen name
  and selection count while leaving token management to the Toolkit control.

- The Toolkit `CameraPreview` sample now waits for startup before stopping playback
  and awaiting capture/frame-reader cleanup on unmount, including after native
  retries from a failed preview. Re-entry, including a replacement mounted before
  its predecessor unmounts, waits for the preceding cleanup,
  and lifecycle failures are reported rather than swallowed (issue #1571).

- The analyzers and source generators in the `Microsoft.UI.Reactor` package are
  now built against Roslyn 5.0, so they load in Visual Studio 2026 18.0+ and with
  the .NET 10.0.100+ SDK. Preview.14 through preview.18 were built against Roslyn 5.9 and
  failed with CS8032 on anything older than VS 18.9 / SDK 10.0.400, which also
  broke generator-dependent code. Visual Studio 2022 remains unsupported (#1558).

- **The `Microsoft.UI.Reactor` and `Microsoft.UI.Reactor.Advanced` packages now include
  `ThirdPartyNoticeText.txt` (issue #1535).** Both packages contain code ported from other
  open-source projects, but only shipped Reactor's own license.
  Each package now carries a notice file at its root that lists only the code it ports: Yoga and
  WinUIEx in `Microsoft.UI.Reactor`, and md4c, D3 and WinUI.Dock in
  `Microsoft.UI.Reactor.Advanced`. The package workflows fail if it is missing or out of date.
  The WinUIEx credit is new: window-placement persistence and the Win32 message monitor are
  adapted from it. Docs that claimed Reactor reads placements saved by WinUIEx were also
  corrected. It never did, because Reactor uses its own settings container and keys. Behavior
  and the stored format are unchanged (spec 022 §5, spec 036 §5.1 and §8, issue #184).

- **`REACTOR_A11Y_003` no longer flags fields that are already labeled (issue #1007).** It now
  accepts a header passed positionally (`TextBox(v, set, "placeholder", "Email")`) or set with
  `with { Header = ... }`, a field wrapped in `FormField(field, label: ...)` (the fix the rule's
  own guidance recommends), and a field passed to a helper declared in the project that applies
  `.AutomationName`, `.Header` or `.LabeledBy` to it, such as a `SettingsRow(label, control)`
  row helper.

- Interaction-state borders on Control, Border, Grid, StackPanel, and RelativePanel
  restore null normal brushes and the latest normal value, including border modifier
  changes during an active interaction (issue #1501).

- Removing `.Animate()` or narrowing its property flags releases the dropped
  implicit channels before handlers and modifiers run, preventing setters from
  retriggering outgoing animations. Retained layout Offset and transitions
  reapplied during the update are preserved (spec 014, Feature 3).

- Reconcile-highlight overlay lifecycle selftests wait for actual expiry completion
  and use controlled schedules to verify refresh lifetimes, removing fixed-delay
  assertion races on contended runners. Coverage includes stale callbacks after
  refresh and disposal (issue #995; [testing guide](TESTING.md#timer-lifetime-tests)).

- **Release docs go live without a manual re-run (issue #1268).** On 0.1.0-preview.16,
  .17 and .18 the release tag's `Publish docs` deployment reported success but was never
  served, so the new version's docs stayed missing until someone dispatched the workflow on
  `main`. GitHub Pages accepts a deployment made from a tag ref for a commit it is already
  serving and keeps serving the previous artifact (also reported upstream in
  actions/deploy-pages#383); a release tag always points at the merge commit the `main` push
  has just deployed. A tag run now publishes its version to `gh-pages` and hands the
  deployment to a `Publish docs` run it dispatches on `main`, whose `verify` job also probes
  the handed-off release directories.

- **Inline margin, padding and border edges no longer keep the previous render's value
  (issue #965).** With no physical value declared, `.MarginInlineStart`/`End`,
  `.PaddingInlineStart`/`End` and `.BorderInlineStart` took the edges they do not set from
  the control, which on an update still held the previous render's inline edge. Swapping
  `.PaddingInlineStart(8)` for `.PaddingInlineEnd(4)` gave `8,0,4,0` instead of `0,0,4,0`,
  and flipping `FlowDirection` under an unchanged `.PaddingInlineStart(8)` gave `8,0,8,0`
  instead of `0,0,8,0`. A flip back to left-to-right with a declared physical value could
  also skip the write and leave the right-to-left value on the control.

- **`Curve.Linear` animates at constant speed (spec 066 §16, issue #1640).** Its compositor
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
  [spec 064 §3.2](docs/specs/064-search-index-framework-concepts.md#32-every-clean-card-is-emitted)).

- The doc pipeline's `render-diagrams` and `new-diagram` commands now reject
  rooted topics and topics that resolve outside `docs/_pipeline/diagrams`.
  Rendering a topic with a trailing directory separator keeps its SVGs under
  that topic's image directory. `new-diagram` also rejects IDs that are rooted
  or would place the `.mmd` outside the topic directory. Both commands report
  path errors on stderr and return exit code `1`
  ([issue #1034](https://github.com/microsoft/microsoft-ui-reactor/issues/1034),
  [spec 041 §10.3](docs/specs/041-docs-comprehensive-uplift.md#103-image-and-diagram-pipeline-changes)).

### Security

- **GitHub Releases now carry the signed build (spec 022 amendment, issue #1865).** After the OneBranch
  official pipeline's approved nuget.org publish, `tools/Publish-GitHubRelease.ps1` creates a draft
  GitHub Release from that run's signed `Microsoft.UI.Reactor`, `Advanced` and `Devtools`
  packages, `reactor-skill-kit-<version>.zip`, whose `mur` binaries and installer script are
  signed, and `Reactor.VsExtension.vsix`, which is now built in OneBranch with Visual Studio 2026
  and has a signed VSIX package and extension assembly. The script verifies every signature
  before attaching anything. GitHub Actions no longer creates releases: it used a third-party
  action to attach its own unsigned builds. A tag build now also fails before publishing when its
  package version, the tag and `<ReactorPublicVersion>` disagree. `OneBranch.CI.Reactor.yml`
  can now build the real VSIX and run both VSIX test projects, and the three VSIX projects build inert
  under Azure DevOps only through the overridable `ReactorVsixInertMode` property (issue #599).
  A stable release's VSIX gets version `X.Y.Z.65535`, so Visual Studio updates it over that
  version's previews.

- **Release builds no longer show render-error details to end users (issue #1291).** Without a
  `RenderErrorHandler`, the built-in render-error fallback and the DataGrid's default
  load-error placeholder showed exception text (the fallback included the stack trace) in every
  build. They now show it only in a Debug build or under a debugger. See the Changed entry
  above and [threat model §7.8](docs/security/threat-model.md#78-built-in-render-error-fallback).

- **`PathIcon(...)` data is no longer interpolated into XAML.** It used to be spliced
  unescaped into a `<Geometry>` document passed to `XamlReader.Load`, so icon data could
  inject markup. It is now passed as a single value to WinUI's path-markup converter (see
  [threat model §7.5](docs/security/threat-model.md#75-path-markup), PR #1622).

## [0.1.0-preview.18] — 2026-11-12

### Added

- Element-valued content overloads for `HyperlinkButton`, `RepeatButton`,
  `ToggleButton` / `ThreeStateToggleButton`, `DropDownButton`, `SplitButton`,
  `ToggleSplitButton`, `CheckBox` / `ThreeStateCheckBox`, and `RadioButton`
  (issue #1482).
- `Imperative<TElement, TControl>.Unmount`, an optional teardown callback the engine
  runs when a tagged control using that children strategy unmounts, so a handler can
  unmount the children its `Reconcile` mounted (issue #1482).
- Reactor's render timing is recordable by a non-elevated **private** ETW session (the kind
  `winapp perf` attaches with), which never enables the `Microsoft-UI-Reactor` EventSource.
  A new raw TraceLogging provider, `Microsoft-UI-Reactor-Perf`
  (`0902a96c-4e92-5b91-4d2b-5a8058055c78`), writes a `RenderPass` span per host render pass,
  an inclusive `ComponentRender` span per component render (mount, update, the host root, and
  rows a virtualized list realizes during layout), `Reconcile`, `Effects` and `ChildReconcile`
  spans (with inserted/removed/moved/replaced counts), `StateChange` naming the component whose
  setter ran, and `KeyedListDiagnostic`. `RenderPass` Start names the component whose
  re-render request scheduled the pass (`requesterId`, `requesterName`, `requestCount`), with
  no need for the verbose `State` keyword. `ComponentRender` Start carries the C# call site that
  created the component from the source map (`callSiteFile` (the file name only),
  `callSiteLine`, `callSiteColumn`). `Reconcile` Stop counts the panel child edits made during
  the entry at the default level (`inserted`, `removed`, `moved`, `replaced`). Function and memo
  components are named by their render function, as DevTools names them
  (`RenderEachTime in MainPage.Render`). With no session listening each emit site is one
  enabled check. The provider ships at schema revision 2; schema:
  `docs/reference/perf-trace-events.md` (issues #1484, #1489; call-site fields follow the
  spec 044 §6.2.1 payload PII policy).

- `TitleBarElement.LeftHeader` and `.LeftHeader(Element)` support declarative content
  before the title bar's title, using the same child lifecycle as `RightHeader`
  (issue #1478).

- Opt-in message-wide Markdown text selection in Reactor Advanced:
  `MarkdownOptions.TextSelection`, `MarkdownTextSelection.Scope`, semantic `Surface`
  and composable `Visibility` gates coordinate separately rendered Markdown leaves,
  lists, code and tables. Includes grapheme-aware caret movement, modern ScrollView /
  ItemsView scrolling, UIA TextPattern ranges and feedback-only `OnCopyResult` after
  Reactor's single clipboard write (openclaw/openclaw-windows-node#1844).

- `PersonPictureElement.ProfilePicture(string? uri)` fluent modifier, matching the existing
  `DisplayName` / `Initials` sugar. ReactorGallery's PersonPicture page uses it to show an
  avatar loaded over HTTPS (issue #1460).

- `ControlDescriptor.HandCodedControlled` takes `armOnMount`. With `valueDiffEcho`, it arms
  the Mount write's echo as well as Update's, for a control whose change event arrives
  after the trampoline is wired, as `RichEditBox`'s `Document.SetText` does
  (spec 047 §8.3).

### Changed

- **`AsyncValue<T>` and `LoadState` are now C# 15 `closed` records (breaking for
  subclasses).** They were abstract records whose `private protected` constructor was meant
  to keep the case set closed, but a subclass in another assembly could still chain to the
  compiler-generated `protected` copy constructor (`: base(other)`); such subclasses now fail
  with CS9382. The built-in cases and pattern matching are unchanged. Consumers compiling
  with C# 15 can `switch` over the cases exhaustively without a `_` arm, and a missing case
  is warning CS8509. Reactor still targets `net10.0` and stays consumable from the .NET 10
  SDK; building Reactor from source now requires the .NET 11 SDK (spec 020 §5).
- Public `SingleContent` strategies leave native setter-supplied content intact
  when no Element child is declared (on mount or on both sides of an update).
  Declare `Empty()` to clear the slot explicitly; this also applies to
  third-party control handlers (issue #1482).
- `Button` and the button family share content reconciliation that preserves
  descendant state. For `Button`, replaced declared content is now cleaned up when
  it gives way to text or native setter-supplied content. A declared `ContentElement`
  now also supplies `Button`'s caption-derived accessible name instead of `Label`;
  icon-only content should supply `.AutomationName(...)` (issue #1482).
- `CheckBox(value, callback, null)` and `ThreeStateCheckBox(value, callback, null)`
  are now ambiguous between string and Element content overloads. Use `label: null`
  or cast to `(string?)null` to select the existing text overload (issue #1482).
- **`ExpanderElement.HeaderTemplate` and `.HeaderTemplate(Element)` are renamed to
  `HeaderContent` and `.HeaderContent(Element)` (breaking).** This Element-valued
  child is mounted into WinUI's `Expander.Header`, not its `HeaderTemplate`
  DataTemplate property. Rename fluent calls, object/`with` initializers, and
  property reads, then recompile consumers; string-header fallback and child
  lifecycle behavior are unchanged (issue #1480). See the [migration notes](docs/guide/layout.md#migration-expanderheadertemplate-renamed-to-headercontent).

- `.Set` writes to `BorderThickness` or `BorderBrush` on `Grid` and `StackPanel`
  now report `REACTOR_POOL_001` (Warning). Builds using `TreatWarningsAsErrors`
  may need to use the corresponding fluent modifiers instead. The same writes on
  `RelativePanel` now report `REACTOR_MOD_002` (Info), since it is not pooled
  (issue #1039).

- The generated API index now includes Reactor Advanced factories, modifiers, hooks,
  enums and public types alongside the core Reactor surface, keeping `mur --api` and
  both shipped agent-reference copies complete (PR #1475).

- The internal Yoga layout engine behind `FlexPanel` is synced to upstream
  facebook/yoga@41118bd (pinned in `cgmanifest.json`), with a few documented local
  divergences. `FlexPanel` layouts are unchanged apart from the fixes listed under Fixed.
- **The guide, README, agent kit and `bootstrap.ps1` now describe Windows App SDK template pack
  `0.0.8-alpha`** (microsoft/WindowsAppSDK#6845; spec 022). That pack adds `reactor-singlefile`, a
  one-file app with no `.csproj`, and a `--packaging Packaged|Unpackaged` option on the four project
  templates, so the unpackaged shape no longer needs a hand edit after scaffolding. Its scaffolds no
  longer reference the `Microsoft.WindowsAppSDK` metapackage and the `--wasdk-version` option is
  gone: the Windows App SDK arrives through `Microsoft.UI.Reactor` at the version Reactor depends on.
  Add the metapackage yourself for a self-contained app or a newer WinUI. An older installed pack
  rejects `--packaging` and lacks `reactor-singlefile`; update it with
  `winapp new --list --template-version latest`.

### Deprecated

### Removed

### Fixed

- In diagnostics mode (`REACTOR_DIAGNOSTICS=1`), mounting a different root over content
  that keeps a closed `CommandBarFlyout` no longer leaves that flyout's commands holding
  a collected `ReactorSource` value. CsWinRT boxes a string written to a
  DependencyProperty as a managed CCW, and XAML stops keeping it alive on those commands
  after the swap. The next garbage collection freed the renamed value, and any later read
  of the property threw `NullReferenceException`, including Reactor's own walk on the next
  root swap. The renamed values are now held for the process, like the values written
  when the commands mounted (spec 010).

- Removing a subtree through the pooled teardown path now unregisters the
  `ErrorBoundary` nodes inside it, as the non-pooled path already did, so a
  recycled wrapper control no longer keeps a stale boundary record (issue #1482).

- `ContentDialog` resolves the application implicit style, falling back to
  `DefaultContentDialogStyle`, before its first template realization. This restores
  the native entrance animation for programmatically created dialogs while
  preserving app-level implicit styles. Caller `.Set(...)` styles keep priority
  (issue #1487;
  [WinUI #8476](https://github.com/microsoft/microsoft-ui-xaml/issues/8476)).

- Flyout, MenuFlyout and CommandBarFlyout targets retain their own event callbacks
  after mount, update and pool reuse. Decorator identity is stored separately so
  flyout callbacks and teardown still use the current decorator. Exit transitions
  and connected-animation keys use the first configured value from the outermost
  decorator inward. Animated modifiers select the current render's `.Animate()`
  curve when a flyout target or decorator updates, with ambient curves taking
  precedence. Unmount also releases refs and animation state on intermediate
  decorators. Nested decorators attach only
  the outermost native flyout, including through transparent Memo or RegisterType
  targets. They clean up displaced content and keep inner updates
  from changing the outer flyout or duplicating its callbacks. For these
  decorators, the provisional `Reconciler.GetElementTag` now returns the target's
  tag instead of the decorator element (spec 047 §14 Phase 1; #942).

- A controlled `RichEditBox` or `AutoSuggestBox` no longer drops the user's first edit after
  a state write (#1455). Both now suppress their asynchronous echo with the value-diff arm
  instead of the suppress counter, which kept a token after every write. A `RichEditBox`
  whose state value contains line breaks no longer calls `SetText` on every render, and
  `onTextChanged` keeps a trailing break the user types (spec 047 §8.3).

- `BorderBrush`, `BorderThickness`, and `BorderInlineStart` now apply to `Grid`,
  `StackPanel`, and `RelativePanel`, including themed border brushes. Pooled grids
  and stack panels release their border values before reuse. The Regedit example
  uses the supported fluent modifiers (issue #1039).

- Pooled controls release `HorizontalContentAlignment` and `VerticalContentAlignment`
  on return, preventing content alignment from leaking into the next element that
  reuses the control ([issue #1013](https://github.com/microsoft/microsoft-ui-reactor/issues/1013)).

- `UseInfiniteResource` and `UseDataSource` hooks that share a `CacheKeyPrefix` isolate
  cached pages by the hook's initial page size. Hooks with different sizes no longer reuse
  incompatible pages, while hooks with matching sizes and query dependencies can still
  share them (spec 020 §14 D6; #1452, case 3).
- `UseDataSource` retains its initial normalized page size across rerenders and
  query restarts, keeping requests and cursor offsets aligned with resource row
  positions. A later render that asks for a different size logs one
  `UseDataSource.PageSize` diagnostic warning per hook instead. To use a different size,
  remount the calling component by changing its key from the parent (part of #1452, case 2).
- `DataGrid` under `ReactorFeatureFlags.UseHookBasedPaging` now keeps its mount-time page
  size, matching the legacy paging path. Changing `RowHeight` or `EstimatedRowHeight` at
  runtime no longer restarts pagination or discards loaded rows when a sort or filter is
  active (part of #1452).

- `PersonPicture`'s `ProfilePicture` no longer throws during reconciliation for empty,
  relative, or malformed URIs; it shows no picture instead. Removing `ProfilePicture` on
  a later render now clears the previous image rather than leaving it on screen (issue #1460).
- **`FlexPanel` no longer gives shrinking children astronomically large sizes.** When every
  shrinkable item in a line froze at its minimum size, the remaining shrink total could be a
  float residual instead of exactly 0, and dividing by it produced sizes around 10⁹–10¹¹ px
  (or, once clamped, children squeezed to their minimum and text wrapped into very tall
  panels). Ported from upstream Yoga (facebook/yoga#1665, facebook/yoga#2038).
- **`FlexPanel` sizes now land exactly on the device-pixel grid.** Rounded widths and heights
  are computed in double precision, so far from the origin a child no longer comes out one
  float step short (e.g. 43.9998 instead of 44) of its measured size, and a measured child
  whose size is a whole number of device pixels keeps exactly that size instead of gaining
  or losing a pixel (which could wrap or truncate its text). Ported from upstream Yoga
  (facebook/yoga#2037, facebook/yoga#2040).
- **Wrapping `FlexPanel` rows no longer break a line on float rounding noise** when arranged
  at exactly their content-sized width (facebook/yoga#2022).
- **`Collapsed` children of a `FlexPanel` with `Wrap = WrapReverse` are no longer arranged
  with a NaN rect.** The wrap-reverse pass mirrored hidden children too, using their
  undefined measured size; they now keep the zero layout Yoga gives `display: none` nodes.
  This bug is also present in upstream Yoga.

### Security

## [0.1.0-preview.17] — 2026-11-04

### Added

- `JumpList.GetRemovedArgumentsAsync()` reads user removals without updating the list.
  `UpdateAsync` and `ClearAsync` now return the removals observed in their own transaction,
  allowing apps to retain the feedback before Windows clears it. Await-only callers
  remain source-compatible; existing binaries must be rebuilt for the changed return types
  (spec 036 §11.3).

- Optional `ItemsHost.SetCollection` and property-owned teardown via the three-callback `ImperativeBridged` overload ([control reconciler guide](docs/guide/control-reconciler-protocol.md)).

- **ReactorGallery catches up with recent framework features.** A new **System →
  File pickers** page demonstrates `PickFileAsync`, `PickMultipleFilesAsync`
  (with labelled `FileTypeChoices`), `PickFolderAsync` / `PickMultipleFoldersAsync`
  and `PickSaveFileAsync`; a **Patterns → ErrorBoundary** page covers catch-and-retry,
  static fallbacks, and the built-in fallback a `RenderErrorHandler` replaces; the
  Grid page adds `GridSize.MinSize` / `MaxSize`; and the TitleBar page shows icon
  inheritance and `.NoIcon()`. The gallery now declares its window icon once via
  `ReactorApp.Run(icon:)` and its shell title bar inherits it.

- **Component inspection for devtools: `ReactorDiagnostics.DescribeComponent`,
  `TrySetState`, `Rerender`, `GetAppliedProperties`, `GetReferenceEdges`.** An
  inspector can go from a realized control to the component behind it: its name,
  kind, props, hooks and consumed contexts as a text `ComponentSnapshot`; set a
  `UseState` / `UseReducer` / `UsePersisted` value from text (parsed to the hook's
  type, refused with a reason otherwise) and re-render it; list the WinUI
  properties a control's modifiers set (including the caption-derived default
  `AutomationProperties.Name`); and list the references it declares, including
  pending ones whose target has not mounted. Component snapshots and property
  lists are text — no live component, element or hook object; a resolved
  reference edge carries its mounted target control. Reads
  are on demand and UI-thread-affine. The render path gains only reference
  stores: per component, `UseContext` records the context it read and
  reference-list wiring keeps the authored list; per host render, the host
  records which root produced the displayed control (and, when it renders into its
  `ContentTarget`, that it owns it). With source mapping on, an open
  `ContentDialog` is tagged with its element so its chrome resolves to the
  `ContentDialog(...)` call site (spec 010, spec 057 §3.1).

- **`REACTOR_DYM_006`: color strings that render gray** (issue #1375, spec 061 §7.3). A new
  default-on **Warning** flags compile-time-constant color strings that `BrushHelper` can't
  parse and therefore silently fall back to gray: `.Background("orange")`, `.Foreground("#888")`,
  or a font name passed to `ResourceBuilder.Set(key, string)` under a `*FontFamily` key. It covers
  `BrushHelper.Parse`, `ResourceBuilder.Set(string, string)` and the `string` overloads of
  `Background` / `Foreground` / `BorderBrush` / `WithBorder`, suggests the exact hex (or
  `new FontFamily(...)` for a `*FontFamily` key), and ships a code fix; `mur check`'s new
  `ColorStringLiteralRule` repeats the rewrite as a `→ try:` hint. Unlike `REACTOR_DYM_001`–`005`
  it fires on code that compiles, so a project with `TreatWarningsAsErrors` can stop building on
  an existing gray color. Fix the value, or adjust the severity with
  `dotnet_diagnostic.REACTOR_DYM_006.severity` in `.editorconfig`.

- **Typed `ResourceBuilder` overloads for non-brush styling values** (issue #1369, spec 015
  Proposal 2). `.Resources(r => r.Set(key, value))` previously accepted only color strings,
  `Brush`, `ThemeRef`, `double` and `CornerRadius`, so lightweight-styling keys of any other
  type — 362 `Thickness` keys alone in WinUI's `generic.xaml` — needed a
  `.Set(control => control.Resources[...] = ...)` callback on the native control instead.
  `Set` now also takes `Thickness`, `FontWeight`, `FontFamily`, `bool` and `GridLength`, and
  the new `SetColor(key, Color)` writes a literal `Color` resource. It is deliberately not a
  `Set` overload: `Set("ButtonBackground", Colors.Red)` stays a compile error, because a raw
  `Color` stored under a brush-typed key silently changes nothing. Existing calls bind
  as before: integer arguments still select `double`, and strings still create brushes.

- **Inspector diagnostics: call-site column and a per-component render event**
  (issue #1326, spec 010 §1.1):
  - `SourceLocation.ColumnNumber` (1-based, `0` = unknown), a third positional
    member: `new SourceLocation(path, line)` now needs a column. The source-map generator
    stamps the column of the invoked method's name, so several calls on one line
    resolve to distinct positions. `ToString()` stays `file:line`.
  - `ComponentRendered` on the `Microsoft-UI-Reactor` provider (EventId 40,
    Verbose, keywords `Render | RenderDetail`; `RenderDetail` = `0x4000` is new):
    one event per component render, including mount, the host root and a render
    that threw. The payload carries the component name, a stable `componentId`,
    the `reason` (`mount` / `state` / `props` / `context` / `parent` /
    `hotReload` / `forced`) and the elapsed time.
  - `ReactorTrace.GetComponentControl(long)` and
    `ReactorTrace.TryGetComponentId(UIElement, out long)` map a `componentId` to
    the component's on-screen control and back, so an inspector can flash what
    re-rendered. A host root's id only maps forward, to the root content: that
    control is often also a child component's wrapper, whose id it reports.

- **Inspector diagnostics for hosts, roots and component boundaries** (spec 010).
  `ReactorDiagnostics.GetHosts()` (`Microsoft.UI.Reactor.Core.Diagnostics`) returns
  a snapshot of every live `ReactorHost` and `ReactorHostControl` — window,
  host element, root control, root component or render-function name, and
  `MountSite`, the `ReactorApp.Run` / `OpenWindow` / `Mount` call that mounted the
  root (recorded by the source-map generator when source mapping is on). While
  `ReactorSourceMap.Enabled` is true, every component's wrapper is also tagged, so
  `Reconciler.GetElementTag` finds each component boundary. Provisional API for
  external inspectors such as `winapp devtools`.

- **Inspect Reactor apps with no managed agent, Native AOT included: `ReactorSource`
  on every control** (issue #1341, spec 010):
  - `ReactorDiagnostics.SourceProperty` (`"ReactorSource"` in XamlDiagnostics) is an
    attached string published on every realized control in diagnostics mode. It is
    readable out of process with no managed code: call site, owner component,
    element kind, key, mounted component, host root, declared name and hook names,
    in a versioned `|`-separated grammar (`v=1`). Paths are relative to the
    project (XAML parity); never absolute.
  - `SourceLocation.DeclaredName`: the identifier an element was assigned to, like
    `x:Name`. The source-map generator also records each component render's hook
    variables (`hooks=0:count@36;…`).
  - Gating: new MSBuild property `ReactorDiagnostics` (Debug default, `true` for a
    Release / Native AOT devtools build; turns on the trimmable
    `Reactor.DevtoolsSupport` switch and implies `ReactorSourceMap`) plus
    `REACTOR_DIAGNOSTICS=1` at launch. Without the switch, trimmed and AOT builds
    contain none of it; with it but without the variable, nothing is published.
  - Source-mapped builds share one call-site bucket per call site instead of
    one per element. Under Native AOT diagnostics mode, elements whose only extra
    is their call site are not tagged (no managed agent can read the tag);
    `ReactorSourceMap.GetSource` resolves them from the published value.
  - **Changed:** Debug builds now turn `Reactor.DevtoolsSupport` on by default
    (through `ReactorDiagnostics`); opt out with `-p:ReactorDiagnostics=false`.

- **`ReactorHostControl` can be declared in XAML.** It gains a public parameterless
  constructor (the XAML compiler rejected the old optional-parameter one with
  `WMC0100`) and a `ComponentType` property, so a hybrid page can write
  `<reactor:ReactorHostControl ComponentType="local:StatsCard" />`. The root is
  created through the app's generated XAML type information, so it stays trim- and
  AOT-safe. A `ComponentType` that is only assigned from code has no such entry; the
  host shows an error naming the fix (`ComponentFactory` / `Mount`) instead of mounting,
  and a throwing or null-returning `ComponentFactory` is reported the same way rather
  than escaping the `Loaded` handler and terminating the app. `samples/ReactorHostControlDemo`
  now declares its counter host in markup, and `samples/InteropFirst` declares its host
  with `x:Name` (issue #1324).

- **`ReactorHostControl.IsIdle` / `WaitForIdleAsync(int maxYields = 50)`**, matching
  `ReactorHost`. Await it after a `setState` or `Mount` to read a XAML island's realized
  tree back once its render loop settles, instead of waiting on wall-clock time. Both
  hosts now share one idle-wait loop (issue #1327).

- **`Theme.NotifyResourcesChanged()`** for runtime resource edits (a brand dictionary
  swap, a replaced brush in an app-level dictionary, an inspector's live
  resource edit). Reactor caches each resolved `(key, theme)` brush, and until now cleared
  that cache only on a theme or palette change, so such an edit was invisible to `ThemeRef`
  modifiers, overrides and `ThemeRef.Resolve`. The call clears the cache and re-renders
  every live host past memoization and the skip of unchanged elements. Callable from
  any thread (issue #1327). A brush resolved eagerly and kept (`ThemeRef.Resolve` inside a
  memo factory, or stored in state) is a fixed value and is not refreshed; bind it with
  `Theme.Ref` instead.

- **Getting Started documents the single-file path.** A Reactor app does not need
  a `.csproj`: .NET 10 runs a lone `.cs` file whose `#:package` / `#:property`
  header supplies what a project file otherwise would. The header also references
  `Microsoft.Windows.SDK.BuildTools.WinApp`, so `dotnet run counter.cs` launches
  the app packaged, just like `winapp run counter.cs`; `WindowsPackageType=None`
  runs it unpackaged (winappCli#794 / #874, shipped in winapp 0.7.0). The
  agent-kit skills use the same header.

- **Validation now works on any control, not only inside `FormField`** — the
  Forms guide's "Validation Context" example needed new surface to work as
  written (issue #1262):
  - `ValidationContext.Changed`, raised when the context's observable state
    changes (a message appearing or disappearing, a field becoming touched, a
    reset). `UseValidationContext()` subscribes to it, so mutating the context
    from an event handler repaints the form.
  - `ValidationReconciler.EvaluateRulesAsync(…)`, the asynchronous counterpart to
    `EvaluateRules` for rules built with `ValidationRuleAsync`. Rules run in
    order, so the resulting message order matches the order given.
  - `EvaluateRules(ctx, setId, …)` and `EvaluateRulesAsync(ctx, setId, …)`, named
    rule sets: the call owns that set, so a rule that disappears from it has its
    message withdrawn. The identity is explicit because ownership is destructive
    — two unrelated callers sharing one context must not silently retract each
    other's rules.
  - `FormField` marks its field touched when the editor loses focus, so the
    default `ShowWhen.WhenTouched` reveals errors on blur as the guide describes.
    Nothing in the framework called `MarkTouched` before, leaving that default
    unreachable unless the app marked fields by hand (forms-validation tasks §1E.1,
    `docs/specs/tasks/forms-validation-implementation.md`).
  - `ValidationContext.SubmitAttempted`, recorded by `MarkAllTouched()` and
    cleared by `ResetAll()`. This is what `ShowWhen.AfterFirstSubmit` waits for;
    the framework had no notion of a submit before, so that policy could never
    display anything.

- **Apps can replace the built-in render-error fallback (issue #1291).** Outside an
  `ErrorBoundary`, a render failure showed a fallback with the full exception text
  (type, message, stack trace), which a shipped app could not hide. A
  `RenderErrorHandler` now replaces it, set app-wide
  (`ReactorApp.DefaultRenderErrorHandler`), per window (`WindowSpec.RenderErrorHandler`)
  or per host (`ReactorHost` / `ReactorHostControl.RenderErrorHandler`). It sees the
  root render, child renders, the reconcile pass, effects and dispose-time cleanups,
  through a `RenderError` that carries the exception and its `Source`. Return an element
  to show it, `null` to keep the built-in fallback, or call `Propagate()` to route the
  exception to `ReactorApplication.OnUnhandledException`. A handler that throws (or whose
  fallback throws) fails closed to a neutral message without exception details. With no
  handler, behavior is unchanged.

- **Framework mechanics are searchable in the ReactorGallery index (spec 064,
  issue #1275).** `find-ui --source reactor` answered "what is control X" but not
  "how does mechanism Y work": `UseState hook` and `key down event handler`
  returned nothing, and `state management` returned CheckBox. Nine
  **Fundamentals** gallery pages — hooks, element refs, keyboard and pointer
  input — are now indexed alongside the controls, and the index emits the
  contract's `curatedKeywords`, `docs` and `details` fields. `details` is lifted
  verbatim from the shipped agent-kit skills, so the two cannot drift.

- `Publish docs` now verifies the live site after deploying. The `publish` job stamps the
  Pages artifact with the run that built it, and a new `verify` job polls
  <https://microsoft.github.io/microsoft-ui-reactor/> until it is serving *that* run —
  failing the workflow otherwise. Every probe carries a unique query key so a pass cannot
  come from cached content, and an already-published version fetched with the same request
  shape acts as a positive control, so a broken probe is reported as unverified rather than
  blamed on the deployment. (issue #1268)

- **`mur templates status`** reports whether `dotnet new reactor` actually resolves, rather than
  merely whether the template pack id is registered — an installed-but-too-old pack (`0.0.6-alpha`
  shipped before the Reactor templates existed) is a PASS on the package check and a failure on the
  next scaffold. Exit codes are load-bearing: `0` available, `1` probe failed, `2` pack installed
  but too old, `3` pack not installed. It backs `mur doctor` and `bootstrap.ps1`'s verification
  step, which give different remediation for each.

- **Declarative caption-button theme (issue #1297).** `WindowSpec.TitleBarTheme` and
  `TitleBar(...).PreferredTheme(WindowTitleBarTheme)` set the theme of the window's
  system caption buttons (`AppWindow.TitleBar.PreferredTheme`). WinUI does not carry
  an element's `RequestedTheme` through to the caption, so an app that themes its
  content opposite to the system declares the matching caption theme. Opt-in: with
  nothing declared Reactor never writes the property, so an imperatively set value is
  left alone; removing a declaration restores the value the caption had before
  Reactor first applied one. The spec
  wins over the element, and — unlike the caption height — no content extension is
  required. ReactorGallery uses it so its caption buttons follow the gallery theme.

- **`REACTOR_LIFECYCLE_003` — a custom control updates the child it hosts with
  `Reconciler.UpdateChild` (#1307).** `UpdateChild` is only correct after a check
  that the new element can update the old control (same element type and key).
  That check is internal, so code outside the framework can't make it, and
  `UpdateChild` also leaves a control it replaced mounted for the caller to
  unmount. A `RegisterType` registration or `IElementHandler` that hosts a child
  this way throws `InvalidCastException` when the child changes element type, and
  a replaced child's effect cleanups and unmount callbacks never run and its refs
  are never cleared. The analyzer points at `Reconciler.Reconcile`, which takes the
  same arguments, does both, and returns the control the slot should hold
  (`UpdateContext.ReconcileChild` in a handler). Where the existing control was
  read from its slot just before the call, the code fix rewrites
  `var x = r.UpdateChild(…); if (x is not null) slot = x;` into
  `var x = r.Reconcile(…); if (!ReferenceEquals(x, existing)) slot = x;`, which
  also empties the slot when the child becomes `Empty()`, and drops a manual
  `UnmountChild(existing)` made through the same reconciler. It is offered only
  where that keeps the code's meaning: for instance, not when the body does more
  than install the result. The rule is silent in the assembly that declares
  `Reconciler`, whose slot owners make the check first. The repository's two call
  sites, the data grid's internal `ResizeGrip` and the regedit sample, now use
  `Reconcile` (neither reached the bad path), and the Extending Reactor Controls
  guide shows a `RegisterType` host reconciling its child.

- **Connected animations between navigation pages (issue #1414).**
  `NavigationTransition.Connected(key)` was a stub that played the Entrance page
  transition; it now animates the element marked `.ConnectedAnimation(key)` on the
  outgoing page into the matching element on the incoming page. The new
  `NavigateOptions.ConnectedAnimationKey` pairs that shared element with any page
  transition, such as DrillIn or Fade. `NavigationHost` waits briefly for the
  destination's layout (including cold `ScrollView` content and elements an effect
  creates), keeps both pages until both animations finish, and animates back on
  `GoBack()` / `GoForward()`. Cached pages and the active pages of nested hosts take
  part. A missing, duplicate or unmeasurable target falls back to the selected page
  transition, and with Windows animations off the navigation completes immediately.
  Each `NavigationHost` now owns its pages' lifecycle callbacks and guards, so a page
  that hosts an inner navigation stack no longer runs that stack's callbacks and guards
  as its own, and a page whose navigation is interrupted still receives
  `onNavigatedFrom`. See the [navigation guide](docs/guide/navigation.md).

### Changed

- Consolidate hook and memo dependency comparisons in `RenderContext.DepsEqual`,
  preserving existing equality semantics and typed fast paths
  (spec 020 §6.4; follow-up to #1431).

- **Markdown `LinkBuilder` now receives a `MarkdownLink`** (#1436). Breaking: the
  callback's type changes from `Func<Element[], Uri, Element>` to
  `Func<MarkdownLink, Element>`, so existing `(label, uri) => ...` callbacks no longer
  compile; rewrite them as `link => ...`. `MarkdownLink` carries the label as plain `Text`
  (image alt text in place of images, entities decoded, line breaks as spaces), the
  formatted `Label` (`RichTextBlockElement`, `null` when empty) and the validated `Uri`,
  so setting an accessible name or tooltip no longer means walking the label's inlines.
  In 0.1.0-preview.16 the callback was declared but never called — see Fixed.

- **Picker helpers moved to `Microsoft.Windows.Storage.Pickers`, renamed as non-hooks, and
  completed** (issues #1371, #1374, spec 054 §8.3). Breaking: `UseFilePickerAsync` /
  `UseFolderPickerAsync` are now `PickFileAsync` / `PickFolderAsync` on `RenderContext` and
  `Component`, and return path-based `PickFileResult` / `PickFolderResult` instead of
  `StorageFile` / `StorageFolder`. New beside them: `PickMultipleFilesAsync`,
  `PickMultipleFoldersAsync`, and `PickSaveFileAsync` with `SaveFilePickerOptions`, whose
  `FileTypeChoices` is an ordered `IReadOnlyList<FileTypeChoice>` (order sets the default
  entry). Call them directly from event handlers; the hook-rules analyzer no longer flags
  them. Option enums such as `PickerLocationId` now come from
  `Microsoft.Windows.Storage.Pickers`; `ViewMode`, `SettingsIdentifier`, `Title`,
  `SuggestedFolder`, `SuggestedStartFolder`, open-picker `FileTypeChoices` and
  `InitialFileTypeIndex` are new init-only options. The dialog is owned by the window whose
  host rendered the component (previously
  whichever window was most recently active, which with several windows picked the wrong one
  and threw after any window closed), and the pickers now work in elevated apps. They also
  work in content hosted by `ReactorHostControl` (owned by the window the control is loaded
  in; issue #1395) and by a `ReactorHost` constructed over a raw `Window`.
- **The doc pipeline moved out of `mur`, and doc screenshots are captured with winapp's
  Windows Graphics Capture.** `mur docs` is now `dotnet run --project tools/Reactor.DocPipeline --`
  (`compile`, `check-tier`, `render-diagrams`, `new-diagram`; same options). It is a contributor
  tool for this repository, so it no longer ships in the `mur` dotnet tool; `mur docs` prints the
  new command and exits 1. Out of the tool it can target Windows, which `PackAsTool` forbids
  (NETSDK1146), and capture screenshots in-process with the winapp UI Automation library
  (`Microsoft.Windows.SDK.BuildTools.WinApp.UIAutomation`). The pipeline still launches each doc
  app through the in-app preview host and switches components with it, but the pixels now come
  from Windows Graphics Capture instead of the preview host's `PrintWindow` + JPEG frame stream.
  Images keep the same framing (client area only, physical pixels, the 150% convention), are
  lossless, and content-crop is typically 1–4 px tighter. Capture no longer waits on the frame
  stream's warm-up, so a topic is about 8–10 s faster, and it never activates a window: without
  Graphics Capture a screenshot fails rather than falling back to `PrintWindow`. `mur` also drops
  its YamlDotNet and System.Drawing.Common dependencies (#1320; spec 013 §4).
- **`ReactorHostControl.Stats` returns `RenderStats` by value** instead of
  `ref readonly`. The XAML compiler emits type metadata for every public property of
  a control used in markup, and the by-ref property generated
  `typeof(RenderStats&)`, which does not compile. Reads such as `host.Stats.Fps`
  are unchanged; only `ref` bindings to it and already-compiled binaries are
  affected. `ReactorHost.Stats` is unchanged (issue #1324).

- **`.Validate(fieldName, value, validators…)` now runs its validators during the
  render that calls it**, instead of only when a `FormField` mounts the element —
  the only consumer that ever ran them. Results are therefore readable by the
  same `Render()` that produced them, which is what the documented
  `When(ctx.HasError(…), …)` pattern requires. `UseValidationContext()` also
  publishes a component-local context to the rendered subtree automatically, so
  `FormField`, the visualizers and nested components no longer need an explicit
  `.Provide(ValidationContexts.Current, ctx)`; an explicit provide still takes
  precedence. The validator-only `.Validate(fieldName, validators…)` overload is
  unchanged and still attach-only. (forms-validation tasks §1A.5,
  `docs/specs/tasks/forms-validation-implementation.md`; issue #1262)

- **The search index emits every clean `SampleCard` on a page, not just the first
  (spec 064 §3.2, issue #1275).** Regenerate after changing *any* card on a
  gallery page, not only the opening one.

- The `Publish docs` concurrency group now sets `queue: max`. The Actions default keeps at
  most one *pending* run per group and cancels the previous one when a new run queues, so a
  docs push landing while a release tag's run waited behind `main` would evict the tag run
  before it started — leaving the release unpublished. Runs now wait in FIFO order.
  (issue #1268)

- **`bootstrap.ps1` and `mur upgrade` set up the Windows App SDK template pack through
  `winapp`** (PR #1277). With Reactor's own `reactorapp` template removed (see Removed),
  bootstrap no longer `dotnet new install`s a Reactor templates nupkg; it runs
  `winapp new --list`, which installs `Microsoft.WindowsAppSDK.WinUI.CSharp.Templates` (the
  pack behind `dotnet new reactor`) on demand, and `mur upgrade` reports on that pack instead
  of installing templates. `winapp` rather than `dotnet new install`, because the pack is
  prerelease-only and `dotnet new install` has no `--prerelease` switch, so it resolves
  stable versions and fails outright. The new `-WinAppSdkTemplatesVersion` bootstrap
  parameter pins the pack and maps to `winapp new --template-version`; `mur templates status`
  (see Added) backs `mur doctor` and bootstrap's verification.

### Deprecated

- **`Microsoft.UI.Reactor.ProjectTemplates` is deprecated on NuGet.org.** Published versions
  remain restorable but are marked deprecated with a pointer to `dotnet new reactor`. Scaffold the
  replacement with `winapp new -t reactor -n MyApp`, which installs the Windows App SDK template
  pack on demand. To install the pack without scaffolding, pin it explicitly —
  `dotnet new install Microsoft.WindowsAppSDK.WinUI.CSharp.Templates::<version>` — since it is
  prerelease-only and a bare `dotnet new install` resolves stable versions.

- **`bootstrap.ps1 -NpmRegistry` is deprecated and ignored.** `GitHub.Copilot.SDK` 1.0.14 no
  longer downloads its native CLI from npm, so the parameter has nothing to redirect; bootstrap
  now prints a warning and continues. To redirect the CLI download, set the SDK's
  `CopilotCliReleaseBaseUrl` MSBuild property or the `COPILOT_CLI_DOWNLOAD_BASE_URL` environment
  variable, or point `CopilotCliBinaryPath` at a pre-downloaded binary (issue #1292).

### Removed

- **Removed automatic npm-mirror detection for the Copilot CLI download**
  (`tools/CopilotNpmRegistry.props` and bootstrap's `~/.npmrc` / `NPM_CONFIG_REGISTRY` probe).
  `GitHub.Copilot.SDK` 1.0.14 dropped the `CopilotNpmRegistryUrl` property it set and now fetches
  a SHA-256-verified CLI bundle from the github/copilot-cli GitHub releases, so a configured npm
  mirror no longer affects `dotnet build`. Builds on networks that block GitHub release downloads
  should use `CopilotCliReleaseBaseUrl`, `COPILOT_CLI_DOWNLOAD_BASE_URL`, or
  `CopilotCliBinaryPath` instead (issue #1292).

- **Removed the in-repo `Microsoft.UI.Reactor.ProjectTemplates` package and its
  `dotnet new reactorapp` template** (`tools/Templates/`). Reactor's project templates now ship in
  the official Windows App SDK `dotnet new` pack
  ([`Microsoft.WindowsAppSDK.WinUI.CSharp.Templates`](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI.CSharp.Templates)
  `0.0.7-alpha` and later), which provides `reactor`, `reactor-mvu`, `reactor-navview`, and
  `reactor-tabview` (microsoft/WindowsAppSDK#6620, microsoft/WindowsAppSDK#6786).

  **Behaviour change:** scaffolded apps are now **packaged** (single-project MSIX) rather than
  unpackaged, so `dotnet run` launches with full package identity and requires Developer Mode.
  No template produces the unpackaged shape any more — scaffold with `dotnet new reactor` and set
  `<WindowsPackageType>None</WindowsPackageType>` yourself (see the packaging guide).

  `mur pack-local` no longer produces a templates nupkg and its `--framework-version` flag is
  gone; the release workflow no longer packs or publishes the package.

### Fixed

- **Virtualized list rows now see their ancestors' `Context`** (issue #1386). Rows of
  `LazyVStack` / `LazyHStack`, `ItemsRepeater<T>`, `ItemsView<T>`, `ListView` / `GridView`
  (typed and untyped) and `TreeView<T>` are built by WinUI during layout, after the
  reconciler has finished walking the tree, so `UseContext` in a row returned the
  context's default value, and hooks built on it misbehaved: child-mode
  `UseNavigation<T>()` threw "found no ancestor NavigationHost", `UseIntl()` ignored a
  `LocaleProvider`, and `UseResource` ignored an enclosing `Pending`. A re-render of the
  parent temporarily fixed the visible rows, but rows that scrolled in afterwards were
  wrong again. Each list now saves its ancestors' provided values when it is reconciled
  and restores them while building a row, so rows see the nearest `.Provide(...)` on first
  display and while scrolling. Rows that previously read a default will now read the
  provided value. Lists built by a custom handler on `ElementFactory<T>` are covered too;
  a custom handler that builds rows itself from `ContainerContentChanging` is not.
  Removing the only `.Provide(...)` above a reference-stable consumer now also re-renders
  that consumer with the default, which it previously missed.
- **Building a list row in the middle of another update no longer corrupts that update**
  (issue #1386). WinUI can ask a virtualized list for rows synchronously while Reactor is
  still applying an unrelated update, for example when an effect or a control's own
  property setter calls `UpdateLayout()`. Such rows used to join that update's
  bookkeeping, so a row that threw was reported to that unrelated update's
  `ErrorBoundary`, which then showed its fallback. Row building now sets the surrounding
  update's state aside and restores the list's own context and theme, so a failing row
  shows its own error. (Window hooks in such rows are covered by the window-owner fix
  below.)
- On initial use, `UseDataSource` uses one page size for data-source requests, offset cursors,
  and resource row positions, preventing missing or misplaced rows when options
  are omitted or specify a different size (#1453; part of #1452).

- **Border theme-background precedence.** An unset background now releases local
  values on pooled controls and direct-to-themed updates so a `ThemeRef` style
  can supply the brush. Removing a record background preserves a still-present
  concrete `.Background(brush)` modifier, and removing that modifier restores a
  still-set record background. Explicit brushes and native setters retain
  precedence (spec 050 §6.3).

- **Disposing a host retires its ContentDialogs.** `ReactorHostControl.Dispose()`,
  `ReactorHost.Dispose()`, and standalone reconciler disposal cancel deferred opens
  and detach/hide owned dialogs before user cleanup, without raising the element's
  `OnClosed`. Previously effect cleanup ran but the native modal could remain on
  screen after its host was disposed. Ordinary tree-disposal cleanup semantics
  are unchanged (PR #1444). Reentrant disposal during dialog-content mount
  or update also leaves the dialog detached, and closed dialogs release their
  `Opened` handler after `ShowAsync` completes.

- Async resource hooks detect dependency changes even when hashes collide and
  treat mismatched cached dependencies as a miss, preventing wrong-query data
  in `UseResource` and `UseInfiniteResource`. Cursor-paged resources also use
  the requested predecessor's cursor after page eviction and cache invalidation
  ([issue #1430](https://github.com/microsoft/microsoft-ui-reactor/issues/1430),
  spec 020 §6.2, §7, §9.2).

- `UsePersisted` restores saved null values for reference and nullable value
  types instead of falling back to `initialValue` after remount
  ([issue #1442](https://github.com/microsoft/microsoft-ui-reactor/issues/1442),
  spec 033 §2 in `033-winui-xaml-reviewer-feedback.md`).

- **Unmount callbacks survive managed-wrapper collection** (spec 047 §3).
  `.OnUnmount(...)` now lives in native attached state rather than a weak table
  keyed by a managed wrapper, so a still-mounted control keeps its teardown callback
  when WinRT projects a new wrapper before removal. Callbacks stay scoped to the host
  that registered them. A wrapper that shares its control with an inner target, as
  `Flyout` does, no longer erases the target's callback when the wrapper has no callback
  of its own, or drops its own while the target re-registers.

- **Keyed-list diagnostics retain their native control identity** (spec 047 §3).
  Duplicate/null-key warning counters now share one ledger across managed wrappers
  for the same control instead of emitting a second entry after wrapper collection.

- **`AutoSuggestBox` clears stale choices when `Suggestions` becomes empty**
  (spec 047 §6.1). The suggestions binding now clears the native `ItemsSource`
  instead of skipping empty updates, preserving the existing control and allowing
  later suggestions to repopulate it. Empty suggestions leave `ItemsSource` null,
  so direct `Items.Add(...)` setters continue to work on mount.

- **Keyed children keep their own controls while siblings exit** (spec 014, feature 2).
  Fading controls retained from an earlier render no longer shift keyed prefix, suffix,
  removal or reorder updates onto another child's control. Live controls keep their
  identity and the final child order remains correct when the exits complete.

- **Wrapped third-party controls now get source-map call sites** (spec 010). A factory
  emitted by `[GenerateReactorWrapper]` (`SettingsCard(...)`, `RadialGauge(...)`) is
  invisible to the source-map generator, because no source generator sees another's
  output. Its calls were never stamped, and every DSL call taking one as an argument —
  `VStack(8, SettingsCard(...))`, `HStack(8, gauge.Width(140))` — failed to bind there
  and was dropped too, so devtools saw a bare `StackPanel` with no Reactor element.
  `Reactor.Wrappers.Generator` now intercepts calls to the factories it emits (same line,
  column and `ReactorSourceMap.Enabled` rules; only when `ReactorSourceMap` is true and
  the build lists `Microsoft.UI.Reactor.Generated` in `InterceptorsNamespaces`), and the
  source-map generator re-binds such containing calls as if each wrapper value were
  already an `Element`, so they keep their location and declared name — or leaves a call
  unstamped where that could change which overload the real compilation picks.

- **ThemeRef resource overrides follow a `RequestedTheme` set outside the Reactor tree**
  (follow-up to #771). When an app themes a native ancestor of a `ReactorHostControl`
  or a `ReactorHost.ContentTarget`
  (for example `RequestedTheme = Dark` on the window root under a Light app),
  `.Resources(r => r.Set(key, Theme.Ref(...)))` overrides resolved against the app
  theme: at mount the control is not yet parented, and no theme change follows to
  re-resolve it. ListView, GridView, TreeView and ItemsView/ItemsRepeater rows realized
  during layout had the same problem, because they mount outside any root pass.
  Both hosts now supply a native theme anchor to the reconciler, including for custom
  error fallbacks. Layout-time realization inherits its container's theme, pooled rows
  refresh unchanged descendants when reused under a different theme, and a change to the host's inherited theme
  forces a resource refresh even through unchanged subtrees (including when a
  theme-event render runs before the host's Loaded event).

- **A declarative `ContentDialog` follows the theme where it is declared** (issue #1388,
  PR #1389). The dialog is side-mounted on the window's `XamlRoot`, so it rendered in the
  window/app theme. It now follows the effective theme (`ActualTheme`) at its declaration
  site, including local ancestor overrides and secondary windows, and updates while open.
  `.RequestedTheme(...)` on the dialog is now forwarded to the visible dialog (it only
  reached the hidden placeholder); an explicit `ElementTheme.Default` follows the owner, as
  elsewhere in Reactor. `.Set(dialog => ...)` still runs last and wins, even when it writes
  the theme the dialog would follow. Dialog content `ThemeRef` resources resolve against the
  dialog's theme on first open. Apps relying on the old look can pin it with
  `.RequestedTheme(...)` or `.Set(d => d.RequestedTheme = ...)`.

- **Diagnostics an inspector relies on (winapp DevTools) are no longer missing or anonymous**
  (issue #1421, spec 044 / spec 010 / spec 042).
  - A commit-phase failure that replaces a window's content with the error screen now raises a
    new `ReactorEventSource.CommitError` event (EventId 41: phase, host root component,
    exception type). Before, nothing was raised while the window showed the error.
  - `ReactorEventSource.WindowOpened` / `WindowClosed` were declared but never raised; windows
    opened through `ReactorApp.OpenWindow` / `Run` now report both (root component type, HWND).
  - Templated `ListView<T>` / `GridView<T>` / `FlipView<T>` rows carry their `KeySelector` key
    on the realized element (as its element tag), as `LazyVStack` /
    `VirtualList` rows already did. FlipView pages are still matched by position.
  - A list born with a null or duplicated key (including `LazyVStack`, which used to swap a
    null key for `__null_N` silently) is reported at mount, and a null key met during an update
    is reported on every keyed list (the item is still matched by position, and the rest of the
    list now always diffs incrementally instead of resetting on some paths). Duplicate
    `.WithKey` siblings in a panel (`VStack(… .WithKey("same"), … .WithKey("same"))`) are
    reported too. Every `KeyedListDiagnostic` now carries `ComponentName` (while an inspector is
    attached) and `CallSite`, and the logged warning names both.
  - `MenuItem(…)` / `AppBarButton(…)` and the other menu and command-bar item factories are
    source-mapped (new `CallSite` on `MenuFlyoutItemBase` / `AppBarItemBase`, excluded from
    equality), so inspectors map the items a `MenuFlyout`, `CommandBarFlyout`, `MenuBar` or
    `CommandBar` builds back to C# and their owning component.
  - `TabView`, `Pivot`, `ListView`, `GridView` and `FlipView` accept a plain `int` selected
    index (it was ambiguous between `int?` and `Optional<int>`, CS0121), and new `XamlHost(…)` /
    `XamlPage(…)` factories record a call site for `XamlHostElement` / `XamlPageElement`.

- **Markdown `LinkBuilder` is now invoked** (#1401, #1436). Previously the callback was
  ignored and every link rendered as a default hyperlink. Each link whose target
  passes the URI policy now calls it with a `MarkdownLink` (see Changed), and
  the returned element renders inline; returning `null` throws. Links nested in a label
  stay part of the outer link. If the outer target is rejected, the whole label renders
  as plain text, and a URL inside it does not become a separate link. Links render as
  before when no callback is set.
- **Markdown numeric character references are decoded** (#1436). `&#65;` and
  `&#x42;` used to render as literal text; they now render as `A` and `B`, like
  named entities. Following CommonMark, `&#0;`, surrogate code points and values
  above U+10FFFF render as U+FFFD.
- **Opening a `Flyout` from state no longer replaces the window with a render error**
  (issue #1419). `Flyout(Button(...), ...) with { IsOpen = open }` opened through
  `FlyoutBase.ShowAttachedFlyout`, but a Button/SplitButton target holds its flyout in the
  control's own `Flyout` property, so WinUI threw `ArgumentException` ("ShowAttached was
  called on an element without an attached FlyoutBase") on mount with `IsOpen = true` and on
  every `false` → `true` edge. It now opens through the installed flyout's `ShowAt` (deferred
  to the target's `Loaded` at mount), the path `CommandBarFlyout` already used, so both slots
  work. `IsOpen` stays a one-shot open trigger; the user dismisses the flyout.

- **Unpackaged Jump Lists now use source-generated COM interop under Native AOT.**
  Shell link activation, property stores and removal queries no longer depend on
  built-in COM marshalling. Worker calls use a balanced explicit COM apartment scope and
  release transaction-owned interfaces deterministically. See the
  [Jump list guide](docs/guide/desktop-integration.md#jump-list) (spec 036 §11.3).

- **`.InteractionStates()` and `.Keyframes()` translations no longer move an element to its
  parent's origin** (issue #1432). Both animated the handoff visual's `Offset`, and on a
  XAML element that `Offset` is its layout position, so a `translation:` replaced the
  element's position instead of nudging it, and hover-out sent it to the top-left of its
  parent. Both now animate `Translation`.

- **A conditional child no longer shifts its unkeyed siblings** (issue #1423). The
  container factories drop `null` / `Empty()` arguments and flatten `Group(...)`, so
  toggling `cond ? X : Empty()` moved every later sibling down one index and the
  positional reconcile compared it with the child that used to sit there: a sibling of
  another type remounted (its state reset) and one of the same type took over its
  neighbour's state. The factories now record each child's argument slot and unkeyed
  children are matched by slot, as React treats `null`. A child whose argument slot
  changes is now a different child (`a ? X() : Empty(), a ? Empty() : X()` remounts
  `X`). Containers with a keyed child keep keyed matching. Re-rendering while a child's
  exit transition is still playing also no longer pairs its siblings with the wrong control.

- **`ListView<T>` / `GridView<T>` rows are unmounted when WinUI drops their container
  without recycling it** (issues #1423, #1440). Under fast insert / remove / move churn WinUI
  could park a container offscreen, unlinked from any item, without raising the recycle
  `ContainerContentChanging`, so the row's components stayed mounted and their effects never
  cleaned up.
  The update-time sweep also handles an unlinked container whose item was already cleared while
  its template still holds a live view; its visuals remain available for the native delete
  transition. WinUI parks it in the layout pass after the update (a row moved twice, or moved
  out of the realized range, is enough), so after a structural change the reconciler now checks
  the containers once that layout pass completes. Unmounting also no longer stops at a
  throwing cleanup (with issue #1291): every parked row is torn down, and a throwing control
  handler, descriptor `OnUnmount` hook, property unmount callback, or decorator or
  `RegisterType` unmount callback is collected rather than ending the teardown. Each failure
  is reported once, in order (to the `RenderErrorHandler` as `Cleanup`), the children it did
  not reach are torn down (once each), and the half-torn-down control is never pooled.

- **`REACTOR_A11Y_001` no longer flags text buttons with a non-literal string label**
  (spec 006 §6.3). `Button(S("Usage_Refresh"), onClick)` — a localized resource lookup,
  a `string` variable, or an interpolated string — was reported as an icon-only button
  needing `.AutomationName(...)` because only string *literals* were recognised as text
  content. The analyzer now also skips any first argument whose semantic type is (or
  implicitly converts to) `string`; element/icon content still reports. Icon-glyph or
  emoji *strings* remain the runtime `AccessibilityScanner` A11Y_001 check's job, as
  string literals already were.

- **`REACTOR_DSL_001` no longer asks for a key on a `Select` that projects values, not
  elements** (spec 042). A `Select` passed into a layout factory was flagged whatever it
  produced, so `Grid(days.Select(_ => GridSize.Star()).ToArray(), rows, …)`, which builds
  column definitions, raised a missing-`.WithKey()` warning with nothing to key. After the
  cheap syntactic gates the rule now checks the projection's type and skips anything that
  is not a `Microsoft.UI.Reactor.Core.Element`. It counts the type a body converts to
  (`ForEach`'s `Func<T, Element>`) and `where T : Element` constraints, so those
  projections still report. An unresolved type keeps the old verdict, so broken code
  still reports.

- Flat `ItemsHost` children reconcile incrementally, same-instance Element item sources honor dirty-state/context/theme/forced-render invalidation instead of skipping unconditionally, and generated Element slots receive terminal teardown while still parented ([control reconciler guide](docs/guide/control-reconciler-protocol.md)).

- **Window hooks resolve the window that renders the component, not the most recently
  active host** (issue #1396, spec 036 §7.1). `UseWindow`, the parameterless
  `UseWindowSize`, `UseWindowPosition`, `UseIsCovered`, `UseWindowAspectRatio`,
  `UseWindowDragMove`, `UseWindowState`, `UseIsActive`, `UseClosingGuard`, `UseDpi`, the
  window-inferring `UseBreakpoint(minWidth)`,
  `UsePersisted(PersistedScope.Window)` and the `TitleBar` element now read the owner the
  host's reconciler records on each component, the same owner the picker methods use. Before,
  they read the process-wide active host, so a sibling rendered after a window opened
  mid-render (`UseOpenWindow`) and a virtualized row realized by `LazyVStack` /
  `ElementFactory` got another window: its size, DPI and persisted scope, and a closing guard,
  aspect lock or `TitleBar` registered on it. Content with no owning `ReactorWindow` (tray
  flyouts, `ReactorHostControl`, a `ReactorHost` over a raw `Window`) gets the documented
  "outside a window" values. Behaviour change: `ReactorHostControl` content previously saw an
  unrelated host's window and now sees none. A `TitleBar` inside it registers, once loaded,
  with the `ReactorWindow` that actually contains the control (found from its `XamlRoot`)
  instead of with whichever host was active, so that window is content-extended and prepared
  for close as issue #537 requires. Embedded content that needs its window can pass it explicitly
  (`UseWindowSize(window)`, `UseBreakpoint(window, minWidth)`) or read
  `XamlRoot.RasterizationScale` for DPI.
- **Replacing a host's root no longer leaves the old root running** (issue #1326).
  `ReactorHost.Mount(...)` and `ReactorHostControl.Mount(...)` now retire the
  outgoing root before installing the new one: its effect cleanups run, and a
  component root's hook state is reset, so mounting that instance again later starts
  fresh. Before, the outgoing root's `UseEffect` subscriptions and timers stayed live
  and could no longer be reached by `Dispose()`. `ReactorHost.Mount(Func<...>)` also
  clears a previous component root, which the render loop checks first and so kept
  rendering instead of the new function root. Mounting the instance that is already
  mounted just re-renders it. A replacement whose first render produces nothing now
  releases the previous root's content (and its components' effects) instead of leaving
  it on screen, and a cleanup that throws during the swap is routed like a disposal-time
  cleanup failure without blocking the new root.
- **`ReactorWindow`, the tray host and Devtools embedding no longer throw
  `EntryPointNotFoundException` in x86 processes** (#1365). They imported
  `GetWindowLongPtrW` / `SetWindowLongPtrW` directly, which 32-bit `user32.dll`
  does not export. A shared `NativeWindowLong` helper now dispatches to
  `GetWindowLongW` / `SetWindowLongW` when `IntPtr.Size == 4`; x64 and ARM64
  behaviour is unchanged.
- **`RenderError` names the component that threw, and now reports every render
  error** (issue #1321, spec 044 §6.2.1). For class components the event reported
  the element record (``ComponentElement`1`` / `ComponentElement`) instead of the
  component unless the `Render` keyword was also on, so an Errors-only listener
  such as `winapp devtools logs` could not tell which component failed. It now
  reports the component's type name (`Counter`; a generic one as `Foo<Int32>`),
  and the other per-component events agree on it. **Listeners now also receive
  errors that were previously silent:** a component (class, function or memo)
  throwing on its first render, a `ReactorHost` / `ReactorHostControl` root
  component or render function throwing (in `Render()` or in its effects), and any
  render error an `ErrorBoundary`
  catches — reported once, at the throw site, even though the app shows the
  fallback. Same event, same payload; the message stays redacted. Generic
  component names change from ``Foo`1`` to `Foo<Int32>` in every component event.
  For these component failures the event is emitted before any `RenderErrorHandler`
  runs, so it fires whether the handler replaces the fallback or calls `Propagate()` —
  once per throw either way. `Reconcile` and `Cleanup` failures are not render errors
  and are not reported on it.

- **DataGrid inline editors no longer shift the cell's text when editing starts**
  (issue #1340). The built-in TextBox and NumberBox editors used `.Padding(2)` inside
  WinUI's 32px minimum height, which draws text at the top, so the text moved about 4px
  up and 5px left as soon as a cell entered edit mode. Text editors now use the cell's
  horizontal padding and symmetric vertical padding, with `TextControlThemeMinHeight`
  overridden to 0, so their text lands exactly where the display cell drew it. A custom
  `col.Editor` keeps any padding, `MinHeight` or `TextControlThemeMinHeight` it sets.

- **A `SwipeControl` side in `SwipeMode.Execute` with more than one item no longer
  replaces the whole UI with the render-error panel** (issue #1344). WinUI accepts
  only one item in an Execute-mode `SwipeItems` collection and rejects a second with
  `E_INVALIDARG`, which escaped the reconciler. Reactor now keeps the first item,
  ignores the rest, and emits a `SwipeControl.ExecuteItems` diagnostic warning naming
  the side and how many items were dropped, once each time a side becomes truncated.

- **An `ErrorBoundary` whose child fails part-way through mounting no longer leaves
  that child's effects running** (issue #1291). A component registers before its
  effects run, so a child whose second effect threw had already opened whatever its
  first effect opened (a subscription, a timer), and a control's `.OnMount(...)` had
  already run. The boundary discarded the half-built subtree without it ever being
  attached, so nothing could unmount it, and every re-render retried the child and
  leaked another set. The boundary now rolls the failed child back — the controls
  that did finish are unmounted (so their interaction states, animations and
  `.OnUnmount(...)` actions go too), and the components that did not still have their
  effect cleanups run — both when it first mounts and on each retry.

- **Dropping an `AutoSuggestBox` right after its text changed can no longer crash
  the app** (PR #1302, supersedes #559). WinUI raises the box's `TextChanged` from
  an internal timer 150 ms after its text last changed, keeps that timer running
  after the box leaves the tree, and does not keep the box alive for it. When the
  box was unmounted (or its host disposed) inside that window and full GCs ran,
  the tick called into managed state the GC had already collected, and WinUI
  fail-fasted the process with `STATUS_STOWED_EXCEPTION` (`0xC000027B`). Reactor
  now holds the box from the moment it leaves the tree until well after any such
  tick. This was the intermittent selftest-host crash in the Optional fixtures
  (`ControlledOptionalTextInputFamily`, `OptionalEchoStrandRegression`, and
  whichever fixture ran next).

- **ReactorGallery category and search-result pages scroll vertically**
  (issue #1298). Both views put a bare header and card grid into the
  `NavigationView` content. The card grid turns off its own scrolling so it can
  size to its content, and nothing else supplied a scroller, so in a short
  window the cards below the fold couldn't be reached. Both views now share a
  page helper that wraps the content in `ScrollView`, matching the control
  pages and Home.

- **Controls registered with `Reconciler.RegisterType` now carry their element tag, so
  keyed lists of them keep their place and their `unmount` callback runs** (spec 047
  §14, PR #1301). The reconciler records each control's element on the control and reads
  it back in several places, but it left a registered type's control to its own
  callbacks, which only `XamlInterop` tagged. A keyed registered-type child that survived
  a re-render was therefore neither moved nor patched: a `Grid` of them that grew or
  reordered showed stale content at another child's row and column. The `unmount`
  callback never ran, keyed or not, so the docking host's cleanup (closing its floating
  windows, unregistering from `DockHostRegistry`) never ran either, and the guide's
  `editor.Dispose()` example never disposed anything. The docking cleanup now runs, but
  it covers only the host's latest `DockManager` element, so a window floated under an
  earlier element still outlives the host; that is a separate docking bug. A
  `.Ref(...)` on a registered type kept pointing at the removed control, which the pool
  could already have handed to another element. The reconciler now tags these controls
  wherever it reads the tag itself: when the element is keyed or carries callbacks,
  extras or a reference modifier, and always when the registration has an `unmount`
  callback. A control already tagged for an element of another type, such as one the
  callback got from `Reconciler.Mount`, keeps that tag. An `update` callback that
  returns the control it was handed now counts as patching it, where the child
  reconcilers used to unmount it. Unmounting a replaced control also no longer clears a
  `.Ref(...)` that has already moved to its replacement. Because `unmount` now runs, it
  replaces the reconciler's walk over the control's children, as it always has for
  `XamlInterop`: a registration that mounts children through the reconciler and
  supplies `unmount` has to unmount them there. Calling `UnmountChild` on the control
  itself from `unmount` walks its children once rather than calling `unmount` again.

- **A docking host's floating windows close when the host unmounts, whichever
  `DockManager` they were opened under** (spec 045 §8.10, PR #1305). Apps build a new
  `DockManager` in their render, and every state change renders again, so a host
  sees a new element instance on almost every render. The per-host tables
  (floating windows, `DockHostRegistry`, and the chord, live-announcer, model and
  drag-gate bridges) were keyed by that instance, so a pane floated under an earlier
  instance kept its window open after the host was gone: in the Reactor IDE sample,
  View ▸ Reset Layout left the floated pane open next to its re-docked copy, and
  devtools still listed the old host. The tables are now keyed by the host, so unmount
  closes every window the host opened and clears every table. While the host is
  mounted, `DockHostModel.Floating`
  no longer drops a floating pane on the next render, and `docking.list` shows the
  host once, under an id that stays stable, instead of once per render.

- **Apps that reference only `Microsoft.UI.Reactor` are framework-dependent
  again** (regression from #822). The package now depends on
  `Microsoft.WindowsAppSDK.Runtime`; without it the Windows App SDK silently
  built such apps self-contained, so a plain `dotnet run` failed with
  *"WindowsAppSDKSelfContained requires a supported Windows architecture"*. To
  keep bundling the Windows App Runtime, set `WindowsAppSDKSelfContained=true`.
  To move to a newer WinUI, bump the full `Microsoft.WindowsAppSDK` package;
  bumping `Microsoft.WindowsAppSDK.WinUI` on its own now fails the Windows App
  SDK's version check.

- **Devtools servers no longer lose their port to another process between
  choosing and binding it** (spec 024 §7). `DevtoolsMcpServer` and
  `PreviewCaptureServer` probed a free loopback port and bound `HttpListener` to
  it later, so another process could take it in between and `Start` failed with
  `HttpListenerException` (32). With several selftest hosts on one machine, the
  `Devtools_*` fixtures failed intermittently. Both servers now bind and, if
  another process holds the probed port, probe and bind a new one. A port pinned
  with `--mcp-port` is never moved: the app exits with code 43, and
  `mur devtools` picks a new port if it chose the port itself, or reports the
  conflict if the user pinned it.

- **A component's own state change is no longer lost under a reused or memoized
  element** (extends the dirty-ancestor path from #377). When a panel child
  was the same element instance on every render — one element reused across
  renders, such as a single `DockManager`, an explicitly memoized wrapper such as
  `UseMemo(() => Border(Counter()), [])`, or a reused children array — or was a
  `Memo(key, …)` used as a plain child, a component inside it that set its own
  state was marked for re-render but never re-rendered: the reconciler skipped
  the unchanged child without descending to it. A reused `DockManager`, for
  example, never applied a queued `model.PinToSide` or `Float`. The child skips
  now descend into exactly the children that lead to such a component; their
  siblings still skip without reading a control. A same-key `Memo(key, …)` is
  still a no-op, except that its factory runs again when a component inside it
  updates itself.

- **A child that its update replaces is unmounted in a single-child slot too**
  (spec 047 §14, #1307). When an update handed back a new control for the one
  child of a `Border`, a named slot such as `SplitView.Pane`, a tab's content, a
  generated element slot such as `TabView.TabStripHeader`, or a `RichTextBlock`
  `InlineUI(...)` child, Reactor swapped the new control in but, unlike a panel,
  never unmounted the old one. The old subtree's effect cleanups and `.OnUnmount`
  actions never ran, and a ref to a control in it kept pointing at the
  detached control. A `ValidationVisualizer` in such a slot did this on every
  re-render, because its update remounts it, and so did a `RegisterType`
  `update` that returns a new control. Slots that a control fills by hand still
  swap a replaced control out without unmounting it: `CommandBar` content,
  `Expander` content and header template, `ContentDialog`, `Flyout` and `Popup`
  content, `.WithFlyout`, `.WithContextFlyout` and `.WithToolTip(element)`
  content, and realized item content in `ListView`, `GridView`, `TreeView<T>`
  and templated `FlipView`.

- **A flyout's old Target is unmounted once, not twice, when its Target changes
  element type at a component's root or through `Reconciler.Reconcile`** (#1307).
  A `Flyout`, `MenuFlyout` or `CommandBarFlyout` that wraps a Target unmounts
  the old Target itself when the Target's element type changes. The reconcile
  path behind component roots, `ErrorBoundary`, the app root and the public
  `Reconciler.Reconcile` then unmounted it again, so the old subtree's handler
  unmounts ran twice. That path
  now notices the update already unmounted it, as single-child slots do. A
  panel still unmounts such a Target twice.

- **The Forms guide's "Validation Context" example now works as written**
  (issue #1262). Clicking **Register** on an empty form submitted successfully
  with no errors, because five defects compounded: `.Validate()` was inert
  outside `FormField`, the context was never provided to the subtree, reading it
  in `Render()` was always a pass stale, mutating it scheduled no re-render, and
  `ShowWhen.WhenTouched` was unreachable because nothing ever called
  `MarkTouched`. Making that path work surfaced further validation bugs, all fixed
  here:
  - **Verdicts outliving their control.** A validated control behind a condition,
    a whole `FormField`, or a child removed from a parent left its message in the
    context, so a form stayed invalid over a field with no control — permanently,
    with no way to clear it short of `ClearAll()`. The same happened when a field
    name changed and when a rule moved to another context.
  - **Async rules that silently passed.** A rule built with `ValidationRuleAsync`
    never ran its predicate when placed in the element tree, and recorded a
    passing verdict when evaluated synchronously — reporting an invalid field as
    valid. Mounted rules now dispatch asynchronously; the synchronous paths throw
    instead.
  - **Async ordering.** Overlapping checks applied in completion order, so a slow
    failing check could reinstate an error a newer run had cleared, and a verdict
    about a replaced value survived the change. Passes are now ordered per producer
    and cancellable.
  - **Fields that were never registered.** A field validated only through
    `ValidateFieldAsync`, the rule batches, or `.ValidateAsync(…)` on an element
    built outside a render pass was skipped by `MarkAllTouched()` and the
    validity summary.
  - **Wrong verdicts.** A validator-only attachment inside a `FormField` was
    validated against `null`, reporting a required-field error for a control that
    plainly had text, and `NotifyValueChanged` discarded `AddExternal` messages on
    every call rather than only when the value actually moved.
  - **Display policies that could never fire.** `FormField`'s default
    `ShowWhen.WhenTouched` showed nothing because nothing called `MarkTouched`,
    and `ShowWhen.AfterFirstSubmit` showed nothing because no caller supplied the
    submit flag — both behaved exactly like `ShowWhen.Never` while silently
    accepting the setting. Blur now marks touched, and `MarkAllTouched()` records
    the submit attempt that `AfterFirstSubmit` waits for.
  - **Documentation.** The guide documented `ValidationContext.IsValidating`,
    which does not exist, and said `Validate.MustAsync` runs automatically. The
    async section now states the real contract — attach-only, driven from an
    effect through `ValidationReconciler.ValidateFieldAsync`. The `ShowWhen`
    reference now also names the signal each policy waits for, since two of them
    need one the app has to send: `WhenDirty` measures against the baseline only
    `SetInitialValue` records, and `AfterFirstSubmit` waits for
    `MarkAllTouched()`.

- **Opening a DataGrid editor from inside the grid could commit it the moment it opened
  (issue #1288).** Starting a row edit from the row's own "Edit" button, or tapping a cell
  while another cell was being edited, removed the element holding keyboard focus in the
  re-render that opened the new editor. XAML then moved focus to the next element in tab
  order, which is outside the grid, and when the grid's blur-commit safety net saw that
  before the new editor had taken focus, it committed the edit the user had just opened. The
  editor closed as it appeared, and `onRowChanged` fired with unchanged values. It showed on
  CI runners, not on fast machines. The grid now moves focus onto its own root before any
  such re-render, so a removed element never holds focus. Focus is moved only when it is
  already inside the grid. The root also keeps that focus through the mouse or touch release
  that follows: WinUI's root scroller used to take focus on the release, which reopened the
  same race when the button came up after the move. For the same reason, clicking a cell
  while the grid itself holds keyboard focus, after tabbing onto it for example, no longer
  moves that focus out of the grid.

- **Compact docking tool tabs are no longer blank, and every docking tab has a UI
  Automation name (spec 045 §5.1, §5.3.1, PR #1295).** A `DockTabGroup` with
  `CompactTabs: true`, or one made up only of `ToolWindow`s (compact by default), used
  WinUI's `TabViewWidthMode.Compact`, which shows only the icon of an unselected tab.
  Docking panes have no icon, so every unselected tab rendered as an empty stub with no
  title. Compact groups now size each tab to its title, and use `Compact` only when every
  tab has an icon. Tool-window tabs with a pin button also had no UI Automation name,
  because WinUI names a tab only from a plain-text header; they are now named after their
  title.

- **The Visual Studio preview failed to start every session.** The extension was built
  against a newer `System.Text.Json` than Visual Studio binds extensions to, so it failed
  to load at runtime. It now tracks the `Microsoft.VisualStudio.SDK` baseline, with a test
  to keep it there. The VSIX's advertised minimum host moves to Visual Studio 17.14 to
  match that baseline. (PR #1282)

- **The Visual Studio preview now supports packaged (MSIX) apps.** Previewing a packaged
  app failed, because the preview never launched it through its execution alias. It now
  works with no project changes, which matters more now that `dotnet new reactor` scaffolds a
  packaged app (see Removed). (PR #1282)

- **Wrong code and guidance in the agent skills (spec 064 §4, issue #1275).** Three
  gesture snippets — in the skill kit's `skills/input.md` and the plugin's `reactor-input`
  skill — used WinUI's nested `ManipulationDelta` shape rather than Reactor's flat gesture
  structs, and the 60Hz pan pattern bound a `UseRef` box into `.Ref(...)`, which takes an
  `ElementRef` — all four shipped as copy-ready code that would not compile. The plugin's
  `reactor-getting-started` hook-dependency gotcha also misattributed the tuple and array
  rules to the runtime rather than to `REACTOR_HOOKS_004`, which is what actually rejects
  them. Found by requiring a compiled gallery card for every API the skills demonstrate.
- **The framework package attached to GitHub Releases bundled an ARM64-only
  `Reactor.Wrappers.Abstractions.dll`** (spec 022 §5, spec 058 §15.7). The Package workflow packed
  `Microsoft.UI.Reactor` after a whole-solution build, and the nupkg it attaches to each GitHub
  Release carried an ARM64 copy of that `lib/` DLL, which an x64 process refuses to load. The
  `0.1.0-preview.15` and `0.1.0-preview.16` attachments are affected. The packages on NuGet feeds
  come from a separate build and are not. The workflow now packs from per-project builds, which
  produce a platform-neutral copy, and fails if any packed assembly is not AnyCPU (PR #1293).
- **Keyed `Memo(key, …)` children keep their place when the hand-built list around them grows
  or reorders** (issue #327). Outside a virtualized list, `Memo(key, factory)` mounts no control
  of its own; the factory output's control stands in for it. The keyed reconcile could therefore
  not recognize a `Memo(key, …).WithKey(…)` child that survived a re-render. The child stayed
  unpatched at its old index while its siblings were placed around it, so a `Grid` gave it
  another child's row and column. The factory output now carries the wrapper's key.
- **A resource override dropped from an element could stay applied.** Reactor records which
  `Resources` keys an element's `.Resources(...)` overrides wrote, so it can remove them once
  they are dropped, and kept that record in a table keyed by the control's managed wrapper. When
  the wrapper was garbage-collected, WinRT projected a new one over the same native control and
  the record came back empty: dropping the override, or changing its keys, after a GC left the
  old value in the control's `Resources`. The record now lives in the control's `ReactorState`,
  which is stored on the native object and so survives a wrapper collection (spec 047 §3).
  Pooled controls leaked the keys too: `ElementPool` recycled a control without them, so the
  next element to rent it inherited the previous renter's overrides. That happened after a GC
  for a renter with overrides of its own, and always for one without, because mount only
  applies overrides an element declares. Returning a control to the pool now strips the keys
  Reactor wrote. Found through an intermittent `Issue675_TransitionAway_StaleOverrideRemoved`
  selftest failure; the new `Issue675_TransitionAwayAfterWrapperCollected`,
  `Issue675_PooledOverrideRenterDoesNotInheritKeys` and
  `Issue675_PooledPlainRenterDoesNotInheritKeys` fixtures force the GC and fail without the fix
  (PR #1294).
- **Two transitions with the same `.ConnectedAnimation(key)` within one frame no longer crash
  the app** (issue #1152). WinUI takes a connected animation's snapshot in its next frame. A
  source that has already left the tree stays in its parent's unloading storage until that
  frame's commit, and only the preparation gives it a composition node. Preparing the same key
  again before that frame cancels the first animation, so the commit dereferences the node the
  cancel took away: `0xC0000005` at `CConnectedAnimationService::PreCommit` in
  `Microsoft.UI.Xaml.dll`. Reactor prepares every keyed element it unmounts, so any two passes
  that both unmounted the key before WinUI rendered a frame could crash. In CI the selftest host
  died this way in `ConnectedAnimation_OrphanOnlyPassDoesNotCrash`, in about 5% of runs and in
  every selftest lane. Reactor now does not prepare a key again until WinUI has rendered a frame
  since its last preparation, so the second element does not animate. The new
  `ConnectedAnimation_RepreparedBeforeFrameDoesNotCrash` fixture runs both passes with no frame
  in between and crashed on every run before the fix. The earlier explanation for the withdrawn
  `Cancel()` cleanup (PR #1124), that the source had been pooled and reset, was wrong: that crash
  was this same fault.

- **Apps that reference Reactor no longer fail to build in deeply nested folders, and their
  publish output now includes the app's `.pri` (issue #1271,
  [WindowsAppSDK#6394](https://github.com/microsoft/WindowsAppSDK/issues/6394)).**
  `Microsoft.UI.Reactor` now depends on `Microsoft.Windows.SDK.BuildTools.MSIX` 1.7.260930100,
  which fixes both. If you copied the `_CopyWinUIResourcesForAot` target from
  `docs/aot-support.md`, you can delete it.

- **The `Microsoft.UI.Reactor` package has a single `lib/` folder and always contains
  `ReactorApplication.xbf`.** A second `lib/` folder used to hold only that file, and packing
  from a clean tree left it out.

- **`mur check` prints error messages in full** (issue #1273, spec 038 §9). Every
  diagnostic's message was cut to 97 characters plus `...`, which on long-path build errors
  hid the very file names needed to fix them. Errors now keep their complete message in all
  four modes; warnings and info diagnostics keep the compact 100-character form, and every
  diagnostic is still a single line.

### Security

## [0.1.0-preview.16] — 2026-09-22

### Added

- **`REACTOR_DOCS_CAPTURE_ORIGIN` for regenerating screenshots when 150% is not
  your primary display.** Capture is `PrintWindow` in physical pixels, so a PNG
  takes the DPI of the monitor its window opens on — the primary. Setting the
  variable to a virtual-desktop `X,Y` origin forwards `--x` / `--y` to the
  devtools preview host, which opens the capture window there instead. Needed on
  remote sessions, where the primary display cannot be changed. See
  [`docs/contributing/doc-pipeline.md`](docs/contributing/doc-pipeline.md).

- **`UnpackagedAppDataStore` — window placement now survives renaming your executable
  (spec 063 §4).** The unpackaged persistence store keys saved window placement on
  the entry **process name**, so shipping the same app under a renamed `.exe` silently stranded
  every user's saved layout — it was still on disk, under the old name, and never read again. Two
  unrelated apps sharing an exe name collided the same way.

  The new store keys on an explicit publisher/product pair instead, via the Windows App SDK's
  first-class unpackaged app-data root
  (`Microsoft.Windows.Storage.ApplicationData.GetForUnpackaged(publisher, product)`), persisting to
  `<LocalPath>/reactor-windows.json`. Opt in by assigning it to
  `ReactorApp.WindowPersistenceStore` before the first `OpenWindow`:

  ```csharp
  ReactorApp.WindowPersistenceStore = new UnpackagedAppDataStore("Contoso", "TimeTracker");
  ```

  It is opt-in rather than the new default because the two stores key their data differently, so
  switching automatically would strand exactly the layouts it is meant to protect. `JsonFileStore`
  remains the auto-detected default (spec 063 §6, D2).

  It uses the SDK's `LocalPath` surface and deliberately **not** `LocalSettings`. On Windows App SDK
  2.2.0, `GetForUnpackaged().LocalSettings` opens `HKCU\SOFTWARE\<publisher>\<product>` — a
  *roaming* hive — instead of the machine-local
  `HKCU\SOFTWARE\Classes\Local Settings\Software\…` it is contracted to use
  ([WindowsAppSDK#6559](https://github.com/microsoft/WindowsAppSDK/issues/6559)).
  Window placement is monitor-topology and DPI dependent, so roaming it would restore windows onto
  monitors that do not exist on the current machine. `LocalPath` resolves under `%LOCALAPPDATA%`,
  which does not roam, and is verified correct on 2.2.0 (spec 063 §3.1). Note that the
  `LocalSettings` behaviour is a property of the *installed* 2.x runtime, which services in place,
  rather than of the SDK version an app pins — so it can vary machine to machine for the same build
  (spec 063 §3.2).

### Changed

- **Windows App SDK bumped 2.1.3 → 2.2.0 (spec 063 §3).** `WindowsAppSDKWinUIVersion` moves
  2.1.0 → **2.2.1** — the WinUI sub-package version is neither equal to nor a fixed offset from the
  metapackage version, and must be read from the metapackage's own nuspec rather than inferred.
  This remains an in-place servicing bump within the same side-by-side runtime family
  (`Microsoft.WindowsAppRuntime.2`), so consumers do not need a new runtime generation.
  `Microsoft.UI.Reactor` is framework-dependent and flows only the lean
  `Microsoft.WindowsAppSDK.WinUI` sub-package, so the transitive floor consumers actually
  inherit is **`Microsoft.WindowsAppSDK.WinUI >= 2.2.1`**; projects that reference the full
  metapackage themselves (self-contained or MSIX) move to `Microsoft.WindowsAppSDK 2.2.0`.
- E2E tests now run as one named winapp workflow: `WinAppUi` stamps `WINAPP_UI_WORKFLOW_ID` onto
  every `winapp ui` child and `AppTestBase` yields the UI turn after any test that used winapp.
  This keeps a concurrent agent from interleaving between a click and the assertion that reads its
  result, which anonymous one-shot commands allow. An ambient `WINAPP_UI_WORKFLOW_ID` is inherited
  so a harness can group the run with its own calls. **Requires a winapp carrying winappCli#767**,
  which introduced interactive-desktop coordination wholesale (the lock, scheduler, participant
  registry and `ui yield`); it merged 2026-09-09 and the newest published release, v0.6.1
  (2026-08-19), predates it. Against an earlier build the stamp is an unread environment variable
  — inert and harmless — and this wiring becomes effective the day a release carries #767, with no
  further change here. See `TESTING.md` §4.
- The packaged selftest tier registers its host under an identity derived from the layout
  directory (`<name>.w<hash>`, with a matching execution alias) instead of the literal name in
  `Package.appxmanifest`, so concurrent checkouts can run it without evicting each other's
  registration or contending for one alias stub. Cleanup is scoped to the derived name, to
  packages installed from the same directory, and to derived packages whose directory is provably
  gone and whose layout lock no run still holds — including those registered by a superseded
  revision of the derivation, so bumping it does not strand the identities the previous one
  created. A path that merely cannot be read is not treated as gone.
  Sweeps by hand or in CI must now match `Microsoft.UI.Reactor.PackagedTests.Host*`. See
  `TESTING.md` §3 and [microsoft/winappCli#763](https://github.com/microsoft/winappCli/issues/763).
- The E2E suite's start-up sweep of orphaned test hosts is now scoped to the host executable in
  the current checkout. It previously killed every process with a matching name anywhere on the
  machine, so starting the suite in one worktree terminated another worktree's live host. A
  candidate whose image path cannot be read is left alone rather than killed. Two runs of the
  *same* checkout share an executable path, so the sweep is additionally gated on claiming that
  build output: every live run holds its own lease, and a run that finds another run's lease still
  held skips the sweep instead of killing the live sibling. A single-owner claim was not enough —
  a refused run still launched a host, and once the owner exited a third run could acquire the
  freed claim and sweep that host away. Leases are tracked per host executable, since the suite
  sweeps both the WinUI and WinForms hosts.
- The packaged tier serializes runs that share one checkout behind a per-user lock on the derived
  identity, since registration and the alias stub are per-user rather than per-session. Runs in
  different checkouts still proceed in parallel. The lock is taken over every supported identity
  algorithm version rather than just the current one, so a run on a revision that derives a
  different name still blocks — locking only the current version would let two runs holding
  different names both register over one layout.
- Reclaiming an abandoned packaged registration now holds the layout lock across the removal
  instead of sampling it first. Sampling only reports whether a run held the lock at that
  instant, which leaves a window for a run to start and register between the check and the
  `RemovePackage` that then unregisters it.
- The packaged layout lock is now taken under every spelling a layout could canonicalize to,
  not just the one its path reduces to today. Canonicalization asks the filesystem what a path
  really points at, so an aliased directory — a `subst`'d drive, a junction, an extended-length
  `\\?\` path — reduces to its physical location while it exists and to its textual spelling
  once it is gone. A run therefore locked one name while a later run asking whether that
  registration could be reclaimed derived another, took a different file, found it free, and was
  granted a lease over a live run. That is the exact eviction the lease documents as impossible
  for a run whose directory was deleted out from under it. Locking the union is fail-closed, and
  for an ordinary path the spellings collapse to one, so the common case takes no extra files.
- The E2E continuity tests now report whether the resolved `winapp` carries the `ui yield` verb
  instead of skipping silently, and honour `REACTOR_E2E_REQUIRE_UI_YIELD` to turn its absence
  into a failure. Cooperative UI turns landed in winappCli#767 (merged 2026-09-09) and no
  published `winapp` contains it yet, so the verb cannot be required by default — but
  Microsoft.Testing.Platform reports a skip as *passed with zero skipped*, which made a run that
  measured nothing indistinguishable from one that measured the continuity. CI records the
  capability in its step summary for the same reason.
- The E2E suite's start-up sweep admits one run at a time per host executable, holding a gate
  across registering its own lease, querying for live siblings, and snapshotting processes.
  Those three steps were separately correct but interleaved: two runs starting together could
  each register after the other's query and both conclude they were alone. A run that cannot
  record its lease at all now aborts rather than continuing unregistered, since an unregistered
  run is invisible to the next one to start and its host would be killed as an orphan.
- The packaged tier now aborts rather than acting when a package holding this layout's derived
  name records some other install path, or none. Name equality is not an ownership proof: the
  suffix is a 40-bit hash, and a registration left pointing elsewhere reaches the same state with
  no collision at all. Removing it could evict another checkout's live host through our own name;
  the abort names the package and the manual `Remove-AppxPackage` recovery.
- Packaged-tier layout locks are deleted when released, instead of accumulating one file per
  layout directory the machine has ever locked. The delete is race-safe because the lock handle
  does not share `FileShare.Delete`, so a file another run has already reacquired refuses to be
  unlinked.
- The E2E sweep's live-sibling check no longer pre-checks the claim directory with
  `Directory.Exists`, which answered false for an unlistable directory exactly as for a missing
  one and so read as "no siblings" — the verdict that licenses killing hosts. Listing failures
  now fail closed.
- The packaged tier's `.resw` tripwire scans the packaged host's transitive `ProjectReference`
  graph rather than two hardcoded directories, so a string resource added to a referenced runtime
  project is caught instead of silently entering the packaged PRI.
- The E2E suite's startup gates and run leases are removed once the runs that created them are
  gone, instead of accumulating one file per build output forever. Both live in a single per-user
  directory shared by every checkout, and a lease was only ever pruned by a later run of that same
  executable — so a worktree deleted after its last run left its files behind permanently.
  Staleness is proven by an exclusive open rather than by a name, an age or a recorded pid, which
  is what makes it safe to reclaim other checkouts' leftovers: a live run keeps its files whoever
  started it, and a file reacquired between the open and the unlink refuses to be removed rather
  than being pulled out from under its owner.
- The packaged tier's recovery message for a conflicting registration now names the exact package
  to remove (`Remove-AppxPackage -Package <full name>`) instead of a `Get-AppxPackage -Name`
  pipeline, which is not publisher-unique and could unregister an unrelated package that happens
  to share the name.
- The packaged tier's manifest drift guard now accepts the derived name produced by *any*
  supported identity-algorithm version, not only the current one. The guard runs before the
  rewrite that migrates a stale name, so after a version bump it would previously abort on
  exactly the manifest the rewrite was about to heal, leaving the tier unrunnable until a
  rebuild. Derivations are still compared exactly rather than by suffix shape, so a name
  belonging to a different layout remains drift.
- The packaged tier's layout-lock wait is sized for two host process budgets instead of one. A
  batch whose filter excludes the identity guard runs the host a second time to fetch it, so an
  owner can legitimately occupy two consecutive budgets, and a contender could time out and
  report a collision against a perfectly healthy run.
- The packaged tier's layout locks now share one wait deadline across the whole set rather than
  restarting the timeout for each supported algorithm version, so a contender's worst case stays
  the single bounded wait that is documented instead of growing with every version added.
- A packaged-tier lock file that opens but cannot be stamped with its owner record now fails
  immediately as a storage error. It was previously indistinguishable from contention, so the
  run retried until the full layout timeout elapsed and then blamed a competing owner that did
  not exist.
- The packaged tier's name-only registration lookup — the fallback used when broad package
  enumeration is unavailable — now probes every supported algorithm version's derived name, not
  just the current one, so this layout's own registration from before a version bump is still
  found and migrated rather than being registered on top of.
- A packaged-tier run that fails partway through taking its layout locks now releases the ones it
  already holds instead of only doing so when it is refused. Making stamp failures surface as
  errors introduced a path out of acquisition that skipped the release, so a storage fault on one
  version's lock would hold another version's open until the process exited — wedging every later
  run over that layout behind the run that correctly reported a failure.
- A packaged-tier run whose lock directory cannot be prepared — an unavailable or read-only
  `%LOCALAPPDATA%` — now reports the storage fault itself instead of a collision. Setup failure
  and contention were both signalled the same way, so the run named an owner that never existed,
  claimed a wait that never happened, and discarded the error that explained it. The reclamation
  probe still reads an unusable lock directory as "leave the registration alone".
- The packaged `ms-appx:`/MRT resolution fixture now reports success only once the resource value
  has actually been read. It previously decided from the lookup alone, so a failure while reading
  the value was recorded in the detail text while the fixture still passed — a PRI compatibility
  check that could go green without resolving anything.
- The packaged-tier reclamation probe now treats a stamp failure the same way it treats a setup
  failure: as "this registration is in use, leave it alone". Only setup failures were caught, so a
  storage fault while stamping a lock taken over someone else's registration escaped an advisory
  liveness probe and aborted the whole run — the opposite of the fail-closed behaviour the probe
  documents.
- The packaged identity guard now checks the publisher as well as the name. A package family name
  is `<name>_<publisherHash>`, so matching the name prefix alone accepted a same-named package
  from any publisher — precisely the case the guard exists to tell apart.
- Per-checkout identity derivation now resolves a layout directory through the filesystem rather
  than by string handling alone, so mapped or `subst`'d drive letters and the extended-length
  `\\?\` spelling all reach one identity. The override accepts any rooted path that exists and
  preserves the spelling it was handed, so two runs pointed at one physical layout through
  different spellings previously took different locks and then rewrote and registered the same
  generated manifest concurrently.
- The orphaned-host sweep tests now record every lease they stage and delete it at class cleanup.
  A staged lease is not a claim the process took, so the release seam could not see it, and
  disposing deliberately leaves the file behind — every run added another permanent file to the
  real per-user claim directory that later runs then paid to probe.
- The orphaned-host sweep now resolves an executable path through the filesystem rather than by
  string handling alone, so a junction, a `subst`'d drive or the extended-length `\\?\` spelling
  all reach one path. Both the key that names a run's lease and gate and the check that decides
  whether a live process is a sibling derive from it, so one build output reachable by two
  spellings previously took two lease files, left each run seeing no sibling, and admitted both
  to sweep — each then killing the other's running host.
- The orphaned-host sweep now only considers processes in this run's own Windows session, and
  refuses to run at all when this checkout's own executable cannot be resolved. Process
  enumeration is machine-wide while the liveness leases are per-user files, so another user
  running the same build output had no lease this run could see and so presented exactly as an
  orphan: right image, no live sibling. Path scoping cannot separate them, because it is the
  same path. Separately, the resolution fallback that keeps the sibling check safe is not safe
  for the key naming the gate and lease: falling back to the caller's spelling makes the key a
  function of how the path was written, so two runs of one build output could again derive
  different keys, each see no sibling, and each kill the other's host.
- The E2E suite's session reference count is now taken only once bootstrap has succeeded.
  MSTest does not run a class's cleanup when its initialize threw, so a count taken before the
  work leaked on every failed bootstrap: the count never returned to zero, and the host process
  and its liveness lease outlived the run — leaving the next run to defer to a sibling that was
  no longer there.
- The packaged tier's `.resw` tripwire judges build output by the path below each scanned
  project root rather than by the absolute path. A checkout beneath any directory named `bin` or
  `obj` — `C:\bin\reactor`, a build agent's `obj` workspace — put that component in every path,
  so every source `.resw` was discarded and the scan reported zero. For a tripwire whose only
  possible finding is "none found", that is indistinguishable from a clean tree. The existing
  positive control could not catch it, because it stages its tree under `%TEMP%`.
- The documented by-hand packaged cleanup in `TESTING.md` now filters on the package publisher,
  matching the runtime sweep in `AppxLooseLayoutDeployment` and the `Unregister packaged host`
  step in CI. A name wildcard alone can match a current-user package from another publisher that
  happens to share the prefix, and the documented command would have unregistered it.
- The packaged tier's lock-path set now snapshots the layout's canonical spellings once and
  crosses that snapshot with the algorithm versions, instead of recomputing them inside the
  cross. Canonicalisation consults the filesystem, so passing it as the cross's collection
  selector re-asked per version; a layout deleted midway made the later versions contribute only
  the textual spelling, producing a ragged cross rather than the complete one the lock set is
  documented to be. Exclusion itself was never at risk — one candidate spelling is derived by
  string handling alone and so appears whatever the directory's state, meaning any two sets for
  one layout still overlap — but the set otherwise depended on when during its own construction
  the filesystem happened to be asked.
- The orphaned-host sweep now also requires a candidate's launching process to be gone before it
  will kill it. Admission proves only that no other *participant* in the lease protocol is live,
  which is strictly weaker than "nothing is live": a run started from a revision predating the
  lease writes no lease, so it is invisible to admission, and the sweep would then find its
  perfectly healthy host sharing our image path and matching every other rule. No handshake can
  close that, because the other side is already running code that does not implement it. A host
  is started as a direct child of the run that owns it, so launcher liveness is a fact about the
  process table rather than about any file this protocol writes, and it is therefore decidable
  for a non-participant. Both conditions are kept: the launcher check alone would admit killing
  a host whose own run exited but which a sibling is still driving.
- Ownership comparison of two install paths is now case-exact whenever both resolve, which is
  deliberately stricter than identity derivation. Derivation lowercases, so under a
  case-sensitive parent directory — which `fsutil file setCaseSensitiveInfo` and WSL both
  enable — `Repo` and `repo` derive one package name. That collision alone is survivable, but
  the ownership check canonicalised the same way, so a registration belonging to one checkout
  was judged to be the other's own and unregistered while it was still running. The final-path
  query reports a directory's on-disk case whatever case it is asked with, so comparing the
  resolved spellings exactly still treats two spellings of one directory as equal while
  correctly separating two directories, turning a silent eviction into the conflict refusal the
  deployment already reports. Two paths are only judged the same directory when the filesystem
  confirms both spellings; see the fail-closed note below for why an unresolvable path proves
  nothing here.
- The E2E orphan sweep applies the same rule to executables, in both the kill predicate and the
  claim key. Two checkouts differing only in case hold two different host binaries, but the
  predicate folded case and so judged one checkout's live host to be the other's own image, and
  the gate and lease key folded case and so put two unrelated runs in one claim namespace. Both
  now preserve the resolved spelling, so the two stop sharing a startup gate and stop reading
  each other's lease as a sibling. Unresolved paths are still folded, where the spelling is the
  caller's own, and an unresolved candidate is no longer matched against a resolved image at
  all — declining costs a skipped sweep, which is the harmless half of that predicate's error
  space.
- The E2E teardown no longer spawns a `winapp.exe` per UI test to invoke a verb the installed CLI
  may not have. Cooperative UI turns landed whole in winappCli#767, so a build without `ui yield`
  has no turn to release and the handoff could only exit on an unknown verb. The verb is now
  probed once per test process with `winapp ui yield --help` and cached, and the yield is skipped
  when it is absent. `--help` is the probe rather than a trial yield because a yield exits
  non-zero both for "no such verb" and for "verb present, no workflow id reached me", and caching
  the second as the first would disable continuity for the rest of the run precisely when the
  wiring it exists to exercise had broken. The strict switch is unchanged: with
  `REACTOR_E2E_REQUIRE_UI_YIELD` set, a missing verb is still a failure rather than a skip.
- The E2E orphan sweep can no longer kill a process that merely inherited a doomed one's process
  id. Every candidate was classified from a snapshot and killed afterwards by id, but the objects
  `Process.GetProcessesByName` returns hold no handle, so the kill re-opened the id: a host that
  exited in between, and whose id Windows then reassigned, meant terminating a stranger. The
  sweep now pins a handle to each process before reading anything about it, which keeps the id
  reserved for as long as the decision is in flight, and a candidate that cannot be pinned is
  excluded rather than killed on an id that no longer proves anything — the same "never act on
  don't-know" rule the path and session checks already follow, at a cost of one stale process.
- The E2E assembly declares `DoNotParallelize`. Its tests share one desktop, one winapp workflow
  id and one process-wide invocation counter, so running them concurrently would let a headless
  test release the UI turn a neighbour was mid-interaction on, and let the wiring probe's real
  `ui yield` release someone else's turn. MSTest is sequential by default, so nothing changes
  today; the declaration exists so a `.runsettings` or a `--parallel` cannot flip that assumption
  silently, since the resulting failures would be indistinguishable from ordinary UI flake.
- A failed E2E session bootstrap no longer leaves a half-published session behind. The host
  process, the winapp wrapper and the UIA reader were assigned to statics as each was built, but
  the reuse path keys on the wrapper alone, so a throw between the two - a `COMException` out of
  the reader, say, which the narrow `WinAppException`/`TimeoutException` filter did not even
  catch - left the next test class incrementing the ref count on a session whose reader was never
  built, then failing on a null field far from the cause. Publication now happens only once all
  three have been constructed, and a launch abandoned by a failure is killed rather than dropped:
  nothing else would ever have reaped it, and while it lived it held the liveness lease that
  defers the orphan sweep of every concurrent run of the checkout.
- A storage fault that stops the startup gate being addressed is now reported as itself rather
  than as contention. Setup failure and a genuinely held gate were both a `null` return, so an
  unwritable claim directory spent the full timeout and then blamed a competing run that never
  existed, discarding the storage error that was the only actionable fact. The same applies to
  the gate file itself: only a sharing or lock violation establishes another holder, so an ACL
  denial or a directory occupying the gate's name is now reported as the fault it is.
- Two install paths are the same directory only when the filesystem confirms both spellings.
  Where neither path resolved, the comparison fell back to a case-insensitive string match, and
  the previous release note justified that by saying both spellings are then the caller's own.
  That claim was wrong: every production caller is a destructive ownership check, and each turns
  a match into an unregistration. So an unresolvable recorded path that merely looked like ours
  proved ownership of a registration that might belong to another checkout - and the paths most
  likely to be unresolvable are exactly the foreign ones, since this run's own layout is the one
  guaranteed to exist. The comparison now fails closed unless both sides resolve, which costs a
  reported conflict the caller can act on in place of a silent eviction it cannot.
- A killed `winapp.exe` is now waited for. `Process.Kill` only requests termination, and every
  caller of the timeout reaper returned or threw the instant it came back, so the next test's
  first `winapp ui` call raced a child that still held the UI turn - the orphan symptom the
  reaper's own warning describes, reached through success rather than failure. It now waits a
  bounded five seconds and reports a process that outlives that, which is one stuck in the kernel
  where a further kill would not help either.
- The cleanup tests' own reaper no longer re-opens a bare process id. They asserted on a probe by
  id after the `Process` that started it had been disposed, so between the assertion and the kill
  Windows was free to reassign that id and the helper could have reported on, or terminated, an
  unrelated process - the same defect the orphan sweep was fixed for, reintroduced in the test
  infrastructure that exists to check it. The helper now opens and holds a handle for the whole
  decision. This one is deliberately not backed by a new test: the window it closes needs Windows
  to actually recycle an id, which will not happen inside a run, so any test written for it would
  pass identically with the fix removed.
- Session statics are published only after the bootstrap has nothing left that can throw. The
  three fields were assigned before the launch was logged, so a failing write to a redirected or
  closed stdout would have left a session visible to the next test class with its process already
  killed - a narrower instance of the half-published session above, through the one statement that
  looked too inert to matter.
- A packaged-tier lock file this run cannot open is likewise no longer reported as a lock
  another run holds. The failure is recorded and raised only once it has outlasted the whole
  wait, so a genuinely transient denial — a lock left delete-pending by a third party holding it
  with delete sharing — still clears on its own within the ordinary poll. Classification is by
  Win32 error code rather than exception type, because `DirectoryNotFoundException` is an
  `IOException` and a missing lock directory is not a competing run.
- Localization extraction now converts recognized count-based singular/plural ternaries
  into ICU plural messages (spec 005 §10.4, #1131).
- Localization extraction normalizes boolean select arguments to the string keys expected
  by ICU MessageFormat when rewriting source (spec 005 §10.4, #1131).
- **Doc apps no longer hardcode a window size.** Every `docs/_pipeline/apps/*`
  launch line dropped its `width:` / `height:` arguments, so the guide teaches
  the OS-default shape introduced in #924. The screenshot harness now forwards
  `app.width` / `app.height` from each `doc-manifest.yaml` to the devtools
  preview host via the new `--width` / `--height` switches, which keeps captures
  deterministic — the manifest is now the single declaration of a doc app's
  capture size.

### Deprecated

### Removed

- **Dead `doc-manifest.yaml` fields.** `app.title`, `app.theme`,
  `screenshots[].region`, `screenshots[].theme`, `screenshots[].bounds` and the
  `snippets:` block were parsed but never read by the doc pipeline — `region:`
  alone appeared 224 times. They are removed from the schema and from all 53
  manifests. Two manifests had silently drifted from the sizes actually in
  effect (`animation`, `charting`), which is what being unread allowed.

### Fixed

- **`mur loc extract` no longer offers icon glyphs as localizable strings
  (spec 005 §10.2, #1182).** Segoe Fluent / MDL2 glyphs reach the DSL as ordinary string
  literals — `Button("\uE74D", onDelete)` — so the scanner treated them like any other bare
  string: a `.resw` key whose value is a private-use code point, and an `extract --dry-run`
  CI gate that could only be satisfied by sending that code point to translators.

  Literals whose code points are *all* in a Unicode private-use area are now skipped. The
  filter sits on the two sinks every extraction funnels through, so it covers each shape the
  scanner reads: plain literals, interpolated strings, both branches of a ternary, and the
  literal side of a `??` fallback. The test is *all*, not *any*, so a mixed string such as
  `"\uE74D Delete"` still contains prose and is still extracted, as is the text branch of
  `isOpen ? "\uE70D" : "Visible"`.

- **Window placement no longer vanishes when two app instances save at once
  (spec 063 §5).** `JsonFileStore` — the default unpackaged persistence store — merged
  its document under a per-*instance* lock and committed through a shared temp file, so
  two instances or processes saving placement concurrently each wrote a document missing
  the other's entries and the last writer won. Layouts disappeared even when the two
  windows had *different* `PersistenceId`s. Measured: with 8 concurrent writers, 1 entry
  survived.

  Writes now take a named cross-process guard, stage through a per-process temp file, and
  commit with `File.Replace`; reads grant delete sharing. Both halves matter — on Windows
  a plain `File.Move(overwrite: true)` cannot replace a file another process has open even
  when that reader grants delete sharing, so a concurrent reader could previously kill a
  write outright (silently, since writes are best-effort). This affects every existing
  unpackaged app, not only users of the new opt-in store.

- **Stale `Microsoft.WindowsAppSDK` version pins in shipped agent-kit recipes and docs
  (spec 063 §3.0).** **22 literal occurrences across 20 files** used a
  `#:package Microsoft.WindowsAppSDK@2.0.1` file-based-app header, which the 2.1.3 bump
  (spec 059) missed entirely because that shape does not match the
  `Microsoft.WindowsAppSDK" Version=` grep that spec prescribed. They had been advertising a
  version *below* the framework's own floor — an `NU1605` downgrade for anyone running them — and
  the **18 recipe files** under `skills/recipes/` and
  `plugins/reactor/skills/reactor-recipes/references/` are packed into the shipped NuGet agent
  kit, so this was user-facing rather than internal-only. All now track the pinned version, and a
  new guard (`WinAppSDKReferenceGuardTests.No_literal_SDK_pin_sits_below_the_central_pinned_version`)
  sweeps the tree for both pin shapes so the class cannot recur.

- **The DIP migration notice no longer fires for apps that declare no window
  size (spec 036 §12.1 / §12.2a).** `ReactorApp.Run` emitted the
  `[reactor] … now DIPs …` stderr line on every launch, including the size-less
  overloads the same notice recommends. It is now emitted only when the caller
  actually supplies a width or height, and a size-less call no longer consumes
  the one-shot latch.

- **Content-collapse parking for recycled ItemsView rows (issue #1213).**
  Parking collapses template content instead of the outer container and restores
  its original visibility value source on reuse. Recycled rows are excluded from
  scroll anchoring, preventing invalid-anchor and layout-cycle failures.

- **Tray icon `Click` and `RightClick` no longer fire twice per interaction
  (spec 036 §11.4, issue #1180).** Under `NOTIFYICON_VERSION_4` the shell
  forwards both the legacy mouse message and the version-4 semantic
  notification for a single physical interaction — a left click arrives as
  `WM_LBUTTONUP` *and* `NIN_SELECT`, a right click as `WM_RBUTTONUP` *and*
  `WM_CONTEXTMENU`. `TrayHiddenWindow` routed both arms of each pair, so
  `ReactorTrayIcon.Click` and `ReactorTrayIcon.RightClick` raised twice per
  click. Only the version-4 notifications are routed now. `DoubleClick` is
  unaffected: `WM_LBUTTONDBLCLK` has no version-4 counterpart, so a physical
  double click still raises `Click` once (from the first click's `NIN_SELECT`)
  followed by `DoubleClick` once.

- `ShutdownPolicy.Explicit` and `ShutdownPolicy.OnLastSurfaceClosed` now actually keep the process
  running. Reactor takes ownership of the WinUI dispatcher loop at startup
  (`Application.DispatcherShutdownMode = OnExplicitShutdown`), so the platform no longer ends the
  process on last-window-close without consulting `EvaluateShutdownPolicy`. Closing the last window
  of a tray-backed app used to exit with code 0 as if the policy were `OnPrimaryWindowClosed`.
  Ownership is unconditional, which also makes the documented issue-#647 guarantee real: under the
  default policy, closing an auxiliary window that opted out via `ExcludeFromShutdownPolicy` no
  longer ends the app even when it was the last window on screen. Apps that embed
  `ReactorHostControl` in their own `Application` are left alone. (spec 036 §6.2, issue #1204)

### Security

## [0.1.0-preview.15] — 2026-09-11

### Added

- **Binary icon sources on `WindowIcon` (spec 036 §4.1, issue #1185).**
  `WindowIcon.FromBytes(ReadOnlySpan<byte>)` takes encoded `.ico` or PNG data and
  `WindowIcon.FromRgba(ReadOnlySpan<byte>, int, int)` takes a raw straight-alpha RGBA8
  buffer, so an icon that lives in an embedded resource, a download, or a
  procedurally-drawn badge no longer has to be written to a temporary file before the
  shell can show it. Consumed by the three surfaces that need a raw `HICON`: the tray
  icon (spec 036 §11.4), the taskbar overlay (§11.2), and thumbnail-toolbar buttons
  (§11.5). Both factories copy the caller's buffer, and a multi-frame `.ico` held in
  memory has its closest frame selected the same way `LoadImageW` would from a file.
  The new `WindowIcon.Kind` (`WindowIconKind.Path` / `Resource` / `Binary`) reports which
  factory produced an icon; `IsResource` is unchanged.

  `WindowSpec.Icon` does **not** accept a binary source — `AppWindow.SetIcon` needs a
  filesystem path — and reports it as not applied, so the window falls through to the
  `Assets\AppIcon.ico` convention or its PE icon rather than showing nothing. Jump lists
  and the `TitleBar` icon default skip it for the reason they already skip a PE icon:
  they need a `Uri` or a path, and binary data is neither.

- **`REACTOR_ICON_001` — a `WindowIcon` source kind the target surface silently skips
  (spec 061, issue #1185).** Every `WindowIcon` factory type-checks against every
  icon-taking surface, but the surfaces need different primitives and quietly drop what
  they cannot use — a `Debug.WriteLine` and a missing glyph, invisible in a Release build.
  The analyzer reports `FromResource` handed to a tray icon, taskbar overlay or
  thumbnail-toolbar button (all need a raw `HICON`, which cannot come from an `ms-appx:`
  URI), and `FromBytes` / `FromRgba` handed to `WindowSpec.Icon`, `ReactorApp.Run(icon:)`
  or a jump-list entry (which need a filesystem path or a `Uri`).

  It fires only when the icon's kind is provably known at the use site — a direct factory
  call, or a write-once local whose initializer is one (including through the documented
  `UseMemo(() => WindowIcon.FromPath(...))` idiom). A conditional, field, parameter or
  method result stays silent, as does either non-binary kind on a jump-list entry, since
  packaged-versus-unpackaged is a runtime property. Reactor's own spec 036 carried the
  `FromResource`-for-a-tray-icon mistake in its worked example, which is the case for
  surfacing this in the editor.

- **Struct-typed overloads for `.Margin(...)`, `.Padding(...)` and `.CornerRadius(...)`
  (issue #1192).** All four common layout modifiers now accept their WinUI struct
  directly, matching the `.BorderThickness(Thickness)` overload that has shipped since
  #775: `.Margin(Thickness)`, `.Padding(Thickness)` and
  `.CornerRadius(CornerRadius)`. This makes the `REACTOR_POOL_001` migration a
  lift-and-shift for struct-typed writes — `.Set(fe => fe.Margin = someThickness)`
  becomes `.Margin(someThickness)` instead of forcing the value to be decomposed into
  four doubles and any struct-typed local to be re-typed. Purely additive; the `double`
  overloads keep their existing binding and stay the ergonomic default.

  Two consequences for hand-written code, both from the bare literal converting to
  `double` and to the struct alike. `.Margin(default)`, `.Padding(default)` and
  `.CornerRadius(default)` are now ambiguous (`CS0121`); `.BorderThickness(default)`
  has always behaved this way for the same reason. The parameterless target-typed
  `.Margin(new())`, `.Padding(new())` and `.CornerRadius(new())` are newly ambiguous
  too — they previously bound the `double` overload as `new double()`, i.e. zero.
  Name the type in either shape — `default(Thickness)` / `new Thickness()` for
  `.Margin` / `.Padding` / `.BorderThickness`, `default(CornerRadius)` /
  `new CornerRadius()` for `.CornerRadius` — or pass a value.

### Changed

- **Markdown list-item defaults now use `GridElement` rather than `StackElement`
  ([openclaw/openclaw-windows-node#1362](https://github.com/openclaw/openclaw-windows-node/issues/1362)).**
  `MarkdownOptions.ListItem` still receives an `Element` after default construction
  and may wrap or replace it. Callbacks that cast the default to `StackElement`
  must adapt to the Auto/Star Grid.

- **The documentation site is published per release, with a version selector (no
  product code changed).** <https://microsoft.github.io/microsoft-ui-reactor/> was
  rebuilt from the tip of `main` on every docs push, so it only ever showed unreleased
  documentation and there was no way to read the docs matching the release you were
  running. The site is now versioned with [mike](https://github.com/jimporter/mike):
  each version renders once into a `gh-pages` branch and stays byte-identical
  afterwards, a release tag publishes its version and takes the `latest` alias, and
  `main` is published separately as `main (development)`. The site root redirects to
  `latest`, and every version that is not `latest` carries a banner saying so.

  Versioning moves every page under a version directory, which would turn already
  published links into 404s, so the published site root also carries a `404.html` that
  forwards legacy unversioned paths to the same page under `latest`, preserving the
  query string and anchor — existing links such as `.../getting-started/#manual-setup`
  keep working. See
  [the release runbook](docs/contributing/release-runbook.md#versioned-documentation-site).

- **`PoolResetSetCodeFix` now fixes struct-typed `.Set(...)` writes it previously left
  alone (issue #1192).** It could only rewrite a literal `new Thickness(uniform)` or
  `new Thickness(l, t, r, b)`, so every other right-hand side — an opaque local, a
  field, a call, a ternary — was reported and left for a human. With the struct
  overloads above those values now pass straight through to the modifier. Both
  spellings of a constructor literal still decompose, including the target-typed
  `new(8)`, so `.Margin(8)` remains the output rather than `.Margin(new Thickness(8))`.
  A literal carrying an object initializer or a named argument is no longer
  decomposed: `new Thickness(8) { Left = 5 }` is `Thickness(5,8,8,8)`, so emitting
  `.Margin(8)` would have silently dropped the initializer, and the struct's parameter
  names differ from the modifier's (`Thickness(uniformLength)` against
  `Margin(uniform)`), so copying a named argument across produced `CS1739`. Both now
  ride the struct overload whole. A target-typed `new(...)` that cannot be decomposed
  is still left unfixed, because it carries no type of its own and the rewrite would
  be ambiguous.

### Deprecated

### Removed

### Fixed

- **Long Markdown list content wraps within finite available width
  ([openclaw/openclaw-windows-node#1362](https://github.com/openclaw/openclaw-windows-node/issues/1362)).**
  Default list rows now measure content in a Star column beside an Auto-sized marker
  instead of a horizontal StackPanel's infinite-width measure. Plain, formatted,
  ordered, nested, task-list and multi-block content keep their markers, spacing
  and selection, including in unified rich-text mode.

- `REACTOR_MOD_002` now covers four properties `ElementPool.CleanElement` resets that no
  diagnostic mentioned at all: `IsHitTestVisible`, `Stretch`, `StretchDirection` and `IsActive`.
  `IsHitTestVisible` was excluded on the stated grounds that no modifier existed, while
  `.IsHitTestVisible(bool)` had been in `ElementExtensions.cs` all along, and `Stretch` was
  excluded as a "Viewbox-only modifier" — a description of what the element-type gate is for
  rather than a reason to skip the property. Because an exclusion counts as a classification,
  nothing ever rechecked either claim (issue #1193).
- `ElementPool.CleanElement` now clears `IsTabStop` on every pooled element rather than only on
  `Control` receivers. WinUI 3 declares the property on `UIElement` and `ApplyModifiers` writes it
  ungated, so `.IsTabStop(false)` reaches poolable non-`Control`s — `TextBlock`, `RichTextBlock`,
  `Grid`, `StackPanel`, `Border`, `Canvas`, `Viewbox`, `Image` — and each could carry a stale tab
  stop into its next renter, making a control unexpectedly unreachable by keyboard. This is the
  same missing-reset shape as issue #985, found by the widened consistency scan (issue #1193).
- The pool ⇄ analyzer consistency invariants now scan the whole of `CleanElement` instead of
  stopping at its `switch (fe)` dispatch, so resets in the type-specific arms — the `TextBlock`
  font/text family, the `TextBox`, `Viewbox` and `ProgressRing` arms — are checked against
  `ModifierTable` for the first time. Previously a clear placed after the dispatch was invisible
  to every invariant, and #985/#950 had to relocate clears into the FE-common block to get them
  covered (issue #1193).

### Security

## [0.1.0-preview.14] — 2026-09-01

### Added

- **`REACTOR_DSL_004` — a `.WithKey(...)` that only restates what `ForEach` already
  supplies (spec 042 §5, issue #1156).** The complement to `ForEach`'s new auto-keying:
  once the factory keys `IReactorKeyed` items itself, `.WithKey(item)` and
  `.WithKey(item.Key)` inside that projection are noise. Info severity, and — like
  `REACTOR_DSL_002` — no automatic fix: a key the receiver picks up inside a called
  factory is invisible to syntax, so deleting the call cannot be proven safe to
  automate. Deliberately narrow: only those two
  spellings are reported, because they are the only ones provably equal to what the
  factory assigns. `.WithKey(item.Id)` is left alone even where `Key => Id`, since
  proving that means reading through the `Key` property body, and it is exactly how an
  author expresses a deliberate override. Silent inside `Select`, which does no keying.

- **`MinSize(double min)` and `MaxSize(double max)` (issue #1106).**
  Added fluent extension for `GridSize` to allow for defining minimum and maximum sizes. 
- **Strict validation checks for `GridSize`.**
  Validation is in place for `GridSize` throwing an exception based on the `GridUnitType` and value.

- **Per-element source mapping — `Element.CallSite` and `ReactorSourceMap.GetSource()`
  (spec 010).** Intercepted `Factories` DSL calls record the file and line they were
  written on, so a live `UIElement` created through those factories can be traced back
  to its source. Implemented with C# interceptors, generated by
  `Reactor.SourceMap.Generator`, so **no factory signature or call site changes** —
  the factory surface is unchanged, and the `params Element?[]` container factories
  (`VStack`, `Grid`, `Flex`, …) are covered, which a `[CallerLineNumber]` approach
  cannot do because C# forbids an optional parameter after `params`. Controlled by the
  `ReactorSourceMap` MSBuild property (`true` in Debug, unset in Release; opting in for
  Release embeds mapped source paths in the binary) plus the runtime
  `ReactorSourceMap.Enabled` switch, which the devtools verb sets automatically. When
  the runtime switch is off, no locations are populated; in Release, the generator is
  not loaded unless the MSBuild property is explicitly enabled.
- **`[ReactorSourceTransparent]` — attribute a thin helper to its caller, and per-argument
  source mapping for implicitly converted children (spec 010).** Two follow-ups that close
  the attribution gaps the initial source-mapping drop documented.

  Marking a static, `Element`-returning helper
  `[Microsoft.UI.Reactor.Diagnostics.ReactorSourceTransparent]` stops the generator
  stamping DSL calls inside it and instead stamps calls *to* it, so a forwarder like
  `Field(label, value)` reports each caller's own line rather than collapsing every call
  site onto one line in its body. Annotated helpers compose: the deferral walks outward
  until it reaches a caller that is not annotated. It is deliberately opt-in — for a
  `Component.Render()` body the body line is the correct answer. An annotation the
  generator cannot honour (a `private` helper, an instance method, a local function)
  reports **`REACTOR_SOURCEMAP_001`** and leaves attribution exactly as it would be
  without the attribute, so a bad annotation is never worse than none. The attribute is
  read from metadata, so libraries can annotate their own forwarders;
  `PendingFactory.Pending` now does, and its callers get a location where they
  previously got `null`.

  Separately, arguments that reach an `Element` parameter through an implicit
  user-defined conversion — `VStack("a", "b")`, via `implicit operator Element(string)` —
  are now stamped at **the argument's own line**. Those elements are built by an operator
  body inside Reactor, which interceptors structurally cannot reach (they intercept
  ordinary method calls, never operators), so they previously reported no location at
  all. Applies to any user-defined conversion to `Element`, respects first-stamp-wins,
  and never writes into a `params` array the caller owns.
- **A declarative window icon — `icon:` on `ReactorApp.Run`, plus `Run(WindowSpec, …)`
  overloads (spec 036 §4.1 and §4.3, issue #1143).** The Win32 `HICON` Windows draws in
  the window caption and Alt-Tab had no declarative route: `TitleBar(...).Icon(...)` only
  sets the app mark drawn *inside* the client area, and `WindowSpec.Icon` was unreachable
  because `ReactorApp.Run<TRoot>(...)` accepted no `WindowSpec` — leaving five lines of
  `WinRT.Interop` / `Win32Interop` in a `configure:` callback as the only route, which is
  exactly what `samples/apps/chat` and `samples/apps/demo-script-tool` both did. Both flat
  `Run` overloads now take `WindowIcon? icon` (placed after `fullScreen:` and before the
  trailing `configure:`, where it reads as one more window property), and new
  `Run<TRoot>(WindowSpec, …)` / `Run(WindowSpec, Func<…>, …)` overloads close the wider
  structural gap — min/max size, backdrop, corner style and placement persistence were all
  unreachable on the primary window too.
- **`TitleBarElement.NoIcon()` — opt out of the inherited title-bar icon (spec 036 §4.1).**
  The companion to the inheritance change below: use it where a bare title bar is the intent
  on an app that ships an icon. `.Icon(...)` still wins where a *different* mark belongs in
  the title bar than in the window caption.
- **`NavigationTransition.Entrance()` — the WinUI page-refresh motion as a first-class
  transition (spec 011 §6).** The incoming page slides up a short distance and fades in,
  mirroring WinUI's `EntranceNavigationTransitionInfo`. `EntranceTransition` is public and
  pattern-matchable like every other transition record. Prefer `Entrance()` when you mean the
  motion; `NavigationTransition.Default` is a *policy* alias meaning "whatever Reactor
  defaults to", and a call site that means the entrance animation should not silently follow a
  future change of default.
- **`TitleLarge()` and `Display()` type-ramp factories (spec 039 §17.6).** Extend the
  named-style factory set alongside `Title`/`Subtitle`/`Body`/`BodyStrong`/`BodyLarge`,
  mapping to `TitleLargeTextBlockStyle` (40px Semibold) and `DisplayTextBlockStyle`
  (68px Semibold). `CaptionTextBlockStyle` still has no style-applying factory —
  `Caption()` is a size-only preset — so reach for `.ApplyStyle()` when you need that
  style's full setters.

### Changed
- **`ForEach` keys its elements from `IReactorKeyed` items, matching the templated
  factories (spec 042 §5, issue #1156).** Spec 042 Phase 2 already defaults the key
  selector to `t => t.Key` for `ListView<T>` / `GridView<T>` / `LazyVStack<T>` /
  `LazyHStack<T>`; `ForEach` was left off that list, so the *same* `T` auto-keyed through
  `ListView` but not through the hand-built path — and `REACTOR_DSL_001` then demanded a
  key the author had no reason to think was missing. `ForEach` now fills a null key the
  same way, so those lists take `ChildReconciler`'s keyed path — the difference between
  moving a row and re-mounting it. **An explicit key still wins**, so `.WithKey(item.Id)`
  or any deliberate override is untouched. The interface test is hoisted to a one-time
  per-`T` static, so the per-item cost is a branch on a cached bool rather than a type
  test that would box a struct `T` on every row. `REACTOR_DSL_001` no longer fires on a
  `ForEach` over `IReactorKeyed` items, since there is nothing left to add — it still
  fires for `Select`, which does no keying. Nothing is auto-keyed for items *without*
  identity: an index key is the position, so it would reproduce positional matching while
  forcing the LIS path, and sibling `ForEach` groups flatten into one parent, so `"0"`,
  `"1"`, … would collide across them and trip the duplicate-key bailout.
- **`GridSize` Allow for min and max size (issue 1106).**
  Changed the base constructor to `GridSize(double value, GridUnitType type, double? min = null, double? max = null)` to accomodate passing in the min and max value for `GridSize`. This will be passed on to WinUI's `ColumnDefinition` or `RowDefinition`. The old constructor is still valid but has no way of passing in min and max values.
- **`GridSize` String value checks.**
  The new constructor for `GridSize` rejects invalid values when the string constructor is used. For example, `new GridDefinition(["This is not a grid"], ["*"])` now fails with a `FormatException`.  
- **The `with { ... }` construct returns `CS0200`.**
  To allow for reliable validation the only path to initialize the record is the constructor. This also means that something like `var grid2 = grid1 with { Size = -1 }` would succeed in the past but fail now. This is the desired behavior as the old way led to potential unrendered content.

- **`TitleBar(...)` inherits the window's icon when it declares none (spec 036 §4.1).**
  Previously a title bar with no `.Icon(...)` rendered no icon, so apps that already set a
  window icon had to restate it. It now shows `WindowSpec.Icon` when declared, otherwise the
  `Assets\AppIcon.ico` convention beside the app. An icon that exists *only* as an
  executable PE resource (`<ApplicationIcon>`) is not inherited — that stage of the window's
  own icon chain yields a raw `HICON` with no path, and a XAML `IconSource` needs an image
  source — and an embedded window never receives a window icon, so it has none to inherit.
  **An app that ships an icon and deliberately wants a bare title bar should add the new
  `.NoIcon()` to preserve its previous appearance;** apps that set `.Icon(...)` explicitly
  are unaffected.
- **`NavigationTransition.Default` is now the entrance motion, not a slide from the right
  (spec 011 §6, issue #1144).** A WinUI `Frame` navigated with no `NavigationTransitionInfo`
  plays `EntranceNavigationTransitionInfo`, so a Reactor app now animates like its WinUI XAML
  counterpart out of the box. Slide-from-right is the iOS `UINavigationController`
  convention; an earlier revision of spec 011 described it as the "platform default", which
  was wrong for Windows. Apps that want the old motion can ask for
  `NavigationTransition.Slide(SlideDirection.FromRight)` explicitly.
- **`NavigationTransition.Slide()` defaults to `FromBottom` and follows WinUI's motion
  specification (spec 011 §6).** The parameterless call was previously a 250 ms horizontal
  slide; it is now WinUI's vertical slide. **Passing any of `duration`, `distance`, or
  `easing` opts out of the WinUI specification** and back into Reactor's customizable
  simultaneous slide — so `Slide(duration: …)` is not "the WinUI slide but slower", it is a
  structurally different animation. `SlideDirection.FromTop` is Reactor-only and always takes
  the custom path. `NavigationTransition.Spring(...)` keeps its horizontal `FromRight`
  default: it is a Reactor extension with no WinUI counterpart.
- **`DrillIn()` follows WinUI's scale, timing, and opacity staging (spec 011 §6).** Passing an
  explicit `duration` keeps Reactor's older symmetric behavior.
- **`NavigationView` forwards its recommended transition through `WithNavigation` (spec 011
  §6).** Pane navigation uses the entrance motion and top navigation slides horizontally
  according to the selected item's position, matching WinUI. When WinUI supplies no
  recommendation, the host's own `Transition` still applies.
- **`NavigationTransition.Connected()`'s unimplemented stub falls back to the entrance
  motion rather than a slide (spec 011 §6).** Shared-element animation is still deferred; the
  previous fallback constructed a default `SlideTransition`, which silently became a 600 ms
  vertical slide once `Slide` adopted WinUI's specification.
- **`.ApplyStyle()` reports an unresolved style key instead of throwing (spec 044 §6.1).**
  A missing key — or one that resolves to something that is not a `Style` — previously threw
  out of the mount action, which `Reconciler.ApplyModifiers` invokes unguarded, failing the
  whole render over an authoring typo. The element now keeps its default appearance and the
  key is named in a warning on the `Microsoft-UI-Reactor` ETW provider (`Keywords.Errors`),
  emitted once per distinct key — until a few hundred distinct keys have been reported, past
  which de-duplication stops and every miss warns again rather than going silent. Overlong
  keys are never de-duplicated and are truncated on the payload. Note that a NativeAOT app
  emits no ETW at all unless it sets `EventSourceSupport=true`.
- **`DiagnosticLog.Warning` is release-visible (spec 044 §6.1).** It previously only called a
  `[Conditional("DEBUG")]` mirror, so every warning routed through it — backdrop fallback,
  `SizeToContent` on a maximized window, and now unresolved style keys — was silently
  discarded in shipped apps. It now emits ETW like its `SwallowedError` / `HResultFailed`
  siblings.
- **`dotnet new reactorapp` references the latest Windows App SDK at scaffold time (spec 022,
  PR #1096).** The template pinned whatever Windows App SDK version was current when the
  template package was built, so a scaffold from an older `ProjectTemplates` package started
  life on a stale runtime. It now resolves the newest release through a templating
  `add-reference` post-action, so the generated app is current without reinstalling the
  template. The framework reference itself is still stamped at pack time (see the release
  runbook) — the conditional-section support needed to float it the same way is not yet
  available in the SDK ([dotnet/sdk#55927](https://github.com/dotnet/sdk/issues/55927)).

### Deprecated

### Removed

### Fixed

- **`REACTOR_DSL_001` no longer false-positives on a non-Reactor `ForEach`, and the
  guide's list samples are keyed (spec 042 Q2, issue #1156).** Follow-up to #1157, which
  widened the rule from `Select(...)` to Reactor's `ForEach(items, item => …)`. Three
  gaps remained. The `ForEach` arm matched on receiver *shape* alone, so a bare
  `ForEach(items, lambda)` from any other `using static` — same shape, element-typed, in
  a layout-child slot — raised a warning that `TreatWarningsAsErrors` turns into a build
  break; it now confirms the callee's namespace through the semantic model, after every
  cheap syntactic gate, and `REACTOR_DSL_002` shares that one helper so the two rules
  cannot drift into disagreeing about what a Reactor projection is. An explicitly generic
  `ForEach<T>(...)` was skipped entirely, because the name extraction handled
  `IdentifierNameSyntax` but not `GenericNameSyntax`. And the 10 guide pages whose
  snippets #1157 keyed were never regenerated, so the published docs still taught the
  unkeyed `ForEach` the rule now flags — nothing in CI covers that today (see #1052).

- **`D3Color.ToRgb()` / `ToString()` no longer emit malformed CSS on comma-decimal locales
  (issue #1159).** The `double` opacity was interpolated with the ambient culture, so
  `rgba(...)` — a machine-readable format — came out as `rgba(128, 64, 32, 0,5)` on nl-NL,
  de-DE, fr-FR, pt-BR and friends. Because `Parse` has always read invariant, that stray
  comma also broke the round-trip in a silent way: `Parse` saw five components instead of
  four and read the opacity from `"0"`, turning a half-transparent color fully transparent
  rather than throwing. Both arms now format with `CultureInfo.InvariantCulture`, matching
  `PathBuilder.F()` elsewhere in the same D3 port. Two `mur` sites had the same defect and
  are fixed alongside: the `mur loc status` coverage column (`100,0%`), and the similarity
  score in `mur check` suggestion evidence (`similarity 0,95`), which is printed to stdout
  *and* written into the structured trace. Output on en-US hosts is unchanged,
  which is exactly why CI — whose runner is en-US — was structurally blind to this. The
  regression guards are `[CulturedFact(new[] { "nl-NL" })]`, which pins the culture per test
  case and therefore bites on the en-US CI runner too; `REACTOR_TESTS_CULTURE` additionally
  re-runs the whole suite under another locale to find the tests nobody thought to pin (see
  [`TESTING.md`](TESTING.md)). Deliberately *not* changed: the user-facing formatting seams
  — `CellRenderers.FormatValue`, `ColumnHelpers.FormatWithSpec`, `Editors.Combo`'s label
  projection and `ChartSummarizer.FormatValue` — stay on the current culture, because a grid
  cell, a choice label and a screen-reader summary are text a person reads: a Dutch user
  should see `1,5`. Each of those now carries a comma-decimal test that fails if it is ever
  "hardened" to invariant, which an en-US-pinned assertion cannot detect.

- **A fully-skipped selftest fixture is no longer reported as PASSED (issue #1061).**
  `Harness.Skip` emits `ok <name> # SKIP <reason>`, and `SelfTestBatch.ParseTap` treated any
  `ok ` line as proof the fixture had asserted something — satisfying the very flag that exists
  to catch a fixture that asserted nothing. A fixture whose *only* TAP output was a skip
  therefore reported green, indistinguishable from one that ran and passed. Selftests now carry
  a genuine third verdict on both sides of the TAP boundary: the Host counts checks and skips,
  paints a fully-skipped fixture amber, and emits `# Fully skipped fixture:` plus a
  `# Total skipped fixtures: N` trailer and a `# Skipped fixture list:` roll-up (all after
  `# Total failures:`, so the #978/#988 abort discriminator is unchanged) for raw-TAP consumers
  such as the NativeAOT job; the MSTest
  wrapper parses the `# SKIP` directive and reports such fixtures as **Skipped**
  (`Assert.Inconclusive`) with their reasons, publishing the full skipped-check inventory —
  including partial skips — to the job summary. Simply not setting the flag would have been
  wrong: it turns `CenterOnCurrent_UsesCursorMonitor` and `CornerStyle_Apply` red on exactly the
  non-interactive and Windows 10 machines their skips were added to accommodate. No fixture
  changed; those two change *verdict* (PASSED → SKIPPED) on the affected machines, which is the
  evidence the fix landed in the right layer. A dedicated fixture,
  `SelfTestVerdict_OnlySkips_PositiveControl`, asserts nothing on purpose so the SKIPPED verdict
  has an end-to-end positive control on every run — the Host half of the mechanism lives in a
  project no test can reference, so a fabricated TAP stream cannot reach it.

- **`.ConnectedAnimation(key)` now actually plays across a replaced subtree (PR #1124).**
  The list-to-detail shape every hero animation uses never animated: `Mount()` resolved the
  key against `ConnectedAnimationService` immediately, but the reconciler mounts a
  replacement *before* unmounting what it replaces — `ChildReconciler` calls `Mount(newEl)`,
  then `ReplaceChildWithExitTransition`, which unmounts the old control and runs
  `PrepareToAnimate`. The lookup therefore ran before the snapshot existed, returned `null`,
  and the animation was dropped in silence; the destination simply appeared at its final
  position, which is why the *settled* state looked correct and the bug hid. Resolution now
  happens in `FlushConnectedAnimations`, after the whole pass, so visit order no longer
  matters. Deliberately **not** included: withdrawing the unclaimed snapshots Reactor
  prepares for every outgoing keyed sibling (it cannot know which one was activated).
  `ConnectedAnimation.Cancel()` at flush time crashes the process with `0xC0000005` inside
  `Microsoft.UI.Xaml.dll`, because by then the source has been unmounted and returned to
  `ElementPool`, so the animation holds an already-reset visual. The ~1s of ghosting from
  unclaimed snapshots remains.

- **A controlled `SelectedIndex` that WinUI cannot honor no longer eats the user's next real
  selection (issue #1090, PRs #1091 and #1097).** Echo suppression arms one token per
  *expected* change event, and the controlled write was gated only on drift
  (`control != requested`). That is not sufficient: **WinUI will not honor a selection past
  the end of its `ItemsSource`** — the property stays put, no `SelectionChanged` is raised,
  and the armed token strands, later swallowing a genuine selection. The common trigger is
  an items array still empty on mount while its data loads, which is idiomatic for
  `UseState<T[]>([])` plus a fetch: two clamped writes arm two tokens, the single coalesced
  materialization event consumes one, and the leftover eats the first real click. The
  signature is a suppress counter that never returns to 0 after startup. The guard is
  reachability, not emptiness — an index past the end of a *short non-empty* source has the
  same defect, and on the typed path additionally throws `ArgumentException` from the setter
  rather than merely swallowing an event. `-1` stays always-reachable: it is the spec-050
  force-clear sentinel and is meaningful against any source. The rule is centralized in
  `SelectionWriteGuard` and covers the untyped `ListView` / `GridView` handlers plus the
  typed/templated lifecycle path (Mount and Update × `ListView` / `GridView` / `FlipView`)
  that the first fix missed.

- **Legacy text-node `TreeView` renders under NativeAOT (PR #1108).** Node text goes through
  a classic `{Binding}` that hops `TreeViewNode.Content` (native WinRT) →
  `TreeViewNodeData.Content` (a *managed* record property). That managed hop runs through
  CsWinRT's reflection-based `ICustomPropertyProvider`, which trimming removes — so the
  `TextBlock` rendered empty **with no build-time warning**, because the reflection crosses
  the WinRT ABI where the IL trim analyzers cannot see it (the publish reports zero
  IL2xxx/IL3xxx). `TreeViewNodeData` now carries `[WinRT.GeneratedBindableCustomProperty]`
  so CsWinRT emits strongly-typed binding metadata; no public API surface is added. Scoped to
  `"Content"` deliberately — it is the only member the template binds, and the unscoped
  overload also emits an accessor for the `[Obsolete]` `ContentElement`, which fails the
  warnings-as-errors Release build with `CS0618`. This retires an unexplained
  `DefaultAotSkipPatterns` entry: `ControlUpdate_Collections` was skipped under AOT as a
  *"control-collection assertion still under investigation"* and was this bug all along, so
  it now guards the fix.

- **Devtools `properties` / `setProperty` find DependencyProperties again (issue #1109).**
  Discovery went exclusively through `Type.GetField` / `Type.GetFields`, but CsWinRT projects
  WinUI `DependencyProperty` statics as static **properties**, not fields — `typeof(Button)`
  exposes 0 DP-typed static fields and 112 DP-typed static properties, and `Grid.RowProperty`
  exists only as a property. Every lookup on every element therefore returned
  `{"count":0,"properties":[]}`, and a by-name lookup always failed. Both member kinds are now
  resolved, **fields first** so C#-authored DPs (Reactor's own, and third-party controls,
  which really are fields) are unchanged, deduped on the trimmed name. Because reading a
  property executes a getter, a failing static initializer or WinRT activation maps to "not
  found" rather than escaping through the MCP transport, and a write-only DP-typed static is
  skipped before `GetValue(null)` throws. Under NativeAOT the metadata is trimmed away and the
  lookups still come back empty — previously indistinguishable from an element that genuinely
  has no DPs — so the tool now **detects an AOT build and says so**, naming the fix, instead
  of returning the same message it gives for a typo.

- **The window-icon fallbacks work (issue #1143).** Two defects surfaced while verifying the
  new `icon:` parameter above. The executable-icon fallback had been dead code since it was
  written: it called `LoadImageW` with `LR_LOADFROMFILE` against `Environment.ProcessPath`,
  but that flag reads standalone image files and returns 0 for every `.exe` — measured against
  `C:\Windows\explorer.exe`, which demonstrably has an icon and still yielded 0 while
  `ExtractIconExW` on the same binary returned a valid handle. It now uses `ExtractIconExW`,
  which is why apps setting `<ApplicationIcon>` reported `ICON_BIG=0 ICON_SMALL=0 class
  HICON=0`. Separately, `WindowIcon.FromResource` did not work in a packaged app — the case it
  exists for: `AppWindow.SetIcon` wants a filesystem path, and handed an `ms-appx:` URI inside
  an MSIX process it does not fault, it silently applies a *default* icon. `WindowIcon.Apply`
  now maps `ms-appx:` onto a path under `AppContext.BaseDirectory` and reports failure when
  that names no file, so the fallback runs instead of locking in a blank icon. Worth knowing
  for anyone re-measuring this: in the **unpackaged** selftest host `ms-appx:` happens to map
  to the executable directory, so the URI form looks fine there; inside two real MSIX
  processes it produced the *same shared handle* while path forms produced distinct real ones.

- **An installed `mur` is no longer frozen at the version you first bootstrapped, and
  `mur check` runs (PR #1130).** Two independent packaging bugs, each invisible from a dev
  machine because the local path worked and only the shipped path was broken.
  `dotnet pack src/Reactor.Cli` ran without `-p:Version`, so every commit packed as `1.0.0`;
  `bootstrap.ps1` detects an existing install and calls `dotnet tool update`, which compared
  `1.0.0` to `1.0.0` and **no-opped with exit 0**. Since the only guard was the exit code,
  bootstrap printed success while leaving the old binary in place — and `mur upgrade`
  explicitly disclaims updating the tool itself and refers you back to `bootstrap.ps1`, so
  both documented refresh paths dead-ended. Packing now stamps a per-run version pinned on
  install, and bootstrap compares the SHA in `mur --version` against `HEAD` and fails loudly
  with remediation steps, because an exit-code check structurally cannot detect a no-op —
  which is what let this drift for months. Second, `Reactor.Cli` referenced Roslyn with
  `PrivateAssets="all"` — correct for an *analyzer* project, wrong for a `PackAsTool` global
  tool — so `Microsoft.CodeAnalysis{,.CSharp}.dll` were excluded from the shipped payload and
  every installed `mur check` threw `FileNotFoundException` at startup. The CLI does not just
  compile against Roslyn, it executes it.

- **`mur loc` and `mur docs` help output names `mur`, not `duct` (PR #1129).** Every
  `mur loc <sub> --help` and `mur docs --help` printed usage lines and unknown-command errors
  for `duct loc …` / `duct docs …` — a command name that does not exist — left over from the
  Duct → Reactor rename. Live docs describing the current CLI surface are corrected alongside;
  the historical record is deliberately untouched.

- **A project scaffolded from the template runs in Visual Studio 26 (issue #1084).** The
  template's `launchSettings.json` carried comments as repeated single-line `"//"` keys.
  Visual Studio 26 refuses to launch a project with that shape, so a freshly created app built
  but would not run, and the comments are now consolidated into a single array of strings
  under one `"//"` key — which also removes the duplicate JSON keys the old form relied on.

### Security

## [0.1.0-preview.13] — 2026-08-04

### Added

- **`TabView.FillContentArea` — opt-in full-height tab body (issue #914).**
  WinUI's `DefaultTabViewStyle` sets `VerticalAlignment="Top"` on the `TabView`
  control itself, so the `*` content row in its template never receives leftover
  space and tab content collapses to its natural height instead of filling the
  tab body. Reactor keeps the WinUI default; set
  `TabView([...]) with { FillContentArea = true }` or call `.FillContentArea()`
  to stretch the control so its content area fills the available space. An
  explicit `.VAlign(...)` on the `TabView` element still wins. Apps working
  around this with `UseWindowSize()` + `.MinHeight(...)` (including the Windows
  App SDK `reactor-tabview` template) can drop that workaround.

- **`NavigationView` pane-open change notification (issue #916).**
  `NavigationViewElement.OnPaneOpenChanged` plus the `.PaneOpenChanged(handler)`
  and paired `.IsPaneOpen(value, handler)` fluents report every `IsPaneOpen`
  change on the realized control, so pane state can be driven from component
  state. `SplitViewElement` gains the matching `.IsPaneOpen(value, handler)`
  overload. `ControlDescriptor.Immediate` now accepts a `null` `loadedHook` for
  DP observations that have no template part to walk.

- **Declarative title-bar height (issue #917).** `WindowSpec.TitleBarHeight` and
  `TitleBar(...).Tall()` / `.HeightOption(WindowTitleBarHeight)` ask for the tall
  (48 DIP) caption used whenever the title bar hosts navigation chrome. Sets both
  the system caption (`AppWindow.TitleBar.PreferredHeightOption`) and the WinUI
  title-bar control's own height — the control does not follow the caption, so
  raising one alone leaves them disagreeing. Applied after Reactor's own
  content-extension flip, so there is no ordering hazard and the native setter
  cannot throw `ERROR_INVALID_STATE`. An explicit `.Height(...)` wins over the
  implied 48, and an explicit `WindowSpec.TitleBarHeight` wins over the element's
  declaration.

- **`NavigationView` declarative surface completed (issue #915).** The element
  now covers the control without escape hatches: `IsBackButtonVisible`,
  `IsPaneToggleButtonVisible`, `IsPaneVisible`, `AlwaysShowHeader`,
  `IsTitleBarAutoPaddingEnabled`, `SelectionFollowsFocus`, `OverflowLabelMode`,
  `ShoulderNavigationEnabled` and `CompactPaneLength`; the `PaneHeader` and
  `ContentOverlay` slots; a `FooterMenuItems` list reconciled like `MenuItems`;
  and the `OnSettingsSelected`, `OnItemInvoked`, `OnDisplayModeChanged`,
  `OnItemExpanding` and `OnItemCollapsed` callbacks with matching
  `.SettingsSelected()` / `.ItemInvoked()` / `.DisplayModeChanged()` /
  `.ItemExpanding()` / `.ItemCollapsed()` fluents. A new
  `NavigationViewElement.SettingsTag` sentinel lets `SelectedTag` select the
  built-in settings item, and `.WithNavigation()` now routes it.

- **ToolTip positioning is declarative (spec 002 §1.6).** `.ToolTipPlacement(mode)`
  and `.ToolTipPlacementTarget(elementRef)` expose the two `ToolTipService`
  attached properties that previously had no modifier, so positioning a tooltip
  no longer needs a `.Set(fe => ToolTipService.SetPlacement(fe, …))` escape hatch.
  Paired overloads `.ToolTip(text, placement)` and
  `.WithToolTip(element, placement)` cover the common case in one call. The
  placement target rides the same deferred reference-edge machinery as the
  XYFocus refs, so the target does not have to mount first. This completes the
  `ToolTipService` surface — §1.6 now reads 7/7 exposed. (WinUI has no tooltip
  show/hide delay knobs; `InitialShowDelay`/`BetweenShowDelay` are WPF-only.)

- **`REACTOR_POOL_001` now covers attached-property writes (spec 060 §3.1).**
  The rule previously matched only assignment-shaped `.Set` writes
  (`.Set(fe => fe.Margin = ...)`), so an attached-property write — a static call
  such as `.Set(fe => AutomationProperties.SetName(fe, "Save"))` — was
  structurally invisible to it. `ElementPool.CleanElement` clears 29 further
  attached properties across `AutomationProperties`, `FlexPanel`,
  `ToolTipService` and `TitleBar.IsDragRegion`, all of which are silently
  discarded on pool reuse, so the rule's subject matter grows from 12 properties
  to 41. **Consumer builds that were clean may start reporting
  `REACTOR_POOL_001` on upgrade**; each report is a write that really is lost when
  the control is recycled. Matching is gated on the write's target being the
  lambda parameter itself and on the setter's owner resolving to the real WinUI
  (or Reactor) type, so a write to some other object — or to a lookalike type of
  the same name — stays silent. Most map 1:1 and ship a codefix
  (`AutomationProperties.SetName` → `.AutomationName(...)`,
  `ToolTipService.SetToolTip` → `.ToolTip(...)`,
  `TitleBar.SetIsDragRegion` → `.IsDragRegion(...)`); the rest are
  diagnostic-only because the modifier's shape differs —
  `.PositionInSet(position, size)` takes two values, `.Required()` takes none,
  and every `FlexPanel.*` property funnels into one `.Flex(grow: ...)`. Attached
  owners the pool does not clear (`Canvas`, `ScrollViewer`, `Grid`) are
  unaffected.

- **`ControlDescriptor.OnUnmount` / `.WithUnmount(...)` — descriptor teardown hook
  (spec 047 §6, issue #949).** The engine already dispatched unmount to hand-coded
  `IElementHandler` implementations, but `DescriptorHandler` never forwarded it, so
  descriptor authors had no teardown seam at all. A descriptor can now declare
  `.WithUnmount((in UnmountContext ctx, TControl c) => ...)` to invalidate
  control-scoped state the pool reset contract cannot see — a pending deferred
  write, a one-shot lifecycle subscription, a disposable. It is not for event
  trampolines, which anchor to the control's lifetime by design. Declaring the hook
  makes the handler force the control's `ReactorState` into existence at mount,
  because the engine's unmount dispatch is tag-gated; without that the hook would
  fire for callback-bearing elements of a type and silently not for callback-free
  ones.

- **`IsHitTestVisible(bool)` common element modifier (issue #809).** Fills the
  last gap among the sibling boolean visual-state modifiers (`IsEnabled`,
  `IsTabStop`, `IsVisible`, `Opacity`). Opting an element out of pointer
  hit-testing — an overlay that should not swallow input, a decorative adorner —
  no longer needs the imperative `.Set(c => c.IsHitTestVisible = false)` escape
  hatch, so the write participates in the property diff and is unwound on
  removal.

- **`ReactorBinding.ShouldSuppressEcho(UIElement)` — public read-side echo
  primitive (spec 062, issue #163).** The read-side counterpart of the existing
  `WriteSuppressed` write primitive. External wrapper authors — and the
  `[WrapControlled]` source generator, which now emits this instead of the
  internal `ChangeEchoSuppressor.ShouldSuppress` — can ask whether a change
  notification is Reactor's own echo and skip it, closing the one place the
  generator emitted an internal Reactor symbol into externally generated code.

- **`REACTOR_ITEMS_002` — `ItemsView` viewBuilder must return an `ItemContainer`
  root (spec 060).** A `viewBuilder` that returns a bare `Border(...)` (or any
  non-`ItemContainer` root) trips a framework guard at runtime and renders an
  error banner instead of the list. The analyzer now catches that shape at build
  time and points at `ItemContainer(...)`.

### Changed

- **`WithNavigation` gained an optional `settingsRoute` argument (binary-breaking,
  issue #915).** Call sites can now pass a fourth argument —
  `.WithNavigation(nav, routeToTag, tagToRoute, settingsRoute)` — to route the
  built-in settings item; passing nothing keeps the previous behaviour.
  Source-compatible: existing three-argument call sites compile unchanged. But
  optional arguments are baked in at the call site, so binaries compiled against
  `v0.1.0-preview.9`–`.12` still resolve the previous three-argument form and
  would need a recompile rather than a drop-in DLL swap. No back-compat overload
  was added: the project is pre-1.0 and explicitly reserves the right to change
  the public surface between releases, and a permanent duplicate overload is a
  worse public shape than one optional argument.

- **Charting, docking, markdown and the data grid moved into
  `Microsoft.UI.Reactor.Advanced` (breaking; spec 062 §7, issue #163).** Four
  heavy subsystems — charting (and its D3 layer), docking, markdown, and
  `DataGrid<T>` — no longer ship in the core `Microsoft.UI.Reactor` package. The
  dependency direction is one-way (`Reactor.Advanced → Reactor`, enforced by a
  new architecture test), and core `Reactor.dll` drops **~0.9 MB (≈28%)** — ~3.2
  MB to ~2.3 MB in Release — so apps that don't use these subsystems ship a
  smaller core. **Apps that do use them must reference
  `Microsoft.UI.Reactor.Advanced`**, which is versioned in lock-step with the
  framework and already referenced by the scaffolded template. Namespaces are
  preserved (`Microsoft.UI.Reactor.Charting[.D3]`, `.Docking`, `.Controls`,
  `.Markdown`) and the relocated event fluents stayed in their element's own
  namespace, so type references and `using`s are unchanged. The factory entry
  points `DataGrid`, `Column`, `AutoColumns` and `Markdown` now live in
  `Microsoft.UI.Reactor.Advanced.Factories`.

- **The OS now picks the default window size.** `WindowSpec.Width` / `Height` and
  the `ReactorApp.Run(width, height)` parameters defaulted to a hardcoded
  1024x768 inherited from the pre-spec-036 `Run` signature — never a design
  decision (spec 036 only ever discussed the units, never the value). Every app
  that did not care about window size was still overriding the size Windows
  would have picked. Those defaults are now unset, so the OS chooses; passing an
  explicit width/height behaves exactly as before.

- **Icon fonts now fall back through `Segoe Fluent Icons, Segoe MDL2 Assets`.**
  The legacy Windows 10-era `"Segoe MDL2 Assets"` font is no longer used on its
  own, and the `FontIcon` / `FontIconSource` fallbacks — which previously
  hardcoded a bare `"Segoe Fluent Icons"` with no Windows 10 tail — now share one
  `IconResolver.SymbolFontFallback` stack with the rest of the framework. Font
  allocations on that path also route through `WinRTCache` instead of crossing
  the managed/WinRT boundary on every render.

### Deprecated

### Removed

### Fixed

- **`ContentDialog` content now re-renders while the dialog is open
  (issues #1069, #948).** The dialog is side-mounted — `dialog.Content` is a
  Reactor subtree owned by the dialog object, not a visual child of the
  collapsed placeholder that stands in for it in the tree — and unlike `Flyout`
  and `Popup` there was no back-reference from the placeholder to the live
  dialog. Update could therefore never reach it, so state changed from inside an
  open dialog (or from the owner while it was open) was rendered into nothing:
  the dialog kept whatever it was mounted with until it was dismissed. The
  placeholder now tracks its live dialog, and update reconciles the content in
  place — so transient state inside the dialog such as focus, scroll and caret
  survives the owner's re-renders — and syncs `Title`, the button labels,
  `DefaultButton` and the enabled flags. Three consequences of the same gap are
  fixed with it: a declared `IsOpen = false` now closes the dialog instead of
  being inert (the `ContentDialog` half of #948, and it raises `OnClosed` with
  `ContentDialogResult.None` exactly as `Popup` raises `Closed`); closing now
  unmounts the content subtree, so its `UseEffect` cleanups run instead of
  leaking on every open/close cycle; and unmounting a component while its dialog
  is open now tears the dialog down instead of leaving it on screen over a
  torn-down tree. Passing `null` for `SecondaryButtonText`/`CloseButtonText` on
  a re-render also removes that button now — previously the write was skipped,
  so an optional button could never be taken away once shown.

- **A pooled control no longer hands its previous renter's padding, background,
  border or enabled state to the next one (issue #985).**
  `Reconciler.ApplyModifiers` writes `Padding`, `CornerRadius`,
  `BorderThickness`, `BorderBrush`, `Background` and `IsEnabled` onto `Control`,
  `Border`, `Panel` and `StackPanel` receivers, but `ElementPool.CleanElement`
  only ever reset the `Border` arm. On mount there is no previous element, so no
  unset arm runs — a recycled `Button`, `ScrollViewer`, `Grid` or `VStack`
  therefore started life carrying the *local* values the last renter had set, and
  a local value outranks every `Style` setter in WinUI's dependency-property
  precedence order. `Panel.Background` was the widest hole, since `VStack` /
  `HStack` / `Grid` are all poolable. `CleanElement` now clears all six, in the
  `FrameworkElement`-common region so the pool ⇄ analyzer consistency invariants
  can see them. This is the pooling half of #952, whose fix corrected the *shape*
  of the reset (`ClearValue` instead of assigning a default) but not its absence.
  `TextBlock.Padding` — reset since #950, but from a case arm past the point the
  scanners stop reading — moved into the same region, so all four of the
  receivers `ApplyModifiers` writes `Padding` to are now covered by one chain and
  verified by the same invariants.

  User-visible fallout: those six properties are now marked `poolReset` in the
  analyzer's modifier table, so `.Set(c => c.Padding = …)` and friends report
  **`REACTOR_POOL_001` (Warning)** where they previously reported
  `REACTOR_MOD_002` (Info) — but only on a receiver `ElementPool` actually
  recycles (see the receiver-aware selection entry below); a `CheckBox` or
  `RelativePanel` keeps reporting `REACTOR_MOD_002`. The suggested fix is
  unchanged — use the fluent modifier (`.Padding(…)`) — and the provided code fix
  still applies it automatically. Projects building with `TreatWarningsAsErrors`
  may need to convert those call sites (or suppress the id) when upgrading.

- **`REACTOR_POOL_001` is no longer reported for receivers the pool does not
  recycle (issue #1051).** Rule selection was `poolReset ? POOL_001 : MOD_002`,
  decided per *property* and blind to the receiver, while the control gates it
  reports through name inheritance roots — `Control` admits every WinUI control,
  `Panel` admits every panel. `ElementPool` matches on the *exact* runtime type
  (`PoolableTypes.Contains(element.GetType())`), so the two sets never agreed:
  `.Set(cb => cb.IsEnabled = false)` on a `CheckBox`, or
  `.Set(rp => rp.Background = brush)` on a `RelativePanel`, claimed *"is reset on
  pool return"* for a control that is never pooled. `PoolResetSetAnalyzer` now
  mirrors `ElementPool.PoolableTypes` exactly and falls back to
  `REACTOR_MOD_002` (Info) outside it — the hazard those receivers really do
  have, with the same advice and the same code fix. A parity test fails the build
  if the mirror and `PoolableTypes` ever diverge in either direction. The change
  is strictly de-escalating, and it also covers the twelve properties
  (`Margin`, `Width`, `Height`, `Min`/`Max` sizes, alignments, `Opacity`,
  `AccessKey`, `IsTabStop`) that had the same over-breadth before this release,
  and the attached-property half of the rule
  (`.Set(cb => AutomationProperties.SetName(cb, "Save"))`), which reported
  `REACTOR_POOL_001` unconditionally. Both halves now resolve poolability once
  from the `.Set` lambda parameter, so a body mixing an instance write with an
  attached one cannot report two different ids for the same receiver.
  Custom subclasses (`class MyButton : Button`) report `REACTOR_MOD_002` too,
  matching the pool, which does not recycle them either.

- **Accessibility environment hooks now report the real system value on the
  first render (issue #983).** `UseReducedMotion()`, `UseHighContrast()` and
  `UseHighContrastScheme()` seeded their state inside `UseEffect`, which does
  not run until after the first render commits. Every caller therefore rendered
  its first frame against the default — `false` / `null` — and a component that
  never re-renders kept that value for its whole lifetime. All three failed in
  the one direction an accessibility hook must not: the first paint reports
  "no accommodation needed", so it animates for exactly the users who asked it
  not to. Each hook now reads its value during render (guarded so the WinRT
  settings objects are still constructed once per component) and keeps the
  effect for change notifications, plus a re-read after subscribing so a
  preference flipped in the window between the two is not missed. Matches the
  seed-then-subscribe shape the other environment hooks in `RenderContext`
  already use.

- **Reduced motion now updates while the app is running (issue #983).**
  `UseReducedMotion()` and the charting host both listened on
  `UISettings.ColorValuesChanged`, which does not fire when Windows'
  "Animation effects" toggle changes — measured with a live subscription to both
  events, it fired zero times in either direction while
  `AnimationsEnabledChanged` fired on both. Because `UISettings.AnimationsEnabled`
  still *reads back* the new value, the wrong subscription was invisible to any
  static reading: the value was correct on first render and then frozen for the
  life of the process, so a user turning animations off had to restart the app to
  be taken at their word. Both listeners now subscribe to
  `AnimationsEnabledChanged`, gated behind an `ApiInformation` probe because that
  event needs Windows 10 2004 (19041) and Reactor's minimum is 17763; on older
  builds the existing `ColorValuesChanged` re-read remains as the fallback.

- **`DataGrid<T>`'s <kbd>Shift</kbd>+<kbd>Tab</kbd> now moves focus backward
  (issue #987).** The grid's routed `KeyDown` handler captured only the raw
  `VirtualKey` and then deferred dispatch through
  `DispatcherQueue.TryEnqueue`, so the modifier state was gone by the time the
  key was handled — `Shift+Tab` was indistinguishable from `Tab` and moved
  focus *forward* in all three modes (navigation, `EditMode.Cell`, and
  `EditMode.Row`). The handler now snapshots the modifiers synchronously,
  before the deferral, into an immutable `KeyChord` that is threaded through
  the dispatch, and each of the three Tab sites gained a backward arm. Cell
  edits commit exactly what `Tab` commits and move to the previous cell,
  reopening an editor there when that cell is editable; row edits walk the
  editable ring backward and still commit nothing.

- **`TeachingTip` declared `IsOpen: true` on its first render now actually opens
  (issue #949).** The mount-time write was issued and then silently dropped: WinUI
  only holds a pending open on an *unparented* `TeachingTip` while nothing else is
  written to it, and Reactor — like XAML — fully configures a control before handing
  it to its parent, so the later prop entries, setters, content slots and common
  modifiers all discarded it. Ordering the entry last was not enough, because most of
  those writes happen outside the descriptor. `IsOpen` is now a bespoke descriptor
  entry that defers a mount-time `true` to the control's `Loaded` event, the first
  moment the tip is parented into a live tree. Post-mount edges are unchanged and
  stay edge-triggered, so a re-render carrying the same declared `true` still does
  not re-assert against a natively dismissed tip. One consequence worth knowing: a
  `.Set(t => t.IsOpen = false)` can no longer override a declared mount-time `true`,
  because the deferred write lands after the setter pass — declare the value instead.
  The gallery's "TeachingTip (Title Only)" card, which declared a tip with no
  `IsOpen` and no trigger and so could never appear, now uses the state-driven shape
  its sibling card already used.

- **DataGrid cell and row editors now take real keyboard focus (issue #976,
  spec 017 §6.7–§6.8).** Every focus API on `DataGridState<T>` moved a purely
  *logical* cell cursor and raised `StateChanged`; nothing ever called XAML
  `Focus(...)`. So opening an editor — Enter, F2, click-to-edit, or a row's Edit
  button — left the caret wherever it already was, and the user had to click or
  Tab into the editor before typing. In `EditMode.Row` it was worse: Tab moved
  the logical cursor while native focus kept walking on into the row's
  Save/Cancel buttons and then out of the grid entirely, and leaving the grid
  fires the deferred blur-commit — so Tab silently committed the row instead of
  cycling its editors. `BeginEdit`, `BeginRowEdit`, and the row-edit Tab
  traversal now arm a one-shot focus request keyed by `(RowKey, columnName)`,
  which the renderer honours by moving real focus into that editor once it is
  loaded. **Behaviour change:** in `EditMode.Row`, Tab now wraps from the last
  editor back to the first rather than reaching Save/Cancel; those stay
  reachable by pointer, and <kbd>Enter</kbd> / <kbd>Esc</kbd> are their keyboard
  equivalents.

- **Reconciler no longer swallows an element's `OnUpdateAction` (issue #976).**
  `Element.ModifiersEqual` — the shallow-skip gate — did not compare
  `OnUpdateAction`, and `ShallowEquals` does not compare callbacks, so an
  element whose only change was *gaining* an update hook compared equal to its
  predecessor, took the skip path, and the hook never ran. Both-null still
  compares equal and a cached delegate still compares equal by reference, so the
  skip rate is unchanged for everything else.

- **Unsetting a common modifier no longer permanently overrides the control's
  style (issue #952).** `Reconciler.ApplyModifiers` reset a dropped modifier by
  *assigning* the dependency property's default value (`fe.Margin =
  new Thickness(0)`, `fe.HorizontalAlignment = Stretch`, `fe.Width = NaN`, …).
  A local value outranks every `Style` setter in WinUI's dependency-property
  precedence order, so the write did not restore the styled value — it
  permanently replaced it, and the control could never get its style-provided
  value back after a single set → unset cycle. Every reset arm now calls
  `ClearValue(...)`, matching the `Unset` → `ClearValue(dp)` rule already
  documented for descriptor-backed props (and enforced there by
  `REACTOR0050`). `ElementPool.CleanElement` had the same defect on pool
  return, handing a recycled control to its next renter with local values it
  could never shed; it now clears too. Separately, `Margin` and `Padding` were
  never reset *at all* — the resolved value was seeded `m.X ?? oldM?.X`, which
  is non-null whenever the previous render supplied one, so the unset arm was
  unreachable; the previous physical value is now used only as the base for
  the BiDi inline-start/end overlay.

- **Context consumers inside a reference-stable child subtree now re-render when
  the provided value changes (issue #811).** The reconciler's skip fast-paths
  (positional, keyed prefix/suffix, the `UseMemoCellsByIndex` hint range, and the
  element-level shallow skip) short-circuited before descending into a
  structurally-unchanged child, so a `UseContext(...)` consumer behind such a skip
  kept its stale value — and its captured click handlers kept dispatching the old
  context. Every skip site now declines the skip when a consumed context changed in
  the subtree, and the subtree walk covers `SplitView` (Pane/Content) and `Viewbox`
  (Child) hosts in addition to the panel/border/content hosts.

- **`.Padding(...)` is no longer silently dropped on text (issue #950).** The
  modifier compiles on every `Element`, but the reconciler only wrote the
  resolved value to `Control`, `Border` and `StackPanel`. `TextBlock` derives
  from `FrameworkElement`, not `Control`, so `.Padding(...)`,
  `.PaddingInlineStart(...)` and `.PaddingInlineEnd(...)` on `Text(...)` /
  `TextBlock(...)` and the typography factories were discarded with no warning
  and no exception, even though `TextBlock.PaddingProperty` exists. They now
  apply. **This shifts layout in code that unknowingly relied on the no-op** —
  if a text element was authored with padding that never took effect, it will
  now take effect. The `REACTOR_MOD_003` diagnostic no longer fires for
  `.Padding(...)` on a text element, and its message now reads "Control, Border,
  StackPanel, or TextBlock". Two related repairs ship with it: dropping
  `.Padding(...)` from a re-render now actually clears the property (the reset
  branch was unreachable dead code), and the reset uses `ClearValue` rather than
  writing a local `Thickness(0)`, so a themed padding comes back instead of
  being pinned to zero.

- **Panel border-box modifiers now reach the concrete WinUI panels that declare
  them (issue #950).** `.CornerRadius(...)` now applies to `Grid`,
  `VStack`/`HStack`, and `RelativePanel`; `.Padding(...)` now also applies to
  `Grid` and `RelativePanel`. Existing code that asked for those modifiers will
  begin rendering rounded corners or inner spacing instead of remaining square
  or flush. The gate deliberately names those concrete types rather than
  `Panel`, whose other subclasses do not declare the properties. Removing
  `.CornerRadius(...)` now uses `ClearValue`, so style/theme values return
  instead of being shadowed by a local zero.

- **`Flyout(...)` no longer terminates the process when opened at its default
  placement.** Reactor's flyout elements default `Placement` to
  `FlyoutPlacementMode.Auto`, and that value was written straight onto the WinUI
  `FlyoutBase.Placement` dependency property. WinUI's show-time validator
  (`FlyoutBase::ValidateAndSetParameters`) only accepts placements `0..12`, so
  `Auto` (13) failed with `E_INVALIDARG` and the resulting stowed
  `ArgumentException` killed the app the first time the flyout was shown —
  reproducible from the gallery's Dialogs and Flyouts → Flyout page. Reactor now
  leaves the dependency property alone when the element says `Auto`, so it keeps
  its own documented default of `Top` and WinUI repositions from there. Applies
  to `Flyout(...)`, `ContentFlyout(...)` / `.WithFlyout(...)` /
  `.WithContextFlyout(...)` and `MenuItems(...)`. `CommandBarFlyout(...)` was
  affected by the same defect and is guarded by the companion fix that made it
  open from its target at all — before that it never reached the validator,
  because nothing ever showed it. Explicit placements are unaffected
  everywhere; a guarded flyout whose placement changes from an explicit value
  back to `Auto` returns to that default, rather than leaving a stale local value
  that would outrank a `Style` setter.

- **Pooled controls no longer inherit a stale tooltip (spec 002 §1.6).**
  `ElementPool.CleanElement` never cleared the `ToolTipService` attached
  properties. The in-place update path clears them on a set → unset transition,
  but a full unmount does not, so a recycled control carried the previous
  element's tooltip — and now its placement and placement target — into the next
  unrelated renter.

- **`NavigationView` pane state no longer desyncs when the control moves its own
  pane (issue #916).** `IsPaneOpen` could be written but had no change
  notification, so a light dismiss or an adaptive display-mode change on resize
  left the app's state stale — the next toggle wrote a value the control already
  held and the pane appeared to need two clicks. Wire `.IsPaneOpen(value,
  handler)` (or `.PaneOpenChanged(handler)`) to keep the two in sync.

- **Window updates no longer drop a `TitleBar(...)` element's content-extension
  inference (issue #917).** `ReactorWindow.Update` wrote
  `ExtendsContentIntoTitleBar = false` whenever the spec left it unset, silently
  undoing the inference behind a still-mounted title-bar control; an unset spec
  value now preserves it.

- **`NavigationView` no longer needs `.Set()` for its chrome (issue #915).**
  `IsBackButtonVisible` and `IsPaneToggleButtonVisible` had no declarative
  mapping, so hiding the back button or the hamburger — the usual setup when a
  `TitleBar` already owns that chrome — forced an imperative
  `.Set(nv => ...)` escape hatch that the reconciler could not diff.

- **`REACTOR_POOL_001` / `REACTOR_MOD_002` no longer offer a codefix that drops
  a repeated write (spec 060 §3.1).** Both the reported and the fixable property
  bags handed to `PoolResetSetCodeFix` are keyed by property name, but the fix
  authorized each write independently — so when a `.Set` body wrote the same
  property twice and only one of them qualified, the verdict earned by the first
  was applied to the second as well. `.Set(fe => { fe.AccessKey = "F";
  fe.AccessKey = null; })` was rewritten to `.AccessKey("F").AccessKey(null)`,
  and `ApplyModifiers` only writes a modifier value that is non-null (or clears
  when the *previous* render carried one), so the explicit clear silently stopped
  happening. A property is now fixable only when *every* occurrence of it in the
  body qualified — exact rather than conservative, since the fix is already
  all-or-nothing over the whole body. Predates the attached-property work above,
  where the same shape would have emitted a call that does not compile.

- **A `Frame` navigating to a code-only `Page` no longer kills the process.**
  Navigating to a page with no XAML backing terminated the
  process instantly with an access violation (`0xC0000005`). Because it is a
  native WinUI AV rather than a managed exception,
  `Application.UnhandledException` never fired — the process simply vanished with
  no error, no dialog and no log. `Frame.Navigate` resolves a custom navigation
  target through the XAML application object, which is a path a code-only page
  cannot satisfy; Reactor now resolves those targets itself instead of handing
  them to the framework.

- **`CommandBarFlyout(...)` now opens from its target.** The flyout was installed
  as attached-flyout *metadata* only (`FlyoutBase.SetAttachedFlyout`), which
  associates it with the element but never shows it — so a
  `CommandBarFlyout(Button("Show Commands"), primaryCommands: …)` rendered a
  button that did nothing at all. It is now wired to actually open from its
  target, which also brings it under the default-placement guard described above.

- **Keyed `ListView` / `GridView` rows no longer announce Reactor's internal row
  identity (issue #951).** Items of a keyed or data-driven list announced the
  internal row identity — `Row[0]=<key>`, degenerating to a raw GUID when the key
  selector produced one — instead of their content, so screen-reader users heard
  bookkeeping rather than the item. The keyed path no longer projects that
  identity onto the container's automation name.

- **Expanding a `DataGrid<T>` row no longer throws `InvalidCastException` (issue
  #919).** The row's root element record type flipped on expand — collapsed,
  `RenderRow` returned a bare `GridElement`; expanded, it wrapped the row in
  `FlexColumn(row, detail)`, a `FlexElement` — so the reconciler tried to reuse
  the realized `Grid` as a `FlexPanel` and threw
  `Unable to cast 'Microsoft.UI.Xaml.Controls.Grid' to
  'Microsoft.UI.Reactor.Layout.FlexPanel'`. The row root is now a stable type
  across both states.

- **Docking's accessibility focus hand-off actually moves focus.**
  The hand-off ran but left real keyboard focus where it was, so the announced
  target and the focused element disagreed after a dock operation.

- **Unpackaged launches no longer raise a first-chance WinRT exception.** Every
  unpackaged app start probed for package identity in a way that threw
  `InvalidOperationException` (`HRESULT 0x80073D54 — The process has no package
  identity`) before anything useful happened — harmless but noisy under a
  debugger and a false lead when diagnosing real startup failures. Identity is
  now detected without throwing.

### Security

## [0.1.0-preview.12] — 2026-07-14

### Added

- **`UseExternalStore<TSnapshot>` hook — first-class subscribe/getSnapshot
  interop (issue #761).** Standardizes the external-store subscription bridge
  (subscribe to change notifications, read the latest snapshot during render)
  that previously required hand-rolled `UseEffect` + `UseReducer` boilerplate.
  Re-renders only when a notification yields a snapshot the comparer treats as
  different; accepts an optional `IEqualityComparer<TSnapshot>`. `subscribe`
  must be a stable delegate and `getSnapshot` must return a cached value, per
  the same guidance React gives for `useSyncExternalStore`.
- **TitleBar drag regions — `.AutoRefreshDragRegions()` and `.IsDragRegion()`
  (spec 059).** Windows App SDK bumped 2.0.1 → 2.1.3; custom `TitleBar` content
  now auto-excludes interactive controls from the window drag region by default.
  Override per element with `.IsDragRegion(false)` (force clickable) /
  `.IsDragRegion(true)` (force draggable), and set `.AutoRefreshDragRegions()` to
  re-derive regions when content changes across renders.
- **`DockFloatingWindowClosedEventArgs.Reason` — close-reason discriminator
  for floating-window closes (spec 045 §5.3.5, issue #417).** A new
  `required DockFloatingCloseReason Reason { get; init; }` on
  `DockFloatingWindowClosedEventArgs`, with enum values `ContentClosed`
  (content is gone — safe to release per-document resources tied to
  `Content`), `MigratedToHost`, and `MigratedToFloat` (the pane is alive in
  its new dock/float position — the close is synthetic and resources must
  **not** be released). Previously every floating `Window.Closed` — including
  the synthetic close Reactor fires right after a cross-window dock-back —
  surfaced as one indistinguishable event, so consumers disposed live state
  (SwapChainPanel, Win2D, file handles) out from under a still-mounted,
  redocked page. The reason is stashed on the window holder
  (`DockFloatingTracker.SetPendingClose`) immediately before the synthetic
  `Close()` and read once by the `Closed` handler; a window with no stash
  reports `ContentClosed`. The migrated reason is scoped to the **specific**
  consumed pane (`DockDragSession.LastConsumedPane`), so a multi-pane float
  that loses one tab to a dock-back still reports `ContentClosed` for a later
  genuine close of its surviving tabs. `Reason` is intentionally `required`:
  there is exactly one internal raise site, so it can never silently default a
  migration to a wrong reason.

- **Command debouncing: `Command.DebounceMs` (issue #136).**
  Commands can declare a leading-edge debounce window via `DebounceMs` (default
  `0` = off) to absorb double-clicks without reaching for `Task.Delay`. When
  routed through `UseCommand`, the first fire is accepted and any subsequent fire
  within the window is dropped; `IsDebouncing` drives `IsEnabled = false` so the
  bound control visibly disables and then re-enables when the window elapses. For
  async commands the disabled window is the longer of the lambda's lifetime
  (`IsExecuting`) and `DebounceMs`. Debounce state lives in the `UseCommand` hook
  store, so a raw `new Command { DebounceMs = … }` bound directly (not through
  `UseCommand`) is inert. `UseCommand` now consumes a stable hook shape regardless
  of the command's sync/async/debounce shape.

- **Uniform `Command` binding across the six command buttons (issues #153, #637).**
  The typed `Command` property on `ButtonElement`, `HyperlinkButtonElement`,
  `RepeatButtonElement`, `ToggleButtonElement`, `SplitButtonElement`, and
  `ToggleSplitButtonElement` is now `public { get; init; }` on every element and
  binds uniformly: a bare `new ButtonElement(cmd.Label) { Command = cmd }` (or
  `with { Command = cmd }`) invokes `Execute`/`ExecuteAsync` on click/toggle and
  applies the command's `IsEnabled` + Description / Accelerator / AccessKey
  identically to the `Button(Command)` factory and the `.Command(cmd)` modifier —
  closing the #153 footgun where a record-init command carried metadata but never
  dispatched. Dispatch flows from the typed property through a click trampoline
  instead of a pre-baked `OnClick` closure, so each command-bound construct
  allocates less (Button ~176 → ~88 B per construct) while the #153 reconcile
  fast-path still skips re-applying an unchanged command. The `.Command(cmd)`
  modifier makes the command fully take over (clearing any conflicting click /
  toggle callback), and `ButtonElement`'s `IsDisabledFocusable` coercion is
  preserved exactly. A `DebounceMs` command now re-disables across the debounce
  window on every command button, not just via the factory path.

- **`ReactorApp.RegisterAllBuiltIns()` — opt-in bulk registration of the built-in
  control catalog (spec 048 §3.4, issue #486).** Built-in handler registration is
  now lazy — each factory registers its own control on first use — so the trimmer
  can drop controls an app never reaches. That broke the documented direct-record
  construction idiom (`new TextBlockElement(…) { … }`, the "Hot loops" pattern in
  `docs/guide/advanced.md`), which bypasses factories and so never triggers
  registration. Call `RegisterAllBuiltIns()` once at startup to register the whole
  catalog and keep that idiom working; apps that build UI exclusively through
  factories don't need it, and a trimmed/NativeAOT build that never calls it still
  drops unused controls. Relatedly, the reconciler now throws an actionable
  `InvalidOperationException` (instead of silently mounting nothing) when it meets
  an element record whose handler was never registered.

- **`Callbacks<T>` — keep delegate props out of memo comparison (issue #151).**
  An opt-in, always-equal wrapper record (`Equals` returns `true`, `GetHashCode`
  returns `0`) for the delegate (callback) portion of a component's props. Because
  `Component<TProps>.ShouldUpdate` memoizes on `!Equals(oldProps, newProps)` and
  `Action`/`Func` fields compare by reference, a parent passing freshly-allocated
  callbacks each render forced the child to re-render even when no data changed.
  Declaring `Callbacks<MyCallbacks> Cb` on the props record excludes the callbacks
  slot from equality, so only data fields drive re-renders — replacing the old
  hand-written `Equals`/`GetHashCode` workaround. The reconciler still refreshes the
  child's live `Props` on a memo-skip, so handlers reading `Props.Cb.Value.OnX` at
  dispatch time always invoke the current delegate, never a stale one.

- New optional package `Microsoft.UI.Reactor.Devtools` for the `--devtools` runtime surface (spec 051 Phase 2).

- **Hot reload: tree-wide hook-order recovery (spec 049 §5, Phase 1).**
  Editing a **non-root** component under .NET Hot Reload to add, remove,
  or reorder a hook now recovers in a single re-render instead of replacing
  that component's subtree with the render-error fallback. The reconciler,
  while inside a hot-reload pass, catches the resulting `HookOrderException`,
  resets just that child's hook state, and re-renders it once — so the edit
  applies and sibling/descendant state is preserved. Steady-state
  (non-hot-reload) rendering is byte-for-byte unchanged: the new recovery arm
  is gated on a `HotReloadService.WithinUpdatePass` filter that is only true
  during a hot-reload-triggered render. Also fixes a latent effect-cleanup
  leak where a staged `PendingCleanup` (from an effect whose deps changed in
  the same render that later threw) was not drained on context teardown.

- **Hot reload: live state migration across record/class shape changes
  (spec 049 §6, Phase 2).** Editing a record or class that a hook stores
  (`UseState` / `UseReducer` / `UseRef` / `UseMemo` / `UsePersisted`) now
  migrates the live value onto the new shape instead of resetting it. At the
  start of each hot-reload pass — before any `Render()` runs — every live
  `RenderContext` value-swaps the hook cells whose stored type the runtime
  reported as updated, copying fields by name onto a freshly-constructed
  instance (`ReactorHotReloadCopier`); fields that can't be mapped are dropped
  with a log line rather than throwing. Cycle-guarded and block-listed against
  native handles (`IntPtr` / `Compositor` / `Visual` / `UIElement`). Devtools
  hook snapshots carry a `Migrated` flag so the inspector can show which cells
  were value-swapped.

- **Hot reload: subtree migration on component-identity change (spec 049 §7,
  Phase 3).** Renaming a component type or otherwise changing its identity
  under hot reload now migrates the existing subtree onto the new component
  instance — preserving its hook state, its live `RenderContext`, and the
  underlying WinUI controls — instead of unmounting and remounting from
  scratch. Triggered from the reconciler's `!CanUpdate` boundary
  (`TryHotReloadMigrateComponent`): it constructs the new instance, copies
  fields with the same `ReactorHotReloadCopier`, transfers the render context,
  swaps the component on the node, and re-renders once into the preserved
  wrapper control. Adds a `HotReloadService.ResetAllContexts()` escape hatch
  for a forced "lose everything, remount fresh" reload when targeted migration
  misbehaves.

- **Hot reload: NativeAOT no-op gating (spec 049 §8).** All reflection-bearing
  migration branches (Phase 2 value swap, Phase 3 subtree migration, the host
  `MigrateHotReloadState` entry points) route through
  `HotReloadService.IsHotReloadLive` (= `MetadataUpdater.IsSupported &&`
  in-pass), so under NativeAOT the entire migration subsystem is statically
  dead and trims away with zero retail overhead.

- **Docking content types & reserved document area (spec 046).**
  Additive amendment to spec 045's `DockNode` algebra so apps can
  express the IDE-class document-area / tool-window-strip distinction:
  `DockGroupRole` ({ `General`, `DocumentArea`, `ToolWindowStrip` }) on
  `DockTabGroup`; `[Flags] DockSides` mask on `ToolWindow.AllowedSides`.
  `Dock(content, Center)` now prefers `DocumentArea` for documents and
  `ToolWindowStrip` for tool windows (falls back to any accepting group
  with a `DockOperationLog` diagnostic). An empty `DocumentArea`
  survives as a visible reserved well when it's the only one in the
  tree; empty split arms next to a non-empty sibling cull so split-drag
  residue collapses cleanly. Drag-drop overlay dims targets that
  reject the payload's category or violate `AllowedSides`; `PinToSide`
  validates against the mask. New public `DockLayoutOps` façade
  (`InsertPaneAtTarget` / `RemovePane` / `MovePaneToTarget` /
  `FindContainer`) for programmatic open/close that respects the new
  routing + cull rules. New `DockHostModel.Dock(content, DockTabGroup,
  target)` overload for explicit group placement. JSON round-trip for
  `role` and `allowedSides`, omitted at defaults; old layouts
  deserialize unchanged. Defaults (`Role = General` / `AllowedSides =
  All`) keep spec-045 behavior for layouts that don't opt in. Bug-fix
  swept three Scene-J regressions surfaced during manual review:
  splitter cursor tracking in 3+ child splits (pair extent now uses
  measured leading + trailing size, not the whole panel), open-doc-
  after-split losing the new doc (host invalidates the drag-modified
  shape override when `manager.Layout`'s leaf-key set changes between
  renders), and close-non-last-in-split leaving an empty arm
  (refined prune rule above).

- **Docking (spec 045).** First-class window-docking surface under
  `Microsoft.UI.Reactor.Docking`. Phase 1 shipped via a vendored WinUI.Dock
  renderer in the `Microsoft.UI.Reactor.Docking.Xaml` package; Phase 2 replaces
  it with a Reactor-native renderer using the same public surface. Covers:
  `Document` / `ToolWindow` sealed records, `DockSplit` / `DockTabGroup` /
  `DockableContent` node algebra, 15 cancellable lifecycle events on
  `DockManager`, layout-strategy hooks (`IDockLayoutStrategy`), tab tear-out
  and 9-target drop overlay, keyboard chords (Ctrl+PageUp/Down,
  Ctrl+F4/W close, Ctrl+Shift+M move, Ctrl+Tab navigator, Alt+F7 hidden-pane
  picker), per-tab pin, AOT-clean v2 JSON layout persistence with migration
  ladder, multi-display floating-window clamp, UIA live-region announcements,
  RTL + high-contrast theming, full localization routing, perf budgets,
  and `docking.list` / `docking.snapshot` / `docking.dock` MCP tools.

- **Keyed-list reconciliation & animation (spec 042).** Templated
  `ListView` / `GridView` / `FlipView` / `LazyVStack` / `LazyHStack` now
  surface incremental WinUI deltas for keyed updates — only affected
  containers animate. New `IReactorKeyed` identity convention lets
  2-arg overloads omit the key selector. Ambient `Animations.Animate(kind, () =>
  setItems(...))` propagates animation intent through inserts / moves /
  removes on both templated and hand-built keyed children (`FlexColumn` etc.).
  New `REACTOR_DSL_001` codefix and `ReactorDiagnostics` devtools dialog
  catch missing `.WithKey` and duplicate-key bailouts. Closes
  microsoft-ui-reactor#198.

- **Property & event API scrub (spec 039).** Every callback property in the
  inventory now has a matching fluent extension (`OnClick` → `.Click(handler)`,
  ~60 callbacks). Named-style helpers (`.AccentButton()`, `.SubtleButton()`,
  `.TextLink()`, InfoBar `.Informational()` / `.Success()` / `.Warning()` /
  `.Error()`). Type-ramp factories `Title` / `Subtitle` / `Body` /
  `BodyStrong` / `BodyLarge`. `Card(child)` theme-aware factory. New events:
  `CalendarView.OnSelectedDatesChanged`; `Frame.OnNavigated` /
  `OnNavigating` / `OnNavigationFailed`; `ScrollView.OnViewChanged`;
  `WebView2.OnWebMessageReceived`; `MediaPlayerElement.OnMediaOpened` /
  `OnMediaEnded` / `OnMediaFailed`; `ContentDialog.OnOpened`;
  `Image.OnImageOpened` / `OnImageFailed`; `ComboBox.OnDropDownOpened` /
  `OnDropDownClosed`; universal multi-select `OnSelectionChanged` on
  list/grid surfaces.

- **Common content-alignment and border fluents (issue #774).** New
  `.HorizontalContentAlignment(...)`, `.VerticalContentAlignment(...)`,
  `.BorderBrush(...)`, and `.BorderThickness(...)` modifiers (with
  `Thickness`-aware overloads) expose common layout/styling that previously
  required a `.Set(...)` fallback, without adding control-specific wrappers.

- **`mur check` — fast feedback with skill pointers (spec 038).** `mur
  check` is the build (same exit code as `dotnet build`) plus two
  enrichments: skill pointers for known `REACTOR_*` IDs and did-you-mean
  `→ try:` suggestions for unknown identifiers. Three suggester tiers:
  Tier-1 analyzer-ID hints, Tier-2 Roslyn semantic suggester (CS1061 /
  CS0103 / CS0117 / CS1503 / CS7036), Tier-3 precision rules anchored on
  Roslyn `ISymbol` binding (`GridSizeFactoryParensRule`,
  `GridSizePxRenameRule`, `TextBlockStyleHintRule`,
  `ThemeBackgroundSuffixRule`, `ThemeRawResourceKeyRule`,
  `ButtonOnClickFactoryMoveRule`).
  Workflow modes: default iteration mode
  suppresses cosmetic noise; `mur check --final` is an optional pre-merge
  sweep; `--strict`, `--quiet`, and `mur check -- <msbuild-args>`
  passthrough also supported. `--trace <path>` writes JSONL diagnostic
  rows; `MUR_TELEMETRY=1` opt-in logs per-suggestion telemetry locally.
  Validated end-to-end across multi-arm EC1/EC2/EC3 evals.

- **Build-time guardrail analyzer suite (spec 060).** The analyzer package now
  ships dozens of `REACTOR_*` diagnostics — the suite spans roughly 60 rules —
  that catch Reactor-specific footguns at compile time across hooks, theming,
  accessibility, keys/DSL, collections, controlled inputs, threading,
  performance, docking, navigation, animation, and lifecycle. Examples:
  `REACTOR_EVENT_001` (event wired via `.Set(+=)` re-subscribes every render —
  #763), `REACTOR_POOL_001`, `REACTOR_ITEMS_001`, `REACTOR_CTRL_001`,
  `REACTOR_THREAD_001` / `_002`, `REACTOR_STATE_001`, and the `REACTOR_DYM_*`
  did-you-mean family. Several ship codefixes; all surface through `mur check`.

- **Multi-window, tray, and shell integration (spec 036).** First-class
  `ReactorWindow` and `ReactorTrayIcon` as peers, with
  `ReactorApp.OpenWindow` / `OpenTrayIcon` / `Windows` / `TrayIcons` /
  `FindWindow` / `WindowOpened` / `WindowClosed` /
  `TrayIconOpened` / `TrayIconClosed` / `Exit` / `ShutdownPolicy`. Per-window
  DPI awareness via WM_DPICHANGED / WM_GETMINMAXINFO. Window lifecycle
  events (`Activated`, `SizeChanged`, `StateChanged`, `Closing`, `Closed`)
  with cancellable `UseClosingGuard`. New hooks: `UseDpi`, `UseWindowSize`,
  `UseBreakpoint`, `UseWindow`, `UseWindowState`, `UseIsActive`,
  `UseOpenWindow`, `UseTrayIcon`. Per-window `WindowPersistedScope`.
  Pluggable `IWindowPersistenceStore` (packaged + JSON fallback). Owned
  windows (`WindowSpec.Owner`), `TaskbarProgress`, `TaskbarOverlay`,
  thumbnail toolbars, `JumpList`, `LaunchActivation` parsing for File /
  Protocol / Toast activations. Devtools `windows.list` /
  `windows.activate` / `windows.close` / `windows.open` MCP tools.

- **Element allocation reduction (spec 034).** Bucketed `ElementModifiers`
  (~−11% bytes/tick on the 4,900-cell stress grid), direct-record-initializer
  idiom for inner cell loops (~−60% bytes/cell), and `UseMemoCells` /
  `UseMemoCellsByKey` / `UseMemoCellsByIndex` cell-level memoization with
  `REACTOR_HOOKS_007` analyzer + codefix. ReactorOptimized at 10% mutation
  reaches 17.1 Effective Refresh/s — within noise of DirectX (17.2) and
  WPF (17.9) on the stocks-grid bench.

- **Typed-arity `UseEffect` / `UseMemo` / `UseCallback` overloads (issue #688).**
  Re-introduces `d1` / `d2` / `d3` overloads for 1–3 value-typed dependencies,
  avoiding the `params object[]` allocation and per-dep boxing on the
  unchanged-deps render path while staying behaviorally identical to the `params`
  form.
- **Public echo-suppression extension point (issue #206).** Authors of custom
  value controls can route a controlled write through the stable `WriteSuppressed`
  primitive to suppress the WinUI change echo, instead of reaching into reconciler
  internals — the same mechanism Reactor's built-in value controls use.
- **Opt-in cross-container row memoization for virtualized lists (issue #327).**
  Wrapping a realized row in a keyed `Memo(key, factory)` lets the reconciler
  reuse the row's rendered subtree across container recycles when the key is
  unchanged, cutting redundant per-row reconciliation on fast scroll (see the
  `/perf` row-memoization leg, #764, for the measured win).

- **XAML/WinUI interop response (spec 033).** New `GridSize` value type
  with `Auto` / `Star(weight)` / `Px(pixels)` smart constructors and
  invariant-culture `Parse`. New `IPersistedStateScope` interface with
  `PersistedScope.Window` / `PersistedScope.Application` and LRU-backed
  scopes with memory-pressure trimming. `RenderEachTime(...)` and
  `Memo(...)` factories replace the soft-deprecated `Func(...)`.
  `ElementRef<T>` typed-ref wrapper + `UseElementRef<T>()` hook.
  `.Backdrop(BackdropKind)` modifier for declarative Mica / Acrylic.
  `Expr(Func<Element?>)` factory for inline block-expression bodies.

### Changed (breaking)

- **`AsyncValue<T>.Match` success arm renamed `data` → `loaded`; omitted
  `reloading` now falls through to `loading()`.** The success delegate parameter
  was renamed (source-breaking for named-argument callers; no back-compat
  overload is possible because overloads can't differ by parameter name alone).
  When the value is `Reloading` and no `reloading:` handler is supplied, `Match`
  now renders the `loading()` arm instead of reusing the success arm
  (`(reloading ?? data)(r.Previous)`). Pass `reloading:` explicitly to keep the
  last-known value visible during a refresh (stale-while-revalidate).
  (issue #548, spec 020 §5.1)

- **`ReactorApp.Run` devtools parameters removed (spec 051 §13).** The
  `devtools:` and `preview:` overload parameters are gone. Enable devtools
  capability in the app project with `<RuntimeHostConfigurationOption
  Include="Reactor.DevtoolsSupport" Value="true" Trim="true" />`, then launch
  with `--devtools` to activate a session.

- **`.Margin(double, double)` and `.Padding(double, double)` parameter
  order swapped** from `(horizontal, vertical)` to `(vertical, horizontal)`
  to match CSS shorthand convention. Use the named-arg form
  (`.Margin(horizontal: 16, vertical: 8)`) for layout-stable call sites.
  (spec 038 §3)

- **`ScrollView()` factory now mounts the modern
  `Microsoft.UI.Xaml.Controls.ScrollView`** (anchor ratios,
  `ContentOrientation`, the `Scrolling*` enum surface). The legacy
  `Microsoft.UI.Xaml.Controls.ScrollViewer` mapping moved to a new
  `ScrollViewer()` factory. Element records follow the same rename.
  (Issue #348)

- **`TextField(...)` removed.** The deprecated forwarding alias was
  retired after the `TextFieldElement` → `TextBoxElement` rename. Use
  `TextBox(...)`.

- **`MaskedTextFieldElement` renamed to `MaskedTextBoxElement`.** The
  Reactor-original masked text input record was renamed to align with
  WinUI's `TextBox` naming and Reactor's `TextBox()` factory (follow-on
  to the `TextField` → `TextBox` rename). The fluent `.Changed(...)`
  modifier now extends `MaskedTextBoxElement`. (issue #389)

### Deprecated

- **`IDockBehavior` and `DockManager.Behavior`** (spec 045 Phase 1) marked
  `[Obsolete]` with migration pointers to the per-event Action props
  that landed in Phase 2 (`OnContentDocked` / `OnContentFloating` /
  `OnContentFloated`). Slated for removal one release after Phase 2 ships.
  (spec 045 §2.12)

### Removed

- **Obsolete APIs scheduled for removal have been removed (breaking, minor
  release).** Each `[Obsolete]` member previously annotated "will be removed
  in the next minor release" is now gone; migrate to the replacement:
  - `Factories.Func(Func<RenderContext, Element>)` → `RenderEachTime(ctx => …)`
    (behavior-preserving), or `Memo(ctx => …)` where memoization is wanted.
    (spec 033 §4)
  - `Factories.Grid(string[], string[], …)` → the typed
    `Grid(GridSize[], GridSize[], …)` overload with
    `GridSize.Auto` / `GridSize.Star(weight)` / `GridSize.Px(pixels)`.
    (spec 033 §1)
  - `Controls.MaskedTextFieldDsl.MaskedTextField(...)` →
    `MaskedTextBoxDsl.MaskedTextBox(...)`. (issue #389)
  - `Factories.RichText(string)` / `Factories.RichText(RichTextParagraph[])`
    → `RichTextBlock(...)`. (spec 039 §1.3)
  - `Factories.ProgressBar(double)` → `Progress(double)`;
    `Factories.ProgressBar()` → `ProgressIndeterminate()`. (spec 039 §5)

  The dead `GridStringTrackCodeFix` code fix (which rewrote the string-track
  `Grid` overload to the typed form on `CS0618`) was removed alongside the
  overload.

- **`ReactorHost.MainDispatcherQueue`** (internal static, first-host-wins
  capture). Cross-thread setState marshalling and AutoSuggest's
  `RaiseStateChanged` now route through `ReactorApp.UIDispatcher`.
  (spec 036 §4.3)

- **`Microsoft.UI.Reactor.Markdown.MarkdownHtml` and its nested `HtmlFlags`
  enum — removed from the shipped `Microsoft.UI.Reactor` assembly (issue
  #433).** This md4c-based Markdown→HTML string renderer existed only for
  CommonMark/spec/fuzz validation; it was never used by the native
  `Markdown()` element (which renders directly to a WinUI inline tree via
  `MarkdownBuilder` and is unaffected). It now lives in the test-support
  library `tests/Reactor.Markdown.TestRenderer/`, off the framework's public
  surface. No replacement ships in the package — the renderer was incidental
  test/spec API, not a supported way to convert Markdown to HTML at runtime.

### Fixed

- **`DataGrid<T>` now reacts to `SelectionMode` prop changes after first mount
  (issue #872).** The grid captured its selection mode once at construction, so a
  later `selectionMode:` change on the same instance was silently ignored (the
  factory keys the component only on type + source, so it did not remount either).
  It now reconciles the mode onto the live headless state each render — narrowing
  (`Multiple` → `Single`/`None`) trims the current selection — removing the need for
  a mode-dependent `.WithKey(...)` remount workaround.

- **RichTextBlock inline-UI scroll drift hardened with a prevention-at-source extent
  pin (issue #717).** The #487 scroll-anchor (below) restores the offset reactively
  *after* the ancestor scroll host clamps it; this adds a complementary guard that aims
  to stop the clamp from happening in the first place. The underlying cause is that the
  live app applies the document mutation inside the reconcile and then returns to the
  dispatcher, letting the compositor commit a frame carrying WinUI's transient
  collapsed extent (`RemoveEmbeddedElements` → `desiredSize=0`) *before* the inline UI
  re-attaches — the very frame the scroll host clamps against. The collapse is
  scheduled on a *separate* dispatcher callback (not a layout-dirty flag), so a
  synchronous `UpdateLayout` inside the reconcile measures the still-intact tree and
  cannot coalesce it. `UpdateRichTextBlocks` now, after mutating an inline-UI-bearing
  block, pins the block's `MinHeight` to its full pre-collapse `ActualHeight` (raising
  the floor only, never lowering an author value) and releases the pin a couple of
  rendered frames later once the inline UI has re-attached. With the floor pinned the
  transient `desiredSize=0` cannot shrink the block's measured height, so
  `ScrollableHeight` never drops, the scroll host never clamps, and there is no lost
  offset to restore. This lands as **defense-in-depth behind the #487/#649 anchor**:
  in the current build WinUI coalesces the transient collapse so the live drift is not
  reproducible, but the failure mode is real if it ever commits (e.g. different
  hardware/content or a future WinUI change), so the pin guards it at the source. No new
  API surface; the pin only engages for blocks that actually host inline UI and actually
  mutated.
- **RichTextBlock inline-UI mutations no longer scroll the ancestor scroll host to
  the top (issue #487).** Mutating any `Run.Text` inside a paragraph that hosts an
  `InlineUIContainer` (charts/sliders/buttons embedded via `InlineUI(...)`) made the
  enclosing `ScrollViewer`/`ScrollView` silently scroll up by the combined height of
  the embedded inline elements. WinUI's text engine re-measures the whole paragraph
  from scratch (`ParagraphNode::Measure` → `RemoveEmbeddedElements()` + `desiredSize=0`
  for one layout pass), so the block transiently shrinks, the scroll host clamps
  `VerticalOffset` down to the smaller `ScrollableHeight`, and never restores it once
  the inline UI re-attaches. The fix is invisible to authors — `ScrollViewer(RichTextBlock(...))`
  "Just Works": `UpdateRichTextBlocks` now arms a scroll anchor on the nearest ancestor
  scroll host before mutating an inline-UI-bearing block and restores the user's real
  offset once layout settles, while never fighting a genuine user scroll. No new API
  surface, no per-app boilerplate.
- **The accessibility scanner now sees a pie chart's `.SetColors(...)` palette
  (issue #645, spec 026).** `PieChartElement<T>.SetColors(...)` sets the colors a
  pie actually renders, but the scanner previously only saw the separate
  `.Palette(...)` palette — so a `.SetColors(<low-contrast>).ChartBackground(...)`
  pie looked contrast-checked yet A11Y_CHART_011 never ran on its rendered colors.
  The rendered `.SetColors` palette is now the single source of truth the scanner
  validates (`.Palette(...)` is consulted only as a fallback when `.SetColors` is
  unset), so A11Y_CHART_009/010/011 run on it exactly as they do for `.Palette(...)`.
  **Behavior change:** existing `.SetColors(...)` users with low-contrast or
  colorblind-unsafe palettes may now start seeing A11Y_CHART_009/010/011 findings
  they did not before. Pie palette-fix suggestions also now name `.SetColors(...)`
  (the modifier a pie exposes) instead of `.SeriesColors(...)`.
- **Multi-window teardown no longer faults with an `ACCESS_VIOLATION`
  (issue #647).** Closing a docking tear-off floating preview window could
  terminate the process with `0xC0000005` deep in the WinUI backdrop interop —
  an unmanaged fault no `try`/`catch` can trap — corrupting the lifecycle of
  windows opened later in the same process. Root cause: a transient auxiliary
  window (e.g. a docking tear-off) could be elected the fallback `PrimaryWindow`,
  so closing it fired `ShutdownPolicy.OnPrimaryWindowClosed` →
  `Application.Exit()`, tearing down every still-open window mid-process; a
  surviving host then wrote `Window.SystemBackdrop` on one of those torn-down
  surfaces. Three reinforcing fixes (spec 036, spec 045): docking floating
  windows opt out of primary election via `ExcludeFromShutdownPolicy`, and the
  single election helper that runs on both initial registration and
  unregister re-election never promotes an excluded window — so an auxiliary
  window can neither become *nor remain* primary, and `PrimaryWindow` goes
  `null` rather than to an excluded window when no eligible window remains;
  `BackdropApplier` records torn-down surfaces in a process-wide closed-window
  registry and skips every `SystemBackdrop` write (both `Apply` and `Reset`) on
  them; and `ReactorWindow.Close()` is now idempotent — a redundant or
  owner-cascade close performs the native close exactly once instead of
  re-entering native teardown.
- **The full self-test suite no longer faults with an `ACCESS_VIOLATION` at
  final process exit (issue #680; test infrastructure only).** Distinct from
  the mid-run multi-window fault fixed in #647/#673, the *entire* self-test
  suite (~600 fixtures in one process) crashed with `0xC0000005` during final
  process teardown — green TAP output, then a non-zero process exit. It
  reproduced only for the whole suite, never for any subset. Root cause is a
  **Microsoft.UI.Xaml / Microsoft.UI.Windowing framework use-after-free** walked
  over state the harness deliberately accumulates and never disposes: one shared
  `Window` carrying hundreds of `Closed` handlers (one per never-disposed
  `ReactorHost`) plus the windowing fixtures' real `ReactorWindow`s with custom
  title bars. Every orderly process-exit path trips it — `Environment.Exit`
  runs the loader's TLS destructors into the XAML core's already-freed tear-off
  map (`TearoffMemoryInfoPrivate::Discard` → `0xC0000005`), and
  `Application.Exit` double-releases the caption-buttons UI Automation provider
  inside `CTitleBar::Uninitialize` (`0xC0000005` → fast-fail `0xC0000409`). Both
  faults live *inside* framework teardown, so the issue's suspected
  fix — making Reactor's own `SetTitleBar`/`WindowMessageMonitor`/backdrop
  unregister idempotent — cannot stop them. Because no real Reactor app
  accumulates this state (apps dispose hosts and exit via the orderly
  `ReactorApp.SafeExit` / `Application.Exit` path, already hardened by #647), the
  fix is scoped to the harness: after flushing the TAP stream, the self-test
  runner ends via `TerminateProcess(GetCurrentProcess(), exitCode)`, an
  immediate teardown-free kill that runs neither the loader's TLS destructors nor
  WinUI's window-close cascade, preserving the exact `0`/`1` exit code. A new CI
  regression guard (`SelfTestBatch.HostProcessExitsCleanly_NoTeardownCrash`)
  fails if the Host ever again exits with anything other than `0` or `1`. **No
  product code changed.**
- **TitleBar in a non-content-extended window no longer corrupts the heap on
  close (issue #537).** A window whose `WindowSpec` set
  `ExtendsContentIntoTitleBar = false` while its content still rendered a
  `TitleBar(...)` element could terminate the process with
  `STATUS_HEAP_CORRUPTION` when the window closed: the WinUI
  `Microsoft.UI.Xaml.Controls.TitleBar` control only releases its caption-button
  / AppWindow interop cleanly in content-extended mode, but Reactor allows that
  combination (skipping `SetTitleBar`). Reactor now flips the window back into
  content-extended mode just before the native close, while the AppWindow is
  still alive, so the control tears down via its safe path. The flip is
  idempotent and runs on every teardown path — `Close()`, the owner-close
  cascade (including nested owned descendants), the chrome/Alt+F4 close, a direct
  `Dispose()`, and `ReactorApp.Exit()` / shutdown-policy exit — so still-open
  windows are covered no matter how the process winds down. The
  `ExtendsContentIntoTitleBar` value observed while the window is alive is
  unchanged; the flip happens only at close.
- **Virtualized rows now reset per-item component state on recycle when keyed
  (issue #326).** `LazyVStack` / `LazyHStack` / `ItemsRepeater<T>` / `ItemsView<T>`
  now propagate the `keySelector` projection onto each realized row's top-level
  `Element.Key`. Post-#324 the ItemsRepeater recycle path reuses a realized
  inner `Component<T>` across logical items as you scroll, which carried that
  component's `UseState` / `UseEffect` state from one item to another (e.g. an
  editor row left "dirty" for item 5 stayed dirty when its container was reused
  for item 12). With the per-item key in place, reusing a container for a
  *different* logical item fails `CanUpdate` and the row remounts with fresh
  hook cells; same-item re-renders keep the key and diff in place, preserving
  state. An explicit `.WithKey(...)` in the row builder still wins. This is a
  user-visible behavior change for code that (intentionally or not) relied on
  cross-item state carry-over — use a stable constant key, or hoist the state
  above the row, to opt back into durable carry-over. The shared
  `RefreshRealizedItems` refresh path now also handles a same-slot key change
  (the documented `.WithKey($"{id}:{rev}")` revision-bump pattern) by adopting
  the freshly-mounted subtree into the still-parented row wrapper, so the old
  control is no longer orphaned and the per-control tracking stays consistent.
  `ListView<T>` / `GridView<T>` already remount per realize and are unaffected.

- **ItemsView multi-select checkmark no longer flickers during window resize
  (issue #383).** In a `SelectionMode=Multiple` `ItemsView<T>`, the per-item
  selection checkmark visibly faded out/in on every realized row while the
  window was drag-resized. WinUI's `ItemsView` flips each realized
  `ItemContainer`'s internal multi-select mode on every clear/prepare recycle
  round-trip, re-running the `MultiSelectStates.Multiple` opacity storyboard with
  `useTransitions: true`; and because the inner `ItemsRepeater` recycles its
  realized set on every ancestor arrange pass during a resize, the storyboard
  re-fired dozens of times per gesture. The recycle is intrinsic WinUI
  viewport-manager behavior (not eliminable without regressing ItemsView sizing
  — see the issue #383 investigation), so Reactor now collapses each realized
  container's `Multiple`-state opacity storyboard keyframes to zero duration: the
  animated `GoToState` still runs but snaps the checkmark to full opacity in the
  same UI tick instead of fading it. Selection behavior, the recycle, and the
  final checkmark visibility are unchanged — only the spurious fade is gone.

- **`UseAnnounce().Announce(...)` now marshals to the UI thread automatically.**
  Previously, calling `Announce` off the UI thread (e.g. from a `Task.Run`
  continuation) threw `RPC_E_WRONG_THREAD` (0x8001010E) — the underlying WinUI
  XAML calls (`FrameworkElementAutomationPeer.FromElement`,
  `RaiseNotificationEvent`, `TextBlock.Text`) are UI-thread affine — so the
  announcement silently failed. The handle now captures its `DispatcherQueue`
  when the live-region `TextBlock` is wired and re-marshals off-thread calls via
  `TryEnqueue`; the UI-thread fast path stays a single `HasThreadAccess` check.
  (issue #130)

- **`UseNavigation` mutators are now thread-safe by default (issue #234).**
  `NavigationHandle<TRoute>`'s `Navigate`, `GoBack`, `GoForward`, `Replace`,
  `Reset`, `PopTo`, and `SetState` previously mutated the back/forward stacks
  with no thread guard, so calling them off the UI thread (from a `Task.Run`,
  a timer, or after `await … ConfigureAwait(false)`) could corrupt the stacks
  or silently drop the navigation. Each mutator now auto-marshals the whole
  operation onto the handle's captured UI dispatcher — completing the
  thread-safety-by-default story that #212 started for `UseState` / `UseReducer`
  — via the shared `UIThreadMarshal` gate. The UI-thread fast path stays a
  single thread-id compare with zero allocation. When no dispatcher is available
  (headless / unit-test contexts) or it has shut down, the off-thread call throws
  a loud `InvalidOperationException` instead of corrupting state. On the UI thread
  behavior is unchanged. The `RenderContext` setter marshal and the navigation
  gate now share one `UIThreadMarshal.EnqueueOrThrow` implementation.

- **`Popup` now matches the WinUI light-dismiss default (issue #873).**
  `PopupElement.IsLightDismissEnabled` defaulted to `true`, inverting WinUI's
  `false` default — a plain `Popup(child, isOpen)` dismissed on an outside click
  unless the author passed `.IsLightDismissEnabled(false)`. The record default now
  matches WinUI; opt in explicitly with `.IsLightDismissEnabled(true)`.
- **DataGrid keeps the inline editor open when Tab moves to the next cell
  (#851).** Tabbing while editing committed the current cell and advanced, but the
  reopened editor was immediately torn down by the grid's deferred `LostFocus`
  commit, so the grid appeared to drop out of edit mode. Editing-Tab now commits
  and reopens the editor on the next cell (Excel-like).
- **`ListView` / `GridView` updates can clear `Header` or `ItemContainerStyle`
  back to `null` (issue #845).** Both handlers gated the assignment on the new
  value being non-null, so a present→null transition left the stale header/style
  in place. The update now applies the `null`.
- **`ListView` / `GridView` `OnItemClick` no longer double-subscribes (issue
  #779).** The native `ItemClick` event was wired on both mount and update but
  never unsubscribed, so toggling `OnItemClick` present→null→present fired the
  handler twice per click. It is now wired exactly once.
- **`FontIconSource` no longer crashes on an unset font size (issue #854).**
  Icon-source resolution faulted on a `NaN` size; it is now coerced safely. The
  bug surfaced while adding a title-bar app-mark icon to the `dotnet new
  reactorapp` template, which the template now ships.

### Security
