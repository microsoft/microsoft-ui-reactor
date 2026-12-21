---
title: "Diagnostics"
description: "This page shows how to read Reactor's diagnostics from a running app, including a Release build."
---

It is the debug-and-measure step of the
[Developer tools](/microsoft-ui-reactor/main/tools) loop. It is not about adding new events.

Sometimes Microsoft.UI.Reactor (Reactor) catches an exception or a failed
HRESULT and keeps going instead of throwing. In the past, the framework only
wrote a `Debug.WriteLine` message in that case. You saw it in the Visual Studio
Output window during a Debug build, but it was gone in Release, which is the
build every shipped app runs.

Spec 044 changed this. Error and HRESULT diagnostics now go through the
`Microsoft-UI-Reactor` `EventSource`. These events:

- are visible in Release builds;
- are grouped by keyword, so you turn on only the groups you need;
- allocate nothing when no listener is attached.

The devtools `logs` tool can also return these framework events, next to
stdout, stderr, and debug output. An AI agent connected to the
[devtools MCP server](/microsoft-ui-reactor/main/tools/devtools#mcp-server) gets all of them in one call.

To add or change events, read [perf-instrumentation.md](/microsoft-ui-reactor/main/how-it-works/perf-instrumentation)
first. It covers keywords, the `IsEnabled` gate, event IDs, and the split
between EventPipe and ETW.

![Reactor diagnostics flow — a framework catch site delegates to DiagnosticLog, which emits to ReactorEventSource for the Release path and mirrors to Debug.WriteLine in Debug builds; four consumers read the event surface: env-var / dotnet-trace capture, Visual Studio Profiler, the in-process ReactorTrace.Subscribe helper, and the reactor.logs MCP tool](/microsoft-ui-reactor/main/images/diagnostics/flow.svg)

## The rule [#the-rule]

Audience, not severity, decides the channel. `Debug.WriteLine`
exists for the contributor working on the framework itself; the
target audience is "someone reading the Output window in Visual
Studio with their checkout open". `ReactorEventSource` exists for
the app developer, the SRE, and the support engineer; the target
audience is "someone who runs the shipped binary and needs to know
why a window failed to open".

| Audience | Channel | Visible in Release? |
|---|---|---|
| Framework contributor | `Debug.WriteLine`, `Debug.Assert` | No |
| App developer / SRE | `Microsoft-UI-Reactor` `EventSource` | Yes |
| Unreachable code | `throw new UnreachableException(...)` | Yes (as a crash) |

The two channels are complementary, not redundant. A swallowed
exception in `RenderContext` emits both — the typed event for the
app developer and a richer `Debug.WriteLine` mirror (with the
exception message) for the contributor running a Debug build. The
mirror is `[Conditional("DEBUG")]` and compiles out in Release.

> **Caveat:** Exception messages are PII-shaped and never reach the ETW payload.
> `ex.Message` can carry absolute paths, environment values, partial
> form values, and the bound user data that caused the failure. The
> typed event payload carries the exception *type* only
> (`InvalidOperationException`, `COMException`); a same-UID
> `dotnet-trace` consumer sees the type and nothing else. If you need
> the message in your own logs, attach an in-process subscriber (see
> [`ReactorTrace.Subscribe`](#in-process-subscription) below) and
> forward to a sink under your own ACL.

## What's instrumented [#whats-instrumented]

The provider's events split across a small set of keywords; spec 044
adds six subsystem keywords on top of the seven the perf-instrumentation
page documents, spec 049 added a seventh (`HotReload`), and `RenderDetail`
carries the per-component render notification. Pick the bits that match what
you're triaging:

| Keyword | Bit | Covers |
|---|---|---|
| `Errors` | `0x20` | Generic `SwallowedError` / `HResultFailed` / `Warning`, plus `RenderError` and `CommitError` |
| `Hosting` | `0x80` | `WindowOpened`, `WindowClosed` (root component type and HWND, for windows opened through `ReactorApp`), `WindowDpiChanged`, `BackdropMaterializationFailed` |
| `Persistence` | `0x100` | `PersistenceRead`, `PersistenceWrite`, `PersistenceRejected` |
| `Navigation` | `0x200` | `NavigationRequested`, `NavigationCompleted`, `NavigationCancelled`, cache hit/miss/evict, transitions, deep-link |
| `Intl` | `0x400` | `IntlMissingKey` |
| `Theme` | `0x800` | `ThemeApplyFailed` |
| `Shell` | `0x1000` | `JumpList*` / `ThumbnailToolbar*` / `Tray*` (planned) |
| `HotReload` | `0x2000` | Hook-state migration across edits (spec 049) |
| `RenderDetail` | `0x4000` | `ComponentRendered` — one Verbose event per component render, with the reason |

Combine bits with bitwise-or. The most common capture-everything-
unsurprising mask is `0x1FA0` (`Errors | Hosting | Persistence |
Navigation | Intl | Theme`) — drops the verbose `State` and
`EventDispatch` keywords that produce per-state-write spam. Add
`0x2000` when you are debugging why hot reload reset a component's
state, and `0x4000` (at level `5`, Verbose) when you want one
`ComponentRendered` event per component render.

`Warning` carries a framework-authored diagnostic for a recoverable
misconfiguration the framework chose to continue past — an unresolved
`.ApplyStyle()` key, a backdrop that could not materialize. Its payload is
three strings:

| Field | Meaning |
|---|---|
| `category` | Subsystem label, e.g. `Theme`, `Hosting` |
| `operation` | Stable operation identifier, e.g. `ApplyStyle` |
| `message` | Framework-authored explanation, naming the offending key or property |

The message is composed by the framework from developer-authored
identifiers, never from user data (spec 044 §6.2.1).

`RenderError` names the component whose `Render()` or effects threw. A failure
outside any component — reconciling the tree into native controls, installing
it in the host, a post-render host callback — has no owning component; when it
replaces the host's content with the error screen, Reactor raises `CommitError`
(EventId 41, `Error`) instead:

| Field | Meaning |
|---|---|
| `phase` | `Reconcile` (the commit phase) or `Cleanup` (retiring a replaced root) |
| `rootComponent` | The host's root component (`FuncElement` for a root render function) |
| `exceptionType` | Exception type name only; the message is never on the payload |

### Component render notifications [#component-render-notifications]

`ComponentRendered` (EventId 40, `Verbose`, keywords `Render | RenderDetail`)
fires once each time a component's `Render()` runs — on mount, on update, and
for a host's root component, including a `Render()` that threw (whether the
framework's error fallback or an `ErrorBoundary` caught it) — and never for a
component the memo gate skipped.
It is what an inspector needs to flash the regions that just re-rendered, or to
answer *why did this render?*:

| Field | Meaning |
|---|---|
| `componentName` | Component type name — `Counter`, or `ItemList<Int32>` for a generic component (`FuncElement` / `MemoElement` for function and memo components); the same name `RenderError` reports |
| `componentId` | Process-unique id of the mounted instance; stable across its re-renders |
| `reason` | `mount`, `state`, `props`, `context`, `parent`, `hotReload` or `forced` |
| `elapsedMicroseconds` | Time in `Render()` (plus the synchronous effect flush for non-root components) |

`state` means the component asked for the update itself: its own hook changed
state, or a control or resource it renders asked for a re-render. The components
above it skip their `Render()` and report nothing, except when Reactor marks them
too: a component in flyout or popup content, which the pass can't reach from the
root, or one a pass missed, makes its ancestors render with `state`. A host's root
component reports `state` when it renders for anything but a forced pass: its own
state, or a request the host makes itself (theme, high-contrast or
animation-setting changes). A pass that only components asked for doesn't render
the root.
`parent` means the parent re-rendered and nothing could skip this component (a
function component, or a propless `Component` whose `ShouldUpdate()` is true). A
function component whose consumed context changed reports `context` instead.
`hotReload` covers every re-render of a hot-reload pass, whatever else changed,
including the retry after a hook-order change. A component first created during
the pass reports `mount`.

In process, `ReactorTrace.GetComponentControl(componentId)` resolves an id to the
control whose bounds are that component's, and `ReactorTrace.TryGetComponentId(control, out id)` goes the other way,
except for a host's root: its id resolves to the root content, but that control
is often also a child component's wrapper, so the reverse lookup returns the
child's id (or nothing), never the root's. Ids
are only issued while the event is enabled, so subscribe with
`ReactorTrace.Subscribe(..., EventLevel.Verbose, (EventKeywords)0x4000)` first.
The payload carries no props, state values, keys or paths.

### Inspector diagnostics on controls [#inspector-diagnostics-on-controls]

Out-of-process inspectors (WinUI DevTools, VS Live Property Explorer) read the visual tree
through XamlDiagnostics, which cannot call into managed code. That matters most for Native
AOT apps, which have no managed agent to load. Reactor therefore publishes what it knows about each control as a string attached
property, `ReactorDiagnostics.SourceProperty` (`.ReactorSource` in XamlDiagnostics):

```
v=1|at=Pages/Main.cs:36:13|owner=Counter|element=Button|key=t1|name=incrementButton
v=1|at=App.cs:46:9|owner=App|element=Component|mounts=Counter|hooks=0:count@36;1:density@37
```

| Field | Meaning |
|---|---|
| `at` | DSL call site `path:line[:column]`, relative to the project directory |
| `rel` | `root` = `at` is relative to the solution root; `0` = file name only (file outside both) |
| `owner` | Component whose render produced the control (`FuncElement` / `MemoElement` for function components) |
| `element` | Element kind: `Button`, `TextBlock`, `Stack`, `Component`, … |
| `mounts` | On a component's wrapper: the component it hosts |
| `root` | On a host's root content: the host's root component |
| `key` | The element's key |
| `name` | The identifier the element was assigned to (`var title = TextBlock(…)` → `title`) |
| `hooks` | On `mounts` / `root` controls: `slot:variable@line;…` (`?` once slots are not statically known) |

Values escape `%` as `%25` and `|` as `%7C`. Readers ignore fields they do not know.

**Gating.** Publishing needs both of these:

- the `Reactor.DevtoolsSupport` build switch: on by default in Debug through `$(ReactorDiagnostics)`, and `-p:ReactorDiagnostics=true` for a Release / [Native AOT](/microsoft-ui-reactor/main/guides/native-aot) build. An explicit `ReactorDiagnostics` value wins over the default and over a `Reactor.DevtoolsSupport` item the project declares itself;
- `REACTOR_DIAGNOSTICS=1` in the environment at launch. It also turns source mapping on from startup, so elements built before the first host (a page's field initializers, say) carry their call sites.

Otherwise nothing is written, and a trimmed or AOT build without the switch does not contain the publishing code at all. Like XAML's runtime source info, paths are never absolute developer paths. See the [threat model](https://github.com/microsoft/microsoft-ui-reactor/blob/main/docs/security/threat-model.md) §7.7.

**Cost.** With the switch on but `REACTOR_DIAGNOSTICS` unset (the Debug default), the cost is a
cached boolean check per control: mount, re-render, memory and first frame stay within run-to-run
noise of a build without the feature. With publishing on, every realized control carries one string
value. Measured on a Native AOT app with 50,000 controls, diagnostics mode costs about 20 B of
managed memory and 0.7 KB of native memory per control, and about 3 µs per control at mount. Values
are cached per call site, so controls without a key from the same call site share one string; a
value that is unique per control (a keyed control) costs about 0.3 KB more. An in-place re-render
whose call sites and keys did not change writes nothing. Under JIT, where a managed inspector can
read call sites from the element, each stamped control also keeps its element tag (about 0.2 KB
managed and 0.8 KB native more); Native AOT skips that tag when the call site is all it would carry,
because no managed inspector can load, and `ReactorSourceMap.GetSource` reads the published value
instead. Controls whose handler tears down child slots itself (NavigationView's pane slots, item
hosts) keep it, because unmount reaches that handler through the tag.

> **NativeAOT:** the .NET NativeAOT toolchain defaults the `EventSourceSupport`
> feature switch to `false`, which compiles the whole `EventSource` surface out.
> A NativeAOT-published app therefore emits none of these events — including
> `Warning` — until it opts back in with
> `<EventSourceSupport>true</EventSourceSupport>` in its project file. The DEBUG
> `Debug.WriteLine` mirror is unaffected.

## Capturing a trace [#capturing-a-trace]

There are four routes. Pick by where the consumer lives.

### Environment variables — zero code, file output [#environment-variables-zero-code-file-output]

For a quick local capture with no app changes, the .NET runtime can
write an EventPipe `.nettrace` file driven entirely by environment
variables. This is the right tool when an issue reproduces only in a
shipped build, on a different machine, or when you want to hand the
trace off to someone else:

```
set DOTNET_EnableEventPipe=1
set DOTNET_EventPipeOutputPath=reactor.nettrace
set DOTNET_EventPipeConfig=Microsoft-UI-Reactor:0x1FA0:5
MyApp.exe
```

The third variable is `<provider>:<keywords>:<level>`. `0x1FA0` is
the everything-unsurprising mask above; level `5` is `Verbose`. Run
the app, reproduce the issue, exit cleanly (the runtime flushes the
file on shutdown). Open the resulting `.nettrace` in Visual Studio's
Performance Profiler → Events Viewer.

### `dotnet-trace` — attach to a running process [#dotnet-trace-attach-to-a-running-process]

`dotnet-trace` is the cross-platform CLI for EventPipe capture.
Useful when the app is already running and you want to scope the
window:

```
dotnet-trace collect ^
    --process-id <pid> ^
    --providers Microsoft-UI-Reactor:0x1FA0:5 ^
    --output reactor.nettrace
```

`Ctrl+C` stops the session; the `.nettrace` lands in the working
directory. Same file format as the env-var route — same Events
Viewer workflow.

### Visual Studio Performance Profiler [#visual-studio-performance-profiler]

For a GUI workflow, the Profiler's Events Viewer accepts the same
provider:keyword:level format. Diagnostics → Performance Profiler
→ Events Viewer → Settings → Custom Provider:

```
Microsoft-UI-Reactor:0x1FA0:5
```

The timeline ties each Reactor event to the CPU sample, GC, and
network views, so you can see a `NavigationCompleted` next to the
allocation spike it caused.

### In-process subscription [#in-process-subscription]

When the consumer is the app itself — a custom log sink, a devtools
overlay, an in-app diagnostics page — `ReactorTrace.Subscribe`
returns an `IDisposable` token that fires the callback for each
event matching the filter:

```csharp
public static IDisposable Subscribe(
    Action<ReactorEvent> onEvent,
    EventLevel level = EventLevel.Verbose,
    EventKeywords keywords = (EventKeywords)(-1))
{
    ArgumentNullException.ThrowIfNull(onEvent);
    return new Subscription(onEvent, level, keywords);
}
```

Multiple concurrent subscribers are supported; each filter is
independently active until the token is disposed. The subscriber
callback runs on the emission thread (usually the UI dispatcher when
the event originates from reconcile / render), so keep the work
minimal — the framework wraps the call in `try/catch` so a buggy
sink can't propagate to `EventSource.WriteEvent`, but the dispatcher
is still blocked for the duration. Forward to a queue if your sink
does anything expensive.

`ReactorTrace.Subscribe` is **not** a file-capture API. It exists
because in-process consumers (devtools, an `ILogger` adapter, a
custom diagnostics page) need access to the same events the env-var
route writes to disk. For a `.nettrace` file, use one of the three
routes above — they cost less and emit a richer format.

## `reactor.logs source=event` — MCP integration [#reactorlogs-sourceevent-mcp-integration]

The Reactor in-process devtools (`mur devtools`) expose a `logs` MCP
tool that drains the captured `Console.Out` / `Console.Error` /
`Debug.WriteLine` ring buffer. Spec 044 extended the tool so the
buffer also captures `Microsoft-UI-Reactor` ETW events, surfaced
under a new `source=event` filter:

```jsonc
// Request
{
  "method": "tools/call",
  "params": {
    "name": "logs",
    "arguments": { "source": "event", "tail": 20, "level": "Warning" }
  }
}

// Response — each entry now carries eventName / eventId
{
  "entries": [
    {
      "seq": 142,
      "ts": "2026-05-19T17:42:11.330Z",
      "source": "event",
      "level": "Warning",
      "text": "SwallowedError category=Hosting operation=ReactorWindow.Close exceptionType=COMException",
      "eventName": "SwallowedError",
      "eventId": 16
    }
  ],
  "nextSeq": 143,
  "dropped": 0
}
```

Existing clients that don't pass `source=event` see zero behavior
change — the `stdout` / `stderr` / `debug` filters still return their
dedicated streams. The `eventName` and `eventId` fields are present
on every entry but are `null` for non-event sources, so a client
written before spec 044 ignores them safely.

HR-style payload fields render in the same `0x{X8}` shape the
pre-migration `Debug.WriteLine` sites used (`HResultFailed
category=Shell operation=JumpList.Begin hr=0x80004002`), so log
greps that matched the old shape continue to hit.

## Patterns [#patterns]

### Reading a swallow that happened in production [#reading-a-swallow-that-happened-in-production]

A customer reports a window that won't close cleanly on a specific
machine. Capture with the env-var route, filter to the `Errors`
keyword (`0x20`) at `Warning`, and open the trace in Events Viewer.
The relevant entries will look like:

```
SwallowedError  category=Hosting  operation=ReactorWindow.Close  exceptionType=COMException
HResultFailed   category=Hosting  operation=ReactorWindow.Close  hr=0x80010108
```

The operation label is stable and developer-authored — search the
Reactor source for `"ReactorWindow.Close"` and you land on the
`DiagnosticLog.SwallowedError` call site. The exception type and HR
together pin the failure class (in this case, `RPC_E_DISCONNECTED` —
the AppWindow COM proxy was torn down before the call landed) without
ever leaking the user-visible window title.

### Wiring `ReactorTrace.Subscribe` to a per-window debug overlay [#wiring-reactortracesubscribe-to-a-per-window-debug-overlay]

A devtools overlay that wants to surface "navigation event happening
now" doesn't need a file capture — just an in-process subscription:

```csharp
public sealed class NavigationOverlay : IDisposable
{
    // ReactorEventSource is internal to Reactor, so an app names the
    // keyword by its documented bit value rather than by symbol.
    private const EventKeywords NavigationKeyword = (EventKeywords)0x200;

    private readonly IDisposable _subscription;
    private readonly Queue<string> _ring = new();

    public NavigationOverlay()
    {
        _subscription = ReactorTrace.Subscribe(
            evt =>
            {
                var line = $"{evt.EventName} {string.Join(' ',
                    Enumerable.Range(0, evt.Payload.Count)
                        .Select(i => $"{evt.PayloadNames[i]}={evt.Payload[i]}"))}";
                lock (_ring)
                {
                    _ring.Enqueue(line);
                    while (_ring.Count > 50) _ring.Dequeue();
                }
            },
            level: EventLevel.Verbose,
            keywords: NavigationKeyword);
    }

    public void Dispose() => _subscription.Dispose();
}
```

`Subscribe` already applies the keyword mask, so the callback does not
re-check `evt.Keywords`.

The callback runs on the dispatcher (most navigation events
originate there) — for a UI overlay that's actually what you want.
If the overlay forwards to a background sink instead, marshal off
the dispatcher before doing the I/O.

## Common Mistakes [#common-mistakes]

### Treating `Debug.WriteLine` as a release diagnostic [#treating-debugwriteline-as-a-release-diagnostic]

```csharp
// Don't:
try { window.AppWindow.Close(); }
catch (Exception ex)
{
    Debug.WriteLine($"Close failed: {ex}");  // disappears in Release
}
```

```csharp
private void CloseNativeWindowOnce()
{
    if (_disposed || _nativeCloseRequested) return;
    _nativeCloseRequested = true;
    try { _window.Close(); }
    catch (COMException ex) when (HResults.IsTeardownReentry(ex.HResult))
    { DiagnosticLog.SwallowedError(LogCategory.Hosting, "ReactorWindow.Close", ex); }
}
```

The first form was invisible to every shipped app. The second form
emits to `Microsoft-UI-Reactor` under `Keywords.Errors` at `Warning`
in Release (zero allocation when no consumer is attached) *and*
mirrors a richer line including `ex.Message` to `Debug.WriteLine`
in Debug builds. The narrow `catch` filter is the deliberate part:
spec 044 §6.7.2 calls for `catch (COMException ex) when (ex.HResult is
HResults.X or HResults.Y)` — never a bare `catch (COMException)`,
because the bug-class HRESULTs need to keep propagating.
`HResults.IsTeardownReentry` bundles the standard four
(`RPC_E_DISCONNECTED`, `E_HANDLE`, `RPC_E_SERVERFAULT`,
`CO_E_OBJNOTCONNECTED`); name individual constants when a call site
needs a different set.

> **Caveat:** `DiagnosticLog`, `LogCategory`, `HResults`, and `ReactorEventSource`
> are **internal to the Reactor assembly** — this pattern is the
> contract for framework code, not an API your app calls. An app that
> wants the same discipline should route its own swallows through its
> own logger; what an app consumes from Reactor is the *event stream*,
> via the four capture routes above.

### Capturing without pinning the level [#capturing-without-pinning-the-level]

```
DOTNET_EventPipeConfig=Microsoft-UI-Reactor
```

Defaults to `Verbose` plus all keywords. A typical 30-second session
on a busy app writes hundreds of megabytes — and `State` keyword
events fire once per `UseState` write, so a state-heavy screen
becomes the entire trace. Pin both:

```
DOTNET_EventPipeConfig=Microsoft-UI-Reactor:0x1FA0:5
```

`0x1FA0` is `Errors | Hosting | Persistence | Navigation | Intl |
Theme` — the everything-unsurprising mask. `:5` is `Verbose`. The
trace shrinks by an order of magnitude.

### Computing the diagnostic payload outside the IsEnabled gate [#computing-the-diagnostic-payload-outside-the-isenabled-gate]

```csharp
public static void SwallowedError(LogCategory category, string? operation, Exception? ex)
{
    // Cost-of-disabled: when no consumer enables Keywords.Errors at
    // Warning the entire branch is skipped — no enum-to-string, no
    // type-name materialization, no WriteEvent dispatch.
    if (ReactorEventSource.Log.IsEnabled(EventLevel.Warning, ReactorEventSource.Keywords.Errors))
    {
        ReactorEventSource.Log.SwallowedError(
            category.ToString(),
            operation ?? string.Empty,
            ex?.GetType().Name ?? string.Empty);
    }

    DebugSwallowedError(category, operation, ex);
}
```

`DiagnosticLog.SwallowedError` does its `category.ToString()` and
`ex.GetType().Name` work *inside* the
`ReactorEventSource.Log.IsEnabled(...)` gate, not outside. The
distinction is the entire point of the "zero-allocation when no
consumer is attached" guarantee. If a future helper materializes
the payload first and gates second, the no-allocation regression
test (`DisabledKeyword_skips_ReactorEventSource_WriteEvent_payload_marshal`)
catches it. The companion `HResultFailed` event has the same shape:

```csharp
[Event(17, Level = EventLevel.Warning, Keywords = Keywords.Errors,
    Message = "HResult failed (category={category}, op={operation}, hr=0x{hr:X8})")]
public void HResultFailed(string category, string operation, int hr)
{
    if (IsEnabled(EventLevel.Warning, Keywords.Errors))
        WriteEvent(17, category ?? string.Empty, operation ?? string.Empty, hr);
}
```

### Forwarding `ex.Message` through `ReactorTrace.Subscribe` [#forwarding-exmessage-through-reactortracesubscribe]

```csharp
// Don't — capturing the exception and forwarding its message defeats the strip:
Exception? lastEx = null;
try { /* ... */ }
catch (Exception caught)
{
    lastEx = caught;
    DiagnosticLog.SwallowedError(LogCategory.Hosting, "MyOp", caught);
}

ReactorTrace.Subscribe(evt =>
{
    // BAD: re-injects PII that the ETW payload deliberately excluded.
    _logger.Warn(evt.EventName + ": " + string.Join(",", evt.Payload) + " " + lastEx?.Message);
});
```

The framework already stripped `ex.Message` from the payload —
re-adding it from a captured local is exactly the PII leak the strip
prevented. If a sink needs the message, log it inside the `catch`
block (where the exception is in scope and the sink's ACL applies),
not at the `ReactorTrace.Subscribe` boundary.

## Tips [#tips]

**`reactor.logs source=event` is the fastest read.** Inside a
devtools session, calling the MCP tool returns the last N events
instantly without spinning up a `dotnet-trace` capture. Use the
env-var route when you need to hand a file to someone else; use the
MCP tool when you're sitting in front of the running app.

**The keyword mask is the audience pre-filter.** Subscribing on
`Keywords.Errors` alone is dramatically cheaper than `(-1)` because
the framework's hot reconcile / render paths drop their `IsEnabled`
check immediately. A long-lived broad subscription raises the cost
of every hot-path call site on the framework for as long as it
lives.

**HR fields are `0x{X8}`-rendered in `reactor.logs` text.** The MCP
tool's text rendering recognizes payload field names `hr`,
`hresult`, and `hwnd` and formats them as 8-digit uppercase hex.
This matches the pre-migration `Debug.WriteLine` shape so existing
log greps keep working.

## Next Steps [#next-steps]

- **[Developer tools](/microsoft-ui-reactor/main/tools)** — Overview of the Tools section: hot reload, devtools, `mur`, analyzers, and AI agents.
- **[Perf Instrumentation](/microsoft-ui-reactor/main/how-it-works/perf-instrumentation)** — The emission pipeline, keyword design, and the IsEnabled gate. Read first if you're adding events.
- **[DevTools Internals](/microsoft-ui-reactor/main/how-it-works/devtools-internals)** — The MCP server and `logs` tool plumbing the diagnostic events flow through.
- **[Persistence](/microsoft-ui-reactor/main/guides/persistence)** — Where `PersistenceRead` / `PersistenceWrite` / `PersistenceRejected` fire from.
- **[Navigation](/microsoft-ui-reactor/main/guides/navigation)** — The route lifecycle that emits the Navigation-keyword events.
