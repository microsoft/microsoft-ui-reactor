---
title: "UseDpi"
seo:
  description: "Returns the current per-window DPI (ReactorWindow.Dpi) and re-renders on DPI change. Returns the system primary-monitor DPI when called outside a window. (spec 036 §5.2)"
---

Returns the current per-window DPI ([`ReactorWindow.Dpi`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorWindow#dpi)) and re-renders on DPI change. Returns the system primary-monitor DPI when called outside a window. (spec 036 §5.2)

```csharp
public uint UseDpi()
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Advanced Windowing](/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected uint UseDpi()
```
