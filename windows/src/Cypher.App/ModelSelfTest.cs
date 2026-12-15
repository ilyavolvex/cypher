using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Cypher.Logic.Model;

namespace Cypher.App;

/// <summary>
/// The speech part of <c>Cypher.exe --self-test</c>: the model files against the manifest, the
/// load time, and the two bundled phrases (made with the macOS <c>say</c> command, so no
/// microphone is involved) transcribed against the text this same code produced on the Mac.
/// Plain .NET, so the Mac test runs exactly what the Windows self-test runs.
/// </summary>
public static class ModelSelfTest
{
    /// <summary>A bundled phrase (Assets\SelfTest beside Cypher.exe) and the text it must give.</summary>
    public sealed record Phrase(string File, string Expected);

    /// <summary>
    /// The expected texts are the engine's output on the Mac (4 threads), checked by
    /// tests/Cypher.App.Tests. A different text on Windows means the engine computes differently
    /// there, which matters even when the words are still right.
    /// </summary>
    public static readonly IReadOnlyList<Phrase> Phrases =
    [
        new("en.wav", "Please send me the final version of the script tonight."),
        new("ru.wav", "Привет, это короткая проверка диктовки на русском языке."),
    ];

    public const string AssetFolder = "SelfTest";

    /// <summary>Runs every check; a failing one writes its exception and the rest still run.</summary>
    /// <param name="phraseFolder">The folder holding the phrase wav files.</param>
    public static async Task<IReadOnlyList<string>> RunAsync(ModelManifest manifest, string modelFolder, string phraseFolder,
                                                             RealWords words, IClock clock)
    {
        var lines = new List<string>();
        lines.Add($"Model folder: {modelFolder}");
        bool filesOk = true;
        foreach (var file in manifest.Files)
        {
            var path = Path.Combine(modelFolder, file.Path);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) { lines.Add($"  {file.Path}: MISSING"); filesOk = false; continue; }
                var timer = Stopwatch.StartNew();
                string hash;
                await using (var stream = File.OpenRead(path)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream));
                bool ok = info.Length == file.Size && hash == file.Sha256;
                filesOk &= ok;
                lines.Add($"  {file.Path}: {info.Length} bytes, sha256 {(ok ? "ok" : $"WRONG ({hash})")} ({timer.Elapsed.TotalSeconds:0.0} s to hash)");
            }
            catch (Exception e) { lines.Add($"  {file.Path}: FAILED {e}"); filesOk = false; }
        }
        if (!filesOk)
        {
            lines.Add("Model load and transcription: skipped, the model files are not complete");
            return lines;
        }

        DictationLanguage[] languages = [DictationLanguage.English, DictationLanguage.Russian];
        using var transcriber = new EngineTranscriber(words, () => languages, clock);
        try
        {
            var load = Stopwatch.StartNew();
            await transcriber.LoadAsync(modelFolder);
            lines.Add($"Model load: {load.Elapsed.TotalSeconds:0.00} s with {transcriber.Threads} threads (warm-up pass included), {Environment.ProcessorCount} logical processors");
        }
        catch (Exception e)
        {
            lines.Add($"Model load: FAILED {e}");
            return lines;
        }

        foreach (var phrase in Phrases)
        {
            try
            {
                var samples = ReadWav(Path.Combine(phraseFolder, phrase.File));
                var timer = Stopwatch.StartNew();
                var result = await transcriber.TranscribeAsync(samples, languages, null);
                var seconds = samples.Length / 16_000.0;
                var rtf = timer.Elapsed.TotalSeconds / seconds;
                bool same = result.Text == phrase.Expected;
                lines.Add($"Transcription {phrase.File}: {(same ? "ok" : "DIFFERENT")}, {seconds:0.00} s of audio in {timer.Elapsed.TotalSeconds:0.00} s " +
                          $"(real time factor {rtf.ToString("0.000", CultureInfo.InvariantCulture)}), {result.Decodes} decodes, chose {result.Decision?.Language.Code() ?? "-"}");
                lines.Add($"  got:      {result.Text}");
                if (!same) lines.Add($"  expected: {phrase.Expected}");
            }
            catch (Exception e) { lines.Add($"Transcription {phrase.File}: FAILED {e}"); }
        }
        using var process = Process.GetCurrentProcess();
        lines.Add($"Memory with the model loaded: working set {process.WorkingSet64 / 1_000_000} MB, private {process.PrivateMemorySize64 / 1_000_000} MB");
        return lines;
    }

    /// <summary>Seconds of audio the live text check feeds, a tick per second as in a take.</summary>
    public const int LiveTextSeconds = 20;

    /// <summary>
    /// The live text cost on this machine: the English phrase repeated to <see cref="LiveTextSeconds"/>
    /// seconds, handed to a preview a second at a time with a tick after each, as fast as the ticks
    /// run. Reports the tick count, mean and longest tick, processor time per second of audio, and
    /// the rhythm <c>LivePacing</c> would settle on at that speed. The preview's words are not
    /// printed: the phrase's text is already in the transcription check.
    /// </summary>
    public static async Task<IReadOnlyList<string>> LiveTextAsync(string modelFolder, string phraseFolder, RealWords words, IClock clock)
    {
        DictationLanguage[] languages = [DictationLanguage.English, DictationLanguage.Russian];
        using var transcriber = new EngineTranscriber(words, () => languages, clock);
        await transcriber.LoadAsync(modelFolder);
        var phrase = ReadWav(Path.Combine(phraseFolder, Phrases[0].File));
        var audio = new float[LiveTextSeconds * 16_000];
        for (int at = 0; at < audio.Length; at += phrase.Length + 8_000)
            phrase.AsSpan(0, Math.Min(phrase.Length, audio.Length - at)).CopyTo(audio.AsSpan(at));

        var preview = transcriber.StartPreview(languages) ?? throw new InvalidOperationException("No preview from a loaded model.");
        var ticks = new List<double>();
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        for (int second = 0; second < LiveTextSeconds; second++)
        {
            var timer = Stopwatch.StartNew();
            var text = await preview.TickAsync(audio[(second * 16_000)..((second + 1) * 16_000)], CancellationToken.None);
            if (text is not null) ticks.Add(timer.Elapsed.TotalSeconds);
        }
        process.Refresh();
        var cores = (process.TotalProcessorTime - cpu).TotalSeconds / LiveTextSeconds;
        if (ticks.Count == 0) return ["Live text: no tick finished"];
        double mean = ticks.Average(), longest = ticks.Max();
        // What the pacing makes of a tick of the mean length: a second, or twice the tick's rest after it.
        double interval = LivePacing.NextStart(0, mean);
        return
        [
            string.Create(CultureInfo.InvariantCulture,
                $"Live text: {ticks.Count} ticks over {LiveTextSeconds} s of audio, {transcriber.Threads} threads, {Environment.ProcessorCount} logical processors"),
            string.Create(CultureInfo.InvariantCulture,
                $"  tick mean {mean * 1000:0} ms, longest {longest * 1000:0} ms, {cores:0.00} core-seconds per second of audio"),
            string.Create(CultureInfo.InvariantCulture,
                $"  at this speed the text would update every {interval:0.0} s, busy {mean / interval * 100:0}% of the time"),
        ];
    }

    /// <summary>16 kHz mono 16-bit PCM, as <c>say --data-format=LEI16@16000</c> writes it. Other chunks are skipped.</summary>
    public static float[] ReadWav(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int pos = 12, channels = 0, rate = 0, bits = 0, format = 0;
        while (pos + 8 <= bytes.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(bytes, pos, 4);
            int size = BitConverter.ToInt32(bytes, pos + 4), body = pos + 8;
            if (id == "fmt ")
            {
                format = BitConverter.ToUInt16(bytes, body);
                channels = BitConverter.ToUInt16(bytes, body + 2);
                rate = BitConverter.ToInt32(bytes, body + 4);
                bits = BitConverter.ToUInt16(bytes, body + 14);
            }
            else if (id == "data")
            {
                if (format != 1 || channels != 1 || rate != 16_000 || bits != 16)
                    throw new InvalidDataException($"{path}: format {format}, {channels} ch, {rate} Hz, {bits} bits");
                var samples = new float[Math.Min(size, bytes.Length - body) / 2];
                for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, body + 2 * i) / 32768f;
                return samples;
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException($"{path}: no data chunk");
    }
}
