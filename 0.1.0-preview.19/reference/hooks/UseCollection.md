---
title: "UseCollection"
description: "Subscribes to an ObservableCollection and re-renders on Add/Remove/Reset. Returns the collection as IReadOnlyList."
---

```csharp
public IReadOnlyList<T> UseCollection<T>(ObservableCollection<T> collection)
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Collections](/microsoft-ui-reactor/0.1.0-preview.19/controls/collections), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Parameters [#parameters]

| Name | Type | Description |
| --- | --- | --- |
| `collection` | `ObservableCollection<T>` |  |

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected IReadOnlyList<T> UseCollection<T>(ObservableCollection<T> collection)
```
