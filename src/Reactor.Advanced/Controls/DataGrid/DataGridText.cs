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
/// precomposed letter such as Turkish "İ" stays whole and casing stays the culture's.
/// Mirrors core's internal <c>CultureTextComparison</c>, which Reactor.Advanced does not
/// reach into.
/// </summary>
internal static class DataGridText
{
    internal static bool Contains(string source, string value)
    {
        var culture = CultureInfo.CurrentCulture;
        return culture.CompareInfo.IndexOf(source, value, CompareOptions.IgnoreCase) >= 0
            || PartialMatch(culture, source, value);
    }

    private static bool PartialMatch(CultureInfo culture, string source, string value)
    {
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
        try { return s.Normalize(global::System.Text.NormalizationForm.FormC); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { return s; }
    }

    /// <summary>
    /// Strings compare in the current culture's collation order, captured now so one
    /// sort uses one order; anything else falls back to <see cref="Comparer{T}.Default"/>.
    /// </summary>
    internal static IComparer<object?> SortComparer() => new ValueComparer(CultureInfo.CurrentCulture);

    private sealed class ValueComparer(CultureInfo culture) : IComparer<object?>
    {
        private readonly StringComparer _strings = StringComparer.Create(culture, ignoreCase: false);

        public int Compare(object? x, object? y) =>
            x is string a && y is string b
                ? _strings.Compare(a, b)
                : Comparer<object?>.Default.Compare(x, y);
    }
}
