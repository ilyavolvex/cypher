using System.Text;
using System.Text.Json.Nodes;
using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Settings;

namespace Cypher.Logic.Tests.Settings;

// QA additions for settings.json, history.json and dictionary.json: files a user, a sync tool or
// a crash can leave behind (duplicate keys, a bad id, a null text, an unreadable file, a folder
// where the file should be), long and non-ASCII entries, a read-only folder, and two writers.
// The Mac reference: UserDefaults never stops the app, and JSONFile.load returns nil for any
// file that does not decode, so a damaged store starts empty instead of crashing.
public sealed class QaStoresTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-qa-stores-" + Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_folder, "settings.json");
    private string HistoryPath => Path.Combine(_folder, "history.json");
    private string DictionaryPath => Path.Combine(_folder, "dictionary.json");

    public QaStoresTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            foreach (var p in Directory.GetFileSystemEntries(_folder, "*", SearchOption.AllDirectories).Prepend(_folder))
                try { File.SetUnixFileMode(p, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch (IOException) { }
        }
        Directory.Delete(_folder, recursive: true);
    }

    private AppSettings OpenSettings() => new(SettingsPath, ["en-US"], []);

    // Settings

    [Fact]
    public void SettingsWithADuplicateKeyAreSetAside()
    {
        // JsonNode.Parse accepts the text, the first indexer access throws ArgumentException,
        // which neither Load nor Read catches: AppSettings' constructor throws and the app cannot
        // start. A hand edit that pastes a key twice is enough. Expected: the file is set aside
        // like any other bad file (or the last value wins), and the app starts.
        File.WriteAllText(SettingsPath, "{\"playSounds\": true, \"playSounds\": false}");
        var settings = OpenSettings();
        _ = settings.PlaySounds;
    }

    [Fact]
    public void UnreadableSettingsFileGivesDefaults()
    {
        // Load catches only FileNotFound and DirectoryNotFound; a file the app may not read (ACLs
        // after a profile copy, a sharing violation from an antivirus or sync tool, which is an
        // IOException) escapes the constructor. Expected: defaults for this run.
        if (OperatingSystem.IsWindows()) return;
        File.WriteAllText(SettingsPath, "{\"playSounds\": false}");
        File.SetUnixFileMode(SettingsPath, UnixFileMode.None);
        var settings = OpenSettings();
        Assert.True(settings.PlaySounds);
    }

    [Fact]
    public void FolderWhereTheSettingsFileShouldBeGivesDefaults()
    {
        Directory.CreateDirectory(SettingsPath);
        var settings = OpenSettings();
        Assert.Equal(Shortcut.RightCtrl, settings.Hotkey);
    }

    [Fact]
    public void NullRootIsSetAsideAndDefaultsApply()
    {
        File.WriteAllText(SettingsPath, "null");
        var settings = OpenSettings();
        Assert.True(settings.PlaySounds);
        Assert.True(File.Exists(SettingsPath + ".bad"));
    }

    [Fact]
    public void ReadOnlyFolderKeepsChangesForThisRun()
    {
        if (OperatingSystem.IsWindows()) return;
        var settings = OpenSettings();
        File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        settings.PlaySounds = false;
        settings.MicrophoneName = "Микрофон (USB) 🎙";
        Assert.False(settings.PlaySounds);
        Assert.Equal("Микрофон (USB) 🎙", settings.MicrophoneName);
    }

    [Fact]
    public void NonAsciiValuesSurviveARestart()
    {
        var settings = OpenSettings();
        settings.MicrophoneName = "Микрофон «Яндекс» 🎙 \"quoted\" \\ back";
        settings.MicrophoneId = "{0.0.1.00000000}.{a1b2}";
        var again = OpenSettings();
        Assert.Equal(settings.MicrophoneName, again.MicrophoneName);
        Assert.Equal(settings.MicrophoneId, again.MicrophoneId);
    }

    [Fact]
    public void UnknownLanguageCodesNeverLeaveTheListEmpty()
    {
        File.WriteAllText(SettingsPath, "{\"languages\": [\"xx\", \"klingon\"]}");
        Assert.NotEmpty(OpenSettings().Languages);
        File.WriteAllText(SettingsPath, "{\"languages\": []}");
        Assert.NotEmpty(OpenSettings().Languages);
        File.WriteAllText(SettingsPath, "{\"languages\": \"en\"}");
        Assert.NotEmpty(OpenSettings().Languages);
    }

    [Fact]
    public void HotkeyWithoutAKeyFallsBackToTheDefault()
    {
        // A hand edit that drops "key" deserializes to key 0, a shortcut no key ever matches. The
        // Mac's Codable decode would fail and give the default instead.
        File.WriteAllText(SettingsPath, "{\"hotkey\": {\"modifiers\": 0}}");
        Assert.NotEqual(0, OpenSettings().Hotkey.Key);
    }

    [Fact]
    public void TwoWritersAlwaysLeaveAValidFile()
    {
        var a = OpenSettings();
        var b = OpenSettings();
        Parallel.For(0, 200, i =>
        {
            if (i % 2 == 0) a.PlaySounds = i % 4 == 0;
            else b.RemoveFillers = i % 3 == 0;
        });
        Assert.IsType<JsonObject>(JsonNode.Parse(File.ReadAllText(SettingsPath)));
        Assert.Empty(Directory.GetFiles(_folder, "*.tmp"));
    }

    // History

    [Fact]
    public void HistoryWithABadIdSkipsTheEntry()
    {
        // The upper-case Guid converter calls Guid.Parse, whose FormatException is not one of the
        // exceptions JsonFile.Load catches, so HistoryStore's constructor throws at launch. The
        // Mac's decode fails and the store starts empty.
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"not-a-guid\", \"text\": \"hello\"}]");
        var history = new HistoryStore(HistoryPath);
        Assert.NotNull(history.Items);
    }

    [Fact]
    public void HistoryWithANullIdSkipsTheEntry()
    {
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": null, \"text\": \"hello\"}]");
        var history = new HistoryStore(HistoryPath);
        Assert.NotNull(history.Items);
    }

    [Fact]
    public void HistoryWithANullTextSkipsTheEntry()
    {
        // JsonRequired checks presence, not null, and nullable annotations are not enforced: an
        // item with "text": null loads (the Mac's decode rejects it), then every search and the
        // tray's Copy Last Dictation meet a null string.
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"text\": null}]");
        var history = new HistoryStore(HistoryPath);
        Assert.All(history.Items, i => Assert.NotNull(i.Text));
        _ = history.Search("hello");
    }

    [Fact]
    public void HistoryIgnoresUnknownFields()
    {
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"text\": \"hello\", \"app\": \"notepad\", \"v\": 2}]");
        var history = new HistoryStore(HistoryPath);
        Assert.Equal("hello", Assert.Single(history.Items).Text);
    }

    [Fact]
    public void HistoryKeepsLongAndNonAsciiEntriesReadable()
    {
        var history = new HistoryStore(HistoryPath);
        var russian = "Привет, это проверка ёлки и «кавычек» 🎙";
        var huge = string.Concat(Enumerable.Repeat("long dictation text ", 50_000));
        history.Add(russian);
        history.Add(huge);
        history.Add("line one\nline two\ttabbed \"quoted\" </script>");
        history.WaitForWrites();
        var raw = File.ReadAllText(HistoryPath, Encoding.UTF8);
        Assert.Contains("Привет", raw, StringComparison.Ordinal);
        var again = new HistoryStore(HistoryPath);
        Assert.Equal(3, again.Items.Count);
        Assert.Equal(russian, again.Items[2].Text);
        Assert.Equal(huge.Trim(), again.Items[1].Text);
        Assert.Single(again.Search("ЁЛКИ"));
    }

    [Fact]
    public void HistoryManyQuickAddsAllReachTheDiskInOrder()
    {
        var history = new HistoryStore(Path.Combine(_folder, "nested", "deeper", "history.json"));
        for (int i = 0; i < 300; i++) history.Add($"take {i}");
        history.WaitForWrites();
        var again = new HistoryStore(Path.Combine(_folder, "nested", "deeper", "history.json"));
        Assert.Equal(300, again.Items.Count);
        Assert.Equal("take 299", again.Items[0].Text);
        Assert.Equal("take 0", again.Items[^1].Text);
    }

    [Fact]
    public void HistoryInAReadOnlyFolderNeverThrows()
    {
        if (OperatingSystem.IsWindows()) return;
        var history = new HistoryStore(HistoryPath);
        File.SetUnixFileMode(_folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        history.Add("kept in memory");
        history.Delete(history.Items[0].Id);
        history.Add("again");
        history.WaitForWrites();
        Assert.Equal("again", Assert.Single(history.Items).Text);
    }

    [Fact]
    public void HistoryDateWithAnOffsetLoads()
    {
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T13:00:00+03:00\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"text\": \"hello\"}]");
        var item = Assert.Single(new HistoryStore(HistoryPath).Items);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.Zero), item.Date);
    }

    // Dictionary

    [Fact]
    public void DictionaryWithABadIdSkipsTheEntry()
    {
        File.WriteAllText(DictionaryPath, "[{\"heard\": \"cipher\", \"id\": \"zzz\", \"written\": \"Cypher\"}]");
        var dictionary = new DictionaryStore(DictionaryPath);
        Assert.NotNull(dictionary.Entries);
    }

    [Fact]
    public void DictionaryWithANullWrittenSkipsTheEntry()
    {
        // Loads (null is not rejected), then Replacements.Apply, which the controller runs on
        // every dictation, meets the null. The Mac's decode rejects the file instead.
        File.WriteAllText(DictionaryPath, "[{\"heard\": \"cipher\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"written\": null}]");
        var dictionary = new DictionaryStore(DictionaryPath);
        Assert.Equal("I wrote this", Replacements.Apply("I wrote this", dictionary.Entries));
    }

    [Fact]
    public void DictionaryNonAsciiRoundTrip()
    {
        var dictionary = new DictionaryStore(DictionaryPath);
        dictionary.Add(new DictionaryEntry("Ёлкин", "елкин"));
        dictionary.Add(new DictionaryEntry("Café Noël", "cafe noel"));
        var again = new DictionaryStore(DictionaryPath);
        Assert.Equal(["Ёлкин", "Café Noël"], again.Entries.Select(e => e.Written));
        Assert.Contains("Ёлкин", File.ReadAllText(DictionaryPath, Encoding.UTF8), StringComparison.Ordinal);
    }

    [Fact]
    public void BadEntriesAreSkippedAndTheGoodOnesKept()
    {
        File.WriteAllText(HistoryPath, "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"zzz\", \"text\": \"bad\"}," +
                                       "{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"text\": \"good\"}," +
                                       "null, 5]");
        var history = new HistoryStore(HistoryPath);
        Assert.Equal("good", Assert.Single(history.Items).Text);
        // The next save leaves the bad ones out, so the original is kept beside.
        Assert.Contains("bad", File.ReadAllText(HistoryPath + ".bad"), StringComparison.Ordinal);
        File.WriteAllText(DictionaryPath, "[{\"heard\": null, \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"written\": \"Cypher\"}," +
                                          "{\"heard\": \"\", \"id\": \"7F9619FF-8B86-D011-B42D-00C04FC964FF\", \"written\": \"Volvex\"}]");
        Assert.Equal("Volvex", Assert.Single(new DictionaryStore(DictionaryPath).Entries).Written);
    }

    [Fact]
    public void StoreFileThatIsNotJsonIsSetAsideNotOverwritten()
    {
        File.WriteAllText(HistoryPath, "{ this is not json");
        var history = new HistoryStore(HistoryPath);
        Assert.Empty(history.Items);
        Assert.Equal("{ this is not json", File.ReadAllText(HistoryPath + ".bad"));
        history.Add("fresh");
        history.WaitForWrites();
        Assert.Equal("fresh", Assert.Single(new HistoryStore(HistoryPath).Items).Text);
        File.WriteAllText(DictionaryPath, "{\"not\": \"a list\"}");
        Assert.Empty(new DictionaryStore(DictionaryPath).Entries);
        Assert.True(File.Exists(DictionaryPath + ".bad"));
    }

    [Fact]
    public void UnreadableStoreFileIsNeverWrittenOver()
    {
        if (OperatingSystem.IsWindows()) return;
        const string original = "[{\"date\": \"2026-12-04T10:00:00Z\", \"id\": \"6F9619FF-8B86-D011-B42D-00C04FC964FF\", \"text\": \"kept\"}]";
        File.WriteAllText(HistoryPath, original);
        File.SetUnixFileMode(HistoryPath, UnixFileMode.None);
        var history = new HistoryStore(HistoryPath);
        Assert.Empty(history.Items);
        history.Add("this run only");
        history.WaitForWrites();
        Assert.Equal("this run only", Assert.Single(history.Items).Text);
        File.SetUnixFileMode(HistoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(original, File.ReadAllText(HistoryPath));
        Assert.False(File.Exists(HistoryPath + ".bad"));
    }

    [Fact]
    public void UnreadableSettingsFileIsNeitherMovedNorWrittenOver()
    {
        if (OperatingSystem.IsWindows()) return;
        File.WriteAllText(SettingsPath, "{\"playSounds\": false}");
        File.SetUnixFileMode(SettingsPath, UnixFileMode.None);
        var settings = OpenSettings();
        settings.RemoveFillers = false;
        Assert.False(settings.RemoveFillers);
        File.SetUnixFileMode(SettingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal("{\"playSounds\": false}", File.ReadAllText(SettingsPath));
        Assert.False(File.Exists(SettingsPath + ".bad"));
    }

    [Fact]
    public void DuplicateKeySettingsAreKeptBesideAndDefaultsApply()
    {
        File.WriteAllText(SettingsPath, "{\"playSounds\": false, \"playSounds\": false}");
        Assert.True(OpenSettings().PlaySounds);
        Assert.True(File.Exists(SettingsPath + ".bad"));
    }

    [Fact]
    public void MissingAndEmptyFilesStartEmpty()
    {
        Assert.Empty(new HistoryStore(HistoryPath).Items);
        File.WriteAllText(HistoryPath, "");
        Assert.Empty(new HistoryStore(HistoryPath).Items);
        File.WriteAllText(DictionaryPath, "{\"not\": \"a list\"}");
        Assert.Empty(new DictionaryStore(DictionaryPath).Entries);
    }
}
