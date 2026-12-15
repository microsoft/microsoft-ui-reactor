# Control modifiers: Shared controls

Modifiers that several kinds of controls share, such as headers, placeholders and selection events.

Modifiers are extension methods that return a changed copy of the element, so you can chain them.

**Learn more:** [Controls](../../controls.md)

## `ActionButtonClick`

Wires the action-button click handler. Passing `null` clears.

```csharp
InfoBarElement ActionButtonClick(this InfoBarElement el, Action? handler)
TeachingTipElement ActionButtonClick(this TeachingTipElement el, Action? handler)
```

Declared in `ElementExtensions`.

**Applies to:** [`InfoBarElement`](../elements/status-and-info.md#infobarelement), [`TeachingTipElement`](../elements/dialogs-and-flyouts.md#teachingtipelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action?` |  |

## `CheckedStateChanged`

Wires the three-state checked-changed handler (`null` = indeterminate). Passing `null` as the handler clears it.

```csharp
CheckBoxElement CheckedStateChanged(this CheckBoxElement el, Action<bool?>? handler)
ToggleButtonElement CheckedStateChanged(this ToggleButtonElement el, Action<bool?>? handler)
```

Declared in `ElementExtensions`.

**Applies to:** [`CheckBoxElement`](../elements/input.md#checkboxelement), [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<bool?>?` |  |

## `Click`

```csharp
SettingsCardElement Click(this SettingsCardElement element, Action? handler)
ButtonElement Click(this ButtonElement el, Action? handler)
HyperlinkButtonElement Click(this HyperlinkButtonElement el, Action? handler)
RepeatButtonElement Click(this RepeatButtonElement el, Action? handler)
SplitButtonElement Click(this SplitButtonElement el, Action? handler)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `Click(SettingsCardElement, Action?)` | Sets [`SettingsCardElement.OnClick`](../elements/settings.md#settingscardelement). |
| `Click(ButtonElement, Action?)` | Wires a click handler (sets [`ButtonElement.OnClick`](../elements/buttons.md#buttonelement)). Passing `null` clears any existing handler. |
| `Click(HyperlinkButtonElement, Action?)` | Wires a click handler (sets [`HyperlinkButtonElement.OnClick`](../elements/buttons.md#hyperlinkbuttonelement)). Passing `null` clears. |
| `Click(RepeatButtonElement, Action?)` | Wires a click handler that fires repeatedly while held. Passing `null` clears. |
| `Click(SplitButtonElement, Action?)` | Wires the primary-button click handler. Passing `null` clears. |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`ButtonElement`](../elements/buttons.md#buttonelement), [`HyperlinkButtonElement`](../elements/buttons.md#hyperlinkbuttonelement), [`RepeatButtonElement`](../elements/buttons.md#repeatbuttonelement), [`SplitButtonElement`](../elements/buttons.md#splitbuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action?` |  |

## `Closed`

```csharp
ContentDialogElement Closed(this ContentDialogElement el, Action<ContentDialogResult>? handler)
FlyoutElement Closed(this FlyoutElement el, Action? handler)
InfoBarElement Closed(this InfoBarElement el, Action? handler)
PopupElement Closed(this PopupElement el, Action? handler)
TeachingTipElement Closed(this TeachingTipElement el, Action? handler)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `Closed(ContentDialogElement, Action<ContentDialogResult>?)` | Wires the closed handler. Receives the `ContentDialogResult` indicating which button dismissed the dialog. Passing `null` clears. |
| `Closed(FlyoutElement, Action?)` | Wires the closed handler. Passing `null` clears. |
| `Closed(InfoBarElement, Action?)` | Wires the closed handler. Passing `null` clears. |
| `Closed(PopupElement, Action?)` | Wires the closed handler. Passing `null` clears. |
| `Closed(TeachingTipElement, Action?)` | Wires the closed handler. Passing `null` clears. |

**Applies to:** [`ContentDialogElement`](../elements/dialogs-and-flyouts.md#contentdialogelement), [`FlyoutElement`](../elements/dialogs-and-flyouts.md#flyoutelement), [`InfoBarElement`](../elements/status-and-info.md#infobarelement), [`PopupElement`](../elements/dialogs-and-flyouts.md#popupelement), [`TeachingTipElement`](../elements/dialogs-and-flyouts.md#teachingtipelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<ContentDialogResult>?` or `Action?` |  |

## `Command`

```csharp
SettingsCardElement Command(this SettingsCardElement element, Command? value)
ButtonElement Command(this ButtonElement el, Command command)
HyperlinkButtonElement Command(this HyperlinkButtonElement el, Command command)
RepeatButtonElement Command(this RepeatButtonElement el, Command command)
ToggleButtonElement Command(this ToggleButtonElement el, Command command)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `Command(SettingsCardElement, Command?)` | Sets the Reactor [`SettingsCardElement.Command`](../elements/settings.md#settingscardelement) a click runs. |
| `Command(ButtonElement, Command)` | Binds a [`Command`](../input/Command.md) to a custom-content [`ButtonElement`](../elements/buttons.md#buttonelement) by lifting it onto the typed [`ButtonElement.Command`](../elements/buttons.md#buttonelement) property (issues #133, #153, unified in #637). The reconciler invokes Execute/ExecuteAsync on click, folds the command's [`Command.IsEnabled`](../input/Command.md#isenabled) into the IsEnabled descriptor entry (re-applied when the command's derived enabled state changes — field-aware, not on every render — and coexisting with `.IsDisabledFocusable()`'s coercion), and flows Description / Accelerator / AccessKey — all field-aware, with no per-render [`ButtonElement.Setters`](../elements/buttons.md#buttonelement) lambda. Pairs with `Button(content)` so icon-plus-label buttons auto-disable like the `Button(Command)` factory. The modifier makes the command fully take over: any [`ButtonElement.OnClick`](../elements/buttons.md#buttonelement) already on the element is cleared so the command — not a stale click handler — dispatches (issue #637; matches the pre-#637 modifier, and the `Button(Command)` factory which builds the element with no `OnClick`). A raw `.Set(...)` setter runs after the command metadata and therefore overrides it. |
| `Command(HyperlinkButtonElement, Command)` | Binds a [`Command`](../input/Command.md) to a [`HyperlinkButtonElement`](../elements/buttons.md#hyperlinkbuttonelement), clearing any existing `OnClick` so the command takes over dispatch. See [`Command`](#command). (issues #133, #637) |
| `Command(RepeatButtonElement, Command)` | Binds a [`Command`](../input/Command.md) to a [`RepeatButtonElement`](../elements/buttons.md#repeatbuttonelement), clearing any existing `OnClick` so the command takes over dispatch. See [`Command`](#command). (issues #133, #637) |
| `Command(ToggleButtonElement, Command)` | Binds a [`Command`](../input/Command.md) to a [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement). The command fires on each toggle (check and uncheck), matching the `ToggleButton(Command)` factory; any existing toggle callback (`OnIsCheckedChanged` / `OnCheckedStateChanged`) is cleared so the command takes over dispatch. See [`Command`](#command). (issues #133, #637) |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`ButtonElement`](../elements/buttons.md#buttonelement), [`HyperlinkButtonElement`](../elements/buttons.md#hyperlinkbuttonelement), [`RepeatButtonElement`](../elements/buttons.md#repeatbuttonelement), [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Command?`](../input/Command.md) |  |
| `command` | [`Command`](../input/Command.md) |  |

## `Content`

```csharp
SettingsCardElement Content(this SettingsCardElement element, Element? value)
SettingsExpanderElement Content(this SettingsExpanderElement element, Element? value)
InfoBarElement Content(this InfoBarElement el, Element content)
TitleBarElement Content(this TitleBarElement el, Element content)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `Content(SettingsCardElement, Element?)` | Sets the [`SettingsCardElement.Content`](../elements/settings.md#settingscardelement) child. |
| `Content(SettingsExpanderElement, Element?)` | Sets [`SettingsExpanderElement.Content`](../elements/settings.md#settingsexpanderelement). |
| `Content(InfoBarElement, Element)` | Custom rich content rendered below the message (overload to the message string). |
| `Content(TitleBarElement, Element)` | Sets the centered content slot of the title bar (typically a search box). |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement), [`InfoBarElement`](../elements/status-and-info.md#infobarelement), [`TitleBarElement`](../elements/navigation.md#titlebarelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Element?`](../elements/Element.md) |  |
| `content` | [`Element`](../elements/Element.md) |  |

## `Description`

```csharp
SettingsCardElement Description(this SettingsCardElement element, string? value)
SettingsExpanderElement Description(this SettingsExpanderElement element, string? value)
ComboBoxElement Description(this ComboBoxElement el, string description)
NumberBoxElement Description(this NumberBoxElement el, string description)
TextBoxElement Description(this TextBoxElement el, string description)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `Description(SettingsCardElement, string?)` | Sets [`SettingsCardElement.Description`](../elements/settings.md#settingscardelement). |
| `Description(SettingsExpanderElement, string?)` | Sets [`SettingsExpanderElement.Description`](../elements/settings.md#settingsexpanderelement). |
| `Description(ComboBoxElement, string)` | Help text rendered below the box. |
| `Description(NumberBoxElement, string)` | Sets the help/description text rendered below the box. |
| `Description(TextBoxElement, string)` | Sets the help/description text rendered below the box. |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement), [`ComboBoxElement`](../elements/input.md#comboboxelement), [`NumberBoxElement`](../elements/input.md#numberboxelement), [`TextBoxElement`](../elements/input.md#textboxelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `string?` |  |
| `description` | `string` |  |

## `Header`

```csharp
SettingsCardElement Header(this SettingsCardElement element, string? value)
SettingsExpanderElement Header(this SettingsExpanderElement element, string? value)
AutoSuggestBoxElement Header(this AutoSuggestBoxElement el, string header)
ComboBoxElement Header(this ComboBoxElement el, string header)
PasswordBoxElement Header(this PasswordBoxElement el, string header)
SliderElement Header(this SliderElement el, string header)
TextBoxElement Header(this TextBoxElement el, string header)
ToggleSwitchElement Header(this ToggleSwitchElement el, string header)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `Header(SettingsCardElement, string?)` | Sets [`SettingsCardElement.Header`](../elements/settings.md#settingscardelement). |
| `Header(SettingsExpanderElement, string?)` | Sets [`SettingsExpanderElement.Header`](../elements/settings.md#settingsexpanderelement). |
| `Header(AutoSuggestBoxElement, string)` | Optional label rendered above the box. |
| `Header(ComboBoxElement, string)` |  |
| `Header(PasswordBoxElement, string)` | Optional label rendered above the box. |
| `Header(SliderElement, string)` |  |
| `Header(TextBoxElement, string)` |  |
| `Header(ToggleSwitchElement, string)` |  |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement), [`AutoSuggestBoxElement`](../elements/input.md#autosuggestboxelement), [`ComboBoxElement`](../elements/input.md#comboboxelement), [`PasswordBoxElement`](../elements/input.md#passwordboxelement), [`SliderElement`](../elements/input.md#sliderelement), [`TextBoxElement`](../elements/input.md#textboxelement), [`ToggleSwitchElement`](../elements/input.md#toggleswitchelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `string?` |  |
| `header` | `string` |  |

## `HeaderContent`

```csharp
SettingsCardElement HeaderContent(this SettingsCardElement element, Element? value)
SettingsExpanderElement HeaderContent(this SettingsExpanderElement element, Element? value)
ExpanderElement HeaderContent(this ExpanderElement el, Element header)
```

Declared in `ElementExtensions`, `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `HeaderContent(SettingsCardElement, Element?)` | Sets the [`SettingsCardElement.HeaderContent`](../elements/settings.md#settingscardelement) element slot. |
| `HeaderContent(SettingsExpanderElement, Element?)` | Sets the [`SettingsExpanderElement.HeaderContent`](../elements/settings.md#settingsexpanderelement) element slot. |
| `HeaderContent(ExpanderElement, Element)` | Sets an Element header (overrides the string `Header` from the factory). The mounted child is assigned to WinUI's `Header` property, not its `HeaderTemplate` DataTemplate property. |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement), [`ExpanderElement`](../elements/layout.md#expanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Element?`](../elements/Element.md) |  |
| `header` | [`Element`](../elements/Element.md) |  |

## `IconSource`

```csharp
InfoBarElement IconSource(this InfoBarElement el, IconData icon)
TeachingTipElement IconSource(this TeachingTipElement el, IconData icon)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `IconSource(InfoBarElement, IconData)` | Custom icon source (overrides the severity-default icon). |
| `IconSource(TeachingTipElement, IconData)` | Custom icon source rendered in the tip's leading slot. |

**Applies to:** [`InfoBarElement`](../elements/status-and-info.md#infobarelement), [`TeachingTipElement`](../elements/dialogs-and-flyouts.md#teachingtipelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `icon` | [`IconData`](../controls/icons.md#icondata) |  |

## `IsCheckedChanged`

```csharp
CheckBoxElement IsCheckedChanged(this CheckBoxElement el, Action<bool>? handler)
RadioButtonElement IsCheckedChanged(this RadioButtonElement el, Action<bool>? handler)
ToggleButtonElement IsCheckedChanged(this ToggleButtonElement el, Action<bool>? handler)
ToggleSplitButtonElement IsCheckedChanged(this ToggleSplitButtonElement el, Action<bool>? handler)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `IsCheckedChanged(CheckBoxElement, Action<bool>?)` | Wires the two-state checked-changed handler. Passing `null` clears. |
| `IsCheckedChanged(RadioButtonElement, Action<bool>?)` | Wires the checked-changed handler. Passing `null` clears. |
| `IsCheckedChanged(ToggleButtonElement, Action<bool>?)` | Wires the toggle-state-changed handler. Passing `null` clears. |
| `IsCheckedChanged(ToggleSplitButtonElement, Action<bool>?)` | Wires the toggle-state-changed handler for the primary button. Passing `null` clears. |

**Applies to:** [`CheckBoxElement`](../elements/input.md#checkboxelement), [`RadioButtonElement`](../elements/input.md#radiobuttonelement), [`ToggleButtonElement`](../elements/buttons.md#togglebuttonelement), [`ToggleSplitButtonElement`](../elements/buttons.md#togglesplitbuttonelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<bool>?` |  |

## `IsExpandedChanged`

```csharp
SettingsExpanderElement IsExpandedChanged(this SettingsExpanderElement element, Action<bool>? handler)
ExpanderElement IsExpandedChanged(this ExpanderElement el, Action<bool>? handler)
```

Declared in `ElementExtensions`, `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `IsExpandedChanged(SettingsExpanderElement, Action<bool>?)` | Sets [`SettingsExpanderElement.OnIsExpandedChanged`](../elements/settings.md#settingsexpanderelement), invoked when the user changes it. |
| `IsExpandedChanged(ExpanderElement, Action<bool>?)` | Wires the expand-state-changed handler. Passing `null` clears. |

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement), [`ExpanderElement`](../elements/layout.md#expanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<bool>?` |  |

## `IsPaneOpen`

```csharp
NavigationViewElement IsPaneOpen(this NavigationViewElement el, bool isPaneOpen, Action<bool> onPaneOpenChanged)
SplitViewElement IsPaneOpen(this SplitViewElement el, bool isPaneOpen, Action<bool> onPaneOpenChanged)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `IsPaneOpen(NavigationViewElement, bool, Action<bool>)` | Controlled pane state: sets `IsPaneOpen` and wires the matching change handler in one call. The handler is required because the control opens and closes its own pane (light dismiss, adaptive display-mode changes on resize) — driving `IsPaneOpen` from state without feeding those changes back leaves the state stale, so the next toggle writes a value the control already holds and appears to do nothing (issue #916). Use the `IsPaneOpen` initializer directly only for a pane whose state the app never changes. |
| `IsPaneOpen(SplitViewElement, bool, Action<bool>)` | Controlled pane state: sets `IsPaneOpen` and wires the matching change handler in one call. The handler is required because the control closes its own pane (a light dismiss tap in `Overlay`/`CompactOverlay` mode) — driving `IsPaneOpen` from state without feeding those changes back leaves the state stale, so the next toggle writes a value the control already holds and appears to do nothing (issue #916). Use the `IsPaneOpen` initializer directly only for a pane whose state the app never changes. |

**Applies to:** [`NavigationViewElement`](../elements/navigation.md#navigationviewelement), [`SplitViewElement`](../elements/layout.md#splitviewelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `isPaneOpen` | `bool` |  |
| `onPaneOpenChanged` | `Action<bool>` |  |

## `ItemInvoked`

```csharp
NavigationViewElement ItemInvoked(this NavigationViewElement el, Action<string?>? handler)
TreeViewElement ItemInvoked(this TreeViewElement el, Action<TreeViewNodeData>? handler)
ItemsViewElement<T> ItemInvoked<T>(this ItemsViewElement<T> el, Action<T>? handler)
TemplatedTreeViewElement<T> ItemInvoked<T>(this TemplatedTreeViewElement<T> el, Action<T>? handler)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `ItemInvoked(NavigationViewElement, Action<string?>?)` | Wires the item-invoked handler, which also fires when the already-selected item is re-invoked. Receives the item's tag, or [`NavigationViewElement.SettingsTag`](../elements/navigation.md#navigationviewelement) for the settings item. Passing `null` clears. |
| `ItemInvoked(TreeViewElement, Action<TreeViewNodeData>?)` | Wires the item-invoked handler. Passing `null` clears. |
| `ItemInvoked<T>(ItemsViewElement<T>, Action<T>?)` | Wires the item-invoked handler. Passing `null` clears. |
| `ItemInvoked<T>(TemplatedTreeViewElement<T>, Action<T>?)` | Wires the item-invoked handler for the typed tree (receives the developer's `T`). Passing `null` clears. |

**Applies to:** [`NavigationViewElement`](../elements/navigation.md#navigationviewelement), [`TreeViewElement`](../elements/collections.md#treeviewelement), [`ItemsViewElement<T>`](../elements/collections.md#itemsviewelementt), [`TemplatedTreeViewElement<T>`](../elements/collections.md#templatedtreeviewelementt).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<string?>?` or `Action<TreeViewNodeData>?` or `Action<T>?` |  |

## `PaneOpenChanged`

```csharp
NavigationViewElement PaneOpenChanged(this NavigationViewElement el, Action<bool>? handler)
SplitViewElement PaneOpenChanged(this SplitViewElement el, Action<bool>? handler)
```

Declared in `ElementExtensions`.

| Overload | Description |
| --- | --- |
| `PaneOpenChanged(NavigationViewElement, Action<bool>?)` | Wires the pane-open-state-changed handler. Fires for pane changes the app never requested (light dismiss, adaptive display-mode changes) as well as the echo of a programmatic `IsPaneOpen` write — feed the value back into the state that drives `IsPaneOpen` to keep controlled pane state in sync. Passing `null` clears. |
| `PaneOpenChanged(SplitViewElement, Action<bool>?)` | Wires the pane-open-state-changed handler. Passing `null` clears. |

**Applies to:** [`NavigationViewElement`](../elements/navigation.md#navigationviewelement), [`SplitViewElement`](../elements/layout.md#splitviewelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<bool>?` |  |

## `SelectedIndexChanged`

Wires the selected-index-changed handler. Passing `null` clears.

```csharp
ComboBoxElement SelectedIndexChanged(this ComboBoxElement el, Action<int>? handler)
FlipViewElement SelectedIndexChanged(this FlipViewElement el, Action<int>? handler)
GridViewElement SelectedIndexChanged(this GridViewElement el, Action<int>? handler)
ListBoxElement SelectedIndexChanged(this ListBoxElement el, Action<int>? handler)
ListViewElement SelectedIndexChanged(this ListViewElement el, Action<int>? handler)
PivotElement SelectedIndexChanged(this PivotElement el, Action<int>? handler)
RadioButtonsElement SelectedIndexChanged(this RadioButtonsElement el, Action<int>? handler)
SelectorBarElement SelectedIndexChanged(this SelectorBarElement el, Action<int>? handler)
TabViewElement SelectedIndexChanged(this TabViewElement el, Action<int>? handler)
TemplatedFlipViewElement<T> SelectedIndexChanged<T>(this TemplatedFlipViewElement<T> el, Action<int>? handler)
TemplatedGridViewElement<T> SelectedIndexChanged<T>(this TemplatedGridViewElement<T> el, Action<int>? handler)
TemplatedListViewElement<T> SelectedIndexChanged<T>(this TemplatedListViewElement<T> el, Action<int>? handler)
```

Declared in `ElementExtensions`.

**Applies to:** [`ComboBoxElement`](../elements/input.md#comboboxelement), [`FlipViewElement`](../elements/collections.md#flipviewelement), [`GridViewElement`](../elements/collections.md#gridviewelement), [`ListBoxElement`](../elements/collections.md#listboxelement), [`ListViewElement`](../elements/collections.md#listviewelement), [`PivotElement`](../elements/navigation.md#pivotelement), [`RadioButtonsElement`](../elements/input.md#radiobuttonselement), [`SelectorBarElement`](../elements/navigation.md#selectorbarelement), [`TabViewElement`](../elements/navigation.md#tabviewelement), [`TemplatedFlipViewElement<T>`](../elements/collections.md#templatedflipviewelementt), [`TemplatedGridViewElement<T>`](../elements/collections.md#templatedgridviewelementt), [`TemplatedListViewElement<T>`](../elements/collections.md#templatedlistviewelementt).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<int>?` |  |

## `SelectionChanged`

```csharp
GridViewElement SelectionChanged(this GridViewElement el, Action<IReadOnlyList<int>>? handler)
ListBoxElement SelectionChanged(this ListBoxElement el, Action<IReadOnlyList<int>>? handler)
ListViewElement SelectionChanged(this ListViewElement el, Action<IReadOnlyList<int>>? handler)
TextBoxElement SelectionChanged(this TextBoxElement el, Action<string, int, int>? handler)
DataGridElement<T> SelectionChanged<T>(this DataGridElement<T> el, Action<IReadOnlySet<RowKey>>? handler)
ItemsViewElement<T> SelectionChanged<T>(this ItemsViewElement<T> el, Action<IReadOnlyList<T>>? handler)
TemplatedGridViewElement<T> SelectionChanged<T>(this TemplatedGridViewElement<T> el, Action<IReadOnlyList<T>>? handler)
TemplatedListViewElement<T> SelectionChanged<T>(this TemplatedListViewElement<T> el, Action<IReadOnlyList<T>>? handler)
```

Declared in `ElementExtensions`, `DataGridEventExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Controls;`).

| Overload | Description |
| --- | --- |
| `SelectionChanged(GridViewElement, Action<IReadOnlyList<int>>?)` | Wires the multi-select snapshot handler (see [`SelectionChanged`](#selectionchanged)). |
| `SelectionChanged(ListBoxElement, Action<IReadOnlyList<int>>?)` | Wires the multi-select snapshot handler. Passing `null` clears. |
| `SelectionChanged(ListViewElement, Action<IReadOnlyList<int>>?)` | Wires the multi-select snapshot handler. Receives the FULL list of selected indices on every change (not added/removed deltas). Snapshot semantics match `CalendarView.SelectedDatesChanged`. Passing `null` clears. |
| `SelectionChanged(TextBoxElement, Action<string, int, int>?)` | Wires the selection-changed handler. Receives (selectedText, selectionStart, selectionLength). Passing `null` clears. |
| `SelectionChanged<T>(DataGridElement<T>, Action<IReadOnlySet<RowKey>>?)` | Wires the multi-select snapshot handler for [`DataGridElement<T>`](../elements/data-grid.md#datagridelementt). Receives the full set of currently-selected `RowKey`s on every change (not added/removed deltas). Passing `null` clears. |
| `SelectionChanged<T>(ItemsViewElement<T>, Action<IReadOnlyList<T>>?)` | Wires the multi-select snapshot handler. Receives the full list of currently selected items (not indices). Passing `null` clears. |
| `SelectionChanged<T>(TemplatedGridViewElement<T>, Action<IReadOnlyList<T>>?)` | Wires the multi-select snapshot handler for the typed peer. Passing `null` clears. |
| `SelectionChanged<T>(TemplatedListViewElement<T>, Action<IReadOnlyList<T>>?)` | Wires the multi-select snapshot handler for the typed peer. Receives the full list of currently selected items. Passing `null` clears. |

**Applies to:** [`GridViewElement`](../elements/collections.md#gridviewelement), [`ListBoxElement`](../elements/collections.md#listboxelement), [`ListViewElement`](../elements/collections.md#listviewelement), [`TextBoxElement`](../elements/input.md#textboxelement), [`DataGridElement<T>`](../elements/data-grid.md#datagridelementt), [`ItemsViewElement<T>`](../elements/collections.md#itemsviewelementt), [`TemplatedGridViewElement<T>`](../elements/collections.md#templatedgridviewelementt), [`TemplatedListViewElement<T>`](../elements/collections.md#templatedlistviewelementt).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `handler` | `Action<IReadOnlyList<int>>?` or `Action<string, int, int>?` or `Action<IReadOnlySet<RowKey>>?` or `Action<IReadOnlyList<T>>?` |  |

## `TransformOrigin`

Sets the pivot for `.Scale()` and `.Rotation()` as a fraction of the element's laid-out size: `(0.5f, 0.5f)` is the centre, `(0, 0)` the leading top corner. The pivot follows resizes and size animations, and `x` is flow-relative, so `0` is the right edge in a right-to-left layout. A `.CenterPoint()` on the same element is added as a pixel offset. Without this modifier the pivot is the `.CenterPoint()` value, or the leading top corner.

**Grow from the centre on hover:** `Border(card).TransformOrigin(0.5f, 0.5f).InteractionStates(s => s.PointerOver(scale: 1.05f))`

```csharp
T TransformOrigin<T>(this T el, float x, float y) where T : Element
```

Declared in `ElementExtensions`.

**Applies to:** any element.

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `x` | `float` |  |
| `y` | `float` |  |

**Remarks**

Spec 066 §8. The pivot is an expression on the element's composition visual, so the modifier takes the visual (like the other transform modifiers). While `.LayoutAnimation()` animates the size, the pivot follows the animating size, not the final layout size.
