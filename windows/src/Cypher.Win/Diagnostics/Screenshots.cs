using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Cypher.Core;
using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Overlay;
using Cypher.Logic.Settings;
using Cypher.Logic.Shell;
using Cypher.Logic.Views;
using Cypher.Win.Overlay;
using Cypher.Win.Views;

namespace Cypher.Win.Diagnostics;

/// <summary>
/// <c>Cypher.exe --screenshots &lt;folder&gt;</c>: the real WPF windows in every state
/// tools/WindowPreview draws on the Mac, plus About, the pill (recording, processing, locked), the
/// live text window over the pill and the tray menu, rendered to PNG at 200 percent (the live text
/// at the monitor's own scale, as it is on screen). The windows run over a fake backend and stores in a
/// temporary folder, so the user's data and a running Cypher are not touched. Each window is shown
/// off screen without taking the keyboard, rendered, and closed.
/// </summary>
internal static class Screenshots
{
    private const double Scale = 2;

    public static async void Start(Application app, string folder)
    {
        var data = Path.Combine(Path.GetTempPath(), "cypher-screenshots-" + Guid.NewGuid().ToString("N"));
        var written = new List<string>();
        try
        {
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(data);
            await Capture(folder, data, written);
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(folder, "screenshots-error.txt"), e.ToString());
        }
        finally
        {
            File.WriteAllLines(Path.Combine(folder, "screenshots.txt"), written);
            try { Directory.Delete(data, recursive: true); } catch { }
            app.Shutdown(0);
        }
    }

    private static async Task Capture(string folder, string data, List<string> written)
    {
        long modelBytes = ModelManifest.ParakeetInt8.TotalBytes;
        var clock = new StillClock(new DateTimeOffset(2026, 12, 4, 17, 30, 0, TimeSpan.Zero));
        var backend = new ShotBackend();
        var settings = new AppSettings(Path.Combine(data, "settings.json"), ["en-US", "ru-RU"], []);
        backend.Settings = settings;
        var history = new HistoryStore(Path.Combine(data, "history.json"));
        var dictionary = new DictionaryStore(Path.Combine(data, "dictionary.json"));
        var vm = new SettingsViewModel(backend, settings, dictionary, history, clock, WinUi.VersionLine(), "HH:mm", TimeZoneInfo.Utc);

        async Task Save(string name, Visual visual, double width, double height)
        {
            var path = Path.Combine(folder, name + ".png");
            Png(visual, width, height, path);
            written.Add(path);
            await Task.Yield();
        }

        // One shot on its own: a failure is written beside the shots and the next one still runs.
        async Task Guarded(string name, Func<Task> shot)
        {
            try { await shot(); }
            catch (Exception e)
            {
                written.Add($"{name}: FAILED {e.GetType().Name}: {e.Message}");
                File.WriteAllText(Path.Combine(folder, name + "-error.txt"), e.ToString());
            }
        }

        // Settings in each pane and state, in one window as the app keeps one.
        var settingsWindow = Offscreen(new SettingsWindow(vm));
        async Task SettingsShot(string name, Pane pane)
        {
            vm.Pane = pane;
            await Settle();
            var root = ClientArea(settingsWindow);
            await Save(name, root, root.ActualWidth, root.ActualHeight);
        }
        backend.Phase = new ModelPhase.Downloading(new DownloadProgress(modelBytes * 87 / 100, modelBytes, 1));
        backend.Raise();
        settingsWindow.Show();
        await SettingsShot("general-downloading", Pane.General);
        backend.Phase = new ModelPhase.Failed(DownloadFailure.NoInternet, "");
        backend.Offline = true;
        backend.Raise();
        await SettingsShot("general-failed-offline", Pane.General);
        backend.Phase = new ModelPhase.Ready();
        backend.Offline = false;
        backend.Raise();
        await SettingsShot("general", Pane.General);
        await SettingsShot("dictionary-empty", Pane.Dictionary);
        foreach (var (word, heard) in new[] { ("Acme Labs", "acme"), ("Kubernetes", "cooper netties"), ("Parakeet", ""), ("PostgreSQL", "postgres sequel"), ("Тинькофф", "тиньков") })
        {
            vm.Dictionary.NewWritten = word;
            vm.Dictionary.NewHeard = heard;
            vm.Dictionary.Add.Execute(null);
        }
        await SettingsShot("dictionary", Pane.Dictionary);
        await SettingsShot("history-empty", Pane.History);
        var today = new DateTimeOffset(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        history.Add("Remind me to send the invoice to the new client on Monday.", today.AddDays(-1).AddHours(10.3));
        history.Add("Can you move the review call to Thursday afternoon? Friday does not work for me.", today.AddHours(12.5));
        history.Add("Привет, это проверка диктовки на русском языке.", today.AddHours(16.9));
        history.Add("Just upload both versions, please.", today.AddHours(17.4));
        vm.History.Reload();
        await SettingsShot("history", Pane.History);
        vm.History.Query = "zebra";
        await SettingsShot("history-no-results", Pane.History);
        vm.History.Query = "";
        await SettingsShot("pro", Pane.Pro);
        // General with the live text switch (1.1) turned on, scrolled so the switch is in view.
        await Guarded("general-live-text", async () =>
        {
            vm.General.LiveText = true;
            vm.Pane = Pane.General;
            await Settle();
            var toggle = Find<ToggleButton>(ClientArea(settingsWindow), t => AutomationProperties.GetName(t) == vm.General.LiveTextTitle)
                ?? throw new InvalidOperationException("The live text switch is not in the General pane.");
            toggle.BringIntoView();
            await SettingsShot("general-live-text", Pane.General);
        });
        settingsWindow.Close();

        // The first-run window through each step.
        var setup = new SetupViewModel(backend, settings, clock);
        var setupWindow = Offscreen(new SetupWindow(setup));
        setupWindow.Show();
        async Task Step(string name, bool blocked, ModelPhase phase, bool offline = false)
        {
            backend.Blocked = blocked;
            backend.Phase = phase;
            backend.Offline = offline;
            backend.Raise();
            await Settle();
            var root = ClientArea(setupWindow);
            await Save(name, root, root.ActualWidth, root.ActualHeight);
        }
        await Step("setup-first-launch", false, new ModelPhase.Downloading(new DownloadProgress(0, modelBytes, 0)));
        await Step("setup-microphone-off", true, new ModelPhase.Downloading(new DownloadProgress(modelBytes / 9, modelBytes, 1)));
        await Step("setup-downloading", false, new ModelPhase.Downloading(new DownloadProgress(modelBytes * 87 / 100, modelBytes, 1)));
        await Step("setup-loading", false, new ModelPhase.Loading());
        await Step("setup-download-failed", false, new ModelPhase.Failed(DownloadFailure.DiskFull, ""));
        await Step("setup-download-offline", false, new ModelPhase.Failed(DownloadFailure.NoInternet, ""), offline: true);
        await Step("setup-try", false, new ModelPhase.Ready());
        setup.TryText = "Testing one two three.";
        backend.Paste("Testing one two three.");
        clock.Advance(2);
        await Step("setup-done", false, new ModelPhase.Ready());
        setupWindow.Close();

        // The try stage after KeyPromptAfter with no press of the shortcut: the "no key seen" prompt.
        // A window of its own, because the one above has seen a dictation, which ends the prompt.
        await Guarded("setup-try-no-key", async () =>
        {
            backend.Blocked = false;
            backend.Offline = false;
            backend.Phase = new ModelPhase.Ready();
            var noKey = new SetupViewModel(backend, settings, clock);
            var window = Offscreen(new SetupWindow(noKey));
            window.Show();
            try
            {
                await Settle();
                clock.Advance(SetupViewModel.KeyPromptAfter.TotalSeconds);
                await Settle();
                if (!noKey.ShowsKeyPrompt) throw new InvalidOperationException("The key prompt did not come up.");
                var root = ClientArea(window);
                await Save("setup-try-no-key", root, root.ActualWidth, root.ActualHeight);
            }
            finally { window.Close(); }
        });

        var about = Offscreen(new AboutWindow(WinUi.VersionLine()));
        about.Show();
        await Settle();
        var aboutRoot = ClientArea(about);
        await Save("about", aboutRoot, aboutRoot.ActualWidth, aboutRoot.ActualHeight);
        about.Close();

        // The pill draws in device pixels, so it is drawn at the 200 percent scale directly.
        double[] levels = [0.15, 0.4, 0.75, 1, 0.6, 0.3, 0.1];
        foreach (var (name, content) in new (string, PillContent)[]
        {
            ("pill-recording", new PillContent.Bars(PillMetrics.Heights(levels))),
            ("pill-processing", new PillContent.Processing(0.35)),
            // Hands free (double-tap): the closed ring on the mark.
            ("pill-locked", new PillContent.Bars(PillMetrics.Heights(levels), Locked: true)),
        })
        {
            await Guarded(name, () =>
            {
                var scene = PillScene.Build(content, Scale);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen()) DrawPill(dc, scene);
                var path = Path.Combine(folder, name + ".png");
                Png(visual, scene.WindowWidth, scene.WindowHeight, path, dpiScale: 1);
                written.Add(path);
                return Task.CompletedTask;
            });
        }

        // Live text (1.1): the real window, shown on the real screen as in a take, then drawn with
        // the pill where the pill's window would be. Once with two lines, once past the eight line
        // frame so the oldest lines leave under the top fade.
        var liveText = new LiveTextWindow();
        try
        {
            await Guarded("live-text", async () =>
            {
                liveText.Show();
                liveText.Update("Testing the live text on a real screen, settled words in white", "and these may change");
                await Settle();
                LiveTextShot(liveText, levels, Path.Combine(folder, "live-text.png"));
                written.Add(Path.Combine(folder, "live-text.png"));
            });
            await Guarded("live-text-overflow", async () =>
            {
                liveText.Update(OverflowText, "then you let go and it pastes");
                await Settle();
                LiveTextShot(liveText, levels, Path.Combine(folder, "live-text-overflow.png"));
                written.Add(Path.Combine(folder, "live-text-overflow.png"));
            });
        }
        finally
        {
            liveText.Hide();
            await Settle();
        }

        // The tray menu as TrayIcon builds it, for a ready app and for one that needs setup.
        foreach (var (name, state) in new[]
        {
            ("tray-menu", TrayState.From(false, new ModelPhase.Ready(), false, modelBytes, Shortcut.RightCtrl, "Just upload both versions, please.")),
            ("tray-menu-setup", TrayState.From(true, new ModelPhase.Downloading(new DownloadProgress(modelBytes / 3, modelBytes, 1)), false, modelBytes, Shortcut.RightCtrl, null)),
        })
        {
            var menu = TrayMenuVisual(state);
            menu.IsOpen = true;
            await Settle();
            await Save(name, menu, menu.ActualWidth, menu.ActualHeight);
            menu.IsOpen = false;
        }
        history.WaitForWrites();
    }

    /// <summary>Settled words long enough for 10 or more lines in the live text frame, which shows 8.</summary>
    private const string OverflowText =
        "This first part is long gone by the time the frame is full, and it should leave quietly at the top. " +
        "Let me explain how the new build works. When you hold the key, the pill comes up and the microphone opens. " +
        "About once a second the model decodes everything said so far, and the words show up here. The settled part is white, " +
        "the newest words are dimmer because the next pass may still fix them. When the frame is full the oldest lines move " +
        "up and fade out at the top, so the latest thing you said is always right above the pill where your eyes already are. " +
        "On a slower laptop the words come every two or three seconds instead, so the dictation never heats it up.";

    private static void DrawPill(DrawingContext dc, PillScene scene)
    {
        SceneDrawing.Surface(dc, scene.Surface);
        SceneDrawing.Mark(dc, scene.Mark);
        SceneDrawing.Bars(dc, scene.Bars);
    }

    /// <summary>
    /// The live text window as it is on screen, in device pixels, over a dark desktop, with the
    /// recording pill drawn at its own window's place below it on the same monitor.
    /// </summary>
    private static void LiveTextShot(LiveTextWindow liveText, double[] levels, string path)
    {
        var (window, frame, work) = liveText.Shot;
        if (frame is null) throw new InvalidOperationException("The live text window has no frame: it showed no words.");
        double scale = frame.Scale;
        var text = new RenderTargetBitmap(frame.Window.Width, frame.Window.Height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        text.Render(ClientArea(window));

        var pill = OverlayPlacement.PillWindow(work, scale);
        int pad = (int)Math.Round(16 * scale);
        int left = Math.Min(frame.Window.Left, pill.Left) - pad, top = frame.Window.Top - pad;
        int right = Math.Max(frame.Window.Right, pill.Right) + pad, bottom = pill.Bottom + pad;
        var scene = PillScene.Build(new PillContent.Bars(PillMetrics.Heights(levels)), scale);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(14, 18, 28)), null, new Rect(0, 0, right - left, bottom - top));
            dc.DrawImage(text, new Rect(frame.Window.Left - left, frame.Window.Top - top, frame.Window.Width, frame.Window.Height));
            dc.PushTransform(new TranslateTransform(pill.Left - left, pill.Top - top));
            DrawPill(dc, scene);
            dc.Pop();
        }
        Png(visual, right - left, bottom - top, path, dpiScale: 1);
    }

    /// <summary>The first element of type <typeparamref name="T"/> under <paramref name="root"/> that matches, depth first.</summary>
    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && match(found)) return found;
            if (Find(child, match) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>The same items and styles as <see cref="Shell.TrayIcon"/>'s menu, placed off screen.</summary>
    private static ContextMenu TrayMenuVisual(TrayState state)
    {
        var styles = new ResourceDictionary { Source = new Uri("/Cypher;component/Shell/TrayMenuStyle.xaml", UriKind.Relative) };
        var menu = new ContextMenu
        {
            Style = (Style)styles["CypherTrayMenu"],
            Placement = PlacementMode.Absolute,
            HorizontalOffset = SystemParameters.VirtualScreenLeft - 2000,
            VerticalOffset = 0,
        };
        foreach (var item in TrayMenu.Items(state).Where(i => i.Visible))
        {
            if (item.IsSeparator) menu.Items.Add(new Separator { Style = (Style)styles["CypherTraySeparator"] });
            else menu.Items.Add(new MenuItem { Header = new TextBlock { Text = item.Text }, IsEnabled = item.Enabled, Style = (Style)styles["CypherTrayItem"] });
        }
        return menu;
    }

    private static T Offscreen<T>(T window) where T : Window
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = SystemParameters.VirtualScreenLeft - 4000;
        window.Top = 0;
        return window;
    }

    /// <summary>The window's client area (its template's root), which is what the user sees inside the frame.</summary>
    private static FrameworkElement ClientArea(Window window) => (FrameworkElement)VisualTreeHelper.GetChild(window, 0);

    /// <summary>Lets bindings, layout, rendering and the setup window's cross-fade finish.</summary>
    private static async Task Settle()
    {
        await Task.Delay(450);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Png(Visual visual, double width, double height, string path, double dpiScale = Scale)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * dpiScale), (int)Math.Ceiling(height * dpiScale),
                                            96 * dpiScale, 96 * dpiScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>A clock that stands still until moved; its delays finish only when it is advanced.</summary>
    private sealed class StillClock(DateTimeOffset wall) : IClock
    {
        private readonly List<(double Due, TaskCompletionSource Done)> _waiters = [];
        public double Now { get; private set; }
        public DateTimeOffset WallNow => wall.AddSeconds(Now);

        public Task Delay(TimeSpan delay, CancellationToken cancellation = default)
        {
            var done = new TaskCompletionSource();
            cancellation.Register(() => done.TrySetCanceled(cancellation));
            _waiters.Add((Now + delay.TotalSeconds, done));
            return done.Task;
        }

        public void Advance(double seconds)
        {
            Now += seconds;
            foreach (var w in _waiters.Where(w => w.Due <= Now).ToList()) { _waiters.Remove(w); w.Done.TrySetResult(); }
        }
    }

    /// <summary>The running app as the windows see it, set by hand for each screen (tools/WindowPreview's PreviewBackend).</summary>
    private sealed class ShotBackend : IWindowBackend
    {
        public bool Blocked, Offline;
        public ModelPhase Phase = new ModelPhase.Ready();
        public AppSettings? Settings;
        private int _completed;

        public SetupCheck Setup => SetupCheck.From(Blocked, Phase, Offline, ModelManifest.ParakeetInt8.TotalBytes);
        public ModelPhase ModelPhase => Phase;
        public AudioDevice? MicrophoneInUse => new("mic-1", "Microphone (Realtek(R) Audio)");
        public IReadOnlyList<AudioDevice> InputDevices => [new("mic-1", "Microphone (Realtek(R) Audio)")];
        public bool MicrophoneBlocked => Blocked;
        public int CompletedDictations => _completed;
        public StartAtLogin StartAtLogin => StartAtLogin.Off;

        public event Action? StatusChanged;
        public event Action<int, string>? Pasted;

        public void Raise() => StatusChanged?.Invoke();
        public void Paste(string text) => Pasted?.Invoke(++_completed, text);

        public void SetHotkey(Shortcut shortcut) { if (Settings is not null) Settings.Hotkey = shortcut; }
        public void PauseHotkey(bool paused) { }
        public void BeginShortcutCapture(Action<CaptureOutcome> outcome) { }
        public void EndShortcutCapture() { }
        public void SetMicrophone(string? id, string? name) { }
        public void SetStartAtLogin(bool on) { }
        public void RetryModel() { }
        public void OpenPrivacySettings() { }
        public void OpenSetup() { }
        public void OpenShortcutSettings() { }
        public void CopyText(string text) { }
        public void DictionaryChanged() { }
    }
}
