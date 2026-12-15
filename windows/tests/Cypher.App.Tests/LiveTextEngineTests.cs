using System.Diagnostics;
using System.Globalization;
using Cypher.Core;
using Cypher.Engine;
using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Xunit.Abstractions;

namespace Cypher.App.Tests;

// Test list, written before the code (1.1.0, live text preview on the real model):
// - the long takes of the engine corpus (EngineBench's en60, en180 and ru180, built the same way;
//   the 180 s ones only with CYPHER_LONG_PROOF=1)
//   fed in real-time-shaped chunks (about a second each, uneven) through the preview path, then
//   the final transcription with the preview: text and language byte-identical with the final
//   transcription without it, for one alphabet (English) and for two (English and Russian); the
//   preview's encoded windows were reused
// - a short take through the preview path transcribes the same as without it
// - the preview text grows as the take grows, settled text never changes once shown
// - a tick while the engine is busy (a final decode holds the turn) is skipped and its audio is
//   kept for the next tick
// - a cancelled tick returns null and releases the engine
// - no preview before the model is loaded
// - measurements (CYPHER_MEASURE=1 only, they take minutes): key up to text for 60 s and 180 s
//   with live text off and on, preview CPU per second of audio, footprint after a 180 s take
//   with live text on, how often the preview alphabet differs from the final language
// - slow machine simulation (CYPHER_SLOW_BENCH=1 only, about four minutes): the en60 take spoken
//   in real time with LivePacing, every preview step stretched 1x, 3x and 6x; update interval,
//   duty cycle, the wait for a running tick at key up, and key up to text
public sealed class LiveTextEngineTests(ITestOutputHelper output)
{
    private static readonly DictationLanguage[] En = [DictationLanguage.English];
    private static readonly DictationLanguage[] EnRu = [DictationLanguage.English, DictationLanguage.Russian];

    /// <summary>EngineBench's long takes: corpus takes joined with 0.5 to 1.5 s of silence, Random(11), in its order.</summary>
    internal static Dictionary<string, float[]> LongTakes()
    {
        var rows = Csv.Read(Paths.Corpus);
        var rng = new Random(11);
        var english = rows.Where(r => r["group"] == "English, native voices" || r["group"] == "English, Russian-accent voices").ToList();
        var russian = rows.Where(r => r["group"].StartsWith("Russian", StringComparison.Ordinal) && !r["group"].Contains("short", StringComparison.Ordinal)).ToList();
        var takes = new Dictionary<string, float[]>();
        foreach (var (name, pool, seconds) in new[] { ("en60", english, 60), ("en180", english, 180), ("ru180", russian, 180) })
        {
            var parts = new List<float>();
            for (int i = 0; parts.Count < seconds * 16000; i++)
            {
                parts.AddRange(Wav.Read(Path.Combine(Paths.Audio, pool[i % pool.Count]["wav"])));
                parts.AddRange(new float[rng.Next(8000, 24000)]);
            }
            takes[name] = [.. parts];
        }
        return takes;
    }

    /// <summary>Feeds a take as the controller does: roughly a second of new audio per tick, uneven so windows never line up with ticks.</summary>
    private static async Task<List<(string Settled, string Tentative)>> Feed(ILivePreview preview, float[] take, int seed = 5)
    {
        var rng = new Random(seed);
        var shown = new List<(string, string)>();
        for (int at = 0; at < take.Length;)
        {
            int n = Math.Min(take.Length - at, rng.Next(15_000, 17_000));
            var text = await preview.TickAsync(take[at..(at + n)], CancellationToken.None);
            if (text is { } t) shown.Add(t);
            at += n;
        }
        return shown;
    }

    private static async Task<EngineTranscriber> Loaded(IReadOnlyList<DictationLanguage> languages)
    {
        var transcriber = new EngineTranscriber(new RealWords(Paths.Language), () => languages, new ManualClock(), threads: 4);
        await transcriber.LoadAsync(Paths.Model);
        return transcriber;
    }

    [NeedsModelFact]
    public async Task FinalTextIsByteIdenticalWithLiveTextOnAndOff()
    {
        var takes = LongTakes();
        foreach (var languages in new[] { En, EnRu })
        {
            using var transcriber = await Loaded(languages);
            foreach (var (name, take) in takes)
            {
                // The 180 s takes take minutes (a tick per second of audio): only with CYPHER_LONG_PROOF=1.
                // Their result on 2026-12-05: equal for en180 and ru180, with English and with English and Russian.
                // By default only en60 with one alphabet, to keep the project inside its five minutes.
                if ((name != "en60" || languages.Length == 2) && Environment.GetEnvironmentVariable("CYPHER_LONG_PROOF") != "1") continue;
                var off = await transcriber.TranscribeAsync(take, languages, null);
                var preview = transcriber.StartPreview(languages)!;
                var shown = await Feed(preview, take);
                var on = await transcriber.TranscribeAsync(take, languages, null, preview);
                output.WriteLine($"{name} {string.Join("+", languages.Select(l => l.Code()))}: {shown.Count} ticks, reused {preview.ReusedWindows} windows, " +
                                 $"equal {off.Text == on.Text}, language {off.Decision?.Language} / {on.Decision?.Language}");
                Assert.Equal(off.Text, on.Text);
                Assert.Equal(off.Decision?.Language, on.Decision?.Language);
                Assert.Equal(off.Decodes, on.Decodes);
                Assert.True(preview.ReusedWindows >= take.Length / 16000 / 13 - 1, $"{name}: reused {preview.ReusedWindows}");
                // Settled text only ever grows: what was shown as settled stays the start of later settled text.
                for (int i = 1; i < shown.Count; i++)
                {
                    string before = shown[i - 1].Settled, after = shown[i].Settled;
                    if (after.StartsWith(before, StringComparison.Ordinal)) continue;
                    int at = 0;
                    while (at < before.Length && at < after.Length && before[at] == after[at]) at++;
                    Assert.Fail($"{name} tick {i}: settled text changed at {at} of {before.Length}: \"...{before[Math.Max(0, at - 40)..]}\" became \"...{after[Math.Max(0, at - 40)..Math.Min(after.Length, at + 80)]}\"");
                }
                Assert.NotEqual("", shown[^1].Settled);
            }
        }
    }

    [NeedsModelFact]
    public async Task ShortTakeThroughThePreviewTranscribesTheSame()
    {
        using var transcriber = await Loaded(EnRu);
        var row = Csv.Read(Paths.Corpus).First(r => double.Parse(r["audio_s"], CultureInfo.InvariantCulture) > 4);
        var take = Wav.Read(Path.Combine(Paths.Audio, row["wav"]));
        var off = await transcriber.TranscribeAsync(take, EnRu, null);
        var preview = transcriber.StartPreview(EnRu)!;
        var shown = await Feed(preview, take);
        var on = await transcriber.TranscribeAsync(take, EnRu, null, preview);
        Assert.Equal(off.Text, on.Text);
        Assert.Equal(0, preview.ReusedWindows);
        Assert.All(shown, s => Assert.Equal("", s.Settled));
        Assert.NotEqual("", shown[^1].Tentative);
    }

    [NeedsModelFact]
    public async Task TickWhileTheEngineIsBusyIsSkippedAndKeepsItsAudio()
    {
        using var transcriber = await Loaded(En);
        var take = Wav.Read(Path.Combine(Paths.Audio, Csv.Read(Paths.Corpus).First(r => r["truth"] == "en")["wav"]));
        var preview = transcriber.StartPreview(En)!;
        // A long final decode holds the engine; a tick meanwhile does not wait for it.
        var final = transcriber.TranscribeAsync(new float[16000 * 40], En, null);
        var skipped = await preview.TickAsync(take, CancellationToken.None);
        await final;
        var next = await preview.TickAsync([], CancellationToken.None);
        Assert.Null(skipped);
        Assert.NotNull(next);
        Assert.Equal((await transcriber.TranscribeAsync(take, En, null)).Text, next.Value.Tentative);
    }

    [NeedsModelFact]
    public async Task CancelledTickReturnsNullAndFreesTheEngine()
    {
        using var transcriber = await Loaded(En);
        var preview = transcriber.StartPreview(En)!;
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        Assert.Null(await preview.TickAsync(new float[16000], stop.Token));
        var final = transcriber.TranscribeAsync(new float[16000], En, null);
        Assert.Same(final, await Task.WhenAny(final, Task.Delay(TimeSpan.FromSeconds(30))));
    }

    [Fact]
    public void NoPreviewBeforeTheModelIsLoaded()
    {
        using var transcriber = new EngineTranscriber(null, () => En, new ManualClock());
        Assert.Null(transcriber.StartPreview(En));
    }

    /// <summary>The numbers for the report. Set CYPHER_MEASURE=1; prints, asserts nothing beyond sanity.</summary>
    [NeedsModelFact]
    public async Task Measurements()
    {
        if (Environment.GetEnvironmentVariable("CYPHER_MEASURE") != "1") return;
        var takes = LongTakes();
        var process = Process.GetCurrentProcess();
        using var transcriber = await Loaded(EnRu);
        foreach (var languages in new[] { En, EnRu })
        {
            foreach (var name in new[] { "en60", "en180" })
            {
                var take = takes[name];
                await transcriber.TranscribeAsync(take, languages, null); // warm
                var clock = Stopwatch.StartNew();
                await transcriber.TranscribeAsync(take, languages, null);
                var offTime = clock.Elapsed.TotalSeconds;

                var preview = transcriber.StartPreview(languages)!;
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                var wall = Stopwatch.StartNew();
                var ticks = new List<double>();
                var rng = new Random(5);
                for (int at = 0; at < take.Length;)
                {
                    int n = Math.Min(take.Length - at, rng.Next(15_000, 17_000));
                    var tick = Stopwatch.StartNew();
                    await preview.TickAsync(take[at..(at + n)], CancellationToken.None);
                    ticks.Add(tick.Elapsed.TotalSeconds);
                    at += n;
                }
                process.Refresh();
                var cpuSeconds = (process.TotalProcessorTime - cpu).TotalSeconds;
                var wallSeconds = wall.Elapsed.TotalSeconds;
                clock.Restart();
                await transcriber.TranscribeAsync(take, languages, null, preview);
                var onTime = clock.Elapsed.TotalSeconds;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                process.Refresh();
                var seconds = take.Length / 16000.0;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{name} ({seconds:F0} s) {string.Join("+", languages.Select(l => l.Code()))}: key up to text off {offTime:F2} s, on {onTime:F2} s " +
                    $"(reused {preview.ReusedWindows}); preview {ticks.Count} ticks, mean {ticks.Average() * 1000:F0} ms, max {ticks.Max() * 1000:F0} ms, " +
                    $"CPU {cpuSeconds / seconds:F2} core-s per audio s (wall {wallSeconds / seconds:F2}); working set {process.WorkingSet64 / 1e6:F0} MB, " +
                    $"footprint {Footprint() / 1e6:F0} MB"));
            }
        }

        // Preview alphabet against the final language, two alphabets: every corpus take plus the long ones.
        var words = new RealWords(Paths.Language);
        int differ = 0, total = 0;
        var all = Csv.Read(Paths.Corpus).Select(r => (r["wav"], Wav.Read(Path.Combine(Paths.Audio, r["wav"])))).Concat(takes.Select(t => (t.Key, t.Value)));
        foreach (var (name, take) in all)
        {
            var preview = new LivePreview(transcriber.Engine, EnRu);
            PreviewText last = new("", "");
            var rng = new Random(5);
            for (int at = 0; at < take.Length;)
            {
                int n = Math.Min(take.Length - at, rng.Next(15_000, 17_000));
                preview.Append(take.AsSpan(at, n));
                last = preview.Tick();
                at += n;
            }
            // Before a window completes the preview is free: its alphabet is the one most of its words are in.
            var shown = LanguageChoice.Words(last.Settled + " " + last.Tentative);
            var alphabet = preview.Alphabet ?? (shown.Count(w => Script.Cyrillic.Allows(w)) > shown.Count(w => Script.Latin.Allows(w))
                ? DictationLanguage.Russian : DictationLanguage.English);
            var final = EngineTranscriber.Choose(transcriber.Engine.DecodeLanguages(take, EnRu), words, EnRu, null, DateTimeOffset.Now, TimeSpan.Zero);
            total++;
            if (final.Decision!.Language.Script() != alphabet.Script())
            {
                differ++;
                output.WriteLine($"alphabet differs on {name}: preview {alphabet}, final {final.Decision.Language}: \"{final.Text}\"");
            }
        }
        output.WriteLine($"preview alphabet differs from the final language on {differ} of {total} takes");
    }

    /// <summary>
    /// A 60 s take on a machine 1, 3 and 6 times slower than this one, for the report: the take
    /// arrives in real time, ticks follow <see cref="LivePacing"/> exactly as the controller's
    /// loop does, and every preview step is stretched by the factor
    /// (<see cref="LivePreview.Slowdown"/>). At key up the take ends, the tick running then
    /// finishes its current step, and the final decode runs with the preview. The final decode
    /// itself runs at this machine's speed; its time on the slow machine is given as the factor
    /// times the measured one. Set CYPHER_SLOW_BENCH=1; prints, asserts the duty cap.
    /// </summary>
    [NeedsModelFact]
    public async Task SlowMachineSimulation()
    {
        if (Environment.GetEnvironmentVariable("CYPHER_SLOW_BENCH") != "1") return;
        var take = LongTakes()["en60"];
        double seconds = take.Length / 16000.0;
        using var transcriber = await Loaded(En);
        await transcriber.TranscribeAsync(take, En, null); // warm
        var off = Stopwatch.StartNew();
        await transcriber.TranscribeAsync(take, En, null);
        double offSeconds = off.Elapsed.TotalSeconds;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"en60 ({seconds:F1} s), live text off: key up to text {offSeconds:F2} s"));

        foreach (var factor in new[] { 1.0, 3.0, 6.0 })
        {
            transcriber.PreviewSlowdown = factor;
            var preview = transcriber.StartPreview(En)!;
            using var stop = new CancellationTokenSource();
            var wall = Stopwatch.StartNew();
            var starts = new List<double>();
            var lengths = new List<double>();
            double busy = 0;
            int read = 0;
            async Task Loop()
            {
                double next = LivePacing.Interval;
                while (true)
                {
                    try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, next - wall.Elapsed.TotalSeconds)), stop.Token); }
                    catch (OperationCanceledException) { return; }
                    double started = wall.Elapsed.TotalSeconds;
                    int available = Math.Min(take.Length, (int)(started * 16000));
                    var fresh = take[read..available];
                    read = available;
                    var text = await preview.TickAsync(fresh, stop.Token);
                    double ended = wall.Elapsed.TotalSeconds;
                    busy += ended - started;
                    if (text is not null)
                    {
                        starts.Add(started);
                        lengths.Add(ended - started);
                    }
                    if (stop.IsCancellationRequested) return;
                    next = LivePacing.NextStart(started, ended);
                }
            }
            var loop = Task.Run(Loop);
            await Task.Delay(TimeSpan.FromSeconds(seconds));
            double keyUp = wall.Elapsed.TotalSeconds;
            stop.Cancel();
            await loop;
            double wait = wall.Elapsed.TotalSeconds - keyUp;
            var final = Stopwatch.StartNew();
            var on = await transcriber.TranscribeAsync(take, En, null, preview);
            double finalSeconds = final.Elapsed.TotalSeconds;

            var gaps = starts.Zip(starts.Skip(1), (a, b) => b - a).ToList();
            double duty = busy / keyUp;
            // Over whole cycles (a tick and its rest): the take's last cycle is cut by the key up,
            // which with few, long ticks weighs a lot in the plain share.
            double cycles = lengths.SkipLast(1).Sum() / (starts[^1] - starts[0]);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{factor:F0}x: {starts.Count} updates, interval mean {gaps.Average():F2} s (min {gaps.Min():F2}, max {gaps.Max():F2}), " +
                $"tick mean {lengths.Average() * 1000:F0} ms, max {lengths.Max() * 1000:F0} ms, duty {duty * 100:F0}% (whole cycles {cycles * 100:F0}%); " +
                $"key up: wait for the running tick {wait * 1000:F0} ms, final decode {finalSeconds:F2} s here " +
                $"(reused {preview.ReusedWindows} windows), key up to text {wait + finalSeconds:F2} s here, " +
                $"about {wait + factor * finalSeconds:F2} s on the slow machine (off there: about {factor * offSeconds:F2} s)"));
            Assert.Equal((await transcriber.TranscribeAsync(take, En, null)).Text, on.Text);
            // A third at most, plus timer jitter.
            Assert.True(cycles < 0.34, $"{factor}x: duty over whole cycles {cycles:P0}");
        }
    }

    private static long Footprint()
    {
        if (!OperatingSystem.IsMacOS()) return 0;
        var u = new long[30];
        _ = ProcPidRusage(Environment.ProcessId, 0, u);
        return u[9];
    }

    [System.Runtime.InteropServices.DllImport("libproc", EntryPoint = "proc_pid_rusage")]
    private static extern int ProcPidRusage(int pid, int flavor, long[] buffer);
}
