# Elements: Settings cards

The Windows Community Toolkit's SettingsCard and SettingsExpander, from the Microsoft.UI.Reactor.Advanced package.

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Settings Cards](../../settings-cards.md)

## `SettingsCardElement`

A Windows 11 settings row (spec 065): an optional icon, a header, an optional description and a control. It renders the Windows Community Toolkit's `SettingsCard`, so it has the Toolkit's look, states, narrow layout, keyboard and UI Automation behavior. Create it with [`SettingsCard`](../factories/settings.md#settingscard).

```csharp
public sealed record SettingsCardElement(string? Header, string? Description = null, IconData? Icon = null, Element? Content = null, Action? OnClick = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Advanced`. Package: `Microsoft.UI.Reactor.Advanced`. Inherits from [`Element`](Element.md).

**Created by:** [`SettingsCard`](../factories/settings.md#settingscard)

**Modifiers:** [`ActionIcon`](../modifiers/settings.md#actionicon), [`ActionIconToolTip`](../modifiers/settings.md#actionicontooltip), [`ActionIconVisible`](../modifiers/settings.md#actioniconvisible), [`Click`](../modifiers/shared-controls.md#click), [`ContentAlignment`](../modifiers/settings.md#contentalignment), [`Set`](../modifiers/native-properties.md#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ActionIcon` | [`IconData?`](../controls/icons.md#icondata) |  | The icon a clickable card shows on its right. `null` keeps the default chevron. |
| `ActionIconToolTip` | `string?` |  | The tooltip of the action icon. |
| `Command` | [`Command?`](../input/Command.md) |  | The command that drives a card made with [`SettingsCard`](../factories/settings.md#settingscard). Its label, description and icon fill the header, description and icon; a click runs its action (an [`SettingsCardElement.OnClick`](#settingscardelement) callback takes precedence); and its [`Command.IsEnabled`](../input/Command.md#isenabled) sets the card's enabled state. A command without an action does not make the card clickable. |
| `Content` | [`Element?`](Element.md) | `null` | The control on the right of the card, or below the header in a narrow card and with `SettingsCardContentAlignment.Vertical`. Content without its own UI Automation name gets the header text as its name, as in the Toolkit: that includes a check box, radio button or hyperlink button that shows its own text, so give those `.AutomationName(...)` when the header is not the right name. |
| `ContentAlignment` | `SettingsCardContentAlignment` |  | Where the content sits. See `SettingsCardContentAlignment`. |
| `Description` | `string?` | `null` | The description below the header. [`SettingsCardElement.DescriptionContent`](#settingscardelement), when set, is shown instead. |
| `DescriptionContent` | [`Element?`](Element.md) |  | Rich description content, such as text with a link. Shown instead of [`SettingsCardElement.Description`](#settingscardelement). |
| `Header` | `string?` |  | The header text. [`SettingsCardElement.HeaderContent`](#settingscardelement), when set, is shown instead. |
| `HeaderContent` | [`Element?`](Element.md) |  | Rich header content, such as text with a link. Shown instead of [`SettingsCardElement.Header`](#settingscardelement). |
| `Icon` | [`IconData?`](../controls/icons.md#icondata) | `null` | The icon on the left of the header. |
| `IsActionIconVisible` | `bool` |  | Whether a clickable card shows its action icon. Defaults to `true`. |
| `OnClick` | `Action?` | `null` | Makes the card clickable. A clickable card is a button: it shows a chevron and hover and pressed states, takes keyboard focus, and runs this callback on a click, on Enter or Space, and on a UI Automation Invoke. |

## `SettingsExpanderElement`

A settings card that expands to show more settings (spec 065). It renders the Windows Community Toolkit's `SettingsExpander`. Create it with [`SettingsExpander`](../factories/settings.md#settingsexpander).

```csharp
public sealed record SettingsExpanderElement(string? Header, string? Description = null, IconData? Icon = null, Element? Content = null, Optional<bool> IsExpanded = default, Action<bool>? OnIsExpandedChanged = null, Element[]? Items = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Advanced`. Package: `Microsoft.UI.Reactor.Advanced`. Inherits from [`Element`](Element.md).

**Created by:** [`SettingsExpander`](../factories/settings.md#settingsexpander)

**Modifiers:** [`IsExpandedChanged`](../modifiers/shared-controls.md#isexpandedchanged), [`ItemsFooter`](../modifiers/settings.md#itemsfooter), [`ItemsHeader`](../modifiers/settings.md#itemsheader), [`Set`](../modifiers/native-properties.md#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `Content` | [`Element?`](Element.md) | `null` | The control in the header row, next to the expand button, for example a combo box. It is always visible; the expanding body is `Items`. |
| `Description` | `string?` | `null` | The description below the header. [`SettingsExpanderElement.DescriptionContent`](#settingsexpanderelement), when set, is shown instead. |
| `DescriptionContent` | [`Element?`](Element.md) |  | Rich description content, such as text with a link. Shown instead of [`SettingsExpanderElement.Description`](#settingsexpanderelement). |
| `Header` | `string?` |  | The header text. [`SettingsExpanderElement.HeaderContent`](#settingsexpanderelement), when set, is shown instead. |
| `HeaderContent` | [`Element?`](Element.md) |  | Rich header content, such as text with a link. Shown instead of [`SettingsExpanderElement.Header`](#settingsexpanderelement). |
| `Icon` | [`IconData?`](../controls/icons.md#icondata) | `null` | The icon on the left of the header. |
| `IsExpanded` | [`Optional<bool>`](../components/Optional.md) | `default` | The expanded state. Leave it unset to let the expander keep its own state; set it (with `OnIsExpandedChanged`) to control it from your state. |
| `Items` | [`Element[]?`](Element.md) | `null` | The body that shows when the expander is expanded, one row per item. Items that are settings cards take the expander-item look, as in the Toolkit. Use `.WithKey(...)` for items that move. |
| `ItemsFooter` | [`Element?`](Element.md) |  | Content below the items, inside the expanding body. |
| `ItemsHeader` | [`Element?`](Element.md) |  | Content above the items, inside the expanding body. |
| `OnIsExpandedChanged` | `Action<bool>?` | `null` | Called when the user expands (`true`) or collapses (`false`) the expander. |
