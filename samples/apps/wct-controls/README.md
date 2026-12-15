# WCT × Reactor — Control Gallery

A gallery app (modelled on the Windows Community Toolkit sample app) that wraps 25 real **Windows Community Toolkit** controls using `Reactor.Wrappers.Generator` and small public adapters. A `NavigationView` lists the controls; each gets its own self-contained page (its own Reactor `Component`), so its demo state is isolated and it mounts/unmounts as you navigate.

The sample deliberately qualifies each wrapper factory (`SettingsCardElement.SettingsCard`,
for example). These remain Toolkit controls even when Reactor offers a similarly named
built-in factory.

> **Shipping Settings controls.** `SettingsCard` and `SettingsExpander` also ship, with a
> curated API (string or rich header, `IconData` icons, `Command` cards, a UI Automation Invoke
> fix), in `Microsoft.UI.Reactor.Advanced` as `Microsoft.UI.Reactor.Advanced.Factories.SettingsCard`
> / `SettingsExpander`. They are generated the same way, in descriptor-only mode. This sample keeps
> its own full-wrapper versions because they show the generator's annotations, and the
> `tests/ToolkitCompatibility` matrix checks their header-ownership rules.

## Run

```powershell
dotnet run --project samples/apps/wct-controls -p:Platform=x64 -p:RuntimeIdentifier=win-x64
```

Select a page directly with `-- --page range` (or any ID in
`SamplePages.Routes`). Unknown routes fail rather than opening a different page.
Each page root has the automation ID `Page.<ControlName>`.

(Needs a desktop Windows session — it opens a real WinUI 3 window. `CameraPreview` degrades gracefully when no camera is available, reporting through `PreviewFailed`.)

## What it demonstrates

The point of the sample is the **wrapper generator**. Each `[GenerateReactorWrapper(typeof(...))]` partial record in [`WctControls.cs`](WctControls.cs) names a concrete WCT control type (e.g. `typeof(CommunityToolkit.WinUI.Controls.SettingsCard)`) and is filled in by the source generator with one init-property per surfaced control property, child/items slots, `On{Event}` callbacks, a `ControlDescriptor`, Pattern-A registration, a parameterized factory method named after the control, and fluent modifiers such as `.Click(...)` in a generated `{Element}Extensions` class. The interesting controls each highlight a different wrapper annotation:

| Control | Annotation shown | Why |
| --- | --- | --- |
| `SettingsCard` | none beyond `Exclude = { "CommandParameter" }` and `[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]` | everything is inferred: text-or-element `header:`/`headerContent:` and `description:`/`descriptionContent:`, `IconData` icon slots (`headerIcon: FontIcon(...)`, `actionIcon:`), `onClick` turning on `IsClickEnabled`, a Reactor `command:`, and fluent modifiers (`.ActionIcon(...)`, `.ContentAlignment(...)`). See [Settings cards](#settings-cards) |
| `SettingsExpander` | `[WrapControlled]` for `IsExpanded` | inferred text-or-element header and description, `IconData` header icon, `Content` / `ItemsHeader` / `ItemsFooter` slots alongside the items; expansion state stays in the parent via `Expanded` / `Collapsed` |
| `Segmented` | `[WrapControlled("SelectedIndex", ChangedEvent = "SelectionChanged")]` | two-way bind a value whose change event doesn't follow the `{Prop}Changed` convention |
| `CameraPreview` | `[WrapLifecycle]` + `[WrapEvent("PreviewFailed", Arg = "Error")]` | start after `Loaded`, serialize stop/capture cleanup with startup, and project failures into a callback |
| `TokenizingTextBox`, `RichSuggestBox` | `Exclude = new[]{ "Items" }` | opt out of the auto items slot for an internally-managed collection |
| `RadialGauge`, `ColorPicker` | (none) | the `{Prop}Changed` convention auto-pairs `Value` / `Color` as two-way controlled props |
| `RangeSelector` | `[WrapControlled]` on `RangeStart` and `RangeEnd`, both using `ValueChanged` | observe pointer-driven endpoint changes and reassert supplied parent state without reconciliation echoes; keyboard limitation below |
| `SwitchPresenter` | (none) | populate the native `SwitchCases` collection and drive `Value`; leave the generated content slot unset so Toolkit owns selection |
| layout panels (`UniformGrid`, `DockPanel`, `WrapPanel`, `StaggeredPanel`) | (none) | children flow through the generated panel slot; the DockPanel example uses the Toolkit's default left docking |
| `ConstrainedBox`, `LayoutTransformControl` | (none) | a single reconciled content child; both controls affect layout |

See the comments in [`WctControls.cs`](WctControls.cs) for the full rationale on every wrapped control.

Content-like `object` properties (`Header`, `Description`, `Footer`, or any with a `{Prop}Template`)
are inferred as text-or-element pairs (`header:` / `headerContent:`), and `UIElement` properties as
element slots. Other `object` properties (`ItemsSource`, `CommandParameter`) are raw native values:
passing a Reactor `Element` to one does **not** mount it.
Omitted `isExpanded` and `isClickEnabled` remain `Optional<bool>.Unset`, not
explicit `false`: the Toolkit owns omitted expansion state, and styles can
provide an omitted click-enabled value. The exception is `onClick` (or a `command:`
with an action): while it is set, the generated wrapper writes `IsClickEnabled = true`
unless `isClickEnabled` is supplied.

### Settings cards

`SettingsCard` and `SettingsExpander` are bare generated wrappers. A string `header:` or
`description:` stays a native string, so the Toolkit keeps its own accessible naming: a
non-clickable card is an unnamed group whose content is named after the header, and a
clickable card is a button named after it. Both records declare `[NamesContentFrom("Header")]`,
which tells the `REACTOR_A11Y_003` analyzer about that naming, so a toggle passed as a card's
`content:` with a string header isn't reported as unlabeled. `headerContent:` / `descriptionContent:` take rich
content instead; give such a card, and its interactive content, `.AutomationName(...)`.
Each slot owns only the value it wrote: a header set by native code, `.Set(...)` or
`.OnUnmount(...)` is never reconciled or unmounted, and releasing a slot puts back the
control's own default (the Toolkit's action-icon chevron, a styled header).

The one piece of hand-written code is `WctControls.SettingsCard`, the card type the wrapper
targets. The Toolkit's automation peer reports the UI Automation Invoke pattern on a clickable
card but does not implement it (CommunityToolkit/Windows#391), so Narrator and UI Automation
clients can't invoke the card. The subclass adds that, and reports the Toolkit's runtime class
name (`[WinRTRuntimeClassName]`) so the Toolkit's style still applies. It shares the Toolkit's
name so the generated factory stays `SettingsCardElement.SettingsCard(...)`. Drop it once the
Toolkit fix ships.

## Pointer-controlled range scenario

Launch with `-- --page range`. Drag each thumb with the pointer. With
**Accept range changes** enabled, the corresponding parent endpoint and callback
count change. Disable it and repeat: the callback still records the request, but
the thumb returns to the parent's value. The other endpoint's callback count must
not increase.

**Keyboard control is not supported by this mapping.** In the pinned Toolkit
`8.3.261208`, the [thumb key handlers](https://github.com/CommunityToolkit/Windows/blob/32904d10b9718a0f68bf2468465793c89a153088/components/RangeSelector/src/RangeSelector.Input.Key.cs)
write `RangeStart`/`RangeEnd` without raising `ValueChanged`. Arrow keys can
therefore move the native thumbs without updating the parent or callback counts.
A later parent update reasserts the supplied values, but rejection is not immediate.
Do not use keyboard edits to verify this pointer-driven accept/reject scenario.

**Reset to 20–80** writes parent state without incrementing callback counts.
**Rerender unchanged range** changes only Width by 1 px, making an unchanged-parent
reconciliation observable. If native values have drifted, this restores the parent
range; one-way endpoint properties would not. Native property assignments alone
are not evidence of user-input events.

Selectors are `Toolkit.RangeSelector`, `Range.AcceptChanges`, `Range.Reset`,
`Range.Rerender`, `Range.Parent`, `Range.Callbacks`, `Range.LastChange` and
`Range.ParentUpdates`. Omitted endpoints remain uncontrolled (`Optional.Unset`);
the example supplies both endpoints deliberately.

## ContentSizer target

The ContentSizer page keeps the Toolkit control and explicitly targets the colored
sibling above the bar. The sibling's `.Ref(...)` is populated before the sizer's
`.OnMount(...)` assigns `TargetControl`; reading the ref during `Render` would be too
early. `.OnUnmount(...)` clears the target, and navigating back creates a fresh
mapping. The horizontal bar changes the sibling's height, not the containing
stack's explicit height (which remains automatic). The stack still measures to fit
its resized content. No extra size limits or orientation switches are imposed by
this sample.

## SwitchPresenter

Open `-- --page swp`. Both presenters receive the selected `Value` and real native
`CaseCollection` entries through `SwitchCases`. Loading, Ready and Error match a
`Case`; Unknown selects the first presenter's default case and clears the second
presenter's content. Select Ready again to see both presenters update in place.

The collections and their native `TextBlock` content are memoized for the page's
lifetime. Toolkit alone chooses `CurrentCase` and assigns its `Content`; the page
does not compute a selected Reactor child. Leave the generated `content` parameter
unset. Reactor preserves native content when neither render declares a child;
supplying a Reactor child would instead let its child strategy replace Toolkit's
selection. No descriptor customization or presenter reimplementation is needed.

## TokenizingTextBox

The TokenizingTextBox page filters its existing action list by case-insensitive
substring as text changes (`cal` offers only `Calendar`). An unmatched query has
no suggestions but can still become a free-text token with a comma. Clearing the
query restores the full list. Filtering changes `SuggestedItemsSource`, never the
Toolkit-owned token `Items` collection.

## RichSuggestBox

Type `@al` to filter the sample names to **Alex Wilber**, then press Down and Enter
to insert an `@Alex Wilber` token. Matching is case-insensitive; a query such as
`@zzzz` has no suggestions. A bare `@` offers all eight names.

The generated `OnSuggestionRequested` callback updates a page-owned observable
suggestion source synchronously, before the Toolkit decides whether to open its
popup. It uses `ObservableCollection<object>` with string entries, reusing the
WinRT collection projection that Reactor roots for NativeAOT.
`OnSuggestionChosen` supplies the chosen name as `DisplayText` (the Toolkit
adds the prefix) and updates the visible last-choice/count caption. The Toolkit
still owns the rich document and token collection; the excluded `Items` slot is
not written. Navigating away and back starts a fresh page.

## Camera lifecycle

The sample owns one Toolkit `CameraHelper` per preview. It starts only after
`Loaded` has applied the template, so the task returned by `StartAsync(helper)`
covers initial capture setup rather than leaving it to Toolkit's `async void`
`OnApplyTemplate`. Unmount before loading never opens a camera. Unmount during
startup waits for that task, calls `Stop()` to release playback, and awaits
`CameraHelper.CleanUpAsync()` to release the frame reader and capture resources.
A final `Stop()` also clears playback restored by an in-flight Toolkit camera
switch. Before that final stop, cleanup waits for a low-priority dispatcher item,
so the switch's already-queued UI continuation runs first rather than creating
playback or raising `PreviewFailed` after the listener is removed.
Rapid navigation back waits for the previous preview's cleanup. Each
preview joins that queue when it mounts, not when it unmounts, so a replacement
mounted before its predecessor unmounts still waits for the earlier release.
The camera page also requests the same idempotent cleanup from `UseEffect`, since
host disposal runs effect cleanup but does not guarantee native `OnUnmount`
callbacks. Completion of asynchronous cleanup still requires a running dispatcher.
The page lifetime guards late callbacks before requesting cleanup. Its preview
key survives ordinary renders but changes when hot reload resets hook state, so
recovery mounts a fresh preview instead of keeping a stopped native control.
Teardown disables the abandoned native preview before cleanup, preventing its
camera-switch button from restarting capture if a disposed host leaves it visible.

Toolkit failure results and lifecycle exceptions are written to stderr. While
mounted, exceptions also reach the current `OnPreviewFailed` callback; callbacks
are not invoked after unmount. Errors that arrive after unmount are retained and
handed to the next preview's `OnPreviewFailed` once the earlier cleanup finishes,
since this `WinExe` may have no visible stderr. The page lists every message in a
diagnostics history, but only the current preview's own failures mark it
unavailable. A failed start remains owned
until unmount, so
native camera-switch retries remain covered by the same cleanup. This adapter
uses public Toolkit APIs, not a replacement capture
implementation, and does not change device permissions.
The diagnostic failure listener remains attached until pending startup and cleanup
complete, including when a denied/no-device result arrives after page disposal.
Cleanup completion alone is not proof of release. If capture cleanup, dispatcher
settling, final playback shutdown, or listener removal fails, the sample retains
that lifetime and its failure listener, and blocks new previews with a reported
error until the sample is restarted.
Ordinary start/preview failures do not block re-entry after successful cleanup.

Live validation requires a provisioned, permission-approved camera. Open the
`camera` page, verify actual frames, navigate away during startup and after
preview begins, verify release, then return and verify a fresh preview. Also
exercise the camera-switch button while navigating away on multi-camera devices.
No-device/denied results and headless lifecycle tests do **not** prove live
preview, device release, or restart. The sample uses the Toolkit's default
template; arbitrary re-templating while capture is active is not coordinated by
its public API. Toolkit operations that never complete cannot be cancelled by
this adapter.

## Tabbed command bar

Open `-- --page tcb` to select the native **Home** and **View** tabs and invoke
their commands. The Toolkit template presents the selected `TabbedCommandBarItem`,
not the inherited `Content` property. The document therefore sits below the bar
in the surrounding layout, with theme-aware colors and visible command feedback.
This is a command demonstration, not a document editor.

The actual Toolkit tabs and `AppBarButton` objects are built once through `Set`
and retained across rerenders. Click handlers read the current callback, and are
detached when the page unmounts. A functional state updater counts each invocation
even when multiple commands arrive before the next render. No Toolkit template or
control is replaced.

## Layout

- `WctControls.cs` — the wrapped-control declarations (the generator's input).
- `CameraPreviewLifetime.cs` — the camera's asynchronous lifecycle ordering,
  source-linked into the headless unit tests.
- `Program.cs` — launch options and application entry point.
- `SamplePages.cs` — the gallery shell and pages, shared route inventory
  (`Id`, `NativeTypeName`) and `SamplePages.CreatePage(route)` selector. Validation
  hosts can link this file together with `WctControls.cs` and
  `CameraPreviewLifetime.cs` instead of maintaining
  test-only wrapper or page copies.
