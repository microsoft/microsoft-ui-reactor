---
name: reactor-windowing
description: >
  Reactor windowing cookbook: WindowSpec, OpenWindow, placement persistence,
  draggable/borderless windows, taskbar visibility, z-order, aspect ratio,
  SizeToContent, displays, taskbar integration, tray icons and menus, and owner-window file/folder pickers.
---

# Reactor Windowing

Use this when creating or updating top-level Reactor windows. Prefer `WindowSpec`
for declarative startup shape and `ReactorWindow` methods/hooks for runtime changes.

## Minimal secondary window

```csharp
var win = ReactorApp.OpenWindow(
    new WindowSpec { Title = "Settings", Width = 520, Height = 420 },
    () => new SettingsWindow());

win.Activate();
win.Close();
```

## Sizing and resize policy

```csharp
new WindowSpec
{
    ResizeMode = WindowResizeMode.CanResize,      // CanResize | NoResize | CanMinimize
    MinWidth = 360,
    MaxWidth = 1200,
    SizeToContent = WindowSizeToContent.Manual,   // Manual | Width | Height | WidthAndHeight
};
```

Rules:

- `AspectRatio` and `SizeToContent` are mutually exclusive.
- `AspectRatio` rejects `ResizeMode.NoResize`.
- `SizeToContent` is ignored while maximized and may settle one frame after mount.

## Movement and placement

```csharp
new WindowSpec
{
    StartPosition = WindowStartPosition.CenterOnCurrent,
    IsMovableByBackground = true,
};

var pos = UseWindowPosition();
var drag = UseWindowDragMove();
Button("Move", drag);

Border(customControl).Drag(false); // opt out of background drag
```

Placement values: `Default`, `CenterOnPrimary`, `CenterOnOwner`, `CenterOnCurrent`, `Manual`.

Window hooks (`UseWindow`, `UseWindowPosition`, `UseWindowDragMove`, `UseDpi`, `UseWindowState`,
`UseIsActive`, `UseClosingGuard`, `UseWindowAspectRatio`, …) bind the window whose host renders the component,
including nested components and virtualized rows, never "the most recently active window". In tray flyouts and
`ReactorHostControl` embeds they return `null` / their outside-a-window values.

## Persistence

```csharp
var spec = new WindowSpec { Title = "Main" }
    .WithPersistence("main", fallback: WindowStartPosition.CenterOnCurrent);

UseWindow()?.SavePlacement(); // optional immediate flush
```

`PersistenceId` alone is not enough; use `.WithPersistence(...)` or set
`PersistPlacement = true` explicitly.

Placement goes to an auto-picked store: `ApplicationData.Current.LocalSettings`
when packaged, else a JSON file under `%LOCALAPPDATA%/<ProcessName>/`. That
default is keyed on the **process name**, so renaming the exe strands saved
layouts. Unpackaged apps can opt into a stable publisher/product identity
before the first `OpenWindow`:

```csharp
using Microsoft.UI.Reactor.Hosting.Persistence;

ReactorApp.WindowPersistenceStore =
    new UnpackagedAppDataStore(publisher: "Contoso", product: "TimeTracker");
```

Opt-in rather than default: the two stores key data differently, so switching
does not migrate existing layouts.

## Visibility, z-order, and chrome

```csharp
new WindowSpec
{
    ShowInTaskbar = false,
    ShowInSwitcher = true,
    Level = WindowLevel.Floating,        // Normal | Floating | AlwaysOnTop
    Style = WindowStyle.ToolWindow,      // Default | None | ToolWindow
    CornerStyle = WindowCornerStyle.RoundedSmall,
};
```

Notes:

- `Floating` stays above owner and sibling Reactor app windows.
- Windows can decline `AlwaysOnTop` while another app owns the foreground. Reactor logs a warning and reapplies it the next time the app is activated.
- `ToolWindow` defaults `ShowInTaskbar` to false unless explicitly set.
- `WindowStyle.None` should normally pair with `IsMovableByBackground = true`.
- `UseIsCovered()` returns a z-order hint, not pixel-accurate occlusion.

## Appearance and title bar

```csharp
VStack(
    TitleBar("My App"),
    Body());
```

`TitleBar(...)` automatically infers `ExtendsContentIntoTitleBar = true` when
`WindowSpec.ExtendsContentIntoTitleBar` is `null`. Explicit `true` or `false`
wins over inference.

> **Close-safety caveat (#537):** explicitly setting
> `ExtendsContentIntoTitleBar = false` while still rendering a `TitleBar(...)`
> element is allowed, but historically crashed the process with
> `STATUS_HEAP_CORRUPTION` on window close — the WinUI title-bar control only
> tears down safely in content-extended mode. Reactor now flips the window back
> into content-extended mode just before the native close (across every
> close/exit/dispose path), so the close is safe and the value you observe while
> the window is alive is unchanged. Prefer simply omitting `TitleBar(...)` when
> you genuinely want the system title bar. See the Windows guide for details.

### Title bar icon

```csharp
ReactorApp.Run<App>("My App", icon: WindowIcon.FromPath("Assets/AppIcon.ico"));

TitleBar("My App");            // inherits the window icon -- nothing to declare
TitleBar("My App").NoIcon();   // opt out, for a deliberately bare title bar
```

A `TitleBar(...)` with no `.Icon(...)` inherits the **window's** icon:
`WindowSpec.Icon` if declared, otherwise the `Assets\AppIcon.ico` convention
beside the app. Do not restate the app icon on the title bar — that is the
default. Reach for `.Icon(...)` only to show a *different* mark there (a
monochrome glyph against a full-colour caption icon, say).

Two limits: an icon that exists only as an executable PE resource
(`<ApplicationIcon>`) is **not** inherited — that stage yields a raw `HICON` with
no path, and a XAML `IconSource` needs an image source — and an embedded window
(`WindowSpec.Embed`) never receives a window icon, so it has none to inherit.

### Icon sources

```csharp
WindowIcon.FromPath("Assets/AppIcon.ico");          // file beside the app
WindowIcon.FromResource("ms-appx:///Assets/A.ico"); // packaged resource
WindowIcon.FromBytes(icoOrPngBytes);                // encoded data in memory
WindowIcon.FromRgba(pixels, 16, 16);                // raw RGBA8, top-down
```

Not every surface takes every kind, because they need different primitives:

| Surface | `FromPath` | `FromResource` | `FromBytes` / `FromRgba` |
| --- | --- | --- | --- |
| Window caption / Alt-Tab | yes | yes | no |
| Tray icon, taskbar overlay, thumbnail toolbar | yes | no | yes |
| Jump-list entry | unpackaged only | packaged only | no |

The three shell surfaces need a raw `HICON` (`LoadImageW` on a file, or
`CreateIconFromResourceEx` on in-memory data), neither of which reads an
`ms-appx:` URI. Jump lists need a `Uri`. `AppWindow.SetIcon` needs a filesystem
path. An unusable source is skipped with a diagnostic, never thrown — on the
window that means falling through to `Assets\AppIcon.ico` or the PE icon, so a
binary `icon:` leaves the window no barer than declaring none.

Reach for the binary factories when the icon is an embedded resource, a
download, or drawn at runtime: they avoid writing a temporary file. The bytes
are copied at construction and held for the `WindowIcon`'s lifetime.

### Tray menus

`ReactorTrayIcon.ShowFlyout(MenuItems(...))` opens a native menu at the icon. Any other element opens
in a fixed-size flyout window instead, so don't build a tray menu from buttons.

```csharp
// In a component, use UseTrayIcon(spec) and subscribe in UseEffect instead.
var tray = ReactorApp.OpenTrayIcon(new TrayIconSpec(WindowIcon.FromPath("Assets/Tray.ico"), "My app"));
tray.RightClick += (_, _) => tray.ShowFlyout(MenuItems(
    MenuItem("Open", ShowMainWindow),
    MenuSeparator(),
    MenuItem("Quit", () => ReactorApp.Exit())));
```

Item callbacks run after the menu has closed. Pass `MenuItems(...)` directly, not through a component.

### Tall title bar

```csharp
TitleBar("My App").WithNavigation(nav).PaneToggleButtonVisible(true).Tall();
new WindowSpec { ExtendsContentIntoTitleBar = true, TitleBarHeight = WindowTitleBarHeight.Tall };
```

`.Tall()` (`WindowTitleBarHeight`: `Standard` / `Tall` / `Collapsed`) is the layout
to use when the title bar hosts a back button or pane toggle. It sets both the
system caption (`AppWindow.TitleBar.PreferredHeightOption`) and the WinUI title-bar
control's own height — the control does not follow the caption, so setting one
without the other leaves them disagreeing. An explicit `.Height(...)` wins over the
implied 48. `WindowSpec.TitleBarHeight` wins over the element's declaration.

> Both require a content-extended window: the native setter throws
> `ERROR_INVALID_STATE` otherwise. Reactor applies the value after its own
> content-extension flip and warns instead of throwing when the window never
> extends — which is why the declarative form is preferred over poking
> `PreferredHeightOption` from a `UseEffect`.

### Caption button theme

```csharp
TitleBar("My App").PreferredTheme(isDark ? WindowTitleBarTheme.Dark : WindowTitleBarTheme.Light);
new WindowSpec { TitleBarTheme = WindowTitleBarTheme.Dark };
```

WinUI does not carry an element's `RequestedTheme` to the system caption buttons
(min/max/close), so a root themed opposite to the system keeps system-themed buttons.
`.PreferredTheme(...)` (`WindowTitleBarTheme`: `Legacy` / `UseDefaultAppMode` / `Light`
/ `Dark`) writes `AppWindow.TitleBar.PreferredTheme` on mount and on change — no
`UseEffect`. It is opt-in: with nothing declared Reactor never writes the property, and
removing a declaration restores the value the caption had before Reactor first applied
one. `WindowSpec.TitleBarTheme` wins over the element. Unlike the height, it does not
need a content-extended window.

```csharp
VStack(...).Backdrop(BackdropKind.Mica);
new WindowSpec { Backdrop = BackdropChoice.Of(BackdropKind.DesktopAcrylic) };
```

`BackdropKind.Transparent` falls back to no backdrop when the referenced Windows
App SDK does not expose a transparent backdrop type.

## Taskbar and display helpers

```csharp
var taskbar = UseWindow()!.TaskbarItem;
taskbar.Description = "Working";
taskbar.Progress.State = TaskbarProgressState.Normal;
taskbar.Progress.Value = 0.5;

var displays = UseDisplays();
var nearest = ReactorDisplay.NearestTo(window.Position.X, window.Position.Y);
```

## Pickers

```csharp
// Pickers are not hooks: call them directly from UI-thread event handlers, never during Render.
// using Microsoft.Windows.Storage.Pickers;  (not Windows.Storage.Pickers: both define PickerLocationId)
return VStack(
    Button("Open", async () => { var file = await PickFileAsync(new(FileTypeFilter: [".txt", ".md"])); if (file is null) return; var text = await File.ReadAllTextAsync(file.Path); }),
    Button("Open multiple", async () => { var files = await PickMultipleFilesAsync(new() { FileTypeChoices = [new("Notes", [".txt", ".md"])] }); }),
    Button("Folder", async () => { var folder = await PickFolderAsync(new()); }),
    Button("Folders", async () => { var folders = await PickMultipleFoldersAsync(new()); }),
    Button("Save", async () => { var target = await PickSaveFileAsync(new(
        [new("Text", [".txt"]), new("Markdown", [".md"])], SuggestedFileName: "report"));
        if (target is not null) await File.WriteAllTextAsync(target.Path, "body"); }));
```

Results are `PickFileResult` / `PickFolderResult` (`Microsoft.Windows.Storage.Pickers`) exposing `.Path`;
cancellation returns `null` or an empty list. The dialog is owned by the window whose host renders the
component, works in elevated apps, and throws `InvalidOperationException` once the component has unmounted
or its window has closed. Inside `ReactorHostControl` the owner is the window the control is loaded in when
the method is called; an unloaded control throws.
`FileTypeChoices` is an ordered `IReadOnlyList<FileTypeChoice>`: order sets the default entry, labels must be
unique. Options also take `Title`, `SuggestedFolder`, `SuggestedStartFolder`, `InitialFileTypeIndex`, and (save)
`DefaultFileExtension` / `ShowOverwritePrompt`. Do not pass arbitrary HWNDs.

## Recipe: Command Palette

PowerToys Run-style launcher. See `samples/apps/command-palette-window/`.

```csharp
new WindowSpec
{
    Style = WindowStyle.None,
    IsMovableByBackground = true,
    Level = WindowLevel.AlwaysOnTop,
    CornerStyle = WindowCornerStyle.Rounded,
    StartPosition = WindowStartPosition.CenterOnCurrent,
    ShowInTaskbar = false,
    ShowInSwitcher = false,
};
```

## Recipe: Tool Palette

Photoshop-style owned floating tool window. See `samples/apps/tool-palette/`.

```csharp
var main = ReactorApp.OpenWindow(new WindowSpec { Title = "Editor" }, () => new Editor());

ReactorApp.OpenWindow(new WindowSpec
{
    Title = "Tools",
    Owner = main,
    Style = WindowStyle.ToolWindow,
    Level = WindowLevel.Floating,
    CornerStyle = WindowCornerStyle.RoundedSmall,
}, () => new ToolPalette());
```

## Recipe: Media Player (aspect-locked)

```csharp
new WindowSpec
{
    Title = "Player",
    Width = 960,
    Height = 540,
    AspectRatio = 16.0 / 9.0,
};

// Runtime swap after media metadata loads:
UseWindow()?.SetAspectRatio(videoWidth / (double)videoHeight);
UseWindowAspectRatio(16.0 / 9.0); // lifetime-bound component variant
```
