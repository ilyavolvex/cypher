using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Tests.Input;

namespace Cypher.Logic.Tests.Flow;

// Test list, written before the code (1.1.0, hands-free lock by double-tap):
// - a clean tap then a quick second press locks: audio from the second key down, click and pill
//   150 ms after the second down, the pill and the hook told about the lock; a clean tap stops,
//   transcribes and pastes like a key up
// - boundaries: first tap 249 ms locks, 251 does not; gap 399 ms locks, 401 does not; second
//   press 299 ms locks, 301 ms is an ordinary hold take that is transcribed at its release
// - another key during the first tap, or during the second press, means no lock (the second
//   press then cancels as a chord, as today)
// - chord during the lock (shortcut down, another key, shortcut up): the take goes on, nothing
//   pasted, the hook keeps its hold (no EndHold), and a later clean tap still stops it
// - Escape during the lock cancels (toast after 5 s), the lock is cleared everywhere
// - the 10 minute cap during the lock ends it, pastes and says so
// - quitting during the lock finishes and pastes
// - a lock while the previous take is still transcribing: both paste, in order
// - the stop tap does not start another double-tap: a quick press after it is a plain tap
// - microphone blocked: a double-tap locks nothing
// - through the real matcher: Escape reaches the flow while locked with no key held, and is
//   swallowed; key repeats of the stop press do not stop twice or restart; while the hotkey is
//   paused nothing reaches the flow and the lock holds; AltGr typing while locked on Right Ctrl
//   does not stop; Right Alt as the shortcut on an AltGr layout locks and a chord with it does
//   not stop; a normal-key shortcut (F5) locks with every down and up swallowed
// 1.2 (Mac parity):
// - a key between the taps (inside the 400 ms gap) means no lock, through the flow and through
//   the real matcher (modifier-only and normal-key shortcuts); the letter reaches the app
// - pausing the hotkey (the shortcut recorder) during a lock finishes, transcribes and pastes
//   the take first, then nothing reaches the flow
public class HandsFreeLockTests
{
    private const string Sentence = "This is a test of dictation";

    /// <summary>Press for <paramref name="holdMs"/> with audio flowing at once, then release.</summary>
    private static void Press(FlowRig rig, double holdMs)
    {
        rig.Down();
        rig.Flow();
        rig.Ms(holdMs);
        rig.Up();
    }

    /// <summary>The usual double-tap: 100 ms tap, 200 ms gap, 100 ms second press.</summary>
    private static void DoubleTap(FlowRig rig, double tapMs = 100, double gapMs = 200, double secondMs = 100)
    {
        Press(rig, tapMs);
        rig.Ms(gapMs);
        Press(rig, secondMs);
    }

    [Fact]
    public void DoubleTapLocksAndCleanTapStopsAndPastes()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig);
        Assert.True(rig.Controller.IsLocked);
        rig.Ms(3050);
        Press(rig, 80);
        rig.Ms(100);
        Assert.Equal(
        [
            "0 recorder start 1",
            "100 recorder cancel",
            "300 recorder start 2",
            "400 hotkeys locked true",
            "450 sound start",
            "450 pill show",
            "450 pill locked true",
            "3530 hotkeys locked false",
            "3530 pill locked false",
            "3530 pill processing 2",
            "3530 sound stop",
            "3530 probe read",
            "3530 recorder stop",
            "3530 transcribe",
            "3530 pill end 2",
            $"3530 paste [{Sentence}. ] clipboard [{Sentence}.]",
            "3530 pill end 2",
        ], rig.Script);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Hotkeys.IsLocked);
    }

    [Fact]
    public void PillLockedComesAtOnceWhenTheSecondPressOutlastsTheAnnounce()
    {
        using var rig = new FlowRig();
        DoubleTap(rig, secondMs: 200);
        Assert.Equal(["0 recorder start 1", "100 recorder cancel", "300 recorder start 2", "450 sound start", "450 pill show",
                      "500 hotkeys locked true", "500 pill locked true"], rig.Script);
    }

    [Theory]
    [InlineData(249, true)]
    [InlineData(251, false)]
    public void FirstTapBoundary(double tapMs, bool locks)
    {
        using var rig = new FlowRig();
        DoubleTap(rig, tapMs: tapMs);
        Assert.Equal(locks, rig.Controller.IsLocked);
        Assert.Equal(locks, rig.Controller.IsRecording);
    }

    [Theory]
    [InlineData(399, true)]
    [InlineData(401, false)]
    public void GapBoundary(double gapMs, bool locks)
    {
        using var rig = new FlowRig();
        DoubleTap(rig, gapMs: gapMs);
        Assert.Equal(locks, rig.Controller.IsLocked);
        Assert.Equal(locks, rig.Controller.IsRecording);
    }

    [Fact]
    public void SecondPress299Locks()
    {
        using var rig = new FlowRig();
        DoubleTap(rig, secondMs: 299);
        Assert.True(rig.Controller.IsLocked);
        Assert.True(rig.Controller.IsRecording);
        Assert.Empty(rig.Paster.Pasted);
    }

    [Fact]
    public void SecondPress301IsAnOrdinaryHoldTake()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig, secondMs: 301);
        rig.Ms(100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.Equal([$"{Sentence}. "], rig.Paster.Pasted);
        Assert.DoesNotContain(rig.Script, l => l.Contains("locked"));
    }

    [Fact]
    public void OtherKeyDuringTheFirstTapMeansNoLock()
    {
        using var rig = new FlowRig();
        rig.Down();
        rig.Flow();
        rig.Ms(50);
        rig.OtherKey();
        rig.Ms(50);
        rig.Up();
        rig.Ms(200);
        Press(rig, 100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void OtherKeyDuringTheSecondPressCancelsAsAChord()
    {
        using var rig = new FlowRig();
        Press(rig, 100);
        rig.Ms(200);
        rig.Down();
        rig.Flow();
        rig.Ms(50);
        rig.OtherKey();
        rig.Ms(50);
        rig.Up();
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.Contains("350 hotkeys end hold", rig.Script);
    }

    [Fact]
    public void ChordDuringTheLockDoesNotStopTheTake()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig);
        rig.Ms(2000);
        rig.Script.Clear();
        // Ctrl+C with Right Ctrl as the shortcut: the shortcut goes down, then C, then both up.
        rig.Down();
        rig.Ms(40);
        rig.OtherKey();
        rig.Ms(60);
        rig.Up();
        rig.Ms(1000);
        Assert.True(rig.Controller.IsLocked);
        Assert.True(rig.Controller.IsRecording);
        Assert.Empty(rig.Script);
        Assert.Empty(rig.Paster.Pasted);
        // A clean tap after the chord still stops.
        Press(rig, 60);
        rig.Ms(100);
        Assert.Equal([$"{Sentence}. "], rig.Paster.Pasted);
    }

    [Fact]
    public void EscapeDuringTheLockCancels()
    {
        using var rig = new FlowRig();
        DoubleTap(rig);
        rig.Ms(6000);
        rig.Script.Clear();
        rig.Escape();
        rig.Ms(100);
        Assert.Equal(["6400 hotkeys locked false", "6400 pill locked false", "6400 pill hide", "6400 toast Dictation cancelled.", "6400 recorder cancel"],
                     rig.Script);
        Assert.False(rig.Controller.IsRecording);
        Assert.False(rig.Controller.IsLocked);
        Assert.Empty(rig.Paster.Pasted);
    }

    [Fact]
    public void ShortEscapeDuringTheLockCancelsQuietly()
    {
        using var rig = new FlowRig();
        DoubleTap(rig);
        rig.Ms(1000);
        rig.Escape();
        Assert.DoesNotContain(rig.Script, l => l.Contains("toast"));
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void CapDuringTheLockPastesAndSaysSo()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig);
        rig.Clock.Advance(DictationController.MaxRecording);
        rig.Ms(100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.Equal([$"{Sentence}. "], rig.Paster.Pasted);
        Assert.Contains(rig.Script, l => l.EndsWith("toast Stopped at 10 minutes."));
        // The cap counts from the second key down (300 ms), where the locked take's audio starts.
        Assert.Contains("600300 hotkeys end hold", rig.Script);
    }

    [Fact]
    public async Task QuitDuringTheLockFinishesAndPastes()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig);
        rig.Ms(2000);
        var quit = rig.Controller.FinishBeforeQuit();
        rig.Ms(100);
        await quit;
        Assert.Equal([$"{Sentence}. "], rig.Paster.Pasted);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Hotkeys.IsLocked);
    }

    [Fact]
    public void LockWhileThePreviousTakeIsStillTranscribing()
    {
        using var rig = new FlowRig();
        var first = new TaskCompletionSource<Transcription>();
        rig.Transcriber.Hold = first;
        Press(rig, 1000);
        rig.Ms(500);
        rig.Transcriber.NextText = "Second";
        DoubleTap(rig);
        Assert.True(rig.Controller.IsLocked);
        rig.Ms(2000);
        Press(rig, 60);
        rig.Ms(100);
        // The second is transcribed but waits for the first before pasting.
        Assert.Empty(rig.Paster.Pasted);
        first.SetResult(new Transcription("First", null, 1, 0));
        rig.Ms(100);
        Assert.Equal(2, rig.Paster.Pasted.Count);
        Assert.StartsWith("First", rig.Paster.Pasted[0]);
        Assert.Contains("Second", rig.Paster.Pasted[1]);
    }

    [Fact]
    public void StopTapDoesNotStartAnotherDoubleTap()
    {
        using var rig = new FlowRig();
        DoubleTap(rig);
        rig.Ms(2000);
        Press(rig, 60);
        rig.Ms(150);
        Press(rig, 100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
    }

    [Fact]
    public void KeyBetweenTheTapsMeansNoLock()
    {
        using var rig = new FlowRig();
        Press(rig, 100);
        rig.Ms(100);
        rig.KeyBetween();
        rig.Ms(100);
        Press(rig, 100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.False(rig.Hotkeys.IsLocked);
    }

    [Fact]
    public void KeyBetweenWithNoTapPendingChangesNothing()
    {
        using var rig = new FlowRig();
        rig.KeyBetween();
        DoubleTap(rig);
        Assert.True(rig.Controller.IsLocked);
        // During the lock it is ignored too: the take goes on.
        rig.KeyBetween();
        Assert.True(rig.Controller.IsRecording);
    }

    [Fact]
    public void PauseHotkeyDuringTheLockFinishesAndPastes()
    {
        using var rig = new FlowRig();
        rig.Transcriber.NextText = Sentence;
        DoubleTap(rig);
        rig.Ms(2000);
        rig.Controller.PauseHotkey(true);
        rig.Ms(100);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.False(rig.Hotkeys.IsLocked);
        Assert.True(rig.Hotkeys.IsPaused);
        Assert.Equal([$"{Sentence}. "], rig.Paster.Pasted);
        Assert.Contains("2400 transcribe", rig.Script);
    }

    [Fact]
    public void PauseHotkeyWithNoLockOnlyPauses()
    {
        using var rig = new FlowRig();
        rig.Controller.PauseHotkey(true);
        Assert.True(rig.Hotkeys.IsPaused);
        Assert.Empty(rig.Script);
        rig.Controller.PauseHotkey(false);
        Assert.False(rig.Hotkeys.IsPaused);
    }

    [Fact]
    public void MicrophoneBlockedLocksNothing()
    {
        using var rig = new FlowRig();
        rig.Recorder.IsBlockedBySettings = true;
        DoubleTap(rig);
        rig.Ms(1000);
        Assert.False(rig.Controller.IsLocked);
        Assert.False(rig.Controller.IsRecording);
        Assert.False(rig.Hotkeys.IsLocked);
    }
}

/// <summary>The same flow, driven by raw hook events through the real <see cref="HotkeyMatcher"/>.</summary>
public class HandsFreeLockMatcherTests
{
    private static KeyInput RCtrl(bool up = false) => HotkeyMatcherTests.RCtrl(up);
    private static KeyInput RAlt(bool up = false) => HotkeyMatcherTests.RAlt(up);
    private static KeyInput AltGrCtrl(bool up = false) => HotkeyMatcherTests.AltGrCtrl(up);
    private static KeyInput Esc(bool up = false) => HotkeyMatcherTests.Esc(up);
    private static KeyInput Letter(char c, bool up = false) => HotkeyMatcherTests.Letter(c, up);
    private static KeyInput F5(bool up = false) => HotkeyMatcherTests.Key(0x74, 0x3F, up);

    /// <summary>One press of <paramref name="down"/> held for <paramref name="ms"/>, audio flowing.</summary>
    private static void Press(MatcherRig r, KeyInput down, KeyInput up, double ms)
    {
        r.Key(down);
        r.Rig.Flow();
        r.Rig.Ms(ms);
        r.Key(up);
    }

    private static void DoubleTap(MatcherRig r, Func<bool, KeyInput> key)
    {
        Press(r, key(false), key(true), 100);
        r.Rig.Ms(200);
        Press(r, key(false), key(true), 100);
    }

    [Fact]
    public void EscapeWhileLockedReachesTheFlowAndIsSwallowed()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        DoubleTap(r, RCtrl);
        Assert.True(r.Rig.Controller.IsLocked);
        var match = r.Key(Esc());
        Assert.True(match.Swallow);
        Assert.False(r.Rig.Controller.IsRecording);
        Assert.False(r.Matcher.Locked);
        // With no take running Escape is the app's again.
        r.Key(Esc(up: true));
        Assert.False(r.Key(Esc()).Swallow);
    }

    [Fact]
    public void KeyRepeatOfTheStopPressStopsOnce()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        r.Rig.Transcriber.NextText = "Hello there";
        DoubleTap(r, RCtrl);
        r.Rig.Ms(2000);
        r.Key(RCtrl());
        for (var i = 0; i < 5; i++) { r.Rig.Ms(30); r.Key(RCtrl()); }
        r.Rig.Ms(30);
        r.Key(RCtrl(up: true));
        r.Rig.Ms(100);
        Assert.Single(r.Rig.Paster.Pasted);
        Assert.False(r.Rig.Controller.IsRecording);
    }

    [Fact]
    public void KeyRepeatDuringTheSecondPressStillLocks()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        Press(r, RCtrl(), RCtrl(up: true), 100);
        r.Rig.Ms(200);
        r.Key(RCtrl());
        r.Rig.Flow();
        r.Rig.Ms(50);
        r.Key(RCtrl());
        r.Rig.Ms(50);
        r.Key(RCtrl(up: true));
        Assert.True(r.Rig.Controller.IsLocked);
    }

    [Fact]
    public void PausedHotkeyFinishesTheLockThenLetsNothingThrough()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        r.Rig.Transcriber.NextText = "Hello there";
        DoubleTap(r, RCtrl);
        r.Rig.Ms(1000);
        r.Rig.Controller.PauseHotkey(true);
        r.Rig.Ms(100);
        Assert.Single(r.Rig.Paster.Pasted);
        Assert.False(r.Rig.Controller.IsLocked);
        Assert.False(r.Matcher.Locked);
        // The recorder listens: the shortcut starts nothing and Escape belongs to Settings.
        Press(r, RCtrl(), RCtrl(up: true), 60);
        Assert.False(r.Key(Esc()).Swallow);
        r.Key(Esc(up: true));
        Assert.False(r.Rig.Controller.IsRecording);
        r.Rig.Controller.PauseHotkey(false);
        Assert.False(r.Matcher.IsPaused);
    }

    [Fact]
    public void LetterBetweenTheTapsMeansNoLock()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        Press(r, RCtrl(), RCtrl(up: true), 100);
        r.Rig.Ms(100);
        var between = r.Key(Letter('A'));
        Assert.Equal(HotkeyEvent.KeyBetween, between.Event);
        Assert.False(between.Swallow);
        r.Key(Letter('A', up: true));
        r.Rig.Ms(100);
        Press(r, RCtrl(), RCtrl(up: true), 100);
        Assert.False(r.Rig.Controller.IsLocked);
        Assert.False(r.Rig.Controller.IsRecording);
        // A clean double-tap right after still locks.
        r.Rig.Ms(500);
        DoubleTap(r, RCtrl);
        Assert.True(r.Rig.Controller.IsLocked);
    }

    [Fact]
    public void LetterBetweenTheTapsOfANormalKeyShortcutMeansNoLock()
    {
        var r = new MatcherRig(new Shortcut(0x74));
        using var _ = r.Rig;
        Press(r, F5(), F5(up: true), 100);
        r.Rig.Ms(100);
        Assert.Equal(HotkeyEvent.KeyBetween, r.Key(Letter('A')).Event);
        r.Key(Letter('A', up: true));
        r.Rig.Ms(100);
        Press(r, F5(), F5(up: true), 100);
        Assert.False(r.Rig.Controller.IsLocked);
    }

    [Fact]
    public void AltGrTypingWhileLockedOnRightCtrlDoesNotStop()
    {
        var r = new MatcherRig(Shortcut.RightCtrl);
        using var _ = r.Rig;
        DoubleTap(r, RCtrl);
        r.Rig.Ms(1000);
        // AltGr+Q (@ on a German layout): the fake Left Ctrl, Right Alt, Q, then the releases.
        foreach (var key in new[] { AltGrCtrl(), RAlt(), Letter('Q'), Letter('Q', up: true), RAlt(up: true), AltGrCtrl(up: true) })
            Assert.False(r.Key(key).Swallow);
        Assert.True(r.Rig.Controller.IsLocked);
        Assert.True(r.Rig.Controller.IsRecording);
    }

    [Fact]
    public void RightAltOnAnAltGrLayoutLocksAndItsChordDoesNotStop()
    {
        var r = new MatcherRig(new Shortcut(Vk.RMenu));
        using var _ = r.Rig;
        // Each AltGr press brings the fake Left Ctrl with it.
        void AltGrPress(double ms)
        {
            r.Key(AltGrCtrl());
            r.Key(RAlt());
            r.Rig.Flow();
            r.Rig.Ms(ms);
            r.Key(RAlt(up: true));
            r.Key(AltGrCtrl(up: true));
        }
        AltGrPress(100);
        r.Rig.Ms(200);
        AltGrPress(100);
        Assert.True(r.Rig.Controller.IsLocked);
        r.Rig.Ms(1000);
        // AltGr+Q while locked: a chord, the take goes on.
        r.Key(AltGrCtrl());
        r.Key(RAlt());
        r.Key(Letter('Q'));
        r.Key(Letter('Q', up: true));
        r.Key(RAlt(up: true));
        r.Key(AltGrCtrl(up: true));
        Assert.True(r.Rig.Controller.IsLocked);
        AltGrPress(60);
        Assert.False(r.Rig.Controller.IsRecording);
    }

    [Fact]
    public void NormalKeyShortcutLocksWithEveryKeySwallowed()
    {
        var r = new MatcherRig(new Shortcut(0x74));
        using var _ = r.Rig;
        var swallowed = new List<bool>();
        void P(double ms)
        {
            swallowed.Add(r.Key(F5()).Swallow);
            r.Rig.Flow();
            r.Rig.Ms(ms);
            swallowed.Add(r.Key(F5(up: true)).Swallow);
        }
        P(100);
        r.Rig.Ms(200);
        P(100);
        Assert.True(r.Rig.Controller.IsLocked);
        // Ctrl+C while locked on F5 belongs to the app.
        Assert.False(r.Key(HotkeyMatcherTests.LCtrl()).Swallow);
        Assert.False(r.Key(Letter('C')).Swallow);
        r.Key(Letter('C', up: true));
        r.Key(HotkeyMatcherTests.LCtrl(up: true));
        Assert.True(r.Rig.Controller.IsRecording);
        r.Rig.Ms(1000);
        P(60);
        Assert.False(r.Rig.Controller.IsRecording);
        Assert.All(swallowed, Assert.True);
    }
}

/// <summary>A <see cref="FlowRig"/> whose hotkeys are the real matcher fed with raw events.</summary>
internal sealed class MatcherRig
{
    public readonly HotkeyMatcher Matcher;
    public readonly FlowRig Rig;

    public MatcherRig(Shortcut shortcut)
    {
        Matcher = new HotkeyMatcher(shortcut);
        var source = new MatcherSource(Matcher);
        Rig = new FlowRig(hotkeys: source);
        // The controller takes the saved shortcut at construction; this one is the test's.
        Rig.Controller.SetHotkey(shortcut);
        Source = source;
    }

    private MatcherSource Source { get; }

    public HotkeyMatch Key(KeyInput input)
    {
        var match = Matcher.Handle(input);
        if (match.Event is { } e) Source.Raise(e);
        return match;
    }

    private sealed class MatcherSource(HotkeyMatcher matcher) : IHotkeySource
    {
        public Shortcut Shortcut { get => matcher.Shortcut; set => matcher.Shortcut = value; }
        public event Action<HotkeyEvent>? Event;
        public bool Start() { IsRunning = true; return true; }
        public void Stop() => IsRunning = false;
        public bool IsRunning { get; private set; }
        public bool IsHolding => matcher.IsHolding;
        public bool IsPaused { get => matcher.IsPaused; set => matcher.IsPaused = value; }
        public bool Locked { set => matcher.Locked = value; }
        public void EndHold() => matcher.EndHold();
        public void Raise(HotkeyEvent e) => Event?.Invoke(e);
    }
}
