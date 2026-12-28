# Manual smoke checklist for Reactor VS Extension (Tier C.1)

> ⚠️ **Roughest experimental surface.** The VSIX is intentionally the least mature part of this repo right now. Passing this checklist means "acceptable for experimental feedback", not "stable daily-driver quality".

**Must pass before every release.** GitHub releases attach the VSIX that the OneBranch official pipeline builds and signs. Release engineers should check every item below on a release-candidate VSIX and attach the results to the release PR description.

## Setup

1. Build the full installable VSIX with desktop MSBuild:

   ```powershell
   pwsh -File src\vs-reactor\Build-Vsix.ps1
   ```

2. Install the VSIX into the Experimental hive:
   - Open `src\vs-reactor\Reactor.VsExtension\bin\Debug\Reactor.VsExtension.vsix`.
   - Choose **Visual Studio 2026 — Experimental Instance**.
   - Complete installation and restart the Experimental Instance if prompted.

3. Launch the Experimental hive:

   ```powershell
   devenv /RootSuffix Exp
   ```

   A new hive first asks you to sign in. You can skip that. If it shows an account window that
   closes Visual Studio when you dismiss it, start the normal Visual Studio once, then try again.

4. If **View > Other Windows > Reactor Preview** is missing, or Visual Studio says the
   `ReactorPackage` package did not load correctly (this happens after replacing an older version),
   close the Experimental instance, update its configuration, then start it again:

   ```powershell
   devenv /RootSuffix Exp /updateconfiguration
   ```

   On Visual Studio 18.8 this can finish its work but never exit. See
   [below](#devenv-updateconfiguration-hangs-on-visual-studio-188). After about two minutes, end that
   `devenv` process and carry on.

5. Items 6 and 7 need more than Minesweeper has. It has no ComboBox, and its other components take
   props, so they can't render on their own. Temporarily add two small components without props, each
   in its own file and one with a ComboBox. The solution has to be saved for the preview to start by itself.

## Checklist

The times below are for a project that has already been built. The first start builds the project,
and for an in-repo sample Reactor itself, so allow about two minutes (83 s at preview.19). The first
hot reload and the first respawn in a session are slower too. Record the times you see.

- [ ] 1. Launch Exp hive. Tool window opens. Placeholder visible.
- [ ] 2. Open a Reactor sample project (`samples/apps/minesweeper`) and one of its component files. Opening the tool window then starts the preview. If it was already open, choose **Preview Active File**.
- [ ] 3. Status reaches "Live": within about two minutes the first time, then within 15s after **Stop Preview** and **Preview Active File**. Mouse click registers.
- [ ] 4. Type into a TextBox. Backspace/arrow keys work.
- [ ] 5. Tab traversal between focusable controls works.
- [ ] 6. ComboBox opens a popup; the popup may extend outside the placeholder rect.
- [ ] 7. The dropdown shows the running component. Opening another component's file switches to it. Then pick a component in the dropdown: the preview switches, and stays on it when you open other files, after ↻ and after item 9's respawn. The dropdown must show the right name each time, not just the preview. Then restart the preview from the menu, open a new component file that doesn't compile, and pick its component: a message appears above the preview, the app stays usable, and the dropdown goes back to the running component. Fix the file, select ↻ and pick it again: it shows, and the message goes away.
- [ ] 8. Edit a Render body, save → embedded UI refreshes in place (L1 hot reload). The first one can take over 15s.
- [ ] 9. Change a type's shape (for example, add an interface to a component), save → child respawns within ~15s (the first one can take about 40s), placeholder HWND survives (L2 respawn).
- [ ] 10. Click ↻ → status returns to "Live" within ~15s.
- [ ] 11. Float the tool window. Drag across monitors at different DPIs. No blur, no input drop.
- [ ] 12. Force-close VS (Task Manager). Within 1s, dotnet watch + child are gone (verify in Task Manager).
- [ ] 13. UIA: open inspect.exe, walk to the tool window → the WinUI tree is visible. Narrator can hop between focusable elements.

## Known gaps from Block 0b residual matrix

- **#19 elevation mismatch** — Phase 1 now refuses embedded preview when Visual Studio is elevated and shows an actionable error. Verify the message during smoke if elevation handling changed.
- **#20 ARM64 native** — still depends on Reactor shipping an ARM64 native package. Phase 1 VSIX packaging targets amd64; ARM64-native validation remains deferred until an ARM64 nupkg is available.

## Tier B SDK test status

Tier B is partially running under `dotnet test src\vs-reactor\Tests\Reactor.VsExtension.SdkTests\Reactor.VsExtension.SdkTests.csproj`: 3 pass, 3 are intentionally skipped.

Running coverage for Tier A with `--collect:"XPlat Code Coverage"` is not currently available in this project; `dotnet test` reports `Unable to find a datacollector with friendly name 'XPlat Code Coverage'`.

Current Tier B gaps:

- `Commands_DispatchedThroughOleCommandTarget` is skipped because `Microsoft.VisualStudio.SDK.TestFramework` does not surface `IMenuCommandService` through `AsyncPackage.GetServiceAsync` under `dotnet test`.
- `Package_FindsToolWindowAsync_ReturnsInstance` is skipped because the lightweight SDK harness does not provide enough `IVsUIShell` frame services for `AsyncPackage.FindToolWindowAsync`.
- `Package_OnSolutionClose_DisposesLauncher` is skipped because it requires a real `IVsSolution` event source; Tier C.1 covers the user-visible close/cleanup behavior.

Tier A discovery currently finds 64 tests in `src\vs-reactor\Tests\Reactor.VsExtension.Tests` (63 passing, 1 environment-gated elevation skip on this machine).

## Install troubleshooting

### Side-by-side install conflict — menu silently disappears

If the Reactor Preview menu entry (View → Other Windows → Reactor Preview) does
not appear after installing a new version of the VSIX, the most common cause is
that **multiple copies of the same package GUID are installed simultaneously**
(e.g., one per-user under `%LocalAppData%\Microsoft\VisualStudio\<MajorMinor>_<InstanceHash>\Extensions\<random>\`
and one machine-wide under `C:\Program Files\Microsoft Visual Studio\<MajorVersion>\<Sku>\Common7\IDE\Extensions\<random>\`).
Visual Studio detects the GUID collision and silently disables all of them — no
ActivityLog error is produced for this case.

To recover, run the bundled clean reinstaller:

```powershell
pwsh -File src\vs-reactor\Reinstall-Vsix.ps1
```

`Reinstall-Vsix.ps1` builds the VSIX (via `Build-Vsix.ps1`), removes every
existing `Microsoft.UI.Reactor.VsExtension.*` folder under both the per-user and
the machine-wide extension roots, touches `extensions.configurationchanged` to
force a pkgdef re-merge on the next VS launch, and reinstalls the freshly-built
VSIX silently into the highest-version VS instance reported by `vswhere`. Pass
`-VsInstanceId <id>` to target a specific install. Skip `-SkipBuild` if the
VSIX is already current.

It exits with:

| Code | Meaning |
| --- | --- |
| `0` | VSIX installed and `devenv /updateconfiguration` completed. |
| `1` | Needs developer action — build, `vswhere`, or `VSIXInstaller` failure; VS already running; or duplicate installs detected (VS silently disables all of them, so this is *not* a success). |
| `3` | VSIX installed, but `devenv /updateconfiguration` did not complete — it timed out and was terminated, or `devenv.exe` was not found. The extension is usable; the menu merge needs one manual VS launch. |

`bootstrap.ps1` and `mur upgrade` both treat `3` as a warning and carry on, and
neither prints `[ok]` for it. `0` therefore really does mean "installed and
merged". `tests/vs_reactor/ci/BootstrapExitCode.Tests.ps1` fails if this table
and the script's exit statements ever disagree.

After it completes, launch VS once with `devenv /updateconfiguration` if the
menu still does not appear — that forces a synchronous pkgdef merge before the
shell starts.

### `devenv /updateconfiguration` hangs on Visual Studio 18.8

On VS **18.8** (`18.8.12023.21` and later in that band), `devenv /updateconfiguration`
never returns — it does the work but does not exit. VS 18.7 completes the same
call in 27–99 s. `Reinstall-Vsix.ps1` therefore treats the timeout as an expected
outcome on 18.8: it waits `-UpdateConfigurationTimeoutSec` (default 120), then
terminates the whole `devenv` process tree, sweeps any leftover process it
recorded as belonging to *that* tree, reports whether the name is clear, and
exits `3`.

That sweep matters. `Process.Kill()` with no argument kills only the top process
and returns without waiting, so the second `devenv` that `/updateconfiguration`
spawns used to survive and make every later run of this script fail its
"Visual Studio is running" guard (issue #1074). The sweep is **attributed, not
name-matched**: it acts only on processes it recorded as descendants of the
`devenv` it started, so an IDE you opened during the wait is never touched. A
`devenv` it cannot attribute is *reported* — that is what the "still running
after the sweep" warning is. The logic lives in `VsProcessLib.ps1` and is
covered by `tests/vs_reactor/ci/VsProcessLib.Tests.ps1` (run by the *VS
extension script tests* workflow, under both PowerShell 7 and Windows
PowerShell 5.1).

If you see `Visual Studio is running (PIDs: ...)` on a machine where you have no
IDE open, check the reported start times: a process seconds old is a leftover
from a hung `/updateconfiguration`, and killing it is safe.

### `NoApplicableSKUsException` on VS 2026

VS 2026 uses new SKU product IDs (`Microsoft.VisualStudio.Product.{Community,Pro,Enterprise}`)
and `arm64` ProductArchitecture on Windows 11 ARM64. The Reactor Preview VSIX
manifest declares both the `Microsoft.VisualStudio.{Community,Pro,Enterprise}`
IDs and the `.Product.*` IDs, and both `amd64`
and `arm64` architectures. If you see `NoApplicableSKUsException` on a fresh
install, your VSIX is older than 0.1.2 — rebuild with `Build-Vsix.ps1`.

## Reporting results

Attach the completed checklist, machine details, VS version, Windows version, WinAppSDK/Reactor package version, and any screenshots/logs to the release PR description.
