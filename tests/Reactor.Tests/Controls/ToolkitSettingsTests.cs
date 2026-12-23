using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Advanced;
using Xunit;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Microsoft.UI.Reactor.Tests.Controls;

/// <summary>
/// Issue #1505 — the pure parts of the Toolkit SettingsCard and SettingsExpander wrappers in
/// Microsoft.UI.Reactor.Advanced: the factory overloads over the generated records, the
/// text-or-element split, and the hand-written modifiers. Mounting, the Toolkit template and UI Automation run against live
/// controls in the <c>ToolkitSettings_*</c> selftests. Adapted from the tests in PR #1531.
/// </summary>
public sealed class ToolkitSettingsTests
{
    [Fact]
    public void StringOverload_FillsTheCard()
    {
        Action open = () => { };
        var icon = FontIcon("\uE7E7");
        var card = SettingsCard("Notifications", description: "Alerts", icon: icon, content: TextBlock("x"), onClick: open);

        Assert.Equal("Notifications", card.Header);
        Assert.Equal("Alerts", card.Description);
        Assert.Same(icon, card.HeaderIcon);
        Assert.Same(open, card.OnClick);
        Assert.Null(card.HeaderContent);
        // Unset values leave the Toolkit's defaults in place; onClick turns on IsClickEnabled at mount.
        Assert.False(card.ContentAlignment.HasValue);
        Assert.False(card.IsActionIconVisible.HasValue);
        Assert.False(card.IsClickEnabled.HasValue);
    }

    [Fact]
    public void ElementOverload_KeepsPlainTextAsTextAndRichContentAsElements()
    {
        var link = HyperlinkButton("Learn more");
        var card = SettingsCard("Header", description: link);

        Assert.Equal("Header", card.Header);
        Assert.Null(card.HeaderContent);
        Assert.Null(card.Description);
        Assert.Same(link, card.DescriptionContent);

        var bold = TextBlock("Bold").Bold();
        var styled = SettingsCard(bold, description: TextBlock("Plain description"));
        Assert.Null(styled.Header);
        Assert.Same(bold, styled.HeaderContent);
        Assert.Equal("Plain description", styled.Description);
        Assert.Null(styled.DescriptionContent);

        var named = SettingsCard(TextBlock("Named").AutomationName("Other"));
        Assert.Null(named.Header);
        Assert.NotNull(named.HeaderContent);
    }

    [Theory]
    [InlineData("MaxLines")]
    [InlineData("IsTextSelectionEnabled")]
    [InlineData("TextWrapping")]
    [InlineData("TextDecorations")]
    public void ElementOverload_StyledTextIsRichContent(string styling)
    {
        // Styling that ShallowEquals does not compare must still keep the text an element, or
        // it would be dropped when the text is shown as a plain header.
        var text = styling switch
        {
            "MaxLines" => TextBlock("Version 1.2.3") with { MaxLines = 1 },
            "IsTextSelectionEnabled" => TextBlock("Version 1.2.3") with { IsTextSelectionEnabled = true },
            "TextWrapping" => TextBlock("Version 1.2.3") with { TextWrapping = global::Microsoft.UI.Xaml.TextWrapping.NoWrap },
            _ => TextBlock("Version 1.2.3") with { TextDecorations = global::Windows.UI.Text.TextDecorations.Underline },
        };

        var card = SettingsCard("About", description: text);

        Assert.Null(card.Description);
        Assert.Same(text, card.DescriptionContent);
    }

    [Fact]
    public void ElementOverload_TextWithBehavioralExtrasIsRichContent()
    {
        // An attached layout value lives in the extras bucket, not the props or modifiers, so
        // only the extras check keeps this text an element.
        var text = TextBlock("Version 1.2.3").Grid(row: 1);
        Assert.Null(text.Modifiers);
        Assert.True(Element.HasBehavioralExtras(text));

        var card = SettingsCard("About", description: text);

        Assert.Null(card.Description);
        Assert.Same(text, card.DescriptionContent);
    }

    [Fact]
    public void CommandOverload_BindsTheCommandAndLeavesItsTextToTheCommand()
    {
        var command = new Command { Label = "Sync", Description = "Last synced now", Icon = FontIcon("\uE895"), Execute = () => { } };
        var card = SettingsCard(command);

        // [WrapCommand] fills the header, description and icon from the command at mount while the
        // element leaves them unset (checked against live controls in the AdvancedSettings selftests).
        Assert.Same(command, card.Command);
        Assert.Null(card.Header);
        Assert.Null(card.Description);
        Assert.Null(card.HeaderIcon);
        Assert.Null(card.OnClick);
        Assert.Throws<ArgumentNullException>(() => SettingsCard((Command)null!));
    }

    [Fact]
    public void ExpanderOverloads_FillTheExpander()
    {
        Action<bool> changed = _ => { };
        var items = new Element[] { SettingsCard("A"), TextBlock("B") };
        var expander = SettingsExpander("Display", description: "Scale", content: TextBlock("125%"),
            isExpanded: true, onIsExpandedChanged: changed, items: items);

        Assert.Equal("Display", expander.Header);
        Assert.Equal("Scale", expander.Description);
        Assert.True(expander.IsExpanded is { HasValue: true, Value: true });
        Assert.Same(changed, expander.OnIsExpandedChanged);
        Assert.Same(items, expander.Items);
        Assert.False(SettingsExpander("Uncontrolled").IsExpanded.HasValue);
        Assert.Empty(SettingsExpander("No items").Items);

        var rich = SettingsExpander(HyperlinkButton("Display"), description: TextBlock("Plain"));
        Assert.Null(rich.Header);
        Assert.NotNull(rich.HeaderContent);
        Assert.Equal("Plain", rich.Description);
    }

    [Fact]
    public void Modifiers_SetTheirFields()
    {
        Action click = () => { };
        var card = SettingsCard("Storage")
            .Click(click)
            .ContentAlignment(SettingsCardContentAlignment.Vertical)
            .ActionIcon(FontIcon("\uE8A7"))
            .ActionIconToolTip("Open")
            .ActionIconVisible(false);
        Assert.Same(click, card.OnClick);
        Assert.Equal(global::CommunityToolkit.WinUI.Controls.ContentAlignment.Vertical, card.ContentAlignment.Value);
        Assert.Equal(global::CommunityToolkit.WinUI.Controls.ContentAlignment.Left,
            card.ContentAlignment(SettingsCardContentAlignment.Left).ContentAlignment.Value);
        Assert.Equal(FontIcon("\uE8A7"), card.ActionIcon);
        Assert.Equal("Open", card.ActionIconToolTip.Value);
        Assert.True(card.IsActionIconVisible is { HasValue: true, Value: false });
        Assert.Null(card.ActionIcon(null).ActionIcon);
        Assert.Null(card.Click(null).OnClick);

        Action<bool> changed = _ => { };
        var header = TextBlock("Above");
        var footer = TextBlock("Below");
        var expander = SettingsExpander("Display").ItemsHeader(header).ItemsFooter(footer).IsExpandedChanged(changed);
        Assert.Same(header, expander.ItemsHeader);
        Assert.Same(footer, expander.ItemsFooter);
        Assert.Same(changed, expander.OnIsExpandedChanged);
    }

    [Fact]
    public void Set_AppendsSettersInOrder()
    {
        var card = SettingsCard("A").Set(_ => { }).Set(_ => { });
        Assert.Equal(2, card.Setters.Length);
        Assert.Empty(SettingsCard("A").Setters);

        var expander = SettingsExpander("A").Set(_ => { });
        Assert.Single(expander.Setters);
    }
}
