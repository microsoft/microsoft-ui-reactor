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
/// typing. Each match therefore falls back to an ordinal match of the two strings,
/// canonically decomposed and cased by the culture, which finds those partial queries and keeps the culture's casing
/// (Turkish "i" still doesn't match "I"). Reactor.Advanced keeps a copy in
/// <c>DataGridText</c>; change both together.
/// </remarks>
internal static class CultureTextComparison
{
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase;

    internal static bool Contains(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IndexOf(source, value, SearchOptions) >= 0
            || Upper(culture, source).Contains(Upper(culture, value), StringComparison.Ordinal);
    }

    internal static bool StartsWith(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IsPrefix(source, value, SearchOptions)
            || Upper(culture, source).StartsWith(Upper(culture, value), StringComparison.Ordinal);
    }

    internal static bool EndsWith(string source, string value, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return culture.CompareInfo.IsSuffix(source, value, SearchOptions)
            || Upper(culture, source).EndsWith(Upper(culture, value), StringComparison.Ordinal);
    }

    // Decomposed (NFD) so "Café" and "Cafe" + U+0301 both contain "CAFE"; the culture's
    // casing keeps Turkish "i" apart from "I". Text with a lone surrogate can't be
    // normalized and is cased as is.
    private static string Upper(CultureInfo culture, string s)
    {
        try { s = s.Normalize(NormalizationForm.FormD); }
        catch (Exception e) when (e is ArgumentException or PlatformNotSupportedException) { }
        return culture.TextInfo.ToUpper(s);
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
