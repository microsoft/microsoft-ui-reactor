---
title: "DockContexts"
seo:
  description: "Context slots used to surface docking state to function components via the DockHooks hooks. Spec 045 §5.3.11; tracking §2.17."
---

Context slots used to surface docking state to function components via the [`DockHooks`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hooks) hooks. Spec 045 §5.3.11; tracking §2.17.

```csharp
public static class DockContexts
```

Namespace: `Microsoft.UI.Reactor.Docking`. Package: `Microsoft.UI.Reactor.Advanced`.

**Learn more:** [Docking Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/docking)

## Remarks [#remarks]

Each slice of dock state is a separate [`Context<T>`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/Context) so a consumer that hooks one slice (e.g. `UseActivePaneKey`) only re-renders when that specific slice changes — selector-style precision per the spec, achieved by Reactor's existing context-change scope (which only invalidates components subscribed to the changed context).

## Fields [#fields]

### `ActivePaneKey` [#activepanekey]

The active pane key (object equality), or null when no pane is active.

```csharp
public static readonly Context<object?> ActivePaneKey
```

### `Host` [#host]

The nearest enclosing host's live [`DockHostModel`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/DockHostModel), or null outside any host.

```csharp
public static readonly Context<DockHostModel?> Host
```

### `LayoutSnapshot` [#layoutsnapshot]

Wide-net layout snapshot — re-renders consumer on any structural change. Use sparingly.

```csharp
public static readonly Context<DockLayoutSnapshot?> LayoutSnapshot
```

### `Pane` [#pane]

Identity of the enclosing pane (Title + Key + content reference), or null outside any pane subtree.

```csharp
public static readonly Context<DockPaneInfo?> Pane
```

### `PaneState` [#panestate]

Per-pane current dock state (Docked/Floating/AutoHidden/...). Default [`DockPaneState.Docked`](/microsoft-ui-reactor/0.1.0-preview.19/reference/docking/layout-model#values_1).

```csharp
public static readonly Context<DockPaneState> PaneState
```
