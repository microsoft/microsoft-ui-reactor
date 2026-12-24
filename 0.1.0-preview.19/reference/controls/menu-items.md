---
title: "Menu and command bar items"
description: "Records that describe menu, menu bar, command bar and keyboard accelerator items."
---

**Learn more:** [Controls](/microsoft-ui-reactor/0.1.0-preview.19/controls), [Commanding](/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding)

## `AppBarButtonData` [#appbarbuttondata]

```csharp
public record AppBarButtonData(string Label, Action? OnClick = null, string? Icon = null) : AppBarItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`AppBarItemBase`](#appbaritembase).

### Constructors [#constructors]

#### `AppBarButtonData` [#appbarbuttondata_1]

```csharp
public AppBarButtonData(string Label, Action? OnClick = null, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Label` | `string` |  |  |
| `OnClick` | `Action?` | `null` |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties]

#### `AccessKey` [#accesskey]

```csharp
public string? AccessKey  // get, init
```

#### `Description` [#description]

```csharp
public string? Description  // get, init
```

#### `Icon` [#icon]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement]

```csharp
public IconData? IconElement  // get, init
```

#### `IsEnabled` [#isenabled]

```csharp
public bool IsEnabled  // get, init
```

#### `KeyboardAccelerators` [#keyboardaccelerators]

```csharp
public KeyboardAcceleratorData[]? KeyboardAccelerators  // get, init
```

#### `Label` [#label]

```csharp
public string Label  // get, init
```

#### `OnClick` [#onclick]

```csharp
public Action? OnClick  // get, init
```

## `AppBarItemBase` [#appbaritembase]

```csharp
public abstract record AppBarItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_1]

#### `AppBarItemBase` [#appbaritembase_1]

```csharp
protected AppBarItemBase()
```

### Properties [#properties_1]

#### `CallSite` [#callsite]

Where this command was created in C#, stamped by the source map on the `AppBarButton(…)` / `AppBarToggleButton(…)` / `AppBarSeparator()` factory call (the same mechanism as [`Element.CallSite`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element#callsite)). The realized command publishes it for inspectors. Not part of equality, like [`Element.CallSite`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element#callsite).

```csharp
public SourceLocation? CallSite  // get, init
```

## `AppBarSeparatorData` [#appbarseparatordata]

```csharp
public record AppBarSeparatorData : AppBarItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`AppBarItemBase`](#appbaritembase).

### Constructors [#constructors_2]

#### `AppBarSeparatorData` [#appbarseparatordata_1]

```csharp
public AppBarSeparatorData()
```

## `AppBarToggleButtonData` [#appbartogglebuttondata]

```csharp
public record AppBarToggleButtonData(string Label, bool IsChecked = false, Action<bool>? OnIsCheckedChanged = null, string? Icon = null) : AppBarItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`AppBarItemBase`](#appbaritembase).

### Constructors [#constructors_3]

#### `AppBarToggleButtonData` [#appbartogglebuttondata_1]

```csharp
public AppBarToggleButtonData(string Label, bool IsChecked = false, Action<bool>? OnIsCheckedChanged = null, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Label` | `string` |  |  |
| `IsChecked` | `bool` | `false` |  |
| `OnIsCheckedChanged` | `Action<bool>?` | `null` |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties_2]

#### `Icon` [#icon_1]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement_1]

```csharp
public IconData? IconElement  // get, init
```

#### `IsChecked` [#ischecked]

```csharp
public bool IsChecked  // get, init
```

#### `Label` [#label_1]

```csharp
public string Label  // get, init
```

#### `OnIsCheckedChanged` [#onischeckedchanged]

```csharp
public Action<bool>? OnIsCheckedChanged  // get, init
```

## `KeyboardAcceleratorData` [#keyboardacceleratordata]

```csharp
public record KeyboardAcceleratorData(VirtualKey Key, VirtualKeyModifiers Modifiers = default)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_4]

#### `KeyboardAcceleratorData` [#keyboardacceleratordata_1]

```csharp
public KeyboardAcceleratorData(VirtualKey Key, VirtualKeyModifiers Modifiers = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Key` | `VirtualKey` |  |  |
| `Modifiers` | `VirtualKeyModifiers` | `default` |  |

### Properties [#properties_3]

#### `Key` [#key]

```csharp
public VirtualKey Key  // get, init
```

#### `Modifiers` [#modifiers]

```csharp
public VirtualKeyModifiers Modifiers  // get, init
```

## `MenuBarItemData` [#menubaritemdata]

```csharp
public record MenuBarItemData(string Title, MenuFlyoutItemBase[] Items)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_5]

#### `MenuBarItemData` [#menubaritemdata_1]

```csharp
public MenuBarItemData(string Title, MenuFlyoutItemBase[] Items)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Title` | `string` |  |
| `Items` | [`MenuFlyoutItemBase[]`](#menuflyoutitembase) |  |

### Properties [#properties_4]

#### `Items` [#items]

```csharp
public MenuFlyoutItemBase[] Items  // get, init
```

#### `Title` [#title]

```csharp
public string Title  // get, init
```

## `MenuFlyoutItemBase` [#menuflyoutitembase]

```csharp
public abstract record MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_6]

#### `MenuFlyoutItemBase` [#menuflyoutitembase_1]

```csharp
protected MenuFlyoutItemBase()
```

### Properties [#properties_5]

#### `CallSite` [#callsite_1]

Where this item was created in C#, stamped by the source map on the `MenuItem(…)` / `ToggleMenuItem(…)` / … factory call (the same mechanism as [`Element.CallSite`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element#callsite)). The realized menu item publishes it for inspectors. Not part of equality, like [`Element.CallSite`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element#callsite).

```csharp
public SourceLocation? CallSite  // get, init
```

## `MenuFlyoutItemData` [#menuflyoutitemdata]

```csharp
public record MenuFlyoutItemData(string Text, Action? OnClick = null, string? Icon = null) : MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`MenuFlyoutItemBase`](#menuflyoutitembase).

### Constructors [#constructors_7]

#### `MenuFlyoutItemData` [#menuflyoutitemdata_1]

```csharp
public MenuFlyoutItemData(string Text, Action? OnClick = null, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Text` | `string` |  |  |
| `OnClick` | `Action?` | `null` |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties_6]

#### `AccessKey` [#accesskey_1]

```csharp
public string? AccessKey  // get, init
```

#### `Description` [#description_1]

```csharp
public string? Description  // get, init
```

#### `Icon` [#icon_2]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement_2]

```csharp
public IconData? IconElement  // get, init
```

#### `IsEnabled` [#isenabled_1]

```csharp
public bool IsEnabled  // get, init
```

#### `KeyboardAccelerators` [#keyboardaccelerators_1]

```csharp
public KeyboardAcceleratorData[]? KeyboardAccelerators  // get, init
```

#### `OnClick` [#onclick_1]

```csharp
public Action? OnClick  // get, init
```

#### `Text` [#text]

```csharp
public string Text  // get, init
```

## `MenuFlyoutSeparatorData` [#menuflyoutseparatordata]

```csharp
public record MenuFlyoutSeparatorData : MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`MenuFlyoutItemBase`](#menuflyoutitembase).

### Constructors [#constructors_8]

#### `MenuFlyoutSeparatorData` [#menuflyoutseparatordata_1]

```csharp
public MenuFlyoutSeparatorData()
```

## `MenuFlyoutSubItemData` [#menuflyoutsubitemdata]

```csharp
public record MenuFlyoutSubItemData(string Text, MenuFlyoutItemBase[] Items, string? Icon = null) : MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`MenuFlyoutItemBase`](#menuflyoutitembase).

### Constructors [#constructors_9]

#### `MenuFlyoutSubItemData` [#menuflyoutsubitemdata_1]

```csharp
public MenuFlyoutSubItemData(string Text, MenuFlyoutItemBase[] Items, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Text` | `string` |  |  |
| `Items` | [`MenuFlyoutItemBase[]`](#menuflyoutitembase) |  |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties_7]

#### `Icon` [#icon_3]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement_3]

```csharp
public IconData? IconElement  // get, init
```

#### `Items` [#items_1]

```csharp
public MenuFlyoutItemBase[] Items  // get, init
```

#### `Text` [#text_1]

```csharp
public string Text  // get, init
```

## `RadioMenuFlyoutItemData` [#radiomenuflyoutitemdata]

```csharp
public record RadioMenuFlyoutItemData(string Text, string GroupName, bool IsChecked = false, Action? OnClick = null, string? Icon = null) : MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`MenuFlyoutItemBase`](#menuflyoutitembase).

### Constructors [#constructors_10]

#### `RadioMenuFlyoutItemData` [#radiomenuflyoutitemdata_1]

```csharp
public RadioMenuFlyoutItemData(string Text, string GroupName, bool IsChecked = false, Action? OnClick = null, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Text` | `string` |  |  |
| `GroupName` | `string` |  |  |
| `IsChecked` | `bool` | `false` |  |
| `OnClick` | `Action?` | `null` |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties_8]

#### `GroupName` [#groupname]

```csharp
public string GroupName  // get, init
```

#### `Icon` [#icon_4]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement_4]

```csharp
public IconData? IconElement  // get, init
```

#### `IsChecked` [#ischecked_1]

```csharp
public bool IsChecked  // get, init
```

#### `OnClick` [#onclick_2]

```csharp
public Action? OnClick  // get, init
```

#### `Text` [#text_2]

```csharp
public string Text  // get, init
```

## `ToggleMenuFlyoutItemData` [#togglemenuflyoutitemdata]

```csharp
public record ToggleMenuFlyoutItemData(string Text, bool IsChecked = false, Action<bool>? OnIsCheckedChanged = null, string? Icon = null) : MenuFlyoutItemBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`MenuFlyoutItemBase`](#menuflyoutitembase).

### Constructors [#constructors_11]

#### `ToggleMenuFlyoutItemData` [#togglemenuflyoutitemdata_1]

```csharp
public ToggleMenuFlyoutItemData(string Text, bool IsChecked = false, Action<bool>? OnIsCheckedChanged = null, string? Icon = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Text` | `string` |  |  |
| `IsChecked` | `bool` | `false` |  |
| `OnIsCheckedChanged` | `Action<bool>?` | `null` |  |
| `Icon` | `string?` | `null` |  |

### Properties [#properties_9]

#### `Icon` [#icon_5]

```csharp
public string? Icon  // get, init
```

#### `IconElement` [#iconelement_5]

```csharp
public IconData? IconElement  // get, init
```

#### `IsChecked` [#ischecked_2]

```csharp
public bool IsChecked  // get, init
```

#### `OnIsCheckedChanged` [#onischeckedchanged_1]

```csharp
public Action<bool>? OnIsCheckedChanged  // get, init
```

#### `Text` [#text_3]

```csharp
public string Text  // get, init
```
