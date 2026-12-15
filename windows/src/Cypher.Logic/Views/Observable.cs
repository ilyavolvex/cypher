using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace Cypher.Logic.Views;

/// <summary>Base of the view models: raises PropertyChanged so WPF bindings follow the state.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name!);
        return true;
    }

    /// <summary>Raises several names at once. An empty name tells WPF that everything changed.</summary>
    protected void Raise(params string[] names)
    {
        foreach (var name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>An ICommand over a delegate. <see cref="Refresh"/> tells bound buttons to ask CanExecute again.</summary>
public sealed class Command(Action run, Func<bool>? canRun = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canRun?.Invoke() ?? true;
    public void Execute(object? parameter)
    {
        if (CanExecute(parameter)) run();
    }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>An ICommand whose parameter is the item it acts on (a row, an option).</summary>
public sealed class Command<T>(Action<T> run) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => parameter is T;
    public void Execute(object? parameter)
    {
        if (parameter is T item) run(item);
    }
}

/// <summary>
/// A moment that ends by itself (a "Copied" label, an armed delete, a lit row), restarted when it
/// is shown again. Mac counterpart: the <c>Task.sleep</c> resets in HistoryPane and DictionaryPane.
/// </summary>
internal sealed class Moment(Interfaces.IClock clock)
{
    private CancellationTokenSource? _pending;

    public void Start(double seconds, Action end)
    {
        _pending?.Cancel();
        var cancel = _pending = new CancellationTokenSource();
        _ = Run(seconds, end, cancel.Token);
    }

    public void Cancel() => _pending?.Cancel();

    private async Task Run(double seconds, Action end, CancellationToken cancel)
    {
        try { await clock.Delay(TimeSpan.FromSeconds(seconds), cancel); }
        catch (OperationCanceledException) { return; }
        end();
    }
}
