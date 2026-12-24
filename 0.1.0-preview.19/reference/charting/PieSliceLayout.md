---
title: "PieSliceLayout"
seo:
  description: "Layout metadata for a single pie slice, supplied to PieChartElement.LabelView callbacks. Centroid coordinates are absolute within the chart canvas; angles are radians measured clockwise from 12 o'clock (matches d3-shape semantics)."
---

Layout metadata for a single pie slice, supplied to [`PieChartElement.LabelView`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/PieChartElement#labelview) callbacks. Centroid coordinates are absolute within the chart canvas; angles are radians measured clockwise from 12 o'clock (matches d3-shape semantics).

```csharp
public readonly record struct PieSliceLayout(int Index, double Value, double Fraction, double CentroidX, double CentroidY, double StartAngle, double EndAngle, double InnerRadius, double OuterRadius, D3Color Color)
```

Namespace: `Microsoft.UI.Reactor.Charting`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Charting](/microsoft-ui-reactor/0.1.0-preview.19/controls/charting)

## Constructors [#constructors]

### `PieSliceLayout` [#pieslicelayout_1]

Layout metadata for a single pie slice, supplied to [`PieChartElement.LabelView`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/PieChartElement#labelview) callbacks. Centroid coordinates are absolute within the chart canvas; angles are radians measured clockwise from 12 o'clock (matches d3-shape semantics).

```csharp
public PieSliceLayout(int Index, double Value, double Fraction, double CentroidX, double CentroidY, double StartAngle, double EndAngle, double InnerRadius, double OuterRadius, D3Color Color)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Index` | `int` |  |
| `Value` | `double` |  |
| `Fraction` | `double` |  |
| `CentroidX` | `double` |  |
| `CentroidY` | `double` |  |
| `StartAngle` | `double` |  |
| `EndAngle` | `double` |  |
| `InnerRadius` | `double` |  |
| `OuterRadius` | `double` |  |
| `Color` | [`D3Color`](/microsoft-ui-reactor/0.1.0-preview.19/reference/charting/d3-color-and-format#d3color) |  |

## Properties [#properties]

### `CentroidX` [#centroidx]

```csharp
public double CentroidX  // get, init
```

### `CentroidY` [#centroidy]

```csharp
public double CentroidY  // get, init
```

### `Color` [#color]

```csharp
public D3Color Color  // get, init
```

### `EndAngle` [#endangle]

```csharp
public double EndAngle  // get, init
```

### `Fraction` [#fraction]

```csharp
public double Fraction  // get, init
```

### `Index` [#index]

```csharp
public int Index  // get, init
```

### `InnerRadius` [#innerradius]

```csharp
public double InnerRadius  // get, init
```

### `OuterRadius` [#outerradius]

```csharp
public double OuterRadius  // get, init
```

### `StartAngle` [#startangle]

```csharp
public double StartAngle  // get, init
```

### `Value` [#value]

```csharp
public double Value  // get, init
```
