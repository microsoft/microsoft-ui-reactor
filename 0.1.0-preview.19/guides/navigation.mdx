---
title: "Navigation"
description: "Reactor uses a stack-based navigation model with type-safe routes. You define your routes as an enum, create a navigation handle with UseNavigation, and render the current page with NavigationHost."
---

Microsoft.UI.Reactor (Reactor)'s navigation is a stack of typed routes that lives in a hook. You
call `UseNavigation(initialRoute)` once, in a root component, and you get
back a `NavigationHandle<TRoute>` whose `Navigate`, `GoBack`, `Replace`,
and `Reset` methods mutate the stack. A `NavigationHost` reads the
current route on each render and projects it through a `route =>
Element` function, so the page tree is a pure function of the stack —
exactly the same shape as the rest of the framework. There is no
`Frame.Navigate(typeof(Page))`, no `INotifyPropertyChanged` on a
`CurrentPage` property, no `NavigationService` registered in DI. The
stack is state; the page is render output. That makes lifecycle
hooks ([`UseNavigationLifecycle`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)) testable, deep links
(`DeepLinkMap<TRoute>`) trivially round-trippable through `GetState` /
`SetState`, and the back stack visible to your component code as a
plain `IReadOnlyList<TRoute>`. Read [Defining Routes](#defining-routes)
first if you're new; the rest of the page composes against that one
shape.

> **WinUI reference:** For the full property surface and design guidance, see [Navigation Basics](https://learn.microsoft.com/en-us/windows/apps/design/basics/navigation-basics).

## Defining Routes [#defining-routes]

Start by defining an enum for your pages:

```csharp
enum Route { Home, Settings, Profile, Details }
```

Each enum value represents a distinct page in your app. The navigation system
uses this type to ensure you can only navigate to valid routes. For pages
that carry data — a detail page bound to a row ID, a wizard step with
captured form state — use a discriminated-union pattern with C# records
implementing a sealed interface instead of a flat enum.

## Basic Navigation [#basic-navigation]

Call `UseNavigation(Route.Home)` to create a navigation handle rooted at
your initial route. Use `NavigationHost` to render the current page:

```csharp
class BasicNavDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);

        return VStack(12,
            SubHeading($"Current: {nav.CurrentRoute}"),
            TextBlock($"Stack depth: {nav.Depth}"),
            HStack(8,
                Button("Home", () => nav.Navigate(Route.Home)),
                Button("Settings", () => nav.Navigate(Route.Settings)),
                Button("Profile", () => nav.Navigate(Route.Profile)),
                Button("Back", () => nav.GoBack())
                    .IsEnabled(nav.CanGoBack)
            ),
            NavigationHost(nav, route => route switch
            {
                Route.Home => TextBlock("Welcome home!").FontSize(18).Padding(16),
                Route.Settings => TextBlock("Settings page").FontSize(18).Padding(16),
                Route.Profile => TextBlock("Your profile").FontSize(18).Padding(16),
                _ => TextBlock("Not found").Padding(16)
            })
        ).Padding(24);
    }
}
```

![Basic navigation](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/basic-navigation.png)

Here is what each piece does:

- **`UseNavigation(Route.Home)`** creates a `NavigationHandle<Route>` with
  `Home` as the initial route. Call this once in your root component.
- **`nav.Navigate(route)`** pushes a new route onto the stack.
- **`nav.GoBack()`** pops the current route and returns to the previous one.
- **`NavigationHost(nav, route => ...)`** renders whichever element the
  route map returns for the current route.

## Reference [#reference]

| API | Shape | Purpose |
|-----|-------|---------|
| `UseNavigation<TRoute>(initial)` | hook (root) | Create the navigation handle for this subtree. |
| `UseNavigation<TRoute>()` | hook (descendant) | Read the ancestor handle via context. |
| `UseNavigationLifecycle(...)` | hook | Page-side `onNavigatedTo` / `onNavigatingFrom` / `onNavigatedFrom`. The `from` callback receives a context with `.Cancel()`. |
| `UseSystemBackButton(nav, window)` | hook | Wire the title-bar / hardware Back button to `nav.GoBack`. |
| `NavigationHost(nav, routeMap)` | element | Renders the current route. Set `Transition`, `CacheMode`, `CacheSize`. |
| `NavigationView(items, content)` | element | Sidebar shell. Use `.SelectedTagChanged(handler)` for selection events and `.IsPaneOpen(value, handler)` to drive the pane from state. |
| `TabView(tabs)` | element | Parallel workspaces; tabs keep their own state. |
| `BreadcrumbBar(items)` | element | Trail of ancestor routes for drill-down nav. |
| `Frame(...)` | element | Raw WinUI Frame, for interop with pages that already have a `.xaml` file; `.Navigating`, `.Navigated`, `.NavigationFailed`. Not for navigation inside a Reactor app — see below. |
| `DeepLinkMap<TRoute>` | type | URI pattern → route factory. `.Resolve(uri)` returns the matched route and back-stack. |
| `NavigationDiagnostics` | static | Static events for tracing: `NavigationRequested`, `NavigationCompleted`, `NavigationCancelled`, cache and transition events. |

## NavigationView [#navigationview]

`NavigationView` creates a sidebar menu with icons. Pair it with
`NavigationHost` for a standard app layout:

```csharp
class NavViewDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);
        return NavigationView(
            [
                NavItem("Home", icon: "Home", tag: "Home"),
                NavItem("Settings", icon: "Setting", tag: "Settings"),
                NavItem("Profile", icon: "Contact", tag: "Profile")
            ],
            content: NavigationHost(nav, route => route switch
            {
                Route.Home => VStack(12, Heading("Home"),
                    TextBlock("Welcome to the app."),
                    Button("Go to Settings",
                        () => nav.Navigate(Route.Settings))).Padding(24),
                Route.Settings => VStack(12, Heading("Settings"),
                    TextBlock("Configure your preferences."),
                    Button("Back", () => nav.GoBack())).Padding(24),
                Route.Profile => VStack(12, Heading("Profile"),
                    TextBlock("View your profile info.")).Padding(24),
                _ => TextBlock("Not found").Padding(24)
            })
        );
    }
}
```

![NavigationView with sidebar](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/navigation-view.png)

`NavItem` takes a label, an optional icon name (from the Segoe Fluent Icons
font), and an optional tag string. The `NavigationView` handles selection
state and displays the content you pass.

## Stack Operations [#stack-operations]

The `NavigationHandle` supports several stack manipulation methods beyond
simple push and pop:

```csharp
class StackOperationsDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);

        return VStack(12,
            SubHeading($"Current: {nav.CurrentRoute}"),
            TextBlock($"Back stack: {nav.BackStack.Count}"),
            TextBlock($"Forward stack: {nav.ForwardStack.Count}"),
            HStack(8,
                Button("Navigate", () =>
                    nav.Navigate(Route.Settings)),
                Button("Replace", () =>
                    nav.Replace(Route.Profile)),
                Button("Reset", () =>
                    nav.Reset(Route.Home)),
                Button("Back", () => nav.GoBack())
                    .IsEnabled(nav.CanGoBack),
                Button("Forward", () => nav.GoForward())
                    .IsEnabled(nav.CanGoForward)
            ),
            NavigationHost(nav, route =>
                TextBlock($"Page: {route}")
                    .FontSize(18).Padding(16))
        ).Padding(24);
    }
}
```

![Stack operations](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/stack-operations.png)

| Method | Effect |
|--------|--------|
| `Navigate(route)` | Push route onto back stack, navigate to it |
| `GoBack()` | Pop current, return to previous |
| `GoForward()` | Move forward (after going back) |
| `Replace(route)` | Swap current route without touching the stack |
| `Reset(route)` | Clear all stacks, start fresh at route |
| `PopTo(predicate)` | Pop until a matching route is found |

Use `CanGoBack` and `CanGoForward` to enable/disable navigation buttons.

## Page Lifecycle [#page-lifecycle]

`UseNavigationLifecycle` lets a component react to navigation events. Use it
to load data when a page appears or save state when it disappears:

Lifecycle callbacks belong to the nearest enclosing `NavigationHost`. Nested
hosts dispatch their own route contexts and guards, independently of outer-page
transitions such as opening an overlay around the main navigation.

```csharp
class LifecyclePage : Component
{
    public override Element Render()
    {
        var (log, updateLog) = UseReducer(new List<string>());

        UseNavigationLifecycle(
            onNavigatedTo: ctx =>
                updateLog(l => [.. l,
                    $"{l.Count + 1}: Arrived from {ctx.PreviousRoute}"]),
            onNavigatingFrom: ctx =>
                updateLog(l => [.. l,
                    $"{l.Count + 1}: Leaving to {ctx.TargetRoute}"]),
            onNavigatedFrom: ctx =>
                updateLog(l => [.. l,
                    $"{l.Count + 1}: Left for {ctx.TargetRoute}"])
        );

        return VStack(8,
            SubHeading("Lifecycle Events"),
            VStack(4,
                log.TakeLast(5).Select(entry =>
                    TextBlock(entry).FontSize(12).Opacity(0.7).WithKey(entry)
                ).ToArray()
            )
        ).Padding(16);
    }
}
```

![Lifecycle events](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/lifecycle.png)

The four callbacks fire at different points:

| Callback | When it fires |
|----------|--------------|
| `onNavigatingTo` | Before this page becomes active. Call `ctx.Cancel()` to reject from the destination side. |
| `onNavigatedTo` | After this page becomes active |
| `onNavigatingFrom` | Before leaving this page. Call `ctx.Cancel()` to block — the classic "unsaved changes" guard. |
| `onNavigatedFrom` | After this page is no longer active |

Use `onNavigatedTo` to fetch data or start timers. Use `onNavigatingFrom` to
save drafts or confirm unsaved changes — call `ctx.Cancel()` on the
`NavigatingFromContext` to prevent navigation entirely. See
[Effects and Lifecycle](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects) for more on lifecycle patterns and
async cancellation.

> **Caveat:** `Reset(route)`, `Replace(route)`, and `PopTo(predicate)` all run the
> `onNavigatingFrom` guard — `ctx.Cancel()` will block them. But
> `SetState(state)` does **not**: it routes through `NavigationStack.RestoreState`
> which bypasses `InvokeGuard` entirely and fires `Navigated` with
> `NavigationMode.Reset` after the stacks are already rewritten. If your
> unsaved-changes guard lives only in `onNavigatingFrom`, an app that
> restores a saved navigation state from disk on launch will silently
> overwrite the active page without ever asking the user. Either gate
> state restoration explicitly (check the in-memory dirty flag before
> calling `SetState`), or surface the same dirty check from a higher
> level — e.g. an app-shutdown handler in `Window.Closed`.

## Page Transitions [#page-transitions]

`NavigationHost` supports animated page transitions. Set the `Transition`
property to control how pages animate in and out:

```csharp
class PageTransitionsDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);

        return VStack(12,
            SubHeading("Page Transitions"),
            HStack(8,
                Button("Home", () => nav.Navigate(Route.Home)),
                Button("Settings", () => nav.Navigate(Route.Settings)),
                Button("Profile", () => nav.Navigate(Route.Profile)),
                Button("Back", () => nav.GoBack())
                    .IsEnabled(nav.CanGoBack)
            ),
            NavigationHost(nav, route => route switch
            {
                Route.Home => VStack(8,
                    TextBlock("Home").FontSize(24).Bold(),
                    TextBlock("DrillIn transition on navigate")).Padding(16),
                Route.Settings => VStack(8,
                    TextBlock("Settings").FontSize(24).Bold(),
                    TextBlock("DrillIn transition to detail")).Padding(16),
                _ => TextBlock($"{route}").FontSize(18).Padding(16)
            }) with { Transition = NavigationTransition.DrillIn() }
        ).Padding(24);
    }
}
```

![Page transitions](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/page-transitions.png)

| Transition | Effect |
|-----------|--------|
| `NavigationTransition.Entrance()` | Slide up + fade in (**default**) |
| `NavigationTransition.Slide()` | Slide + fade — vertical unless you pass a direction |
| `NavigationTransition.Fade()` | Crossfade |
| `NavigationTransition.DrillIn()` | Scale + fade from center |
| `NavigationTransition.Connected(key)` | Shared element between the outgoing and incoming pages |
| `NavigationTransition.Spring()` | Spring-physics slide |
| `NavigationTransition.None` | Instant swap |

The default is the entrance motion because that is what WinUI itself does: a `Frame`
navigated without a `NavigationTransitionInfo` plays `EntranceNavigationTransitionInfo`,
the "page refresh" animation. A Reactor app therefore animates like an equivalent WinUI
XAML app out of the box. `NavigationTransition.Default` is an alias for that motion —
reach for `Entrance()` directly when you mean the animation rather than "whatever the
framework default is".

Transitions run on the compositor thread — no managed-code involvement during
playback. GoBack automatically reverses the direction. See
[Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation) for more on compositor transitions.

## Deep Linking [#deep-linking]

`DeepLinkMap` maps URI patterns to route constructors. Use it to restore
navigation state from activation URIs or protocol handlers:

```csharp
class DeepLinkingDemo : Component
{
    public override Element Render()
    {
        var map = UseMemo(() => new DeepLinkMap<Route>()
            .Map("/", _ => Route.Home)
            .Map("/settings", _ => Route.Settings)
            .Map("/profile", _ => Route.Profile));

        var (result, setResult) = UseState("(none)");

        return VStack(12,
            SubHeading("Deep Linking"),
            HStack(8,
                Button("Resolve /", () =>
                    setResult($"/ -> {map.Resolve("/").Matched}")),
                Button("Resolve /settings", () =>
                    setResult($"/settings -> {map.Resolve("/settings").Matched}")),
                Button("Resolve /unknown", () =>
                    setResult($"/unknown -> {map.Resolve("/unknown").Matched}"))
            ),
            TextBlock($"Result: {result}").FontSize(14).Opacity(0.7)
        ).Padding(24);
    }
}
```

![Deep linking](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/deep-linking.png)

Pattern segments support rich matching:

| Segment | Matches |
|---------|---------|
| `/literal` | Exact match |
| `/{param}` | Captures a string |
| `/{param:int}` | Typed capture (int, long, bool, Guid) |
| `/{param?}` | Optional parameter |
| `/{**}` | Wildcard — matches remaining path |
| `?key=value` | Query string parameters |

Use `RouteArgs.Get<T>(name)` for required params, `RouteArgs.GetOrDefault<T>(name)`
for optional ones, and `RouteArgs.Query<T>(name)` for query string values.
The `backStackFactory` parameter builds a synthetic back stack so GoBack works
even after deep-linked entry.

```csharp
class DeepLinkQueryDemo : Component
{
    public override Element Render()
    {
        var (info, setInfo) = UseState("(none)");

        // RouteArgs are available inside the factory lambda —
        // capture typed params and query values there
        var map = UseMemo(() => new DeepLinkMap<Route>()
            .Map("/", _ => Route.Home)
            .Map("/settings", _ => Route.Settings)
            .Map("/users/{id:int}/posts/{postId:int}",
                args =>
                {
                    var userId = args.Get<int>("id");
                    var postId = args.Get<int>("postId");
                    var sort = args.Query<string>("sort");
                    setInfo($"userId={userId}, postId={postId}, sort={sort}");
                    return Route.Details;
                },
                () => new[] { Route.Home })
        );

        return VStack(12,
            SubHeading("Deep Link Query Params"),
            Button("Resolve /users/42/posts/7?sort=date", () =>
                map.Resolve("/users/42/posts/7?sort=date")),
            TextBlock($"Captured: {info}").FontSize(14).Opacity(0.7)
        ).Padding(24);
    }
}
```

This example shows typed path parameters and query values. The resolver
parses `/users/42/posts/7?sort=date` into typed values you can use directly
in route constructors.

## Page Caching [#page-caching]

Set `CacheMode` on `NavigationHost` to preserve page state across
navigations. Cached pages keep their visual tree alive instead of remounting:

```csharp
class PageCachingDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);

        return VStack(12,
            SubHeading("Page Caching"),
            TextBlock("Text input is preserved across navigations."),
            HStack(8,
                Button("Home", () => nav.Navigate(Route.Home)),
                Button("Settings", () => nav.Navigate(Route.Settings)),
                Button("Back", () => nav.GoBack())
                    .IsEnabled(nav.CanGoBack)
            ),
            NavigationHost(nav, route => route switch
            {
                Route.Home => CachedPage("Home"),
                Route.Settings => CachedPage("Settings"),
                _ => TextBlock($"{route}").Padding(16)
            }) with
            {
                CacheMode = NavigationCacheMode.Enabled,
                CacheSize = 5
            }
        ).Padding(24);
    }

    static Element CachedPage(string name) =>
        VStack(8,
            TextBlock(name).FontSize(20).Bold(),
            TextBox("", _ => { }, placeholderText: "Type here — state persists")
                .AutomationName($"{name} page note")
        ).Padding(16);
}
```

![Page caching](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/page-caching.png)

| Cache mode | Behavior |
|-----------|----------|
| `Disabled` | Always unmount/remount (default) |
| `Enabled` | LRU cache up to `CacheSize` entries |
| `Required` | Always cached, never evicted |

Caching preserves scroll position, text input, and component state. Use it
for pages that are expensive to render or where losing state would frustrate
the user. `Required` is the right choice for a small fixed set of always-hot
pages (an app's three tab panes); for an unbounded route space (a detail
page parameterized by row ID), stick with `Enabled` and tune `CacheSize` —
`Required` never evicts and will retain every visited route's element tree
for the process lifetime.

## TabView [#tabview]

For tab-based navigation, use `TabView` with `Tab` items. Each tab holds its
own content independently:

```csharp
class TabNavDemo : Component
{
    public override Element Render()
    {
        return TabView(
            Tab("Documents",
                VStack(12,
                    TextBlock("Your documents appear here."),
                    Button("New Document", () => { })
                ).Padding(24)
            ),
            Tab("Recent",
                VStack(12,
                    TextBlock("Recently opened files."),
                    TextBlock("No recent files.").Opacity(0.5)
                ).Padding(24)
            ),
            Tab("Shared",
                VStack(12,
                    TextBlock("Files shared with you."),
                    TextBlock("Nothing shared yet.").Opacity(0.5)
                ).Padding(24)
            )
        );
    }
}
```

![Tab navigation](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/tab-navigation.png)

Unlike stack-based navigation, tabs keep all their content alive simultaneously.
Use tabs when users need to switch freely between parallel workspaces.

### Filling the tab content area [#filling-the-tab-content-area]

WinUI's `DefaultTabViewStyle` ships `VerticalAlignment="Top"` on the `TabView`
control itself. A top-aligned control is arranged at its *desired* height, so
the `*` content row in the control template never receives any leftover space
and the tab body collapses to the natural height of the selected tab's content.
A tab child with a background paints only a band behind its own text.

Reactor keeps that WinUI default. Opt in to a full-height tab body with
`FillContentArea`:

```csharp
TabView([
    Tab("Editor", Border(TextBlock("Editor")).Background(Theme.CardBackground)),
    Tab("Preview", TextBlock("Preview")),
]).FillContentArea();
```

The init property is available for record-construction syntax too:

```csharp
TabView([
    Tab("Editor", TextBlock("Editor")),
    Tab("Preview", TextBlock("Preview")),
]) with { FillContentArea = true };
```

An explicit `.VAlign(...)` on the `TabView` element always wins over the opt-in,
so you can still pin a tab strip to the top of a tall container.

## State Serialization [#state-serialization]

`NavigationHandle` can capture and restore the full navigation state —
back stack, current route, and forward stack — as a plain
`NavigationState<TRoute>` snapshot. Reactor intentionally does **not**
pick a serialization format: persist the snapshot however you like
(JSON via your own source-gen context, MessagePack, hand-rolled binary).

```csharp
class StateSerializationDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);
        var (savedJson, setSavedJson) = UseState<string?>(null);

        return VStack(12,
            SubHeading("State Serialization"),
            HStack(8,
                Button("Navigate", () =>
                    nav.Navigate(Route.Settings)),
                Button("Save State", () =>
                    setSavedJson(System.Text.Json.JsonSerializer.Serialize(
                        nav.GetState(), DocsNavJsonContext.Default.NavigationStateRoute))),
                Button("Restore State", () =>
                {
                    if (savedJson is not null)
                    {
                        var state = System.Text.Json.JsonSerializer.Deserialize(
                            savedJson, DocsNavJsonContext.Default.NavigationStateRoute);
                        if (state is not null) nav.SetState(state);
                    }
                }).IsEnabled(savedJson is not null)
            ),
            TextBlock($"Current: {nav.CurrentRoute}"),
            TextBlock($"Saved: {savedJson?[..Math.Min(50, savedJson?.Length ?? 0)] ?? "(none)"}")
                .FontSize(12).Opacity(0.6),
            NavigationHost(nav, route =>
                TextBlock($"Page: {route}").Padding(16))
        ).Padding(24);
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(NavigationState<Route>))]
partial class DocsNavJsonContext : System.Text.Json.Serialization.JsonSerializerContext { }
```

![State serialization](/microsoft-ui-reactor/0.1.0-preview.19/images/navigation/state-serialization.png)

`GetState()` returns a `NavigationState<TRoute>` record. `SetState(state)`
restores the stacks and fires `Navigated` with `Reset` mode. The record
carries `[JsonPropertyName]` metadata so a one-line
`JsonSerializer.Serialize(snapshot, MyJsonContext.Default.NavigationStateRoute)`
gives you camelCase JSON for free — fully AOT-safe when paired with a
`JsonSerializerContext`. For polymorphic route hierarchies, mark the base
type with `[JsonPolymorphic]` and `[JsonDerivedType]` so the round trip
preserves the discriminator.

## Frame Events [#frame-events]

When you embed a raw WinUI `Frame` for interop with XAML pages (instead of
using `NavigationHost`), the navigation lifecycle is exposed through fluent
event extensions:

```csharp
class FrameEventsDemo : Component
{
    public override Element Render()
    {
        var (log, updateLog) = UseReducer(new List<string>());

        return VStack(8,
            SubHeading("Frame events"),
            Frame(sourcePageType: typeof(DocsFrameDemoPage))
                .Navigating(target =>
                    updateLog(l => [.. l, $"{l.Count + 1}: Navigating to {target.Name}"]))
                .Navigated(target =>
                    updateLog(l => [.. l, $"{l.Count + 1}: Arrived at {target.Name}"]))
                .NavigationFailed((target, ex) =>
                    updateLog(l => [.. l, $"{l.Count + 1}: Failed {target.Name}: {ex.Message}"]))
                .Height(300),
            VStack(4, log.TakeLast(6).Select(
                entry => TextBlock(entry).FontSize(11).Opacity(0.6).WithKey(entry)
            ).ToArray())
        ).Padding(24);
    }
}
```

| Fluent | Fires |
|--------|-------|
| `.Navigating(handler)` | Before navigating away from the current page |
| `.Navigated(handler)` | After the new page has been shown |
| `.NavigationFailed(handler)` | If page construction throws — receives the target type and the exception |

The underlying init properties (`OnNavigating`, `OnNavigated`,
`OnNavigationFailed`) are still available for record-construction syntax.
The fluent extensions drop the leading `On` — see
[spec 039](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/specs/039-property-and-event-scrub.md) §0.1 for the C# naming
constraint that drove that convention.

### The target must have a `.xaml` file [#the-target-must-have-a-xaml-file]

`Frame` is WinUI's navigation control, and WinUI resolves the target type through
the XAML type metadata the XAML compiler generates. A `Page` declared only in C#
never reaches that metadata, so WinUI cannot resolve it — and calling
`Frame.Navigate` on an unresolvable type terminates the process with an access
violation rather than throwing, which no `try`/`catch` and no
`Application.UnhandledException` handler can intercept.

Reactor checks first and refuses, reporting through `.NavigationFailed(...)`:

```csharp
Frame(typeof(MyCodeOnlyPage))          // no .xaml → refused, not fatal
    .NavigationFailed((t, ex) => Log(ex.Message));
```

**This is a deliberate boundary, not a gap.** Reactor's navigation system is
`UseNavigation<TRoute>` + `NavigationHost` — it needs no XAML, no `Page`
subclass, and no parameterless constructor, and it gives you a typed back stack,
lifecycle hooks, transitions and deep linking that `Frame` cannot. `Frame` exists
for apps that already have XAML pages and want to host them inside a Reactor
tree. See [spec 011](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/specs/011-navigation-design.md)
§"Why WinUI Frame is not the answer" for the three further `Frame` constraints
(the `IPage` hard-cast, parameterless-constructor activation, and the absence of
extension points) that make it unsuitable as Reactor's navigation model.

Wiring `.NavigationFailed(...)` also marks the failure handled, so a refused
navigation is reported to your handler instead of tearing the render pass down.
Leave it unwired and the failure surfaces as an ordinary managed exception you
can break on.

## NavigationView.SelectedTagChanged [#navigationviewselectedtagchanged]

`NavigationView` has a matching fluent for the tag-changed callback, which
fires whenever the user picks a different `NavItem`:

```csharp
class SelectedTagChangedDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);
        var (lastTag, setLastTag) = UseState<string?>(null);

        return NavigationView(
            [
                NavItem("Home", icon: "Home", tag: "Home"),
                NavItem("Settings", icon: "Setting", tag: "Settings")
            ],
            content: VStack(12,
                Heading(lastTag ?? "Home"),
                TextBlock("Last selected tag: " + (lastTag ?? "(none)"))
                    .Opacity(0.6)
            ).Padding(24)
        ).SelectedTagChanged(tag =>
        {
            setLastTag(tag);
            if (tag == "Settings") nav.Navigate(Route.Settings);
        });
    }
}
```

`SelectedTagChanged` receives the tag string (or `null` if no item is
selected). Passing `null` to the fluent clears any previously-set handler.

## NavigationView.PaneOpenChanged [#navigationviewpaneopenchanged]

`IsPaneOpen` is controlled state, so it needs a matching change notification:
`NavigationView` opens and closes its own pane in response to things your app
never sees — a light dismiss tap in the content area, or an adaptive
display-mode change as the window is resized. Wire `.PaneOpenChanged(handler)`
and feed the value straight back into the state that drives `IsPaneOpen`:

```csharp
class PaneOpenChangedDemo : Component
{
    public override Element Render()
    {
        var (isPaneOpen, setIsPaneOpen) = UseState(true);

        return (NavigationView(
            [
                NavItem("Home", icon: "Home", tag: "Home"),
                NavItem("Settings", icon: "Setting", tag: "Settings")
            ],
            content: VStack(12,
                Heading("Pane state"),
                TextBlock(isPaneOpen ? "Pane is open" : "Pane is closed").Opacity(0.6),
                Button(isPaneOpen ? "Close pane" : "Open pane",
                    () => setIsPaneOpen(!isPaneOpen))
                    .AutomationName(isPaneOpen ? "Close pane" : "Open pane")
            ).Padding(24)
        ) with
        {
            IsPaneOpen = isPaneOpen,
        })
        // Light dismiss and adaptive display-mode changes move the pane without
        // asking the app — push the new state back so the toggle stays truthful.
        .PaneOpenChanged(setIsPaneOpen)
        .Height(320);
    }
}
```

Without it the component state keeps the stale value, so the next toggle
writes a value the control is already at and appears to do nothing — the pane
takes two clicks to reopen. The callback also fires as the echo of your own
`IsPaneOpen` write, which is a harmless no-op state update. Passing `null`
clears the handler.

Because the two always belong together, there is a paired overload that sets
the state and wires the handler in one call — reach for it whenever the pane
is driven from state:

```csharp
class ControlledPaneDemo : Component
{
    public override Element Render()
    {
        var (isPaneOpen, setIsPaneOpen) = UseState(true);

        return NavigationView(
            [
                NavItem("Home", icon: "Home", tag: "Home"),
                NavItem("Settings", icon: "Setting", tag: "Settings")
            ],
            content: Button(isPaneOpen ? "Close pane" : "Open pane",
                () => setIsPaneOpen(!isPaneOpen))
                .AutomationName(isPaneOpen ? "Close pane" : "Open pane")
                .Padding(24)
        )
        // One call sets the pane state and wires the change handler, so the two
        // cannot drift apart.
        .IsPaneOpen(isPaneOpen, setIsPaneOpen)
        .Height(320);
    }
}
```

`SplitView` exposes the same `.PaneOpenChanged(handler)` and
`.IsPaneOpen(value, handler)` pair.

## NavigationView.ItemInvoked and the hierarchy events [#navigationviewiteminvoked-and-the-hierarchy-events]

`SelectedTagChanged` only fires when the selection actually moves. To react to
every activation — including the user re-picking the item that is already
selected — use `.ItemInvoked(handler)`. Hierarchical items report their own
expand/collapse through `.ItemExpanding(handler)` /
`.ItemCollapsed(handler)`, and the adaptive layout reports its
`Minimal`/`Compact`/`Expanded` switches through
`.DisplayModeChanged(handler)`:

```csharp
class NavItemEventsDemo : Component
{
    public override Element Render()
    {
        var (log, setLog) = UseState("(nothing yet)");

        return NavigationView(
            [
                NavItem("Library", icon: "Library", tag: "Library") with
                {
                    Children = [NavItem("Albums", tag: "Albums")]
                },
                NavItem("Home", icon: "Home", tag: "Home")
            ],
            content: TextBlock(log).Padding(24)
        )
        // Fires for every activation, including re-picking the current item —
        // SelectedTagChanged stays quiet in that case. The settings item reports
        // NavigationViewElement.SettingsTag.
        .ItemInvoked(tag => setLog($"invoked {tag}"))
        // Hierarchical items report their own expand/collapse.
        .ItemExpanding(tag => setLog($"expanding {tag}"))
        .ItemCollapsed(tag => setLog($"collapsed {tag}"))
        // Raised when the adaptive layout switches between Minimal/Compact/Expanded.
        .DisplayModeChanged(mode => setLog($"display mode {mode}"))
        .Height(320);
    }
}
```

`ItemInvoked`, `ItemExpanding` and `ItemCollapsed` receive the item's tag;
`DisplayModeChanged` receives the new `NavigationViewDisplayMode`. All four
clear when passed `null`.

## NavigationView footer, settings and pane metrics [#navigationview-footer-settings-and-pane-metrics]

`FooterMenuItems` pins items to the bottom of the pane and is reconciled
exactly like `MenuItems` — `SelectedTag` searches both collections. The
built-in settings item has no tag of its own, so
`NavigationViewElement.SettingsTag` is the sentinel that selects it, and
`.SettingsSelected(handler)` fires whenever the settings item *becomes
selected* — whether the user picks it or you set `SelectedTag` to the
sentinel yourself:

```csharp
class NavFooterSettingsDemo : Component
{
    public override Element Render()
    {
        var (selected, setSelected) = UseState("Home");

        return (NavigationView(
            [NavItem("Home", icon: "Home", tag: "Home")],
            content: TextBlock($"Selected: {selected}").Padding(24)
        ) with
        {
            // Pinned to the bottom of the pane, reconciled exactly like MenuItems.
            FooterMenuItems = [NavItem("About", icon: "Help", tag: "About")],
            SelectedTag = selected,
            // The sentinel selects the built-in settings item, which has no tag
            // of its own.
            OnSettingsSelected = () => setSelected(NavigationViewElement.SettingsTag),
            PaneHeader = TextBlock("My app").Bold(),
        })
        .SelectedTagChanged(tag => setSelected(tag ?? "Home"))
        .CompactPaneLength(52)
        .BackButtonVisible(false)
        .Height(320);
    }
}
```

If you drive the whole view with `.WithNavigation(nav, routeToTag, tagToRoute)`,
settings routing is opt-in through its fourth argument:
`.WithNavigation(nav, routeToTag, tagToRoute, () => Route.Settings)`. It is a
separate argument rather than a `SettingsTag` lookup through `tagToRoute`
because that delegate has to return a route for every string it is handed —
most implementations throw on an unrecognized tag — so it has no way to decline.

The rest of the control's chrome is declarative too:
`.BackButtonVisible(visible)` and `.PaneToggleButtonVisible(visible)` — what you
reach for when a `TitleBar` already owns that chrome — plus
`.PaneVisible(visible)`, `.AlwaysShowHeader()`, `.TitleBarAutoPadding()`,
`.SelectionFollowsFocus()`, `.OverflowLabelMode(mode)`,
`.ShoulderNavigation(mode)`, the `PaneHeader` and `ContentOverlay` slots,
and the `.CompactPaneLength(px)` / `.OpenPaneLength(px)` /
`.CompactModeThresholdWidth(px)` / `.ExpandedModeThresholdWidth(px)` metrics.

> The fluents drop the `Is` prefix that the underlying properties carry
> (`.BackButtonVisible(false)` sets `IsBackButtonVisible`), matching the
> `TitleBar` fluents of the same name. Both elements control the same chrome,
> so the call reads identically whichever one owns it.

> The four pane metrics default to `double.NaN`, which means *Reactor never
> writes the property* and the control keeps its own default. That sentinel is
> sticky: setting an explicit value and later putting `NaN` back skips the
> write rather than restoring the WinUI default. Drive the metric to the value
> you want instead of clearing it.

## Navigation Diagnostics [#navigation-diagnostics]

`NavigationDiagnostics` exposes static events for debugging and telemetry.
Subscribe to trace navigation activity without modifying page code:

```csharp
class DiagnosticsDemo : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);
        var (log, updateLog) = UseReducer(new List<string>());

        UseEffect(() =>
        {
            EventHandler<NavigationDiagnosticEvent> onRequested =
                (_, e) => updateLog(l => [.. l, $"{l.Count + 1}: Requested {e.From} → {e.To}"]);
            EventHandler<NavigationDiagnosticEvent> onCompleted =
                (_, e) => updateLog(l => [.. l, $"{l.Count + 1}: Completed {e.To}"]);

            NavigationDiagnostics.NavigationRequested += onRequested;
            NavigationDiagnostics.NavigationCompleted += onCompleted;
            return () =>
            {
                NavigationDiagnostics.NavigationRequested -= onRequested;
                NavigationDiagnostics.NavigationCompleted -= onCompleted;
            };
        });

        return VStack(12,
            SubHeading("Navigation Diagnostics"),
            HStack(8,
                Button("Home", () => nav.Navigate(Route.Home)),
                Button("Settings", () => nav.Navigate(Route.Settings))
            ),
            VStack(4, log.TakeLast(6).Select(
                entry => TextBlock(entry).FontSize(11).Opacity(0.6).WithKey(entry)
            ).ToArray()),
            NavigationHost(nav, route =>
                TextBlock($"Page: {route}").Padding(16))
        ).Padding(24);
    }
}
```

| Event | Fires when |
|-------|-----------|
| `NavigationRequested` | A navigation is about to start |
| `NavigationCompleted` | A page has finished loading |
| `NavigationCancelled` | A lifecycle guard cancelled the navigation |
| Cache events | Page cached, evicted, or hit |
| Transition events | Transition started or completed |

Events fire synchronously on the UI thread. Use them for development
logging, analytics, or custom progress indicators.

## Patterns [#patterns]

### Guarded leave on a dirty form [#guarded-leave-on-a-dirty-form]

The canonical use of `onNavigatingFrom` is the "unsaved changes" guard.
Track a `dirty` boolean alongside form state with [`UseState`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks),
and reject the navigation when the user tries to leave with pending
edits. Prompt the user with a [`ContentDialog`](/microsoft-ui-reactor/0.1.0-preview.19/controls/dialogs-and-flyouts);
if they choose Discard, set `dirty = false` and call `nav.GoBack()`
again — the second call sees a clean form and succeeds. The recipe at
[`recipes/multi-step-form`](/microsoft-ui-reactor/0.1.0-preview.19/guides/recipes/multi-step-form) wires the same
shape across a wizard.

### Restoring scroll position per route [#restoring-scroll-position-per-route]

Page caching preserves the element tree, but `Disabled` mode does not —
remount means a fresh `ScrollView`. When `CacheMode = Disabled` is the
right shape (memory-bounded apps, dynamic routes), keep a
`Dictionary<TRoute, double>` of scroll offsets in a
[`UseRef`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) at the navigation host's parent, save the
offset in `onNavigatingFrom`, and restore it in a
[`UseEffect`](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects) on the page that runs after the
`ScrollView` mounts. Pair with `VirtualListRef.RestoreScrollOffset` for
virtualized lists.

### Deep link → typed route, with back stack [#deep-link-typed-route-with-back-stack]

Deep linking by default lands the user on the matched route with an
empty back stack — Back goes nowhere. Pass `backStackFactory` to
`DeepLinkMap.Map(...)` to synthesize the stack the user would have
built up if they'd navigated naturally. For `/users/42/posts/7`, the
factory should return `[Route.Home, Route.UserList,
Route.UserDetail(42)]` so the user can drill back up the hierarchy.

## Common Mistakes [#common-mistakes]

### Reading routes from a string-typed prop [#reading-routes-from-a-string-typed-prop]

```csharp
// Don't:
class Shell : Component<ShellProps>
{
    public override Element Render()
    {
        return Props.CurrentRoute switch
        {
            "home" => Home(),
            "settings" => Settings(),
            ...
        };
    }
}
```

A string-routed shell loses every type-safety win the navigation system
provides. The compiler can't catch a typo; the analyzer can't warn
about an unreachable route; refactoring rename is a grep. Use the
enum (or record-union) form the [Defining Routes](#defining-routes)
section shows — the route map's exhaustiveness check is in the C#
switch expression.

### Treating `UseNavigation` like a singleton [#treating-usenavigation-like-a-singleton]

```csharp
// Don't:
public static NavigationHandle<Route>? Nav;

class Shell : Component
{
    public override Element Render()
    {
        var nav = UseNavigation(Route.Home);
        Nav = nav;  // capture for later use from anywhere
        return ...;
    }
}
```

The handle is bound to the dispatcher of the component that created
it. As of issue #234 the mutators (`Navigate`, `GoBack`, `GoForward`,
`Replace`, `Reset`, `PopTo`, `SetState`) are **thread-safe by default**:
calling `Nav.Navigate(...)` from a background timer or a closure that
runs off the UI thread auto-marshals the navigation onto that captured
dispatcher — mirroring the `UseState` / `UseReducer` contract (see
[Threading and Dispatch](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch)). If the dispatcher
was never captured, or has already shut down, the call throws
`InvalidOperationException` loudly rather than silently corrupting the
back/forward stacks. Stashing the handle in a `static` is still a smell
— it outlives the page and leaks the dispatcher it captured — so prefer
`UseNavigation<TRoute>()` (no initial value) in a descendant component
to access the same handle via context, or pass the handle through
[Context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context) explicitly.

### Forgetting `UseSystemBackButton` [#forgetting-usesystembackbutton]

Without `UseSystemBackButton(nav, window)`, the title-bar Back arrow
and hardware Back key on touch devices do not trigger `nav.GoBack` —
they fall through to the OS default, which closes the window on the
root page. Wire `UseSystemBackButton` once at the same scope where
you call `UseNavigation(initial)`; the back arrow becomes
`nav.GoBack` and the visibility tracks `nav.CanGoBack`.

## Tips [#tips]

**Use enums for routes.** Enums give you compile-time safety — you cannot
navigate to a route that does not exist. For routes that carry data (like a
detail page ID), use a discriminated union pattern with records.

**Call `UseNavigation(initial)` once at the root.** Child components access
the same handle with `UseNavigation<Route>()` (no initial value). This
retrieves the nearest ancestor's handle via [context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context).

**Select page motion independently from a shared element.**
For a shared card or image, mark the element on both pages with
`.ConnectedAnimation(key)` and navigate with
`new NavigateOptions { Transition = NavigationTransition.DrillIn(), ConnectedAnimationKey = key }`.
NavigationHost captures only the selected source before removing its page,
waits for the destination's layout, and completes the normal page lifecycle
after the native animation and the selected page transition have both finished.
The readiness deadline applies until native motion starts; playback follows the
selected transition's duration. An interrupted page receives `onNavigatedFrom`,
and the latest destination receives `onNavigatedTo` when its transition completes.
`Transition = null` uses the host default. Set `Transition = NavigationTransition.None`
for shared-element motion only, or select Fade, Slide, DrillIn, or Spring explicitly.
`NavigationTransition.Connected(key)` is also supported as shared-element-only motion.
Cached pages participate without remounting.

Per-navigation connected keys and their page transition overrides are remembered for `GoBack()` and `GoForward()`
within the current process. Back navigation creates a new animation from the
detail element to the restored list element; it does not replay a stale snapshot.
Serialized navigation state contains routes only, so restoring state does not
restore animation edges.

Keys are scoped to each page of the current NavigationHost, including the active
descendants of nested navigation hosts. Detached cached pages do not participate.
A missing or duplicate
key, or a destination that does not become ready within the bounded layout wait,
falls back to the selected page transition. Disabling system animations swaps the pages immediately.
Virtualized/off-screen targets are not automatically scrolled into view; realize
the desired item before navigation or accept the fallback. Do not put an additional
exit transition on the shared element or run a separate manual connected animation
for the same navigation.

**Use `Reset` for sign-out flows.** It clears the entire stack and starts
fresh, preventing the user from navigating back to authenticated pages.

**Pair `UseSystemBackButton` with your nav handle.** Call
`UseSystemBackButton(nav, window)` to wire the system back button (title bar
or hardware) to your navigation stack automatically.

## Next Steps [#next-steps]

- **[Collections](/microsoft-ui-reactor/0.1.0-preview.19/controls/collections)** — Next: render data-driven lists and grids within pages
- **[Styling and Theming](/microsoft-ui-reactor/0.1.0-preview.19/guides/styling)** — apply visual styles and themes across pages
- **[Context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context)** — share navigation handles and other state across the component tree
- **[Effects and Lifecycle](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects)** — run side effects when pages appear or disappear
- **[Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation)** — combine page transitions with enter/exit animations
- **[Data System](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system)** — data grids with sort, filter, and inline editing
- **[Dialogs and Flyouts](/microsoft-ui-reactor/0.1.0-preview.19/controls/dialogs-and-flyouts)** — prompt the user from inside a navigation guard
