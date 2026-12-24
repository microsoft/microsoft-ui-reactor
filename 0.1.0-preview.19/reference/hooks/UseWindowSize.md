---
title: "UseWindowSize"
description: "Returns (width, height) of the given window and re-renders when the window resizes."
---

```csharp
public (double Width, double Height) UseWindowSize()
public (double Width, double Height) UseWindowSize(Window window)
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/windows), [Advanced Windowing](/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Overloads [#overloads]

| Overload | Description |
| --- | --- |
| [`UseWindowSize()`](#usewindowsize_1) | Parameterless overload — resolves the window whose host renders this component and re-renders on resize. |
| [`UseWindowSize(Window)`](#usewindowsizewindow) | Returns (width, height) of the given window and re-renders when the window resizes. |

### `UseWindowSize()` [#usewindowsize_1]

Parameterless overload — resolves the window whose host renders this component and re-renders on resize. Returns `(0, 0)` when the component has no owning window (tray-flyout content, `ReactorHostControl` embeds); no implicit fallback to `PrimaryWindow` or to another open window. (spec 036 §5.2 / §7.1)

```csharp
public (double Width, double Height) UseWindowSize()
```

### `UseWindowSize(Window)` [#usewindowsizewindow]

Returns (width, height) of the given window and re-renders when the window resizes.

```csharp
public (double Width, double Height) UseWindowSize(Window window)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `window` | `Window` |  |

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected (double Width, double Height) UseWindowSize()
protected (double Width, double Height) UseWindowSize(Window window)
```
