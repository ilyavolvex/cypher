namespace Cypher.Logic.Audio;

/// <summary>How one sample of the device's mix format is stored.</summary>
public enum SampleEncoding
{
    /// <summary>IEEE float, the usual shared-mode mix format.</summary>
    Float32,
    Pcm16,
    /// <summary>Packed 24-bit integer (3 bytes).</summary>
    Pcm24,
    /// <summary>32-bit integer containers (24 valid bits are also stored this way).</summary>
    Pcm32,
}

/// <summary>
/// The format WASAPI delivers in shared mode: the device's mix format, interleaved. On the Mac
/// the audio unit already mixed down to mono at the device rate; on Windows that step is ours.
/// </summary>
public readonly record struct MixFormat(int SampleRate, int Channels, SampleEncoding Encoding)
{
    public int BytesPerSample => Encoding switch
    {
        SampleEncoding.Pcm16 => 2,
        SampleEncoding.Pcm24 => 3,
        _ => 4,
    };

    public int BytesPerFrame => BytesPerSample * Channels;

    public override string ToString() => $"{SampleRate} Hz, {Channels} ch, {Encoding}";

    /// <summary>
    /// Mixes interleaved frames down to mono floats by averaging the channels. Returns the number
    /// of frames written. A trailing partial frame (never sent by WASAPI) is ignored.
    /// </summary>
    /// <remarks>
    /// Averaging, not summing: a stereo array microphone delivers the same voice on both
    /// channels, and a sum would double it and clip a loud voice.
    /// </remarks>
    public int Downmix(ReadOnlySpan<byte> data, Span<float> mono)
    {
        int frames = data.Length / BytesPerFrame;
        int bps = BytesPerSample;
        float scale = 1f / Channels;
        for (int f = 0; f < frames; f++)
        {
            var frame = data.Slice(f * BytesPerFrame, BytesPerFrame);
            float sum = 0;
            for (int c = 0; c < Channels; c++)
                sum += Read(frame.Slice(c * bps, bps));
            mono[f] = sum * scale;
        }
        return frames;
    }

    private float Read(ReadOnlySpan<byte> s) => Encoding switch
    {
        SampleEncoding.Float32 => BitConverter.ToSingle(s),
        SampleEncoding.Pcm16 => BitConverter.ToInt16(s) / 32768f,
        // Little endian; the top byte carries the sign.
        SampleEncoding.Pcm24 => ((s[0] | (s[1] << 8) | ((sbyte)s[2] << 16))) / 8388608f,
        _ => BitConverter.ToInt32(s) / 2147483648f,
    };
}
