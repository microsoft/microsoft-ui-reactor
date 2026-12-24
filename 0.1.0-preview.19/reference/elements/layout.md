---
title: "Elements: Layout"
description: "Panels, stacks, grids, scrolling and other containers."
sidebar:
  label: "Layout"
---

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/layout), [Flex Layout](/microsoft-ui-reactor/0.1.0-preview.19/guides/flex-layout)

## `AnnotatedScrollBarElement` [#annotatedscrollbarelement]

The element record that describes a WinUI [`AnnotatedScrollBar`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.annotatedscrollbar) control.

```csharp
public record AnnotatedScrollBarElement : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`AnnotatedScrollBar`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#annotatedscrollbar)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

## `BorderElement` [#borderelement]

Border element — a single-child container with brush/corner/thickness chrome.

```csharp
public record BorderElement(Element? Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Border`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#border), [`Card`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#card)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Background` | `Brush?` |  |
| `BorderBrush` | `Brush?` |  |
| `BorderThickness` | `double?` |  |
| `Child` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `CornerRadius` | `double?` |  |

## `CanvasElement` [#canvaselement]

The element record that describes a WinUI [`Canvas`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.canvas) control.

```csharp
public record CanvasElement(Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Canvas`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#canvas)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Background` | `Brush?` |  |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `Height` | `double?` |  |
| `Width` | `double?` |  |

## `ExpanderElement` [#expanderelement]

Expander element. `IsExpanded` defaults to [`Optional.Unset`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Optional#unset) so the control owns its expansion state until explicitly set.

```csharp
public record ExpanderElement(string Header, Element Content, Optional<bool> IsExpanded = default, Action<bool>? OnIsExpandedChanged = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Expander`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#expander)

**Modifiers:** [`ContentTransitions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/animation#contenttransitions), [`Direction`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#direction), [`HeaderContent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#headercontent), [`IsExpandedChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#isexpandedchanged), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `Content` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |  |
| `ContentTransitions` | `TransitionCollection?` |  | Custom `TransitionCollection` applied to the expanding content area. |
| `ExpandDirection` | `ExpandDirection` |  |  |
| `Header` | `string` |  |  |
| `HeaderContent` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  | Custom Element content assigned to the native Expander's Header, overriding the string [`ExpanderElement.Header`](#expanderelement). This is a mounted child, not a DataTemplate. |
| `IsExpanded` | [`Optional<bool>`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Optional) | `default` |  |
| `OnIsExpandedChanged` | `Action<bool>?` | `null` |  |

## `FlexElement` [#flexelement]

The element record that describes a [`FlexPanel`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexpanel) control.

```csharp
public record FlexElement(Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Flex`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#flex), [`FlexColumn`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#flexcolumn), [`FlexRow`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#flexrow)

**Modifiers:** [`FlexPadding`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout-and-spacing#flexpadding), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `AlignContent` | [`FlexAlign`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexalign) |  |
| `AlignItems` | [`FlexAlign`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexalign) |  |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `ColumnGap` | `double` |  |
| `Direction` | [`FlexDirection`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexdirection) |  |
| `FlexPadding` | `Thickness` |  |
| `JustifyContent` | [`FlexJustify`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexjustify) |  |
| `RowGap` | `double` |  |
| `Wrap` | [`FlexWrap`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/flex-enums#flexwrap) |  |

## `GridElement` [#gridelement]

The element record that describes a WinUI [`Grid`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.grid) control.

```csharp
public record GridElement(GridDefinition Definition, Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Grid`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#grid), [`InterspersedGrid`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#interspersedgrid), [`UniformGrid`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#uniformgrid)

**Modifiers:** [`BackgroundTransition`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/animation#backgroundtransition), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `ColumnSpacing` | `double` |  |
| `Definition` | [`GridDefinition`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/attached#griddefinition) |  |
| `RowSpacing` | `double` |  |

## `ParallaxViewElement` [#parallaxviewelement]

The element record that describes a WinUI [`ParallaxView`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.parallaxview) control.

```csharp
public record ParallaxViewElement(Element Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ParallaxView`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#parallaxview)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`Source`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#source), [`VerticalSourceEndOffset`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#verticalsourceendoffset), [`VerticalSourceStartOffset`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#verticalsourcestartoffset)

| Property | Type | Description |
| --- | --- | --- |
| `Child` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `HorizontalShift` | `double` |  |
| `Source` | `UIElement?` | Source UIElement that drives the parallax (typically a ScrollViewer / ListView). `null` uses the nearest scroller. |
| `VerticalShift` | `double` |  |
| `VerticalSourceEndOffset` | `double` | Vertical-axis source offset (in pixels) at which parallax ends. Defaults to 0 (auto). |
| `VerticalSourceStartOffset` | `double` | Vertical-axis source offset (in pixels) at which parallax begins. Defaults to 0. |

## `RelativePanelElement` [#relativepanelelement]

The element record that describes a WinUI [`RelativePanel`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.relativepanel) control.

```csharp
public record RelativePanelElement(Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`RelativePanel`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#relativepanel)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |

## `ScrollViewElement` [#scrollviewelement]

Maps to the modern [`ScrollView`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.scrollview) (InteractionTracker-backed, derives from `FrameworkElement`), as opposed to [`ScrollViewerElement`](#scrollviewerelement), which targets the classic `ScrollViewer`. Issue #348.

Exposes capabilities that exist only on the new control: `ContentOrientation`, `HorizontalAnchorRatio` / `VerticalAnchorRatio`, and the `Scrolling*` enum surface.

```csharp
public record ScrollViewElement(Element Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ScrollView`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#scrollview)

**Modifiers:** [`AnchorRatio`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#anchorratio), [`ContentOrientation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#contentorientation), [`HorizontalScrollMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#horizontalscrollmode), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`VerticalScrollMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#verticalscrollmode), [`ViewChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#viewchanged), [`ZoomMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#zoommode), [`ZoomRange`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#zoomrange)

| Property | Type | Description |
| --- | --- | --- |
| `Child` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `ContentOrientation` | `ScrollingContentOrientation` |  |
| `HorizontalAnchorRatio` | `double` |  |
| `HorizontalScrollBarVisibility` | `ScrollingScrollBarVisibility` |  |
| `HorizontalScrollMode` | `ScrollingScrollMode` |  |
| `MaxZoomFactor` | `double` |  |
| `MinZoomFactor` | `double` |  |
| `OnViewChanged` | `Action?` | Raised after the view (offset or zoom factor) changes. The modern control reports only the settled value — there is no intermediate flag like the classic `ScrollViewer.ViewChanged`. |
| `VerticalAnchorRatio` | `double` |  |
| `VerticalScrollBarVisibility` | `ScrollingScrollBarVisibility` |  |
| `VerticalScrollMode` | `ScrollingScrollMode` |  |
| `ZoomMode` | `ScrollingZoomMode` |  |

## `ScrollViewerElement` [#scrollviewerelement]

The element record that describes a WinUI [`ScrollViewer`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.scrollviewer) control.

```csharp
public record ScrollViewerElement(Element Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`ScrollViewer`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#scrollviewer)

**Modifiers:** [`HorizontalScrollMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#horizontalscrollmode), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`VerticalScrollMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#verticalscrollmode), [`ViewChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#viewchanged), [`ZoomMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#zoommode)

| Property | Type | Description |
| --- | --- | --- |
| `Child` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `HorizontalScrollBarVisibility` | `ScrollBarVisibility` |  |
| `HorizontalScrollMode` | `ScrollMode` |  |
| `OnViewChanged` | `Action<ScrollViewerViewChangedEventArgs>?` | Raised when the scroll view's offset or zoom factor changes. The args expose `IsIntermediate` for callers who want to debounce until the scroll settles. |
| `Orientation` | `Orientation` |  |
| `VerticalScrollBarVisibility` | `ScrollBarVisibility` |  |
| `VerticalScrollMode` | `ScrollMode` |  |
| `ZoomMode` | `ZoomMode` |  |

## `SplitViewElement` [#splitviewelement]

The element record that describes a WinUI [`SplitView`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.splitview) control.

```csharp
public record SplitViewElement(Element? Pane = null, Element? Content = null) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`SplitView`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#splitview)

**Modifiers:** [`IsPaneOpen`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#ispaneopen), [`LightDismissOverlayMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#lightdismissoverlaymode), [`PaneBackground`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#panebackground), [`PaneOpenChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/shared-controls#paneopenchanged), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Default | Description |
| --- | --- | --- | --- |
| `CompactPaneLength` | `double` |  |  |
| `Content` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) | `null` |  |
| `DisplayMode` | `SplitViewDisplayMode` |  |  |
| `IsPaneOpen` | `bool` |  | Whether the pane is open. Defaults to `true`.  **Edge-triggered.** This declares a *transition*, not a mirror: Reactor writes the control only when the declared value *changes*. The control opens and closes its own pane (light dismiss, display-mode changes on resize) without touching the declared value, so re-rendering the same declared value will not force the pane back. Feed [`SplitViewElement.OnPaneOpenChanged`](#splitviewelement) into the state that drives this property. |
| `LightDismissOverlayMode` | `LightDismissOverlayMode` |  | How the light-dismiss overlay reacts to taps in Overlay mode. Defaults to `Auto`. |
| `OnPaneOpenChanged` | `Action<bool>?` |  |  |
| `OpenPaneLength` | `double` |  |  |
| `Pane` | [`Element?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) | `null` |  |
| `PaneBackground` | `Brush?` |  | Brush behind the pane. Pair with the `.PaneBackground(ThemeRef)` overload for theme-aware backgrounds. |

## `StackElement` [#stackelement]

The element record that describes a WinUI [`StackPanel`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.stackpanel) control.

```csharp
public record StackElement(Orientation Orientation, Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`HStack`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#hstack), [`VStack`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#vstack)

**Modifiers:** [`BackgroundTransition`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/animation#backgroundtransition), [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`Spacing`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#spacing)

| Property | Type | Description |
| --- | --- | --- |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `HorizontalAlignment` | `HorizontalAlignment?` |  |
| `Orientation` | `Orientation` |  |
| `Spacing` | `double` | Spacing between children, in DIPs. |
| `VerticalAlignment` | `VerticalAlignment?` |  |

**`Spacing`**

Reactor default is `8` — a deliberate deviation from WinUI's `StackPanel.Spacing` default of `0`. Reactor's call shape (`VStack(a, b, c)`) almost always wants whitespace between siblings; the 8 DIP default produces visually correct output for the zero-argument call. Set to `0` explicitly for legacy WinUI behavior. (spec 039 §0.4 / §16)

## `ViewboxElement` [#viewboxelement]

The element record that describes a WinUI [`Viewbox`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.viewbox) control.

```csharp
public record ViewboxElement(Element Child) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`Viewbox`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#viewbox)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set), [`Stretch`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#stretch), [`StretchDirection`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/layout#stretchdirection)

| Property | Type | Description |
| --- | --- | --- |
| `Child` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `Stretch` | `Stretch?` |  |
| `StretchDirection` | `StretchDirection?` |  |

## `WrapGridElement` [#wrapgridelement]

The element record that describes a WinUI [`VariableSizedWrapGrid`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.variablesizedwrapgrid) control.

```csharp
public record WrapGridElement(Element[] Children) : Element
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Created by:** [`WrapGrid`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#wrapgrid)

**Modifiers:** [`Set`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/native-properties#set)

| Property | Type | Description |
| --- | --- | --- |
| `Children` | [`Element[]`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |
| `ItemHeight` | `double` |  |
| `ItemWidth` | `double` |  |
| `MaximumRowsOrColumns` | `int` |  |
| `Orientation` | `Orientation` |  |
