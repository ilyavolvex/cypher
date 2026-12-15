namespace Cypher.Logic.Flow;

/// <summary>
/// When the next live text tick may start. Each tick decodes the audio so far, which costs a few
/// hundred milliseconds on a fast machine and several times that on an older laptop. A fixed
/// once-a-second rhythm would keep a slow machine's cores busy for the whole take (hot laptop,
/// fans, lag in the app being dictated into), so the rhythm stretches with the cost instead: after
/// a tick that took T, the engine rests at least <see cref="RestFactor"/> times T before the next.
/// </summary>
/// <remarks>
/// The preview's share of the time is then T / (T + rest), at most 1 / (1 + <see cref="RestFactor"/>),
/// one third. On a fast machine (T up to a third of a second) nothing changes: one tick a second.
/// A machine three times slower updates about every 2 seconds, six times slower about every 4.
/// The update rate degrades; the load never goes above the cap.
/// </remarks>
public static class LivePacing
{
    /// <summary>The fastest rhythm: one tick a second, the rate the text was designed around.</summary>
    public const double Interval = 1;

    /// <summary>Rest after a tick, as a multiple of its own length. 2 keeps the duty cycle at or below one third.</summary>
    public const double RestFactor = 2;

    /// <summary>The earliest start of the next tick, from the last tick's start and end (seconds on one clock).</summary>
    public static double NextStart(double started, double ended) =>
        Math.Max(started + Interval, ended + RestFactor * (ended - started));
}
