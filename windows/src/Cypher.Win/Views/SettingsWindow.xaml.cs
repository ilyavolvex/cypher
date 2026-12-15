using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Cypher.Logic.Views;

namespace Cypher.Win.Views;

/// <summary>
/// The Settings window. All state lives in <see cref="SettingsViewModel"/>; this file is the
/// window's chrome only: caption buttons, focus on show, the confirmation's focus, screen reader
/// announcements, and telling the model when the window gains or loses the keyboard.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _model;

    /// <param name="model">Built by the composition root with the stores and an <see cref="IWindowBackend"/> (see <see cref="WindowBackend"/>).</param>
    public SettingsWindow(SettingsViewModel model)
    {
        _model = model;
        DataContext = model;
        InitializeComponent();
        Chrome.Attach(this, Frame);
        // The recorder hears keys through a global hook, so it must stop the moment the window is
        // left (Mac: didResignKey); open lists close with it.
        Deactivated += (_, _) => model.Deactivated();
        Activated += (_, _) => model.Activated();
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            MaximizeGlyph.Data = max ? WindowGeometry.CaptionRestore : WindowGeometry.CaptionMaximize;
            AutomationPropertiesName(MaximizeButton, max ? "Restore" : "Maximize");
        };
        model.General.Recorder.Announcement += Announce;
        model.History.Announcement += Announce;
        model.PropertyChanged += OnModelChanged;
        // The app keeps one view model across windows: a closed window lets go of it, or every
        // Settings window ever opened would stay alive and keep reacting to it.
        Closed += (_, _) =>
        {
            model.General.Recorder.Announcement -= Announce;
            model.History.Announcement -= Announce;
            model.PropertyChanged -= OnModelChanged;
        };
    }

    /// <summary>Shows the window on a section and brings it forward. Opens with nothing focused, as on the Mac.</summary>
    public void Show(Pane pane)
    {
        _model.Pane = pane;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private void Announce(string text) => Chrome.Announce(this, text);

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The confirmation takes the keyboard on its white button, which Enter and Escape press.
        if (e.PropertyName == nameof(SettingsViewModel.ConfirmClear) && _model.ConfirmClear)
            Dispatcher.BeginInvoke(() => Keyboard.Focus(CancelButton));
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximize(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private void OnClose(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private static void AutomationPropertiesName(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);
}
