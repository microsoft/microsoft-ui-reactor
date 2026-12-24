---
title: "UseWindowState"
seo:
  description: "Subscribes to the host window's StateChanged event and re-renders on change. Returns WindowState.Normal outside a window. (spec 036 §7)"
---

Subscribes to the host window's `StateChanged` event and re-renders on change. Returns [`WindowState.Normal`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/window-options#values_10) outside a window. (spec 036 §7)

```csharp
public WindowState UseWindowState()
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/windows), [Advanced Windowing](/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected WindowState UseWindowState()
```
