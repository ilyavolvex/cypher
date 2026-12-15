using Cypher.Core;

namespace Cypher.Logic.Language;

/// <summary>
/// The real-word check for <see cref="LanguageChoice"/>, from the word lists shipped with the app.
/// On the Mac this is the system spell checker; Windows only checks languages the user installed,
/// so Russian could not be relied on. Lists load on first use, once, from any thread.
///
/// Languages without a shipped list get no check (null), as on the Mac for a language without a
/// spelling dictionary; LanguageChoice then leaves real words out for every candidate.
/// </summary>
public sealed class RealWords
{
    private readonly string _directory;
    private readonly Dictionary<DictationLanguage, Lazy<WordList?>> _lists = new();

    /// <param name="directory">The folder holding the <c>&lt;code&gt;.words.gz</c> files.</param>
    public RealWords(string directory)
    {
        _directory = directory;
        foreach (var language in DictationLanguages.All)
        {
            var path = Path.Combine(directory, language.Code() + ".words.gz");
            _lists[language] = new Lazy<WordList?>(() => File.Exists(path) ? WordList.Load(path) : null,
                                                   LazyThreadSafetyMode.ExecutionAndPublication);
        }
    }

    /// <summary>Whether a list ships for <paramref name="language"/>, without loading it.</summary>
    public bool Has(DictationLanguage language) => File.Exists(Path.Combine(_directory, language.Code() + ".words.gz"));

    /// <summary>The list of <paramref name="language"/>, loaded on first use; null when none ships.</summary>
    public WordList? List(DictationLanguage language) => _lists[language].Value;

    /// <summary>
    /// The candidate's real-word share as the Mac computes it: null without a list for the
    /// language, 0 for a text without words, otherwise the share of known words.
    /// </summary>
    public double? Share(DictationLanguage language, string text)
    {
        var check = CheckerFor(language);
        if (check is null) return null;
        return LanguageChoice.RealWordShare(text, check) ?? 0;
    }

    /// <summary>The per-word check for <paramref name="language"/>, or null when no list ships for it.</summary>
    public Func<string, bool>? CheckerFor(DictationLanguage language)
    {
        if (!Has(language)) return null;
        var script = language.Script();
        return word =>
        {
            if (script.Allows(word)) return List(language)!.Contains(word);
            // A word in another alphabet. Measured on the Mac: the English checker passes any
            // Cyrillic word, and the Russian checker passes English terms such as "iPhone",
            // "API" or "and" but not every Latin word ("house" and "Hetzner" fail). The decodes
            // of a Cyrillic language keep English terms in Latin, so they are judged by the
            // English list, the nearest thing to the Mac's behaviour that ships.
            if (script == Script.Latin) return true;
            return List(DictationLanguage.English)?.Contains(word) ?? false;
        };
    }
}
