using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Markdown;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Advanced.Factories;
using Microsoft.UI.Xaml;

ReactorApp.Run<TextAndMediaApp>("Text and Media");

// <snippet:text-variants>
class TextVariantsDemo : Component
{
    public override Element Render() => VStack(8,
        Title("Title — the largest variant"),
        Heading("Heading — page or section title"),
        SubHeading("SubHeading — region header"),
        Subtitle("Subtitle — supporting line under a heading"),
        BodyLarge("BodyLarge — lead paragraph."),
        TextBlock("Body text. The default size and weight for prose."),
        BodyStrong("BodyStrong — emphasis within body copy."),
        Caption("Caption — secondary metadata, dates, labels.")
    ).Padding(24);
}
// </snippet:text-variants>

// <snippet:textblock-modifiers>
class TextBlockModifiersDemo : Component
{
    public override Element Render() => VStack(8,
        TextBlock("Bold + sized").Bold().FontSize(18),
        TextBlock("Selectable so the user can copy.").IsTextSelectionEnabled(),
        TextBlock(
            "A long paragraph that demonstrates wrapping behavior. " +
            "Without TextWrapping, content stays on one line and is " +
            "clipped or scrolls. With TextWrapping.Wrap, the block " +
            "flows across multiple lines inside its width.")
            .TextWrapping()
            .MaxLines(2)
            .TextTrimming(Microsoft.UI.Xaml.TextTrimming.WordEllipsis)
            .Width(320)
    ).Padding(24);
}
// </snippet:textblock-modifiers>

// <snippet:rich-text>
class RichTextDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("Inline-formatted prose"),
        RichTextBlock([
            Paragraph(
                Run("Tap the "),
                Hyperlink("docs",
                    new Uri("https://learn.microsoft.com/windows/apps/")),
                Run(" to keep reading.")),
            Paragraph(
                Run("Reactor builds the paragraph tree from value-typed " +
                    "records. No XAML inlines, no DataTemplate."))
        ]).LineHeight(22).Width(420)
    ).Padding(24);
}
// </snippet:rich-text>

// <snippet:rich-edit>
class RichEditDemo : Component
{
    public override Element Render()
    {
        var (text, setText) = UseState(
            "Edit me. RichEditBox supports paste-with-formatting, " +
            "spell-check, and Enter for new paragraphs.");

        return VStack(8,
            SubHeading("RichEditBox"),
            RichEditBox(text, setText)
                .AcceptsReturn()
                .IsSpellCheckEnabled()
                .TextWrapping()
                .Height(160).Width(420)
        ).Padding(24);
    }
}
// </snippet:rich-edit>

// <snippet:markdown>
class MarkdownDemo : Component
{
    public override Element Render()
    {
        const string source =
            "# Release notes\n\n" +
            "Reactor **0.42** ships:\n\n" +
            "- Compositor animations via `UseAnimation`.\n" +
            "- A new [Markdown](https://example.com) renderer.\n" +
            "- Bug fixes for `LazyVStack` keyed reorder.\n\n" +
            "> Migration guide lives in the spec.\n";

        return VStack(8,
            SubHeading("Markdown"),
            Markdown(source)
        ).Padding(24).Width(440);
    }
}
// </snippet:markdown>

// <snippet:markdown-selection>
class MarkdownSelectionDemo : Component
{
    public override Element Render()
    {
        var (expanded, setExpanded) = UseState(false);
        var (feedback, setFeedback) = UseState("");
        var selection = new MarkdownTextSelectionOptions
        {
            OnCopyResult = (_, succeeded) => setFeedback(succeeded ? "Copied." : "Copy failed.")
        };
        var options = new MarkdownOptions { TextSelection = selection };
        var message = VStack(
            Markdown("# Answer\n\nFirst paragraph.", options),
            MarkdownTextSelection.Surface("Details", TextBlock("Details")),
            Expander("Show details", MarkdownTextSelection.Visibility(expanded,
                Markdown("- First item\n- Second item", options)),
                expanded, setExpanded),
            Markdown("Final paragraph.", options));
        return VStack(8,
            MarkdownTextSelection.Scope(selection, message),
            TextBlock(feedback)).Padding(24);
    }
}
// </snippet:markdown-selection>

// <snippet:markdown-link-builder>
class ReviewedLinksDemo : Component
{
    public override Element Render()
    {
        var (pending, setPending) = UseState<Uri?>(null);

        var options = new MarkdownOptions
        {
            LinkBuilder = link =>
            {
                Element content = link.Label is { } label
                    ? label with { IsTextSelectionEnabled = false }
                    : TextBlock(link.Uri.ToString());
                return Button(content, () => setPending(link.Uri))
                    .AutomationName(link.Text.Length > 0 ? link.Text : link.Uri.ToString())
                    .ToolTip(link.Uri.ToString());
            },
        };

        return VStack(8,
            Markdown("Read [the **review** notes](https://example.com/review) first.", options),
            TextBlock(pending is null ? "" : $"Open {pending}?")
        ).Padding(24);
    }
}
// </snippet:markdown-link-builder>

// <snippet:markdown-alerts>
class MarkdownAlertsDemo : Component
{
    const string Notes = """
        > [!NOTE]
        > Settings sync across devices signed in to the same account.

        > [!WARNING]
        > Resetting the cache **cannot be undone**.
        """;

    public override Element Render() => VStack(16,
        // Default rendering: themed border, icon, and title per alert type.
        Markdown(Notes),
        // Override: render warnings as a non-closable InfoBar around the parsed body.
        Markdown(Notes, new MarkdownOptions
        {
            Admonition = alert => alert.Type == MarkdownAdmonitionType.Warning
                ? InfoBar(alert.Title) with
                {
                    Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Warning,
                    IsClosable = false,
                    Content = alert.Content,
                }
                : alert.DefaultElement,
        })
    ).Padding(24);
}
// </snippet:markdown-alerts>

// <snippet:image>
class ImageDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("Image"),
        // Resource Uri — ms-appx:// for packaged assets, file:// for disk,
        // https:// for remote.
        Image("ms-appx:///Assets/StoreLogo.png")
            .AutomationName("Reactor app logo")
            .Set(img => img.Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill)
            .Width(96).Height(96),
        TextBlock("Stretch.UniformToFill for cover art; " +
                  "ImageFailed to detect missing assets.").Opacity(0.6)
    ).Padding(24);
}
// </snippet:image>

// <snippet:media-player>
class MediaPlayerDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("MediaPlayerElement"),
        MediaPlayerElement(
            "https://interactive-examples.mdn.mozilla.net/media/cc0-videos/flower.mp4")
            .Width(420).Height(240)
            .Set(m =>
            {
                m.AreTransportControlsEnabled = true;
                m.AutoPlay = false;
            }),
        TextBlock("Use AreTransportControlsEnabled for play/pause UI.")
            .Opacity(0.6)
    ).Padding(24);
}
// </snippet:media-player>

// <snippet:webview>
class WebViewDemo : Component
{
    public override Element Render()
    {
        var (loaded, setLoaded) = UseState(false);

        return VStack(8,
            SubHeading("WebView2"),
            WebView2(new Uri("about:blank"))
                .NavigationCompleted(_ => setLoaded(true))
                .Width(420).Height(240),
            TextBlock(loaded ? "Loaded." : "Loading…").Opacity(0.6)
        ).Padding(24);
    }
}
// </snippet:webview>

// <snippet:map-control>
class MapControlDemo : Component
{
    public override Element Render() => VStack(8,
        SubHeading("MapControl"),
        // Token blank — replace with a real Bing Maps key for tile fetch.
        // Without a token the control renders the grid background only.
        MapControl(mapServiceToken: null, zoomLevel: 4)
            .Width(420).Height(240)
    ).Padding(24);
}
// </snippet:map-control>

// <snippet:markdown-memo>
class LongFormProseDemo : Component
{
    const string Source = "# Release notes\n\nShipped **today**.\n";

    public override Element Render()
    {
        // The parser is cheap but allocates; memoize on the source string so a
        // frequently-rendered parent doesn't re-parse unchanged prose.
        var rendered = UseMemo(() => Markdown(Source), Source);
        return Border(rendered).Padding(20).Width(640);
    }
}
// </snippet:markdown-memo>

record Message(string Id, string Body);

// <snippet:markdown-row-memo>
class MarkdownRowsDemo : Component
{
    public override Element Render()
    {
        var messages = new List<Message>
        {
            new("m1", "**First** message."),
            new("m2", "Second message with `code`."),
        };

        // Memo(key, factory) — the cross-recycle row cache. A scroll recycle
        // re-asks for the key and gets the same element instance back, so the
        // parser never runs again for an unchanged row.
        //
        // Key on the row identity *and* the body, not the body alone: this is a
        // per-row cache, and two messages that happen to share text would
        // otherwise collide on one entry. Including Id also reparses correctly
        // when a single message's body is edited.
        return LazyVStack<Message>(messages, m => m.Id, (m, i) =>
            Memo((m.Id, m.Body), () => Markdown(m.Body))).Height(200);
    }
}
// </snippet:markdown-row-memo>

class TextAndMediaApp : Component
{
    public override Element Render() => ScrollView(
        VStack(24,
            Heading("Text and Media"),
            Component<TextVariantsDemo>(),
            Component<TextBlockModifiersDemo>(),
            Component<RichTextDemo>(),
            Component<RichEditDemo>(),
            Component<MarkdownDemo>(),
            Component<MarkdownSelectionDemo>(),
            Component<ImageDemo>(),
            Component<MediaPlayerDemo>(),
            Component<WebViewDemo>(),
            Component<MapControlDemo>()
        ).Padding(24)
    );
}
