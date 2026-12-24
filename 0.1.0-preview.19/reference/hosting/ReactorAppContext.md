---
title: "ReactorAppContext"
seo:
  description: "The argument to ReactorApp.Run's startup callback. Carries the launch activation; all surface-management operations (open / find a window or tray icon, register events) go directly through the static ReactorApp API — call sites mix freely. (spec 036 §4.3)"
---

The argument to [`ReactorApp.Run`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApp#runactionreactorappcontext)'s startup callback. Carries the launch activation; all surface-management operations (open / find a window or tray icon, register events) go directly through the static [`ReactorApp`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApp) API — call sites mix freely. (spec 036 §4.3)

```csharp
public sealed class ReactorAppContext
```

Namespace: `Microsoft.UI.Reactor`.

**Learn more:** [Windows](/microsoft-ui-reactor/0.1.0-preview.19/guides/windows)

## Remarks [#remarks]

Keep the context small on purpose: the static [`ReactorApp`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorApp) surface is the single source of truth for windows / tray icons / shutdown policy, and remains valid before `Run` enters this callback and after it returns. Doubling the API on the context just doubled the discovery cost without adding capability.

## Properties [#properties]

### `LaunchActivation` [#launchactivation]

How the process was launched. See [`LaunchActivation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/launch#launchactivation).

```csharp
public LaunchActivation LaunchActivation  // get
```
