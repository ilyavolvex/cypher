// Ported from dictation-own/Tests/DictationCoreTests/HistoryStoreTests.swift, case for case.
// Test list, written before the code (Mac):
// - a new store on a missing file is empty
// - added items come back newest first
// - blank text is not saved
// - items survive a reload from disk
// - delete removes exactly one item
// - clear removes everything, also on disk
// - search is case-insensitive and empty search returns everything
// - a corrupt file does not crash and starts empty
// - writes happen in the background; WaitForWrites makes them visible on disk
// - the dictionary store keeps entries in insertion order and persists edits

namespace Cypher.Core.Tests;

public class HistoryStoreTests
{
    internal static string TempFile() =>
        Path.Combine(Path.GetTempPath(), "dictation-tests-" + Guid.NewGuid().ToString().ToUpperInvariant(), "history.json");

    private static DateTimeOffset At(double seconds) => DateTimeOffset.UnixEpoch.AddSeconds(seconds);

    [Fact]
    public void EmptyOnMissingFile() => Assert.Empty(new HistoryStore(TempFile()).Items);

    [Fact]
    public void NewestFirst()
    {
        var store = new HistoryStore(TempFile());
        store.Add("first", At(1));
        store.Add("second", At(2));
        Assert.Equal(["second", "first"], store.Items.Select(i => i.Text));
    }

    [Fact]
    public void BlankTextNotSaved()
    {
        var store = new HistoryStore(TempFile());
        store.Add("   \n");
        Assert.Empty(store.Items);
    }

    [Fact]
    public void SurvivesReload()
    {
        var path = TempFile();
        var store = new HistoryStore(path);
        store.Add("hello", At(10));
        store.Add("world", At(20));
        store.WaitForWrites();
        var reloaded = new HistoryStore(path);
        Assert.Equal(["world", "hello"], reloaded.Items.Select(i => i.Text));
        Assert.Equal(At(20), reloaded.Items[0].Date);
    }

    [Fact]
    public void DeleteRemovesOne()
    {
        var path = TempFile();
        var store = new HistoryStore(path);
        store.Add("a"); store.Add("b"); store.Add("c");
        var b = store.Items.First(i => i.Text == "b");
        store.Delete(b.Id);
        Assert.Equal(["c", "a"], store.Items.Select(i => i.Text));
        store.WaitForWrites();
        Assert.Equal(["c", "a"], new HistoryStore(path).Items.Select(i => i.Text));
    }

    [Fact]
    public void ClearRemovesAll()
    {
        var path = TempFile();
        var store = new HistoryStore(path);
        store.Add("a"); store.Add("b");
        store.Clear();
        Assert.Empty(store.Items);
        store.WaitForWrites();
        Assert.Empty(new HistoryStore(path).Items);
    }

    [Fact]
    public void SearchIgnoresCase()
    {
        var store = new HistoryStore(TempFile());
        store.Add("Meeting with Anna"); store.Add("buy milk"); store.Add("anna's birthday");
        Assert.Equal(["anna's birthday", "Meeting with Anna"], store.Search("ANNA").Select(i => i.Text));
        Assert.Equal(3, store.Search("  ").Count);
    }

    [Fact]
    public void CorruptFileStartsEmpty()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "not json");
        var store = new HistoryStore(path);
        Assert.Empty(store.Items);
        store.Add("works again");
        store.WaitForWrites();
        Assert.Single(new HistoryStore(path).Items);
    }

    [Fact]
    public void DictionaryStorePersists()
    {
        var path = TempFile();
        var store = new DictionaryStore(path);
        store.Add(new DictionaryEntry("Acme", "akme"));
        store.Add(new DictionaryEntry("Maria"));
        var first = store.Entries[0] with { Written = "Acme Labs" };
        store.Update(first);
        var reloaded = new DictionaryStore(path);
        Assert.Equal(["Acme Labs", "Maria"], reloaded.Entries.Select(e => e.Written));
        store.Delete(first.Id);
        Assert.Equal(["Maria"], new DictionaryStore(path).Entries.Select(e => e.Written));
    }
}
