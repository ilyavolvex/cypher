using Cypher.Logic.Interfaces;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Tests.Paste;

// Test list, written before the code (Mac: PasterTests.swift, plus the Windows-only cases).
// - a paste puts the text on the clipboard with the no-history markers, sends Ctrl+V once, and
//   the user's clipboard is back after 600 ms, not before
// - waiting for the restore (what quitting does) completes only after the full delay
// - two pastes in quick succession give back the clipboard from before the first one
// - a clipboard changed by someone else after the paste is not overwritten by the restore
// - a clipboard changed by someone else between two pastes is the one that comes back
// - elevated target: copy only, no keys, nothing restored later, also when a restore was pending
// - copy only with a separate clipboard text: that text stays; a real paste uses the full text
// - injection fails: copy only with the clipboard text, no restore
// - a clipboard carrying an exclusion marker (a password manager's) is not restored: emptied
// - held modifiers are waited out before the keys; the wait gives up at 300 ms
// - a busy clipboard is retried every 20 ms; busy through 10 tries gives up without touching it
// - a busy clipboard at restore time is retried
// - a busy clipboard on a second paste keeps the first paste's restore
// - a clipboard too large to keep: the paste goes on, nothing to restore, and the outcome says so once
// - a restore that fails every try keeps the clipboard for the next paste or for quitting
// - terminals get their own paste keys
public class PasterTests
{
    private readonly ManualClock _clock = new();
    private readonly FakeClipboard _board = new();
    private readonly FakeKeys _keys;
    private readonly Paster _paster;

    public PasterTests()
    {
        _keys = new FakeKeys(_clock);
        _paster = new Paster(_board, _keys, _clock);
        _board.UserCopies("user clipboard");
    }

    /// <summary>A paste that needs no waiting (no held modifier, clipboard free) finishes at once.</summary>
    private PasteOutcome Paste(string text, string? clipboardText = null) =>
        _paster.PasteAsync(text, clipboardText).Done();

    [Fact]
    public void PasteThenRestore()
    {
        Assert.Equal(PasteOutcome.Pasted, Paste("dictated text"));
        Assert.Equal("dictated text", _board.CurrentText);
        Assert.True(_board.HasOurMarkers);
        Assert.Equal([PasteKeys.CtrlV], _keys.Sent.Select(s => s.Keys));
        Assert.True(_paster.HasPendingRestore);

        _clock.AdvanceMs(599);
        Assert.Equal("dictated text", _board.CurrentText);
        _clock.AdvanceMs(1);
        Assert.Equal("user clipboard", _board.CurrentText);
        Assert.False(_board.HasOurMarkers);
        Assert.False(_paster.HasPendingRestore);
    }

    [Fact]
    public void FinishRestoreWaitsTheFullDelay()
    {
        Paste("dictated text");
        var finish = _paster.FinishRestoreAsync();
        _clock.AdvanceMs(300);
        Assert.False(finish.IsCompleted);
        _clock.AdvanceMs(300);
        Assert.True(finish.IsCompletedSuccessfully);
        Assert.Equal("user clipboard", _board.CurrentText);
    }

    [Fact]
    public void QuickSuccessionRestoresTheOriginal()
    {
        Paste("first");
        _clock.AdvanceMs(400);
        Paste("second");
        Assert.Equal("second", _board.CurrentText);
        _clock.AdvanceMs(400);
        Assert.Equal("second", _board.CurrentText);
        _clock.AdvanceMs(200);
        Assert.Equal("user clipboard", _board.CurrentText);
        Assert.Equal(2, _keys.Sent.Count);
    }

    [Fact]
    public void NewerClipboardWins()
    {
        Paste("dictated text");
        _board.UserCopies("copied meanwhile");
        _clock.AdvanceMs(600);
        Assert.Equal("copied meanwhile", _board.CurrentText);
        Assert.False(_paster.HasPendingRestore);
    }

    [Fact]
    public void ClipboardChangedBetweenPastesIsTheOneRestored()
    {
        Paste("first");
        _board.UserCopies("copied meanwhile");
        Paste("second");
        _clock.AdvanceMs(600);
        Assert.Equal("copied meanwhile", _board.CurrentText);
    }

    [Fact]
    public void ElevatedTargetCopiesOnly()
    {
        _keys.Elevated = true;
        var outcome = Paste("dictated text");
        Assert.Equal(PasteBlocker.ElevatedTarget, outcome.Blocker);
        Assert.True(outcome.CopiedOnly);
        Assert.Empty(_keys.Sent);
        Assert.False(_paster.HasPendingRestore);
        _clock.AdvanceMs(2000);
        Assert.Equal("dictated text", _board.CurrentText);
        Assert.True(_board.HasOurMarkers);
    }

    [Fact]
    public void CopyOnlyCancelsAPendingRestore()
    {
        Paste("pasted");
        _keys.Elevated = true;
        Paste("into an elevated window");
        _clock.AdvanceMs(800);
        Assert.Equal("into an elevated window", _board.CurrentText);
    }

    [Fact]
    public void CopyOnlyKeepsTheTextWithoutTheTrailingSpace()
    {
        Paste("dictated text ", clipboardText: "dictated text");
        Assert.Equal("dictated text ", _board.CurrentText);
        _clock.AdvanceMs(600);
        _keys.Elevated = true;
        Paste("dictated text ", clipboardText: "dictated text");
        Assert.Equal("dictated text", _board.CurrentText);
    }

    [Fact]
    public void InjectionFailedCopiesOnly()
    {
        _keys.SendWorks = false;
        var outcome = Paste("dictated text ", clipboardText: "dictated text");
        Assert.Equal(PasteBlocker.InjectionFailed, outcome.Blocker);
        Assert.True(outcome.CopiedOnly);
        Assert.False(_paster.HasPendingRestore);
        _clock.AdvanceMs(2000);
        Assert.Equal("dictated text", _board.CurrentText);
        Assert.True(_board.HasOurMarkers);
    }

    [Fact]
    public void ExclusionMarkedClipboardIsNotRestored()
    {
        _board.UserCopies("hunter2", exclusionMarker: true);
        Paste("dictated text");
        _clock.AdvanceMs(600);
        Assert.Empty(_board.Items);
    }

    [Fact]
    public void HeldModifiersAreWaitedOut()
    {
        _keys.ModifierHeldChecks = 3;
        var task = _paster.PasteAsync("dictated text");
        Assert.Empty(_keys.Sent);
        _clock.AdvanceMs(30);
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(0.030, _keys.Sent.Single().At, 3);
    }

    [Fact]
    public void ModifierWaitGivesUpAt300Ms()
    {
        _keys.ModifierHeldChecks = int.MaxValue;
        var task = _paster.PasteAsync("dictated text");
        _clock.AdvanceMs(299);
        Assert.Empty(_keys.Sent);
        _clock.AdvanceMs(1);
        Assert.Equal(PasteOutcome.Pasted, task.Done());
        Assert.Single(_keys.Sent);
    }

    [Fact]
    public void BusyClipboardIsRetried()
    {
        _board.BusyFor = 3;
        var task = _paster.PasteAsync("dictated text");
        _clock.AdvanceMs(59);
        Assert.Empty(_keys.Sent);
        _clock.AdvanceMs(1);
        Assert.Equal(PasteOutcome.Pasted, task.Done());
        Assert.Equal("dictated text", _board.CurrentText);
        _clock.AdvanceMs(600);
        Assert.Equal("user clipboard", _board.CurrentText);
    }

    [Fact]
    public void BusyClipboardThroughoutGivesUp()
    {
        _board.BusyFor = int.MaxValue;
        var task = _paster.PasteAsync("dictated text");
        _clock.AdvanceMs(1000);
        Assert.Equal(PasteBlocker.ClipboardUnavailable, task.Done().Blocker);
        Assert.False(task.Done().CopiedOnly);
        Assert.Equal(Paster.ClipboardAttempts, _board.Calls);
        Assert.Empty(_keys.Sent);
        _board.BusyFor = 0;
        Assert.Equal("user clipboard", _board.CurrentText);
        Assert.False(_paster.HasPendingRestore);
    }

    [Fact]
    public void BusyClipboardAtRestoreIsRetried()
    {
        Paste("dictated text");
        _board.BusyFor = 2;
        _clock.AdvanceMs(600);
        Assert.Equal("dictated text", _board.CurrentText);
        _clock.AdvanceMs(40);
        Assert.Equal("user clipboard", _board.CurrentText);
    }

    [Fact]
    public void BusyClipboardOnSecondPasteKeepsTheFirstRestore()
    {
        Paste("first");
        _board.BusyFor = int.MaxValue;
        var second = _paster.PasteAsync("second");
        _clock.AdvanceMs(200);
        Assert.Equal(PasteBlocker.ClipboardUnavailable, second.Done().Blocker);
        _board.BusyFor = 0;
        Assert.True(_paster.HasPendingRestore);
        _clock.AdvanceMs(600);
        Assert.Equal("user clipboard", _board.CurrentText);
    }

    [Fact]
    public void ClipboardTooLargeToKeepStillPastesAndSaysSoOnce()
    {
        _board.TooLarge = true;
        var outcome = Paste("dictated text");
        Assert.True(outcome.WasPasted);
        Assert.True(outcome.PreviousClipboardLost);
        Assert.False(_paster.HasPendingRestore);
        _clock.AdvanceMs(600);
        Assert.Equal("dictated text", _board.CurrentText);
        // The next paste finds our own text there, which is kept: nothing more to say.
        _board.TooLarge = false;
        Assert.Equal(PasteOutcome.Pasted, Paste("more text"));
    }

    [Fact]
    public void AdapterSnapshotOutcomesMapAsDocumented()
    {
        IClipboard board = new FakeClipboard { BusyFor = 1 };
        Assert.Equal(SnapshotOutcome.Busy, board.Snapshot(out var none));
        Assert.Null(none);
        Assert.Equal(SnapshotOutcome.Kept, board.Snapshot(out var kept));
        Assert.NotNull(kept);
        ((FakeClipboard)board).TooLarge = true;
        Assert.Equal(SnapshotOutcome.NotKept, board.Snapshot(out var notKept));
        Assert.Null(notKept);
    }

    [Fact]
    public void RestoreThatFailsEveryTryIsKeptForTheNextPaste()
    {
        Paste("first");
        _board.BusyFor = Paster.ClipboardAttempts;
        _clock.AdvanceMs(600 + 20 * Paster.ClipboardAttempts);
        Assert.Equal("first", _board.CurrentText);
        // The user's clipboard is not dropped: the next paste restores it after its own delay.
        Assert.True(_paster.HasPendingRestore);
        Paste("second");
        _clock.AdvanceMs(600);
        Assert.Equal("user clipboard", _board.CurrentText);
        Assert.False(_paster.HasPendingRestore);
    }

    [Fact]
    public void RestoreThatFailedEveryTryIsTriedAgainAtQuit()
    {
        Paste("first");
        _board.BusyFor = Paster.ClipboardAttempts;
        _clock.AdvanceMs(600 + 20 * Paster.ClipboardAttempts);
        Assert.True(_paster.HasPendingRestore);
        var quit = _paster.FinishRestoreAsync();
        Assert.True(quit.IsCompleted);
        Assert.Equal("user clipboard", _board.CurrentText);
        Assert.False(_paster.HasPendingRestore);
    }

    [Fact]
    public void FailedRestoreIsDroppedWhenTheUserCopiedMeanwhile()
    {
        Paste("first");
        _board.BusyFor = Paster.ClipboardAttempts;
        _clock.AdvanceMs(600 + 20 * Paster.ClipboardAttempts);
        _board.UserCopies("newer");
        _paster.FinishRestoreAsync();
        Assert.Equal("newer", _board.CurrentText);
        Assert.False(_paster.HasPendingRestore);
    }

    [Theory]
    [InlineData("notepad", PasteKeys.CtrlV)]
    [InlineData("Code", PasteKeys.CtrlV)]
    [InlineData("WindowsTerminal", PasteKeys.ShiftInsert)]
    [InlineData("cmd", PasteKeys.ShiftInsert)]
    [InlineData("POWERSHELL", PasteKeys.ShiftInsert)]
    [InlineData("mintty", PasteKeys.ShiftInsert)]
    [InlineData("wezterm-gui", PasteKeys.CtrlShiftV)]
    [InlineData("alacritty", PasteKeys.CtrlShiftV)]
    public void TerminalsGetTheirOwnPasteKeys(string app, PasteKeys expected)
    {
        _keys.App = app;
        Paste("ls -la");
        Assert.Equal(expected, _keys.Sent.Single().Keys);
        Assert.Equal(expected != PasteKeys.CtrlV, Terminals.Contains(app));
    }
}
