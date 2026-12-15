namespace Cypher.Logic.Interfaces;

/// <summary>A microphone as the settings and the timing log name it.</summary>
/// <param name="Id">The endpoint ID, stable across launches; what settings store.</param>
/// <param name="Name">The name Windows shows for it.</param>
public sealed record AudioDevice(string Id, string Name);

/// <summary>Windows refused the microphone (E_ACCESSDENIED): the privacy settings block desktop apps.</summary>
public sealed class MicrophoneBlockedException(string message) : Exception(message);

/// <summary>One finished take.</summary>
/// <param name="Samples">16 kHz mono samples for the engine.</param>
/// <param name="Duration">Length of <paramref name="Samples"/>.</param>
/// <param name="VoicedDuration">How much of the take was louder than silence.</param>
public sealed record Recording(float[] Samples, TimeSpan Duration, TimeSpan VoicedDuration);

/// <summary>
/// What happened while opening and recording, for the timing log. Times are
/// <see cref="IClock.Now"/> seconds; zero means it did not happen.
/// </summary>
public sealed record RecorderTiming
{
    public string Device { get; init; } = "none";
    public double SampleRate { get; init; }
    public double StartCalled { get; init; }
    public double StartReturned { get; init; }
    public double FirstBuffer { get; init; }
    /// <summary>First buffer with a non-zero sample: audio is actually flowing.</summary>
    public double Flowing { get; init; }
    /// <summary>First buffer above the silence level.</summary>
    public double FirstVoice { get; init; }
    public double Stopped { get; init; }
    /// <summary>The HRESULT of a failed open, zero when it opened.</summary>
    public int StartError { get; init; }
    /// <summary>Device or format changes handled during the take.</summary>
    public int DeviceChanges { get; init; }
    /// <summary>Input level half of the take's buffers were at or below, in dBFS. Null when no audio arrived.</summary>
    public int? LevelP50 { get; init; }
    /// <summary>Same at 95 percent.</summary>
    public int? LevelP95 { get; init; }
}

/// <summary>
/// The microphone. Mac counterpart: <c>AudioRecorder.swift</c> (HAL input unit). On Windows:
/// NAudio <c>WasapiCapture</c> in shared mode, opened at key down.
/// </summary>
/// <remarks>
/// Threading: every member is called on the controller's thread, except <see cref="TakeNewAudio"/>,
/// which the pill calls once per rendered frame (also the dispatcher thread in WPF). The adapter
/// runs its device work on its own serial thread, so no call blocks the caller, and the order of
/// calls is kept: a <see cref="StartAsync"/> queued after a <see cref="StopAsync"/> starts only
/// once that take is handed back. Both events are raised on the controller's thread.
/// </remarks>
public interface IRecorder
{
    /// <summary>The first real audio of take <c>session</c> arrived (Mac: the <c>flowing</c> handler).</summary>
    event Action<int>? Flowing;

    /// <summary>The device in use (null: none) and every input, after any device change (Mac: <c>deviceChange</c>).</summary>
    event Action<AudioDevice?, IReadOnlyList<AudioDevice>>? DevicesChanged;

    /// <summary>
    /// Take <c>session</c> got <see cref="Audio.MicrophoneAccess.ZeroAudioLimit"/> seconds of pure zeros and nothing else: the microphone is blocked
    /// in Windows privacy settings or muted. No Mac counterpart (macOS asks once instead). Raised
    /// at most once per take. A refused open is not this event: <see cref="StartAsync"/> throws
    /// <see cref="MicrophoneBlockedException"/> then.
    /// </summary>
    event Action<int>? Blocked;

    /// <summary>One of the three privacy switches (device, apps, desktop apps) is off for the microphone. Read fresh on each call.</summary>
    bool IsBlockedBySettings { get; }

    /// <summary>Opens Settings at Privacy, Microphone.</summary>
    void OpenPrivacySettings();

    /// <summary>
    /// Picks the microphone (null is Automatic, the system default) and prepares it without
    /// opening it, so a key press only has to start it. Also starts following device changes.
    /// </summary>
    void Select(string? preferredId);

    /// <summary>
    /// Opens the microphone and starts take <paramref name="session"/>. Throws
    /// <see cref="MicrophoneBlockedException"/> when Windows refused access, any other exception
    /// when no device could be opened.
    /// </summary>
    Task StartAsync(int session);

    /// <summary>Keeps a short tail so the last word is not cut, stops, and hands back the take at 16 kHz.</summary>
    Task<(Recording Recording, RecorderTiming Timing)> StopAsync();

    /// <summary>Stops and throws the audio away.</summary>
    Task<RecorderTiming> CancelAsync();

    /// <summary>
    /// The audio captured since the last call, at the device rate, for the pill's meter. Null when
    /// nothing new arrived. At most the newest tenth of a second.
    /// </summary>
    (float[] Samples, double SampleRate)? TakeNewAudio();

    /// <summary>
    /// The 16 kHz samples of take <paramref name="session"/> from sample <paramref name="start"/>
    /// on, for the live text. Empty when that take is not the one recording (not started yet, or
    /// over). The take only grows, so these samples are exactly the start of what
    /// <see cref="StopAsync"/> hands back. The default has none, for recorders without live text.
    /// </summary>
    float[] SamplesSince(int session, int start) => [];
}
