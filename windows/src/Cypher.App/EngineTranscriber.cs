using System.Diagnostics;
using Cypher.Core;
using Cypher.Engine;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;

namespace Cypher.App;

/// <summary>
/// Speech to text for the dictation flow: <see cref="ParakeetEngine"/> plus the language choice.
/// Mac counterpart: <c>Transcriber.transcribe(samples, languages:, previous:)</c>, step for step:
/// one alphabet selected means one held decode and no decision; several mean the free decode,
/// one held decode per alphabet (the engine skips a held decode the free text already fits),
/// the real-word share of each held text, <see cref="LanguageChoice.Choose"/>, then
/// <see cref="LanguageChoice.OutputText"/> (a Cyrillic winner pastes the free decode when that
/// is mostly Cyrillic, so English terms stay in Latin).
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread; loading and every decode run on the thread pool
/// and the returned tasks complete there. The engine is not thread safe and takes one take at a
/// time, so overlapping dictations queue on <see cref="_turn"/> in the order they were released.
/// Long takes need nothing here: <see cref="ParakeetEngine.Encode(ReadOnlySpan{float})"/> cuts
/// anything over one model window into the Mac's overlapping windows (<see cref="LongTake"/>).
/// Word boosting (the Mac's second CTC model) does not exist on Windows; the dictionary's
/// "heard as" replacements still apply in the controller.
/// </remarks>
public sealed class EngineTranscriber : ITranscriber, IDisposable
{
    private readonly RealWords? _words;
    private readonly Func<IReadOnlyList<DictationLanguage>> _selection;
    private readonly IClock _clock;
    private readonly int _threads;
    private readonly SemaphoreSlim _turn = new(1, 1);
    private ParakeetEngine? _engine;

    /// <param name="words">The shipped word lists; null scores on confidence alone (what tools/EngineBench measures).</param>
    /// <param name="selection">The selected languages, read once at load for the warm-up pass.</param>
    /// <param name="threads">ONNX Runtime intra-op threads; null picks <see cref="DefaultThreads"/>.</param>
    public EngineTranscriber(RealWords? words, Func<IReadOnlyList<DictationLanguage>> selection, IClock clock, int? threads = null)
    {
        _words = words;
        _selection = selection;
        _clock = clock;
        _threads = threads ?? DefaultThreads;
    }

    /// <summary>
    /// Half the logical processors, between 1 and 4. tools/EngineBench measured 1, 2 and 4 threads;
    /// 4 is the most it measured, and halving the logical count keeps ONNX Runtime's busy-waiting
    /// threads off the second hardware thread of each core on machines with SMT. A choice, not a
    /// measurement on Windows: the self-test reports the real time factor it gives.
    /// </summary>
    public static int DefaultThreads => Math.Clamp(Environment.ProcessorCount / 2, 1, 4);

    public int Threads => _threads;

    /// <summary>Load time of the last successful <see cref="LoadAsync"/>, warm-up included, for the self-test.</summary>
    public TimeSpan LoadTime { get; private set; }

    public async Task LoadAsync(string modelFolder, CancellationToken cancellation = default)
    {
        await _turn.WaitAsync(cancellation);
        try
        {
            await Task.Run(() =>
            {
                var clock = Stopwatch.StartNew();
                var engine = ParakeetEngine.Load(modelFolder, _threads);
                // One pass over a second of silence, as the Mac's prepare does, so the first real
                // dictation does not pay for ONNX Runtime's first-run allocations. The word lists of
                // the selection load here too (Lazy, once), not inside the first dictation.
                var selection = _selection();
                engine.DecodeLanguages(new float[16_000], selection);
                foreach (var language in selection) _words?.List(language);
                if (selection.Any(l => l.Script() != Script.Latin)) _words?.List(DictationLanguage.English);
                _engine?.Dispose();
                _engine = engine;
                LoadTime = clock.Elapsed;
            }, cancellation);
        }
        finally
        {
            _turn.Release();
        }
    }

    public Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                               (DictationLanguage Language, DateTimeOffset At)? previous) =>
        TranscribeAsync(samples, languages, previous, null);

    public async Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                                     (DictationLanguage Language, DateTimeOffset At)? previous, ILivePreview? preview)
    {
        // Queued like any final decode; a preview tick never queues, it skips when the turn is taken.
        await _turn.WaitAsync();
        try
        {
            return await Task.Run(() => Transcribe(samples, languages, previous, (preview as Preview)?.Engine));
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>
    /// The synchronous body, on the calling thread. Private: the engine's sessions are not safe to
    /// run twice at once, so every caller goes through <see cref="TranscribeAsync"/>, which holds the turn.
    /// </summary>
    private Transcription Transcribe(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                    (DictationLanguage Language, DateTimeOffset At)? previous, LivePreview? reuse = null)
    {
        var clock = Stopwatch.StartNew();
        var decodes = Engine.DecodeLanguages(samples, languages, reuse);
        return Choose(decodes, _words, languages, previous, _clock.WallNow, clock.Elapsed);
    }

    /// <summary>
    /// A live preview over the loaded engine. Its ticks run on the same ONNX Runtime sessions as
    /// the final decode, so with the same intra-op threads: ONNX Runtime 1.32 fixes the thread
    /// count per session at load (SessionOptions.IntraOpNumThreads; RunOptions has no thread
    /// setting), and a second set of sessions with fewer threads would hold a second copy of the
    /// model (about 670 MB of files). The preview's load is capped by its pacing instead (LivePacing in
    /// Cypher.Logic): a third of the time at most.
    /// </summary>
    public ILivePreview? StartPreview(IReadOnlyList<DictationLanguage> languages) =>
        _engine is { } engine ? new Preview(this, new LivePreview(engine, languages) { Slowdown = PreviewSlowdown }) : null;

    /// <summary>For the slow machine measurements only: every preview started from now on runs this many times slower (<see cref="LivePreview.Slowdown"/>).</summary>
    internal double PreviewSlowdown { get; set; } = 1;

    /// <summary>
    /// One take's live text over <see cref="LivePreview"/>. Audio handed in while the engine is busy
    /// waits in <see cref="_pending"/>, so a skipped tick loses nothing.
    /// </summary>
    private sealed class Preview(EngineTranscriber owner, LivePreview engine) : ILivePreview
    {
        private readonly List<float[]> _pending = [];
        public LivePreview Engine => engine;
        public int ReusedWindows => engine.ReusedWindows;

        public async Task<(string Settled, string Tentative)?> TickAsync(float[] newSamples, CancellationToken cancellation)
        {
            lock (_pending) _pending.Add(newSamples);
            // Never waits: a final decode holding the turn has priority, and the next tick comes in a second.
            if (cancellation.IsCancellationRequested || !owner._turn.Wait(0)) return null;
            try
            {
                return await Task.Run<(string, string)?>(() =>
                {
                    lock (_pending)
                    {
                        foreach (var part in _pending) engine.Append(part);
                        _pending.Clear();
                    }
                    var text = engine.Tick(cancellation);
                    return (text.Settled, text.Tentative);
                }, CancellationToken.None);
            }
            catch (OperationCanceledException) { return null; }
            finally { owner._turn.Release(); }
        }
    }

    /// <summary>The loaded engine; throws before <see cref="LoadAsync"/> finished.</summary>
    internal ParakeetEngine Engine => _engine ?? throw new InvalidOperationException("The speech model is not loaded.");

    /// <summary>
    /// The language choice over one take's decodes. <paramref name="elapsed"/> is the time the
    /// decodes and everything before took, for <see cref="Transcription.ChoiceMilliseconds"/>.
    /// </summary>
    internal static Transcription Choose(LanguageDecodes decodes, RealWords? words, IReadOnlyList<DictationLanguage> languages,
                                         (DictationLanguage Language, DateTimeOffset At)? previous, DateTimeOffset now, TimeSpan elapsed)
    {
        // One alphabet: the held decode is the text and there was nothing to choose (Mac: the
        // single-language path, whose hint is the first selected language or English).
        if (decodes.Unhinted is not { } free)
            return new Transcription(decodes.Held.Values.Single().Text, null, decodes.Decodes, 0);

        var scoring = Stopwatch.StartNew();
        var candidates = decodes.Candidates
            .Select(c => c with { RealWordShare = words?.Share(c.Language, decodes.Held[c.Language].Text) })
            .ToList();
        var decision = LanguageChoice.Choose(candidates, languages, previous, now);
        var text = LanguageChoice.OutputText(decision.Language, decodes.Held[decision.Language].Text, free.Text);
        // Mac: the time beyond the one decode a single language needs. The free decode's time
        // includes the shared front end and encoder run.
        var extra = elapsed + scoring.Elapsed - free.DecodeTime;
        return new Transcription(text, decision, decodes.Decodes, Math.Max(0, extra.TotalMilliseconds));
    }

    public void Dispose()
    {
        _engine?.Dispose();
        _engine = null;
    }
}
