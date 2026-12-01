using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Wrappers;
using Wct = CommunityToolkit.WinUI.Controls;

namespace Microsoft.UI.Reactor.Advanced;

/// <summary>
/// A settings card that expands to show more settings (issue #1505). It renders the Windows
/// Community Toolkit's <c>SettingsExpander</c>. Create it with
/// <see cref="Factories.SettingsExpander(string, string, IconData, Element, Optional{bool}, Action{bool}, Element[])"/>.
/// </summary>
/// <param name="Header">The header text. <see cref="HeaderContent"/>, when set, is shown instead.</param>
/// <param name="Description">The description below the header. <see cref="DescriptionContent"/>,
/// when set, is shown instead.</param>
/// <param name="Icon">The icon on the left of the header.</param>
/// <param name="Content">The control in the header row, next to the expand button, for example a
/// combo box. It is always visible; the expanding body is <paramref name="Items"/>.</param>
/// <param name="IsExpanded">The expanded state. Leave it unset to let the expander keep its own
/// state; set it (with <paramref name="OnIsExpandedChanged"/>) to control it from your state.</param>
/// <param name="OnIsExpandedChanged">Called when the user expands (<c>true</c>) or collapses
/// (<c>false</c>) the expander.</param>
/// <param name="Items">The body that shows when the expander is expanded, one row per item. Items
/// that are settings cards take the expander-item look, as in the Toolkit. Use
/// <c>.WithKey(...)</c> for items that move.</param>
// Everything but the record itself is generated: the text-or-element Header and Description,
// the icon, content and items header/footer slots, the Items host and the controlled IsExpanded.
[GenerateReactorDescriptor(typeof(Wct.SettingsExpander), RegisterAssembly = true)]
[WrapElementSlot(nameof(HeaderContent), ControlProperty = "Header", TextProperty = nameof(Header))]
[WrapElementSlot(nameof(DescriptionContent), ControlProperty = "Description", TextProperty = nameof(Description))]
[WrapElementSlot(nameof(HeaderIconElement), ControlProperty = "HeaderIcon")]
[WrapElementSlot(nameof(Content))]
[WrapElementSlot(nameof(ItemsHeader))]
[WrapElementSlot(nameof(ItemsFooter))]
[WrapControlled(nameof(IsExpanded), Events = new[] { "Expanded", "Collapsed" })]
public sealed partial record SettingsExpanderElement(
    string? Header,
    string? Description = null,
    IconData? Icon = null,
    Element? Content = null,
    Optional<bool> IsExpanded = default,
    Action<bool>? OnIsExpandedChanged = null,
    Element[]? Items = null) : Element
{
    /// <summary>Rich header content, such as text with a link. Shown instead of <see cref="Header"/>.</summary>
    public Element? HeaderContent { get; init; }

    /// <summary>Rich description content, such as text with a link. Shown instead of <see cref="Description"/>.</summary>
    public Element? DescriptionContent { get; init; }

    /// <summary>Content above the items, inside the expanding body.</summary>
    public Element? ItemsHeader { get; init; }

    /// <summary>Content below the items, inside the expanding body.</summary>
    public Element? ItemsFooter { get; init; }

    internal Action<Wct.SettingsExpander>[] Setters { get; init; } = [];

    // The icon is Reactor's Icon element, mounted into the Toolkit's HeaderIcon slot.
    private Element? HeaderIconElement => Icon is null ? null : global::Microsoft.UI.Reactor.Factories.Icon(Icon);

    internal override bool HasCallbacks => OnIsExpandedChanged is not null;
}
