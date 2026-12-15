using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Paste;

/// <summary>
/// The paste sequence (Mac: <c>Paster.swift</c>): keep the user's clipboard once, put our text
/// there with the no-history markers, wait for held modifiers, send the paste keys, and put the
/// user's clipboard back 600 ms later if nothing else has written it meanwhile.
/// </summary>
/// <remarks>
/// Every decision is here so it is tested on the Mac; <see cref="IClipboard"/> and
/// <see cref="IKeyInjector"/> are thin Win32 calls. Runs on the controller's thread; the awaits
/// come back to it through its synchronization context, so no state is shared across threads.
/// </remarks>
public sealed class Paster : IPaster
{
    /// <summary>Apps read the clipboard asynchronously after the paste keys; this is how long they get (Mac: 600 ms).</summary>
    public static readonly TimeSpan RestoreDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// How long a modifier still held is waited out. Windows applies the physical modifier state
    /// to injected keys (the Mac sets the flags explicitly instead), so a held Alt would turn
    /// Ctrl+V into Ctrl+Alt+V, which is AltGr+V on many layouts.
    /// </summary>
    public static readonly TimeSpan ModifierWait = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan ModifierPoll = TimeSpan.FromMilliseconds(10);

    /// <summary>The clipboard is a shared lock other apps hold briefly; this many tries, this far apart.</summary>
    public const int ClipboardAttempts = 10;
    public static readonly TimeSpan ClipboardRetryDelay = TimeSpan.FromMilliseconds(20);

    private readonly IClipboard _clipboard;
    private readonly IKeyInjector _keys;
    private readonly IClock _clock;

    /// <summary>Clipboard from before our first paste, waiting to be put back. Null: nothing to restore.</summary>
    private ClipboardSnapshot? _saved;
    /// <summary>The clipboard's sequence number right after our text went on it.</summary>
    private uint _ourSequence;
    private CancellationTokenSource? _restoreCancel;
    private Task? _restoreTask;
    /// <summary>This paste found a clipboard too large to keep; said once in its outcome.</summary>
    private bool _lostThisPaste;

    public Paster(IClipboard clipboard, IKeyInjector keys, IClock clock)
    {
        _clipboard = clipboard;
        _keys = keys;
        _clock = clock;
    }

    public bool HasPendingRestore => _saved is not null;

    public async Task<PasteOutcome> PasteAsync(string text, string? clipboardText = null)
    {
        CancelRestore();
        _lostThisPaste = false;
        if (_keys.ForegroundIsElevated()) return await CopyOnly(clipboardText ?? text, PasteBlocker.ElevatedTarget);

        // Keep the user's clipboard only once when dictations come in quick succession. If someone
        // else wrote the clipboard since our last paste, that newer content is the user's now.
        if (_saved is null || _clipboard.SequenceNumber != _ourSequence)
        {
            var (read, (result, snapshot)) = await Retry(() =>
            {
                var r = _clipboard.Snapshot(out var s);
                return (r != SnapshotOutcome.Busy, (r, s));
            });
            // Busy throughout: nothing was touched, so do not touch it now either.
            if (!read) return RestoreLater(PasteBlocker.ClipboardUnavailable);
            // Too large or too slow to keep: the paste still goes ahead, with nothing to put back.
            _saved = result == SnapshotOutcome.Kept ? snapshot : null;
            _lostThisPaste = result == SnapshotOutcome.NotKept;
        }

        var (set, _) = await Retry(() => (_clipboard.TrySetText(text), 0));
        if (!set) return RestoreLater(PasteBlocker.ClipboardUnavailable);
        _ourSequence = _clipboard.SequenceNumber;

        var waited = TimeSpan.Zero;
        while (_keys.AnyModifierHeld() && waited < ModifierWait)
        {
            await _clock.Delay(ModifierPoll);
            waited += ModifierPoll;
        }

        // Read at the last moment: the keys go to whatever is in front now.
        if (!_keys.Send(Terminals.KeysFor(_keys.ForegroundApp())))
        {
            // Our text is on the clipboard already; the user pastes it by hand.
            return await CopyOnly(clipboardText ?? text, PasteBlocker.InjectionFailed, alreadySet: clipboardText is null);
        }

        if (_saved is not null) ScheduleRestore();
        return new PasteOutcome(null, _lostThisPaste);
    }

    /// <summary>
    /// The pending restore, waited out; or, when an earlier restore gave up because the clipboard
    /// stayed busy, one more try now (the last chance before quitting).
    /// </summary>
    public Task FinishRestoreAsync() =>
        _restoreTask ?? (_saved is not null ? Restore(CancellationToken.None) : Task.CompletedTask);

    /// <summary>
    /// The user has to paste by hand, so the text must stay on the clipboard: a later restore would
    /// take it away. The clipboard from before is replaced, as with any copy (Mac: copiedOnly).
    /// </summary>
    private async Task<PasteOutcome> CopyOnly(string text, PasteBlocker blocker, bool alreadySet = false)
    {
        _saved = null;
        if (alreadySet) return new PasteOutcome(blocker);
        var (set, _) = await Retry(() => (_clipboard.TrySetText(text), 0));
        return new PasteOutcome(set ? blocker : PasteBlocker.ClipboardUnavailable);
    }

    /// <summary>Gives up on this paste but keeps an earlier paste's restore going.</summary>
    private PasteOutcome RestoreLater(PasteBlocker blocker)
    {
        if (_saved is not null) ScheduleRestore();
        return new PasteOutcome(blocker);
    }

    private void CancelRestore()
    {
        _restoreCancel?.Cancel();
        _restoreCancel = null;
        _restoreTask = null;
    }

    private void ScheduleRestore()
    {
        var cancel = new CancellationTokenSource();
        _restoreCancel = cancel;
        _restoreTask = RestoreAfterDelay(cancel.Token);
    }

    private async Task RestoreAfterDelay(CancellationToken cancel)
    {
        try { await _clock.Delay(RestoreDelay, cancel); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested) return;
        await Restore(cancel);
    }

    private async Task Restore(CancellationToken cancel)
    {
        var done = true;
        // If something else changed the clipboard meanwhile, that newer content wins.
        if (_saved is { } saved && _clipboard.SequenceNumber == _ourSequence)
        {
            // A secret a password manager put there is not handed back: the manager clears it
            // after a while by watching for its own change, and a restore would leave it behind
            // for good. The clipboard is emptied instead, so our text does not linger either.
            (done, _) = await Retry(() => (saved.CarriesExclusionMarker ? _clipboard.TryClear() : _clipboard.TryRestore(saved), 0), cancel);
        }
        if (cancel.IsCancellationRequested) return;
        // Every try failed (another app kept the clipboard open): the user's clipboard is kept,
        // and the next paste schedules the restore again, or quitting tries once more.
        if (done) _saved = null;
        _restoreTask = null;
        _restoreCancel = null;
    }

    /// <summary>Tries <paramref name="attempt"/> up to <see cref="ClipboardAttempts"/> times.</summary>
    private async Task<(bool Ok, T Value)> Retry<T>(Func<(bool Ok, T Value)> attempt, CancellationToken cancel = default)
    {
        for (var i = 1; ; i++)
        {
            var result = attempt();
            if (result.Ok || i == ClipboardAttempts || cancel.IsCancellationRequested) return result;
            try { await _clock.Delay(ClipboardRetryDelay, cancel); }
            catch (OperationCanceledException) { return result; }
        }
    }
}
