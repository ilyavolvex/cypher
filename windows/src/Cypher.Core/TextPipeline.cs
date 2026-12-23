namespace Cypher.Core;

/// <summary>
/// The text rules every dictation goes through, in one order shared by the pasted text and the
/// live preview (Mac: TextPipeline.swift). The full stop (SentenceEnd) and the join with the text
/// around the cursor (Joiner) come after this and only for the pasted text.
/// </summary>
public static class TextPipeline
{
    /// <summary>
    /// <paramref name="languages"/> are the languages the take may be in (see <see cref="Fillers.Candidates"/>).
    /// <paramref name="removeFillers"/>: hesitation sounds, and accidental repeats after the dictionary ran.
    /// <paramref name="removeVerbalFillers"/>: "you know", "I mean" and the like where commas set them apart.
    /// </summary>
    public static string Apply(string text, IReadOnlyList<DictationLanguage> languages, bool removeFillers,
                               bool removeVerbalFillers, IReadOnlyList<DictionaryEntry> entries)
    {
        var s = text;
        if (removeFillers) s = Fillers.Remove(s, languages);
        if (removeVerbalFillers) s = Fillers.RemoveVerbal(s, languages);
        s = SpokenFormatting.Apply(s, languages);
        s = TextTidy.NormalizeSpacingAndPunctuation(s);
        s = Replacements.Apply(s, entries);
        // After the dictionary, so two mishearings of one word that became the same spelling
        // ("clot quote, clot cot" -> "Claude Code, Claude Code") collapse to one.
        var written = entries.Select(e => e.Written).ToList();
        if (removeFillers) s = Stutters.Remove(s, languages, written);
        return TextTidy.Apply(s, languages, new HashSet<string>(written, SwiftText.CanonicalComparer));
    }
}
