using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Tests.Flow;

// Test list, written before the code (Mac: AppModel.swift, dictation part):
// - a whole dictation: recorder from key down; click and pill at 150 ms; at key up processing,
//   stop click, context read, recorder stop, transcription, pill gone, paste with one trailing
//   space, history without it
// - audio slower than the hold: dimmed pill at 150 ms, click and bars when audio flows
// - a second key within 500 ms cancels silently: before 150 ms nothing shown; after it the pill
//   goes at once; no stop click, nothing pasted; the hook forgets the hold
// - a key brushed after the chord window is ignored
// - a tap (released before 150 ms) does nothing at all
// - Escape cancels; after 5 s it says so
// - released before any audio: pill goes, the "not ready yet" toast names the click or the bars
// - no audio within 3 s: given up with its toast
// - the 10 minute cap ends the take as a release and says so after the paste
// - the context is read at key up; a known context joins (space, lower first word)
// - without context the last paste in the same app is the fallback
// - terminals get no final period
// - fillers removed when on, kept when off; dictionary replacements applied
// - languages and the previous language reach the transcriber
// - copied only (elevated window, failed injection) and clipboard busy: their toasts, history kept
// - empty result and a too short take paste nothing
// - microphone blocked: toast only once the hold is real; a refused open and pure zeros abandon
// - model not ready: toast once the hold is real
// - a new dictation while the last is transcribing: pastes keep their order, the second one's
//   context read is not used
// - transcription failure, password field, no text field, pause, quitting mid take
public class DictationControllerTests
{
    private const string Sentence = "This is a test of dictation";

    [Fact]
    public void WholeDictationRunsInTheMacOrder()
    {
        using var rig = new FlowRig();
        rig.Dictate(Sentence);
        Assert.Equal(
        [
            "0 recorder start 1",
            "150 sound start",
            "150 pill show",
            "1000 pill processing 1",
            "1000 sound stop",
            "1000 probe read",
            "1000 recorder stop",
            "1000 transcribe",
            "1000 pill end 1",
            $"1000 paste [{Sentence}. ] clipboard [{Sentence}.]",
            "1000 pill end 1",
        ], rig.Script);
        Assert.Equal($"{Sentence}.", rig.History.Items[0].Text);
        Assert.Equal(1, rig.Controller.CompletedDictations);
        Assert.Equal($"{Sentence}.", rig.Controller.LastPastedText);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void SlowMicrophoneShowsDimmedPillThenClicksWhenAudioFlows()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Ms(400);
        rig.Flow();
        Assert.Equal(["0 recorder start 1", "150 pill starting", "400 sound start", "400 pill show"], rig.Script);
    }

    [Fact]
    public void ChordBeforeTheClickCancelsSilently()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(100);
        rig.OtherKey();
        rig.Ms(1000);
        Assert.Equal(["0 recorder start 1", "100 hotkeys end hold", "100 pill hide at once", "100 recorder cancel"], rig.Script);
    }

    [Fact]
    public void ChordAfterTheClickRemovesPillAtOnceWithoutStopClick()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(300);
        rig.OtherKey();
        rig.Up();
        rig.Ms(1000);
        Assert.Equal(["0 recorder start 1", "150 sound start", "150 pill show", "300 hotkeys end hold", "300 pill hide at once", "300 recorder cancel"], rig.Script);
        Assert.Empty(rig.Paster.Pasted);
    }

    [Fact]
    public void KeyBrushedAfterTheChordWindowIsIgnored()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Flow();
        rig.Ms(600);
        rig.OtherKey();
        rig.Ms(400);
        rig.Up();
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void TapDoesNothing()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(100);
        rig.Up();
        rig.Ms(2000);
        Assert.Equal(["0 recorder start 1", "100 recorder cancel"], rig.Script);
    }

    [Fact]
    public void EscapeCancelsQuietlyWhenShort()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(2000);
        rig.Escape();
        Assert.Equal(["0 recorder start 1", "150 sound start", "150 pill show", "2000 pill hide", "2000 recorder cancel"], rig.Script);
    }

    [Fact]
    public void EscapeAfterFiveSecondsSaysSo()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(5000);
        rig.Escape();
        Assert.Contains("5000 toast Dictation cancelled.", rig.Script);
        Assert.Empty(rig.Paster.Pasted);
    }

    [Theory]
    [InlineData(true, "The microphone was not ready yet. Wait for the click.")]
    [InlineData(false, "The microphone was not ready yet. Wait for the bars to light up.")]
    public void ReleaseBeforeAnyAudioExplains(bool sounds, string message)
    {
        using var rig = new FlowRig();
        rig.Settings.PlaySounds = sounds;
        rig.Down();
        rig.Ms(500);
        rig.Up();
        Assert.Equal(["0 recorder start 1", "150 pill starting", "500 pill hide", $"500 toast {message}", "500 recorder cancel"], rig.Script);
    }

    [Fact]
    public void MicrophoneThatNeverStartsIsGivenUpAfterThreeSeconds()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Ms(3000);
        Assert.Equal(
        [
            "0 recorder start 1", "150 pill starting", "3000 hotkeys end hold", "3000 pill hide",
            "3000 toast The microphone did not start. Try again, or pick another one in Settings.", "3000 recorder cancel",
        ], rig.Script);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void TenMinuteCapEndsTheTakeAndSaysSo()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Flow();
        rig.Clock.Advance(DictationController.MaxRecording);
        Assert.Contains("600000 hotkeys end hold", rig.Script);
        Assert.Single(rig.Paster.Pasted);
        Assert.Equal("600000 toast Stopped at 10 minutes.", rig.Script[^2]);
        // The real release later does nothing.
        rig.Up();
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void ContextIsReadAtKeyUpAndJoins()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("notepad") with { Context = new Joiner.Context.Known("We said that") };
        rig.Dictate(Sentence);
        Assert.Contains("1000 probe read", rig.Script);
        Assert.Equal(" this is a test of dictation. ", rig.Paster.Pasted[0]);
        Assert.Equal("this is a test of dictation.", rig.History.Items[0].Text);
    }

    [Fact]
    public void UnknownContextFallsBackToTheLastPaste()
    {
        using var rig = new FlowRig();
        rig.Dictate(Sentence);
        rig.Dictate("And one more sentence here");
        // The first paste ended with its trailing space: no second one, capital kept after the period.
        Assert.Equal("And one more sentence here. ", rig.Paster.Pasted[1]);
        Assert.Equal(rig.Paster.Pasted[1], rig.Memory.Last!.Text);
    }

    [Fact]
    public void TerminalGetsNoFinalPeriod()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("WindowsTerminal");
        rig.Dictate("git status for this repo please");
        // TextTidy capitalizes the first word; only the period is left out.
        Assert.Equal("Git status for this repo please ", rig.Paster.Pasted[0]);
    }

    [Theory]
    [InlineData(true, "This is a test of dictation. ")]
    [InlineData(false, "Um this is a test of dictation. ")]
    public void FillersFollowTheSetting(bool remove, string expected)
    {
        using var rig = new FlowRig();
        rig.Settings.RemoveFillers = remove;
        rig.Dictate("Um this is a test of dictation");
        Assert.Equal(expected, rig.Paster.Pasted[0]);
    }

    [Theory]
    [InlineData(true, "So I think this works. ")]
    [InlineData(false, "So, you know, I think this works. ")]
    public void VerbalFillersFollowTheSettingAndRepeatsGo(bool verbal, string expected)
    {
        using var rig = new FlowRig();
        rig.Settings.RemoveVerbalFillers = verbal;
        rig.Dictate("so, you know, I I think this works");
        Assert.Equal(expected, rig.Paster.Pasted[0]);
    }

    [Fact]
    public void SpokenLineBreakAndTheFullStopJudgeTheLastLine()
    {
        using var rig = new FlowRig();
        rig.Dictate("Hi John, new line, thanks for the quick update");
        Assert.Equal("Hi John,\nThanks for the quick update. ", rig.Paster.Pasted[0]);
    }

    [Fact]
    public void DictionaryAliasesAllApply()
    {
        using var rig = new FlowRig();
        rig.Dictionary.Add(new DictionaryEntry("Claude Code", "cloud code, clot quote, clot cot"));
        rig.Dictate("clot quote, clot cot is open on my laptop");
        Assert.Equal("Claude Code is open on my laptop. ", rig.Paster.Pasted[0]);
    }

    [Fact]
    public void DictionaryReplacementsApply()
    {
        using var rig = new FlowRig();
        rig.Dictionary.Add(new DictionaryEntry("Cypher", "cipher"));
        rig.Dictate("I wrote cipher on my laptop");
        Assert.Equal("I wrote Cypher on my laptop. ", rig.Paster.Pasted[0]);
    }

    [Fact]
    public void LanguagesAndThePreviousLanguageReachTheTranscriber()
    {
        using var rig = new FlowRig();
        rig.Settings.Languages = [DictationLanguage.English, DictationLanguage.Russian];
        rig.Transcriber.NextDecision = new LanguageChoice.Decision(DictationLanguage.Russian, LanguageChoice.Reason.Score, []);
        rig.Dictate("Привет как у тебя дела");
        rig.Dictate("И ещё одно предложение тут");
        Assert.Equal([DictationLanguage.English, DictationLanguage.Russian], rig.Transcriber.Calls[0].Languages);
        Assert.Null(rig.Transcriber.Calls[0].Previous);
        Assert.Equal(DictationLanguage.Russian, rig.Transcriber.Calls[1].Previous!.Value.Item1);
    }

    [Theory]
    [InlineData(PasteBlocker.ElevatedTarget, "The window in front runs as administrator, so Cypher cannot paste. The text is on the clipboard.")]
    [InlineData(PasteBlocker.InjectionFailed, "Windows blocked the paste. The text is on the clipboard.")]
    [InlineData(PasteBlocker.ClipboardUnavailable, "Another app is holding the clipboard, so Cypher cannot paste. Your words are in the menu: Copy Last Dictation.")]
    public void BlockedPasteSaysWhyAndKeepsHistory(PasteBlocker blocker, string message)
    {
        using var rig = new FlowRig();
        rig.Paster.Blocker = blocker;
        rig.Dictate(Sentence);
        Assert.Equal($"1000 toast {message}", rig.Script[^2]);
        Assert.Equal($"{Sentence}.", rig.History.Items[0].Text);
        Assert.Equal(0, rig.Controller.CompletedDictations);
        Assert.Null(rig.Memory.Last);
    }

    [Fact]
    public void EmptyResultPastesNothing()
    {
        using var rig = new FlowRig();
        rig.Dictate("");
        Assert.Empty(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
        Assert.Equal("1000 pill end 1", rig.Script[^1]);
    }

    [Fact]
    public void TooShortTakeIsNotTranscribed()
    {
        using var rig = new FlowRig();
        rig.Recorder.Voiced = 0.05;
        rig.Dictate(Sentence);
        Assert.DoesNotContain("1000 transcribe", rig.Script);
        Assert.Empty(rig.Paster.Pasted);
    }

    [Fact]
    public void BlockedMicrophoneSaysSoOnlyOnARealHold()
    {
        using var rig = new FlowRig();
        rig.Recorder.IsBlockedBySettings = true;
        rig.Down();
        rig.Ms(100);
        rig.Up();
        rig.Ms(1000);
        Assert.Empty(rig.Script);
        rig.Down();
        rig.Ms(600);
        Assert.Equal(["1600 toast Microphone access is off. Turn it on in Settings. (clickable)"], rig.Script);
        Assert.True(rig.Controller.MicrophoneBlocked);
    }

    [Fact]
    public void RefusedOpenAbandonsWithItsMessage()
    {
        using var rig = new FlowRig();
        rig.Recorder.StartError = new MicrophoneBlockedException("Windows privacy settings block the microphone.");
        rig.Down();
        Assert.Equal(["0 recorder start 1", "0 hotkeys end hold", "0 pill hide", "0 toast Windows privacy settings block the microphone.", "0 recorder cancel"], rig.Script);
    }

    [Fact]
    public void PureZerosAbandonNamingBothCauses()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Ms(1000);
        rig.Recorder.RaiseBlocked(1);
        Assert.Contains($"1000 toast {DictationController.MicrophoneSilentMessage}", rig.Script);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void ModelNotLoadedYetSaysSoOnARealHold()
    {
        using var rig = new FlowRig(modelReady: false);
        rig.Down();
        rig.Ms(600);
        Assert.Equal(["500 toast The speech model is still loading. (clickable)"], rig.Script);
    }

    [Fact]
    public void NewDictationWhileTheLastTranscribesPastesInOrder()
    {
        using var rig = new FlowRig();
        var first = new TaskCompletionSource<Transcription>();
        rig.Transcriber.Hold = first;
        rig.Dictate("First sentence is right here");
        // Second take: its context read says "field start", but an earlier one is still on its way.
        rig.Probe.Next = ContextRead.Unknown("notepad") with { Context = new Joiner.Context.Known("") };
        rig.Dictate("Second sentence comes after it");
        Assert.Empty(rig.Paster.Pasted);
        Assert.Equal(2, rig.Controller.PendingDictations);
        first.SetResult(new Transcription("First sentence is right here", null, 1, 0));
        Assert.Equal(["First sentence is right here. ", "Second sentence comes after it. "], rig.Paster.Pasted);
        Assert.Equal(0, rig.Controller.PendingDictations);
    }

    [Fact]
    public void TranscriptionFailureSaysTryAgain()
    {
        using var rig = new FlowRig();
        rig.Transcriber.Fail = true;
        rig.Dictate(Sentence);
        Assert.Contains("1000 toast Could not transcribe that. Try again.", rig.Script);
        Assert.Equal("1000 pill end 1", rig.Script[^1]);
    }

    [Fact]
    public void PasswordFieldIsNotKeptInHistory()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("notepad") with { IsSecureField = true };
        rig.Dictate(Sentence);
        Assert.Single(rig.Paster.Pasted);
        Assert.Empty(rig.History.Items);
    }

    [Fact]
    public void NoTextFieldPointsToTheMenu()
    {
        using var rig = new FlowRig();
        rig.Probe.Next = ContextRead.Unknown("explorer") with { HasNoTextField = true };
        rig.Dictate(Sentence);
        Assert.Equal("1000 toast No text field in front? Your words are in the menu: Copy Last Dictation.", rig.Script[^2]);
    }

    [Fact]
    public void PauseReachesTheHook()
    {
        using var rig = new FlowRig();
        rig.Controller.PauseHotkey(true);
        Assert.True(rig.Hotkeys.IsPaused);
        rig.Controller.PauseHotkey(false);
        Assert.False(rig.Hotkeys.IsPaused);
    }

    [Fact]
    public async Task QuittingMidTakeFinishesAndPastesFirst()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        rig.Down();
        rig.Flow();
        rig.Ms(1000);
        Assert.True(rig.Controller.HasWorkBeforeQuit);
        await rig.Controller.FinishBeforeQuit();
        Assert.Single(rig.Paster.Pasted);
        Assert.Equal("1000 paster finish restore", rig.Script[^1]);
    }

    [Fact]
    public void RightCtrlPressIsRemembered()
    {
        using var rig = new FlowRig();
        Assert.False(rig.Settings.RightCtrlSeen);
        rig.Down();
        Assert.True(rig.Settings.RightCtrlSeen);
    }
}
