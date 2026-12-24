---
title: "Scroll-linked animation"
description: "Animations driven by the scroll position."
---

**Learn more:** [Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation)

## `ScrollAnimationBuilder` [#scrollanimationbuilder]

Fluent builder for constructing scroll-linked expression animations.

```csharp
public class ScrollAnimationBuilder
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors]

#### `ScrollAnimationBuilder` [#scrollanimationbuilder_1]

```csharp
public ScrollAnimationBuilder()
```

### Methods [#methods]

#### `Build` [#build]

```csharp
public ScrollExpression[] Build()
```

#### `Expression` [#expression]

Custom expression for advanced scenarios.

```csharp
public ScrollAnimationBuilder Expression(string property, string expression)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `property` | `string` |  |
| `expression` | `string` |  |

#### `FadeIn` [#fadein]

Fade in as scroll position increases from startOffset to endOffset.

```csharp
public ScrollAnimationBuilder FadeIn(float startOffset, float endOffset)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `startOffset` | `float` |  |
| `endOffset` | `float` |  |

#### `FadeOut` [#fadeout]

Fade out as scroll position increases from startOffset to endOffset.

```csharp
public ScrollAnimationBuilder FadeOut(float startOffset, float endOffset)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `startOffset` | `float` |  |
| `endOffset` | `float` |  |

#### `Parallax` [#parallax]

Parallax effect: element translates at a fraction of scroll speed.

```csharp
public ScrollAnimationBuilder Parallax(float factor)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `factor` | `float` |  |

#### `ScaleRange` [#scalerange]

Scale range: uniform scale interpolates between from and to as scroll moves from scrollStart to scrollEnd.

```csharp
public ScrollAnimationBuilder ScaleRange(float scrollStart, float scrollEnd, float from, float to)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `scrollStart` | `float` |  |
| `scrollEnd` | `float` |  |
| `from` | `float` |  |
| `to` | `float` |  |

## `ScrollAnimationConfig` [#scrollanimationconfig]

Configuration for scroll-linked expression animations.

```csharp
public record ScrollAnimationConfig(ScrollViewer ScrollViewer, ScrollExpression[] Expressions)
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors_1]

#### `ScrollAnimationConfig` [#scrollanimationconfig_1]

Configuration for scroll-linked expression animations.

```csharp
public ScrollAnimationConfig(ScrollViewer ScrollViewer, ScrollExpression[] Expressions)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `ScrollViewer` | `ScrollViewer` |  |
| `Expressions` | [`ScrollExpression[]`](#scrollexpression) |  |

### Properties [#properties]

#### `Expressions` [#expressions]

```csharp
public ScrollExpression[] Expressions  // get, init
```

#### `ScrollViewer` [#scrollviewer]

```csharp
public ScrollViewer ScrollViewer  // get, init
```

## `ScrollExpression` [#scrollexpression]

A single scroll-linked expression animation binding.

```csharp
public record ScrollExpression(string Property, string Expression)
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors_2]

#### `ScrollExpression` [#scrollexpression_1]

A single scroll-linked expression animation binding.

```csharp
public ScrollExpression(string Property, string Expression)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Property` | `string` |  |
| `Expression` | `string` |  |

### Properties [#properties_1]

#### `Expression` [#expression_1]

```csharp
public string Expression  // get, init
```

#### `Property` [#property]

```csharp
public string Property  // get, init
```
