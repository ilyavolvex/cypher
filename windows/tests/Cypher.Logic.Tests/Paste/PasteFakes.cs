using Cypher.Logic.Interfaces;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Tests.Paste;

/// <summary>
/// A clock that only moves when the test says so. Delays complete inside <see cref="Advance"/>,
/// and with no synchronization context the awaiting code runs right there, so a test reads like
/// a timeline. Each test calls <see cref="ManualClock"/>'s constructor first, which drops xUnit's
/// context for that test's thread.
/// </summary>
internal sealed class ManualClock : IClock
{
    private readonly List<(double Due, TaskCompletionSource Done, CancellationToken Cancel)> _waiters = [];

    public ManualClock() => SynchronizationContext.SetSynchronizationContext(null);

    public double Now { get; private set; }
    public DateTimeOffset WallNow => DateTimeOffset.UnixEpoch.AddSeconds(Now);

    public Task Delay(TimeSpan delay, CancellationToken cancellation = default)
    {
        if (cancellation.IsCancellationRequested) return Task.FromCanceled(cancellation);
        var done = new TaskCompletionSource();
        cancellation.Register(() => done.TrySetCanceled(cancellation));
        _waiters.Add((Now + delay.TotalSeconds, done, cancellation));
        return done.Task;
    }

    /// <summary>Moves time forward in 1 ms steps, completing every delay that falls due.</summary>
    public void Advance(TimeSpan by)
    {
        var end = Now + by.TotalSeconds;
        while (true)
        {
            var next = _waiters.Where(w => !w.Done.Task.IsCompleted).OrderBy(w => w.Due).FirstOrDefault();
            if (next.Done is null || next.Due > end + 1e-9) break;
            Now = Math.Max(Now, next.Due);
            _waiters.Remove(next);
            next.Done.TrySetResult();
        }
        Now = end;
        _waiters.RemoveAll(w => w.Done.Task.IsCompleted);
    }

    public void AdvanceMs(double ms) => Advance(TimeSpan.FromMilliseconds(ms));
}

/// <summary>A clipboard in memory with Windows' sequence number and a switch for "another app has it open".</summary>
internal sealed class FakeClipboard : IClipboard
{
    public const uint Text = 13, Html = 49_300, Marker = 49_400;

    public List<ClipboardItem> Items { get; private set; } = [];
    public uint SequenceNumber { get; private set; } = 1;
    /// <summary>The next this many calls fail as if another app held the clipboard open.</summary>
    public int BusyFor { get; set; }
    public int Calls { get; private set; }
    /// <summary>Set by <see cref="TrySetText"/>: the three no-history, no-cloud formats went with the text.</summary>
    public bool HasOurMarkers { get; private set; }
    /// <summary>Snapshot reports the clipboard as over the size limit.</summary>
    public bool TooLarge { get; set; }

    public string? CurrentText => Items.FirstOrDefault(i => i.Format == Text) is { } t ? System.Text.Encoding.Unicode.GetString(t.Data) : null;

    /// <summary>What another app copying does.</summary>
    public void UserCopies(string text, bool exclusionMarker = false)
    {
        Items = [new ClipboardItem(Text, System.Text.Encoding.Unicode.GetBytes(text))];
        if (exclusionMarker) Items.Add(new ClipboardItem(Marker, []));
        HasOurMarkers = false;
        SequenceNumber++;
    }

    private bool Busy()
    {
        Calls++;
        if (BusyFor <= 0) return false;
        BusyFor--;
        return true;
    }

    public bool TrySnapshot(out ClipboardSnapshot? snapshot)
    {
        snapshot = null;
        if (Busy()) return false;
        if (TooLarge) return true;
        snapshot = new ClipboardSnapshot(Items.Select(i => i with { Data = (byte[])i.Data.Clone() }).ToList(),
                                         Items.Any(i => i.Format == Marker) || HasOurMarkers);
        return true;
    }

    public bool TrySetText(string text)
    {
        if (Busy()) return false;
        Items = [new ClipboardItem(Text, System.Text.Encoding.Unicode.GetBytes(text))];
        HasOurMarkers = true;
        SequenceNumber++;
        return true;
    }

    public bool TryRestore(ClipboardSnapshot snapshot)
    {
        if (Busy()) return false;
        Items = snapshot.Items.ToList();
        HasOurMarkers = false;
        SequenceNumber++;
        return true;
    }

    public bool TryClear()
    {
        if (Busy()) return false;
        Items = [];
        HasOurMarkers = false;
        SequenceNumber++;
        return true;
    }
}

internal sealed class FakeKeys : IKeyInjector
{
    public string App { get; set; } = "notepad";
    public bool Elevated { get; set; }
    public bool SendWorks { get; set; } = true;
    /// <summary>A modifier stays held for this many more checks.</summary>
    public int ModifierHeldChecks { get; set; }
    public List<(PasteKeys Keys, double At)> Sent { get; } = [];
    private readonly ManualClock _clock;

    public FakeKeys(ManualClock clock) => _clock = clock;

    public string ForegroundApp() => App;
    public bool ForegroundIsElevated() => Elevated;

    public bool AnyModifierHeld()
    {
        if (ModifierHeldChecks <= 0) return false;
        ModifierHeldChecks--;
        return true;
    }

    public bool Send(PasteKeys keys)
    {
        Sent.Add((keys, _clock.Now));
        return SendWorks;
    }
}

internal static class TaskTestExtensions
{
    /// <summary>The result of a task the manual clock has already run to the end; fails the test if it has not.</summary>
    public static T Done<T>(this Task<T> task)
    {
        Assert.True(task.IsCompleted, "the task should have finished by now");
        return task.GetAwaiter().GetResult();
    }
}
