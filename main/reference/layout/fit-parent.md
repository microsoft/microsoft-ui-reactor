---
title: "FitParent options"
description: "Options for the FitParent factory, which re-renders size-baked content at its parent's size."
---

**Learn more:** [Layout](/microsoft-ui-reactor/main/guides/layout)

## `FitParentOptions` [#fitparentoptions]

Options for [`FitParent`](/microsoft-ui-reactor/main/reference/factories/layout#fitparent).

```csharp
public sealed record FitParentOptions
```

Namespace: `Microsoft.UI.Reactor`.

### Constructors [#constructors]

#### `FitParentOptions` [#fitparentoptions_1]

```csharp
public FitParentOptions()
```

### Properties [#properties]

#### `Debounce` [#debounce]

Quiet period after the last size change before the content is rebuilt at the new size. Values \<= [`TimeSpan.Zero`](https://learn.microsoft.com/dotnet/api/system.timespan.zero) commit every usable change immediately (no transient scale). Values above 10 seconds are clamped to 10 seconds; nothing throws. Each commit is a root render pass (every `FuncElement` re-renders), so a zero debounce costs one root render per pixel of a window drag.

```csharp
public TimeSpan Debounce  // get, init
```

#### `Default` [#default]

Shared default instance (Debounce 150 ms, ScaleDuringResize true).

```csharp
public static FitParentOptions Default  // get
```

#### `ScaleDuringResize` [#scaleduringresize]

Scale the previously rendered content about its arranged centre while a resize is pending, so it follows the drag until the rebuild lands. When `false`, the old content is shown unscaled, clipped to the host, until the commit.

```csharp
public bool ScaleDuringResize  // get, init
```
