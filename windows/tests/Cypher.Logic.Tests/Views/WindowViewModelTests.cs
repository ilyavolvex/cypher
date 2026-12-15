using Cypher.Logic.Model;
using Cypher.Logic.Tests.Paste;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

// Test list (Mac: SettingsView.swift, SetupView.swift, WindowStyle.swift CypherMark):
// - sections: title, PRO badge, search only on History, sidebar selection and screen reader names
// - arrow keys walk all four sidebar items and stop at the ends
// - leaving General stops the recorder; losing the window stops it and closes open lists
// - the sidebar model status: hidden when ready, spinner while loading, bar while downloading,
//   the failure's own words with Try Again, offline with no button
// - Clear History confirmation: singular and plural words, Cancel keeps, Clear empties
// - first run: steps with numbers, prominent button on the first step waiting for the user,
//   privacy settings and retry actions, download progress, the try stage once complete with
//   the footer lines, Done closes, Change Shortcut starts the recorder in place
// - v1.1 key prompt: after 8 s with no press of the shortcut the footer offers another key with a
//   link; a press removes it for good; the link starts the recorder, a refusal shows brighter,
//   an accepted key (Menu) shows at once and starts the 8 s again; losing the window stops it
// - the window's mark is the Mac's 472 unit mark, built by the pill's construction
public class WindowViewModelTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly TempStores _stores = new();
    private readonly FakeBackend _backend = new();

    public void Dispose() => _stores.Dispose();

    private SettingsViewModel Settings() =>
        new(_backend, _stores.Settings, _stores.Dictionary, _stores.History, _clock, "Version 1.0", "HH:mm", TimeZoneInfo.Utc);

    [Fact]
    public void Sections()
    {
        var vm = Settings();
        Assert.Equal("General", vm.Title);
        Assert.Same(vm.General, vm.Content);
        Assert.False(vm.ShowsSearch);
        Assert.True(vm.Sections[0].IsSelected);
        vm.Sections[2].Select.Execute(null);
        Assert.Equal(Pane.History, vm.Pane);
        Assert.True(vm.ShowsSearch);
        Assert.Same(vm.History, vm.Content);
        vm.ProItem.Select.Execute(null);
        Assert.Equal("Cypher", vm.Title);
        Assert.True(vm.ShowsBadge);
        Assert.Equal("Cypher Pro", vm.TitleAutomationName);
        Assert.Equal("Cypher Pro, coming soon", vm.ProItem.AutomationName);
        Assert.Equal("Coming soon ??? $$$", vm.Pro.Line);
        Assert.Equal("Version 1.0", vm.VersionLine);
    }

    [Fact]
    public void ArrowKeysWalkAllFour()
    {
        var vm = Settings();
        vm.MovePane(-1);
        Assert.Equal(Pane.General, vm.Pane);
        vm.MovePane(1); vm.MovePane(1); vm.MovePane(1);
        Assert.Equal(Pane.Pro, vm.Pane);
        vm.MovePane(1);
        Assert.Equal(Pane.Pro, vm.Pane);
    }

    [Fact]
    public void LeavingStopsTheRecorder()
    {
        var vm = Settings();
        vm.Scrolled = true;
        vm.General.Recorder.Start();
        vm.Pane = Pane.Dictionary;
        Assert.False(vm.General.Recorder.IsListening);
        Assert.False(vm.Scrolled);

        vm.Pane = Pane.General;
        vm.General.Recorder.Start();
        vm.General.OpenLanguages.Execute(null);
        vm.Deactivated();
        Assert.False(vm.General.Recorder.IsListening);
        Assert.Null(vm.General.Languages);
        Assert.False(_backend.Paused);
    }

    [Fact]
    public void ModelStatus()
    {
        var vm = Settings();
        Assert.False(vm.ModelStatus.IsVisible);

        _backend.Phase = new ModelPhase.Loading();
        _backend.RaiseStatus();
        Assert.True(vm.ModelStatus.IsVisible);
        Assert.True(vm.ModelStatus.ShowsSpinner);
        Assert.Equal("Getting ready. About a minute the first time.", vm.ModelStatus.Detail);

        _backend.Phase = new ModelPhase.Downloading(new DownloadProgress(400_200_000, 460_000_000, 1e6));
        Assert.True(vm.ModelStatus.ShowsBar);
        Assert.Equal("Downloading, 87% of 460 MB. One time only.", vm.ModelStatus.Detail);
        Assert.Equal(0.87, vm.ModelStatus.Fraction, 2);

        _backend.Phase = new ModelPhase.Failed(DownloadFailure.DiskFull, "full");
        Assert.True(vm.ModelStatus.ShowsRetry);
        Assert.Equal("Not enough free disk space. The speech model needs 460 MB.", vm.ModelStatus.Detail);
        vm.ModelStatus.Retry.Execute(null);
        Assert.Equal("retry", _backend.Calls[^1]);

        _backend.Offline = true;
        _backend.Phase = new ModelPhase.Failed(DownloadFailure.NoInternet, "offline");
        Assert.False(vm.ModelStatus.ShowsRetry);
        Assert.Equal("Download paused. Waiting for a connection.", vm.ModelStatus.Detail);
    }

    [Fact]
    public void ClearConfirmation()
    {
        _stores.History.Add("one");
        var vm = Settings();
        vm.History.Clear.Execute(null);
        Assert.True(vm.ConfirmClear);
        Assert.Equal("The 1 saved dictation is removed from this PC. This cannot be undone.", vm.ConfirmMessage);
        vm.CancelClear.Execute(null);
        Assert.False(vm.ConfirmClear);
        _stores.History.Add("two");
        vm.Activated();
        Assert.Equal("All 2 saved dictations are removed from this PC. This cannot be undone.", vm.ConfirmMessage);
        vm.ConfirmClear = true;
        vm.ConfirmClearHistory.Execute(null);
        Assert.False(vm.ConfirmClear);
        Assert.Empty(_stores.History.Items);
        Assert.True(vm.History.ShowsNoHistory);
    }

    [Fact]
    public void PasteReloadsHistory()
    {
        var vm = Settings();
        _stores.History.Add("Fresh words.");
        _backend.Paste("Fresh words.");
        Assert.Equal("Fresh words.", vm.History.Rows[0].Text);
    }

    [Fact]
    public void SetupSteps()
    {
        _backend.Blocked = true;
        _backend.Phase = new ModelPhase.Downloading(new DownloadProgress(100_000_000, 460_000_000, 1e6));
        var vm = new SetupViewModel(_backend, _stores.Settings, _clock);
        Assert.False(vm.IsComplete);
        Assert.Equal("Set up Cypher", vm.StepsTitle);
        Assert.Equal("One step left.", vm.ProgressLine);
        Assert.Equal("Speech is turned into text on this PC. Audio never leaves it.", vm.PrivacyLine);
        var mic = vm.Steps[0];
        Assert.Equal((1, "Microphone", "Open Settings"), (mic.Number, mic.Title, mic.ActionTitle));
        Assert.True(mic.Prominent);
        Assert.Equal("Step 1, Microphone. Microphone access is off. Turn it on in Settings.", mic.AutomationName);
        mic.Action.Execute(null);
        Assert.Equal("privacy", _backend.Calls[^1]);
        var model = vm.Steps[1];
        Assert.Equal("Downloading, 21% of 460 MB. One time only.", model.Detail);
        Assert.True(model.ShowsBar);
        Assert.False(model.ShowsAction);

        _backend.Blocked = false;
        _backend.Phase = new ModelPhase.Failed(DownloadFailure.HashMismatch, "bad");
        _backend.RaiseStatus();
        Assert.True(vm.Steps[0].Done);
        Assert.Equal("Step 1, Microphone. Done.", vm.Steps[0].AutomationName);
        Assert.Equal("The download arrived damaged. Try again.", vm.Steps[1].Detail);
        Assert.True(vm.Steps[1].Prominent);
        vm.Steps[1].Action.Execute(null);
        Assert.Equal("retry", _backend.Calls[^1]);

        _backend.Phase = new ModelPhase.Loading();
        _backend.RaiseStatus();
        Assert.True(vm.Steps[1].ShowsSpinner);
        Assert.Equal("Nothing left for you to do. The speech model is on its way.", vm.ProgressLine);
    }

    [Fact]
    public void TryStage()
    {
        var vm = new SetupViewModel(_backend, _stores.Settings, _clock);
        Assert.True(vm.IsComplete);
        Assert.Equal(["Right Ctrl"], vm.Keycaps);
        Assert.Equal("Ready", vm.TryTitle);
        Assert.Equal("Hold Right Ctrl and speak. Let go and your words appear.", vm.TryLine);
        Assert.True(vm.ShowsPlaceholder);
        Assert.Equal("", vm.Footer);

        // Eight quiet seconds and a key never pressed: the prompt to choose another key.
        _clock.Advance(TimeSpan.FromSeconds(7.9));
        Assert.False(vm.ShowsKeyPrompt);
        _clock.Advance(TimeSpan.FromSeconds(0.1));
        Assert.True(vm.ShowsKeyPrompt);
        Assert.Equal("No Right Ctrl on your keyboard?", vm.Footer);
        Assert.Equal("Click here and press the key you want.", vm.FooterLink);

        // A paste that went elsewhere, then one that arrived here.
        _backend.Paste("Hello there.");
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("Click the field, then hold Right Ctrl again.", vm.Footer);
        _backend.Paste("Second try.");
        vm.TryText = "Second try. ";
        Assert.False(vm.ShowsPlaceholder);
        Assert.Equal("That is all there is to it. Cypher lives in the tray.", vm.Footer);

        bool closed = false;
        vm.CloseRequested += () => closed = true;
        vm.Done.Execute(null);
        Assert.True(closed);
        // Change Shortcut starts the recorder in place, not Settings.
        vm.ChangeShortcut.Execute(null);
        Assert.Equal(["pause True", "capture"], _backend.Calls[^2..]);
    }

    [Fact]
    public void KeyPromptOnlyWhenTheKeyIsNeverPressed()
    {
        var vm = new SetupViewModel(_backend, _stores.Settings, _clock);
        _clock.Advance(TimeSpan.FromSeconds(3));
        _backend.PressShortcut();
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(vm.ShowsKeyPrompt);
        Assert.Equal("", vm.FooterLink);
        Assert.Equal("", vm.Footer);
    }

    [Fact]
    public void KeyPromptLeadsToTheRecorderAndANewKeyStartsTheWaitAgain()
    {
        _backend.Settings = _stores.Settings;
        var vm = new SetupViewModel(_backend, _stores.Settings, _clock);
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        _clock.Advance(SetupViewModel.KeyPromptAfter);
        Assert.True(vm.ShowsKeyPrompt);
        Assert.Contains(nameof(SetupViewModel.FooterLink), raised);

        // The link starts the recorder: the prompt gives way to what to do.
        vm.Recorder.Toggle.Execute(null);
        Assert.True(vm.Recorder.IsListening);
        Assert.False(vm.ShowsKeyPrompt);
        Assert.Equal("Press the key you want. Escape cancels.", vm.Footer);
        Assert.Equal("", vm.FooterLink);

        // A refused key says why, brighter, and keeps listening.
        _backend.Capture!(new Cypher.Logic.Input.CaptureOutcome.Refused("A alone would stop working in other apps. Add Ctrl or Alt."));
        Assert.True(vm.FooterIsNotice);
        Assert.Equal("A alone would stop working in other apps. Add Ctrl or Alt.", vm.Footer);

        // The Menu key: taken, shown, and the eight seconds start again for it.
        _backend.Capture!(new Cypher.Logic.Input.CaptureOutcome.Accepted(new Cypher.Logic.Input.Shortcut(0x5D)));
        Assert.False(vm.Recorder.IsListening);
        Assert.Equal(["Menu"], vm.Keycaps);
        Assert.Equal("Hold Menu and speak. Let go and your words appear.", vm.TryLine);
        Assert.False(vm.ShowsKeyPrompt);
        _clock.Advance(SetupViewModel.KeyPromptAfter);
        Assert.True(vm.ShowsKeyPrompt);
        Assert.Equal("Nothing happening?", vm.Footer);
        _backend.PressShortcut();
        Assert.False(vm.ShowsKeyPrompt);
    }

    [Fact]
    public void SetupRecorderStopsWhenTheWindowLosesTheKeyboard()
    {
        var vm = new SetupViewModel(_backend, _stores.Settings, _clock);
        vm.Recorder.Toggle.Execute(null);
        vm.Deactivated();
        Assert.False(vm.Recorder.IsListening);
        Assert.False(_backend.Paused);
    }

    [Fact]
    public void MarkIsTheMacMark()
    {
        // WindowStyle.swift:99-107, the icon's mark on its 472 unit canvas (y down).
        double[][] mac =
        [
            [465.877, 339.877, 339.877, 465.877, 298.456, 365.877, 365.877, 298.456],
            [325.095, 472, 146.905, 472, 188.326, 372, 283.674, 372],
            [132.123, 465.877, 6.123, 339.877, 106.123, 298.456, 173.544, 365.877],
            [0, 325.095, 0, 146.905, 100, 188.326, 100, 283.674],
            [6.123, 132.123, 132.123, 6.123, 173.544, 106.123, 106.123, 173.544],
            [146.905, 0, 325.095, 0, 283.674, 100, 188.326, 100],
            [339.877, 6.123, 465.877, 132.123, 365.877, 173.544, 298.456, 106.123],
        ];
        static string Key(IEnumerable<(double X, double Y)> points) =>
            string.Join(";", points.Select(p => FormattableString.Invariant($"{Math.Round(p.X, 1) + 0.0},{Math.Round(p.Y, 1) + 0.0}")).Order());
        var expected = mac.Select(s => Key(Enumerable.Range(0, 4).Select(i => (s[2 * i], s[2 * i + 1])))).Order().ToList();
        var actual = WindowGeometry.Mark(472).Select(s => Key(s.Select(p => (p.X, p.Y)))).Order().ToList();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ShadesRoundLikeCoreGraphics()
    {
        Assert.Equal((255, 13, 13, 13), Ink.Window.Argb);
        Assert.Equal((235, 255, 255, 255), Ink.Text.Argb);
        Assert.Equal(18.51, TypeScale.HistoryText.LineHeight, 2);
        Assert.Equal(744, Grid.ColumnOuterMax);
    }
}
