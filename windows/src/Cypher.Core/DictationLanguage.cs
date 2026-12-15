namespace Cypher.Core;

/// <summary>
/// A language the user speaks. Parakeet v3 is multilingual and, left alone, sometimes writes
/// English speech in Cyrillic letters or Russian speech in Latin letters. A language hint makes
/// the engine prefer tokens in that language's alphabet (Latin, Cyrillic or Greek). The codes
/// (<see cref="DictationLanguages.Code"/>) are the engine's language codes. The list is the 25
/// languages the model was trained on. The engine's hint also accepts Bosnian, Belarusian and
/// Serbian, but only as alphabets: the model has no training in them, so they are not offered.
/// </summary>
/// <remarks>Declared in the Mac app's order, which is the order of <see cref="DictationLanguages.All"/>.</remarks>
public enum DictationLanguage
{
    English, Bulgarian, Croatian, Czech, Danish, Dutch, Estonian, Finnish, French, German, Greek, Hungarian,
    Italian, Latvian, Lithuanian, Maltese, Polish, Portuguese, Romanian, Russian, Slovak, Slovenian, Spanish,
    Swedish, Ukrainian,
}

/// <summary>An alphabet the engine's hint can hold the text to.</summary>
public enum Script { Latin, Cyrillic, Greek }

public static class DictationLanguages
{
    /// <summary>Every language, in declaration order (Swift's allCases).</summary>
    public static readonly IReadOnlyList<DictationLanguage> All = Enum.GetValues<DictationLanguage>();

    private static readonly Dictionary<DictationLanguage, string> Codes = new()
    {
        [DictationLanguage.English] = "en", [DictationLanguage.Bulgarian] = "bg", [DictationLanguage.Croatian] = "hr",
        [DictationLanguage.Czech] = "cs", [DictationLanguage.Danish] = "da", [DictationLanguage.Dutch] = "nl",
        [DictationLanguage.Estonian] = "et", [DictationLanguage.Finnish] = "fi", [DictationLanguage.French] = "fr",
        [DictationLanguage.German] = "de", [DictationLanguage.Greek] = "el", [DictationLanguage.Hungarian] = "hu",
        [DictationLanguage.Italian] = "it", [DictationLanguage.Latvian] = "lv", [DictationLanguage.Lithuanian] = "lt",
        [DictationLanguage.Maltese] = "mt", [DictationLanguage.Polish] = "pl", [DictationLanguage.Portuguese] = "pt",
        [DictationLanguage.Romanian] = "ro", [DictationLanguage.Russian] = "ru", [DictationLanguage.Slovak] = "sk",
        [DictationLanguage.Slovenian] = "sl", [DictationLanguage.Spanish] = "es", [DictationLanguage.Swedish] = "sv",
        [DictationLanguage.Ukrainian] = "uk",
    };

    private static readonly Dictionary<string, DictationLanguage> ByCode = Codes.ToDictionary(p => p.Value, p => p.Key);

    /// <summary>
    /// Three-letter ISO 639-2 codes (terminology and bibliographic) of the supported languages.
    /// Apple's Locale maps them to the two-letter code ("ukr" and "rus_RU" read as Ukrainian and
    /// Russian); the table gives the port the same answers for the languages that matter here.
    /// </summary>
    private static readonly Dictionary<string, string> ThreeLetter = new()
    {
        ["eng"] = "en", ["bul"] = "bg", ["hrv"] = "hr", ["ces"] = "cs", ["cze"] = "cs", ["dan"] = "da", ["nld"] = "nl",
        ["dut"] = "nl", ["est"] = "et", ["fin"] = "fi", ["fra"] = "fr", ["fre"] = "fr", ["deu"] = "de", ["ger"] = "de",
        ["ell"] = "el", ["gre"] = "el", ["hun"] = "hu", ["ita"] = "it", ["lav"] = "lv", ["lit"] = "lt", ["mlt"] = "mt",
        ["pol"] = "pl", ["por"] = "pt", ["ron"] = "ro", ["rum"] = "ro", ["rus"] = "ru", ["slk"] = "sk", ["slo"] = "sk",
        ["slv"] = "sl", ["spa"] = "es", ["swe"] = "sv", ["ukr"] = "uk",
    };

    /// <summary>The engine's language code (the Swift raw value).</summary>
    public static string Code(this DictationLanguage language) => Codes[language];

    /// <summary>The language for an engine code, or null when the code is not one of the 25.</summary>
    public static DictationLanguage? FromCode(string code) => ByCode.TryGetValue(code, out var l) ? l : null;

    /// <summary>
    /// The language for a locale identifier such as "ru-FI" or "en_GB", if the engine supports
    /// it. Only the language part counts, in any letter case, as with Apple's Locale.
    /// </summary>
    public static DictationLanguage? FromLocale(string identifier)
    {
        int end = identifier.IndexOfAny(['-', '_', '@']);
        var code = (end < 0 ? identifier : identifier[..end]).ToLowerInvariant();
        if (ThreeLetter.TryGetValue(code, out var two)) code = two;
        return FromCode(code);
    }

    /// <summary>The alphabet the engine's hint keeps the text in.</summary>
    public static Script Script(this DictationLanguage language) => language switch
    {
        DictationLanguage.Russian or DictationLanguage.Ukrainian or DictationLanguage.Bulgarian => Cypher.Core.Script.Cyrillic,
        DictationLanguage.Greek => Cypher.Core.Script.Greek,
        _ => Cypher.Core.Script.Latin,
    };

    /// <summary>The plain English name, as shown in the picker.</summary>
    public static string Name(this DictationLanguage language) => language.ToString();

    /// <summary>English on top, the rest alphabetically (ordinal, as Swift compares these ASCII names).</summary>
    public static readonly IReadOnlyList<DictationLanguage> PickerOrder =
        [DictationLanguage.English, .. All.Where(l => l != DictationLanguage.English).OrderBy(l => l.Name(), StringComparer.Ordinal)];
}

/// <summary>The set of languages the user speaks, stored as engine codes.</summary>
public static class LanguageSelection
{
    /// <summary>
    /// Reads the stored selection, or builds the first one.
    ///
    /// <paramref name="stored"/> is the multi-language setting; when it holds at least one known
    /// code it is used as is. Otherwise (a fresh install, or the update from the single Language
    /// setting) the selection is English, the old single choice if it named a language, and
    /// every supported language among the system's preferred languages and keyboard input
    /// sources: a machine set up with Russian in either clearly belongs to someone who speaks it.
    /// </summary>
    public static IReadOnlyList<DictationLanguage> Load(IEnumerable<string>? stored, string? legacy,
                                                        IEnumerable<string> preferred, IEnumerable<string> keyboards)
    {
        var known = (stored ?? []).Select(DictationLanguages.FromCode).OfType<DictationLanguage>().ToList();
        if (known.Count > 0) return Ordered(known);
        var picked = new List<DictationLanguage> { DictationLanguage.English };
        if (legacy is not null && DictationLanguages.FromCode(legacy) is { } old) picked.Add(old);
        picked.AddRange(preferred.Concat(keyboards).Select(DictationLanguages.FromLocale).OfType<DictationLanguage>());
        return Ordered(picked);
    }

    /// <summary>Picker order without duplicates, so "the first selected language" is stable.</summary>
    public static IReadOnlyList<DictationLanguage> Ordered(IEnumerable<DictationLanguage> languages)
    {
        var set = languages.ToHashSet();
        return DictationLanguages.PickerOrder.Where(set.Contains).ToList();
    }

    /// <summary>
    /// One decode per alphabet: the engine's hint only filters by alphabet, so English and
    /// German, for example, decode identically and one Latin decode serves both. The language
    /// kept for an alphabet is the first selected one that uses it.
    /// </summary>
    public static IReadOnlyList<DictationLanguage> Decodes(IEnumerable<DictationLanguage> selection)
    {
        var seen = new HashSet<Script>();
        return Ordered(selection).Where(l => seen.Add(l.Script())).ToList();
    }

    /// <summary>
    /// Selected languages that share an alphabet with an earlier selected one, so they cannot be
    /// told apart from it. Empty in the common case.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<DictationLanguage>> Indistinguishable(IEnumerable<DictationLanguage> selection) =>
        Ordered(selection).GroupBy(l => l.Script())
            .Where(g => g.Count() > 1)
            .Select(g => Ordered(g))
            .OrderBy(g => g[0].Name(), StringComparer.Ordinal)
            .ToList();
}
