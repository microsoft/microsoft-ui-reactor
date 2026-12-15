using System.Globalization;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// DataGrid search, filter and sort of user text by the rules of the user's culture
/// (<see cref="CultureInfo.CurrentCulture"/>): canonically equivalent text matches,
/// casing follows the culture (Turkish dotted and dotless i), and strings sort in the
/// culture's collation order (pinyin for zh-CN). A match falls back to a partial match so
/// queries that end before a vowel sign with no precomposed form ("कित" in "किताब", "ก" in
/// "ก่า") still match: both strings are composed (NFC) and culture-uppercased, and each
/// ordinal hit counts only if the culture also calls that span equal to the query, so a
/// precomposed letter such as Turkish "İ" stays whole and casing stays the culture's. The
/// fallback only runs when the source holds a combining mark, a format character such as ZWJ,
/// or an emoji skin-tone modifier, so plain cell text costs one culture <c>IndexOf</c>.
/// Mirrors core's internal <c>CultureTextComparison</c>, which Reactor.Advanced does not
/// reach into.
/// </summary>
internal static class DataGridText
{
    internal static bool Contains(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IndexOf(source, value, CompareOptions.IgnoreCase) >= 0
            || PartialMatch(culture, source, value);
    }

    // True when the source holds, or normalizes to, a code point that joins the character
    // before it: the only way a culture match can stop short of a match the partial fallback
    // finds. Checked on the raw text because normalizing allocates even for NFC text.
    private static bool HasJoiningCodePoint(string s)
    {
        // Nothing in ASCII joins, and nothing below U+0300 does except the soft hyphen.
        if (global::System.Text.Ascii.IsValid(s)) return false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '\u0300')
            {
                if (c == '\u00AD') return true;
                continue;
            }
            int codePoint = c;
            UnicodeCategory category;
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                codePoint = char.ConvertToUtf32(c, s[++i]);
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
            if (DecomposesUnderNfc(codePoint)) return true;
        }
        return false;
    }

    // Unicode's composition exclusions: letters NFC keeps decomposed into a base and a mark
    // (U+0958 becomes U+0915 U+093C), so both spellings must reach the fallback. The list is
    // closed by Unicode's normalization stability policy.
    private static bool DecomposesUnderNfc(int cp) => cp switch
    {
        >= 0x0958 and <= 0x095F => true,                                   // Devanagari
        0x09DC or 0x09DD or 0x09DF => true,                                // Bengali
        0x0A33 or 0x0A36 or (>= 0x0A59 and <= 0x0A5B) or 0x0A5E => true,   // Gurmukhi
        0x0B5C or 0x0B5D => true,                                          // Oriya
        0x0F43 or 0x0F4D or 0x0F52 or 0x0F57 or 0x0F5C or 0x0F69 or 0x0F76 or 0x0F78
            or 0x0F93 or 0x0F9D or 0x0FA2 or 0x0FA7 or 0x0FAC or 0x0FB9 => true, // Tibetan
        0x2ADC => true,
        0xFB1D or 0xFB1F or (>= 0xFB2A and <= 0xFB36) or (>= 0xFB38 and <= 0xFB3C) or 0xFB3E
            or 0xFB40 or 0xFB41 or 0xFB43 or 0xFB44 or (>= 0xFB46 and <= 0xFB4E) => true, // Hebrew
        (>= 0x1D15E and <= 0x1D164) or (>= 0x1D1BB and <= 0x1D1C0) => true, // musical symbols
        _ => false,
    };

    private static bool PartialMatch(CultureInfo culture, string source, string value)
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
        for (int at = upperS.IndexOf(upperV, StringComparison.Ordinal); at >= 0;
             at = upperS.IndexOf(upperV, at + 1, StringComparison.Ordinal))
        {
            if (culture.CompareInfo.Compare(s, at, v.Length, v, 0, v.Length, CompareOptions.IgnoreCase) == 0)
                return true;
        }
        return false;
    }

    // Text with a lone surrogate can't be normalized and is compared as is.
    private static string Compose(string s)
    {
        if (global::System.Text.Ascii.IsValid(s)) return s;
        try { return s.Normalize(global::System.Text.NormalizationForm.FormC); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return s; }
    }
    /// <summary>
    /// Strings compare in the collation order of <paramref name="culture"/> (the current
    /// culture when null), captured now so one sort uses one order; anything else falls back
    /// to <see cref="Comparer{T}.Default"/>.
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
