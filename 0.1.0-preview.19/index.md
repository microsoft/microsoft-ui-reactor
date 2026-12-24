# Reactor

> Declarative UI framework for native Windows desktop apps in pure C#.

## Changelog

- [0.1.0-preview.19](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-19): 25 added, 43 changed, 1 deprecated, 17 removed, 97 fixed and 3 security fixes.
- [0.1.0-preview.18](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-18): 7 added, 9 changed and 15 fixed.
- [0.1.0-preview.17](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-17): 21 added, 9 changed, 2 deprecated, 2 removed and 54 fixed.
- [0.1.0-preview.16](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-16): 2 added, 49 changed, 1 removed and 7 fixed.
- [0.1.0-preview.15](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-15): 3 added, 3 changed and 4 fixed.
- [0.1.0-preview.14](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-14): 9 added, 13 changed and 11 fixed.
- [0.1.0-preview.13](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-13): 10 added, 4 changed and 25 fixed.
- [0.1.0-preview.12](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/v0-1-0-preview-12): 25 added, 6 changed, 1 deprecated, 3 removed and 16 fixed.

## Get started

- [Overview](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started): Build native Windows apps with WinUI, in plain C#.

- [Installation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/install): Set up your machine, create a Reactor project, and run it.
- [Your first app](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/first-app): Build a Reactor app step by step, from a single line of text to a working todo list.
- [Thinking in Reactor](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/thinking-in-reactor): Reactor asks you to think about UI in a new way. You don't create controls and then change them one property at a time. Instead, you write a function that describes what the screen should look like for the current state. When the state changes, Microsoft.UI.Reactor (Reactor) runs that function again and updates the real WinUI controls for you.
- [Coming from XAML](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/xaml-developers): If you know XAML, you already know most of Reactor. Reactor renders the same WinUI controls, with the same layout panels, theme resources and input events. What changes is how you describe them.
- [Samples](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/samples): The repository has more than 30 sample apps in its samples/ folder. Some are small and show one feature. Others are full apps with many components, real data and saved settings. Every sample is a normal .NET project that you start with dotnet run.
- [Cheat Sheet](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/cheat-sheet): Microsoft.UI.Reactor (Reactor) at a glance. Every row links to the page that covers it in depth.
- [Rules of Reactor](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor): Microsoft.UI.Reactor (Reactor)'s render loop has a small set of invariants. Most are enforced by analyzers, so a violation surfaces at build time with a specific code; the rest are conventions that the framework expects. This page lists them, names the analyzer where one exists, and shows the before/after pair so the catch is visible.

## Guides

### Core concepts

- [Components](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/components): Components are the building blocks of a Reactor app. Each component is a class with a Render() method that returns an element tree describing its UI.
- [Hooks](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks): Hooks are functions you call inside Render() to manage state, side effects, and memoization. They replace the need for view models, event handlers, and lifecycle methods.
- [Effects and Lifecycle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/effects): UseEffect runs side effects — code that reaches outside the component's render function. Timers, data fetching, subscriptions, and DOM manipulation all belong in effects, not in Render().
- [Context](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/context): Context lets you pass data through the component tree without threading it through every level of props. Define a Context<T>, provide a value at any level, and any descendant can read it with UseContext.
- [Commanding](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding): A Command bundles an action with its metadata. Define it once and use it across buttons, menus, toolbars, and dialogs — the metadata stays consistent everywhere.
- [Advanced Patterns](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/advanced): Escape hatches for the few jobs the declarative model doesn't fit: error boundaries, memoized subtrees, element refs, direct property writes, view-model bridges, and custom hooks.

### Layout and styling

- [Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/layout): Reactor provides a small set of layout primitives that compose to build any screen structure. Every layout element accepts children and optional spacing.
- [Flex Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/flex-layout): FlexPanel is a Yoga-backed CSS Flexbox implementation, exposed through the FlexRow and FlexColumn factories. Reach for it when the layout needs alignment control, wrapping, or proportional sizing that VStack and HStack cannot express.
- [Styling and Theming](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/styling): Color and style your UI with theme tokens, named-style modifiers, and resource overrides that follow the Light, Dark, and high-contrast themes automatically.
- [Theming Tokens](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/theming-tokens): Reactor exposes 36 named theme tokens on the static Theme class plus a Theme.Ref(string) escape hatch for any XAML resource key.
- [Animation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/animation): Reactor animations are declarative. You set the target value (opacity, scale, translation) and attach a transition modifier.
- [Input and gestures](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/input-and-gestures): Reactor's input surface is declarative: attach handlers via .On* modifiers and the reconciler wires WinUI events, auto-enables the matching flags (for example IsDoubleTapEnabled), and survives re-renders without re-subscribing the underlying WinUI event.

### Building apps

- [Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/navigation): Reactor uses a stack-based navigation model with type-safe routes. You define your routes as an enum, create a navigation handle with UseNavigation, and render the current page with NavigationHost.
- [Windows](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/windows): Most Microsoft.UI.Reactor (Reactor) apps start with the single window created by ReactorApp.Run. Larger desktop apps can open multiple native WinUI top-level windows with WindowSpec and ReactorApp.OpenWindow, while keeping the same declarative component model used inside a page.
- [Advanced Windowing](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced): Some shell-window ideas are possible on Windows only by leaving the safe Reactor contract. We document the recipe so expert apps can make an informed choice, but Reactor does not ship these primitives as first-class WindowSpec fields.
- [Docking Windows](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/docking): Microsoft.UI.Reactor's docking system lets a single shell host multiple user-rearrangeable surfaces — the Visual Studio / VS Code / Photoshop / Figma layout idiom. Users drag tabs between groups, split panes, pin tool windows to a side, and tear panes out into floating sub-windows; layouts persist across sessions.
- [Desktop integration](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/desktop-integration): A desktop app does more than draw inside its windows. It can put an icon in the notification area, show progress on its taskbar button, offer shortcuts in a jump list, and start when the user opens a file or a link. It also shows the standard file dialogs and moves data through the clipboard and drag and drop.
- [Async Resources](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources): Microsoft.UI.Reactor (Reactor)'s async hooks — UseResource, UseInfiniteResource, and UseMutation — replace the "one UseState for data, one for loading, one for error, one UseEffect to tie them together" pattern. They own the fetch lifecycle: cancellation on deps-change, drop late results after unmount, shared caching across siblings, and stale-while-revalidate by default.
- [Persistence](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/persistence): UsePersisted holds a value past a component re-mount — the user navigates away, the component unmounts, the user navigates back, and the captured state is still there.
- [Services and dependency injection](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/services): Most apps have code that is not UI: a data store, a settings file, an HTTP client, a clock, a logger. Components need to reach that code, and tests need to replace it with fakes.

### Ship your app

- [Accessibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility): Reactor provides accessibility modifiers on every component. They map directly to WinUI's automation properties, so screen readers, keyboard navigation, and test tools work out of the box.
- [Localization](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/localization): Microsoft.UI.Reactor (Reactor)'s localization system wraps your component tree in a LocaleProvider that supplies an IntlAccessor to every descendant via context. You look up messages, format numbers and dates, and detect RTL layouts — all locale-aware, all reactive.
- [Testing](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/testing): Microsoft.UI.Reactor (Reactor)'s render loop is deterministic and synchronous. A Component mounted in a unit test renders, runs effects, accepts state updates, re-renders, and disposes through the same code path the WinUI host uses — minus the WinUI tree at the bottom.
- [Performance](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/performance): A top-down performance workflow: take a trace with dotnet-trace or PerfView, learn what each span means, find the outlier, and reproduce a benchmark so a regression has a number behind it.
- [Packaging](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/packaging): A Microsoft.UI.Reactor (Reactor) app is a normal WinUI / Windows App SDK executable — dotnet publish produces the deployable artifact and the framework itself adds nothing exotic to the project file.
- [Native AOT](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/native-aot): Native AOT compiles your app to native machine code when you publish it. The published app does not use a JIT compiler and does not load the .NET runtime host. Your code, Reactor and the .NET libraries you use become one native .exe.
- [Security](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/security): What to keep in mind about security when you build and ship an app with Reactor.

### Recipes

- [Recipes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes): A recipe is a small composition of Microsoft.UI.Reactor (Reactor) primitives that solves a real UI problem — login, master-detail, settings, paginated list, modal confirmation, multi-step form, search-with-suggestions, command palette, drag-to-reorder. The recipes here are not exhaustive apps; each is a single screen showing the pattern, and each ships a tiny doc app you can clone and adapt.

- [Recipe: Command Palette](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/command-palette): A command palette is a filter-as-you-type list with a keyboard accelerator to open and Enter to execute. In Microsoft.UI.Reactor (Reactor) it's three UseState hooks, a static catalog of Command records, and an OnPreviewKeyDown handler — no menubar, no modal manager, no view model.
- [Recipe: Drag to Reorder](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/drag-reorder): Drag-reorder is a UseState<List<T>> plus a function that splices one item from one index to another. Microsoft.UI.Reactor (Reactor)'s keyed reconciler does the rest — moves preserve identity, so the same row element keeps its focus, its hover state, and its place in the visual tree. Pointer drag is one entry point; an Alt+Up / Alt+Down keyboard shortcut is the second, and it carries the accessibility story.
- [Recipe: Login](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/login): A Microsoft.UI.Reactor (Reactor) login form is four pieces working together: validated input, submit-gated state, an async call, and an error-display surface. The recipe below wires them with two UseState hooks and one UseMutation — no view model, no event handler classes, and no hand-rolled submitting / error flags.
- [Recipe: Master-detail](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/master-detail): Master-detail in Microsoft.UI.Reactor (Reactor) is the canonical multi-pane shape: a list of records on one side, the selected record's details on the other. The whole thing is one UseState for the selected id and two slots in an HStack.
- [Recipe: Modal dialog](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/modal-dialog): The modal is an element you return conditionally. There is no special "open dialog" API — when open is true the tree includes the modal panel layered over the page; when it's false the modal element is absent and the page renders alone.
- [Recipe: Multi-Step Form](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/multi-step-form): A wizard form is a step-index UseState plus a switch on which step renders. The field state lives in the same component as the step index, so moving forward and back never loses what the user typed — Microsoft.UI.Reactor (Reactor) doesn't unmount the surrounding component when the visible slot changes.
- [Recipe: Paginated List](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/paginated-list): A paginated list is four states sharing one source of truth: an initial load, a populated list, a "load the next page" affordance, and a terminal "no more results." UseInfiniteResource owns all four in Microsoft.UI.Reactor (Reactor) — the component below pattern-matches on LoadState and reads Items directly; there is no local UseState for loading or errors.
- [Recipe: Search with suggestions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/search-with-suggestions): The pattern is two slots: an input that owns the query string, and a dropdown that shows zero or more suggestions filtered against a catalog. UseMemo keys the filter on the query, so a re-render that didn't touch the query is free — important for the keyboard-up- arrow-down-arrow loop where the suggestion index changes but the query doesn't.
- [Recipe: Settings page](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/settings-page): A settings page is many small persisted prefs side-by-side. Each preference is its own UsePersisted call with its own key — there's no central settings object that needs migration when one preference moves. The row layout is a single helper.

### Interop and migration

- [WinForms Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/winforms-interop): Reactor components can run inside WinForms applications using XAML Islands. The Reactor.Interop.WinForms package provides XamlIslandControl — a standard WinForms control that hosts a Reactor component tree with full keyboard, accessibility, and theming support.
- [WPF Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/wpf-interop): Host Reactor components inside a WPF app with a XAML island, until a first-class WPF host control ships.
- [Migration: Optional<T> controlled props](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/optional-t): Spec 050 changes controlled element-record properties from plain T to Optional<T>. Factory calls such as TextBox(text, setText), Slider(value, 0, 100, setValue), and ComboBox(items, index, setIndex) keep their existing plain-value signatures; they wrap the value in Optional<T>.Of(value) internally. Most app code therefore keeps compiling unchanged.
- [Migration: Windowing evolution](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-evolution): Spec 054 intentionally removes a few legacy windowing fields in favor of more explicit shapes. The new APIs are additive except for the breaking changes below.

## Controls

- [Controls](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls): Every visible thing on screen is a control. In Microsoft.UI.Reactor (Reactor) a control is the return value of a factory like TextBlock(...) or Button(...) — a plain element you compose, chain modifiers onto, and return from Render().

- [Forms and Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/forms): Every form control in Reactor follows the controlled-input pattern: you own the value, you provide the change handler, and the control reflects your state. There is no two-way binding. The data always flows one direction.
- [Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/collections): When you need to render a list of data, Reactor provides three typed collection elements and a simple ForEach helper.
- [Text and Media](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/text-and-media): This page covers display text, inline rich text, rich-text editing, and media controls in Reactor.
- [Status and Info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/status-and-info): Microsoft.UI.Reactor (Reactor)'s status and info controls report what the app is doing without stealing focus. Reach for them when the user needs to know something — a save succeeded, a long operation is running, a feature exists — and doesn't need to decide anything.
- [Dialogs and Flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/dialogs-and-flyouts): ContentDialog, MenuFlyout, CommandBarFlyout and Popup: when to reach for each one, and how to drive them from component state.
- [Data System](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system): Reactor's data system provides a virtualized DataGrid<T> backed by a pluggable data source abstraction. You define columns (or auto-generate them), connect a data source, and the grid handles sorting, filtering, searching, selection, and inline editing.
- [Charting](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/charting): ReactorD3 brings data visualization to Microsoft.UI.Reactor (Reactor). The chart DSL provides high-level LineChart, BarChart, AreaChart, and PieChart factories that produce standard Reactor elements. You bind data, configure appearance with a fluent API, and the chart renders as native WinUI shapes on a Canvas.
- [Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/controls/win2d-canvas): Reactor.Advanced exposes the three Win2D canvas controls as Reactor elements. Add the package when you need immediate-mode drawing.

## Tools

- [Developer tools](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools): Reactor comes with tools for the inner dev loop: the short cycle where you change code, see the result, and fix what is wrong. This page walks that loop one stage at a time. Each stage links to a page with the full details.

### Inner loop

- [Hot reload and live preview](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/hot-reload): Hot reload applies your code edits to a running app. You save a file, and the window updates in place. You keep the same process, the same window, and in most cases the same state. Reactor builds on .NET hot reload: dotnet watch sends the edit to the process, and Reactor re-renders every component against its existing hook state.
- [Devtools](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/devtools): The devtools for a running Reactor app are the WinUI DevTools in the winapp CLI. They attach to the app from outside, so you don't add anything to your project. They show the component tree and the line of C# that created each element. They change properties, resources, and hook state, and they click and type into the app.
- [Visual Studio and VS Code extensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/vs-extension): Reactor has two editor extensions. Both are named Reactor Preview, and both show your running app next to the code.

### AI

- [Build with AI](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/build-with-ai): Reactor is a new framework, so AI models know little about it. Without help, an agent tends to invent API names or fall back to XAML, data binding, and view models. Reactor gives agents four kinds of help:

### Code quality

- [Analyzers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/analyzers): Reactor ships a set of Roslyn analyzers that catch common mistakes while you write code: a hook inside an if, a list item with no key, a hard-coded color, an icon button with no name for screen readers. Each rule has an ID that starts with REACTOR. Many rules also have a code fix that rewrites the code for you.
- [mur CLI](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/mur-cli): mur is the Reactor command-line tool. It checks your code with fix hints, manages localization files, prints the API index for AI agents, and keeps a source checkout of Reactor up to date. Run mur --help to see the list of commands, and mur --version to see which version you have.
- [Diagnostics](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/tools/diagnostics): This page shows how to read Reactor's diagnostics from a running app, including a Release build.

## API reference

- [API reference](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference): The API reference lists every public type, hook, factory method and modifier in Reactor. It is generated from the XML doc comments in the source code.

### Hooks

- [Hooks](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks): State, effects, context and the other hooks a component calls from Render.

#### State

- [UseCollection](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCollection): Subscribes to an ObservableCollection and re-renders on Add/Remove/Reset. Returns the collection as IReadOnlyList.
- [UseExternalStore](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseExternalStore): Subscribes to an external store that exposes a current snapshot getter. Re-renders only when a change notification yields a different snapshot.
- [UseObservable](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservable): Subscribes to an INotifyPropertyChanged source and re-renders when any property changes. Returns the same source object.
- [UseObservableProperty](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableProperty): Subscribes to a specific property on an INotifyPropertyChanged source. Re-renders only when that property changes.
- [UseObservableTree](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableTree): Observes an object and all nested INotifyPropertyChanged values reachable through its properties. Re-renders when any property at any depth changes. Automatically subscribes/unsubscribes as property values change.
- [UsePersisted](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UsePersisted): Like UseState, but the value survives unmount/remount via an in-memory cache. On first mount, uses cached value if available, otherwise uses initialValue. Value is saved to cache on unmount.
- [UseReducer](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducer): Declares a piece of state with a functional updater variant. The updater receives the previous value and returns the next. Cross-thread updater calls are auto-marshaled onto the captured UI dispatcher (same semantics as UseState); pass threadSafe: true for locked in-place updates that serialize many concurrent writers without an intervening UI tick.
- [UseRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseRef): Returns a mutable ref object that persists across renders.
- [UseState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseState): Declares a piece of state. Returns (currentValue, setter). Must be called in the same order every render (just like React hooks).

#### Effects and memoization

- [UseCallback](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCallback): Returns a stable callback reference that doesn't change between renders.
- [UseEffect](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseEffect): Runs a side effect after render, once the whole render pass is applied to WinUI. The effect re-runs when any dependency changes. Pass no dependencies for "run once on mount" semantics.
- [UseMemo](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemo): Memoizes a computed value, recomputing only when dependencies change.
- [UseMemoCells](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCells): Memoize cell construction for items. On the first render the builder runs for every index; on subsequent renders, an item that compares Object.Equals against the previous render's value at the same index reuses the previous element. Any change to dependencies invalidates the entire cache and rebuilds every cell.
- [UseMemoCellsByIndex](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCellsByIndex)
- [UseMemoCellsByKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCellsByKey): Memoize cell construction keyed by keySelector. Cells are reused when both the item's key and value match the previous render. Keys that recur with mutated content rebuild that cell only. Reordered keys reuse cells (the reconciler's keyed- children path keeps the underlying control without unmount/remount).

#### Context

- [UseContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseContext): Reads the nearest ancestor's provided value for the given context. Returns the context's DefaultValue if no provider exists in the ancestor chain. Follows hook rules — must be called in the same order every render.
- [UseIntl](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIntl): Returns an IntlAccessor for the current locale. Re-renders this component when the locale changes via a parent LocaleProvider. If no LocaleProvider is present, returns a default accessor using the OS locale. Uses Context internally — the context system handles re-renders automatically.

#### Data and commands

- [UseCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCommand)
- [UseDataSource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDataSource): Projects an IDataSource<T> through UseInfiniteResource, surfacing its pages as an InfiniteResource<TItem>. Deps are identity-based on source and value-based on the request descriptors, so a new sort/filter/search restarts the pagination cleanly.
- [UseInfiniteResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseInfiniteResource): Returns the InfiniteResource<TItem> owned by this hook slot. The resource's state is driven by fetchPage; deps controls cache-keying and deps-change restart.
- [UseMutation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMutation): Registers a Mutation<TInput, TResult> for this hook slot. The handle is stable across renders (pass it to buttons, context menus, etc.).
- [UseResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseResource): Runs an async fetch keyed on deps, returning an AsyncValue<T> that tracks the fetch's lifecycle. The hook owns the cancellation token, stores results in cache, and re-renders when new results land.

#### Forms and validation

- [UseChildValidationContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseChildValidationContext): Creates a child validation context independent from any parent. Returns both the child context and the parent (if one exists). The child collects its own messages; use the parent reference to bubble manually.
- [UseValidationContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseValidationContext): Returns the nearest ancestor's ValidationContext, or creates a new one scoped to this component. The created context persists across re-renders.

#### Windows and display

- [UseBreakpoint](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseBreakpoint): Returns true when the given window's width is >= minWidth. Re-renders when the window resizes across the breakpoint.
- [UseClosingGuard](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseClosingGuard): Registers a synchronous "can the window close right now?" predicate. Multiple guards stack — any returning false cancels the close. Runs on the UI thread; for async confirmation, return false and re-trigger ReactorWindow.Close from the dialog callback. No-op outside a window. (spec 036 §7 / §13.4)
- [UseDisplays](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDisplays): Returns the current display snapshot and re-renders when the display layout changes.
- [UseDpi](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDpi): Returns the current per-window DPI (ReactorWindow.Dpi) and re-renders on DPI change. Returns the system primary-monitor DPI when called outside a window. (spec 036 §5.2)
- [UseIsActive](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsActive): Subscribes to the host window's activation events and re-renders on change. Returns true outside a window (the surface is "active" while shown). (spec 036 §7)
- [UseIsCovered](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsCovered): Returns a covered hint from the host window's z-order transitions and re-renders on change. The value is not pixel-accurate occlusion state.
- [UseOpenWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseOpenWindow): Open or reuse a secondary window keyed by key. Renders that pass the same key share the same ReactorWindow; if the spec changes across renders the live window is updated via ReactorWindow.Update. The returned handle is identity-stable across renders so long as the key is stable.
- [UseTrayIcon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseTrayIcon): Open (or reuse-by-TrayIconSpec.Key) a system-tray icon scoped to the calling component. The icon closes automatically on unmount — that's the only difference from ReactorApp.OpenTrayIcon, which is app-scoped and keeps the icon alive until explicit ReactorTrayIcon.Close.
- [UseWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindow): Resolves the ReactorWindow whose host renders this component — including nested components and virtualized rows realized outside the host's render pass — or null when it has no owning window (tray-flyout content, ReactorHostControl embeds). O(1) field read; no subscription, no re-render trigger. (spec 036 §7 / §7.1)
- [UseWindowAspectRatio](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowAspectRatio): Applies a lifetime-bound width/height aspect lock to the owning window. Last mounted hook wins; unmounting restores the previous writer.
- [UseWindowDragMove](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowDragMove): Returns a stable callback that starts a framework-managed window drag/move loop (cursor polling + AppWindow.Move at ~60Hz until the left mouse button is released).
- [UseWindowPosition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowPosition): Subscribes to the host window's PositionChanged event and re-renders on change. Returns (0, 0) outside a window. (spec 054 §5.5)
- [UseWindowSize](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowSize): Returns (width, height) of the given window and re-renders when the window resizes.
- [UseWindowState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowState): Subscribes to the host window's StateChanged event and re-renders on change. Returns WindowState.Normal outside a window. (spec 036 §7)

#### Theme and accessibility

- [UseAnnounce](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnnounce): Creates an AnnounceHandle for making screen reader announcements. The handle persists across re-renders.
- [UseColorScheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseColorScheme): Returns the app-global ColorScheme — ColorScheme.Light or ColorScheme.Dark, read from Application.Current.RequestedTheme.
- [UseHighContrast](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrast): Returns true when the system is in a High Contrast (forced colors) theme. Automatically re-renders the component when high contrast is toggled.
- [UseHighContrastScheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrastScheme): Returns the high contrast scheme name (e.g., "High Contrast Black", "High Contrast White") or null if not in high contrast mode. Automatically re-renders the component when the scheme changes.
- [UseIsDarkTheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsDarkTheme): Convenience wrapper — returns true when the app-global color scheme is ColorScheme.Dark. Exactly UseColorScheme() == ColorScheme.Dark, so it inherits that hook's semantics: it does not observe per-element RequestedTheme.
- [UseReducedMotion](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducedMotion): Returns true when the user or system prefers reduced motion (e.g., Windows "Show animations" is off, or SPI_GETCLIENTAREAANIMATION returns false). Automatically re-renders the component when the preference changes.

#### Animation

- [UseAnimatedValue](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnimatedValue): Returns a value that eases toward target once per rendered frame, and re-renders the component on each step until the value lands on the target.

#### Focus and element refs

- [UseElementFocus](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseElementFocus): Creates (or retrieves) a component-scoped ElementRef and pairs it with a RequestFocus action. Bind the ref to an element via .Ref(ref). Calling RequestFocus schedules FocusManager.Focus on the UI dispatcher; if the ref's target has not mounted yet the call is a no-op.
- [UseElementRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseElementRef): Returns a stable ElementRef<T> for the current component scope.
- [UseFocus](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseFocus): Creates and returns a FocusManager scoped to this component. The manager persists across re-renders.
- [UseFocusTrap](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseFocusTrap): Creates a focus trap handle that traps keyboard focus within a container when active. Use with the .FocusTrap() element modifier.

#### Navigation

- [UseNavigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigation): Child mode: retrieves an ancestor's NavigationHandle<TRoute> from context. Throws if no ancestor provides one (i.e., no root UseNavigation with a NavigationHost exists above this component in the tree).
- [UseNavigationLifecycle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigationLifecycle): Registers lifecycle callbacks that fire during navigation events.
- [UseSystemBackButton](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseSystemBackButton): Subscribes to Alt+Left and VirtualKey.GoBack keyboard events on the given window's content to call NavigationHandle.GoBack. Unsubscribes on unmount.

#### Docking

- [UseActivePaneKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseActivePaneKey): Returns the active pane's DockableContent.Key, or null when no pane is active. Re-renders the consumer only when the active key changes (selector-style scope).
- [UseDockHost](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockHost): Returns the nearest enclosing DockHostModel, or null when the component is rendered outside any docking host.
- [UseDockLayout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockLayout): Returns a wide snapshot of the dock layout — re-renders the consumer on any structural change. Documented as "used sparingly — devtools, not pane content."
- [UseDockPanePersisted](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockPanePersisted): Per-pane persisted state. Auto-prefixes the supplied key with pane:<paneKey>: so two panes that share a key name (e.g. "scrollOffset") get independent stored values instead of trampling each other in the underlying WindowPersistedScope.
- [UseDockState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockState): Returns the enclosing pane's current dock state (Docked / Floating / AutoHidden / AutoHiddenExpanded / Hidden). Re-renders the consumer only on transitions.
- [UseIsActivePane](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsActivePane): Returns true when the \enclosing pane\ is the host's currently-active pane. Re-renders the consumer only on the false ↔ true transition.
- [UsePane](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UsePane): Returns identity info for the enclosing pane subtree. Throws InvalidOperationException when called from a component that isn't rendered inside a docked pane.

#### Win2D drawing

- [UseCanvasResources](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCanvasResources): Creates resources for the current Win2D shared device, recreates them after CanvasDevice.DeviceLost, and disposes them on unmount.
- [UseDrawCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDrawCommand): Memoizes a Win2D draw callback and rebuilds it only when deps change.
- [UseDrawState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDrawState): Creates a stable mutable draw-state reference for Win2D callbacks.

#### Types and options

- [Focus helpers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/focus-helpers): The focus manager and the modifiers that the UseFocus hooks work with.
- [Hook results and options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types): Small types that hooks return or take as options.
- [Pending](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/pending): The Pending element that shows a fallback while resources below it load.

### Components

- [Components](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components): Component base classes, the render context, refs, context and error types.

- [Render errors](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/render-errors): Types that describe an error thrown while a component renders.
- [Component<TProps>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component-1): Base class for components that receive typed props (e.g., navigation parameters). Props are set by the host before rendering.
- [AppContexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/AppContexts): Static context registrations shared across the Reactor core. Install the cache via ReactorHost bootstrap (or override per test).
- [Callbacks<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Callbacks): An opt-in, always-equal wrapper for the delegate (callback) portion of a component's props, so callback identity never forces a re-render.
- [Component](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component): Base class for stateful components (like React class components, but using hooks). Components hold a RenderContext that tracks their hook state across re-renders.
- [Context<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Context): A typed, named context that can be provided to a subtree and consumed by any descendant. Define as a static field. Provide via .Provide() modifier. Consume via UseContext() hook.
- [ContextBase](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/ContextBase): Non-generic base for type-erased storage in the context scope stack.
- [ElementFactory<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/ElementFactory): Bridges WinUI's ItemsRepeater/IElementFactory to Reactor's Reconciler. GetElement calls the view builder then mounts; RecycleElement unmounts.
- [IReactorKeyed](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/IReactorKeyed): Identity-on-data convention for items rendered into Reactor collection elements (TemplatedListElementBase and LazyStackElementBase) and into hand-built keyed children (FlexColumn(items.Select(... .WithKey(item)))).
- [Observable<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Observable): A single-value cell that raises INotifyPropertyChanged.PropertyChanged when Observable.Value is assigned a different value. Exists to let developers declare small pieces of global app state (dev flags, light/dark mode, currently-signed-in user, etc.) in one line without hand-writing an INotifyPropertyChanged class.
- [Optional<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Optional): Represents either an explicit value or an unset state.
- [Ref<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Ref): A mutable reference that persists across renders (like React's useRef).
- [RenderContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext): Passed to function components and provides access to hooks. Each component instance gets its own RenderContext which tracks hook call order.
- [SourceLocation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/SourceLocation): Spec 010 — the C# source location that produced an Element.

### Elements

- [Elements](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements): The immutable element records that describe each control.

- [Elements: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/layout): Panels, stacks, grids, scrolling and other containers.
- [Elements: Text](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/text): Text blocks, rich text and the typography factories.
- [Elements: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/buttons): Buttons, toggle buttons, split buttons and hyperlink buttons.
- [Elements: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/input): Text boxes, check boxes, combo boxes, sliders, pickers and other input controls.
- [Elements: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/collections): Lists, grids, trees, flip views and virtualized collections.
- [Elements: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/navigation): Navigation views, tabs, pivots, breadcrumbs and the title bar.
- [Elements: Menus and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/menus-and-commands): Menus, menu bars, command bars and keyboard accelerators.
- [Elements: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/dialogs-and-flyouts): Content dialogs, flyouts, popups and teaching tips.
- [Elements: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/media): Images, icons, animated visuals, media playback and person pictures.
- [Elements: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/shapes): Rectangles, ellipses, lines, paths and brushes.
- [Elements: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/status-and-info): Info bars, badges and progress indicators.
- [Elements: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/forms): Form fields, validation rules, validation visualizers and the property grid.
- [Elements: Composition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/composition): Components, memoization, error boundaries, conditionals and other structural elements.
- [Elements: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop): Hosted XAML content, web views and maps.
- [Elements: Data grid](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/data-grid): The data grid and its column factories, from the Microsoft.UI.Reactor.Advanced package.
- [Elements: Docking](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/docking): The dock manager and its events, from the Microsoft.UI.Reactor.Advanced package.
- [Elements: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/win2d): Win2D drawing surfaces, from the Microsoft.UI.Reactor.Advanced package.

#### Types

- [Element](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element): A lightweight, immutable description of a UI node (the "virtual DOM"). Elements are cheap to create and diff — they never touch real controls directly.

### Factories

- [Factories](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories): The DSL factory methods that create element records.

- [Factories: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout): Panels, stacks, grids, scrolling and other containers.
- [Factories: Text](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/text): Text blocks, rich text and the typography factories.
- [Factories: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/buttons): Buttons, toggle buttons, split buttons and hyperlink buttons.
- [Factories: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/input): Text boxes, check boxes, combo boxes, sliders, pickers and other input controls.
- [Factories: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/collections): Lists, grids, trees, flip views and virtualized collections.
- [Factories: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/navigation): Navigation views, tabs, pivots, breadcrumbs and the title bar.
- [Factories: Menus and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/menus-and-commands): Menus, menu bars, command bars and keyboard accelerators.
- [Factories: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts): Content dialogs, flyouts, popups and teaching tips.
- [Factories: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media): Images, icons, animated visuals, media playback and person pictures.
- [Factories: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/shapes): Rectangles, ellipses, lines, paths and brushes.
- [Factories: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info): Info bars, badges and progress indicators.
- [Factories: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/forms): Form fields, validation rules, validation visualizers and the property grid.
- [Factories: Composition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/composition): Components, memoization, error boundaries, conditionals and other structural elements.
- [Factories: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/interop): Hosted XAML content, web views and maps.
- [Factories: Data grid](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/data-grid): The data grid and its column factories, from the Microsoft.UI.Reactor.Advanced package.
- [Factories: Markdown](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/markdown): Rendered Markdown, from the Microsoft.UI.Reactor.Advanced package.
- [Factories: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/win2d): Win2D drawing surfaces, from the Microsoft.UI.Reactor.Advanced package.

### Modifiers

- [Modifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers): Fluent extension methods that change layout, appearance, input and behavior.

#### Common modifiers

- [Modifiers: Layout and spacing](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout-and-spacing): Size, margin, padding, alignment and the attached layout properties.
- [Modifiers: Appearance](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/appearance): Background, foreground, borders, corners, opacity, transforms, styles and theme.
- [Modifiers: Typography](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/typography): Fonts, text alignment, wrapping, trimming and other text formatting.
- [Modifiers: Accessibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/accessibility): Automation names, landmarks, live regions and other accessibility properties.
- [Modifiers: Focus and keyboard](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/focus-and-keyboard): Tab order, access keys, directional focus and focus traps.
- [Modifiers: Input and events](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/input-and-events): Pointer, keyboard, gesture and drag and drop events, and whether an element takes input.
- [Modifiers: Lifecycle and identity](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/lifecycle): Keys, refs, mount and unmount callbacks, size changes and context values.
- [Modifiers: Animation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/animation): Transitions, keyframes, layout animations, interaction states and scroll-linked animation.
- [Modifiers: Tooltips and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/tooltips-and-flyouts): Tooltips, flyouts and context flyouts attached to any element.
- [Modifiers: Validation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/validation): Validators, required fields and error styling.
- [Modifiers: Native properties](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties): The Set modifier, which changes the real WinUI control directly.

#### Control modifiers

- [Control modifiers: Shared controls](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls): Modifiers that several kinds of controls share, such as headers, placeholders and selection events.
- [Control modifiers: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout): Modifiers that only the controls in the Layout area have.
- [Control modifiers: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/buttons): Modifiers that only the controls in the Buttons area have.
- [Control modifiers: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/input): Modifiers that only the controls in the Input area have.
- [Control modifiers: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/collections): Modifiers that only the controls in the Collections area have.
- [Control modifiers: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/navigation): Modifiers that only the controls in the Navigation area have.
- [Control modifiers: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts): Modifiers that only the controls in the Dialogs and flyouts area have.
- [Control modifiers: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media): Modifiers that only the controls in the Media and icons area have.
- [Control modifiers: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shapes): Modifiers that only the controls in the Shapes area have.
- [Control modifiers: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info): Modifiers that only the controls in the Status and info area have.
- [Control modifiers: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/forms): Modifiers that only the controls in the Forms area have.
- [Control modifiers: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/interop): Modifiers that only the controls in the Interop area have.
- [Control modifiers: Docking](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking): Modifiers that only the controls in the Docking area have.
- [Control modifiers: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/win2d): Modifiers that only the controls in the Win2D canvas area have.

#### Types

- [AccessibilityModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/AccessibilityModifiers): Advanced accessibility properties (WCAG Tier 2/3). Stored as a lazy sub-record on ElementModifiers to avoid allocating storage for elements that don't need advanced accessibility annotations. All fluent extension methods create/merge this record automatically — developers never need to construct it directly.
- [ElementExtensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementExtensions): Fluent modifier extension methods for elements. Modifiers are stored inline on Element.Modifiers, preserving the concrete type through the entire fluent chain. This means .Set() works after any modifier:
- [ElementExtras](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementExtras)
- [ElementModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementModifiers)
- [LayoutModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/LayoutModifiers): Layout-related modifiers (sizing, alignment, spacing, visibility, theme, logical-direction insets). Stored as a lazy sub-record on ElementModifiers so that the common case of a few fields set allocates a small bucket rather than bloating the parent record. Public properties on ElementModifiers (Padding, Margin, Width, …) read from / write into this sub-record transparently — most callers never see this type.
- [VisualModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/VisualModifiers): Visual-related modifiers (brushes, borders, transforms, opacity). Stored as a lazy sub-record on ElementModifiers in the same pattern as LayoutModifiers. Public properties on ElementModifiers (Foreground, Background, BorderBrush, …) shim through.

### Hosting and windows

- [Hosting and windows](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting): Start the app, open windows and integrate with the Windows shell.

- [Displays](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/displays): Information about the connected displays.
- [File pickers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers): Options for the open file, save file and folder pickers.
- [Launch and activation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/launch): How the app was started, and requests to embed it.
- [Persistence](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/persistence): Stores and scopes that save window placement and persisted state.
- [Taskbar and jump lists](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/taskbar): Types for the taskbar button, its progress, overlay, thumbnail buttons and jump list.
- [Tray icon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/tray-icon): Types for an icon in the notification area.
- [Window events](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/window-events): Event arguments raised by a Reactor window.
- [Window options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/window-options): Enums that describe the style, size and position of a window.
- [XAML interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/xaml-interop): Helpers for hosting Reactor inside an existing XAML app.
- [ReactorApp](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApp)
- [ReactorAppContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorAppContext): The argument to ReactorApp.Run's startup callback. Carries the launch activation; all surface-management operations (open / find a window or tray icon, register events) go directly through the static ReactorApp API — call sites mix freely. (spec 036 §4.3)
- [ReactorApplication](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApplication): Application subclass that implements IXamlMetadataProvider so the native XAML schema context can resolve managed types from XBF theme resources. No App.xaml needed — XamlControlsResources are loaded programmatically. The IXamlMetadataProvider implementation delegates to the WinUI controls' built-in provider so that custom control types (TextCommandBarFlyout, etc.) can be instantiated from XBF theme resources.
- [ReactorHost](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHost): Hosts a Reactor component tree inside a WinUI Window. Manages the render loop: when state changes, re-renders the component and reconciles the virtual tree against the real WinUI control tree.
- [ReactorHostControl](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHostControl): A fully self-contained WinUI ContentControl that hosts a Reactor component tree. Drop this into any vanilla WinUI app — no ReactorApp, ReactorApplication, or special bootstrapping needed. Each instance owns its own Reconciler and render loop.
- [ReactorWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorWindow): Owns one OS top-level Window and one ReactorHost. Created via ReactorApp.OpenWindow. (spec 036 §3.2 / §4.2)
- [RenderStats](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/RenderStats): Snapshot of render loop performance, updated every ~1 second by ReactorHost. Always available: FPS, frame timing, render count. DEBUG builds add per-reconcile element counters from the last render pass.
- [UIThreadOnlyAttribute](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/UIThreadOnlyAttribute)
- [WindowIcon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowIcon): Abstraction over AppWindow.SetIcon and AppWindow.SetIcon. Pass to WindowSpec.Icon, to a tray icon, or to a taskbar overlay. (spec 036 §4.1)
- [WindowKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowKey): Stable identity for a top-level surface within a process. Used by ReactorApp.FindWindow, WindowSpec.Key, and the UseOpenWindow hook to dedupe re-renders that should reuse a window rather than open a new one. (spec 036 §4.4)
- [WindowSpec](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowSpec): Immutable (init-only) declarative description of a top-level Reactor window. Hand to ReactorApp.OpenWindow to open a window; hand to ReactorWindow.Update to diff against the current spec and apply only changed fields.

### Theming

- [Theming](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming): Theme tokens, theme resources, brushes and window backdrops.

- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/enums): The enumerations in this category.
- [BackdropChoice](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/BackdropChoice): Tagged value stored in ElementModifiers.Backdrop. Holds either a BackdropKind selector (the common case, materialized by the host into a built-in WinUI backdrop) or a custom factory delegate (escape hatch for tinted Mica or third-party SystemBackdrop subclasses) — never both, never neither. The "exactly one set" invariant is enforced by the private constructor; construct via BackdropChoice.Of or BackdropChoice.Of.
- [BrushHelper](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/BrushHelper): Color and brush parsing utilities. Supports named colors, hex (#RRGGBB, #AARRGGBB), and direct Color values. Parsed colors are cached by string (an immutable value type, safe to share), but a fresh SolidColorBrush is created per call: a brush is a DependencyObject with thread affinity and mutable Color/Opacity, so a single instance cannot be safely shared across controls.
- [ResourceBuilder](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ResourceBuilder): Fluent builder for per-control resource overrides (WinUI lightweight styling). Each Set() call registers a resource key override that will be injected into the control's FrameworkElement.Resources dictionary at mount time.
- [ResourceOverrides](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ResourceOverrides): Immutable snapshot of per-control resource overrides built by ResourceBuilder. Contains both literal resource values and theme-reactive ThemeRef entries that are re-resolved on theme change.
- [Theme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/Theme): Provides semantic theme tokens and custom resource references. All tokens resolve from WinUI's resource system and automatically adapt when the theme changes (Light ↔ Dark).
- [ThemeRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ThemeRef): A reference to a WinUI theme resource that resolves at render time. Use via Theme tokens or Theme.Ref for custom keys.
- [ThemeResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ThemeResource): Lookup helpers for WinUI theme resources. These resolve against Application.Current.Resources, which includes all merged dictionaries (XamlControlsResources, custom themes, etc.).

### Layout

- [Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout): The flex panel, grid sizes and the attached layout records.

- [Attached layout properties](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/attached): Records that hold the attached properties set by the layout modifiers.
- [FitParent options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent): Options for the FitParent factory, which re-renders size-baked content at its parent's size.
- [Flex enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums): Enums that control the flex layout.
- [GridSize](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/GridSize): Strongly-typed grid track size, used by the typed Microsoft.UI.Reactor.Factories.Grid(GridSize[], GridSize[], Element?[]) factory in place of the legacy string-form ("Auto", "*", "200", "1.5*") tracks. Optional Min and Max properties are available to constrain the track size.
- [GridSizeExtensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/GridSizeExtensions): Fluent extension methods for GridSize to set the optional Min and Max properties.

### Input and commands

- [Input and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input): Commands, element refs, focus, drag and drop, and gestures.

- [Drag and drop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/drag-and-drop): Types for dragging data out of and dropping it onto elements.
- [Element refs](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/element-refs): Refs to mounted controls.
- [Gestures](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/gestures): Gesture events and their options.
- [Command<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command-1): Immutable (init-only) parameterized command descriptor. The action receives an argument of type T, enabling a single command definition to operate on different targets: var delete = new Command<Item> { Label = "Delete", Execute = item => Remove(item) }; MenuItem(delete, selectedItem)
- [Command](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command): Immutable (init-only) command descriptor that bundles an action with its metadata (label, icon, keyboard accelerator, enabled state). Define once, use in any surface: var save = new Command { Label = "Save", Execute = () => Save(), Icon = SymbolIcon("Save") }; AppBarButton(save) // toolbar MenuItem(save) // menu Button(save) // inline
- [CommandBindings](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/CommandBindings)
- [CommandInterop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/CommandInterop): Bridges ICommand (MVVM/CommunityToolkit) to Command, enabling migration from ViewModel-based patterns to Reactor's declarative commanding. var reactorCmd = CommandInterop.FromCommand(viewModel.SaveCommand, "Save", icon: new SymbolIconData("Save"), accelerator: Accelerator(VirtualKey.S, Control));
- [FocusManager](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/FocusManager): Imperative focus helpers (spec 027 Tier 5). These operate on ElementRef refs obtained via the UseElementFocus hook or an explicit .Ref(...) modifier; use them when declarative focus (.Focus(...) form helpers, UIElement.IsTabStop) is not enough.
- [StandardCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/StandardCommand)

### Data

- [Data](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data): Async values, resources, the query cache and data sources.

- [Async values](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/async-values): The value a resource hook returns while it loads, after it loads and after it fails.
- [Column attributes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/column-attributes): Attributes that change how a property shows as a column.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/enums): The enumerations in this category.
- [Paging](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/paging): Types for infinite and paged resources.
- [Query cache](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/query-cache): The process-wide cache that resource hooks share.
- [Sort and filter descriptors](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors): Requests, sort, filter and field descriptors that data sources receive.
- [FocusRevalidationService](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/FocusRevalidationService): Central service that invalidates stale QueryCache entries when the app window is reactivated, so consumers that opted in via ResourceOptions.RefetchOnWindowFocus = true see fresh data after an Alt-Tab. Resources that don't opt in are never touched.
- [IDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/IDataSource): A read-only data source that provides paged access to items.
- [IKeyedDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/IKeyedDataSource): A data source that supports fetching individual items by key.
- [IMutableDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/IMutableDataSource): A mutable data source that supports CRUD operations.
- [IObservableDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/IObservableDataSource): A data source that fires events when data changes.
- [ListDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/ListDataSource)
- [ObservableListDataSource<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/ObservableListDataSource): An observable data source that watches an ObservableCollection for changes and fires DataChanged when items are added, removed, or modified. The collection is the authoritative source — mutations go through the collection, not through the data source's CRUD methods.

### Navigation

- [Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation): Navigation state, routes, lifecycle contexts and page transitions.

- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/enums): The enumerations in this category.
- [Navigation diagnostics](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/diagnostics): Diagnostic events raised by the navigation system.
- [Navigation lifecycle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/lifecycle): Contexts passed to the navigation lifecycle callbacks.
- [Navigation transitions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/transitions): Transitions that play when the navigation host changes pages.
- [DeepLinkMap<TRoute>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/DeepLinkMap): Maps URI patterns to route constructors for deep linking. Patterns use /segment/{param:type} syntax where type is int or string.
- [DeepLinkResult<TRoute>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/DeepLinkResult): Result of a deep link resolution attempt.
- [NavigateOptions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/NavigateOptions): Options for a single navigation action.
- [NavigationEventArgs<TRoute>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/NavigationEventArgs): Event args fired after a successful navigation.
- [NavigationHandle<TRoute>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/NavigationHandle): Public API for controlling navigation. Wraps a NavigationStack with a safe, read-heavy interface. Obtained via UseNavigation hook.
- [NavigationState<TRoute>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/NavigationState): A snapshot of a NavigationHandle<TRoute>'s full state: the back stack, the currently active route, and the forward stack. Obtained from NavigationHandle.GetState and restored via NavigationHandle.SetState.
- [RouteArgs](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/RouteArgs): Provides typed access to parameters extracted from a URI pattern match.

### Animation

- [Animation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation): Transitions, curves, keyframes, interaction states and scroll-linked animation.

- [Curves and easing](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/curves): Curves that shape the timing of an animation.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/enums): The enumerations in this category.
- [Implicit and theme transitions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/implicit): Transitions WinUI runs when a property or a child collection changes.
- [Interaction states](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/interaction-states): Animations that follow pointer over, pressed and focus states.
- [Keyframes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/keyframes): Types for keyframe animations.
- [Scroll-linked animation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/scroll): Animations driven by the scroll position.
- [Transitions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/transitions): Enter and exit transitions for elements.
- [AnimationConfig](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/AnimationConfig): Configuration for the .Animate() modifier — declaration-site implicit animation on compositor Visual properties. Stored on the Element base record.
- [AnimationScope](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/AnimationScope): Provides ambient animation context via [ThreadStatic] fields. When a curve is active, property changes in the reconciler's ApplyModifiers route through compositor animations instead of direct property assignment.
- [Animations](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/Animations): Transactional animation entry points — the SwiftUI withAnimation { … } analog. See spec 042 §6.
- [CompositorProvider](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/CompositorProvider): Static accessor for the current Compositor instance.
- [StaggerConfig](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/animation/StaggerConfig): Stagger configuration for container children animations.

### Accessibility

- [Accessibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility): The accessibility scanner, its diagnostics and semantic panels.

- [A11yContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/A11yContext): Rich contextual information harvested from the element tree during the scan. An AI agent uses this to generate semantically correct accessible names without needing to re-read the source code.
- [A11yDiagnostic](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/A11yDiagnostic): A single accessibility diagnostic finding from the scanner. Each finding maps to a specific WCAG 2.1 criterion and includes rich contextual information so an AI agent can generate intelligent fixes from the JSON export alone.
- [A11yFixSuggestion](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/A11yFixSuggestion): Tells an AI agent exactly which modifier to add and what value to use.
- [AccessibilityScanner](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/AccessibilityScanner): Post-reconciliation accessibility scanner that walks the Reactor virtual element tree and produces structured diagnostics. Intended for DEBUG builds only — call via ReactorHostControl.EnableAccessibilityDiagnostics.
- [SemanticDescription](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/SemanticDescription): Describes the semantic role, value, and range of a composite component for assistive technology. Used with the .Semantics() modifier.
- [SemanticPanel](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/SemanticPanel): A lightweight WinUI Panel that provides custom automation semantics for composite Reactor components. Wraps a single child and overrides OnCreateAutomationPeer() to expose a custom role, value, and range to screen readers.
- [SemanticPanelAutomationPeer](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/accessibility/SemanticPanelAutomationPeer): Custom AutomationPeer for SemanticPanel. Implements IRangeValueProvider and IValueProvider so screen readers can read the composite component's semantic role, value, and range. Analogous to SwiftUI's .accessibilityRepresentation {} and Compose's Modifier.semantics { role = Role.Slider }.

### Localization

- [Localization](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization): Message keys, string resources, number and date formatting, and right-to-left helpers.

- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/enums): The enumerations in this category.
- [DateFormatOptions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/DateFormatOptions)
- [IStringResourceProvider](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IStringResourceProvider): Abstracts string resource loading so that the localization system can be tested without MRT/ResourceLoader.
- [IntlAccessor](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlAccessor): Provides locale-aware message formatting, number/date formatting, and text direction for the active locale. Obtained via UseIntl() hook.
- [IntlContexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/IntlContexts): Context-based locale context. The LocaleProvider component provides an IntlAccessor to its subtree via this context. Components consume it via UseIntl() or UseContext(IntlContexts.Locale).
- [MessageCache](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/MessageCache): Caches MessageFormatter instances per locale. Each formatter internally caches compiled ICU patterns, so we only need one instance per locale.
- [MessageKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/MessageKey): Identifies a localizable message by namespace and key. Namespace corresponds to the .resw file name (e.g., "Common" for Common.resw). Key is the data name within the .resw file.
- [NumberFormatOptions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/NumberFormatOptions)
- [PseudoLocalizer](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/PseudoLocalizer): Transforms strings for pseudolocalization testing: - Replaces ASCII chars with accented equivalents - Wraps in [!! ... !!] markers - Pads ~30% longer to simulate text expansion - Preserves ICU syntax ({variables}, {count, plural, ...}) untouched
- [ReactorStringKeys](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStringKeys): Keys for the strings Reactor itself renders into an app: placeholder and error text, default button and command labels, validation messages, and the names and announcements read by screen readers. Each constant's documentation shows its English default.
- [ReactorStrings](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStrings): Resolves the strings Reactor itself renders into an app (see ReactorStringKeys), so an app can translate or reword them per locale.
- [ReswResourceProvider](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReswResourceProvider): Production implementation of IStringResourceProvider that reads .resw files directly from disk as XML.
- [RtlHelper](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/RtlHelper): Determines text direction for a locale based on CLDR data.

### Controls

- [Controls](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls): Item data records and support types for the property grid, masked input and virtual lists.

- [Collection items](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/collection-items): Records and enums for tree, swipe and items view content.
- [Data grid](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/data-grid): The data grid component, its state, column builders and cell contexts. From the Microsoft.UI.Reactor.Advanced package.
- [Icon data](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/icons): Records that describe an icon.
- [Masked input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/masked-input): The mask engine and formatters behind MaskedTextBox.
- [Menu and command bar items](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/menu-items): Records that describe menu, menu bar, command bar and keyboard accelerator items.
- [Navigation items](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/navigation-items): Records that describe items of navigation controls.
- [Property grid attributes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/property-grid-attributes): Attributes that change how the property grid shows a property.
- [Property grid templates](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/property-grid-templates): Delegates and metadata the property grid uses to build its rows.
- [Rich text](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/rich-text): Inline records for rich text blocks.
- [Virtual list](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/virtual-list): Support types for the virtual list.
- [PropertyGridComponent](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/PropertyGridComponent): The core PropertyGrid component. Uses FlexColumn layout with FlexRow per property row. Category headers and property expand/collapse use a single shared state dictionary.
- [PropertyGridDefaults](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/PropertyGridDefaults): Default rendering templates for PropertyGrid — compact Windows 11 layout. Uses FlexRow per property row: fixed 160px label, grow-1 editor.

### Validation

- [Validation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation): Validators, validation contexts and error styling for forms.

- [Attached validation state](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/attached): Records that hold the validation state stored on an element.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/enums): The enumerations in this category.
- [ErrorBubbling](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ErrorBubbling): Helpers for filtering and processing validation messages through the visualizer hierarchy.
- [ErrorStyling](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ErrorStyling): Default error styling configuration. Uses WinUI theme resource names.
- [FormFieldHelpers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/FormFieldHelpers): Helpers for FormField rendering logic.
- [IAsyncValidator](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/IAsyncValidator): An asynchronous validator for operations that require I/O (e.g., server-side uniqueness checks).
- [IValidator](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/IValidator): A synchronous validator that checks a value and returns a validation message on failure.
- [Validate](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/Validate): Factory methods for built-in validators.
- [ValidateExtensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidateExtensions): Fluent extension methods for attaching validation to Reactor elements.
- [ValidationContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidationContext): Collects, queries, and manages validation messages for a form or section of a component tree. Thread-safe: all mutation and query methods are synchronized.
- [ValidationContexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidationContexts): Provides the Context definition for propagating ValidationContext through the tree.
- [ValidationMessage](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidationMessage): An immutable validation message associated with a specific field.
- [ValidationReconciler](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidationReconciler): Helpers for running validation within a component's render cycle. Validation runs after state updates and before the returned element tree is reconciled. Results are available to visualizers in the same render pass.
- [ValidationRuleDsl](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/validation/ValidationRuleDsl): DSL factory methods for ValidationRule elements.

### Diagnostics

- [Diagnostics](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics): Tracing, source maps, component snapshots and developer tools hosting.

- [Developer tools hosting](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/devtools): Types the developer tools use to start inside an app.
- [Diagnostic snapshots](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/snapshots): Snapshots of the component tree that the diagnostics API returns.
- [ReactorEvent](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/ReactorEvent): A single event captured from the Microsoft-UI-Reactor EventSource, delivered to subscribers of ReactorTrace.Subscribe.
- [ReactorSourceMap](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/ReactorSourceMap): Spec 010 — runtime switch and read path for Reactor source mapping.
- [ReactorSourceTransparentAttribute](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/ReactorSourceTransparentAttribute): Spec 010 — marks a helper method as source-transparent: elements it returns are attributed to the line that CALLED it, not to the line inside it that ran the DSL factory.
- [ReactorTrace](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/diagnostics/ReactorTrace): In-process subscription helper for the Microsoft-UI-Reactor EventSource. Lets an app developer (or an internal surface such as an ILogger bridge or a debug overlay) observe framework events without writing an EventListener subclass.

### Extensibility

- [Extensibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility): The control protocol, control descriptors, the reconciler and element pooling.

- [Children strategies](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/children-strategies): Records that tell the reconciler how a control holds its children.
- [Descriptor callbacks](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/descriptor-delegates): Delegates and attributes used by control descriptors.
- [Handler contexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/lifecycle-contexts): Contexts passed to an element handler when it mounts, updates or unmounts a control.
- [ReactorBinding<TElement>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ReactorBinding-1): Spec 047 §9 / §14 Phase 1 (1.6) — per-binding event helper.
- [ControlDescriptor<TElement, TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ControlDescriptor): Spec 047 §6 / §14 Phase 2 (Q1 spike) — declarative control description.
- [ControlRegistry](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ControlRegistry)
- [DescriptorHandler<TElement, TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/DescriptorHandler): Spec 047 §6 / §14 Phase 2 (Q1 spike) — interpreter that drives a ControlDescriptor<TElement, TControl> against the v1 protocol surface.
- [ElementPool](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ElementPool): Per-CLR-type pool (cap 32 per lane) that recycles unmounted WinUI FrameworkElement instances.
- [ElementSlotOptions<TElement, TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ElementSlotOptions): Describes an owned element slot for ControlDescriptor.ElementSlot: a control property that shows a Reactor child element, optionally falling back to a string.
- [IDecoratorElementHandler<TElement>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/IDecoratorElementHandler): Spec 047 §14 Phase 3 completion — decorator-style V1 handler contract for elements whose returned UIElement identity may change on update or whose unmount disposition diverges from the standard pool-return.
- [IElementHandler<TElement, TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/IElementHandler): Spec 047 §4 / §14 Phase 1 (1.6) — author-facing handler contract for porting a control onto the v1 protocol.
- [PoolPolicy<TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/PoolPolicy): Spec 047 §13 Q18 / §14 Phase 1 (1.5) — author-facing pool policy.
- [PropEntry<TElement, TControl>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/PropEntry): Spec 047 §6 / §14 Phase 2 (Q1 spike) — base class for descriptor entries declared on a ControlDescriptor<TElement, TControl>.
- [ReactorBinding](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ReactorBinding)
- [ReactorFeatureFlags](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/ReactorFeatureFlags): Process-wide switches for opt-in diagnostics. Each flag is a plain mutable boolean so apps can flip it on startup, and each defaults to false.
- [Reconciler](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/extensibility/Reconciler): The reconciler diffs old and new element trees and patches the real WinUI control tree.

### Charting

- [Charting](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting): Charts, the D3 scales, shapes and layouts behind them, and chart accessibility. From the Microsoft.UI.Reactor.Advanced package.

- [Chart accessibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/chart-accessibility): Descriptors, palettes and the contrast checks that make charts accessible.
- [D3: arrays and statistics](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-data): Binning, bisection, extents, grouping, ranges, ticks, statistics and random numbers.
- [D3: color, format and interpolation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-color-and-format): Colors, number formatting, easing and interpolators.
- [D3: contours, Delaunay and polygons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-geometry): Contour generators, Delaunay triangulation, Voronoi diagrams and polygon helpers.
- [D3: layouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts): Hierarchy, treemap, pack, partition, chord, Sankey and force layouts.
- [D3: scales](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-scales): Scales that map data values to positions, sizes and colors.
- [D3: shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-shapes): Line, area, arc, pie, stack, link and symbol generators, curves and the path builder.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/enums): The enumerations in this category.
- [ChartElement<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ChartElement)
- [ChartHandle<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ChartHandle): Handle returned by OnReady — exposes the underlying Canvas for escape-hatch scenarios.
- [ChartRange](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ChartRange): Represents a range of x-axis values selected via brush interaction.
- [Charts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/Charts): Static factory methods that integrate D3 charting into Reactor's declarative model. Import with: using static Microsoft.UI.Reactor.Charting.Charts;
- [D3Charts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/D3Charts): Static factory methods for declarative D3 chart drawing. Import with: using static Microsoft.UI.Reactor.Charting.D3Charts;
- [ForceGraphElement](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForceGraphElement): Force-directed graph element for Reactor's virtual tree. Pure renderer — draws nodes, links, labels from a ForceSimulation's current state. Interaction (drag, animation) is the caller's responsibility.
- [ForceGraphHandle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForceGraphHandle): Exposes the live simulation and WinUI elements so callers can implement drag, animation, hover, or any other interaction outside the library.
- [ForcedColorsTheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForcedColorsTheme): Holds the actual system high-contrast colors queried from UISettings.GetColorValue. The host populates this each render cycle so chart brushes adapt to the user's chosen high-contrast theme (including custom themes).
- [PieChartElement<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/PieChartElement)
- [PieChartHandle<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/PieChartHandle): Handle returned by OnReady — exposes the underlying Canvas for escape-hatch scenarios.
- [PieSliceLayout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/PieSliceLayout): Layout metadata for a single pie slice, supplied to PieChartElement.LabelView callbacks. Centroid coordinates are absolute within the chart canvas; angles are radians measured clockwise from 12 o'clock (matches d3-shape semantics).
- [TreeChartElement<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/TreeChartElement): Tree diagram element for Reactor's virtual tree — renders as native D3 elements.
- [TreeChartHandle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/TreeChartHandle): Handle returned by OnReady — exposes the underlying Canvas for escape-hatch scenarios.

### Docking

- [Docking](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking): The dock layout model, its events, persistence and the native window interop. From the Microsoft.UI.Reactor.Advanced package.

- [Dock events](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/events): Event arguments the dock manager raises.
- [Docking diagnostics](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/diagnostics): A log of the operations the dock manager performed.
- [Docking strings](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/strings): Resource keys and default strings for the docking UI.
- [Layout model](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model): The nodes, panes and targets that make up a dock layout.
- [Layout persistence](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/persistence): Save, load and migrate dock layouts.
- [Native window interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/native): Floating windows, display bounds and the layout snapshots exchanged with native code.
- [DockContexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/DockContexts): Context slots used to surface docking state to function components via the DockHooks hooks. Spec 045 §5.3.11; tracking §2.17.
- [DockHostModel](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/DockHostModel): Internal source-of-truth for a DockManager host's runtime layout state. Mutations land here first and re-render the reconciled element tree; the declarative DockManager.Layout prop is the controlled input, the model is the live state, and OnLayoutChanged closes the loop (spec 045 §5.3.10).
- [DockLayoutOps](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/DockLayoutOps): Spec 046 §6.4 — public façade over the layout-tree operations apps need to build, mutate, and inspect a DockNode tree programmatically (e.g. an "Open new document" button that should route through role-aware DockTarget.Center insert, or a "Close pane" handler that needs the spec-046 reserved-empty rule applied).
- [IDockAdapter](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockAdapter): App-supplied adapter for two paths the wrapper can't infer from the declarative DockManager.Layout alone: content rehydration after layout-JSON restore, and custom floating-window title bar chrome.
- [IDockLayoutMigration](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockLayoutMigration): Layout-JSON schema migration step. Registered with the layout-migration registry exposed on DockManager (Phase 2 wiring); the loader resolves an ordered ladder (FromVersion→ToVersion, applied sequentially) when a persisted layout is loaded under a newer schema target.
- [IDockLayoutStrategy](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockLayoutStrategy): Insertion-policy hook applied when a pane is added to the layout (programmatic insert, drag-drop landing, JSON restore). Apps register a strategy on DockManager.LayoutStrategy.

### Markdown

- [Markdown](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown): Markdown rendering options, parser callbacks and text selection. From the Microsoft.UI.Reactor.Advanced package.

- [Delegates](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/delegates): The delegate types in this category.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/enums): The enumerations in this category.
- [Parser block and span details](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/parser-details): Details the Markdown parser passes for each block and span.
- [MarkdownAdmonition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/MarkdownAdmonition): A GitHub-style alert (> [!NOTE], [!TIP], [!IMPORTANT], [!WARNING], [!CAUTION]) passed to MarkdownOptions.Admonition.
- [MarkdownLink](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/MarkdownLink): A Markdown link passed to MarkdownOptions.LinkBuilder.
- [MarkdownOptions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/MarkdownOptions): Options for customizing how markdown is rendered to Reactor elements. All callback properties are optional — null means use the default rendering.
- [MarkdownTextSelection](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/MarkdownTextSelection): Message-bounded, opt-in semantic text selection for Markdown and custom content.
- [MarkdownTextSelectionOptions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/markdown/MarkdownTextSelectionOptions): Copy policy for one selection scope; a non-null parser value only enables semantic surfaces.

### Win2D canvas

- [Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/win2d): Handlers behind the Win2D canvas elements. From the Microsoft.UI.Reactor.Advanced package.

- [Win2DAnimatedCanvasHandler](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/win2d/Win2DAnimatedCanvasHandler): V1 handler that mounts, updates, and unmounts Win2DAnimatedCanvasElement instances.
- [Win2DCanvasHandler](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/win2d/Win2DCanvasHandler): V1 handler that mounts, updates, and unmounts Win2DCanvasElement instances.
- [Win2DVirtualCanvasHandler](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/win2d/Win2DVirtualCanvasHandler): V1 handler that mounts, updates, and unmounts Win2DVirtualCanvasElement instances.

## How it works

### Runtime

- [Architecture Overview](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/architecture-overview): This page maps Reactor's runtime end-to-end so the rest of the Under-the-hood track has a shared diagram to point at.
- [Reactivity Model](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reactivity-model): This page is the why behind the hooks surface. If you've come from XAML and INotifyPropertyChanged, the change of model is larger than the syntax.
- [Hooks Internals](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/hooks-internals): One description of the storage shape behind every hook — enough to debug a HookOrderException, predict whether UseState returns a stable setter, and know when reaching for UseRef is correct.
- [Reconciliation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation): This page absorbs the legacy docs/reference/reconciliation.md. The goal is one place to learn how Reactor diffs trees — the same information, in the structure the rest of the guide uses, plus the source pointers that let you verify it.
- [Effects Scheduling](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/effects-scheduling): This page is about when UseEffect fires and why.
- [Threading and Dispatch](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch): Microsoft.UI.Reactor (Reactor) has one UI thread invariant: the reconciler, every hook setter, and every WinUI property write must happen on the thread that captured the dispatcher at app bootstrap.
- [Element Pool](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/element-pool): The Microsoft.UI.Reactor (Reactor) element pool recycles unmounted WinUI controls so a scroll-heavy list or fast-mounting subtree doesn't allocate a fresh TextBlock / Button / Border on every render.

### Controls

- [The Control Reconciler Protocol](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/control-reconciler-protocol): This page documents the data path between the reconciler and the WinUI control it edits. It is for anyone extending Reactor with a new native control, or debugging why an existing element does not update the way it should.
- [Extending Reactor with Native Controls](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/extending-reactor-controls): How to wrap a native Windows control as a Reactor element — a third-party WinUI control, a custom Control subclass, or an existing WinUI control that the built-in catalog has not yet covered.
- [Modifier System](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/modifier-system): This page is the runtime view of the same fluent chain that Styling introduces from the surface.

### Input and motion

- [Animation Pipeline](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/animation-pipeline): This page maps the four authoring surfaces onto the underlying compositor and explains the trade-offs that pick one surface over another.
- [Focus and Input Internals](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/focus-and-input-internals): This page covers the input subsystem from the routed-event boundary through the Reactor hooks that observe it.

### Tooling

- [Source Mapping](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/source-mapping): "Source mapping" in Microsoft.UI.Reactor (Reactor) is the chain that ties a runtime artifact — an ETW event, a devtools overlay highlight, a thrown exception — back to the C# source that produced it.
- [Analyzer Architecture](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/analyzer-architecture): This page walks through the Reactor analyzer pipeline end-to-end: how a diagnostic descriptor wires into the C# compilation, what happens on each InvocationExpression, and how to add your own rule.
- [DevTools Internals](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/devtools-internals): What is left of Reactor's own devtools is the preview host in the deprecated Microsoft.UI.Reactor.Devtools package. The VS Code live preview and the Visual Studio embedded preview run on it. Everything else is the WinUI DevTools in the winapp CLI.
- [Perf Instrumentation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/perf-instrumentation): This page covers what Reactor publishes, where to read it, and how to get a clean trace.

## RSS Feeds

- [Reactor — Changelog](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog/rss.xml)

## Agent resources

- [llms-full.txt](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/llms-full.txt): The full Markdown of every page in one file.
- [Page Markdown](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/index.md): Append `.md` to any page URL to fetch that page as raw Markdown.
- [JSON API](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/api/docs/pages.json): Page index of the JSON docs API; each entry links the page's JSON and Markdown forms. Described by the OpenAPI document at https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/openapi.json.
- [Agent skills](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/.well-known/agent-skills/index.json): Agent Skills discovery index of the skills this site publishes.
- [API catalog](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/.well-known/api-catalog): RFC 9727 linkset of the APIs documented here.
- [AI catalog](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/.well-known/ai-catalog.json): ARD manifest of the agent-facing resources on this site (MCP server, skills, APIs).
- [agent-readability.json](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/agent-readability.json): Manifest of every agent-facing artifact on this site.
- [Sitemap](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/sitemap.xml): Every indexable page URL with its last-modified date.
