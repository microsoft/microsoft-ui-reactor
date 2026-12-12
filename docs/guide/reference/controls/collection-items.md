# Collection items

Records and enums for tree, swipe and items view content.

**Learn more:** [Collections](../../collections.md), [Controls](../../controls.md)

## `ItemsViewLayoutKind`

```csharp
public enum ItemsViewLayoutKind
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Values

| Name | Value | Description |
| --- | --- | --- |
| `StackLayout` | `0` |  |
| `LinedFlowLayout` | `1` |  |
| `UniformGridLayout` | `2` |  |

## `SwipeItemData`

```csharp
public record SwipeItemData(string Text, Action? OnInvoked = null, IconSource? IconSource = null, Brush? Background = null, Brush? Foreground = null, SwipeBehaviorOnInvoked BehaviorOnInvoked = default)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors

#### `SwipeItemData`

```csharp
public SwipeItemData(string Text, Action? OnInvoked = null, IconSource? IconSource = null, Brush? Background = null, Brush? Foreground = null, SwipeBehaviorOnInvoked BehaviorOnInvoked = default)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Text` | `string` |  |  |
| `OnInvoked` | `Action?` | `null` |  |
| `IconSource` | `IconSource?` | `null` |  |
| `Background` | `Brush?` | `null` |  |
| `Foreground` | `Brush?` | `null` |  |
| `BehaviorOnInvoked` | `SwipeBehaviorOnInvoked` | `default` |  |

### Properties

#### `Background`

```csharp
public Brush? Background  // get, init
```

#### `BehaviorOnInvoked`

```csharp
public SwipeBehaviorOnInvoked BehaviorOnInvoked  // get, init
```

#### `Foreground`

```csharp
public Brush? Foreground  // get, init
```

#### `IconSource`

```csharp
public IconSource? IconSource  // get, init
```

#### `OnInvoked`

```csharp
public Action? OnInvoked  // get, init
```

#### `Text`

```csharp
public string Text  // get, init
```

## `TemplatedControlKind`

Which WinUI control type a templated list element targets.

```csharp
public enum TemplatedControlKind
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Values

| Name | Value | Description |
| --- | --- | --- |
| `ListView` | `0` |  |
| `GridView` | `1` |  |
| `FlipView` | `2` |  |

## `TreeViewNodeData`

One node of a node-mode `TreeView(params TreeViewNodeData[])`. The node shows `Content` as text. For rich per-node visuals, use the typed `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)` overload.

```csharp
public record TreeViewNodeData(string Content, TreeViewNodeData[]? Children = null) : IBindableCustomPropertyImplementation
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors

#### `TreeViewNodeData`

One node of a node-mode `TreeView(params TreeViewNodeData[])`. The node shows `Content` as text. For rich per-node visuals, use the typed `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)` overload.

```csharp
public TreeViewNodeData(string Content, TreeViewNodeData[]? Children = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Content` | `string` |  |  |
| `Children` | [`TreeViewNodeData[]?`](#treeviewnodedata) | `null` |  |

### Properties

#### `Children`

```csharp
public TreeViewNodeData[]? Children  // get, init
```

#### `Content`

```csharp
public string Content  // get, init
```

#### `IsExpanded`

```csharp
public bool IsExpanded  // get, init
```
