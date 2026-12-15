using System.Collections.Concurrent;
using Cypher.Logic.Interfaces;

namespace Cypher.App.Tests;

/// <summary>Skips when the model or the corpus audio is not on this machine.</summary>
public sealed class NeedsModelFact : FactAttribute
{
    public NeedsModelFact()
    {
        if (!File.Exists(Path.Combine(Paths.Model, "tokens.txt")) || !Directory.Exists(Paths.Audio))
            Skip = "model folder or corpus audio not present";
    }
}

internal static class Paths
{
    /// <summary>The cypher-windows folder, found by walking up from the test binary.</summary>
    public static readonly string Root = FindRoot();
    public static string Model => Path.Combine(Root, "models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8");
    public static string Audio => Path.Combine(Root, "engine-test/audio");
    public static string Corpus => Path.Combine(Root, "engine-test/results-v1.csv");
    /// <summary>The word lists, copied beside the test binary as the app ships them beside Cypher.exe.</summary>
    public static string Language => Path.Combine(AppContext.BaseDirectory, "Language");

    /// <summary>From the test binary up, then from this source file up (a build with --artifacts-path puts the binary elsewhere).</summary>
    private static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(SourceFile()) ?? "" })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, "models")) && Directory.Exists(Path.Combine(d.FullName, "src"))) return d.FullName;
        return "";
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;
}

/// <summary>
/// The WPF dispatcher in miniature: callbacks posted to it run on the test thread, in order,
/// when the test pumps. Installed as the current context, so every await in the controller and
/// the shell comes back to the test thread as it comes back to the dispatcher in the app.
/// </summary>
internal sealed class TestDispatcher : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback, object?)> _queue = new();
    private readonly int _thread = Environment.CurrentManagedThreadId;

    public TestDispatcher() => SetSynchronizationContext(this);

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (Environment.CurrentManagedThreadId != _thread) throw new InvalidOperationException("Send from another thread would block the dispatcher.");
        d(state);
    }

    /// <summary>Runs posted work until <paramref name="done"/> holds, waiting for work from other threads (hashing, the fake network) meanwhile.</summary>
    public void RunUntil(Func<bool> done, int timeoutMs = 10_000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!done())
        {
            if (Environment.TickCount64 > deadline) throw new TimeoutException("the condition never held");
            if (_queue.TryTake(out var work, 20)) work.Item1(work.Item2);
        }
        Drain();
    }

    /// <summary>Runs everything already posted, and what that posts in turn.</summary>
    public void Drain()
    {
        while (_queue.TryTake(out var work)) work.Item1(work.Item2);
    }
}

/// <summary>A clock that moves only when told. Due delays complete on <see cref="Advance"/>; their continuations are posted to the dispatcher.</summary>
internal sealed class ManualClock : IClock
{
    private readonly List<(double Due, TaskCompletionSource Done)> _waiters = [];

    public double Now { get; private set; } = 1000;
    public DateTimeOffset WallNow => new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero).AddSeconds(Now);

    public Task Delay(TimeSpan delay, CancellationToken cancellation = default)
    {
        if (cancellation.IsCancellationRequested) return Task.FromCanceled(cancellation);
        var done = new TaskCompletionSource();
        cancellation.Register(() => done.TrySetCanceled(cancellation));
        lock (_waiters) _waiters.Add((Now + delay.TotalSeconds, done));
        return done.Task;
    }

    /// <summary>Moves forward in 10 ms steps, completing every delay that falls due, and lets the dispatcher run after each step.</summary>
    public void Advance(double seconds, TestDispatcher dispatcher)
    {
        var end = Now + seconds;
        while (Now < end - 1e-9)
        {
            Now = Math.Min(end, Now + 0.01);
            List<(double Due, TaskCompletionSource Done)> due;
            lock (_waiters)
            {
                due = _waiters.Where(w => w.Due <= Now + 1e-9).ToList();
                foreach (var w in due) _waiters.Remove(w);
            }
            foreach (var w in due) w.Done.TrySetResult();
            dispatcher.Drain();
        }
    }
}
