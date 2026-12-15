using System.Diagnostics;
using System.Runtime.CompilerServices;
using Cypher.Core;
using Cypher.Logic.Language;
using Xunit.Abstractions;

namespace Cypher.Logic.Tests.Language;

/// <summary>Where the shipped lists and the fixtures are, found from this source file's path.</summary>
internal static class LanguageData
{
    private static string Here([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    public static string Fixtures => Path.Combine(Here(), "Fixtures");

    public static string Lists => Path.GetFullPath(Path.Combine(Here(), "..", "..", "..", "src", "Cypher.Logic", "Language", "Data"));

    /// <summary>One instance for all tests, so each list loads once.</summary>
    public static readonly RealWords Words = new(Lists);
}

public class RealWordsTests(ITestOutputHelper output)
{
    private static readonly RealWords Words = LanguageData.Words;

    private static bool En(string w) => Words.CheckerFor(DictationLanguage.English)!(w);
    private static bool Ru(string w) => Words.CheckerFor(DictationLanguage.Russian)!(w);

    [Fact]
    public void CaseFollowsTheMacChecker()
    {
        // Measured on the Mac: common words pass in any case, names only with their capital.
        Assert.True(En("the") && En("The") && En("THE"));
        Assert.True(En("London") && En("LONDON"));
        Assert.False(En("london"));
        Assert.True(Ru("Москва"));
        Assert.False(Ru("москва"));
    }

    [Fact]
    public void RussianInflectedFormsAndYo()
    {
        foreach (var w in new[] { "сохранились", "обновления", "перенесём", "перенесем", "ещё", "еще", "её", "ее", "истёк", "истек", "позиций", "договорились" })
            Assert.True(Ru(w), w);
    }

    [Fact]
    public void OtherAlphabetWordsAreJudgedLikeTheMac()
    {
        // The Russian checker passes English terms kept in Latin letters, and fails Latin nonsense.
        Assert.True(Ru("iPhone") && Ru("API") && Ru("and"));
        Assert.False(Ru("Pozwonem"));
        // The English checker never flags Cyrillic.
        Assert.True(En("привет"));
    }

    [Fact]
    public void NonsenseInTheWrongAlphabetIsNotRealWords()
    {
        // English speech decoded in Cyrillic, and Russian speech decoded in Latin (engine-test/run-v1.log).
        // The Mac gives the first two 0.25 ("ласт", "видео") and 0.2 ("диет").
        Assert.Equal(0.25, Words.Share(DictationLanguage.Russian, "Дид юси зе коменд сандер зе ласт видео."));
        Assert.Equal(0.2, Words.Share(DictationLanguage.Russian, "Хебатира диет халфуат хрутох тхеретсортинг."));
        Assert.True(Words.Share(DictationLanguage.English, "Pozwonem na porze.") == 0);
        Assert.Equal(1, Words.Share(DictationLanguage.Russian, "Я записал вступление два раза, потому что звук был грязный."));
        Assert.Equal(1, Words.Share(DictationLanguage.English, "The battery died halfway through the recording."));
    }

    [Fact]
    public void ShareFollowsTheMacForMissingListsAndEmptyTexts()
    {
        Assert.Null(Words.Share(DictationLanguage.Maltese, "Il-kelb"));
        Assert.Null(Words.CheckerFor(DictationLanguage.Maltese));
        Assert.Equal(0, Words.Share(DictationLanguage.English, "16, 17."));
    }

    /// <summary>
    /// Word sets labelled by the macOS spell checker (data/language/label_spelling.swift).
    /// spelling-v1: the Mac language corpus sentences, the wrong-alphabet decodes of
    /// engine-test/run-v1.log and 2000 random Tatoeba words each for English and Russian
    /// (data/language/calibration_set.py); 99.0% overall on 2026-12-04. coverage-v1: 2000 random
    /// Tatoeba words each for the other shipped languages (data/language/coverage_set.py).
    /// </summary>
    [Theory]
    [InlineData("spelling-v1-mac.tsv", 0.985, 0.4)]
    [InlineData("coverage-v1-mac.tsv", 0.95, 0.95)]
    public void AgreesWithTheMacSpellChecker(string fixture, double overall, double perGroup)
    {
        var rows = File.ReadLines(Path.Combine(LanguageData.Fixtures, fixture)).Skip(1)
            .Select(l => l.Split('\t')).ToList();
        int agree = 0;
        var byGroup = new Dictionary<string, (int Agree, int Total)>();
        foreach (var r in rows)
        {
            var language = DictationLanguages.FromCode(r[2])!.Value;
            bool ours = Words.CheckerFor(language)!(r[3]);
            bool same = ours == (r[4] == "1");
            agree += same ? 1 : 0;
            var key = r[0] + " " + r[2];
            var g = byGroup.GetValueOrDefault(key);
            byGroup[key] = (g.Agree + (same ? 1 : 0), g.Total + 1);
        }
        foreach (var (k, (a, t)) in byGroup.OrderBy(p => p.Key)) output.WriteLine($"{k}: {a}/{t}");
        output.WriteLine($"all: {agree}/{rows.Count}");
        Assert.True(agree >= rows.Count * overall, $"{agree}/{rows.Count}");
        // The few wrong-alphabet English words ("Da", "na") are a group of 7; the Mac's English
        // dictionary knows them, ours does not, which only helps the right (Russian) decode.
        Assert.All(byGroup, g => Assert.True(g.Value.Agree >= g.Value.Total * perGroup, g.Key));
    }

    [Fact]
    public void ShippedLanguages()
    {
        var shipped = DictationLanguages.All.Where(Words.Has).Select(l => l.Code());
        Assert.Equal(["de", "en", "es", "fr", "it", "nl", "ru"], shipped.Order());
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ru")]
    [InlineData("de")]
    [InlineData("nl")]
    public void LoadsFastAndSmall(string code)
    {
        var path = Path.Combine(LanguageData.Lists, code + ".words.gz");
        WordList.Load(path); // warm up the JIT, as the app's second dictation would be
        var before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        var list = WordList.Load(path);
        watch.Stop();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"{code}: {list.Count} forms, load {watch.ElapsedMilliseconds} ms, kept {list.MemoryBytes / 1e6:F1} MB, allocated {allocated / 1e6:F1} MB");
        // The budget is 200 ms; the bound is loose so a busy test machine does not fail it.
        Assert.True(watch.ElapsedMilliseconds < 1000);
        Assert.True(list.MemoryBytes < 12_000_000);
    }
}
