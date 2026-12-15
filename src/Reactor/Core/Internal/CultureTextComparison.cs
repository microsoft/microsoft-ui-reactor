using System.Globalization;

namespace Microsoft.UI.Reactor.Core.Internal;

/// <summary>
/// Search, filter and sort of user-visible text by the rules of the user's culture
/// (<see cref="CultureInfo.CurrentCulture"/>, which follows the Windows region and
/// language settings) instead of by UTF-16 code unit. Culture-aware matching treats
/// canonically equivalent text as equal (precomposed "é" and "e" + U+0301), applies
/// the culture's casing (Turkish dotted and dotless i), and sorts in the culture's
/// collation order (pinyin for zh-CN, "ä" after "z" for sv-SE).
/// </summary>
internal static class CultureTextComparison
{
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase;

    internal static bool Contains(string source, string value, CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentCulture).CompareInfo.IndexOf(source, value, SearchOptions) >= 0;

    internal static bool StartsWith(string source, string value, CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentCulture).CompareInfo.IsPrefix(source, value, SearchOptions);

    internal static bool EndsWith(string source, string value, CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentCulture).CompareInfo.IsSuffix(source, value, SearchOptions);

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
