---
title: "DeepLinkResult<TRoute>"
description: "Result of a deep link resolution attempt."
sidebar:
  label: "DeepLinkResult"
---

```csharp
public readonly struct DeepLinkResult<TRoute>
```

Namespace: `Microsoft.UI.Reactor.Navigation`.

**Learn more:** [Navigation](/microsoft-ui-reactor/0.1.0-preview.19/guides/navigation)

## Properties [#properties]

### `Matched` [#matched]

True if the URI matched a registered pattern.

```csharp
public bool Matched  // get, init
```

### `Routes` [#routes]

The matched routes (current + optional synthetic back stack).

```csharp
public TRoute[] Routes  // get, init
```
