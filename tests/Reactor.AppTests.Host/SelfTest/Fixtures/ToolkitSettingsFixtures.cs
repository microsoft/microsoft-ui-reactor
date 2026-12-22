using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;
using static WctControls.SettingsCardElement;
using static WctControls.SettingsExpanderElement;
using static WctControls.SettingsCardElementExtensions;
using static WctControls.SettingsExpanderElementExtensions;
using SettingsCardElement = WctControls.SettingsCardElement;
using SettingsExpanderElement = WctControls.SettingsExpanderElement;
using Wct = CommunityToolkit.WinUI.Controls;
using WinUI = Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

// Issue #1505 — the wct-controls sample's Toolkit SettingsCard and SettingsExpander wrappers
// (bare [GenerateReactorWrapper] records in samples/apps/wct-controls/WctControls.cs, linked through
// ToolkitInputSamples.props) against live controls: the Toolkit template and its parts, the text-or-element header and description,
// the icon slots, the clickable card and its UI Automation Invoke, Command cards, content alignment
// and the expander. Adapted from PR #1531's fixtures (co-authored by Niels Laute) to the Toolkit's
// own template.

internal static class ToolkitSettingsTestKit
{
    internal static T? Part<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T match && match.Name == name) return match;
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return null;
    }

    internal static string? CurrentState(Wct.SettingsCard card, string group)
    {
        if (Part<FrameworkElement>(card, "PART_RootGrid") is not { } root) return null;
        foreach (var g in VisualStateManager.GetVisualStateGroups(root))
            if (g.Name == group) return g.CurrentState?.Name;
        return null;
    }

    internal static AutomationPeer Peer(UIElement element) => FrameworkElementAutomationPeer.CreatePeerForElement(element);

    internal static IInvokeProvider? Invoker(UIElement element) => Peer(element).GetPattern(PatternInterface.Invoke) as IInvokeProvider;

    // The Toolkit's default chevron, the FontIcon its constructor sets locally.
    internal static bool IsChevron(Wct.SettingsCard card) => card.ActionIcon is WinUI.FontIcon { Glyph: "\uE974" };

    internal static void Noop() { }
}

// Partial and top-level so CsWinRT generates its WinRT wrapper under NativeAOT: it is passed to
// ButtonBase.Command.
internal sealed partial class ToolkitSettingsRelayCommand(Action run) : global::System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => run();
}

/// <summary>A card mounts the Toolkit template, keeps a string header and description native,
/// names its content after the header, and reconciles rich header, icon and content updates.</summary>
internal sealed class ToolkitSettingsCardMountFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var reconciler = new Reconciler();
        int toggleCleanups = 0, linkCleanups = 0;
        var toggleElement = ToggleSwitch(true).OnUnmount(_ => toggleCleanups++);
        var current = SettingsCard(header: "Notifications", description: "Alerts from apps and the system",
            headerIcon: FontIcon("\uE7E7"), content: toggleElement);
        var card = (Wct.SettingsCard)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        var host = new WinUI.Grid { Width = 640 };
        host.Children.Add(card);
        H.SetContent(host);
        try
        {
            await Harness.Render();
            var header = ToolkitSettingsTestKit.Part<WinUI.ContentPresenter>(card, "PART_HeaderPresenter");
            var description = ToolkitSettingsTestKit.Part<WinUI.ContentPresenter>(card, "PART_DescriptionPresenter");
            var iconHolder = ToolkitSettingsTestKit.Part<FrameworkElement>(card, "PART_HeaderIconPresenterHolder");
            var actionHolder = ToolkitSettingsTestKit.Part<FrameworkElement>(card, "PART_ActionIconPresenterHolder");
            var toggle = card.Content as WinUI.ToggleSwitch;

            H.Check("ToolkitSettings_Card_TemplateApplied",
                header is { Visibility: Visibility.Visible } && description is { Visibility: Visibility.Visible }
                && iconHolder is { Visibility: Visibility.Visible } && actionHolder is { Visibility: Visibility.Collapsed },
                $"header={header?.Visibility} description={description?.Visibility} icon={iconHolder?.Visibility} action={actionHolder?.Visibility}");
            H.Check("ToolkitSettings_Card_StringsStayNative",
                card.Header as string == "Notifications" && card.Description as string == "Alerts from apps and the system",
                $"header={card.Header?.GetType().Name} description={card.Description?.GetType().Name}");
            H.Check("ToolkitSettings_Card_IconMountedIntoHeaderIcon", card.HeaderIcon is WinUI.FontIcon { Glyph: "\uE7E7" });
            H.Check("ToolkitSettings_Card_ContentNamedAfterHeader",
                toggle is { ActualWidth: > 0 } && AutomationProperties.GetName(toggle) == "Notifications");
            var peer = ToolkitSettingsTestKit.Peer(card);
            H.Check("ToolkitSettings_Card_PeerIsGroupWithoutInvoke",
                !card.IsClickEnabled && !card.IsTabStop && peer.GetAutomationControlType() == AutomationControlType.Group
                && peer.GetPattern(PatternInterface.Invoke) is null,
                $"type={peer.GetAutomationControlType()}");

            await Update(current with { Header = "Alerts" });
            H.Check("ToolkitSettings_Card_HeaderUpdatesInPlace",
                card.Header as string == "Alerts" && ReferenceEquals(card.Content, toggle) && toggleCleanups == 0);

            // Rich header content replaces the string, and the string comes back when it goes.
            var link = HyperlinkButton("Alerts").OnUnmount(_ => linkCleanups++);
            await Update(current with { Header = null, HeaderContent = link });
            var richHeader = card.Header as WinUI.HyperlinkButton;
            await Update(current with { Header = null, HeaderContent = link with { } });
            var sameRich = ReferenceEquals(card.Header, richHeader);
            H.Check("ToolkitSettings_Card_RichHeaderMountsAndReconciles",
                richHeader is { ActualWidth: > 0 } && ReferenceEquals(header?.Content, richHeader) && sameRich && linkCleanups == 0,
                $"header={card.Header?.GetType().Name} same={sameRich}");
            await Update(current with { Header = "Back to text", HeaderContent = null });
            H.Check("ToolkitSettings_Card_RichHeaderUnmountsForText",
                card.Header as string == "Back to text" && linkCleanups == 1, $"cleanups={linkCleanups}");

            await Update(current with { Description = null, HeaderIcon = null });
            H.Check("ToolkitSettings_Card_DescriptionAndIconClear",
                card.Description is null && description?.Visibility == Visibility.Collapsed
                && card.HeaderIcon is null && iconHolder?.Visibility == Visibility.Collapsed);

            await Update(current with { Content = ComboBox(["Off", "On"], 1) });
            H.Check("ToolkitSettings_Card_ContentReplaced",
                card.Content is WinUI.ComboBox && toggleCleanups == 1, $"content={card.Content?.GetType().Name} cleanups={toggleCleanups}");
        }
        finally
        {
            reconciler.UnmountChild(card);
            H.SetContent(null);
        }

        // An element without callbacks is still torn down: its rich header lives in a template part
        // the generic unmount walk cannot see.
        int headerCleanups = 0;
        var bare = SettingsCard(headerContent: TextBlock("Rich header").Bold().OnUnmount(_ => headerCleanups++));
        var bareCard = (Wct.SettingsCard)reconciler.Mount(bare, ToolkitSettingsTestKit.Noop)!;
        H.SetContent(bareCard);
        await Harness.Render();
        var mounted = bareCard.Header is WinUI.TextBlock { ActualWidth: > 0 };
        reconciler.UnmountChild(bareCard);
        H.SetContent(null);
        H.Check("ToolkitSettings_Card_UntaggedRichHeaderTornDown", mounted && headerCleanups == 1,
            $"mounted={mounted} cleanups={headerCleanups}");

        async Task Update(SettingsCardElement next)
        {
            reconciler.Reconcile(current, next, card, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}

/// <summary>The generated rich-header slot owns only the child it mounted: a header written by
/// someone else is neither reconciled nor unmounted, and the slot's own child is still torn
/// down when an <c>OnUnmount</c> callback clears the header first.</summary>
internal sealed class ToolkitSettingsCardHeaderOwnershipFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var reconciler = new Reconciler();
        int ownedCleanups = 0, foreignCleanups = 0;
        Element Rich(string text) => TextBlock(text).Bold().OnUnmount(_ => ownedCleanups++);
        var current = SettingsCard(headerContent: Rich("Owned"));
        var card = (Wct.SettingsCard)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        H.SetContent(card);
        var foreignOwner = new Reconciler();
        var foreign = (FrameworkElement)foreignOwner.Mount(TextBlock("Foreign").OnUnmount(_ => foreignCleanups++), ToolkitSettingsTestKit.Noop)!;
        try
        {
            await Harness.Render();
            var owned = card.Header as WinUI.TextBlock;

            // Someone else replaces the header; the next render reconciles the owned child and
            // puts it back, without touching the foreign value.
            card.Header = foreign;
            await Update(current with { HeaderContent = Rich("Owned 2") });
            H.Check("ToolkitSettings_Ownership_ForeignHeaderNotUnmounted",
                ReferenceEquals(card.Header, owned) && owned?.Text == "Owned 2" && foreignCleanups == 0 && ownedCleanups == 0,
                $"header={card.Header?.GetType().Name} owned={owned?.Text} foreign={foreignCleanups} owned={ownedCleanups}");

            // Rich to text while a foreign value sits in the property: the owned child is torn
            // down and the text is written; the foreign value is never unmounted.
            card.Header = foreign;
            await Update(current with { HeaderContent = null, Header = "Text" });
            H.Check("ToolkitSettings_Ownership_RichToTextUnmountsOnlyTheOwnedChild",
                card.Header as string == "Text" && ownedCleanups == 1 && foreignCleanups == 0,
                $"owned={ownedCleanups} foreign={foreignCleanups}");

            // Text to unset releases the native value. The slot wrote its text over the foreign
            // header, so releasing it gives that value back (#1796) rather than clearing it.
            await Update(current with { HeaderContent = null, Header = null });
            H.Check("ToolkitSettings_Ownership_TextToUnsetRestoresWhatItReplaced",
                ReferenceEquals(card.Header, foreign) && foreignCleanups == 0,
                $"header={card.Header?.GetType().Name} foreign={foreignCleanups}");
            // The foreign owner takes its header back; the slot holds nothing.
            card.ClearValue(Wct.SettingsCard.HeaderProperty);

            // An empty element mounts nothing; removing it brings the unchanged text back.
            await Update(current with { HeaderContent = Empty(), Header = "Kept" });
            var emptyHidesText = card.Header is null;
            await Update(current with { HeaderContent = null, Header = "Kept" });
            H.Check("ToolkitSettings_Ownership_EmptyToNullRestoresText",
                emptyHidesText && card.Header as string == "Kept", $"empty={emptyHidesText} header={card.Header}");

            // With no text, unsetting the empty element releases its local null, so a styled
            // header shows again.
            var styled = new Style(typeof(Wct.SettingsCard));
            styled.Setters.Add(new Setter(Wct.SettingsCard.HeaderProperty, "Styled"));
            card.Style = styled;
            await Update(current with { HeaderContent = Empty(), Header = null });
            var emptyHidesStyle = card.Header is null;
            await Update(current with { HeaderContent = null, Header = null });
            H.Check("ToolkitSettings_Ownership_EmptyToUnsetReleasesTheStyle",
                emptyHidesStyle && card.Header as string == "Styled", $"empty={emptyHidesStyle} header={card.Header}");

            // Removing a mounted rich header releases the property the same way, rather than
            // leaving a local null that hides the styled header.
            await Update(current with { HeaderContent = Rich("Owned 3"), Header = null });
            var richHidesStyle = card.Header is WinUI.TextBlock { Text: "Owned 3" };
            await Update(current with { HeaderContent = null, Header = null });
            H.Check("ToolkitSettings_Ownership_RichToUnsetReleasesTheStyle",
                richHidesStyle && card.Header as string == "Styled"
                && card.ReadLocalValue(Wct.SettingsCard.HeaderProperty) == DependencyProperty.UnsetValue,
                $"rich={richHidesStyle} header={card.Header}");
            card.ClearValue(FrameworkElement.StyleProperty);

            // The action icon follows the same rule: a foreign icon is neither reconciled nor
            // unmounted, and removing the owned icon leaves the foreign one in place.
            int foreignIconCleanups = 0;
            var foreignIcon = (WinUI.FontIcon)foreignOwner.Mount(Icon(FontIcon("\uE713")).OnUnmount(_ => foreignIconCleanups++), ToolkitSettingsTestKit.Noop)!;
            await Update(current.ActionIcon(FontIcon("\uE8A7")));
            var ownedIcon = card.ActionIcon;
            card.ActionIcon = foreignIcon;
            await Update(current.ActionIcon(FontIcon("\uE72A")));
            var reconciledOwned = ReferenceEquals(card.ActionIcon, ownedIcon) && (ownedIcon as WinUI.FontIcon)?.Glyph == "\uE72A"
                && foreignIcon.Glyph == "\uE713";
            card.ActionIcon = foreignIcon;
            await Update(current with { ActionIcon = null });
            H.Check("ToolkitSettings_Ownership_ForeignActionIconUntouched",
                reconciledOwned && ReferenceEquals(card.ActionIcon, foreignIcon) && foreignIcon.Glyph == "\uE713" && foreignIconCleanups == 0,
                $"reconciled={reconciledOwned} icon={card.ActionIcon?.GetType().Name} cleanups={foreignIconCleanups}");
            foreignOwner.UnmountChild(foreignIcon);
        }
        finally
        {
            reconciler.UnmountChild(card);
            H.SetContent(null);
        }

        // An OnUnmount callback that clears the header runs before the slot's teardown; the
        // owned child must still be unmounted exactly once.
        ownedCleanups = 0;
        var cleared = SettingsCard(headerContent: Rich("Owned"))
            .OnUnmountAdd(control => control.ClearValue(Wct.SettingsCard.HeaderProperty));
        var clearedCard = (Wct.SettingsCard)reconciler.Mount(cleared, ToolkitSettingsTestKit.Noop)!;
        H.SetContent(clearedCard);
        await Harness.Render();
        reconciler.UnmountChild(clearedCard);
        H.SetContent(null);
        foreignOwner.UnmountChild(foreign);
        H.Check("ToolkitSettings_Ownership_OwnedChildTornDownAfterOnUnmountClear",
            ownedCleanups == 1 && foreignCleanups == 1, $"owned={ownedCleanups} foreign={foreignCleanups}");

        // Unmount releases the header with ClearValue too, so the styled value comes back.
        var unmountStyle = new Style(typeof(Wct.SettingsCard));
        unmountStyle.Setters.Add(new Setter(Wct.SettingsCard.HeaderProperty, "Styled"));
        var unmountCard = (Wct.SettingsCard)reconciler.Mount(
            SettingsCard(headerContent: Rich("Unmounted")), ToolkitSettingsTestKit.Noop)!;
        unmountCard.Style = unmountStyle;
        H.SetContent(unmountCard);
        await Harness.Render();
        var richMounted = unmountCard.Header is WinUI.TextBlock { Text: "Unmounted" };
        reconciler.UnmountChild(unmountCard);
        H.SetContent(null);
        H.Check("ToolkitSettings_Ownership_UnmountReleasesTheStyle",
            richMounted && unmountCard.Header as string == "Styled"
            && unmountCard.ReadLocalValue(Wct.SettingsCard.HeaderProperty) == DependencyProperty.UnsetValue,
            $"rich={richMounted} header={unmountCard.Header}");

        // With no mounted child, unmount still releases the text the slot wrote, and the local
        // null an empty element wrote.
        foreach (var (label, element) in new (string, SettingsCardElement)[]
        {
            ("Text", SettingsCard(header: "Own text")),
            ("Empty", SettingsCard(headerContent: Empty())),
        })
        {
            var releasedCard = (Wct.SettingsCard)reconciler.Mount(element, ToolkitSettingsTestKit.Noop)!;
            releasedCard.Style = unmountStyle;
            H.SetContent(releasedCard);
            await Harness.Render();
            var masked = label == "Text" ? releasedCard.Header as string == "Own text" : releasedCard.Header is null;
            reconciler.UnmountChild(releasedCard);
            H.SetContent(null);
            H.Check($"ToolkitSettings_Ownership_Unmount{label}ReleasesTheStyle",
                masked && releasedCard.Header as string == "Styled"
                && releasedCard.ReadLocalValue(Wct.SettingsCard.HeaderProperty) == DependencyProperty.UnsetValue,
                $"masked={masked} header={releasedCard.Header}");
        }

        async Task Update(SettingsCardElement next)
        {
            reconciler.Reconcile(current, next, card, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}

/// <summary>A card with <c>onClick</c> is a focusable button with a chevron, and UI Automation
/// can invoke it. The Toolkit's own peer cannot (CommunityToolkit/Windows#391), which the
/// upstream-gap check records so the workaround can go once the Toolkit fixes it.</summary>
internal sealed class ToolkitSettingsCardClickableFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        // The raw Toolkit card below needs the Toolkit's XAML metadata, which the wrapper
        // registers from its static constructor. A shard can run this fixture first.
        global::System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SettingsCardElement).TypeHandle);
        var plain = new Wct.SettingsCard { Header = "Plain Toolkit card", IsClickEnabled = true };
        H.SetContent(plain);
        await Harness.Render();
        var plainPattern = ToolkitSettingsTestKit.Peer(plain).GetPattern(PatternInterface.Invoke);
        H.Check("ToolkitSettings_Clickable_UpstreamPeerLacksInvoke",
            plainPattern is not null && plainPattern is not IInvokeProvider,
            "the Toolkit's SettingsCardAutomationPeer now implements IInvokeProvider: drop InvokableSettingsCardAutomationPeer");
        H.SetContent(null);

        var reconciler = new Reconciler();
        int clicks = 0, laterClicks = 0;
        var unmounted = false;
        var current = SettingsCard(header: "Storage", description: "Free up space and manage drives",
            headerIcon: FontIcon("\uEDA2"), onClick: () => clicks++);
        var card = (Wct.SettingsCard)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        var host = new WinUI.Grid { Width = 640 };
        host.Children.Add(card);
        H.SetContent(host);
        try
        {
            await Harness.Render();
            // The card's peer ignores Invoke until the card is loaded, which can land after a render.
            H.Check("ToolkitSettings_Clickable_CardLoaded", await Harness.WaitFor(() => card.IsLoaded));
            var actionHolder = ToolkitSettingsTestKit.Part<FrameworkElement>(card, "PART_ActionIconPresenterHolder");
            var actionPresenter = ToolkitSettingsTestKit.Part<WinUI.ContentPresenter>(card, "PART_ActionIconPresenter");
            H.Check("ToolkitSettings_Clickable_ChevronAndTabStop",
                card.IsClickEnabled && card.IsTabStop && actionHolder is { Visibility: Visibility.Visible }
                && ToolkitSettingsTestKit.IsChevron(card));

            var peer = ToolkitSettingsTestKit.Peer(card);
            var invoke = peer.GetPattern(PatternInterface.Invoke) as IInvokeProvider;
            H.Check("ToolkitSettings_Clickable_PeerIsInvokableButtonNamedFromHeader",
                peer.GetAutomationControlType() == AutomationControlType.Button && peer.GetName() == "Storage" && invoke is not null,
                $"type={peer.GetAutomationControlType()} name='{peer.GetName()}' invoke={invoke is not null}");
            invoke?.Invoke();
            H.Check("ToolkitSettings_Clickable_InvokeRunsOnClick", clicks == 1, $"clicks={clicks}");

            await Update(current with { OnClick = () => laterClicks++ });
            ToolkitSettingsTestKit.Invoker(card)?.Invoke();
            H.Check("ToolkitSettings_Clickable_InvokeUsesLatestCallback", clicks == 1 && laterClicks == 1);

            await Update(current.ActionIcon(FontIcon("\uE8A7")).ActionIconToolTip("Open"));
            H.Check("ToolkitSettings_Clickable_CustomActionIcon",
                card.GetValue(Wct.SettingsCard.ActionIconProperty) is WinUI.FontIcon { Glyph: "\uE8A7" } custom && ReferenceEquals(actionPresenter?.Content, custom)
                && card.ActionIconToolTip == "Open");

            await Update(current with { ActionIcon = null, ActionIconToolTip = default, IsActionIconVisible = false });
            H.Check("ToolkitSettings_Clickable_ActionIconRestoredAndHidden",
                actionHolder?.Visibility == Visibility.Collapsed && card.IsTabStop
                && ToolkitSettingsTestKit.IsChevron(card)
                && card.ReadLocalValue(Wct.SettingsCard.ActionIconToolTipProperty) == DependencyProperty.UnsetValue);

            await Update((current with { IsActionIconVisible = true }).IsEnabled(false));
            var threw = false;
            try { ToolkitSettingsTestKit.Invoker(card)?.Invoke(); }
            catch (global::System.Runtime.InteropServices.COMException ex) when (ex.HResult == unchecked((int)0x80040200)) { threw = true; }
            H.Check("ToolkitSettings_Clickable_DisabledInvokeRefused", !card.IsEnabled && threw && laterClicks == 1);

            await Update(current with { OnClick = null });
            var groupPeer = ToolkitSettingsTestKit.Peer(card);
            H.Check("ToolkitSettings_Clickable_RemovingOnClickMakesAGroup",
                !card.IsClickEnabled && !card.IsTabStop && actionHolder?.Visibility == Visibility.Collapsed
                && groupPeer.GetAutomationControlType() == AutomationControlType.Group
                && groupPeer.GetPattern(PatternInterface.Invoke) is null);

            // A native command set through .Set(...) runs on Invoke as it does on a click.
            var nativeRuns = 0;
            var nativeCommand = new ToolkitSettingsRelayCommand(() => nativeRuns++);
            int finalClicks = 0;
            await Update((current with { OnClick = () => finalClicks++ }).IsEnabled(true).Set(c => c.Command = nativeCommand));
            ToolkitSettingsTestKit.Invoker(card)?.Invoke();
            H.Check("ToolkitSettings_Clickable_InvokeRunsNativeCommand", finalClicks == 1 && nativeRuns == 1,
                $"clicks={finalClicks} native={nativeRuns}");

            // A UI Automation client can keep the provider after the card unmounts. Invoking it
            // then must run neither the Reactor callback nor the native command.
            var retained = ToolkitSettingsTestKit.Invoker(card);
            reconciler.UnmountChild(card);
            unmounted = true;
            host.Children.Remove(card);
            await Harness.Render();
            retained?.Invoke();
            H.Check("ToolkitSettings_Clickable_InvokeAfterUnmountIsInert",
                retained is not null && finalClicks == 1 && nativeRuns == 1,
                $"retained={retained is not null} clicks={finalClicks} native={nativeRuns}");
        }
        finally
        {
            if (!unmounted) reconciler.UnmountChild(card);
            H.SetContent(null);
        }

        async Task Update(SettingsCardElement next)
        {
            reconciler.Reconcile(current, next, card, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}

/// <summary><c>SettingsCard(Command)</c> maps the label, description, icon, action and enabled
/// state; a plain text element header renders as native text.</summary>
internal sealed class ToolkitSettingsCardCommandFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var reconciler = new Reconciler();
        var runs = 0;
        var command = new Command
        {
            Label = "Sync now",
            Description = "Last synced 5 minutes ago",
            Icon = FontIcon("\uE895"),
            Execute = () => runs++,
        };
        var current = SettingsCard(command: command);
        var card = (Wct.SettingsCard)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        var host = new WinUI.Grid { Width = 640 };
        host.Children.Add(card);
        H.SetContent(host);
        try
        {
            await Harness.Render();
            // The card's peer ignores Invoke until the card is loaded, which can land after a render.
            H.Check("ToolkitSettings_Command_CardLoaded", await Harness.WaitFor(() => card.IsLoaded));
            H.Check("ToolkitSettings_Command_MapsLabelDescriptionIcon",
                card.Header as string == "Sync now" && card.Description as string == "Last synced 5 minutes ago"
                && card.HeaderIcon is WinUI.FontIcon { Glyph: "\uE895" } && card.IsClickEnabled && card.IsTabStop);
            ToolkitSettingsTestKit.Invoker(card)?.Invoke();
            H.Check("ToolkitSettings_Command_InvokeRunsCommand", runs == 1, $"runs={runs}");

            // The enabled state follows Button(Command): a built-in Button runs through the same
            // transitions beside the card, and the two must agree.
            Element buttonCurrent = Button(command);
            var button = (WinUI.Button)reconciler.Mount(buttonCurrent, ToolkitSettingsTestKit.Noop)!;
            host.Children.Add(button);
            async Task Both(SettingsCardElement cardNext, Element buttonNext)
            {
                reconciler.Reconcile(buttonCurrent, buttonNext, button, ToolkitSettingsTestKit.Noop);
                buttonCurrent = buttonNext;
                await Update(cardNext);
            }

            await Both(SettingsCard(command: command with { CanExecute = false }), Button(command with { CanExecute = false }));
            H.Check("ToolkitSettings_Command_CannotRunDisables", !card.IsEnabled && !button.IsEnabled);
            await Both(SettingsCard(command: command), Button(command));
            H.Check("ToolkitSettings_Command_CanRunAgainEnables", card.IsEnabled && button.IsEnabled);

            await Both(SettingsCard(command: command with { CanExecute = false }).IsEnabled(false),
                Button(command with { CanExecute = false }).IsEnabled(false));
            await Both(SettingsCard(command: command).IsEnabled(false), Button(command).IsEnabled(false));
            H.Check("ToolkitSettings_Command_EnabledStateMatchesButton", card.IsEnabled == button.IsEnabled,
                $"card={card.IsEnabled} button={button.IsEnabled}");
            reconciler.UnmountChild(button);
            host.Children.Remove(button);

            // As with Button(Command), a later .IsEnabled(true) modifier wins for the enabled state,
            // but the card still never runs a command that cannot run.
            await Update(SettingsCard(command: command with { CanExecute = false }).IsEnabled(false));
            await Update(SettingsCard(command: command with { CanExecute = false }).IsEnabled(true));
            var runsBefore = runs;
            ToolkitSettingsTestKit.Invoker(card)?.Invoke();
            H.Check("ToolkitSettings_Command_IsEnabledTrueNeverRunsABlockedCommand",
                card.IsEnabled && runs == runsBefore, $"enabled={card.IsEnabled} runs={runs - runsBefore}");
            await Update(SettingsCard(command: command).IsEnabled(true));
            H.Check("ToolkitSettings_Command_CanRunAgainWithIsEnabledTrue", card.IsEnabled);
            await Update(SettingsCard(command: command));

            var onClicks = 0;
            await Update(SettingsCard(command: command) with { OnClick = () => onClicks++ });
            ToolkitSettingsTestKit.Invoker(card)?.Invoke();
            H.Check("ToolkitSettings_Command_OnClickWinsOverCommand", onClicks == 1 && runs == 1);

            await Update(SettingsCard(command: command with { Execute = null }));
            H.Check("ToolkitSettings_Command_NoActionIsNotClickable", !card.IsClickEnabled && !card.IsTabStop);

            await Update(SettingsCard(header: "Plain text header",
                descriptionContent: HyperlinkButton("Learn more", new Uri("https://learn.microsoft.com/windows/apps/")),
                content: ToggleSwitch(false)));
            H.Check("ToolkitSettings_Element_TextHeaderWithRichDescription",
                card.Header as string == "Plain text header" && card.Description is WinUI.HyperlinkButton { ActualWidth: > 0 },
                $"header={card.Header} description={card.Description?.GetType().Name}");
            await Update(SettingsCard(headerContent: TextBlock("Bold header").Bold(), content: ToggleSwitch(false)));
            H.Check("ToolkitSettings_Element_RichHeaderMountsAsElement",
                card.Header is WinUI.TextBlock { Text: "Bold header" } && card.Description is null);
        }
        finally
        {
            reconciler.UnmountChild(card);
            H.SetContent(null);
        }

        async Task Update(SettingsCardElement next)
        {
            reconciler.Reconcile(current, next, card, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}

/// <summary><c>.ContentAlignment(...)</c> maps to the Toolkit's alignment, which drives its
/// <c>ContentAlignmentStates</c>.</summary>
internal sealed class ToolkitSettingsCardLayoutFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var reconciler = new Reconciler();
        var current = SettingsCard(header: "Theme", description: "Select which app theme to display",
            headerIcon: FontIcon("\uE790"), content: ComboBox(["Light", "Dark", "Use system setting"], 2));
        var card = (Wct.SettingsCard)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        var host = new WinUI.Grid { Width = 640, HorizontalAlignment = HorizontalAlignment.Left };
        host.Children.Add(card);
        H.SetContent(host);
        try
        {
            await Harness.Render();
            var header = ToolkitSettingsTestKit.Part<FrameworkElement>(card, "PART_HeaderPresenter")!;
            H.Check("ToolkitSettings_Layout_DefaultIsRight",
                card.ContentAlignment == Wct.ContentAlignment.Right
                && ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates") is null or "Right",
                $"state={ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates")}");

            await Update(current.ContentAlignment(Wct.ContentAlignment.Vertical));
            H.Check("ToolkitSettings_Layout_Vertical",
                card.ContentAlignment == Wct.ContentAlignment.Vertical
                && ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates") == "Vertical",
                $"state={ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates")}");

            await Update(current.ContentAlignment(Wct.ContentAlignment.Left));
            H.Check("ToolkitSettings_Layout_LeftHidesHeader",
                card.ContentAlignment == Wct.ContentAlignment.Left
                && ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates") == "Left"
                && header.Visibility == Visibility.Collapsed,
                $"state={ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates")}");

            host.Width = 400;
            await Update(current.ContentAlignment(Wct.ContentAlignment.Right));
            H.Check("ToolkitSettings_Layout_NarrowWraps",
                card.ContentAlignment == Wct.ContentAlignment.Right
                && ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates") == "RightWrapped",
                $"state={ToolkitSettingsTestKit.CurrentState(card, "ContentAlignmentStates")}");
        }
        finally
        {
            reconciler.UnmountChild(card);
            H.SetContent(null);
        }

        async Task Update(SettingsCardElement next)
        {
            reconciler.Reconcile(current, next, card, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}

/// <summary>The expander keeps native string headers, controls its expanded state, hosts card
/// items in the Toolkit's items repeater with its item styles, reconciles keyed items, and
/// tears down its slots.</summary>
internal sealed class ToolkitSettingsExpanderFixture(Harness h) : SelfTestFixtureBase(h)
{
    public override async Task RunAsync()
    {
        var reconciler = new Reconciler();
        var changes = new List<bool>();
        int headerContentCleanups = 0, itemCleanups = 0;
        Element[] Items(params string[] keys) => [.. keys.Select(k =>
            SettingsCard(header: k, content: ToggleSwitch(false)).WithKey(k).OnUnmount(_ => itemCleanups++))];
        var current = SettingsExpander(header: "Display", description: "Brightness, night light and scale",
            headerIcon: FontIcon("\uE7F4"),
            content: ComboBox(["100%", "125%", "150%"], 1).OnUnmount(_ => headerContentCleanups++),
            isExpanded: false, onIsExpandedChanged: changes.Add,
            items: Items("Brightness", "Night light"));
        var expander = (Wct.SettingsExpander)reconciler.Mount(current, ToolkitSettingsTestKit.Noop)!;
        var host = new WinUI.Grid { Width = 640 };
        host.Children.Add(expander);
        H.SetContent(host);
        try
        {
            await Harness.Render();
            H.Check("ToolkitSettings_Expander_HeaderRow",
                expander.Header as string == "Display" && expander.Description as string == "Brightness, night light and scale"
                && expander.HeaderIcon is WinUI.FontIcon { Glyph: "\uE7F4" } && expander.Content is WinUI.ComboBox
                && !expander.IsExpanded && expander.Items.Count == 2,
                $"header={expander.Header?.GetType().Name} items={expander.Items.Count}");
            H.Check("ToolkitSettings_Expander_NamedFromHeader",
                AutomationProperties.GetName(expander) == "Display", $"name='{AutomationProperties.GetName(expander)}'");
            // The header row is a Toolkit SettingsCard, so a string header names the header-row
            // content as it does a card's (REACTOR_A11Y_003 relies on this).
            var headerCombo = expander.Content as WinUI.ComboBox;
            H.Check("ToolkitSettings_Expander_ContentNamedFromHeader",
                headerCombo is not null && AutomationProperties.GetName(headerCombo) == "Display",
                $"name='{(headerCombo is null ? null : AutomationProperties.GetName(headerCombo))}'");

            await Update(current with { IsExpanded = true });
            var items = H.FindAllControls<Wct.SettingsCard>(c => c.Header is "Brightness" or "Night light");
            H.Check("ToolkitSettings_Expander_ExpandFromState",
                expander.IsExpanded && changes.Count == 0 && items.Count == 2,
                $"expanded={expander.IsExpanded} changes={changes.Count} items={items.Count}");
            H.Check("ToolkitSettings_Expander_ItemsTakeToolkitItemStyle",
                items.Count == 2 && items.All(c => c.Style is not null && c.BorderThickness == new Thickness(0, 1, 0, 0)),
                string.Join(";", items.Select(c => $"{c.Header}:{c.BorderThickness}")));

            expander.IsExpanded = false;
            await Harness.Render();
            H.Check("ToolkitSettings_Expander_UserCollapseReported", changes.SequenceEqual([false]), string.Join(",", changes));

            var firstRow = items.FirstOrDefault(c => c.Header as string == "Brightness");
            await Update(current with
            {
                IsExpanded = true,
                Items = [.. Items("Night light", "Brightness"),
                    SettingsCard(header: "Advanced display", onClick: () => { }).WithKey("Advanced")],
            });
            var reordered = H.FindAllControls<Wct.SettingsCard>(c => c.Header is "Brightness" or "Night light" or "Advanced display");
            var advanced = reordered.FirstOrDefault(c => c.Header as string == "Advanced display");
            H.Check("ToolkitSettings_Expander_KeyedReorderPreservesControls",
                expander.IsExpanded && changes.Count == 1 && itemCleanups == 0 && reordered.Count == 3
                && ReferenceEquals(reordered.FirstOrDefault(c => c.Header as string == "Brightness"), firstRow),
                $"count={reordered.Count} cleanups={itemCleanups}");
            H.Check("ToolkitSettings_Expander_ClickableItemStyle",
                advanced is { IsClickEnabled: true, IsTabStop: true } && advanced.Style is not null
                && firstRow is not null && !ReferenceEquals(advanced.Style, firstRow.Style));

            await Update(current with { IsExpanded = false });
            H.Check("ToolkitSettings_Expander_CollapseFromStateNotReported",
                !expander.IsExpanded && changes.Count == 1, string.Join(",", changes));

            await Update((current with { IsExpanded = true, Items = Items("Brightness") })
                .ItemsHeader(TextBlock("Items header")).ItemsFooter(TextBlock("Items footer")));
            H.Check("ToolkitSettings_Expander_ItemsHeaderFooterAndRemoval",
                H.FindText("Items header") is { ActualHeight: > 0 } && H.FindText("Items footer") is { ActualHeight: > 0 }
                && expander.Items.Count == 1 && itemCleanups == 1,
                $"cleanups={itemCleanups} items={expander.Items.Count}");

            await Update(current with { Header = "Screen", IsExpanded = true, Items = Items("Brightness"), ItemsHeader = null, ItemsFooter = null });
            H.Check("ToolkitSettings_Expander_HeaderUpdatesAndSlotsClear",
                expander.Header as string == "Screen" && expander.ItemsHeader is null && expander.ItemsFooter is null
                && H.FindText("Items header") is null);

            // A rich header mounts into the header row, reconciles in place, and is unmounted once
            // when the header goes back to text.
            int richCleanups = 0;
            await Update(current with { Header = null, HeaderContent = TextBlock("Rich display").OnUnmount(_ => richCleanups++) });
            var rich = expander.Header as WinUI.TextBlock;
            var richShown = H.FindText("Rich display") is { ActualHeight: > 0 };
            await Update(current with { HeaderContent = TextBlock("Rich display 2").OnUnmount(_ => richCleanups++) });
            var richKept = rich is not null && ReferenceEquals(expander.Header, rich) && rich.Text == "Rich display 2" && richCleanups == 0;
            await Update(current with { Header = "Screen", HeaderContent = null });
            H.Check("ToolkitSettings_Expander_RichHeaderSlot",
                richShown && richKept && richCleanups == 1 && expander.Header as string == "Screen",
                $"shown={richShown} kept={richKept} cleanups={richCleanups} header={expander.Header}");

            // No items (the factory default) is an empty list, and back.
            var cleanupsBefore = itemCleanups;
            await Update(current with { Items = [] });
            var emptied = expander.Items.Count == 0 && itemCleanups == cleanupsBefore + 1;
            await Update(current with { Items = Items("Brightness", "Night light") });
            H.Check("ToolkitSettings_Expander_NullItemsIsEmpty",
                emptied && expander.Items.Count == 2,
                $"emptied={emptied} count={expander.Items.Count} cleanups={itemCleanups - cleanupsBefore}");
        }
        finally
        {
            reconciler.UnmountChild(expander);
            H.SetContent(null);
        }
        H.Check("ToolkitSettings_Expander_UnmountTearsDownSlots", headerContentCleanups == 1 && itemCleanups == 4,
            $"header={headerContentCleanups} items={itemCleanups}");

        async Task Update(SettingsExpanderElement next)
        {
            reconciler.Reconcile(current, next, expander, ToolkitSettingsTestKit.Noop);
            current = next;
            await Harness.Render();
        }
    }
}
