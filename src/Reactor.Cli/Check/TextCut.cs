using System.Globalization;

namespace Microsoft.UI.Reactor.Cli.Check;

/// <summary>
/// Cuts logged text without leaving half of a character: never inside a surrogate pair
/// (an emoji, a CJK Extension B-G character) and never between a letter and its combining
/// marks. The CLI's copy of core's internal <c>TextElements</c>, which it can't reference.
/// </summary>
internal static class TextCut
{
    /// <summary>The longest text-element boundary at or before <paramref name="maxChars"/>.</summary>
    internal static int Floor(string s, int maxChars)
    {
        if (maxChars >= s.Length) return s.Length;
        int end = 0;
        while (end < s.Length)
        {
            int next = end + StringInfo.GetNextTextElementLength(s.AsSpan(end));
            if (next > maxChars) break;
            end = next;
        }
        return end;
    }
}
