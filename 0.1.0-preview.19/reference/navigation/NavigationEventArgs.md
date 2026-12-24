---
title: "NavigationEventArgs<TRoute>"
description: "Event args fired after a successful navigation."
sidebar:
  label: "NavigationEventArgs"
---

```csharp
public sealed record NavigationEventArgs<TRoute>(TRoute Route, TRoute PreviousRoute, NavigationMode Mode, NavigateOptions? Options = null) where TRoute : notnull
```

Namespace: `Microsoft.UI.Reactor.Navigation`.

**Learn more:** [Navigation](/microsoft-ui-reactor/0.1.0-preview.19/guides/navigation)

## Constructors [#constructors]

### `NavigationEventArgs` [#navigationeventargs]

Event args fired after a successful navigation.

```csharp
public NavigationEventArgs(TRoute Route, TRoute PreviousRoute, NavigationMode Mode, NavigateOptions? Options = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Route` | `TRoute` |  |  |
| `PreviousRoute` | `TRoute` |  |  |
| `Mode` | [`NavigationMode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/enums#navigationmode) |  |  |
| `Options` | [`NavigateOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/navigation/NavigateOptions) | `null` |  |

## Properties [#properties]

### `Mode` [#mode]

```csharp
public NavigationMode Mode  // get, init
```

### `Options` [#options]

```csharp
public NavigateOptions? Options  // get, init
```

### `PreviousRoute` [#previousroute]

```csharp
public TRoute PreviousRoute  // get, init
```

### `Route` [#route]

```csharp
public TRoute Route  // get, init
```
