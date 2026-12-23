using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cypher.Core;
using Cypher.Logic.Input;

namespace Cypher.Logic.Settings;

/// <summary>
/// User preferences, kept in one JSON file (<c>%APPDATA%\Cypher\settings.json</c> in the app).
/// Mac counterpart: <c>Settings.swift</c> (UserDefaults). Every change is written at once, as the
/// Mac's <c>didSet</c> does.
/// </summary>
/// <remarks>
/// The file is written whole beside itself and moved over the old one, so a crash never leaves
/// half a file. Keys this version does not know (from a newer version, or added by hand) are kept.
/// A file that is not JSON is moved aside as <c>settings.json.bad</c> and the defaults are used,
/// so a broken file never stops the app and the user's data is not lost. A duplicate key counts
/// as not JSON. A file that exists but cannot be read (locked by a sync tool, no access, a folder
/// in its place) gives the defaults for this run and is neither moved nor written over. Used from
/// the controller's thread only.
/// </remarks>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _path;
    private readonly JsonObject _root;
    /// <summary>False when the file exists but could not be read: changes then hold for this run only.</summary>
    private readonly bool _writable;

    /// <summary>Raised after any setting changed, on the thread that changed it.</summary>
    public event Action? Changed;

    /// <param name="path">The settings file.</param>
    /// <param name="preferredLanguages">The user's Windows display languages (BCP 47), to seed the first language selection.</param>
    /// <param name="keyboardLanguages">Languages of the installed keyboard layouts, for the same.</param>
    public AppSettings(string path, IEnumerable<string> preferredLanguages, IEnumerable<string> keyboardLanguages)
    {
        _path = path;
        (_root, _writable) = Load(path);
        // Seeds the list on first run and is written back at once, as the Mac does.
        Languages = LanguageSelection.Load(Read<List<string>>("languages"), legacy: null, preferredLanguages, keyboardLanguages);
    }

    /// <summary>The hold shortcut. Default Right Ctrl (the Mac's default is fn, which Windows never sees).</summary>
    public Shortcut Hotkey
    {
        // A hand edit that drops "key" reads as key 0, which no key ever matches: the default
        // instead, as the Mac's failed Codable decode gives.
        get => Read<Shortcut>("hotkey") is { Key: > 0 } hotkey ? hotkey : Shortcut.RightCtrl;
        set => Write("hotkey", value);
    }

    public bool PlaySounds
    {
        get => Read<bool?>("playSounds") ?? true;
        set => Write("playSounds", value);
    }

    /// <summary>Endpoint ID of the chosen microphone; null follows the system default (Mac: <c>microphoneUID</c>).</summary>
    public string? MicrophoneId
    {
        get => Read<string>("microphoneId");
        set => Write("microphoneId", value);
    }

    /// <summary>
    /// The chosen microphone's name as it was when picked, so the window can still say which one
    /// it is while it is unplugged. Null for Automatic.
    /// </summary>
    public string? MicrophoneName
    {
        get => Read<string>("microphoneName");
        set => Write("microphoneName", value);
    }

    /// <summary>
    /// Drop hesitation sounds such as "uh" and "um", and accidental repeats ("I I"), from the
    /// text. The key keeps its first name so the choice survives the update.
    /// </summary>
    public bool RemoveFillers
    {
        get => Read<bool?>("removeFillers") ?? true;
        set => Write("removeFillers", value);
    }

    /// <summary>Drop verbal fillers ("you know", "I mean") where commas set them apart. Off by default.</summary>
    public bool RemoveVerbalFillers
    {
        get => Read<bool?>("removeVerbalFillers") ?? false;
        set => Write("removeVerbalFillers", value);
    }

    /// <summary>
    /// The languages the user speaks, never empty. With one, every dictation is held to its
    /// alphabet; with several, each dictation is decoded per alphabet and the spoken one is kept.
    /// </summary>
    public IReadOnlyList<DictationLanguage> Languages
    {
        get => LanguageSelection.Load(Read<List<string>>("languages"), null, [], []);
        set => Write("languages", value.Select(l => l.Code()).ToList());
    }

    /// <summary>
    /// Right Ctrl has reached the app at least once. Until then the first run hints that this
    /// keyboard may lack it (laptops with a Copilot key in its place). Mac: <c>fnKeySeen</c>.
    /// </summary>
    public bool RightCtrlSeen
    {
        get => Read<bool?>("rightCtrlSeen") ?? false;
        set { if (value != RightCtrlSeen) Write("rightCtrlSeen", value); }
    }

    /// <summary>
    /// Whether first-run setup was ever finished on this PC: true once every step was complete,
    /// false when this install started setup without finishing it, null in a file from 1.1.0 or
    /// older, which never recorded it. The launch rule is in <c>AppShell.Start</c>.
    /// </summary>
    public bool? SetupFinished
    {
        get => Read<bool?>("setupFinished");
        set { if (value != SetupFinished) Write("setupFinished", value); }
    }

    /// <summary>
    /// Show the words while speaking, from a preview decode about once a second. Off by default:
    /// the preview costs CPU during every take, which a slower laptop may feel.
    /// </summary>
    public bool LiveText
    {
        get => Read<bool?>("liveText") ?? false;
        set => Write("liveText", value);
    }

    /// <summary>
    /// Development switch for the timing log, set by hand in the file only (Mac:
    /// <c>defaults write ... timingLog</c>). Read once at launch by whoever builds the log.
    /// </summary>
    public bool TimingLog => Read<bool?>("timingLog") ?? false;

    private T? Read<T>(string key)
    {
        if (_root[key] is not { } node) return default;
        // One value of the wrong type falls back to its default; the rest of the file stays good.
        try { return node.Deserialize<T>(Options); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return default; }
    }

    private void Write<T>(string key, T value)
    {
        _root[key] = value is null ? null : JsonSerializer.SerializeToNode(value, Options);
        Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// Duplicate keys refused at parse time: JsonNode accepts them and then throws on the first
    /// lookup, which would stop the app at its first setting read.
    /// </summary>
    private static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };

    private static (JsonObject Root, bool Writable) Load(string path)
    {
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return ([], true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Unreadable is not broken: the file may be fine next launch, so it stays where it is.
            Trace.WriteLine($"Could not read {path}, using defaults: {e.Message}");
            return ([], false);
        }
        try
        {
            if (JsonNode.Parse(text, documentOptions: ParseOptions) is JsonObject root) return (root, true);
        }
        catch (JsonException) { }
        // Not ours to fix by hand: keep it beside for whoever wants to look, start from defaults.
        try { File.Move(path, path + ".bad", overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Could not keep it: then it is not written over either.
            Trace.WriteLine($"Could not set aside {path}: {e.Message}");
            return ([], false);
        }
        return ([], true);
    }

    private void Save()
    {
        if (!_writable) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, _root.ToJsonString(Options));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A setting that cannot be saved still holds for this run, like a failed UserDefaults write.
            Trace.WriteLine($"Could not save settings: {e.Message}");
        }
    }
}
