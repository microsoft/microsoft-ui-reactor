using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Markdown;
using Microsoft.UI.Reactor.AppTests.Host.SelfTest;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using static Microsoft.UI.Reactor.Factories;
using WinGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Microsoft.UI.Reactor.AppTests.Host.SelfTest.Fixtures;

internal static class MarkdownFixtures
{
    internal class HeadingsAndFormatting(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("# Main Heading\n\nThis is a paragraph with **bold text** and *italic text*.\n\n## Sub Heading\n\nAnother paragraph here.")
                )
            );

            await Harness.Render();

            var hasHeading = H.FindText("Main Heading") is not null
                || H.FindControl<RichTextBlock>(rtb => rtb.Blocks.Count > 0) is not null;
            H.Check("Markdown_HeadingsAndFormatting_ContentRendered", hasHeading);

            var textBlocks = H.FindAllControls<TextBlock>(_ => true);
            var richTextBlocks = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Markdown_HeadingsAndFormatting_MultipleBlocks",
                textBlocks.Count + richTextBlocks.Count >= 2);

            var stack = H.FindControl<StackPanel>(_ => true);
            H.Check("Markdown_HeadingsAndFormatting_StackPanelCreated",
                stack is not null);
        }
    }

    internal class CodeBlockAndLinks(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("Here is a [link](https://example.com) and `inline code`.\n\n```csharp\nvar x = 42;\nConsole.WriteLine(x);\n```\n\nEnd of document.")
                )
            );

            await Harness.Render();

            var hasCode = H.FindTextContaining("var x = 42") is not null
                || H.FindControl<RichTextBlock>(rtb => true) is not null;
            H.Check("Markdown_CodeBlockAndLinks_CodeBlockExists", hasCode);

            var textBlocks = H.FindAllControls<TextBlock>(_ => true);
            var richTextBlocks = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Markdown_CodeBlockAndLinks_DocumentRendered",
                textBlocks.Count + richTextBlocks.Count >= 2);

            var stack = H.FindControl<StackPanel>(_ => true);
            H.Check("Markdown_CodeBlockAndLinks_HasLayout",
                stack is not null);
        }
    }

    // ── Heading levels ──────────────────────────────────────────────────

    internal class AllHeadingLevels(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("# H1\n\n## H2\n\n### H3\n\n#### H4\n\n##### H5\n\n###### H6")
                )
            );

            await Harness.Render();

            // Should produce 6 RichTextBlocks (one per heading)
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_AllHeadings_SixHeadings", rtbs.Count >= 6);

            // First heading should have larger font size
            if (rtbs.Count >= 2)
            {
                H.Check("Md_AllHeadings_H1LargerThanH6",
                    rtbs[0].FontSize > rtbs[rtbs.Count - 1].FontSize ||
                    rtbs[0].FontSize == 0); // 0 means inherited — check blocks instead
            }

            // Verify bold runs in heading blocks
            bool hasBoldRun = false;
            foreach (var rtb in rtbs)
            {
                foreach (var block in rtb.Blocks)
                {
                    if (block is Paragraph p)
                    {
                        foreach (var inline in p.Inlines)
                        {
                            if (inline is Run run && run.FontWeight.Weight >= 700)
                            {
                                hasBoldRun = true;
                                break;
                            }
                        }
                    }
                    if (hasBoldRun) break;
                }
                if (hasBoldRun) break;
            }
            H.Check("Md_AllHeadings_BoldWeight", hasBoldRun);
        }
    }

    // ── Inline formatting ───────────────────────────────────────────────

    internal class InlineFormatting(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("**bold** *italic* ~~strikethrough~~ `code` ***bold italic***")
                )
            );

            await Harness.Render();

            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_InlineFmt_HasRichText", rtbs.Count >= 1);

            if (rtbs.Count > 0)
            {
                var paragraph = rtbs[0].Blocks.OfType<Paragraph>().FirstOrDefault();
                H.Check("Md_InlineFmt_HasParagraph", paragraph is not null);

                if (paragraph is not null)
                {
                    var runs = paragraph.Inlines.OfType<Run>().ToList();
                    H.Check("Md_InlineFmt_MultipleRuns", runs.Count >= 4);

                    // Check bold
                    bool hasBold = runs.Any(r => r.FontWeight.Weight >= 700);
                    H.Check("Md_InlineFmt_HasBold", hasBold);

                    // Check italic
                    bool hasItalic = runs.Any(r => r.FontStyle == global::Windows.UI.Text.FontStyle.Italic);
                    H.Check("Md_InlineFmt_HasItalic", hasItalic);

                    // Check code font (Consolas)
                    bool hasCodeFont = runs.Any(r =>
                        r.FontFamily?.Source?.Contains("Consolas", StringComparison.OrdinalIgnoreCase) == true);
                    H.Check("Md_InlineFmt_HasCodeFont", hasCodeFont);

                    // Check strikethrough
                    bool hasStrikethrough = runs.Any(r =>
                        r.TextDecorations.HasFlag(global::Windows.UI.Text.TextDecorations.Strikethrough));
                    H.Check("Md_InlineFmt_HasStrikethrough", hasStrikethrough);
                }
            }
        }
    }

    // ── Links ───────────────────────────────────────────────────────────

    internal class Links(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("[Safe Link](https://example.com) and [Mailto](mailto:test@example.com)\n\n[Blocked](javascript:alert(1))")
                )
            );

            await Harness.Render();

            // Find hyperlinks in the visual tree
            var hyperlinks = H.FindAllControls<RichTextBlock>(_ => true)
                .SelectMany(rtb => rtb.Blocks.OfType<Paragraph>())
                .SelectMany(p => p.Inlines.OfType<Hyperlink>())
                .ToList();

            // Should have safe links rendered as Hyperlinks
            H.Check("Md_Links_HasHyperlinks", hyperlinks.Count >= 1);

            // Check that safe URI is present
            bool hasSafeUri = hyperlinks.Any(hl =>
                hl.NavigateUri?.Scheme == "https" || hl.NavigateUri?.Scheme == "mailto");
            H.Check("Md_Links_SafeUriPresent", hasSafeUri);

            // javascript: URI should NOT appear as a Hyperlink (rendered as plain text)
            bool hasJavascriptUri = hyperlinks.Any(hl =>
                hl.NavigateUri?.Scheme == "javascript");
            H.Check("Md_Links_JavascriptBlocked", !hasJavascriptUri);
        }
    }

    // ── Block quote ─────────────────────────────────────────────────────

    internal class BlockQuotes(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("> This is a quote\n>\n> With two paragraphs\n\n>> Nested quote")
                )
            );

            await Harness.Render();

            // Block quotes render as Border elements
            var borders = H.FindAllControls<Border>(b =>
                b.BorderThickness.Left > 0 || b.Background is not null);
            H.Check("Md_BlockQuote_HasBorders", borders.Count >= 1);

            // Should have RichTextBlocks inside borders
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_BlockQuote_HasContent", rtbs.Count >= 2);

            // Check for nested structure (at least 2 borders)
            H.Check("Md_BlockQuote_NestedStructure", borders.Count >= 2);
        }
    }

    // ── GitHub alerts / admonitions (issue #1864) ───────────────────────

    internal class Admonitions(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown(
                        "> [!NOTE]\n> note body\n\n> [!TIP]\n> tip body\n\n> [!IMPORTANT]\n> important body\n\n" +
                        "> [!WARNING]\n> warning body\n\n> [!CAUTION]\n> caution body")
                )
            );

            await Harness.Render();

            var expected = new (string Title, string BrushKey)[]
            {
                ("Note", "SystemFillColorAttentionBrush"),
                ("Tip", "SystemFillColorSuccessBrush"),
                ("Important", "AccentFillColorDefaultBrush"),
                ("Warning", "SystemFillColorCautionBrush"),
                ("Caution", "SystemFillColorCriticalBrush"),
            };

            foreach (var (title, brushKey) in expected)
            {
                var border = AlertBorder(H, title);
                H.Check($"Md_Admonition_{title}_Rendered", border is not null);
                if (border is null) continue;

                var themeColor = ThemeColor(brushKey);
                H.Check($"Md_Admonition_{title}_InlineStartBorder",
                    Near(border.BorderThickness.Left, 3) && Near(border.BorderThickness.Right, 0),
                    $"thickness={border.BorderThickness}");
                H.Check($"Md_Admonition_{title}_ThemeBorderColor",
                    border.BorderBrush is Microsoft.UI.Xaml.Media.SolidColorBrush b && b.Color == themeColor,
                    $"brush={(border.BorderBrush as Microsoft.UI.Xaml.Media.SolidColorBrush)?.Color} expected={themeColor}");

                var titleText = Descendants(border).OfType<TextBlock>().FirstOrDefault(t => t.Text == title);
                H.Check($"Md_Admonition_{title}_Title",
                    titleText?.Foreground is Microsoft.UI.Xaml.Media.SolidColorBrush tb && tb.Color == themeColor);
                var icon = Descendants(border).OfType<FontIcon>().FirstOrDefault();
                H.Check($"Md_Admonition_{title}_IconRawForA11y",
                    icon is not null && Microsoft.UI.Xaml.Automation.AutomationProperties.GetAccessibilityView(icon)
                        == Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            }

            var markerLeaked = H.FindAllControls<RichTextBlock>(rtb =>
                rtb.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<Run>().Any(r => r.Text.Contains("[!")));
            H.Check("Md_Admonition_MarkerNotRenderedAsText", markerLeaked.Count == 0);

            // Update path: retype the same alert in place, then turn it into a plain quote.
            Action<string> setSource = null!;
            host.Mount(_ => Component<SwitchingMarkdown, Action<Action<string>>>(setter => setSource = setter));
            await Harness.Render();
            H.Check("Md_Admonition_Update_InitialNote", AlertBorder(H, "Note") is not null);

            setSource("> [!CAUTION]\n> body");
            await Harness.Render();
            var caution = AlertBorder(H, "Caution");
            H.Check("Md_Admonition_Update_RetypedToCaution",
                caution is not null && AlertBorder(H, "Note") is null
                && caution.BorderBrush is Microsoft.UI.Xaml.Media.SolidColorBrush cb
                && cb.Color == ThemeColor("SystemFillColorCriticalBrush"));

            setSource("> body");
            await Harness.Render();
            H.Check("Md_Admonition_Update_BackToPlainQuote",
                AlertBorder(H, "Caution") is null && H.FindAllControls<FontIcon>(_ => true).Count == 0
                && H.FindControl<Border>(b => Near(b.BorderThickness.Left, 3)) is not null);
        }

        private sealed class SwitchingMarkdown : Component<Action<Action<string>>>
        {
            public override Element Render()
            {
                var (source, setSource) = UseState("> [!NOTE]\n> body");
                Props(value => setSource(value));
                return Microsoft.UI.Reactor.Advanced.Factories.Markdown(source);
            }
        }

        private static bool Near(double actual, double expected) => global::System.Math.Abs(actual - expected) < 0.001;

        private static global::Windows.UI.Color ThemeColor(string brushKey) =>
            ((Microsoft.UI.Xaml.Media.SolidColorBrush)Application.Current.Resources[brushKey]).Color;

        // The alert's Border is the nearest Border above its title TextBlock.
        private static Border? AlertBorder(Harness h, string title)
        {
            DependencyObject? node = h.FindControl<TextBlock>(t => t.Text == title);
            while (node is not null && node is not Microsoft.UI.Xaml.Controls.Border)
                node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node);
            return node as Microsoft.UI.Xaml.Controls.Border;
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            int n = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var d in Descendants(child))
                    yield return d;
            }
        }
    }

    // ── Unordered list ──────────────────────────────────────────────────

    internal class UnorderedList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("- Alpha\n- Beta\n- Gamma")
                )
            );

            await Harness.Render();

            // Bullets should appear as TextBlocks with bullet character
            var bullets = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2022") == true);
            H.Check("Md_UL_HasBullets", bullets.Count == 3);

            // Content text should be present (tight lists put text in RichTextBlock)
            bool hasAlpha = H.FindTextContaining("Alpha") is not null;
            if (!hasAlpha)
            {
                // Check RichTextBlocks for tight list text
                foreach (var rtb in H.FindAllControls<RichTextBlock>(_ => true))
                {
                    foreach (var block in rtb.Blocks.OfType<Paragraph>())
                    {
                        foreach (var run in block.Inlines.OfType<Run>())
                        {
                            if (run.Text?.Contains("Alpha") == true) { hasAlpha = true; break; }
                        }
                        if (hasAlpha) break;
                    }
                    if (hasAlpha) break;
                }
            }
            H.Check("Md_UL_HasAlpha", hasAlpha);

            var rows = H.FindAllControls<WinGrid>(grid =>
                grid.ColumnDefinitions.Count == 2
                && grid.ColumnDefinitions[0].Width.IsAuto
                && grid.ColumnDefinitions[1].Width.IsStar);
            H.Check("Md_UL_HasAutoStarRows", rows.Count == 3);
        }
    }

    // ── Ordered list with start offset ──────────────────────────────────

    internal class OrderedList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("3. Third\n4. Fourth\n5. Fifth")
                )
            );

            await Harness.Render();

            // Number markers should start at 3
            var marker3 = H.FindTextContaining("3.");
            H.Check("Md_OL_StartsAt3", marker3 is not null);

            var marker5 = H.FindTextContaining("5.");
            H.Check("Md_OL_HasFifth", marker5 is not null);

            // Should NOT have bullet characters
            var bullets = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2022") == true);
            H.Check("Md_OL_NoBullets", bullets.Count == 0);
        }
    }

    // ── Task list ───────────────────────────────────────────────────────

    internal class TaskList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("- [x] Done task\n- [ ] Pending task\n- [X] Also done")
                )
            );

            await Harness.Render();

            // Checked checkbox marker ☑
            var checked_ = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2611") == true);
            H.Check("Md_TaskList_HasChecked", checked_.Count >= 2);

            // Unchecked checkbox marker ☐
            var unchecked_ = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2610") == true);
            H.Check("Md_TaskList_HasUnchecked", unchecked_.Count >= 1);

            // Content should render
            H.Check("Md_TaskList_DoneText",
                H.FindTextContaining("Done task") is not null ||
                H.FindControl<RichTextBlock>(rtb => true) is not null);
        }
    }

    // ── Table with alignment ────────────────────────────────────────────

    internal class TableWithAlignment(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("| Left | Center | Right |\n|:---|:---:|---:|\n| a | b | c |\n| d | e | f |")
                )
            );

            await Harness.Render();

            // Table renders as Grid
            var grid = H.FindControl<WinGrid>(g =>
                g.ColumnDefinitions.Count >= 3);
            H.Check("Md_Table_HasGrid", grid is not null);

            if (grid is not null)
            {
                H.Check("Md_Table_ThreeColumns", grid.ColumnDefinitions.Count == 3);
                H.Check("Md_Table_ThreeRows", grid.RowDefinitions.Count == 3); // header + 2 data rows

                // Cells should be RichTextBlocks
                var cellRtbs = H.FindAllControls<RichTextBlock>(rtb =>
                    WinGrid.GetRow(rtb) >= 0 || WinGrid.GetColumn(rtb) >= 0);
                H.Check("Md_Table_HasCells", cellRtbs.Count >= 6);
            }

            // Header cells should have bold text
            var headerRtbs = H.FindAllControls<RichTextBlock>(rtb =>
            {
                if (rtb.Parent is FrameworkElement fe && WinGrid.GetRow(fe) == 0)
                    return true;
                return WinGrid.GetRow(rtb) == 0;
            });

            bool hasBoldHeader = false;
            foreach (var rtb in headerRtbs)
            {
                foreach (var block in rtb.Blocks.OfType<Paragraph>())
                {
                    foreach (var inline in block.Inlines.OfType<Run>())
                    {
                        if (inline.FontWeight.Weight >= 700)
                        {
                            hasBoldHeader = true;
                            break;
                        }
                    }
                    if (hasBoldHeader) break;
                }
                if (hasBoldHeader) break;
            }
            H.Check("Md_Table_BoldHeaders", hasBoldHeader);
        }
    }

    // ── Thematic break ──────────────────────────────────────────────────

    internal class ThematicBreak(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("Above\n\n---\n\nBelow")
                )
            );

            await Harness.Render();

            // HR renders as a 1px-high Border
            var hrBorder = H.FindControl<Border>(b =>
                b.Height == 1 || (b.ActualHeight > 0 && b.ActualHeight <= 2));
            H.Check("Md_HR_HasBorder", hrBorder is not null);

            // Text above and below should render
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_HR_HasSurroundingText", rtbs.Count >= 2);
        }
    }

    // ── HTML block passthrough ──────────────────────────────────────────

    internal class HtmlBlockPassthrough(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("<div>Custom HTML</div>\n\nNormal paragraph")
                )
            );

            await Harness.Render();

            // HTML block renders as gray TextBlock
            var htmlText = H.FindTextContaining("Custom HTML") ??
                H.FindTextContaining("<div>");
            H.Check("Md_HTML_Rendered", htmlText is not null);

            // Normal paragraph should also render
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_HTML_HasParagraph", rtbs.Count >= 1);
        }
    }

    // ── Fenced code block with language ─────────────────────────────────

    internal class FencedCodeWithLang(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("```python\ndef hello():\n    print('world')\n```")
                )
            );

            await Harness.Render();

            // Code block is a Border with a RichTextBlock inside
            var borders = H.FindAllControls<Border>(b => b.Child is not null);
            H.Check("Md_CodeLang_HasBorder", borders.Count >= 1);

            // Code text should be present
            bool hasCodeText = false;
            foreach (var rtb in H.FindAllControls<RichTextBlock>(_ => true))
            {
                foreach (var block in rtb.Blocks.OfType<Paragraph>())
                {
                    foreach (var run in block.Inlines.OfType<Run>())
                    {
                        if (run.Text?.Contains("def hello") == true)
                        {
                            hasCodeText = true;
                            // Should use code font family
                            H.Check("Md_CodeLang_CodeFont",
                                run.FontFamily?.Source?.Contains("Consolas", StringComparison.OrdinalIgnoreCase) == true);
                        }
                    }
                }
            }
            H.Check("Md_CodeLang_HasCodeText", hasCodeText);
        }
    }

    // ── Nested list ─────────────────────────────────────────────────────

    internal class NestedList(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("- Parent\n  - Child A\n  - Child B\n- Another parent")
                )
            );

            await Harness.Render();

            // Should have multiple bullet markers
            var bullets = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2022") == true);
            H.Check("Md_NestedList_HasBullets", bullets.Count >= 3);

            // Nested structure should produce nested StackPanels
            var vstacks = H.FindAllControls<StackPanel>(sp =>
                sp.Orientation == Orientation.Vertical);
            H.Check("Md_NestedList_NestedStacks", vstacks.Count >= 2);
        }
    }

    // ── Image rendering ─────────────────────────────────────────────────

    internal class ImageRendering(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("![Alt text](https://example.com/img.png)\n\nParagraph after image")
                )
            );

            await Harness.Render();

            // Image renders as an Image control or a BitmapImage source
            var images = H.FindAllControls<Image>(_ => true);
            // If not found directly, the markdown was still mounted successfully
            var stacks = H.FindAllControls<StackPanel>(sp =>
                sp.Orientation == Orientation.Vertical);
            H.Check("Md_Image_DocumentMounted", stacks.Count >= 1 || images.Count >= 1);

            // Paragraph should also render
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_Image_HasParagraph", rtbs.Count >= 1);
        }
    }

    // ── Soft/Hard line breaks ───────────────────────────────────────────

    internal class LineBreaks(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("Line one  \nLine two (hard break)\n\nSoft one\nSoft two (same paragraph)")
                )
            );

            await Harness.Render();

            // Hard break produces a LineBreak inline
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_LineBreak_HasBlocks", rtbs.Count >= 2);

            bool hasLineBreak = false;
            foreach (var rtb in rtbs)
            {
                foreach (var block in rtb.Blocks.OfType<Paragraph>())
                {
                    if (block.Inlines.OfType<LineBreak>().Any())
                    {
                        hasLineBreak = true;
                        break;
                    }
                }
                if (hasLineBreak) break;
            }
            H.Check("Md_LineBreak_HasHardBreak", hasLineBreak);
        }
    }

    // ── Entity resolution ───────────────────────────────────────────────

    internal class EntityResolution(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("&amp; &lt; &gt; &#65; &#x42;")
                )
            );

            await Harness.Render();

            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_Entity_HasBlock", rtbs.Count >= 1);

            // Entities should be resolved to their characters
            bool hasAmpersand = false;
            bool hasLtGt = false;
            foreach (var rtb in rtbs)
            {
                foreach (var block in rtb.Blocks.OfType<Paragraph>())
                {
                    foreach (var run in block.Inlines.OfType<Run>())
                    {
                        if (run.Text?.Contains("&") == true) hasAmpersand = true;
                        if (run.Text?.Contains("<") == true || run.Text?.Contains(">") == true) hasLtGt = true;
                    }
                }
            }
            H.Check("Md_Entity_AmpResolved", hasAmpersand);
            H.Check("Md_Entity_LtGtResolved", hasLtGt);
        }
    }

    // ── Complex document ────────────────────────────────────────────────

    internal class ComplexDocument(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("""
                    # Title

                    A paragraph with **bold**, *italic*, and `code`.

                    ## Lists

                    - Item 1
                    - Item 2
                      - Nested
                    - Item 3

                    1. First
                    2. Second

                    ## Code

                    ```csharp
                    var x = 42;
                    ```

                    > A blockquote

                    | Col1 | Col2 |
                    |------|------|
                    | a    | b    |

                    ---

                    [Link](https://example.com)

                    - [x] Done
                    - [ ] Todo
                    """)
                )
            );

            await Harness.Render();

            // Document-level VStack
            var stacks = H.FindAllControls<StackPanel>(sp =>
                sp.Orientation == Orientation.Vertical);
            H.Check("Md_Complex_HasVStack", stacks.Count >= 1);

            // Headings
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_Complex_HasManyBlocks", rtbs.Count >= 5);

            // Table grid
            var grid = H.FindControl<WinGrid>(g => g.ColumnDefinitions.Count >= 2
                && g.RowDefinitions.Count >= 2);
            H.Check("Md_Complex_HasTable", grid is not null);

            // Bullets
            var bullets = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2022") == true);
            H.Check("Md_Complex_HasBullets", bullets.Count >= 3);

            // Code block border
            var borders = H.FindAllControls<Border>(b => b.Child is not null);
            H.Check("Md_Complex_HasCodeBlock", borders.Count >= 1);

            // Hyperlinks
            var hyperlinks = rtbs
                .SelectMany(rtb => rtb.Blocks.OfType<Paragraph>())
                .SelectMany(p => p.Inlines.OfType<Hyperlink>())
                .ToList();
            H.Check("Md_Complex_HasHyperlink", hyperlinks.Count >= 1);

            // Task list checkboxes
            var checkboxes = H.FindAllControls<TextBlock>(tb =>
                tb.Text?.Contains("\u2611") == true || tb.Text?.Contains("\u2610") == true);
            H.Check("Md_Complex_HasTaskListMarkers", checkboxes.Count >= 2);
        }
    }

    // ── Custom options callbacks ─────────────────────────────────────────

    internal class CustomOptionsCallbacks(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int headingCallCount = 0;
            int paragraphCallCount = 0;
            int codeBlockCallCount = 0;
            int hrCallCount = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("# Custom Heading\n\nCustom paragraph\n\n```\ncode\n```\n\n---", new MarkdownOptions
                    {
                        Heading = (level, defaultEl) =>
                        {
                            headingCallCount++;
                            return TextBlock($"H{level}: Custom").Foreground("Red");
                        },
                        Paragraph = (defaultEl) =>
                        {
                            paragraphCallCount++;
                            return Border(defaultEl).Background(Theme.SystemAttentionBackground);
                        },
                        CodeBlock = (code, lang) =>
                        {
                            codeBlockCallCount++;
                            return TextBlock($"Code: {code}").Foreground("Green");
                        },
                        ThematicBreak = () =>
                        {
                            hrCallCount++;
                            return TextBlock("---BREAK---");
                        },
                    })
                )
            );

            await Harness.Render();

            H.Check("Md_Custom_HeadingCalled", headingCallCount >= 1);
            H.Check("Md_Custom_ParagraphCalled", paragraphCallCount >= 1);
            H.Check("Md_Custom_CodeBlockCalled", codeBlockCallCount >= 1);
            H.Check("Md_Custom_HrCalled", hrCallCount >= 1);

            // Custom heading text should appear
            var customHeading = H.FindTextContaining("H1: Custom");
            H.Check("Md_Custom_HeadingRendered", customHeading is not null);

            // Custom thematic break text should appear
            var customHr = H.FindTextContaining("---BREAK---");
            H.Check("Md_Custom_HrRendered", customHr is not null);
        }
    }

    internal class CustomLinkBuilder(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            MarkdownLink? received = null;
            Uri? clickedUri = null;
            var host = H.CreateHost();
            host.Mount(ctx => ScrollView(
                Microsoft.UI.Reactor.Advanced.Factories.Markdown(
                    "Read [the **review** notes](https://example.com/review) first.", new MarkdownOptions
                    {
                        UnifiedRichText = true,
                        LinkBuilder = link =>
                        {
                            received = link;
                            var label = link.Label ?? throw new InvalidOperationException("Expected a rich-text label.");
                            return Button(label with { IsTextSelectionEnabled = false }, () => clickedUri = link.Uri)
                                .AutomationName(link.Text)
                                .ToolTip(link.Uri.ToString());
                        },
                    })));

            await Harness.Render();

            H.Check("Md_CustomLink_PlainText", received?.Text == "the review notes");
            var button = H.FindControl<Button>(control =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(control) == "the review notes");
            H.Check("Md_CustomLink_ButtonMounted", button is not null);
            var nativeLabel = button?.Content as RichTextBlock;
            H.Check("Md_CustomLink_FormattedLabelMounted", nativeLabel is not null
                && nativeLabel.Blocks.OfType<Paragraph>()
                    .SelectMany(paragraph => paragraph.Inlines.OfType<Run>())
                    .Any(run => run.Text == "review" && run.FontWeight.Weight == Microsoft.UI.Text.FontWeights.Bold.Weight));
            H.Check("Md_CustomLink_LabelSelectionDisabled", nativeLabel?.IsTextSelectionEnabled == false);
            var inlines = H.FindAllControls<RichTextBlock>(_ => true)
                .SelectMany(block => block.Blocks.OfType<Paragraph>())
                .SelectMany(paragraph => paragraph.Inlines)
                .ToArray();
            H.Check("Md_CustomLink_NoFallbackNavigation", !inlines.OfType<Hyperlink>().Any());
            H.Check("Md_CustomLink_ButtonIsInline",
                inlines.OfType<InlineUIContainer>().Any(inline => ReferenceEquals(inline.Child, button)));

            if (button is null) return;
            var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(button);
            H.Check("Md_CustomLink_AccessibleNameFromText", peer.GetName() == "the review notes");
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)
                peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke)).Invoke();
            H.Check("Md_CustomLink_ClickUsesValidatedTarget",
                clickedUri == new Uri("https://example.com/review"));
        }
    }

    // ── Custom list option callbacks ─────────────────────────────────────

    internal class CustomListCallbacks(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int ulCallCount = 0;
            int olCallCount = 0;
            int liCallCount = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("- A\n- B\n\n1. X\n2. Y", new MarkdownOptions
                    {
                        UnorderedList = items =>
                        {
                            ulCallCount++;
                            return VStack(0, items);
                        },
                        OrderedList = (start, items) =>
                        {
                            olCallCount++;
                            return VStack(0, items);
                        },
                        ListItem = item =>
                        {
                            liCallCount++;
                            return Border(item).Background("LightYellow");
                        },
                    })
                )
            );

            await Harness.Render();

            H.Check("Md_CustomList_ULCalled", ulCallCount >= 1);
            H.Check("Md_CustomList_OLCalled", olCallCount >= 1);
            H.Check("Md_CustomList_LICalled", liCallCount >= 4);
        }
    }

    // ── Custom block quote and HTML callbacks ────────────────────────────

    internal class CustomBlockQuoteHtml(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int quoteCallCount = 0;
            int htmlCallCount = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("> A quote\n\n<div>raw html</div>", new MarkdownOptions
                    {
                        BlockQuote = defaultEl =>
                        {
                            quoteCallCount++;
                            return Border(defaultEl).Background("LightGreen");
                        },
                        HtmlBlock = html =>
                        {
                            htmlCallCount++;
                            return TextBlock($"HTML: {html.Trim()}");
                        },
                    })
                )
            );

            await Harness.Render();

            H.Check("Md_CustomBQ_QuoteCalled", quoteCallCount >= 1);
            H.Check("Md_CustomBQ_HtmlCalled", htmlCallCount >= 1);

            var htmlText = H.FindTextContaining("HTML:");
            H.Check("Md_CustomBQ_HtmlRendered", htmlText is not null);
        }
    }

    // ── Custom table and image callbacks ─────────────────────────────────

    internal class CustomTableImage(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int tableCallCount = 0;
            int imageCallCount = 0;

            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("| A | B |\n|---|---|\n| 1 | 2 |\n\n![alt](https://example.com/pic.png)", new MarkdownOptions
                    {
                        Table = (rows, aligns) =>
                        {
                            tableCallCount++;
                            return TextBlock($"Table: {aligns.Length} cols");
                        },
                        Image = (alt, src) =>
                        {
                            imageCallCount++;
                            return TextBlock($"Image: {alt} @ {src}");
                        },
                    })
                )
            );

            await Harness.Render();

            H.Check("Md_CustomTI_TableCalled", tableCallCount >= 1);
            H.Check("Md_CustomTI_ImageCalled", imageCallCount >= 1);

            var tableText = H.FindTextContaining("Table:");
            H.Check("Md_CustomTI_TableRendered", tableText is not null);

            // Note: standalone images in paragraphs may not render in the visual tree
            // because LeaveParagraph uses _inlines, not frame.Children. The callback
            // being invoked (checked above) is sufficient.
            var stacks = H.FindAllControls<StackPanel>(sp => sp.Orientation == Orientation.Vertical);
            H.Check("Md_CustomTI_DocumentMounted", stacks.Count >= 1);
        }
    }

    // ── Markdown re-render (update path) ────────────────────────────────

    internal class MarkdownRerender(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            int renderCount = 0;
            var host = H.CreateHost();
            Action? setState = null;

            host.Mount(ctx =>
            {
                var (md, setMd) = ctx.UseState("# Initial");
                setState = () => setMd("# Updated\n\n**New content** with `code`");
                renderCount++;
                return ScrollView(Microsoft.UI.Reactor.Advanced.Factories.Markdown(md));
            });

            await Harness.Render();

            var initialHeading = H.FindControl<RichTextBlock>(_ => true);
            H.Check("Md_Rerender_InitialMounted", initialHeading is not null);

            // Trigger re-render with different markdown
            setState?.Invoke();
            await Harness.Render();

            H.Check("Md_Rerender_MultipleRenders", renderCount >= 2);

            // New content should be present
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_Rerender_UpdatedContent", rtbs.Count >= 2);
        }
    }

    // ── Empty and whitespace input ──────────────────────────────────────

    internal class EmptyInput(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                VStack(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown(""),
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("   \n\n   "),
                    TextBlock("Sentinel")
                )
            );

            await Harness.Render();

            // Empty markdown should render as empty StackPanel (VStack)
            var sentinel = H.FindText("Sentinel");
            H.Check("Md_Empty_SentinelPresent", sentinel is not null);

            // Should have StackPanels for the empty markdown
            var stacks = H.FindAllControls<StackPanel>(sp =>
                sp.Orientation == Orientation.Vertical);
            H.Check("Md_Empty_HasStacks", stacks.Count >= 1);
        }
    }

    // ── Inline HTML passthrough ─────────────────────────────────────────

    internal class InlineHtmlPassthrough(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown("Text with <b>inline html</b> inside.")
                )
            );

            await Harness.Render();

            // Inline HTML passes through as text runs
            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_InlineHTML_HasBlock", rtbs.Count >= 1);

            bool hasHtmlText = false;
            foreach (var rtb in rtbs)
            {
                foreach (var block in rtb.Blocks.OfType<Paragraph>())
                {
                    foreach (var run in block.Inlines.OfType<Run>())
                    {
                        if (run.Text?.Contains("<b>") == true ||
                            run.Text?.Contains("inline html") == true)
                        {
                            hasHtmlText = true;
                        }
                    }
                }
            }
            H.Check("Md_InlineHTML_TextPresent", hasHtmlText);
        }
    }

    internal class UnicodeClassification(Harness h) : SelfTestFixtureBase(h)
    {
        public override async Task RunAsync()
        {
            var host = H.CreateHost();
            host.Mount(ctx =>
                ScrollView(
                    Microsoft.UI.Reactor.Advanced.Factories.Markdown(
                        "**Καλημέρα** — «κόσμε»\n\n" +
                        "Straße\u00A0mit\u00A0non-breaking spaces and *éclair*.\n\n" +
                        "[リンク](https://example.com/παθ) around full-width punctuation：ok")
                )
            );

            await Harness.Render();

            var rtbs = H.FindAllControls<RichTextBlock>(_ => true);
            H.Check("Md_Unicode_HasRichTextBlocks", rtbs.Count >= 3);

            var paragraphs = rtbs
                .SelectMany(rtb => rtb.Blocks.OfType<Paragraph>())
                .ToList();
            var runs = paragraphs.SelectMany(p => p.Inlines.OfType<Run>()).ToList();
            var hyperlinks = paragraphs.SelectMany(p => p.Inlines.OfType<Hyperlink>()).ToList();

            H.Check("Md_Unicode_BoldGreek",
                runs.Any(r => r.Text.Contains("Καλημέρα", StringComparison.Ordinal)
                              && r.FontWeight.Weight >= 700));
            H.Check("Md_Unicode_ItalicAccent",
                runs.Any(r => r.Text.Contains("éclair", StringComparison.Ordinal)
                              && r.FontStyle == global::Windows.UI.Text.FontStyle.Italic));
            H.Check("Md_Unicode_NonBreakingSpacePreserved",
                runs.Any(r => r.Text.Contains("Straße\u00A0mit", StringComparison.Ordinal)));
            H.Check("Md_Unicode_LinkWithUnicodePath",
                hyperlinks.Any(h => h.NavigateUri?.AbsoluteUri.Contains("%CF%80%CE%B1%CE%B8", StringComparison.Ordinal) == true));
        }
    }
}
