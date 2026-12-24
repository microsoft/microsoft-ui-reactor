---
title: "Paging"
description: "Types for infinite and paged resources."
---

**Learn more:** [Async Resources](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources), [Data System](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system)

## `DataPage<T>` [#datapaget]

A page of data from a data source.

```csharp
public record DataPage<T>(IReadOnlyList<T> Items, string? ContinuationToken = null, int? TotalCount = null)
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Type parameters [#type-parameters]

| Name | Description |
| --- | --- |
| `T` | The item type. |

### Constructors [#constructors]

#### `DataPage` [#datapage]

A page of data from a data source.

```csharp
public DataPage(IReadOnlyList<T> Items, string? ContinuationToken = null, int? TotalCount = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Items` | `IReadOnlyList<T>` |  | The items in this page. |
| `ContinuationToken` | `string?` | `null` | Token for fetching the next page. Null means this is the last page. |
| `TotalCount` | `int?` | `null` | Total number of items matching the current filters (if the source supports counting). Null if the source doesn't support server-side counting. |

**Type parameters**

| Name | Description |
| --- | --- |
| `T` | The item type. |

### Properties [#properties]

#### `ContinuationToken` [#continuationtoken]

Token for fetching the next page. Null means this is the last page.

```csharp
public string? ContinuationToken  // get, init
```

#### `Items` [#items]

The items in this page.

```csharp
public IReadOnlyList<T> Items  // get, init
```

#### `TotalCount` [#totalcount]

Total number of items matching the current filters (if the source supports counting). Null if the source doesn't support server-side counting.

```csharp
public int? TotalCount  // get, init
```

## `InfiniteResource<TItem>` [#infiniteresourcetitem]

Pull-model paginated result view. Each call-site of `UseInfiniteResource` owns a single [`InfiniteResource<TItem>`](#infiniteresourcetitem); virtualized controls call [`InfiniteResource.ItemAt`](#itemat) / [`InfiniteResource.EnsureRange`](#ensurerange) per row to drive fetches, and render `null` slots as placeholders.

```csharp
public sealed class InfiniteResource<TItem>
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Remarks [#remarks]

All mutating methods are UI-thread-affined. Internally the implementation shares a lock for structural mutations (page table, cursor, load state). Callers should not enumerate [`InfiniteResource.Items`](#items_1) from a background thread.

### Properties [#properties_1]

#### `EstimatedRemaining` [#estimatedremaining]

Approximate number of items not yet loaded. 0 once [`InfiniteResource.HasMore`](#hasmore) is false.

```csharp
public int EstimatedRemaining  // get
```

#### `HasMore` [#hasmore]

True iff the server has not yet reported `NextCursor == null`.

```csharp
public bool HasMore  // get
```

#### `Items` [#items_1]

Flat, virtualized view. Indices beyond loaded content are either null-placeholders (in-flight or about-to-fetch) or, past the known end, not returned.

```csharp
public IReadOnlyList<TItem?> Items  // get
```

#### `LoadState` [#loadstate]

Current load state — updated on every fetch lifecycle event.

```csharp
public LoadState LoadState  // get
```

#### `TotalCount` [#totalcount_1]

Total items as reported by the server, or null when unknown.

```csharp
public int? TotalCount  // get
```

### Methods [#methods]

#### `EnsureRange` [#ensurerange]

Eagerly ensures every page covering `[firstIndex, lastIndex]` is loaded (or in-flight). Dedups against existing in-flight fetches.

```csharp
public void EnsureRange(int firstIndex, int lastIndex)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `firstIndex` | `int` |  |
| `lastIndex` | `int` |  |

#### `FetchNext` [#fetchnext]

Fetches the next page using the last-known cursor. No-op if load-state is not [`LoadState.Idle`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/async-values#loadstateidle) or if [`InfiniteResource.HasMore`](#hasmore) is false.

```csharp
public void FetchNext()
```

#### `ItemAt` [#itemat]

Returns the item at `index` or null when the slot is in-flight / unloaded. Triggers a coalesced fetch when the slot's page is not yet requested, unless the index is past the known end.

```csharp
public TItem? ItemAt(int index)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `index` | `int` |  |

#### `Refresh` [#refresh]

Invalidate all cached pages and refetch from page 1. Preserves the current [`InfiniteResource.TotalCount`](#totalcount_1) — consumers that want to snapshot scroll state should do so inside their [`LoadState.Loading`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/async-values#loadstateloading) render.

```csharp
public void Refresh()
```

#### `Retry` [#retry]

Retry the most recent failed page fetch. No-op if the current load-state is not [`LoadState.Error`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/async-values#loadstateerror).

```csharp
public void Retry()
```

## `InfiniteResourceOptions` [#infiniteresourceoptions]

Tuning for `UseInfiniteResource`. Defaults: 50 items per page, no LRU cap (keeps every loaded page), 5-minute `CacheTime`, 0 `StaleTime`.

```csharp
public sealed record InfiniteResourceOptions(int PageSize = 50, int? MaxLoadedPages = null, TimeSpan? StaleTime = null, TimeSpan? CacheTime = null, string? CacheKeyPrefix = null)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_1]

#### `InfiniteResourceOptions` [#infiniteresourceoptions_1]

Tuning for `UseInfiniteResource`. Defaults: 50 items per page, no LRU cap (keeps every loaded page), 5-minute `CacheTime`, 0 `StaleTime`.

```csharp
public InfiniteResourceOptions(int PageSize = 50, int? MaxLoadedPages = null, TimeSpan? StaleTime = null, TimeSpan? CacheTime = null, string? CacheKeyPrefix = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `PageSize` | `int` | `50` | Number of items per page. |
| `MaxLoadedPages` | `int?` | `null` | Maximum retained pages; null keeps all loaded pages. |
| `StaleTime` | `TimeSpan?` | `null` | Stale-time setting; null uses zero. |
| `CacheTime` | `TimeSpan?` | `null` | Retention after the last subscriber leaves; null uses five minutes. |
| `CacheKeyPrefix` | `string?` | `null` | Overrides the prefix for page cache keys; null uses a prefix unique to this hook. Page keys still include the dependency hash, initial page size, and page index. Changing deps cancels in-flight page requests, resets the page set, and loads the first page for the new deps, even if the prefix is unchanged. |

### Properties [#properties_2]

#### `CacheKeyPrefix` [#cachekeyprefix]

Overrides the prefix for page cache keys; null uses a prefix unique to this hook. Page keys still include the dependency hash, initial page size, and page index. Changing deps cancels in-flight page requests, resets the page set, and loads the first page for the new deps, even if the prefix is unchanged.

```csharp
public string? CacheKeyPrefix  // get, init
```

#### `CacheTime` [#cachetime]

Retention after the last subscriber leaves; null uses five minutes.

```csharp
public TimeSpan? CacheTime  // get, init
```

#### `MaxLoadedPages` [#maxloadedpages]

Maximum retained pages; null keeps all loaded pages.

```csharp
public int? MaxLoadedPages  // get, init
```

#### `PageSize` [#pagesize]

Number of items per page.

```csharp
public int PageSize  // get, init
```

#### `StaleTime` [#staletime]

Stale-time setting; null uses zero.

```csharp
public TimeSpan? StaleTime  // get, init
```

### Fields [#fields]

#### `Default` [#default]

```csharp
public static readonly InfiniteResourceOptions Default
```

## `Page<TItem, TCursor>` [#pagetitem-tcursor]

One page of paginated results, as returned by a `UseInfiniteResource` fetcher.

```csharp
public sealed record Page<TItem, TCursor>(IReadOnlyList<TItem> Items, TCursor? NextCursor, int? TotalCount = null)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_2]

#### `Page` [#page]

One page of paginated results, as returned by a `UseInfiniteResource` fetcher.

```csharp
public Page(IReadOnlyList<TItem> Items, TCursor? NextCursor, int? TotalCount = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Items` | `IReadOnlyList<TItem>` |  | The page payload. |
| `NextCursor` | `TCursor?` |  | Cursor for the next page; null signals the end of the list. |
| `TotalCount` | `int?` | `null` | Server-reported total (when known); enables stable virtualization. |

### Properties [#properties_3]

#### `Items` [#items_2]

The page payload.

```csharp
public IReadOnlyList<TItem> Items  // get, init
```

#### `NextCursor` [#nextcursor]

Cursor for the next page; null signals the end of the list.

```csharp
public TCursor? NextCursor  // get, init
```

#### `TotalCount` [#totalcount_2]

Server-reported total (when known); enables stable virtualization.

```csharp
public int? TotalCount  // get, init
```
