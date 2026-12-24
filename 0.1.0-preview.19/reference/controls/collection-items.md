---
title: "Collection items"
description: "Records and enums for tree, swipe and items view content."
---

**Learn more:** [Collections](/microsoft-ui-reactor/0.1.0-preview.19/controls/collections), [Controls](/microsoft-ui-reactor/0.1.0-preview.19/controls)

## `ItemsViewLayoutKind` [#itemsviewlayoutkind]

```csharp
public enum ItemsViewLayoutKind
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Values [#values]

| Name | Value | Description |
| --- | --- | --- |
| `StackLayout` | `0` |  |
| `LinedFlowLayout` | `1` |  |
| `UniformGridLayout` | `2` |  |

## `SwipeItemData` [#swipeitemdata]

```csharp
public record SwipeItemData(string Text, Action? OnInvoked = null, IconSource? IconSource = null, Brush? Background = null, Brush? Foreground = null, SwipeBehaviorOnInvoked BehaviorOnInvoked = default)
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors]

#### `SwipeItemData` [#swipeitemdata_1]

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

### Properties [#properties]

#### `Background` [#background]

```csharp
public Brush? Background  // get, init
```

#### `BehaviorOnInvoked` [#behavioroninvoked]

```csharp
public SwipeBehaviorOnInvoked BehaviorOnInvoked  // get, init
```

#### `Foreground` [#foreground]

```csharp
public Brush? Foreground  // get, init
```

#### `IconSource` [#iconsource]

```csharp
public IconSource? IconSource  // get, init
```

#### `OnInvoked` [#oninvoked]

```csharp
public Action? OnInvoked  // get, init
```

#### `Text` [#text]

```csharp
public string Text  // get, init
```

## `TemplatedControlKind` [#templatedcontrolkind]

Which WinUI control type a templated list element targets.

```csharp
public enum TemplatedControlKind
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Values [#values_1]

| Name | Value | Description |
| --- | --- | --- |
| `ListView` | `0` |  |
| `GridView` | `1` |  |
| `FlipView` | `2` |  |

## `TreeViewNodeData` [#treeviewnodedata]

One node of a node-mode `TreeView(params TreeViewNodeData[])`. The node shows `Content` as text. For rich per-node visuals, use the typed `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)` overload.

```csharp
public record TreeViewNodeData(string Content, TreeViewNodeData[]? Children = null) : IBindableCustomPropertyImplementation
```

Namespace: `Microsoft.UI.Reactor.Core`.

### Constructors [#constructors_1]

#### `TreeViewNodeData` [#treeviewnodedata_1]

One node of a node-mode `TreeView(params TreeViewNodeData[])`. The node shows `Content` as text. For rich per-node visuals, use the typed `TreeView<T>(items, keySelector, childrenSelector, viewBuilder)` overload.

```csharp
public TreeViewNodeData(string Content, TreeViewNodeData[]? Children = null)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `Content` | `string` |  |  |
| `Children` | [`TreeViewNodeData[]?`](#treeviewnodedata) | `null` |  |

### Properties [#properties_1]

#### `Children` [#children]

```csharp
public TreeViewNodeData[]? Children  // get, init
```

#### `Content` [#content]

```csharp
public string Content  // get, init
```

#### `IsExpanded` [#isexpanded]

```csharp
public bool IsExpanded  // get, init
```
