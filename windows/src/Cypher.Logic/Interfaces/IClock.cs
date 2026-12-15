namespace Cypher.Logic.Interfaces;

/// <summary>
/// Time for the dictation flow, so tests can script a whole dictation (hold thresholds, chord
/// window, start gate, the 10 minute cap) without waiting. Mac counterpart: no type of its own;
/// <c>AppModel.swift</c> reads <c>CACurrentMediaTime</c>, <c>ProcessInfo.systemUptime</c>,
/// <c>Date()</c> and sleeps with <c>Task.sleep</c>.
/// </summary>
/// <remarks>
/// Threading: any thread. In the app, <see cref="Delay"/> continues on the caller's
/// synchronization context like any awaited task; the fake completes delays when the test advances time.
/// </remarks>
public interface IClock
{
    /// <summary>Monotonic seconds (Mac: <c>CACurrentMediaTime</c>). Only differences mean anything.</summary>
    double Now { get; }

    /// <summary>Wall-clock time, for the language tie break and history (Mac: <c>Date()</c>).</summary>
    DateTimeOffset WallNow { get; }

    /// <summary>Completes after <paramref name="delay"/> (Mac: <c>Task.sleep</c>).</summary>
    Task Delay(TimeSpan delay, CancellationToken cancellation = default);
}
