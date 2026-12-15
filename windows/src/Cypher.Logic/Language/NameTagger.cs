using Cypher.Core;

namespace Cypher.Logic.Language;

/// <summary>
/// The name check for <see cref="Joiner"/>: whether a dictation opens with a person, place or
/// organisation name, so its capital stays when it continues a sentence. The Mac asks Apple's
/// NLTagger; this asks the English and Russian Hunspell lists, which store names with their
/// capital and every other word in lower case. A first word the list knows only with a capital
/// ("Anna", "London", "Москве", "Microsoft") is a name; one it also knows in lower case ("Will",
/// "Mark", "Вера") is not, and neither is an unknown word.
///
/// Measured 2026-12-04 on 200 test dictations (tests/.../Fixtures/names-v1.txt): it never took a
/// common word for a name, and it misses names that are also common words ("John", "Tom",
/// "Иван") or missing from the lists (most companies). Against the intended answers it scores
/// 86/100 in English and 88/100 in Russian, where the Mac's tagger scores 86 and 63: Apple's
/// tagger finds few Russian names. Agreement with the Mac's own answers is 78 and 75 of 100.
/// The speech model's capital is no help: it capitalises the first word of 392 of 393 takes
/// (engine-test/results-v1.csv), name or not.
/// </summary>
public sealed class NameTagger(Func<WordList?> english, Func<WordList?> russian) : INameTagger
{
    /// <summary>Uses the lists of <paramref name="words"/>, loading them only when first asked.</summary>
    public NameTagger(RealWords words)
        : this(() => words.List(DictationLanguage.English), () => words.List(DictationLanguage.Russian)) { }

    public bool StartsWithName(string text)
    {
        var words = LanguageChoice.Words(text);
        if (words.Count == 0) return false;
        // The Joiner only asks about a first word that starts the text with a capital; a text
        // that opens with punctuation or a digit has a different first word, never lowered.
        var first = WordList.FoldYo(words[0]);
        if (!char.IsUpper(first[0])) return false;
        var list = Script.Cyrillic.Allows(first) ? russian() : Script.Latin.Allows(first) ? english() : null;
        if (list is null) return false;
        var lower = first.ToLowerInvariant();
        if (list.ContainsExact(lower)) return false;
        // "LONDON" is looked up as "London".
        return list.ContainsExact(first) || list.ContainsExact(char.ToUpperInvariant(lower[0]) + lower[1..]);
    }
}
