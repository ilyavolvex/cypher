using Cypher.Core;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Tests.Flow;

// QA additions to DictationControllerTests: odd event orders, boundaries of the hold and chord
// windows, stale events from earlier takes, and the delivery chain when a take in the middle
// ends early or a leaf fails. Tests marked BUG fail on purpose and document a defect.
public class QaDictationControllerTests
{
    private const string Sentence = "This is a test of dictation";

    // Odd event orders

    [Fact]
    public void UpWithoutDownDoesNothing()
    {
        using var rig = new FlowRig();
        rig.Up();
        rig.Ms(5000);
        Assert.Empty(rig.Script);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void EscapeWithoutHoldDoesNothing()
    {
        using var rig = new FlowRig();
        rig.Escape();
        rig.OtherKey();
        rig.Ms(1000);
        Assert.Empty(rig.Script);
    }

    [Fact]
    public void SecondDownWhileHeldIsIgnored()
    {
        // The hook reports only fresh presses, but a duplicated down (a missed up healed by the
        // matcher) must not open a second take on top of the first.
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Ms(30);
        rig.Flow();
        rig.Ms(300);
        rig.Down();
        rig.Ms(700);
        rig.Up();
        Assert.Single(rig.Script, l => l.EndsWith("recorder start 1", StringComparison.Ordinal));
        Assert.DoesNotContain(rig.Script, l => l.Contains("recorder start 2", StringComparison.Ordinal));
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void EscapeWhileTranscribingDoesNotDropThePaste()
    {
        using var rig = new FlowRig();
        var held = new TaskCompletionSource<Transcription>();
        rig.Transcriber.Hold = held;
        rig.Dictate(Sentence);
        rig.Escape();
        held.SetResult(new Transcription(Sentence, null, 1, 0));
        Assert.Single(rig.Paster.Pasted);
        Assert.DoesNotContain(rig.Script, l => l.Contains("Dictation cancelled", StringComparison.Ordinal));
    }

    [Fact]
    public void ReleaseAfterRefusedOpenDoesNothingAndTheNextPressWorks()
    {
        using var rig = new FlowRig();
        rig.Recorder.StartError = new InvalidOperationException("No microphone is available.");
        rig.Down();
        rig.Ms(800);
        rig.Up();
        Assert.Empty(rig.Paster.Pasted);
        Assert.Equal(1, rig.Script.Count(l => l.EndsWith("recorder cancel", StringComparison.Ordinal)));

        rig.Recorder.StartError = null;
        rig.Dictate(Sentence);
        Assert.Contains(rig.Script, l => l.EndsWith("recorder start 2", StringComparison.Ordinal));
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void GivenUpTakeIgnoresTheLaterReleaseAndEscape()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Ms(3000);
        Assert.False(rig.Controller.IsRecording);
        var before = rig.Script.Count;
        // The hook forgot the hold, but a real source may still deliver these.
        rig.Hotkeys.Raise(HotkeyEvent.Up);
        rig.Hotkeys.Raise(HotkeyEvent.Escape);
        rig.Ms(1000);
        Assert.Equal(before, rig.Script.Count);
    }

    [Fact]
    public void LateAudioFromAnEarlierTakeIsIgnored()
    {
        using var rig = new FlowRig();
        rig.Dictate(Sentence);
        rig.Script.Clear();
        rig.Down();
        // Take 1's flowing arrives late, during take 2.
        rig.Recorder.RaiseFlowing(1);
        rig.Ms(200);
        Assert.Equal(["0 recorder start 2", "150 pill starting"], rig.Script.Select(Relative(rig)).ToList());
        rig.Recorder.RaiseBlocked(1);
        Assert.True(rig.Controller.IsRecording);
    }

    /// <summary>Rewrites script lines to times relative to the first line, so the assertions read from zero.</summary>
    private static Func<string, string> Relative(FlowRig rig)
    {
        var first = double.Parse(rig.Script[0].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        return l =>
        {
            var space = l.IndexOf(' ', StringComparison.Ordinal);
            var t = double.Parse(l[..space], System.Globalization.CultureInfo.InvariantCulture) - first;
            return t.ToString(System.Globalization.CultureInfo.InvariantCulture) + l[space..];
        };
    }

    // Boundaries

    [Theory]
    [InlineData(149, false)]
    [InlineData(150, true)]
    public void ClickComesExactlyAtTheHoldThreshold(double releaseMs, bool clicked)
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(releaseMs);
        rig.Up();
        rig.Ms(1000);
        Assert.Equal(clicked, rig.Script.Contains("150 sound start"));
    }

    [Theory]
    [InlineData(499, true)]
    [InlineData(500, false)]
    public void ChordWindowEndsAtHalfASecond(double otherKeyMs, bool cancelled)
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Flow();
        rig.Ms(otherKeyMs);
        rig.OtherKey();
        rig.Ms(1000 - otherKeyMs);
        rig.Up();
        Assert.Equal(cancelled, rig.Paster.Pasted.Count == 0);
        // A chord-cancelled take never plays the stop click.
        Assert.Equal(!cancelled, rig.Script.Any(l => l.EndsWith("sound stop", StringComparison.Ordinal)));
    }

    [Fact]
    public void ShortReleaseBeforeAudioIsQuiet()
    {
        // Under the short press threshold (0.3 s) no "not ready" toast, though the dimmed pill showed.
        using var rig = new FlowRig();
        rig.Down();
        rig.Ms(250);
        rig.Up();
        Assert.Equal(["0 recorder start 1", "150 pill starting", "250 pill hide", "250 recorder cancel"], rig.Script);
    }

    [Fact]
    public void BlockedMicrophoneChordNeverToasts()
    {
        using var rig = new FlowRig();
        rig.Recorder.IsBlockedBySettings = true;
        rig.Down();
        rig.Ms(100);
        rig.OtherKey();
        rig.Ms(1000);
        Assert.DoesNotContain(rig.Script, l => l.Contains("toast", StringComparison.Ordinal));
    }

    [Fact]
    public void BlockedMicrophoneQuickSecondPressToastsOnlyOnce()
    {
        // Press, release at 100 ms, press again at 200 ms and hold: the first press's wait ends at
        // 500 ms while the key is held again, but it is not the same press, so only one toast.
        using var rig = new FlowRig();
        rig.Recorder.IsBlockedBySettings = true;
        rig.Down();
        rig.Ms(100);
        rig.Up();
        rig.Ms(100);
        rig.Down();
        rig.Ms(1000);
        Assert.Equal(["700 toast Microphone access is off. Turn it on in Settings. (clickable)"], rig.Script);
    }

    [Fact]
    public void MicrophoneUnblockedBetweenPressesRecords()
    {
        using var rig = new FlowRig();
        rig.Recorder.IsBlockedBySettings = true;
        rig.Down();
        rig.Ms(600);
        rig.Up();
        rig.Recorder.IsBlockedBySettings = false;
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
        Assert.False(rig.Controller.MicrophoneBlocked);
    }

    [Fact]
    public void CappedSilentTakePastesNothingAndTheNextPressStartsFresh()
    {
        using var rig = new FlowRig();
        rig.Recorder.Voiced = 0;
        rig.Down();
        rig.Flow();
        rig.Clock.Advance(DictationController.MaxRecording);
        Assert.Empty(rig.Paster.Pasted);
        Assert.DoesNotContain(rig.Script, l => l.Contains("Stopped at 10 minutes", StringComparison.Ordinal));
        Assert.False(rig.Controller.IsRecording);
        rig.Up();
        rig.Recorder.Voiced = null;
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void CapDoesNotFireForAnEarlierTakeDuringALaterOne()
    {
        using var rig = new FlowRig();
        rig.Dictate(Sentence);
        rig.Ms(DictationController.MaxRecording.TotalMilliseconds - 2000);
        // Take 2 starts shortly before take 1's cap timer falls due.
        rig.Transcriber.NextText = "Second one is right here";
        rig.Down();
        rig.Flow();
        rig.Ms(5000);
        Assert.True(rig.Controller.IsRecording);
        rig.Up();
        Assert.Equal(2, rig.Paster.Pasted.Count);
        Assert.DoesNotContain(rig.Script, l => l.Contains("Stopped at 10 minutes", StringComparison.Ordinal));
    }

    // Quit

    [Fact]
    public async Task QuitInsideTheHoldThresholdPastesNothing()
    {
        // As on the Mac: a press younger than 150 ms is a tap even when quitting.
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Flow();
        rig.Ms(100);
        await rig.Controller.FinishBeforeQuit();
        Assert.Empty(rig.Paster.Pasted);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public async Task QuitWaitsAtMostTheDeadlineForAHungTranscription()
    {
        using var rig = new FlowRig();
        rig.Transcriber.Hold = new TaskCompletionSource<Transcription>();
        rig.Dictate(Sentence);
        Assert.True(rig.Controller.HasWorkBeforeQuit);
        var quit = rig.Controller.FinishBeforeQuit();
        Assert.False(quit.IsCompleted);
        rig.Clock.Advance(DictationController.QuitDeadline + TimeSpan.FromSeconds(1));
        await quit.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("paster finish restore", rig.Script[^1].Split(' ', 2)[1]);
    }

    // The delivery chain

    [Fact]
    public void TooShortTakeBetweenTwoDictationsKeepsPasteOrder()
    {
        // Was a bug (shared with the Mac's AppModel): TranscribeAndPaste returned "too short" (and
        // "transcription failed") before it awaits the earlier dictation, so its task is the new
        // paste tail although the earlier one has not pasted. A third dictation then waits only for
        // the finished middle one and pastes before the first.
        using var rig = new FlowRig();
        var first = new TaskCompletionSource<Transcription>();
        rig.Transcriber.Hold = first;
        rig.Dictate("First sentence is right here");
        rig.Recorder.Voiced = 0.01;
        rig.Dictate("never transcribed");
        rig.Recorder.Voiced = null;
        rig.Dictate("Third sentence comes after it");
        first.SetResult(new Transcription("First sentence is right here", null, 1, 0));
        Assert.Equal(2, rig.Paster.Pasted.Count);
        Assert.StartsWith("First", rig.Paster.Pasted[0], StringComparison.Ordinal);
    }

    [Fact]
    public void FailedTranscriptionBetweenTwoDictationsKeepsPasteOrder()
    {
        // Same defect through the "transcription failed" return.
        using var rig = new FlowRig();
        var first = new TaskCompletionSource<Transcription>();
        rig.Transcriber.Hold = first;
        rig.Dictate("First sentence is right here");
        rig.Transcriber.Fail = true;
        rig.Dictate("this one fails");
        rig.Transcriber.Fail = false;
        rig.Dictate("Third sentence comes after it");
        first.SetResult(new Transcription("First sentence is right here", null, 1, 0));
        Assert.Equal(2, rig.Paster.Pasted.Count);
        Assert.StartsWith("First", rig.Paster.Pasted[0], StringComparison.Ordinal);
    }

    [Fact]
    public void RecorderStopFailureDoesNotStrandTheFlow()
    {
        // IRecorder.StopAsync does not promise not to throw. When it does, Deliver faults before
        // TranscribeAndPaste: the pill's processing state is never ended, PendingDictations stays
        // at 1 for good (every quit then waits the full 4 s), and every later dictation awaits the
        // faulted paste tail, throws, and is never pasted.
        using var rig = new FlowRig();
        var recorder = new StopFailingRecorder(rig.Recorder);
        var hotkeys = new FakeHotkeys(rig);
        var paster = new FakePaster(rig);
        var controller = new DictationController(rig.Settings, rig.History, rig.Dictionary, hotkeys, recorder, paster, new PasteMemory(),
                                                 rig.Probe, new FakePill(rig), new FakeSounds(rig), new FakeToast(rig), rig.Clock,
                                                 rig.Transcriber, rig.Model, new TimingLog(Path.Combine(rig.Folder, "qa.log"), enabled: false, rig.Clock));
        controller.Start();
        void Take(string text)
        {
            rig.Transcriber.NextText = text;
            hotkeys.IsHolding = true;
            hotkeys.Raise(HotkeyEvent.Down);
            rig.Ms(30);
            recorder.RaiseFlowing(recorder.LastSession);
            rig.Ms(970);
            hotkeys.IsHolding = false;
            hotkeys.Raise(HotkeyEvent.Up);
            rig.Ms(100);
        }

        recorder.FailStop = true;
        Take("lost to the device");
        recorder.FailStop = false;
        Take(Sentence);
        try
        {
            Assert.Equal(0, controller.PendingDictations);
            Assert.Single(paster.Pasted);
        }
        finally
        {
            controller.Stop();
        }
    }

    [Fact]
    public void PasterExceptionDoesNotStrandTheFlow()
    {
        // Same chain through IPaster.PasteAsync throwing (a clipboard API surfacing an exception):
        // the counter never comes down and the next dictation is lost behind the faulted tail.
        using var rig = new FlowRig();
        var hotkeys = new FakeHotkeys(rig);
        var paster = new ThrowOncePaster();
        var controller = new DictationController(rig.Settings, rig.History, rig.Dictionary, hotkeys, rig.Recorder, paster, new PasteMemory(),
                                                 rig.Probe, new FakePill(rig), new FakeSounds(rig), new FakeToast(rig), rig.Clock,
                                                 rig.Transcriber, rig.Model, new TimingLog(Path.Combine(rig.Folder, "qa.log"), enabled: false, rig.Clock));
        controller.Start();
        void Take(string text)
        {
            rig.Transcriber.NextText = text;
            hotkeys.IsHolding = true;
            hotkeys.Raise(HotkeyEvent.Down);
            rig.Ms(30);
            rig.Recorder.RaiseFlowing(rig.Recorder.LastSession);
            rig.Ms(970);
            hotkeys.IsHolding = false;
            hotkeys.Raise(HotkeyEvent.Up);
            rig.Ms(100);
        }

        Take("first one hits the exception");
        Take(Sentence);
        try
        {
            Assert.Equal(0, controller.PendingDictations);
            Assert.Single(paster.Pasted);
        }
        finally
        {
            controller.Stop();
        }
    }

    // Text invariants end to end

    [Theory]
    [InlineData("This is a test of dictation")]
    [InlineData("Is this the right way to do it?")]
    [InlineData("so what I wanted to say is that")]
    [InlineData("Привет как у тебя сегодня дела")]
    [InlineData("  lots   of  spaces around here  ")]
    [InlineData("one")]
    [InlineData("Wait, what,")]
    [InlineData("See the file (the big one)")]
    public void PasteEndsWithExactlyOneSpaceAndHistoryWithNone(string engine)
    {
        using var rig = new FlowRig();
        rig.Settings.Languages = [DictationLanguage.English, DictationLanguage.Russian];
        foreach (var context in new Joiner.Context[] { new Joiner.Context.Unknown(), new Joiner.Context.Known(""), new Joiner.Context.Known("Earlier words") })
        {
            rig.Probe.Next = ContextRead.Unknown("notepad") with { Context = context, Following = new Joiner.Following.End() };
            rig.Dictate(engine);
            var pasted = rig.Paster.Pasted[^1];
            Assert.EndsWith(" ", pasted, StringComparison.Ordinal);
            Assert.False(pasted.EndsWith("  ", StringComparison.Ordinal), $"two trailing spaces: [{pasted}]");
            Assert.False(pasted.StartsWith("  ", StringComparison.Ordinal), $"two leading spaces: [{pasted}]");
            var kept = rig.History.Items[0].Text;
            Assert.Equal(kept.Trim(), kept);
            Assert.Equal(pasted.Trim(), kept);
            Assert.Equal(kept, rig.Controller.LastPastedText);
        }
    }

    [Theory]
    [InlineData("so what I wanted to say is that")]
    [InlineData("and then we went to the")]
    [InlineData("Wait, what,")]
    public void TakeEndingMidSentenceGetsNoPeriod(string engine)
    {
        using var rig = new FlowRig();
        rig.Dictate(engine);
        Assert.False(rig.Paster.Pasted[0].TrimEnd().EndsWith('.'), rig.Paster.Pasted[0]);
    }

    [Fact]
    public void MidSentenceTakeContinuesLowercaseFromTheLastPaste()
    {
        // Context unknown both times: the second take joins the first through the paste memory,
        // no space doubled, no capital forced in the middle of the sentence.
        using var rig = new FlowRig();
        rig.Dictate("so what I wanted to say is that");
        rig.Dictate("The weather is lovely today in town");
        Assert.Equal("So what I wanted to say is that ", rig.Paster.Pasted[0]);
        Assert.Equal("the weather is lovely today in town. ", rig.Paster.Pasted[1]);
    }

    [Fact]
    public void ClickBetweenTakesDropsTheLastPasteFallback()
    {
        using var rig = new FlowRig();
        rig.Dictate("so what I wanted to say is that");
        rig.Memory.NoteClick();
        rig.Dictate("The weather is lovely today in town");
        Assert.StartsWith("The weather", rig.Paster.Pasted[1], StringComparison.Ordinal);
    }

    [Fact]
    public void LastPasteFromAnotherAppIsNotUsed()
    {
        using var rig = new FlowRig();
        rig.Dictate("so what I wanted to say is that");
        rig.Probe.Next = ContextRead.Unknown("chrome");
        rig.Dictate("The weather is lovely today in town");
        Assert.StartsWith("The weather", rig.Paster.Pasted[1], StringComparison.Ordinal);
    }

    [Fact]
    public void SecureFieldBlockedPasteIsNeverKept()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("notepad") with { IsSecureField = true };
        rig.Paster.Blocker = PasteBlocker.ElevatedTarget;
        rig.Dictate(Sentence);
        Assert.Empty(rig.History.Items);
        Assert.Null(rig.Controller.LastDictation);
    }

    [Fact]
    public void FillerOnlyTakePastesNothing()
    {
        using var rig = new FlowRig();
        rig.Dictate("Um uh");
        Assert.Empty(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void WhitespaceOnlyTranscriptPastesNothing()
    {
        using var rig = new FlowRig();
        rig.Dictate("   \t ");
        Assert.Empty(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
    }

    // Model and settings

    [Fact]
    public void ModelMessagesRoundDownAndNeverPassOneHundred()
    {
        Assert.Equal("The speech model is downloading (99%).",
                     DictationController.ModelNotReadyMessage(new ModelPhase.Downloading(new DownloadProgress(999, 1000, 0))));
        Assert.Equal("The speech model is downloading (100%).",
                     DictationController.ModelNotReadyMessage(new ModelPhase.Downloading(new DownloadProgress(2000, 1000, 0))));
        Assert.Equal("The speech model is still loading.", DictationController.ModelNotReadyMessage(new ModelPhase.Idle()));
    }

    [Fact]
    public void HotkeyChangeReachesTheSourceAndRightCtrlSeenOnlyForRightCtrl()
    {
        using var rig = new FlowRig();
        rig.Controller.SetHotkey(new Shortcut(Vk.F1 + 7));
        Assert.Equal(new Shortcut(Vk.F1 + 7), rig.Hotkeys.Shortcut);
        rig.Down();
        Assert.False(rig.Settings.RightCtrlSeen);
    }
}

/// <summary>A recorder whose stop fails on demand; everything else is the rig's fake.</summary>
internal sealed class StopFailingRecorder(FakeRecorder inner) : IRecorder
{
    public bool FailStop { get; set; }
    public int LastSession => inner.LastSession;
    public event Action<int>? Flowing;
    public event Action<AudioDevice?, IReadOnlyList<AudioDevice>>? DevicesChanged { add => inner.DevicesChanged += value; remove => inner.DevicesChanged -= value; }
    public event Action<int>? Blocked { add => inner.Blocked += value; remove => inner.Blocked -= value; }
    public bool IsBlockedBySettings => inner.IsBlockedBySettings;
    public void OpenPrivacySettings() => inner.OpenPrivacySettings();
    public void Select(string? preferredId) => inner.Select(preferredId);
    public Task StartAsync(int session) => inner.StartAsync(session);
    public void RaiseFlowing(int session) => Flowing?.Invoke(session);

    public Task<(Recording Recording, RecorderTiming Timing)> StopAsync() =>
        FailStop ? Task.FromException<(Recording, RecorderTiming)>(new InvalidOperationException("device invalidated")) : inner.StopAsync();

    public Task<RecorderTiming> CancelAsync() => inner.CancelAsync();
    public (float[] Samples, double SampleRate)? TakeNewAudio() => null;
}

/// <summary>A paster whose first paste throws.</summary>
internal sealed class ThrowOncePaster : IPaster
{
    private bool _thrown;
    public List<string> Pasted { get; } = [];
    public bool HasPendingRestore => false;
    public Task FinishRestoreAsync() => Task.CompletedTask;

    public Task<PasteOutcome> PasteAsync(string text, string? clipboardText = null)
    {
        if (!_thrown)
        {
            _thrown = true;
            return Task.FromException<PasteOutcome>(new System.ComponentModel.Win32Exception(5, "Access is denied"));
        }
        Pasted.Add(text);
        return Task.FromResult(PasteOutcome.Pasted);
    }
}
