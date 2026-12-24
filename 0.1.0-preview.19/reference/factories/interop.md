---
title: "Factories: Interop"
description: "Hosted XAML content, web views and maps."
sidebar:
  label: "Interop"
---

Each factory method returns an element record. Most are on `Factories`, so `using static Microsoft.UI.Reactor.Factories;` covers them. A factory declared on another class names the `using static` it needs.

**Learn more:** [Coming from XAML](/microsoft-ui-reactor/0.1.0-preview.19/get-started/xaml-developers)

## `MapControl` [#mapcontrol]

```csharp
MapControlElement MapControl(string? mapServiceToken = null, double zoomLevel = 1)
```

**Returns:** [`MapControlElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop#mapcontrolelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `mapServiceToken` | `string?` | `null` |  |
| `zoomLevel` | `double` | `1` |  |

## `WebView2` [#webview2]

```csharp
WebView2Element WebView2(Uri? source = null)
```

**Returns:** [`WebView2Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop#webview2element).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `source` | `Uri?` | `null` |  |

## `XamlHost` [#xamlhost]

Embeds an arbitrary [`FrameworkElement`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.frameworkelement) (a UserControl, a custom control) created by `factory` on mount; `updater` runs after creation and on every update. Equivalent to `new XamlHostElement(factory, updater) { TypeKey = typeKey }`, but records the call site for the source map like every other factory.

```csharp
XamlHostElement XamlHost(Func<FrameworkElement> factory, Action<FrameworkElement>? updater = null, string? typeKey = null)
```

**Returns:** [`XamlHostElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop#xamlhostelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `factory` | `Func<FrameworkElement>` |  | Creates the hosted control on mount. |
| `updater` | `Action<FrameworkElement>?` | `null` | Patches the hosted control after creation and on every update. |
| `typeKey` | `string?` | `null` | Discriminator for in-place updates: two hosts update in place only when their keys match, so unrelated hosted controls are not reconciled against each other. |

## `XamlPage` [#xamlpage]

Embeds an existing XAML [`Page`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.page) in a [`Frame`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/navigation#frame), navigated to `pageType` with `parameter`. Re-navigates in place when either changes. Equivalent to `new XamlPageElement(pageType, parameter)`, but records the call site for the source map like every other factory.

```csharp
XamlPageElement XamlPage(Type pageType, object? parameter = null)
```

**Returns:** [`XamlPageElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/interop#xamlpageelement).

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `pageType` | `Type` |  |  |
| `parameter` | `object?` | `null` |  |
