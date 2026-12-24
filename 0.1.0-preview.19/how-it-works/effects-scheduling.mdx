---
title: "Effects Scheduling"
description: "This page is about when UseEffect fires and why."
sidebar:
  label: "Effects scheduling"
---

The thing that trips up most readers in Microsoft.UI.Reactor (Reactor) is the order. `UseEffect` does
not run during render — it runs *after* the reconciler has finished
committing the new tree to WinUI, on the UI thread, in hook-declaration
order, with the cleanup from the previous round of the same effect
running first. State you set inside an effect body schedules another
render; the next render's effects run after that one commits. This is
the same shape React's effect phase takes, and the trade-off is the
same: render stays a pure description of the next tree, side effects
run somewhere a write is safe, and you pay one extra render whenever an
effect writes state. The piece worth holding in your head is that
[reconciliation](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation) and effect-flush are sequential —
when your effect body runs, the WinUI controls you described in this
render are already mounted and visible, and the previous round's
cleanup has already run.

Surface-level usage is on the [Effects](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects) page; the async-resource
pipeline — `UseResource`, `UseInfiniteResource`, `Pending`, `QueryCache` —
has its own deep walk in the [async-system
reference](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/reference/async-system.md).
What follows is the render-loop view of the same callbacks.

## The render → commit → flush sequence [#the-render-commit-flush-sequence]

A render pass runs in three phases. The first is pure description —
`Render()` returns an [`Element`](/microsoft-ui-reactor/0.1.0-preview.19/guides/components) tree and never touches
WinUI. The reconciler then walks the tree, mounts or updates real
controls, and only after that does it flush queued effects.

```csharp
public void UseEffect(Action effect, params object[] dependencies)
{
    var hook = AcquireEffectSlot();
    // Snapshot the deps on store (SnapshotDeps): a caller can pass — and then
    // reuse and mutate in place — the same array instance across renders, so the
    // stored copy must be isolated or DepsEqual would alias prev/next and skip a
    // real change (Issue #659 review #3). Only the deps-CHANGED path stores, so
    // this adds no steady-state allocation.
    if (hook.Dependencies is null || !DepsEqual(hook.Dependencies, dependencies))
        ScheduleEffect(hook, effect, null, SnapshotDeps(dependencies));
}
```

`UseEffect` does not call your callback. It checks the dependency
array against the previous render's deps and, if they differ, marks
the hook `Pending = true` and stashes the previous cleanup. The
reconciler's commit pass — see
[Reconciliation](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation) — calls
`FlushEffectsTraced(ctx, …)` after every component's controls are in
place and attached to the window. Flush then runs all pending cleanups
before any pending effect bodies, both in hook-declaration order.

Components flush one after another, in the order they rendered: a parent
before the components it renders, and the root component last. So an effect
can read any control the pass changed, a later sibling's included. A few
cases are worth knowing:

- **Children render first.** By the time an effect runs, its component's
  children have rendered and mounted. Don't prepare a value for them in an
  effect: compute it while rendering (`UseMemo`), or set state. If the effect
  subscribes to a source, read the source once more after subscribing in case
  a child changed it, or use `UseExternalStore`, which does that. The built-in
  subscriptions (`UseObservable`, `UseCollection`, `UseWindowSize`, …) start
  right after their component renders.

- **A render that is thrown away runs no effects.** When an
  `ErrorBoundary` discards a half-built subtree, the effects of the
  components in it never start.
- **An effect that throws** still ends up in the nearest `ErrorBoundary`,
  or in the error fallback when there is none. The control already shows the
  component's normal output at that point, so Reactor replaces it right away,
  before the root's effects run and before anything is painted.
- **A list row realized while scrolling** is built during layout, outside any
  render pass. Its effects run as soon as the row is built, before WinUI puts
  it in the list, so read sizes from `Loaded` or `SizeChanged` there.

![Render → commit → flush sequence: Component.Render returns an Element tree, Reconciler diffs and commits to WinUI, then FlushEffects runs prior cleanups before new effect bodies](/microsoft-ui-reactor/0.1.0-preview.19/images/effects-scheduling/effect-timing.svg)

The cleanup-before-body ordering is the reason a `cts.Cancel()` /
`timer.Dispose()` cleanup actually disposes the *previous* timer
before a new one starts. If flush ran the body first and the cleanup
second, the cleanup would dispose the timer the body just created.

| Phase | What runs | Where in source |
|---|---|---|
| Render | `Component.Render()`, hook slots register | `Component.cs` `Render` override |
| Reconcile | Diff against previous tree, mount/update controls | `Reconciler.cs` `Reconcile` |
| Commit | WinUI tree visible | end of `Reconciler.Mount` / `Update` |
| Flush — phase 1 | Per component, in render order: run all `PendingCleanup` callbacks (in slot order) | `RenderContext.FlushEffects` |
| Flush — phase 2 | Run pending effect bodies (in slot order) | `RenderContext.FlushEffects` |
| Unmount | `Cleanup` runs once, then hook list is dropped | `RenderContext.RunCleanups` |

> **Caveat:** The effect body sees the just-committed tree, not the tree it was
> described against. If your effect inspects an
> [`ElementRef`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) or reads a DOM-equivalent property right after
> mount, the value reflects the WinUI control that came out of
> [reconciliation](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation), which can differ from what you
> expected if the reconciler reused a pooled control or short-circuited
> the update via `CanSkipUpdate`. Don't reason from the props you passed
> to the factory — reason from the control the reconciler actually
> attached.

## Dependency equality is value equality, with one trap [#dependency-equality-is-value-equality-with-one-trap]

Reactor compares dependency arrays element-wise with `object.Equals` through
`RenderContext.DepsEqual`.
For primitives and records that's value equality.
For classes that don't override `Equals(object)`, it's reference equality,
even if they implement `IEquatable<T>`. The typed overloads retain their
allocation-free `EqualityComparer<T>.Default` path for value-type dependencies.

```csharp
public (T Value, Action<T> Set) UseState<T>(T initialValue, bool threadSafe = false)
{
    if (_hookIndex >= _hooks.Count)
    {
        _hooks.Add(new ValueHookState<T>(initialValue, threadSafe));
    }

    var currentIndex = _hookIndex;
    _hookIndex++;

    if (_hooks[currentIndex] is not ValueHookState<T> hook)
        throw new HookOrderException(
            $"Hook at index {currentIndex} is {_hooks[currentIndex].GetType().Name}, expected ValueHookState<{typeof(T).Name}> (UseState). " +
            "Hooks must be called in the same order every render.");
```

`UseState` returns the *same* `Action<T>` setter instance across
renders for a given hook slot — the delegate is built once and cached
on the slot. A `var (count, setCount) = UseState(0)` setter
is therefore safe to pass as a dependency — it compares equal between
renders and won't restart the effect.

A freshly constructed object on every render isn't. `new Options { ... }`
in a render body, passed as a dep, restarts the effect every render —
the object differs by reference even when its fields are identical.
Either move it outside the component, wrap it in
[`UseMemo`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks), or unpack the primitive fields and pass those.

## Cleanup ordering on update and on unmount [#cleanup-ordering-on-update-and-on-unmount]

A re-render with changed deps runs the *previous* effect's cleanup
before the *new* effect body. An unmount runs cleanup with no
following body. The hook state carries both `Cleanup` (the live one)
and `PendingCleanup` (the one queued for the next flush) so the two
paths don't collide:

```csharp
public sealed class PendingScope
{
    private readonly Dictionary<object, bool> _loadingByToken = new(capacity: 4);
    private readonly Lock _lock = new();

    /// <summary>Fires when a resource joins, leaves, or changes its loading state.</summary>
    public event Action? Changed;

    /// <summary>
    /// Start tracking <paramref name="token"/> with the given initial <paramref name="isLoading"/>
    /// state. A hook typically uses its own <c>this</c>-equivalent as the token.
    /// </summary>
    public void Register(object token, bool isLoading)
    {
        lock (_lock) _loadingByToken[token] = isLoading;
        Changed?.Invoke();
    }
```

`PendingScope` is one place the cleanup contract is load-bearing. A
`UseResource` hook registers its token with the nearest ancestor
[`Pending`](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources) scope at mount, updates
loading state through its lifecycle, and unregisters in cleanup.
Skip the unregister and the `Pending` fallback never clears — the
fallback subtree stays rendered after the resource resolves because
the scope still thinks something is loading. Always return a cleanup
from any effect that registers state outside the component.

## Async effects and cancellation [#async-effects-and-cancellation]

`UseEffect` takes an `Action`. Awaiting inside an `async void` lambda
is a footgun — the await machinery decouples the body from the flush
ordering, so the cleanup runs against an effect that may not have
completed. The shape that works is "kick off a task, return a
cleanup that cancels it":

```csharp
// Don't:
UseEffect(async () => {              // async void lambda
    var data = await Fetch(url);
    setData(data);                   // may run after unmount → cancellation cliff
});
```

```csharp
public sealed class QueryCache : IDisposable
{
    /// <summary>How often the eviction timer checks every slot for expiry. Default 1s.</summary>
    public static TimeSpan EvictionPollInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Injected marshaller for <see cref="EntryChanged"/>. Null → fires inline.</summary>
    public Action<Action>? DispatcherPost { get; set; }

    /// <summary>Clock override for deterministic tests.</summary>
    public Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    private readonly ConcurrentDictionary<string, Slot> _slots = new();
    private Timer? _evictionTimer;
    private readonly Lock _timerLock = new();
    private int _disposed;

    /// <summary>Fires when an entry is added, replaced, invalidated, or evicted.</summary>
    public event Action<string>? EntryChanged;
```

The async-resource hooks (`UseResource`, `UseInfiniteResource`,
`UseMutation`) wrap this pattern correctly — they own the cancellation
token, marshal completions back to the UI thread, and clean up their
[`QueryCache`](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources) subscription on unmount.
Reach for them before writing async-effect glue by hand. When you do
need a raw `UseEffect` for an async operation, the cleanup function
is your only chance to cancel the in-flight task — capture a
`CancellationTokenSource`, return `() => cts.Cancel()`.

## Dependency-array reference [#dependency-array-reference]

| Dep array shape | When the effect re-runs |
|---|---|
| omitted (`UseEffect(body)`) | after every commit |
| empty (`UseEffect(body, Array.Empty<object>())`) | once, after the first commit |
| primitives / records | when a dependency's value changes |
| reference-typed object built in render | every commit (almost never what you want) |
| `setX` from `UseState` | never re-triggers — setter identity is stable |

## Patterns [#patterns]

### Subscribe in mount, unsubscribe in cleanup [#subscribe-in-mount-unsubscribe-in-cleanup]

The single most useful effect shape is "talk to something outside the
component for as long as I'm on screen, then release it". Any timer,
event subscription or background task fits it.

```csharp
var (seconds, updateSeconds) = UseReducer(0);

UseEffect(() =>
{
    var cts = new CancellationTokenSource();
    var token = cts.Token;   // capture once — the loop must not re-read cts.Token
    _ = Task.Run(async () =>
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
                updateSeconds(s => s + 1);
        }
        catch (OperationCanceledException) { /* expected on cleanup */ }
    });
    // Cancel only, and deliberately so. The fire-and-forget worker shares ownership of the
    // source: disposing here while it is still inside WaitForNextTickAsync can surface an
    // ObjectDisposedException on the token. Nothing leaks — a CTS with no timer and no
    // WaitHandle access holds no unmanaged resource, so dropping the reference is enough.
    // Dispose only where a single owner can prove the worker has finished.
    return () => { cts.Cancel(); };
}, Array.Empty<object>());
```

The updater `updateSeconds` auto-marshals back to the UI thread (see
[hooks](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks) "Updating state from background work"). The cleanup
cancels the token; the timer's `using` disposes when the
`WaitForNextTickAsync` loop unblocks. No state leaks between mounts.

### Effect that observes a prop / state change [#effect-that-observes-a-prop-state-change]

When you need to react to a value flipping — open a dialog, fetch
fresh data, broadcast a notification — pass the value as a dependency.
The cleanup runs the moment the value changes, before the new effect
body, so any work tied to the old value is torn down first.

```csharp
UseEffect(() =>
{
    if (!isOpen) return () => { };
    LogTelemetry("dialog_opened");
    return () => LogTelemetry("dialog_closed");
}, isOpen);
```

Telemetry stays balanced because flush runs the previous body's
cleanup (the "closed" log) before the new body's "opened" log — the
events arrive in the same order as the user's actions.

## Common Mistakes [#common-mistakes]

### Setting state unconditionally inside an effect [#setting-state-unconditionally-inside-an-effect]

```csharp
// Don't:
var (count, setCount) = UseState(0);
UseEffect(() => {
    setCount(count + 1);   // no deps → runs every commit → infinite loop
});
```

```csharp
private Action<T> MakeStateSetter<T>(ValueHookState<T> h)
{
    // Keep the captured argument in a separate frame so inline/locked calls
    // do not allocate a closure before deciding whether marshaling is needed.
    bool MarshalSetter(T newValue)
        => MarshalIfOffUIThread("UseState", () => Setter(newValue));

    void Setter(T newValue)
    {
        bool changed;
        if (h.ThreadSafe)
        {
            lock (h.Lock!)
            {
                changed = !EqualityComparer<T>.Default.Equals(h.Value, newValue);
                if (changed) h.Value = newValue;
            }
            if (Diagnostics.ReactorEventSource.Log.IsEnabled(
                    global::System.Diagnostics.Tracing.EventLevel.Verbose,
                    Diagnostics.ReactorEventSource.Keywords.State))
                Diagnostics.ReactorEventSource.Log.StateChange("UseState", typeof(T).Name, changed);
            ReportPerfStateChange("UseState", changed);
            if (changed) _requestRerender?.Invoke();
        }
        else
        {
            if (Environment.CurrentManagedThreadId != _uiThreadId && MarshalSetter(newValue)) return;
            changed = !EqualityComparer<T>.Default.Equals(h.Value, newValue);
            if (changed) h.Value = newValue;
            if (Diagnostics.ReactorEventSource.Log.IsEnabled(
                    global::System.Diagnostics.Tracing.EventLevel.Verbose,
                    Diagnostics.ReactorEventSource.Keywords.State))
                Diagnostics.ReactorEventSource.Log.StateChange("UseState", typeof(T).Name, changed);
            ReportPerfStateChange("UseState", changed);
            if (changed) _requestRerender?.Invoke();
        }
    }
    return Setter;
}
```

Every state setter schedules a re-render. An effect with no deps
re-runs after every commit, including the commit *its own setter
caused*, so the component renders in a tight loop until something else
breaks the cycle. Either gate the setter on a condition that can't
re-trigger, or pass the value the setter depends on as a dep so the
effect only fires when it actually changes.

### Building a dep object inside render [#building-a-dep-object-inside-render]

```csharp
// Don't:
var options = new ResourceOptions { Timeout = 5000 };
UseEffect(() => Fetch(url, options), url, options);  // options is new every render
```

```csharp
public sealed class PendingScope
{
    private readonly Dictionary<object, bool> _loadingByToken = new(capacity: 4);
    private readonly Lock _lock = new();

    /// <summary>Fires when a resource joins, leaves, or changes its loading state.</summary>
    public event Action? Changed;

    /// <summary>
    /// Start tracking <paramref name="token"/> with the given initial <paramref name="isLoading"/>
    /// state. A hook typically uses its own <c>this</c>-equivalent as the token.
    /// </summary>
    public void Register(object token, bool isLoading)
    {
        lock (_lock) _loadingByToken[token] = isLoading;
        Changed?.Invoke();
    }
```

`options` is a fresh allocation every render, so the dep array fails
`EqualityComparer<ResourceOptions>.Default.Equals` and the effect
restarts. Hoist the literal into a `static readonly` field, wrap it in
[`UseMemo`](/microsoft-ui-reactor/0.1.0-preview.19/guides/hooks), or pass its primitive fields directly:
`UseEffect(..., url, 5000)`.

## Tips [#tips]

**Match every "subscribe" with the cleanup that undoes it.** Timer,
event handler, cache subscription, focus trap registration — the
effect that creates one must return a cleanup that releases it, or
the next render leaks the resource.

**Don't await directly in the lambda.** `UseEffect(async () => ...)`
detaches from the flush ordering; capture a `CancellationTokenSource`,
kick off a `Task.Run`, and cancel in cleanup. Or use
[`UseResource`](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources), which already does this.

**Treat the dep array as a value-equality contract.** Records,
primitives, and stable setter identities are safe. Freshly-allocated
classes and `new int[] { … }` are not — they change every render and
restart the effect.

**Read the source when timing surprises you.** `FlushEffects` in
`RenderContext.cs` is about thirty lines; the two-phase
cleanup-then-body ordering is right there and explains every "why did my
cleanup run before my body did?" question. `RunCleanups` next to it is
the unmount path — it drains both `Cleanup` and any staged
`PendingCleanup` so a teardown between render and flush can't leak a
subscription.

## Next Steps [#next-steps]

- **[Effects](/microsoft-ui-reactor/0.1.0-preview.19/guides/effects)** — Previous: the surface lifecycle of `UseEffect`.
- **[Reconciliation](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/reconciliation)** — Next: the commit phase that flush runs after.
- **[Async resources](/microsoft-ui-reactor/0.1.0-preview.19/guides/async-resources)** — Hooks built on top of this scheduling.
- **[async-system reference](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/reference/async-system.md)** — Deep walk through cache, refcount, and revalidation.
- **[Threading and dispatch](/microsoft-ui-reactor/0.1.0-preview.19/how-it-works/threading-and-dispatch)** — Why effect bodies always run on the UI thread.
