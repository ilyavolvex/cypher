using Cypher.Logic.Flow;
using Cypher.Logic.Model;

namespace Cypher.App.Tests;

// The 1.1.1 launch path through the whole graph (AppGraph.Build, AppShell.Start, the real
// settings file, the real model check), driven by the fake clock:
// - returning user after a reboot, the microphone switch reads off for the first 5 s: no window,
//   no tray attention, "Starting…" in the tray, then the normal line; nothing later either
// - the same switch still off at 20 s: the window opens without the keyboard, the tray shows the
//   real state; switched on again: the window closes by itself
// - the same, but the user clicked in the window: it stays and comes forward for the try stage
// - a returning user asks from the tray during the settle time: shown with focus, never closed by itself
// - upgrade from 1.1.0 (settings file without the flag, model on disk): returning, and the flag
//   is written true once everything is ready
// - fresh install: first run at once with focus; the flag is false until setup is complete,
//   then true; the next launch is a quiet one
// - an unfinished first setup (flag false) is a first run again even with the model on disk
// - reinstall (flag true, model removed by the uninstaller): first run at once
public sealed class QuietStartGraphTests : IDisposable
{
    private readonly TestDispatcher _dispatcher = new();
    private readonly ManualClock _clock = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-quiet-" + Guid.NewGuid().ToString("N"));
    private static readonly double Settle = SetupWindowPolicy.SettleTime.TotalSeconds;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private FakePlatform Platform(bool modelOnDisk, string? settingsJson = null)
    {
        var platform = new FakePlatform(_clock, _folder);
        if (modelOnDisk) platform.PlaceModel();
        if (settingsJson is not null)
        {
            Directory.CreateDirectory(platform.Data.RoamingFolder);
            File.WriteAllText(platform.Data.Settings, settingsJson);
        }
        return platform;
    }

    private (AppGraph Graph, FakeUi Ui, FakeSystem System, AppShell Shell) Launch(FakePlatform platform)
    {
        var graph = AppGraph.Build(platform);
        var ui = new FakeUi(graph, _clock);
        var system = new FakeSystem();
        var shell = new AppShell(graph, ui, system);
        ui.Shell = shell;
        shell.Start();
        return (graph, ui, system, shell);
    }

    private static List<string> SetupLines(FakeUi ui) => ui.Log.Where(l => l.StartsWith("setup", StringComparison.Ordinal)).ToList();

    [Fact]
    public void RebootWithAMicrophoneSwitchLateToReadShowsNothing()
    {
        var platform = Platform(modelOnDisk: true, """{ "setupFinished": true }""");
        platform.Recorder.BlockedBySettings = true;
        var (graph, ui, _, _) = Launch(platform);
        Assert.Empty(SetupLines(ui));
        Assert.False(graph.TrayState.NeedsAttention);
        Assert.Equal("Starting…", graph.TrayState.StatusLine);

        _clock.Advance(5, _dispatcher);
        platform.Recorder.BlockedBySettings = false;
        _clock.Advance(1, _dispatcher);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.Equal("Hold Right Ctrl and speak", graph.TrayState.StatusLine);

        _clock.Advance(Settle + 60, _dispatcher);
        Assert.Empty(SetupLines(ui));
        Assert.False(graph.TrayState.NeedsAttention);
        Assert.True(graph.Settings.SetupFinished);
    }

    [Fact]
    public void StillMissingAfterTheSettleTimeOpensWithoutFocusAndClosesWhenFixed()
    {
        var platform = Platform(modelOnDisk: true, """{ "setupFinished": true }""");
        platform.Recorder.BlockedBySettings = true;
        var (graph, ui, _, shell) = Launch(platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        _clock.Advance(Settle - 0.05, _dispatcher);
        Assert.Empty(SetupLines(ui));
        Assert.False(graph.TrayState.NeedsAttention);

        _clock.Advance(0.1, _dispatcher);
        Assert.Equal(["setup without focus"], SetupLines(ui));
        Assert.True(graph.TrayState.NeedsAttention);
        Assert.Equal("Microphone access needed", graph.TrayState.StatusLine);

        platform.Recorder.BlockedBySettings = false;
        _clock.Advance(1, _dispatcher);
        Assert.Equal(["setup without focus", "setup closed"], SetupLines(ui));
        Assert.False(shell.SetupVisible);

        // Closed by itself is not dismissed: the switch going off again shows it again.
        platform.Recorder.BlockedBySettings = true;
        _clock.Advance(1, _dispatcher);
        Assert.Equal("setup without focus", SetupLines(ui)[^1]);
    }

    [Fact]
    public void TouchedWindowStaysForTheTryStage()
    {
        var platform = Platform(modelOnDisk: true, """{ "setupFinished": true }""");
        platform.Recorder.BlockedBySettings = true;
        var (graph, ui, _, shell) = Launch(platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        _clock.Advance(Settle + 0.1, _dispatcher);
        Assert.True(shell.SetupVisible);
        ui.TouchSetup();

        platform.Recorder.BlockedBySettings = false;
        _clock.Advance(1, _dispatcher);
        Assert.DoesNotContain("setup closed", ui.Log);
        Assert.Contains("setup to the front", ui.Log);
        Assert.True(shell.SetupVisible);
        Assert.True(ui.SetupModel!.IsComplete);
    }

    [Fact]
    public void AskedForDuringTheSettleTimeShowsWithFocusAndStays()
    {
        var platform = Platform(modelOnDisk: true, """{ "setupFinished": true }""");
        platform.Recorder.BlockedBySettings = true;
        var (graph, ui, _, shell) = Launch(platform);
        _clock.Advance(2, _dispatcher);
        ui.ChooseTray(Cypher.Logic.Shell.TrayCommand.FinishSetup);
        Assert.Equal(["setup with focus"], SetupLines(ui));
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        _clock.Advance(Settle, _dispatcher);
        platform.Recorder.BlockedBySettings = false;
        _clock.Advance(1, _dispatcher);
        Assert.Equal(["setup with focus", "setup to the front"], SetupLines(ui));
        Assert.True(shell.SetupVisible);
    }

    [Fact]
    public void UpgradeFromAnOlderSettingsFileIsAReturningLaunch()
    {
        var platform = Platform(modelOnDisk: true, """{ "playSounds": true, "languages": [ "en" ] }""");
        var (graph, ui, _, _) = Launch(platform);
        Assert.Empty(SetupLines(ui));
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        _clock.Advance(Settle + 1, _dispatcher);
        Assert.Empty(SetupLines(ui));
        Assert.True(graph.Settings.SetupFinished);
        Assert.Contains("\"setupFinished\": true", File.ReadAllText(graph.Data.Settings), StringComparison.Ordinal);
        // The rest of the old file is kept.
        Assert.Contains("\"playSounds\": true", File.ReadAllText(graph.Data.Settings), StringComparison.Ordinal);
    }

    [Fact]
    public void UpgradeWithoutAModelIsAFirstRun()
    {
        var platform = Platform(modelOnDisk: false, """{ "languages": [ "en" ] }""");
        var (graph, ui, _, _) = Launch(platform);
        Assert.Equal(["setup with focus"], SetupLines(ui));
        Assert.False(graph.Settings.SetupFinished);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    [Fact]
    public void FreshInstallIsAFirstRunAndTheNextLaunchIsQuiet()
    {
        var platform = Platform(modelOnDisk: false);
        var (graph, ui, _, shell) = Launch(platform);
        Assert.Equal(["tray refresh", "setup with focus"], ui.Log);
        Assert.False(graph.Settings.SetupFinished);
        Assert.Equal(Cypher.Logic.Shell.TrayCommand.FinishSetup, TrayCommandOf(graph));

        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.Contains("setup to the front", ui.Log);
        Assert.True(graph.Settings.SetupFinished);
        // Nothing closes a first-time window but the user.
        _clock.Advance(Settle + 5, _dispatcher);
        Assert.True(shell.SetupVisible);
        Assert.DoesNotContain("setup closed", ui.Log);
        ui.CloseSetup();
        _ = shell.QuitAsync();
        _dispatcher.RunUntil(() => ui.Exited);

        // The next launch (a reboot): same folders, model and flag on disk.
        var (graph2, ui2, _, _) = Launch(new FakePlatform(_clock, _folder));
        Assert.Empty(SetupLines(ui2));
        _dispatcher.RunUntil(() => graph2.Model.Phase is ModelPhase.Ready);
        _clock.Advance(Settle + 1, _dispatcher);
        Assert.Empty(SetupLines(ui2));
    }

    [Fact]
    public void UnfinishedFirstSetupIsAFirstRunAgainWithTheModelOnDisk()
    {
        var platform = Platform(modelOnDisk: true, """{ "setupFinished": false }""");
        platform.Recorder.BlockedBySettings = true;
        var (graph, ui, _, _) = Launch(platform);
        Assert.Equal(["setup with focus"], SetupLines(ui));
        Assert.True(graph.TrayState.NeedsAttention);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    [Fact]
    public void ReinstallWithoutTheModelIsAFirstRun()
    {
        var platform = Platform(modelOnDisk: false, """{ "setupFinished": true }""");
        var (graph, ui, _, _) = Launch(platform);
        Assert.Equal(["setup with focus"], SetupLines(ui));
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    private static Cypher.Logic.Shell.TrayCommand TrayCommandOf(AppGraph graph) => Cypher.Logic.Shell.TrayMenu.OnSecondLaunch(graph.TrayState);
}
