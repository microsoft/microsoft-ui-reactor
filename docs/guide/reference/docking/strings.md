# Docking strings

Resource keys and default strings for the docking UI.

**Learn more:** [Docking Windows](../../docking.md)

## `DockingStringKeys`

String keys for the docking subsystem. The English defaults below are the source of truth. Apps localize by adding these keys to `Strings/<locale>/Reactor.resw` (see [`ReactorStrings`](../localization/ReactorStrings.md)) or by wiring [`DockingStrings.Resolver`](#resolver) to their own catalog.

```csharp
public static class DockingStringKeys
```

Namespace: `Microsoft.UI.Reactor.Docking`. Package: `Microsoft.UI.Reactor.Advanced`.

### Fields

#### `DockHostLandmark`

```csharp
public const string DockHostLandmark = "Docking.DockHost.Landmark"
```

#### `DropTargetCenter`

```csharp
public const string DropTargetCenter = "Docking.DropTarget.Center"
```

#### `DropTargetDockBottom`

```csharp
public const string DropTargetDockBottom = "Docking.DropTarget.DockBottom"
```

#### `DropTargetDockLeft`

```csharp
public const string DropTargetDockLeft = "Docking.DropTarget.DockLeft"
```

#### `DropTargetDockRight`

```csharp
public const string DropTargetDockRight = "Docking.DropTarget.DockRight"
```

#### `DropTargetDockTop`

```csharp
public const string DropTargetDockTop = "Docking.DropTarget.DockTop"
```

#### `DropTargetGeneric`

"Dock target". Names a drop target with no specific label.

```csharp
public const string DropTargetGeneric = "Docking.DropTarget.Generic"
```

#### `DropTargetGroupControlType`

"dock target group". The control type screen readers report for the drop-target overlay.

```csharp
public const string DropTargetGroupControlType = "Docking.DropTarget.GroupControlType"
```

#### `DropTargetHostLandmark`

```csharp
public const string DropTargetHostLandmark = "Docking.DropTarget.HostLandmark"
```

#### `DropTargetNotAllowed`

"\{target\} (not allowed)". Names a drop target the dragged pane can't use.

```csharp
public const string DropTargetNotAllowed = "Docking.DropTarget.NotAllowed"
```

#### `DropTargetSplitBottom`

```csharp
public const string DropTargetSplitBottom = "Docking.DropTarget.SplitBottom"
```

#### `DropTargetSplitLeft`

```csharp
public const string DropTargetSplitLeft = "Docking.DropTarget.SplitLeft"
```

#### `DropTargetSplitRight`

```csharp
public const string DropTargetSplitRight = "Docking.DropTarget.SplitRight"
```

#### `DropTargetSplitTop`

```csharp
public const string DropTargetSplitTop = "Docking.DropTarget.SplitTop"
```

#### `FloatingWindowDefaultTitle`

```csharp
public const string FloatingWindowDefaultTitle = "Docking.FloatingWindow.DefaultTitle"
```

#### `LayoutRestoreFailed`

```csharp
public const string LayoutRestoreFailed = "Docking.Error.LayoutRestoreFailed"
```

#### `LiveClosed`

```csharp
public const string LiveClosed = "Docking.LiveRegion.Closed"
```

#### `LiveDocked`

```csharp
public const string LiveDocked = "Docking.LiveRegion.Docked"
```

#### `LiveFloated`

```csharp
public const string LiveFloated = "Docking.LiveRegion.Floated"
```

#### `LiveHidden`

```csharp
public const string LiveHidden = "Docking.LiveRegion.Hidden"
```

#### `LivePinned`

```csharp
public const string LivePinned = "Docking.LiveRegion.Pinned"
```

#### `LiveShown`

```csharp
public const string LiveShown = "Docking.LiveRegion.Shown"
```

#### `MenuAutoHide`

```csharp
public const string MenuAutoHide = "Docking.Menu.AutoHide"
```

#### `MenuClose`

```csharp
public const string MenuClose = "Docking.Menu.Close"
```

#### `MenuFloat`

```csharp
public const string MenuFloat = "Docking.Menu.Float"
```

#### `MenuHide`

```csharp
public const string MenuHide = "Docking.Menu.Hide"
```

#### `MenuMoveToNextGroup`

```csharp
public const string MenuMoveToNextGroup = "Docking.Menu.MoveToNextGroup"
```

#### `MenuPinToSide`

```csharp
public const string MenuPinToSide = "Docking.Menu.PinToSide"
```

#### `NavigatorHeadingActive`

```csharp
public const string NavigatorHeadingActive = "Docking.Navigator.Active"
```

#### `NavigatorHeadingDocuments`

```csharp
public const string NavigatorHeadingDocuments = "Docking.Navigator.Documents"
```

#### `NavigatorHeadingToolWindows`

```csharp
public const string NavigatorHeadingToolWindows = "Docking.Navigator.ToolWindows"
```

#### `NavigatorUnnamed`

"(unnamed)". Shown in the navigator for a pane without a title.

```csharp
public const string NavigatorUnnamed = "Docking.Navigator.Unnamed"
```

#### `SidePinTooltipPrefix`

```csharp
public const string SidePinTooltipPrefix = "Docking.SidePin.Tooltip"
```

#### `SplitterControlType`

"splitter". The control type screen readers report for a splitter.

```csharp
public const string SplitterControlType = "Docking.Splitter.ControlType"
```

#### `SplitterName`

"Resize". The splitter's accessible name.

```csharp
public const string SplitterName = "Docking.Splitter.Name"
```

## `DockingStrings`

Localization router for docking strings. A key resolves through [`DockingStrings.Resolver`](#resolver) when installed, then like every built-in Reactor string ([`ReactorStrings`](../localization/ReactorStrings.md)): the app's `Strings/<locale>/Reactor.resw`, then the English default.

```csharp
public static class DockingStrings
```

Namespace: `Microsoft.UI.Reactor.Docking`. Package: `Microsoft.UI.Reactor.Advanced`.

### Remarks

Spec 045 §2.21. The contract:

- `Resolver` is invoked with the key alone (e.g. `Docking.DropTarget.Center`). It returns the localized string, or null to fall back to the app's `Reactor.resw` and then the English default, which [`DockingStrings.Get`](#get) supplies itself.
- The resolver is called from the UI thread during render / hit-test paths — keep it allocation-light and side-effect-free.
- Apps wiring a resolver supply a stable delegate (not a fresh allocation per render); a typical pattern captures the `IntlAccessor` once and calls `accessor.Message(MessageKey)` inside.

### Properties

#### `Resolver`

Optional resolver invoked for every docking string. Returns the localized string for the given key, or null to fall back to the app's `Reactor.resw` and then the English default.

```csharp
public static Func<string, string?>? Resolver  // get, set
```

### Methods

#### `Get`

Resolves `key` via [`DockingStrings.Resolver`](#resolver) when installed, else through [`ReactorStrings`](../localization/ReactorStrings.md) (the app's `Reactor.resw`), else returns the English default associated with the key. An unknown key is returned unchanged.

```csharp
public static string Get(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` | A constant from [`DockingStringKeys`](#dockingstringkeys). |

**Remarks**

A thrown resolver is swallowed and falls back to the English default. The docking subsystem calls [`DockingStrings.Get`](#get) from hot paths (drop-target overlay hit-test, side-strip tooltip, live-region announcer) where an unhandled exception would crash the host. Resolver authors that need failure observability should log inside their resolver before throwing — matches `ReactorTrace`'s subscriber-isolation posture.

#### `LiveAnnouncement`

Resolves a live-region announcement template via [`DockingStrings.Resolver`](#resolver) and substitutes the \`\{paneTitle\}\` placeholder. Returns empty when the key is unknown so callers can no-op silently.

```csharp
public static string LiveAnnouncement(string key, string? paneTitle)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
| `paneTitle` | `string?` |  |

**Remarks**

Spec 045 §2.10. Keys are \`Docking.LiveRegion.\*\` constants on [`DockingStringKeys`](#dockingstringkeys).

#### `SidePinTooltip`

Returns the localized side-pin tooltip ("Show \{paneTitle\}"). Routes through [`DockingStrings.Resolver`](#resolver) with the [`DockingStringKeys.SidePinTooltipPrefix`](#sidepintooltipprefix) key when installed; otherwise produces the English default.

```csharp
public static string SidePinTooltip(string paneTitle)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `paneTitle` | `string` |  |

**Remarks**

Resolvers that wire through ICU MessageFormat should expect the placeholder text containing `{paneTitle}`; this helper performs the substitution after resolving.
