using Cypher.Logic.Language;
using Cypher.Logic.Model;
using Xunit.Abstractions;

namespace Cypher.App.Tests;

// The speech part of the Windows self-test, run here on the real model and the shipped phrases:
// both phrases give their expected text, the model files pass against the shipped manifest
// (which also proves the manifest's sizes and hashes are those of the files the engine was
// measured with), and a missing model is reported, not thrown.
public sealed class ModelSelfTestTests(ITestOutputHelper output)
{
    private static string Phrases => Path.Combine(Paths.Root, "src/Cypher.Win/Assets", ModelSelfTest.AssetFolder);

    [NeedsModelFact]
    public async Task PhrasesGiveTheirTextAndTheModelMatchesTheManifest()
    {
        var lines = await ModelSelfTest.RunAsync(ModelManifest.ParakeetInt8, Paths.Model, Phrases, new RealWords(Paths.Language), new ManualClock());
        foreach (var line in lines) output.WriteLine(line);
        Assert.Equal(4, lines.Count(l => l.Contains("sha256 ok", StringComparison.Ordinal)));
        Assert.Equal(2, lines.Count(l => l.StartsWith("Transcription", StringComparison.Ordinal) && l.Contains(": ok,", StringComparison.Ordinal)));
        Assert.Contains(lines, l => l.Contains("chose en", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("chose ru", StringComparison.Ordinal));
    }

    [NeedsModelFact]
    public async Task LiveTextReportsTicksWithoutWords()
    {
        var lines = await ModelSelfTest.LiveTextAsync(Paths.Model, Phrases, new RealWords(Paths.Language), new ManualClock());
        foreach (var line in lines) output.WriteLine(line);
        Assert.Equal(3, lines.Count);
        Assert.StartsWith($"Live text: {ModelSelfTest.LiveTextSeconds} ticks over {ModelSelfTest.LiveTextSeconds} s of audio", lines[0], StringComparison.Ordinal);
        Assert.Contains($"{Environment.ProcessorCount} logical processors", lines[0], StringComparison.Ordinal);
        Assert.Contains("tick mean", lines[1], StringComparison.Ordinal);
        // No words of the phrase: the transcription check already prints them.
        Assert.DoesNotContain(lines, l => l.Contains("script", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MissingModelIsReported()
    {
        var lines = await ModelSelfTest.RunAsync(ModelManifest.ParakeetInt8, Path.Combine(Path.GetTempPath(), "no-model-" + Guid.NewGuid()),
                                                 Phrases, new RealWords(Paths.Language), new ManualClock());
        Assert.Contains(lines, l => l.Contains("MISSING", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void ManifestTotalIsWhatTheWindowsSay()
    {
        Assert.Equal(670_576_784, ModelManifest.ParakeetInt8.TotalBytes);
        Assert.Equal(671, ModelDownloader.Megabytes(ModelManifest.ParakeetInt8.TotalBytes));
        Assert.All(ModelManifest.ParakeetInt8.Files, f => Assert.Contains("/resolve/" + ModelManifest.ParakeetRevision + "/", f.Url, StringComparison.Ordinal));
    }
}
