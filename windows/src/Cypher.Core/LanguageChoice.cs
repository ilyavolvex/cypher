using System.Globalization;
using System.Text;

namespace Cypher.Core;

/// <summary>
/// Decides which of the user's languages a dictation was spoken in.
///
/// The engine decodes the same audio once per alphabet (for English and Russian: once held to
/// Latin letters, once to Cyrillic). Held to the wrong alphabet, the model has to pick tokens it
/// does not believe in, so its token probabilities drop, and the text stops being real words.
/// Each candidate's score is
///
///     mean log token probability + share of real words + head start for Latin
///
/// and the highest score wins. The Latin head start was measured on the spoken corpus in the Mac
/// engine tests: accented English decoded in Cyrillic reads like Russian to the model (it simply
/// transliterates), while Russian decoded in Latin breaks down much harder, so without the head
/// start accented English would lose. With it, every corpus take of 4 or more words was right.
/// </summary>
public static class LanguageChoice
{
    /// <summary>
    /// Measured on the corpus (see the Mac engine's language tests): English and Russian takes
    /// are separated around this value, with the gap from 0.6 to 1.3 on long takes.
    /// </summary>
    public const double LatinHeadStart = 0.9;
    /// <summary>Short takes whose scores are closer than this are a coin toss and go to the tie break.</summary>
    public const double TieMargin = 0.3;
    /// <summary>Takes up to this many words count as short.</summary>
    public const int ShortTake = 3;
    /// <summary>The previous dictation's language is followed in a tie if it was this recent (seconds).</summary>
    public const double PreviousWindow = 5 * 60;

    /// <summary>The evidence from one decode.</summary>
    /// <param name="Language">The selected language this decode stands for (one per alphabet).</param>
    /// <param name="MeanLogConfidence">Mean natural log of the token probabilities; 0 is a fully confident decode.</param>
    /// <param name="RealWordShare">Share of words the language's spelling dictionary knows, null without a dictionary.</param>
    public sealed record Candidate(DictationLanguage Language, double MeanLogConfidence, double? RealWordShare, int WordCount);

    public enum Reason { Score, Previous, FirstSelected }

    /// <summary>The Mac app's wording of a reason, for the timing log.</summary>
    public static string RawValue(this Reason reason) => reason switch
    {
        Reason.Score => "score",
        Reason.Previous => "previous",
        _ => "first selected",
    };

    /// <param name="RealWords">Null when real words were left out (a dictionary was missing).</param>
    public sealed record Score(DictationLanguage Language, double Total, double Confidence, double? RealWords);

    public sealed record Decision(DictationLanguage Language, Reason Reason, IReadOnlyList<Score> Scores);

    /// <summary>
    /// Picks the spoken language. <paramref name="selection"/> is the user's languages (for the
    /// first-selected fallback); <paramref name="previous"/> is the last dictation's language and
    /// when it was made.
    /// </summary>
    public static Decision Choose(IReadOnlyList<Candidate> candidates, IReadOnlyList<DictationLanguage> selection,
                                  (DictationLanguage Language, DateTimeOffset At)? previous, DateTimeOffset now)
    {
        // Real words only count when every candidate has a dictionary; otherwise the one with a
        // dictionary would get a bonus the other cannot earn.
        bool useWords = candidates.All(c => c.RealWordShare is not null);
        var scores = candidates.Select(c =>
        {
            double? words = useWords ? c.RealWordShare : null;
            double total = c.MeanLogConfidence + (words ?? 0) + (c.Language.Script() == Script.Latin ? LatinHeadStart : 0);
            return new Score(c.Language, total, c.MeanLogConfidence, words);
        }).ToList();
        var ordered = LanguageSelection.Ordered(selection);
        var first = ordered.Count > 0 ? ordered[0] : candidates.Count > 0 ? candidates[0].Language : DictationLanguage.English;
        if (candidates.Count <= 1)
            return new Decision(candidates.Count > 0 ? candidates[0].Language : first, Reason.Score, scores);
        int words = candidates.Max(c => c.WordCount);
        // Nothing heard in any alphabet: nothing to compare.
        if (words <= 0) return new Decision(first, Reason.FirstSelected, scores);

        // Stable, as Swift's sort is in practice: equal totals keep the candidates' order.
        var ranked = scores.OrderByDescending(s => s.Total).ToList();
        if (words <= ShortTake && ranked[0].Total - ranked[1].Total < TieMargin)
        {
            var close = ranked.Where(s => ranked[0].Total - s.Total < TieMargin).Select(s => s.Language).ToList();
            if (previous is { } p && (now - p.At).TotalSeconds <= PreviousWindow
                && close.Where(l => l.Script() == p.Language.Script()).Cast<DictationLanguage?>().FirstOrDefault() is { } match)
                return new Decision(match, Reason.Previous, scores);
            var fallback = close.Where(l => l.Script() == first.Script()).Cast<DictationLanguage?>().FirstOrDefault() ?? ranked[0].Language;
            return new Decision(fallback, Reason.FirstSelected, scores);
        }
        return new Decision(ranked[0].Language, Reason.Score, scores);
    }

    /// <summary>
    /// The text to paste for the winner. For a non-Latin winner the unhinted decode is better
    /// when it is mostly in the winner's alphabet: the model then leaves English terms such as
    /// "iPhone" or "FBS" in Latin letters, which the hinted decode would spell out in Cyrillic
    /// ("айфон"). When it is mostly Latin it drifted, and the hinted decode is used.
    /// </summary>
    public static string OutputText(DictationLanguage winner, string hinted, string? unhinted)
    {
        if (winner.Script() == Script.Latin || unhinted is null) return hinted;
        var all = Words(unhinted);
        int latin = all.Count(w => Script.Latin.Allows(w));
        int own = all.Count(w => winner.Script().Allows(w));
        if (!(own > 0 && latin + own == all.Count && (double)latin <= (double)all.Count / 3)) return hinted;
        return unhinted;
    }

    /// <summary>
    /// Letter runs in <paramref name="text"/>; digits and punctuation are not words. A letter is
    /// what Foundation's CharacterSet.letters holds: categories L and M, scalar by scalar, so a
    /// combining accent stays inside its word.
    /// </summary>
    public static IReadOnlyList<string> Words(string text)
    {
        var words = new List<string>();
        var run = new StringBuilder();
        foreach (var r in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(r);
            bool letter = category <= UnicodeCategory.OtherLetter
                          || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
            if (letter) run.Append(r.ToString());
            else if (run.Length > 0) { words.Add(run.ToString()); run.Clear(); }
        }
        if (run.Length > 0) words.Add(run.ToString());
        return words;
    }

    /// <summary>Share of words <paramref name="isWord"/> accepts, or null for a text without words.</summary>
    public static double? RealWordShare(string text, Func<string, bool> isWord)
    {
        var all = Words(text);
        if (all.Count == 0) return null;
        return (double)all.Count(isWord) / all.Count;
    }

    /// <summary>
    /// Mean natural log of the token probabilities. Probabilities are floored so a single zero
    /// cannot make the mean infinite; no tokens at all counts as a very poor decode.
    /// </summary>
    public static double MeanLogConfidence(IReadOnlyList<float> confidences)
    {
        if (confidences.Count == 0) return -9;
        double sum = 0;
        foreach (var c in confidences) sum += Math.Log(Math.Max((double)c, 1e-4));
        return sum / confidences.Count;
    }

    /// <summary>
    /// Whether every character of <paramref name="text"/> fits this alphabet the way the engine's
    /// hint judges it: digits, punctuation and currency signs fit every alphabet, ASCII letters
    /// only Latin. When the unhinted decode passes, the hinted decode would be identical and need
    /// not be run.
    /// </summary>
    public static bool Allows(this Script script, string text)
    {
        foreach (var s in text.EnumerateRunes())
        {
            int v = s.Value;
            if (Rune.GetUnicodeCategory(s) == UnicodeCategory.CurrencySymbol) continue;
            bool asciiLetter = v is >= 0x41 and <= 0x5A or >= 0x61 and <= 0x7A;
            if (v < 0x80)
            {
                if (script == Script.Latin || !asciiLetter) continue;
                return false;
            }
            bool fits = script switch
            {
                Script.Latin => v is >= 0xA0 and <= 0x24F or >= 0x300 and <= 0x36F or >= 0x1E00 and <= 0x1EFF,
                Script.Cyrillic => v is >= 0x400 and <= 0x4FF,
                _ => v is >= 0x370 and <= 0x3FF or >= 0x1F00 and <= 0x1FFF,
            };
            if (!fits) return false;
        }
        return true;
    }
}
