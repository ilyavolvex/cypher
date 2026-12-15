using Cypher.Logic.Flow;
using Cypher.Logic.Model;
using Cypher.Logic.Shell;
using Cypher.Logic.Views;

namespace Cypher.App;

/// <summary>
/// The windows and the tray, as the shell asks for them. The real one is <c>Cypher.Win.WinUi</c>.
/// Every member is called on the controller's thread, and the events are raised there.
/// </summary>
public interface IAppUi
{
    /// <summary>Shows the first-run window, creating it if it is closed. <paramref name="activate"/>: take the keyboard.</summary>
    void ShowSetup(bool activate);
    /// <summary>Brings an open first-run window to the front without the keyboard; nothing when it is closed.</summary>
    void FrontSetupIfOpen();
    /// <summary>Closes the first-run window as if the user had (raises <see cref="SetupClosed"/>); nothing when it is closed.</summary>
    void CloseSetup();
    /// <summary>Shows Settings, on <paramref name="pane"/> when given.</summary>
    void ShowSettings(Pane? pane = null);
    void ShowAbout();
    /// <summary>Re-reads the tray state: icon, tooltip, an open menu.</summary>
    void RefreshTray();
    /// <summary>A plain clipboard write, as if the user had copied (Copy Last Dictation).</summary>
    void CopyText(string text);
    /// <summary>Ends the process's message loop. Called once, last.</summary>
    void Exit();

    /// <summary>The first-run window closed (its close button, Done, or <see cref="CloseSetup"/>).</summary>
    event Action? SetupClosed;
    /// <summary>
    /// The user touched the first-run window: a mouse button or a key went down in it, or its try
    /// field holds text. Our own focus moves do not count.
    /// </summary>
    event Action? SetupTouched;
    event Action<TrayCommand>? TrayCommandChosen;
}

/// <summary>
/// What the system tells the app outside a dictation. The real one is <c>Cypher.Win.WinSystemEvents</c>.
/// Events are raised on the controller's thread.
/// </summary>
public interface ISystemEvents
{
    /// <summary>A key went down anywhere: virtual key, and whether Cypher sent it (the keyboard hook).</summary>
    event Action<int, bool>? KeyDown;
    /// <summary>A mouse button went down anywhere (the Mac's global mouse-down monitor).</summary>
    event Action? Click;
    /// <summary>Another window came to the front (the Mac's didActivateApplication).</summary>
    event Action? AppSwitch;
    /// <summary>The network went away (true) or came back (false).</summary>
    event Action<bool>? ConnectionChanged;
    /// <summary>Cypher was started again while running (Start menu, the exe again).</summary>
    event Action? SecondLaunch;

    bool IsOffline { get; }
    void Start();
    void Stop();
}

/// <summary>
/// Everything the Mac's <c>AppDelegate</c> and the non-dictation part of <c>AppModel</c> do:
/// when the first-run window opens by itself, the tray's commands, a second launch, the paste
/// memory's inputs, the network, and quitting after an unfinished dictation is pasted.
/// </summary>
/// <remarks>Single-threaded like the controller: every member runs on the controller's thread.</remarks>
public sealed class AppShell
{
    private readonly AppGraph _graph;
    private readonly IAppUi _ui;
    private readonly ISystemEvents _system;
    private readonly SetupWindowPolicy _policy;
    private Task? _quit;

    public AppShell(AppGraph graph, IAppUi ui, ISystemEvents system)
    {
        _graph = graph;
        _ui = ui;
        _system = system;
        _policy = new SetupWindowPolicy(graph.Clock);
    }

    private DictationController Controller => _graph.Controller;

    /// <summary>The first-run window is on screen, as far as the shell knows.</summary>
    public bool SetupVisible { get; private set; }

    /// <summary>Quitting has started.</summary>
    public bool IsQuitting => _quit is not null;

    /// <summary>
    /// Starts the app: the paste memory's and the network's inputs, the controller (hook,
    /// microphone, model), then the launch decision. Quiet start, as on the Mac: a window only
    /// when something is missing. A first-time setup shows it at once with focus; a user who
    /// finished setup before gets nothing until the settle time has passed (see
    /// <see cref="SetupWindowPolicy"/>). Returns whether the first-run window was shown now.
    /// </summary>
    /// <remarks>
    /// "Finished before": settings.json's <c>setupFinished</c> is not false, and every model file
    /// is on disk with its size. The flag is true once every step was complete, false when an
    /// install started setup without finishing it, and missing in files from 1.1.0 and older; for
    /// those, a model on disk is the sign that setup went through (upgrades get no first run).
    /// The model check keeps a reinstall honest: the uninstaller removes the model but keeps
    /// settings.json, and the 650 MB download is a real setup step to show at once.
    /// </remarks>
    public bool Start()
    {
        var memory = Controller.PasteMemory;
        _system.KeyDown += memory.NoteKeyDown;
        _system.Click += memory.NoteClick;
        _system.AppSwitch += memory.NoteAppSwitch;
        _system.ConnectionChanged += _graph.Model.ConnectionChanged;
        _system.SecondLaunch += OnSecondLaunch;
        _ui.TrayCommandChosen += OnTrayCommand;
        _ui.SetupClosed += OnSetupClosed;
        _ui.SetupTouched += _policy.Touched;
        _policy.Settled += OnSettled;
        Controller.OpenSetup = OpenSetup;
        // The network state before the first download attempt, so a failure offline says so.
        _graph.Model.ConnectionChanged(_system.IsOffline);
        _system.Start();
        Controller.Start();

        // The Mac knows at once whether the model is on disk (isModelDownloaded) and counts a
        // missing one as downloading. Here the loader is still checking at this point, which
        // reads as "loading" and would not open the window; the cheap size check stands in.
        var setup = Controller.Setup;
        bool modelPresent = _graph.Model.Manifest.IsPresent(_graph.Model.Folder);
        if (setup.Model is SetupCheck.ModelStatus.Loading && !modelPresent)
            setup = setup with { Model = new SetupCheck.ModelStatus.Downloading(0, _graph.Model.Manifest.TotalBytes) };
        var settings = _graph.Settings;
        bool finishedBefore = settings.SetupFinished != false && modelPresent;
        // Recorded so the next launch of an unfinished first setup is a first run again, even
        // once the model is on disk.
        if (settings.SetupFinished is null && !finishedBefore) settings.SetupFinished = false;
        NoteIfComplete(setup);
        bool show = _policy.Launch(setup, finishedBefore);
        _graph.SetupSettling = _policy.Settling;
        // Subscribed after the decision: a change raised during Start is already in Setup.
        Controller.StatusChanged += OnStatusChanged;
        _ui.RefreshTray();
        if (show) ShowSetup(activate: true);
        return show;
    }

    private void OnStatusChanged()
    {
        _ui.RefreshTray();
        var setup = Controller.Setup;
        NoteIfComplete(setup);
        Act(_policy.StatusChanged(setup));
    }

    /// <summary>The settle time of a returning launch ended: the tray shows the real state, and a step still missing opens the window.</summary>
    private void OnSettled(SetupWindowPolicy.Show show)
    {
        _graph.SetupSettling = false;
        _ui.RefreshTray();
        Act(show);
    }

    private void Act(SetupWindowPolicy.Show show)
    {
        switch (show)
        {
            case SetupWindowPolicy.Show.WithoutFocus: ShowSetup(activate: false); break;
            case SetupWindowPolicy.Show.FrontIfOpen: if (SetupVisible) _ui.FrontSetupIfOpen(); break;
            case SetupWindowPolicy.Show.Close: if (SetupVisible) _ui.CloseSetup(); break;
        }
    }

    /// <summary>The first time every step is complete, it is remembered for later launches.</summary>
    private void NoteIfComplete(SetupCheck setup)
    {
        if (setup.IsComplete) _graph.Settings.SetupFinished = true;
    }

    /// <summary>Asked for by the user (menu, a clicked message, starting the app again): always shown.</summary>
    public void OpenSetup()
    {
        _policy.Requested();
        ShowSetup(activate: true);
    }

    private void ShowSetup(bool activate)
    {
        SetupVisible = true;
        // While the window is up it already shows what a failure message would say.
        _graph.Model.SetupWindowVisible = true;
        _ui.ShowSetup(activate);
    }

    private void OnSetupClosed()
    {
        // Closed by hand while something is still missing: respect that until the menu is used.
        _policy.Closed(stillNeeded: Controller.Setup.NeedsWindow);
        SetupVisible = false;
        _graph.Model.SetupWindowVisible = false;
    }

    /// <summary>Starting Cypher again goes where the user is needed: setup while something is missing, Settings otherwise.</summary>
    private void OnSecondLaunch()
    {
        if (TrayMenu.OnSecondLaunch(_graph.TrayState) == TrayCommand.FinishSetup) OpenSetup();
        else _ui.ShowSettings();
    }

    private void OnTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.FinishSetup: OpenSetup(); break;
            case TrayCommand.CopyLastDictation:
                if (Controller.LastDictation is { } text) _ui.CopyText(text);
                break;
            case TrayCommand.Settings: _ui.ShowSettings(); break;
            case TrayCommand.About: _ui.ShowAbout(); break;
            case TrayCommand.Quit: _ = QuitAsync(); break;
        }
    }

    /// <summary>
    /// Quits: a dictation in progress is finished and pasted and the user's clipboard put back
    /// (at most the controller's 4 s), then the hook and the watchers go, history and log reach
    /// the disk, and the message loop ends. A second request while this runs joins the first.
    /// </summary>
    public Task QuitAsync() => _quit ??= Quit();

    private async Task Quit()
    {
        try
        {
            if (Controller.HasWorkBeforeQuit) await Controller.FinishBeforeQuit();
        }
        finally
        {
            _policy.Stop();
            Controller.Stop();
            _system.Stop();
            Controller.WillTerminate();
            _ui.Exit();
        }
    }

    /// <summary>
    /// Windows is signing out or shutting down: nothing may wait for a transcription, but what
    /// is queued for the disk gets there. The process ends right after.
    /// </summary>
    public void SessionEnding()
    {
        Controller.Stop();
        Controller.WillTerminate();
    }
}
