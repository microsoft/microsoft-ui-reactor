---
title: "Elements: Dialogs and flyouts"
description: "Content dialogs, flyouts, popups and teaching tips."
sidebar:
  label: "Dialogs and flyouts"
---

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Dialogs and Flyouts](/microsoft-ui-reactor/0.1.0-preview.19/controls/dialogs-and-flyouts)

## `ContentDialogElement` [#contentdialogelement]

Declarative content dialog. Set IsOpen to true to show, false to close; content is reconciled live while the dialog is open. OnClosed reports how the dialog was dismissed — the button the user chose, or [`ContentDialogResult.None`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.contentdialogresult.none) for a declared IsOpen = false. It does not fire when the dialog is torn down because its owner unmounted or its host/reconciler was disposed. Disposal also cancels deferred opens without OnOpened. State reset needed during teardown belongs in effect cleanup, not OnClosed. Constructed directly, PrimaryButtonText defaults to the English "OK"; the `ContentDialog(...)` factory defaults it to "OK" translated through [`ReactorStrings`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStrings).

```csharp
public record ContentDialogElement(string Title, Element Content, string PrimaryButtonText = "OK") : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ContentDialog`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts#contentdialog)

**Modifiers:** [`Closed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#closed), [`IsPrimaryButtonEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#isprimarybuttonenabled), [`IsSecondaryButtonEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#issecondarybuttonenabled), [`Opened`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#opened), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `CloseButtonText` | `string?` |  |  |
| `Content` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |  |
| `DefaultButton` | `ContentDialogButton` |  |  |
| `IsOpen` | `bool` |  |  |
| `IsPrimaryButtonEnabled` | `bool` |  | Enables/disables the primary button while the dialog is open. Defaults to `true`. |
| `IsSecondaryButtonEnabled` | `bool` |  | Enables/disables the secondary button while the dialog is open. Defaults to `true`. |
| `OnClosed` | `Action<ContentDialogResult>?` |  |  |
| `OnOpened` | `Action?` |  | Raised after the dialog finishes opening. |
| `PrimaryButtonText` | `string` | `"OK"` |  |
| `SecondaryButtonText` | `string?` |  |  |
| `Title` | `string` |  |  |

## `ContentFlyoutElement` [#contentflyoutelement]

Describes a content flyout (used as a slot value on buttons or as a modifier attachment). NOT independently mountable — the reconciler recognizes it in flyout slots.

```csharp
public record ContentFlyoutElement(Element Content) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ContentFlyout`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts#contentflyout)

| Property | Type | Description |
| --- | --- | --- |
| `Content` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `Placement` | `FlyoutPlacementMode` | Preferred position of the flyout relative to its target. Defaults to [`FlyoutPlacementMode.Auto`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.auto), which means "no opinion — let WinUI decide": Reactor clears `FlyoutBase.Placement` so it falls back to the control's own default ([`FlyoutPlacementMode.Top`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.top)) instead of writing `Auto`, because WinUI's show-time validator rejects `Auto` and terminates the process. Changing an already-mounted flyout from an explicit placement back to [`FlyoutPlacementMode.Auto`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.auto) therefore returns it to that default, rather than leaving a stale local value that would outrank a `Style` setter. |

## `FlyoutElement` [#flyoutelement]

A flyout attached to another element. Wrap the target element.

```csharp
public record FlyoutElement(Element Target, Element FlyoutContent) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Flyout`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts#flyout)

**Modifiers:** [`AreOpenCloseAnimationsEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#areopencloseanimationsenabled), [`Closed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#closed), [`Opened`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#opened), [`OverlayInputPassThroughElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#overlayinputpassthroughelement), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`ShowMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#showmode)

| Property | Type | Description |
| --- | --- | --- |
| `AreOpenCloseAnimationsEnabled` | `bool` | Whether the flyout animates on open/close. Defaults to `true`. |
| `FlyoutContent` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `IsOpen` | `bool` | Opens the flyout declaratively. A one-shot trigger: the flyout is shown on mount when already `true`, and on the `false` → `true` edge of an update, against any target (a Button/SplitButton target holds the flyout in its own `Flyout` slot, any other target as `FlyoutBase.AttachedFlyout`). Setting it back to `false` does not close the flyout — the user dismisses it. Reset your state from [`FlyoutElement.OnClosed`](#flyoutelement) so the next `true` is a fresh edge. |
| `OnClosed` | `Action?` |  |
| `OnOpened` | `Action?` |  |
| `OverlayInputPassThroughElement` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) | Element whose input is passed through the light-dismiss overlay (lets the user interact with one element behind the flyout). |
| `Placement` | `FlyoutPlacementMode` | Preferred position of the flyout relative to its target. Defaults to [`FlyoutPlacementMode.Auto`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.auto), which means "no opinion — let WinUI decide": Reactor clears `FlyoutBase.Placement` so it falls back to the control's own default ([`FlyoutPlacementMode.Top`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.top)) instead of writing `Auto`, because WinUI's show-time validator rejects `Auto` and terminates the process. Changing an already-mounted flyout from an explicit placement back to [`FlyoutPlacementMode.Auto`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.flyoutplacementmode.auto) therefore returns it to that default, rather than leaving a stale local value that would outrank a `Style` setter. |
| `ShowMode` | `FlyoutShowMode` | How the flyout reacts to clicks outside its bounds (Auto / Standard / Transient / TransientWithDismissOnPointerMoveAway). |
| `Target` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |

## `PopupElement` [#popupelement]

```csharp
public record PopupElement(Element Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Popup`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts#popup)

**Modifiers:** [`Closed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#closed), [`IsLightDismissEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#islightdismissenabled), [`Offset`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#offset), [`Opened`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#opened), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Child` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `HorizontalOffset` | `double` |  |
| `IsLightDismissEnabled` | `bool` |  |
| `IsOpen` | `bool` | Whether the popup is shown. Defaults to `false`; drive it from state.  A popup that mounts with `true` opens once it has loaded, and a later `false` closes it. Every render applies the declared value again, so set the state to `false` in [`PopupElement.OnClosed`](#popupelement). Otherwise the next render reopens a popup the user dismissed.  Use this property rather than `.Set(p => p.IsOpen = ...)`. A setter that opens the popup as it mounts throws, and one that closes it can't override a mount-time `true`. |
| `OnClosed` | `Action?` |  |
| `OnOpened` | `Action?` |  |
| `VerticalOffset` | `double` |  |

## `TeachingTipElement` [#teachingtipelement]

The element record that describes a WinUI [`TeachingTip`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.teachingtip) control.

```csharp
public record TeachingTipElement(string Title, string? Subtitle = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`TeachingTip`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/dialogs-and-flyouts#teachingtip)

**Modifiers:** [`ActionButtonClick`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#actionbuttonclick), [`Closed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#closed), [`HeroContent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#herocontent), [`IconSource`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#iconsource), [`PlacementMargin`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#placementmargin), [`PreferredPlacement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#preferredplacement), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`Target`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/dialogs-and-flyouts#target)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `ActionButtonContent` | `string?` |  |  |
| `CloseButtonContent` | `string?` |  |  |
| `Content` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |  |
| `HeroContent` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  | Optional "hero" Element (image / banner) rendered above the title. |
| `IconSource` | [`IconData?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/controls/icons#icondata) |  | Custom icon source rendered in the tip's leading slot. |
| `IsOpen` | `bool` |  | Whether the tip is shown. Defaults to `false` — drive it from state.  **Edge-triggered.** This declares a *transition*, not a mirror: after the initial render Reactor writes the control only when the declared value *changes*. A light dismiss or the tip's own close button sets `IsOpen` to `false` on the control without touching the declared value, so re-rendering the same declared `true` will not re-open it. Wire [`TeachingTipElement.OnClosed`](#teachingtipelement) back into the state that drives this property; a later `false → true` transition then re-opens the tip.  **Mount is the one exception** (issue #949): a first render that declares `true` does open the tip. WinUI drops a pending open if the tip is written again while it is still unparented, and Reactor configures controls before parenting them, so the mount-time open is deferred until the control is loaded. One consequence worth knowing: because that write lands after the setter pass, a `.Set(t => t.IsOpen = false)` cannot override a declared mount-time `true` the way setters normally win. Declare the value instead of reaching for `.Set` — this property is the supported channel for it. |
| `OnActionButtonClick` | `Action?` |  |  |
| `OnClosed` | `Action?` |  |  |
| `PlacementMargin` | `Thickness` |  | Extra margin around the tip when placed relative to its target. |
| `PreferredPlacement` | `TeachingTipPlacementMode` |  | Preferred placement edge. Defaults to `Auto`. |
| `Subtitle` | `string?` | `null` |  |
| `Target` | [`ElementRef?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/element-refs#elementref) |  | Control the tip anchors to, referenced by `ElementRef` so it resolves regardless of mount order. |
| `Title` | `string` |  |  |
