// Test list, written before the code:
// - alphabet rule per piece: Latin, Cyrillic, neutral (digits, punctuation, marker, currency), other
// - masks from tokens.txt: allowed counts per alphabet equal an independent Python count of the Mac rule
// - Czech and Slovak masks drop the neighbour's letters
// - log-mel of a fixed synthetic signal equals a NumPy implementation of NeMo's preprocessor
// - frame counts: 1 + n / 160 frames, n / 160 valid, the extra frame zeroed
// - free decode of a clean English take gives the sherpa-onnx text
// - held decodes: accented English that the free decode writes in Cyrillic comes back Latin when held
//   to Latin, and the language choice picks English; Russian is picked as Russian
// - a single selected alphabet runs one decode; with two, the encoder output is shared
// - padding as the Mac app's: silence to 1 s (at least 250 ms) under one window, else 600 ms of
//   fixed-seed noise at RMS 0.001; then whole frames within one window
// - long takes: windows of 239,360 samples, starts moved into a nearby silence, the last window ends
//   at the take's end; the merge keeps the overlap's tokens once, joins at a pause dropping a doubled
//   mark, and cuts at the midpoint without splitting a word when nothing matches
// - a 39 s take of nine corpus sentences decodes to the sentences' own texts, no word lost or doubled
// Tests that need the model or the corpus audio skip when those folders are absent.

using Cypher.Core;
using Cypher.Engine;

public sealed class NeedsModelFact : FactAttribute
{
    public NeedsModelFact()
    {
        if (!File.Exists(Path.Combine(Paths.Model, "tokens.txt")) || !Directory.Exists(Paths.Audio))
            Skip = "model folder or corpus audio not present";
    }
}

static class Paths
{
    /// <summary>The cypher-windows folder, found by walking up from the test binary.</summary>
    public static readonly string Root = FindRoot();
    /// <summary>The model folder; CYPHER_ENGINE_MODEL overrides it (point it at a missing folder to check the skips).</summary>
    public static string Model => Environment.GetEnvironmentVariable("CYPHER_ENGINE_MODEL") is { Length: > 0 } m
        ? m : Path.Combine(Root, "models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8");
    /// <summary>The corpus audio; CYPHER_ENGINE_AUDIO overrides it.</summary>
    public static string Audio => Environment.GetEnvironmentVariable("CYPHER_ENGINE_AUDIO") is { Length: > 0 } a
        ? a : Path.Combine(Root, "engine-test/audio");

    static string FindRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "models")) && Directory.Exists(Path.Combine(d.FullName, "src"))) return d.FullName;
        return "";
    }
}

public class AlphabetTests
{
    [Theory]
    [InlineData("▁cat", true, false)]
    [InlineData("▁кот", false, true)]
    [InlineData("▁", true, true)]
    [InlineData("12", true, true)]
    [InlineData(",", true, true)]
    [InlineData("€", true, true)]
    [InlineData("é", true, false)]
    [InlineData("ё", false, true)]
    [InlineData("<|en|>", true, false)]
    [InlineData("’", false, false)]
    [InlineData("▁τ", false, false)]
    public void PieceFitsLikeTheMacRule(string piece, bool latin, bool cyrillic)
    {
        Assert.Equal(latin, TokenTable.Fits(piece, Script.Latin));
        Assert.Equal(cyrillic, TokenTable.Fits(piece, Script.Cyrillic));
    }

    [NeedsModelFact]
    public void MaskCountsMatchAnIndependentCount()
    {
        // Counted in Python with FluidAudio's TokenLanguageFilter.matches rule over tokens.txt, blank included.
        var tokens = TokenTable.Load(Path.Combine(Paths.Model, "tokens.txt"));
        Assert.Equal(6473, tokens.Mask(Script.Latin).Count(a => a));
        Assert.Equal(1201, tokens.Mask(Script.Cyrillic).Count(a => a));
        Assert.Equal(599, tokens.Mask(Script.Greek).Count(a => a));
        Assert.True(tokens.Mask(Script.Cyrillic)[tokens.BlankId]);
    }

    [NeedsModelFact]
    public void CzechAndSlovakDropTheNeighboursLetters()
    {
        var tokens = TokenTable.Load(Path.Combine(Paths.Model, "tokens.txt"));
        var latin = tokens.Mask(Script.Latin);
        var czech = tokens.Mask(Script.Latin, "äôľĺŕÄÔĽĹŔ");
        var dropped = Enumerable.Range(0, tokens.Count).Where(i => latin[i] && !czech[i]).Select(i => tokens.Pieces[i]).ToList();
        Assert.NotEmpty(dropped);
        Assert.All(dropped, p => Assert.True(p.IndexOfAny("äôľĺŕÄÔĽĹŔ".ToCharArray()) >= 0, p));
    }
}

public class MelFrontEndTests
{
    static float[] Signal()
    {
        // 0.5 s: a 440 Hz tone plus a 1250 Hz tone fading in, as float32 like the reference.
        var x = new float[8000];
        for (int i = 0; i < x.Length; i++)
        {
            double t = i / 16000.0;
            x[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 440 * t) + 0.25 * Math.Sin(2 * Math.PI * 1250 * t) * i / (x.Length - 1.0));
        }
        return x;
    }

    [Fact]
    public void FrameCountsFollowNeMo()
    {
        MelFrontEnd.Compute(Signal(), out int frames, out int valid);
        Assert.Equal(51, frames);
        Assert.Equal(50, valid);
    }

    [Theory]
    // From a NumPy implementation of NeMo's AudioToMelSpectrogramPreprocessor (np.fft.rfft, np.hanning,
    // librosa-style Slaney filters), written independently of this C# code.
    [InlineData(0, 0, 4.934616)]
    [InlineData(10, 5, -0.251380)]
    [InlineData(20, 25, -0.154429)]
    [InlineData(40, 30, -0.332944)]
    [InlineData(60, 49, 3.730351)]
    [InlineData(127, 10, -0.227826)]
    [InlineData(5, 50, 0.0)]
    public void MatchesTheNumPyReference(int mel, int frame, double expected)
    {
        var f = MelFrontEnd.Compute(Signal(), out int frames, out _);
        Assert.Equal(expected, f[mel * frames + frame], 3);
    }
}

public class PaddingTests
{
    [Theory]
    [InlineData(8000, 16640)]      // 0.5 s: silence to 1 s, then up to whole frames (13 * 1280)
    [InlineData(32000, 37120)]     // 2 s: 250 ms of silence, then whole frames (29 * 1280)
    [InlineData(235000, 239360)]   // 250 ms still fits a window, and so does the frame rounding
    [InlineData(239000, 248600)]   // 250 ms would pass a window: the 600 ms noise tail instead
    public void PadsLikeTheMacApp(int length, int padded)
    {
        var x = Enumerable.Repeat(0.1f, length).ToArray();
        var p = ParakeetEngine.Pad(x);
        Assert.Equal(padded, p.Length);
        Assert.All(p.Take(length), v => Assert.Equal(0.1f, v));
    }

    [Fact]
    public void LongTakesGetQuietFixedNoise()
    {
        var a = ParakeetEngine.Pad(new float[300_000]);
        var b = ParakeetEngine.Pad(new float[300_000]);
        var tail = a.Skip(300_000).ToArray();
        Assert.Equal(9600, tail.Length);
        Assert.Equal(a, b);
        Assert.InRange(Math.Sqrt(tail.Average(v => (double)v * v)), 0.0009, 0.0011);
    }
}

public class LongTakeTests
{
    static TokenTable Table()
    {
        // ids: 0 ▁the 1 ▁cat 2 ▁sat 3 ▁on 4 ▁mat 5 . 6 s 7 ▁The 8 <blk>
        var path = Path.GetTempFileName();
        File.WriteAllLines(path, ["▁the 0", "▁cat 1", "▁sat 2", "▁on 3", "▁mat 4", ". 5", "s 6", "▁The 7", "<blk> 8"]);
        try { return TokenTable.Load(path); } finally { File.Delete(path); }
    }

    static List<LongTake.Token> T(params (int Id, int Frame)[] t) => t.Select(x => new LongTake.Token(x.Id, x.Frame, -0.1f)).ToList();
    static LongTake.Window W(int startFrame, int endFrame) => new(startFrame * 1280, startFrame * 1280, endFrame * 1280, false);

    [Fact]
    public void OverlapIsKeptOnce()
    {
        var table = Table();
        var left = T((0, 100), (1, 110), (2, 120), (3, 130), (0, 140), (4, 150));
        var right = T((2, 121), (3, 131), (0, 141), (4, 151), (5, 155), (1, 170));
        var merged = LongTake.MergeAll([left, right], [W(0, 160), W(118, 300)], table);
        Assert.Equal("the cat sat on the mat. cat", table.Text(merged.Select(t => t.Id)));
    }

    [Fact]
    public void PauseJoinDropsTheDoubledMark()
    {
        var table = Table();
        var merged = LongTake.MergeAll([T((1, 10), (5, 20)), T((5, 30), (2, 40))], [W(0, 25), W(25, 60)], table);
        Assert.Equal("cat. sat", table.Text(merged.Select(t => t.Id)));
    }

    [Fact]
    public void MidpointCutDoesNotSplitAWord()
    {
        var table = Table();
        // No shared tokens; cutoff at (end of left 3.28 s + start of right 2.4 s) / 2 = 2.84 s = frame 35.5.
        var left = T((1, 20), (2, 30), (3, 36), (6, 40));
        var right = T((0, 30), (6, 33), (4, 37), (5, 39));
        var merged = LongTake.MergeAll([left, right], [W(0, 41), W(30, 60)], table);
        Assert.Equal("cat sat ons mat.", table.Text(merged.Select(t => t.Id)));
    }

    [Fact]
    public void PlanCoversTheTakeAndStartsInSilence()
    {
        // 40 s of tone with a 1 s gap of silence near the first stride (12.96 s).
        var x = new float[40 * 16000];
        for (int i = 0; i < x.Length; i++) x[i] = 0.1f * MathF.Sin(i * 0.2f);
        for (int i = 12 * 16000; i < 13 * 16000; i++) x[i] = 0;
        var plan = LongTake.Plan(x);
        Assert.Equal(0, plan[0].Start);
        Assert.Equal(LongTake.ChunkSamples, plan[0].AudioEnd);
        Assert.InRange(plan[1].Start, 12 * 16000, 13 * 16000);
        Assert.True(plan[^1].IsLast);
        Assert.Equal(x.Length, plan[^1].AudioEnd);
        Assert.All(plan.Skip(1).Zip(plan), p => Assert.True(p.First.Start < p.Second.AudioEnd));
    }
}

public class DecodeTests : IDisposable
{
    static readonly DictationLanguage[] EnRu = [DictationLanguage.English, DictationLanguage.Russian];
    readonly Lazy<ParakeetEngine> engine = new(() => ParakeetEngine.Load(Paths.Model, 2));
    static float[] Take(string wav) => Wav.Read(Path.Combine(Paths.Audio, wav));

    [NeedsModelFact]
    public void CleanEnglishMatchesSherpa()
    {
        // Samantha, "Hello."; sherpa-onnx wrote "Hello." too (results-v1.csv).
        var r = engine.Value.Transcribe(Take("53efda7d113b972a.wav"));
        Assert.Equal("Hello.", r.Text);
        Assert.Equal(r.Tokens.Length, r.LogProbabilities.Length);
        Assert.InRange(r.MeanLogConfidence, -0.5, 0);
        Assert.Equal(1, r.WordCount);
    }

    [NeedsModelFact]
    public void AccentedEnglishHeldToLatinWins()
    {
        // Milena reading "Thanks.": sherpa-onnx and the Mac app's free decode write it in Cyrillic.
        var samples = Take("3a28df6ffbf124dc.wav");
        Assert.Matches("[Ѐ-ӿ]", engine.Value.Transcribe(samples, Script.Cyrillic).Text);
        var latin = engine.Value.Transcribe(samples, Script.Latin);
        Assert.DoesNotMatch("[Ѐ-ӿ]", latin.Text);
        Assert.NotEmpty(latin.Text);
        var d = engine.Value.DecodeLanguages(samples, EnRu);
        Assert.Equal(2, d.Decodes);
        var choice = LanguageChoice.Choose(d.Candidates, EnRu, null, DateTimeOffset.Now);
        Assert.Equal(DictationLanguage.English, choice.Language);
        Assert.All(d.Candidates, c => Assert.Null(c.RealWordShare));
    }

    [NeedsModelFact]
    public void RussianStaysRussian()
    {
        // Milena, "Привет."
        var samples = Take("b8b0b1caa58a010c.wav");
        var d = engine.Value.DecodeLanguages(samples, EnRu);
        Assert.Equal("Привет.", d.Unhinted!.Text);
        Assert.DoesNotMatch("[Ѐ-ӿ]", d.Held[DictationLanguage.English].Text);
        var choice = LanguageChoice.Choose(d.Candidates, EnRu, null, DateTimeOffset.Now);
        Assert.Equal(DictationLanguage.Russian, choice.Language);
    }

    [NeedsModelFact]
    public void OneAlphabetIsOneDecode()
    {
        var d = engine.Value.DecodeLanguages(Take("53efda7d113b972a.wav"), [DictationLanguage.English, DictationLanguage.German]);
        Assert.Equal(1, d.Decodes);
        Assert.Null(d.Unhinted);
        Assert.Single(d.Candidates);
        Assert.Equal("Hello.", d.Held[DictationLanguage.English].Text);
    }

    [NeedsModelFact]
    public void LongTakeLosesAndDoublesNothing()
    {
        // Nine different English sentences (Samantha), 1 s of silence after each: about 39 s, three windows.
        string[] wavs = ["b470121b281265c2.wav", "313aded2745d23b5.wav", "50df473e9c98d3d5.wav", "0f60417388718384.wav",
                         "9141a1441f05efac.wav", "b601472975158689.wav", "a785323ca1289269.wav", "1217b5cb852f8496.wav",
                         "126e1761f0dc72df.wav"];
        var parts = new List<float>();
        var expected = new List<string>();
        foreach (var take in wavs.Select(Take))
        {
            parts.AddRange(take);
            parts.AddRange(new float[16000]);
            expected.Add(engine.Value.Transcribe(take).Text);
        }
        var text = engine.Value.Transcribe(parts.ToArray()).Text;
        Assert.Equal(string.Join(" ", expected), text);
    }

    public void Dispose()
    {
        if (engine.IsValueCreated) engine.Value.Dispose();
    }
}
