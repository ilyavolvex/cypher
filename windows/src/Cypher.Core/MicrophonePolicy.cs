namespace Cypher.Core;

/// <summary>
/// Which microphone a dictation records from.
///
/// "Automatic" (no explicit choice) always means the system default input, Bluetooth included:
/// someone wearing wireless earbuds expects their microphone. An explicit choice is used as
/// chosen while it is connected; when it is unplugged the system default stands in, so a
/// dictation never fails just because a device went away.
/// </summary>
public static class MicrophonePolicy
{
    public static string? Choose(string? preferredId, IReadOnlyList<string> connectedIds, string? systemDefaultId)
    {
        if (preferredId is not null && connectedIds.Contains(preferredId)) return preferredId;
        if (systemDefaultId is not null && connectedIds.Contains(systemDefaultId)) return systemDefaultId;
        return connectedIds.Count > 0 ? connectedIds[0] : null;
    }
}

/// <summary>
/// When a dictation is announced to the user (start click and pill).
///
/// Opening a microphone can take a moment (a Bluetooth headset has to switch to its headset
/// profile first). Audio from before the hardware runs is lost, so the click and the pill wait
/// for the first real audio: whatever is said after the click is captured. On a built-in
/// microphone that wait is a few tens of milliseconds, so it feels immediate.
/// </summary>
public sealed class StartGate
{
    /// <summary>How long to wait for audio before telling the user the microphone did not start (seconds).</summary>
    public const double Timeout = 3;

    public abstract record Phase
    {
        private Phase() { }
        public sealed record Idle : Phase;
        public sealed record Waiting(double Since) : Phase;
        public sealed record Listening : Phase;
    }

    /// <summary>What <see cref="End"/> decides (Swift's <c>StartGate.End</c>; renamed because C# cannot give a method and a nested type one name).</summary>
    public enum Outcome
    {
        /// <summary>The user heard the click: transcribe what was recorded.</summary>
        Finish,
        /// <summary>Audio never arrived, so nothing was promised and nothing is kept.</summary>
        Discard,
    }

    /// <summary>Swift's <c>phase</c>; renamed because the nested type holds that name.</summary>
    public Phase CurrentPhase { get; private set; } = new Phase.Idle();

    /// <summary>Key down: the microphone is being opened.</summary>
    public void Begin(double time) => CurrentPhase = new Phase.Waiting(time);

    /// <summary>The first real audio arrived. True exactly once per dictation: the moment to click.</summary>
    public bool AudioFlowing()
    {
        if (CurrentPhase is not Phase.Waiting) return false;
        CurrentPhase = new Phase.Listening();
        return true;
    }

    /// <summary>True while still waiting for audio after the timeout.</summary>
    public bool TimedOut(double time) => CurrentPhase is Phase.Waiting(var since) && time - since >= Timeout;

    /// <summary>Key up, cancel or quit.</summary>
    public Outcome End()
    {
        var end = CurrentPhase is Phase.Listening ? Outcome.Finish : Outcome.Discard;
        CurrentPhase = new Phase.Idle();
        return end;
    }
}
