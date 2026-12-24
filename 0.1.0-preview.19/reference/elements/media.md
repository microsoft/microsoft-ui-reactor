---
title: "Elements: Media and icons"
description: "Images, icons, animated visuals, media playback and person pictures."
sidebar:
  label: "Media and icons"
---

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Text and Media](/microsoft-ui-reactor/0.1.0-preview.19/controls/text-and-media)

## `AnimatedIconElement` [#animatediconelement]

The element record that describes a WinUI [`AnimatedIcon`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.animatedicon) control.

```csharp
public record AnimatedIconElement : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`AnimatedIcon`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#animatedicon)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `FallbackIconSource` | `IconSource?` |  |
| `Source` | `object?` |  |

## `AnimatedVisualPlayerElement` [#animatedvisualplayerelement]

The element record that describes a WinUI [`AnimatedVisualPlayer`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.animatedvisualplayer) control.

```csharp
public record AnimatedVisualPlayerElement : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`AnimatedVisualPlayer`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#animatedvisualplayer)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `AutoPlay` | `bool` |  |

## `IconElement` [#iconelement]

Standalone icon element that can be placed in the element tree. Wraps an [`IconData`](/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/icons#icondata) and mounts to the corresponding native [`IconElement`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.iconelement) subtype.

```csharp
public record IconElement(IconData Data) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Icon`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#icon)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Data` | [`IconData`](/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/icons#icondata) |  |

## `ImageElement` [#imageelement]

The element record that describes a WinUI [`Image`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.image) control.

```csharp
public record ImageElement(string Source) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Image`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#image)

**Modifiers:** [`ImageFailed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#imagefailed), [`ImageOpened`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#imageopened), [`NineGrid`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#ninegrid), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Height` | `double?` |  |
| `NineGrid` | `Thickness?` | Nine-grid (slice) values for resolution-independent corner stretching. |
| `OnImageFailed` | `Action<string>?` | Raised when the image fails to load. Receives the failure message. |
| `OnImageOpened` | `Action?` | Raised after the image source loads successfully (marshalled to UI thread). |
| `Source` | `string` |  |
| `Stretch` | `string?` |  |
| `Width` | `double?` |  |

## `MediaPlayerElementElement` [#mediaplayerelementelement]

The element record that describes a WinUI [`MediaPlayerElement`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.mediaplayerelement) control.

```csharp
public record MediaPlayerElementElement(string? Source = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`MediaPlayerElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#mediaplayerelement)

**Modifiers:** [`MediaEnded`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#mediaended), [`MediaFailed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#mediafailed), [`MediaOpened`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#mediaopened), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `AreTransportControlsEnabled` | `bool` |  |  |
| `AutoPlay` | `bool` |  |  |
| `OnMediaEnded` | `Action?` |  | Raised when playback reaches the end of the source. Marshalled to the UI thread. |
| `OnMediaFailed` | `Action<string>?` |  | Raised when the underlying `MediaPlayer` fails to open or play. Receives the failure error message as a string. Marshalled to the UI thread. |
| `OnMediaOpened` | `Action?` |  | Raised when the underlying `MediaPlayer` finishes opening the source. Marshalled to the element's UI thread; may fire after the element has unmounted (the handler is safe to ignore in that case). |
| `Source` | `string?` | `null` |  |

## `PersonPictureElement` [#personpictureelement]

The element record that describes a WinUI [`PersonPicture`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.personpicture) control.

```csharp
public record PersonPictureElement : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`PersonPicture`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/media#personpicture)

**Modifiers:** [`DisplayName`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#displayname), [`Initials`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#initials), [`ProfilePicture`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/media#profilepicture), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `BadgeNumber` | `int` |  |
| `DisplayName` | `string?` |  |
| `Initials` | `string?` |  |
| `IsGroup` | `bool` |  |
| `ProfilePicture` | `string?` |  |
