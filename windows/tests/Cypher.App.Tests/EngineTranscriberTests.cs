using System.Globalization;
using System.Text;
using Cypher.Core;
using Cypher.Logic.Language;
using Xunit.Abstractions;

namespace Cypher.App.Tests;

// What these prove, with the real model and the cached corpus (engine-test/audio, 394 takes):
// - every take through EngineTranscriber.TranscribeAsync, without word lists, picks the same
//   language and returns the same text as tools/EngineBench's corpus mode computes from the
//   same decodes (DecodeLanguages, LanguageChoice.Choose with no real-word share, OutputText)
// - with the shipped word lists filling the real-word share, as the app runs, no take of four
//   or more words is given the wrong language (EngineBench: 0 of 284 without the lists)
// - one selected alphabet takes the Mac's single-language path: one held decode, no decision
// - the decode fails clearly before the model is loaded
// CYPHER_BENCH_CSV, when set, names an EngineBench corpus csv whose picked and output columns
// every take must match as well (for the one-off proof against the tool's own file).
public sealed class EngineTranscriberTests(ITestOutputHelper output)
{
    private static readonly DictationLanguage[] EnRu = [DictationLanguage.English, DictationLanguage.Russian];

    [NeedsModelFact]
    public async Task WholeCorpusMatchesEngineBenchAndPicksRightWithWordLists()
    {
        var rows = Csv.Read(Paths.Corpus);
        var bench = Environment.GetEnvironmentVariable("CYPHER_BENCH_CSV") is { Length: > 0 } path
            ? Csv.Read(path).ToDictionary(r => r["wav"]) : null;
        var clock = new ManualClock();
        using var transcriber = new EngineTranscriber(null, () => EnRu, clock, threads: 4);
        await transcriber.LoadAsync(Paths.Model);
        var words = new RealWords(Paths.Language);

        int same = 0, benchSame = 0, longTakes = 0, wrongLong = 0, wrongLongWithout = 0, wrongShort = 0;
        var report = new StringBuilder();
        foreach (var row in rows)
        {
            var samples = Wav.Read(Path.Combine(Paths.Audio, row["wav"]));
            var mine = await transcriber.TranscribeAsync(samples, EnRu, null);

            // EngineBench's corpus mode, line for line.
            var d = transcriber.Engine.DecodeLanguages(samples, EnRu);
            var decision = LanguageChoice.Choose(d.Candidates, EnRu, null, DateTimeOffset.Now);
            var benchText = LanguageChoice.OutputText(decision.Language, d.Held[decision.Language].Text, d.Unhinted?.Text);
            if (mine.Decision!.Language == decision.Language && mine.Text == benchText) same++;
            else report.AppendLine($"DIFF {row["wav"]}: bench {decision.Language} \"{benchText}\", transcriber {mine.Decision.Language} \"{mine.Text}\"");
            if (bench is not null && bench[row["wav"]] is var b && b["output"] == mine.Text && b["picked"] == Code(mine.Decision.Language)) benchSame++;

            // As the app runs: the real-word share from the shipped lists.
            var withWords = EngineTranscriber.Choose(d, words, EnRu, null, DateTimeOffset.Now, TimeSpan.Zero);
            bool wrong = Code(withWords.Decision!.Language) != row["truth"];
            bool wrongWithout = Code(decision.Language) != row["truth"];
            if (int.Parse(row["words"], CultureInfo.InvariantCulture) >= 4)
            {
                longTakes++;
                if (wrong) { wrongLong++; report.AppendLine($"WRONG {row["wav"]} ({row["words"]} words, {row["truth"]}): \"{withWords.Text}\""); }
                if (wrongWithout) wrongLongWithout++;
            }
            else if (wrong) wrongShort++;
        }
        output.WriteLine(report.ToString());
        output.WriteLine($"{same}/{rows.Count} takes equal to EngineBench's computation; " +
                         (bench is null ? "" : $"{benchSame}/{rows.Count} equal to {Environment.GetEnvironmentVariable("CYPHER_BENCH_CSV")}; ") +
                         $"wrong picks on 4+ words: {wrongLong}/{longTakes} with word lists, {wrongLongWithout}/{longTakes} without; " +
                         $"wrong picks under 4 words with word lists: {wrongShort}");
        Assert.Equal(rows.Count, same);
        if (bench is not null) Assert.Equal(rows.Count, benchSame);
        Assert.Equal(0, wrongLong);
    }

    [NeedsModelFact]
    public async Task OneAlphabetTakesTheSingleLanguagePath()
    {
        var clock = new ManualClock();
        using var transcriber = new EngineTranscriber(new RealWords(Paths.Language), () => [DictationLanguage.English], clock, threads: 4);
        await transcriber.LoadAsync(Paths.Model);
        var row = Csv.Read(Paths.Corpus).First(r => r["truth"] == "en");
        var samples = Wav.Read(Path.Combine(Paths.Audio, row["wav"]));

        // English and German share the Latin alphabet: one decode serves both.
        var result = await transcriber.TranscribeAsync(samples, [DictationLanguage.English, DictationLanguage.German], null);

        Assert.Null(result.Decision);
        Assert.Equal(1, result.Decodes);
        Assert.Equal(transcriber.Engine.Transcribe(samples, Script.Latin).Text, result.Text);
        Assert.True(transcriber.LoadTime > TimeSpan.Zero);
    }

    [Fact]
    public async Task TranscribingBeforeTheModelLoadedFails()
    {
        using var transcriber = new EngineTranscriber(null, () => EnRu, new ManualClock());
        await Assert.ThrowsAsync<InvalidOperationException>(() => transcriber.TranscribeAsync(new float[16_000], EnRu, null));
    }

    private static string Code(DictationLanguage language) => language == DictationLanguage.English ? "en" : "ru";
}
