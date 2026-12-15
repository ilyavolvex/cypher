using Cypher.Logic.Input;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;

namespace Cypher.Logic.Tests.Shell;

// Test list (Mac: StatusMenu.swift, AppModel.statusLine, AppDelegate.applicationShouldHandleReopen):
// - order and texts are the Mac's, word for word; separators after Copy and after About
// - the status line is a label, never enabled
// - ready: "Hold Right Ctrl and speak", Finish Setup hidden, Copy enabled only with a dictation
// - setting up (idle or loading): quiet, Finish Setup hidden, no attention
// - downloading with percent: Finish Setup shown, no attention
// - download failed, online and offline: Finish Setup shown, attention
// - microphone blocked: wins over every model state, Finish Setup shown, attention
// - a second launch opens setup while it is needed, Settings otherwise
// - tooltip: "Cypher" over the status line, cut at 127 characters
// - icon: black mark on a light taskbar, white on dark or unknown, attention forms, and every
//   name the tray can ask for exists as a built icon
public class TrayMenuTests
{
    private static TrayState State(bool mic = false, ModelPhase? phase = null, bool offline = false, string? last = null) =>
        TrayState.From(mic, phase ?? new ModelPhase.Ready(), offline, 600_000_000, Shortcut.RightCtrl, last);

    private static ModelPhase Downloading(double f) => new ModelPhase.Downloading(new DownloadProgress((long)(f * 1000), 1000, 0));

    [Fact]
    public void OrderAndTextsMatchTheMac()
    {
        var items = TrayMenu.Items(State(last: "hi "));
        Assert.Equal(
            ["Hold Right Ctrl and speak", "Finish Setup…", "Copy Last Dictation", "", "Settings…", "About Cypher", "", "Quit Cypher"],
            items.Select(i => i.Text));
        Assert.Equal(
            [TrayCommand.None, TrayCommand.FinishSetup, TrayCommand.CopyLastDictation, TrayCommand.None, TrayCommand.Settings, TrayCommand.About, TrayCommand.None, TrayCommand.Quit],
            items.Select(i => i.Command));
        Assert.True(items[3].IsSeparator);
        Assert.True(items[6].IsSeparator);
    }

    [Fact]
    public void NoDashesInAnyText()
    {
        foreach (var s in new[] { State(), State(mic: true), State(phase: Downloading(0.5)), State(phase: new ModelPhase.Failed(null, "x")) })
            foreach (var i in TrayMenu.Items(s))
                Assert.DoesNotContain(i.Text, c => c is '–' or '—');
    }

    [Fact]
    public void Ready()
    {
        var items = TrayMenu.Items(State());
        Assert.False(items[0].Enabled);
        Assert.False(items[1].Visible);
        Assert.False(items[2].Enabled);
        Assert.True(items[4].Enabled && items[5].Enabled && items[7].Enabled);
        Assert.False(State().NeedsAttention);

        Assert.True(TrayMenu.Items(State(last: "words "))[2].Enabled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SettingUpIsQuiet(bool idle)
    {
        var s = State(phase: idle ? new ModelPhase.Idle() : new ModelPhase.Loading());
        var items = TrayMenu.Items(s);
        Assert.Equal("Getting the speech model ready…", items[0].Text);
        Assert.False(items[1].Visible);
        Assert.False(s.NeedsAttention);
    }

    [Fact]
    public void DownloadingShowsPercentAndTheWayIntoSetup()
    {
        var s = State(phase: Downloading(0.427));
        var items = TrayMenu.Items(s);
        Assert.Equal("Downloading speech model 42%", items[0].Text);
        Assert.True(items[1].Visible);
        Assert.True(items[1].Enabled);
        Assert.False(s.NeedsAttention);
    }

    [Theory]
    [InlineData(false, "Speech model download failed")]
    [InlineData(true, "Waiting for a connection")]
    public void FailedDownloadAsksForAttention(bool offline, string line)
    {
        var s = State(phase: new ModelPhase.Failed(DownloadFailure.NoInternet, "x"), offline: offline);
        Assert.Equal(line, TrayMenu.Items(s)[0].Text);
        Assert.True(TrayMenu.Items(s)[1].Visible);
        Assert.True(s.NeedsAttention);
    }

    [Fact]
    public void BlockedMicrophoneWinsOverTheModel()
    {
        foreach (var phase in new ModelPhase[] { new ModelPhase.Ready(), Downloading(0.1), new ModelPhase.Loading() })
        {
            var s = State(mic: true, phase: phase, last: "x");
            var items = TrayMenu.Items(s);
            Assert.Equal("Microphone access needed", items[0].Text);
            Assert.True(items[1].Visible);
            Assert.True(items[2].Enabled);
            Assert.True(s.NeedsAttention);
        }
    }

    [Fact]
    public void SecondLaunchOpensWhereTheUserIsNeeded()
    {
        Assert.Equal(TrayCommand.Settings, TrayMenu.OnSecondLaunch(State()));
        Assert.Equal(TrayCommand.Settings, TrayMenu.OnSecondLaunch(State(phase: new ModelPhase.Loading())));
        Assert.Equal(TrayCommand.FinishSetup, TrayMenu.OnSecondLaunch(State(mic: true)));
        Assert.Equal(TrayCommand.FinishSetup, TrayMenu.OnSecondLaunch(State(phase: Downloading(0.3))));
    }

    [Fact]
    public void Tooltip()
    {
        Assert.Equal("Cypher\nHold Right Ctrl and speak", TrayMenu.Tooltip(State()));
        var longOne = new TrayState(new string('x', 300), false, false, false);
        Assert.Equal(TrayMenu.MaxTooltip, TrayMenu.Tooltip(longOne).Length);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(null, false)]
    [InlineData("1", false)]
    public void LightTaskbar(object? value, bool light) => Assert.Equal(light, TrayIconChoice.IsLightTaskbar(value));

    [Fact]
    public void IconNamesExistAsBuiltIcons()
    {
        var root = RepoRoot();
        foreach (var light in new[] { false, true })
            foreach (var attention in new[] { false, true })
            {
                var name = TrayIconChoice.Name(light, attention);
                Assert.True(File.Exists(Path.Join(root, "src", "Cypher.Win", "Assets", "Icons", name + ".ico")), name);
            }
        Assert.Equal("TrayBlack", TrayIconChoice.Name(true, false));
        Assert.Equal("TrayWhiteAttention", TrayIconChoice.Name(false, true));
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Join(dir.FullName, "Cypher.sln"))) dir = dir.Parent;
        // Built into a separate artifacts folder: fall back to the source location of this file.
        return dir?.FullName ?? Path.GetFullPath(Path.Join(SourceDir(), "..", "..", ".."));
    }

    private static string SourceDir([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;
}
