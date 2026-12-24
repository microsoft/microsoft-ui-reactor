---
title: "Column attributes"
description: "Attributes that change how a property shows as a column."
---

**Learn more:** [Data System](/microsoft-ui-reactor/0.1.0-preview.19/controls/data-system)

## `ColumnPinAttribute` [#columnpinattribute]

Pins a column to the left or right edge of a DataGrid.

```csharp
public class ColumnPinAttribute : Attribute
```

Namespace: `Microsoft.UI.Reactor.Data`. Inherits from [`Attribute`](https://learn.microsoft.com/dotnet/api/system.attribute).

### Constructors [#constructors]

#### `ColumnPinAttribute` [#columnpinattribute_1]

Pins a column to the left or right edge of a DataGrid.

```csharp
public ColumnPinAttribute(PinPosition position)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `position` | [`PinPosition`](#pinposition) |  |

### Properties [#properties]

#### `Position` [#position]

```csharp
public PinPosition Position  // get
```

## `ColumnWidthAttribute` [#columnwidthattribute]

Specifies the preferred column width for a property when displayed in a DataGrid.

```csharp
public class ColumnWidthAttribute : Attribute
```

Namespace: `Microsoft.UI.Reactor.Data`. Inherits from [`Attribute`](https://learn.microsoft.com/dotnet/api/system.attribute).

### Constructors [#constructors_1]

#### `ColumnWidthAttribute` [#columnwidthattribute_1]

Specifies the preferred column width for a property when displayed in a DataGrid.

```csharp
public ColumnWidthAttribute(double width)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `width` | `double` |  |

### Properties [#properties_1]

#### `MaxWidth` [#maxwidth]

```csharp
public double MaxWidth  // get, set
```

#### `MinWidth` [#minwidth]

```csharp
public double MinWidth  // get, set
```

#### `Width` [#width]

```csharp
public double Width  // get
```

## `NotFilterableAttribute` [#notfilterableattribute]

Marks a column as not filterable in a DataGrid.

```csharp
public class NotFilterableAttribute : Attribute
```

Namespace: `Microsoft.UI.Reactor.Data`. Inherits from [`Attribute`](https://learn.microsoft.com/dotnet/api/system.attribute).

### Constructors [#constructors_2]

#### `NotFilterableAttribute` [#notfilterableattribute_1]

```csharp
public NotFilterableAttribute()
```

## `NotSortableAttribute` [#notsortableattribute]

Marks a column as not sortable in a DataGrid.

```csharp
public class NotSortableAttribute : Attribute
```

Namespace: `Microsoft.UI.Reactor.Data`. Inherits from [`Attribute`](https://learn.microsoft.com/dotnet/api/system.attribute).

### Constructors [#constructors_3]

#### `NotSortableAttribute` [#notsortableattribute_1]

```csharp
public NotSortableAttribute()
```

## `PinPosition` [#pinposition]

Controls column pinning in data grids.

```csharp
public enum PinPosition
```

Namespace: `Microsoft.UI.Reactor.Data`.

### Values [#values]

| Name | Value | Description |
| --- | --- | --- |
| `None` | `0` |  |
| `Left` | `1` |  |
| `Right` | `2` |  |
