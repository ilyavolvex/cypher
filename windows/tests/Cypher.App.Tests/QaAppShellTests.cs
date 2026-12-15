using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Language;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;

namespace Cypher.App.Tests;

// QA additions for the composition root and the shell: a partial or a corrupt model at launch,
// quitting twice, quitting with a transcription that never ends, quitting inside the hold
// threshold, Windows ending the session mid hold, tray commands with nothing to act on, and
// EngineTranscriber's failure paths with the real model.
public sealed class QaAppShellTests : IDisposable
{
    private readonly TestDispatcher _dispatcher = new();
    private readonly ManualClock _clock = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-qa-graph-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private (FakePlatform Platform, AppGraph Graph, FakeUi Ui, FakeSystem System, AppShell Shell) Launch(IPlatform? wrapper = null, FakePlatform? platform = null)
    {
        platform ??= new FakePlatform(_clock, _folder);
        var graph = AppGraph.Build(wrapper ?? platform);
        var ui = new FakeUi(graph, _clock);
        var system = new FakeSystem();
        var shell = new AppShell(graph, ui, system);
        ui.Shell = shell;
        shell.Start();
        return (platform, graph, ui, system, shell);
    }

    private string ModelFile(FakePlatform platform) => Path.Combine(platform.Data.ModelFolder(platform.Manifest.Name), "model.bin");
    private static string PartFile(FakePlatform platform) =>
        ModelDownloader.PartPath(platform.Data.ModelFolder(platform.Manifest.Name), platform.Manifest.Files[0]);

    [Fact]
    public void PartialModelAtLaunchOpensSetupAndCompletes()
    {
        var platform = new FakePlatform(_clock, _folder);
        Directory.CreateDirectory(Path.GetDirectoryName(ModelFile(platform))!);
        File.WriteAllBytes(PartFile(platform), FakePlatform.ModelBytes[..1000]);
        var (_, graph, ui, _, _) = Launch(platform: platform);
        Assert.Contains("setup with focus", ui.Log);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.Equal(FakePlatform.ModelBytes, File.ReadAllBytes(ModelFile(platform)));
        Assert.False(File.Exists(PartFile(platform)));
    }

    [Fact]
    public void CorruptModelOfTheRightSizeIsFetchedAgainAndLoadsOnce()
    {
        var platform = new FakePlatform(_clock, _folder);
        Directory.CreateDirectory(Path.GetDirectoryName(ModelFile(platform))!);
        File.WriteAllBytes(ModelFile(platform), new byte[FakePlatform.ModelBytes.Length]);
        var (_, graph, _, _, _) = Launch(platform: platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        Assert.Equal(1, platform.Http.Requests);
        Assert.Equal(1, platform.Transcriber.Loads);
        Assert.Equal(FakePlatform.ModelBytes, File.ReadAllBytes(ModelFile(platform)));
    }

    [Fact]
    public void QuitTwiceRunsOnce()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var (_, graph, ui, _, shell) = Launch(platform: platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        var first = shell.QuitAsync();
        var second = shell.QuitAsync();
        Assert.Same(first, second);
        _dispatcher.RunUntil(() => first.IsCompleted);
        Assert.True(ui.Exited);
        Assert.True(shell.IsQuitting);
    }

    [Fact]
    public void QuitWithAHungTranscriptionExitsAfterTheDeadline()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var hung = new HungTranscriberPlatform(platform);
        var (_, graph, ui, _, shell) = Launch(hung, platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(1, _dispatcher);
        platform.Hotkeys.Release();
        _dispatcher.Drain();
        Assert.Equal(1, graph.Controller.PendingDictations);
        var quit = shell.QuitAsync();
        _clock.Advance(5, _dispatcher);
        _dispatcher.RunUntil(() => quit.IsCompleted);
        Assert.True(ui.Exited);
        Assert.Empty(platform.Paster.Pasted);
        Assert.False(platform.Hotkeys.IsRunning);
    }

    [Fact]
    public void QuitInsideTheHoldThresholdExitsWithoutAPaste()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var (_, graph, ui, _, shell) = Launch(platform: platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        platform.Transcriber.Next = "Too quick to count";
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(0.1, _dispatcher);
        var quit = shell.QuitAsync();
        _dispatcher.RunUntil(() => quit.IsCompleted);
        Assert.True(ui.Exited);
        Assert.Empty(platform.Paster.Pasted);
        Assert.False(graph.Controller.IsRecording);
    }

    [Fact]
    public void SessionEndingMidHoldStopsEverythingWithoutThrowing()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var (_, graph, _, _, shell) = Launch(platform: platform);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
        platform.Transcriber.Next = "Signing out now";
        platform.Hotkeys.Press();
        platform.Recorder.Flow();
        _clock.Advance(1, _dispatcher);
        graph.History.Add("before");
        shell.SessionEnding();
        Assert.False(platform.Hotkeys.IsRunning);
        Assert.False(graph.Controller.IsRecording);
        // History writes queued before the end reached the disk.
        Assert.Contains("before", File.ReadAllText(graph.Data.History), StringComparison.Ordinal);
        // Let the take the release started run out, so nothing is left posted to the dispatcher.
        _dispatcher.RunUntil(() => graph.Controller.PendingDictations == 0);
    }

    [Fact]
    public void CopyLastDictationWithNoHistoryCopiesNothing()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.PlaceModel();
        var (_, graph, ui, _, _) = Launch(platform: platform);
        ui.ChooseTray(TrayCommand.CopyLastDictation);
        Assert.Null(ui.Copied);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    [Fact]
    public void SecondLaunchDuringTheFirstDownloadGoesToSetup()
    {
        var (_, graph, ui, system, _) = Launch();
        ui.Log.Clear();
        system.SecondLaunch!();
        Assert.Equal(["setup with focus"], ui.Log);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }

    [Fact]
    public void ModelFailureWhileSetupIsOpenRaisesNoToast()
    {
        var platform = new FakePlatform(_clock, _folder);
        platform.Http.Offline = true;
        var (_, graph, ui, _, shell) = Launch(platform: platform);
        Assert.True(shell.SetupVisible);
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Failed);
        Assert.Empty(platform.Toasts);
        // Closed by hand: the next failure says so.
        ui.CloseSetup();
        graph.Model.Load();
        _dispatcher.RunUntil(() => platform.Toasts.Count > 0);
        Assert.Equal(["The speech model could not be downloaded. Check your connection."], platform.Toasts);
    }

    [Fact]
    public void KeyPressBeforeTheModelIsReadySaysSoAndNeverRecords()
    {
        var (platform, graph, _, _, _) = Launch();
        Assert.IsNotType<ModelPhase.Ready>(graph.Model.Phase);
        platform.Hotkeys.Press();
        _clock.Advance(0.6, _dispatcher);
        Assert.False(graph.Controller.IsRecording);
        Assert.Contains(platform.Toasts, t => t.StartsWith("The speech model", StringComparison.Ordinal));
        platform.Hotkeys.Release();
        _dispatcher.RunUntil(() => graph.Model.Phase is ModelPhase.Ready);
    }
}

// EngineTranscriber failure paths, with the real model where needed. A class of its own: the
// shell tests install a test dispatcher that only runs when pumped, which async tests would wait on.
public sealed class QaEngineTranscriberTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-qa-engine-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }


    [Fact]
    public async Task LoadingAMissingFolderFailsAndLeavesTheEngineUsable()
    {
        using var transcriber = new EngineTranscriber(null, () => [DictationLanguage.English], _clock);
        await Assert.ThrowsAnyAsync<Exception>(() => transcriber.LoadAsync(Path.Combine(_folder, "nothing-here")));
        // The turn was released: this fails at once instead of waiting forever.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => transcriber.TranscribeAsync(new float[16_000], [DictationLanguage.English], null).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Contains("not loaded", error.Message, StringComparison.Ordinal);
    }

    [NeedsModelFact]
    public async Task PartialModelFolderFailsThenTheFullOneLoads()
    {
        var partial = Path.Combine(_folder, "partial");
        Directory.CreateDirectory(partial);
        File.Copy(Path.Combine(Paths.Model, "tokens.txt"), Path.Combine(partial, "tokens.txt"));
        using var transcriber = new EngineTranscriber(null, () => [DictationLanguage.English], _clock, threads: 2);
        await Assert.ThrowsAnyAsync<Exception>(() => transcriber.LoadAsync(partial));
        await transcriber.LoadAsync(Paths.Model);
        var result = await transcriber.TranscribeAsync(new float[16_000], [DictationLanguage.English], null);
        Assert.NotNull(result.Text);
    }

    [NeedsModelFact]
    public async Task OverlappingTakesQueueAndBothFinish()
    {
        using var transcriber = new EngineTranscriber(null, () => [DictationLanguage.English, DictationLanguage.Russian], _clock, threads: 2);
        await transcriber.LoadAsync(Paths.Model);
        var languages = new[] { DictationLanguage.English, DictationLanguage.Russian };
        var takes = Enumerable.Range(0, 3).Select(_ => transcriber.TranscribeAsync(new float[24_000], languages, null)).ToList();
        var results = await Task.WhenAll(takes).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.All(results, r => Assert.NotNull(r.Text));
    }

    [NeedsModelFact]
    public async Task ShortestTakeTheFlowSendsDecodes()
    {
        // The controller transcribes from 0.1 s of voiced audio up; the shortest take is 1600 samples.
        using var transcriber = new EngineTranscriber(null, () => [DictationLanguage.English], _clock, threads: 2);
        await transcriber.LoadAsync(Paths.Model);
        var tone = Enumerable.Range(0, 1600).Select(i => (float)(0.1 * Math.Sin(i * 0.2))).ToArray();
        var result = await transcriber.TranscribeAsync(tone, [DictationLanguage.English], null);
        Assert.NotNull(result.Text);
        var both = await transcriber.TranscribeAsync(tone, [DictationLanguage.English, DictationLanguage.Russian], null);
        Assert.NotNull(both.Text);
    }
}

/// <summary>The fake platform with a transcriber whose decodes never end.</summary>
internal sealed class HungTranscriberPlatform(FakePlatform inner) : IPlatform
{
    private readonly IPlatform _inner = inner;
    public IClock Clock => _inner.Clock;
    public DataLocations Data => _inner.Data;
    public string LanguageFolder => _inner.LanguageFolder;
    public IReadOnlyList<string> UserLanguages => _inner.UserLanguages;
    public ModelManifest Manifest => _inner.Manifest;
    public HttpClient Http => _inner.Http;
    public ITranscriber Transcriber(RealWords words, Func<IReadOnlyList<DictationLanguage>> selection) => new HungTranscriber();
    public IToast Toast() => _inner.Toast();
    public IHotkeySource Hotkeys(Shortcut shortcut) => _inner.Hotkeys(shortcut);
    public IRecorder Recorder() => _inner.Recorder();
    public IPaster Paster() => _inner.Paster();
    public IContextProbe Probe() => _inner.Probe();
    public IPill Pill() => _inner.Pill();
    public ISounds? Sounds() => _inner.Sounds();

    private sealed class HungTranscriber : ITranscriber
    {
        public Task LoadAsync(string modelFolder, CancellationToken cancellation = default) => Task.CompletedTask;

        public Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                                   (DictationLanguage Language, DateTimeOffset At)? previous) =>
            new TaskCompletionSource<Transcription>().Task;
    }
}
