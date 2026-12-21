# ForceGraphElement

Force-directed graph element for Reactor's virtual tree. Pure renderer — draws nodes, links, labels from a ForceSimulation's current state. Interaction (drag, animation) is the caller's responsibility.

Note: ForceGraph intentionally uses XamlHostElement for 60fps direct manipulation via SyncPositions(). See docs/specs/016-native-chart-migration.md §5, Option A.

```csharp
public sealed class ForceGraphElement
```

Namespace: `Microsoft.UI.Reactor.Charting`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Charting](../../charting.md)

## Constructors

### `ForceGraphElement`

```csharp
public ForceGraphElement()
```

## Methods

### `AlternateView`

Enables alternate-view toggle (T / Alt+Shift+F11).

```csharp
public ForceGraphElement AlternateView(Element view)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `view` | [`Element`](../elements/Element.md) |  |

### `Charge`

```csharp
public ForceGraphElement Charge(double strength)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `strength` | `double` |  |

### `Description`

Overrides auto-generated accessible description/summary.

```csharp
public ForceGraphElement Description(string description)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `description` | `string` |  |

### `Distance`

```csharp
public ForceGraphElement Distance(double distance)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `distance` | `double` |  |

### `Height`

```csharp
public ForceGraphElement Height(double height)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `height` | `double` |  |

### `Iterations`

```csharp
public ForceGraphElement Iterations(int count)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `count` | `int` |  |

### `LinkColor`

```csharp
public ForceGraphElement LinkColor(string color)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `color` | `string` |  |

### `NodeColor`

```csharp
public ForceGraphElement NodeColor(string color)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `color` | `string` |  |

### `OnReady`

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

The [`ForceNode`](d3-layouts.md#forcenode) list passed to `ForceGraph(nodes, links)` is caller-owned and is mutated in place by the simulation and by the resize re-centre. Fixed nodes ([`ForceNode.Fx`](d3-layouts.md#fx)/[`ForceNode.Fy`](d3-layouts.md#fy) set) keep their absolute positions on the fixed axis.

The resize re-centre (free nodes shifted by half the size change, the same [`ForceGraphHandle.Simulation`](ForceGraphHandle.md#simulation) instance kept) happens only under `.FitParent()`, for the builder the FitParent last rendered. A resize commit renders only the FitParent, so it reuses that builder. A render of the enclosing component recreates an inline builder and re-seeds the simulation, so hoist the builder to a field or hold it in `UseMemo` to keep the simulation across those renders. Without `.FitParent()`, changing `.Width`/`.Height` on a stable builder leaves the nodes and the simulation's centre as they are.

### `Title`

Sets visible title + accessible name for the graph.

```csharp
public ForceGraphElement Title(string title)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `title` | `string` |  |

### `ToElement`

```csharp
public Element ToElement()
```

### `Width`

```csharp
public ForceGraphElement Width(double width)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `width` | `double` |  |

## Operators

### `op_Implicit`

```csharp
public static implicit operator Element(ForceGraphElement chart)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `chart` | [`ForceGraphElement`](ForceGraphElement.md) |  |
