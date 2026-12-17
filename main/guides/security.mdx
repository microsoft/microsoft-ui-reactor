---
title: "Security"
description: "What to keep in mind about security when you build and ship an app with Reactor."
---

Reactor is a library. It runs inside your app's process, with your app's
permissions, and has no service or helper process of its own. Most of what
keeps a Reactor app safe is the same as for any WinUI app. This page covers
the places where Reactor itself is involved: developer tooling that must stay
out of the builds you ship, what users see when a render fails, and content
your app passes to Reactor.

| Area | What to do |
|---|---|
| [Devtools](#keep-devtools-out-of-shipped-builds) | Reference `Microsoft.UI.Reactor.Devtools` and set `Reactor.DevtoolsSupport` only in Debug builds. Don't distribute a Debug build, or a build made with `-p:ReactorDiagnostics=true`. |
| [Render errors](#decide-what-users-see-when-a-render-fails) | Ship a Release build, never one with `ReactorRenderErrorDetails=true`, and keep exception details out of any `RenderErrorHandler` you set. |
| [Markdown](#treat-markdown-from-outside-the-app-as-untrusted) | Keep the default HTML handling, and decide whether remote images may load. |
| [Localized strings](#localized-strings-are-trusted-content) | Review `.resw` files like code. Pass user data as message arguments. |
| [Packages](#get-signed-packages) | Install Reactor from nuget.org, or from a GitHub release made from the signed build, and check the Microsoft signature. |
| [Reporting](#report-a-vulnerability) | Report vulnerabilities privately, not in a public issue. |

## What Reactor does at run time [#what-reactor-does-at-run-time]

- **No network access of its own.** The `Microsoft.UI.Reactor` and
  `Microsoft.UI.Reactor.Advanced` libraries make no network requests and send
  no telemetry. WinUI still downloads an image when you give it an `http` or
  `https` URL, for example with `Image("https://...")`.
- **Diagnostics stay on the machine.** Reactor's events go to ETW, where only a
  local trace session or an in-process `ReactorTrace.Subscribe` listener sees
  them. Error events carry the exception type, never the message, because
  messages can contain paths and user data. Don't add the message back when
  you forward events to your own logs. [Diagnostics](/microsoft-ui-reactor/main/tools/diagnostics) has the
  details.
- **No listening ports unless you turn on devtools.** The only servers Reactor
  starts are the devtools servers described below, and only in a build and a
  launch where you turned them on.

## Keep devtools out of shipped builds [#keep-devtools-out-of-shipped-builds]

[Devtools](/microsoft-ui-reactor/main/tools/devtools) give a developer, or an AI agent, control of the
running app. The MCP server that `--devtools run` starts can read the visual
tree, hook state, screenshots and the app's captured console and debug output.
It can also click, type, change properties and call event handlers. The
preview server that editor extensions use serves screenshots of the window and
can switch the component on screen.

Devtools turn on only when all three of these are true:

1. The app references the `Microsoft.UI.Reactor.Devtools` package.
2. The `Reactor.DevtoolsSupport` build switch is on. The `Microsoft.UI.Reactor`
   package turns it on in Debug builds and off in every other configuration.
   With the switch off, devtools can't start, and a trimmed or Native AOT
   build removes their code.
3. The app is started with a `--devtools` argument. Without the package or
   the switch, that argument prints an error and the app exits with code 2.

Keep the package, and the `Reactor.DevtoolsSupport` switch if you set it
yourself, in a Debug-only `ItemGroup`:

```xml
<ItemGroup Condition="'$(Configuration)' == 'Debug'">
  <PackageReference Include="Microsoft.UI.Reactor.Devtools" Version="0.1.0-preview.18" />
  <RuntimeHostConfigurationOption Include="Reactor.DevtoolsSupport" Value="true" Trim="true" />
</ItemGroup>
```

A switch set to `true` outside that condition turns devtools on in every
configuration, Release included. Never hand a Debug build to users either.
Anyone who can start it can start it with `--devtools`. Don't ship a build
made with `-p:ReactorDiagnostics=true`. That property turns the devtools
switch on even in Release, and it also embeds source-map tables in the
binary, including the project's absolute path on the build machine.

Before you ship, check the publish folder. It should have no
`Microsoft.UI.Reactor.Devtools.dll`. In a build that isn't Native AOT,
`<YourApp>.runtimeconfig.json` should not set `"Reactor.DevtoolsSupport"` to
`true`.

### How the devtools servers are protected [#how-the-devtools-servers-are-protected]

While a devtools session runs, its servers have these defenses:

| Defense | What it does |
|---|---|
| Loopback only | The servers listen on `http://127.0.0.1:<port>/`, so other machines can't reach them. |
| Per-launch token | Each launch creates a random 256-bit token, and every request that reads or changes anything must send it as `Authorization: Bearer <token>`. |
| Host check | Requests that name a host other than `127.0.0.1` or `localhost` are rejected. This blocks DNS rebinding from a web page. |
| Origin check | Requests from a web page that isn't on loopback or a VS Code webview are rejected. MCP tool calls must also be JSON `POST` requests, which a plain web form can't send. |
| Limits | Request size, the number of requests handled at once, and slow connections are all capped. |

[`INTERNALS.md`](https://github.com/microsoft/microsoft-ui-reactor/blob/main/src/Reactor.Devtools/INTERNALS.md#security-model)
lists the exact checks, their order and their limits.

The MCP token is written, with the endpoint, to a lock file under
`%TEMP%\reactor-devtools\`. The preview server prints its token on the app's
standard output. That is how `mur devtools` and the editor extensions find
them. With `--mcp-transport stdio` the MCP server opens no port, and only the
process that started the app can send it tool calls. The editor-extension
modes (`--vscode` and `--embed`) still start the preview server on loopback,
with its own token.

> **Caveat:** The token keeps out web pages. It doesn't keep out programs running under your
> own Windows account, or an administrator, because they can read the lock file
> in your `%TEMP%` folder or the app's output. Other users can't read them as
> long as `%TEMP%` and the app's output stay private to you, which is the Windows
> default. While a session runs, treat it as giving full control of the app to
> anything running as you. Don't run devtools next to code you don't trust, and
> don't expose the port beyond loopback with a reverse proxy, an SSH remote
> forward or a container port published on `0.0.0.0`.

The same build switch gates inspector diagnostics. In a process started with
`REACTOR_DIAGNOSTICS=1`, Reactor writes each control's source location,
component and hook names, and element key where XAML diagnostics tools can
read them. Element keys can come from your data, for example a list keyed by
email address, so don't inspect such an app on a shared machine.

## Decide what users see when a render fails [#decide-what-users-see-when-a-render-fails]

When a component throws while rendering and no `ErrorBoundary` catches it,
Reactor replaces the failed content with a fallback. Without a
`RenderErrorHandler`, or when the handler returns `null`, that is Reactor's
built-in fallback. It shows the exception text, stack trace included, in a
Debug build of your app or whenever a debugger is attached. In a Release build
without a debugger, which is how a shipped app runs, it shows a neutral
"Something went wrong." message instead. The DataGrid's default load-error
placeholder follows the same rule. The `--devtools run` preview always shows
the details, which is another reason to keep devtools out of shipped builds.

The `ReactorRenderErrorDetails` MSBuild property overrides that default. Never
ship a build made with `ReactorRenderErrorDetails=true`, because it shows the
exception text to your users even in Release.

To show your own message, set a `RenderErrorHandler`. You can set one
app-wide with `ReactorApp.DefaultRenderErrorHandler`, per window, or per host.
The handler receives the exception, the failing component's name and where
the failure happened, and returns the element to show. Log the exception
from the handler and show users a generic message. Reactor only logs it for
you when you set `ReactorApp.AppLogger` or the host's own logger, and none is
set by default. Don't put the exception message or stack trace in the element
you return. They can contain file paths, data the app was working on, or
details about your code. If the handler itself throws, Reactor shows the
neutral message.

[Advanced patterns](/microsoft-ui-reactor/main/guides/advanced#app-wide-render-error-handling) shows how to
set the handler, and the
[render errors reference](/microsoft-ui-reactor/main/reference/components/render-errors) lists every
member of `RenderError`.

## Treat Markdown from outside the app as untrusted [#treat-markdown-from-outside-the-app-as-untrusted]

`Markdown(...)`, in the `Microsoft.UI.Reactor.Advanced` package, turns
Markdown into WinUI elements, not HTML. Markup and script in the input never
run. When the text comes from users, the network or another app:

- **Keep the default HTML handling.** Raw HTML is shown as plain text. If you
  set `MarkdownOptions.HtmlBlock`, your callback gets the raw HTML, and making
  it safe is up to you.
- **Only some links and images survive.** A link or image keeps its target only
  when it is an absolute `http`, `https` or `mailto` URI. For anything else,
  such as `javascript:`, `file:`, a custom protocol or a relative URL, a link
  becomes plain text and an image is left out. A `MarkdownOptions.LinkBuilder`
  only sees links that passed this check.
- **Remote images load when shown.** An image with an `http` or `https` source
  makes the app download it, which tells that server the image was viewed. Set
  `MarkdownOptions.Image` to block or replace remote images if that matters
  for your content.
- **Large input throws.** Input over `MarkdownOptions.MaxInputBytes` (4 MiB by
  default) throws an `ArgumentException` as soon as `Markdown(...)` is called.
  Check the size before you call it. An `ErrorBoundary` only catches it when
  `Markdown(...)` is called inside a child component rendered under the
  boundary.

See [Markdown](/microsoft-ui-reactor/main/controls/text-and-media#markdown-reactor-original) for the control
itself.

## Localized strings are trusted content [#localized-strings-are-trusted-content]

`ReswResourceProvider` reads `.resw` files at run time from the `Strings`
folder next to the app, as `Strings/<locale>/<namespace>.resw`. That includes
`Reactor.resw`, which overrides the text Reactor itself shows, such as dialog
buttons, validation messages, the "Something went wrong." message and what
screen readers announce. Whoever can change those files controls the text
your app shows, so review translations the way you review code, and protect
the install folder the way you protect your binaries.

With `RichMessage`, the message pattern also decides which of your tag
factories run and what text each one receives. Treat that text as text to
display. Never use it as a URL, a file path or a command.

Put user data in message arguments, never in the pattern, and pass it as a
`string`, calling `ToString()` yourself on anything else. Keep each
placeholder in the text, not inside tag markup such as `<{name}>`.
`RichMessage` treats a string argument as text: `<`, `>` and `&` in it show as
typed and can't create a tag. Reactor also removes bidirectional override and
isolate characters (U+202A to U+202E and U+2066 to U+2069) from every
formatted message. That blocks the usual ways of making text display in a
misleading order, but other directional marks are left alone. See
[Localization](/microsoft-ui-reactor/main/guides/localization) for the localization APIs.

## Get signed packages [#get-signed-packages]

Install Reactor from nuget.org. Microsoft builds those packages in its
official release pipeline. The assemblies inside them are Authenticode-signed,
each package carries a Microsoft author signature, and nuget.org adds its own
repository signature. See [Check a file yourself](#check-a-file-yourself)
below for how to confirm them.

Releases made from that signed build also attach files to their GitHub
release:

- The same three packages, from the same build. They carry the Microsoft
  author signature but not nuget.org's repository signature, which nuget.org
  adds only to its own copies.
- `reactor-skill-kit-<version>.zip`. Its `mur` binaries and
  `install-skill-kit.ps1` are Authenticode-signed. The skill files, `mur`'s
  `.json` config files and the zip itself aren't.
- `Reactor.VsExtension.vsix`, the Visual Studio extension. The VSIX package is
  signed by Microsoft, and every DLL inside it has a Microsoft Authenticode
  signature. It isn't on the Visual Studio Marketplace.

A release made this way has no `.snupkg` files. Older GitHub releases do, and
every file attached to them (the packages, the skill-kit zip and the Visual
Studio extension) is unsigned. Until a release from the signed build is out,
nuget.org is the only signed source. Packages you build yourself with
`mur pack-local` are unsigned too. Use unsigned files only for testing.

A maintainer creates each signed release with a script that checks all of
these signatures before it attaches anything.

### Check a file yourself [#check-a-file-yourself]

A valid signature only proves the file hasn't changed since someone signed
it. To know that someone is Microsoft, the signer's certificate must have
exactly one organization, and it must be `Microsoft Corporation`. Text that
merely contains it, such as `O=Microsoft Corporation Services`, doesn't count.
The repository's
[`tools/SignatureChecks.ps1`](https://github.com/microsoft/microsoft-ui-reactor/blob/main/tools/SignatureChecks.ps1)
makes those checks for you. It's the same code the release script uses. Each
command below throws if a check fails. The commands pass full paths, because
the functions hand them to .NET, which doesn't know PowerShell's current folder.
Load the file in PowerShell 7 on Windows:

```powershell
. .\SignatureChecks.ps1
```

- **Packages.** Checks the package signatures and that the author signature
  is Microsoft's:

  ```powershell
  Assert-MicrosoftNuGetAuthor (Convert-Path .\Microsoft.UI.Reactor.<version>.nupkg) 'Microsoft.UI.Reactor'
  ```

- **Skill kit.** Before you run the installer, check every `.dll`, `.exe` and
  PowerShell script in the zip. It prints how many files it checked:

  ```powershell
  Assert-SignedContents (Convert-Path .\reactor-skill-kit-<version>.zip) $env:TEMP -Scripts
  ```

  The skill files and `mur`'s `.json` files aren't signed, so no check can
  tell you whether they changed.
- **Visual Studio extension.** The VSIX package signature isn't Authenticode,
  so check it separately from the DLLs inside:

  ```powershell
  Assert-MicrosoftOpcSignature (Convert-Path .\Reactor.VsExtension.vsix) 'Reactor.VsExtension.vsix'
  Assert-SignedContents (Convert-Path .\Reactor.VsExtension.vsix) $env:TEMP
  ```

  The first command checks that the package signature verifies, covers every
  part of the package, and comes from a Microsoft certificate that chains to
  a trusted code-signing root. The second checks every DLL inside.
## Report a vulnerability [#report-a-vulnerability]

Don't report security vulnerabilities in public GitHub issues. Follow
[SECURITY.md](https://github.com/microsoft/microsoft-ui-reactor/blob/main/SECURITY.md)
in the repository, which explains how to report them to Microsoft privately.

## Next Steps [#next-steps]

- **[Devtools](/microsoft-ui-reactor/main/tools/devtools)**: set up devtools and the `--devtools` launch modes
- **[Packaging](/microsoft-ui-reactor/main/guides/packaging)**: publish a Release build of your app
- **[Native AOT](/microsoft-ui-reactor/main/guides/native-aot)**: keep devtools out of, or deliberately in, an AOT build
- **[Advanced patterns](/microsoft-ui-reactor/main/guides/advanced#app-wide-render-error-handling)**: app-wide render error handling
- **[Diagnostics](/microsoft-ui-reactor/main/tools/diagnostics)**: Reactor's ETW events and what they contain
