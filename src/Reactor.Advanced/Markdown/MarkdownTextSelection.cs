using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Core.Diagnostics;
using Microsoft.UI.Reactor.Core.V1Protocol;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Data.Text;

namespace Microsoft.UI.Reactor.Markdown;

/// <summary>Copy policy for one selection scope; a non-null parser value only enables semantic surfaces.</summary>
public sealed record MarkdownTextSelectionOptions
{
    /// <summary>
    /// Feedback only, called after Reactor's single clipboard write. The Boolean is true
    /// only on success. Expected clipboard-access failures report false; unexpected
    /// exceptions propagate. This callback must not write the clipboard again.
    /// </summary>
    public Action<string, bool>? OnCopyResult { get; init; }
}

/// <summary>Message-bounded, opt-in semantic text selection for Markdown and custom content.</summary>
public static class MarkdownTextSelection
{
    static MarkdownTextSelection() =>
        ControlRegistry.RegisterDecorator<MarkdownSelectionElement>(static () => new MarkdownSelectionHandler());

    /// <summary>Wrap the complete assembled message once, not each Markdown leaf.</summary>
    public static Element Scope(MarkdownTextSelectionOptions options, Element content)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(content);
        return Wrap(content, SelectionRole.Scope) with { Options = options };
    }

    /// <summary>
    /// Register exact visible plain text, with an explicit separator to the next surface.
    /// Chrome not included in this wrapper is not selectable.
    /// </summary>
    public static Element Surface(string text, Element content, string separatorAfter = "\n")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(separatorAfter);
        return Wrap(content, SelectionRole.Surface) with
        { Text = text, SeparatorAfter = separatorAfter };
    }

    /// <summary>
    /// Include or exclude descendant surfaces without changing the app's visual rendering.
    /// Nested gates compose. The app owns disclosure state and native Expander policy.
    /// </summary>
    public static Element Visibility(bool isVisible, Element content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Wrap(content, SelectionRole.Visibility) with { IsVisible = isVisible };
    }

    private static MarkdownSelectionElement Wrap(Element content, SelectionRole role)
    {
        var layout = content.Modifiers?.Layout;
        LayoutModifiers? outer = layout is null ? null : new()
        {
            Margin = layout.Margin,
            MarginInlineStart = layout.MarginInlineStart,
            MarginInlineEnd = layout.MarginInlineEnd,
            Width = layout.Width,
            Height = layout.Height,
            MinWidth = layout.MinWidth,
            MinHeight = layout.MinHeight,
            MaxWidth = layout.MaxWidth,
            MaxHeight = layout.MaxHeight,
            HorizontalAlignment = layout.HorizontalAlignment,
            VerticalAlignment = layout.VerticalAlignment,
            IsVisible = layout.IsVisible,
        };
        var inner = layout is null ? null : layout with
        {
            Margin = null, MarginInlineStart = null, MarginInlineEnd = null,
            Width = null, Height = null, MinWidth = null, MinHeight = null,
            MaxWidth = null, MaxHeight = null,
            HorizontalAlignment = null, VerticalAlignment = null, IsVisible = null,
        };
        var placements = content.Attached?.Where(p => IsPlacement(p.Value)).ToDictionary(p => p.Key, p => p.Value);
        var remaining = placements is null || placements.Count == 0 ? content.Attached :
            content.Attached!.Where(p => !IsPlacement(p.Value)).ToDictionary(p => p.Key, p => p.Value);
        if (outer == new LayoutModifiers()) outer = null;
        if (outer is null && content.Key is null && placements is not { Count: > 0 })
            return new MarkdownSelectionElement(content, role);
        // The wrapper occupies the parent's slot. Inner padding, typography and
        // visuals stay on the content; outer sizing/margins/placement apply once.
        return new MarkdownSelectionElement(content with
        {
            Key = null,
            Modifiers = content.Modifiers is null ? null : content.Modifiers with { Layout = inner },
            Attached = remaining is { Count: 0 } ? null : remaining,
        }, role)
        {
            Key = content.Key,
            Modifiers = outer is null ? null : new ElementModifiers { Layout = outer },
            Attached = placements is { Count: > 0 } ? placements : null,
        };
    }

    private static bool IsPlacement(object value) =>
        value is GridAttached or CanvasAttached or FlexAttached or WrapGridAttached;
}

internal enum SelectionRole { Scope, Surface, Visibility }

internal sealed record MarkdownSelectionElement(Element Content, SelectionRole Role) : Element
{
    internal MarkdownTextSelectionOptions? Options { get; init; }
    internal string Text { get; init; } = "";
    internal string SeparatorAfter { get; init; } = "\n";
    internal bool IsVisible { get; init; } = true;
    internal bool IsLink { get; init; }
}

internal sealed partial class MarkdownSelectionMarker : UserControl
{
    private MarkdownSelectionHost? _owner;
    internal MarkdownSelectionElement Metadata { get; set; } = null!;
    internal UIElement? Child { get => Content; set => Content = value; }
    internal bool HasSelectionScope
    {
        get
        {
            for (DependencyObject? parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(this);
                parent is not null; parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
                if (parent is MarkdownSelectionHost) return true;
            return false;
        }
    }

    internal MarkdownSelectionMarker()
    {
        SizeChanged += (_, _) => InvalidateEnclosingScope();
        Loaded += (_, _) =>
        {
            for (DependencyObject? parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(this);
                parent is not null; parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
                if (parent is MarkdownSelectionHost owner) { _owner = owner; break; }
            _owner?.InvalidateDocument();
            if (Metadata.Role == SelectionRole.Surface && !HasSelectionScope)
                DiagnosticLog.Warning(LogCategory.Markdown, "TextSelection",
                    "A selectable Markdown surface has no enclosing MarkdownTextSelection.Scope. " +
                    "Wrap the complete message in Scope; TextSelection alone does not provide selection.");
        };
        Unloaded += (_, _) =>
        {
            _owner?.InvalidateDocument();
            _owner = null;
        };
    }

    internal void InvalidateEnclosingScope()
    {
        for (DependencyObject? parent = this; parent is not null;
            parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
            if (parent is MarkdownSelectionHost host) { host.InvalidateDocument(); return; }
    }
}

internal sealed class MarkdownSelectionHandler : IDecoratorElementHandler<MarkdownSelectionElement>
{
    public Element? GetSourceTarget(MarkdownSelectionElement element) => element.Content;

    public UIElement Mount(MountContext ctx, MarkdownSelectionElement element)
        => Create(element, ctx.MountChild(element.Content));

    private static UIElement Create(MarkdownSelectionElement element, UIElement? child)
    {
        if (element.Role == SelectionRole.Scope)
        {
            var host = new MarkdownSelectionHost { Options = element.Options! };
            host.SetContent(child);
            return host;
        }
        return new MarkdownSelectionMarker { Metadata = element, Child = child };
    }

    public UIElement Update(UpdateContext ctx, MarkdownSelectionElement oldEl,
        MarkdownSelectionElement newEl, UIElement control)
    {
        if ((oldEl.Role == SelectionRole.Scope) != (newEl.Role == SelectionRole.Scope))
        {
            ctx.Reconciler.UnmountChild(control);
            return Create(newEl, ctx.MountChild(newEl.Content));
        }
        if (control is MarkdownSelectionHost host)
        {
            if (host.Options != newEl.Options) host.Options = newEl.Options!;
            host.SetContent(ctx.ReconcileChild(oldEl.Content, newEl.Content, host.Body));
        }
        else
        {
            var marker = (MarkdownSelectionMarker)control;
            marker.Metadata = newEl;
            marker.Child = ctx.ReconcileChild(oldEl.Content, newEl.Content, marker.Child);
            if (oldEl.Text != newEl.Text || oldEl.SeparatorAfter != newEl.SeparatorAfter
                || oldEl.Role != newEl.Role || oldEl.IsVisible != newEl.IsVisible
                || oldEl.IsLink != newEl.IsLink)
                marker.InvalidateEnclosingScope();
        }
        return control;
    }

    public V1UnmountDisposition Unmount(UnmountContext ctx, MarkdownSelectionElement? element, UIElement control)
    {
        if (control is MarkdownSelectionHost host)
        {
            host.Detach();
            if (host.Body is { } child) ctx.Reconciler.UnmountChild(child);
            host.SetContent(null);
        }
        else
        {
            var marker = (MarkdownSelectionMarker)control;
            if (marker.Child is { } child) ctx.Reconciler.UnmountChild(child);
            marker.Child = null;
        }
        return V1UnmountDisposition.SkipPool;
    }
}

internal readonly record struct SelectionPart(object Identity, string Text, string Separator);

internal struct MarkdownClickSequence
{
    private object? _surface;
    private ulong _timestamp;
    private double _x, _y;
    private int _count;

    internal bool IsPending => _count != 0;
    internal object? Surface => _surface;

    internal int Press(object surface, ulong timestamp, double x, double y,
        ulong maxInterval, double halfWidth, double halfHeight)
    {
        bool near = ReferenceEquals(surface, _surface) && timestamp >= _timestamp &&
            timestamp - _timestamp <= maxInterval &&
            Math.Abs(x - _x) <= halfWidth && Math.Abs(y - _y) <= halfHeight;
        _count = near && _count < 3 ? _count + 1 : 1;
        (_surface, _timestamp, _x, _y) = (surface, timestamp, x, y);
        return _count;
    }

    internal void Reset() => this = default;
}

internal enum MarkdownSelectionUnit { Character, Word, Paragraph }

internal readonly record struct MarkdownSelectionSpan(int Start, int End)
{
    internal (int Anchor, int Caret) ExtendTo(MarkdownSelectionSpan target) =>
        target.Start < Start ? (End, target.Start) : (Start, Math.Max(End, target.End));

    internal static MarkdownSelectionSpan At(int[] boundaries, int offset)
    {
        if (boundaries.Length < 2) return default;
        int index = Array.BinarySearch(boundaries, offset);
        index = Math.Clamp(index >= 0 ? index : ~index - 1, 0, boundaries.Length - 2);
        return new(boundaries[index], boundaries[index + 1]);
    }
}

internal static class MarkdownSelectionRangeMovement
{
    internal static (int Offset, int Moved) MoveEndpoint(int offset, int[] boundaries, int count)
    {
        if (count == 0 || boundaries.Length < 2) return (offset, 0);
        int index = Array.BinarySearch(boundaries, offset);
        int origin = index >= 0 ? index : count > 0 ? ~index - 1 : ~index;
        int target = (int)Math.Clamp((long)origin + count, 0, boundaries.Length - 1);
        return target == origin ? (offset, 0) : (boundaries[target], target - origin);
    }

    internal static (int Start, int End, int Moved) Move(int start, int end, int[] boundaries, int count)
    {
        if (count == 0 || boundaries.Length < 2 || boundaries[0] == boundaries[^1]) return (start, end, 0);
        int index = Array.BinarySearch(boundaries, start);
        if (start == end)
        {
            int origin = index >= 0 ? index : count > 0 ? ~index - 1 : ~index;
            int target = (int)Math.Clamp((long)origin + count, 0, boundaries.Length - 1);
            int moved = target - origin;
            if (moved == 0) return (start, end, 0);
            return (boundaries[target], boundaries[target], moved);
        }
        int first = index >= 0 ? index : ~index - 1;
        if (first < 0 || first >= boundaries.Length - 1) return (start, end, 0);
        int next = (int)Math.Clamp((long)first + count, 0, boundaries.Length - 2);
        if (next == first) return (start, end, 0);
        return (boundaries[next], boundaries[next + 1], next - first);
    }
}

internal static class MarkdownSelectionCopy
{
    internal static void Write(string text, Action<string> write, Action<string, bool>? result)
    {
        bool success;
        try { write(text); success = true; }
        catch (UnauthorizedAccessException) { success = false; }
        catch (COMException e) when (e.HResult is unchecked((int)0x80070005) or
            unchecked((int)0x800401D0) or unchecked((int)0x800401D1) or
            unchecked((int)0x800401D2) or unchecked((int)0x800401D3) or
            unchecked((int)0x800401D4))
        { success = false; }
        result?.Invoke(text, success);
    }
}

/// <summary>Pure UTF-16 document model. Identity belongs to the mounted surface, not source markup.</summary>
internal sealed class MarkdownSelectionDocument
{
    internal sealed record Entry(object Identity, string Text, string Separator, int Start)
    {
        internal int End => Start + Text.Length;
    }

    internal IReadOnlyList<Entry> Entries { get; private set; } = [];
    internal string Text { get; private set; } = "";
    internal int Anchor { get; private set; }
    internal int Caret { get; private set; }
    internal int Start => Math.Min(Anchor, Caret);
    internal int End => Math.Max(Anchor, Caret);
    internal string SelectedText => Text[Start..End];
    private int[] _graphemes = [];
    private int[]? _wordBoundaries;
    private int[]? _paragraphBoundaries;
    private int[]? _paragraphEndBoundaries;
    internal Action<bool, bool>? Changed { get; set; }

    internal int[] ParagraphBoundaries => _paragraphBoundaries ??=
        Entries.Where(entry => entry.Text.Length > 0).Select(entry => entry.Start)
            .Append(Text.Length).Prepend(0).Distinct().ToArray();

    internal int[] ParagraphEndBoundaries => _paragraphEndBoundaries ??=
        Entries.Where(entry => entry.Text.Length > 0).Select(entry => entry.End)
            .Append(Text.Length).Prepend(0).Distinct().ToArray();

    internal int[] WordBoundaries => _wordBoundaries ??= BuildWordBoundaries();

    private int[] BuildWordBoundaries()
    {
        List<int> boundaries = [0];
        var segmenter = new SelectableWordsSegmenter("und");
        foreach (var entry in Entries)
        {
            Add(entry.Start);
            int position = 0;
            foreach (var token in segmenter.GetTokens(entry.Text))
            {
                var span = token.SourceTextSegment;
                int start = (int)span.StartPosition;
                int end = start + (int)span.Length;
                if (end <= position) continue;
                Add(entry.Start + Math.Max(start, position));
                // Include trailing horizontal whitespace, but not a visual line break
                // or an explicit separator between semantic surfaces.
                while (end < entry.Text.Length && (entry.Text[end] == '\t' ||
                    char.GetUnicodeCategory(entry.Text[end]) == UnicodeCategory.SpaceSeparator))
                    end++;
                Add(entry.Start + end);
                position = end;
            }
            Add(entry.End);
        }
        Add(Text.Length);
        return boundaries.ToArray();

        void Add(int boundary)
        {
            if (boundary > boundaries[^1]) boundaries.Add(boundary);
        }
    }

    internal MarkdownSelectionSpan UnitAt(MarkdownSelectionUnit unit, int offset, Entry? hitEntry = null)
    {
        if (unit == MarkdownSelectionUnit.Character) return new(offset, offset);
        var entry = hitEntry ?? EntryAt(offset);
        if (entry is null || entry.End == entry.Start) return new(offset, offset);
        if (unit == MarkdownSelectionUnit.Paragraph) return new(entry.Start, entry.End);
        // A hit on the last caret in this surface still belongs to this surface,
        // even if the following surface starts there with no explicit separator.
        if (hitEntry is not null) offset = Math.Clamp(offset, entry.Start, entry.End - 1);
        return MarkdownSelectionSpan.At(WordBoundaries, offset);
    }

    internal Entry? EntryAt(int offset)
    {
        int low = 0, high = Entries.Count - 1;
        while (low <= high)
        {
            int mid = low + (high - low) / 2;
            if (Entries[mid].Start <= offset) low = mid + 1;
            else high = mid - 1;
        }
        return high >= 0 ? Entries[high] : null;
    }

    internal bool Rebuild(IEnumerable<SelectionPart> parts)
    {
        var next = new List<Entry>();
        var text = new StringBuilder();
        foreach (var part in parts)
        {
            if (next.Count > 0) text.Append(next[^1].Separator);
            next.Add(new Entry(part.Identity, part.Text, part.Separator, text.Length));
            text.Append(part.Text);
        }
        var value = text.ToString();
        if (value == Text && HasSameEntries(next)) return false;
        bool textChanged = Text != value;
        bool resetSelection = textChanged && (Anchor != 0 || Caret != 0) && !RetainsText(next);
        int anchor = resetSelection ? 0 : Remap(Anchor, next, value.Length);
        int caret = resetSelection ? 0 : Remap(Caret, next, value.Length);
        bool selectionChanged = Anchor != anchor || Caret != caret;
        Entries = next;
        Text = value;
        _graphemes = StringInfo.ParseCombiningCharacters(value);
        _wordBoundaries = _paragraphBoundaries = _paragraphEndBoundaries = null;
        Anchor = Math.Clamp(anchor, 0, Text.Length);
        Caret = Math.Clamp(caret, 0, Text.Length);
        Changed?.Invoke(textChanged, selectionChanged);
        return true;
    }

    private bool HasSameEntries(List<Entry> next)
    {
        if (next.Count != Entries.Count) return false;
        for (int i = 0; i < next.Count; i++)
        {
            Entry current = Entries[i], entry = next[i];
            if (!ReferenceEquals(entry.Identity, current.Identity) ||
                entry.Text != current.Text || entry.Separator != current.Separator)
                return false;
        }
        return true;
    }

    private bool RetainsText(List<Entry> next)
    {
        var oldByIdentity = new Dictionary<object, Entry>(ReferenceEqualityComparer.Instance);
        var oldText = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            oldByIdentity[entry.Identity] = entry;
            if (!string.IsNullOrWhiteSpace(entry.Text)) oldText.Add(entry.Text);
        }
        foreach (var entry in next)
        {
            if (oldText.Contains(entry.Text)) return true;
            if (!oldByIdentity.TryGetValue(entry.Identity, out var old)) continue;
            var (prefix, suffix) = CommonEdges(old.Text, entry.Text);
            if (!old.Text.AsSpan(0, prefix).Trim().IsEmpty ||
                !old.Text.AsSpan(old.Text.Length - suffix).Trim().IsEmpty)
                return true;
        }
        return false;
    }

    private static (int Prefix, int Suffix) CommonEdges(string oldText, string newText)
    {
        int prefix = 0;
        while (prefix < oldText.Length && prefix < newText.Length &&
            oldText[prefix] == newText[prefix]) prefix++;
        if (prefix > 0 && char.IsHighSurrogate(oldText[prefix - 1])) prefix--;
        int suffix = 0;
        while (suffix < oldText.Length - prefix && suffix < newText.Length - prefix &&
            oldText[^(suffix + 1)] == newText[^(suffix + 1)]) suffix++;
        if (suffix > 0 && char.IsLowSurrogate(oldText[oldText.Length - suffix])) suffix--;
        return (prefix, suffix);
    }

    private int Remap(int offset, List<Entry> next, int length)
    {
        var old = EntryAt(offset);
        if (old is null) return Math.Min(offset, length);
        foreach (var replacement in next)
        {
            if (ReferenceEquals(replacement.Identity, old.Identity))
                return replacement.Start + RemapLocalOffset(offset - old.Start, old.Text, replacement.Text);
        }
        return Math.Min(offset, length);
    }

    internal static int RemapLocalOffset(int local, string oldText, string newText, bool followsInsertion = false)
    {
        local = Math.Clamp(local, 0, oldText.Length);
        if (oldText == newText) return local;
        var (prefix, suffix) = CommonEdges(oldText, newText);
        if (local > prefix || (followsInsertion && local == prefix && local < oldText.Length &&
            prefix + suffix == oldText.Length && newText.Length > oldText.Length))
            local = local >= oldText.Length - suffix
                ? newText.Length - (oldText.Length - local)
                : prefix;
        return Math.Clamp(local, 0, newText.Length);
    }

    internal void Select(int anchor, int caret)
    {
        int nextAnchor = Math.Clamp(anchor, 0, Text.Length);
        int nextCaret = Math.Clamp(caret, 0, Text.Length);
        if (Anchor == nextAnchor && Caret == nextCaret) return;
        Anchor = nextAnchor;
        Caret = nextCaret;
        Changed?.Invoke(false, true);
    }

    internal int MoveGrapheme(int offset, int direction)
    {
        int index = Array.BinarySearch(_graphemes, offset);
        if (direction < 0)
        {
            index = index >= 0 ? index - 1 : ~index - 1;
            return index >= 0 ? _graphemes[index] : 0;
        }
        index = index >= 0 ? index + 1 : ~index;
        return index < _graphemes.Length ? _graphemes[index] : Text.Length;
    }

    internal void Move(int direction, bool extend)
    {
        int next = !extend && Start != End ? (direction < 0 ? Start : End)
            : MoveGrapheme(Caret, direction);
        Select(extend ? Anchor : next, next);
    }
}
