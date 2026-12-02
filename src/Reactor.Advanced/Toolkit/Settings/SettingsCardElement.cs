using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.V1Protocol.Descriptor;
using Microsoft.UI.Reactor.Wrappers;
using Microsoft.UI.Xaml;
using WinUI = Microsoft.UI.Xaml.Controls;
using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

/// <summary>
/// A Windows 11 settings row (issue #1505): an optional icon, a header, an optional description
/// and a control. It renders the Windows Community Toolkit's <c>SettingsCard</c>, so it has the
/// Toolkit's look, states, narrow layout, keyboard and UI Automation behavior. Create it with
/// <see cref="Factories.SettingsCard(string, string?, IconData?, Element?, Action?)"/>.
/// </summary>
/// <param name="Header">The header text. <see cref="HeaderContent"/>, when set, is shown instead.</param>
/// <param name="Description">The description below the header. <see cref="DescriptionContent"/>,
/// when set, is shown instead.</param>
/// <param name="Icon">The icon on the left of the header.</param>
/// <param name="Content">The control on the right of the card, or below the header in a narrow
/// card and with <see cref="SettingsCardContentAlignment.Vertical"/>. Content without its own
/// UI Automation name gets the header text as its name, as in the Toolkit: that includes a check
/// box or radio button that shows its own text, so give those
/// <c>.AutomationName(...)</c> when the header is not the right name.</param>
/// <param name="OnClick">Makes the card clickable. A clickable card is a button: it shows a
/// chevron and hover and pressed states, takes keyboard focus, and runs this callback on a
/// click, on Enter or Space, and on a UI Automation Invoke.</param>
// The wrapper generator emits the descriptor and registration against this hand-written record.
// Header and Description stay native strings unless rich content is given, so the Toolkit still
// names the card and its content from them. ReactorSettingsCard dispatches Click to OnClick or
// the command, and adds the UI Automation Invoke pattern the Toolkit's peer lacks.
[GenerateReactorDescriptor(typeof(ReactorSettingsCard), RegisterAssembly = true, ClearValueOnUnset = true,
    Exclude = new[] { "Click" })]
[WrapElementSlot(nameof(HeaderContent), ControlProperty = "Header", TextProperty = nameof(Header))]
[WrapElementSlot(nameof(DescriptionContent), ControlProperty = "Description", TextProperty = nameof(Description))]
[WrapElementSlot(nameof(HeaderIconElement), ControlProperty = "HeaderIcon")]
[WrapManual(nameof(ActionIcon))]
[WrapManual(nameof(Command))]
[WrapManual(nameof(ContentAlignment))]
public sealed partial record SettingsCardElement(
    string? Header,
    string? Description = null,
    IconData? Icon = null,
    Element? Content = null,
    Action? OnClick = null) : Element
{
    /// <summary>Rich header content, such as text with a link. Shown instead of <see cref="Header"/>.</summary>
    public Element? HeaderContent { get; init; }

    /// <summary>Rich description content, such as text with a link. Shown instead of <see cref="Description"/>.</summary>
    public Element? DescriptionContent { get; init; }

    /// <summary>
    /// The command that drives a card made with <see cref="Factories.SettingsCard(Command)"/>.
    /// Its label, description and icon fill the header, description and icon; a click runs its
    /// action (an <see cref="OnClick"/> callback takes precedence); and its
    /// <see cref="Command.IsEnabled"/> sets the card's enabled state. A command without an
    /// action does not make the card clickable.
    /// </summary>
    public Command? Command { get; init; }

    /// <summary>Where the content sits. See <see cref="SettingsCardContentAlignment"/>.</summary>
    public SettingsCardContentAlignment ContentAlignment { get; init; }

    /// <summary>The icon a clickable card shows on its right. <c>null</c> keeps the default chevron.</summary>
    public IconData? ActionIcon { get; init; }

    /// <summary>The tooltip of the action icon.</summary>
    public string? ActionIconToolTip { get; init; }

    /// <summary>Whether a clickable card shows its action icon. Defaults to <c>true</c>.</summary>
    public bool IsActionIconVisible { get; init; } = true;

    internal Action<ReactorSettingsCard>[] Setters { get; init; } = [];

    // The icon is Reactor's Icon element, mounted into the Toolkit's HeaderIcon slot.
    private Element? HeaderIconElement => Icon is null ? null : global::Microsoft.UI.Reactor.Factories.Icon(Icon);

    /// <summary>Whether the card is a button: it has an <see cref="OnClick"/> callback or a
    /// command with an action.</summary>
    internal bool IsClickable => OnClick is not null || Command?.Execute is not null || Command?.ExecuteAsync is not null;

    internal override bool HasCallbacks => OnClick is not null || Command is not null;

    /// <summary>Runs a click: the <see cref="OnClick"/> callback, otherwise the command's action.</summary>
    internal static void Dispatch(ReactorSettingsCard card)
    {
        if (Reconciler.GetElementTag(card) is not SettingsCardElement el) return;
        if (el.OnClick is { } onClick) onClick();
        else if (el.Command is { IsEnabled: true } command)
        {
            if (command.Execute is { } execute) execute();
            else if (command.ExecuteAsync is { } executeAsync) _ = executeAsync();
        }
    }

    private static partial ControlDescriptor<SettingsCardElement, ReactorSettingsCard> Customize(
        ControlDescriptor<SettingsCardElement, ReactorSettingsCard> d) => d
        .OneWay<bool>(static e => e.IsClickable, static (c, v) => c.IsClickEnabled = v)
        .OneWay<SettingsCardContentAlignment>(static e => e.ContentAlignment, static (c, v) => c.ContentAlignment = v switch
        {
            SettingsCardContentAlignment.Left => Wct.ContentAlignment.Left,
            SettingsCardContentAlignment.Vertical => Wct.ContentAlignment.Vertical,
            _ => Wct.ContentAlignment.Right,
        })
        // A command that cannot run disables the card, as Button(Command) does. Unlike Button, the
        // card keeps it disabled against a later .IsEnabled(true), as #1531's design did. Once the
        // command can run again, IsEnabled goes back to the .IsEnabled(...) modifier, or to the default.
        .ImperativeBridged(
            mount: static (ctx, c, e) => c.CommandBlocked = e.Command is { IsEnabled: false },
            update: static (ctx, c, o, n) =>
            {
                var blocked = n.Command is { IsEnabled: false };
                if (blocked == c.CommandBlocked) return;
                c.CommandBlocked = blocked;
                if (blocked) return;
                if (n.Modifiers?.IsEnabled is { } enabled) c.IsEnabled = enabled;
                else c.ClearValue(WinUI.Control.IsEnabledProperty);
            })
        // The Toolkit's default action icon is a chevron it owns, so removing a custom icon puts
        // that default back rather than clearing the property. The card tracks the icon it
        // mounted: a .Set(...) or OnUnmount callback may replace or clear the property, and that
        // foreign value must be neither reconciled nor unmounted, nor leak the owned icon.
        .ImperativeBridged(
            mount: static (ctx, c, e) =>
            {
                if (e.ActionIcon is not { } icon) return;
                var child = (WinUI.IconElement)ctx.MountChild(global::Microsoft.UI.Reactor.Factories.Icon(icon))!;
                c.OwnedActionIcon = child;
                c.ActionIcon = child;
            },
            update: static (ctx, c, o, n) =>
            {
                if (Equals(o.ActionIcon, n.ActionIcon)) return;
                var owned = c.OwnedActionIcon;
                var oldIcon = owned is null || o.ActionIcon is null ? null : global::Microsoft.UI.Reactor.Factories.Icon(o.ActionIcon);
                if (n.ActionIcon is null)
                {
                    if (owned is null) return;
                    ctx.ReconcileChild(oldIcon, null, owned);
                    c.OwnedActionIcon = null;
                    if (ReferenceEquals(c.GetValue(Wct.SettingsCard.ActionIconProperty), owned)) c.RestoreDefaultActionIcon();
                    return;
                }
                var next = (WinUI.IconElement)ctx.ReconcileChild(oldIcon, global::Microsoft.UI.Reactor.Factories.Icon(n.ActionIcon), owned)!;
                c.OwnedActionIcon = next;
                if (!ReferenceEquals(c.GetValue(Wct.SettingsCard.ActionIconProperty), next)) c.ActionIcon = next;
            },
            unmount: static (ctx, c) =>
            {
                if (c.OwnedActionIcon is not { } owned) return;
                c.OwnedActionIcon = null;
                ctx.Reconciler.UnmountChild(owned);
                if (ReferenceEquals(c.GetValue(Wct.SettingsCard.ActionIconProperty), owned)) c.RestoreDefaultActionIcon();
            });
}
