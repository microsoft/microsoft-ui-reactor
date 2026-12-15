using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

/// <summary>
/// A Windows 11 settings row (issue #1505): an optional icon, a header, an optional description
/// and a control. It renders the Windows Community Toolkit's <c>SettingsCard</c>, so it has the
/// Toolkit's look, states, narrow layout, keyboard and UI Automation behavior. Create it with
/// <see cref="Factories.SettingsCard(string, string?, IconData?, Element?, Action?)"/>.
/// </summary>
// Generated from the Toolkit control: Header and Description are text-or-element slots (a string
// stays native, so the Toolkit names the card and its content), HeaderIcon and ActionIcon take
// IconData, onClick or a command with an action turns on IsClickEnabled, a Reactor Command fills
// the header, description and icon, and a removed action icon brings the Toolkit's chevron back.
// The wrapped type is ReactorSettingsCard, the Toolkit card plus a working UI Automation Invoke.
[GenerateReactorWrapper(typeof(ReactorSettingsCard), Exclude = new[] { "CommandParameter" })]
[WrapCommand(Label = "Header", Description = "Description", Icon = "HeaderIcon")]
[NamesContentFrom("Header")]
public sealed partial record SettingsCardElement;

/// <summary>
/// A settings card that expands to show more settings (issue #1505). It renders the Windows
/// Community Toolkit's <c>SettingsExpander</c>. Create it with
/// <see cref="Factories.SettingsExpander(string, string, IconData, Element, Optional{bool}, Action{bool}, Element[])"/>.
/// </summary>
// Header, Description, HeaderIcon, Content and the items header and footer are generated slots,
// Items is the expanding body, and IsExpanded is controlled through the Expanded and Collapsed
// events. The header row is a Toolkit SettingsCard, so a string header names its content too.
[GenerateReactorWrapper(typeof(Wct.SettingsExpander))]
[WrapControlled("IsExpanded", Events = new[] { "Expanded", "Collapsed" })]
[NamesContentFrom("Header")]
public sealed partial record SettingsExpanderElement;

/// <summary>
/// The Toolkit's <c>SettingsCard</c> with a working UI Automation Invoke pattern. The Toolkit's
/// peer reports the pattern on a clickable card but does not implement
/// <see cref="IInvokeProvider"/>, so an Invoke from Narrator or a test client fails
/// (CommunityToolkit/Windows#391, still open in 8.3.261208). Drop this subclass once the Toolkit
/// fix ships.
/// </summary>
/// <remarks>
/// The XAML runtime only knows the Toolkit's types: a subclass it cannot resolve is treated as
/// its nearest WinRT base (<c>ButtonBase</c>), and the Toolkit's style then fails its
/// <c>TargetType</c> check. Reporting the Toolkit's runtime class name keeps the card's style,
/// template and item styles working.
/// </remarks>
[global::WinRT.WinRTRuntimeClassName("CommunityToolkit.WinUI.Controls.SettingsCard")]
internal sealed partial class ReactorSettingsCard : Wct.SettingsCard
{
    protected override AutomationPeer OnCreateAutomationPeer() => new InvokableSettingsCardAutomationPeer(this);
}

/// <summary>
/// The Toolkit's <c>SettingsCardAutomationPeer</c> plus <see cref="IInvokeProvider"/>. The base
/// peer already returns itself for <see cref="PatternInterface.Invoke"/> when the card is
/// clickable, so implementing the interface is enough to make that pattern usable.
/// </summary>
internal sealed partial class InvokableSettingsCardAutomationPeer(ReactorSettingsCard owner)
    : Wct.SettingsCardAutomationPeer(owner), IInvokeProvider
{
    // UIA_E_ELEMENTNOTENABLED, the ElementNotEnabledException UI Automation clients expect.
    private const int UiaElementNotEnabled = unchecked((int)0x80040200);

    public void Invoke()
    {
        if (!IsEnabled())
            throw new global::System.Runtime.InteropServices.COMException("The settings card is not enabled.", UiaElementNotEnabled);
        if (Owner is not ReactorSettingsCard { IsClickEnabled: true } card) return;
        // A client can keep this provider after the card unmounts, and Reactor leaves the element
        // tag in place. An unmounted card is out of the live tree, where a click can't reach it either.
        if (!card.IsLoaded) return;
        RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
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
