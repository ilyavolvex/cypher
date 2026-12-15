using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;
using Cypher.Logic.Tests.Paste;
using Show = Cypher.Logic.Flow.SetupWindowPolicy.Show;
using Status = Cypher.Logic.Flow.SetupCheck.ModelStatus;

namespace Cypher.Logic.Tests.Flow;

// Test list (1.1.1, the reboot report: the setup window opened by itself after every sign-in):
// - returning launch, every step ready: nothing opens, the settle time ends with nothing to do
// - a step not ready at 0 s and ready at 5 s: nothing ever opens, not even when the model then completes
// - still missing at 20 s: opens without focus, once
// - the boundary: ready at 19.999 s opens nothing; missing at exactly 20 s opens
// - opened by itself, then everything ready: closes by itself
// - the same, touched first: stays and comes forward for the try stage
// - asked for by the user (during or after the settle time): stays; a request also wins over "opened by itself"
// - first-time setup unchanged: window at once, never a settle time, never closed by the policy
// - a window dismissed stays dismissed: closed while missing, nothing reopens it until a request
// - a step that goes missing after the settle time opens the window without focus, as before
// - quitting during the settle time ends it without a decision
// - the tray during the settle time: no attention, no missing step named; ready states unchanged
public class QuietStartTests
{
    private readonly ManualClock _clock = new();
    private readonly List<Show> _settled = [];

    private static SetupCheck Check(bool mic = true, Status? model = null) => new(mic, model ?? new Status.Ready());
    private static SetupCheck Loading(bool mic = true) => Check(mic, new Status.Loading());

    private SetupWindowPolicy Policy()
    {
        var policy = new SetupWindowPolicy(_clock);
        policy.Settled += _settled.Add;
        return policy;
    }

    private void Advance(double seconds) => _clock.Advance(TimeSpan.FromSeconds(seconds));

    [Fact]
    public void ReturningLaunchWithEveryStepReadyIsQuiet()
    {
        var policy = Policy();
        Assert.False(policy.Launch(Loading(), finishedBefore: true));
        Assert.True(policy.Settling);
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));
        Advance(20);
        Assert.False(policy.Settling);
        Assert.Equal([Show.No], _settled);
        Advance(60);
        Assert.Single(_settled);
    }

    [Fact]
    public void StepNotReadyAtLaunchAndReadyAtFiveSecondsOpensNothing()
    {
        var policy = Policy();
        Assert.False(policy.Launch(Loading(mic: false), finishedBefore: true));
        Advance(0.5);
        Assert.Equal(Show.No, policy.StatusChanged(Loading(mic: false)));
        Advance(4.5);
        Assert.Equal(Show.No, policy.StatusChanged(Loading()));
        Advance(1);
        // The model completes: nothing is open, so nothing to bring forward or close.
        Assert.NotEqual(Show.WithoutFocus, policy.StatusChanged(Check()));
        Assert.NotEqual(Show.Close, policy.StatusChanged(Check()));
        Advance(20);
        Assert.Equal([Show.No], _settled);
    }

    [Fact]
    public void StepFlickersDuringTheSettleTimeOpensNothing()
    {
        var policy = Policy();
        policy.Launch(Check(), finishedBefore: true);
        Advance(2);
        // A new problem inside the settle time: the old rule would show the window here.
        Assert.Equal(Show.No, policy.StatusChanged(Check(mic: false)));
        Advance(3);
        Assert.NotEqual(Show.WithoutFocus, policy.StatusChanged(Check()));
        Advance(20);
        Assert.Equal([Show.No], _settled);
    }

    [Fact]
    public void StillMissingAtTwentySecondsOpensWithoutFocus()
    {
        var policy = Policy();
        policy.Launch(Loading(mic: false), finishedBefore: true);
        policy.StatusChanged(Check(mic: false));
        Advance(19.999);
        Assert.Empty(_settled);
        Assert.True(policy.Settling);
        Advance(0.001);
        Assert.Equal([Show.WithoutFocus], _settled);
        Assert.False(policy.Settling);
        // Open now: the same problem reported again does not show it twice.
        Assert.Equal(Show.No, policy.StatusChanged(Check(mic: false)));
    }

    [Fact]
    public void ReadyJustBeforeTheSettleTimeEndsOpensNothing()
    {
        var policy = Policy();
        policy.Launch(Loading(mic: false), finishedBefore: true);
        Advance(19.999);
        policy.StatusChanged(Loading());
        Advance(0.001);
        Assert.Equal([Show.No], _settled);
    }

    [Fact]
    public void OpenedByItselfClosesByItselfWhenEverythingIsReady()
    {
        var policy = Policy();
        policy.Launch(Loading(mic: false), finishedBefore: true);
        Advance(20);
        Assert.Equal([Show.WithoutFocus], _settled);
        // The microphone comes on, the model is still loading: not everything yet.
        Assert.Equal(Show.No, policy.StatusChanged(Loading()));
        Assert.Equal(Show.Close, policy.StatusChanged(Check()));
        policy.Closed(stillNeeded: false);
        // Closed by itself is not dismissed: a later problem shows it again.
        Assert.Equal(Show.WithoutFocus, policy.StatusChanged(Check(mic: false)));
    }

    [Fact]
    public void TouchedWindowStaysForTheTryStage()
    {
        var policy = Policy();
        policy.Launch(Check(mic: false), finishedBefore: true);
        Advance(20);
        policy.Touched();
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));
    }

    [Fact]
    public void TouchBeforeTheWindowIsOpenDoesNotCount()
    {
        var policy = Policy();
        policy.Launch(Check(mic: false), finishedBefore: true);
        policy.Touched();
        Advance(20);
        Assert.Equal(Show.Close, policy.StatusChanged(Check()));
    }

    [Fact]
    public void WindowTheUserAskedForStays()
    {
        // Asked for during the settle time: the settle end leaves it alone, completion only brings it forward.
        var policy = Policy();
        policy.Launch(Check(mic: false), finishedBefore: true);
        Advance(3);
        policy.Requested();
        Advance(17);
        Assert.Equal([Show.No], _settled);
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));

        // Opened by itself, then asked for from the menu: now it is the user's.
        var other = new SetupWindowPolicy(_clock);
        other.Launch(Check(mic: false), finishedBefore: true);
        Advance(20);
        other.Requested();
        Assert.Equal(Show.FrontIfOpen, other.StatusChanged(Check()));
    }

    [Fact]
    public void FirstTimeSetupIsUnchanged()
    {
        var policy = Policy();
        Assert.True(policy.Launch(Check(model: new Status.Downloading(0, 650_000_000)), finishedBefore: false));
        Assert.False(policy.Settling);
        Assert.Equal(Show.No, policy.StatusChanged(Check(model: new Status.Downloading(0.5, 650_000_000))));
        Assert.Equal(Show.No, policy.StatusChanged(Loading()));
        // Complete: the try stage comes forward and the user closes the window, never the policy.
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));
        Advance(60);
        Assert.Empty(_settled);
    }

    [Fact]
    public void FirstTimeSetupWithAWindowThatReopenedItselfNeverClosesItself()
    {
        // First run, closed while the download was quiet (nothing for the user to do), then the
        // download fails: the window comes back by itself, and it is still a first-time setup.
        var policy = Policy();
        policy.Launch(Check(model: new Status.Downloading(0, 1)), finishedBefore: false);
        policy.StatusChanged(Loading());
        policy.Closed(stillNeeded: false);
        Assert.Equal(Show.WithoutFocus, policy.StatusChanged(Check(model: new Status.Failed(false, null, 1))));
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));
    }

    [Fact]
    public void DismissedWindowStaysDismissed()
    {
        var policy = Policy();
        policy.Launch(Check(mic: false), finishedBefore: true);
        Advance(20);
        Assert.Equal([Show.WithoutFocus], _settled);
        policy.Closed(stillNeeded: true);
        Assert.Equal(Show.No, policy.StatusChanged(Check(model: new Status.Failed(false, null, 0), mic: false)));
        // Complete while closed: FrontIfOpen finds no window.
        Assert.Equal(Show.FrontIfOpen, policy.StatusChanged(Check()));
        Assert.Equal(Show.No, policy.StatusChanged(Check(mic: false)));

        // Dismissed during the settle time (the user opened it, then closed it with the step
        // still missing): the settle end does not push it back.
        _settled.Clear();
        var early = Policy();
        early.Launch(Check(mic: false), finishedBefore: true);
        Advance(2);
        early.Requested();
        early.Closed(stillNeeded: true);
        Advance(18);
        Assert.Equal([Show.No], _settled);
    }

    [Fact]
    public void StepMissingAfterTheSettleTimeOpensWithoutFocusAsBefore()
    {
        var policy = Policy();
        policy.Launch(Loading(), finishedBefore: true);
        policy.StatusChanged(Check());
        Advance(20);
        Advance(600);
        Assert.Equal(Show.WithoutFocus, policy.StatusChanged(Check(mic: false)));
        Assert.Equal(Show.No, policy.StatusChanged(Check(mic: false)));
    }

    [Fact]
    public void QuitDuringTheSettleTimeEndsItWithoutADecision()
    {
        var policy = Policy();
        policy.Launch(Check(mic: false), finishedBefore: true);
        Advance(5);
        policy.Stop();
        Assert.False(policy.Settling);
        Advance(30);
        Assert.Empty(_settled);
    }

    [Fact]
    public void TrayHoldsBackSetupSignalsWhileSettling()
    {
        var blocked = TrayState.From(true, new ModelPhase.Ready(), false, 1, Shortcut.RightCtrl, null);
        Assert.True(blocked.NeedsAttention);
        var calm = blocked.Settling();
        Assert.False(calm.NeedsAttention);
        Assert.Equal("Starting…", calm.StatusLine);
        // Finish Setup stays for a user who opens the menu on purpose.
        Assert.True(calm.SetupNeedsWindow);

        var failed = TrayState.From(false, new ModelPhase.Failed(null, "x"), false, 1, Shortcut.RightCtrl, null).Settling();
        Assert.False(failed.NeedsAttention);
        Assert.Equal("Starting…", failed.StatusLine);

        // What is already calm stays as it is.
        var loading = TrayState.From(false, new ModelPhase.Loading(), false, 1, Shortcut.RightCtrl, null);
        Assert.Equal(loading, loading.Settling());
        var ready = TrayState.From(false, new ModelPhase.Ready(), false, 1, Shortcut.RightCtrl, "x");
        Assert.Equal(ready, ready.Settling());
        Assert.DoesNotContain(TrayState.StartingLine, c => c is '–' or '—');
    }
}
