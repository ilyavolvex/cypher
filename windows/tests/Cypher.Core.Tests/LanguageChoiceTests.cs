// Ported from dictation-own/Tests/DictationCoreTests/LanguageChoiceTests.swift, case for case.
// Test list, written before the code (Mac):
// Choosing the language
// - English speech: the Latin decode is confident and real words, the Cyrillic one is not: English
// - Russian speech: the Cyrillic decode wins even though the Latin decode gets the Latin head start
// - accented English that the model writes as Cyrillic look-alike words: the Latin head start
//   (measured on the corpus) still picks English when the Cyrillic text is not real Russian
// - a missing dictionary for one language leaves real words out for every candidate, so one
//   missing dictionary cannot tilt the choice
// - one candidate only (one alphabet selected): that one, no tie break
// - no candidates with words (silence): the first selected language
// Short takes
// - a short take with a clear score keeps the score's choice, whatever came before
// - a short take with close scores stays with the previous dictation's language if it was within
//   five minutes
// - the same take with the previous dictation older than five minutes takes the first selected language
// - a long take with close scores is decided by the score, not by the tie break
// - the previous language maps to its alphabet's candidate (Ukrainian before counts for the Cyrillic decode)
// Evidence helpers
// - real word share counts letter words only and ignores digits and punctuation
// - mean log confidence of no tokens is very low, not a crash
// - script check: Latin text with digits passes Latin and fails Cyrillic; Cyrillic text with
//   digits passes Cyrillic; ASCII letters fail Cyrillic; "€" passes both
// - output text for a Cyrillic winner keeps the unhinted decode when it is mostly Cyrillic (English
//   terms like "iPhone" stay in Latin), and uses the hinted decode when the unhinted one is mostly Latin
// - output text for a Latin winner is always the hinted Latin decode
// Selection
// - first selection: English, the old single choice, and supported preferred and keyboard languages
// - an existing selection is kept as is (order normalised), unknown codes dropped
// - "auto" from the old setting adds nothing
// - one decode per alphabet: English and German share one Latin decode; English and Russian get two
// - languages sharing an alphabet are reported as indistinguishable

using static Cypher.Core.DictationLanguage;
using C = Cypher.Core.LanguageChoice.Candidate;

namespace Cypher.Core.Tests;

public class LanguageChoiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    private static readonly DictationLanguage[] EnRu = [English, Russian];

    private static C En(double log, double? words, int count = 8) => new(English, log, words, count);
    private static C Ru(double log, double? words, int count = 8) => new(Russian, log, words, count);
    private static DateTimeOffset Ago(double seconds) => Now.AddSeconds(-seconds);

    // Values below are taken from corpus rows (rounded).
    [Fact]
    public void EnglishSpeech()
    {
        var d = LanguageChoice.Choose([En(-0.05, 1.0), Ru(-1.3, 0.78)], EnRu, null, Now);
        Assert.Equal(English, d.Language);
        Assert.Equal(LanguageChoice.Reason.Score, d.Reason);
    }

    [Fact]
    public void RussianSpeech() =>
        Assert.Equal(Russian, LanguageChoice.Choose([En(-1.6, 0.4), Ru(-0.1, 1.0)], EnRu, null, Now).Language);

    [Fact]
    public void AccentedEnglishWrittenAsCyrillic()
    {
        // Lesya, "The new build is running...": the model favoured Cyrillic, yet the Cyrillic text
        // is not Russian ("Сенобилдайс раненын ...").
        Assert.Equal(English, LanguageChoice.Choose([En(-0.9, 0.62), Ru(-0.42, 0.30)], EnRu, null, Now).Language);
    }

    [Fact]
    public void MissingDictionaryIsNeutral()
    {
        // Real-word share would favour Russian; without the English dictionary it must not count at all.
        var withBoth = LanguageChoice.Choose([En(-0.5, 0.2), Ru(-0.3, 1.0)], EnRu, null, Now);
        var missing = LanguageChoice.Choose([En(-0.5, null), Ru(-0.3, 1.0)], EnRu, null, Now);
        Assert.Equal(Russian, withBoth.Language);
        Assert.Equal(English, missing.Language);
        Assert.All(missing.Scores, s => Assert.Null(s.RealWords));
    }

    [Fact]
    public void SingleCandidate()
    {
        var d = LanguageChoice.Choose([Ru(-2, 0, count: 1)], [Russian], (English, Now), Now);
        Assert.Equal(Russian, d.Language);
        Assert.Equal(LanguageChoice.Reason.Score, d.Reason);
    }

    [Fact]
    public void SilenceTakesFirstSelected()
    {
        var d = LanguageChoice.Choose([En(-9, null, count: 0), Ru(-9, null, count: 0)], [Russian, English], null, Now);
        Assert.Equal(English, d.Language); // picker order puts English first
    }

    [Fact]
    public void ClearShortTakeIgnoresPrevious()
    {
        // "Да": Cyrillic decode clearly better.
        var d = LanguageChoice.Choose([En(-3.2, 0, count: 1), Ru(-0.05, 1, count: 1)], EnRu, (English, Ago(10)), Now);
        Assert.Equal(Russian, d.Language);
        Assert.Equal(LanguageChoice.Reason.Score, d.Reason);
    }

    /// <summary>Scores within the margin: "Не сейчас" by a non-native voice scored this close.</summary>
    private static C[] CloseShort() => [En(-1.0, 0.5, count: 2), Ru(-0.05, 0.5, count: 2)];

    [Fact]
    public void CloseShortTakeFollowsRecentPrevious()
    {
        var d = LanguageChoice.Choose(CloseShort(), EnRu, (Russian, Ago(120)), Now);
        Assert.Equal(Russian, d.Language);
        Assert.Equal(LanguageChoice.Reason.Previous, d.Reason);
        var e = LanguageChoice.Choose(CloseShort(), EnRu, (English, Ago(120)), Now);
        Assert.Equal(English, e.Language);
    }

    [Fact]
    public void CloseShortTakeWithOldPreviousTakesFirstSelected()
    {
        var d = LanguageChoice.Choose(CloseShort(), EnRu, (Russian, Ago(600)), Now);
        Assert.Equal(English, d.Language);
        Assert.Equal(LanguageChoice.Reason.FirstSelected, d.Reason);
        var none = LanguageChoice.Choose(CloseShort(), EnRu, null, Now);
        Assert.Equal(LanguageChoice.Reason.FirstSelected, none.Reason);
    }

    [Fact]
    public void CloseLongTakeUsesScore()
    {
        var d = LanguageChoice.Choose([En(-1.0, 0.5, count: 6), Ru(-0.05, 0.5, count: 6)], EnRu, (English, Ago(10)), Now);
        Assert.Equal(LanguageChoice.Reason.Score, d.Reason);
        Assert.Equal(Russian, d.Language);
    }

    [Fact]
    public void PreviousMapsToItsAlphabet()
    {
        var d = LanguageChoice.Choose(CloseShort(), [English, Russian, Ukrainian], (Ukrainian, Ago(30)), Now);
        Assert.Equal(Russian, d.Language); // the Cyrillic candidate stands for every Cyrillic language
        Assert.Equal(LanguageChoice.Reason.Previous, d.Reason);
    }

    [Fact]
    public void RealWordShare()
    {
        var share = LanguageChoice.RealWordShare("Купи iPhone 16, ok?", w => w is "Купи" or "ok");
        Assert.Equal(2.0 / 3.0, share);
        Assert.Null(LanguageChoice.RealWordShare("16, 17.", _ => true));
        Assert.Equal(["e", "mail", "it", "s"], LanguageChoice.Words("e-mail, it's 25"));
    }

    [Fact]
    public void MeanLogConfidence()
    {
        Assert.True(LanguageChoice.MeanLogConfidence([]) < -5);
        Assert.True(Math.Abs(LanguageChoice.MeanLogConfidence([1, 1]) - 0) < 1e-9);
        Assert.True(double.IsFinite(LanguageChoice.MeanLogConfidence([0])));
    }

    [Fact]
    public void ScriptCheck()
    {
        Assert.True(Script.Latin.Allows("Send it at 17:00, okay?"));
        Assert.False(Script.Cyrillic.Allows("Send it"));
        Assert.True(Script.Cyrillic.Allows("Скинь в 17:00, ладно?"));
        Assert.False(Script.Latin.Allows("Скинь"));
        Assert.True(Script.Latin.Allows("12 €") && Script.Cyrillic.Allows("12 €"));
        Assert.True(Script.Greek.Allows("Καλημέρα"));
    }

    [Fact]
    public void CyrillicWinnerKeepsLatinTerms()
    {
        const string unhinted = "Купи iPhone 16 Pro, он стоит 1200 евро.";
        const string hinted = "Купи айфон 16 Про, он стоит 1200 евро.";
        Assert.Equal(unhinted, LanguageChoice.OutputText(Russian, hinted, unhinted));
        // Mostly Latin: the unhinted decode drifted, so the Cyrillic decode is the one to use.
        Assert.Equal("Так окей давай", LanguageChoice.OutputText(Russian, "Так окей давай", "Tak, okay, dabei"));
        Assert.Equal("Да.", LanguageChoice.OutputText(Russian, "Да.", null));
    }

    [Fact]
    public void LatinWinnerUsesHinted()
    {
        Assert.Equal("Damn, cypher", LanguageChoice.OutputText(English, "Damn, cypher", "Дэм, сайфер"));
        Assert.Equal("Send it.", LanguageChoice.OutputText(English, "Send it.", "Send it."));
    }
}

public class LanguageSelectionTests
{
    [Fact]
    public void FirstSelection()
    {
        Assert.Equal([English, Russian], LanguageSelection.Load(null, null, ["en-FI", "ru-FI"], []));
        Assert.Equal([English, Russian], LanguageSelection.Load(null, "en", ["en-FI"], ["ru", "en"]));
        Assert.Equal([English, German], LanguageSelection.Load(null, "de", ["ja-JP"], []));
        Assert.Equal([English], LanguageSelection.Load(null, null, ["zh-Hans"], []));
    }

    [Fact]
    public void AutoAddsNothing() => Assert.Equal([English], LanguageSelection.Load(null, "auto", [], []));

    [Fact]
    public void StoredSelectionKept()
    {
        Assert.Equal([Russian], LanguageSelection.Load(["ru"], "en", ["en-US"], []));
        Assert.Equal([English, Russian], LanguageSelection.Load(["ru", "xx", "en"], null, [], []));
        // Only unknown codes stored: treated as no selection.
        Assert.Equal([English], LanguageSelection.Load(["xx"], null, [], []));
    }

    [Fact]
    public void OneDecodePerAlphabet()
    {
        Assert.Equal([English], LanguageSelection.Decodes([English, German]));
        Assert.Equal([English, Russian], LanguageSelection.Decodes([Russian, English]));
        Assert.Equal([German, Russian], LanguageSelection.Decodes([German, Ukrainian, Russian]));
    }

    [Fact]
    public void Indistinguishable()
    {
        Assert.Empty(LanguageSelection.Indistinguishable([English, Russian]));
        var groups = LanguageSelection.Indistinguishable([English, German, Russian]);
        Assert.Single(groups);
        Assert.Equal([English, German], groups[0]);
    }

    [Fact]
    public void LocaleCodes()
    {
        Assert.Equal(Russian, DictationLanguages.FromLocale("ru-FI"));
        Assert.Equal(English, DictationLanguages.FromLocale("en_GB"));
        Assert.Equal(Portuguese, DictationLanguages.FromLocale("pt-BR"));
        Assert.Null(DictationLanguages.FromLocale("ja"));
    }
}
