---
title: "Analyzers"
description: "Reactor ships a set of Roslyn analyzers that catch common mistakes while you write code: a hook inside an if, a list item with no key, a hard-coded color, an icon button with no name for screen readers. Each rule has an ID that starts with REACTOR. Many rules also have a code fix that rewrites the code for you."
---

You don't install anything extra. The analyzers are inside the
`Microsoft.UI.Reactor` NuGet package, in its `analyzers/dotnet/cs` folder,
so every project that references the package runs them.

## Where the warnings show up [#where-the-warnings-show-up]

![Your code is checked by the REACTOR analyzers. The results show up in three places: the editor, the dotnet build output, and mur check.](/microsoft-ui-reactor/0.1.0-preview.19/images/analyzers/two-surfaces.svg)

- **In the editor.** Visual Studio and VS Code with the C# extension show
  a squiggle while you type. Press `Ctrl+.` on the squiggle to see the code
  fix, if the rule has one.
- **In the build.** `dotnet build` and CI print the same warnings and
  errors.
- **In `mur check`.** It runs the build and prints each diagnostic on one
  line, with a hint on how to fix it. See [`mur check`](#mur-check).

## All rules [#all-rules]

The table lists every rule in the analyzer package. The **Fix** column shows
which rules have a code fix. Select an ID to read more about it.

| ID | Category | Severity | Fix | What it catches |
|---|---|---|---|---|
| [REACTOR0050](#reactor0050) | Reactor.Descriptor | Warning | | An `Optional<T>` OneWay descriptor entry has no `dp:`, so `Unset` can't clear the value. |
| [REACTOR_A11Y_001](#reactor_a11y_001) | Microsoft.UI.Reactor.Accessibility | Warning | | An icon-only button has no accessible name. |
| [REACTOR_A11Y_002](#reactor_a11y_002) | Microsoft.UI.Reactor.Accessibility | Warning | | An image has no alt text and is not marked as decorative. |
| [REACTOR_A11Y_003](#reactor_a11y_003) | Microsoft.UI.Reactor.Accessibility | Warning | | A form field has no label. |
| [REACTOR_A11Y_004](#reactor_a11y_004) | Microsoft.UI.Reactor.Accessibility | Warning | Yes | A container you can click can't be reached with the keyboard. |
| [REACTOR_ANIM_002](#reactor_anim_002) | Reactor.Animation | Info | | A `.Keyframes` trigger changes on every render, so the animation restarts. |
| [REACTOR_ANIM_003](#reactor_anim_003) | Reactor.Animation | Warning | | An async lambda passed to `WithAnimation` stops animating after the first `await`. |
| [REACTOR_ANIM_004](#reactor_anim_004) | Reactor.Animation | Warning | Yes | `.Set` writes a transform property on an element whose modifiers own its composition visual, so WinUI rejects it. |
| [REACTOR_CHART_001](#reactor_chart_001) | Reactor.Charting | Warning | Yes | An axis `.Margin(l, t, r, b)` comes after a chart's `.FitParent()`, so the axis margins revert to their defaults. |
| [REACTOR_CMD_001](#reactor_cmd_001) | Reactor.Commanding | Info | Yes | An element sets both `Command` and its own callback. The callback wins. |
| [REACTOR_CTRL_001](#reactor_ctrl_001) | Reactor.Controls | Warning | Yes | `.Set` writes `SelectedItem` on a control whose selection is controlled by `SelectedIndex`. |
| [REACTOR_CTX_001](#reactor_ctx_001) | Reactor.Context | Info | Yes | A context value is a new object on every render. |
| [REACTOR_DESC_001](#reactor_desc_001) | Reactor.Descriptor | Warning | Yes | A `ControlRegistry` registration lambda is not `static`. |
| [REACTOR_DIALOG_001](#reactor_dialog_001) | Reactor.Lifecycle | Warning | | `ContentDialog.ShowAsync()` opens a dialog outside the Reactor tree. |
| [REACTOR_DOCK_001](#reactor_dock_001) | Reactor.Docking | Warning | | `OnLiveLayoutChanged` writes the live dock layout back into state. |
| [REACTOR_DSL_001](#reactor_dsl_001) | Reactor.Dsl | Warning | Yes | An item in a dynamic list has no `.WithKey`. |
| [REACTOR_DSL_002](#reactor_dsl_002) | Reactor.Dsl | Info | | A `.WithKey` uses the list index or a value that changes on every render. |
| [REACTOR_DSL_003](#reactor_dsl_003) | Reactor.Dsl | Warning | | A key selector ignores its item, so every item gets the same key. |
| [REACTOR_DSL_004](#reactor_dsl_004) | Reactor.Dsl | Info | | A `.WithKey` repeats the key that `ForEach` already uses. |
| [REACTOR_DYM_001](#reactor_dym_001) | Reactor.DidYouMean | Warning | Yes | A property is called like a method. |
| [REACTOR_DYM_002](#reactor_dym_002) | Reactor.DidYouMean | Warning | Yes | A `Theme` background token does not exist. |
| [REACTOR_DYM_003](#reactor_dym_003) | Reactor.DidYouMean | Warning | Yes | A factory name looks misspelled. |
| [REACTOR_DYM_004](#reactor_dym_004) | Reactor.DidYouMean | Warning | | A factory call is missing a required argument. |
| [REACTOR_DYM_005](#reactor_dym_005) | Reactor.DidYouMean | Warning | | A factory expects an element, but you passed a string. |
| [REACTOR_DYM_006](#reactor_dym_006) | Reactor.DidYouMean | Warning | Yes | A color string can't be parsed, so it renders gray. |
| [REACTOR_EVENT_001](#reactor_event_001) | Reactor.Events | Warning | Yes | An event is subscribed inside `.Set(...)`, which runs on every render. |
| [REACTOR_GRID_001](#reactor_grid_001) | Reactor.Layout | Warning | | A `Grid` has a row or column that no child uses. |
| [REACTOR_HOOKS_001](#reactor_hooks_001) | Reactor.Hooks | Warning | | A hook is called inside a condition or loop. |
| [REACTOR_HOOKS_002](#reactor_hooks_002) | Reactor.Hooks | Info | | A hook comes after an early `return`. |
| [REACTOR_HOOKS_003](#reactor_hooks_003) | Reactor.Hooks | Warning | Yes | A `UseEffect` body is `async`, so it runs as `async void`. |
| [REACTOR_HOOKS_004](#reactor_hooks_004) | Reactor.Hooks | Warning | | A hook dependency is a new object on every render. |
| [REACTOR_HOOKS_005](#reactor_hooks_005) | Reactor.Hooks | Warning | | A hook is called outside `Render` or a custom `Use*` method. |
| [REACTOR_HOOKS_006](#reactor_hooks_006) | Reactor.Hooks | Info | | A resource fetcher looks like it writes data. |
| [REACTOR_HOOKS_007](#reactor_hooks_007) | Reactor.Hooks | Warning | Yes | A `UseMemoCells` builder uses a value that is not in its dependencies. |
| [REACTOR_HOOKS_008](#reactor_hooks_008) | Reactor.Hooks | Info | | State is read right after its setter, and still has the old value. |
| [REACTOR_HOOKS_009](#reactor_hooks_009) | Reactor.Hooks | Warning | Yes | A command sets `DebounceMs` but is not created with `UseCommand`. |
| [REACTOR_HOOKS_010](#reactor_hooks_010) | Reactor.Hooks | Warning | Yes | An object is changed in place and passed back to its setter, so nothing re-renders. |
| [REACTOR_HOOKS_011](#reactor_hooks_011) | Reactor.Hooks | Warning | Yes | An input shows state, but its change callback ignores the new value. |
| [REACTOR_HOOKS_012](#reactor_hooks_012) | Reactor.Hooks | Warning | | A `Memo` dependency is a new object on every render. |
| [REACTOR_HOOKS_013](#reactor_hooks_013) | Reactor.Hooks | Warning | Yes | A `UseState` or `UsePersisted` initial value is allocated on every render. |
| [REACTOR_ICON_001](#reactor_icon_001) | Reactor.Windowing | Warning | | A `WindowIcon` kind can't be used by the surface it is passed to. |
| [REACTOR_INPUT_001](#reactor_input_001) | Reactor.Input | Warning | Yes | A Ctrl or Alt shortcut is handled in `.OnKeyDown` instead of a command accelerator. |
| [REACTOR_INPUT_002](#reactor_input_002) | Reactor.Input | Warning | Yes | A drop handler uses `TryGetFiles` instead of `TryGetSafeLocalFiles`. |
| [REACTOR_ITEMS_001](#reactor_items_001) | Reactor.Collections | Warning | | `.Set` writes `ItemsSource` on a collection that Reactor owns. |
| [REACTOR_ITEMS_002](#reactor_items_002) | Reactor.Collections | Warning | Yes | An `ItemsView` view builder does not return an `ItemContainer`. |
| [REACTOR_LAYOUT_001](#reactor_layout_001) | Reactor.Layout | Warning | | A `FitParent` in a `VStack` or `HStack` has no size on the stacking axis, so it never renders. |
| [REACTOR_LAYOUT_002](#reactor_layout_002) | Reactor.Layout | Info | | A FitParent builder reads a local measured outside it, which keeps its old value on a resize. |
| [REACTOR_LIFECYCLE_002](#reactor_lifecycle_002) | Reactor.Lifecycle | Warning | | A `UseEffect` creates a long-lived resource and never cleans it up. |
| [REACTOR_LIFECYCLE_003](#reactor_lifecycle_003) | Reactor.Lifecycle | Warning | Yes | A custom handler calls `Reconciler.UpdateChild` and can leave a replaced control mounted. |
| [REACTOR_MEDIA_001](#reactor_media_001) | Reactor.Layout | Info | | A `WebView2` in a stack has no fixed size. |
| [REACTOR_MEMO_001](#reactor_memo_001) | Reactor.Performance | Info | Yes | A modifier on a keyed `Memo` wrapper turns off the recycle cache. |
| [REACTOR_MOD_001](#reactor_mod_001) | Reactor.Modifier | Info | Yes | The same placement modifier is applied twice. Only the last one counts. |
| [REACTOR_MOD_002](#reactor_mod_002) | Reactor.Modifier | Info | Yes | `.Set(...)` writes a property that has its own modifier. |
| [REACTOR_MOD_003](#reactor_mod_003) | Reactor.Modifier | Warning | Yes | A modifier has no effect on this control type. |
| [REACTOR_MOD_004](#reactor_mod_004) | Reactor.Modifier | Info | Yes | A later modifier replaces this one, so its value has no effect. |
| [REACTOR_NAV_001](#reactor_nav_001) | Reactor.Navigation | Warning | | A `UseNavigation` handle is stored in a static field or property. |
| [REACTOR_OPT_001](#reactor_opt_001) | Reactor.Controlled | Info | Yes | A sentinel value such as `-1` is used instead of `Optional<T>.Unset`. |
| [REACTOR_PERF_001](#reactor_perf_001) | Reactor.Performance | Info | Yes | `.Width(...)` and `.Height(...)` are chained where one `.Size(...)` call would do. |
| [REACTOR_PERF_FUNCREF](#reactor_perf_funcref) | Reactor.Performance | Info | Yes | A `Command` is created in `Render` without `UseMemo`. |
| [REACTOR_PERSIST_001](#reactor_persist_001) | Reactor.Persistence | Warning | Yes | `UsePersisted` has no explicit scope. |
| [REACTOR_REF_001](#reactor_ref_001) | Reactor.Reference | Warning | | `ElementRef.Current` is read to set a reference property. |
| [REACTOR_STATE_001](#reactor_state_001) | Reactor.State | Warning | | A component implements `INotifyPropertyChanged`, which Reactor ignores. |
| [REACTOR_STATE_002](#reactor_state_002) | Reactor.State | Warning | | A component changes an object it received through `Props`. |
| [REACTOR_STATE_003](#reactor_state_003) | Reactor.State | Warning | | A handler changes a shared object in place, then calls a setter that doesn't re-render the components that read it. |
| [REACTOR_STATE_004](#reactor_state_004) | Reactor.State | Info | | Render reads a static that other code changes. |
| [REACTOR_STATE_005](#reactor_state_005) | Reactor.State | Warning | | A component field is read in render and changed in a handler or effect. |
| [REACTOR_STATE_006](#reactor_state_006) | Reactor.State | Info | | A component's `ShouldUpdate()` always returns `true`. |
| [REACTOR_STATE_007](#reactor_state_007) | Reactor.State | Warning | | A local is changed by a handler and read in render. |
| [REACTOR_STATE_008](#reactor_state_008) | Reactor.State | Warning | | A component with props overrides `ShouldUpdate()`, which is never called for it. |
| [REACTOR_THEME_001](#reactor_theme_001) | Reactor.Style | Warning | Yes | A color is hard-coded instead of using a theme token. |
| [REACTOR_THEME_002](#reactor_theme_002) | Reactor.Style | Info | | A property set with `.Set` has a lightweight styling key. |
| [REACTOR_THEME_003](#reactor_theme_003) | Reactor.Style | Info | Yes | `RequestedTheme` is set with `.Set` instead of its modifier. |
| [REACTOR_THEME_004](#reactor_theme_004) | Reactor.Style | Warning | Yes | A brush is created inline instead of using a theme token. |
| [REACTOR_THREAD_001](#reactor_thread_001) | Reactor.Threading | Warning | Yes | A UI-thread-only member is called from a background task. |
| [REACTOR_THREAD_002](#reactor_thread_002) | Reactor.Threading | Warning | | A task is blocked on the UI thread in `Render` or an effect. |
| [REACTOR_VIS_001](#reactor_vis_001) | Reactor.Layout | Warning | Yes | `Visibility` is set with `.Set` instead of `.IsVisible(...)`. |
| [REACTOR_WIN2D_001](#reactor_win2d_001) | Reactor.Win2D | Error | Yes | A Win2D canvas draws `UseCanvasResources` output without `.UseSharedDevice()`. |

The package also contains source generators. They report their own IDs,
such as `REACTORGEN001` and `REACTOR_LOC001`, which this page does not list.

## Change the severity [#change-the-severity]

Set the severity of one rule in an `.editorconfig` file at the root of your
project or solution:

```ini
[*.cs]
# Fail the build when a hook is called conditionally.
dotnet_diagnostic.REACTOR_HOOKS_001.severity = error

# Turn off one rule.
dotnet_diagnostic.REACTOR_DSL_004.severity = none

# Raise every rule in one category.
dotnet_analyzer_diagnostic.category-Reactor.Hooks.severity = error
```

The values are `error`, `warning`, `suggestion`, `silent`, and `none`. The
category names are in the [table](#all-rules).

To turn off a rule for one line, wrap the line in
`#pragma warning disable REACTOR_DSL_004` and
`#pragma warning restore REACTOR_DSL_004`. To make every warning fail the
build, set `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` in the
project file.

## Examples [#examples]

Each example shows code that a rule flags, and the code that fixes it.
[Rules of Reactor](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor) explains why these rules exist.

**Hooks must run on every render.** This code calls `UseState` only when
`ShouldCount` is true, so `REACTOR_HOOKS_001` fires:

```csharp
// Wrong: REACTOR_HOOKS_001
if (ShouldCount)
{
    var (count, _) = UseState(0);
    return TextBlock($"Count: {count}");
}
return TextBlock("No counter.");
```

Call the hook every time, and move the condition into the output:

```csharp
class HookOrderGood : Component
{
    public bool ShouldCount;

    public override Element Render()
    {
        // Hook always runs; the conditional moves into the render output.
        var (count, _) = UseState(0);
        return ShouldCount
            ? TextBlock($"Count: {count}")
            : TextBlock("No counter.");
    }
}
```

**Items in a dynamic list need a key.** Without `.WithKey`, the reconciler
matches rows by position. `REACTOR_DSL_001` fires:

```csharp
// Wrong: REACTOR_DSL_001
Items.Select(i => TextBox(i.Title, title => Rename(i, title))).ToArray()
```

Key each row by a stable ID. The code fix adds the `.WithKey(...)` call:

```csharp
class TodoListGood : Component
{
    public TodoItem[] Items = System.Array.Empty<TodoItem>();

    public override Element Render() => VStack(4,
        Items.Select(i =>
            TextBox(i.Title, title => Rename(i, title), header: i.Id.ToString())
                .WithKey(i.Id.ToString())                  // stable identity
        ).ToArray()
    );

    void Rename(TodoItem item, string title)
    {
        var index = System.Array.IndexOf(Items, item);
        if (index >= 0)
            Items[index] = item with { Title = title };
    }
}
```

**Use theme tokens, not hard-coded colors.** A hex color does not follow
light, dark, or high-contrast themes. `REACTOR_THEME_001` fires and
suggests a token:

```csharp
// Wrong: REACTOR_THEME_001
Button("Save", () => { }).Background("#0078D4");
```

The code fix replaces the color with the token:

```csharp
// Do:
Button("Save", () => { }).Background(Theme.Accent);
```

## mur check [#mur-check]

[`mur check`](/microsoft-ui-reactor/0.1.0-preview.19/tools/mur-cli#check-your-code) runs `dotnet build`, so it sees
every diagnostic the analyzers report. It does not run a second copy of the
rules. It changes how the results are shown:

- In the default mode, it prints errors and `REACTOR_` warnings. It hides
  info-level rules and most other warnings, including `REACTOR0050`, whose ID
  has no underscore. `--final` prints everything. `--strict` ranks every
  warning as an error, so all warnings print.
- For 11 rules it adds a pointer to the skill section that explains the fix:
  `REACTOR_HOOKS_001`, `REACTOR_HOOKS_004`, `REACTOR_HOOKS_005`,
  `REACTOR_HOOKS_006`, `REACTOR_HOOKS_009`, `REACTOR_THEME_001`,
  `REACTOR_THEME_002`, `REACTOR_A11Y_001`, `REACTOR_DSL_001`,
  `REACTOR_DOCK_001`, and `REACTOR_ITEMS_002`.
- For compiler errors such as `CS0103` and `CS1061`, it suggests the Reactor
  name you probably meant (`→ try: ...`). These suggestions cover mistakes
  that the analyzers can't see, because the code does not compile.
- It has eighteen rules of its own for common mistakes. Twelve of them mirror
  analyzers: one turns `REACTOR_DYM_006` into the hex value for an unknown
  color name, one turns `REACTOR_MOD_004` into the call to remove, one turns
  `REACTOR_CHART_001` into the margin call to move, one turns
  `REACTOR_LAYOUT_001` into the size modifier to add, one turns
  `REACTOR_LAYOUT_002` into the builder argument to use, and one for each of
  `REACTOR_STATE_002` to `REACTOR_STATE_008` names the value to move into
  state or the override to change. The `REACTOR_MOD_004`,
  `REACTOR_LAYOUT_002`, `REACTOR_STATE_004` and `REACTOR_STATE_006` rules are
  Info, which the build doesn't print, so they show only when a project
  raises them to a warning in `.editorconfig`.

The
[`mur check` design notes](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/reference/mur-check-did-you-mean.md)
describe each tier and rule.

## Rule reference [#rule-reference]

Each entry says what the rule catches and what to do instead. The anchor of
each entry is the rule ID in lower case, for example
`analyzers.md#reactor_hooks_001`.

### Hooks [#hooks]

#### REACTOR_HOOKS_001 [#reactor_hooks_001]

A hook is called inside an `if`, a loop, a `switch`, or a lambda. Reactor
matches hooks by call order, so the order must be the same on every render.
Call the hook every time and branch on its result.

#### REACTOR_HOOKS_002 [#reactor_hooks_002]

A hook comes after an early `return`. On renders that return early, the
hooks below it are skipped and the order breaks. Move every hook above the
first `return`.

#### REACTOR_HOOKS_003 [#reactor_hooks_003]

The `UseEffect` lambda is `async`, so it compiles as `async void`.
Exceptions escape, the cleanup does not wait for the work, and a setter can
run after the component unmounts. Move the async work into a method and
start it from a normal effect. The code fix does this.

#### REACTOR_HOOKS_004 [#reactor_hooks_004]

A hook dependency is a new object, such as an array or a lambda, on every
render. It never equals the previous value, so the hook runs every time.
Wrap it in `UseMemo`, move it to a field, or pass a simple value instead.

#### REACTOR_HOOKS_005 [#reactor_hooks_005]

A hook is called outside `Render` or a custom hook. Only call hooks from a
`Render` override or from a method whose name starts with `Use`.

#### REACTOR_HOOKS_006 [#reactor_hooks_006]

A resource fetcher calls something that looks like a write. Resources run
again when their dependencies change, on retry, and on focus. Use
`UseMutation` for writes. See [Async resources](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources).

#### REACTOR_HOOKS_007 [#reactor_hooks_007]

The builder passed to `UseMemoCells`, `UseMemoCellsByKey`, or
`UseMemoCellsByIndex` uses a value that is not in its dependency list. The
cell does not update when that value changes. Add the value to the
dependencies.

#### REACTOR_HOOKS_008 [#reactor_hooks_008]

A state variable is read right after its setter in the same handler. The
setter only schedules a new render, so the variable still has the old value.
Use the value you passed to the setter.

#### REACTOR_HOOKS_009 [#reactor_hooks_009]

A `Command` sets `DebounceMs`, but it is not created with `UseCommand`. The
debounce state lives in that hook, so the command does not debounce. Create
it with `UseCommand(...)`. See [Commanding](/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding).

#### REACTOR_HOOKS_010 [#reactor_hooks_010]

An object or collection is changed in place, and the same instance is
passed back to its setter. The setter sees an equal value and does not
re-render. Pass a new instance, for example with a `with` expression or a
copy of the list.

#### REACTOR_HOOKS_011 [#reactor_hooks_011]

An input such as a `TextBox` shows a value from state, but its change
callback is empty or ignores the new value. The user's edits are lost.
Update state in the callback, or make the control read-only.

#### REACTOR_HOOKS_012 [#reactor_hooks_012]

A `Memo` dependency is a new object on every render, so the memo never
reuses its result. Make it stable with `UseMemo` or a field, or pass a
simple key.

#### REACTOR_HOOKS_013 [#reactor_hooks_013]

The initial value of `UseState` or `UsePersisted` allocates a new object on
every render, but the hook only reads it once. Wrap it in
`UseMemo(() => ..., [])`.

### State and context [#state-and-context]

#### REACTOR_STATE_001 [#reactor_state_001]

A component implements `INotifyPropertyChanged`. Reactor never listens to
it, so raising `PropertyChanged` does nothing. Keep state in `UseState`, or
use one of the observable bridges in [State management](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system).

#### REACTOR_STATE_002 [#reactor_state_002]

A component adds to, removes from, or assigns into an object it received
through `Props`. The parent owns that object, and changing it doesn't
schedule a render, so the parent and other components that show it keep
the old value until something else re-renders them. A setter in this
component re-renders only this component. In a handler, give the component
a callback in its props and let the parent make the change, or copy the
value into state. During render, work on a copy. See
[Components](/microsoft-ui-reactor/0.1.0-preview.19/guides/components).

#### REACTOR_STATE_003 [#reactor_state_003]

A handler changes a shared object in place and then calls a setter for
some other state. The object is a static that another component reads
during render, or a context value. The change doesn't schedule a render,
and a setter re-renders only its own component, so the
components that read the object can keep showing the old value. Keep the
data in state or a context and pass a new value, or make it observable
with `UseObservable` or `UseCollection`. For a context value, the provider
should keep the whole value in state and provide a new one. The rule reports only
when the setter runs after the change and the other component reads the
part that changed. It needs the whole project, so the editor shows it only
with full-solution analysis on.

#### REACTOR_STATE_004 [#reactor_state_004]

Render reads a static field or property that other code assigns, or whose
object other code changes in place. Changing a static doesn't re-render
anything, so the output can go stale. Keep the value in state, provide it
through a [context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context), or wrap an observable source with
`UseObservable`. Statics that are only set in their initializer or a
static constructor aren't reported. Like `REACTOR_STATE_003`, the editor
shows it only with full-solution analysis on.

#### REACTOR_STATE_005 [#reactor_state_005]

A component field is read during render and changed in an event handler,
an effect, or a method passed as a callback. Reactor doesn't track fields,
so the change only shows up when something else re-renders the component.
Keep the value in `UseState`, or in `UseRef` if it shouldn't affect the
output. A handler that always calls this component's own setter after the
write, with a value that can change, isn't reported, since that setter
re-renders the component. A setter from an inline `Memo` or `RenderEachTime`
function only counts when every read of the field is inside that function,
since it re-renders only that function. The component's own setter doesn't
cover a read inside a `Memo` whose dependencies didn't change, because that
`Memo` skips the render. Neither does it cover a keyed `Memo(key, () => …)`
factory, which re-runs only when its key changes. A write to one member
(`_cart.Items.Add(x)`) only matters to reads of that member.

#### REACTOR_STATE_006 [#reactor_state_006]

A component without props overrides `ShouldUpdate()` to always return
`true`, so it skips its update check and re-renders whenever its parent's
render reaches it. Context reads through `UseContext` already re-render it
when the value changes. If it depends on other shared data, move that data
into state, a context or an observable first, then remove the override.

#### REACTOR_STATE_007 [#reactor_state_007]

A handler changes a local variable that render also reads, for example
`int count = 0;` and `Button($"{count}", () => count++)`. Changing a local
doesn't schedule a render. A local declared in the render body is also
declared again on the next render, so it starts from its initial value.
Keep the value in `UseState`, or in `UseRef` if it shouldn't affect the
output. If the local is the value half of `var (count, setCount) =
UseState(0)`, call `setCount` instead of assigning it.

#### REACTOR_STATE_008 [#reactor_state_008]

A `Component<TProps>` overrides the parameterless `ShouldUpdate()`. Reactor
calls `ShouldUpdate(oldProps, newProps)` for a component with props, so the
override never runs. Override `ShouldUpdate(TProps? oldProps, TProps?
newProps)` instead, or move the logic into that override if it already
exists. For value-type props such as `int`, the parameters are plain `int`.
An override that calls `ShouldUpdate()` from the props-aware one isn't
reported.

#### REACTOR_CTX_001 [#reactor_ctx_001]

A context value is a new object on every render, so every component that
reads the context re-renders. Wrap the value in `UseMemo`. See
[Context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context).

#### REACTOR_PERSIST_001 [#reactor_persist_001]

`UsePersisted` is called without a scope, so it uses
`PersistedScope.Application` and is shared by every window. Pass
`PersistedScope.Window` or `PersistedScope.Application` so the scope is
clear. See [Persistence](/microsoft-ui-reactor/0.1.0-preview.19/guides/persistence).

### Lists and keys [#lists-and-keys]

#### REACTOR_DSL_001 [#reactor_dsl_001]

An item built in a dynamic list has no `.WithKey(...)`. The reconciler
matches rows by position, so an insert or a reorder re-creates the rows and
loses focus and state. Add a key from the item's ID.

#### REACTOR_DSL_002 [#reactor_dsl_002]

`.WithKey(...)` uses the list index, or a value such as `Guid.NewGuid()`
or `DateTime.Now`. These keys change when the list changes, so the rows are
re-created. Use the item's ID.

#### REACTOR_DSL_003 [#reactor_dsl_003]

A key selector, for example in a typed `ListView<T>`, ignores its item and
returns the same key for every item. Return a unique key for each item,
such as `item.Id`.

#### REACTOR_DSL_004 [#reactor_dsl_004]

The item implements `IReactorKeyed`, so `ForEach` already keys it. The
`.WithKey(...)` call repeats that key and can be removed.

#### REACTOR_ITEMS_001 [#reactor_items_001]

`.Set(...)` assigns `ItemsSource` on a collection element that Reactor
fills itself. This fights the keyed diff. Pass the data through the
element's `items` argument. See [Collections](/microsoft-ui-reactor/0.1.0-preview.19/controls/collections).

#### REACTOR_ITEMS_002 [#reactor_items_002]

An `ItemsView` view builder returns something other than an
`ItemContainer`. `ItemsView` needs an `ItemContainer` root. The code fix
wraps the result in `ItemContainer(...)`.

#### REACTOR_MEMO_001 [#reactor_memo_001]

A modifier is applied to a keyed `Memo(key, factory)` wrapper. A wrapper
with modifiers can't use the cache that virtualized lists use when they
recycle rows. Move the modifiers inside the factory.

### Modifiers and .Set [#modifiers-and-set]

#### REACTOR_MOD_001 [#reactor_mod_001]

A placement modifier, such as `.Grid(...)` or `.Canvas(...)`, is applied
more than once in one chain. The last call replaces the earlier ones. Merge
them into one call.

#### REACTOR_MOD_002 [#reactor_mod_002]

`.Set(...)` writes a property that has a Reactor modifier. Its callback runs
during mount and update. Removing the callback alone leaves previous writes
in place. A declarative modifier can still overwrite or clear the same
property during reconciliation. Use the modifier instead.

This rule replaces `REACTOR_POOL_001`, which reported the same writes as a
Warning on pooled controls. That rule is retired: returning a control to
the pool does not lose a `.Set` write, because the next mount runs the
callback again.

#### REACTOR_MOD_003 [#reactor_mod_003]

The modifier does nothing on this control type. For example, `.Background`
has no effect on a `Rectangle`, because shapes use `.Fill`. Use the
modifier that the control supports.

#### REACTOR_MOD_004 [#reactor_mod_004]

A later declaration replaces this modifier's value, so the earlier one
never takes effect. In `TextBlock("t").Width(100).Width(50)` the width is
50. A flyout or a keyed `Memo(key, factory)` puts its modifiers on the
control of the element it wraps, and the wrapper's value wins, so
`Flyout(TextBlock("t").Width(100), menu).Width(50)` is 50 too. The code fix
removes the earlier call. On a keyed `Memo`, also move the wrapper's call
into the factory, as `REACTOR_MEMO_001` says.

A call is reported only when every value it sets is replaced, so
`.Center().HAlign(...)` is fine. A later `null` doesn't replace anything,
so `.ToolTip("a").ToolTip(null)` keeps `"a"`. Under a wrapper, a target
with `.OnMount(...)`, `.Set(...)`, `.Ref(...)` or a transition or animation
isn't reported, because those see the target's value before the wrapper's
lands. The same goes for a target built by a helper rather than a factory
call, a wrapper that animates, `.RequestedTheme()`, and composition
modifiers such as `.Rotation()`, whose target value can take the
composition visual on its own. `.Margin()`, `.Padding()` and
`.BorderThickness()` combine with their inline edges. In one chain a
`.MarginInlineStart()` lays its edge over the `.Margin()` in either order.
On a wrapper, a `.Margin()` replaces the target's inline edge, while an
inline edge still lays over the target's `.Margin()`. Handlers, `.Ref()`,
reference modifiers such as `.XYFocusUp()`, and `.WithToolTip()` or
`.WithFlyout()` content aren't property values, so they're never reported.
The rule sees only one expression, so a helper that returns
`Card().Padding(8)` and a caller that adds `.Padding(16)` aren't caught.

#### REACTOR_PERF_001 [#reactor_perf_001]

`.Width(...)` and `.Height(...)` are chained on a built-in element. Each call
copies the element, so one `.Size(width: ..., height: ...)` call saves a copy.
The code fix makes the change and keeps the arguments in their original
order. This is a small allocation saving, not a bug. See
[Analyzer architecture](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/analyzer-architecture#combined-sizing-without-extra-copies).

#### REACTOR_VIS_001 [#reactor_vis_001]

`.Set(c => c.Visibility = ...)` is not tracked. Removing the callback does
not undo the write, and `.IsVisible(...)` can overwrite it. Use
`.IsVisible(bool)`.

#### REACTOR_EVENT_001 [#reactor_event_001]

An event is subscribed inside `.Set(...)`, which runs on every render and
adds a new handler each time. Use the event modifier if there is one.
Otherwise, subscribe in `.OnMountAdd(...)` and unsubscribe in
`.OnUnmountAdd(...)`.

### Controls and selection [#controls-and-selection]

#### REACTOR_CTRL_001 [#reactor_ctrl_001]

The control's selection is controlled by `SelectedIndex`, and
`.Set(x => x.SelectedItem = ...)` sets it a second way. The two fight.
Remove the `.Set(...)` call.

#### REACTOR_OPT_001 [#reactor_opt_001]

A selection property of type `Optional<T>` gets a sentinel value such as
`-1`. That forces the value on every render. Use `Optional<T>.Unset` to let
the control own the selection.

#### REACTOR_CMD_001 [#reactor_cmd_001]

An element sets both `Command` and its own callback, such as `OnClick`.
Reactor runs the callback, so the command never runs. Remove one of them.
See [Commanding](/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding).

#### REACTOR_PERF_FUNCREF [#reactor_perf_funcref]

A `new Command { ... }` is created in `Render` on every render. Wrap it in
`UseMemo(() => new Command { ... }, deps)` to keep one instance. The code
fix does this and works out the dependencies.

#### REACTOR_INPUT_001 [#reactor_input_001]

`.OnKeyDown` checks for a Ctrl or Alt shortcut. `.OnKeyDown` only runs while
the element has focus, so the shortcut doesn't work elsewhere. Register a
command with an accelerator instead. See
[Input and gestures](/microsoft-ui-reactor/0.1.0-preview.19/guides/input-and-gestures).

#### REACTOR_INPUT_002 [#reactor_input_002]

A drop handler calls `TryGetFiles`, which can return network paths, device
paths, links, and virtual files from the drag source. Use
`TryGetSafeLocalFiles` to keep only safe local files.

### Theming [#theming]

#### REACTOR_THEME_001 [#reactor_theme_001]

A color is hard-coded, for example `"#0078D4"`. It does not change with the
light, dark, or high-contrast theme. Use a `Theme` token, such as
`Theme.Accent`. See [Theming tokens](/microsoft-ui-reactor/0.1.0-preview.19/guides/theming-tokens).

#### REACTOR_THEME_002 [#reactor_theme_002]

`.Set(...)` writes a control property that also has a lightweight styling
resource key. The hover and pressed states keep their own colors. Set the
resource with `.Resources(r => r.Set(...))` instead.

#### REACTOR_THEME_003 [#reactor_theme_003]

`RequestedTheme` is set through `.Set(...)`. Use the
`.RequestedTheme(...)` modifier.

#### REACTOR_THEME_004 [#reactor_theme_004]

A brush, such as `new SolidColorBrush(Colors.White)`, is created inline. It
does not follow the theme. Use a `Theme` token.

### Accessibility [#accessibility]

#### REACTOR_A11Y_001 [#reactor_a11y_001]

A button shows only an icon or an element, not text. Screen readers can't
announce it. Add `.AutomationName("...")`. See
[Accessibility](/microsoft-ui-reactor/0.1.0-preview.19/guides/accessibility).

#### REACTOR_A11Y_002 [#reactor_a11y_002]

An image has no accessible name. Add `.AutomationName("...")` as alt text,
or `.AccessibilityHidden()` if the image is only decoration.

#### REACTOR_A11Y_003 [#reactor_a11y_003]

A form field has no label. Add a `header:` argument, `.Header(...)`,
`.AutomationName(...)`, or `.LabeledBy(...)`.

#### REACTOR_A11Y_004 [#reactor_a11y_004]

A container has `.OnTapped(...)` but is not a tab stop, so keyboard users
can't reach it. Add `.IsTabStop(true)`, and handle Enter and Space in
`.OnKeyDown(...)`.

### Did you mean [#did-you-mean]

These rules catch names and arguments that are close to a real Reactor
API, usually typed by a person or an AI agent that guessed.

#### REACTOR_DYM_001 [#reactor_dym_001]

A Reactor property is called with parentheses, as if it were a method.
Remove the parentheses.

#### REACTOR_DYM_002 [#reactor_dym_002]

The `Theme` background token does not exist. The message names the token
you probably meant.

#### REACTOR_DYM_003 [#reactor_dym_003]

The name is not defined, but it is close to a Reactor factory name. The
message and the code fix suggest the factory.

#### REACTOR_DYM_004 [#reactor_dym_004]

A factory call is missing a required argument. The message shows the call
with the argument added.

#### REACTOR_DYM_005 [#reactor_dym_005]

A factory expects an element, but you passed a string. Wrap the string in a
text factory such as `TextBlock(...)`.

#### REACTOR_DYM_006 [#reactor_dym_006]

A color string, such as `"orange"`, is not a format Reactor can read, so the
color renders gray. The message suggests a hex value. Better still, use a
`Theme` token.

### Animation [#animation]

#### REACTOR_ANIM_002 [#reactor_anim_002]

The trigger passed to `.Keyframes(...)` changes on every render, so the
animation restarts each time and flickers. Pass a value that changes only
when you want to replay it, such as a counter in state. See
[Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation).

#### REACTOR_ANIM_003 [#reactor_anim_003]

An `async` lambda is passed to `WithAnimation`. Changes after the first
`await` are not animated. Use one `WithAnimation` call for each step, around
each `await`.

#### REACTOR_ANIM_004 [#reactor_anim_004]

`.Set(...)` or `.OnMount(...)` writes `Rotation`, `Scale`, `CenterPoint`,
`RotationAxis`, `TransformMatrix` or a `*Transition` property, or calls
`StartAnimation`, on an element whose modifiers already own its composition
visual, such as `.Scale(...)`, `.Rotation(...)` or `.Keyframes(...)`. WinUI
rejects the write. Use the matching modifier, such as `.Rotation(...)` or
`.OpacityTransition()`; the code fix rewrites the simple cases. The rule also
flags a `.Set` that writes `Translation` on an element that uses
`.Translation(...)`. See [Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation).

### Layout and media [#layout-and-media]

#### REACTOR_GRID_001 [#reactor_grid_001]

A `Grid` declares a row or column that no child is placed in. Remove the
track, or place a child in it. See [Layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout).

#### REACTOR_MEDIA_001 [#reactor_media_001]

A `WebView2` is a direct child of a stack and has no `.Width` and
`.Height`. It sizes itself to the page and keeps changing size. Set
`.Width` and `.Height`, or put it in a fixed-size grid cell.

#### REACTOR_LAYOUT_001 [#reactor_layout_001]

A `FitParent(...)`, or a chart's `.FitParent()`, is a direct child of a
`VStack` or `HStack` and has no size on the stacking axis. The stack gives it
unbounded space on that axis, so it stays an empty placeholder and never
renders its content. Chain `.Height(...)` (for a `VStack`) or `.Width(...)`
(for an `HStack`) after the FitParent, or put it in a Grid `*` track or a
Flex child with grow. A `.OnMount(...)` callback or `.ApplyStyle(...)` after it
also silences the rule, because either can set the size. See [Layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout#fitparent-inside-an-unsized-vstack).

#### REACTOR_LAYOUT_002 [#reactor_layout_002]

A `FitParent` builder reads a local that the surrounding render computed from
`ActualWidth`, `ActualHeight`, `ActualSize` or `RenderSize`. A resize reruns only
the FitParent's builder with the new size, not the surrounding render code, so
the local keeps the value it had at the last page render. For example,
`bool wide = panel.ActualWidth > 450;` followed by
`FitParent((w, h) => wide ? Wide() : Compact())` keeps choosing the layout from
the old width. If the local should measure this slot, use the builder's `w` or
`h` argument instead. There is no code fix, because the measured element might
intentionally be a different one. The rule applies to every `FitParent` builder,
with or without options, and it ignores captures that aren't measurements. See [Layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout#fitparent-size-baked-content).

#### REACTOR_CHART_001 [#reactor_chart_001]

A `.Margin(left, top, right, bottom)` comes after a line, bar or area chart's
`.FitParent()`, directly or after layout modifiers such as `.Height(...)`. There it
sets the layout margin of the FitParent wrapper, and the chart's axis margins revert
to their defaults. For the `.FitParent()` extension call, the code fix moves the
call before `.FitParent()` when that can't reorder side effects (it needs constant
margin values, or constant arguments on the calls it moves ahead of). If you meant a
layout margin, use `.Margin(new Thickness(...))`. The rule stays quiet when the
builder already sets its axis margins before `.FitParent()`, or comes from a
variable or a helper that might. See [Charting](/microsoft-ui-reactor/0.1.0-preview.19/controls/charting).

### Lifecycle and threading [#lifecycle-and-threading]

#### REACTOR_LIFECYCLE_002 [#reactor_lifecycle_002]

A `UseEffect` creates a long-lived object, such as a timer or a
subscription, and returns no cleanup. It keeps running after the component
unmounts. Return a cleanup action that disposes it. See
[Effects](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects).

#### REACTOR_DIALOG_001 [#reactor_dialog_001]

`ContentDialog.ShowAsync()` opens a dialog outside the Reactor tree. Use the
`ContentDialog(...)` element with `IsOpen` instead. See
[Dialogs and flyouts](/microsoft-ui-reactor/0.1.0-preview.19/controls/dialogs-and-flyouts).

#### REACTOR_NAV_001 [#reactor_nav_001]

A `UseNavigation` handle is stored in a static field or property. It
outlives the page and holds on to its dispatcher. Read it with
`UseNavigation<TRoute>()` where you need it, or pass it through context.

#### REACTOR_THREAD_001 [#reactor_thread_001]

A member that must run on the UI thread is called inside a background task.
Move the call back to the UI thread with
`ReactorApp.UIDispatcher?.TryEnqueue(...)`. See
[Threading and dispatch](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch).

#### REACTOR_THREAD_002 [#reactor_thread_002]

`Render` or an effect blocks on a task, for example with `.Result` or
`.Wait()`. That freezes the UI. Use `UseResource`, or `await` inside an
effect.

### Advanced features [#advanced-features]

#### REACTOR_DOCK_001 [#reactor_dock_001]

`OnLiveLayoutChanged` passes the live dock layout straight into a setter.
The dock host already owns that layout, so writing it back breaks drag,
tab, and splitter behavior. Only read the layout in this callback. See
[Docking](/microsoft-ui-reactor/0.1.0-preview.19/guides/docking).

#### REACTOR_ICON_001 [#reactor_icon_001]

A `WindowIcon` is passed to a surface that can't use its kind. For example,
the tray icon can't read a `FromResource` icon. The icon is dropped at run
time. The message names the kind to use instead.

#### REACTOR_WIN2D_001 [#reactor_win2d_001]

A Win2D canvas draws resources from `UseCanvasResources`, which live on the
shared device, but the canvas does not call `.UseSharedDevice()`.
This crashes at run time. Add `.UseSharedDevice()` to the canvas. See
[Win2D canvas](/microsoft-ui-reactor/0.1.0-preview.19/controls/win2d-canvas).

### Custom controls [#custom-controls]

These rules apply when you write your own control descriptors or handlers.
See [Extending Reactor controls](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/extending-reactor-controls).

#### REACTOR0050 [#reactor0050]

A OneWay descriptor entry uses `Optional<T>` but has no `dp:` argument.
Without the dependency property, `Unset` skips the write instead of clearing
the value. Add `dp:`. This is the only rule with a help link today. It
points to
[spec 050](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/specs/050-controlled-prop-authority-and-optional-t.md).

#### REACTOR_DESC_001 [#reactor_desc_001]

The handler factory passed to `ControlRegistry.Register` is not a `static`
lambda. Mark it `static`, and move any captured state out, so trimming and
[Native AOT](/microsoft-ui-reactor/0.1.0-preview.19/guides/native-aot) stay safe.

#### REACTOR_REF_001 [#reactor_ref_001]

`ElementRef.Current` is read to set a reference property. That value is a
snapshot, so it breaks when the target mounts late or unmounts. Declare the
reference through `descriptor.Reference` or `binding.Reference`.

#### REACTOR_LIFECYCLE_003 [#reactor_lifecycle_003]

A handler calls `Reconciler.UpdateChild`, which does not check that the
child's element type is the same, and does not unmount a control it
replaces. Call `Reconcile` and install its result when it differs from the
current control.

## How it works [#how-it-works]

[Analyzer architecture](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/analyzer-architecture) explains how the
analyzers are built, tested, and packed.

## Tips [#tips]

- Treat analyzer warnings as real bugs. Most of them point at code that
  compiles but behaves wrongly at run time.
- In CI, set `TreatWarningsAsErrors`, or run
  `mur check -- -p:TreatWarningsAsErrors=true`, so new warnings fail the
  build. `mur check --strict` shows every warning but keeps the build's exit
  code.
- Info-level rules don't fail a build. Run `mur check --final` before you
  merge to see them.
- If a rule is wrong for your code, turn it off for that line with
  `#pragma`, not for the whole project.

## Next Steps [#next-steps]

- **[Rules of Reactor](/microsoft-ui-reactor/0.1.0-preview.19/get-started/rules-of-reactor)**: the rules the analyzers enforce, and why
- **[mur CLI](/microsoft-ui-reactor/0.1.0-preview.19/tools/mur-cli)**: run `mur check` and its modes
- **[Analyzer architecture](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/analyzer-architecture)**: how the analyzers work inside
- **[Developer tools](/microsoft-ui-reactor/0.1.0-preview.19/tools)**: where analyzers fit in the inner loop
