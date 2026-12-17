using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Localization;
using Xunit;

namespace Microsoft.UI.Reactor.Tests.Localization;

public class RichMessageTests
{
    private static IntlAccessor CreateAccessor(string locale, InMemoryResourceProvider provider)
    {
        return new IntlAccessor(locale, provider, new MessageCache(), "en-US");
    }

    // ── Simple tag mapping ─────────────────────────────────────────

    [Fact]
    public void RichMessage_SimpleTag_MapsToElement()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Help", "ClickHere", "Click <bold>here</bold> to continue.");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Help", "ClickHere"), tags: new()
        {
            ["bold"] = text => new TextBlockElement(text) { FontSize = 20 },
        });

        // Should be a GroupElement with 3 children: "Click ", bold element, " to continue."
        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(3, group.Children.Length);
        Assert.Equal("Click ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal("here", Assert.IsType<TextBlockElement>(group.Children[1]).Content);
        Assert.Equal(20.0, Assert.IsType<TextBlockElement>(group.Children[1]).FontSize);
        Assert.Equal(" to continue.", Assert.IsType<TextBlockElement>(group.Children[2]).Content);
    }

    // ── Multiple tags ──────────────────────────────────────────────

    [Fact]
    public void RichMessage_MultipleTags_CorrectOrdering()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Help", "Instructions", "Press <key>Enter</key> or click <btn>Submit</btn>.");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Help", "Instructions"), tags: new()
        {
            ["key"] = text => new TextBlockElement($"[{text}]"),
            ["btn"] = text => new TextBlockElement(text) { FontSize = 14 },
        });

        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(5, group.Children.Length);
        Assert.Equal("Press ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal("[Enter]", Assert.IsType<TextBlockElement>(group.Children[1]).Content);
        Assert.Equal(" or click ", Assert.IsType<TextBlockElement>(group.Children[2]).Content);
        Assert.Equal("Submit", Assert.IsType<TextBlockElement>(group.Children[3]).Content);
        Assert.Equal(".", Assert.IsType<TextBlockElement>(group.Children[4]).Content);
    }

    // ── Tags with ICU arguments ────────────────────────────────────

    [Fact]
    public void RichMessage_TagsWithIcuArgs_ResolvedAndMapped()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Profile", "Welcome", "Hello <bold>{name}</bold>, welcome!");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Profile", "Welcome"),
            args: new Dictionary<string, object> { ["name"] = "Alice" },
            tags: new()
            {
                ["bold"] = text => new TextBlockElement(text) { FontSize = 20 },
            });

        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(3, group.Children.Length);
        Assert.Equal("Hello ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal("Alice", Assert.IsType<TextBlockElement>(group.Children[1]).Content);
        Assert.Equal(", welcome!", Assert.IsType<TextBlockElement>(group.Children[2]).Content);
    }

    // ── No tags -> plain text element ──────────────────────────────

    [Fact]
    public void RichMessage_NoTags_FallsToPlainTextBlockElement()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Greeting", "Hello, world!");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "Greeting"));

        var text = Assert.IsType<TextBlockElement>(result);
        Assert.Equal("Hello, world!", text.Content);
    }

    [Fact]
    public void RichMessage_EmptyTagsDictionary_FallsToPlainTextBlockElement()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Greeting", "Hello, world!");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "Greeting"), tags: new());

        var text = Assert.IsType<TextBlockElement>(result);
        Assert.Equal("Hello, world!", text.Content);
    }

    // ── Missing key ────────────────────────────────────────────────

    [Fact]
    public void RichMessage_MissingKey_ReturnsMissingMarkerText()
    {
        var provider = new InMemoryResourceProvider();
        var t = CreateAccessor("en-US", provider);

        var result = t.RichMessage(new MessageKey("Common", "Missing"), tags: new()
        {
            ["bold"] = text => new TextBlockElement(text),
        });

        var text = Assert.IsType<TextBlockElement>(result);
        Assert.Equal("[?? Common.Missing ??]", text.Content);
    }

    // ── Unknown tag stripped to plain text ──────────────────────────

    [Fact]
    public void RichMessage_UnknownTag_RendersContentAsPlainText()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Help", "Info", "See <unknown>this</unknown> for details.");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Help", "Info"), tags: new()
        {
            ["bold"] = text => new TextBlockElement(text),
        });

        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(3, group.Children.Length);
        Assert.Equal("See ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal("this", Assert.IsType<TextBlockElement>(group.Children[1]).Content);
        Assert.Equal(" for details.", Assert.IsType<TextBlockElement>(group.Children[2]).Content);
    }

    // ── Argument values can't create tags, and show as typed ───────

    [Fact]
    public void RichMessage_ArgWithTagMarkup_IsTextNotATag()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Profile", "From", "From {name}: <bold>{note}</bold>");

        var boldCalls = new List<string>();
        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Profile", "From"),
            args: new Dictionary<string, object> { ["name"] = "<bold>evil</bold>", ["note"] = "A & <B>" },
            tags: new()
            {
                ["bold"] = text => { boldCalls.Add(text); return new TextBlockElement(text) { FontSize = 20 }; },
            });

        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(2, group.Children.Length);
        Assert.Equal("From <bold>evil</bold>: ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal(["A & <B>"], boldCalls);
    }

    [Fact]
    public void RichMessage_NoTags_ArgWithEntityCharacters_ShowsAsTyped()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Company", "Made by {name}");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "Company"),
            args: new Dictionary<string, object> { ["name"] = "A & B <x> &amp;" });

        Assert.Equal("Made by A & B <x> &amp;", Assert.IsType<TextBlockElement>(result).Content);
    }

    [Fact]
    public void RichMessage_PatternEntityText_IsNotDecoded()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Literal", "Type &lt;b&gt; for {what}");

        var t = CreateAccessor("en-US", provider);
        var key = new MessageKey("Common", "Literal");
        var result = t.RichMessage(key, args: new Dictionary<string, object> { ["what"] = "bold" });

        Assert.Equal("Type &lt;b&gt; for bold", Assert.IsType<TextBlockElement>(result).Content);
    }

    [Fact]
    public void RichMessage_NoArgs_PatternTextIsUnchanged()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Raw", "a\uFDD0b\uFDD1c");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "Raw"));

        Assert.Equal("a\uFDD0b\uFDD1c", Assert.IsType<TextBlockElement>(result).Content);
    }

    [Fact]
    public void RichMessage_PseudoLocalized_ArgMarkupStaysText()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Profile", "From", "From {name}");

        var t = new IntlAccessor("en-US", provider, new MessageCache(), "en-US", pseudoLocalize: true);
        var result = t.RichMessage(new MessageKey("Profile", "From"),
            args: new Dictionary<string, object> { ["name"] = "<bold>x</bold>" },
            tags: new() { ["bold"] = text => new TextBlockElement(text) });

        // Pseudo-localization accents the arg's tag name too ("bold" becomes "ƀöĺð"), so an
        // unmasked arg would split into an unknown-tag group instead of staying one text run.
        var content = Assert.IsType<TextBlockElement>(result).Content;
        Assert.Contains("<\u0180\u00F6\u013A\u00F0>x</\u0180\u00F6\u013A\u00F0>", content);
        Assert.DoesNotContain('\uFDD0', content);
    }

    [Fact]
    public void RichMessage_NoArgs_WithTags_PatternTextIsUnchanged()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Raw", "a\uFDD0b <bold>c\uFDD1</bold>");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "Raw"),
            tags: new() { ["bold"] = text => new TextBlockElement(text) { FontSize = 20 } });

        var group = Assert.IsType<GroupElement>(result);
        Assert.Equal(2, group.Children.Length);
        Assert.Equal("a\uFDD0b ", Assert.IsType<TextBlockElement>(group.Children[0]).Content);
        Assert.Equal("c\uFDD1", Assert.IsType<TextBlockElement>(group.Children[1]).Content);
    }

    [Fact]
    public void Message_And_RichMessage_StripBidiControlCharacters()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "Name", "\u202Aname: {name}\u202C");

        var t = CreateAccessor("en-US", provider);
        var key = new MessageKey("Common", "Name");
        var args = new Dictionary<string, object> { ["name"] = "\u202Eabc\u2066d\u2069" };

        Assert.Equal("name: abcd", t.Message(key, args));
        Assert.Equal("name: abcd", Assert.IsType<TextBlockElement>(t.RichMessage(key, args)).Content);
    }

    // ── Single tag wrapping entire string -> single element, not group ──

    [Fact]
    public void RichMessage_SingleTagWrappingAll_ReturnsSingleElement()
    {
        var provider = new InMemoryResourceProvider()
            .Add("en-US", "Common", "All", "<bold>Everything is bold</bold>");

        var t = CreateAccessor("en-US", provider);
        var result = t.RichMessage(new MessageKey("Common", "All"), tags: new()
        {
            ["bold"] = text => new TextBlockElement(text) { FontSize = 20 },
        });

        // Single element, not wrapped in GroupElement
        var text = Assert.IsType<TextBlockElement>(result);
        Assert.Equal("Everything is bold", text.Content);
        Assert.Equal(20.0, text.FontSize);
    }
}
