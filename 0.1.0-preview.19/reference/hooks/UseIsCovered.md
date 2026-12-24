---
title: "UseIsCovered"
description: "Returns a covered hint from the host window's z-order transitions and re-renders on change. The value is not pixel-accurate occlusion state."
---

```csharp
public bool UseIsCovered()
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Advanced Windowing](/microsoft-ui-reactor/0.1.0-preview.19/guides/windowing-advanced), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected bool UseIsCovered()
```
