using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Markdown;
using Microsoft.UI.Xaml;
using Xunit;
using static Microsoft.UI.Reactor.Factories;
using static Microsoft.UI.Reactor.Advanced.Factories;

namespace Microsoft.UI.Reactor.Tests;

public class MarkdownTextSelectionTests
{
    [Theory]
    [InlineData(0, 0, 24, "outer", 100, 24)]
    [InlineData(50, 50, 24, "outer", 100, 24)]
    [InlineData(0, 50, -24, "outer", 100, -24)]
    [InlineData(49.75, 50, 24, "outer", 100, 24)]
    [InlineData(0.5, 50, -24, "outer", 100, -24)]
    [InlineData(49.25, 50, 24, "inner", 49.25, 0.75)]
    [InlineData(0.75, 50, -24, "inner", 0.75, -0.75)]
    [InlineData(95, 100, 24, "inner", 95, 5)]
    [InlineData(5, 100, -24, "inner", 5, -5)]
    public void EdgeDrag_ClampsTheStepAtTheNearestMovableHost(double offset, double height, double delta,
        string expectedHost, double expectedOffset, double expectedAmount)
    {
        var requests = new List<(string, double, double)>();
        Assert.True(MarkdownSelectionHost.TryScrollAncestor(new[] { ("inner", offset, height), ("outer", 100d, 500d) },
            delta, (host, from, amount) => { requests.Add((host, from, amount)); return true; }));
        Assert.Equal((expectedHost, expectedOffset, expectedAmount), Assert.Single(requests));
    }

    [Fact]
    public void EdgeDrag_ContinuesAfterRejectedRequest_AndStopsAtFirstAcceptance()
    {
        var hosts = new[] { ("inner", 0d, 100d), ("timeline", 0d, 500d), ("outer", 0d, 1000d) };
        var requested = new List<string>();
        Assert.True(MarkdownSelectionHost.TryScrollAncestor(hosts, 24,
            (host, _, _) => { requested.Add(host); return host == "timeline"; }));
        Assert.Equal(new[] { "inner", "timeline" }, requested);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(-24)]
    public void EdgeDrag_AllAncestorsExhausted_DoesNotRequestScrolling(double delta)
    {
        Assert.False(MarkdownSelectionHost.TryScrollAncestor(new[] { ("inner", 0d, 0d) }, delta,
            (_, _, _) => throw new InvalidOperationException("Should not issue a scroll.")));
    }

    [Fact]
    public void EdgeDrag_InViewport_DoesNotReadOrScrollAncestors()
    {
        var hosts = Enumerable.Repeat(0, 1).Select<int, (int, double, double)>(
            _ => throw new InvalidOperationException("Should not inspect scroll owners."));
        Assert.False(MarkdownSelectionHost.TryScrollAncestor(hosts, 0,
            (_, _, _) => throw new InvalidOperationException("Should not issue a scroll.")));
    }

    [Theory]
    [InlineData(-121, -24)]
    [InlineData(-120, 0)]
    [InlineData(-12, 0)]
    [InlineData(0, 0)]
    [InlineData(60, 0)]
    [InlineData(120, 0)]
    [InlineData(121, 24)]
    public void DragScroll_UsesEnclosingViewportEdges(double y, double expected) =>
        Assert.Equal(expected, MarkdownSelectionHost.DragScrollDelta(
            new global::Windows.Foundation.Rect(0, -120, 400, 240),
            new global::Windows.Foundation.Point(100, y)));

    [Theory]
    [InlineData(0, 200, -1)]
    [InlineData(400, 0, 201)]
    public void DragScroll_EmptyViewportDoesNotScroll(double width, double height, double y) =>
        Assert.Equal(0, MarkdownSelectionHost.DragScrollDelta(
            new global::Windows.Foundation.Rect(0, 0, width, height),
            new global::Windows.Foundation.Point(100, y)));

    [Theory]
    [InlineData(global::Windows.System.VirtualKeyModifiers.None, 7)]
    [InlineData(global::Windows.System.VirtualKeyModifiers.Shift, 2)]
    [InlineData(global::Windows.System.VirtualKeyModifiers.Shift | global::Windows.System.VirtualKeyModifiers.Control, 2)]
    [InlineData(global::Windows.System.VirtualKeyModifiers.Control, 7)]
    public void PointerAnchor_UsesTheEventModifierSnapshot(global::Windows.System.VirtualKeyModifiers modifiers, int expected) =>
        Assert.Equal(expected, MarkdownSelectionHost.PointerAnchor(2, 7, modifiers));

    [Theory]
    [InlineData(Microsoft.UI.Input.PointerDeviceType.Mouse, true)]
    [InlineData(Microsoft.UI.Input.PointerDeviceType.Touch, false)]
    [InlineData(Microsoft.UI.Input.PointerDeviceType.Pen, false)]
    public void PointerSelection_LeavesTouchAndPenToNativePanning(
        Microsoft.UI.Input.PointerDeviceType device, bool expected) =>
        Assert.Equal(expected, MarkdownSelectionHost.IsMouseSelection(device));

    [Fact]
    public void ClickSequence_UsesInclusiveTimeAndRectangle_AndResetsAfterTripleClickOrDrag()
    {
        var clicks = new MarkdownClickSequence();
        var surface = new object();
        int Press(ulong time, double x = 0, double y = 0) => clicks.Press(surface, time, x, y, 500_000, 2, 3);

        Assert.Equal(1, Press(1_000));
        Assert.Equal(2, Press(501_000, 2, 3));
        Assert.Equal(3, Press(1_001_000));
        Assert.Equal(1, Press(1_002_000));
        Assert.Equal(1, Press(1_502_001));
        Assert.Equal(1, Press(1_502_002, 2.01));
        Assert.Equal(1, Press(1_502_003, 2.01, 3.01));
        clicks.Reset();
        Assert.Equal(1, Press(1_502_004, 2.01, 3.01));
        Assert.Equal(2, Press(1_502_005, 2.01, 3.01));
        clicks.Reset();
        Assert.Equal(1, Press(1_502_006, 2.01, 3.01));
        Assert.Equal(1, clicks.Press(new object(), 1_502_007, 2.01, 3.01, 500_000, 2, 3));
    }

    [Fact]
    public void WordSelection_IncludesTrailingSpaces_ButNotSurfaceSeparatorsOrLeadingWhitespace()
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), "  café  next", "\t"), new(new object(), "cell", "")]);

        Assert.Equal(new MarkdownSelectionSpan(0, 2), document.UnitAt(MarkdownSelectionUnit.Word, 1));
        Assert.Equal(new MarkdownSelectionSpan(2, 8), document.UnitAt(MarkdownSelectionUnit.Word, 6));
        Assert.Equal(new MarkdownSelectionSpan(8, 12), document.UnitAt(MarkdownSelectionUnit.Word, 12, document.Entries[0]));
        Assert.Equal(new MarkdownSelectionSpan(12, 13), document.UnitAt(MarkdownSelectionUnit.Word, 12));
        Assert.Equal(new MarkdownSelectionSpan(13, 17), document.UnitAt(MarkdownSelectionUnit.Word, 13));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WordSelection_AcrossAnInlineLink_UsesVisibleTextNotInlineBoundaries(bool customLink)
    {
        var markdown = Md("inter[oper](https://example.com)able text", new MarkdownOptions
        {
            TextSelection = new(),
            LinkBuilder = customLink ? link => Button(link.Text) : null,
        });
        var surface = Assert.Single(Surfaces(markdown), s => s.Text == "interoperable text");
        if (customLink)
        {
            var rich = Assert.IsType<RichTextBlockElement>(surface.Content);
            var inline = Assert.Single(rich.Paragraphs!.SelectMany(p => p.Inlines).OfType<RichTextInlineUIContainer>());
            Assert.True(Assert.IsType<MarkdownSelectionElement>(inline.Child).IsLink);
        }
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(surface, surface.Text, surface.SeparatorAfter)]);
        var range = document.UnitAt(MarkdownSelectionUnit.Word, 6, document.Entries[0]);
        document.Select(range.Start, range.End);
        Assert.Equal("interoperable ", document.SelectedText);
    }

    [Theory]
    [InlineData(false, "first", "second", "third")]
    [InlineData(true, "first\nline", "second\nline", "third\nline")]
    public void UnitDrag_ExtendsInEitherDirection_AndRetainsPressedUnit(
        bool paragraph, string first, string second, string third)
    {
        var unit = paragraph ? MarkdownSelectionUnit.Paragraph : MarkdownSelectionUnit.Word;
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), first, "\t"), new(new object(), second, "\n"), new(new object(), third, "")]);
        var pressed = document.UnitAt(unit, document.Entries[1].Start);
        var left = pressed.ExtendTo(document.UnitAt(unit, 1));
        document.Select(left.Anchor, left.Caret);
        Assert.Equal($"{first}\t{second}", document.SelectedText);
        Assert.True(document.Anchor > document.Caret);
        var right = pressed.ExtendTo(document.UnitAt(unit, document.Text.Length - 1));
        document.Select(right.Anchor, right.Caret);
        Assert.Equal($"{second}\n{third}", document.SelectedText);
        Assert.True(document.Anchor < document.Caret);
        Assert.Equal((pressed.Start, pressed.End), pressed.ExtendTo(pressed));
    }

    [Theory]
    [InlineData("alpha beta", 7, "new alpha beta", 11)]
    [InlineData("beta", 0, "new beta", 4)]
    [InlineData("alpha beta", 6, "alpha new beta", 10)]
    public void WordDrag_FollowsThePressedGlyphAfterInsertion(string before, int glyph, string after, int expected)
    {
        int remapped = MarkdownSelectionDocument.RemapLocalOffset(glyph, before, after, followsInsertion: true);
        Assert.Equal(expected, remapped);
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), after, "")]);
        var word = document.UnitAt(MarkdownSelectionUnit.Word, remapped);
        Assert.Equal("beta", after[word.Start..word.End]);
    }

    [Fact]
    public void ParagraphAndWordHits_KeepSurfaceAffinityAtSharedCaret()
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), "alpha", ""), new(new object(), "beta", "")]);
        foreach (var unit in new[] { MarkdownSelectionUnit.Paragraph, MarkdownSelectionUnit.Word })
        {
            Assert.Equal(new MarkdownSelectionSpan(0, 5), document.UnitAt(unit, 5, document.Entries[0]));
            Assert.Equal(new MarkdownSelectionSpan(5, 9), document.UnitAt(unit, 5, document.Entries[1]));
        }
    }

    [Fact]
    public void WarmWordSelectionBoundaries_AvoidPerMoveAllocationsForLongDocuments()
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild(Enumerable.Range(0, 400)
            .Select(i => new SelectionPart(i, $"message {i:D4} contains some longer selectable words", "\n")));
        var boundaries = document.WordBoundaries;
        var entries = document.Entries;
        for (int i = 0; i < 32; i++) _ = document.UnitAt(MarkdownSelectionUnit.Word, i * 7, entries[i % entries.Count]);

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
            _ = document.UnitAt(MarkdownSelectionUnit.Word, i * 13 % document.Text.Length, entries[i % entries.Count]);
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        Assert.Same(boundaries, document.WordBoundaries);
        Assert.Equal(0, allocated);
    }

    private static Element Md(string text, MarkdownOptions? options = null) =>
        Microsoft.UI.Reactor.Advanced.Factories.Markdown(text, options ?? new MarkdownOptions());
    [Fact]
    public void ExplicitSeparators_UseUtf16Offsets_AndNoTrailingSeparator()
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild([
            new(new object(), "• ", ""),
            new(new object(), "😀 café", "\n"),
            new(new object(), "a", "\t"),
            new(new object(), "b", "\n")]);
        Assert.Equal("• 😀 café\na\tb", document.Text);
        Assert.Equal(new[] { 0, 2, 10, 12 }, document.Entries.Select(e => e.Start));
        document.Select(2, 9);
        Assert.Equal("😀 café", document.SelectedText);
        Assert.Equal(9, document.End);
    }

    [Theory]
    [InlineData("a😀b", 1, 3)]
    [InlineData("ae\u0301b", 1, 3)]
    [InlineData("a👩‍💻b", 1, 6)]
    [InlineData("a🇺🇸b", 1, 5)]
    public void CaretMovement_SkipsWholeGrapheme(string text, int before, int after)
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), text, "")]);
        document.Select(before, before);
        document.Move(1, true);
        Assert.Equal(after, document.Caret);
        Assert.Equal(text[before..after], document.SelectedText);
        document.Move(-1, false);
        Assert.Equal(before, document.Caret);
        Assert.Equal(before, document.Anchor);
    }

    [Fact]
    public void StreamingAppend_PreservesExistingSelection_NotSelectNewText()
    {
        var first = new object();
        var second = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(first, "first", "\n"), new(second, "part", "\n")]);
        document.Select(1, 10);
        document.Rebuild([new(first, "first", "\n"), new(second, "partial reply", "\n")]);
        Assert.Equal("irst\npart", document.SelectedText);
        Assert.Equal(10, document.Caret);
    }

    [Fact]
    public void InsertingEarlierSurface_PreservesBothEndpointsByIdentity()
    {
        var selected = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(selected, "target", "\n")]);
        document.Select(1, 5);
        document.Rebuild([new(new object(), "new", "\n"), new(selected, "target", "\n")]);
        Assert.Equal("arge", document.SelectedText);
        Assert.Equal(5, document.Anchor);
        Assert.Equal(9, document.Caret);
    }

    [Fact]
    public void TextEdit_PreservesUnchangedSuffix_AndClampsReplacedInterior()
    {
        var id = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(id, "before old after", "")]);
        document.Select(8, 16);
        document.Rebuild([new(id, "before replacement after", "")]);
        Assert.Equal(7, document.Anchor);
        Assert.Equal(24, document.Caret);
        Assert.Equal("replacement after", document.SelectedText);
    }

    [Fact]
    public void RemovingAndRecyclingSurfaces_DropsStaleText_AndBoundsSelection()
    {
        var document = new MarkdownSelectionDocument();
        var identity = new object();
        document.Rebuild([new(identity, "secret collapsed content", "")]);
        document.Select(0, document.Text.Length);
        document.Rebuild([]);
        Assert.Equal("", document.SelectedText);
        Assert.Equal(0, document.Caret);
        document.Rebuild([new(new object(), "fresh", "")]);
        Assert.Equal("fresh", document.Text);
        Assert.Equal("", document.SelectedText);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WholesaleReplacement_ClearsSelectionEvenWhenSurfaceIdentitiesAreReused(bool backwards, bool replaceIdentities)
    {
        var first = new object();
        var second = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(first, "alpha", "\n"), new(second, "bravo", "")]);
        document.Select(backwards ? document.Text.Length : 0, backwards ? 0 : document.Text.Length);
        Assert.Equal("alpha\nbravo", document.SelectedText);
        var events = new List<(bool Text, bool Selection)>();
        document.Changed = (text, selection) => events.Add((text, selection));

        document.Rebuild([
            new(replaceIdentities ? new object() : first, "tango", "\n"),
            new(replaceIdentities ? new object() : second, "delta", "")]);

        Assert.Equal("tango\ndelta", document.Text);
        Assert.Equal("", document.SelectedText);
        Assert.Equal(0, document.Anchor);
        Assert.Equal(0, document.Caret);
        Assert.Equal(new[] { (true, true) }, events);
    }

    [Theory]
    [InlineData("  alpha  ", "  zulu  ")]
    [InlineData("\ud83d\ude00", "\ud83d\ude01")]
    [InlineData("\ud83d\ude00", "\ud834\ude00")]
    public void WholesaleReplacement_WhitespaceAndPartialSurrogatesAreNotRetainedText(string before, string after)
    {
        var identity = new object();
        var empty = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(empty, "", ""), new(identity, before, "")]);
        document.Select(0, document.Text.Length);
        document.Rebuild([new(empty, "", ""), new(identity, after, "")]);
        Assert.Equal(after, document.Text);
        Assert.Equal("", document.SelectedText);
        Assert.Equal(0, document.Caret);
    }

    [Fact]
    public void WholesaleReplacement_ResetsInsertionPoint()
    {
        var identity = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(identity, "alpha", "")]);
        document.Select(5, 5);
        document.Rebuild([new(identity, "zulu", "")]);
        Assert.Equal(0, document.Anchor);
        Assert.Equal(0, document.Caret);
    }

    [Fact]
    public void RetainedSurface_PreservesSelectionWhenOtherContentIsReplaced()
    {
        var first = new object();
        var second = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(first, "alpha", "\n"), new(second, "target", "")]);
        document.Select(7, 11);
        document.Rebuild([new(first, "zulu", "\n"), new(second, "target", "")]);
        Assert.Equal("arge", document.SelectedText);
        Assert.Equal(6, document.Anchor);
        Assert.Equal(10, document.Caret);
    }

    [Fact]
    public void SameTextWithNewSurfaces_PreservesSelection()
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(new object(), "target", "")]);
        document.Select(1, 5);
        document.Rebuild([new(new object(), "target", "")]);
        Assert.Equal("arge", document.SelectedText);
    }

    [Fact]
    public void UnchangedRegistration_DoesNotChangeSelection()
    {
        var id = new object();
        var document = new MarkdownSelectionDocument();
        Assert.True(document.Rebuild([new(id, "abcdef", "\n")]));
        document.Select(5, 1);
        Assert.False(document.Rebuild([new(id, "abcdef", "\n")]));
        Assert.Equal(5, document.Anchor);
        Assert.Equal(1, document.Caret);
        Assert.Equal("bcde", document.SelectedText);
    }

    [Fact]
    public void SameDocumentText_NewSurfaceBoundariesStillRefreshOffsets()
    {
        var first = new object();
        var second = new object();
        var document = new MarkdownSelectionDocument();
        document.Rebuild([new(first, "abc", ""), new(second, "d", "")]);
        Assert.True(document.Rebuild([new(first, "ab", ""), new(second, "cd", "")]));
        Assert.Equal("abcd", document.Text);
        Assert.Equal(2, document.Entries[0].End);
        Assert.Equal(2, document.Entries[1].Start);
        Assert.Equal("cd", document.Entries[1].Text);
    }

    [Fact]
    public void Copy_OneWrite_ThenSuccessfulFeedback()
    {
        var events = new List<string>();
        MarkdownSelectionCopy.Write("selected", text => events.Add("write:" + text),
            (text, success) => events.Add($"result:{text}:{success}"));
        Assert.Equal(new[] { "write:selected", "result:selected:True" }, events);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005))]
    [InlineData(unchecked((int)0x800401D0))]
    [InlineData(unchecked((int)0x800401D1))]
    public void Copy_RecognizedFailure_ReportsFalseOnce(int hresult)
    {
        int writes = 0, notifications = 0;
        MarkdownSelectionCopy.Write("selected", _ =>
        {
            writes++;
            throw new global::System.Runtime.InteropServices.COMException("clipboard unavailable", hresult);
        }, (text, success) =>
        {
            notifications++;
            Assert.Equal("selected", text);
            Assert.False(success);
        });
        Assert.Equal(1, writes);
        Assert.Equal(1, notifications);
    }

    [Fact]
    public void Copy_ProjectedAccessDenied_ReportsFailure()
    {
        bool? result = null;
        MarkdownSelectionCopy.Write("text", _ => throw new UnauthorizedAccessException(),
            (_, success) => result = success);
        Assert.False(result);
    }

    [Fact]
    public void Copy_UnexpectedWriteAndFeedbackErrorsPropagate()
    {
        bool notified = false;
        Assert.Throws<InvalidOperationException>(() => MarkdownSelectionCopy.Write("text",
            _ => throw new InvalidOperationException(), (_, _) => notified = true));
        Assert.False(notified);
        Assert.Throws<InvalidOperationException>(() => MarkdownSelectionCopy.Write("text",
            _ => { }, (_, _) => throw new InvalidOperationException()));
    }

    [Fact]
    public void DefaultMarkdown_HasNoSemanticWrappers()
    {
        var tree = Md("# heading\n\nbody\n\n- item");
        Assert.Empty(Surfaces(tree));
        Assert.IsType<RichTextBlockElement>(Assert.IsType<StackElement>(tree).Children[0]);
    }

    [Fact]
    public void OptIn_EmitsPlainTextAndExplicitListMarkers_NoPerLeafHost()
    {
        var options = new MarkdownTextSelectionOptions();
        var tree = Md("# **Title**\n\nA [link](https://example.com) &amp; `code`.\n\n- one\n- two",
            new MarkdownOptions { TextSelection = options, UnifiedRichText = true });
        var surfaces = Surfaces(tree).ToArray();
        Assert.Equal(new[] { "Title", "A link & code.", "• ", "one", "• ", "two" },
            surfaces.Select(s => s.Text));
        Assert.All(surfaces, s => Assert.Null(s.Options));
        Assert.All(surfaces.Where(s => s.Text == "• "), s => Assert.Equal("", s.SeparatorAfter));
        var scope = Assert.IsType<MarkdownSelectionElement>(MarkdownTextSelection.Scope(options,
            VStack(tree, Md("tail", new MarkdownOptions { TextSelection = options }))));
        Assert.Equal(SelectionRole.Scope, scope.Role);
        Assert.Same(options, scope.Options);
        Assert.Equal(7, Surfaces(scope.Content).Count());
        Assert.Equal("Title\nA link & code.\n• one\n• two\ntail", Join(Surfaces(scope.Content)));
    }

    [Fact]
    public void OptIn_DisablesNativeParagraphSelectionBeforeMount()
    {
        var legacy = Assert.IsType<StackElement>(Md("paragraph"));
        Assert.True(Assert.IsType<RichTextBlockElement>(Assert.Single(legacy.Children)).IsTextSelectionEnabled);

        var selected = Md("# heading\n\nparagraph", new MarkdownOptions { TextSelection = new() });
        Assert.All(Surfaces(selected), surface =>
            Assert.False(Assert.IsType<RichTextBlockElement>(surface.Content).IsTextSelectionEnabled));
    }

    [Fact]
    public void CustomLink_RegistersLabel_NotUrlOrToolbarSource()
    {
        var tree = Md("before [press](https://example.com/path) after",
            new MarkdownOptions
            {
                TextSelection = new(),
                LinkBuilder = link => Button(link.Text)
            });
        Assert.Equal("before press after", Assert.Single(Surfaces(tree)).Text);
    }

    [Fact]
    public void PresentationCallbacks_ReceiveRichText_KeepFormattingBeforeAnnotation()
    {
        bool paragraphCalled = false, headingCalled = false;
        var tree = Md("# **Heading**\n\n*Paragraph*", new MarkdownOptions
        {
            TextSelection = new(),
            Heading = (level, element) =>
            {
                Assert.Equal(1, level);
                var rich = Assert.IsType<RichTextBlockElement>(element);
                Assert.True(Assert.IsType<RichTextRun>(rich.Paragraphs![0].Inlines[0]).IsBold);
                headingCalled = true;
                return rich with { FontSize = 37 };
            },
            Paragraph = element =>
            {
                var rich = Assert.IsType<RichTextBlockElement>(element);
                Assert.True(Assert.IsType<RichTextRun>(rich.Paragraphs![0].Inlines[0]).IsItalic);
                paragraphCalled = true;
                return rich with { FontSize = 19 };
            }
        });
        Assert.True(headingCalled);
        Assert.True(paragraphCalled);
        var surfaces = Surfaces(tree).ToArray();
        Assert.Equal(new[] { "Heading", "Paragraph" }, surfaces.Select(s => s.Text));
        Assert.Equal(37, Assert.IsType<RichTextBlockElement>(surfaces[0].Content).FontSize);
        Assert.Equal(19, Assert.IsType<RichTextBlockElement>(surfaces[1].Content).FontSize);
    }

    [Fact]
    public void CustomTable_ReceivesSemanticRowsAndCells_WithExplicitSeparators()
    {
        int rowCount = 0;
        var tree = Md("| First | Second |\n| --- | --- |\n| a | b |", new MarkdownOptions
        {
            TextSelection = new(),
            TableHeaderBackground = null,
            Table = (rows, alignments) =>
            {
                rowCount = rows.Length;
                Assert.Equal(2, alignments.Length);
                return VStack(rows);
            }
        });
        Assert.Equal(2, rowCount);
        Assert.Equal(new[] { "First", "Second", "a", "b" }, Surfaces(tree).Select(s => s.Text));
        Assert.Equal("First\tSecond\na\tb", Join(Surfaces(tree)));
    }

    [Fact]
    public void AdmonitionTitleIsSurfaceAheadOfBody()
    {
        var tree = Md("> [!WARNING]\n> Careful.", new MarkdownOptions
        {
            TextSelection = new(),
            AdmonitionTitle = type => type == MarkdownAdmonitionType.Warning ? "Achtung" : null,
        });
        Assert.Equal("Achtung\nCareful.", Join(Surfaces(tree)));
    }

    [Fact]
    public void CustomCodeBodySurface_ExcludesToolbarAndMarkdownSource()
    {
        var tree = Md("```csharp\nvar x = 1;\n```", new MarkdownOptions
        {
            TextSelection = new(),
            CodeBlock = (code, _) => VStack(
                Button("Copy code"),
                MarkdownTextSelection.Surface(code, TextBlock(code)))
        });
        Assert.Equal("var x = 1;", Join(Surfaces(tree)));
    }

    [Fact]
    public void ExplicitReplacementSurface_IsNotOverwrittenBySourceText()
    {
        var tree = Md("source", new MarkdownOptions
        {
            TextSelection = new(),
            Paragraph = _ => MarkdownTextSelection.Surface("visible replacement", TextBlock("visible replacement"))
        });
        Assert.Equal("visible replacement", Join(Surfaces(tree)));
    }

    [Fact]
    public void SurfaceOwnsOuterLayoutAndPlacement_WithoutDoubleApplying()
    {
        var original = TextBlock("text").Margin(2, 3, 4, 5).Width(250).Padding(9)
            .HAlign(HorizontalAlignment.Right).Grid(row: 2, column: 3, rowSpan: 4, columnSpan: 5)
            with { Key = "stable" };
        var surface = Assert.IsType<MarkdownSelectionElement>(MarkdownTextSelection.Surface("text", original));
        Assert.Equal(original.Margin, surface.Margin);
        Assert.Equal(250, surface.Modifiers!.Width);
        Assert.Equal(HorizontalAlignment.Right, surface.Modifiers.HorizontalAlignment);
        Assert.Equal(new GridAttached(2, 3, 4, 5), surface.GetAttached<GridAttached>());
        Assert.Equal("stable", surface.Key);
        Assert.Null(surface.Content.Key);
        Assert.Null(surface.Content.Margin);
        Assert.Null(surface.Content.Modifiers!.Width);
        Assert.Null(surface.Content.Modifiers.HorizontalAlignment);
        Assert.Null(surface.Content.GetAttached<GridAttached>());
        Assert.Equal(new Thickness(9), surface.Content.Padding);
        Assert.Equal(new Thickness(2, 3, 4, 5), original.Margin);
        var normalized = surface with { Margin = new Thickness(0) };
        Assert.Equal(new Thickness(0), normalized.Margin);
        Assert.Null(normalized.Content.Margin);
    }

    [Fact]
    public void ParserPresentationMargins_AreLiftedAfterCallbacks()
    {
        var tree = Md("# title\n\nbody", new MarkdownOptions
        {
            TextSelection = new(),
            Heading = (_, element) => element.Margin(10).Grid(row: 2),
            Paragraph = element => element.Margin(7).Grid(row: 3),
        });
        var surfaces = Surfaces(tree).ToArray();
        Assert.Equal(new Thickness(10), surfaces[0].Margin);
        Assert.Equal(new Thickness(7), surfaces[1].Margin);
        Assert.Equal(2, surfaces[0].GetAttached<GridAttached>()!.Row);
        Assert.Equal(3, surfaces[1].GetAttached<GridAttached>()!.Row);
        Assert.All(surfaces, surface =>
        {
            Assert.Null(surface.Content.Margin);
            Assert.Null(surface.Content.GetAttached<GridAttached>());
        });
    }

    [Fact]
    public void Visibility_ComposesWithoutChangingVisualContent()
    {
        var child = TextBlock("inner");
        var inner = Assert.IsType<MarkdownSelectionElement>(MarkdownTextSelection.Visibility(true, child));
        var outer = Assert.IsType<MarkdownSelectionElement>(MarkdownTextSelection.Visibility(false, inner));
        Assert.False(outer.IsVisible);
        Assert.True(inner.IsVisible);
        Assert.Equal(child, inner.Content);
        Assert.Same(inner, outer.Content);
    }

    [Fact]
    public void Document_ReportsTextAndSelectionChanges_WithoutDuplicateNotifications()
    {
        var document = new MarkdownSelectionDocument();
        var changes = new List<(bool Text, bool Selection)>();
        document.Changed = (text, selection) => changes.Add((text, selection));
        var identity = new object();
        document.Rebuild([new(identity, "abc", "")]);
        document.Select(0, 2);
        document.Select(0, 2);
        document.Rebuild([new(identity, "abc", "")]);
        Assert.Equal(new[] { (true, false), (false, true) }, changes);
        document.Rebuild([]);
        Assert.Equal((true, true), changes[^1]);
        Assert.Equal(0, document.Caret);
    }

    [Theory]
    [InlineData(0, 0, 1, 2, 2, 1)]
    [InlineData(1, 1, 1, 2, 2, 1)]
    [InlineData(1, 1, -1, 0, 0, -1)]
    [InlineData(6, 6, 1, 6, 6, 0)]
    [InlineData(0, 0, -1, 0, 0, 0)]
    [InlineData(0, 3, 1, 2, 4, 1)]
    [InlineData(0, 3, -1, 0, 3, 0)]
    [InlineData(4, 5, 1, 4, 5, 0)]
    [InlineData(0, 3, 9, 4, 6, 2)]
    [InlineData(0, 3, 0, 0, 3, 0)]
    public void UiaMove_PreservesInsertionPointsAndFailedNonEmptyRanges(
        int start, int end, int count, int expectedStart, int expectedEnd, int expectedMoved)
    {
        Assert.Equal((expectedStart, expectedEnd, expectedMoved),
            MarkdownSelectionRangeMovement.Move(start, end, [0, 2, 4, 6], count));
    }

    [Fact]
    public void UiaMove_EmptyDocumentDoesNotExpand()
    {
        Assert.Equal((0, 0, 0), MarkdownSelectionRangeMovement.Move(0, 0, [0], 1));
        Assert.Equal((0, 0, 0), MarkdownSelectionRangeMovement.Move(0, 0, [0, 0], 1));
    }

    [Theory]
    [InlineData(1, 1, 2, 1)]
    [InlineData(1, -1, 0, -1)]
    [InlineData(6, 1, 6, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(1, 0, 1, 0)]
    [InlineData(1, int.MaxValue, 6, 3)]
    [InlineData(5, int.MinValue, 0, -3)]
    public void UiaEndpointMove_ClampsLargeCountsAndInteriorOffsets(
        int offset, int count, int expectedOffset, int expectedMoved)
    {
        Assert.Equal((expectedOffset, expectedMoved),
            MarkdownSelectionRangeMovement.MoveEndpoint(offset, [0, 2, 4, 6], count));
    }

    [Fact]
    public void VisibleRanges_QueriesOnlyIntersectingSurfacesAndKeepsDisjointRanges()
    {
        var queried = new List<int>();
        var viewport = new global::Windows.Foundation.Rect(0, 0, 100, 100);
        var outside = new global::Windows.Foundation.Rect(0, 200, 100, 20);
        var spans = new[] { (0, 10000, outside), (10000, 10004, viewport), (10004, 20000, outside) };
        var ranges = MarkdownSelectionHost.VisibleRanges(spans, viewport, offset =>
        {
            queried.Add(offset);
            return offset == 10002 ? outside : viewport;
        });
        Assert.Equal(new[] { 10000, 10001, 10002, 10003 }, queried);
        Assert.Equal(new[] { (10000, 10002), (10003, 10004) }, ranges);
    }

    [Fact]
    public void Document_EntryLookup_UsesPrecedingSurfaceForSeparatorsAndLastEndpoint()
    {
        var document = new MarkdownSelectionDocument();
        var a = new object();
        var b = new object();
        document.Rebuild([new(a, "ab", "\t"), new(b, "cd", "")]);
        Assert.Null(document.EntryAt(-1));
        Assert.Same(a, document.EntryAt(2)!.Identity);
        Assert.Same(b, document.EntryAt(3)!.Identity);
        Assert.Same(b, document.EntryAt(5)!.Identity);
    }

    [Theory]
    [InlineData(20, 10)]
    [InlineData(10, 20)]
    public void GlyphRectangle_NormalizesBothTextDirections(double start, double end)
    {
        var rect = MarkdownSelectionHost.GlyphRectangle(
            new global::Windows.Foundation.Rect(start, 5, 1, 12), new global::Windows.Foundation.Rect(end, 5, 0, 12));
        Assert.Equal(10, rect.X);
        Assert.Equal(10, rect.Width);
        Assert.Equal(12, rect.Height);
    }

    [Theory]
    [InlineData(unchecked((int)0x800401D0))]
    [InlineData(unchecked((int)0x800401D1))]
    [InlineData(unchecked((int)0x800401D2))]
    [InlineData(unchecked((int)0x800401D3))]
    [InlineData(unchecked((int)0x800401D4))]
    public void Copy_ExpectedClipboardComFailures_ReportFailure(int hresult)
    {
        bool? success = null;
        MarkdownSelectionCopy.Write("copy", _ => throw new global::System.Runtime.InteropServices.COMException("clipboard", hresult),
            (text, result) => { Assert.Equal("copy", text); success = result; });
        Assert.False(success);
    }

    internal static IEnumerable<MarkdownSelectionElement> Surfaces(Element element)
    {
        if (element is MarkdownSelectionElement wrapper)
        {
            if (wrapper.Role == SelectionRole.Surface) { yield return wrapper; yield break; }
            if (wrapper.Role == SelectionRole.Visibility && !wrapper.IsVisible) yield break;
            foreach (var surface in Surfaces(wrapper.Content)) yield return surface;
        }
        else
        {
            IEnumerable<Element> children = element switch
            {
                StackElement stack => stack.Children,
                GridElement grid => grid.Children,
                BorderElement { Child: { } child } => [child],
                _ => []
            };
            foreach (var child in children)
                foreach (var surface in Surfaces(child)) yield return surface;
        }
    }

    private static string Join(IEnumerable<MarkdownSelectionElement> surfaces)
    {
        var document = new MarkdownSelectionDocument();
        document.Rebuild(surfaces.Select(s => new SelectionPart(s, s.Text, s.SeparatorAfter)));
        return document.Text;
    }
}
