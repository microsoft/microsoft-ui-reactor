using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using WinUI = Microsoft.UI.Xaml.Controls;
using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

/// <summary>
/// The Toolkit's <c>SettingsCard</c> as Reactor mounts it. It dispatches clicks to the
/// element's <c>OnClick</c> or command, and gives a clickable card a working UI Automation
/// Invoke pattern: the Toolkit's peer reports the pattern but does not implement
/// <see cref="IInvokeProvider"/>, so an Invoke from Narrator or a test client fails
/// (CommunityToolkit/Windows#391).
/// </summary>
/// <remarks>
/// The XAML runtime only knows the Toolkit's types: a subclass it cannot resolve is treated as
/// its nearest WinRT base (<c>ButtonBase</c>), and the Toolkit's <c>SettingsCard</c> style then
/// fails its <c>TargetType</c> check. Reporting the Toolkit's runtime class name keeps the
/// card's style, template and item styles working.
/// </remarks>
[global::WinRT.WinRTRuntimeClassName("CommunityToolkit.WinUI.Controls.SettingsCard")]
internal sealed partial class ReactorSettingsCard : Wct.SettingsCard
{
    public ReactorSettingsCard()
    {
        // The Toolkit's own default action icon: the chevron FontIcon its constructor sets as a
        // local value (8.3.261208). Snapshotted so removing a custom icon puts that same icon back.
        _defaultActionIcon = ReadLocalValue(ActionIconProperty);
        Click += static (sender, _) => SettingsCardElement.Dispatch((ReactorSettingsCard)sender);
        // Modifiers run after the descriptor, so an .IsEnabled(true) written later must not
        // re-enable a card whose command cannot run.
        RegisterPropertyChangedCallback(IsEnabledProperty, static (d, _) =>
        {
            var card = (ReactorSettingsCard)d;
            if (card._commandBlocked && card.IsEnabled) card.IsEnabled = false;
        });
    }

    private readonly object _defaultActionIcon;
    private bool _commandBlocked;

    /// <summary>The action icon the descriptor mounted, if any. Tracked apart from the property,
    /// which code outside Reactor may replace.</summary>
    internal WinUI.IconElement? OwnedActionIcon { get; set; }

    /// <summary>Whether the card's command cannot run. While true the card stays disabled.</summary>
    internal bool CommandBlocked
    {
        get => _commandBlocked;
        set
        {
            _commandBlocked = value;
            if (value) IsEnabled = false;
        }
    }

    /// <summary>Puts the Toolkit's default action icon back after a custom one is removed.</summary>
    internal void RestoreDefaultActionIcon()
    {
        if (_defaultActionIcon == DependencyProperty.UnsetValue) ClearValue(ActionIconProperty);
        else SetValue(ActionIconProperty, _defaultActionIcon);
    }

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
        RaiseAutomationEvent(AutomationEvents.InvokePatternOnInvoked);
        SettingsCardElement.Dispatch(card);
        // A native command set through .Set(...) runs on a click, so it runs on Invoke too.
        // ButtonBase has no public way to raise Click, so native Click handlers added through
        // .Set(...) do not run here; the Toolkit fix (CommunityToolkit/Windows#391) covers that.
        if (card.Command is { } native && native.CanExecute(card.CommandParameter))
            native.Execute(card.CommandParameter);
    }
}
