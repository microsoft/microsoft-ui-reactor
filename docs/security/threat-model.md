# Microsoft.UI.Reactor — Security Threat Model

| | |
|---|---|
| **Document owner** | Chris Anderson (`andersonch@microsoft.com`) |
| **Last updated** | 2026-12-15 |
| **Repository / commit** | `microsoft/microsoft-ui-reactor` @ `main` (`2335e75f` baseline) |
| **Audience** | Microsoft internal security review, incoming contributors, downstream consumers performing their own threat models |
| **Status** | Living document — update on architectural change, new trust boundary, or new external surface |
| **Related** | [`SECURITY.md`](../../SECURITY.md) (vulnerability reporting), [Security guide](../guide/security.md) (customer-facing guidance), [`docs/specs/`](../specs/) (design specs) |

## 1. Purpose and scope

This document is the high-level threat model for the Microsoft.UI.Reactor framework. It is intended as the engineering input to Microsoft's internal security review and the durable artifact future reviewers reference.

**In scope:** the security posture of the framework as built and shipped from this repo — what Microsoft.UI.Reactor (Reactor) *itself* does at runtime, what surfaces it exposes to the operating system and other processes, and the trust assumptions baked into those surfaces.

**Out of scope:**

- The internal correctness of layout (Yoga), markdown parsing (md4c), or chart rendering (D3). These are pure-managed source ports of well-known OSS, audited as application code by the Microsoft toolchain (CodeQL, BinSkim, planned SharpFuzz harness — see [§9](#9-out-of-scope-non-surfaces-with-rationale)). They have no network surface, no privilege transition, and no cross-machine reach; correctness defects are not security threats in the trust model below.
- Security posture of *consuming apps* built on Reactor. Apps inherit Reactor's runtime trust profile but make their own choices about what data to handle, what to persist, what to expose to networks, etc. Each app owns its own threat model.
- Security posture of WinUI / Windows App SDK 2.0.1 (the actual control surface for keyboard, IME, paste, drag-drop, accessibility, font rendering, etc.). Reactor materializes real WinUI controls — fuzzing, IME, and rendering-pipeline security inherits from the Windows App SDK shipping vehicle.

## 2. Executive summary

Reactor is a managed-only C# framework for building WinUI 3 desktop apps. **It has no production network surface, no privilege boundary, no cross-machine reach, no kernel surface, and no secret handling.** It runs inside the consuming app's process at the consuming app's trust level.

The only socket Reactor's packages ever open is one **opt-in, loopback-only, bearer-token-gated dev-time HTTP server** (`PreviewCaptureServer`, in the deprecated `Microsoft.UI.Reactor.Devtools` package, kept for the VS Code and Visual Studio previews). It is off by default and absent from production builds; a consuming app must reference the package, enable the `Reactor.DevtoolsSupport` switch and be launched with `--devtools run` plus `--vscode` or `--embed` to expose it, it binds to `127.0.0.1` only, and every request is authenticated by a 256-bit per-launch random token. The former in-app MCP server (`DevtoolsMcpServer`, HTTP and stdio) has been removed. The dev CLI (`mur`) is developer-invoked; its outbound calls are `mur figma` (the Figma API) and `mur loc translate` (GitHub Copilot, through the Copilot SDK) (§7.6).

There is no auto-updater, no telemetry endpoint, no license check, no crypto stored at rest, no key management, and no PKI implementation. `System.Security.Cryptography.RandomNumberGenerator` is used exclusively to generate the per-launch bearer tokens above.

The most attacker-influenced text Reactor parses in-process is CommonMark markdown (`Md4cParser`). It runs inside the host app's trust level — *not* a formal trust boundary, but practical hardening (memory safety from managed code, in-tree SharpFuzz coverage) is documented in [§7](#7-attack-surfaces). Path markup strings (`PathIcon`, `PathElement.PathDataString`) are handed to WinUI's own native converter rather than parsed by Reactor ([§7.5](#75-path-markup)).

## 3. What Reactor is, in one paragraph

Reactor is a React-style declarative virtual-element-tree reconciler that targets the Windows App SDK / WinUI 3. The framework projects from a developer's element tree onto real WinUI XAML controls (`TextBlock`, `Button`, `NavigationView`, etc.) — it does not paint its own pixels, does not implement its own input pipeline, and does not bundle its own runtime. Distribution is GitHub-public-NuGet only: the framework packages (`Microsoft.UI.Reactor` plus the optional `Advanced` and `Devtools` packages) on NuGet.org, and on each GitHub release those packages plus a "skill kit" zip wrapper around a framework-dependent `mur.exe` developer CLI and the Visual Studio extension (`Reactor.VsExtension.vsix`). The OneBranch official pipeline builds and signs all of them but publishes only the packages, to NuGet.org. A maintainer attaches its signed files to the GitHub release with `tools/Publish-GitHubRelease.ps1`. Status: **experimental**, MIT-licensed, no committed GA date as of this writing.

## 4. Deployment model

```
Developer machine
+----------------------------------------------------------------+
|                                                                |
|  Consuming app (developer-authored EXE)                        |
|  +----------------------------------------------------------+  |
|  |  Process: user-mode, host's trust level                  |  |
|  |                                                          |  |
|  |  +-----------------+   +-------------------------------+ |  |
|  |  | Microsoft.UI.   |   | WinUI 3 controls (WindowsApp  | |  |
|  |  |  Reactor.dll    |   | SDK 2.0.1)                    | |  |
|  |  | + Analyzers.dll |-->| - keyboard / IME / paste      | |  |
|  |  | + Localization  |   | - accessibility / TextBox     | |  |
|  |  |   .Generator    |   | - font/glyph rendering        | |  |
|  |  +-----------------+   +-------------------------------+ |  |
|  |          |                                               |  |
|  |          |  (--devtools run + --vscode or --embed,       |  |
|  |          |   opt-in; Devtools package only)              |  |
|  |          v                                                |  |
|  |  +----------------------------------------------------+  |  |
|  |  | PreviewCaptureServer                               |  |  |
|  |  | http://127.0.0.1:N, bearer token                   |  |  |
|  |  +----------------------------------------------------+  |  |
|  |                ^                          ^               |  |
|  +----------------|--------------------------|---------------+  |
|                   | localhost only           | localhost only   |
|                   |                          |                  |
|       +-----------+-------------+   +--------+---------+        |
|       | VS Code "Reactor        |   | Visual Studio    |        |
|       | Preview" extension      |   | embedded preview |        |
|       | (vscode-webview origin) |   | / doc pipeline   |        |
|       +-------------------------+   +------------------+        |
+----------------------------------------------------------------+
```

Three things to notice:

1. **Microsoft.UI.Reactor.dll runs inside the consuming app's process.** It has no separate process, no service, no daemon.
2. The dev-time preview capture server and the `mur` CLI are *not* shipped to end users. They are developer-loop tooling; in a production app build the developer simply doesn't pass `--devtools` and the server never instantiates.
3. There is no arrow leaving the box. **There is no Reactor process that talks to the network or to another machine.**

### 4.1 Artifacts produced

| Artifact | Format | Native code? | Signed? | Notes |
|---|---|---|---|---|
| `Microsoft.UI.Reactor.<v>.nupkg` | NuGet, MSIL only | No | Yes: Authenticode-signed DLLs and a NuGet package signature, from the OneBranch official build | Framework. Published to NuGet.org and attached to the GitHub release. |
| `Microsoft.UI.Reactor.Advanced.<v>.nupkg`, `Microsoft.UI.Reactor.Devtools.<v>.nupkg` | NuGet, MSIL only | No | Yes, same as the framework package | Optional packages, versioned with the framework. Published to NuGet.org and attached to the GitHub release. |
| `*.snupkg` | Symbols | No | n/a | Pushed to NuGet.org's symbol server with the packages. Not attached to the GitHub release. |
| `reactor-skill-kit-<v>.zip` | Zip | No (mur.exe is framework-dependent .NET 10) | Partly: the `mur` `.exe`/`.dll` files and `install-skill-kit.ps1` are Authenticode-signed by the OneBranch official build. The skill markdown (`SKILL.md`, `skills/`), `mur`'s `.deps.json`/`.runtimeconfig.json`, and the zip itself are not. | Contains `bin/{x64,arm64}/mur.exe`, `install-skill-kit.ps1`, and the agent skills. Attached to the GitHub release. |
| `Reactor.VsExtension.vsix` | VSIX (OPC package), MSIL only (net472) | No | Yes: the VSIX package signature and an Authenticode-signed `Reactor.VsExtension.dll`, from the OneBranch official build's `vsix` job. The other DLLs inside come from Microsoft NuGet packages and carry their own Microsoft signatures; the build fails if any DLL in the VSIX isn't validly signed by Microsoft. | The Visual Studio 2026 extension. Attached to the GitHub release. Not on the Visual Studio Marketplace. |

No MSI, no MSIX, no Appx. Signing happens only in the OneBranch official pipeline (`build/pipelines/OneBranch.Official.Reactor.yml`). The GitHub release gets the packages, skill kit and VSIX from that pipeline's run through `tools/Publish-GitHubRelease.ps1`, which checks every signature before attaching anything. GitHub Actions builds are unsigned and never published. Releases created before this change carry unsigned assets built by GitHub Actions (see [§11](#11-known-open-items--questions-for-internal-security-review)).

### 4.2 What the framework does NOT do

These are facts about the shipped framework. Each was verified during the 2026-05-21 compliance audit.

- **No outbound HTTP / HTTPS / sockets.** Repo-wide grep for `HttpClient`, `WebClient`, `Socket`, `TcpClient`, `UdpClient` in `src/Reactor/` returns nothing; the only loopback `HttpListener` server is the preview capture server in [§7.1](#71-preview-capture-server) (in `src/Reactor.Devtools/`) plus its unit tests. The former devtools MCP server ([§7.2](#72-devtools-mcp-server-removed)) has been removed.
- **No telemetry endpoint, no update server, no license check, no call-home.** There is no analytics or crash-reporting transmission. (Diagnostics traces use `EventSource` / `TraceEvent`; they emit to ETW locally.)
- **No data-at-rest encryption.** The framework holds no secrets, persists no credentials, manages no keys.
- **No authentication library.** No DRM, no IPsec, no VPN, no TLS termination, no certificate validation logic.
- **No kernel surface.** P/Invoke is limited to stock Windows DLLs (`user32`, `shell32`, etc. — 15 files under `src/Reactor/Hosting/`, all for window/shell interop like `PrintWindow`, `SetForegroundWindow`, jump-list COM). No custom drivers, no native helper binaries, no `Wow64DisableWow64FsRedirection`-style tricks.
- **No process spawning of user-controlled paths.** `mur` invokes `dotnet` and tools from `PATH`; no `ShellExecute` of attacker-controlled URIs.
- **No file-system access outside the host app's cwd / user profile.** No system-wide install. `install-skill-kit.ps1` writes to `~/.claude/skills/reactor` by default and refuses common system/data roots ([§7.3](#73-skill-kit-installer)).

## 5. Assets and what's worth protecting

| Asset | Where it lives | Who can reach it | Threat if compromised |
|---|---|---|---|
| Consuming-app process integrity | Host EXE memory | Same process, same user | Same as any in-process library defect — code execution at host's trust level |
| Dev-time loopback port (preview capture server) | Localhost, kernel-owned port table | Same-user processes that can read the stdout banner | Read of preview frames; remote-control of the developer's running app window (focus steal, component switch) |
| Per-launch bearer tokens | Process memory + dev stdout | Same-user, same-machine | Same as above — token *is* the dev surface's auth |
| Source-ported OSS (Yoga, md4c, D3) | Repo source, compiled into Microsoft.UI.Reactor.dll | Anyone who can submit a PR | Smuggled defect in a parser — runs at consuming-app trust level |

**There are no cross-user assets, no remote credentials, no Azure resources, and no end-user PII handled by the framework.**

## 6. Trust boundaries

A "trust boundary" here is a place where data or control crosses from one identity / privilege level / process / machine to another. Reactor has exactly **one** trust boundary in the production runtime, and it is off by default.

### 6.1 Boundary A: VS Code extension ↔ PreviewCaptureServer (loopback)

| Side | Identity / privilege |
|---|---|
| Client | Same user, possibly the `vscode-webview://` origin running inside VS Code Electron |
| Server | Same user, in-process inside the developer's app, same trust level |

Crossing requires:

- A connection to `127.0.0.1:<random port>` (Host header must match `127.0.0.1` or `localhost` — DNS rebinding rejected with 421).
- A valid `Authorization: Bearer <token>` header (constant-time comparison against per-launch 256-bit random).
- For state mutations: `POST` only; `/preview` and `/embed/*` also require `Content-Type: application/json` (blocks `<form>`-shaped CSRF). `/focus` relies on `POST` plus the required `Authorization` header, which already makes any cross-origin request non-simple.
- Origin (if present) must parse via `Uri` and be one of: `http://127.0.0.1`, `http://localhost`, `https://localhost`, or `vscode-webview://*`.

### 6.2 Boundary B (removed): External MCP client ↔ DevtoolsMcpServer

The in-app MCP server, its stdio variant and its per-project lockfile have been removed from `Microsoft.UI.Reactor.Devtools`, together with the `mur devtools` client. Agents inspect and drive a running app with the winapp CLI (`winapp run . --devtools on`), which is a separate product with its own threat model.

**There is no second trust boundary.** No remote endpoint, no privilege transition, no AppContainer crossing, no user-mode ↔ kernel-mode transition. The framework runs entirely at the host app's trust level.

## 7. Attack surfaces

### 7.1 Preview capture server

**File:** `src/Reactor.Devtools/PreviewCaptureServer.cs` (the deprecated `Microsoft.UI.Reactor.Devtools` package)
**Activation:** opt-in: the app references the package, has the `Reactor.DevtoolsSupport` switch on, and is launched with `--devtools run` plus `--vscode` or `--embed` (the VS Code live preview and the Visual Studio embedded preview do this).
**Surface:** loopback HTTP listener at `http://127.0.0.1:<random port>`.

**Endpoints:**

- `GET /frame` — returns the latest JPEG-encoded screenshot of the WinUI window (captured via `PrintWindow`).
- `GET /status` — fps/port introspection, plus `renderError`: the source, component name, exception type and message of the first render error that replaced content since the last component switch (no stack trace). This includes errors whose text an app's `RenderErrorHandler` keeps off screen; like every endpoint here it needs the per-launch bearer token on loopback.
- `GET /components` — list of registered preview components.
- `GET /references` — the reference-graph overlay of the live tree (node ids, edges, diagnostics).
- `POST /focus` — brings the developer's app window to foreground.
- `POST /preview` — switches the previewed component by name (allow-listed against the discovered components).
- Only with `--embed` (`EmbedMode`; otherwise 404): `/hwnd` (the window handle), `/embed/ack` (reparents the window under the Visual Studio placeholder HWND the caller names), `/embed/resize`, `/embed/move`, and `/embed/release` (detaches the window and exits the process).

**Mitigations implemented:**

| Threat | Mitigation | Source |
|---|---|---|
| Remote attacker reaches the port | Listener binds to `127.0.0.1` only; loopback is not reachable off-box on default Windows network configurations | `LoopbackHttpListener.Prefix` |
| Same-machine other-user attack | Loopback is per-machine; segregation between user accounts on Windows means another local user could reach it but lacks the bearer token (token never written outside the process owner's stdout) | `GenerateToken` |
| Token brute-force | 256-bit random from `RandomNumberGenerator.Fill`; constant-time compare; per-launch (no replay across runs) | `GenerateToken`, `BearerMatches` |
| DNS rebinding (web-page tricks browser into requesting a `127.0.0.1` URL with attacker-controlled Host) | Host header allow-list enforced before auth: rejects with 421 anything other than `127.0.0.1:<port>` / `localhost:<port>` | `IsAllowedHost` |
| Cross-origin browser CSRF | (a) Origin allow-list parsed via `Uri` (not `StartsWith`); (b) state-mutating endpoints are POST-only; `/preview` and `/embed/*` also require `Content-Type: application/json` (not a CORS "simple request"), and `/focus` relies on the required `Authorization` header, which is not CORS-safelisted either | `IsAllowedOrigin`, `HandleSwitchComponent`, `TryReadEmbedJson`, `HandleFocus` |
| Reflected XSS via `<img src=…/focus>` | `/focus` is POST-only (returns 405 for GET) | `HandleFocus` |
| Slow-loris / connection exhaustion | `HeaderWait`, `EntityBody`, `IdleConnection`, `RequestQueue` all bounded at 10–15 s | `Start` |
| Threadpool exhaustion | 16-way dispatch gate; over-quota requests get HTTP 503 with `Retry-After: 1` | `_dispatchGate`, `ListenAsync` |
| Body-bomb | 4 MiB hard cap; over-cap requests get HTTP 413 before the body is read fully | `MaxBodyBytes`, `HandleSwitchComponent` |
| Port TOCTOU steal between probing a free port and `HttpListener.Start` | Bind-and-retry: a placeholder socket can't be held across the bind (HTTP.sys refuses a port any other socket owns), so if another process takes the probed port first, `Start` probes a new one and binds again (bounded). `CAPTURE_PORT` is announced only after the bind succeeds | `LoopbackHttpListener.Start`, `PreviewCaptureServer.Start` |

**Residual risk:**

- **Same-user same-machine compromise.** If another process is already running as the developer's user, it can read stdout and obtain the bearer token. This is consistent with the Windows trust model — that attacker already has read access to the developer's process memory, browser cookies, SSH keys, etc., so this surface adds no meaningful privilege. The dev server is not a security boundary against a co-resident-same-user attacker.
- **Frame capture as side channel.** The capture is a screenshot of the developer's preview window; any other process running as the developer can already screenshot the same window via the same Win32 APIs. No new disclosure.
- **Embed mode.** With `--embed`, a token holder can reparent, resize or move the app window (`/embed/ack`, `/embed/resize`, `/embed/move`) and end the process (`/embed/release`). That is the same same-user attacker as above, who could already do all of it through Win32; the endpoints are 404 without `--embed`.

### 7.2 Devtools MCP server (removed)

The in-app MCP server (`DevtoolsMcpServer`, HTTP at `/mcp` and stdio), its per-project lockfile, its call log and the `--mcp-port` / `--mcp-transport` / `--devtools-log*` / `--devtools-project` flags have been removed from `Microsoft.UI.Reactor.Devtools`. The flags are now ignored with a notice; `--devtools app` is ignored with a notice and the app runs normally, and `--devtools screenshot|tree` print the winapp command to use instead and exit 2. This removes the MCP tools a token holder could use to read and change the dev app's tree, properties and state and to drive its UI; the preview server (§7.1) remains. The `McpCallStart` / `McpCallStop` ETW events remain declared but are no longer emitted.

### 7.3 Skill-kit installer

**File:** `tools/install-skill-kit.ps1`
**Activation:** developer-invoked from an extracted release zip. Never auto-runs.

**Behavior:**

- Verifies it was launched from inside the extracted kit (looks for `SKILL.md` sibling).
- Verifies a .NET 10 runtime is installed; warns but doesn't fail if missing.
- Copies kit contents to `~/.claude/skills/reactor` (or user-provided `-Path`).
- Prepends `bin\<arch>` to the **user** PATH (not system PATH).

**Mitigations:**

- **Refuses install into dangerous roots** (`%USERPROFILE%`, `%SystemRoot%`, `Program Files`, Desktop, Documents, Downloads, any path < 12 chars, drive root, the kit's own directory): lines 56–79. This prevents a `Remove-Item -Recurse -Force` of real data via a typo'd `-Path`.
- **No network activity.** No download, no fetch, no upgrade probe. Everything operates on already-extracted local files.
- **No elevation.** Modifies user-scope PATH; no `Start-Process -Verb RunAs`, no scheduled task install, no Start menu / Taskbar / Recommended-Pinned modification.

**Residual risk:** standard PowerShell-script-from-the-internet risk applies — the developer must trust the source they downloaded the kit from. In kits attached by the OneBranch pipeline, `install-skill-kit.ps1` and the `mur` `.exe`/`.dll` files are Authenticode-signed, so changes to them show up in `Get-AuthenticodeSignature`. The skill markdown, `mur`'s `.deps.json`/`.runtimeconfig.json`, any added file, and the zip itself are unsigned, so tampering with those isn't detectable. Kits attached to releases made before that change are entirely unsigned.

### 7.4 Markdown rendering

**File:** `src/Reactor.Advanced/Markdown/MarkdownBuilder.cs` (native renderer) + `src/Reactor.Advanced/Markdown/Md4cParser.cs` (parser). The CommonMark/spec HTML renderer (`MarkdownHtml`) is test-support only and lives in `tests/Reactor.Markdown.TestRenderer/MarkdownHtml.cs`; it is not part of the shipped framework surface.
**Activation:** consuming-app developer calls `Markdown(text)` element with attacker-influenced content.

**Mitigations:**

- **No HTML sink in the native renderer:** the `Markdown(text)` element builds a WinUI inline tree, not an HTML document, so embedded markup/script can never execute. By default, raw HTML blocks render as inert plain text (`MarkdownBuilder.cs:603`) and inline HTML is passed through verbatim as text (`MarkdownBuilder.cs:888`). An app that supplies a custom `MarkdownOptions.HtmlBlock` callback receives the raw HTML string and takes ownership of sanitizing it before rendering — the default (no callback) is inert. (The test-only `MarkdownHtml` renderer additionally defaults to the `NoHtml` parser flag unless the caller opts in via `HtmlFlags.AllowRawHtml`.)
- **URL scheme allow-list** on link `href` and image `src`: `MarkdownBuilder.IsSafeUri` admits only absolute `http`, `https`, `mailto` URIs; everything else (`javascript:`, `data:`, `vbscript:`, `file:`, and relative schemes such as `slack:` / `vscode:`) is rejected and the link/image is dropped to plain text. `MarkdownBuilder.cs:779` (TASK-047), applied at lines 736 / 746. Regression test: `tests/Reactor.Tests/MarkdownBuilderTests.cs`. The test-only `MarkdownHtml` renderer applies the same absolute-URI scheme allow-list for its HTML-string output (rewriting unsafe absolute URLs to `about:blank`); note it preserves relative URLs unchanged, unlike the native `IsSafeUri` which drops them. Covered by `tests/Reactor.Tests/Markdown/SanitizeUrlTests.cs`.
- **Managed-memory parser.** Pure-C# port of md4c; the unmanaged-memory exploitation classes that affect the upstream C parser do not apply.

**Residual risk:**

- A logic defect in the URL sanitizer (e.g., scheme-confusion via tab/newline) could let through a dangerous URL. Mitigation: `MarkdownBuilderTests` covers the native `IsSafeUri` allow-list (javascript/relative/data scheme blocking) and `SanitizeUrlTests` covers the OWASP XSS filter-evasion cheat-sheet entries that apply to URL parsing.
- A logic defect in `Md4cParser` could cause infinite loop / OOM on adversarial input. Mitigation today: ~2,200 xUnit tests including 543 Yoga-style fixture cases and the upstream md4c spec tests. Mitigation in flight: a SharpFuzz harness (`tests/Reactor.Fuzz/`) covers `MarkdownHtml.Render` on every PR via the `fuzz-smoke` CI job and is being onboarded for continuous fuzzing.
- Markdown is rendered into the consuming-app's tree; the consuming app decides whether to display attacker-influenced markdown at all. **The threat is the consuming app's choice to render untrusted markdown, not the framework's. Reactor's job is to make the default rendering safe.**

### 7.5 Path markup

**File:** `src/Reactor/Core/PathMarkup.cs`.
**Activation:** app or chart code passes SVG/XAML path markup (`PathIcon(...)`, `PathElement.PathDataString`, `D3Path(...)`).

**Mitigations:** Reactor does not parse path markup. The string goes to WinUI's native path-markup converter through `XamlBindingHelper.ConvertValue(typeof(Geometry), ...)`, the same converter a XAML `Data="..."` attribute uses. It is never spliced into a XAML document, so it cannot inject markup (earlier `XamlReader.Load` call sites interpolated path icon data into XAML unescaped). Data-driven markup the converter rejects (`PathElement.PathDataString`, D3 paths) is not drawn and logs a `DiagnosticLog` warning; author-written `PathIcon` markup throws, as XAML would.

**Residual risk:** defects in the platform converter belong to WinUI. Not a trust boundary; runs at host trust level.

### 7.6 `mur` CLI

**File:** `src/Reactor.Cli/`.
**Activation:** developer command line.
**Behavior:** `mur devtools` has been removed; it only prints the winapp equivalent of each command. (The doc pipeline, which spawns doc apps under `dotnet run` and switches components through the preview endpoint above, now lives in the internal `tools/Reactor.DocPipeline` project, not in `mur`.)

**Mitigations:**

- `mur` no longer connects to any in-app server.
- Two commands make outbound calls, both developer-invoked:
  - `mur figma` calls `https://api.figma.com/` over HTTPS with the developer's Figma API key (from `FIGMA_API_KEY`, or the Figma entry of an MCP config the developer already has) in the `X-Figma-Token` header.
  - `mur loc translate` sends the `.resw` source strings it translates to GitHub Copilot through the Copilot SDK and its bundled `copilot.exe` runtime (§11), signed in as the developer.
- No auto-update.
- No SUID/elevation; runs as the invoking developer.

**Residual risk:** if `mur` were ever extended to follow URL-style attach targets (e.g., `mur attach https://...`), the threat model expands to cover network identity. **As of the audit date, no such target exists.** Adding one would require revisiting this document.

### 7.7 Inspector diagnostics on controls (`ReactorDiagnostics.SourceProperty`)

**Files:** `src/Reactor/Core/Diagnostics/ReactorSourcePublisher.cs`, `ReactorSourceFormat.cs`, `ReactorDiagnostics.Source.cs`; `src/Reactor/Diagnostics/ReactorSourceMap.StaticInfo.cs`; `build/Reactor.targets` (`$(ReactorDiagnostics)`).
**Activation:** two gates, both required. At build time, the `Reactor.DevtoolsSupport` feature switch. `$(ReactorDiagnostics)` defaults it on in Debug, Release needs `-p:ReactorDiagnostics=true`, and an explicit project setting wins. At launch, the environment variable `REACTOR_DIAGNOSTICS=1`.
**Behavior:** writes a string attached DependencyProperty (`.ReactorSource`) on each realized control. It holds the DSL call site (path, line, column), the owning component's type name, the element kind, the element key, the identifier the element was assigned to, and the component's hook variable names. Any XamlDiagnostics client attached to the process can read it. That includes WinUI DevTools, VS Live Property Explorer, and Native AOT apps, because no managed agent is involved.

**Comparison with XAML's runtime source info** (the `SrcInfo` XamlDiagnostics reports from XBF line info):

| | XAML (XBF line info) | Reactor (`ReactorSource`) |
|---|---|---|
| Default | Debug builds | Debug builds (`$(ReactorDiagnostics)`) |
| Release | Opt-in | Opt-in (`-p:ReactorDiagnostics=true`) |
| Runtime gate | Debugger / XamlDiagnostics attach | `REACTOR_DIAGNOSTICS=1` at launch (nothing is written otherwise) |
| Path form | Package-relative (`ms-appx:///Pages/Main.xaml`) | Project-relative (`Pages/Main.cs`). Solution-root-relative with `rel=root` for files outside the project. File name only with `rel=0` for files outside both. Deterministic PathMap paths (`/_/…`, `/_1/…`) are kept as they are; any other absolute path is reduced to its file name. Never an absolute developer path. |
| Readers | Processes that can attach XamlDiagnostics: the same user or an administrator | Same |
| Trimmed when off | — | Yes. The publishing code is removed from trimmed / Native AOT builds without the switch; the AOT Hello-World trim assertions pin this. |

**Mitigations:**

- Both gates are required. A shipped Release app carries no publishing code (it is trimmed). A Debug app that was not launched for inspection writes nothing.
- Paths are relativized before they are written, as XAML's are. `Element.CallSite` and `ReactorSourceMap.GetSource` keep full paths; they are in-process APIs and are not exposed through the visual tree.
- The values are developer-authored identifiers (type, variable and hook names) plus the element key. No props, no state values, no user-visible text.

**Residual risk:**

- An element **key** can be data-derived (for example a list keyed by an email address). In diagnostics mode it is readable by any same-user XamlDiagnostics client, just as it is visible in-process. Keys that are user data should not be inspected on shared machines.
- `-p:ReactorDiagnostics=true` in a Release build embeds the source-map tables (relative names and lines, plus the absolute project directory used to relativize) in the binary. Do not distribute a build made with it.

### 7.8 Built-in render-error fallback

**Files:** `src/Reactor/Core/ErrorFallback.cs`, `RenderErrorDispatch.cs`; `src/Reactor/Hosting/ReactorFeatures.cs`; `build/Reactor.targets` (`$(ReactorRenderErrorDetails)`); `src/Reactor.Advanced/Controls/DataGrid/DataGridComponent.cs` (`RenderDefaultError`).
**Behavior:** when a render throws outside an `ErrorBoundary` and the app has no `RenderErrorHandler` (or the handler returns `null`), Reactor draws its own fallback. The detailed form shows `Exception.ToString()`: type, message, stack trace and inner exceptions, which can carry paths, server or account names and data. The DataGrid's default load-error placeholder (it has no app-supplied template) follows the same rule for the exception type and message.
**Activation of the detailed form:** the `Reactor.RenderErrorDetails` feature switch, which `$(ReactorRenderErrorDetails)` defaults on in the app's Debug configuration and off otherwise (an explicit value wins), or an attached debugger. Otherwise the fallback is the neutral "Something went wrong." The `--devtools run` preview forces the detailed form on.

**Mitigations:**

- A Release build shows no exception text unless a debugger is attached. With `Trim="true"` a trimmed / Native AOT Release publish folds the switch to off.
- A configured `RenderErrorHandler` replaces the fallback; if it throws, the result is the neutral message, never the detailed form.
- `RenderErrorFallbackCallSiteTests` pins, from IL, that only the two gated dispatch methods build the detailed form and that only the devtools preview calls the override seam.

**Residual risk:**

- A Debug build, or a Release build made with `-p:ReactorRenderErrorDetails=true`, shows exception text to whoever uses it. Do not distribute either.
- The exception is logged only when the app configures `ReactorApp.AppLogger` or a host logger; the ETW `RenderError` event carries the exception type, not the message.

## 8. Threat enumeration against the internal security-review intake

The Microsoft-internal security-review intake form gave succinct answers about Reactor's security posture. This section expands each answer with evidence:

| Intake answer | Verified by | Evidence |
|---|---|---|
| "Library code executes in the consuming-domain WinUI/.NET app process, typically unelevated user-mode" | Code review of `ReactorApp.Run` and `ReactorWindow` lifecycle | No `RunAs`, no manifest requesting elevation. Reactor inherits the host process's integrity level. |
| "CLI/debug tooling runs as developer-invoked user-mode process" | Manifest review of `mur.exe`, install script behavior | No elevation, no scheduled-task install. |
| "CLI can talk to app as a debugging tool using MCP protocol over HTTP, domain-validated for localhost, with token auth" (the MCP server has since been removed; the preview server remains) | `PreviewCaptureServer.cs` | Listener prefix bound to `http://127.0.0.1:<port>/`; Host header allow-list at `IsAllowedHost`; bearer constant-time compare at `BearerMatches`. |
| "No outbound network communication beyond the above" | Repo-wide grep, plus the Copilot SDK call sites (SDK-mediated calls don't show up in a `System.Net.*` grep) | In the framework packages (`Microsoft.UI.Reactor`, `.Advanced`, `.Devtools`), the only `System.Net.*` usage is the preview `HttpListener` server above (in `src/Reactor.Devtools/`). The `mur` CLI makes two developer-invoked outbound calls (§7.6): `mur figma`'s `HttpClient` to `https://api.figma.com/`, and `mur loc translate` through the Copilot SDK to GitHub Copilot. The internal doc pipeline (`tools/Reactor.DocPipeline`, not shipped) has an `HttpClient` that targets `127.0.0.1:<port>` of a preview server it spawned itself. |
| "No unsupported or third-party components" | `ThirdPartyNoticeText.txt`, `Directory.Build.props`, `nuget.config` | Six Microsoft.* / MIT NuGet deps; four source-ported MIT/ISC OSS components (Yoga, md4c, D3, WinUIEx window hosting); no checked-in `.nupkg` binaries; `nuget.config` clears inherited feeds. |
| "No prior threat models / security reviews" | Repo audit | This document is the first formal one. README references a 275-finding internal code review — engineering review, not a threat model. |

## 9. Out-of-scope non-surfaces (with rationale)

Microsoft's internal Security Assessment policy lists six trust-boundary triggers that escalate a service into in-depth review. Reactor matches **none** of them. Each is documented here so future reviewers can verify the scope-down quickly:

| Trigger | Applicable? | Why not |
|---|---|---|
| Azure Host OS Impact | No | No Azure surface; no VM-tenant data handling. |
| Azure Service / Tenant Impact | No | No service operated by Reactor. |
| Azure Infrastructure Impact | No | No infrastructure. |
| Two network endpoints across a trust boundary | No | Only sockets are loopback dev servers; same-user same-machine; bearer-token-gated. No remote endpoint exists. |
| Sandboxed (AppContainer) → non-sandboxed | No | Reactor is a library; runs at whatever integrity level the host EXE has and does not bridge. No COM/IPC bridge to a higher-privilege helper. |
| User-mode → kernel-mode | No | No kernel surface. P/Invoke targets only stock Windows DLLs (`user32`, etc.); no custom driver, no IOCTL surface. |

## 10. Supply chain

| Channel | Risk | Mitigation |
|---|---|---|
| `nuget.org` for direct & transitive deps | Compromise of upstream feed → poisoned dep gets pulled at restore | `nuget.config` clears inherited feeds and pins to `nuget.org` + `local-nupkgs/`. Dependabot enabled (`.github/dependabot.yml`). CI `vulnerable-packages` job runs [`dotnet list package --vulnerable`](https://learn.microsoft.com/dotnet/core/tools/dotnet-list-package) on every PR and fails on High/Critical findings in shipped projects. Findings in `samples/`, `tests/`, `tools/` and `docs/` projects, none of which is packed or shipped, are logged but don't fail the job. |
| Source-ported OSS (Yoga / md4c / D3 / WinUIEx) | Upstream defect ported in by hand without notice | `ThirdPartyNoticeText.txt` lists each; `cgmanifest.json` registers them with Component Governance so upstream advisories surface internally. |
| GitHub repo → NuGet publish | Compromised CI builds malicious package | The OneBranch official pipeline builds, signs, and publishes the packages to nuget.org behind an approval-gated release stage. It holds no GitHub credential. A maintainer then runs `tools/Publish-GitHubRelease.ps1` with their own `az` and `gh` logins. It only accepts a succeeded run of that pipeline for the tag, built from the tag's commit with the version parameter left as `auto`, whose approval-gated nuget.org publish stage succeeded. The one exception is `-ManualNuGetUpload`, for when the push itself fails (for example, on an expired API key) and a package owner uploads the signed packages by hand with the release owner's agreement. It needs an explicit `-BuildId`, requires the stage's approval and compliance check to have passed and the nuget.org push to be the only failure, and then checks that nuget.org's packages have Microsoft's author signature and the same files as the run's signed ones. It refuses any file that isn't Microsoft-signed (NuGet author signature, a VSIX package signature that covers every part and has a trusted code-signing certificate chain, and Authenticode on every `.dll`/`.exe` and the kit's scripts, each with the certificate organization exactly `Microsoft Corporation`; checks in `tools/SignatureChecks.ps1`, which the OneBranch VSIX job also runs). No folder inside a package is exempt. The script only creates a draft, and the release owner publishes it after review. `.github/workflows/release.yml` has a read-only token, builds unsigned validation copies that stay workflow artifacts, and uses only GitHub-published actions. BinSkim (PR #365) and CodeQL provide additional verification. |
| `GitHub.Copilot.SDK 1.0.22` transitive | Ships a third-party native `copilot.exe` runtime bundle (`runtimes/<rid>/native/`), downloaded at build time from the github/copilot-cli GitHub releases and SHA-256-verified against the release's `SHA256SUMS.txt`, without Control Flow Guard | Known; tracked under the BinSkim follow-up. Not Reactor-authored. The binary is only present in the `mur` CLI publish artifact, not in the framework NuGet. |
| Developer-downloaded skill-kit zip | Tampering between Microsoft and developer | The kit on each GitHub release comes from the OneBranch official build, with Authenticode-signed `mur` binaries and installer script. The skill markdown, `mur`'s JSON config files and the zip container are unsigned (see [§7.3](#73-skill-kit-installer)). |

## 11. Known open items / questions for internal security review

1. **Unsigned assets on earlier releases (accepted).** New GitHub releases carry only files the OneBranch official pipeline signed, including a signed `Reactor.VsExtension.vsix`, attached by `tools/Publish-GitHubRelease.ps1` after it verifies them. Releases up to and including v0.1.0-preview.18 keep their unsigned `.nupkg`, `.snupkg`, `reactor-skill-kit-<v>.zip` and `Reactor.VsExtension.vsix` assets built by GitHub Actions. That is a deliberate decision: those assets stay as published and won't be removed.
2. **`copilot.exe` BinSkim findings** (BA2008, no CFG) are upstream from `GitHub.Copilot.SDK`. Now scoped out of the BinSkim scan via the `runtimes/<rid>/native/` exclude in `release.yml`. Open question: should we also escalate upstream to the Copilot SDK team for a hardened build?
3. **Continuous fuzzing.** A SharpFuzz harness for `MarkdownHtml.Render` / `Md4cParser` is in-tree (`tests/Reactor.Fuzz/`) with a smoke-test CI gate. Onboarding to a continuous-fuzzing service is the planned next step; open question is whether onboarding is required for the *experimental* release or can be deferred to first GA.
4. **Devtools MCP authorization model.** Closed: the in-app MCP server has been removed; agents use the winapp CLI instead.
5. **Scope-down sign-off.** Confirm that Reactor's runtime profile — no production network surface, no privilege transition — places it outside the in-depth-review trigger criteria and that any future surface change requires this document to be re-reviewed.

## 12. References

- [`README.md`](../../README.md) — high-level framing, experimental status note
- [`AGENTS.md`](../../AGENTS.md) — repo conventions, test tiers, AOT posture
- [`SECURITY.md`](../../SECURITY.md) — Microsoft vulnerability reporting policy
- [`ThirdPartyNoticeText.txt`](../../ThirdPartyNoticeText.txt) — OSS attributions for Yoga / md4c / D3 / WinUIEx and NuGet deps
- [`src/Reactor.Devtools/PreviewCaptureServer.cs`](../../src/Reactor.Devtools/PreviewCaptureServer.cs) — dev preview server
- [`src/Reactor.Advanced/Markdown/MarkdownBuilder.cs`](../../src/Reactor.Advanced/Markdown/MarkdownBuilder.cs) — native `Markdown()` renderer + URL allow-list (`IsSafeUri`)
- [`tests/Reactor.Markdown.TestRenderer/MarkdownHtml.cs`](../../tests/Reactor.Markdown.TestRenderer/MarkdownHtml.cs) — test-only CommonMark/spec HTML renderer + URL sanitizer
- [`tools/install-skill-kit.ps1`](../../tools/install-skill-kit.ps1) — installer with guard-rails
- [`tools/Publish-GitHubRelease.ps1`](../../tools/Publish-GitHubRelease.ps1) — creates the draft GitHub release from the OneBranch official run's signed files after verifying them
- [`tools/SignatureChecks.ps1`](../../tools/SignatureChecks.ps1) — Microsoft signature checks shared by that script and the OneBranch VSIX job
- [`tools/ReleaseChecks.ps1`](../../tools/ReleaseChecks.ps1) — release version guard and package checks shared by the OneBranch build and `release.yml`
- [`tests/Reactor.Tests/Markdown/SanitizeUrlTests.cs`](../../tests/Reactor.Tests/Markdown/SanitizeUrlTests.cs) — URL-sanitizer regression tests
- [`tests/Reactor.Fuzz/`](../../tests/Reactor.Fuzz/) — SharpFuzz harness for `MarkdownHtml.Render`

## 13. Change log

| Date | Author | Change |
|---|---|---|
| 2026-05-21 | Chris Anderson | Initial draft for internal security-review intake. Captures runtime baseline at commit `2335e75f`. |
| 2026-10-02 | Copilot (for the WinUI DevTools effort) | §7.7: inspector diagnostics published on controls (`ReactorSource`); XAML source-info parity (gating, relative paths). |
| 2026-11-19 | Copilot | §2, §7.5, §11, §12: `PathDataParser` removed; path markup goes to WinUI's native converter instead of `XamlReader`/Reactor parsing; its fuzz target is gone. |
| 2026-12-14 | Copilot | §7.8: built-in render-error fallback and the DataGrid's default load-error placeholder show exception details only in Debug builds (`$(ReactorRenderErrorDetails)`) or under a debugger (issue #1291). |
| 2026-12-14 | Copilot | §6.2, §7.2: I/O timeouts are 10–15 s; §7.2 cites members instead of line numbers. Header links the customer-facing [Security guide](../guide/security.md). |
| 2026-12-15 | Copilot | §3, §4, §7.3, §10, §11, §12: GitHub releases carry only the OneBranch official build's signed files, attached by `tools/Publish-GitHubRelease.ps1` after it checks the run and every signature; GitHub Actions publishes nothing and uses no third-party action in `release.yml`; the VSIX is built and signed in OneBranch (issues #1865, #599). |
| 2026-12-28 | Copilot | §10: `-ManualNuGetUpload` lets a GitHub release follow a hand upload of the signed packages when only the approved nuget.org push failed (PR #1977). |
