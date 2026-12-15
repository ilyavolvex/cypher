using Cypher.Core;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Tests.Flow;

// Test list (fix round 2026-12-04):
// - context read at the point of use (Mac: ContextProbe.finished()): a read back within 50 ms of
//   key up is used; one later than that is not, when transcription is quick; one that finished
//   during a long transcription is used even though more than 50 ms have passed
// - History and password fields: a read that finishes late but says password keeps the words
//   out of History and out of Copy Last Dictation; a read that never finishes (1 s) or failed
//   keeps them out; "nothing focused" and a late plain field keep them in; the 1 s wait never
//   holds up the next dictation's paste
// - a previous clipboard too large to keep: one toast after the paste
// - nothing thrown strands the flow: a probe that throws at key up, a recorder cancel that
//   throws (abandon and Escape), a recorder stop that throws shows the failure toast
public class DeliverySafetyTests
{
    private const string Sentence = "This is a test of dictation";

    /// <summary>Press at 0, audio at 30 ms, release at 1000 ms; the caller runs the rest of the timeline.</summary>
    private static void PressAndRelease(FlowRig rig, string text)
    {
        rig.Transcriber.NextText = text;
        rig.Down();
        rig.Ms(30);
        rig.Flow();
        rig.Ms(970);
        rig.Up();
    }

    [Fact]
    public void ReadBackWithinTheLimitIsUsed()
    {
        using var rig = new FlowRig();
        var read = new TaskCompletionSource<ContextRead>();
        rig.Probe.Hold = read;
        PressAndRelease(rig, Sentence);
        rig.Ms(30);
        Assert.Empty(rig.Paster.Pasted);
        read.SetResult(ContextRead.Unknown("notepad") with { Context = new Joiner.Context.Known("We said that") });
        rig.Ms(100);
        Assert.Equal(" this is a test of dictation. ", Assert.Single(rig.Paster.Pasted));
    }

    [Fact]
    public void ReadLaterThanTheLimitIsNotUsedButStillCountsForHistory()
    {
        using var rig = new FlowRig();
        var read = new TaskCompletionSource<ContextRead>();
        rig.Probe.Hold = read;
        PressAndRelease(rig, Sentence);
        rig.Ms(50);
        // The paste went at 50 ms with the fallback, not waiting any longer.
        Assert.Equal("This is a test of dictation. ", Assert.Single(rig.Paster.Pasted));
        Assert.Empty(rig.History.Items);
        rig.Ms(10);
        read.SetResult(ContextRead.Unknown("notepad") with { Context = new Joiner.Context.Known("We said that") });
        Assert.Equal("This is a test of dictation.", Assert.Single(rig.History.Items).Text);
    }

    [Fact]
    public void ReadFinishedDuringALongTranscriptionIsUsed()
    {
        using var rig = new FlowRig();
        var read = new TaskCompletionSource<ContextRead>();
        var transcription = new TaskCompletionSource<Transcription>();
        rig.Probe.Hold = read;
        rig.Transcriber.Hold = transcription;
        PressAndRelease(rig, Sentence);
        rig.Ms(200);
        read.SetResult(ContextRead.Unknown("notepad") with { Context = new Joiner.Context.Known("We said that") });
        rig.Ms(300);
        transcription.SetResult(new Transcription(Sentence, null, 1, 0));
        Assert.Equal(" this is a test of dictation. ", Assert.Single(rig.Paster.Pasted));
    }

    [Fact]
    public void LatePasswordReadKeepsTheWordsOutOfHistoryAndCopyLast()
    {
        using var rig = new FlowRig();
        rig.Dictate("Earlier words for the menu");
        var read = new TaskCompletionSource<ContextRead>();
        rig.Probe.Hold = read;
        PressAndRelease(rig, "my secret passphrase goes here");
        rig.Ms(300);
        Assert.Equal(2, rig.Paster.Pasted.Count);
        read.SetResult(ContextRead.Unknown("notepad") with { IsSecureField = true });
        rig.Ms(100);
        Assert.Equal("Earlier words for the menu.", Assert.Single(rig.History.Items).Text);
        Assert.Equal("Earlier words for the menu.", rig.Controller.LastDictation);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void ReadThatNeverFinishesKeepsTheWordsOutAfterOneSecond()
    {
        using var rig = new FlowRig();
        rig.Probe.Hold = new TaskCompletionSource<ContextRead>();
        PressAndRelease(rig, Sentence);
        rig.Ms(50);
        Assert.Single(rig.Paster.Pasted);
        Assert.Equal(1, rig.Controller.PendingDictations);
        rig.Ms(1000);
        Assert.Empty(rig.History.Items);
        Assert.Null(rig.Controller.LastDictation);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void FailedReadKeepsTheWordsOut()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Failed("notepad");
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
    }

    [Fact]
    public void NothingFocusedIsKept()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("game") with { Status = ContextReadStatus.NothingFocused };
        rig.Dictate(Sentence);
        Assert.Equal("This is a test of dictation.", Assert.Single(rig.History.Items).Text);
    }

    [Fact]
    public void TheHistoryWaitNeverHoldsUpTheNextPaste()
    {
        using var rig = new FlowRig();
        rig.Probe.Hold = new TaskCompletionSource<ContextRead>();
        PressAndRelease(rig, Sentence);
        rig.Ms(60);
        // The first is pasted and now waits on its read for History; the second goes regardless.
        rig.Transcriber.NextText = "Second sentence right after it";
        rig.Down();
        rig.Ms(30);
        rig.Flow();
        rig.Ms(270);
        rig.Up();
        Assert.Equal(2, rig.Paster.Pasted.Count);
        Assert.StartsWith("Second", rig.Paster.Pasted[1].TrimStart(), StringComparison.Ordinal);
    }

    [Fact]
    public void PreviousClipboardTooLargeIsSaidOnce()
    {
        using var rig = new FlowRig();
        rig.Paster.LoseClipboard = true;
        rig.Dictate(Sentence);
        Assert.Single(rig.Script, $"1000 toast {DictationController.ClipboardLostMessage}");
        rig.Dictate(Sentence);
        Assert.Single(rig.Script, line => line.EndsWith(DictationController.ClipboardLostMessage, StringComparison.Ordinal));
        Assert.Equal("Your previous clipboard was too large to keep.", DictationController.ClipboardLostMessage);
    }

    [Fact]
    public void ProbeThatThrowsAtKeyUpStillPastesButKeepsNothing()
    {
        using var rig = new FlowRig();
        rig.Probe.StartError = new InvalidOperationException("UIA");
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void RecorderCancelThatThrowsNeverEscapes()
    {
        using var rig = new FlowRig();
        rig.Recorder.CancelError = new InvalidOperationException("device gone");
        rig.Down();
        rig.Ms(30);
        rig.Recorder.RaiseBlocked(rig.Recorder.LastSession);
        Assert.False(rig.Controller.IsRecording);
        Assert.Contains($"30 toast {DictationController.MicrophoneSilentMessage}", rig.Script);

        rig.Down();
        rig.Ms(30);
        rig.Flow();
        rig.Ms(6000);
        rig.Escape();
        Assert.False(rig.Controller.IsRecording);
        // The flow still works afterwards.
        rig.Recorder.CancelError = null;
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void RecorderStopFailureSaysSo()
    {
        using var rig = new FlowRig();
        var recorder = new StopFailingRecorder(rig.Recorder) { FailStop = true };
        var hotkeys = new FakeHotkeys(rig);
        var controller = new DictationController(rig.Settings, rig.History, rig.Dictionary, hotkeys, recorder, new FakePaster(rig), new PasteMemory(),
                                                 rig.Probe, new FakePill(rig), new FakeSounds(rig), new FakeToast(rig), rig.Clock,
                                                 rig.Transcriber, rig.Model, new TimingLog(Path.Combine(rig.Folder, "fix.log"), enabled: false, rig.Clock));
        controller.Start();
        try
        {
            hotkeys.IsHolding = true;
            hotkeys.Raise(HotkeyEvent.Down);
            rig.Ms(30);
            recorder.RaiseFlowing(recorder.LastSession);
            rig.Ms(970);
            hotkeys.IsHolding = false;
            hotkeys.Raise(HotkeyEvent.Up);
            rig.Ms(100);
            Assert.Contains($"1000 toast {DictationController.FailedMessage}", rig.Script);
            Assert.Contains("1000 pill end 1", rig.Script);
            Assert.Equal(0, controller.PendingDictations);
        }
        finally
        {
            controller.Stop();
        }
    }
}
