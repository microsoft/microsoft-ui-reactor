---
title: "Component"
description: "Base class for stateful components (like React class components, but using hooks). Components hold a RenderContext that tracks their hook state across re-renders."
---

```csharp
public abstract class Component
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Components](/microsoft-ui-reactor/0.1.0-preview.19/guides/components)

## Constructors [#constructors]

### `Component` [#component_1]

```csharp
protected Component()
```

## Methods [#methods]

### `PickFileAsync` [#pickfileasync]

Opens a single-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.

```csharp
protected Task<PickFileResult?> PickFileAsync(FilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FilePickerOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers#filepickeroptions) |  |

### `PickFolderAsync` [#pickfolderasync]

Opens a single-folder picker owned by this component's window. Not a hook: call from a UI-thread event handler.

```csharp
protected Task<PickFolderResult?> PickFolderAsync(FolderPickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FolderPickerOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers#folderpickeroptions) |  |

### `PickMultipleFilesAsync` [#pickmultiplefilesasync]

Opens a multiple-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.

```csharp
protected Task<IReadOnlyList<PickFileResult>> PickMultipleFilesAsync(FilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FilePickerOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers#filepickeroptions) |  |

### `PickMultipleFoldersAsync` [#pickmultiplefoldersasync]

Opens a multiple-folder picker owned by this component's window. Not a hook: call from a UI-thread event handler.

```csharp
protected Task<IReadOnlyList<PickFolderResult>> PickMultipleFoldersAsync(FolderPickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`FolderPickerOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers#folderpickeroptions) |  |

### `PickSaveFileAsync` [#picksavefileasync]

Opens a save-file picker owned by this component's window. Not a hook: call from a UI-thread event handler.

```csharp
protected Task<PickFileResult?> PickSaveFileAsync(SaveFilePickerOptions options)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `options` | [`SaveFilePickerOptions`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/file-pickers#savefilepickeroptions) |  |

### `Render` [#render]

Override to describe the UI. Use UseState, UseEffect, etc. from the context. Must call hooks in the same order every render.

```csharp
public abstract Element Render()
```

### `ShouldUpdate` [#shouldupdate]

Controls whether this propless component should re-render when its parent re-renders. Default: false — propless components only re-render from their own state changes or context changes. Override and return true to re-render whenever the parent re-renders and creates this component's element again; an element instance the parent hands back unchanged (cached, or a pass the parent itself skipped) re-renders it only when a context it reads changed, whatever this returns. Overriding it is rarely needed: context reads through UseContext are already tracked, and other data the component shows belongs in state, a context or an observable. A [`Component<TProps>`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Component-1) never calls this overload; it uses `ShouldUpdate(oldProps, newProps)`.

```csharp
protected virtual bool ShouldUpdate()
```

## Hooks [#hooks]

- [`UseAnimatedValue`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnimatedValue)
- [`UseAnnounce`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseAnnounce)
- [`UseBreakpoint`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseBreakpoint)
- [`UseCallback`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCallback)
- [`UseClosingGuard`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseClosingGuard)
- [`UseCollection`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCollection)
- [`UseColorScheme`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseColorScheme)
- [`UseCommand`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseCommand)
- [`UseContext`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseContext)
- [`UseDataSource`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDataSource)
- [`UseDisplays`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDisplays)
- [`UseDpi`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseDpi)
- [`UseEffect`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseEffect)
- [`UseExternalStore`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseExternalStore)
- [`UseHighContrast`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrast)
- [`UseHighContrastScheme`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseHighContrastScheme)
- [`UseInfiniteResource`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseInfiniteResource)
- [`UseIntl`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIntl)
- [`UseIsActive`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsActive)
- [`UseIsCovered`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsCovered)
- [`UseIsDarkTheme`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseIsDarkTheme)
- [`UseMemo`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMemo)
- [`UseMutation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseMutation)
- [`UseNavigation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigation)
- [`UseNavigationLifecycle`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseNavigationLifecycle)
- [`UseObservable`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservable)
- [`UseObservableProperty`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableProperty)
- [`UseObservableTree`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseObservableTree)
- [`UseOpenWindow`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseOpenWindow)
- [`UsePersisted`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UsePersisted)
- [`UseReducedMotion`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducedMotion)
- [`UseReducer`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseReducer)
- [`UseRef`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseRef)
- [`UseResource`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseResource)
- [`UseState`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseState)
- [`UseSystemBackButton`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseSystemBackButton)
- [`UseTrayIcon`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseTrayIcon)
- [`UseWindow`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindow)
- [`UseWindowAspectRatio`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowAspectRatio)
- [`UseWindowDragMove`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowDragMove)
- [`UseWindowPosition`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowPosition)
- [`UseWindowSize`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowSize)
- [`UseWindowState`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks/UseWindowState)
