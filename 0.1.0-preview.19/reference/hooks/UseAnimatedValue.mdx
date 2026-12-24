---
title: "UseAnimatedValue"
description: "Returns a value that eases toward target once per rendered frame, and re-renders the component on each step until the value lands on the target."
---

```csharp
public double UseAnimatedValue(double target, AnimatedValueOptions? options = null)
```

Declared on [`RenderContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/RenderContext).

**Learn more:** [Animation](/microsoft-ui-reactor/0.1.0-preview.19/guides/animation), [Hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks)

## Parameters [#parameters]

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `target` | `double` |  | The value to move toward. It can change on any render, including mid-animation. |
| `options` | [`AnimatedValueOptions?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types#animatedvalueoptions) | `null` | Speed, landing tolerance and reduced-motion handling; `null` uses [`AnimatedValueOptions.Default`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types#default). |

## Returns [#returns]

The value to show on this render.

## Remarks [#remarks]

Use it when a value that drives layout should glide instead of jump, for example a container's width and height that follow a slider. Unlike composition animations, the returned value is real layout input, so everything that depends on it (siblings below a resized card, a `FitParent` chart that rebuilds at the new size) moves with it on the same frame.

The motion is an exponential approach: each frame closes the remaining gap by `1 - e^(-elapsed / TimeConstant)`, so a new target mid-flight changes course smoothly instead of restarting. The value lands on the target once it is within [`AnimatedValueOptions.Tolerance`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types#tolerance), and the frame subscription stops until the target changes again.

The first render returns `target` unchanged: there is no animation on mount. The target is also returned directly when it is NaN or infinite, when [`AnimatedValueOptions.TimeConstant`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types#timeconstant) is zero or less, and, unless [`AnimatedValueOptions.RespectReducedMotion`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/hook-types#respectreducedmotion) is `false`, while the user prefers reduced motion.

While it moves, the component re-renders every frame, so call it in the smallest component that needs the value and memoize expensive children. Several calls in one component share a render per frame, because state changes within a frame are batched.

## Example [#example]

```csharp
var (width, setWidth) = ctx.UseState(400.0);
var shownWidth = ctx.UseAnimatedValue(width);
return VStack(
    Slider(width, 200, 800, setWidth),
    Border(content).Width(shownWidth));
```

## Use from a class component [#use-from-a-class-component]

Class components can call the same hook directly. These overloads forward to the ones above:

```csharp
protected double UseAnimatedValue(double target, AnimatedValueOptions? options = null)
```
