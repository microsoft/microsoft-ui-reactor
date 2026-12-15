using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Markdown;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Xunit;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Tests;

/// <summary>
/// Unit tests for MarkdownBuilder.Build() — verifying that markdown strings
/// are converted to the correct Reactor Element tree structure.
/// Tests the public API via Microsoft.UI.Reactor.Advanced.Factories.Markdown(...) which delegates to MarkdownBuilder.Build().
///
/// Note on WinUI dependencies:
/// The MarkdownBuilder's default rendering for certain block types (blockquote, code block,
/// thematic break, table header cells, HTML blocks) calls WinUI extension methods that create
/// SolidColorBrush COM objects (.Background(), .Foreground(), .WithBorder()). These require a
/// XAML Application context unavailable in unit tests.
///
/// For code blocks, thematic breaks, and HTML blocks, the MarkdownOptions callback is checked
/// BEFORE the default rendering, so providing a callback bypasses the WinUI dependency.
/// For blockquotes and table header cells, the WinUI calls happen unconditionally before any
/// callback, so these block types cannot be tested in pure unit tests.
///
/// Strategy:
/// - Inline formatting, paragraphs, headings, links, lists: tested directly (no WinUI deps).
/// - Code blocks, thematic breaks, HTML blocks: tested via MarkdownOptions callbacks.
/// - Blockquotes, tables: not testable without XAML context (callbacks run after WinUI calls).
/// - Images: callback invocation is tested; element placement depends on parent block type.
/// </summary>
public class MarkdownBuilderTests
{
    // ════════════════════════════════════════════════════════════════════
    //  Helpers
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Build markdown to Element tree (avoids namespace/method name clash with Microsoft.UI.Reactor.Markdown).</summary>
    private static Element Md(string markdown) => Microsoft.UI.Reactor.Advanced.Factories.Markdown(markdown);

    /// <summary>Build markdown to Element tree with custom options.</summary>
    private static Element Md(string markdown, MarkdownOptions options) => Microsoft.UI.Reactor.Advanced.Factories.Markdown(markdown, options);

    /// <summary>Cast the top-level result to a VStack (StackElement with Vertical orientation).</summary>
    private static StackElement AsVStack(Element el)
    {
        var stack = Assert.IsType<StackElement>(el);
        Assert.Equal(Orientation.Vertical, stack.Orientation);
        return stack;
    }

    /// <summary>Get a specific child from a StackElement.</summary>
    private static T Child<T>(StackElement stack, int index) where T : Element
        => Assert.IsType<T>(stack.Children[index]);

    /// <summary>Get the first RichTextParagraph from a RichTextBlockElement.</summary>
    private static RichTextParagraph FirstParagraph(RichTextBlockElement rtb)
    {
        Assert.NotNull(rtb.Paragraphs);
        Assert.NotEmpty(rtb.Paragraphs);
        return rtb.Paragraphs![0];
    }

    /// <summary>Get a specific inline from the first paragraph of a RichTextBlockElement.</summary>
    private static T Inline<T>(RichTextBlockElement rtb, int index) where T : RichTextInline
    {
        var para = FirstParagraph(rtb);
        Assert.True(index < para.Inlines.Length,
            $"Expected inline at index {index}, but only {para.Inlines.Length} inlines");
        return Assert.IsType<T>(para.Inlines[index]);
    }

    /// <summary>Recursively flatten an element tree into a sequence.</summary>
    private static IEnumerable<Element> FlattenElements(Element el)
    {
        yield return el;
        if (el is StackElement stack)
            foreach (var child in stack.Children)
                foreach (var d in FlattenElements(child))
                    yield return d;
        else if (el is BorderElement border && border.Child is { } borderChild)
            foreach (var d in FlattenElements(borderChild))
                yield return d;
        else if (el is GridElement grid)
            foreach (var child in grid.Children)
                foreach (var d in FlattenElements(child))
                    yield return d;
    }

    // ════════════════════════════════════════════════════════════════════
    //  1. Basic structure
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void EmptyInput_ReturnsEmptyVStack()
    {
        var result = Md("");
        var stack = AsVStack(result);
        Assert.Empty(stack.Children);
    }

    [Fact]
    public void WhitespaceOnly_ReturnsEmptyVStack()
    {
        var result = Md("   \n\n   ");
        var stack = AsVStack(result);
        Assert.Empty(stack.Children);
    }

    [Fact]
    public void SingleParagraph_ReturnsVStackWithOneRichTextBlock()
    {
        var result = Md("Hello world");
        var stack = AsVStack(result);
        Assert.Single(stack.Children);

        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("Hello world", run.Text);
    }

    [Fact]
    public void MultipleParagraphs_ReturnsVStackWithMultipleChildren()
    {
        var result = Md("First\n\nSecond\n\nThird");
        var stack = AsVStack(result);
        Assert.Equal(3, stack.Children.Length);

        Assert.Equal("First", Inline<RichTextRun>(Child<RichTextBlockElement>(stack, 0), 0).Text);
        Assert.Equal("Second", Inline<RichTextRun>(Child<RichTextBlockElement>(stack, 1), 0).Text);
        Assert.Equal("Third", Inline<RichTextRun>(Child<RichTextBlockElement>(stack, 2), 0).Text);
    }

    [Fact]
    public void DocumentVStack_HasSpacing8()
    {
        var result = Md("Hello");
        var stack = AsVStack(result);
        Assert.Equal(8, stack.Spacing);
    }

    [Fact]
    public void Paragraph_IsTextSelectionEnabled()
    {
        var result = Md("Hello");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        Assert.True(rtb.IsTextSelectionEnabled);
    }

    // ════════════════════════════════════════════════════════════════════
    //  2. Headings
    // ════════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData("# H1", 28)]
    [InlineData("## H2", 24)]
    [InlineData("### H3", 20)]
    [InlineData("#### H4", 18)]
    [InlineData("##### H5", 16)]
    [InlineData("###### H6", 14)]
    public void Heading_FontSizeByLevel(string markdown, double expectedFontSize)
    {
        var result = Md(markdown);
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        Assert.Equal(expectedFontSize, rtb.FontSize);
    }

    [Fact]
    public void Heading_InlinesAreBold()
    {
        var result = Md("# My Title");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("My Title", run.Text);
        Assert.True(run.IsBold);
    }

    [Fact]
    public void Heading_SetextH1()
    {
        var result = Md("Title\n===");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        Assert.Equal(28.0, rtb.FontSize);
        Assert.True(Inline<RichTextRun>(rtb, 0).IsBold);
    }

    [Fact]
    public void Heading_SetextH2()
    {
        var result = Md("Subtitle\n---");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        Assert.Equal(24.0, rtb.FontSize);
    }

    [Fact]
    public void Heading_WithInlineFormatting_PreservesBoldAndItalic()
    {
        var result = Md("# Hello *world*");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;
        Assert.True(inlines.Length >= 2);

        // All heading runs should be bold
        var runs = inlines.OfType<RichTextRun>().ToArray();
        Assert.All(runs, r => Assert.True(r.IsBold));

        // The italic run should also have IsItalic
        var italicRun = runs.FirstOrDefault(r => r.IsItalic);
        Assert.NotNull(italicRun);
        Assert.Contains("world", italicRun!.Text);
    }

    [Fact]
    public void Heading_IsTextSelectionEnabled()
    {
        var result = Md("# Title");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        Assert.True(rtb.IsTextSelectionEnabled);
    }

    // ════════════════════════════════════════════════════════════════════
    //  3. Inline formatting
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void Bold_SetsBoldFlag()
    {
        var result = Md("**bold**");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("bold", run.Text);
        Assert.True(run.IsBold);
        Assert.False(run.IsItalic);
    }

    [Fact]
    public void Bold_Underscores_SetsBoldFlag()
    {
        var result = Md("__bold__");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("bold", run.Text);
        Assert.True(run.IsBold);
    }

    [Fact]
    public void Italic_SetsItalicFlag()
    {
        var result = Md("*italic*");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("italic", run.Text);
        Assert.True(run.IsItalic);
        Assert.False(run.IsBold);
    }

    [Fact]
    public void Strikethrough_SetsStrikethroughFlag()
    {
        var result = Md("~~deleted~~");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("deleted", run.Text);
        Assert.True(run.IsStrikethrough);
    }

    [Fact]
    public void InlineCode_SetsCodeFontFamily()
    {
        var result = Md("`code`");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("code", run.Text);
        Assert.Equal("Consolas", run.FontFamily);
    }

    [Fact]
    public void BoldItalic_SetsBothFlags()
    {
        var result = Md("***bold italic***");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var boldItalicRun = FirstParagraph(rtb).Inlines
            .OfType<RichTextRun>()
            .FirstOrDefault(r => r.Text.Contains("bold italic"));
        Assert.NotNull(boldItalicRun);
        Assert.True(boldItalicRun!.IsBold);
        Assert.True(boldItalicRun.IsItalic);
    }

    [Fact]
    public void MixedInlineFormatting_ProducesCorrectRuns()
    {
        var result = Md("normal **bold** *italic* `code`");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var runs = FirstParagraph(rtb).Inlines.OfType<RichTextRun>().ToArray();

        Assert.True(runs.Length >= 4);
        Assert.Contains(runs, r => r.Text == "bold" && r.IsBold);
        Assert.Contains(runs, r => r.Text == "italic" && r.IsItalic);
        Assert.Contains(runs, r => r.Text == "code" && r.FontFamily == "Consolas");
    }

    [Fact]
    public void PlainText_HasNoFormatting()
    {
        var result = Md("plain text");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.False(run.IsBold);
        Assert.False(run.IsItalic);
        Assert.False(run.IsStrikethrough);
        Assert.Null(run.FontFamily);
    }

    [Fact]
    public void InlineCode_CustomFontFamily()
    {
        var options = new MarkdownOptions { CodeFontFamily = "Cascadia Code" };
        var result = Md("`inline`", options);
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("Cascadia Code", run.FontFamily);
    }

    // ════════════════════════════════════════════════════════════════════
    //  4. Links
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void Link_Https_CreatesHyperlink()
    {
        var result = Md("[click here](https://example.com)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var link = Inline<RichTextHyperlink>(rtb, 0);
        Assert.Equal("click here", link.Text);
        Assert.Equal(new Uri("https://example.com"), link.NavigateUri);
    }

    [Fact]
    public void Link_Http_IsSafe()
    {
        var result = Md("[link](http://example.com)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var link = Inline<RichTextHyperlink>(rtb, 0);
        Assert.StartsWith("http://example.com", link.NavigateUri.ToString());
    }

    [Fact]
    public void Link_Mailto_IsSafe()
    {
        var result = Md("[email](mailto:test@example.com)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var link = Inline<RichTextHyperlink>(rtb, 0);
        Assert.Contains("mailto:", link.NavigateUri.ToString());
    }

    [Fact]
    public void Link_Relative_IsBlocked()
    {
        // TASK-047: relative URIs no longer auto-pass IsSafeUri. The previous
        // "all relative URIs are safe" branch let `slack:`, `vscode:`, etc.
        // (parsed as relative by .NET Uri) bypass the allowlist. Apps that
        // want to allow site-relative links should resolve to an absolute
        // URI before handing the markdown to the builder.
        var result = Md("[page](./other-page)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;
        Assert.DoesNotContain(inlines, i => i is RichTextHyperlink);
    }

    [Fact]
    public void Link_JavascriptScheme_Blocked()
    {
        var result = Md("[xss](javascript:alert(1))");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;
        Assert.DoesNotContain(inlines, i => i is RichTextHyperlink);
    }

    [Fact]
    public void Link_CustomScheme_Blocked()
    {
        // TASK-047: regression — schemes that .NET Uri parses as relative
        // (slack:, vscode:, intent:) used to slip past the allowlist.
        foreach (var url in new[] { "slack://team", "vscode://file/", "intent://example#" })
        {
            var result = Md($"[link]({url})");
            var stack = AsVStack(result);
            var rtb = Child<RichTextBlockElement>(stack, 0);
            var inlines = FirstParagraph(rtb).Inlines;
            Assert.DoesNotContain(inlines, i => i is RichTextHyperlink);
        }
    }

    [Fact]
    public void HugeInput_RejectedByMaxInputBytes()
    {
        // TASK-049: a 100MB blob should fail fast instead of allocating
        // tens of millions of mark structs.
        var huge = new string('*', 5 * 1024 * 1024); // 5 MiB > default 4 MiB cap
        Assert.Throws<ArgumentException>(() => Md(huge));
    }

    [Fact]
    public void Link_DataScheme_Blocked()
    {
        var result = Md("[data](data:text/html,<script>alert(1)</script>)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;
        Assert.DoesNotContain(inlines, i => i is RichTextHyperlink);
    }

    [Fact]
    public void Link_FlattensInlineTextToPlainString()
    {
        var result = Md("[**bold link**](https://example.com)");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var link = Inline<RichTextHyperlink>(rtb, 0);
        Assert.Equal("bold link", link.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_CustomElement_ReplacesOnlyLinkInBothDocumentModes(bool unified)
    {
        var replacement = TextBlock("approved link");
        var calls = 0;
        Uri? capturedUri = null;
        var result = Md("Before [link](https://example.com/path) after.", new MarkdownOptions
        {
            UnifiedRichText = unified,
            LinkBuilder = link =>
            {
                calls++;
                capturedUri = link.Uri;
                var labelBlock = Assert.IsType<RichTextBlockElement>(link.Label);
                Assert.Equal("link", Inline<RichTextRun>(labelBlock, 0).Text);
                return replacement;
            },
        });

        Assert.Equal(1, calls);
        Assert.Equal(new Uri("https://example.com/path"), capturedUri);
        var block = unified
            ? Assert.IsType<RichTextBlockElement>(result)
            : Child<RichTextBlockElement>(AsVStack(result), 0);
        var inlines = FirstParagraph(block).Inlines;
        Assert.Equal(3, inlines.Length);
        Assert.Equal("Before ", Assert.IsType<RichTextRun>(inlines[0]).Text);
        Assert.Same(replacement, Assert.IsType<RichTextInlineUIContainer>(inlines[1]).Child);
        Assert.Equal(" after.", Assert.IsType<RichTextRun>(inlines[2]).Text);
        Assert.DoesNotContain(inlines, inline => inline is RichTextHyperlink);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_Unset_PreservesNativeInlineLinks(bool unified)
    {
        var result = Md("Before [**link**](https://example.com/path) after.", new MarkdownOptions
        {
            UnifiedRichText = unified,
        });

        var block = unified
            ? Assert.IsType<RichTextBlockElement>(result)
            : Child<RichTextBlockElement>(AsVStack(result), 0);
        var inlines = FirstParagraph(block).Inlines;
        Assert.Equal(3, inlines.Length);
        Assert.Equal("Before ", Assert.IsType<RichTextRun>(inlines[0]).Text);
        var link = Assert.IsType<RichTextHyperlink>(inlines[1]);
        Assert.Equal("link", link.Text);
        Assert.Equal(new Uri("https://example.com/path"), link.NavigateUri);
        Assert.Equal(" after.", Assert.IsType<RichTextRun>(inlines[2]).Text);
    }

    [Fact]
    public void LinkBuilder_Label_PreservesNestedFormattingAndEntities()
    {
        RichTextBlockElement? labelBlock = null;
        Md("[**bold and *italic*** `code` &amp;](https://example.com)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                labelBlock = Assert.IsType<RichTextBlockElement>(link.Label);
                return labelBlock;
            },
        });

        Assert.NotNull(labelBlock);
        Assert.True(labelBlock.IsTextSelectionEnabled);
        var runs = FirstParagraph(labelBlock).Inlines.OfType<RichTextRun>().ToArray();
        Assert.Equal("bold and italic code &", string.Concat(runs.Select(run => run.Text)));
        Assert.Contains(runs, run => run.IsBold && run.Text == "bold and ");
        Assert.Contains(runs, run => run.IsBold && run.IsItalic && run.Text == "italic");
        Assert.Contains(runs, run => run.FontFamily == "Consolas" && run.Text == "code");
    }

    [Fact]
    public void LinkBuilder_EmptyLabel_IsPassedWithoutInventedContent()
    {
        var calls = 0;
        var replacement = TextBlock("empty link");
        var result = Md("[](https://example.com)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                calls++;
                Assert.Null(link.Label);
                return replacement;
            },
        });

        Assert.Equal(1, calls);
        var block = Child<RichTextBlockElement>(AsVStack(result), 0);
        Assert.Same(replacement, Inline<RichTextInlineUIContainer>(block, 0).Child);
    }

    [Fact]
    public void LinkBuilder_ImageLabel_IsPassedInsideLink()
    {
        var image = TextBlock("image alternative");
        RichTextBlockElement? labelBlock = null;
        var replacement = TextBlock("image link");
        var result = Md("[![alternative](https://example.com/image.png)](https://example.com)", new MarkdownOptions
        {
            Image = (alt, uri) =>
            {
                Assert.Equal("alternative", alt);
                Assert.Equal(new Uri("https://example.com/image.png"), uri);
                return image;
            },
            LinkBuilder = link =>
            {
                labelBlock = Assert.IsType<RichTextBlockElement>(link.Label);
                return replacement;
            },
        });

        Assert.NotNull(labelBlock);
        Assert.Same(image, Inline<RichTextInlineUIContainer>(labelBlock, 0).Child);
        var block = Child<RichTextBlockElement>(AsVStack(result), 0);
        Assert.Same(replacement, Inline<RichTextInlineUIContainer>(block, 0).Child);
        Assert.Single(AsVStack(result).Children);
    }

    [Theory]
    [InlineData("![see [docs](https://a.example)](https://img.example/i.png)", "see docs")]
    [InlineData("![see https://a.example now](https://img.example/i.png)", "see https://a.example now")]
    public void LinkBuilder_LinkInImageAlt_DoesNotCreateAnInteractiveLink(string markdown, string expectedAlt)
    {
        var calls = 0;
        string? capturedAlt = null;
        Md(markdown, new MarkdownOptions
        {
            Image = (alt, _) =>
            {
                capturedAlt = alt;
                return TextBlock(alt);
            },
            LinkBuilder = _ =>
            {
                calls++;
                return TextBlock("unexpected link");
            },
        });

        Assert.Equal(expectedAlt, capturedAlt);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(MarkdownParserFlags.DialectGitHub, 1)]
    [InlineData(MarkdownParserFlags.Tables | MarkdownParserFlags.NoHtml, 0)]
    public void LinkBuilder_ImageAltLink_DoesNotLeakIntoAdjacentAutolink(MarkdownParserFlags flags, int expectedLinks)
    {
        var image = TextBlock("a b");
        var links = new List<MarkdownLink>();
        Md("[![a [b](https://b.example)](https://img.example/i.png)](https://outer.example)", new MarkdownOptions
        {
            ParserFlags = flags,
            Image = (alt, _) =>
            {
                Assert.Equal("a b", alt);
                return image;
            },
            LinkBuilder = link =>
            {
                links.Add(link);
                return TextBlock("custom link");
            },
        });

        Assert.Equal(expectedLinks, links.Count);
        Assert.All(links, link =>
        {
            Assert.Equal(new Uri("https://outer.example"), link.Uri);
            var block = Assert.IsType<RichTextBlockElement>(link.Label);
            Assert.Equal("https://outer.example",
                string.Concat(FirstParagraph(block).Inlines.OfType<RichTextRun>().Select(run => run.Text)));
        });
    }

    [Fact]
    public void LinkBuilder_NestedImageAlt_DoesNotCorruptSubsequentLinkDepth()
    {
        var links = new List<MarkdownLink>();
        Md("![[x ![i](https://s.example/i.png)](https://u.example)](https://o.example/o.png) "
            + "[see https://a.example now](https://b.example)", new MarkdownOptions
        {
            Image = (alt, _) => TextBlock(alt),
            LinkBuilder = link =>
            {
                links.Add(link);
                return TextBlock("custom link");
            },
        });

        var link = Assert.Single(links);
        Assert.Equal(new Uri("https://b.example"), link.Uri);
        var block = Assert.IsType<RichTextBlockElement>(link.Label);
        Assert.Equal("see https://a.example now",
            string.Concat(FirstParagraph(block).Inlines.OfType<RichTextRun>().Select(run => run.Text)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_NestedImageLabel_RetainsOuterImageAndCompleteAltText(bool unified)
    {
        var image = TextBlock("outer image");
        var images = new List<(string Alt, Uri Source)>();
        var links = new List<MarkdownLink>();
        Md("[![outer ![inner](https://img.example/inner.png) tail](https://img.example/outer.png)](https://target.example)"
            + " and [next](https://next.example)", new MarkdownOptions
        {
            UnifiedRichText = unified,
            Image = (alt, source) =>
            {
                images.Add((alt, source));
                return image;
            },
            LinkBuilder = link =>
            {
                links.Add(link);
                return TextBlock("custom link");
            },
        });

        var renderedImage = Assert.Single(images);
        Assert.Equal("outer inner tail", renderedImage.Alt);
        Assert.Equal(new Uri("https://img.example/outer.png"), renderedImage.Source);
        Assert.Equal(2, links.Count);
        Assert.Equal(new Uri("https://target.example"), links[0].Uri);
        var labelBlock = Assert.IsType<RichTextBlockElement>(links[0].Label);
        var labelInline = Assert.IsType<RichTextInlineUIContainer>(Assert.Single(FirstParagraph(labelBlock).Inlines));
        Assert.Same(image, labelInline.Child);
        Assert.Equal(new Uri("https://next.example"), links[1].Uri);
        var nextLabel = Assert.IsType<RichTextBlockElement>(links[1].Label);
        Assert.Equal("next", Inline<RichTextRun>(nextLabel, 0).Text);
    }

    [Theory]
    [InlineData("./page")]
    [InlineData("javascript:alert(1)")]
    public void LinkBuilder_RejectedOuterTarget_DoesNotPromoteNestedAutolink(string target)
    {
        var calls = 0;
        var result = Md($"[see https://a.example now]({target})", new MarkdownOptions
        {
            LinkBuilder = _ =>
            {
                calls++;
                return TextBlock("unexpected link");
            },
        });

        Assert.Equal(0, calls);
        var block = Child<RichTextBlockElement>(AsVStack(result), 0);
        var inlines = FirstParagraph(block).Inlines;
        Assert.All(inlines, inline => Assert.IsType<RichTextRun>(inline));
        Assert.Equal("see https://a.example now", string.Concat(inlines.OfType<RichTextRun>().Select(run => run.Text)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_StandaloneImageAfterLink_IsNotPromotedToInline(bool custom)
    {
        var image = TextBlock("standalone image");
        var calls = 0;
        var images = 0;
        var result = Md("[a](https://x.example) ![i](https://img.example/i.png)", new MarkdownOptions
        {
            Image = (alt, source) =>
            {
                images++;
                Assert.Equal("i", alt);
                Assert.Equal(new Uri("https://img.example/i.png"), source);
                return image;
            },
            LinkBuilder = custom ? _ =>
            {
                calls++;
                return TextBlock("custom link");
            } : null,
        });

        Assert.Equal(1, images);
        Assert.Equal(custom ? 1 : 0, calls);
        var block = Child<RichTextBlockElement>(AsVStack(result), 0);
        var inlines = FirstParagraph(block).Inlines;
        Assert.Equal(2, inlines.Length);
        Assert.Equal(" ", Assert.IsType<RichTextRun>(inlines[1]).Text);
        if (custom)
            Assert.IsType<RichTextInlineUIContainer>(inlines[0]);
        else
            Assert.IsType<RichTextHyperlink>(inlines[0]);
        Assert.DoesNotContain(inlines.OfType<RichTextInlineUIContainer>(), inline => ReferenceEquals(inline.Child, image));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_HeadingLabel_IncludesHeadingSizeAndWeight(bool unified)
    {
        RichTextBlockElement? labelBlock = null;
        Md("# See [**docs** and *examples*](https://example.com)", new MarkdownOptions
        {
            UnifiedRichText = unified,
            LinkBuilder = link =>
            {
                labelBlock = Assert.IsType<RichTextBlockElement>(link.Label);
                return labelBlock;
            },
        });

        Assert.NotNull(labelBlock);
        Assert.Equal(28, labelBlock.FontSize);
        Assert.True(labelBlock.IsTextSelectionEnabled);
        var inlines = FirstParagraph(labelBlock).Inlines;
        Assert.All(inlines, inline => Assert.True(Assert.IsType<RichTextRun>(inline).IsBold));
        Assert.Contains(inlines, inline => inline is RichTextRun { Text: "examples", IsItalic: true });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_TableHeaderLabel_IsBoldAndBodyLabelIsNot(bool unified)
    {
        var labels = new List<RichTextBlockElement>();
        Md("| [head](https://head.example) |\n| --- |\n| [body](https://body.example) |", new MarkdownOptions
        {
            UnifiedRichText = unified,
            TableHeaderBackground = null,
            LinkBuilder = link =>
            {
                var block = Assert.IsType<RichTextBlockElement>(link.Label);
                labels.Add(block);
                return block;
            },
        });

        Assert.Equal(2, labels.Count);
        Assert.True(Inline<RichTextRun>(labels[0], 0).IsBold);
        Assert.False(Inline<RichTextRun>(labels[1], 0).IsBold);
        Assert.Null(labels[0].FontSize);
        Assert.Null(labels[1].FontSize);
    }

    [Fact]
    public void LinkBuilder_TightListLabel_RetainsInlineFormatting()
    {
        RichTextBlockElement? labelBlock = null;
        var result = Md("- before [*docs*](https://example.com) after", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                labelBlock = Assert.IsType<RichTextBlockElement>(link.Label);
                return labelBlock;
            },
        });

        Assert.NotNull(labelBlock);
        Assert.True(Inline<RichTextRun>(labelBlock, 0).IsItalic);
        Assert.False(Inline<RichTextRun>(labelBlock, 0).IsBold);
        Assert.Null(labelBlock.FontSize);
        var list = Child<StackElement>(AsVStack(result), 0);
        var row = Child<GridElement>(list, 0);
        var content = Assert.IsType<RichTextBlockElement>(row.Children[1]);
        var link = Assert.Single(FirstParagraph(content).Inlines.OfType<RichTextInlineUIContainer>());
        Assert.Same(labelBlock, link.Child);
    }

    [Fact]
    public void LinkBuilder_PermissiveAutolinkInsideExplicitLink_KeepsOuterTargetAndLabel()
    {
        var links = new List<MarkdownLink>();
        Md("[see https://a.example now](https://b.example) and [next](https://c.example)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                links.Add(link);
                return TextBlock("custom link");
            },
        });

        Assert.Equal(2, links.Count);
        var link = links[0];
        Assert.Equal(new Uri("https://b.example"), link.Uri);
        var block = Assert.IsType<RichTextBlockElement>(link.Label);
        Assert.Equal("see https://a.example now",
            string.Concat(FirstParagraph(block).Inlines.OfType<RichTextRun>().Select(run => run.Text)));
        Assert.Equal(new Uri("https://c.example"), links[1].Uri);
        var nextBlock = Assert.IsType<RichTextBlockElement>(links[1].Label);
        Assert.Equal("next", Inline<RichTextRun>(nextBlock, 0).Text);
    }

    [Theory]
    [InlineData("<https://example.com>", 1)]
    [InlineData("see https://example.com", 0)]
    [InlineData("<mailto:test@example.com>", 1)]
    [InlineData("[unsafe](javascript:alert(1))", 0)]
    [InlineData("[relative](./page)", 0)]
    public void LinkBuilder_ProductionParserFlags_RespectAutolinksAndUriPolicy(string markdown, int expectedCalls)
    {
        var calls = 0;
        var result = Md(markdown, new MarkdownOptions
        {
            ParserFlags = MarkdownParserFlags.Tables | MarkdownParserFlags.NoHtml,
            LinkBuilder = _ =>
            {
                calls++;
                return TextBlock("custom link");
            },
        });

        Assert.Equal(expectedCalls, calls);
        var block = Child<RichTextBlockElement>(AsVStack(result), 0);
        Assert.DoesNotContain(FirstParagraph(block).Inlines, inline => inline is RichTextHyperlink);
        if (expectedCalls == 0)
            Assert.NotEmpty(FirstParagraph(block).Inlines.OfType<RichTextRun>());
    }

    [Fact]
    public void LinkBuilder_MultipleLinks_KeepTheirLabelsAndTargetsSeparate()
    {
        var labels = new List<string>();
        var targets = new List<Uri>();
        Md("[one](https://one.example) and [two](https://two.example)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                var block = Assert.IsType<RichTextBlockElement>(link.Label);
                labels.Add(Inline<RichTextRun>(block, 0).Text);
                targets.Add(link.Uri);
                return TextBlock(labels[^1]);
            },
        });

        Assert.Equal(["one", "two"], labels);
        Assert.Equal([new Uri("https://one.example"), new Uri("https://two.example")], targets);
    }

    [Fact]
    public void LinkBuilder_NullResult_ThrowsAnActionableError()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            Md("[link](https://example.com)", new MarkdownOptions { LinkBuilder = _ => null! }));
        Assert.Contains(nameof(MarkdownOptions.LinkBuilder), exception.Message);
    }

    [Fact]
    public void LinkBuilder_CallbackException_IsNotSwallowed()
    {
        var failure = new InvalidOperationException("link policy failed");
        var exception = Assert.Throws<InvalidOperationException>(() =>
            Md("[link](https://example.com)", new MarkdownOptions { LinkBuilder = _ => throw failure }));
        Assert.Same(failure, exception);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_ReceivesPlainTextFormattedLabelAndTarget(bool unified)
    {
        var replacement = TextBlock("approved link");
        var links = new List<MarkdownLink>();
        var result = Md("Before [**bold** *and* `code` &amp;](https://example.com/path) after.", new MarkdownOptions
        {
            UnifiedRichText = unified,
            LinkBuilder = link =>
            {
                links.Add(link);
                return replacement;
            },
        });

        var link = Assert.Single(links);
        Assert.Equal("bold and code &", link.Text);
        Assert.Equal(new Uri("https://example.com/path"), link.Uri);
        Assert.NotNull(link.Label);
        Assert.True(link.Label.IsTextSelectionEnabled);
        var runs = FirstParagraph(link.Label).Inlines.OfType<RichTextRun>().ToArray();
        Assert.Equal(link.Text, string.Concat(runs.Select(run => run.Text)));
        Assert.Contains(runs, run => run.IsBold && run.Text == "bold");
        Assert.Contains(runs, run => run.FontFamily == "Consolas" && run.Text == "code");
        var block = unified
            ? Assert.IsType<RichTextBlockElement>(result)
            : Child<RichTextBlockElement>(AsVStack(result), 0);
        var inlines = FirstParagraph(block).Inlines;
        Assert.Equal(3, inlines.Length);
        Assert.Same(replacement, Assert.IsType<RichTextInlineUIContainer>(inlines[1]).Child);
        Assert.DoesNotContain(inlines, inline => inline is RichTextHyperlink);
    }

    [Fact]
    public void LinkBuilder_EmptyLabel_HasNullLabelAndEmptyText()
    {
        MarkdownLink? captured = null;
        Md("[](https://example.com)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                captured = link;
                return TextBlock("empty link");
            },
        });

        Assert.NotNull(captured);
        Assert.Null(captured.Label);
        Assert.Equal("", captured.Text);
        Assert.Equal(new Uri("https://example.com"), captured.Uri);
    }

    [Fact]
    public void LinkBuilder_ImageLabel_TextUsesAltAndLabelKeepsImage()
    {
        var image = TextBlock("image");
        MarkdownLink? captured = null;
        Md("[see ![the logo](https://example.com/logo.png) now](https://example.com)", new MarkdownOptions
        {
            Image = (_, _) => image,
            LinkBuilder = link =>
            {
                captured = link;
                return TextBlock("image link");
            },
        });

        Assert.NotNull(captured);
        Assert.Equal("see the logo now", captured.Text);
        Assert.NotNull(captured.Label);
        Assert.Contains(FirstParagraph(captured.Label).Inlines,
            inline => inline is RichTextInlineUIContainer container && ReferenceEquals(container.Child, image));
    }

    [Fact]
    public void LinkBuilder_ImageAltText_UsesTheImagePositionWhenTheLinkIsNotFirstInline()
    {
        var texts = new List<string>();
        Md("Click [see ![logo](https://example.com/l.png) now](https://one.example) or "
            + "[![second](https://example.com/s.png)](https://two.example)", new MarkdownOptions
        {
            Image = (alt, _) => TextBlock(alt),
            LinkBuilder = link =>
            {
                texts.Add(link.Text);
                return TextBlock(link.Text);
            },
        });

        Assert.Equal(["see logo now", "second"], texts);
    }

    [Theory]
    [InlineData("&#65; &#x42; &#X63;", "A B c")]
    [InlineData("&#128512;", "\U0001F600")]
    [InlineData("&#0; &#xD800; &#1114112;", "\uFFFD \uFFFD \uFFFD")]
    public void NumericCharacterReferences_AreDecodedInRenderedText(string markdown, string expected)
    {
        var block = Child<RichTextBlockElement>(AsVStack(Md(markdown)), 0);
        Assert.Equal(expected, string.Concat(FirstParagraph(block).Inlines.OfType<RichTextRun>().Select(run => run.Text)));
    }

    [Fact]
    public void LinkBuilder_NumericCharacterReferences_AreDecodedInLabelAndImageAltText()
    {
        string? imageAlt = null;
        var texts = new List<string>();
        Md("[&#65; &#x42;](https://one.example) [![&#67; &#x44;](https://example.com/i.png)](https://two.example)",
            new MarkdownOptions
            {
                Image = (alt, _) =>
                {
                    imageAlt = alt;
                    return TextBlock(alt);
                },
                LinkBuilder = link =>
                {
                    texts.Add(link.Text);
                    return TextBlock(link.Text);
                },
            });

        Assert.Equal(["A B", "C D"], texts);
        // The Image callback keeps receiving the unchanged alt text.
        Assert.Equal("&#67; &#x44;", imageAlt);
    }

    [Fact]
    public void LinkBuilder_ImageAltText_DecodesEntitiesAndBreaksLikeRunText()
    {
        string? imageAlt = null;
        MarkdownLink? captured = null;
        Md("[![Tom &amp; Jerry\nshow](https://example.com/i.png)](https://example.com)", new MarkdownOptions
        {
            Image = (alt, _) =>
            {
                imageAlt = alt;
                return TextBlock(alt);
            },
            LinkBuilder = link =>
            {
                captured = link;
                return TextBlock(link.Text);
            },
        });

        Assert.NotNull(captured);
        Assert.Equal("Tom & Jerry show", captured.Text);
        // The Image callback keeps receiving the unchanged alt text.
        Assert.Equal("Tom &amp; Jerry\nshow", imageAlt);
    }

    [Theory]
    [InlineData("[see ![Docs](javascript:alert(1)) now](https://example.com)", "see  now", true)]
    [InlineData("[![Docs](javascript:alert(1))](https://example.com)", "", false)]
    public void LinkBuilder_RejectedImageSource_ContributesNeitherLabelNorText(string markdown, string expectedText, bool hasLabel)
    {
        MarkdownLink? captured = null;
        Md(markdown, new MarkdownOptions
        {
            Image = (alt, _) => TextBlock(alt),
            LinkBuilder = link =>
            {
                captured = link;
                return TextBlock("custom link");
            },
        });

        Assert.NotNull(captured);
        Assert.Equal(expectedText, captured.Text);
        Assert.Equal(hasLabel, captured.Label is not null);
        if (captured.Label is { } label)
            Assert.DoesNotContain(FirstParagraph(label).Inlines, inline => inline is RichTextInlineUIContainer);
    }

    [Fact]
    public void LinkBuilder_HardLineBreak_BecomesSpaceInText()
    {
        MarkdownLink? captured = null;
        Md("[first  \nsecond](https://example.com)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                captured = link;
                return TextBlock(link.Text);
            },
        });

        Assert.NotNull(captured);
        Assert.Equal("first second", captured.Text);
        Assert.NotNull(captured.Label);
        Assert.Contains(FirstParagraph(captured.Label).Inlines, inline => inline is RichTextLineBreak);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LinkBuilder_HeadingAndTableHeaderLabels_GetDefaultStyling(bool unified)
    {
        var labels = new List<RichTextBlockElement>();
        Md("# [Heading](https://h.example)\n\n| [head](https://th.example) |\n| --- |\n| [body](https://td.example) |",
            new MarkdownOptions
            {
                UnifiedRichText = unified,
                TableHeaderBackground = null,
                LinkBuilder = link =>
                {
                    Assert.NotNull(link.Label);
                    labels.Add(link.Label);
                    return link.Label;
                },
            });

        Assert.Equal(3, labels.Count);
        Assert.Equal(28, labels[0].FontSize);
        Assert.True(Inline<RichTextRun>(labels[0], 0).IsBold);
        Assert.True(Inline<RichTextRun>(labels[1], 0).IsBold);
        Assert.Null(labels[1].FontSize);
        Assert.False(Inline<RichTextRun>(labels[2], 0).IsBold);
    }

    [Theory]
    [InlineData("<https://example.com>", 1)]
    [InlineData("<mailto:test@example.com>", 1)]
    [InlineData("[unsafe](javascript:alert(1))", 0)]
    [InlineData("[relative](./page)", 0)]
    [InlineData("![see [docs](https://a.example)](https://img.example/i.png)", 0)]
    public void LinkBuilder_UriPolicyAndImageAltNesting(string markdown, int expectedCalls)
    {
        var calls = 0;
        Md(markdown, new MarkdownOptions
        {
            ParserFlags = MarkdownParserFlags.Tables | MarkdownParserFlags.NoHtml,
            Image = (alt, _) => TextBlock(alt),
            LinkBuilder = _ =>
            {
                calls++;
                return TextBlock("custom link");
            },
        });

        Assert.Equal(expectedCalls, calls);
    }

    [Fact]
    public void LinkBuilder_NestedAutolink_KeepsOuterTargetAndFullText()
    {
        var links = new List<MarkdownLink>();
        Md("[see https://a.example now](https://b.example)", new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                links.Add(link);
                return TextBlock("custom link");
            },
        });

        var link = Assert.Single(links);
        Assert.Equal(new Uri("https://b.example"), link.Uri);
        Assert.Equal("see https://a.example now", link.Text);
    }

    // ════════════════════════════════════════════════════════════════════
    //  5. Images (tested via callbacks — default rendering adds to
    //     parent frame which may be lost depending on block context)
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void Image_CustomCallback_InvokesWithAltAndUri()
    {
        string? capturedAlt = null;
        Uri? capturedUri = null;
        var options = new MarkdownOptions
        {
            Image = (alt, uri) =>
            {
                capturedAlt = alt;
                capturedUri = uri;
                return TextBlock($"IMG:{alt}");
            }
        };

        Md("![my alt](https://example.com/pic.jpg)", options);
        Assert.Equal("my alt", capturedAlt);
        Assert.Equal(new Uri("https://example.com/pic.jpg"), capturedUri);
    }

    [Fact]
    public void Image_InListItem_AppearsInTree()
    {
        // Images in list items appear because LeaveListItem uses frame.Children.
        var options = new MarkdownOptions
        {
            Image = (alt, uri) => TextBlock($"IMG:{alt}")
        };

        var result = Md("- ![photo](https://example.com/pic.jpg)", options);
        var allTexts = FlattenElements(result).OfType<TextBlockElement>().ToList();
        Assert.Contains(allTexts, t => t.Content == "IMG:photo");
    }

    [Fact]
    public void Image_UnsafeUri_JavascriptScheme_NoCallback()
    {
        bool callbackInvoked = false;
        var options = new MarkdownOptions
        {
            Image = (alt, uri) =>
            {
                callbackInvoked = true;
                return TextBlock("should not appear");
            }
        };

        Md("![alt](javascript:alert(1))", options);
        Assert.False(callbackInvoked, "Image callback should not be invoked for javascript: URIs");
    }

    [Fact]
    public void Image_SafeHttps_CallbackInvoked()
    {
        bool callbackInvoked = false;
        var options = new MarkdownOptions
        {
            Image = (alt, uri) =>
            {
                callbackInvoked = true;
                return Image(uri.ToString());
            }
        };

        Md("![alt](https://example.com/img.png)", options);
        Assert.True(callbackInvoked);
    }

    // ════════════════════════════════════════════════════════════════════
    //  6. Code blocks (callback bypasses WinUI brush calls)
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void CodeBlock_Callback_ReceivesCodeAndLanguage()
    {
        string? capturedCode = null;
        string? capturedLang = null;
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) =>
            {
                capturedCode = code;
                capturedLang = lang;
                return TextBlock(code);
            }
        };

        Md("```csharp\nvar x = 1;\n```", options);
        Assert.Equal("var x = 1;", capturedCode);
        Assert.Equal("csharp", capturedLang);
    }

    [Fact]
    public void CodeBlock_NoLanguage_LangIsEmptyOrNull()
    {
        string? capturedLang = "sentinel";
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) =>
            {
                capturedLang = lang;
                return TextBlock(code);
            }
        };

        Md("```\ncode here\n```", options);
        // md4c may report empty string or null for unspecified language
        Assert.True(capturedLang is null or "",
            $"Expected null or empty for no language, got '{capturedLang}'");
    }

    [Fact]
    public void CodeBlock_TrimsTrailingNewline()
    {
        string? capturedCode = null;
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) =>
            {
                capturedCode = code;
                return TextBlock(code);
            }
        };

        Md("```\nline1\nline2\n```", options);
        Assert.NotNull(capturedCode);
        Assert.False(capturedCode!.EndsWith('\n'), "Code should have trailing newline trimmed");
        Assert.Equal("line1\nline2", capturedCode);
    }

    [Fact]
    public void CodeBlock_Callback_ElementAppearsInTree()
    {
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) => TextBlock($"CODE:{code}")
        };

        var result = Md("```\nvar x = 1;\n```", options);
        var stack = AsVStack(result);
        var textEl = Child<TextBlockElement>(stack, 0);
        Assert.Equal("CODE:var x = 1;", textEl.Content);
    }

    [Fact]
    public void CodeBlock_Callback_PreservesMultipleLines()
    {
        string? capturedCode = null;
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) =>
            {
                capturedCode = code;
                return TextBlock(code);
            }
        };

        Md("```\nline1\nline2\nline3\n```", options);
        Assert.NotNull(capturedCode);
        Assert.Contains("line1", capturedCode!);
        Assert.Contains("line2", capturedCode);
        Assert.Contains("line3", capturedCode);
    }

    [Fact]
    public void IndentedCodeBlock_Callback_Works()
    {
        string? capturedCode = null;
        var options = new MarkdownOptions
        {
            CodeBlock = (code, lang) =>
            {
                capturedCode = code;
                return TextBlock(code);
            }
        };

        Md("    indented code", options);
        Assert.NotNull(capturedCode);
        Assert.Equal("indented code", capturedCode);
    }

    // ════════════════════════════════════════════════════════════════════
    //  7. Block quotes (WinUI brush dependency — tested indirectly)
    //     LeaveBlockQuote calls .Background() unconditionally before
    //     the callback, so we cannot test blockquotes in unit tests.
    //     We test that blockquote CONTENT (paragraphs, inline formatting)
    //     is parsed correctly by testing elements that don't require
    //     blockquote wrapping.
    // ════════════════════════════════════════════════════════════════════

    // Blockquote content parsing is verified indirectly through paragraph
    // and inline tests. The blockquote wrapper itself requires WinUI.

    // ════════════════════════════════════════════════════════════════════
    //  8. Lists
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void UnorderedList_CreatesVStackWithSpacing2()
    {
        var result = Md("- A\n- B\n- C");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);
        Assert.Equal(Orientation.Vertical, listStack.Orientation);
        Assert.Equal(2.0, listStack.Spacing);
        Assert.Equal(3, listStack.Children.Length);
    }

    [Fact]
    public void UnorderedList_ItemsUseAutoStarGridWithBulletMarker()
    {
        var result = Md("- Item one");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);
        var item = Assert.IsType<GridElement>(listStack.Children[0]);
        Assert.Equal([GridSize.Auto, GridSize.Star()], item.Definition.Columns);
        Assert.Empty(item.Definition.Rows);
        Assert.Equal(4.0, item.ColumnSpacing);
        Assert.Equal(2, item.Children.Length);

        var marker = Assert.IsType<TextBlockElement>(item.Children[0]);
        Assert.Equal("\u2022 ", marker.Content);
        Assert.Equal(VerticalAlignment.Top, marker.Modifiers!.VerticalAlignment);
        Assert.Equal(1, item.Children[1].GetAttached<GridAttached>()!.Column);
        Assert.Equal("Item one", Inline<RichTextRun>(
            Assert.IsType<RichTextBlockElement>(item.Children[1]), 0).Text);
    }

    [Fact]
    public void OrderedList_ItemsHaveNumberedMarkers()
    {
        var result = Md("1. First\n2. Second\n3. Third");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);
        Assert.Equal(3, listStack.Children.Length);

        var item1 = Assert.IsType<GridElement>(listStack.Children[0]);
        var marker1 = Assert.IsType<TextBlockElement>(item1.Children[0]);
        Assert.Contains("1.", marker1.Content);

        var item3 = Assert.IsType<GridElement>(listStack.Children[2]);
        var marker3 = Assert.IsType<TextBlockElement>(item3.Children[0]);
        Assert.Contains("3.", marker3.Content);
    }

    [Fact]
    public void OrderedList_StartOffset_RespectsStartNumber()
    {
        var result = Md("5. Five\n6. Six");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);

        var item1 = Assert.IsType<GridElement>(listStack.Children[0]);
        var marker1 = Assert.IsType<TextBlockElement>(item1.Children[0]);
        Assert.Contains("5.", marker1.Content);

        var item2 = Assert.IsType<GridElement>(listStack.Children[1]);
        var marker2 = Assert.IsType<TextBlockElement>(item2.Children[0]);
        Assert.Contains("6.", marker2.Content);
    }

    [Fact]
    public void TaskList_CheckedItem_ShowsCheckedBox()
    {
        var result = Md("- [x] Done");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);
        var item = Assert.IsType<GridElement>(listStack.Children[0]);
        var marker = Assert.IsType<TextBlockElement>(item.Children[0]);
        Assert.Contains("\u2611", marker.Content);
    }

    [Fact]
    public void TaskList_UncheckedItem_ShowsUncheckedBox()
    {
        var result = Md("- [ ] Todo");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);
        var item = Assert.IsType<GridElement>(listStack.Children[0]);
        var marker = Assert.IsType<TextBlockElement>(item.Children[0]);
        Assert.Contains("\u2610", marker.Content);
    }

    [Fact]
    public void NestedList_CreatesNestedStructure()
    {
        var result = Md("- A\n  - B\n  - C\n- D");
        var stack = AsVStack(result);
        var outerList = Child<StackElement>(stack, 0);
        Assert.True(outerList.Children.Length >= 2,
            "Outer list should have at least 2 items");
    }

    [Fact]
    public void UnorderedList_CustomCallback_ReceivesItems()
    {
        Element[]? capturedItems = null;
        var options = new MarkdownOptions
        {
            UnorderedList = (items) =>
            {
                capturedItems = items;
                return VStack(items);
            }
        };

        Md("- A\n- B\n- C", options);
        Assert.NotNull(capturedItems);
        Assert.Equal(3, capturedItems!.Length);
    }

    [Fact]
    public void OrderedList_CustomCallback_ReceivesItems()
    {
        Element[]? capturedItems = null;
        var options = new MarkdownOptions
        {
            OrderedList = (start, items) =>
            {
                capturedItems = items;
                return VStack(items);
            }
        };

        Md("1. A\n2. B", options);
        Assert.NotNull(capturedItems);
        Assert.Equal(2, capturedItems!.Length);
    }

    [Fact]
    public void OrderedList_CustomCallback_IsInvoked()
    {
        bool called = false;
        var options = new MarkdownOptions
        {
            OrderedList = (start, items) =>
            {
                called = true;
                return VStack(items);
            }
        };

        Md("1. A\n2. B", options);
        Assert.True(called);
    }

    [Fact]
    public void ListItem_CustomCallback_CalledForEachItem()
    {
        int callCount = 0;
        var options = new MarkdownOptions
        {
            ListItem = (defaultEl) =>
            {
                callCount++;
                return defaultEl;
            }
        };

        Md("- A\n- B\n- C", options);
        Assert.Equal(3, callCount);
    }

    [Fact]
    public void ListItem_CustomCallback_ReceivesDefaultGridAndRetainsReplacement()
    {
        var defaults = new List<GridElement>();
        var result = Md("- A\n- B", new MarkdownOptions
        {
            ListItem = item =>
            {
                defaults.Add(Assert.IsType<GridElement>(item));
                return Border(item).Padding(7);
            },
        });

        var list = Child<StackElement>(AsVStack(result), 0);
        Assert.Equal(2, defaults.Count);
        Assert.Equal(2, list.Children.Length);
        for (int i = 0; i < defaults.Count; i++)
        {
            var wrapper = Assert.IsType<BorderElement>(list.Children[i]);
            Assert.Same(defaults[i], wrapper.Child);
            Assert.Equal(new Thickness(7), wrapper.Modifiers!.Padding);
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  9. Tables (WinUI brush dependency on header cells — tested
    //     indirectly through the Table callback where possible)
    //     NOTE: Table header cells call .Background() unconditionally,
    //     causing COMException before the Table callback runs.
    //     Tables cannot be tested in pure unit tests.
    // ════════════════════════════════════════════════════════════════════

    // Table tests are omitted because header cell rendering in
    // LeaveTableCell calls .Background() before the Table callback
    // is invoked. This requires a WinUI XAML Application context.

    // ════════════════════════════════════════════════════════════════════
    //  10. Thematic breaks (callback bypasses WinUI brush calls)
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void ThematicBreak_CustomCallback_IsInvoked()
    {
        bool called = false;
        var options = new MarkdownOptions
        {
            ThematicBreak = () =>
            {
                called = true;
                return TextBlock("---break---");
            }
        };

        var result = Md("---", options);
        Assert.True(called);
        var stack = AsVStack(result);
        var textEl = Child<TextBlockElement>(stack, 0);
        Assert.Equal("---break---", textEl.Content);
    }

    [Fact]
    public void ThematicBreak_Asterisks_AlsoInvokesCallback()
    {
        bool called = false;
        var options = new MarkdownOptions
        {
            ThematicBreak = () =>
            {
                called = true;
                return TextBlock("hr");
            }
        };

        Md("***", options);
        Assert.True(called);
    }

    [Fact]
    public void ThematicBreak_Underscores_AlsoInvokesCallback()
    {
        bool called = false;
        var options = new MarkdownOptions
        {
            ThematicBreak = () =>
            {
                called = true;
                return TextBlock("hr");
            }
        };

        Md("___", options);
        Assert.True(called);
    }

    // ════════════════════════════════════════════════════════════════════
    //  11. HTML blocks (callback bypasses WinUI brush calls)
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void HtmlBlock_Callback_ReceivesRawHtml()
    {
        string? capturedHtml = null;
        var options = new MarkdownOptions
        {
            HtmlBlock = (html) =>
            {
                capturedHtml = html;
                return TextBlock("html block");
            }
        };

        Md("<div>hello</div>", options);
        Assert.NotNull(capturedHtml);
        Assert.Contains("<div>hello</div>", capturedHtml);
    }

    [Fact]
    public void HtmlBlock_Callback_ElementAppearsInTree()
    {
        var options = new MarkdownOptions
        {
            HtmlBlock = (html) => TextBlock("CUSTOM_HTML")
        };

        var result = Md("<div>content</div>", options);
        var stack = AsVStack(result);
        var textEl = Child<TextBlockElement>(stack, 0);
        Assert.Equal("CUSTOM_HTML", textEl.Content);
    }

    // ════════════════════════════════════════════════════════════════════
    //  12. Text types: soft break, hard break, entity, inline HTML
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void SoftBreak_ProducesSpaceRun()
    {
        var result = Md("line1\nline2");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;

        var spaceRun = inlines.OfType<RichTextRun>().FirstOrDefault(r => r.Text == " ");
        Assert.NotNull(spaceRun);
    }

    [Fact]
    public void HardBreak_ProducesLineBreak()
    {
        var result = Md("line1  \nline2");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var inlines = FirstParagraph(rtb).Inlines;

        Assert.Contains(inlines, i => i is RichTextLineBreak);
    }

    [Fact]
    public void Entity_Named_Amp_ResolvesToAmpersand()
    {
        var result = Md("&amp;");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("&", run.Text);
    }

    [Fact]
    public void Entity_Named_Lt_ResolvesToLessThan()
    {
        var result = Md("&lt;");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("<", run.Text);
    }

    [Fact]
    public void Entity_Named_Gt_ResolvesToGreaterThan()
    {
        var result = Md("&gt;test");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var allText = string.Join("", FirstParagraph(rtb).Inlines
            .OfType<RichTextRun>()
            .Select(r => r.Text));
        Assert.StartsWith(">", allText);
    }

    [Fact]
    public void InlineHtml_PassedThroughAsTextRun()
    {
        var result = Md("text <b>bold</b> text");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var allText = string.Join("", FirstParagraph(rtb).Inlines
            .OfType<RichTextRun>()
            .Select(r => r.Text));
        Assert.Contains("<b>", allText);
        Assert.Contains("</b>", allText);
    }

    // ════════════════════════════════════════════════════════════════════
    //  13. MarkdownOptions callbacks
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void Options_Heading_CallbackOverridesDefault()
    {
        int capturedLevel = 0;
        var options = new MarkdownOptions
        {
            Heading = (level, defaultEl) =>
            {
                capturedLevel = level;
                return TextBlock($"H{level}");
            }
        };

        var result = Md("## Custom Heading", options);
        Assert.Equal(2, capturedLevel);
        var stack = AsVStack(result);
        var textEl = Child<TextBlockElement>(stack, 0);
        Assert.Equal("H2", textEl.Content);
    }

    [Fact]
    public void Options_Heading_ReceivesDefaultRichTextBlockElement()
    {
        Element? capturedDefault = null;
        var options = new MarkdownOptions
        {
            Heading = (level, defaultEl) =>
            {
                capturedDefault = defaultEl;
                return defaultEl;
            }
        };

        Md("### Title", options);
        Assert.NotNull(capturedDefault);
        var rtb = Assert.IsType<RichTextBlockElement>(capturedDefault);
        Assert.Equal(20.0, rtb.FontSize); // H3 = 20
    }

    [Fact]
    public void Options_Paragraph_CallbackOverridesDefault()
    {
        bool called = false;
        var options = new MarkdownOptions
        {
            Paragraph = (defaultEl) =>
            {
                called = true;
                return TextBlock("custom paragraph");
            }
        };

        var result = Md("Some text", options);
        Assert.True(called);
        var stack = AsVStack(result);
        var textEl = Child<TextBlockElement>(stack, 0);
        Assert.Equal("custom paragraph", textEl.Content);
    }

    [Fact]
    public void Options_Paragraph_ReceivesDefaultRichTextBlock()
    {
        Element? capturedDefault = null;
        var options = new MarkdownOptions
        {
            Paragraph = (defaultEl) =>
            {
                capturedDefault = defaultEl;
                return defaultEl;
            }
        };

        Md("Hello world", options);
        Assert.NotNull(capturedDefault);
        var rtb = Assert.IsType<RichTextBlockElement>(capturedDefault);
        var run = Inline<RichTextRun>(rtb, 0);
        Assert.Equal("Hello world", run.Text);
    }

    // ════════════════════════════════════════════════════════════════════
    //  14. Parser flags and defaults
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void ParserFlags_CommonMark_DisablesStrikethrough()
    {
        var options = new MarkdownOptions { ParserFlags = MarkdownParserFlags.None };
        var result = Md("~~text~~", options);
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var runs = FirstParagraph(rtb).Inlines.OfType<RichTextRun>().ToArray();
        Assert.True(runs.All(r => !r.IsStrikethrough),
            "Strikethrough should not be enabled in CommonMark mode");
    }

    [Fact]
    public void ParserFlags_Default_IsGitHub()
    {
        var options = new MarkdownOptions();
        Assert.Equal(MarkdownParserFlags.DialectGitHub, options.ParserFlags);
    }

    // ════════════════════════════════════════════════════════════════════
    //  Admonitions / GitHub alerts (issue #1864)
    // ════════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData("NOTE", "Note")]
    [InlineData("TIP", "Tip")]
    [InlineData("IMPORTANT", "Important")]
    [InlineData("WARNING", "Warning")]
    [InlineData("CAUTION", "Caution")]
    public void Admonition_Default_RendersTitledBorderWithBody(string marker, string title)
    {
        var border = Assert.IsType<BorderElement>(Assert.Single(AsVStack(Md($"> [!{marker}]\n> Body text.")).Children));

        var layout = AsVStack(border.Child!);
        var header = Assert.IsType<StackElement>(layout.Children[0]);
        Assert.Equal(Orientation.Horizontal, header.Orientation);
        Assert.IsType<Microsoft.UI.Reactor.Core.IconElement>(header.Children[0]);
        Assert.Equal(title, Assert.IsType<TextBlockElement>(header.Children[1]).Content);

        var body = AsVStack(layout.Children[1]);
        var paragraph = Assert.IsType<RichTextBlockElement>(Assert.Single(body.Children));
        var run = Assert.IsType<RichTextRun>(Assert.Single(FirstParagraph(paragraph).Inlines));
        Assert.Equal("Body text.", run.Text);
    }

    [Fact]
    public void Admonition_Override_ReceivesTypeTitleContentAndDefault()
    {
        MarkdownAdmonition? captured = null;
        var replacement = TextBlock("custom");
        var result = Md("> [!WARNING]\n> Careful.", new MarkdownOptions
        {
            Admonition = a => { captured = a; return replacement; },
        });

        Assert.Same(replacement, Assert.Single(AsVStack(result).Children));
        Assert.NotNull(captured);
        Assert.Equal(MarkdownAdmonitionType.Warning, captured!.Type);
        Assert.Equal("Warning", captured.Title);
        var content = AsVStack(captured.Content);
        var run = Assert.IsType<RichTextRun>(Assert.Single(FirstParagraph(
            Assert.IsType<RichTextBlockElement>(Assert.Single(content.Children))).Inlines));
        Assert.Equal("Careful.", run.Text);
        var defaultBorder = Assert.IsType<BorderElement>(captured.DefaultElement);
        Assert.Same(content, AsVStack(defaultBorder.Child!).Children[1]);
    }

    [Fact]
    public void Admonition_TitleProvider_LocalizesDefaultAndOverrideTitle()
    {
        MarkdownAdmonition? captured = null;
        var options = new MarkdownOptions
        {
            AdmonitionTitle = type => type == MarkdownAdmonitionType.Tip ? "Astuce" : null,
        };
        var tip = Assert.IsType<BorderElement>(Assert.Single(AsVStack(Md("> [!TIP]\n> x", options)).Children));
        var tipHeader = Assert.IsType<StackElement>(AsVStack(tip.Child!).Children[0]);
        Assert.Equal("Astuce", Assert.IsType<TextBlockElement>(tipHeader.Children[1]).Content);

        Md("> [!TIP]\n> x", options with { Admonition = a => { captured = a; return a.DefaultElement; } });
        Assert.Equal("Astuce", captured!.Title);

        var note = Assert.IsType<BorderElement>(Assert.Single(AsVStack(Md("> [!NOTE]\n> x", options)).Children));
        var noteHeader = Assert.IsType<StackElement>(AsVStack(note.Child!).Children[0]);
        Assert.Equal("Note", Assert.IsType<TextBlockElement>(noteHeader.Children[1]).Content);
    }

    [Fact]
    public void Admonition_FlagCleared_RendersPlainBlockQuote()
    {
        int admonitions = 0, quotes = 0;
        Md("> [!NOTE]\n> body", new MarkdownOptions
        {
            ParserFlags = MarkdownParserFlags.DialectGitHub & ~MarkdownParserFlags.Admonitions,
            Admonition = a => { admonitions++; return a.DefaultElement; },
            BlockQuote = e => { quotes++; return e; },
        });
        Assert.Equal(0, admonitions);
        Assert.Equal(1, quotes);
    }

    [Fact]
    public void DefaultCodeFontFamily_IsConsolas()
    {
        var options = new MarkdownOptions();
        Assert.Equal("Consolas", options.CodeFontFamily);
    }

    // ════════════════════════════════════════════════════════════════════
    //  15. Edge cases
    // ════════════════════════════════════════════════════════════════════

    [Fact]
    public void LongDocument_AllParagraphsPresent()
    {
        var paragraphs = Enumerable.Range(0, 50).Select(i => $"Paragraph {i}").ToArray();
        var md = string.Join("\n\n", paragraphs);
        var result = Md(md);
        var stack = AsVStack(result);
        Assert.Equal(50, stack.Children.Length);
    }

    [Fact]
    public void EscapedCharacters_NotParsedAsFormatting()
    {
        var result = Md("\\*not italic\\*");
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var allText = string.Join("", FirstParagraph(rtb).Inlines
            .OfType<RichTextRun>()
            .Select(r => r.Text));
        Assert.Contains("*not italic*", allText);
    }

    [Fact]
    public void ComplexDocument_MixedBlocks_AllParsed()
    {
        var md = "# Title\n\nA paragraph.\n\n- Item 1\n- Item 2\n\n1. Ordered 1\n2. Ordered 2";
        var result = Md(md);
        var stack = AsVStack(result);
        // Title (H1) + paragraph + unordered list + ordered list = 4 children
        Assert.Equal(4, stack.Children.Length);

        // H1
        var h1 = Child<RichTextBlockElement>(stack, 0);
        Assert.Equal(28.0, h1.FontSize);

        // Paragraph
        var para = Child<RichTextBlockElement>(stack, 1);
        Assert.Equal("A paragraph.", Inline<RichTextRun>(para, 0).Text);

        // Unordered list
        var ul = Child<StackElement>(stack, 2);
        Assert.Equal(2.0, ul.Spacing);
        Assert.Equal(2, ul.Children.Length);

        // Ordered list
        var ol = Child<StackElement>(stack, 3);
        Assert.Equal(2.0, ol.Spacing);
        Assert.Equal(2, ol.Children.Length);
    }

    [Fact]
    public void StressManyInlineElements_AllParsed()
    {
        var parts = Enumerable.Range(0, 30)
            .Select(i => i % 3 == 0 ? $"**b{i}**" : i % 3 == 1 ? $"*i{i}*" : $"`c{i}`");
        var md = string.Join(" ", parts);
        var result = Md(md);
        var stack = AsVStack(result);
        var rtb = Child<RichTextBlockElement>(stack, 0);
        var runs = FirstParagraph(rtb).Inlines.OfType<RichTextRun>().ToArray();

        Assert.Contains(runs, r => r.Text == "b0" && r.IsBold);
        Assert.Contains(runs, r => r.Text == "i1" && r.IsItalic);
        Assert.Contains(runs, r => r.Text == "c2" && r.FontFamily == "Consolas");
    }

    [Fact]
    public void HeadingFollowedByParagraph_BothPresent()
    {
        var result = Md("# Title\n\nBody text");
        var stack = AsVStack(result);
        Assert.Equal(2, stack.Children.Length);

        var heading = Child<RichTextBlockElement>(stack, 0);
        Assert.Equal(28.0, heading.FontSize);

        var body = Child<RichTextBlockElement>(stack, 1);
        Assert.Equal("Body text", Inline<RichTextRun>(body, 0).Text);
    }

    [Fact]
    public void MultipleHeadingLevels_InSequence()
    {
        var result = Md("# H1\n\n## H2\n\n### H3");
        var stack = AsVStack(result);
        Assert.Equal(3, stack.Children.Length);

        Assert.Equal(28.0, Child<RichTextBlockElement>(stack, 0).FontSize);
        Assert.Equal(24.0, Child<RichTextBlockElement>(stack, 1).FontSize);
        Assert.Equal(20.0, Child<RichTextBlockElement>(stack, 2).FontSize);
    }

    [Fact]
    public void ListWithFormattedItems_InlinesPreserved()
    {
        var result = Md("- **bold item**\n- *italic item*");
        var stack = AsVStack(result);
        var listStack = Child<StackElement>(stack, 0);

        // First item: Grid with marker + content
        var item1 = Assert.IsType<GridElement>(listStack.Children[0]);
        var content1 = item1.Children[1]; // content is second child after marker
        var rtb1 = Assert.IsType<RichTextBlockElement>(content1);
        var run1 = Inline<RichTextRun>(rtb1, 0);
        Assert.True(run1.IsBold);

        // Second item
        var item2 = Assert.IsType<GridElement>(listStack.Children[1]);
        var content2 = item2.Children[1];
        var rtb2 = Assert.IsType<RichTextBlockElement>(content2);
        var run2 = Inline<RichTextRun>(rtb2, 0);
        Assert.True(run2.IsItalic);
    }

    [Fact]
    public void AllHeadingCallbackLevels_AreCorrect()
    {
        var levels = new List<int>();
        var options = new MarkdownOptions
        {
            Heading = (level, el) =>
            {
                levels.Add(level);
                return el;
            }
        };

        Md("# H1\n\n## H2\n\n### H3\n\n#### H4\n\n##### H5\n\n###### H6", options);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, levels);
    }
}
