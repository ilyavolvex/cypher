using System.Diagnostics;
using Cypher.Core;
using Microsoft.ML.OnnxRuntime;

namespace Cypher.Engine;

/// <summary>One decode of one take.</summary>
/// <param name="Text">The transcript, trimmed.</param>
/// <param name="Tokens">Emitted token ids, blanks excluded.</param>
/// <param name="Frames">Encoder frame (80 ms) each token was emitted on, counted from the start of the take.</param>
/// <param name="LogProbabilities">Natural log of the model's probability for each emitted token.</param>
/// <param name="MeanLogConfidence">The Mac app's LanguageChoice.meanLogConfidence over the tokens.</param>
/// <param name="WordCount">Letter runs in the text (LanguageChoice.words).</param>
/// <param name="DecodeTime">Time of this decode; the shared encoder run is counted in the first one.</param>
public sealed record Transcript(string Text, int[] Tokens, int[] Frames, float[] LogProbabilities, double MeanLogConfidence,
                                int WordCount, TimeSpan DecodeTime);

/// <summary>The decodes behind one language choice.</summary>
/// <param name="Unhinted">The free decode; null when only one alphabet is selected (it is not run then).</param>
/// <param name="Held">One decode per alphabet, keyed by the first selected language using it; may be the free decode itself.</param>
/// <param name="Candidates">For LanguageChoice.Choose, real-word share left null.</param>
/// <param name="Decodes">Decodes actually run.</param>
/// <param name="Total">Front end, encoder and all decodes.</param>
public sealed record LanguageDecodes(Transcript? Unhinted, IReadOnlyDictionary<DictationLanguage, Transcript> Held,
                                     IReadOnlyList<LanguageChoice.Candidate> Candidates, int Decodes, TimeSpan Total);

/// <summary>
/// Session settings. The defaults were measured on the corpus (M-series Mac, 4 threads, memory as
/// phys_footprint): the CPU arena on used about 110 MB less than off after 20 takes and 290 MB less
/// after a 60 s take, at the same speed; memory pattern, loading from bytes and the arena-shrink run
/// option changed nothing measurable (bytes only raised the load peak by 620 MB); turning prepacking
/// off saves about 200 MB but makes decoding about 1.6 times slower. Since takes over 15 s are cut
/// into windows, a 60 s take leaves about 1240 MB against 1018 after load (it was 1780 as one
/// encoder run), and a 600 s take no more; the arena-shrink option again did not lower it.
/// </summary>
public sealed record EngineOptions
{
    public bool CpuMemArena { get; init; } = true;
    public bool MemoryPattern { get; init; } = false;
    /// <summary>Read the model files into managed byte arrays first instead of passing ORT the path.</summary>
    public bool LoadFromBytes { get; init; } = false;
    /// <summary>Skip ORT's pre-packed weight copies (session.disable_prepacking).</summary>
    public bool DisablePrepacking { get; init; } = false;
    /// <summary>Pad takes the way the Mac app does before decoding (see <see cref="ParakeetEngine.Pad"/>).</summary>
    public bool MacPadding { get; init; } = true;
    /// <summary>
    /// Decode with sherpa-onnx's TDT loop (up to 5 tokens per frame, no end flush) instead of the Mac
    /// engine's; kept to compare against sherpa-onnx output.
    /// </summary>
    public bool SherpaLoop { get; init; } = false;
}

/// <summary>
/// Parakeet TDT 0.6B v3 (sherpa-onnx int8 export: encoder, decoder, joiner) on ONNX Runtime, with our
/// own TDT greedy decode. The decode can be held to one alphabet the way the Mac app holds it.
/// Not thread safe: one take at a time.
/// </summary>
public sealed class ParakeetEngine : IDisposable
{
    /// <summary>
    /// The Mac engine swaps a wrong-alphabet token for the best right-alphabet one among the joint's 64
    /// highest token logits, and scores the swap with a softmax over those 64 only.
    /// </summary>
    public const int HoldCandidates = 64;
    /// <summary>sherpa-onnx's TDT greedy search: at most this many tokens on one encoder frame.</summary>
    const int SherpaMaxTokensPerFrame = 5;
    /// <summary>FluidAudio's TdtConfig defaults: maxSymbolsPerStep, maxTokensPerChunk, consecutiveBlankLimit.</summary>
    const int MacMaxSymbolsPerStep = 10, MacMaxTokensPerWindow = 150, MacFlushBlankLimit = 5;
    const int EncoderDim = 1024, DecoderDim = 640, DecoderLayers = 2;

    /// <summary>
    /// ONNX Runtime's own telemetry, switched off once per process before the first session.
    /// Privacy.md in the 1.32.0 package: official builds have telemetry ON by default, and the C#
    /// binding's OrtEnv.DisableTelemetryEvents suppresses the non-essential events (an
    /// initialization event may already be out when it is called). The Windows onnxruntime.dll of
    /// 1.32.0 reports through ETW TraceLogging (it imports EventRegister and EventWriteTransfer and
    /// no network library), which Windows collects only under its own diagnostic data setting.
    /// Cypher promises that only the model download touches the network, so it is off regardless.
    /// </summary>
    static readonly Lazy<bool> TelemetryOff = new(() =>
    {
        OrtEnv.Instance().DisableTelemetryEvents();
        return true;
    });

    readonly InferenceSession encoder, decoder, joiner;
    readonly RunOptions run = new();
    public TokenTable Tokens { get; }
    readonly int durations;
    readonly Dictionary<(Script, string), bool[]> masks = [];
    readonly bool macPadding, sherpaLoop;

    ParakeetEngine(InferenceSession encoder, InferenceSession decoder, InferenceSession joiner, TokenTable tokens, bool macPadding, bool sherpaLoop)
    {
        this.macPadding = macPadding;
        this.sherpaLoop = sherpaLoop;
        this.encoder = encoder;
        this.decoder = decoder;
        this.joiner = joiner;
        Tokens = tokens;
        durations = (int)joiner.OutputMetadata["outputs"].Dimensions[^1] - tokens.Count;
    }

    /// <summary>
    /// Loads encoder, decoder, joiner and tokens.txt from the folder: the int8 files when present
    /// (encoder.int8.onnx and so on), otherwise the full-precision export's names (encoder.onnx).
    /// </summary>
    public static ParakeetEngine Load(string modelFolder, int threads, EngineOptions? options = null)
    {
        options ??= new EngineOptions();
        _ = TelemetryOff.Value;
        InferenceSession Open(string file)
        {
            using var so = new SessionOptions
            {
                IntraOpNumThreads = threads,
                InterOpNumThreads = 1,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                EnableCpuMemArena = options.CpuMemArena,
                EnableMemoryPattern = options.MemoryPattern,
            };
            if (options.DisablePrepacking) so.AddSessionConfigEntry("session.disable_prepacking", "1");
            var path = Path.Combine(modelFolder, file + ".int8.onnx");
            if (!File.Exists(path)) path = Path.Combine(modelFolder, file + ".onnx");
            return options.LoadFromBytes ? new InferenceSession(File.ReadAllBytes(path), so) : new InferenceSession(path, so);
        }
        return new ParakeetEngine(Open("encoder"), Open("decoder"), Open("joiner"),
                                  TokenTable.Load(Path.Combine(modelFolder, "tokens.txt")), options.MacPadding, options.SherpaLoop);
    }

    /// <summary>One free decode: the model picks every token itself.</summary>
    public Transcript Transcribe(ReadOnlySpan<float> samples)
    {
        var clock = Stopwatch.StartNew();
        var frames = Encode(samples);
        return Decode(frames, null, clock);
    }

    /// <summary>One decode held to <paramref name="alphabet"/>.</summary>
    public Transcript Transcribe(ReadOnlySpan<float> samples, Script alphabet, string excludedLetters = "")
    {
        var clock = Stopwatch.StartNew();
        var frames = Encode(samples);
        return Decode(frames, Mask(alphabet, excludedLetters), clock);
    }

    /// <summary>
    /// Everything the language choice needs for one take, the way the Mac app's Transcriber gathers it:
    /// the encoder runs once; with one alphabet selected there is one held decode; with several, one
    /// free decode plus one held decode per alphabet, where a held decode is skipped when the free
    /// text already fits that alphabet (it would come out the same), except for Czech and Slovak,
    /// whose held decodes also drop letters. RealWordShare is left null: dictionaries are not the
    /// engine's job, and LanguageChoice then scores on confidence and the Latin head start alone.
    /// </summary>
    /// <param name="reuse">
    /// The take's live preview, when it ran: windows it already encoded are taken from it instead
    /// of encoded again (see <see cref="Encode(ReadOnlySpan{float}, LivePreview?)"/>). The result is
    /// the same either way.
    /// </param>
    public LanguageDecodes DecodeLanguages(ReadOnlySpan<float> samples, IReadOnlyList<DictationLanguage> selection, LivePreview? reuse = null)
    {
        var clock = Stopwatch.StartNew();
        var alphabets = LanguageSelection.Decodes(selection);
        var take = Encode(samples, reuse);
        var held = new Dictionary<DictationLanguage, Transcript>();
        Transcript? free = null;
        int decodes = 0;
        if (alphabets.Count <= 1)
        {
            var only = alphabets.Count == 1 ? alphabets[0] : DictationLanguage.English;
            held[only] = Decode(take, Mask(only.Script(), ExcludedLetters(only)), clock);
            decodes = 1;
        }
        else
        {
            free = Decode(take, null, clock);
            decodes = 1;
            foreach (var language in alphabets)
            {
                if (language.Script().Allows(free.Text) && ExcludedLetters(language).Length == 0)
                    held[language] = free;
                else
                {
                    held[language] = Decode(take, Mask(language.Script(), ExcludedLetters(language)));
                    decodes++;
                }
            }
        }
        var candidates = alphabets.Count == 0 ? [] : held.Select(p => new LanguageChoice.Candidate(
            p.Key, p.Value.MeanLogConfidence, null, p.Value.WordCount)).ToList();
        return new LanguageDecodes(free, held, candidates, decodes, clock.Elapsed);
    }

    /// <summary>
    /// Letters the Mac engine's hint bans for Czech and Slovak (each the letters only the other uses);
    /// every other language has none.
    /// </summary>
    internal static string ExcludedLetters(DictationLanguage language) => language switch
    {
        DictationLanguage.Czech => "äôľĺŕÄÔĽĹŔ",
        DictationLanguage.Slovak => "řůěŘŮĚ",
        _ => "",
    };

    /// <summary>
    /// Encoder output of a take: one window, or for a take longer than one model window the
    /// overlapping windows the Mac engine cuts it into (<see cref="LongTake"/>).
    /// </summary>
    public sealed class EncodedTake
    {
        internal EncodedTake(IReadOnlyList<EncodedWindow> windows, IReadOnlyList<LongTake.Window>? plan)
        {
            Windows = windows;
            Plan = plan;
        }
        internal IReadOnlyList<EncodedWindow> Windows { get; }
        /// <summary>Null for a single window.</summary>
        internal IReadOnlyList<LongTake.Window>? Plan { get; }
        /// <summary>Encoder frames decoded, over all windows.</summary>
        public int Frames => Windows.Sum(w => w.Frames);
    }

    /// <summary>One window's encoder output, one row of 1024 values per 80 ms frame.</summary>
    internal sealed record EncodedWindow(float[] Data, int Frames, int FrameOffset, int EmitFrom, Flush Flush);

    /// <summary>
    /// Runs the front end and the encoder once; the result can be decoded any number of times.
    /// The take is padded first (<see cref="Pad"/>) unless the engine was loaded with MacPadding off;
    /// a take longer than one window is cut into windows.
    /// </summary>
    public EncodedTake Encode(ReadOnlySpan<float> samples) => Encode(samples, null);

    /// <summary>
    /// As <see cref="Encode(ReadOnlySpan{float})"/>, taking the encoder output of a window from
    /// <paramref name="reuse"/> when the preview encoded the very same audio: same first and last
    /// sample, and every sample equal. The encoder output of a window depends on its audio only
    /// (the front end normalizes per window), so the result is the same as encoding it again; the
    /// engine tests prove that on the corpus. Takes of one window are never reused: the preview
    /// only keeps windows of a take longer than one.
    /// </summary>
    public EncodedTake Encode(ReadOnlySpan<float> samples, LivePreview? reuse)
    {
        if (macPadding) samples = Pad(samples);
        if (samples.Length <= WindowSamples)
        {
            var features = MelFrontEnd.Compute(samples, out int frames, out int valid);
            return new EncodedTake([EncodeWindow(features, frames, valid, 0, 0, Flush.Last)], null);
        }
        var plan = LongTake.Plan(samples);
        float gate = LongTake.SpeechGate(samples);
        var windows = new List<EncodedWindow>(plan.Count);
        int reused = 0;
        foreach (var w in plan)
        {
            var audio = samples[w.DecodeStart..w.AudioEnd];
            var flush = w.IsLast ? Flush.Last : LongTake.EndsInPause(audio, gate) ? Flush.Interior : Flush.None;
            if (reuse?.Encoded(w, audio) is { } kept)
            {
                windows.Add(new EncodedWindow(kept.Data, kept.Frames, w.FrameOffset, w.EmitFrom, flush));
                reused++;
            }
            else windows.Add(EncodeAudio(audio, w.FrameOffset, w.EmitFrom, flush));
        }
        if (reuse is not null) reuse.ReusedWindows = reused;
        return new EncodedTake(windows, plan);
    }

    /// <summary>Front end and encoder for one window's audio.</summary>
    internal EncodedWindow EncodeAudio(ReadOnlySpan<float> audio, int frameOffset, int emitFrom, Flush flush)
    {
        var features = MelFrontEnd.Compute(audio, out int frames, out int valid);
        return EncodeWindow(features, frames, valid, frameOffset, emitFrom, flush);
    }

    /// <summary>Samples in one model window (15 s): the Mac engine's longest single decode.</summary>
    public const int WindowSamples = 240_000;
    /// <summary>Samples per encoder frame (80 ms).</summary>
    public const int FrameSamples = 1280;

    /// <summary>
    /// The Mac app's padding (Transcriber.padded, then FluidAudio's frame alignment): silence after
    /// the last word, max(1 s minus the take, 250 ms), so the model has room for the closing mark;
    /// when that would pass one window, 600 ms of fixed-seed noise at RMS 0.001 instead (FluidAudio
    /// cuts digital silence off the end of long takes). Then zeros up to a whole encoder frame, as
    /// long as that stays within one window.
    /// </summary>
    public static float[] Pad(ReadOnlySpan<float> samples)
    {
        int n = samples.Length, silent = Math.Max(16000 - n, 4000);
        float[] tail = n + silent <= WindowSamples ? new float[silent] : QuietTail;
        int padded = n + tail.Length, aligned = (padded + FrameSamples - 1) / FrameSamples * FrameSamples;
        if (aligned > WindowSamples) aligned = padded;
        var result = new float[aligned];
        samples.CopyTo(result);
        tail.CopyTo(result, n);
        return result;
    }

    /// <summary>600 ms of white noise, RMS 0.001, from the Mac app's generator and seed, so it is the same noise.</summary>
    static readonly float[] QuietTail = BuildQuietTail();

    static float[] BuildQuietTail()
    {
        var tail = new float[16000 * 6 / 10];
        ulong state = 0x5EED;
        for (int i = 0; i < tail.Length; i++)
        {
            state = unchecked(state * 6364136223846793005UL + 1442695040888963407UL);
            // Uniform in -1...1 has RMS 1/sqrt(3); scale to RMS 0.001.
            float uniform = (float)((long)(state >> 11) % 2_000_001 - 1_000_000) / 1_000_000;
            tail[i] = uniform * 0.001f * MathF.Sqrt(3);
        }
        return tail;
    }

    /// <summary>Runs the encoder on features laid out [128, frames]; for callers with their own front end.</summary>
    public EncodedTake Encode(float[] features, int frames, int valid) =>
        new([EncodeWindow(features, frames, valid, 0, 0, Flush.Last)], null);

    EncodedWindow EncodeWindow(float[] features, int frames, int valid, int frameOffset, int emitFrom, Flush flush)
    {
        using var input = OrtValue.CreateTensorValueFromMemory(features, [1, MelFrontEnd.MelCount, frames]);
        using var length = OrtValue.CreateTensorValueFromMemory(new long[] { valid }, [1]);
        using var outputs = encoder.Run(run, ["audio_signal", "length"], [input, length], ["outputs", "encoded_lengths"]);
        // The encoder writes [1, 1024, T]; the decode reads one frame at a time, so transpose to [T, 1024].
        var raw = outputs[0].GetTensorDataAsSpan<float>();
        int total = (int)outputs[0].GetTensorTypeAndShape().Shape[2];
        int count = (int)outputs[1].GetTensorDataAsSpan<long>()[0];
        var data = new float[count * EncoderDim];
        for (int d = 0; d < EncoderDim; d++)
            for (int t = 0; t < count; t++)
                data[t * EncoderDim + d] = raw[d * total + t];
        return new EncodedWindow(data, count, frameOffset, emitFrom, flush);
    }

    /// <summary>The token mask for an alphabet (cached; built from tokens.txt).</summary>
    public bool[] Mask(Script alphabet, string excludedLetters = "")
    {
        if (!masks.TryGetValue((alphabet, excludedLetters), out var mask))
            masks[(alphabet, excludedLetters)] = mask = Tokens.Mask(alphabet, excludedLetters);
        return mask;
    }

    /// <summary>
    /// TDT greedy decode, step for step as the Mac engine's (FluidAudio TdtDecoderV3, see the loop):
    /// at each frame the joiner scores tokens and durations; a non-blank token is emitted and fed to
    /// the prediction network; the frame advances by the predicted duration; at the end, pending
    /// tokens are flushed. EngineOptions.SherpaLoop switches to sherpa-onnx's DecodeOneTDT instead.
    ///
    /// With <paramref name="allowed"/> set, the Mac app's hold applies: when the best token is not
    /// blank and not allowed, it is replaced by the highest-scoring allowed token among the 64 best
    /// (the blank is never a replacement), scored with a softmax over those 64; when none of the 64 is
    /// allowed, the best token stays.
    /// </summary>
    public Transcript Decode(EncodedTake take, bool[]? allowed, Stopwatch? clock = null)
    {
        clock ??= Stopwatch.StartNew();
        var perWindow = take.Windows.Select(w => DecodeWindow(w, allowed)).ToList();
        var tokens = take.Plan == null ? perWindow[0] : LongTake.MergeAll(perWindow, take.Plan, Tokens);
        var text = Tokens.Text(tokens.Select(t => t.Id));
        var lp = tokens.Select(t => t.LogProbability).ToArray();
        return new Transcript(text, [.. tokens.Select(t => t.Id)], [.. tokens.Select(t => t.Frame)], lp,
                              LanguageChoice.MeanLogConfidence(lp.Select(MathF.Exp).ToArray()),
                              LanguageChoice.Words(text).Count, clock.Elapsed);
    }

    /// <summary>What the end of a decode flushes (FluidAudio: the last window, or a window ending in a pause).</summary>
    internal enum Flush { None, Last, Interior }

    /// <summary>An interior window's flush keeps a punctuation piece or a piece that continues a word.</summary>
    bool KeptByInteriorFlush(int token) => Tokens.IsPunctuation(token) || !Tokens.StartsWord(token);

    /// <summary>
    /// One window's decode, with a fresh prediction network. Tokens emitted before the window's
    /// EmitFrom frame are fed to the prediction network but left out, as FluidAudio does for the
    /// backfilled start of an end-aligned final window. Frames come back on the take's clock.
    /// </summary>
    internal List<LongTake.Token> DecodeWindow(EncodedWindow window, bool[]? allowed)
    {
        int vocab = Tokens.Count, blank = Tokens.BlankId;

        var encFrame = new float[EncoderDim];
        var decOut = new float[DecoderDim];
        var target = new int[1];
        var stateH = new[] { new float[DecoderLayers * DecoderDim], new float[DecoderLayers * DecoderDim] };
        var stateC = new[] { new float[DecoderLayers * DecoderDim], new float[DecoderLayers * DecoderDim] };
        var logits = new float[vocab + durations];

        using var encValue = OrtValue.CreateTensorValueFromMemory(encFrame, [1, EncoderDim, 1]);
        using var decValue = OrtValue.CreateTensorValueFromMemory(decOut, [1, DecoderDim, 1]);
        using var targetValue = OrtValue.CreateTensorValueFromMemory(target, [1, 1]);
        using var targetLength = OrtValue.CreateTensorValueFromMemory(new[] { 1 }, [1]);
        using var predLength = OrtValue.CreateTensorValueFromMemory(new int[1], [1]);
        using var logitsValue = OrtValue.CreateTensorValueFromMemory(logits, [1, 1, 1, vocab + durations]);
        OrtValue[] h = [OrtValue.CreateTensorValueFromMemory(stateH[0], [DecoderLayers, 1, DecoderDim]),
                        OrtValue.CreateTensorValueFromMemory(stateH[1], [DecoderLayers, 1, DecoderDim])];
        OrtValue[] c = [OrtValue.CreateTensorValueFromMemory(stateC[0], [DecoderLayers, 1, DecoderDim]),
                        OrtValue.CreateTensorValueFromMemory(stateC[1], [DecoderLayers, 1, DecoderDim])];
        string[] decIn = ["targets", "target_length", "states.1", "onnx::Slice_3"];
        string[] decOutNames = ["outputs", "prednet_lengths", "states", "162"];
        string[] joinIn = ["encoder_outputs", "decoder_outputs"];
        string[] joinOut = ["outputs"];
        int cur = 0;

        // The prediction network's state ping-pongs between two buffers: the run reads one, writes the other.
        void Predict(int token)
        {
            target[0] = token;
            decoder.Run(run, decIn, [targetValue, targetLength, h[cur], c[cur]], decOutNames,
                        [decValue, predLength, h[1 - cur], c[1 - cur]]);
            cur = 1 - cur;
        }

        var tokens = new List<LongTake.Token>();
        var top = new int[HoldCandidates];
        int emitFrom = window.EmitFrom, frameCount = window.Frames;
        var flush = window.Flush;

        int Joint(int t, bool hold, out float logProb, out int duration)
        {
            Array.Copy(window.Data, t * EncoderDim, encFrame, 0, EncoderDim);
            joiner.Run(run, joinIn, [encValue, decValue], joinOut, [logitsValue]);
            var tokenLogits = logits.AsSpan(0, vocab);
            int y = ArgMax(tokenLogits);
            logProb = LogSoftmaxAt(tokenLogits, y);
            if (hold && allowed != null && y != blank && !allowed[y])
                (y, logProb) = Hold(tokenLogits, allowed, blank, top, y, logProb);
            duration = ArgMax(logits.AsSpan(vocab, durations));
            return y;
        }

        void Emit(int y, int t, float logProb)
        {
            if (t >= emitFrom) tokens.Add(new LongTake.Token(y, t + window.FrameOffset, logProb));
            Predict(y);
        }

        // FluidAudio's pending-token flush once the frames run out: the model often writes a
        // sentence's closing mark after the audio of its last word, so up to 10 more joint steps run
        // on the last frames (cycling the current, last and second-to-last frame) until 5 blanks in a
        // row. The hold does not apply here, as in FluidAudio. An interior window keeps only marks and
        // word continuations; a new word at its very end is not in its audio.
        void FlushPending(int final)
        {
            int last = frameCount - 1;
            if (last < 0) return;
            for (int step = 0, blanks = 0; step < MacMaxSymbolsPerStep && blanks < MacFlushBlankLimit; step++)
            {
                int frame = (step % 3) switch { 0 => Math.Min(final, last), 1 => last, _ => Math.Max(0, last - 1) };
                int y = Joint(frame, false, out float logProb, out int duration);
                if (y == blank) blanks++;
                else
                {
                    if (flush == Flush.Interior && !KeptByInteriorFlush(y)) break;
                    blanks = 0;
                    Emit(y, Math.Min(final, last), logProb);
                }
                final = Math.Min(final + Math.Max(1, duration), frameCount);
            }
        }

        try
        {
            Predict(blank);
            int t = 0;
            if (sherpaLoop)
            {
                for (int tokensThisFrame = 0, skip; t < frameCount; t += skip)
                {
                    int y = Joint(t, true, out float logProb, out skip);
                    if (y != blank) { Emit(y, t, logProb); tokensThisFrame++; }
                    if (skip > 0) tokensThisFrame = 0;
                    if (tokensThisFrame >= SherpaMaxTokensPerFrame) { tokensThisFrame = 0; skip = 1; }
                    if (y == blank && skip == 0) { tokensThisFrame = 0; skip = 1; }
                }
            }
            else
            {
                // FluidAudio's TdtDecoderV3 loop: a second token on the same frame with duration 0
                // is pushed one frame on, a blank with duration 0 steps one frame, and a window
                // stops after 150 tokens.
                int lastEmission = -1, emissionsHere = 0, emitted = 0;
                while (t < frameCount)
                {
                    int y = Joint(t, true, out float logProb, out int duration);
                    bool isBlank = y == blank;
                    if (!isBlank && duration == 0 && t == lastEmission && emissionsHere >= 1) duration = 1;
                    if (isBlank && duration == 0) duration = 1;
                    int at = t;
                    t += duration;
                    if (isBlank) continue;
                    if (++emitted > MacMaxTokensPerWindow) break;
                    Emit(y, at, logProb);
                    if (at == lastEmission) emissionsHere++;
                    else { lastEmission = at; emissionsHere = 1; }
                    if (emissionsHere >= MacMaxSymbolsPerStep)
                    {
                        t = Math.Min(t + 1, frameCount - 1);
                        emissionsHere = 0;
                        lastEmission = -1;
                    }
                }
                if (flush != Flush.None) FlushPending(t);
            }
        }
        finally
        {
            foreach (var v in h) v.Dispose();
            foreach (var v in c) v.Dispose();
        }

        return tokens;
    }

    /// <summary>The Mac hold: best allowed non-blank among the 64 highest logits, scored over those 64.</summary>
    static (int, float) Hold(ReadOnlySpan<float> logits, bool[] allowed, int blank, int[] top, int y, float logProb)
    {
        TopK(logits, top);
        int best = -1;
        foreach (var id in top)
            if (id != blank && allowed[id] && (best < 0 || logits[id] > logits[best])) best = id;
        if (best < 0) return (y, logProb);
        float max = logits[top[0]];
        double sum = 0;
        foreach (var id in top) sum += Math.Exp(logits[id] - max);
        return (best, (float)(logits[best] - max - Math.Log(sum)));
    }

    /// <summary>Ids of the k largest values, largest first (k = top.Length).</summary>
    static void TopK(ReadOnlySpan<float> values, int[] top)
    {
        int k = top.Length, filled = 0;
        for (int i = 0; i < values.Length; i++)
        {
            float v = values[i];
            if (filled == k && v <= values[top[k - 1]]) continue;
            int pos = filled < k ? filled++ : k - 1;
            while (pos > 0 && values[top[pos - 1]] < v) { top[pos] = top[pos - 1]; pos--; }
            top[pos] = i;
        }
    }

    static int ArgMax(ReadOnlySpan<float> v)
    {
        int best = 0;
        for (int i = 1; i < v.Length; i++) if (v[i] > v[best]) best = i;
        return best;
    }

    static float LogSoftmaxAt(ReadOnlySpan<float> v, int index)
    {
        float max = v[0];
        foreach (var x in v) if (x > max) max = x;
        double sum = 0;
        foreach (var x in v) sum += Math.Exp(x - max);
        return (float)(v[index] - max - Math.Log(sum));
    }

    public void Dispose()
    {
        encoder.Dispose();
        decoder.Dispose();
        joiner.Dispose();
        run.Dispose();
    }
}
