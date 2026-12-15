using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using System.Runtime.CompilerServices;

namespace WctControls;

// ─────────────────────────────────────────────────────────────────────────
//  Windows Community Toolkit controls, turned into first-class Reactor
//  elements by Reactor.Wrappers.Generator.
//
//  Each partial record below is annotated with [GenerateReactorWrapper(...)]
//  naming the WCT control to wrap. The source generator fills in the rest of
//  that same partial: one init-property per surfaced control property, child /
//  items slots, On{Event} callbacks, the ControlDescriptor, Pattern-A
//  registration, and a parameterized factory method named after the control.
// ─────────────────────────────────────────────────────────────────────────

// A settings "row": Header + Description + an optional HeaderIcon, with a
// content child (a control on the right) and an optional whole-card Click.
// Everything is inferred (issue #1797): Header and Description become text-or-element
// slots (a string stays native, so the Toolkit keeps its own accessible naming), HeaderIcon
// and ActionIcon take IconData, onClick turns on IsClickEnabled, and a Reactor Command fills
// the header, description and icon. CommandParameter is an inherited ButtonBase prop with
// no declarative meaning. The wrapped type is this sample's SettingsCard (below): the Toolkit
// card plus a working UI Automation Invoke. It shares the Toolkit's name so the generated
// factory is still SettingsCardElement.SettingsCard(...).
[GenerateReactorWrapper(typeof(SettingsCard), Exclude = new[] { "CommandParameter" })]
[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]
// The Toolkit names the card's content from a string Header, so a field passed as content is
// labeled (REACTOR_A11Y_003 reads this).
[NamesContentFrom("Header")]
public partial record SettingsCardElement;

/// <summary>
/// The Toolkit's <c>SettingsCard</c> with a working UI Automation Invoke pattern. The Toolkit's
/// peer reports the pattern on a clickable card but does not implement
/// <see cref="Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider"/>, so an Invoke from Narrator
/// or a test client fails (CommunityToolkit/Windows#391). Drop this subclass once the Toolkit fix ships.
/// </summary>
/// <remarks>
/// The XAML runtime only knows the Toolkit's types: a subclass it cannot resolve is treated as its
/// nearest WinRT base (<c>ButtonBase</c>), and the Toolkit's style then fails its <c>TargetType</c>
/// check. Reporting the Toolkit's runtime class name keeps the card's style and template.
/// </remarks>
[global::WinRT.WinRTRuntimeClassName("CommunityToolkit.WinUI.Controls.SettingsCard")]
public sealed partial class SettingsCard : CommunityToolkit.WinUI.Controls.SettingsCard
{
    protected override Microsoft.UI.Xaml.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
        => new InvokableSettingsCardAutomationPeer(this);
}

internal sealed partial class InvokableSettingsCardAutomationPeer(SettingsCard owner)
    : CommunityToolkit.WinUI.Controls.SettingsCardAutomationPeer(owner),
      Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider
{
    // UIA_E_ELEMENTNOTENABLED, the ElementNotEnabledException UI Automation clients expect.
    private const int UiaElementNotEnabled = unchecked((int)0x80040200);

    public void Invoke()
    {
        if (!IsEnabled())
            throw new System.Runtime.InteropServices.COMException("The settings card is not enabled.", UiaElementNotEnabled);
        if (Owner is not SettingsCard { IsClickEnabled: true } card) return;
        // A client can keep this provider after the card unmounts, and Reactor leaves the element
        // tag in place. An unmounted card is out of the live tree, where a click can't reach it either.
        if (!card.IsLoaded) return;
        RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.InvokePatternOnInvoked);
        // Same dispatch as the generated Click handler: OnClick wins, otherwise the Reactor command.
        // Invoke can't raise ButtonBase.Click, so other Click subscribers (a .Set(c => c.Click += ...)
        // handler) still run only on a pointer or keyboard click.
        if (Reconciler.GetElementTag(card) is SettingsCardElement element)
        {
            if (element.OnClick is { } onClick) onClick();
            else if (element.Command is { IsEnabled: true } command) CommandBindings.Invoke(command);
        }
        // A native ICommand set through .Set(...) runs on a click, so it runs on Invoke too.
        if (card.Command is { } native && native.CanExecute(card.CommandParameter))
            native.Execute(card.CommandParameter);
    }
}

// A settings group that expands to reveal child cards (its Items). Header, Description,
// HeaderIcon, Content and the items header/footer are inferred slots; IsExpanded's change
// events don't follow the {Prop}Changed convention, so [WrapControlled] names them.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SettingsExpander))]
[WrapControlled("IsExpanded", Events = new[] { "Expanded", "Collapsed" })]
// The header row is a Toolkit SettingsCard, so a string Header names the header-row content too.
[NamesContentFrom("Header")]
public partial record SettingsExpanderElement;

// A circular gauge — pure value props (Value/Minimum/Maximum/Unit/…) plus a
// ValueChanged event, so it surfaces as a two-way controlled Value.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.RadialGauge))]
public partial record RadialGaugeElement;

// A horizontal segmented selector (like a small tab strip / single-choice group).
// SelectedIndex's change event (SelectionChanged) doesn't follow the
// {Prop}Changed convention, so [WrapControlled] binds it explicitly — making
// SelectedIndex a two-way controlled prop with an OnSelectedIndexChanged callback.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.Segmented))]
[WrapControlled("SelectedIndex", ChangedEvent = "SelectionChanged")]
public partial record SegmentedElement;

// A live camera preview. CameraPreview is an IMPERATIVE control — it must be
// started with StartAsync(...) after Loaded and cleaned up on unmount. [WrapLifecycle]
// owns that ordering here; the page's effect requests the same cleanup on host
// disposal. PreviewFailed (no camera, access denied, …) projects to
// OnPreviewFailed via [WrapEvent].
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.CameraPreview))]
[WrapEvent("PreviewFailed", Arg = "Error")]
[WrapLifecycle(nameof(StartPreview), OnUnmounted = nameof(StopPreview))]
public partial record CameraPreviewElement
{
    private static readonly ConditionalWeakTable<CommunityToolkit.WinUI.Controls.CameraPreview, PreviewSession> Previews = new();
    private static readonly CameraPreviewCleanupQueue Cleanup = new();

    internal static CameraPreviewLifetime GetLifetime(CommunityToolkit.WinUI.Controls.CameraPreview control) =>
        Previews.TryGetValue(control, out var session)
            ? session.Lifetime
            : throw new InvalidOperationException("The camera preview is not mounted.");

    private static void StartPreview(CommunityToolkit.WinUI.Controls.CameraPreview control)
    {
        var session = new PreviewSession(control, Cleanup.WaitAsync());
        Cleanup.Track(session.Lifetime);
        Previews.Add(control, session);
        session.Attach();
    }

    internal static void StopPreview(CommunityToolkit.WinUI.Controls.CameraPreview control)
    {
        if (Previews.TryGetValue(control, out var session))
        {
            Previews.Remove(control);
            try
            {
                session.Detach();
            }
            finally
            {
                Cleanup.Retire(session.Lifetime);
            }
        }
    }

    private sealed class PreviewSession
    {
        private readonly CommunityToolkit.WinUI.Controls.CameraPreview _control;
        private readonly CameraPreviewLifetime _lifetime;
        private CommunityToolkit.WinUI.Helpers.CameraHelper? _helper;
        private bool _unmounted;

        public CameraPreviewLifetime Lifetime => _lifetime;

        public PreviewSession(CommunityToolkit.WinUI.Controls.CameraPreview control,
            Task<IReadOnlyList<string>> previousCleanup)
        {
            _control = control;
            _lifetime = new(ReportEarlierAsync(previousCleanup), StartAsync, control.Stop, CleanupAsync, Report,
                () => _control.PreviewFailed -= OnPreviewFailed, SettleAsync);
        }

        private async Task ReportEarlierAsync(Task<IReadOnlyList<string>> previousCleanup)
        {
            foreach (string message in await previousCleanup)
                Report(CameraPreviewDiagnostics.EarlierPreview, new InvalidOperationException(message));
        }

        // Low priority runs after continuations already queued at normal priority,
        // such as Toolkit's camera-switch UI work that the helper semaphore released.
        private Task SettleAsync()
        {
            var settled = new TaskCompletionSource();
            if (!_control.DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, settled.SetResult))
                settled.SetException(new InvalidOperationException("The camera preview dispatcher is shutting down."));
            return settled.Task;
        }

        public void Attach()
        {
            _control.PreviewFailed += OnPreviewFailed;
            _control.Loaded += OnLoaded;
            if (_control.IsLoaded)
                StartLoadedPreview();
        }

        private void OnLoaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs args) => StartLoadedPreview();

        private void StartLoadedPreview()
        {
            _control.Loaded -= OnLoaded;
            _lifetime.Start();
        }

        private async Task StartAsync()
        {
            // Before Loaded, StartAsync can return before async-void OnApplyTemplate
            // initializes capture. Apply the template before assigning our owned helper.
            _control.ApplyTemplate();
            _helper = new CommunityToolkit.WinUI.Helpers.CameraHelper();
            await _control.StartAsync(_helper);
        }

        private Task CleanupAsync() => _helper?.CleanUpAsync() ?? Task.CompletedTask;

        public void Detach()
        {
            _unmounted = true;
            _control.Loaded -= OnLoaded;
            // Host disposal can leave the native subtree visible.
            _control.IsEnabled = false;
        }

        private void OnPreviewFailed(object? sender, CommunityToolkit.WinUI.Controls.PreviewFailedEventArgs args)
        {
            Console.Error.WriteLine($"CameraPreview failed: {args.Error}");
            _lifetime.RecordFailure();
            // While mounted, the generated OnPreviewFailed projection delivers this.
            if (_unmounted)
                Cleanup.RecordLate($"preview: {args.Error}");
        }

        private void Report(string operation, Exception error)
        {
            Console.Error.WriteLine($"CameraPreview {operation} failed: {error}");
            if (_unmounted || Reconciler.GetElementTag(_control) is not CameraPreviewElement element)
            {
                Cleanup.RecordLate($"{operation}: {error.Message}");
                return;
            }
            try
            {
                element.OnPreviewFailed?.Invoke($"{operation}: {error.Message}");
            }
            catch (Exception callbackError) when (callbackError is not OutOfMemoryException and not StackOverflowException)
            {
                Console.Error.WriteLine($"CameraPreview error callback failed: {callbackError}");
            }
        }
    }
}

// A full color picker. Color ↔ ColorChanged follows the {Prop}Changed convention,
// so Color surfaces as a two-way controlled prop automatically.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.ColorPicker))]
public partial record ColorPickerElement;

// Crops/zooms/rotates an image. Mostly one-way display props (AspectRatio, CropShape, …).
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.ImageCropper))]
public partial record ImageCropperElement;

// A draggable splitter for resizing adjacent grid columns/rows (from the Sizers package).
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.GridSplitter))]
public partial record GridSplitterElement;

// A text box that turns input into removable "tokens" (chips). Its Items collection
// is managed internally (direct Items.Clear()/Add() throws), so exclude the auto
// ItemsHost. TokenItemAdding is a typed event — its whole args (TokenItemAddingEventArgs,
// with TokenText to read and Item to set) are surfaced AUTOMATICALLY as
// Action<TokenItemAddingEventArgs>, no [WrapEvent] needed, letting the sample convert
// typed text into a matched suggestion or a new token (the WCT gallery pattern).
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.TokenizingTextBox),
    Exclude = new[] { "Items" })]
public partial record TokenizingTextBoxElement;

// ═════════════════════════════════════════════════════════════════════════
//  Round 2 — the rest of the WCT (non-Labs) Controls + Layouts gallery.
// ═════════════════════════════════════════════════════════════════════════

// ── Input ────────────────────────────────────────────────────────────────

// Both endpoints use the same native ValueChanged event. The generated bindings
// notify only the changed endpoint and reassert supplied parent values on update.
// One-way props would leave native drift untouched when parent values stay equal.
// The pinned Toolkit does not raise ValueChanged for keyboard edits, so this
// sample's change notifications cover pointer interaction, not keyboard control.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.RangeSelector))]
[WrapControlled("RangeStart", ChangedEvent = "ValueChanged")]
[WrapControlled("RangeEnd", ChangedEvent = "ValueChanged")]
public partial record RangeSelectorElement;

// ── Layout (controls) ──────────────────────────────────────────────────────

// A ContentControl with a Header (and HeaderTemplate). Content is the single
// child slot; Header surfaces as a string Header plus an Element HeaderContent.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.HeaderedContentControl))]
public partial record HeaderedContentControlElement;

// An ItemsControl with a Header. Items populate through the generated items slot.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.HeaderedItemsControl))]
public partial record HeaderedItemsControlElement;

// Applies a Transform to its single Child and includes it in layout measurement.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.LayoutTransformControl))]
public partial record LayoutTransformControlElement;

// ── Sizers ──────────────────────────────────────────────────────────────────

// A draggable sizer that resizes a target control's content (vs GridSplitter
// which resizes grid definitions). Orientation + drag-increment value props.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.ContentSizer))]
public partial record ContentSizerElement;

// A sizer that drives a bound double dependency property (e.g. a column width)
// directly through Binding. Minimum/Maximum clamp the dragged value.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.PropertySizer))]
public partial record PropertySizerElement;

// ── Status & info ────────────────────────────────────────────────────────────

// A compact "metadata" line (author · date · tags) separated by a glyph. Its
// Items are MetadataItem records (not UIElements), so it surfaces as plain props.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.MetadataControl))]
public partial record MetadataControlElement;

// ── Layouts (panels) ──────────────────────────────────────────────────────────

// A ContentPresenter that enforces width/height/aspect-ratio constraints on its
// single child (Content). The Scale* / *AspectRatio props express the constraint.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.ConstrainedBox))]
public partial record ConstrainedBoxElement;

// A Grid-derived panel that lays its children out in equal-sized cells.
// Rows/Columns control the grid shape; children fill cells in order.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.UniformGrid))]
public partial record UniformGridElement;

// A Panel that docks children to its edges. The sample uses the Toolkit's default
// Dock.Left; non-default sides need the Toolkit's per-child Dock attached property.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.DockPanel))]
public partial record DockPanelElement;

// A Pinterest-style column panel — children flow top-to-bottom into the shortest
// column. DesiredColumnWidth drives the column count.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.StaggeredPanel))]
public partial record StaggeredPanelElement;

// A panel that wraps children onto new lines/columns. Orientation + spacing props.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.WrapPanel))]
public partial record WrapPanelElement;

// ── Risky shapes (TreeView / NavigationView / RichEditBox / case-presenter) ──

// HeaderedTreeView derives from WinUI TreeView (not ItemsControl): its hierarchy
// comes from ItemsSource/RootNodes, not a flat Items/Children collection, so it
// surfaces as value props (ItemsSource) plus a text-or-element Header — bind data declaratively.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.HeaderedTreeView))]
public partial record HeaderedTreeViewElement;

// SwitchCases is a settable CaseCollection, generated as a one-way value prop.
// Toolkit selects CurrentCase and owns Content. Leave the generated Content slot
// unset so Reactor does not replace Toolkit's selected content.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.SwitchPresenter))]
public partial record SwitchPresenterElement;

// TabbedCommandBar derives from NavigationView: its tabs are TabbedCommandBarItem
// objects in MenuItems (a NavigationView collection, not a flat Items), so the
// sample builds native tabs once through Set. The Toolkit template presents the
// selected tab, not inherited Content; the document is composed outside the bar.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.TabbedCommandBar))]
public partial record TabbedCommandBarElement;

// RichSuggestBox is an ItemsControl wrapping a RichEditBox. Its Items are the
// active suggestion tokens (managed internally), so exclude the auto items slot;
// RichText/PlainText + SuggestionRequested drive it declaratively.
[GenerateReactorWrapper(typeof(CommunityToolkit.WinUI.Controls.RichSuggestBox),
    Exclude = new[] { "Items" })]
public partial record RichSuggestBoxElement;
