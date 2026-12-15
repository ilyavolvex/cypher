using System.Diagnostics;
using Cypher.Core;

namespace Cypher.Engine;

/// <summary>What the preview shows: words that will not change in the preview, then the latest words that may.</summary>
public sealed record PreviewText(string Settled, string Tentative);

/// <summary>
/// The words of a take while it is still being spoken. Parakeet is not a streaming model, so each
/// <see cref="Tick"/> decodes the audio so far. A take longer than one model window is cut into
/// the same windows the final decode will use (<see cref="LongTake.Plan"/>): a window that is
/// complete is encoded and decoded once and kept; only the growing last window is decoded again on
/// each tick. The kept encoder outputs are handed to the final decode
/// (<see cref="ParakeetEngine.Encode(ReadOnlySpan{float}, LivePreview?)"/>), so on a long take
/// only the last window is left to encode after the key goes up.
/// </summary>
/// <remarks>
/// <para>Why a complete window is final: a window that is not the last in the plan of the audio
/// so far ends at least one sample before that audio ends. Its start was chosen from the audio
/// within 4 s of the stride mark, which lies inside the window itself, so more audio cannot move
/// it; nor can it become the last window or get backfill. Only its flush can change (the speech
/// gate is over the whole take), which is why the final decode decodes every window again from
/// the kept encoder output and never reuses the preview's tokens.</para>
/// <para>Language: with one alphabet selected, every preview decode is held to it, as the final
/// one is. With several, the growing window is decoded free until a window completes; each
/// complete window's free text picks the alphabet most of its words are in, and the windows after
/// it are held to that alphabet. The final text still comes from the whole take's language choice.</para>
/// <para>Not thread safe: one tick at a time, and never while the engine decodes anything else
/// (the transcriber's turn guards both).</para>
/// </remarks>
public sealed class LivePreview
{
    /// <summary>
    /// Words starting this far before the earliest start the growing window can have are shown as
    /// settled. The merge with that window can touch 2 s before its start, and the seam clean-up
    /// 2 s before that.
    /// </summary>
    const int SettledMarginFrames = 50;

    readonly ParakeetEngine engine;
    readonly IReadOnlyList<DictationLanguage> alphabets;
    float[] audio = new float[16000 * 30];
    int count;
    /// <summary>Complete windows, in plan order: their audio, encoder output and display tokens.</summary>
    readonly List<Kept> kept = [];
    readonly Dictionary<(int, int), Kept> byRange = [];

    sealed record Kept(LongTake.Window Window, float[] Audio, float[] Data, int Frames, List<LongTake.Token> Tokens);

    /// <param name="selection">The languages selected for this take, as the final decode gets them.</param>
    public LivePreview(ParakeetEngine engine, IReadOnlyList<DictationLanguage> selection)
    {
        this.engine = engine;
        alphabets = LanguageSelection.Decodes(selection);
        if (alphabets.Count == 1) Alphabet = alphabets[0];
    }

    /// <summary>The alphabet the growing window is held to; null while it is decoded free.</summary>
    public DictationLanguage? Alphabet { get; private set; }

    /// <summary>Samples received so far.</summary>
    public int Length => count;

    /// <summary>Windows the preview had ready for the last final decode, for the timing log and the tests.</summary>
    public int ReusedWindows { get; internal set; }

    /// <summary>Complete windows kept so far.</summary>
    public int KeptWindows => kept.Count;

    /// <summary>
    /// For measurements only: each step of a tick (an encode, a decode) is followed by a wait of
    /// (<see cref="Slowdown"/> - 1) times its own length, so the tick runs as long as it would on
    /// a machine that many times slower, with the same steps between the cancellation checks. The
    /// wait does not use the processor; the time the engine is held is what it simulates. 1, the
    /// default, adds nothing.
    /// </summary>
    public double Slowdown { get; init; } = 1;

    /// <summary>The slowdown's wait for the step that began at <paramref name="mark"/>; moves the mark on.</summary>
    void Stretch(ref long mark)
    {
        if (Slowdown > 1) Thread.Sleep(Stopwatch.GetElapsedTime(mark) * (Slowdown - 1));
        mark = Stopwatch.GetTimestamp();
    }

    /// <summary>Adds the newest 16 kHz samples of the take.</summary>
    public void Append(ReadOnlySpan<float> samples)
    {
        if (count + samples.Length > audio.Length)
            Array.Resize(ref audio, Math.Max(audio.Length * 2, count + samples.Length));
        samples.CopyTo(audio.AsSpan(count));
        count += samples.Length;
    }

    /// <summary>
    /// Decodes the audio received so far. <paramref name="cancellation"/> is looked at between the
    /// steps (each window's encode and decode), so a final decode waits for one step at most.
    /// </summary>
    public PreviewText Tick(CancellationToken cancellation = default)
    {
        var samples = audio.AsSpan(0, count);
        if (count == 0) return new PreviewText("", "");
        long mark = Stopwatch.GetTimestamp();
        // Up to one window: decoded whole, as the final decode would see it if the key went up now.
        if (count <= ParakeetEngine.WindowSamples)
        {
            var take = engine.Encode(samples);
            Stretch(ref mark);
            cancellation.ThrowIfCancellationRequested();
            var text = engine.Decode(take, Mask(Alphabet)).Text;
            Stretch(ref mark);
            return new PreviewText("", text);
        }

        var plan = LongTake.Plan(samples);
        float gate = LongTake.SpeechGate(samples);
        // Complete windows come first in the plan: not the last, and not backfilled (a backfilled
        // window is one the plan thinks may end the take, so it still depends on the take's length).
        int complete = 0;
        while (complete < plan.Count && !plan[complete].IsLast && plan[complete].DecodeStart == plan[complete].Start) complete++;
        // A kept window the plan no longer has would mean the argument in the remarks is wrong;
        // the preview then starts over from there instead of showing a wrong seam.
        int same = 0;
        while (same < kept.Count && same < complete && kept[same].Window == plan[same]) same++;
        for (int i = kept.Count - 1; i >= same; i--)
        {
            byRange.Remove((kept[i].Window.DecodeStart, kept[i].Window.AudioEnd));
            kept.RemoveAt(i);
        }
        for (int i = kept.Count; i < complete; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            Keep(plan[i], samples[plan[i].DecodeStart..plan[i].AudioEnd], gate);
            Stretch(ref mark);
        }

        // Copies: the merge writes frames into the lists it is given, and the kept ones must stay as decoded.
        var windows = kept.Select(k => k.Tokens.ToList()).ToList();
        var used = plan.Take(complete).ToList();
        // Everything after the complete windows is one growing window, from where the plan starts
        // it to the end of the audio so far. Without the final decode's backfill: those tokens are
        // dropped anyway, and leaving it out roughly halves a tick's encoder work on average. The
        // plan ends with a complete window when the audio after it is all digital silence: then
        // nothing is growing.
        if (complete < plan.Count)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = plan[complete].Start;
            var last = new LongTake.Window(start, start, count, IsLast: true);
            used.Add(last);
            var growing = engine.EncodeAudio(samples[start..count], last.FrameOffset, 0, ParakeetEngine.Flush.Last);
            Stretch(ref mark);
            windows.Add(engine.DecodeWindow(growing, Mask(Alphabet)));
            Stretch(ref mark);
        }
        var merged = windows.Count == 1 ? windows[0] : LongTake.MergeAll(windows, used, engine.Tokens);
        // Split on a word start, so a word is never half settled. The growing window's own start
        // still moves as audio arrives, but never earlier than its stride mark less the 4 s search.
        int boundary = complete * LongTake.StrideSamples / ParakeetEngine.FrameSamples - LongTake.StartSearchFrames - SettledMarginFrames;
        int split = merged.Count;
        for (int i = 0; i < merged.Count; i++)
            if (merged[i].Frame >= boundary && engine.Tokens.StartsWord(merged[i].Id)) { split = i; break; }
        return new PreviewText(engine.Tokens.Text(merged.Take(split).Select(t => t.Id)),
                               engine.Tokens.Text(merged.Skip(split).Select(t => t.Id)));
    }

    /// <summary>Encodes and decodes a complete window once, and picks the alphabet for the windows after it.</summary>
    void Keep(LongTake.Window window, ReadOnlySpan<float> windowAudio, float gate)
    {
        var flush = LongTake.EndsInPause(windowAudio, gate) ? ParakeetEngine.Flush.Interior : ParakeetEngine.Flush.None;
        var encoded = engine.EncodeAudio(windowAudio, window.FrameOffset, window.EmitFrom, flush);
        List<LongTake.Token> tokens;
        if (alphabets.Count <= 1) tokens = engine.DecodeWindow(encoded, Mask(Alphabet));
        else
        {
            var free = engine.DecodeWindow(encoded, null);
            var language = MostWordsIn(engine.Tokens.Text(free.Select(t => t.Id)));
            Alphabet = language;
            // The same skip as the final decode: a free text already in the alphabet would come out the same.
            tokens = language.Script().Allows(engine.Tokens.Text(free.Select(t => t.Id))) && ParakeetEngine.ExcludedLetters(language).Length == 0
                ? free
                : engine.DecodeWindow(encoded, Mask(language));
        }
        var entry = new Kept(window, windowAudio.ToArray(), encoded.Data, encoded.Frames, tokens);
        kept.Add(entry);
        byRange[(window.DecodeStart, window.AudioEnd)] = entry;
    }

    /// <summary>The selected alphabet most of the words are written in; the first selected on a tie.</summary>
    DictationLanguage MostWordsIn(string text)
    {
        var words = LanguageChoice.Words(text);
        return alphabets.OrderByDescending(l => words.Count(w => l.Script().Allows(w))).First();
    }

    bool[]? Mask(DictationLanguage? language) =>
        language is { } l ? engine.Mask(l.Script(), ParakeetEngine.ExcludedLetters(l)) : null;

    /// <summary>A kept window's encoder output when <paramref name="windowAudio"/> is exactly the audio it was encoded from.</summary>
    internal (float[] Data, int Frames)? Encoded(LongTake.Window window, ReadOnlySpan<float> windowAudio) =>
        byRange.TryGetValue((window.DecodeStart, window.AudioEnd), out var k) && windowAudio.SequenceEqual(k.Audio)
            ? (k.Data, k.Frames) : null;
}
