using System.Diagnostics;
using System.Globalization;
using System.Text;
using Cypher.Core;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Diagnostics;

/// <summary>
/// A development instrument, off unless switched on by hand with <c>"timingLog": true</c> in
/// settings.json (then restart the app). Mac counterpart: <c>TimingLog.swift</c>.
///
/// One line per dictation with how long the microphone took to open, so a slow start can be
/// measured on the real hardware instead of guessed. Keeps only the newest <see cref="MaxLines"/>.
///
/// A line holds the time, the microphone's name, the timings, the input level, the languages and
/// how the text was joined. Never any text, and never which app the text went into.
/// </summary>
/// <remarks>
/// Called on the controller's thread; file work runs one write after another on the thread pool.
/// </remarks>
public sealed class TimingLog
{
    public const int MaxLines = 500;

    private readonly string _path;
    private readonly IClock _clock;
    private Task _writes = Task.CompletedTask;
    private readonly object _lock = new();

    /// <param name="path">The log file (<c>%LOCALAPPDATA%\Cypher Data\timing.log</c> in the app).</param>
    /// <param name="enabled">Read once at launch. Off for everyone else: nobody's disk gets a log they did not ask for.</param>
    public TimingLog(string path, bool enabled, IClock clock)
    {
        _path = path;
        IsEnabled = enabled;
        _clock = clock;
    }

    public bool IsEnabled { get; }

    /// <summary>
    /// <paramref name="keyDown"/> and the timing's times are <see cref="IClock.Now"/> seconds.
    /// <paramref name="stamp"/> is given when something else must carry the same time as this line.
    /// </summary>
    public void Dictation(double keyDown, double? keyUp, double? announced, RecorderTiming timing,
                          IReadOnlyList<DictationLanguage> languages, string result, string? stamp = null)
    {
        if (!IsEnabled) return;
        Append(DictationLine(stamp ?? Stamp(), keyDown, keyUp, announced, timing, languages, result));
    }

    /// <summary>The line itself, for <see cref="Dictation"/> and the tests.</summary>
    public static string DictationLine(string stamp, double keyDown, double? keyUp, double? announced, RecorderTiming timing,
                                       IReadOnlyList<DictationLanguage> languages, string result)
    {
        string Ms(double? t) => t is { } v && v > 0 ? ((v - keyDown) * 1000).ToString("F0", CultureInfo.InvariantCulture) : "-";
        var captured = timing.Stopped > 0 && timing.Flowing > 0
            ? (timing.Stopped - timing.Flowing).ToString("F2", CultureInfo.InvariantCulture) + " s" : "-";
        // The Mac also names the transport (USB, Bluetooth); WASAPI has no such field, so the
        // device name stands alone.
        var line = new StringBuilder($"{stamp} {timing.Device} ({(int)timing.SampleRate} Hz)");
        line.Append($" | ms after key down: start called {Ms(timing.StartCalled)}, start returned {Ms(timing.StartReturned)}");
        line.Append($", first buffer {Ms(timing.FirstBuffer)}, audio flowing {Ms(timing.Flowing)}, first voice {Ms(timing.FirstVoice)}");
        line.Append($", click and pill {Ms(announced)}, key up {Ms(keyUp)}, stopped {Ms(timing.Stopped)}");
        line.Append($" | audio after flowing {captured}");
        // Median and 95th percentile of the raw input level, to tune the pill's meter against
        // real voices and microphones.
        if (timing.LevelP50 is { } p50 && timing.LevelP95 is { } p95) line.Append($" | level p50 {p50} dB, p95 {p95} dB");
        if (timing.StartError != 0) line.Append($" | start error {timing.StartError}");
        if (timing.DeviceChanges > 0) line.Append($" | device changes {timing.DeviceChanges}");
        line.Append($" | languages {string.Join("+", languages.Select(l => l.Code()))}");
        line.Append($" | {result}");
        return line.ToString();
    }

    public void Note(string text)
    {
        if (!IsEnabled) return;
        Append($"{Stamp()} {text}");
    }

    /// <summary>
    /// Second precision, no zone, as the Mac's <c>ISO8601FormatStyle</c> with these fields
    /// prints it (in GMT), for example <c>2026-12-04T15:25:28</c>.
    /// </summary>
    public string Stamp() => _clock.WallNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>Completes when every line appended so far is on disk.</summary>
    public Task Flush() { lock (_lock) return _writes; }

    private void Append(string line)
    {
        lock (_lock) _writes = _writes.ContinueWith(_ => Write(line, _path), TaskScheduler.Default);
    }

    /// <summary>
    /// Appends <paramref name="line"/> and drops the oldest lines beyond <paramref name="keep"/>.
    /// At 500 lines the file stays well under a megabyte, so rewriting it whole is simpler than
    /// trimming in place.
    /// </summary>
    public static void Write(string line, string path, int keep = MaxLines)
    {
        try
        {
            var existing = File.Exists(path) ? File.ReadAllText(path) : "";
            var lines = existing.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
            lines.Add(line);
            if (lines.Count > keep) lines.RemoveRange(0, lines.Count - keep);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, string.Join("\n", lines) + "\n");
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A log that cannot be written must never disturb a dictation (Mac: try?).
            Trace.WriteLine($"Could not write the timing log: {e.Message}");
        }
    }
}
