# Control modifiers: Settings cards

Modifiers that only the controls in the Settings cards area have.

Modifiers are extension methods that return a changed copy of the element, so you can chain them.

**Learn more:** [Settings Cards](../../settings-cards.md)

## `ActionIcon`

Sets the icon a clickable card shows on its right. `null` restores the default chevron.

```csharp
SettingsCardElement ActionIcon(this SettingsCardElement el, IconData? icon)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `icon` | [`IconData?`](../controls/icons.md#icondata) |  |

## `ActionIconToolTip`

Sets the tooltip of a clickable card's action icon.

```csharp
SettingsCardElement ActionIconToolTip(this SettingsCardElement el, string? toolTip)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `toolTip` | `string?` |  |

## `ActionIconVisible`

Shows or hides a clickable card's action icon. It is visible by default.

```csharp
SettingsCardElement ActionIconVisible(this SettingsCardElement el, bool visible)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `visible` | `bool` |  |

## `ContentAlignment`

Sets where the card's content sits (issue #1505): on the right (the default), on the left with the header hidden, or below the header.

```csharp
SettingsCardElement ContentAlignment(this SettingsCardElement el, SettingsCardContentAlignment alignment)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `alignment` | `SettingsCardContentAlignment` |  |

## `ItemsFooter`

Sets content shown below the items, inside the expanding body.

```csharp
SettingsExpanderElement ItemsFooter(this SettingsExpanderElement el, Element? footer)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `footer` | [`Element?`](../elements/Element.md) |  |

## `ItemsHeader`

Sets content shown above the items, inside the expanding body.

```csharp
SettingsExpanderElement ItemsHeader(this SettingsExpanderElement el, Element? header)
```

Declared in `SettingsElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `header` | [`Element?`](../elements/Element.md) |  |
