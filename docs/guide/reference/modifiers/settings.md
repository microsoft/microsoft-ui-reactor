# Control modifiers: Settings cards

Modifiers that only the controls in the Settings cards area have.

Modifiers are extension methods that return a changed copy of the element, so you can chain them.

**Learn more:** [Settings Cards](../../settings-cards.md)

## `ActionIcon`

Sets the [`SettingsCardElement.ActionIcon`](../elements/settings.md#settingscardelement) icon slot.

```csharp
SettingsCardElement ActionIcon(this SettingsCardElement element, IconData? value)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`IconData?`](../controls/icons.md#icondata) |  |

## `ActionIconToolTip`

Sets [`SettingsCardElement.ActionIconToolTip`](../elements/settings.md#settingscardelement).

```csharp
SettingsCardElement ActionIconToolTip(this SettingsCardElement element, string? value)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `string?` |  |

## `ActionIconVisible`

Shows or hides a clickable card's action icon. It is visible by default.

```csharp
SettingsCardElement ActionIconVisible(this SettingsCardElement el, bool visible)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `visible` | `bool` |  |

## `ClickMode`

Sets [`SettingsCardElement.ClickMode`](../elements/settings.md#settingscardelement).

```csharp
SettingsCardElement ClickMode(this SettingsCardElement element, ClickMode value)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `ClickMode` |  |

## `ContentAlignment`

Sets where the card's content sits (issue #1505): on the right (the default), on the left with the header hidden, or below the header.

```csharp
SettingsCardElement ContentAlignment(this SettingsCardElement el, SettingsCardContentAlignment alignment)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `alignment` | `SettingsCardContentAlignment` |  |

## `DescriptionContent`

```csharp
SettingsCardElement DescriptionContent(this SettingsCardElement element, Element? value)
SettingsExpanderElement DescriptionContent(this SettingsExpanderElement element, Element? value)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `DescriptionContent(SettingsCardElement, Element?)` | Sets the [`SettingsCardElement.DescriptionContent`](../elements/settings.md#settingscardelement) element slot. |
| `DescriptionContent(SettingsExpanderElement, Element?)` | Sets the [`SettingsExpanderElement.DescriptionContent`](../elements/settings.md#settingsexpanderelement) element slot. |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Element?`](../elements/Element.md) |  |

## `HeaderIcon`

```csharp
SettingsCardElement HeaderIcon(this SettingsCardElement element, IconData? value)
SettingsExpanderElement HeaderIcon(this SettingsExpanderElement element, IconData? value)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`), `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

| Overload | Description |
| --- | --- |
| `HeaderIcon(SettingsCardElement, IconData?)` | Sets the [`SettingsCardElement.HeaderIcon`](../elements/settings.md#settingscardelement) icon slot. |
| `HeaderIcon(SettingsExpanderElement, IconData?)` | Sets the [`SettingsExpanderElement.HeaderIcon`](../elements/settings.md#settingsexpanderelement) icon slot. |

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement), [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`IconData?`](../controls/icons.md#icondata) |  |

## `IsActionIconVisible`

Sets [`SettingsCardElement.IsActionIconVisible`](../elements/settings.md#settingscardelement).

```csharp
SettingsCardElement IsActionIconVisible(this SettingsCardElement element, bool value = true)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `value` | `bool` | `true` |  |

## `IsClickEnabled`

Sets [`SettingsCardElement.IsClickEnabled`](../elements/settings.md#settingscardelement).

```csharp
SettingsCardElement IsClickEnabled(this SettingsCardElement element, bool value = true)
```

Declared in `SettingsCardElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsCardElement`](../elements/settings.md#settingscardelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `value` | `bool` | `true` |  |

## `IsExpanded`

Sets the controlled [`SettingsExpanderElement.IsExpanded`](../elements/settings.md#settingsexpanderelement).

```csharp
SettingsExpanderElement IsExpanded(this SettingsExpanderElement element, bool value = true)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `value` | `bool` | `true` |  |

## `ItemContainerStyleSelector`

Sets [`SettingsExpanderElement.ItemContainerStyleSelector`](../elements/settings.md#settingsexpanderelement).

```csharp
SettingsExpanderElement ItemContainerStyleSelector(this SettingsExpanderElement element, StyleSelector? value)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `StyleSelector?` |  |

## `ItemTemplate`

Sets [`SettingsExpanderElement.ItemTemplate`](../elements/settings.md#settingsexpanderelement).

```csharp
SettingsExpanderElement ItemTemplate(this SettingsExpanderElement element, object? value)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `object?` |  |

## `ItemsFooter`

Sets the [`SettingsExpanderElement.ItemsFooter`](../elements/settings.md#settingsexpanderelement) element slot.

```csharp
SettingsExpanderElement ItemsFooter(this SettingsExpanderElement element, Element? value)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Element?`](../elements/Element.md) |  |

## `ItemsHeader`

Sets the [`SettingsExpanderElement.ItemsHeader`](../elements/settings.md#settingsexpanderelement) element slot.

```csharp
SettingsExpanderElement ItemsHeader(this SettingsExpanderElement element, Element? value)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | [`Element?`](../elements/Element.md) |  |

## `ItemsSource`

Sets [`SettingsExpanderElement.ItemsSource`](../elements/settings.md#settingsexpanderelement).

```csharp
SettingsExpanderElement ItemsSource(this SettingsExpanderElement element, object? value)
```

Declared in `SettingsExpanderElementExtensions` (package `Microsoft.UI.Reactor.Advanced`, `using Microsoft.UI.Reactor.Advanced;`).

**Applies to:** [`SettingsExpanderElement`](../elements/settings.md#settingsexpanderelement).

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `object?` |  |
