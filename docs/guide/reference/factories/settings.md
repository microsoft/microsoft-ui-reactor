# Factories: Settings cards

The Windows Community Toolkit's SettingsCard and SettingsExpander, from the Microsoft.UI.Reactor.Advanced package.

Each factory method returns an element record. These are on `Microsoft.UI.Reactor.Advanced.Factories` in the `Microsoft.UI.Reactor.Advanced` package, so add `using static Microsoft.UI.Reactor.Advanced.Factories;`.

**Learn more:** [Settings Cards](../../settings-cards.md)

## `SettingsCard`

```csharp
SettingsCardElement SettingsCard(Command command)
SettingsCardElement SettingsCard(Element header, Element? description = null, IconData? icon = null, Element? content = null, Action? onClick = null)
SettingsCardElement SettingsCard(string header, string? description = null, IconData? icon = null, Element? content = null, Action? onClick = null)
```

Declared in `Factories` (package `Microsoft.UI.Reactor.Advanced`). Call it through `using static Microsoft.UI.Reactor.Advanced.Factories;`.

| Overload | Description |
| --- | --- |
| `SettingsCard(Command)` | Creates a clickable settings card driven by a [`Command`](../input/Command.md): the command's label, description and icon fill the header, description and icon, a click runs the command (a later `.Click(...)` takes precedence), the card is disabled while the command cannot run, and its accelerator and access key are applied, as with `Button(Command)`. An `.IsEnabled(...)` set on the card wins over the command, as on a button, so put extra conditions in the command's `CanExecute`. |
| `SettingsCard(Element, Element?, IconData?, Element?, Action?)` | Creates a settings card whose header and description are elements, for rich content such as text with a link. A plain text element renders exactly like the string overload. An element header does not name the card or its content for UI Automation: give a clickable card, and the content, `.AutomationName(...)`. See [`SettingsCard`](#settingscard). |
| `SettingsCard(string, string?, IconData?, Element?, Action?)` | Creates a settings card (issue #1505): a Windows 11 settings row with a header, an optional description and icon, and a control on the right. It renders the Windows Community Toolkit's `SettingsCard`, with its look in light, dark and high contrast, its narrow layout, and its keyboard and UI Automation behavior. |

**Returns:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `command` | [`Command`](../input/Command.md) |  |  |
| `header` | [`Element`](../elements/Element.md) or `string` |  | The header text. |
| `description` | [`Element?`](../elements/Element.md) or `string?` | `null` | The description below the header. |
| `icon` | [`IconData?`](../controls/icons.md#icondata) | `null` | The icon on the left, for example `FontIcon("\uE7E7")`. |
| `content` | [`Element?`](../elements/Element.md) | `null` | The control on the right, for example a `ToggleSwitch`. When the card is narrower than 476 pixels it moves below the header. Content without its own UI Automation name gets the header as its name, as in the Toolkit: that includes a check box, radio button that shows its own text, so give those `.AutomationName(...)` when the header is not the right name. |
| `onClick` | `Action?` | `null` | Makes the card clickable. A clickable card is a button: it shows a chevron and hover and pressed states, can be focused with Tab, and runs `onClick` on a click, on Enter or Space, and on a UI Automation Invoke. Narrator reads it as a button named after the header. |

**Example**

```csharp
SettingsCard("Notifications", description: "Alerts from apps and the system",
    icon: FontIcon("\uE7E7"), content: ToggleSwitch(notify, setNotify));
```

## `SettingsExpander`

```csharp
SettingsExpanderElement SettingsExpander(Element header, Element? description = null, IconData? icon = null, Element? content = null, Optional<bool> isExpanded = default, Action<bool>? onIsExpandedChanged = null, Element[]? items = null)
SettingsExpanderElement SettingsExpander(string header, string? description = null, IconData? icon = null, Element? content = null, Optional<bool> isExpanded = default, Action<bool>? onIsExpandedChanged = null, Element[]? items = null)
```

Declared in `Factories` (package `Microsoft.UI.Reactor.Advanced`). Call it through `using static Microsoft.UI.Reactor.Advanced.Factories;`.

| Overload | Description |
| --- | --- |
| `SettingsExpander(Element, Element?, IconData?, Element?, Optional<bool>, Action<bool>?, Element[]?)` | Creates a settings expander whose header and description are elements, for rich content such as text with a link. A plain text element renders exactly like the string overload. An element header does not name the expander or its header-row content for UI Automation: give them `.AutomationName(...)`. See [`SettingsExpander`](#settingsexpander). |
| `SettingsExpander(string, string?, IconData?, Element?, Optional<bool>, Action<bool>?, Element[]?)` | Creates a settings expander (issue #1505): a settings card that expands to show more settings. It renders the Windows Community Toolkit's `SettingsExpander`. |

**Returns:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `header` | [`Element`](../elements/Element.md) or `string` |  | The header text. |
| `description` | [`Element?`](../elements/Element.md) or `string?` | `null` | The description below the header. |
| `icon` | [`IconData?`](../controls/icons.md#icondata) | `null` | The icon on the left. |
| `content` | [`Element?`](../elements/Element.md) | `null` | The control in the header row, next to the expand button. It is always visible; it is **not** the expanding body, which is `items`. |
| `isExpanded` | [`Optional<bool>`](../components/Optional.md) | `default` | The expanded state. Omit it to let the expander keep its own state; pass a value (with `onIsExpandedChanged`) to control it from your state. |
| `onIsExpandedChanged` | `Action<bool>?` | `null` | Called when the user expands or collapses the expander. |
| `items` | [`Element[]?`](../elements/Element.md) | `null` | The body shown when expanded, one row per item. Settings cards take the expander-item look (a divider line and indented padding). Use `.WithKey(...)` on items that move. Add content above or below them with `.ItemsHeader(...)` and `.ItemsFooter(...)`. |

**Example**

```csharp
SettingsExpander("Display", description: "Brightness, night light and scale",
    icon: FontIcon("\uE7F4"),
    content: ComboBox(["100%", "125%", "150%"], scale, setScale),
    isExpanded: open, onIsExpandedChanged: setOpen,
    items: [
        SettingsCard("Brightness", content: Slider(brightness, 0, 100, setBrightness)),
        SettingsCard("Night light", content: ToggleSwitch(nightLight, setNightLight)),
    ]);
```
