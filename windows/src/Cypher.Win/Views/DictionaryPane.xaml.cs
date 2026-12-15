using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cypher.Logic.Views;

namespace Cypher.Win.Views;

/// <summary>
/// The Dictionary section. The view model says when the add field should take the keyboard
/// (after an add) and which row to bring into view (a duplicate it flashes); this does both.
/// </summary>
public partial class DictionaryPane : UserControl
{
    private DictionaryViewModel? _model;

    public DictionaryPane()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_model is not null) { _model.FocusWritten -= OnFocusWritten; _model.ScrollTo -= OnScrollTo; }
            _model = e.NewValue as DictionaryViewModel;
            if (_model is not null) { _model.FocusWritten += OnFocusWritten; _model.ScrollTo += OnScrollTo; }
        };
    }

    private void OnFocusWritten() => Keyboard.Focus(Written);

    private void OnScrollTo(DictionaryRow row)
    {
        // The rows are not virtualized (a dictionary is short), so the container exists.
        if (Rows.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement container) container.BringIntoView();
    }
}
