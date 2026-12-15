using System.Diagnostics;
using Cypher.Core;
using Cypher.Engine;
using Microsoft.ML.OnnxRuntime;

// EngineBench: measurements for Cypher.Engine. Run from anywhere; paths are fixed to the repo layout.
//   features            our log-mel against nemo128.onnx (onnx-asr's NeMo preprocessor) on corpus takes
//   free                free decode of every corpus take against the sherpa-onnx text in results-v1.csv
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
var modelDir = Path.Combine(root, "models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8");
var testDir = Path.Combine(root, "engine-test");
var rows = Csv.Read(Path.Combine(testDir, "results-v1.csv"));
// The modes that compare with sherpa-onnx's output decode the way sherpa-onnx does.
var sherpaLike = new EngineOptions { MacPadding = false, SherpaLoop = true };

switch (args.FirstOrDefault())
{
    case "features": Features(); break;
    case "free": Free(false); break;
    case "free-sherpa": Free(true); break;
    case "perturb": Perturb(double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)); break;
    case "corpus": Corpus(args[1..]); break;
    case "speed": Speed(); break;
    case "memory": Memory(args[1..]); break;
    case "long": Long(args[1..]); break;
    case "windows": Windows(args[1], args.Length > 2 ? Path.Combine(root, "models", args[2]) : modelDir); break;
    default: Console.WriteLine("modes: features, free, free-sherpa, perturb <sigma>, corpus, speed, memory <levers>, long <out.jsonl> [compact] [model=<folder>]"); break;
}

void Features()
{
    using var pre = new InferenceSession(Path.Combine(root, "models/istupakov-parakeet-tdt-0.6b-v3-onnx/nemo128.onnx"));
    double worst = 0;
    foreach (var row in rows.Where((_, i) => i % 40 == 0))
    {
        var samples = Wav.Read(Path.Combine(testDir, "audio", row["wav"]));
        var ours = MelFrontEnd.Compute(samples, out int frames, out int valid);
        using var w = OrtValue.CreateTensorValueFromMemory(samples, [1, samples.Length]);
        using var l = OrtValue.CreateTensorValueFromMemory(new long[] { samples.Length }, [1]);
        using var o = pre.Run(new RunOptions(), ["waveforms", "waveforms_lens"], [w, l], ["features", "features_lens"]);
        var refShape = o[0].GetTensorTypeAndShape().Shape;
        var reference = o[0].GetTensorDataAsSpan<float>().ToArray();
        long refValid = o[1].GetTensorDataAsSpan<long>()[0];
        int t = (int)refShape[2];
        double max = 0, sum = 0;
        for (int m = 0; m < MelFrontEnd.MelCount; m++)
            for (int f = 0; f < Math.Min(t, frames); f++)
            {
                double d = Math.Abs(ours[m * frames + f] - reference[m * t + f]);
                max = Math.Max(max, d); sum += d;
            }
        worst = Math.Max(worst, max);
        if (args.Length > 1) for (int m = 0; m < 3; m++) Console.WriteLine(string.Join(" ", Enumerable.Range(0, 5).Select(f => $"{ours[m * frames + f]:F4}/{reference[m * t + f]:F4}")));
        Console.WriteLine($"{row["wav"]}: frames {frames}/{t}, valid {valid}/{refValid}, max |diff| {max:E2}, mean {sum / (MelFrontEnd.MelCount * Math.Min(t, frames)):E2}");
    }
    Console.WriteLine($"worst max |diff| {worst:E2}");
}

void Free(bool sherpaFeatures)
{
    using var engine = ParakeetEngine.Load(modelDir, 4, sherpaLike);
    int same = 0;
    var clock = Stopwatch.StartNew();
    foreach (var row in rows)
    {
        var samples = Wav.Read(Path.Combine(testDir, "audio", row["wav"]));
        Transcript r;
        if (sherpaFeatures)
        {
            var f = SherpaFrontEnd.Compute(samples, out int frames);
            r = engine.Decode(engine.Encode(f, frames, frames), null);
        }
        else r = engine.Transcribe(samples);
        if (r.Text == row["output"]) same++;
        else Console.WriteLine($"DIFF [{row["voice"]}] sherpa: {row["output"]}\n     ours:   {r.Text}");
    }
    Console.WriteLine($"exact match {same}/{rows.Count} in {clock.Elapsed.TotalSeconds:F1} s");
}

// How sensitive the int8 model is to feature noise far below the front ends' own differences:
// decode each take on sherpa-style features, then again with Gaussian noise of the given size added,
// and count changed texts. Also reports how many unperturbed texts match sherpa's.
void Perturb(double sigma)
{
    using var engine = ParakeetEngine.Load(modelDir, 4, sherpaLike);
    var rng = new Random(7);
    int changed = 0, same = 0, changedOnMismatch = 0, mismatches = 0;
    foreach (var row in rows)
    {
        var samples = Wav.Read(Path.Combine(testDir, "audio", row["wav"]));
        var f = SherpaFrontEnd.Compute(samples, out int frames);
        var a = engine.Decode(engine.Encode(f, frames, frames), null).Text;
        var g = f.Select(v => v + (float)(sigma * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble()))).ToArray();
        var b = engine.Decode(engine.Encode(g, frames, frames), null).Text;
        bool match = a == row["output"];
        if (match) same++; else mismatches++;
        if (a != b) { changed++; if (!match) changedOnMismatch++; }
    }
    Console.WriteLine($"sigma {sigma}: {changed}/{rows.Count} texts changed by the noise; sherpa match {same}/{rows.Count}; of the {mismatches} mismatched takes {changedOnMismatch} also changed under noise");
}

// Proofs B and C: every corpus take through the real language path (DecodeLanguages, then
// LanguageChoice.Choose with no real-word share), plus both held decodes in full for the score
// distributions. Writes the named csv in engine-test. Options: model=<folder under models/ or a
// path>, nopad (decode without the Mac padding), sherpaloop (sherpa-onnx decode loop), groups=<substring> (only groups containing it).
void Corpus(string[] options)
{
    string outName = options[0];
    string Option(string key) => options.FirstOrDefault(o => o.StartsWith(key + "="))?[(key.Length + 1)..] ?? "";
    var model = Option("model") is { Length: > 0 } m ? Path.Combine(root, "models", m) : modelDir;
    var only = Option("groups");
    var engineOptions = new EngineOptions { MacPadding = !options.Contains("nopad"), SherpaLoop = options.Contains("sherpaloop") };
    var terms = new Dictionary<string, string[]>
    {
        ["Отправь мне IP адрес сервера до пяти часов."] = ["IP"],
        ["Скинь клиенту e-mail, там двадцать пять позиций."] = ["email"],
        ["Заказы FBS пришли на триста сорок тысяч рублей."] = ["FBS"],
        ["Открой VS Code и запусти билд номер семь."] = ["VS", "Code"],
        ["Я загрузил видео на YouTube в 17:00."] = ["YouTube"],
        ["Поставь Claude Code на новый MacBook сегодня вечером."] = ["Claude", "Code", "MacBook"],
        ["У нас API ключ истёк, нужно сделать новый."] = ["API"],
        ["Проверь логи на сервере Hetzner, там что-то упало."] = ["Hetzner"],
        ["Купи iPhone 16 Pro, он стоит 1200 евро."] = ["iPhone", "Pro"],
        ["Скачай модель Parakeet и запусти её на Mac."] = ["Parakeet", "Mac"],
        ["Залей билд на TestFlight и скинь мне ссылку."] = ["TestFlight"],
        ["Сделай мне PDF отчёт за ноябрь, пожалуйста."] = ["PDF"],
        ["Пароль от Wi-Fi лежит у меня в Notion."] = ["WiFi", "Notion"],
        ["Подключи Stripe и проверь, что webhook работает."] = ["Stripe", "webhook"],
        ["Обнови Xcode до версии 26 сегодня."] = ["Xcode"],
        ["Запиши Short на 60 секунд для TikTok."] = ["Short", "TikTok"],
    };
    static int InLatin(string text, string[] terms)
    {
        var flat = new string(text.ToLowerInvariant().Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray());
        return terms.Count(t => flat.Contains(t.ToLowerInvariant()));
    }
    DictationLanguage[] enRu = [DictationLanguage.English, DictationLanguage.Russian];
    using var engine = ParakeetEngine.Load(model, 4, engineOptions);
    engine.Transcribe(Wav.Read(Path.Combine(testDir, "audio", rows[0]["wav"])));
    var latinMask = engine.Mask(Script.Latin);
    var cyrMask = engine.Mask(Script.Cyrillic);
    var output = new List<object[]>();
    foreach (var row in rows.Where(r => r["group"].Contains(only)))
    {
        var samples = Wav.Read(Path.Combine(testDir, "audio", row["wav"]));
        var d = engine.DecodeLanguages(samples, enRu);
        var decision = LanguageChoice.Choose(d.Candidates, enRu, null, DateTimeOffset.Now);
        var winner = d.Held[decision.Language];
        var text = LanguageChoice.OutputText(decision.Language, winner.Text, d.Unhinted?.Text);
        var take = engine.Encode(samples);
        var lat = engine.Decode(take, latinMask);
        var cyr = engine.Decode(take, cyrMask);
        var t = terms.GetValueOrDefault(row["source"]) ?? [];
        string picked = decision.Language == DictationLanguage.English ? "en" : "ru";
        output.Add([row["set"], row["group"], row["voice"], row["rate"], row["words"], row["truth"], picked,
            picked == row["truth"] ? 0 : 1, row["wrong"], decision.Reason.ToString(),
            decision.Scores[0].Total, decision.Scores[1].Total, lat.MeanLogConfidence, cyr.MeanLogConfidence,
            lat.MeanLogConfidence - cyr.MeanLogConfidence, d.Decodes, d.Total.TotalMilliseconds,
            samples.Length / 16000.0, t.Length, t.Length > 0 ? InLatin(text, t) : "", t.Length > 0 ? InLatin(d.Unhinted!.Text, t) : "",
            t.Length > 0 ? InLatin(row["output"], t) : "",
            d.Unhinted!.Text == row["output"] ? 1 : 0, row["source"], text, d.Unhinted.Text, lat.Text, cyr.Text, row["output"], row["wav"]]);
    }
    string[] header = ["set", "group", "voice", "rate", "words", "truth", "picked", "wrong", "sherpa_wrong", "reason",
        "score_en", "score_ru", "conf_latin", "conf_cyrillic", "conf_margin", "decodes", "choice_ms",
        "audio_s", "terms_expected", "terms_latin_output", "terms_latin_free", "terms_latin_sherpa",
        "free_matches_sherpa", "source", "output", "free", "held_latin", "held_cyrillic", "sherpa", "wav"];
    Csv.Write(Path.IsPathRooted(outName) ? outName : Path.Combine(testDir, outName), header, output);
    Console.WriteLine($"wrote {outName}, {output.Count} rows");
}

// Proof D: load time and real time factor for one free decode and for the two-alphabet path, on the
// same 10-take subset run.py used (every 40th take), best of 2 per take.
void Speed()
{
    var subset = rows.Where((_, i) => i % Math.Max(1, rows.Count / 10) == 0).Take(10)
        .Select(r => Wav.Read(Path.Combine(testDir, "audio", r["wav"]))).ToList();
    double audio = subset.Sum(s => s.Length) / 16000.0;
    DictationLanguage[] enRu = [DictationLanguage.English, DictationLanguage.Russian];
    Console.WriteLine($"10 takes, {audio:F1} s audio");
    foreach (var threads in new[] { 1, 2, 4 })
    {
        var clock = Stopwatch.StartNew();
        using var engine = ParakeetEngine.Load(modelDir, threads);
        double load = clock.Elapsed.TotalSeconds;
        engine.Transcribe(subset[0]);
        double free = 0, both = 0;
        foreach (var s in subset)
        {
            free += Enumerable.Range(0, 2).Min(_ => { var c = Stopwatch.StartNew(); engine.Transcribe(s); return c.Elapsed.TotalSeconds; });
            both += Enumerable.Range(0, 2).Min(_ => { var c = Stopwatch.StartNew(); engine.DecodeLanguages(s, enRu); return c.Elapsed.TotalSeconds; });
        }
        Console.WriteLine($"  {threads} threads: load {load:F2} s, free {free:F2} s (RTF {free / audio:F3}), en+ru {both:F2} s (RTF {both / audio:F3})");
    }
}

// Memory levers, one configuration per process so the numbers do not mix. Levers by name:
// noarena, pattern, bytes, noprepack, long (adds a 60 s take), model=<folder>; plus the thread count as a number.
void Memory(string[] levers)
{
    int threads = levers.Select(a => int.TryParse(a, out var n) ? n : 0).FirstOrDefault(n => n > 0, 4);
    var options = new EngineOptions
    {
        CpuMemArena = !levers.Contains("noarena"),
        MemoryPattern = levers.Contains("pattern"),
        LoadFromBytes = levers.Contains("bytes"),
        DisablePrepacking = levers.Contains("noprepack"),
    };
    var proc = Process.GetCurrentProcess();
    double Mb(long b) => b / 1e6;
    long RssNow() { proc.Refresh(); return proc.WorkingSet64; }
    // Peak resident size from getrusage (bytes on macOS); PeakWorkingSet64 is 0 there.
    long PeakRss() { var u = new long[18]; Native.getrusage(0, u); return u[4]; }
    // phys_footprint (what Activity Monitor shows as Memory): resident plus compressed, the honest
    // number on macOS, where the memory compressor shrinks the resident size of idle pages.
    long Footprint() { var u = new long[30]; Native.proc_pid_rusage(Environment.ProcessId, 0, u); return u[9]; }
    long PsRss() => long.Parse(Process.Start(new ProcessStartInfo("ps", $"-o rss= -p {Environment.ProcessId}") { RedirectStandardOutput = true })!.StandardOutput.ReadToEnd().Trim()) * 1024;
    var clock = Stopwatch.StartNew();
    var model = levers.FirstOrDefault(l => l.StartsWith("model="))?[6..] is { } m ? Path.Combine(root, "models", m) : modelDir;
    var engine = ParakeetEngine.Load(model, threads, options);
    double load = clock.Elapsed.TotalSeconds;
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long afterLoad = RssNow();
    long peakLoad = PeakRss();
    long psLoad = PsRss();
    long fpLoad = Footprint();
    DictationLanguage[] enRu = [DictationLanguage.English, DictationLanguage.Russian];
    var takes = rows.Where((_, i) => i % 20 == 0).Select(r => Wav.Read(Path.Combine(testDir, "audio", r["wav"]))).ToList();
    // "long" adds one 60 s take (the short takes joined) at the end, to see what a long dictation leaves behind.
    if (levers.Contains("long")) takes.Add(takes.SelectMany(t => t).Take(60 * 16000).ToArray());
    double audio = takes.Sum(s => s.Length) / 16000.0;
    clock.Restart();
    long peak = afterLoad;
    long fpPeak = fpLoad;
    foreach (var s in takes) { engine.DecodeLanguages(s, enRu); peak = Math.Max(peak, RssNow()); fpPeak = Math.Max(fpPeak, Footprint()); }
    double decode = clock.Elapsed.TotalSeconds;
    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
    long after = RssNow();
    proc.Refresh();
    Console.WriteLine($"{string.Join('+', levers.DefaultIfEmpty("defaults"))}: FOOTPRINT after load {Mb(fpLoad):F0} MB, max during decodes {Mb(fpPeak):F0} MB, after {Mb(Footprint()):F0} MB; load {load:F2} s, rss after load {Mb(afterLoad):F0} MB, " +
                      $"peak during decodes {Mb(peak):F0} MB, after decodes {Mb(after):F0} MB, ps rss after load {Mb(psLoad):F0} MB, peak rss during load {Mb(peakLoad):F0} MB, overall {Mb(PeakRss()):F0} MB, " +
                      $"{takes.Count} takes en+ru {decode:F2} s (RTF {decode / audio:F3})");
    engine.Dispose();
}

// Long takes (item 4): synthetic 60, 180 and 600 s English takes and a 180 s Russian one, built from
// corpus takes joined with 0.5 to 1.5 s of silence. Each long take runs through DecodeLanguages
// (English + Russian) once; its free text is written next to the per-take free texts joined, for the
// seam check. Memory is phys_footprint, sampled every 5 ms on a second thread for the peak.
void Long(string[] options)
{
    var model = options.FirstOrDefault(l => l.StartsWith("model="))?[6..] is { } m ? Path.Combine(root, "models", m) : modelDir;
    var engine = ParakeetEngine.Load(model, 4, new EngineOptions());
    long Footprint() { var u = new long[30]; Native.proc_pid_rusage(Environment.ProcessId, 0, u); return u[9]; }
    bool compact = options.Contains("compact");
    long Settled()
    {
        if (compact) System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return Footprint();
    }
    double Mb(long b) => b / 1e6;
    long peak = 0;
    bool sampling = true;
    var sampler = new Thread(() => { while (Volatile.Read(ref sampling)) { peak = Math.Max(peak, Footprint()); Thread.Sleep(5); } });
    sampler.Start();
    DictationLanguage[] enRu = [DictationLanguage.English, DictationLanguage.Russian];
    var afterLoad = Settled();
    var rng = new Random(11);
    var english = rows.Where(r => r["group"] == "English, native voices" || r["group"] == "English, Russian-accent voices").ToList();
    var russian = rows.Where(r => r["group"].StartsWith("Russian") && !r["group"].Contains("short")).ToList();
    var output = new List<string>();
    foreach (var (name, pool, seconds) in new[] { ("en60", english, 60), ("en180", english, 180), ("ru180", russian, 180), ("en600", english, 600) })
    {
        var parts = new List<float[]>();
        var texts = new List<string>();
        var wavs = new List<string>();
        int length = 0;
        for (int i = 0; length < seconds * 16000; i++)
        {
            wavs.Add(pool[i % pool.Count]["wav"]);
            var take = Wav.Read(Path.Combine(testDir, "audio", wavs[^1]));
            var pause = new float[rng.Next(8000, 24000)];
            parts.Add(take); parts.Add(pause);
            length += take.Length + pause.Length;
            texts.Add(engine.Transcribe(take).Text);
        }
        var audio = parts.SelectMany(p => p).ToArray();
        // Saved next to the output so the Mac engine can decode the same audio.
        Wav.Write(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options[0]))!, name + ".wav"), audio);
        long before = Settled();
        Volatile.Write(ref peak, before);
        var clock = Stopwatch.StartNew();
        var d = engine.DecodeLanguages(audio, enRu);
        double time = clock.Elapsed.TotalSeconds;
        long during = Volatile.Read(ref peak);
        var decision = LanguageChoice.Choose(d.Candidates, enRu, null, DateTimeOffset.Now);
        int samples = audio.Length;
        // Drop the bench's own copies of the audio so "after" shows what the engine keeps.
        audio = null!;
        parts.Clear();
        long after = Settled();
        var line = System.Text.Json.JsonSerializer.Serialize(new
        {
            name, audio_s = samples / 16000.0, takes = texts.Count, decodes = d.Decodes,
            decode_s = time, rtf = time / (samples / 16000.0), picked = decision.Language.ToString(),
            footprint_after_load_mb = Mb(afterLoad), before_mb = Mb(before), peak_mb = Mb(during), after_mb = Mb(after),
            free = d.Unhinted!.Text, output = LanguageChoice.OutputText(decision.Language, d.Held[decision.Language].Text, d.Unhinted.Text),
            reference = string.Join(" ", texts), wavs,
        });
        var gc = GC.GetGCMemoryInfo();
        Console.WriteLine($"{name}: {samples / 16000.0:F0} s, {d.Decodes} decodes in {time:F1} s (RTF {time / (samples / 16000.0):F3}), footprint load {Mb(afterLoad):F0} before {Mb(before):F0} peak {Mb(during):F0} after {Mb(after):F0} MB; managed heap {Mb(gc.HeapSizeBytes):F0} MB (live {Mb(GC.GetTotalMemory(true)):F0}, fragmented {Mb(gc.FragmentedBytes):F0}), committed {Mb(gc.TotalCommittedBytes):F0} MB");
        output.Add(line);
    }
    sampling = false;
    sampler.Join();
    File.WriteAllLines(options[0], output);
    engine.Dispose();
}

// One long take's window plan, each window's own free decode, and the merged text.
void Windows(string wav, string model)
{
    using var engine = ParakeetEngine.Load(model, 4);
    var take = engine.Encode(Wav.Read(wav));
    for (int i = 0; i < take.Windows.Count; i++)
    {
        var w = take.Plan![i];
        var one = new ParakeetEngine.EncodedTake([take.Windows[i]], null);
        var r = engine.Decode(one, null);
        Console.WriteLine($"window {i}: samples {w.DecodeStart}-{w.Start}-{w.AudioEnd} ({w.Start / 16000.0:F2}-{w.AudioEnd / 16000.0:F2} s) frames {r.Frames.FirstOrDefault()}-{r.Frames.LastOrDefault()} flush {take.Windows[i].Flush}: {r.Text}");
    }
    Console.WriteLine($"merged: {engine.Decode(take, null).Text}");
}

static class Native
{
    [System.Runtime.InteropServices.DllImport("libc")]
    public static extern int getrusage(int who, long[] usage);
    [System.Runtime.InteropServices.DllImport("libproc")]
    public static extern int proc_pid_rusage(int pid, int flavor, long[] buffer);
}
