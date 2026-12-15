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

    // ISO 15924 scripts written right to left, including variants such as Aran (Nastaliq),
    // Syre/Syrj/Syrn (Syriac), Garay (Unicode 16) and historic scripts. An explicit script subtag wins over the
    // language default, so "pa-Arab-PK" is RTL and "sd-Deva-IN" is LTR.
    private static readonly HashSet<string> RtlScripts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Adlm", "Arab", "Aran", "Armi", "Avst", "Chrs", "Cprt", "Elym", "Gara", "Hatr", "Hebr", "Hung",
        "Khar", "Lydi", "Mand", "Mani", "Mend", "Merc", "Mero", "Narb", "Nbat", "Nkoo", "Orkh",
        "Ougr", "Palm", "Phli", "Phlp", "Phlv", "Phnx", "Prti", "Rohg", "Samr", "Sarb", "Sidt", "Sogd", "Sogo",
        "Syrc", "Syre", "Syrj", "Syrn", "Thaa", "Yezi",
    };

    // Language-region pairs whose CLDR likely script differs from the language's default,
    // so a tag without a script subtag still gets the right direction: Arabic script for
    // Punjabi in Pakistan, Uzbek in Afghanistan, Azerbaijani in Iran and Iraq, Tajik in
    // Pakistan, Malay on the Cocos Islands, Hausa in Cameroon and Sudan, Kurdish in Lebanon,
    // Kyrgyz in China, Kazakh in Afghanistan, China, Iran and Mongolia, and Turkmen in
    // Afghanistan and Iran; Devanagari for Sindhi in India; Cyrillic for Uyghur in
    // Kazakhstan and Mongolia.
    private static readonly Dictionary<string, bool> RegionDirection = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pa-PK"] = true, ["uz-AF"] = true, ["az-IR"] = true, ["az-IQ"] = true,
        ["tg-PK"] = true, ["ms-CC"] = true, ["ha-CM"] = true, ["ha-SD"] = true,
        ["ku-LB"] = true, ["ky-CN"] = true, ["kk-AF"] = true, ["kk-CN"] = true,
        ["kk-IR"] = true, ["kk-MN"] = true, ["tk-AF"] = true, ["tk-IR"] = true,
        ["sd-IN"] = false, ["ug-KZ"] = false, ["ug-MN"] = false,
    };

    /// <summary>
    /// Returns true if the given locale uses right-to-left script.
    /// Handles bare language codes ("ar"), full BCP 47 tags ("ar-SA"), tags with an
    /// explicit script subtag ("pa-Arab-PK" is RTL, "ha-Latn-NG" and "sd-Deva-IN" are LTR),
    /// and regions whose usual script differs from the language's ("pa-PK" and "uz-AF" are RTL).
    /// </summary>
    public static bool IsRtlLocale(string locale)
    {
        if (string.IsNullOrEmpty(locale)) return false;
        var subtags = locale.Split('-', '_');
        // Skip extlang subtags (three letters right after the language, e.g. "ms-zmi-Arab").
        int next = 1;
        while (next < subtags.Length && next <= 3 && subtags[next].Length == 3 && IsAsciiLetters(subtags[next]))
            next++;
        if (next < subtags.Length && subtags[next].Length == 4 && IsAsciiLetters(subtags[next]))
            return RtlScripts.Contains(subtags[next]);
        if (next < subtags.Length && RegionDirection.TryGetValue($"{subtags[0]}-{subtags[next]}", out var rtl))
            return rtl;
        return RtlLanguages.Contains(subtags[0]);
    }

    private static bool IsAsciiLetters(string s)
    {
        foreach (var c in s)
            if (!char.IsAsciiLetter(c)) return false;
        return true;
    }
}
