using System.Collections.ObjectModel;
using System.Globalization;
using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Views;

/// <summary>
/// Past dictations grouped by day, newest first. Mac counterpart: <c>HistoryPane.swift</c>.
/// The search field sits in the window's header; the one destructive action lives quietly in
/// the footer and always asks first. Arrow keys move the selection, Enter or Space opens a long
/// one in full, Ctrl+C copies it and Delete removes it.
/// </summary>
/// <remarks>
/// The list is flat (a day title, then that day's rows) so WPF can virtualize it: 500 rows cost
/// what fits on screen. Each row knows whether it opens or closes its day's card.
/// </remarks>
public sealed class HistoryViewModel : Observable
{
    private readonly HistoryStore _store;
    private readonly IWindowBackend _backend;
    private readonly IClock _clock;
    private readonly TimeZoneInfo _zone;
    private readonly string _timePattern;
    private readonly Func<Shortcut> _hotkey;
    private readonly Moment _copiedReset;
    private readonly Moment _armedReset;
    private string _query = "";
    private bool _listFocused;
    private Guid? _selection;
    private Guid? _copied;
    private Guid? _armed;
    private readonly HashSet<Guid> _expanded = [];
    private readonly HashSet<Guid> _overflowing = [];
    private List<HistoryRow> _rows = [];
    /// <summary>The store as it was at the last rebuild, to skip rebuilding when nothing changed.</summary>
    private (int Count, Guid? First) _seen;

    /// <param name="timePattern">The user's short time format as a .NET pattern ("HH:mm", "h:mm tt"), read from Windows by the caller.</param>
    /// <param name="requestClear">Shows the Clear History confirmation, which belongs to the window.</param>
    public HistoryViewModel(HistoryStore store, IWindowBackend backend, IClock clock, Func<Shortcut> hotkey,
                            string timePattern, Action requestClear, TimeZoneInfo? zone = null)
    {
        _store = store;
        _backend = backend;
        _clock = clock;
        _hotkey = hotkey;
        _timePattern = timePattern;
        _zone = zone ?? TimeZoneInfo.Local;
        _copiedReset = new Moment(clock);
        _armedReset = new Moment(clock);
        Clear = new Command(requestClear);
        MoveUp = new Command(() => Move(-1));
        MoveDown = new Command(() => Move(1));
        ToggleSelectedCommand = new Command(() => ToggleSelected());
        CopySelectedCommand = new Command(() => CopySelected());
        DeleteSelectedCommand = new Command(() => DeleteSelected());
        ClearQuery = new Command(() => Query = "");
        Rebuild();
    }

    /// <summary>Day titles and rows, in order: <see cref="HistoryDay"/> and <see cref="HistoryRow"/>.</summary>
    public ObservableCollection<object> Entries { get; } = [];
    public IReadOnlyList<HistoryRow> Rows => _rows;

    public string SearchPlaceholder => "Search";
    public string ClearSearchName => "Clear search";

    /// <summary>The search text. It lives as long as the window, as the Mac keeps it in the window's view.</summary>
    public string Query
    {
        get => _query;
        set { if (Set(ref _query, value)) Rebuild(); }
    }

    public bool HasQuery => _query.Length > 0;

    public bool ShowsNoHistory => _store.Items.Count == 0;
    public bool ShowsNoResults => _store.Items.Count > 0 && _rows.Count == 0;
    public bool ShowsList => _rows.Count > 0;
    public bool ShowsFooter => _store.Items.Count > 0;

    public string NoHistoryTitle => "No History";
    public string NoHistoryMessage => $"Hold {_hotkey().Name} and speak. Everything you dictate is kept here.";
    public string NoResultsTitle => "No Results";
    public string NoResultsMessage => $"Nothing in your history matches “{_query.Trim()}”.";

    /// <summary>"10 dictations", or while searching "3 of 10 dictations" (HistoryPane.swift:212-216).</summary>
    public string CountLabel
    {
        get
        {
            int total = _store.Items.Count;
            var noun = total == 1 ? "dictation" : "dictations";
            return _query.Length == 0 ? $"{total} {noun}" : $"{_rows.Count} of {total} {noun}";
        }
    }

    public string ClearTitle => "Clear History…";
    public Command Clear { get; }

    // The list's keys, bound by the view: arrows, Enter and Space, Ctrl+C, Delete; Escape in the search field clears it.
    public Command MoveUp { get; }
    public Command MoveDown { get; }
    public Command ToggleSelectedCommand { get; }
    public Command CopySelectedCommand { get; }
    public Command DeleteSelectedCommand { get; }
    public Command ClearQuery { get; }

    /// <summary>The widest time this clock format writes, so every time and text start on the same two lines (HistoryPane.swift:264-269).</summary>
    public string TimeSample => new DateTime(2000, 1, 1, 22, 0, 0).ToString(_timePattern, CultureInfo.InvariantCulture);

    /// <summary>A row should be scrolled into view (arrow keys).</summary>
    public event Action<HistoryRow>? ScrollTo;
    /// <summary>A click on a row gives the list the keyboard, as on the Mac.</summary>
    public event Action? FocusList;
    /// <summary>A line a screen reader should read out ("Copied").</summary>
    public event Action<string>? Announcement;

    /// <summary>The list has the keyboard: the selected row is a step brighter, and Tab onto it selects the first row.</summary>
    public bool ListFocused
    {
        get => _listFocused;
        set
        {
            if (!Set(ref _listFocused, value)) return;
            if (value && _selection is null && _rows.Count > 0) _selection = _rows[0].Item.Id;
            UpdateRows();
        }
    }

    public HistoryRow? Selected => _rows.FirstOrDefault(r => r.Item.Id == _selection);

    /// <summary>Reads the store again when it changed (a new dictation, a clear). Cheap when nothing changed.</summary>
    public void Reload()
    {
        var items = _store.Items;
        if ((items.Count, items.Count > 0 ? items[0].Id : (Guid?)null) == _seen) return;
        Rebuild();
    }

    // Keyboard (HistoryPane.swift:113-136, 183-195)

    /// <summary>Arrow keys: one row up or down, into view. With nothing selected, the first row.</summary>
    public void Move(int by)
    {
        if (_rows.Count == 0) return;
        int index = _rows.FindIndex(r => r.Item.Id == _selection);
        int next = index < 0 ? 0 : Math.Clamp(index + by, 0, _rows.Count - 1);
        _armed = null;
        _selection = _rows[next].Item.Id;
        UpdateRows();
        ScrollTo?.Invoke(_rows[next]);
    }

    /// <summary>Enter or Space opens or closes the selected row.</summary>
    public bool ToggleSelected()
    {
        if (Selected is not { } row) return false;
        ToggleExpanded(row);
        return true;
    }

    public bool CopySelected()
    {
        if (Selected is not { } row) return false;
        Copy(row);
        return true;
    }

    /// <summary>The Delete key is deliberate, unlike a click that may have slipped: no second press. The selection moves to the neighbour.</summary>
    public bool DeleteSelected()
    {
        if (Selected is not { } row) return false;
        Remove(row.Item.Id, movingSelection: true);
        return true;
    }

    // Row actions

    /// <summary>A click selects the row; on a long dictation it also opens or closes the full text.</summary>
    internal void Tap(HistoryRow row)
    {
        _selection = row.Item.Id;
        FocusList?.Invoke();
        if (_armed != row.Item.Id) _armed = null;
        if (row.CanExpand) ToggleExpanded(row);
        else UpdateRows();
    }

    internal void ToggleExpanded(HistoryRow row)
    {
        if (!_expanded.Remove(row.Item.Id)) _expanded.Add(row.Item.Id);
        UpdateRows();
    }

    /// <summary>Copies, and the row says "Copied" where its actions were, for a moment.</summary>
    internal void Copy(HistoryRow row)
    {
        _backend.CopyText(row.Item.Text);
        _armed = null;
        _copied = row.Item.Id;
        UpdateRows();
        _copiedReset.Start(Motion.HistoryCopied, () => { _copied = null; UpdateRows(); });
        Announcement?.Invoke("Copied");
    }

    /// <summary>
    /// The row's delete button. The first press turns it into "Delete?" for a few seconds; the
    /// second removes. A dictation cannot be brought back, so one slip must not remove it.
    /// </summary>
    internal void PressDelete(HistoryRow row)
    {
        if (_armed == row.Item.Id)
        {
            Remove(row.Item.Id, movingSelection: false);
            return;
        }
        _armed = row.Item.Id;
        UpdateRows();
        _armedReset.Start(Motion.HistoryArmed, () => { _armed = null; UpdateRows(); });
    }

    /// <summary>The context menu's Delete, a choice already made on purpose.</summary>
    internal void DeleteNow(HistoryRow row) => Remove(row.Item.Id, movingSelection: false);

    internal void SetOverflowing(HistoryRow row, bool overflowing)
    {
        if (overflowing ? !_overflowing.Add(row.Item.Id) : !_overflowing.Remove(row.Item.Id)) return;
        row.Update();
    }

    internal bool IsSelected(Guid id) => _selection == id;
    internal bool IsExpanded(Guid id) => _expanded.Contains(id);
    internal bool IsCopied(Guid id) => _copied == id;
    internal bool IsArmed(Guid id) => _armed == id;
    internal bool IsOverflowing(Guid id) => _overflowing.Contains(id);

    private void Remove(Guid id, bool movingSelection)
    {
        if (_selection == id)
        {
            int index = _rows.FindIndex(r => r.Item.Id == id);
            _selection = movingSelection && index >= 0 && _rows.Count > 1
                ? _rows[index + 1 < _rows.Count ? index + 1 : index - 1].Item.Id
                : null;
        }
        if (_armed == id) _armed = null;
        _expanded.Remove(id);
        _store.Delete(id);
        Rebuild();
    }

    private void Rebuild()
    {
        var items = _store.Search(_query);
        var today = Today();
        var byId = _rows.ToDictionary(r => r.Item.Id);
        var rows = new List<HistoryRow>();
        Entries.Clear();
        DateTime? day = null;
        HistoryRow? previous = null;
        foreach (var item in items)
        {
            var local = TimeZoneInfo.ConvertTime(item.Date, _zone);
            var itemDay = local.Date;
            bool opens = itemDay != day;
            if (opens)
            {
                if (previous is not null) previous.IsLastInDay = true;
                Entries.Add(new HistoryDay(DayTitle(itemDay, today), First: day is null));
                day = itemDay;
            }
            // Row objects are kept across rebuilds, so WPF keeps their containers and focus.
            var row = byId.TryGetValue(item.Id, out var kept) ? kept : new HistoryRow(this, item, local.ToString(_timePattern, CultureInfo.InvariantCulture));
            row.IsFirstInDay = opens;
            row.IsLastInDay = false;
            row.IsLastInList = false;
            rows.Add(row);
            Entries.Add(row);
            previous = row;
        }
        if (previous is not null) previous.IsLastInDay = previous.IsLastInList = true;
        _rows = rows;
        if (_selection is { } s && rows.All(r => r.Item.Id != s)) _selection = null;
        var all = _store.Items;
        _seen = (all.Count, all.Count > 0 ? all[0].Id : null);
        UpdateRows();
        Raise(nameof(Rows), nameof(HasQuery), nameof(ShowsNoHistory), nameof(ShowsNoResults), nameof(ShowsList),
              nameof(ShowsFooter), nameof(CountLabel), nameof(NoResultsMessage), nameof(NoHistoryMessage));
    }

    private void UpdateRows()
    {
        foreach (var row in _rows) row.Update();
        Raise(nameof(Selected));
    }

    private DateTime Today() => TimeZoneInfo.ConvertTime(_clock.WallNow, _zone).Date;

    /// <summary>
    /// "Today", "Yesterday", then the weekday and date this year, or the date with its year
    /// (HistoryPane.swift:228-234). The Mac formats in the user's locale; the Windows app runs
    /// with invariant globalization and writes English names, like the rest of its interface.
    /// </summary>
    public static string DayTitle(DateTime day, DateTime today)
    {
        if (day == today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        return day.ToString(day.Year == today.Year ? "dddd d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture);
    }
}

/// <summary>A day's title above its card.</summary>
public sealed record HistoryDay(string Title, bool First);

/// <summary>
/// One dictation: its time, its text, and on the right its two actions, which show under the
/// pointer and on the selected row (HistoryPane.swift:239-370). Text longer than four lines is
/// cut and opens on a click; the view measures that and reports it through <see cref="Overflows"/>.
/// </summary>
public sealed class HistoryRow : Observable
{
    private readonly HistoryViewModel _owner;

    internal HistoryRow(HistoryViewModel owner, HistoryItem item, string time)
    {
        _owner = owner;
        Item = item;
        Time = time;
        Tap = new Command(() => owner.Tap(this));
        Copy = new Command(() => owner.Copy(this));
        Delete = new Command(() => owner.PressDelete(this));
        DeleteNow = new Command(() => owner.DeleteNow(this));
        ToggleExpanded = new Command(() => owner.ToggleExpanded(this), () => CanExpand);
    }

    public HistoryItem Item { get; }
    public string Time { get; }
    public string Text => Item.Text;

    /// <summary>The row opens its day's card (rounded top, no rule above).</summary>
    public bool IsFirstInDay { get; internal set; }
    /// <summary>The row closes its day's card (rounded bottom).</summary>
    public bool IsLastInDay { get; internal set; }
    /// <summary>The list's last row, which carries the list's bottom padding (WPF's virtualizing panel has none of its own).</summary>
    public bool IsLastInList { get; internal set; }

    public bool Selected => _owner.IsSelected(Item.Id);
    /// <summary>Selected while the list has the keyboard: a step brighter.</summary>
    public bool SelectedWithKeyboard => Selected && _owner.ListFocused;
    public bool Expanded => _owner.IsExpanded(Item.Id);
    public bool Copied => _owner.IsCopied(Item.Id);
    public bool Armed => _owner.IsArmed(Item.Id);
    public bool ShowsButtons => !Copied && !Armed;

    /// <summary>The text has more lines than are shown. Set by the view after measuring.</summary>
    public bool Overflows
    {
        get => _owner.IsOverflowing(Item.Id);
        set => _owner.SetOverflowing(this, value);
    }

    public bool CanExpand => Expanded || Overflows;
    public int LineLimit => Expanded ? 0 : HistoryMetrics.CollapsedLines;
    public string ShowAllText => Expanded ? "Show less" : "Show all";
    /// <summary>The context menu item (title case, as menu items are).</summary>
    public string ShowAllMenuText => Expanded ? "Show Less" : "Show All";
    /// <summary>The actions stay visible without the pointer: selected, just copied, or asking to confirm.</summary>
    public bool ActionsPinned => Selected || Copied || Armed;

    public Command Tap { get; }
    public Command Copy { get; }
    public Command Delete { get; }
    public Command DeleteNow { get; }
    public Command ToggleExpanded { get; }

    public string CopyTitle => "Copy";
    public string DeleteTitle => "Delete";
    public string CopiedText => "Copied";
    public string ConfirmText => "Delete?";
    /// <summary>The first 60 characters (Swift's <c>prefix(60)</c> counts whole characters, so no emoji is cut in half).</summary>
    private string Label
    {
        get
        {
            var info = new StringInfo(Item.Text);
            return info.LengthInTextElements > 60 ? info.SubstringByTextElements(0, 60) : Item.Text;
        }
    }
    public string CopyAutomationName => $"Copy: {Label}";
    public string DeleteAutomationName => $"Delete: {Label}";
    public string ConfirmAutomationName => $"Confirm delete: {Label}";
    public string AutomationName => $"{Time}, {Item.Text}";

    internal void Update()
    {
        Raise(nameof(Selected), nameof(SelectedWithKeyboard), nameof(Expanded), nameof(Copied), nameof(Armed), nameof(ShowsButtons),
              nameof(Overflows), nameof(CanExpand), nameof(LineLimit), nameof(ShowAllText), nameof(ShowAllMenuText), nameof(ActionsPinned),
              nameof(IsFirstInDay), nameof(IsLastInDay), nameof(IsLastInList));
        ToggleExpanded.Refresh();
    }
}
