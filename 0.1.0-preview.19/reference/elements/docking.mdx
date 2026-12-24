---
title: "Elements: Docking"
description: "The dock manager and its events, from the Microsoft.UI.Reactor.Advanced package."
sidebar:
  label: "Docking"
---

Element records are immutable descriptions of a control. You usually create them with a factory method and change them with modifiers.

**Learn more:** [Docking Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/docking)

## `DockManager` [#dockmanager]

A container element that hosts a tree of docked panes inside a Reactor shell. Phase 1 reconciles to a single `WinUI.Dock.DockManager` XAML control via the Reactor.Docking.Xaml wrapper assembly; Phase 2 swaps the implementation to a Reactor-native renderer without changing this public surface.

```csharp
public sealed record DockManager : Element
```

Namespace: `Microsoft.UI.Reactor.Docking`. Package: `Microsoft.UI.Reactor.Advanced`. Inherits from [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element).

**Modifiers:** [`ActiveContentChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#activecontentchanged), [`ContentDocked`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#contentdocked), [`ContentDocking`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#contentdocking), [`ContentFloated`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#contentfloated), [`ContentFloating`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#contentfloating), [`DocumentClosed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#documentclosed), [`DocumentClosing`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#documentclosing), [`DropTargetConfirmed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#droptargetconfirmed), [`DropTargetHovered`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#droptargethovered), [`DropTargetsDismissed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#droptargetsdismissed), [`FloatingWindowClosed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#floatingwindowclosed), [`FloatingWindowCreated`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#floatingwindowcreated), [`LayoutChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#layoutchanged), [`LayoutChanging`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#layoutchanging), [`LiveLayoutChanged`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#livelayoutchanged), [`SplitterDragCompleted`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#splitterdragcompleted), [`ToolWindowClosed`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#toolwindowclosed), [`ToolWindowClosing`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#toolwindowclosing), [`ToolWindowHidden`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#toolwindowhidden), [`ToolWindowHiding`](/microsoft-ui-reactor/0.1.0-preview.19/reference/modifiers/docking#toolwindowhiding)

| Property | Type | Description |
| --- | --- | --- |
| `ActiveDocument` | [`DockableContent?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#dockablecontent) | The currently-active document. Resolved by [`DockableContent.Key`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#key_1) equality against panes in [`DockManager.Layout`](#dockmanager); mismatched keys leave activation untouched. |
| `Adapter` | [`IDockAdapter?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockAdapter) | Optional adapter for app-controlled rehydration of pane content and floating-window chrome. See spec 045 §4.3 / §4.4 and [`IDockAdapter`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockAdapter). |
| `BottomSide` | `IReadOnlyList<DockableContent>?` | Tool windows pinned to the bottom edge (auto-hide). |
| `Layout` | [`DockNode?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#docknode) | The root of the dock node tree. Null = empty layout. |
| `LayoutSchemaVersion` | `int` | Schema version for persisted layout JSON. Phase 1 emits version 1; Phase 2 introduces version 2 with migrations registered via [`IDockLayoutMigration`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockLayoutMigration) (spec 045 §5.3.4, §5.4). |
| `LayoutStrategy` | [`IDockLayoutStrategy?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockLayoutStrategy) | Optional insertion-policy hook applied to programmatic adds. See [`IDockLayoutStrategy`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/IDockLayoutStrategy) and spec 045 §5.3.6. |
| `LeftSide` | `IReadOnlyList<DockableContent>?` | Tool windows pinned to the left edge (auto-hide). |
| `OnActiveContentChanged` | `Action<DockActiveContentChangedEventArgs>?` | Fired when the active content changes (tab focus, programmatic activation). |
| `OnContentDocked` | `Action<DockContentDockedEventArgs>?` | Fired after a floating pane is docked back into a host. |
| `OnContentDocking` | `Action<DockContentDockingEventArgs>?` | Fired before a floating pane is docked back into a host; Cancel aborts. |
| `OnContentFloated` | `Action<DockContentFloatedEventArgs>?` | Fired after a pane is torn out into a floating window. |
| `OnContentFloating` | `Action<DockContentFloatingEventArgs>?` | Fired before a pane is torn out into a floating window; Cancel aborts. |
| `OnDocumentClosed` | `Action<DockDocumentClosedEventArgs>?` | Fired after a Document is closed. |
| `OnDocumentClosing` | `Action<DockDocumentClosingEventArgs>?` | Fired before a Document is closed; Cancel aborts. |
| `OnDropTargetConfirmed` | `Action<DockTarget>?` | Optional callback fired when the user confirms a drop-target (click, Enter, drop). The §2.4 drag pipeline subscribes to apply the dock operation; apps may also subscribe for telemetry / undo bookkeeping. |
| `OnDropTargetHovered` | `Action<DockTarget?>?` | Optional callback fired when the overlay's hovered target changes. Null while no target is hovered. Fires at pointer-move rate during a drag; budget per call is ≤ 2 ms (spec §8.1) and the renderer's hot path is allocation-free aside from the args record. |
| `OnDropTargetsDismissed` | `Action?` | Optional callback fired when the overlay is dismissed (Esc, drag cancel). Apps that opened the overlay via [`DockManager.ShowDropTargets`](#dockmanager) should reset it to `false` in response. |
| `OnFloatingWindowClosed` | `Action<DockFloatingWindowClosedEventArgs>?` | Fired after a floating window is closed. |
| `OnFloatingWindowCreated` | `Action<DockFloatingWindowCreatedEventArgs>?` | Fired after a floating window is created. |
| `OnLayoutChanged` | `Action<DockLayoutChangedEventArgs>?` | Fired after a structural layout mutation lands. |
| `OnLayoutChanging` | `Action<DockLayoutChangingEventArgs>?` | Fired before any structural layout mutation lands. |
| `OnLiveLayoutChanged` | `Action<DockNode?>?` | Fires whenever the host's effective layout mutates as a result of a drag/drop operation (§2.4). Carries the new [`DockNode`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#docknode) root the renderer is now showing — apps can sync their own state (e.g. for live JSON inspection or undo bookkeeping). |
| `OnSplitterDragCompleted` | `Action?` | Fires after a splitter drag completes (and the host's ratio store has been updated). Apps that own [`DockManager.SplitRatios`](#dockmanager) externally can use this to trigger a re-render — the dictionary is shared, so re-reading it on the next render surfaces the new ratios. |
| `OnToolWindowClosed` | `Action<DockToolWindowClosedEventArgs>?` | Fired after a ToolWindow is closed. |
| `OnToolWindowClosing` | `Action<DockToolWindowClosingEventArgs>?` | Fired before a ToolWindow is closed; Cancel aborts. |
| `OnToolWindowHidden` | `Action<DockToolWindowHiddenEventArgs>?` | Fired after a ToolWindow auto-hides. |
| `OnToolWindowHiding` | `Action<DockToolWindowHidingEventArgs>?` | Fired before a ToolWindow auto-hides; Cancel aborts. |
| `OperationLog` | [`DockOperationLog?`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/diagnostics#dockoperationlog) | Optional in-memory operation log. When supplied, the host records every state-altering operation (drag begin / hover / confirm / cancel / tear-out, splitter resize, layout change) into this log. Apps use the log for live debugging + replay scrubbing. Spec 045 keeps this scaffolding through P1–P4 per design discussion. |
| `PersistenceId` | `string?` | Identifier reserved for scoping a persisted layout. The docking host does not read it yet, so setting it does not save or restore anything; use [`DockLayoutSerializer`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/persistence#docklayoutserializer) to keep a layout across restarts. |
| `RightSide` | `IReadOnlyList<DockableContent>?` | Tool windows pinned to the right edge (auto-hide). |
| `ShowDropTargets` | `bool` | When true, the manager renders the drop-target overlay (9 buttons + hover preview rectangle) above the docked content. Spec 045 §2.3 builds the overlay primitive; the §2.4 drag pipeline flips this flag mid-gesture to show the overlay during a tab drag. Apps can set it directly for testing / keyboard-initiated move (§2.10 `Ctrl+Shift+M`). |
| `SplitRatios` | `Dictionary<string, double[]>?` | Optional externally-owned ratio store for split-pane sizing. When supplied, the native renderer uses this dictionary instead of its internal [`DockSplit`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#docksplit)-ratio cache. Keys are tree-position paths (e.g. `"0"`, `"0/0"`, `"0/1"`); values are per-child ratio arrays summing to ~1.0. |
| `TopSide` | `IReadOnlyList<DockableContent>?` | Tool windows pinned to the top edge (auto-hide). |

**`LayoutStrategy`**

Spec 045 §5.3.6 (Phase 2 addition).

**`OnActiveContentChanged`**

Spec 045 §5.3.5.

**`OnContentDocked`**

Spec 045 §5.3.5.

**`OnContentDocking`**

Spec 045 §5.3.5.

**`OnContentFloated`**

Spec 045 §5.3.5.

**`OnContentFloating`**

Spec 045 §5.3.5.

**`OnDocumentClosed`**

Spec 045 §5.3.5.

**`OnDocumentClosing`**

Spec 045 §5.3.5.

**`OnDropTargetConfirmed`**

Spec 045 §2.3.

**`OnDropTargetHovered`**

Spec 045 §2.3.

**`OnDropTargetsDismissed`**

Spec 045 §2.3.

**`OnFloatingWindowClosed`**

Spec 045 §5.3.5.

**`OnFloatingWindowCreated`**

Spec 045 §5.3.5.

**`OnLayoutChanged`**

Spec 045 §5.3.5.

**`OnLayoutChanging`**

Spec 045 §5.3.5.

**`OnLiveLayoutChanged`**

Spec 045 §2.4. The host still also fires the canonical [`DockManager.OnContentDocked`](#dockmanager) for the per-pane event; this companion event carries the whole tree.

**`OnSplitterDragCompleted`**

Spec 045 §2.1 — companion to [`DockManager.SplitRatios`](#dockmanager) for live introspection.

**`OnToolWindowClosed`**

Spec 045 §5.3.5.

**`OnToolWindowClosing`**

Spec 045 §5.3.5.

**`OnToolWindowHidden`**

Spec 045 §5.3.5.

**`OnToolWindowHiding`**

Spec 045 §5.3.5.

**`OperationLog`**

Spec 045 diagnostic infrastructure.

**`ShowDropTargets`**

Spec 045 §2.3.

**`SplitRatios`**

Spec 045 §2.1 escape hatch. Exposed for app-driven resize (e.g. slider-driven layout demos) and for tests that need to inspect or mutate ratios without going through pointer/keyboard events.

**Remarks**

See spec 045 §4.3 for the committed API surface, §4.4 for the wrapper behavior, §5 for the Phase 2 rewrite, and §6.4 for the Phase 3 rename to `DockHost`.

The element is reconciled by Reactor like any other [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/reference/elements/Element): produce a fresh [`DockManager`](#dockmanager) record on every render, and the reconciler will diff the previous tree against the new one and apply the minimum set of mutations.

Persistence: the docking host does not save or restore layouts on its own, and [`DockManager.PersistenceId`](#dockmanager) is not read today. To keep a layout across process restarts, serialize it with [`DockLayoutSerializer.Save`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/persistence#save), store the JSON in storage your app owns, and on the next start pass the tree from [`DockLayoutSerializer.Load`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/persistence#loadstring) as [`DockManager.Layout`](#dockmanager).
