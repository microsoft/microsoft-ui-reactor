---
title: "CommandBindings"
---

Binds a [`Command`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command) to a command-capable control the way `Button(Command)` does. A click runs the command ([`CommandBindings.Invoke`](#invoke)) unless the element has its own click callback ([`CommandBindings.EffectiveCallback`](#effectivecallback)), and [`CommandBindings.BindCommand`](#bindcommand) applies the command's enabled state and its description, accelerator and access key to the control. Controls generated with `[GenerateReactorWrapper]` that derive from [`ButtonBase`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.primitives.buttonbase) use these members, so do hand-written descriptors that want the same behaviour.

Raw `.Set(...)` setters run after every descriptor entry, so an explicit `.Set(b => b.AccessKey = "X")` overrides the command's metadata wherever it appears in the fluent chain.

```csharp
public static class CommandBindings
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Commanding](/microsoft-ui-reactor/0.1.0-preview.19/guides/commanding)

## Methods [#methods]

### `BindCommand` [#bindcommand]

Adds a descriptor entry that applies the element's bound [`Command`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command) to the control with the same semantics as `Button(Command)` (issue #1793):

- [`Control.IsEnabled`](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.control.isenabled) is set to [`Command.IsEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#isenabled) on mount and whenever that value changes. A later `.IsEnabled(...)` modifier is applied after the entry, so like `Button(Command)` it overrides the command when the modifier is set or changes, and removing the modifier resets `IsEnabled` to its default. Don't combine the two: fold extra conditions into [`Command.CanExecute`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#canexecute). When the command is removed, `IsEnabled` goes back to the `.IsEnabled(...)` modifier, or to its default.
- The description becomes the tooltip and UI Automation help text, and the accelerator and access key are applied. They are re-applied only when a rendered command field changes, and cleared when the command is removed. A control mounted without a command keeps its own values.

Click dispatch is not part of this entry: wire the control's click event through [`CommandBindings.EffectiveCallback`](#effectivecallback) and [`CommandBindings.Invoke`](#invoke). Because a modifier can leave the control enabled, check [`Command.IsEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#isenabled) before invoking, as generated wrappers do.

```csharp
public static ControlDescriptor<TElement, TControl> BindCommand<TElement, TControl>(this ControlDescriptor<TElement, TControl> descriptor, Func<TElement, Command?> getCommand, bool applyDescription = true) where TElement : Element where TControl : Control, new()
```

**Parameters**

| Name | Type | Default | Description |
| --- | --- | --- | --- |
| `getCommand` | `Func<TElement, Command?>` |  | Reads the bound command from the element; `null` when none is bound. |
| `applyDescription` | `bool` | `true` | When `false`, the command's description is not applied as a tooltip or help text, and no tooltip is set from the command. Pass `false` when the description is already shown on the control, such as a `SettingsCard` description. |

**Type parameters**

| Name | Description |
| --- | --- |
| `TElement` | The element record type. |
| `TControl` | The command-capable control type. |

**Returns:** `descriptor`, for chaining.

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `descriptor` or `getCommand` is `null`. |

### `EffectiveCallback` [#effectivecallback]

The callback a click dispatches to: `userCallback` (an explicit `OnClick` or toggle handler) when present, otherwise the command's [`Command.Execute`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#execute) or [`Command.ExecuteAsync`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#executeasync), otherwise `null`. A command with neither delegate only carries metadata, so it counts as no callback. Use it as the event subscription gate next to a click handler that calls the user callback when present and [`CommandBindings.Invoke`](#invoke) otherwise, so the gate and the dispatch agree.

```csharp
public static Delegate? EffectiveCallback(Delegate? userCallback, Command? cmd)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `userCallback` | `Delegate?` | The element's own click callback, or `null`. |
| `cmd` | [`Command?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command) | The element's bound command, or `null`. |

**Returns:** The delegate a click runs, or `null` when a click does nothing.

### `Invoke` [#invoke]

Runs [`Command.Execute`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#execute), or starts [`Command.ExecuteAsync`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#executeasync) without awaiting it. A command with neither does nothing. This is what a click on `Button(Command)` runs. It does not check [`Command.IsEnabled`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command#isenabled): a control bound with [`CommandBindings.BindCommand`](#bindcommand) is disabled while the command can't run.

```csharp
public static void Invoke(Command cmd)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `cmd` | [`Command`](/microsoft-ui-reactor/0.1.0-preview.19/reference/input/Command) | The command to run. |

**Exceptions**

| Exception | Condition |
| --- | --- |
| [`ArgumentNullException`](https://learn.microsoft.com/dotnet/api/system.argumentnullexception) | `cmd` is `null`. |
