using System.Globalization;
using System.Text;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// Search, filter and sort of user-visible text by the rules of the user's culture
/// (<see cref="CultureInfo.CurrentCulture"/>, which follows the Windows region and
/// language settings) instead of by UTF-16 code unit. Culture-aware matching treats
/// canonically equivalent text as equal (precomposed "é" and "e" + U+0301), applies
/// the culture's casing (Turkish dotted and dotless i), and sorts in the culture's
/// collation order (pinyin for zh-CN, "ä" after "z" for sv-SE).
/// </summary>
/// <remarks>
/// A culture match only ends on a character boundary, so a query typed up to a base
/// letter would not find "किताब" from "कित" or "ก่า" from "ก" while the user is still
/// typing. Each match therefore falls back to a partial match: both strings are composed
/// (NFC) and uppercased by the culture, every ordinal hit is a candidate, and a candidate
/// counts only if the culture also calls that span of the source equal to the query. That
/// finds those partial queries, since Devanagari and Thai vowel signs have no precomposed
/// form, while a precomposed letter stays one letter ("Café" and "Cafe" + U+0301 give the
/// same result) and casing stays the culture's (Turkish "İ" doesn't match "ı", and outside
/// Turkish "ı" doesn't match "I"). The fallback only runs when the source holds something a
/// culture match can stop inside of (a combining mark, a format character such as ZWJ, or an
/// emoji skin-tone modifier), so search over plain Latin, CJK or Arabic text costs one culture
/// <c>IndexOf</c> and allocates nothing. Reactor.Advanced keeps a copy in <c>DataGridText</c>;
/// change both together.
/// </remarks>
internal static class CultureTextComparison
{
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase;

    private enum Anchor { Anywhere, Start, End }

    internal static bool Contains(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IndexOf(source, value, SearchOptions) >= 0
            || PartialMatch(culture, source, value, Anchor.Anywhere);
    }

    internal static bool StartsWith(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IsPrefix(source, value, SearchOptions)
            || PartialMatch(culture, source, value, Anchor.Start);
    }

    internal static bool EndsWith(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IsSuffix(source, value, SearchOptions)
            || PartialMatch(culture, source, value, Anchor.End);
    }

    /// <summary>
    /// True when <paramref name="s"/> holds a code point that joins the character before it,
    /// the only way a culture match can stop short of a match the partial fallback finds.
    /// </summary>
    internal static bool HasJoiningCodePoint(string s)
    {
        // Nothing in ASCII joins, and nothing below U+0300 does except the soft hyphen.
        if (Ascii.IsValid(s)) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '\u0300')
            {
                if (c == '\u00AD') return true;
                continue;
            }
            UnicodeCategory category;
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                int codePoint = char.ConvertToUtf32(c, s[++i]);
                if (codePoint is >= 0x1F3FB and <= 0x1F3FF) return true; // emoji skin tones
                category = CharUnicodeInfo.GetUnicodeCategory(codePoint);
            }
            else
            {
                category = CharUnicodeInfo.GetUnicodeCategory(c);
            }
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark or UnicodeCategory.Format)
                return true;
        }
        return false;
    }

    private static bool PartialMatch(CultureInfo culture, string source, string value, Anchor anchor)
    {
        if (!HasJoiningCodePoint(source)) return false;
        var s = Compose(source);
        var v = Compose(value);
        if (v.Length == 0) return true;
        if (v.Length > s.Length) return false;
        var upperS = culture.TextInfo.ToUpper(s);
        var upperV = culture.TextInfo.ToUpper(v);
        // .NET casing is one-to-one per code unit, so indexes line up with the composed text.
        if (upperS.Length != s.Length || upperV.Length != v.Length) return false;

        bool Verified(int at) =>
            at >= 0
            && string.CompareOrdinal(upperS, at, upperV, 0, upperV.Length) == 0
            && culture.CompareInfo.Compare(s, at, v.Length, v, 0, v.Length, SearchOptions) == 0;

        switch (anchor)
        {
            case Anchor.Start: return Verified(0);
            case Anchor.End: return Verified(s.Length - v.Length);
        }
        for (int at = upperS.IndexOf(upperV, StringComparison.Ordinal); at >= 0;
             at = upperS.IndexOf(upperV, at + 1, StringComparison.Ordinal))
        {
            if (Verified(at)) return true;
        }
        return false;
    }

    // Text with a lone surrogate can't be normalized and is compared as is.
    private static string Compose(string s)
    {
        try { return s.Normalize(NormalizationForm.FormC); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return s; }
    }
    /// <summary>
    /// A comparer for sort keys of any type: strings compare in
    /// <paramref name="culture"/>'s collation order (default: the current culture,
    /// captured now so one sort uses one order), anything else falls back to
    /// <see cref="Comparer{T}.Default"/>.
    /// </summary>
    internal static IComparer<object?> SortComparer(CultureInfo? culture = null) =>
        new ValueComparer(culture ?? CultureInfo.CurrentCulture);

    private sealed class ValueComparer(CultureInfo culture) : IComparer<object?>
    {
        private readonly StringComparer _strings = StringComparer.Create(culture, ignoreCase: false);

        public int Compare(object? x, object? y) =>
            x is string a && y is string b
                ? _strings.Compare(a, b)
                : Comparer<object?>.Default.Compare(x, y);
    }
}
