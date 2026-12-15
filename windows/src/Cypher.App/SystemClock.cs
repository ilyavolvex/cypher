using System.Diagnostics;
using Cypher.Logic.Interfaces;

namespace Cypher.App;

/// <summary>
/// The real clock. <see cref="Now"/> is the monotonic Stopwatch (QueryPerformanceCounter on
/// Windows), so a change of the wall clock or a time zone never moves a hold threshold.
/// </summary>
public sealed class SystemClock : IClock
{
    public double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public DateTimeOffset WallNow => DateTimeOffset.Now;

    /// <summary>Task.Delay: awaited on the dispatcher, it continues on the dispatcher.</summary>
    public Task Delay(TimeSpan delay, CancellationToken cancellation = default) => Task.Delay(delay, cancellation);
}
