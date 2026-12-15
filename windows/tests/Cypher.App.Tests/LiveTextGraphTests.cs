using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;

namespace Cypher.App.Tests;

// Test list, written before the code (1.1.0, live text through the whole graph with fakes):
// - setting off (the default): ILiveText is never called, no preview is started, no audio is
//   read for it, the final transcription gets no preview
// - setting on: Show at the click, one Update about each second with the preview's words after
//   the text rules (fillers out, tidy), Hide at key up; the final transcription gets the preview
// - Hide comes after Show on every way a take ends: paste, Escape, a chord after the click, a
//   failed transcription, the 10 minute cap, quitting mid take, a locked take's stop tap
// - a tap shows nothing at all
// - the preview never touches clipboard or history: only the final text is pasted and kept
public sealed class LiveTextGraphTests : IDisposable
{
    private readonly TestDispatcher _dispatcher = new();
    private readonly ManualClock _clock = new();
    private AppGraph? _graph;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-live-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (FakePlatform Platform, AppGraph Graph, FakeUi Ui) Launch(bool liveText)
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var graph = AppGraph.Build(platform);
        _graph = graph;
        var ui = new FakeUi(graph, _clock);
        var shell = new AppShell(graph, ui, new FakeSystem());
        ui.Shell = shell;
        shell.Start();
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        graph.Settings.LiveText = liveText;
        return (platform, graph, ui);
    }

    /// <summary>Press, audio, hold <paramref name="seconds"/>, then <paramref name="end"/> (the release by default).</summary>
    private void Take(FakePlatform platform, double seconds, Action? end = null)
    {
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(seconds, _dispatcher);
        (end ?? platform.Hotkeys.Release)();
        // The transcription runs on the thread pool: wait until the take is fully delivered.
        _dispatcher.RunUntil(() => _graph!.Controller.PendingDictations == 0);
        _clock.Advance(1, _dispatcher);
        _dispatcher.RunUntil(() => true);
    }

    private static void AssertShownThenHidden(FakeLiveText live)
    {
        Assert.Equal("show", live.Log[0]);
        Assert.Equal("hide", live.Log[^1]);
        Assert.Equal(1, live.Log.Count(l => l == "show"));
        Assert.Equal(1, live.Log.Count(l => l == "hide"));
    }

    [Fact]
    public void SettingOffNeverTouchesLiveText()
    {
        var (platform, graph, _) = Launch(liveText: false);
        platform.Transcriber.Next = "Hello there";
        Take(platform, 3.2);
        Assert.Single(platform.Paster.Pasted);
        Assert.Empty(platform.LiveText.Log);
        Assert.Empty(platform.Transcriber.Previews);
        Assert.Empty(platform.Recorder.SampleReads);
        Assert.Empty(platform.Transcriber.FinalPreviews);
        Assert.False(graph.Settings.LiveText);
    }

    [Fact]
    public void SettingOnShowsUpdatesAndHidesAtKeyUp()
    {
        var (platform, graph, _) = Launch(liveText: true);
        platform.Transcriber.Next = "Hello there";
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(3.2, _dispatcher);
        _dispatcher.RunUntil(() => true);
        // Show at the click (150 ms), ticks at 1.15, 2.15 and 3.15 s.
        Assert.Equal("show", platform.LiveText.Log[0]);
        Assert.Equal(3, platform.LiveText.Log.Count(l => l.StartsWith("update", StringComparison.Ordinal)));
        // Fillers removed and tidied: "um" goes, the sentence keeps its capital.
        Assert.Equal("update [Tick one settled.|And so]", platform.LiveText.Log[1]);
        platform.Hotkeys.Release();
        Assert.Equal("hide", platform.LiveText.Log[^1]);
        _dispatcher.RunUntil(() => platform.Paster.Pasted.Count == 1);
        AssertShownThenHidden(platform.LiveText);
        Assert.Same(platform.Transcriber.Previews.Single(), platform.Transcriber.FinalPreviews.Single());
        // Only the final text reaches the paste and history.
        Assert.StartsWith("Hello there", platform.Paster.Pasted[0]);
        Assert.Equal(platform.Paster.Pasted[0].Trim(), graph.History.Items[0].Text);
        Assert.All(platform.Recorder.SampleReads, r => Assert.Equal(platform.Recorder.SampleReads[0].Session, r.Session));
        Assert.Equal([0, 16_000, 32_000], platform.Recorder.SampleReads.Select(r => r.Start));
    }

    [Fact]
    public void TapShowsNothing()
    {
        var (platform, _, _) = Launch(liveText: true);
        platform.Hotkeys.Press();
        _clock.Advance(0.1, _dispatcher);
        platform.Hotkeys.Release();
        _clock.Advance(2, _dispatcher);
        Assert.Empty(platform.LiveText.Log);
    }

    [Fact]
    public void HiddenAfterEscape()
    {
        var (platform, _, _) = Launch(liveText: true);
        Take(platform, 2.5, platform.Hotkeys.Escape);
        AssertShownThenHidden(platform.LiveText);
        Assert.Empty(platform.Paster.Pasted);
    }

    [Fact]
    public void HiddenAfterAChordAfterTheClick()
    {
        var (platform, _, _) = Launch(liveText: true);
        Take(platform, 0.3, platform.Hotkeys.OtherKey);
        AssertShownThenHidden(platform.LiveText);
        Assert.Empty(platform.Paster.Pasted);
    }

    [Fact]
    public void HiddenWhenTheTranscriptionFails()
    {
        var (platform, _, _) = Launch(liveText: true);
        platform.Transcriber.Fail = true;
        Take(platform, 2.5);
        // The failure comes back from the thread pool; wait for its toast.
        _dispatcher.RunUntil(() => platform.Toasts.Count > 0);
        AssertShownThenHidden(platform.LiveText);
        Assert.Contains("Could not transcribe that. Try again.", platform.Toasts);
    }

    [Fact]
    public void HiddenAtTheCap()
    {
        var (platform, _, _) = Launch(liveText: true);
        platform.Transcriber.Next = "Long one";
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(600.5, _dispatcher);
        _dispatcher.RunUntil(() => platform.Paster.Pasted.Count == 1);
        AssertShownThenHidden(platform.LiveText);
        Assert.InRange(platform.LiveText.Log.Count(l => l.StartsWith("update", StringComparison.Ordinal)), 598, 600);
    }

    [Fact]
    public void HiddenWhenQuittingMidTake()
    {
        var (platform, _, ui) = Launch(liveText: true);
        platform.Transcriber.Next = "Bye";
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(2, _dispatcher);
        ui.ChooseTray(Cypher.Logic.Shell.TrayCommand.Quit);
        for (int i = 0; i < 100 && !ui.Exited; i++)
        {
            _dispatcher.RunUntil(() => true);
            Thread.Sleep(5);
            _clock.Advance(0.05, _dispatcher);
        }
        Assert.True(ui.Exited);
        AssertShownThenHidden(platform.LiveText);
        Assert.Single(platform.Paster.Pasted);
    }

    [Fact]
    public void HiddenAfterALockedTakeStops()
    {
        var (platform, graph, _) = Launch(liveText: true);
        platform.Transcriber.Next = "Hands free";
        // Tap, then a quick second press: locked.
        platform.Hotkeys.Press();
        _clock.Advance(0.1, _dispatcher);
        platform.Hotkeys.Release();
        _clock.Advance(0.2, _dispatcher);
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(0.1, _dispatcher);
        platform.Hotkeys.Release();
        Assert.True(graph.Controller.IsLocked);
        _clock.Advance(3, _dispatcher);
        Assert.Equal("show", platform.LiveText.Log[0]);
        // The stop tap.
        platform.Hotkeys.Press();
        _clock.Advance(0.08, _dispatcher);
        platform.Hotkeys.Release();
        _dispatcher.RunUntil(() => platform.Paster.Pasted.Count == 1);
        AssertShownThenHidden(platform.LiveText);
    }
}

/// <summary>Records the live text view's calls in order.</summary>
internal sealed class FakeLiveText : ILiveText
{
    public readonly List<string> Log = [];
    public void Show() => Log.Add("show");
    public void Update(string settled, string tentative) => Log.Add($"update [{settled}|{tentative}]");
    public void Hide() => Log.Add("hide");
}

/// <summary>A preview that answers at once with fixed words (a filler included, to see the rules applied).</summary>
internal sealed class FakePreview : ILivePreview
{
    public int Ticks;
    public int ReusedWindows => 0;

    public Task<(string Settled, string Tentative)?> TickAsync(float[] newSamples, CancellationToken cancellation)
    {
        Ticks++;
        return Task.FromResult<(string, string)?>(("tick one um settled.", "and so"));
    }
}
