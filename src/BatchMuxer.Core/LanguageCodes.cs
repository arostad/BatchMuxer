namespace BatchMuxer.Core;

/// <summary>Language helpers. Compares ISO 639-2 (bibliographic or terminological) and IETF tags by primary subtag.</summary>
public static class LanguageCodes
{
    private static readonly Dictionary<string, string> ToBibliographic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "eng", ["de"] = "ger", ["deu"] = "ger", ["fr"] = "fre", ["fra"] = "fre",
        ["es"] = "spa", ["it"] = "ita", ["ja"] = "jpn", ["zh"] = "chi", ["ko"] = "kor",
        ["nl"] = "dut", ["nld"] = "dut", ["sv"] = "swe", ["da"] = "dan", ["no"] = "nor",
        ["fi"] = "fin", ["pt"] = "por", ["ru"] = "rus", ["pl"] = "pol", ["cs"] = "cze",
        ["ces"] = "cze", ["el"] = "gre", ["ell"] = "gre", ["he"] = "heb", ["hi"] = "hin",
        ["hu"] = "hun", ["id"] = "ind", ["ms"] = "may", ["msa"] = "may", ["ro"] = "rum",
        ["ron"] = "rum", ["th"] = "tha", ["tr"] = "tur", ["uk"] = "ukr", ["vi"] = "vie",
        ["ar"] = "ara", ["hr"] = "hrv",
    };

    /// <summary>Normalizes to a lowercase ISO 639-2/B code. Missing becomes "und".</summary>
    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return "und";
        }

        var primary = language.Trim().ToLowerInvariant().Split('-', '_')[0];
        return ToBibliographic.TryGetValue(primary, out var mapped) ? mapped : primary;
    }

    public static bool IsEnglish(string? language, string? languageIetf = null)
    {
        var code = Normalize(!string.IsNullOrWhiteSpace(languageIetf) ? languageIetf : language);
        return code == "eng";
    }

    public static bool IsUndefined(string? language)
    {
        var code = Normalize(language);
        return code is "und" or "zxx" or "";
    }

    public static bool SameLanguage(string? a, string? b) => Normalize(a) == Normalize(b);
}
