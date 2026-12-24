---
title: "Sort and filter descriptors"
description: "Requests, sort, filter and field descriptors that data sources receive."
---

**Learn more:** [Data System](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system)

## `DataRequest` [#datarequest]

Describes a data fetch request with paging, sorting, filtering, and search.

```csharp
public record DataRequest
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Constructors [#constructors]

#### `DataRequest` [#datarequest_1]

```csharp
public DataRequest()
```

### Properties [#properties]

#### `ContinuationToken` [#continuationtoken]

Token for fetching the next page. Null for the first page.

```csharp
public string? ContinuationToken  // get, init
```

#### `Culture` [#culture]

Culture for text search, the string filters and string sorts, or null to let the source decide ([`ListDataSource<T>`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/ListDataSource) then reads [`CultureInfo.CurrentCulture`](https://learn.microsoft.com/dotnet/api/system.globalization.cultureinfo.currentculture) for each page). Set it once when a query starts so all of its pages, including ones a cache refetches later, share one order and one set of matches. The DataGrid sets it to the current culture.

```csharp
public CultureInfo? Culture  // get, init
```

#### `Filters` [#filters]

Filter operations to apply (AND-ed together).

```csharp
public IReadOnlyList<FilterDescriptor>? Filters  // get, init
```

#### `PageSize` [#pagesize]

Number of items per page. Default 50.

```csharp
public int PageSize  // get, init
```

#### `SearchQuery` [#searchquery]

Free-text search query.

```csharp
public string? SearchQuery  // get, init
```

#### `Select` [#select]

Fields to include in the result (projection). Null = all fields.

```csharp
public IReadOnlyList<string>? Select  // get, init
```

#### `Sort` [#sort]

Sort operations to apply.

```csharp
public IReadOnlyList<SortDescriptor>? Sort  // get, init
```

## `FieldDescriptor` [#fielddescriptor]

Describes a single field within a decomposed type. Unified descriptor used by PropertyGrid, DataGrid, and FormField.

```csharp
public record FieldDescriptor
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Constructors [#constructors_1]

#### `FieldDescriptor` [#fielddescriptor_1]

```csharp
public FieldDescriptor()
```

### Properties [#properties_1]

#### `AsyncValidators` [#asyncvalidators]

Asynchronous validators for this field.

```csharp
public IReadOnlyList<IAsyncValidator>? AsyncValidators  // get, init
```

#### `Category` [#category]

Category for grouping. Null = default/uncategorized.

```csharp
public string? Category  // get, init
```

#### `CellRenderer` [#cellrenderer]

Custom cell renderer for grid display.

```csharp
public Func<object, Element>? CellRenderer  // get, init
```

#### `Description` [#description]

Help text shown as tooltip or description.

```csharp
public string? Description  // get, init
```

#### `DisplayName` [#displayname]

Display label shown in grids and form fields.

```csharp
public string? DisplayName  // get, init
```

#### `Editor` [#editor]

Custom editor factory for this specific field. Takes (value, onChange) and returns an Element.

```csharp
public Func<object, Action<object>, Element>? Editor  // get, init
```

#### `FieldType` [#fieldtype]

The CLR type of this field's value.

```csharp
public required Type FieldType  // get, init
```

#### `Filterable` [#filterable]

Whether this column can be filtered. Default true.

```csharp
public bool Filterable  // get, init
```

#### `Flex` [#flex]

Flex grow factor for column sizing.

```csharp
public double? Flex  // get, init
```

#### `FormatValue` [#formatvalue]

Custom value formatter for grid display.

```csharp
public Func<object?, string>? FormatValue  // get, init
```

#### `GetValue` [#getvalue]

Gets the current value from the owner object.

```csharp
public required Func<object, object?> GetValue  // get, init
```

#### `IsReadOnly` [#isreadonly]

Whether this field is read-only in editors.

```csharp
public bool IsReadOnly  // get, init
```

#### `MaxWidth` [#maxwidth]

Maximum column width in pixels.

```csharp
public double? MaxWidth  // get, init
```

#### `MinWidth` [#minwidth]

Minimum column width in pixels.

```csharp
public double? MinWidth  // get, init
```

#### `Name` [#name]

Field name (used as key in accessors and Compose dictionary).

```csharp
public required string Name  // get, init
```

#### `Order` [#order]

Declaration order for stable sorting.

```csharp
public int Order  // get, init
```

#### `Pin` [#pin]

Pin position for fixed columns.

```csharp
public PinPosition Pin  // get, init
```

#### `SetValue` [#setvalue]

Sets the value on the owner object and returns the (possibly new) owner. For mutable properties: mutates in place and returns the same reference. For immutable properties: constructs a new object and returns it. Null for truly read-only fields (no setter, no constructor match).

```csharp
public Func<object, object?, object>? SetValue  // get, init
```

#### `Sortable` [#sortable]

Whether this column can be sorted. Default true.

```csharp
public bool Sortable  // get, init
```

#### `Validators` [#validators]

Synchronous validators for this field.

```csharp
public IReadOnlyList<IValidator>? Validators  // get, init
```

#### `Width` [#width]

Preferred column width in pixels.

```csharp
public double? Width  // get, init
```

## `FilterDescriptor` [#filterdescriptor]

Describes a filter operation on a field.

```csharp
public record FilterDescriptor(string Field, FilterOperator Operator, object? Value = null, object? ValueTo = null)
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Constructors [#constructors_2]

#### `FilterDescriptor` [#filterdescriptor_1]

Describes a filter operation on a field.

```csharp
public FilterDescriptor(string Field, FilterOperator Operator, object? Value = null, object? ValueTo = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Field` | `string` |  |  |
| `Operator` | [`FilterOperator`](#filteroperator) |  |  |
| `Value` | `object?` | `null` |  |
| `ValueTo` | `object?` | `null` |  |

### Properties [#properties_2]

#### `Field` [#field]

```csharp
public string Field  // get, init
```

#### `Operator` [#operator]

```csharp
public FilterOperator Operator  // get, init
```

#### `Value` [#value]

```csharp
public object? Value  // get, init
```

#### `ValueTo` [#valueto]

```csharp
public object? ValueTo  // get, init
```

## `FilterOperator` [#filteroperator]

Filter operators for data queries.

```csharp
public enum FilterOperator
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Values [#values]

| Name | Value | Description |
| --- | --- | --- |
| `Equals` | `0` | Returns whether this object equals another object. |
| `NotEquals` | `1` |  |
| `Contains` | `2` |  |
| `StartsWith` | `3` |  |
| `EndsWith` | `4` |  |
| `GreaterThan` | `5` |  |
| `GreaterThanOrEqual` | `6` |  |
| `LessThan` | `7` |  |
| `LessThanOrEqual` | `8` |  |
| `Between` | `9` |  |
| `In` | `10` |  |
| `IsNull` | `11` |  |
| `IsNotNull` | `12` |  |

## `RowKey` [#rowkey]

A strongly-typed key for identifying rows in a data source.

```csharp
public readonly record struct RowKey(string Value)
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Constructors [#constructors_3]

#### `RowKey` [#rowkey_1]

A strongly-typed key for identifying rows in a data source.

```csharp
public RowKey(string Value)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `Value` | `string` |  |

### Properties [#properties_3]

#### `Value` [#value_1]

```csharp
public string Value  // get, init
```

### Operators [#operators]

#### `op_Implicit` [#op_implicit]

```csharp
public static implicit operator RowKey(Guid value)
public static implicit operator RowKey(int value)
public static implicit operator RowKey(string value)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `value` | `Guid` or `int` or `string` |  |

## `SortDescriptor` [#sortdescriptor]

Describes a sort operation on a field.

```csharp
public record SortDescriptor(string Field, SortDirection Direction = SortDirection.Ascending)
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Constructors [#constructors_4]

#### `SortDescriptor` [#sortdescriptor_1]

Describes a sort operation on a field.

```csharp
public SortDescriptor(string Field, SortDirection Direction = SortDirection.Ascending)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Field` | `string` |  |  |
| `Direction` | [`SortDirection`](#sortdirection) | `SortDirection.Ascending` |  |

### Properties [#properties_4]

#### `Direction` [#direction]

```csharp
public SortDirection Direction  // get, init
```

#### `Field` [#field_1]

```csharp
public string Field  // get, init
```

## `SortDirection` [#sortdirection]

Sort direction for data queries.

```csharp
public enum SortDirection
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Values [#values_1]

| Name | Value | Description |
| --- | --- | --- |
| `Ascending` | `0` |  |
| `Descending` | `1` |  |
