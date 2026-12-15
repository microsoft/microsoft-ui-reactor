namespace Microsoft.UI.Reactor.Localization;

/// <summary>
/// Determines text direction for a locale based on CLDR data.
/// </summary>
public static class RtlHelper
{
    // Languages whose default script is written right to left (CLDR likely subtags).
    // "iw" and "ji" are the legacy codes for Hebrew and Yiddish.
    private static readonly HashSet<string> RtlLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        "ar", "arc", "ckb", "dv", "fa", "he", "iw", "ji", "ks", "mzn", "nqo",
        "pnb", "prs", "ps", "sd", "syr", "ug", "ur", "yi",
    };

    // ISO 15924 scripts written right to left. An explicit script subtag wins over
    // the language default, so "pa-Arab-PK" is RTL and "sd-Deva-IN" is LTR.
    private static readonly HashSet<string> RtlScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Adlm", "Arab", "Hebr", "Mand", "Nkoo", "Rohg", "Samr", "Syrc", "Thaa", "Yezi",
    };

    /// <summary>
    /// Returns true if the given locale uses right-to-left script.
    /// Handles bare language codes ("ar"), full BCP 47 tags ("ar-SA"), and tags with an
    /// explicit script subtag ("pa-Arab-PK" is RTL, "ha-Latn-NG" and "sd-Deva-IN" are LTR).
    /// </summary>
    public static bool IsRtlLocale(string locale)
    {
        if (string.IsNullOrEmpty(locale)) return false;
        var subtags = locale.Split('-', '_');
        if (subtags.Length > 1 && subtags[1].Length == 4 && IsAsciiLetters(subtags[1]))
            return RtlScripts.Contains(subtags[1]);
        return RtlLanguages.Contains(subtags[0]);
    }

    private static bool IsAsciiLetters(string s)
    {
        foreach (var c in s)
            if (!char.IsAsciiLetter(c)) return false;
        return true;
    }
}
