using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Model;
using Cypher.Logic.Tests.Paste;
using Status = Cypher.Logic.Flow.SetupCheck.ModelStatus;

namespace Cypher.Logic.Tests.Flow;

// Test list (Mac: SetupCheckTests.swift minus Accessibility and the Globe key, SetupView, AppDelegate):
// - everything in place: complete, no window, no attention
// - a blocked microphone opens the window and asks for attention
// - loading is quiet but not complete; downloading opens the window without attention; a failure asks
// - progress line: steps left, nothing left while downloading, offline wording
// - rows: download percent and size, offline pause, failure words per kind with Try Again
// - status line for the tray
// - try stage: success only when the pasted words are in the field; a paste elsewhere becomes
//   "click the field" after a second; the Right Ctrl hint after 20 s when the key was never seen
// - window policy: quiet start; a new problem shows it without focus unless dismissed; completion
//   brings an open window forward; a request clears the dismissal
public class SetupTests
{
    private static SetupCheck Check(bool mic = true, Status? model = null) => new(mic, model ?? new Status.Ready());

    [Fact]
    public void AllInPlace()
    {
        var c = Check();
        Assert.True(c.IsComplete);
        Assert.False(c.NeedsWindow);
        Assert.False(c.NeedsAttention);
        Assert.Equal(0, c.Remaining);
    }

    [Fact]
    public void BlockedMicrophone()
    {
        var c = Check(mic: false);
        Assert.True(c.NeedsWindow);
        Assert.True(c.NeedsAttention);
        Assert.Equal(0, c.ProminentStep);
        Assert.Equal("One step left.", c.ProgressLine);
    }

    [Fact]
    public void ModelStates()
    {
        var loading = Check(model: new Status.Loading());
        Assert.False(loading.NeedsWindow);
        Assert.False(loading.NeedsAttention);
        Assert.False(loading.IsComplete);
        var downloading = Check(model: new Status.Downloading(0.4, 650_000_000));
        Assert.True(downloading.NeedsWindow);
        Assert.False(downloading.NeedsAttention);
        Assert.Equal("Nothing left for you to do. The speech model is on its way.", downloading.ProgressLine);
        foreach (var offline in new[] { true, false })
        {
            var failed = Check(model: new Status.Failed(offline, DownloadFailure.NoInternet, 0));
            Assert.True(failed.NeedsWindow);
            Assert.True(failed.NeedsAttention);
        }
        Assert.Equal("Waiting for a connection to get the speech model.", Check(model: new Status.Failed(true, null, 0)).ProgressLine);
        Assert.Equal("Two steps left.", Check(false, new Status.Failed(false, null, 0)).ProgressLine);
    }

    [Fact]
    public void Rows()
    {
        var row = SetupCheck.RowFor(new SetupCheck.Step.SpeechModel(new Status.Downloading(0.426, 650_000_000)));
        Assert.Equal("Downloading, 42% of 650 MB. One time only.", row.Detail);
        Assert.Equal("Download paused. Waiting for a connection.",
                     SetupCheck.RowFor(new SetupCheck.Step.SpeechModel(new Status.Failed(true, DownloadFailure.NoInternet, 0))).Detail);
        var full = SetupCheck.RowFor(new SetupCheck.Step.SpeechModel(new Status.Failed(false, DownloadFailure.DiskFull, 650_000_000)));
        Assert.Equal("Not enough free disk space. The speech model needs 650 MB.", full.Detail);
        Assert.Equal(SetupCheck.RowAction.TryAgain, full.Action);
        Assert.Equal("Download failed. Check your connection.",
                     SetupCheck.RowFor(new SetupCheck.Step.SpeechModel(new Status.Failed(false, null, 0))).Detail);
        Assert.Equal(SetupCheck.RowAction.OpenPrivacySettings, SetupCheck.RowFor(new SetupCheck.Step.Microphone(false)).Action);
    }

    [Fact]
    public void StatusLine()
    {
        var progress = new DownloadProgress(30, 100, 0);
        Assert.Equal("Microphone access needed", SetupCheck.StatusLine(true, new ModelPhase.Ready(), false, Shortcut.RightCtrl));
        Assert.Equal("Downloading speech model 30%", SetupCheck.StatusLine(false, new ModelPhase.Downloading(progress), false, Shortcut.RightCtrl));
        Assert.Equal("Waiting for a connection", SetupCheck.StatusLine(false, new ModelPhase.Failed(null, ""), true, Shortcut.RightCtrl));
        Assert.Equal("Speech model download failed", SetupCheck.StatusLine(false, new ModelPhase.Failed(null, ""), false, Shortcut.RightCtrl));
        Assert.Equal("Hold Right Ctrl and speak", SetupCheck.StatusLine(false, new ModelPhase.Ready(), false, Shortcut.RightCtrl));
    }

    [Fact]
    public void TryStageCountsOnlyWordsInTheField()
    {
        var clock = new ManualClock();
        var stage = new TryStage(clock, () => Shortcut.RightCtrl, () => true);
        stage.Appeared(3);
        stage.Pasted(4, "Hello there.");
        Assert.False(stage.Dictated);
        stage.FieldChanged("Hello there. ");
        Assert.True(stage.Dictated);
        Assert.Equal("That is all there is to it. Cypher lives in the tray.", stage.Footer);
    }

    [Fact]
    public void TryStagePasteElsewhereAsksToClickTheField()
    {
        var clock = new ManualClock();
        var stage = new TryStage(clock, () => Shortcut.RightCtrl, () => true);
        stage.Appeared(0);
        stage.Pasted(1, "Somewhere else.");
        clock.AdvanceMs(999);
        Assert.False(stage.MissedField);
        clock.AdvanceMs(1);
        Assert.Equal("Click the field, then hold Right Ctrl again.", stage.Footer);
    }

    [Fact]
    public void TryStageHintsWhenRightCtrlNeverArrives()
    {
        var clock = new ManualClock();
        var seen = false;
        var stage = new TryStage(clock, () => Shortcut.RightCtrl, () => seen);
        stage.Appeared(0);
        clock.Advance(TryStage.HintAfter);
        Assert.Equal("No Right Ctrl? Click the shortcut and press another key.", stage.Footer);

        seen = true;
        var other = new TryStage(clock, () => Shortcut.RightCtrl, () => seen);
        other.Appeared(0);
        clock.Advance(TryStage.HintAfter);
        Assert.Equal("", other.Footer);
    }

    [Fact]
    public void WindowPolicy()
    {
        // 1.1.1: the policy takes a clock and the launch says whether setup was finished before;
        // Closed says whether a step is still missing (the shell used to decide that). The
        // decisions checked here are unchanged.
        var policy = new SetupWindowPolicy(new ManualClock());
        Assert.False(policy.Launch(Check(model: new Status.Loading()), finishedBefore: false));
        Assert.Equal(SetupWindowPolicy.Show.WithoutFocus, policy.StatusChanged(Check(model: new Status.Failed(false, null, 0))));
        policy.Closed(stillNeeded: true);
        Assert.Equal(SetupWindowPolicy.Show.No, policy.StatusChanged(Check(false, new Status.Failed(false, null, 0))));
        Assert.Equal(SetupWindowPolicy.Show.FrontIfOpen, policy.StatusChanged(Check()));
        Assert.Equal(SetupWindowPolicy.Show.No, policy.StatusChanged(Check()));
        policy.Requested();
        Assert.Equal(SetupWindowPolicy.Show.WithoutFocus, policy.StatusChanged(Check(mic: false)));
    }
}
