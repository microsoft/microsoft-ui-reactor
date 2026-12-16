# FitParent options

Options for the FitParent factory, which re-renders size-baked content at its parent's size.

**Learn more:** [Layout](../../layout.md)

## `FitParentOptions`

Options for [`FitParent`](../factories/layout.md#fitparent).

```csharp
public sealed record FitParentOptions
```

Namespace: `Microsoft.UI.Reactor`.

### Constructors

#### `FitParentOptions`

```csharp
public FitParentOptions()
```

### Properties

#### `Debounce`

Quiet period after the last size change before the content is rebuilt at the new size. Values \<= [`TimeSpan.Zero`](https://learn.microsoft.com/dotnet/api/system.timespan.zero) commit every usable change immediately (no transient scale). Values above 10 seconds are clamped to 10 seconds; nothing throws. By default each commit requests a root render. See [`FitParentOptions.ScopedResize`](#scopedresize).

```csharp
public TimeSpan Debounce  // get, init
```

#### `Default`

Shared default instance (Debounce 150 ms, ScaleDuringResize true).

```csharp
public static FitParentOptions Default  // get
```

#### `ScaleDuringResize`

Scale the previously rendered content about its arranged centre while a resize is pending, so it follows the drag until the rebuild lands. When `false`, the old content is shown unscaled, clipped to the host, until the commit.

```csharp
public bool ScaleDuringResize  // get, init
```

#### `ScopedResize`

Allow a size-only commit (including the first usable size) to reuse the last rendered page and rebuild just this FitParent. Defaults to false. The builder must not depend on an ancestor rendering or running effects on each resize. Ordinary updates and resizes batched with other work still use the normal render path.

```csharp
public bool ScopedResize  // get, init
```
