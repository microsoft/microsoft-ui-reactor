---
title: "Elements: Status and info"
description: "Info bars, badges and progress indicators."
sidebar:
  label: "Status and info"
---

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Status and Info](/microsoft-ui-reactor/0.1.0-preview.19/controls/status-and-info)

## `InfoBadgeElement` [#infobadgeelement]

The element record that describes a WinUI [`InfoBadge`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.infobadge) control.

```csharp
public record InfoBadgeElement : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`InfoBadge`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info#infobadge)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Icon` | `string?` |  |
| `Value` | `int?` |  |

## `InfoBarElement` [#infobarelement]

The element record that describes a WinUI [`InfoBar`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.infobar) control.

```csharp
public record InfoBarElement(string? Title = null, string? Message = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`InfoBar`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info#infobar)

**Modifiers:** [`ActionButtonClick`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#actionbuttonclick), [`Closed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#closed), [`Content`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#content), [`Error`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#error), [`IconSource`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#iconsource), [`Informational`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#informational), [`IsClosable`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#isclosable), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`Severity`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#severity), [`Success`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#success), [`Warning`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#warning)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ActionButtonContent` | `string?` |  |  |
| `Content` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  | Custom rich content rendered below the message (e.g. links, buttons, an embedded form). |
| `IconSource` | [`IconData?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/icons#icondata) |  | Custom icon source. When set, overrides the severity-based icon. |
| `IsClosable` | `bool` |  | Whether the bar shows its built-in close button. Defaults to `true`. |
| `IsOpen` | `bool` |  | Whether the bar is shown. Defaults to `true`, so `InfoBar("Title", "Message")` is visible without ceremony.  **Edge-triggered.** This declares a *transition*, not a mirror: Reactor writes the control only when the declared value *changes*. The user can dismiss the bar with its built-in close button, which sets `IsOpen` to `false` on the control without touching the declared value — re-rendering the same declared `true` will **not** bring it back, and is not meant to. Wire [`InfoBarElement.OnClosed`](#infobarelement) (or `.Closed(...)`) into the state that drives this property; a later `false → true` transition then re-opens the bar. |
| `Message` | `string?` | `null` |  |
| `OnActionButtonClick` | `Action?` |  |  |
| `OnClosed` | `Action?` |  |  |
| `Severity` | `InfoBarSeverity` |  |  |
| `Title` | `string?` | `null` |  |

## `ProgressElement` [#progresselement]

The element record that describes a WinUI [`ProgressBar`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.progressbar) control.

```csharp
public record ProgressElement(double? Value = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Progress`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info#progress), [`ProgressIndeterminate`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info#progressindeterminate)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `IsIndeterminate` | `bool` |  |  |
| `Maximum` | `double` |  |  |
| `Minimum` | `double` |  |  |
| `ShowError` | `bool` |  |  |
| `ShowPaused` | `bool` |  |  |
| `Value` | `double?` | `null` |  |

## `ProgressRingElement` [#progressringelement]

The element record that describes a WinUI [`ProgressRing`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.progressring) control.

```csharp
public record ProgressRingElement(double? Value = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ProgressRing`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/status-and-info#progressring)

**Modifiers:** [`IsActive`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/status-and-info#isactive), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `IsActive` | `bool` |  |  |
| `IsIndeterminate` | `bool` |  |  |
| `Maximum` | `double` |  |  |
| `Minimum` | `double` |  |  |
| `Value` | `double?` | `null` |  |
