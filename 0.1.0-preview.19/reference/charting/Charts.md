---
title: "Charts"
description: "Static factory methods that integrate D3 charting into Reactor's declarative model. Import with: using static Microsoft.UI.Reactor.Charting.Charts;"
---

```csharp
public static class Charts
```

Namespace: `Microsoft.UI.Reactor.Charting`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Charting](/microsoft-ui-reactor/0.1.0-preview.19/controls/charting)

## Methods [#methods]

### `AreaChart` [#areachart]

```csharp
public static ChartElement<T> AreaChart<T>(IReadOnlyList<T> data, Func<T, double> x, Func<T, double> y)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `data` | `IReadOnlyList<T>` |  |
| `x` | `Func<T, double>` |  |
| `y` | `Func<T, double>` |  |

### `BarChart` [#barchart]

```csharp
public static ChartElement<T> BarChart<T>(IReadOnlyList<T> data, Func<T, double> x, Func<T, double> y)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `data` | `IReadOnlyList<T>` |  |
| `x` | `Func<T, double>` |  |
| `y` | `Func<T, double>` |  |

### `FitParent` [#fitparent]

#### `FitParent(ForceGraphElement, FitParentOptions?)` [#fitparentforcegraphelement-fitparentoptions]

Sizes the force graph to its parent: the graph is rebuilt at the parent's final width and height (see [`FitParent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#fitparent)).

```csharp
public static Element FitParent(this ForceGraphElement chart, FitParentOptions? options = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `options` | [`FitParentOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent#fitparentoptions) | `null` |  |

**Remarks**

Must be the **last** builder call, because it returns [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element). The parent must give a finite size on both axes. Sharing one builder instance between two FitParents is unsupported. Any `.Width`/`.Height` set on the builder is replaced by the parent's size; to fix one axis, size the returned element instead, for example `.FitParent().Height(300)`.

[`ForceGraphElement.OnReady`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ForceGraphElement#onready) runs on every render, so it can fire once per resize commit and must be idempotent. A stable builder (hoisted to a field or held in `UseMemo`) keeps its simulation and re-centres free nodes by half the size change; nodes with [`ForceNode.Fx`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts#fx)/[`ForceNode.Fy`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-layouts#fy) set keep their absolute position on that axis. The caller-owned input nodes are mutated in place. Recreating an inline builder on a parent render re-seeds the simulation at the new size.

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `chart` is null. |

#### `FitParent<T>(ChartElement<T>, FitParentOptions?)` [#fitparenttchartelementt-fitparentoptions]

Sizes the line/bar/area chart to its parent: the chart is rebuilt at the parent's final width and height (see [`FitParent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#fitparent)).

```csharp
public static Element FitParent<T>(this ChartElement<T> chart, FitParentOptions? options = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `options` | [`FitParentOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent#fitparentoptions) | `null` |  |

**Remarks**

Must be the **last** builder call, because it returns [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element). The parent must give a finite size on both axes. Sharing one builder instance between two FitParents is unsupported. Any `.Width`/`.Height` set on the builder is replaced by the parent's size; to fix one axis, size the returned element instead, for example `.FitParent().Height(300)`.

Set axis margins with [`ChartElement.Margin`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ChartElement#margin) **before** calling this. Chained after it, `.Margin(l, t, r, b)` still compiles but binds to the generic layout margin on the returned wrapper, so the axis margins silently revert to their defaults. The `REACTOR_CHART_001` analyzer flags this, and its code fix moves the call before `.FitParent()`.

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `chart` is null. |

#### `FitParent<T>(PieChartElement<T>, FitParentOptions?)` [#fitparenttpiechartelementt-fitparentoptions]

Sizes the pie chart to its parent: the chart is rebuilt at the parent's final width and height (see [`FitParent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#fitparent)).

```csharp
public static Element FitParent<T>(this PieChartElement<T> chart, FitParentOptions? options = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `options` | [`FitParentOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent#fitparentoptions) | `null` |  |

**Remarks**

Must be the **last** builder call, because it returns [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element). The parent must give a finite size on both axes. Sharing one builder instance between two FitParents is unsupported. Any `.Width`/`.Height` set on the builder is replaced by the parent's size; to fix one axis, size the returned element instead, for example `.FitParent().Height(300)`.

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `chart` is null. |

#### `FitParent<T>(TreeChartElement<T>, FitParentOptions?)` [#fitparentttreechartelementt-fitparentoptions]

Sizes the tree chart to its parent: the chart is rebuilt at the parent's final width and height (see [`FitParent`](/microsoft-ui-reactor/0.1.0-preview.19/reference/factories/layout#fitparent)).

```csharp
public static Element FitParent<T>(this TreeChartElement<T> chart, FitParentOptions? options = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `options` | [`FitParentOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/layout/fit-parent#fitparentoptions) | `null` |  |

**Remarks**

Must be the **last** builder call, because it returns [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element). The parent must give a finite size on both axes. Sharing one builder instance between two FitParents is unsupported. Any `.Width`/`.Height` set on the builder is replaced by the parent's size; to fix one axis, size the returned element instead, for example `.FitParent().Height(300)`.

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `chart` is null. |

### `ForceGraph` [#forcegraph]

Creates a force-directed graph.

```csharp
public static ForceGraphElement ForceGraph(IReadOnlyList<ForceNode> nodes, IReadOnlyList<ForceLink> links)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `nodes` | `IReadOnlyList<ForceNode>` |  |
| `links` | `IReadOnlyList<ForceLink>` |  |

### `LineChart` [#linechart]

```csharp
public static ChartElement<T> LineChart<T>(IReadOnlyList<T> data, Func<T, double> x, Func<T, double> y)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `data` | `IReadOnlyList<T>` |  |
| `x` | `Func<T, double>` |  |
| `y` | `Func<T, double>` |  |

### `PieChart` [#piechart]

```csharp
public static PieChartElement<T> PieChart<T>(IReadOnlyList<T> data, Func<T, double> value, Func<T, string>? label = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `data` | `IReadOnlyList<T>` |  |  |
| `value` | `Func<T, double>` |  |  |
| `label` | `Func<T, string>?` | `null` |  |

### `TreeChart` [#treechart]

Creates a tree diagram from hierarchical data.

```csharp
public static TreeChartElement<T> TreeChart<T>(T root, Func<T, IEnumerable<T>?> children, Func<T, string>? label = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `root` | `T` |  |  |
| `children` | `Func<T, IEnumerable<T>?>` |  |  |
| `label` | `Func<T, string>?` | `null` |  |

### `WithAlternateView` [#withalternateview]

Wraps any chart element with an alternate-view toggle. Pressing **T** or **Alt+Shift+F11** toggles between the chart and the alternate view (typically a data table). The currently-hidden view is removed from the accessibility tree so screen readers only see the active presentation.

Use this with raw D3 chart elements that are not built via [`ChartElement<T>`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/ChartElement) (which has its own `.AlternateView()` modifier).

```csharp
public static Element WithAlternateView(Element chartElement, Element alternateView)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `chartElement` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) | The chart element to wrap. |
| `alternateView` | [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element) | The alternate view element (e.g., a data table). |
