using System.Globalization;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// Cuts and caret positions on user text that never land inside a user-perceived
/// character: a surrogate pair (emoji, CJK Extension B-G, GB18030 4-byte characters)
/// or a base character with its combining marks. Lengths stay in UTF-16 code units,
/// the unit every WinUI and Win32 text limit uses.
/// </summary>
internal static class TextElements
{
    /// <summary>
    /// Returns the longest prefix of <paramref name="text"/> that is at most
    /// <paramref name="maxLength"/> UTF-16 code units and ends on a text-element boundary.
    /// </summary>
    internal static string Truncate(string text, int maxLength)
    {
        if (maxLength <= 0) return string.Empty;
        if (text.Length <= maxLength) return text;
        return text.Substring(0, FloorBoundary(text, maxLength));
    }

    /// <summary>
    /// Clamps <paramref name="index"/> to <c>[0, text.Length]</c> and moves it back to
    /// the nearest text-element boundary at or before it.
    /// </summary>
    internal static int SnapCaret(string text, int index)
    {
        if (index <= 0) return 0;
        if (index >= text.Length) return text.Length;
        return FloorBoundary(text, index);
    }

    private static int FloorBoundary(string text, int limit)
    {
        int end = 0;
        while (end < text.Length)
        {
            int next = end + StringInfo.GetNextTextElementLength(text.AsSpan(end));
            if (next > limit) break;
            end = next;
        }
        return end;
    }
}
