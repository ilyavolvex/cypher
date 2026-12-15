namespace Cypher.Core;

/// <summary>
/// Press and release logic of the hold-to-talk hotkey, free of any event source so it can be tested.
/// </summary>
/// <remarks>
/// Times are seconds as double, like Swift's TimeInterval, not TimeSpan: TimeSpan rounds to
/// 100 ns ticks, and a duration must come out bit for bit as it does on the Mac.
/// </remarks>
public sealed class HoldGesture
{
    public abstract record Action
    {
        private Action() { }
        public sealed record None : Action;
        public sealed record Start : Action;
        public sealed record Finish(double Duration) : Action;
        public sealed record Cancel : Action;
    }

    /// <summary>Presses shorter than this need clear speech to count, so a stray tap does nothing.</summary>
    public const double ShortPress = 0.3;

    /// <summary>
    /// How long the key must stay down before the start click and the pill, which come
    /// together. A stray tap and a quick chord end sooner and so make no sound and show nothing.
    /// Recording itself starts at key down, so nothing said during this wait is lost.
    ///
    /// A chord can still come after this point (the hotkey, then an arrow a quarter second
    /// later). The click is not held back for it: a click tied tightly to every key press matters
    /// more than an occasional click on a slow chord. Such a chord is cancelled silently instead
    /// (see <see cref="OtherKey"/>).
    /// </summary>
    public const double AnnounceAfter = 0.15;

    /// <summary>What a hold shows and plays after it has lasted a while, if no other key came.</summary>
    public enum Feedback { Nothing, PillAndClick }

    public static Feedback FeedbackAfter(double elapsed) => elapsed < AnnounceAfter ? Feedback.Nothing : Feedback.PillAndClick;

    private double? _pressedAt;

    public bool IsHeld => _pressedAt is not null;

    public Action KeyDown(double time)
    {
        // Auto-repeat sends more key downs while held; only the first one counts.
        if (_pressedAt is not null) return new Action.None();
        _pressedAt = time;
        return new Action.Start();
    }

    public Action KeyUp(double time)
    {
        if (_pressedAt is not { } start) return new Action.None();
        _pressedAt = null;
        return new Action.Finish(Math.Max(0, time - start));
    }

    public Action Escape()
    {
        if (_pressedAt is null) return new Action.None();
        _pressedAt = null;
        return new Action.Cancel();
    }

    /// <summary>
    /// How long after key down another key still means "this was a keyboard shortcut". The
    /// hotkey plus an arrow, or a modifier plus a letter, is pressed as one movement, well inside
    /// half a second.
    /// </summary>
    public const double ChordWindow = 0.5;

    /// <summary>
    /// Another key went down while the hotkey is held. Early in the hold that is a chord (typing
    /// or a shortcut, not dictation) and the recording is dropped silently: before
    /// <see cref="AnnounceAfter"/> nothing was shown or played; after it, the pill goes at once
    /// without its fade, no stop click plays and nothing is transcribed or pasted. Later it is a
    /// key brushed in the middle of a long dictation, which must not throw the recording away:
    /// it is ignored and only Escape cancels.
    /// </summary>
    public Action OtherKey(double time)
    {
        if (_pressedAt is not { } start || !(time - start < ChordWindow)) return new Action.None();
        _pressedAt = null;
        return new Action.Cancel();
    }

    /// <summary>
    /// Whether a finished recording is worth transcribing. A quick tap must contain real speech
    /// (a key click is a few milliseconds of sound); a longer hold needs only a little.
    /// </summary>
    public static bool ShouldTranscribe(double duration, double voicedDuration) =>
        voicedDuration >= (duration < ShortPress ? 0.15 : 0.1);
}
