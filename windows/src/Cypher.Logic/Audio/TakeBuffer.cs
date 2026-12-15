using Cypher.Core;

namespace Cypher.Logic.Audio;

/// <summary>
/// One take's audio, from key down to key up, as the capture callback and the stop drive it.
/// The rules of the Mac recorder (<c>AudioRecorder.swift</c>): the room for a whole take is
/// reserved once, audio that would not fit is dropped and never wrapped, a device change keeps
/// what was captured, the pill gets the newest audio at the device rate, and the take's level
/// and voiced time are counted on the way.
///
/// Not thread safe: the recorder holds its lock around every call. The capture thread calls
/// <see cref="Receive"/>, which never allocates once the take has begun.
/// </summary>
public sealed class TakeBuffer
{
    /// <summary>Audio after key up that is still kept, so the last word is never cut.</summary>
    public const double Tail = 0.15;

    /// <summary>The longest recording. The app ends a take at this length as if the key was released.</summary>
    public const double MaxDuration = 600;

    /// <summary>
    /// Room reserved for one take at 16 kHz: the cap plus a few seconds for the tail and timer
    /// slack. Allocated at the first take and kept, so no take allocates on the capture thread.
    /// </summary>
    public static int ReservedSamples => (int)(StreamingResampler.OutputRate * (MaxDuration + 5));

    /// <summary>What one capture buffer did to the take.</summary>
    /// <param name="Flowing">This was the first buffer with a non-zero sample: audio is flowing.</param>
    /// <param name="Blocked">This buffer made the take count as blocked (see <see cref="MicrophoneAccess.ZeroAudioLimit"/>).</param>
    public readonly record struct Received(bool Flowing, bool Blocked);

    private readonly int _reserved;
    private float[]? _samples;
    private int _count;

    public TakeBuffer() : this(ReservedSamples) { }

    /// <summary>A smaller room than a whole take, so a test can reach the cap without ten minutes of audio.</summary>
    public TakeBuffer(int reservedSamples) => _reserved = reservedSamples;
    private StreamingResampler? _resampler;
    private MixFormat _format;
    private float[] _mono = new float[4800];

    /// <summary>The newest mono audio at the device rate, a tenth of a second, for the meter.</summary>
    private float[] _ring = new float[4800];
    private long _ringWritten;
    private long _metered;

    private long _voicedFrames;
    private double _voicedEarlier;
    private long _zeroFrames;
    private bool _blockedReported;
    private bool _flowed;
    private LevelHistogram _levels = new();

    public bool Active { get; private set; }
    public double FirstBuffer { get; private set; }
    public double Flowing { get; private set; }
    public double FirstVoice { get; private set; }
    public int DeviceChanges { get; private set; }
    /// <summary>Callbacks whose audio did not fit the reserved room (only possible past the cap).</summary>
    public int Dropped { get; private set; }

    /// <summary>Key down: empties the take and starts it at <paramref name="format"/>.</summary>
    public void Begin(MixFormat format)
    {
        _samples ??= new float[_reserved];
        _count = 0;
        _voicedFrames = 0;
        _voicedEarlier = 0;
        _zeroFrames = 0;
        _blockedReported = false;
        _flowed = false;
        _levels = new LevelHistogram();
        FirstBuffer = Flowing = FirstVoice = 0;
        DeviceChanges = 0;
        Dropped = 0;
        UseFormat(format);
        Active = true;
    }

    /// <summary>
    /// The device changed during the take (unplugged, default moved, format changed). What the old
    /// device delivered is converted to its end first, then the take goes on at the new format.
    /// </summary>
    public void ChangeDevice(MixFormat format)
    {
        FlushResampler();
        _voicedEarlier += (double)_voicedFrames / _format.SampleRate;
        _voicedFrames = 0;
        DeviceChanges++;
        UseFormat(format);
    }

    private void UseFormat(MixFormat format)
    {
        _format = format;
        _resampler = new StreamingResampler(format.SampleRate);
        int tenth = Math.Max(1, format.SampleRate / 10);
        if (_ring.Length != tenth) _ring = new float[tenth];
        _ringWritten = 0;
        _metered = 0;
    }

    /// <summary>One capture callback's bytes in the current mix format. <paramref name="now"/> is for the timing log.</summary>
    public Received Receive(ReadOnlySpan<byte> data, double now)
    {
        if (!Active) return default;
        if (FirstBuffer == 0) FirstBuffer = now;
        int frames = data.Length / _format.BytesPerFrame;
        if (frames == 0) return default;
        // Only grows when a device delivers a larger buffer than any before; WASAPI keeps its
        // buffer size for a stream, so this happens at most once per device.
        if (_mono.Length < frames) _mono = new float[frames];
        var mono = _mono.AsSpan(0, _format.Downmix(data, _mono));

        var resampler = _resampler!;
        if (_count + resampler.MaxOutput(frames) > _samples!.Length)
        {
            // Past the cap: dropped whole, like the Mac, never wrapped or written twice.
            Dropped++;
            return default;
        }
        _count += resampler.Process(mono, _samples.AsSpan(_count));
        WriteRing(mono);

        float power = 0;
        bool nonZero = false;
        foreach (var s in mono)
        {
            power += s * s;
            if (s != 0) nonZero = true;
        }
        float db = LevelMeter.Decibels(MathF.Sqrt(power / frames));
        if (db > LevelMeter.SilenceDecibels)
        {
            _voicedFrames += frames;
            if (FirstVoice == 0) FirstVoice = now;
        }
        // The zeros a device delivers before its audio starts would only drag the numbers down.
        if (nonZero || _flowed) _levels.Add(db);

        if (!_flowed && !nonZero)
        {
            _zeroFrames += frames;
            bool blocked = !_blockedReported && _zeroFrames >= MicrophoneAccess.ZeroAudioLimit * _format.SampleRate;
            if (blocked) _blockedReported = true;
            return new Received(false, blocked);
        }
        if (_flowed) return default;
        _flowed = true;
        Flowing = now;
        return new Received(true, false);
    }

    private void WriteRing(ReadOnlySpan<float> mono)
    {
        int n = _ring.Length;
        // Only the newest tenth of a second can ever be asked for.
        var newest = mono.Length > n ? mono[^n..] : mono;
        _ringWritten += mono.Length - newest.Length;
        foreach (var s in newest)
            _ring[_ringWritten++ % n] = s;
    }

    /// <summary>
    /// The audio captured since the last call, for the pill's meter, with its sample rate. Null
    /// when nothing new arrived. The pill asks on every frame; if the display stalled, the newest
    /// tenth of a second is all the bars need.
    /// </summary>
    public (float[] Samples, double SampleRate)? TakeNewAudio()
    {
        if (!Active || _ringWritten <= _metered) return null;
        long start = Math.Max(_metered, _ringWritten - _ring.Length);
        var copy = new float[_ringWritten - start];
        for (long i = start; i < _ringWritten; i++) copy[i - start] = _ring[i % _ring.Length];
        _metered = _ringWritten;
        return (copy, _format.SampleRate);
    }

    /// <summary>
    /// The take's 16 kHz samples from <paramref name="start"/> on, for the live text. Written
    /// samples never change (the resampler only appends), so they match the finished take.
    /// </summary>
    public float[] SamplesSince(int start) =>
        !Active || _samples is null || start >= _count ? [] : _samples.AsSpan(start, _count - start).ToArray();

    /// <summary>Seconds of the take so far, at 16 kHz.</summary>
    public double Duration => (double)_count / StreamingResampler.OutputRate;

    /// <summary>Key up (after the tail) or cancel: ends the take and hands back its 16 kHz samples.</summary>
    public Finished Finish()
    {
        if (Active) FlushResampler();
        Active = false;
        var samples = _samples is null ? [] : _samples.AsSpan(0, _count).ToArray();
        double voiced = _voicedEarlier + (_format.SampleRate > 0 ? (double)_voicedFrames / _format.SampleRate : 0);
        return new Finished(samples, voiced, _levels.Percentile(0.5), _levels.Percentile(0.95));
    }

    /// <summary>A finished take: 16 kHz samples, voiced seconds and the two level percentiles (dBFS).</summary>
    public sealed record Finished(float[] Samples, double VoicedSeconds, int? LevelP50, int? LevelP95);

    private void FlushResampler()
    {
        var resampler = _resampler!;
        int room = _samples!.Length - _count;
        int need = resampler.MaxOutput(0);
        if (need > room) return;
        _count += resampler.Flush(_samples.AsSpan(_count));
    }
}
