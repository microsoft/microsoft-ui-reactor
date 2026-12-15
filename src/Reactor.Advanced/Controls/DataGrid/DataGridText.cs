using System.Globalization;

namespace Microsoft.UI.Reactor.Controls;

/// <summary>
/// DataGrid search, filter and sort of user text by the rules of the user's culture
/// (<see cref="CultureInfo.CurrentCulture"/>): canonically equivalent text matches,
/// casing follows the culture (Turkish dotted and dotless i), and strings sort in the
/// culture's collation order (pinyin for zh-CN). A match falls back to an ordinal match
/// of the culture-uppercased strings so partial queries that end before a combining
/// mark ("कित" in "किताब", "ก" in "ก่า") still match. Mirrors core's internal
/// <c>CultureTextComparison</c>, which Reactor.Advanced does not reach into.
/// </summary>
internal static class DataGridText
{
    internal static bool Contains(string source, string value)
    {
        var culture = CultureInfo.CurrentCulture;
        return culture.CompareInfo.IndexOf(source, value, CompareOptions.IgnoreCase) >= 0
            || culture.TextInfo.ToUpper(source).Contains(culture.TextInfo.ToUpper(value), StringComparison.Ordinal);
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
