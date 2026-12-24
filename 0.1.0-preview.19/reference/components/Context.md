---
title: "Context<T>"
description: "A typed, named context that can be provided to a subtree and consumed by any descendant. Define as a static field. Provide via .Provide() modifier. Consume via UseContext() hook."
sidebar:
  label: "Context"
---

```csharp
public sealed class Context<T> : ContextBase
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`ContextBase`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/ContextBase).

**Learn more:** [Context](/microsoft-ui-reactor/0.1.0-preview.19/guides/context)

## Constructors [#constructors]

### `Context` [#context]

```csharp
public Context(T defaultValue, string? name = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `defaultValue` | `T` |  |  |
| `name` | `string?` | `null` |  |

## Properties [#properties]

### `DefaultValue` [#defaultvalue]

```csharp
public T DefaultValue  // get
```
