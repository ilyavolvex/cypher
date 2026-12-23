using Cypher.Core;
using Cypher.Logic.Tests.Paste;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

// Test list (Mac: DictionaryPane.swift):
// - empty state words; Add is off while the written field is blank (spaces count as blank)
// - add trims both fields, puts the word on top, clears the bar and asks for the written field
// - a word already there (any case) with an empty "Heard as" is not added: its row lights for
//   1.2 s, scrolls into view, and what was typed stays
// - a word already there with new "Heard as" aliases (comma separated): the new ones are
//   appended to its row and saved, the bar is cleared, the row lights and scrolls into view, the
//   written field is asked for; aliases it already has (any case) are not added twice
// - every alias already there: only the light, what was typed stays, nothing is saved
// - editing saves at once; an emptied word is never saved and comes back when the field is left
// - "Heard as" may be emptied and is saved empty; delete removes from store and list
// - long and Russian words are kept as typed
public class DictionaryViewModelTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly TempStores _stores = new();
    private readonly FakeBackend _backend = new();
    private readonly DictionaryViewModel _vm;

    public DictionaryViewModelTests() => _vm = new DictionaryViewModel(_stores.Dictionary, _backend, _clock);

    public void Dispose() => _stores.Dispose();

    [Fact]
    public void EmptyState()
    {
        Assert.True(_vm.IsEmpty);
        Assert.Equal("No words yet", _vm.EmptyTitle);
        Assert.Equal("Add the names and terms Cypher gets wrong, and they are spelled your way from then on.", _vm.EmptyMessage);
        Assert.Equal("Example: Claude Code, heard as “cloud code”.", _vm.EmptyExample);
        Assert.False(_vm.Add.CanExecute(null));
        _vm.NewWritten = "   ";
        Assert.False(_vm.Add.CanExecute(null));
    }

    [Fact]
    public void AddPutsTheWordOnTop()
    {
        int focus = 0;
        _vm.FocusWritten += () => focus++;
        _vm.NewWritten = "  GitHub ";
        _vm.NewHeard = " git hub ";
        Assert.True(_vm.Add.CanExecute(null));
        _vm.Add.Execute(null);
        _vm.NewWritten = "Claude Code";
        _vm.Add.Execute(null);

        Assert.Equal(["Claude Code", "GitHub"], _vm.Rows.Select(r => r.Written));
        Assert.Equal("git hub", _vm.Rows[1].Heard);
        Assert.Equal(["GitHub", "Claude Code"], _stores.Dictionary.Entries.Select(e => e.Written));
        Assert.Equal("", _vm.NewWritten);
        Assert.Equal("", _vm.NewHeard);
        Assert.Equal(2, focus);
        Assert.False(_vm.IsEmpty);
        Assert.Equal("dictionary", _backend.Calls[^1]);
    }

    [Fact]
    public void DuplicateLightsTheExistingRow()
    {
        _vm.NewWritten = "GitHub";
        _vm.Add.Execute(null);
        DictionaryRow? scrolled = null;
        _vm.ScrollTo += r => scrolled = r;
        _vm.NewWritten = "github";
        _vm.Add.Execute(null);

        Assert.Single(_vm.Rows);
        Assert.True(_vm.Rows[0].Flashed);
        Assert.Same(_vm.Rows[0], scrolled);
        Assert.Equal("github", _vm.NewWritten); // kept, so the user sees why nothing was added
        _clock.Advance(TimeSpan.FromSeconds(1.1));
        Assert.True(_vm.Rows[0].Flashed);
        _clock.Advance(TimeSpan.FromSeconds(0.2));
        Assert.False(_vm.Rows[0].Flashed);
    }

    [Fact]
    public void NewAliasesMergeIntoTheExistingRow()
    {
        _vm.NewWritten = "Claude Code";
        _vm.NewHeard = "cloud code";
        _vm.Add.Execute(null);
        _vm.NewWritten = "Figma";
        _vm.Add.Execute(null);
        int focus = 0;
        DictionaryRow? scrolled = null;
        _vm.FocusWritten += () => focus++;
        _vm.ScrollTo += r => scrolled = r;
        _backend.Calls.Clear();

        _vm.NewWritten = "claude code";
        _vm.NewHeard = "clot quote, Cloud Code, clot cot";
        _vm.Add.Execute(null);

        var row = _vm.Rows.Single(r => r.Written == "Claude Code");
        Assert.Equal(2, _vm.Rows.Count);
        Assert.Equal("cloud code, clot quote, clot cot", row.Heard);
        Assert.Equal("cloud code, clot quote, clot cot", _stores.Dictionary.Entries.Single(e => e.Written == "Claude Code").Heard);
        Assert.Equal(["dictionary"], _backend.Calls);
        Assert.Equal("", _vm.NewWritten);
        Assert.Equal("", _vm.NewHeard);
        Assert.True(row.Flashed);
        Assert.Same(row, scrolled);
        Assert.Equal(1, focus);
    }

    [Fact]
    public void AliasesAlreadyThereOnlyLightTheRow()
    {
        _vm.NewWritten = "Claude Code";
        _vm.NewHeard = "cloud code, clot quote";
        _vm.Add.Execute(null);
        int focus = 0;
        _vm.FocusWritten += () => focus++;
        _backend.Calls.Clear();

        _vm.NewWritten = "Claude Code";
        _vm.NewHeard = "CLOUD CODE, clot quote";
        _vm.Add.Execute(null);

        Assert.Single(_vm.Rows);
        Assert.Equal("cloud code, clot quote", _stores.Dictionary.Entries[0].Heard);
        Assert.Empty(_backend.Calls);
        Assert.True(_vm.Rows[0].Flashed);
        Assert.Equal("Claude Code", _vm.NewWritten); // kept, so the user sees why nothing was added
        Assert.Equal("CLOUD CODE, clot quote", _vm.NewHeard);
        Assert.Equal(0, focus);
    }

    [Fact]
    public void EditsSaveAndAnEmptiedWordComesBack()
    {
        _vm.NewWritten = "Hetzner";
        _vm.NewHeard = "hetsner";
        _vm.Add.Execute(null);
        var row = _vm.Rows[0];

        row.Written = "Hetzner Cloud";
        Assert.Equal("Hetzner Cloud", _stores.Dictionary.Entries[0].Written);
        Assert.Equal("Delete Hetzner Cloud", row.DeleteAutomationName);

        row.Written = "  ";
        Assert.Equal("Hetzner Cloud", _stores.Dictionary.Entries[0].Written);
        row.LeaveWritten();
        Assert.Equal("Hetzner Cloud", row.Written);

        row.Heard = "";
        Assert.Equal("", _stores.Dictionary.Entries[0].Heard);
    }

    [Fact]
    public void DeleteRemovesFromStoreAndList()
    {
        _vm.NewWritten = "Figma";
        _vm.Add.Execute(null);
        _vm.Rows[0].Delete.Execute(null);
        Assert.True(_vm.IsEmpty);
        Assert.Empty(_stores.Dictionary.Entries);
    }

    [Fact]
    public void LongAndRussianWordsAreKept()
    {
        var longWord = string.Concat(Enumerable.Repeat("Superlongcompoundname", 12));
        _vm.NewWritten = longWord;
        _vm.Add.Execute(null);
        _vm.NewWritten = "Ёлка";
        _vm.NewHeard = "ёлка палка";
        _vm.Add.Execute(null);
        Assert.Equal(["Ёлка", longWord], _vm.Rows.Select(r => r.Written));
        // Case-insensitive duplicate check works for Cyrillic too.
        _vm.NewWritten = "ёлка";
        _vm.Add.Execute(null);
        Assert.Equal(2, _vm.Rows.Count);
        Assert.True(_vm.Rows[0].Flashed);
    }

    [Fact]
    public void ExistingEntriesShowNewestFirst()
    {
        _stores.Dictionary.Add(new DictionaryEntry("ffmpeg", "eff eff em peg"));
        _stores.Dictionary.Add(new DictionaryEntry("Tailscale", "tail scale"));
        var vm = new DictionaryViewModel(_stores.Dictionary, _backend, _clock);
        Assert.Equal(["Tailscale", "ffmpeg"], vm.Rows.Select(r => r.Written));
        Assert.Equal("Without “Heard as”, Cypher only fixes the capital letters. Fill it in when Cypher keeps writing a word the same wrong way, separated by commas for several.", vm.Note);
        Assert.Equal("Heard as", vm.HeardPlaceholder);
    }
}
