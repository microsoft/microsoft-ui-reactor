---
title: "ThemeResource"
description: "Lookup helpers for WinUI theme resources. These resolve against Application.Current.Resources, which includes all merged dictionaries (XamlControlsResources, custom themes, etc.)."
---

Usage: var brush = ThemeResource.Brush("TextFillColorSecondaryBrush"); var radius = ThemeResource.CornerRadius("OverlayCornerRadius");

```csharp
public static class ThemeResource
```

Namespace: `Microsoft.UI.Reactor`.

**Learn more:** [Theming Tokens](/microsoft-ui-reactor/0.1.0-preview.19/guides/theming-tokens)

## Methods [#methods]

### `Brush` [#brush]

```csharp
public static Brush Brush(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

### `CornerRadius` [#cornerradius]

```csharp
public static CornerRadius CornerRadius(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

### `Double` [#double]

```csharp
public static double Double(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

### `Get` [#get]

Try to look up a resource, returning default if not found.

```csharp
public static T Get<T>(string key, T defaultValue = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `key` | `string` |  |  |
| `defaultValue` | `T` | `default` |  |

### `Thickness` [#thickness]

```csharp
public static Thickness Thickness(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
