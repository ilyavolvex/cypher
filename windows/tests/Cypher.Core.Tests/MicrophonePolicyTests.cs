// Ported from dictation-own/Tests/DictationCoreTests/MicrophonePolicyTests.swift, case for case.
// Test list, written before the code (Mac):
// Device choice (table: user choice, connected devices, system default -> device used)
// - Automatic follows the system default, also when that default is Bluetooth (AirPods)
// - an explicit choice is used while connected, whatever the default is
// - an explicit choice that is unplugged falls back to the system default
// - a system default that is not an input any more falls back to the first connected input
// - nothing connected: no device
// Start gate
// - waits after key down; the click comes once, on the first audio
// - key up after the click finishes; key up before any audio discards
// - times out only while waiting, after the timeout
// - every dictation starts fresh

namespace Cypher.Core.Tests;

public class MicrophonePolicyTests
{
    public static TheoryData<string?, string[], string?, string?> Table => new()
    {
        { null, ["builtin", "airpods"], "airpods", "airpods" },
        { null, ["builtin", "airpods"], "builtin", "builtin" },
        { null, ["usb"], "usb", "usb" },
        { "usb", ["builtin", "airpods", "usb"], "airpods", "usb" },
        { "airpods", ["builtin", "airpods"], "builtin", "airpods" },
        { "usb", ["builtin", "airpods"], "airpods", "airpods" },
        { null, ["builtin"], "gone", "builtin" },
        { null, ["builtin"], null, "builtin" },
        { "usb", [], null, null },
    };

    [Theory, MemberData(nameof(Table))]
    public void Choice(string? preferred, string[] connected, string? systemDefault, string? expected) =>
        Assert.Equal(expected, MicrophonePolicy.Choose(preferred, connected, systemDefault));

    [Fact]
    public void AutomaticIsTheSystemDefault()
    {
        foreach (var system in new[] { "airpods", "builtin", "usb" })
            Assert.Equal(system, MicrophonePolicy.Choose(null, ["builtin", "airpods", "usb"], system));
    }
}

public class StartGateTests
{
    [Fact]
    public void ClicksOnceOnFirstAudio()
    {
        var gate = new StartGate();
        gate.Begin(10);
        Assert.Equal(new StartGate.Phase.Waiting(10), gate.CurrentPhase);
        Assert.True(gate.AudioFlowing());
        Assert.False(gate.AudioFlowing());
        Assert.Equal(new StartGate.Phase.Listening(), gate.CurrentPhase);
    }

    [Fact]
    public void KeyUpAfterClickFinishes()
    {
        var gate = new StartGate();
        gate.Begin(0);
        gate.AudioFlowing();
        Assert.Equal(StartGate.Outcome.Finish, gate.End());
        Assert.Equal(new StartGate.Phase.Idle(), gate.CurrentPhase);
    }

    [Fact]
    public void KeyUpBeforeAudioDiscards()
    {
        var gate = new StartGate();
        gate.Begin(0);
        Assert.Equal(StartGate.Outcome.Discard, gate.End());
        // Audio that shows up after the key was released must not click.
        Assert.False(gate.AudioFlowing());
    }

    [Fact]
    public void TimesOutOnlyWhileWaiting()
    {
        var gate = new StartGate();
        Assert.False(gate.TimedOut(100));
        gate.Begin(1);
        Assert.False(gate.TimedOut(1 + StartGate.Timeout - 0.01));
        Assert.True(gate.TimedOut(1 + StartGate.Timeout));
        gate.AudioFlowing();
        Assert.False(gate.TimedOut(100));
    }

    [Fact]
    public void EveryDictationStartsFresh()
    {
        var gate = new StartGate();
        gate.Begin(0);
        gate.AudioFlowing();
        gate.End();
        gate.Begin(5);
        Assert.Equal(new StartGate.Phase.Waiting(5), gate.CurrentPhase);
        Assert.True(gate.AudioFlowing());
    }
}
