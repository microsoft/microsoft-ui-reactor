---
title: "FocusRevalidationService"
seo:
  description: "Central service that invalidates stale QueryCache entries when the app window is reactivated, so consumers that opted in via ResourceOptions.RefetchOnWindowFocus = true see fresh data after an Alt-Tab. Resources that don't opt in are never touched."
---

Central service that invalidates stale [`QueryCache`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/query-cache#querycache) entries when the app window is reactivated, so consumers that opted in via `ResourceOptions.RefetchOnWindowFocus = true` see fresh data after an Alt-Tab. Resources that don't opt in are never touched.

```csharp
public sealed class FocusRevalidationService
```

Namespace: `Microsoft.UI.Reactor.Core`.

**Learn more:** [Async Resources](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources)

## Remarks [#remarks]

**Per-resource enrollment.** Hooks that opt in call [`FocusRevalidationService.Enroll`](#enroll) with their cache key; the service tracks enrolled keys as a set and invalidates only those whose entry is past `StaleTime` at activation time. Non-enrolled keys are untouched. The service only sees entries in the [`QueryCache`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/query-cache#querycache) it was built with, so the default service covers resources on the default [`AppContexts.QueryCache`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/AppContexts#querycache). A subtree that provides its own cache also needs to provide a service built with that cache.

**Activation.** Every [`ReactorHost`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHost) calls [`FocusRevalidationService.OnWindowActivated`](#onwindowactivated) on the default service ([`AppContexts.FocusRevalidation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/AppContexts#focusrevalidation)) when its window's activation changes. The service and its throttle are shared, so activating any host's window sweeps every enrolled resource. A [`ReactorHostControl`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHostControl) embedded in a XAML app doesn't own a window, so wire that window yourself: `window.Activated += (_, a) => AppContexts.FocusRevalidation.DefaultValue?.OnWindowActivated(a.WindowActivationState);`

**Sweeping on your own schedule.** A host only ever sweeps the default service. To decide when enrolled resources refetch, provide your own service through [`AppContexts.FocusRevalidation`](/microsoft-ui-reactor/0.1.0-preview.19/reference/components/AppContexts#focusrevalidation) at the root of every host whose resources should use it (each [`ReactorWindow`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorWindow) and [`ReactorHostControl`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHostControl)), and call [`FocusRevalidationService.RevalidateNow`](#revalidatenow) when you want.

**Throttling.** A default 30-second window between activation-driven revalidation sweeps prevents Alt-Tab thrashing from refetching on every transient focus event. Adjustable via [`FocusRevalidationService.ThrottleWindow`](#throttlewindow).

**Threading.** All members are thread-safe. Activation callbacks may fire on the UI thread or the dispatcher thread — the service does not marshal. Invalidation in turn fires `QueryCache.EntryChanged`, which the `UseResource` hook listens to and re-renders from.

## Constructors [#constructors]

### `FocusRevalidationService` [#focusrevalidationservice_1]

```csharp
public FocusRevalidationService(QueryCache cache)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `cache` | [`QueryCache`](/microsoft-ui-reactor/0.1.0-preview.19/reference/data/query-cache#querycache) |  |

## Properties [#properties]

### `EnrolledCount` [#enrolledcount]

Diagnostic: current number of keys enrolled for focus revalidation.

```csharp
public int EnrolledCount  // get
```

### `ThrottleWindow` [#throttlewindow]

Minimum time between activation-driven revalidation sweeps. Defaults to 30s.

```csharp
public TimeSpan ThrottleWindow  // get, set
```

### `UtcNow` [#utcnow]

Clock override for deterministic tests.

```csharp
public Func<DateTime> UtcNow  // get, set
```

## Methods [#methods]

### `Enroll` [#enroll]

Enroll `key` in focus revalidation. Hooks call this when `ResourceOptions.RefetchOnWindowFocus = true`. Idempotent — re-enrolling the same key is a no-op.

```csharp
public void Enroll(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |

### `OnWindowActivated` [#onwindowactivated]

Runs the sweep for a window activation change: [`FocusRevalidationService.RevalidateNow`](#revalidatenow) for any activation, nothing for `Deactivated`, so leaving the window doesn't use up the throttle window. [`ReactorHost`](/microsoft-ui-reactor/0.1.0-preview.19/reference/hosting/ReactorHost) calls this from its window's `Activated` event; call it from your own handler for a window Reactor doesn't host. Returns the keys that were invalidated.

```csharp
public IReadOnlyList<string> OnWindowActivated(WindowActivationState state)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `state` | `WindowActivationState` |  |

### `RevalidateNow` [#revalidatenow]

Revalidate enrolled entries. Invalidates every enrolled key whose entry is past its `StaleTime`. Returns the keys that were invalidated.

```csharp
public IReadOnlyList<string> RevalidateNow()
```

**Remarks**

Short-circuits if the last call fired within [`FocusRevalidationService.ThrottleWindow`](#throttlewindow) — returns an empty list without touching the cache.

### `RevalidateNowForce` [#revalidatenowforce]

Forces a revalidation sweep, bypassing the throttle window. Diagnostic / test-only — production code paths should go through [`FocusRevalidationService.RevalidateNow`](#revalidatenow).

```csharp
public IReadOnlyList<string> RevalidateNowForce()
```

### `Unenroll` [#unenroll]

Remove `key` from the focus-revalidation set. Hooks call this on unmount or when their cache key changes.

```csharp
public void Unenroll(string key)
```

**Parameters**

| Name | Type | Description |
| --- | --- | --- |
| `key` | `string` |  |
