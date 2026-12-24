---
name: reactor
description: "Read the Reactor docs instead of answering from memory. Declarative UI framework for native Windows desktop apps in pure C#. Use when a task involves Reactor: how it works, how to set it up or configure it, or its API."
---

# Reactor

Declarative UI framework for native Windows desktop apps in pure C#.

This skill points you at the Reactor docs, at https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19. When a task involves Reactor, read the relevant page before relying on what you remember: the docs are the source of truth, and they change.

## Reading the docs

- Any page as Markdown: add `.md` to its URL (the home page is https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/index.md). Every page link below already points at the Markdown.
- [llms.txt](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/llms.txt): every page with a one-line summary.
- [llms-full.txt](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/llms-full.txt): every page in one file, for when you need all of it.
- [JSON API](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/api/docs/pages.json): the page index, with each page as JSON and Markdown.
- [Changelog](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/changelog.md): release notes, newest first.

## Pages

### API reference

- [API reference](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference.md): The API reference lists every public type, hook, factory method and modifier in Reactor. It is generated from the XML doc comments in the source code.

#### Hooks

- [Hooks](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks.md): State, effects, context and the other hooks a component calls from Render.

##### State

- [UseCollection](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCollection.md): Subscribes to an ObservableCollection and re-renders on Add/Remove/Reset. Returns the collection as IReadOnlyList.
- [UseExternalStore](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseExternalStore.md): Subscribes to an external store that exposes a current snapshot getter. Re-renders only when a change notification yields a different snapshot.
- [UseObservable](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservable.md): Subscribes to an INotifyPropertyChanged source and re-renders when any property changes. Returns the same source object.
- [UseObservableProperty](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableProperty.md): Subscribes to a specific property on an INotifyPropertyChanged source. Re-renders only when that property changes.
- [UseObservableTree](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableTree.md): Observes an object and all nested INotifyPropertyChanged values reachable through its properties. Re-renders when any property at any depth changes. Automatically subscribes/unsubscribes as property values change.
- [UsePersisted](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UsePersisted.md): Like UseState, but the value survives unmount/remount via an in-memory cache. On first mount, uses cached value if available, otherwise uses initialValue. Value is saved to cache on unmount.
- [UseReducer](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducer.md): Declares a piece of state with a functional updater variant. The updater receives the previous value and returns the next. Cross-thread updater calls are auto-marshaled onto the captured UI dispatcher (same semantics as UseState); pass threadSafe: true for locked in-place updates that serialize many concurrent writers without an intervening UI tick.
- [UseRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseRef.md): Returns a mutable ref object that persists across renders.
- [UseState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseState.md): Declares a piece of state. Returns (currentValue, setter). Must be called in the same order every render (just like React hooks).

##### Effects and memoization

- [UseCallback](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCallback.md): Returns a stable callback reference that doesn't change between renders.
- [UseEffect](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseEffect.md): Runs a side effect after render, once the whole render pass is applied to WinUI. The effect re-runs when any dependency changes. Pass no dependencies for "run once on mount" semantics.
- [UseMemo](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemo.md): Memoizes a computed value, recomputing only when dependencies change.
- [UseMemoCells](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCells.md): Memoize cell construction for items. On the first render the builder runs for every index; on subsequent renders, an item that compares Object.Equals against the previous render's value at the same index reuses the previous element. Any change to dependencies invalidates the entire cache and rebuilds every cell.
- [UseMemoCellsByIndex](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCellsByIndex.md)
- [UseMemoCellsByKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemoCellsByKey.md): Memoize cell construction keyed by keySelector. Cells are reused when both the item's key and value match the previous render. Keys that recur with mutated content rebuild that cell only. Reordered keys reuse cells (the reconciler's keyed- children path keeps the underlying control without unmount/remount).

##### Context

- [UseContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseContext.md): Reads the nearest ancestor's provided value for the given context. Returns the context's DefaultValue if no provider exists in the ancestor chain. Follows hook rules — must be called in the same order every render.
- [UseIntl](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIntl.md): Returns an IntlAccessor for the current locale. Re-renders this component when the locale changes via a parent LocaleProvider. If no LocaleProvider is present, returns a default accessor using the OS locale. Uses Context internally — the context system handles re-renders automatically.

##### Data and commands

- [UseCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCommand.md)
- [UseDataSource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDataSource.md): Projects an IDataSource<T> through UseInfiniteResource, surfacing its pages as an InfiniteResource<TItem>. Deps are identity-based on source and value-based on the request descriptors, so a new sort/filter/search restarts the pagination cleanly.
- [UseInfiniteResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseInfiniteResource.md): Returns the InfiniteResource<TItem> owned by this hook slot. The resource's state is driven by fetchPage; deps controls cache-keying and deps-change restart.
- [UseMutation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMutation.md): Registers a Mutation<TInput, TResult> for this hook slot. The handle is stable across renders (pass it to buttons, context menus, etc.).
- [UseResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseResource.md): Runs an async fetch keyed on deps, returning an AsyncValue<T> that tracks the fetch's lifecycle. The hook owns the cancellation token, stores results in cache, and re-renders when new results land.

##### Forms and validation

- [UseChildValidationContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseChildValidationContext.md): Creates a child validation context independent from any parent. Returns both the child context and the parent (if one exists). The child collects its own messages; use the parent reference to bubble manually.
- [UseValidationContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseValidationContext.md): Returns the nearest ancestor's ValidationContext, or creates a new one scoped to this component. The created context persists across re-renders.

##### Windows and display

- [UseBreakpoint](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseBreakpoint.md): Returns true when the given window's width is >= minWidth. Re-renders when the window resizes across the breakpoint.
- [UseClosingGuard](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseClosingGuard.md): Registers a synchronous "can the window close right now?" predicate. Multiple guards stack — any returning false cancels the close. Runs on the UI thread; for async confirmation, return false and re-trigger ReactorWindow.Close from the dialog callback. No-op outside a window. (spec 036 §7 / §13.4)
- [UseDisplays](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDisplays.md): Returns the current display snapshot and re-renders when the display layout changes.
- [UseDpi](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDpi.md): Returns the current per-window DPI (ReactorWindow.Dpi) and re-renders on DPI change. Returns the system primary-monitor DPI when called outside a window. (spec 036 §5.2)
- [UseIsActive](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsActive.md): Subscribes to the host window's activation events and re-renders on change. Returns true outside a window (the surface is "active" while shown). (spec 036 §7)
- [UseIsCovered](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsCovered.md): Returns a covered hint from the host window's z-order transitions and re-renders on change. The value is not pixel-accurate occlusion state.
- [UseOpenWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseOpenWindow.md): Open or reuse a secondary window keyed by key. Renders that pass the same key share the same ReactorWindow; if the spec changes across renders the live window is updated via ReactorWindow.Update. The returned handle is identity-stable across renders so long as the key is stable.
- [UseTrayIcon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseTrayIcon.md): Open (or reuse-by-TrayIconSpec.Key) a system-tray icon scoped to the calling component. The icon closes automatically on unmount — that's the only difference from ReactorApp.OpenTrayIcon, which is app-scoped and keeps the icon alive until explicit ReactorTrayIcon.Close.
- [UseWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindow.md): Resolves the ReactorWindow whose host renders this component — including nested components and virtualized rows realized outside the host's render pass — or null when it has no owning window (tray-flyout content, ReactorHostControl embeds). O(1) field read; no subscription, no re-render trigger. (spec 036 §7 / §7.1)
- [UseWindowAspectRatio](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowAspectRatio.md): Applies a lifetime-bound width/height aspect lock to the owning window. Last mounted hook wins; unmounting restores the previous writer.
- [UseWindowDragMove](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowDragMove.md): Returns a stable callback that starts a framework-managed window drag/move loop (cursor polling + AppWindow.Move at ~60Hz until the left mouse button is released).
- [UseWindowPosition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowPosition.md): Subscribes to the host window's PositionChanged event and re-renders on change. Returns (0, 0) outside a window. (spec 054 §5.5)
- [UseWindowSize](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowSize.md): Returns (width, height) of the given window and re-renders when the window resizes.
- [UseWindowState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowState.md): Subscribes to the host window's StateChanged event and re-renders on change. Returns WindowState.Normal outside a window. (spec 036 §7)

##### Theme and accessibility

- [UseAnnounce](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnnounce.md): Creates an AnnounceHandle for making screen reader announcements. The handle persists across re-renders.
- [UseColorScheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseColorScheme.md): Returns the app-global ColorScheme — ColorScheme.Light or ColorScheme.Dark, read from Application.Current.RequestedTheme.
- [UseHighContrast](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrast.md): Returns true when the system is in a High Contrast (forced colors) theme. Automatically re-renders the component when high contrast is toggled.
- [UseHighContrastScheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrastScheme.md): Returns the high contrast scheme name (e.g., "High Contrast Black", "High Contrast White") or null if not in high contrast mode. Automatically re-renders the component when the scheme changes.
- [UseIsDarkTheme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsDarkTheme.md): Convenience wrapper — returns true when the app-global color scheme is ColorScheme.Dark. Exactly UseColorScheme() == ColorScheme.Dark, so it inherits that hook's semantics: it does not observe per-element RequestedTheme.
- [UseReducedMotion](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducedMotion.md): Returns true when the user or system prefers reduced motion (e.g., Windows "Show animations" is off, or SPI_GETCLIENTAREAANIMATION returns false). Automatically re-renders the component when the preference changes.

##### Animation

- [UseAnimatedValue](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnimatedValue.md): Returns a value that eases toward target once per rendered frame, and re-renders the component on each step until the value lands on the target.

##### Focus and element refs

- [UseElementFocus](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseElementFocus.md): Creates (or retrieves) a component-scoped ElementRef and pairs it with a RequestFocus action. Bind the ref to an element via .Ref(ref). Calling RequestFocus schedules FocusManager.Focus on the UI dispatcher; if the ref's target has not mounted yet the call is a no-op.
- [UseElementRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseElementRef.md): Returns a stable ElementRef<T> for the current component scope.
- [UseFocus](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseFocus.md): Creates and returns a FocusManager scoped to this component. The manager persists across re-renders.
- [UseFocusTrap](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseFocusTrap.md): Creates a focus trap handle that traps keyboard focus within a container when active. Use with the .FocusTrap() element modifier.

##### Navigation

- [UseNavigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigation.md): Child mode: retrieves an ancestor's NavigationHandle<TRoute> from context. Throws if no ancestor provides one (i.e., no root UseNavigation with a NavigationHost exists above this component in the tree).
- [UseNavigationLifecycle](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigationLifecycle.md): Registers lifecycle callbacks that fire during navigation events.
- [UseSystemBackButton](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseSystemBackButton.md): Subscribes to Alt+Left and VirtualKey.GoBack keyboard events on the given window's content to call NavigationHandle.GoBack. Unsubscribes on unmount.

##### Docking

- [UseActivePaneKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseActivePaneKey.md): Returns the active pane's DockableContent.Key, or null when no pane is active. Re-renders the consumer only when the active key changes (selector-style scope).
- [UseDockHost](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockHost.md): Returns the nearest enclosing DockHostModel, or null when the component is rendered outside any docking host.
- [UseDockLayout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockLayout.md): Returns a wide snapshot of the dock layout — re-renders the consumer on any structural change. Documented as "used sparingly — devtools, not pane content."
- [UseDockPanePersisted](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockPanePersisted.md): Per-pane persisted state. Auto-prefixes the supplied key with pane:<paneKey>: so two panes that share a key name (e.g. "scrollOffset") get independent stored values instead of trampling each other in the underlying WindowPersistedScope.
- [UseDockState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDockState.md): Returns the enclosing pane's current dock state (Docked / Floating / AutoHidden / AutoHiddenExpanded / Hidden). Re-renders the consumer only on transitions.
- [UseIsActivePane](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsActivePane.md): Returns true when the \enclosing pane\ is the host's currently-active pane. Re-renders the consumer only on the false ↔ true transition.
- [UsePane](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UsePane.md): Returns identity info for the enclosing pane subtree. Throws InvalidOperationException when called from a component that isn't rendered inside a docked pane.

##### Win2D drawing

- [UseCanvasResources](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCanvasResources.md): Creates resources for the current Win2D shared device, recreates them after CanvasDevice.DeviceLost, and disposes them on unmount.
- [UseDrawCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDrawCommand.md): Memoizes a Win2D draw callback and rebuilds it only when deps change.
- [UseDrawState](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDrawState.md): Creates a stable mutable draw-state reference for Win2D callbacks.

##### Types and options

- [Focus helpers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/focus-helpers.md): The focus manager and the modifiers that the UseFocus hooks work with.
- [Hook results and options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types.md): Small types that hooks return or take as options.
- [Pending](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/pending.md): The Pending element that shows a fallback while resources below it load.

#### Components

- [Components](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components.md): Component base classes, the render context, refs, context and error types.
- [Render errors](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/render-errors.md): Types that describe an error thrown while a component renders.
- [Component<TProps>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component-1.md): Base class for components that receive typed props (e.g., navigation parameters). Props are set by the host before rendering.
- [AppContexts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/AppContexts.md): Static context registrations shared across the Reactor core. Install the cache via ReactorHost bootstrap (or override per test).
- [Callbacks<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Callbacks.md): An opt-in, always-equal wrapper for the delegate (callback) portion of a component's props, so callback identity never forces a re-render.
- [Component](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component.md): Base class for stateful components (like React class components, but using hooks). Components hold a RenderContext that tracks their hook state across re-renders.
- [Context<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Context.md): A typed, named context that can be provided to a subtree and consumed by any descendant. Define as a static field. Provide via .Provide() modifier. Consume via UseContext() hook.
- [ContextBase](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/ContextBase.md): Non-generic base for type-erased storage in the context scope stack.
- [ElementFactory<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/ElementFactory.md): Bridges WinUI's ItemsRepeater/IElementFactory to Reactor's Reconciler. GetElement calls the view builder then mounts; RecycleElement unmounts.
- [IReactorKeyed](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/IReactorKeyed.md): Identity-on-data convention for items rendered into Reactor collection elements (TemplatedListElementBase and LazyStackElementBase) and into hand-built keyed children (FlexColumn(items.Select(... .WithKey(item)))).
- [Observable<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Observable.md): A single-value cell that raises INotifyPropertyChanged.PropertyChanged when Observable.Value is assigned a different value. Exists to let developers declare small pieces of global app state (dev flags, light/dark mode, currently-signed-in user, etc.) in one line without hand-writing an INotifyPropertyChanged class.
- [Optional<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Optional.md): Represents either an explicit value or an unset state.
- [Ref<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Ref.md): A mutable reference that persists across renders (like React's useRef).
- [RenderContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext.md): Passed to function components and provides access to hooks. Each component instance gets its own RenderContext which tracks hook call order.
- [SourceLocation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/components/SourceLocation.md): Spec 010 — the C# source location that produced an Element.

#### Elements

- [Elements](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements.md): The immutable element records that describe each control.
- [Elements: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/layout.md): Panels, stacks, grids, scrolling and other containers.
- [Elements: Text](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/text.md): Text blocks, rich text and the typography factories.
- [Elements: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/buttons.md): Buttons, toggle buttons, split buttons and hyperlink buttons.
- [Elements: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/input.md): Text boxes, check boxes, combo boxes, sliders, pickers and other input controls.
- [Elements: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/collections.md): Lists, grids, trees, flip views and virtualized collections.
- [Elements: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/navigation.md): Navigation views, tabs, pivots, breadcrumbs and the title bar.
- [Elements: Menus and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/menus-and-commands.md): Menus, menu bars, command bars and keyboard accelerators.
- [Elements: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/dialogs-and-flyouts.md): Content dialogs, flyouts, popups and teaching tips.
- [Elements: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/media.md): Images, icons, animated visuals, media playback and person pictures.
- [Elements: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/shapes.md): Rectangles, ellipses, lines, paths and brushes.
- [Elements: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/status-and-info.md): Info bars, badges and progress indicators.
- [Elements: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/forms.md): Form fields, validation rules, validation visualizers and the property grid.
- [Elements: Composition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/composition.md): Components, memoization, error boundaries, conditionals and other structural elements.
- [Elements: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop.md): Hosted XAML content, web views and maps.
- [Elements: Data grid](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/data-grid.md): The data grid and its column factories, from the Microsoft.UI.Reactor.Advanced package.
- [Elements: Docking](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/docking.md): The dock manager and its events, from the Microsoft.UI.Reactor.Advanced package.
- [Elements: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/win2d.md): Win2D drawing surfaces, from the Microsoft.UI.Reactor.Advanced package.

##### Types

- [Element](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element.md): A lightweight, immutable description of a UI node (the "virtual DOM"). Elements are cheap to create and diff — they never touch real controls directly.

#### Factories

- [Factories](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories.md): The DSL factory methods that create element records.
- [Factories: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout.md): Panels, stacks, grids, scrolling and other containers.
- [Factories: Text](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/text.md): Text blocks, rich text and the typography factories.
- [Factories: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/buttons.md): Buttons, toggle buttons, split buttons and hyperlink buttons.
- [Factories: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/input.md): Text boxes, check boxes, combo boxes, sliders, pickers and other input controls.
- [Factories: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/collections.md): Lists, grids, trees, flip views and virtualized collections.
- [Factories: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/navigation.md): Navigation views, tabs, pivots, breadcrumbs and the title bar.
- [Factories: Menus and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/menus-and-commands.md): Menus, menu bars, command bars and keyboard accelerators.
- [Factories: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts.md): Content dialogs, flyouts, popups and teaching tips.
- [Factories: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media.md): Images, icons, animated visuals, media playback and person pictures.
- [Factories: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/shapes.md): Rectangles, ellipses, lines, paths and brushes.
- [Factories: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info.md): Info bars, badges and progress indicators.
- [Factories: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/forms.md): Form fields, validation rules, validation visualizers and the property grid.
- [Factories: Composition](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/composition.md): Components, memoization, error boundaries, conditionals and other structural elements.
- [Factories: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/interop.md): Hosted XAML content, web views and maps.
- [Factories: Data grid](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/data-grid.md): The data grid and its column factories, from the Microsoft.UI.Reactor.Advanced package.
- [Factories: Markdown](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/markdown.md): Rendered Markdown, from the Microsoft.UI.Reactor.Advanced package.
- [Factories: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/win2d.md): Win2D drawing surfaces, from the Microsoft.UI.Reactor.Advanced package.

#### Modifiers

- [Modifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers.md): Fluent extension methods that change layout, appearance, input and behavior.

##### Common modifiers

- [Modifiers: Layout and spacing](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout-and-spacing.md): Size, margin, padding, alignment and the attached layout properties.
- [Modifiers: Appearance](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/appearance.md): Background, foreground, borders, corners, opacity, transforms, styles and theme.
- [Modifiers: Typography](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/typography.md): Fonts, text alignment, wrapping, trimming and other text formatting.
- [Modifiers: Accessibility](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/accessibility.md): Automation names, landmarks, live regions and other accessibility properties.
- [Modifiers: Focus and keyboard](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/focus-and-keyboard.md): Tab order, access keys, directional focus and focus traps.
- [Modifiers: Input and events](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/input-and-events.md): Pointer, keyboard, gesture and drag and drop events, and whether an element takes input.
- [Modifiers: Lifecycle and identity](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/lifecycle.md): Keys, refs, mount and unmount callbacks, size changes and context values.
- [Modifiers: Animation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/animation.md): Transitions, keyframes, layout animations, interaction states and scroll-linked animation.
- [Modifiers: Tooltips and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/tooltips-and-flyouts.md): Tooltips, flyouts and context flyouts attached to any element.
- [Modifiers: Validation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/validation.md): Validators, required fields and error styling.
- [Modifiers: Native properties](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties.md): The Set modifier, which changes the real WinUI control directly.

##### Control modifiers

- [Control modifiers: Shared controls](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls.md): Modifiers that several kinds of controls share, such as headers, placeholders and selection events.
- [Control modifiers: Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout.md): Modifiers that only the controls in the Layout area have.
- [Control modifiers: Buttons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/buttons.md): Modifiers that only the controls in the Buttons area have.
- [Control modifiers: Input](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/input.md): Modifiers that only the controls in the Input area have.
- [Control modifiers: Collections](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/collections.md): Modifiers that only the controls in the Collections area have.
- [Control modifiers: Navigation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/navigation.md): Modifiers that only the controls in the Navigation area have.
- [Control modifiers: Dialogs and flyouts](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts.md): Modifiers that only the controls in the Dialogs and flyouts area have.
- [Control modifiers: Media and icons](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media.md): Modifiers that only the controls in the Media and icons area have.
- [Control modifiers: Shapes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shapes.md): Modifiers that only the controls in the Shapes area have.
- [Control modifiers: Status and info](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info.md): Modifiers that only the controls in the Status and info area have.
- [Control modifiers: Forms](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/forms.md): Modifiers that only the controls in the Forms area have.
- [Control modifiers: Interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/interop.md): Modifiers that only the controls in the Interop area have.
- [Control modifiers: Docking](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking.md): Modifiers that only the controls in the Docking area have.
- [Control modifiers: Win2D canvas](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/win2d.md): Modifiers that only the controls in the Win2D canvas area have.

##### Types

- [AccessibilityModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/AccessibilityModifiers.md): Advanced accessibility properties (WCAG Tier 2/3). Stored as a lazy sub-record on ElementModifiers to avoid allocating storage for elements that don't need advanced accessibility annotations. All fluent extension methods create/merge this record automatically — developers never need to construct it directly.
- [ElementExtensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementExtensions.md): Fluent modifier extension methods for elements. Modifiers are stored inline on Element.Modifiers, preserving the concrete type through the entire fluent chain. This means .Set() works after any modifier:
- [ElementExtras](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementExtras.md)
- [ElementModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/ElementModifiers.md)
- [LayoutModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/LayoutModifiers.md): Layout-related modifiers (sizing, alignment, spacing, visibility, theme, logical-direction insets). Stored as a lazy sub-record on ElementModifiers so that the common case of a few fields set allocates a small bucket rather than bloating the parent record. Public properties on ElementModifiers (Padding, Margin, Width, …) read from / write into this sub-record transparently — most callers never see this type.
- [VisualModifiers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/VisualModifiers.md): Visual-related modifiers (brushes, borders, transforms, opacity). Stored as a lazy sub-record on ElementModifiers in the same pattern as LayoutModifiers. Public properties on ElementModifiers (Foreground, Background, BorderBrush, …) shim through.

#### Hosting and windows

- [Hosting and windows](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting.md): Start the app, open windows and integrate with the Windows shell.
- [Displays](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/displays.md): Information about the connected displays.
- [File pickers](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers.md): Options for the open file, save file and folder pickers.
- [Launch and activation](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/launch.md): How the app was started, and requests to embed it.
- [Persistence](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/persistence.md): Stores and scopes that save window placement and persisted state.
- [Taskbar and jump lists](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/taskbar.md): Types for the taskbar button, its progress, overlay, thumbnail buttons and jump list.
- [Tray icon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/tray-icon.md): Types for an icon in the notification area.
- [Window events](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/window-events.md): Event arguments raised by a Reactor window.
- [Window options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/window-options.md): Enums that describe the style, size and position of a window.
- [XAML interop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/xaml-interop.md): Helpers for hosting Reactor inside an existing XAML app.
- [ReactorApp](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApp.md)
- [ReactorAppContext](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorAppContext.md): The argument to ReactorApp.Run's startup callback. Carries the launch activation; all surface-management operations (open / find a window or tray icon, register events) go directly through the static ReactorApp API — call sites mix freely. (spec 036 §4.3)
- [ReactorApplication](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApplication.md): Application subclass that implements IXamlMetadataProvider so the native XAML schema context can resolve managed types from XBF theme resources. No App.xaml needed — XamlControlsResources are loaded programmatically. The IXamlMetadataProvider implementation delegates to the WinUI controls' built-in provider so that custom control types (TextCommandBarFlyout, etc.) can be instantiated from XBF theme resources.
- [ReactorHost](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHost.md): Hosts a Reactor component tree inside a WinUI Window. Manages the render loop: when state changes, re-renders the component and reconciles the virtual tree against the real WinUI control tree.
- [ReactorHostControl](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHostControl.md): A fully self-contained WinUI ContentControl that hosts a Reactor component tree. Drop this into any vanilla WinUI app — no ReactorApp, ReactorApplication, or special bootstrapping needed. Each instance owns its own Reconciler and render loop.
- [ReactorWindow](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorWindow.md): Owns one OS top-level Window and one ReactorHost. Created via ReactorApp.OpenWindow. (spec 036 §3.2 / §4.2)
- [RenderStats](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/RenderStats.md): Snapshot of render loop performance, updated every ~1 second by ReactorHost. Always available: FPS, frame timing, render count. DEBUG builds add per-reconcile element counters from the last render pass.
- [UIThreadOnlyAttribute](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/UIThreadOnlyAttribute.md)
- [WindowIcon](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowIcon.md): Abstraction over AppWindow.SetIcon and AppWindow.SetIcon. Pass to WindowSpec.Icon, to a tray icon, or to a taskbar overlay. (spec 036 §4.1)
- [WindowKey](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowKey.md): Stable identity for a top-level surface within a process. Used by ReactorApp.FindWindow, WindowSpec.Key, and the UseOpenWindow hook to dedupe re-renders that should reuse a window rather than open a new one. (spec 036 §4.4)
- [WindowSpec](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/WindowSpec.md): Immutable (init-only) declarative description of a top-level Reactor window. Hand to ReactorApp.OpenWindow to open a window; hand to ReactorWindow.Update to diff against the current spec and apply only changed fields.

#### Theming

- [Theming](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming.md): Theme tokens, theme resources, brushes and window backdrops.
- [Enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/enums.md): The enumerations in this category.
- [BackdropChoice](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/BackdropChoice.md): Tagged value stored in ElementModifiers.Backdrop. Holds either a BackdropKind selector (the common case, materialized by the host into a built-in WinUI backdrop) or a custom factory delegate (escape hatch for tinted Mica or third-party SystemBackdrop subclasses) — never both, never neither. The "exactly one set" invariant is enforced by the private constructor; construct via BackdropChoice.Of or BackdropChoice.Of.
- [BrushHelper](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/BrushHelper.md): Color and brush parsing utilities. Supports named colors, hex (#RRGGBB, #AARRGGBB), and direct Color values. Parsed colors are cached by string (an immutable value type, safe to share), but a fresh SolidColorBrush is created per call: a brush is a DependencyObject with thread affinity and mutable Color/Opacity, so a single instance cannot be safely shared across controls.
- [ResourceBuilder](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ResourceBuilder.md): Fluent builder for per-control resource overrides (WinUI lightweight styling). Each Set() call registers a resource key override that will be injected into the control's FrameworkElement.Resources dictionary at mount time.
- [ResourceOverrides](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ResourceOverrides.md): Immutable snapshot of per-control resource overrides built by ResourceBuilder. Contains both literal resource values and theme-reactive ThemeRef entries that are re-resolved on theme change.
- [Theme](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/Theme.md): Provides semantic theme tokens and custom resource references. All tokens resolve from WinUI's resource system and automatically adapt when the theme changes (Light ↔ Dark).
- [ThemeRef](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ThemeRef.md): A reference to a WinUI theme resource that resolves at render time. Use via Theme tokens or Theme.Ref for custom keys.
- [ThemeResource](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/theming/ThemeResource.md): Lookup helpers for WinUI theme resources. These resolve against Application.Current.Resources, which includes all merged dictionaries (XamlControlsResources, custom themes, etc.).

#### Layout

- [Layout](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout.md): The flex panel, grid sizes and the attached layout records.
- [Attached layout properties](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/attached.md): Records that hold the attached properties set by the layout modifiers.
- [FitParent options](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent.md): Options for the FitParent factory, which re-renders size-baked content at its parent's size.
- [Flex enums](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums.md): Enums that control the flex layout.
- [GridSize](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/GridSize.md): Strongly-typed grid track size, used by the typed Microsoft.UI.Reactor.Factories.Grid(GridSize[], GridSize[], Element?[]) factory in place of the legacy string-form ("Auto", "*", "200", "1.5*") tracks. Optional Min and Max properties are available to constrain the track size.
- [GridSizeExtensions](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/GridSizeExtensions.md): Fluent extension methods for GridSize to set the optional Min and Max properties.

#### Input and commands

- [Input and commands](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input.md): Commands, element refs, focus, drag and drop, and gestures.
- [Drag and drop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/drag-and-drop.md): Types for dragging data out of and dropping it onto elements.
- [Element refs](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/element-refs.md): Refs to mounted controls.
- [Gestures](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/gestures.md): Gesture events and their options.
- [Command<T>](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command-1.md): Immutable (init-only) parameterized command descriptor. The action receives an argument of type T, enabling a single command definition to operate on different targets: var delete = new Command<Item> { Label = "Delete", Execute = item => Remove(item) }; MenuItem(delete, selectedItem)
- [Command](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command.md): Immutable (init-only) command descriptor that bundles an action with its metadata (label, icon, keyboard accelerator, enabled state). Define once, use in any surface: var save = new Command { Label = "Save", Execute = () => Save(), Icon = SymbolIcon("Save") }; AppBarButton(save) // toolbar MenuItem(save) // menu Button(save) // inline
- [CommandBindings](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/CommandBindings.md)
- [CommandInterop](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/CommandInterop.md): Bridges ICommand (MVVM/CommunityToolkit) to Command, enabling migration from ViewModel-based patterns to Reactor's declarative commanding. var reactorCmd = CommandInterop.FromCommand(viewModel.SaveCommand, "Save", icon: new SymbolIconData("Save"), accelerator: Accelerator(VirtualKey.S, Control));
- [FocusManager](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/FocusManager.md): Imperative focus helpers (spec 027 Tier 5). These operate on ElementRef refs obtained via the UseElementFocus hook or an explicit .Ref(...) modifier; use them when declarative focus (.Focus(...) form helpers, UIElement.IsTabStop) is not enough.
- [StandardCommand](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/input/StandardCommand.md)

#### Data

- [Data](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data.md): Async values, resources, the query cache and data sources.
- [Async values](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/async-values.md): The value a resource hook returns while it loads, after it loads and after it fails.
- [Column attributes](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/reference/data/column-attributes.md): Attributes that change how a property shows as a column.

…and 240 more. [llms.txt](https://microsoft.github.io/microsoft-ui-reactor/0.1.0-preview.19/llms.txt) lists every page.
