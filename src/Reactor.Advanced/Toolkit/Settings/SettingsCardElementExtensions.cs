using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

// The generator writes the rest of this class (spec 058 §5.5). A member declared here replaces
// the generated one of the same name, which keeps the Toolkit's ContentAlignment enum off the
// fluent surface in favor of SettingsCardContentAlignment.
public static partial class SettingsCardElementExtensions
{
    /// <summary>Sets where the card's content sits (issue #1505): on the right (the default),
    /// on the left with the header hidden, or below the header.</summary>
    public static SettingsCardElement ContentAlignment(this SettingsCardElement el, SettingsCardContentAlignment alignment)
        => el with
        {
            ContentAlignment = alignment switch
            {
                SettingsCardContentAlignment.Left => Wct.ContentAlignment.Left,
                SettingsCardContentAlignment.Vertical => Wct.ContentAlignment.Vertical,
                _ => Wct.ContentAlignment.Right,
            },
        };

    /// <summary>Shows or hides a clickable card's action icon. It is visible by default.</summary>
    public static SettingsCardElement ActionIconVisible(this SettingsCardElement el, bool visible)
        => el with { IsActionIconVisible = visible };

    /// <summary>Configures the underlying Toolkit <c>SettingsCard</c> after every mount and update,
    /// for properties the element does not surface. Chainable.</summary>
    public static SettingsCardElement Set(this SettingsCardElement el, Action<Wct.SettingsCard> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        return el with { Setters = [.. el.Setters, card => configure(card)] };
    }
}
