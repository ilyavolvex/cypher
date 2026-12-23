using System.Collections.ObjectModel;
using Cypher.Core;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Views;

/// <summary>
/// Words and names to spell a certain way. Mac counterpart: <c>DictionaryPane.swift</c>. A new
/// word is typed in the bar at the top and added with Enter; rows edit in place; hover or the
/// context menu deletes. A word already in the list is not added twice: a new "Heard as" is
/// added to its row, and the row lights up.
/// </summary>
public sealed class DictionaryViewModel : Observable
{
    private readonly DictionaryStore _store;
    private readonly IWindowBackend _backend;
    private readonly Moment _flash;
    private string _newWritten = "";
    private string _newHeard = "";
    private bool _listScrolled;

    public DictionaryViewModel(DictionaryStore store, IWindowBackend backend, IClock clock)
    {
        _store = store;
        _backend = backend;
        _flash = new Moment(clock);
        // Newest first: the word just added is the one the user looks for (DictionaryPane.swift:66).
        Rows = new ObservableCollection<DictionaryRow>(store.Entries.Reverse().Select(NewRow));
        Add = new Command(AddWord, () => NewWritten.Trim().Length > 0);
        Rows.CollectionChanged += (_, _) =>
        {
            for (int i = 0; i < Rows.Count; i++) Rows[i].IsFirst = i == 0;
            Raise(nameof(IsEmpty));
        };
        for (int i = 0; i < Rows.Count; i++) Rows[i].IsFirst = i == 0;
    }

    public ObservableCollection<DictionaryRow> Rows { get; }
    public bool IsEmpty => Rows.Count == 0;

    public string WrittenPlaceholder => "Written as";
    // Not "(optional)" as on the Mac: there a word without "Heard as" is also boosted in
    // recognition, here it only gets its capital letters fixed, so the field is the useful part.
    public string HeardPlaceholder => "Heard as";
    public string AddTitle => "Add";
    public string WrittenColumn => "Written as";
    public string HeardColumn => "Heard as";
    public string EmptyTitle => "No words yet";
    public string EmptyMessage => "Add the names and terms Cypher gets wrong, and they are spelled your way from then on.";
    public string EmptyExample => "Example: Claude Code, heard as “cloud code”.";
    /// <summary>
    /// What the second column is for, said once under the table (DictionaryPane.swift:89). Says
    /// what an entry without it does on Windows: no word boosting, only the capitals are fixed.
    /// </summary>
    public string Note => "Without “Heard as”, Cypher only fixes the capital letters. Fill it in when Cypher keeps writing a word the same wrong way, separated by commas for several.";

    public Command Add { get; }

    /// <summary>The written field should take the keyboard (after an add, ready for the next word).</summary>
    public event Action? FocusWritten;
    /// <summary>This row should be scrolled into view (the word the user tried to add again).</summary>
    public event Action<DictionaryRow>? ScrollTo;

    public string NewWritten
    {
        get => _newWritten;
        set { if (Set(ref _newWritten, value)) Add.Refresh(); }
    }

    public string NewHeard
    {
        get => _newHeard;
        set => Set(ref _newHeard, value);
    }

    /// <summary>The list has scrolled under the add bar, which then gets a rule along its lower edge. Set by the view.</summary>
    public bool ListScrolled
    {
        get => _listScrolled;
        set => Set(ref _listScrolled, value);
    }

    private void AddWord()
    {
        var written = NewWritten.Trim();
        if (written.Length == 0) return;
        // The same word twice would only make two rows fight over one spelling. New "Heard as"
        // aliases go into the row that is there; with nothing new, that row is shown and what was
        // typed is kept, so the user sees why nothing was added.
        if (Rows.FirstOrDefault(r => string.Equals(r.Stored.Written, written, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            if (existing.Stored.AddingAliases(NewHeard) is not { } merged)
            {
                Flash(existing);
                return;
            }
            existing.Merge(merged);
            NewWritten = "";
            NewHeard = "";
            Flash(existing);
            FocusWritten?.Invoke();
            return;
        }
        var entry = new DictionaryEntry(written, NewHeard.Trim());
        _store.Add(entry);
        _backend.DictionaryChanged();
        Rows.Insert(0, NewRow(entry));
        NewWritten = "";
        NewHeard = "";
        FocusWritten?.Invoke();
    }

    private void Flash(DictionaryRow row)
    {
        foreach (var other in Rows) other.Flashed = false;
        row.Flashed = true;
        ScrollTo?.Invoke(row);
        _flash.Start(Motion.DictionaryFlash, () => row.Flashed = false);
    }

    private DictionaryRow NewRow(DictionaryEntry entry) => new(entry, Update, Delete);

    private void Update(DictionaryEntry entry)
    {
        _store.Update(entry);
        _backend.DictionaryChanged();
    }

    private void Delete(DictionaryRow row)
    {
        _store.Delete(row.Stored.Id);
        _backend.DictionaryChanged();
        Rows.Remove(row);
    }
}

/// <summary>
/// One word, edited in place (DictionaryPane.swift:135-201). Every change is saved at once,
/// except an emptied word: it is never saved, and when the field is left the stored spelling
/// comes back, so the row never goes on looking empty.
/// </summary>
public sealed class DictionaryRow : Observable
{
    private readonly Action<DictionaryEntry> _update;
    private string _written;
    private string _heard;
    private bool _flashed;
    private bool _isFirst;

    internal DictionaryRow(DictionaryEntry entry, Action<DictionaryEntry> update, Action<DictionaryRow> delete)
    {
        Stored = entry;
        _update = update;
        _written = entry.Written;
        _heard = entry.Heard;
        Delete = new Command(() => delete(this));
    }

    /// <summary>The entry as it is saved.</summary>
    public DictionaryEntry Stored { get; private set; }

    public string Written
    {
        get => _written;
        set { if (Set(ref _written, value)) Save(); }
    }

    public string Heard
    {
        get => _heard;
        set { if (Set(ref _heard, value)) Save(); }
    }

    /// <summary>Lit for a moment: the user tried to add this word again.</summary>
    public bool Flashed
    {
        get => _flashed;
        set => Set(ref _flashed, value);
    }

    /// <summary>The top row has no rule above it.</summary>
    public bool IsFirst
    {
        get => _isFirst;
        internal set => Set(ref _isFirst, value);
    }

    public Command Delete { get; }
    public Command LeaveWrittenCommand => new(LeaveWritten);
    public string DeleteTitle => "Delete";
    public string DeleteAutomationName => $"Delete {Stored.Written}";
    public string WrittenAutomationName => "Written as";
    public string HeardAutomationName => $"Heard as, for {Stored.Written}";

    /// <summary>
    /// The add bar appended aliases to this word (DictionaryViewModel.AddWord): saved and shown
    /// at once, whatever is half typed in the row's own written field.
    /// </summary>
    internal void Merge(DictionaryEntry entry)
    {
        Stored = entry;
        _update(entry);
        Set(ref _heard, entry.Heard, nameof(Heard));
    }

    /// <summary>The written field lost the keyboard.</summary>
    public void LeaveWritten()
    {
        if (_written.Trim().Length == 0) Written = Stored.Written;
    }

    private void Save()
    {
        var w = _written.Trim();
        if (w.Length == 0) return; // an emptied word keeps its last spelling
        var entry = Stored with { Written = w, Heard = _heard.Trim() };
        if (entry == Stored) return;
        Stored = entry;
        _update(entry);
        Raise(nameof(DeleteAutomationName), nameof(HeardAutomationName));
    }
}
