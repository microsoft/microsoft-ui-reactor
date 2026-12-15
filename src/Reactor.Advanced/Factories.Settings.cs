using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;

namespace Microsoft.UI.Reactor.Advanced;

// Issue #1505 — the Windows Community Toolkit's SettingsCard and SettingsExpander.
// The elements are generated wrappers (Toolkit/Settings) that register their handlers, and the
// Toolkit's XAML metadata, from their own static constructors. These factories keep the call
// shape of the settings card design in #1531 on top of the generated records.
public static partial class Factories
{
    /// <summary>
    /// Creates a settings card (issue #1505): a Windows 11 settings row with a header, an optional
    /// description and icon, and a control on the right. It renders the Windows Community
    /// Toolkit's <c>SettingsCard</c>, with its look in light, dark and high contrast, its narrow
    /// layout, and its keyboard and UI Automation behavior.
    /// </summary>
    /// <param name="header">The header text.</param>
    /// <param name="description">The description below the header.</param>
    /// <param name="icon">The icon on the left, for example <c>FontIcon("\uE7E7")</c>.</param>
    /// <param name="content">The control on the right, for example a <c>ToggleSwitch</c>. When the
    /// card is narrower than 476 pixels it moves below the header. Content without its own UI
    /// Automation name gets the header as its name, as in the Toolkit: that includes a check box,
    /// radio button that shows its own text, so give those
    /// <c>.AutomationName(...)</c> when the header is not the right name.</param>
    /// <param name="onClick">Makes the card clickable. A clickable card is a button: it shows a
    /// chevron and hover and pressed states, can be focused with Tab, and runs
    /// <paramref name="onClick"/> on a click, on Enter or Space, and on a UI Automation Invoke.
    /// Narrator reads it as a button named after the header.</param>
    /// <example>
    /// <code>
    /// SettingsCard("Notifications", description: "Alerts from apps and the system",
    ///     icon: FontIcon("\uE7E7"), content: ToggleSwitch(notify, setNotify));
    /// </code>
    /// </example>
    [NamesContentFrom("header")]
    public static SettingsCardElement SettingsCard(
        string header,
        string? description = null,
        IconData? icon = null,
        Element? content = null,
        Action? onClick = null)
        => new() { Header = header, Description = description, HeaderIcon = icon, Content = content, OnClick = onClick };

    /// <summary>
    /// Creates a settings card whose header and description are elements, for rich content
    /// such as text with a link. A plain text element renders exactly like the string overload.
    /// An element header does not name the card or its content for UI Automation: give a
    /// clickable card, and the content, <c>.AutomationName(...)</c>.
    /// See <see cref="SettingsCard(string, string?, IconData?, Element?, Action?)"/>.
    /// </summary>
    [NamesContentFrom("header")]
    public static SettingsCardElement SettingsCard(
        Element header,
        Element? description = null,
        IconData? icon = null,
        Element? content = null,
        Action? onClick = null)
    {
        var (headerText, headerContent) = SplitSettingsText(header);
        var (descriptionText, descriptionContent) = SplitSettingsText(description);
        return new()
        {
            Header = headerText,
            Description = descriptionText,
            HeaderIcon = icon,
            Content = content,
            OnClick = onClick,
            HeaderContent = headerContent,
            DescriptionContent = descriptionContent,
        };
    }

    /// <summary>
    /// Creates a clickable settings card driven by a <see cref="Command"/>: the command's
    /// label, description and icon fill the header, description and icon, a click runs the
    /// command (a later <c>.Click(...)</c> takes precedence), the card is disabled while the
    /// command cannot run, and its accelerator and access key are applied, as with
    /// <c>Button(Command)</c>. An <c>.IsEnabled(...)</c> set on the card wins over the command, as
    /// on a button, so put extra conditions in the command's <c>CanExecute</c>.
    /// </summary>
    public static SettingsCardElement SettingsCard(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new() { Command = command };
    }

    /// <summary>
    /// Creates a settings expander (issue #1505): a settings card that expands to show more
    /// settings. It renders the Windows Community Toolkit's <c>SettingsExpander</c>.
    /// </summary>
    /// <param name="header">The header text.</param>
    /// <param name="description">The description below the header.</param>
    /// <param name="icon">The icon on the left.</param>
    /// <param name="content">The control in the header row, next to the expand button. It is
    /// always visible; it is <b>not</b> the expanding body, which is <paramref name="items"/>.</param>
    /// <param name="isExpanded">The expanded state. Omit it to let the expander keep its own state;
    /// pass a value (with <paramref name="onIsExpandedChanged"/>) to control it from your state.</param>
    /// <param name="onIsExpandedChanged">Called when the user expands or collapses the expander.</param>
    /// <param name="items">The body shown when expanded, one row per item. Settings cards take the
    /// expander-item look (a divider line and indented padding). Use <c>.WithKey(...)</c> on items
    /// that move. Add content above or below them with <c>.ItemsHeader(...)</c> and
    /// <c>.ItemsFooter(...)</c>.</param>
    /// <example>
    /// <code>
    /// SettingsExpander("Display", description: "Brightness, night light and scale",
    ///     icon: FontIcon("\uE7F4"),
    ///     content: ComboBox(["100%", "125%", "150%"], scale, setScale),
    ///     isExpanded: open, onIsExpandedChanged: setOpen,
    ///     items: [
    ///         SettingsCard("Brightness", content: Slider(brightness, 0, 100, setBrightness)),
    ///         SettingsCard("Night light", content: ToggleSwitch(nightLight, setNightLight)),
    ///     ]);
    /// </code>
    /// </example>
    [NamesContentFrom("header")]
    public static SettingsExpanderElement SettingsExpander(
        string header,
        string? description = null,
        IconData? icon = null,
        Element? content = null,
        Optional<bool> isExpanded = default,
        Action<bool>? onIsExpandedChanged = null,
        Element[]? items = null)
        => new()
        {
            Header = header,
            Description = description,
            HeaderIcon = icon,
            Content = content,
            IsExpanded = isExpanded,
            OnIsExpandedChanged = onIsExpandedChanged,
            Items = items ?? [],
        };

    /// <summary>
    /// Creates a settings expander whose header and description are elements, for rich content
    /// such as text with a link. A plain text element renders exactly like the string overload.
    /// An element header does not name the expander or its header-row content for UI
    /// Automation: give them <c>.AutomationName(...)</c>.
    /// See <see cref="SettingsExpander(string, string, IconData, Element, Optional{bool}, Action{bool}, Element[])"/>.
    /// </summary>
    [NamesContentFrom("header")]
    public static SettingsExpanderElement SettingsExpander(
        Element header,
        Element? description = null,
        IconData? icon = null,
        Element? content = null,
        Optional<bool> isExpanded = default,
        Action<bool>? onIsExpandedChanged = null,
        Element[]? items = null)
    {
        var (headerText, headerContent) = SplitSettingsText(header);
        var (descriptionText, descriptionContent) = SplitSettingsText(description);
        return new()
        {
            Header = headerText,
            Description = descriptionText,
            HeaderIcon = icon,
            Content = content,
            IsExpanded = isExpanded,
            OnIsExpandedChanged = onIsExpandedChanged,
            Items = items ?? [],
            HeaderContent = headerContent,
            DescriptionContent = descriptionContent,
        };
    }

    // A plain text element (what a string converts to) is rendered as text, exactly like the
    // string overload, so SettingsCard("Header", description: HyperlinkButton(...)) keeps a
    // native string header that names the content and the clickable card. Any styling, setter
    // or modifier makes it rich content, rendered as given.
    internal static (string? Text, Element? Content) SplitSettingsText(Element? element)
        => element is TextBlockElement { Modifiers: null } text
            && !Element.HasBehavioralExtras(text)
            && TextBlockElement.DiffProps(new TextBlockElement(text.Content), text) == TextPropChanged.None
            ? (text.Content, null)
            : (null, element);
}
