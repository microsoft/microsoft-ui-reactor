---
title: "RenderContext"
description: "Passed to function components and provides access to hooks. Each component instance gets its own RenderContext which tracks hook call order."
---

```csharp
public sealed class RenderContext
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Components](/microsoft-ui-reactor/latest/guides/components), [Hooks](/microsoft-ui-reactor/latest/guides/hooks)

## Constructors [#constructors]

### `RenderContext` [#rendercontext_1]

```csharp
public RenderContext()
```

## Methods [#methods]

### `PickFileAsync` [#pickfileasync]

Opens a single-file picker owned by this component's window.

```csharp
public Task<PickFileResult?> PickFileAsync(FilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FilePickerOptions`](/microsoft-ui-reactor/latest/reference/hosting/file-pickers#filepickeroptions) |  |

**Remarks**

Not a hook: call from a UI-thread event handler, not during Render. The owner is the window whose host renders this component (for ReactorHostControl, the window it is loaded in). Throws [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception) once the component unmounts, its window closes or its host is disposed, or while its ReactorHostControl is not loaded. Cancellation returns null.

### `PickFolderAsync` [#pickfolderasync]

Opens a single-folder picker owned by this component's window.

```csharp
public Task<PickFolderResult?> PickFolderAsync(FolderPickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FolderPickerOptions`](/microsoft-ui-reactor/latest/reference/hosting/file-pickers#folderpickeroptions) |  |

**Remarks**

Not a hook: call from a UI-thread event handler, not during Render. The owner is the window whose host renders this component (for ReactorHostControl, the window it is loaded in). Throws [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception) once the component unmounts, its window closes or its host is disposed, or while its ReactorHostControl is not loaded. Cancellation returns null.

### `PickMultipleFilesAsync` [#pickmultiplefilesasync]

Opens a multiple-file picker owned by this component's window.

```csharp
public Task<IReadOnlyList<PickFileResult>> PickMultipleFilesAsync(FilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FilePickerOptions`](/microsoft-ui-reactor/latest/reference/hosting/file-pickers#filepickeroptions) |  |

**Remarks**

Not a hook: call from a UI-thread event handler, not during Render. The owner is the window whose host renders this component (for ReactorHostControl, the window it is loaded in). Throws [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception) once the component unmounts, its window closes or its host is disposed, or while its ReactorHostControl is not loaded. Cancellation returns an empty list.

### `PickMultipleFoldersAsync` [#pickmultiplefoldersasync]

Opens a multiple-folder picker owned by this component's window.

```csharp
public Task<IReadOnlyList<PickFolderResult>> PickMultipleFoldersAsync(FolderPickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FolderPickerOptions`](/microsoft-ui-reactor/latest/reference/hosting/file-pickers#folderpickeroptions) |  |

**Remarks**

Not a hook: call from a UI-thread event handler, not during Render. The owner is the window whose host renders this component (for ReactorHostControl, the window it is loaded in). Throws [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception) once the component unmounts, its window closes or its host is disposed, or while its ReactorHostControl is not loaded. Cancellation returns an empty list.

### `PickSaveFileAsync` [#picksavefileasync]

Opens a save-file picker owned by this component's window.

```csharp
public Task<PickFileResult?> PickSaveFileAsync(SaveFilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`SaveFilePickerOptions`](/microsoft-ui-reactor/latest/reference/hosting/file-pickers#savefilepickeroptions) |  |

**Remarks**

Not a hook: call from a UI-thread event handler, not during Render. The owner is the window whose host renders this component (for ReactorHostControl, the window it is loaded in). Throws [`InvalidOperationException`](https://learn.microsoft.com/dotnet/api/system.invalidoperationexception) once the component unmounts, its window closes or its host is disposed, or while its ReactorHostControl is not loaded. Cancellation returns null. Selecting a target does not create or write the file; that is the caller's responsibility.

## Hooks [#hooks]

- [`UseAnimatedValue`](/microsoft-ui-reactor/latest/reference/hooks/UseAnimatedValue)
- [`UseBreakpoint`](/microsoft-ui-reactor/latest/reference/hooks/UseBreakpoint)
- [`UseCallback`](/microsoft-ui-reactor/latest/reference/hooks/UseCallback)
- [`UseClosingGuard`](/microsoft-ui-reactor/latest/reference/hooks/UseClosingGuard)
- [`UseCollection`](/microsoft-ui-reactor/latest/reference/hooks/UseCollection)
- [`UseColorScheme`](/microsoft-ui-reactor/latest/reference/hooks/UseColorScheme)
- [`UseCommand`](/microsoft-ui-reactor/latest/reference/hooks/UseCommand)
- [`UseContext`](/microsoft-ui-reactor/latest/reference/hooks/UseContext)
- [`UseDisplays`](/microsoft-ui-reactor/latest/reference/hooks/UseDisplays)
- [`UseDpi`](/microsoft-ui-reactor/latest/reference/hooks/UseDpi)
- [`UseEffect`](/microsoft-ui-reactor/latest/reference/hooks/UseEffect)
- [`UseExternalStore`](/microsoft-ui-reactor/latest/reference/hooks/UseExternalStore)
- [`UseHighContrast`](/microsoft-ui-reactor/latest/reference/hooks/UseHighContrast)
- [`UseHighContrastScheme`](/microsoft-ui-reactor/latest/reference/hooks/UseHighContrastScheme)
- [`UseIntl`](/microsoft-ui-reactor/latest/reference/hooks/UseIntl)
- [`UseIsActive`](/microsoft-ui-reactor/latest/reference/hooks/UseIsActive)
- [`UseIsCovered`](/microsoft-ui-reactor/latest/reference/hooks/UseIsCovered)
- [`UseIsDarkTheme`](/microsoft-ui-reactor/latest/reference/hooks/UseIsDarkTheme)
- [`UseMemo`](/microsoft-ui-reactor/latest/reference/hooks/UseMemo)
- [`UseNavigation`](/microsoft-ui-reactor/latest/reference/hooks/UseNavigation)
- [`UseNavigationLifecycle`](/microsoft-ui-reactor/latest/reference/hooks/UseNavigationLifecycle)
- [`UseObservable`](/microsoft-ui-reactor/latest/reference/hooks/UseObservable)
- [`UseObservableProperty`](/microsoft-ui-reactor/latest/reference/hooks/UseObservableProperty)
- [`UseObservableTree`](/microsoft-ui-reactor/latest/reference/hooks/UseObservableTree)
- [`UseOpenWindow`](/microsoft-ui-reactor/latest/reference/hooks/UseOpenWindow)
- [`UsePersisted`](/microsoft-ui-reactor/latest/reference/hooks/UsePersisted)
- [`UseReducedMotion`](/microsoft-ui-reactor/latest/reference/hooks/UseReducedMotion)
- [`UseReducer`](/microsoft-ui-reactor/latest/reference/hooks/UseReducer)
- [`UseRef`](/microsoft-ui-reactor/latest/reference/hooks/UseRef)
- [`UseState`](/microsoft-ui-reactor/latest/reference/hooks/UseState)
- [`UseSystemBackButton`](/microsoft-ui-reactor/latest/reference/hooks/UseSystemBackButton)
- [`UseTrayIcon`](/microsoft-ui-reactor/latest/reference/hooks/UseTrayIcon)
- [`UseWindow`](/microsoft-ui-reactor/latest/reference/hooks/UseWindow)
- [`UseWindowAspectRatio`](/microsoft-ui-reactor/latest/reference/hooks/UseWindowAspectRatio)
- [`UseWindowDragMove`](/microsoft-ui-reactor/latest/reference/hooks/UseWindowDragMove)
- [`UseWindowPosition`](/microsoft-ui-reactor/latest/reference/hooks/UseWindowPosition)
- [`UseWindowSize`](/microsoft-ui-reactor/latest/reference/hooks/UseWindowSize)
- [`UseWindowState`](/microsoft-ui-reactor/latest/reference/hooks/UseWindowState)
