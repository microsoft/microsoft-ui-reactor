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

Quiet period after the last size change before the content is rebuilt at the new size. Values \<= [`TimeSpan.Zero`](https://learn.microsoft.com/dotnet/api/system.timespan.zero) commit every usable change immediately (no transient scale). Values above 10 seconds are clamped to 10 seconds; nothing throws. To follow a drag at a bounded cost, keep a positive debounce and set [`FitParentOptions.Throttle`](#throttle). By default each commit requests a root render. See [`FitParentOptions.ScopedResize`](#scopedresize).

```csharp
public TimeSpan Debounce  // get, init
```

#### `Default` [#default]

Shared default instance (Debounce 150 ms, Throttle off, ScaleDuringResize true, ScopedResize false).

```csharp
public static FitParentOptions Default  // get
```

#### `ScaleDuringResize` [#scaleduringresize]

Scale the previously rendered content about its arranged centre while a resize is pending, so it follows the drag until the rebuild lands. When `false`, the old content is shown unscaled, clipped to the host, until the commit.

```csharp
public bool ScaleDuringResize  // get, init
```

#### `ScopedResize` [#scopedresize]

Allow a size-only commit (including the first usable size) to reuse the last rendered page and rebuild just this FitParent. Defaults to false. The builder must not depend on an ancestor rendering or running effects on each resize. Ordinary updates and resizes batched with other work still use the normal render path.

```csharp
public bool ScopedResize  // get, init
```

#### `Throttle` [#throttle]

Longest the content waits for a rebuild during a continuous resize. While the committed size lags the host, the content is rebuilt at the latest size about once per [`FitParentOptions.Throttle`](#throttle), counted from when the resize started or the previous rebuild finished, even if the size never settles for [`FitParentOptions.Debounce`](#debounce). [`TimeSpan.Zero`](https://learn.microsoft.com/dotnet/api/system.timespan.zero) (the default) turns it off, so a resize rebuilds only once it settles. Clamped to `[0, 10 s]`; nothing throws. It needs a positive [`FitParentOptions.Debounce`](#debounce): with a zero debounce every change already commits, so it is ignored. A throttle longer than the debounce only matters for a drag that never pauses for the debounce. A 100 ms throttle allows about ten rebuilds per second of continuous dragging, even with [`FitParentOptions.ScopedResize`](#scopedresize).

```csharp
public TimeSpan Throttle  // get, init
```
