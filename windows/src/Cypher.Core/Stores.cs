using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cypher.Core;

/// <summary>One saved dictation.</summary>
public sealed record HistoryItem(
    [property: JsonPropertyName("date"), JsonPropertyOrder(0), JsonRequired] DateTimeOffset Date,
    [property: JsonPropertyName("text"), JsonPropertyOrder(2), JsonRequired] string Text)
{
    [JsonPropertyName("id"), JsonPropertyOrder(1), JsonRequired]
    public Guid Id { get; init; } = Guid.NewGuid();
}

/// <summary>
/// Every dictation, newest first, kept in one JSON file.
///
/// The file is written in the background: the list has no size limit, and encoding and writing
/// it must never hold up the UI thread, where the paste happens.
/// </summary>
/// <remarks>
/// Used from one thread, the UI thread, as the Mac store is bound to the main actor. The Mac
/// store is also @Observable for SwiftUI; how the Windows UI learns of changes is left to it.
/// </remarks>
public sealed class HistoryStore
{
    private readonly List<HistoryItem> _items;
    private readonly JsonFile<HistoryItem> _file;
    /// <summary>Writes run one after another, so the newest state is always the last one written.</summary>
    private Task _writes = Task.CompletedTask;

    public HistoryStore(string path)
    {
        _file = new JsonFile<HistoryItem>(path);
        // An item without its text is dropped at the door, so search and Copy Last Dictation
        // never meet a null string (Swift's decode rejects it the same way).
        _items = _file.Load(item => item.Text is not null);
    }

    public IReadOnlyList<HistoryItem> Items => _items;

    public void Add(string text, DateTimeOffset? date = null)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0) return;
        _items.Insert(0, new HistoryItem(date ?? DateTimeOffset.Now, trimmed));
        Save();
    }

    public void Delete(Guid id)
    {
        _items.RemoveAll(i => i.Id == id);
        Save();
    }

    public void Clear()
    {
        _items.Clear();
        Save();
    }

    /// <summary>Blocks until every queued write is on disk. Called before the app quits.</summary>
    public void WaitForWrites() => _writes.Wait();

    private void Save()
    {
        var snapshot = _items.ToList();
        var file = _file;
        _writes = _writes.ContinueWith(_ => file.Save(snapshot), TaskScheduler.Default);
    }

    /// <summary>Items whose text contains <paramref name="query"/>, ignoring case and accents. A blank query matches all.</summary>
    public IReadOnlyList<HistoryItem> Search(string query)
    {
        var q = SwiftText.TrimSpacesAndTabs(query);
        if (q.Length == 0) return _items.ToList();
        return _items.Where(i => Contains(i.Text, q)).ToList();
    }

    /// <summary>
    /// Foundation's <c>range(of:options: [.caseInsensitive, .diacriticInsensitive])</c>: each
    /// Character is case folded ("ß" reads as "ss", "ς" as "σ") and loses its accents ("й" reads
    /// as "и"), and a match must start and end on Character boundaries. .NET's culture-aware
    /// IndexOf is not used: it goes further than Foundation ("æ" finds "ae", "ø" finds "o") and
    /// depends on the platform's ICU.
    /// </summary>
    internal static bool Contains(string text, string query)
    {
        var (folded, boundaries) = Fold(text);
        var (needle, _) = Fold(query);
        if (needle.Length == 0) return false;
        foreach (var start in boundaries)
        {
            if (folded.AsSpan(start).StartsWith(needle, StringComparison.Ordinal) && boundaries.Contains(start + needle.Length))
                return true;
        }
        return false;
    }

    private static (string Folded, SortedSet<int> Boundaries) Fold(string text)
    {
        var sb = new StringBuilder();
        var boundaries = new SortedSet<int> { 0 };
        foreach (var c in SwiftText.Characters(text))
        {
            // Upper then lower gives the full case fold, except for the dotless i, which folds to itself.
            var cased = c.Contains('ı') ? c : SwiftText.Lowercased(SwiftText.Uppercased(c));
            foreach (var ch in cased.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            boundaries.Add(sb.Length);
        }
        return (sb.ToString(), boundaries);
    }
}

/// <summary>The user's dictionary, in the order the words were added.</summary>
public sealed class DictionaryStore
{
    private readonly List<DictionaryEntry> _entries;
    private readonly JsonFile<DictionaryEntry> _file;

    public DictionaryStore(string path)
    {
        _file = new JsonFile<DictionaryEntry>(path);
        // Replacements runs on every dictation; an entry with a null spelling would break each one.
        _entries = _file.Load(entry => entry.Written is not null && entry.Heard is not null);
    }

    public IReadOnlyList<DictionaryEntry> Entries => _entries;

    public void Add(DictionaryEntry entry)
    {
        _entries.Add(entry);
        _file.Save(_entries);
    }

    public void Update(DictionaryEntry entry)
    {
        int index = _entries.FindIndex(e => e.Id == entry.Id);
        if (index < 0 || _entries[index] == entry) return;
        _entries[index] = entry;
        _file.Save(_entries);
    }

    public void Delete(Guid id)
    {
        _entries.RemoveAll(e => e.Id == id);
        _file.Save(_entries);
    }
}

/// <summary>
/// Reads and atomically writes one list as JSON. A damaged store never crashes the app and is
/// never silently written over:
/// <list type="bullet">
/// <item>missing file: an empty list;</item>
/// <item>a file that is not a JSON list: moved aside as <c>.bad</c> (as settings.json is), then an empty list;</item>
/// <item>single entries that do not decode (a bad or null id, a null text): skipped, and the
/// original file is copied aside as <c>.bad</c> first, since the next save leaves them out;</item>
/// <item>a file that exists but cannot be read (locked by a sync tool, no access, a folder in its
/// place): an empty list for this run, and nothing is written over it, so a passing lock cannot
/// cost the user the whole file.</item>
/// </list>
///
/// The JSON carries the same content as the Mac app's files: the same keys in sorted order, ids
/// as upper-case UUID strings, dates as ISO 8601 in UTC to the whole second (the Mac's encoder
/// drops the fraction, so a reloaded date is floored to its second here too).
/// </summary>
internal sealed class JsonFile<TItem>(string path) where TItem : class
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        // The file is read by this app only, never embedded in HTML, so Cyrillic and other
        // letters can stay readable instead of being escaped.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new UpperCaseGuid(), new WholeSecondDate() },
    };

    /// <summary>False after a load that could not read an existing file: saves are skipped for this run.</summary>
    private bool _writable = true;

    /// <summary>The entries that decode and pass <paramref name="valid"/>, in file order.</summary>
    public List<TItem> Load(Func<TItem, bool> valid)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _writable = false;
            Trace.WriteLine($"Could not read {Path.GetFileName(path)}, leaving it as it is: {e.Message}");
            return [];
        }

        JsonDocument document;
        try { document = JsonDocument.Parse(bytes); }
        catch (JsonException)
        {
            // An empty file is what a crash mid-create can leave; nothing in it to keep.
            if (bytes.AsSpan().Trim(" \t\r\n"u8).Length > 0) SetAside(move: true);
            return [];
        }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                SetAside(move: true);
                return [];
            }
            var items = new List<TItem>();
            bool skipped = false;
            foreach (var element in document.RootElement.EnumerateArray())
            {
                TItem? item;
                try { item = element.Deserialize<TItem>(Options); }
                catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException
                                              or ArgumentException or NotSupportedException or OverflowException)
                {
                    item = null;
                }
                if (item is not null && valid(item)) items.Add(item);
                else skipped = true;
            }
            if (skipped) SetAside(move: false);
            return items;
        }
    }

    /// <summary>Keeps the file beside itself as <c>.bad</c> for whoever wants to look.</summary>
    private void SetAside(bool move)
    {
        try
        {
            if (move) File.Move(path, path + ".bad", overwrite: true);
            else File.Copy(path, path + ".bad", overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Could not keep a copy: then do not write over the original either.
            _writable = false;
            Trace.WriteLine($"Could not set aside {Path.GetFileName(path)}: {e.Message}");
        }
    }

    public void Save(List<TItem> value)
    {
        if (!_writable) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            // Write beside the file, then move over it, so a crash never leaves half a file.
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(value, Options));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Could not save {Path.GetFileName(path)}: {e.Message}");
        }
    }

    private sealed class UpperCaseGuid : JsonConverter<Guid>
    {
        // Also called for a null token (Guid is a value type); both a null and a malformed id
        // fail the one entry as bad JSON, not the whole load with a FormatException.
        public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String && Guid.TryParse(reader.GetString(), out var id)
                ? id
                : throw new JsonException("Id is not a UUID string.");

        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
    }

    /// <summary>Foundation's .iso8601 strategy: "2026-12-04T10:00:00Z", no fraction, and only that shape is read back.</summary>
    private sealed class WholeSecondDate : JsonConverter<DateTimeOffset>
    {
        private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:sszzz"];

        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (DateTimeOffset.TryParseExact(reader.GetString(), Formats, CultureInfo.InvariantCulture,
                                             DateTimeStyles.AssumeUniversal, out var date))
                return date;
            throw new JsonException("Date is not ISO 8601 without fractional seconds.");
        }

        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
        {
            var utc = value.UtcDateTime;
            var floored = new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            writer.WriteStringValue(floored.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        }
    }
}
