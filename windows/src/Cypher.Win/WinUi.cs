using System;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using Cypher.App;
using Cypher.Logic.Shell;
using Cypher.Logic.Views;
using Cypher.Win.Shell;
using Cypher.Win.Views;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Cypher.Win;

/// <summary>
/// The tray and the windows, as <see cref="AppShell"/> asks for them (Mac: the window half of
/// <c>AppDelegate</c>). Closing a window destroys it, so each Show builds a new one when the old
/// is gone: Settings over the one <see cref="SettingsViewModel"/> the app keeps (its section and
/// search survive a close, its subscriptions are made once), the first-run window over a new
/// <see cref="SetupViewModel"/> each time, as the Mac builds a new SetupView for each window.
/// </summary>
internal sealed class WinUi : IAppUi
{
    private readonly AppGraph _graph;
    private readonly WindowBackend _backend;
    private readonly TrayIcon _tray;
    private readonly string _versionLine = VersionLine();
    private SettingsViewModel? _settingsModel;
    private SettingsWindow? _settings;
    private SetupWindow? _setup;
    private AboutWindow? _about;

    /// <param name="openSetup">The shell's OpenSetup, for the windows' own "Finish Setup" buttons.</param>
    public WinUi(AppGraph graph, Input.HotkeySource hotkeys, Action openSetup)
    {
        _graph = graph;
        _backend = new WindowBackend(graph.Controller, graph.Model, hotkeys, openSetup, () => ShowSettings(Pane.General));
        _tray = new TrayIcon(() => graph.TrayState);
        _tray.CommandChosen += command => TrayCommandChosen?.Invoke(command);
    }

    public event Action? SetupClosed;
    public event Action? SetupTouched;
    public event Action<TrayCommand>? TrayCommandChosen;

    public void ShowSetup(bool activate)
    {
        if (_setup is null)
        {
            var window = new SetupWindow(new SetupViewModel(_backend, _graph.Settings, _graph.Clock));
            window.Closed += (_, _) =>
            {
                _setup = null;
                SetupClosed?.Invoke();
            };
            window.Touched += () => SetupTouched?.Invoke();
            _setup = window;
        }
        if (activate)
        {
            _setup.ShowActivated = true;
            _setup.Show();
            _setup.Activate();
        }
        else if (!_setup.IsVisible)
        {
            // Must be set before Show: a window that appears by itself must not take the
            // keyboard from the app the user is typing in (Mac: orderFrontRegardless).
            _setup.ShowActivated = false;
            _setup.Show();
        }
        else FrontSetupIfOpen();
    }

    /// <summary>Above the other windows without taking the keyboard (SWP_NOACTIVATE).</summary>
    public void FrontSetupIfOpen()
    {
        if (_setup is not { IsVisible: true } window) return;
        var hwnd = new HWND(new WindowInteropHelper(window).Handle);
        PInvoke.SetWindowPos(hwnd, HWND.Null, // HWND_TOP is 0
                             0, 0, 0, 0,
                             SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    public void CloseSetup() => _setup?.Close();

    public void ShowSettings(Pane? pane = null)
    {
        _settingsModel ??= new SettingsViewModel(_backend, _graph.Settings, _graph.Dictionary, _graph.History, _graph.Clock,
                                                 _versionLine, WinPlatform.ReadTimePattern());
        if (_settings is null)
        {
            _settings = new SettingsWindow(_settingsModel);
            _settings.Closed += (_, _) => _settings = null;
            // A new window opens on General unless asked for a section, as on the Mac.
            pane ??= Pane.General;
        }
        _settings.Show(pane ?? _settingsModel.Pane);
    }

    public void ShowAbout()
    {
        if (_about is null)
        {
            _about = new AboutWindow(_versionLine);
            _about.Closed += (_, _) => _about = null;
        }
        _about.Show();
        _about.Activate();
    }

    public void RefreshTray() => _tray.Refresh();

    /// <summary>Copy Last Dictation: the same clipboard write as History's Copy, kept out of Win+V history and the cloud clipboard.</summary>
    public void CopyText(string text) => _backend.CopyText(text);

    public void Exit()
    {
        _tray.Dispose();
        Application.Current.Shutdown();
    }

    /// <summary>"Version 1.0.0", from the version the csproj stamps into the exe (Mac: <c>AppInfo.versionLine</c>).</summary>
    internal static string VersionLine()
    {
        var version = typeof(WinUi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? typeof(WinUi).Assembly.GetName().Version?.ToString(3) ?? "";
        return version.Length == 0 ? "" : "Version " + version;
    }
}
