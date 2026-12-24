---
title: "Implicit and theme transitions"
description: "Transitions WinUI runs when a property or a child collection changes."
---

**Learn more:** [Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation)

## `ImplicitTransitions` [#implicittransitions]

Declarative implicit transition configuration for a UIElement. Each property maps to a WinUI implicit transition property on UIElement/Panel. Null means "don't set this transition".

```csharp
public record ImplicitTransitions
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors]

#### `ImplicitTransitions` [#implicittransitions_1]

```csharp
public ImplicitTransitions()
```

### Properties [#properties]

#### `Background` [#background]

```csharp
public BrushTransition? Background  // get, init
```

#### `Opacity` [#opacity]

```csharp
public ScalarTransition? Opacity  // get, init
```

#### `Rotation` [#rotation]

```csharp
public ScalarTransition? Rotation  // get, init
```

#### `Scale` [#scale]

```csharp
public Vector3Transition? Scale  // get, init
```

#### `Translation` [#translation]

```csharp
public Vector3Transition? Translation  // get, init
```

## `LayoutAnimationConfig` [#layoutanimationconfig]

Configuration for Composition-layer layout animations. When applied to an element, the reconciler sets up implicit animations on the element's Visual so that layout-driven Offset (position) and optionally Size changes animate smoothly. Runs entirely on the Composition thread — zero managed-code involvement during animation.

Limitations: - Hit-testing uses the final layout position, not the animated visual position. - Elements must have stable keys (.WithKey()) for the reconciler to match them across reorders. - Size animation is cosmetic: content does not re-layout during the Size animation. - Only handles position changes for persistent elements; use theme transitions for enter/exit.

```csharp
public record LayoutAnimationConfig
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_1]

#### `LayoutAnimationConfig` [#layoutanimationconfig_1]

```csharp
public LayoutAnimationConfig()
```

### Properties [#properties_1]

#### `AnimateOffset` [#animateoffset]

Animate Offset (position) changes. Default: true.

```csharp
public bool AnimateOffset  // get, init
```

#### `AnimateSize` [#animatesize]

Animate Size changes. Default: false (content won't re-layout during animation).

```csharp
public bool AnimateSize  // get, init
```

#### `DampingRatio` [#dampingratio]

Spring damping ratio (0..1). Only used when UseSpring is true. Default: 0.6.

```csharp
public float DampingRatio  // get, init
```

#### `Duration` [#duration]

Duration of the layout animation. Default: 300ms.

```csharp
public TimeSpan Duration  // get, init
```

#### `Period` [#period]

Spring period in seconds. Only used when UseSpring is true. Default: 0.08.

```csharp
public float Period  // get, init
```

#### `UseSpring` [#usespring]

When true, use a spring natural motion animation instead of linear keyframes.

```csharp
public bool UseSpring  // get, init
```

## `ThemeTransitions` [#themetransitions]

Declarative theme transition configuration. Children applies to Panel.ChildrenTransitions / Border.ChildTransitions / ContentControl.ContentTransitions. ItemContainer applies to ItemsControl.ItemContainerTransitions. The reconciler picks the correct property based on control type.

```csharp
public record ThemeTransitions
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_2]

#### `ThemeTransitions` [#themetransitions_1]

```csharp
public ThemeTransitions()
```

### Properties [#properties_2]

#### `Children` [#children]

```csharp
public Transition[]? Children  // get, init
```

#### `ItemContainer` [#itemcontainer]

```csharp
public Transition[]? ItemContainer  // get, init
```
