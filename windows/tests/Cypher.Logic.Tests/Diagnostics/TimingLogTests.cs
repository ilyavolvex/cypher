using Cypher.Core;
using Cypher.Logic.Diagnostics;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Tests.Paste;

namespace Cypher.Logic.Tests.Diagnostics;

// Test list (Mac: TimingLog.swift):
// - the line carries the Mac's fields in the Mac's order, "-" for what did not happen
// - optional parts (level, start error, device changes) only when present
// - off by default: no file
// - keeps only the newest lines
public sealed class TimingLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-log-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }

    [Fact]
    public void LineHasTheMacFields()
    {
        var timing = new RecorderTiming
        {
            Device = "Microphone Array", SampleRate = 48000, StartCalled = 10.001, StartReturned = 10.02, FirstBuffer = 10.03,
            Flowing = 10.04, FirstVoice = 10.3, Stopped = 12.04, LevelP50 = -42, LevelP95 = -18, DeviceChanges = 1,
        };
        var line = TimingLog.DictationLine("2026-12-04T15:25:28", 10, 12, 10.15, timing,
                                           [DictationLanguage.English, DictationLanguage.Russian], "2.00 s recorded | too short");
        Assert.Equal("2026-12-04T15:25:28 Microphone Array (48000 Hz) | ms after key down: start called 1, start returned 20"
                     + ", first buffer 30, audio flowing 40, first voice 300, click and pill 150, key up 2000, stopped 2040"
                     + " | audio after flowing 2.00 s | level p50 -42 dB, p95 -18 dB | device changes 1 | languages en+ru | 2.00 s recorded | too short",
                     line);
    }

    [Fact]
    public void MissingTimesAreDashes()
    {
        var line = TimingLog.DictationLine("s", 1, null, null, new RecorderTiming { StartError = -2147024891 }, [DictationLanguage.English], "cancelled");
        Assert.Equal("s none (0 Hz) | ms after key down: start called -, start returned -, first buffer -, audio flowing -, first voice -"
                     + ", click and pill -, key up -, stopped - | audio after flowing - | start error -2147024891 | languages en | cancelled", line);
    }

    [Fact]
    public async Task OffWritesNothing()
    {
        var log = new TimingLog(Path.Combine(_folder, "timing.log"), enabled: false, new ManualClock());
        log.Note("hello");
        await log.Flush();
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public async Task KeepsTheNewestLines()
    {
        var path = Path.Combine(_folder, "timing.log");
        var log = new TimingLog(path, enabled: true, new ManualClock());
        log.Note("first");
        await log.Flush();
        Assert.Equal("1970-01-01T00:00:00 first\n", File.ReadAllText(path));
        for (int i = 0; i < 3; i++) TimingLog.Write($"line {i}", path, keep: 2);
        Assert.Equal("line 1\nline 2\n", File.ReadAllText(path));
    }
}
