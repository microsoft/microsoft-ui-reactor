---
title: "Component<TProps>"
description: "Base class for components that receive typed props (e.g., navigation parameters). Props are set by the host before rendering."
---

```csharp
public abstract class Component<TProps> : Component
```

Namespace: `Microsoft.UI.Reactor.Core`. Inherits from [`Component`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component).

**Learn more:** [Components](/microsoft-ui-reactor/0.1.0-preview.19/guides/components)

## Constructors [#constructors]

### `Component` [#component]

```csharp
protected Component()
```

## Properties [#properties]

### `Props` [#props]

The typed props passed to this component by its parent or host.

```csharp
public TProps Props  // get
```

## Methods [#methods]

### `ShouldUpdate` [#shouldupdate]

Controls whether this component should re-render when its parent re-renders with new props. Default: structural equality via record Equals — record props get auto-comparison for free; class props need an Equals override. Override for custom comparison logic. Not consulted for an element instance the parent hands back unchanged (cached, or a pass the parent itself skipped): that re-renders this component only when a context it reads changed.

```csharp
protected virtual bool ShouldUpdate(TProps? oldProps, TProps? newProps)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `oldProps` | `TProps?` |  |
| `newProps` | `TProps?` |  |
