---
title: "Keyframes"
description: "Types for keyframe animations."
---

**Learn more:** [Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation)

## `KeyframeAnimationDef` [#keyframeanimationdef]

Immutable definition of a keyframe animation, built by the fluent builder.

```csharp
public record KeyframeAnimationDef
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors]

#### `KeyframeAnimationDef` [#keyframeanimationdef_1]

```csharp
public KeyframeAnimationDef()
```

### Properties [#properties]

#### `Duration` [#duration]

```csharp
public TimeSpan Duration  // get, init
```

#### `Keyframes` [#keyframes_1]

```csharp
public KeyframeDef[] Keyframes  // get, init
```

#### `Loop` [#loop]

```csharp
public bool Loop  // get, init
```

## `KeyframeBuilder` [#keyframebuilder]

Fluent builder for constructing keyframe animation definitions.

```csharp
public class KeyframeBuilder
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors_1]

#### `KeyframeBuilder` [#keyframebuilder_1]

```csharp
public KeyframeBuilder()
```

### Methods [#methods]

#### `At` [#at]

Adds a keyframe at `progress` (0 to 1). `rotation` is in degrees, clockwise, like `.Rotation()`.

```csharp
public KeyframeBuilder At(float progress, float? opacity = null, Vector3? scale = null, Vector3? translation = null, float? rotation = null, Easing? easing = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `progress` | `float` |  |  |
| `opacity` | `float?` | `null` |  |
| `scale` | `Vector3?` | `null` |  |
| `translation` | `Vector3?` | `null` |  |
| `rotation` | `float?` | `null` |  |
| `easing` | `Easing?` | `null` |  |

#### `Build` [#build]

```csharp
public KeyframeAnimationDef Build()
```

#### `Duration` [#duration_1]

```csharp
public KeyframeBuilder Duration(int ms)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `ms` | `int` |  |

#### `Loop` [#loop_1]

```csharp
public KeyframeBuilder Loop()
```

## `KeyframeDef` [#keyframedef]

A single keyframe in a keyframe animation.

```csharp
public record KeyframeDef(float Progress)
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors_2]

#### `KeyframeDef` [#keyframedef_1]

A single keyframe in a keyframe animation.

```csharp
public KeyframeDef(float Progress)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Progress` | `float` |  |

### Properties [#properties_1]

#### `Easing` [#easing]

```csharp
public Easing? Easing  // get, init
```

#### `Opacity` [#opacity]

```csharp
public float? Opacity  // get, init
```

#### `Progress` [#progress]

```csharp
public float Progress  // get, init
```

#### `Rotation` [#rotation]

Rotation in degrees, clockwise, like `.Rotation()`.

```csharp
public float? Rotation  // get, init
```

#### `Scale` [#scale]

```csharp
public Vector3? Scale  // get, init
```

#### `Translation` [#translation]

```csharp
public Vector3? Translation  // get, init
```

## `KeyframeEntry` [#keyframeentry]

A named keyframe animation entry stored on the Element.

```csharp
public record KeyframeEntry(string Name, object? Trigger, KeyframeAnimationDef Definition)
```

Namespace: `Microsoft.UI.Reactor.Animation`.

### Constructors [#constructors_3]

#### `KeyframeEntry` [#keyframeentry_1]

A named keyframe animation entry stored on the Element.

```csharp
public KeyframeEntry(string Name, object? Trigger, KeyframeAnimationDef Definition)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Name` | `string` |  |
| `Trigger` | `object?` |  |
| `Definition` | [`KeyframeAnimationDef`](#keyframeanimationdef) |  |

### Properties [#properties_2]

#### `Definition` [#definition]

```csharp
public KeyframeAnimationDef Definition  // get, init
```

#### `Name` [#name]

```csharp
public string Name  // get, init
```

#### `Trigger` [#trigger]

```csharp
public object? Trigger  // get, init
```
