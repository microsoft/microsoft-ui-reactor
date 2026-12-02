using Microsoft.UI.Reactor.Core;
using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

/// <summary>Fluent modifiers for <see cref="SettingsCardElement"/> and <see cref="SettingsExpanderElement"/>.</summary>
public static class SettingsElementExtensions
{
    /// <summary>Sets where the card's content sits (issue #1505): on the right (the default),
    /// on the left with the header hidden, or below the header.</summary>
    public static SettingsCardElement ContentAlignment(this SettingsCardElement el, SettingsCardContentAlignment alignment)
        => el with { ContentAlignment = alignment };

    /// <summary>Sets the icon a clickable card shows on its right. <c>null</c> restores the default chevron.</summary>
    public static SettingsCardElement ActionIcon(this SettingsCardElement el, IconData? icon)
        => el with { ActionIcon = icon };

    /// <summary>Sets the tooltip of a clickable card's action icon.</summary>
    public static SettingsCardElement ActionIconToolTip(this SettingsCardElement el, string? toolTip)
        => el with { ActionIconToolTip = toolTip };

    /// <summary>Shows or hides a clickable card's action icon. It is visible by default.</summary>
    public static SettingsCardElement ActionIconVisible(this SettingsCardElement el, bool visible)
        => el with { IsActionIconVisible = visible };

    /// <summary>Wires the click handler (sets <see cref="SettingsCardElement.OnClick"/>), which makes
    /// the card clickable. Passing <c>null</c> clears it; a card made from a <see cref="Command"/>
    /// stays clickable through its command.</summary>
    public static SettingsCardElement Click(this SettingsCardElement el, Action? handler)
        => el with { OnClick = handler };

    /// <summary>Configures the underlying Toolkit <c>SettingsCard</c> after every mount and update,
    /// for properties the element does not surface. Chainable.</summary>
    public static SettingsCardElement Set(this SettingsCardElement el, Action<Wct.SettingsCard> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return el with { Setters = [.. el.Setters, card => configure(card)] };
    }

    /// <summary>Wires the expand-state-changed handler of a settings expander. Passing <c>null</c> clears.</summary>
    public static SettingsExpanderElement IsExpandedChanged(this SettingsExpanderElement el, Action<bool>? handler)
        => el with { OnIsExpandedChanged = handler };

    /// <summary>Sets content shown above the items, inside the expanding body.</summary>
    public static SettingsExpanderElement ItemsHeader(this SettingsExpanderElement el, Element? header)
        => el with { ItemsHeader = header };

    /// <summary>Sets content shown below the items, inside the expanding body.</summary>
    public static SettingsExpanderElement ItemsFooter(this SettingsExpanderElement el, Element? footer)
        => el with { ItemsFooter = footer };

    /// <summary>Configures the underlying Toolkit <c>SettingsExpander</c> after every mount and update,
    /// for properties the element does not surface. Chainable.</summary>
    public static SettingsExpanderElement Set(this SettingsExpanderElement el, Action<Wct.SettingsExpander> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return el with { Setters = [.. el.Setters, configure] };
    }
}
