namespace Microsoft.UI.Reactor.Advanced;

/// <summary>
/// Where a <see cref="SettingsCardElement"/> places its content (issue #1505). Mirrors the
/// Windows Community Toolkit's <c>SettingsCard.ContentAlignment</c>.
/// </summary>
public enum SettingsCardContentAlignment
{
    /// <summary>The content sits to the right of the header. This is the default. When the
    /// card is narrower than 476 pixels the content moves below the header, and below 286
    /// pixels the icon is hidden as well.</summary>
    Right,

    /// <summary>The content is left-aligned, and the icon, header and description are hidden.
    /// Use it for content that carries its own label, such as a check box.</summary>
    Left,

    /// <summary>The content sits below the header and the description.</summary>
    Vertical,
}
