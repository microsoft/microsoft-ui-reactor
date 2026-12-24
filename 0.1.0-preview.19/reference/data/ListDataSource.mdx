---
title: "ListDataSource<T>"
sidebar:
  label: "ListDataSource"
---

In-memory data source backed by a list. Supports client-side sorting, filtering, text search, paging, and CRUD mutations. Text search, the `Contains`/`StartsWith`/`EndsWith` filters and string sorts follow [`DataRequest.Culture`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors#culture), or [`CultureInfo.CurrentCulture`](https://learn.microsoft.com/dotnet/api/system.globalization.cultureinfo.currentculture) on the thread that calls [`ListDataSource.GetPageAsync`](#getpageasync) when the request doesn't set one: matching is case-insensitive by the culture's casing rules and treats canonically equivalent text as equal, and strings sort in the culture's collation order. Set [`DataRequest.Culture`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors#culture) when paging so every page of a query shares one order (the DataGrid does). Windows sets that culture from the user's region and language settings; `LocaleProvider` does not change it, so an app that switches language in-app sets `CultureInfo.CurrentCulture` and `CultureInfo.DefaultThreadCurrentCulture` itself. `Equals`, `NotEquals` and `In` stay exact.

```csharp
public class ListDataSource<T> : IDataSource<T>, IMutableDataSource<T>
```

Namespace: `Microsoft.UI.Reactor.Data.Providers`.

**Learn more:** [Data System](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system)

## Constructors [#constructors]

### `ListDataSource` [#listdatasource]

#### `ListDataSource(IEnumerable<T>, Func<T, RowKey>)` [#listdatasourceienumerablet-funct-rowkey]

```csharp
public ListDataSource(IEnumerable<T> items, Func<T, RowKey> getRowKey)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `items` | `IEnumerable<T>` |  |
| `getRowKey` | `Func<T, RowKey>` |  |

#### `ListDataSource(List<T>, Func<T, RowKey>, bool)` [#listdatasourcelistt-funct-rowkey-bool]

For subclasses that manage their own item list.

```csharp
protected ListDataSource(List<T> items, Func<T, RowKey> getRowKey, bool directReference)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `items` | `List<T>` |  |
| `getRowKey` | `Func<T, RowKey>` |  |
| `directReference` | `bool` |  |

## Properties [#properties]

### `Capabilities` [#capabilities]

```csharp
public DataSourceCapabilities Capabilities  // get
```

### `Items` [#items]

Direct access to the backing list for subclasses.

```csharp
protected List<T> Items  // get
```

## Methods [#methods]

### `CreateAsync` [#createasync]

```csharp
public Task<T> CreateAsync(T item, CancellationToken cancellationToken = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `item` | `T` |  |  |
| `cancellationToken` | `CancellationToken` | `default` |  |

### `DeleteAsync` [#deleteasync]

```csharp
public Task DeleteAsync(RowKey key, CancellationToken cancellationToken = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `key` | [`RowKey`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors#rowkey) |  |  |
| `cancellationToken` | `CancellationToken` | `default` |  |

### `GetPageAsync` [#getpageasync]

```csharp
public Task<DataPage<T>> GetPageAsync(DataRequest request, CancellationToken cancellationToken = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `request` | [`DataRequest`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors#datarequest) |  |  |
| `cancellationToken` | `CancellationToken` | `default` |  |

### `GetRowKey` [#getrowkey]

```csharp
public RowKey GetRowKey(T item)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `item` | `T` |  |

### `UpdateAsync` [#updateasync]

```csharp
public Task<T> UpdateAsync(RowKey key, T item, CancellationToken cancellationToken = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `key` | [`RowKey`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/descriptors#rowkey) |  |  |
| `item` | `T` |  |  |
| `cancellationToken` | `CancellationToken` | `default` |  |
