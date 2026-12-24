---
title: "NavigationState<TRoute>"
seo:
  description: "A snapshot of a NavigationHandle<TRoute>'s full state: the back stack, the currently active route, and the forward stack. Obtained from NavigationHandle.GetState and restored via NavigationHandle.SetState."
sidebar:
  label: "NavigationState"
---

A snapshot of a [`NavigationHandle<TRoute>`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle)'s full state: the back stack, the currently active route, and the forward stack. Obtained from [`NavigationHandle.GetState`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle#getstate) and restored via [`NavigationHandle.SetState`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle#setstate).

```csharp
public sealed record NavigationState<TRoute>(IReadOnlyList<TRoute> BackStack, TRoute Current, IReadOnlyList<TRoute> ForwardStack) where TRoute : notnull
```

Namespace: `Microsoft.UI.Reactor.Navigation`.

**Learn more:** [Navigation](/microsoft-ui-reactor/latest/guides/navigation)

## Remarks [#remarks]

Reactor intentionally does not pick a serialization format for navigation state. This record is a plain POCO with no serializer-specific attributes — callers can persist it however they like: JSON via `System.Text.Json` (preferably with a source-generated `JsonSerializerContext` for AOT-safety), MessagePack, or by hand. Avoid insecure or obsolete serializers.

## Constructors [#constructors]

### `NavigationState` [#navigationstate]

A snapshot of a [`NavigationHandle<TRoute>`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle)'s full state: the back stack, the currently active route, and the forward stack. Obtained from [`NavigationHandle.GetState`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle#getstate) and restored via [`NavigationHandle.SetState`](/microsoft-ui-reactor/latest/reference/navigation/NavigationHandle#setstate).

```csharp
public NavigationState(IReadOnlyList<TRoute> BackStack, TRoute Current, IReadOnlyList<TRoute> ForwardStack)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `BackStack` | `IReadOnlyList<TRoute>` |  |
| `Current` | `TRoute` |  |
| `ForwardStack` | `IReadOnlyList<TRoute>` |  |

**Remarks**

Reactor intentionally does not pick a serialization format for navigation state. This record is a plain POCO with no serializer-specific attributes — callers can persist it however they like: JSON via `System.Text.Json` (preferably with a source-generated `JsonSerializerContext` for AOT-safety), MessagePack, or by hand. Avoid insecure or obsolete serializers.

## Properties [#properties]

### `BackStack` [#backstack]

```csharp
public IReadOnlyList<TRoute> BackStack  // get, init
```

### `Current` [#current]

```csharp
public TRoute Current  // get, init
```

### `ForwardStack` [#forwardstack]

```csharp
public IReadOnlyList<TRoute> ForwardStack  // get, init
```
