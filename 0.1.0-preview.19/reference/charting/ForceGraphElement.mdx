---
title: "ForceGraphElement"
description: "Force-directed graph element for Reactor's virtual tree. Pure renderer — draws nodes, links, labels from a ForceSimulation's current state. Interaction (drag, animation) is the caller's responsibility."
---

Note: ForceGraph intentionally uses XamlHostElement for 60fps direct manipulation via SyncPositions(). See docs/specs/016-native-chart-migration.md §5, Option A.

```csharp
public sealed class ForceGraphElement
```

Namespace: `Microsoft.UI.Reactor.Charting`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Charting](/microsoft-ui-reactor/0.1.0-preview.19/controls/charting)

## Constructors [#constructors]

### `ForceGraphElement` [#forcegraphelement_1]

```csharp
public ForceGraphElement()
```

## Methods [#methods]

### `AlternateView` [#alternateview]

Enables alternate-view toggle (T / Alt+Shift+F11).

```csharp
public ForceGraphElement AlternateView(Element view)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `view` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) |  |

### `Charge` [#charge]

```csharp
public ForceGraphElement Charge(double strength)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `strength` | `double` |  |

### `Description` [#description]

Overrides auto-generated accessible description/summary.

```csharp
public ForceGraphElement Description(string description)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `description` | `string` |  |

### `Distance` [#distance]

```csharp
public ForceGraphElement Distance(double distance)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `distance` | `double` |  |

### `Height` [#height]

```csharp
public ForceGraphElement Height(double height)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `height` | `double` |  |

### `Iterations` [#iterations]

```csharp
public ForceGraphElement Iterations(int count)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `count` | `int` |  |

### `LinkColor` [#linkcolor]

```csharp
public ForceGraphElement LinkColor(string color)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `color` | `string` |  |

### `NodeColor` [#nodecolor]

```csharp
public ForceGraphElement NodeColor(string color)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `color` | `string` |  |

### `OnReady` [#onready]

Called after the graph is rendered with a handle that exposes the simulation, WinUI elements, and a `SyncPositions` method. Use this to wire up drag behaviour, animation timers, or anything else from the call site.

```csharp
public ForceGraphElement OnReady(Action<ForceGraphHandle> callback)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `callback` | `Action<ForceGraphHandle>` |  |

**Remarks**

The callback runs on **every** render of the graph, not once. Under `.FitParent()` it can therefore fire once per resize commit, so it must be idempotent (for example, capture the handle; don't stack timers or event handlers).

The [`ForceNode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts#forcenode) list passed to `ForceGraph(nodes, links)` is caller-owned and is mutated in place by the simulation and by the resize re-centre. Fixed nodes ([`ForceNode.Fx`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts#fx)/[`ForceNode.Fy`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts#fy) set) keep their absolute positions on the fixed axis.

The resize re-centre (free nodes shifted by half the size change, the same [`ForceGraphHandle.Simulation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForceGraphHandle#simulation) instance kept) happens only under `.FitParent()`, for the builder the FitParent last rendered. A resize commit renders only the FitParent, so it reuses that builder. A render of the enclosing component recreates an inline builder and re-seeds the simulation, so hoist the builder to a field or hold it in `UseMemo` to keep the simulation across those renders. Without `.FitParent()`, changing `.Width`/`.Height` on a stable builder leaves the nodes and the simulation's centre as they are.

### `Title` [#title]

Sets visible title + accessible name for the graph.

```csharp
public ForceGraphElement Title(string title)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `title` | `string` |  |

### `ToElement` [#toelement]

```csharp
public Element ToElement()
```

### `Width` [#width]

```csharp
public ForceGraphElement Width(double width)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `width` | `double` |  |

## Operators [#operators]

### `op_Implicit` [#op_implicit]

```csharp
public static implicit operator Element(ForceGraphElement chart)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `chart` | [`ForceGraphElement`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForceGraphElement) |  |
