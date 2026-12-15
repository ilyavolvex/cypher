using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Cypher.Logic.Views;

namespace Cypher.Win.Views;

/// <summary>
/// The first-run window. State lives in <see cref="SetupViewModel"/>; this file fades between
/// the two stages, puts the keyboard in the try field when it appears (so the first dictation
/// lands there without a click), and closes on Done.
/// </summary>
public partial class SetupWindow : Window
{
    private readonly SetupViewModel _model;
    private bool _complete;

    /// <summary>
    /// The user touched the window: a mouse button or a key went down in it, or the try field
    /// holds text. The keyboard focus is not a sign: this window moves it into the try field itself.
    /// </summary>
    public event Action? Touched;

    /// <param name="model">Built by the composition root with the same <see cref="IWindowBackend"/> as the Settings window.</param>
    public SetupWindow(SetupViewModel model)
    {
        _model = model;
        DataContext = model;
        InitializeComponent();
        Chrome.Attach(this, Frame);
        _complete = model.IsComplete;
        model.CloseRequested += Close;
        model.PropertyChanged += OnModelChanged;
        // The recorder reads a global hook: it must stop when the keyboard goes to another window.
        Deactivated += (_, _) => model.Deactivated();
        Closed += (_, _) => model.Deactivated();
        Loaded += (_, _) => { if (_complete) FocusTryField(); };
        PreviewMouseDown += (_, _) => Touched?.Invoke();
        PreviewKeyDown += (_, _) => Touched?.Invoke();
        TryField.TextChanged += (_, _) => { if (TryField.Text.Length > 0) Touched?.Invoke(); };
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model.IsComplete == _complete) return;
        _complete = _model.IsComplete;
        // The stages cross-fade (SetupView.swift:76); with animations off they simply swap.
        if (Durations.Animate)
        {
            var stage = _complete ? (UIElement)TryStage : StepsStage;
            stage.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Durations.SetupStage) { EasingFunction = Durations.EaseOut });
        }
        if (_complete) Dispatcher.BeginInvoke(FocusTryField);
    }

    private void FocusTryField() => Keyboard.Focus(TryField);

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
