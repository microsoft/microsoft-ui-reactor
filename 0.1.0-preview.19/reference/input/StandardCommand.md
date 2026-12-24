---
title: "StandardCommand"
---

Factory methods for the 16 standard application commands with pre-filled metadata (label, icon, keyboard accelerator). Each command has sync and async overloads: var cut = StandardCommand.Cut(() =\> CutSelection()); var save = StandardCommand.Save(async () =\> await SaveAsync()); Labels default to English and resolve through [`ReactorStrings`](/microsoft-ui-reactor/0.1.0-preview.19/reference/localization/ReactorStrings) when the command is created, so a `StandardCommand.*` key in `Strings/<locale>/Reactor.resw` translates them. A single command can still be relabeled with `with`: var cut = StandardCommand.Cut(action) with \{ Label = intl.Message(keys.Cut) \};

```csharp
public static class StandardCommand
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Commanding](/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding)

## Methods [#methods]

### `Backward` [#backward]

```csharp
public static Command Backward(Action execute, bool canExecute = true)
public static Command Backward(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Close` [#close]

```csharp
public static Command Close(Action execute, bool canExecute = true)
public static Command Close(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Copy` [#copy]

```csharp
public static Command Copy(Action execute, bool canExecute = true)
public static Command Copy(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Cut` [#cut]

```csharp
public static Command Cut(Action execute, bool canExecute = true)
public static Command Cut(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Delete` [#delete]

```csharp
public static Command Delete(Action execute, bool canExecute = true)
public static Command Delete(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Forward` [#forward]

```csharp
public static Command Forward(Action execute, bool canExecute = true)
public static Command Forward(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Open` [#open]

```csharp
public static Command Open(Action execute, bool canExecute = true)
public static Command Open(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Paste` [#paste]

```csharp
public static Command Paste(Action execute, bool canExecute = true)
public static Command Paste(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Pause` [#pause]

```csharp
public static Command Pause(Action execute, bool canExecute = true)
public static Command Pause(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Play` [#play]

```csharp
public static Command Play(Action execute, bool canExecute = true)
public static Command Play(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Redo` [#redo]

```csharp
public static Command Redo(Action execute, bool canExecute = true)
public static Command Redo(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Save` [#save]

```csharp
public static Command Save(Action execute, bool canExecute = true)
public static Command Save(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `SelectAll` [#selectall]

```csharp
public static Command SelectAll(Action execute, bool canExecute = true)
public static Command SelectAll(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Share` [#share]

```csharp
public static Command Share(Action execute, bool canExecute = true)
public static Command Share(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Stop` [#stop]

```csharp
public static Command Stop(Action execute, bool canExecute = true)
public static Command Stop(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |

### `Undo` [#undo]

```csharp
public static Command Undo(Action execute, bool canExecute = true)
public static Command Undo(Func<Task> executeAsync, bool canExecute = true)
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `execute` | `Action` |  |  |
| `canExecute` | `bool` | `true` |  |
| `executeAsync` | `Func<Task>` |  |  |
