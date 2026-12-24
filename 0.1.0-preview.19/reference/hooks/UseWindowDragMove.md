---
title: "UseWindowDragMove"
description: "Returns a stable callback that starts a framework-managed window drag/move loop (cursor polling + AppWindow.Move at ~60Hz until the left mouse button is released)."
---

```csharp
public Action UseWindowDragMove()
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/windows), [Advanced Windowing](/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Remarks [#remarks]

The loop is framework-managed (not OS-managed) because WinUI 3 routes pointer input through a child input-site HWND, so synthesizing `WM_NCLBUTTONDOWN` against the top-level HWND silently falls back to keyboard/cursor-track Move mode rather than mouse-driven click-drag. The polling approach is reliable but trades away OS Aero Snap during the drag. See spec 054 §5.3.

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected Action UseWindowDragMove()
```
