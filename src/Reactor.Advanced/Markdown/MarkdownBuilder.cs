using System.Text;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using static Microsoft.UI.Reactor.Factories;

namespace Microsoft.UI.Reactor.Markdown;

// AI-HINT: SAX-style visitor that receives md4c parser callbacks and builds a Reactor Element tree.
//   Pattern: md4c calls OnEnterBlock/OnLeaveBlock/OnEnterSpan/OnLeaveSpan/OnText in document order.
//   _blockStack: push on EnterBlock, pop on LeaveBlock; children accumulate at each level.
//   _inlines: accumulates RichTextInline runs for the current text-bearing block.
//   Formatting state (_boldDepth, _italicDepth, _isCode, etc.) toggles in Enter/LeaveSpan.
//   Special accumulators: _codeAccum for code blocks, _htmlAccum for HTML blocks.
//   MarkdownOptions allows per-block-type render customization via callbacks.

/// <summary>
/// Options for customizing how markdown is rendered to Reactor elements.
/// All callback properties are optional — null means use the default rendering.
/// </summary>
public record MarkdownOptions
{
    /// <summary>
    /// Opt into semantic text surfaces by setting a non-null value, then wrap the
    /// complete message with <see cref="MarkdownTextSelection.Scope"/>. Surfaces belong
    /// to the nearest scope by structure, not options identity. Only the scope's
    /// options supply copy feedback; callbacks on this parser opt-in are not used.
    /// Custom HTML/code renderers should wrap their visible text (not toolbar chrome)
    /// with <see cref="MarkdownTextSelection.Surface"/>.
    /// </summary>
    public MarkdownTextSelectionOptions? TextSelection { get; init; }
    /// <summary>Override heading rendering. (level 1-6, defaultElement)</summary>
    public Func<int, Element, Element>? Heading { get; init; }
    /// <summary>Override paragraph rendering. (defaultElement)</summary>
    public Func<Element, Element>? Paragraph { get; init; }
    /// <summary>
    /// Override block quote rendering. (defaultElement) While
    /// <see cref="MarkdownParserFlags.Admonitions"/> is set, GitHub alerts
    /// (<c>&gt; [!NOTE]</c> and friends) go to <see cref="Admonition"/> instead.
    /// </summary>
    public Func<Element, Element>? BlockQuote { get; init; }
    /// <summary>
    /// Override GitHub-style alert rendering (<c>&gt; [!NOTE]</c> and friends, enabled
    /// by <see cref="MarkdownParserFlags.Admonitions"/>). Receives the alert's type,
    /// title, rendered body, and the default element, and returns the element to show.
    /// </summary>
    public Func<MarkdownAdmonition, Element>? Admonition { get; init; }
    /// <summary>
    /// Supplies the title for each alert type, for example to localize it. Return
    /// <see langword="null"/> to keep the default English title ("Note", "Tip",
    /// "Important", "Warning", "Caution"). The default rendering keeps its icon and
    /// colors, and <see cref="MarkdownAdmonition.Title"/> carries the resolved title.
    /// </summary>
    public Func<MarkdownAdmonitionType, string?>? AdmonitionTitle { get; init; }
    /// <summary>Override unordered list rendering. (items)</summary>
    public Func<Element[], Element>? UnorderedList { get; init; }
    /// <summary>Override ordered list rendering. (startNumber, items)</summary>
    public Func<int, Element[], Element>? OrderedList { get; init; }
    /// <summary>
    /// Override list item rendering. Receives the default Auto/Star Grid containing
    /// the marker and content. Content wraps when the document has a finite available width.
    /// </summary>
    public Func<Element, Element>? ListItem { get; init; }
    /// <summary>Override code block rendering. (code, language)</summary>
    public Func<string, string?, Element>? CodeBlock { get; init; }
    /// <summary>Override thematic break rendering.</summary>
    public Func<Element>? ThematicBreak { get; init; }
    /// <summary>Override table rendering. (rows, columnAlignments)</summary>
    public Func<Element[], MarkdownAlign[], Element>? Table { get; init; }
    /// <summary>Override raw HTML block rendering. (rawHtml)</summary>
    public Func<string, Element>? HtmlBlock { get; init; }
    /// <summary>Override image rendering. (altText, src)</summary>
    public Func<string, Uri, Element>? Image { get; init; }

    /// <summary>
    /// Per-cell padding applied to every cell of the default markdown table
    /// renderer. Default <c>(12, 6, 12, 6)</c> — wide enough that adjacent
    /// numeric columns don't visually touch on Star-sized auto-shrunk tables
    /// (as happens when the table is hosted inside an
    /// <see cref="RichTextInlineUIContainer"/> under
    /// <see cref="UnifiedRichText"/>). Ignored when <see cref="Table"/> is
    /// overridden.
    /// </summary>
    public Microsoft.UI.Xaml.Thickness TableCellPadding { get; init; } = new(12, 6, 12, 6);

    /// <summary>
    /// Background brush applied to header-row cells (<c>th</c>) of the default
    /// markdown table renderer. Defaults to <see cref="Core.Theme.SubtleFill"/>
    /// so the header is visually distinct in both light and dark themes (the
    /// historical hardcoded <c>#F0F0F0</c> was invisible in dark mode). Set to
    /// <c>null</c> to skip the highlight. Ignored when <see cref="Table"/> is
    /// overridden.
    /// </summary>
    public Core.ThemeRef? TableHeaderBackground { get; init; } = Core.Theme.SubtleFill;

    /// <summary>Font family for inline code and code blocks. Default: "Consolas".</summary>
    public string CodeFontFamily { get; init; } = "Consolas";
    /// <summary>Parser flags. Default: DialectGitHub (tables, strikethrough, task lists, alerts).</summary>
    public MarkdownParserFlags ParserFlags { get; init; } = MarkdownParserFlags.DialectGitHub;
    /// <summary>
    /// Override link rendering. Receives a <see cref="MarkdownLink"/> with the
    /// link's plain-text label, formatted label, and validated target, and returns
    /// the element to show in its place. TASK-048.
    /// Called only for links whose target is an absolute <c>http</c>, <c>https</c>,
    /// or <c>mailto</c> URI; other links render as plain text. Apps that want to
    /// require a confirmation UX or unfurl/origin-preview for cross-site hyperlinks
    /// should provide this. The returned non-null element is embedded inline as
    /// custom UI with its own selection boundary; the callback owns its accessible
    /// name, styling, and interaction. With no override, links remain native text
    /// hyperlinks.
    /// </summary>
    public Func<MarkdownLink, Element>? LinkBuilder { get; init; }
    /// <summary>
    /// Hard cap on input markdown size in bytes. Default 4 MiB. Inputs past
    /// the cap throw at <see cref="MarkdownBuilder.Build"/>. TASK-049.
    /// </summary>
    public int MaxInputBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>
    /// When true, render the entire document as a SINGLE <see cref="RichTextBlockElement"/>
    /// with one <see cref="RichTextParagraph"/> per markdown block. Flow content
    /// (paragraphs, headings) becomes native paragraphs so WinUI's text
    /// selection works seamlessly across them; block content that doesn't fit
    /// the flow model (lists, code blocks, block quotes, tables, thematic
    /// breaks, raw HTML, standalone images) is embedded via
    /// <see cref="RichTextInlineUIContainer"/> as its own paragraph.
    ///
    /// <para>Default <c>false</c> preserves the historical
    /// <c>VStack(per-block elements)</c> shape so existing apps and tests are
    /// unchanged. Apps that render long prose (e.g. assistant chat replies)
    /// should opt-in: it enables drag-selection across the whole reply, a
    /// shared baseline rhythm, and a single rich-text accessibility surface.
    /// Adjacent block-level elements (lists/code/tables) still break selection
    /// where they appear, but consecutive paragraphs and headings before and
    /// after them remain selectable as continuous text.</para>
    /// </summary>
    public bool UnifiedRichText { get; init; } = false;
}

/// <summary>
/// Builds a Reactor Element tree from markdown using the md4c SAX parser.
/// </summary>
internal sealed class MarkdownBuilder
{
    private readonly MarkdownOptions _options;

    // Block stack — each frame accumulates child elements for that block.
    private readonly struct BlockFrame
    {
        public readonly MarkdownBlockType Type;
        public readonly object? Detail;
        public readonly List<Element> Children;

        public BlockFrame(MarkdownBlockType type, object? detail)
        {
            Type = type;
            Detail = detail;
            Children = new List<Element>();
        }
    }

    private readonly Stack<BlockFrame> _blockStack = new();

    // Inline accumulator for the current text-bearing block (P, H, Th, Td).
    private readonly List<RichTextInline> _inlines = new();

    // Code block text accumulator.
    private StringBuilder? _codeAccum;
    private string? _codeBlockLang;

    // HTML block accumulator.
    private StringBuilder? _htmlAccum;

    // Inline formatting state (toggled by EnterSpan/LeaveSpan).
    private int _boldDepth;
    private int _italicDepth;
    private bool _isCode;
    private bool _isStrikethrough;

    // Link tracking.
    private Uri? _linkUri;
    private int _linkInlineStart;
    private int _customLinkDepth;
    private int _customImageDepth;
    // Alt text of images rendered inside a custom link label, keyed by _inlines index.
    private Dictionary<int, string>? _linkImageAlt;

    private bool HasCustomLink => _options.LinkBuilder is not null;

    // Image tracking.
    private bool _insideImage;
    private StringBuilder? _imageAlt;
    // Normalized alt text (entities decoded, breaks as spaces) for MarkdownLink.Text.
    private StringBuilder? _imageAltPlain;
    private Uri? _imageSrc;

    // Table state.
    private int _tableColCount;
    private MarkdownAlign[]? _tableAligns;
    private readonly List<Element> _tableAllCells = new();
    private int _tableRowIndex;
    private int _tableCellIndex;

    // Result.
    private Element? _result;

    private MarkdownBuilder(MarkdownOptions options)
    {
        _options = options;
    }

    /// <summary>
    /// Parse markdown and build a Reactor Element tree.
    /// </summary>
    internal static Element Build(string markdown, MarkdownOptions? options)
    {
        options ??= new MarkdownOptions();
        // SECURITY (TASK-049): reject huge inputs before we hand them to the
        // mark-allocating parser. The cap is in *byte* count post-UTF-8
        // because that's what the parser sees; for ASCII inputs string
        // length is a tight upper bound.
        if (options.MaxInputBytes > 0 && markdown is not null
            && markdown.Length * 4L > options.MaxInputBytes)
        {
            // Char-length × 4 is the worst-case UTF-8 expansion. Probe the
            // exact byte count only when the cheap bound trips.
            var byteCount = global::System.Text.Encoding.UTF8.GetByteCount(markdown);
            if (byteCount > options.MaxInputBytes)
                throw new ArgumentException(
                    $"Markdown input exceeds MaxInputBytes ({options.MaxInputBytes}).",
                    nameof(markdown));
        }
        var builder = new MarkdownBuilder(options);
        int ret = Md4cParser.Parse(
            markdown ?? string.Empty,
            options.ParserFlags,
            builder.OnEnterBlock,
            builder.OnLeaveBlock,
            builder.OnEnterSpan,
            builder.OnLeaveSpan,
            builder.OnText);
        if (ret != 0)
            global::System.Diagnostics.Debug.WriteLine($"MarkdownBuilder: md4c parse failed with code {ret}");
        return builder._result ?? VStack();
    }

    // ── Block callbacks ──────────────────────────────────────────────────

    private int OnEnterBlock(MarkdownBlockType type, object? detail)
    {
        // Tight items have no paragraph callbacks. Preserve their pending text
        // before any child block consumes or clears the shared inline buffer.
        if (_blockStack.TryPeek(out var item) && item.Type == MarkdownBlockType.Li)
            FlushPendingInlines(item);

        switch (type)
        {
            case MarkdownBlockType.Doc:
            case MarkdownBlockType.Quote:
            case MarkdownBlockType.Admonition:
            case MarkdownBlockType.Ul:
            case MarkdownBlockType.Ol:
            case MarkdownBlockType.Li:
            case MarkdownBlockType.P:
            case MarkdownBlockType.H:
            case MarkdownBlockType.Thead:
            case MarkdownBlockType.Tbody:
            case MarkdownBlockType.Tr:
                _blockStack.Push(new BlockFrame(type, detail));
                break;

            case MarkdownBlockType.Code:
                _blockStack.Push(new BlockFrame(type, detail));
                _codeAccum = new StringBuilder();
                if (detail is MarkdownBlockCodeDetail codeDet && codeDet.Lang.Text is not null)
                    _codeBlockLang = codeDet.Lang.Text;
                else
                    _codeBlockLang = null;
                break;

            case MarkdownBlockType.Html:
                _blockStack.Push(new BlockFrame(type, detail));
                _htmlAccum = new StringBuilder();
                break;

            case MarkdownBlockType.Table:
                _blockStack.Push(new BlockFrame(type, detail));
                if (detail is MarkdownBlockTableDetail tableDet)
                {
                    _tableColCount = tableDet.ColCount;
                    _tableAligns = new MarkdownAlign[_tableColCount];
                    _tableAllCells.Clear();
                    _tableRowIndex = 0;
                }
                break;

            case MarkdownBlockType.Th:
            case MarkdownBlockType.Td:
                _blockStack.Push(new BlockFrame(type, detail));
                _inlines.Clear();
                break;

            case MarkdownBlockType.Hr:
                // Hr has no children — produce it immediately.
                break;
        }

        // Prepare inlines for text-bearing blocks.
        if (type == MarkdownBlockType.P || type == MarkdownBlockType.H)
            _inlines.Clear();

        return 0;
    }

    private int OnLeaveBlock(MarkdownBlockType type, object? detail)
    {
        switch (type)
        {
            case MarkdownBlockType.Doc:
                LeaveDoc();
                break;
            case MarkdownBlockType.P:
                LeaveParagraph();
                break;
            case MarkdownBlockType.H:
                LeaveHeading(detail);
                break;
            case MarkdownBlockType.Quote:
                LeaveBlockQuote();
                break;
            case MarkdownBlockType.Admonition:
                LeaveAdmonition(detail);
                break;
            case MarkdownBlockType.Ul:
                LeaveUnorderedList();
                break;
            case MarkdownBlockType.Ol:
                LeaveOrderedList(detail);
                break;
            case MarkdownBlockType.Li:
                LeaveListItem(detail);
                break;
            case MarkdownBlockType.Code:
                LeaveCodeBlock();
                break;
            case MarkdownBlockType.Html:
                LeaveHtmlBlock();
                break;
            case MarkdownBlockType.Hr:
                LeaveThematicBreak();
                break;
            case MarkdownBlockType.Table:
                LeaveTable();
                break;
            case MarkdownBlockType.Thead:
            case MarkdownBlockType.Tbody:
                LeaveTableSection();
                break;
            case MarkdownBlockType.Tr:
                LeaveTableRow();
                break;
            case MarkdownBlockType.Th:
            case MarkdownBlockType.Td:
                LeaveTableCell(type, detail);
                break;
        }

        return 0;
    }

    // ── Block leave helpers ──────────────────────────────────────────────

    private void LeaveDoc()
    {
        var frame = _blockStack.Pop();

        if (_options.UnifiedRichText && _options.TextSelection is null)
        {
            _result = BuildUnifiedDocument(frame.Children);
            return;
        }

        _result = VStack(8, frame.Children.ToArray());
    }

    /// <summary>
    /// Collapse a document's top-level block children into a single
    /// <see cref="RichTextBlockElement"/> with one paragraph per block.
    /// Flow-compatible children (<see cref="RichTextBlockElement"/>) lift
    /// their paragraphs directly; everything else is wrapped in
    /// <see cref="RichTextInlineUIContainer"/> as a single-inline paragraph.
    /// </summary>
    private static Element BuildUnifiedDocument(List<Element> children)
    {
        if (children.Count == 0)
        {
            return new RichTextBlockElement("")
            {
                IsTextSelectionEnabled = true,
            };
        }

        var paragraphs = new List<RichTextParagraph>(children.Count);
        foreach (var child in children)
        {
            if (child is RichTextBlockElement rtb && rtb.Paragraphs is { Length: > 0 } ps)
            {
                // Headings carry their size on the per-block FontSize; the unified
                // RichTextBlock has only one root FontSize so the per-block size
                // must be propagated down to each run (where unset).
                if (rtb.FontSize is double size)
                {
                    foreach (var p in ps)
                    {
                        var newInlines = new RichTextInline[p.Inlines.Length];
                        for (int i = 0; i < p.Inlines.Length; i++)
                        {
                            newInlines[i] = p.Inlines[i] switch
                            {
                                RichTextRun run when run.FontSize is null
                                    => run with { FontSize = size },
                                _ => p.Inlines[i],
                            };
                        }
                        paragraphs.Add(new RichTextParagraph(newInlines));
                    }
                }
                else
                {
                    paragraphs.AddRange(ps);
                }
            }
            else
            {
                paragraphs.Add(new RichTextParagraph(
                    [new RichTextInlineUIContainer { Child = child }]));
            }
        }

        return new RichTextBlockElement("")
        {
            Paragraphs = paragraphs.ToArray(),
            IsTextSelectionEnabled = true,
        };
    }

    private void LeaveParagraph()
    {
        var frame = _blockStack.Pop();
        var inlines = _inlines.ToArray();
        _inlines.Clear();

        Element element = MakeRichText(inlines);
        if (_options.Paragraph is not null)
            element = _options.Paragraph(element);

        AddToParent(Selectable(PlainText(inlines), element));
    }

    private void LeaveHeading(object? detail)
    {
        var frame = _blockStack.Pop();
        int level = detail is MarkdownBlockHDetail h ? h.Level : 1;
        var inlines = _inlines.ToArray();
        _inlines.Clear();

        // Prepend bold to all runs for heading weight.
        var boldInlines = new RichTextInline[inlines.Length];
        for (int i = 0; i < inlines.Length; i++)
        {
            boldInlines[i] = inlines[i] switch
            {
                RichTextRun run => run with { IsBold = true },
                _ => inlines[i],
            };
        }

        double fontSize = HeadingFontSize(level);

        Element element = MakeRichText(boldInlines, fontSize);
        if (_options.Heading is not null)
            element = _options.Heading(level, element);

        AddToParent(Selectable(PlainText(inlines), element));
    }

    private static double HeadingFontSize(int level) => level switch
    {
        1 => 28,
        2 => 24,
        3 => 20,
        4 => 18,
        5 => 16,
        _ => 14,
    };

    private void LeaveBlockQuote()
    {
        var frame = _blockStack.Pop();
        var content = VStack(4, frame.Children.ToArray());

        Element element = QuoteChrome(content, Theme.DividerStroke, paddingStart: 0);

        if (_options.BlockQuote is not null)
            element = _options.BlockQuote(element);

        AddToParent(element);
    }

    private static BorderElement QuoteChrome(Element child, ThemeRef stroke, double paddingStart) =>
        Border(child)
            .Padding(paddingStart, 8, 16, 8)
            .Background(Theme.SubtleFill)
            .WithBorder(stroke, 0)
            .BorderInlineStart(new Thickness(3));

    private void LeaveAdmonition(object? detail)
    {
        var frame = _blockStack.Pop();
        var type = detail is MarkdownBlockAdmonitionDetail d ? d.Type : MarkdownAdmonitionType.Note;
        var (defaultTitle, glyph, color) = AdmonitionStyle(type);
        var title = _options.AdmonitionTitle?.Invoke(type) ?? defaultTitle;
        var content = VStack(4, frame.Children.ToArray());

        // The title TextBlock is what UI Automation reads: Border has no automation peer.
        var header = HStack(8,
            Icon(FontIcon(glyph, fontSize: 16))
                .Foreground(color)
                .AccessibilityView(Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw),
            Selectable(title, TextBlock(title).Bold().Foreground(color)));

        Element element = QuoteChrome(VStack(6, header, content), color, paddingStart: 12);

        if (_options.Admonition is not null)
        {
            element = _options.Admonition(new MarkdownAdmonition
            {
                Type = type,
                Title = title,
                Content = content,
                DefaultElement = element,
            });
        }

        AddToParent(element);
    }

    internal static (string Title, string Glyph, ThemeRef Color) AdmonitionStyle(MarkdownAdmonitionType type) => type switch
    {
        MarkdownAdmonitionType.Tip => ("Tip", "\uEA80", Theme.SystemSuccess),
        MarkdownAdmonitionType.Important => ("Important", "\uE8C9", Theme.Accent),
        MarkdownAdmonitionType.Warning => ("Warning", "\uE7BA", Theme.SystemCaution),
        MarkdownAdmonitionType.Caution => ("Caution", "\uEA39", Theme.SystemCritical),
        _ => ("Note", "\uE946", Theme.SystemAttention),
    };

    private void LeaveUnorderedList()
    {
        var frame = _blockStack.Pop();
        var items = frame.Children.ToArray();

        Element element;
        if (_options.UnorderedList is not null)
            element = _options.UnorderedList(items);
        else
            element = VStack(2, items);

        AddToParent(element);
    }

    private void LeaveOrderedList(object? detail)
    {
        var frame = _blockStack.Pop();
        int start = detail is MarkdownBlockOlDetail ol ? ol.Start : 1;
        var items = frame.Children.ToArray();

        Element element;
        if (_options.OrderedList is not null)
            element = _options.OrderedList(start, items);
        else
            element = VStack(2, items);

        AddToParent(element);
    }

    private void LeaveListItem(object? detail)
    {
        var frame = _blockStack.Pop();

        // Tight lists: md4c suppresses P blocks, so text arrives directly in Li.
        // Flush any pending inlines as a paragraph.
        FlushPendingInlines(frame);

        // Determine the bullet/number marker.
        string marker;
        var liDetail = detail as MarkdownBlockLiDetail?;
        if (liDetail?.IsTask == true)
        {
            marker = (liDetail.Value.TaskMark == 'x' || liDetail.Value.TaskMark == 'X')
                ? "\u2611 " : "\u2610 "; // checked / unchecked checkbox
        }
        else if (_blockStack.TryPeek(out var list) && list.Type == MarkdownBlockType.Ol)
        {
            int start = list.Detail is MarkdownBlockOlDetail olDet ? olDet.Start : 1;
            marker = $"{start + list.Children.Count}. ";
        }
        else
        {
            marker = "\u2022 "; // bullet
        }

        Element content;
        if (frame.Children.Count == 1)
            content = frame.Children[0];
        else if (frame.Children.Count > 1)
            content = VStack(4, frame.Children.ToArray());
        else
            content = TextBlock(""); // empty fallback

        // The Star column hands the content the finite width left over beside the marker, which is
        // what lets long text wrap onto additional lines.
        Element element = Grid([GridSize.Auto, GridSize.Star()], [],
            Selectable(marker, TextBlock(marker), "").VAlign(VerticalAlignment.Top),
            content.Grid(column: 1)
        ) with { ColumnSpacing = 4 };

        if (_options.ListItem is not null)
            element = _options.ListItem(element);

        AddToParent(element);
    }

    /// <summary>
    /// If there are accumulated inlines not yet flushed into a paragraph element,
    /// flush them now. This handles tight lists where md4c suppresses P blocks.
    /// </summary>
    private void FlushPendingInlines(BlockFrame frame)
    {
        if (_inlines.Count > 0)
        {
            var inlines = _inlines.ToArray();
            _inlines.Clear();
            frame.Children.Add(Selectable(PlainText(inlines), MakeRichText(inlines)));
        }
    }

    private void LeaveCodeBlock()
    {
        var frame = _blockStack.Pop();
        string code = _codeAccum?.ToString().TrimEnd('\n') ?? "";
        string? lang = _codeBlockLang;
        _codeAccum = null;
        _codeBlockLang = null;

        Element element;
        if (_options.CodeBlock is not null)
        {
            element = _options.CodeBlock(code, lang);
        }
        else
        {
            element = Border(Selectable(code,
                RichTextBlock("") with
                {
                    Paragraphs = [new RichTextParagraph([
                        new RichTextRun(code) { FontFamily = _options.CodeFontFamily }
                    ])],
                    IsTextSelectionEnabled = _options.TextSelection is null,
                    TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap,
                })
            )
            .Background(Theme.CardBackground)
            .WithBorder(Theme.CardStroke, 1)
            .Padding(12)
            .CornerRadius(4);
        }

        AddToParent(element);
    }

    private void LeaveHtmlBlock()
    {
        var frame = _blockStack.Pop();
        string html = _htmlAccum?.ToString() ?? "";
        _htmlAccum = null;

        Element element;
        if (_options.HtmlBlock is not null)
            element = _options.HtmlBlock(html);
        else
            element = TextBlock(html).Foreground("#888888");

        AddToParent(element);
    }

    private void LeaveThematicBreak()
    {
        Element element;
        if (_options.ThematicBreak is not null)
            element = _options.ThematicBreak();
        else
            element = Border(VStack()).Height(1).Background("#CCCCCC").Margin(0, 4, 0, 4);

        AddToParent(element);
    }

    private void LeaveTable()
    {
        var frame = _blockStack.Pop();
        var aligns = _tableAligns ?? Array.Empty<MarkdownAlign>();

        if (_options.Table is not null)
        {
            // Pass rows (as children of Thead/Tbody frames) and alignments.
            var rows = frame.Children.ToArray();
            var element = _options.Table(rows, aligns);
            AddToParent(element);
            return;
        }

        // Build a Grid.
        int colCount = _tableColCount;
        int rowCount = _tableRowIndex;
        if (colCount == 0 || rowCount == 0)
        {
            AddToParent(VStack());
            return;
        }

        var columns = Enumerable.Repeat(Microsoft.UI.Reactor.GridSize.Star(), colCount).ToArray();
        var rows2 = Enumerable.Repeat(Microsoft.UI.Reactor.GridSize.Auto, rowCount).ToArray();
        var cells = _tableAllCells.ToArray();

        var grid = Grid(columns, rows2, cells);

        AddToParent(grid);
    }

    private void LeaveTableSection()
    {
        var frame = _blockStack.Pop();
        // Thead/Tbody are passthrough — rows are already added to tableAllCells.
        if (_options.TextSelection is not null && _blockStack.Count > 0)
            _blockStack.Peek().Children.AddRange(frame.Children);
    }

    private void LeaveTableRow()
    {
        var frame = _blockStack.Pop();
        if (_options.TextSelection is not null && _tableAllCells.LastOrDefault() is MarkdownSelectionElement last)
        {
            _tableAllCells[^1] = last with { SeparatorAfter = "\n" };
            if (frame.Children.LastOrDefault() is MarkdownSelectionElement rowLast)
                frame.Children[^1] = rowLast with { SeparatorAfter = "\n" };
            var columns = Enumerable.Repeat(Microsoft.UI.Reactor.GridSize.Star(), _tableColCount).ToArray();
            _blockStack.Peek().Children.Add(Grid(columns, [], frame.Children.ToArray()));
        }
        _tableRowIndex++;
        _tableCellIndex = 0;
    }

    private void LeaveTableCell(MarkdownBlockType type, object? detail)
    {
        var frame = _blockStack.Pop();
        var inlines = _inlines.ToArray();
        _inlines.Clear();

        bool isHeader = type == MarkdownBlockType.Th;
        var align = detail is MarkdownBlockTdDetail td ? td.Align : MarkdownAlign.Default;

        // Store alignment from header cells.
        if (isHeader && _tableAligns is not null && _tableCellIndex < _tableAligns.Length)
            _tableAligns[_tableCellIndex] = align;

        // Make header text bold.
        if (isHeader)
        {
            for (int i = 0; i < inlines.Length; i++)
            {
                if (inlines[i] is RichTextRun run)
                    inlines[i] = run with { IsBold = true };
            }
        }

        Element cell = MakeRichText(inlines);

        // Apply alignment.
        cell = align switch
        {
            MarkdownAlign.Center => cell.HAlign(HorizontalAlignment.Center),
            MarkdownAlign.Right => cell.HAlign(HorizontalAlignment.Right),
            _ => cell.HAlign(HorizontalAlignment.Left),
        };

        // Apply padding directly on the cell — RichTextBlockDescriptor now
        // wires the standard Element.Padding modifier through to
        // Microsoft.UI.Xaml.Controls.RichTextBlock.Padding, so no extra Border
        // layer is needed (which would change the layout-bounds shape).
        var pad = _options.TableCellPadding;
        cell = cell.Padding(pad.Left, pad.Top, pad.Right, pad.Bottom);

        // Header row gets a theme-aware background (default Theme.SubtleFill).
        if (isHeader && _options.TableHeaderBackground is { } headerBg)
            cell = cell.Background(headerBg);

        cell = Selectable(PlainText(inlines), cell, "\t")
            .Grid(row: _tableRowIndex, column: _tableCellIndex);
        _tableAllCells.Add(cell);
        if (_options.TextSelection is not null && _blockStack.Count > 0)
            _blockStack.Peek().Children.Add(cell.Grid(row: 0, column: _tableCellIndex));
        _tableCellIndex++;
    }

    // ── Span callbacks ───────────────────────────────────────────────────

    private Element Selectable(string text, Element content, string separator = "\n") =>
        _options.TextSelection is null ? content :
            content is MarkdownSelectionElement { Role: SelectionRole.Surface } surface
                ? surface : MarkdownTextSelection.Surface(text, content, separator);

    private static string PlainText(IEnumerable<RichTextInline> inlines)
    {
        var text = new StringBuilder();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case RichTextRun run: text.Append(run.Text); break;
                case RichTextHyperlink link: text.Append(link.Text); break;
                case RichTextLineBreak: text.Append('\n'); break;
                case RichTextInlineUIContainer { Child: MarkdownSelectionElement surface }
                    when surface.Role == SelectionRole.Surface:
                    text.Append(surface.Text);
                    break;
            }
        }
        return text.ToString();
    }

    private int OnEnterSpan(MarkdownSpanType type, object? detail)
    {
        switch (type)
        {
            case MarkdownSpanType.Strong:
                _boldDepth++;
                break;
            case MarkdownSpanType.Em:
                _italicDepth++;
                break;
            case MarkdownSpanType.Code:
                _isCode = true;
                break;
            case MarkdownSpanType.Del:
                _isStrikethrough = true;
                break;
            case MarkdownSpanType.A:
                if (HasCustomLink)
                {
                    // Image alt text and nested autolinks belong to the outer label.
                    if (_customImageDepth > 0) break;
                    if (++_customLinkDepth > 1) break;
                }
                if (detail is MarkdownSpanADetail a && a.Href.Text is not null)
                {
                    Uri.TryCreate(a.Href.Text, UriKind.RelativeOrAbsolute, out var uri);
                    _linkUri = IsSafeUri(uri) ? uri : null;
                }
                _linkInlineStart = _inlines.Count;
                _linkImageAlt?.Clear();
                break;
            case MarkdownSpanType.Img:
                if (HasCustomLink && ++_customImageDepth > 1) break;
                _insideImage = true;
                _imageAlt = new StringBuilder();
                if (_linkUri is not null && HasCustomLink)
                    _imageAltPlain = new StringBuilder();
                if (detail is MarkdownSpanImgDetail img && img.Src.Text is not null)
                {
                    Uri.TryCreate(img.Src.Text, UriKind.RelativeOrAbsolute, out var imgUri);
                    _imageSrc = IsSafeUri(imgUri) ? imgUri : null;
                }
                break;
        }
        return 0;
    }

    private int OnLeaveSpan(MarkdownSpanType type, object? detail)
    {
        switch (type)
        {
            case MarkdownSpanType.Strong:
                _boldDepth = Math.Max(0, _boldDepth - 1);
                break;
            case MarkdownSpanType.Em:
                _italicDepth = Math.Max(0, _italicDepth - 1);
                break;
            case MarkdownSpanType.Code:
                _isCode = false;
                break;
            case MarkdownSpanType.Del:
                _isStrikethrough = false;
                break;
            case MarkdownSpanType.A:
                if (HasCustomLink)
                {
                    if (_customImageDepth > 0) break;
                    if (--_customLinkDepth > 0) break;
                }
                LeaveLink();
                break;
            case MarkdownSpanType.Img:
                if (HasCustomLink && --_customImageDepth > 0) break;
                LeaveImage();
                break;
        }
        return 0;
    }

    private static bool IsSafeUri(Uri? uri)
    {
        // SECURITY (TASK-047): require an absolute URI with a known-safe
        // scheme. The previous "all relative URIs are safe" branch let
        // `slack:`, `vscode:`, `intent:` (parsed by .NET as relative) bypass
        // the allowlist. Relative URIs should be resolved by the caller
        // against a known base before they reach this layer.
        if (uri is null) return false;
        if (!uri.IsAbsoluteUri) return false;
        var scheme = uri.Scheme;
        return scheme is "http" or "https" or "mailto";
    }

    private void LeaveLink()
    {
        if (_linkUri is null)
        {
            _linkUri = null;
            return;
        }

        var labelInlines = _inlines.GetRange(_linkInlineStart, _inlines.Count - _linkInlineStart).ToArray();
        if (_options.LinkBuilder is { } buildLink)
        {
            var link = new MarkdownLink
            {
                Text = LinkPlainText(labelInlines),
                Label = labelInlines.Length == 0 ? null : MakeLinkLabel(labelInlines),
                Uri = _linkUri,
            };
            var content = buildLink(link)
                ?? throw new InvalidOperationException("MarkdownOptions.LinkBuilder must return a non-null Element.");
            var selectable = Selectable(link.Text, content, "");
            ReplaceLinkInlines(selectable is MarkdownSelectionElement { Role: SelectionRole.Surface } surface
                ? surface with { IsLink = true } : selectable);
            return;
        }

        // Flatten all inlines accumulated since the link opened into plain text.
        var sb = new StringBuilder();
        foreach (var inline in labelInlines)
        {
            if (inline is RichTextRun run)
                sb.Append(run.Text);
        }

        // Remove the inlines that were part of the link.
        if (_linkInlineStart < _inlines.Count)
            _inlines.RemoveRange(_linkInlineStart, _inlines.Count - _linkInlineStart);

        // Add the hyperlink inline.
        _inlines.Add(new RichTextHyperlink(sb.ToString(), _linkUri));
        _linkUri = null;
    }

    private void ReplaceLinkInlines(Element element)
    {
        _inlines.RemoveRange(_linkInlineStart, _inlines.Count - _linkInlineStart);
        _inlines.Add(new RichTextInlineUIContainer { Child = element });
        _linkImageAlt?.Clear();
        _linkUri = null;
    }

    private string LinkPlainText(RichTextInline[] labelInlines)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < labelInlines.Length; i++)
        {
            switch (labelInlines[i])
            {
                case RichTextRun run:
                    sb.Append(run.Text);
                    break;
                case RichTextLineBreak:
                    sb.Append(' ');
                    break;
                case RichTextInlineUIContainer when _linkImageAlt is not null
                    && _linkImageAlt.TryGetValue(_linkInlineStart + i, out var alt):
                    sb.Append(alt);
                    break;
            }
        }
        return sb.ToString();
    }

    private RichTextBlockElement MakeLinkLabel(RichTextInline[] inlines)
    {
        var frame = _blockStack.Peek();
        double? fontSize = frame.Type == MarkdownBlockType.H
            ? HeadingFontSize(frame.Detail is MarkdownBlockHDetail heading ? heading.Level : 1)
            : null;
        if (fontSize.HasValue || frame.Type == MarkdownBlockType.Th)
        {
            for (int i = 0; i < inlines.Length; i++)
            {
                if (inlines[i] is RichTextRun run)
                    inlines[i] = run with { IsBold = true };
            }
        }
        return MakeRichText(inlines, fontSize);
    }

    private void LeaveImage()
    {
        _insideImage = false;
        string alt = _imageAlt?.ToString() ?? "";
        _imageAlt = null;
        string plainAlt = _imageAltPlain?.ToString() ?? alt;
        _imageAltPlain = null;

        if (_imageSrc is not null)
        {
            Element img;
            if (_options.Image is not null)
                img = _options.Image(alt, _imageSrc);
            else
                img = Image(_imageSrc.ToString());

            if (_linkUri is not null && HasCustomLink)
            {
                (_linkImageAlt ??= new())[_inlines.Count] = plainAlt;
                _inlines.Add(new RichTextInlineUIContainer { Child = img });
            }
            else if (_blockStack.Count > 0)
                _blockStack.Peek().Children.Add(img);
        }
        _imageSrc = null;
    }

    // ── Text callback ────────────────────────────────────────────────────

    private int OnText(MarkdownTextType type, ReadOnlySpan<char> text)
    {
        // Code block accumulation.
        if (_codeAccum is not null)
        {
            _codeAccum.Append(text);
            return 0;
        }

        // HTML block accumulation.
        if (_htmlAccum is not null)
        {
            _htmlAccum.Append(text);
            return 0;
        }

        // Inside image — accumulate alt text.
        if (_insideImage)
        {
            _imageAlt?.Append(text);
            if (_imageAltPlain is not null)
            {
                switch (type)
                {
                    case MarkdownTextType.SoftBr:
                    case MarkdownTextType.Br:
                        _imageAltPlain.Append(' ');
                        break;
                    case MarkdownTextType.Entity:
                        _imageAltPlain.Append(DecodeEntity(text.ToString()));
                        break;
                    case MarkdownTextType.NullChar:
                        _imageAltPlain.Append('\uFFFD');
                        break;
                    default:
                        _imageAltPlain.Append(text);
                        break;
                }
            }
            return 0;
        }

        switch (type)
        {
            case MarkdownTextType.Normal:
            case MarkdownTextType.Code:
                AddInlineRun(text.ToString());
                break;

            case MarkdownTextType.SoftBr:
                _inlines.Add(new RichTextRun(" "));
                break;

            case MarkdownTextType.Br:
                _inlines.Add(new RichTextLineBreak());
                break;

            case MarkdownTextType.Entity:
                AddEntityText(text.ToString());
                break;

            case MarkdownTextType.NullChar:
                _inlines.Add(new RichTextRun("\uFFFD"));
                break;

            case MarkdownTextType.Html:
                // Inline HTML — pass through as text.
                _inlines.Add(new RichTextRun(text.ToString()));
                break;
        }

        return 0;
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private void AddInlineRun(string text)
    {
        _inlines.Add(new RichTextRun(text)
        {
            IsBold = _boldDepth > 0,
            IsItalic = _italicDepth > 0,
            IsStrikethrough = _isStrikethrough,
            FontFamily = _isCode ? _options.CodeFontFamily : null,
        });
    }

    private void AddEntityText(string entityStr) => AddInlineRun(DecodeEntity(entityStr));

    private static string DecodeEntity(string entityStr)
    {
        if (entityStr.Length > 3 && entityStr[1] == '#')
            return DecodeNumericReference(entityStr);
        var entity = Md4cEntity.EntityLookup(entityStr);
        if (entity is null)
            return entityStr; // Unknown entity — pass through verbatim.
        var decoded = char.ConvertFromUtf32((int)entity.Value.Codepoint0);
        return entity.Value.Codepoint1 != 0
            ? decoded + char.ConvertFromUtf32((int)entity.Value.Codepoint1)
            : decoded;
    }

    // md4c reports "&#123;" / "&#x7B;" as entity text that the renderer decodes.
    // Per CommonMark, 0, surrogates and out-of-range code points become U+FFFD.
    private static string DecodeNumericReference(string reference)
    {
        bool hex = reference[2] is 'x' or 'X';
        uint codepoint = 0;
        for (int i = hex ? 3 : 2; i < reference.Length - 1; i++)
        {
            char c = reference[i];
            uint digit = hex && !char.IsAsciiDigit(c) ? (uint)(char.ToLowerInvariant(c) - 'a' + 10) : (uint)(c - '0');
            codepoint = (hex ? 16u : 10u) * codepoint + digit;
            if (codepoint > 0x10FFFF)
                break;
        }
        if (codepoint == 0 || codepoint > 0x10FFFF || codepoint is >= 0xD800 and <= 0xDFFF)
            codepoint = 0xFFFD;
        return char.ConvertFromUtf32((int)codepoint);
    }

    private RichTextBlockElement MakeRichText(RichTextInline[] inlines, double? fontSize = null)
    {
        return RichTextBlock("") with
        {
            Paragraphs = [new RichTextParagraph(inlines)],
            FontSize = fontSize,
            IsTextSelectionEnabled = _options.TextSelection is null,
        };
    }

    private void AddToParent(Element element)
    {
        if (_blockStack.Count > 0)
            _blockStack.Peek().Children.Add(element);
        else
            _result = element; // Top-level, shouldn't normally happen.
    }
}
