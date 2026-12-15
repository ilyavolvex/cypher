using System.Windows;
using System.Windows.Threading;
using Cypher.App;
using Cypher.Win.Diagnostics;
using Cypher.Win.Shell;

namespace Cypher.Win;

/// <summary>
/// The tray app. No main window: Cypher lives in the tray and shows the pill, the toast and the
/// windows on demand. Built by <see cref="Program"/>; the thread model is described there.
/// </summary>
public partial class App : Application
{
    private readonly Mode _mode;
    private readonly SingleInstance? _instance;
    private AppShell? _shell;

    /// <summary>For WPF's generated Main, which still compiles; <see cref="Program"/> is the one that runs.</summary>
    public App() : this(new Mode(RunKind.App, null), null) { }

    internal App(Mode mode, SingleInstance? instance)
    {
        _mode = mode;
        _instance = instance;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Also set in App.xaml; stated here so it never depends on the markup. A tray app must
        // not end when its last window closes; only Quit ends it.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherCrash;

        switch (_mode.Kind)
        {
            case RunKind.SelfTest: SelfTest.Start(this); return;
            case RunKind.Screenshots: Screenshots.Start(this, _mode.Folder!); return;
        }

        // Inside OnStartup the dispatcher's loop runs and SynchronizationContext.Current is set,
        // which the hook, the recorder, the overlays and the system events capture.
        var platform = new WinPlatform();
        var graph = AppGraph.Build(platform);
        var hotkeys = platform.HotkeySource!;
        var system = new WinSystemEvents(hotkeys, _instance);
        AppShell? shell = null;
        var ui = new WinUi(graph, hotkeys, () => shell!.OpenSetup());
        shell = _shell = new AppShell(graph, ui, system);

        // Points an existing start-at-login entry at this copy if the app moved. Registry only;
        // a failure must not stop the launch.
        try { ShellEnvironment.HealLoginItem(); }
        catch (System.Exception error) { Program.Crash(error, fatal: false); }

        shell.Start();
    }

    /// <summary>Windows is signing out or shutting down: queued writes reach the disk, nothing waits for a transcription.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        _shell?.SessionEnding();
    }

    /// <summary>
    /// An exception on the dispatcher: the crash file, one message, then the app ends. The tray
    /// icon goes with the dispatcher's shutdown and the hooks with the process.
    /// </summary>
    private void OnDispatcherCrash(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Program.Crash(e.Exception, fatal: true);
        Shutdown(1);
    }
}
