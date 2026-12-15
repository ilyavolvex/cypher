using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Cypher.Win.Packaging;
using Cypher.Win.Shell;
using global::Windows.Win32;

namespace Cypher.Win;

// Thread model
// ------------
// One thread runs the app: this STA thread, which becomes the WPF dispatcher. The controller,
// the model loader, the stores, every window, the tray and the shell live on it, and every
// event they raise arrives on it. Nothing locks, because nothing else touches them.
//
// Other threads only post to it: the keyboard hook and the activity watch (mouse buttons,
// foreground switches) run their own message loops; WASAPI capture runs on its own thread;
// the network and power notifications and the second-launch signal come from the thread pool.
// Each captures the dispatcher's SynchronizationContext when built, which is why the graph is
// built inside App.OnStartup (the message loop is running) and never here in Main.
//
// The engine runs model loads and decodes on the thread pool, one at a time (EngineTranscriber's
// semaphore; ONNX Runtime sessions are not shared between calls). Awaiting it returns to the
// dispatcher, so the controller sees the result on its own thread.
//
// Settings opened during a dictation: the window is built on the same thread, between hook
// posts, so it can never interleave with a key down; the dictation keeps running, the pill
// stays, and Settings reads the controller's state as it is. A hotkey change applies at the
// next key down (HotkeySource swaps the shortcut, the hook stays installed).
//
// Crashes: an exception on any thread (AppDomain.UnhandledException), on the dispatcher
// (App.DispatcherUnhandledException) or in a task nobody awaited (UnobservedTaskException)
// writes crash-<time>.txt in %LOCALAPPDATA%\Cypher Data. The first two end the app with one
// plain message naming that file, never a silent exit; an unobserved task only writes the file,
// because .NET keeps running after it and so does Cypher.
//
// Quit (tray Quit, Windows signing out): a take in progress is finished and pasted first, then
// the controller stops, the hooks are released, the tray icon is removed and the dispatcher
// shuts down (AppShell.QuitAsync, WinUi.Exit). ShutdownMode is OnExplicitShutdown: closing the
// last window never ends a tray app.

/// <summary>The entry point. Order matters; each step says why it is where it is.</summary>
internal static class Program
{
    private static int _crashShown;

    [STAThread]
    private static int Main(string[] args)
    {
        // The crash handlers first: subscribing does no work (no window, no file, no instance
        // claim), so Velopack still runs before anything real happens, and a crash inside its
        // hooks leaves a report too.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Crash(e.ExceptionObject as Exception, fatal: true);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Crash(e.Exception, fatal: false);
            e.SetObserved();
        };

        // Velopack's install, update and uninstall hooks end the process themselves; they must
        // run before anything opens a window, claims the instance or takes a hook.
        try { Installer.Run(); }
        catch (Exception e)
        {
            // No dialog: Setup.exe or Update.exe may be waiting on this process. A hook run
            // (--veloapp-install and the like) ends here; a normal launch goes on without the
            // installer integration, which only costs Velopack's bookkeeping.
            Crash(e, fatal: false);
            if (Array.Exists(args, a => a.StartsWith("--veloapp-", StringComparison.OrdinalIgnoreCase))) return 1;
        }

        var mode = Mode.Parse(args);

        // The taskbar and toasts group Cypher under its own identity, not the exe path. A
        // failure here costs only that grouping, never the launch.
        try { ShellEnvironment.ApplyAppUserModelId(); }
        catch (Exception e) { Crash(e, fatal: false); }

        SingleInstance? instance = null;
        if (mode.Kind == RunKind.App)
        {
            // If this is a second launch, Claim signals the running Cypher, which then opens a
            // window. Windows lets a background process take the foreground only when the
            // foreground process allows it, and this one is in front (the user just started it),
            // so it allows it before signalling. In a first launch the call does nothing harmful.
            PInvoke.AllowSetForegroundWindow(unchecked((uint)-1));
            instance = SingleInstance.Claim();
            if (instance is null) return 0;
        }

        var app = new App(mode, instance);
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>
    /// Writes the crash file and, for a fatal one, shows one message. Never throws: it runs
    /// inside the runtime's last-chance handlers.
    /// </summary>
    internal static void Crash(Exception? error, bool fatal)
    {
        // A self-test in progress gets the crash in its own report too, before anything else can fail.
        Diagnostics.SelfTest.NoteCrash(error, fatal);
        string? path = null;
        try
        {
            var folder = ShellEnvironment.Data.LocalFolder;
            Directory.CreateDirectory(folder);
            path = Path.Join(folder, $"crash-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.txt");
            File.AppendAllText(path,
                $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz} {(fatal ? "crash" : "unobserved task exception")}\r\n" +
                $"{WinUi.VersionLine()}, {Environment.OSVersion}, {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\r\n" +
                $"{error}\r\n\r\n");
        }
        catch { path = null; }
        if (!fatal || Interlocked.Exchange(ref _crashShown, 1) == 1) return;
        try
        {
            MessageBox.Show(path is null
                    ? "Cypher hit an error and has to close."
                    : $"Cypher hit an error and has to close.\n\nA report was saved to:\n{path}",
                "Cypher", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}

internal enum RunKind { App, SelfTest, Screenshots }

/// <summary>
/// The command line. Two flags for diagnosis, shown nowhere in the app: <c>--self-test</c> and
/// <c>--screenshots &lt;folder&gt;</c>. Anything else (Velopack's flags never reach here, a stray
/// argument from a shortcut) starts the app normally.
/// </summary>
internal sealed record Mode(RunKind Kind, string? Folder)
{
    public static Mode Parse(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase)) return new(RunKind.SelfTest, null);
            if (string.Equals(args[i], "--screenshots", StringComparison.OrdinalIgnoreCase))
                return new(RunKind.Screenshots, Path.GetFullPath(i + 1 < args.Length ? args[i + 1] : "cypher-screenshots"));
        }
        return new(RunKind.App, null);
    }
}
