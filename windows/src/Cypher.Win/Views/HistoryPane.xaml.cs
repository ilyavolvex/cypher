using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Cypher.Logic.Views;

namespace Cypher.Win.Views;

/// <summary>
/// The History section. Keeps the view model told whether the list has the keyboard (the
/// selected row is brighter then), takes the keyboard when a row is clicked, and brings the
/// selected row into view as the arrows move it.
/// </summary>
public partial class HistoryPane : UserControl
{
    private HistoryViewModel? _model;

    public HistoryPane()
    {
        InitializeComponent();
        List.IsKeyboardFocusWithinChanged += (_, e) => { if (_model is not null) _model.ListFocused = (bool)e.NewValue; };
        DataContextChanged += (_, e) =>
        {
            if (_model is not null) { _model.FocusList -= OnFocusList; _model.ScrollTo -= OnScrollTo; }
            _model = e.NewValue as HistoryViewModel;
            if (_model is not null) { _model.FocusList += OnFocusList; _model.ScrollTo += OnScrollTo; }
        };
    }

    private void OnFocusList() => Keyboard.Focus(List);

    private void OnScrollTo(HistoryRow row)
    {
        // A virtualized row far off screen has no container yet: scroll its index in first.
        int index = List.Items.IndexOf(row);
        if (index < 0) return;
        if (List.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container)
        {
            container.BringIntoView();
            return;
        }
        if (FindPanel(List) is VirtualizingStackPanel panel)
        {
            panel.BringIndexIntoViewPublic(index);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
                (List.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement)?.BringIntoView());
        }
    }

    private static VirtualizingStackPanel? FindPanel(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is VirtualizingStackPanel panel) return panel;
            if (FindPanel(child) is { } found) return found;
        }
        return null;
    }
}
