// Test list, written before the code. The take buffer is driven exactly as the capture callback
// and the stop drive it, with a known signal and no device (port of RecorderBufferTests.swift).
// - a 5.3 s take at 48 kHz stereo float, fed in callback-sized buffers of varying size, comes out
//   at 16 kHz with every block once and in order (a slow ramp traced back to its input position)
// - negative controls: the same check fails for a repeated half second and for swapped blocks
// - a second take holds only its own audio
// - audio that would not fit the reserved room is dropped whole, never wrapped
// - the full room holds the length cap plus the stop tail
// - after a device change (48 kHz stereo to 44.1 kHz mono 16-bit) the earlier audio comes first
// - the first non-zero buffer is reported as flowing, once; leading zeros are not counted as level
// - pure zeros for the start gate's 3 s are reported as blocked, once; zeros that end sooner are not
// - voiced time counts only buffers above the silence level
// - the meter gets only new audio, at most a tenth of a second, at the device rate

using Cypher.Logic.Audio;

namespace Cypher.Logic.Tests.Audio;

public class TakeBufferTests
{
    static readonly MixFormat Stereo48 = new(48000, 2, SampleEncoding.Float32);
    static readonly MixFormat Mono44 = new(44100, 1, SampleEncoding.Pcm16);

    static readonly int[] Sizes = [480, 512, 471, 1, 1024, 4800, 256, 2048, 333, 960];

    /// <summary>Encodes mono values as the device would send them in <paramref name="format"/>.</summary>
    static byte[] Encode(ReadOnlySpan<float> mono, MixFormat format)
    {
        var bytes = new byte[mono.Length * format.BytesPerFrame];
        for (int f = 0; f < mono.Length; f++)
            for (int c = 0; c < format.Channels; c++)
            {
                var s = bytes.AsSpan(f * format.BytesPerFrame + c * format.BytesPerSample);
                if (format.Encoding == SampleEncoding.Pcm16) BitConverter.TryWriteBytes(s, (short)Math.Round(mono[f] * 32767));
                else BitConverter.TryWriteBytes(s, mono[f]);
            }
        return bytes;
    }

    static void Feed(TakeBuffer take, float[] mono, MixFormat format, double now = 1)
    {
        int i = 0;
        for (int at = 0; at < mono.Length; i++)
        {
            int n = Math.Min(Sizes[i % Sizes.Length], mono.Length - at);
            take.Receive(Encode(mono.AsSpan(at, n), format), now);
            at += n;
        }
    }

    static float[] Ramp(int count) => Enumerable.Range(0, count).Select(i => -0.5f + (float)i / count).ToArray();

    /// <summary>
    /// Whether the output is the ramp converted once: a third of the length, and every sample
    /// traced back to the input position its value names, within a millisecond.
    /// </summary>
    static bool IsIntact(float[] output, int rampLength)
    {
        if (Math.Abs(output.Length - rampLength / 3) > 32) return false;
        int edge = 200;
        var offsets = Enumerable.Range(edge, output.Length - 2 * edge)
            .Select(j => (output[j] + 0.5) * rampLength - 3.0 * j).ToArray();
        return offsets.Max() - offsets.Min() <= 48;
    }

    static float[] Record(float[] input)
    {
        var take = new TakeBuffer();
        take.Begin(Stereo48);
        Feed(take, input, Stereo48);
        return take.Finish().Samples;
    }

    [Fact]
    public void TakeComesOutOnceInOrder()
    {
        int n = (int)(5.3 * 48000);
        Assert.True(IsIntact(Record(Ramp(n)), n));
    }

    [Fact]
    public void CheckSeesARepeatedBlock()
    {
        int n = (int)(5.3 * 48000);
        var clean = Ramp(n);
        int from = n / 2, half = 24000;
        var repeated = clean[..(from + half)].Concat(clean[from..]).ToArray();
        Assert.False(IsIntact(Record(repeated), n));
        Assert.False(IsIntact(Record(repeated[..n]), n));
    }

    [Fact]
    public void CheckSeesSwappedBlocks()
    {
        int n = (int)(5.3 * 48000);
        var clean = Ramp(n);
        var swapped = clean[..48000].Concat(clean[96000..144000]).Concat(clean[48000..96000]).Concat(clean[144000..]).ToArray();
        Assert.False(IsIntact(Record(swapped), n));
    }

    [Fact]
    public void SecondTakeHoldsOnlyItsOwnAudio()
    {
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        Feed(take, Enumerable.Repeat(0.5f, 48000).ToArray(), Stereo48);
        take.Finish();
        take.Begin(Stereo48);
        Feed(take, Enumerable.Repeat(-0.25f, 30000).ToArray(), Stereo48);
        var second = take.Finish().Samples;
        Assert.InRange(second.Length, 9990, 10010);
        Assert.True(second.Skip(200).Take(second.Length - 400).All(v => Math.Abs(v + 0.25f) < 1e-3));
    }

    [Fact]
    public void AudioBeyondTheRoomIsDroppedNotWrapped()
    {
        var take = new TakeBuffer(20_000);
        take.Begin(Stereo48);
        // 1.5 s fits 24000 samples at 16 kHz, more than the room: the end is dropped whole.
        Feed(take, Ramp(72000), Stereo48);
        Assert.True(take.Dropped > 0);
        var samples = take.Finish().Samples;
        Assert.True(samples.Length <= 20_000);
        // Nothing wrapped round to the start: after the first second, no early audio comes back.
        Assert.True(samples.Skip(16000).Take(samples.Length - 16300).All(v => v > samples[15000]));
    }

    [Fact]
    public void RoomHoldsTheWholeCap() =>
        Assert.True(TakeBuffer.ReservedSamples >= 16000 * (TakeBuffer.MaxDuration + TakeBuffer.Tail));

    [Fact]
    public void AudioBeforeADeviceChangeComesFirst()
    {
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        Feed(take, Enumerable.Repeat(0.25f, 48000).ToArray(), Stereo48);
        take.ChangeDevice(Mono44);
        Feed(take, Enumerable.Repeat(-0.25f, 44100).ToArray(), Mono44);
        var samples = take.Finish().Samples;
        Assert.Equal(1, take.DeviceChanges);
        Assert.InRange(samples.Length, 32000 - 4, 32000 + 4);
        Assert.True(samples[200..15800].All(v => Math.Abs(v - 0.25f) < 1e-3));
        Assert.True(samples[16200..31800].All(v => Math.Abs(v + 0.25f) < 1e-3));
    }

    [Fact]
    public void FirstNonZeroBufferIsFlowingOnce()
    {
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        Assert.Equal(default, take.Receive(Encode(new float[480], Stereo48), 1.0));
        Assert.True(take.Receive(Encode(Enumerable.Repeat(0.1f, 480).ToArray(), Stereo48), 1.01).Flowing);
        Assert.False(take.Receive(Encode(Enumerable.Repeat(0.1f, 480).ToArray(), Stereo48), 1.02).Flowing);
        Assert.Equal(1.0, take.FirstBuffer);
        Assert.Equal(1.01, take.Flowing);
        // Two buffers at 0.1 (-20 dBFS) counted; the leading zeros not.
        var done = take.Finish();
        Assert.Equal(-20, done.LevelP50);
    }

    [Fact]
    public void ThreeSecondsOfZerosIsBlockedOnce()
    {
        Assert.Equal(Cypher.Core.StartGate.Timeout, MicrophoneAccess.ZeroAudioLimit);
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        int blocked = 0, firstAt = -1;
        for (int i = 0; i < 450; i++)
            if (take.Receive(Encode(new float[480], Stereo48), i * 0.01).Blocked) { blocked++; if (firstAt < 0) firstAt = i; }
        Assert.Equal(1, blocked);
        // 300 buffers of 10 ms are the 3 s; a second of zeros (the old limit) is not enough.
        Assert.Equal(299, firstAt);

        take.Begin(Stereo48);
        for (int i = 0; i < 290; i++) Assert.False(take.Receive(Encode(new float[480], Stereo48), 0).Blocked);
        take.Receive(Encode(Enumerable.Repeat(0.01f, 480).ToArray(), Stereo48), 0);
        for (int i = 0; i < 200; i++) Assert.False(take.Receive(Encode(new float[480], Stereo48), 0).Blocked);
    }

    [Fact]
    public void VoicedTimeCountsOnlyBuffersAboveSilence()
    {
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        Feed(take, Enumerable.Repeat(0.1f, 24000).ToArray(), Stereo48);    // -20 dBFS, voiced
        Feed(take, Enumerable.Repeat(0.001f, 24000).ToArray(), Stereo48);  // -60 dBFS, silence
        take.ChangeDevice(Mono44);
        Feed(take, Enumerable.Repeat(0.1f, 22050).ToArray(), Mono44);
        Assert.Equal(1.0, take.Finish().VoicedSeconds, 3);
    }

    [Fact]
    public void MeterGetsOnlyNewAudioAtTheDeviceRate()
    {
        var take = new TakeBuffer(100_000);
        take.Begin(Stereo48);
        Assert.Null(take.TakeNewAudio());
        take.Receive(Encode(Enumerable.Repeat(0.2f, 480).ToArray(), Stereo48), 0);
        var first = take.TakeNewAudio()!.Value;
        Assert.Equal(48000, first.SampleRate);
        Assert.Equal(480, first.Samples.Length);
        Assert.Null(take.TakeNewAudio());
        // A stalled display: only the newest tenth of a second.
        Feed(take, Ramp(20000), Stereo48);
        var late = take.TakeNewAudio()!.Value.Samples;
        Assert.Equal(4800, late.Length);
        Assert.Equal(Ramp(20000)[^1], late[^1], 4);
    }

    [Fact]
    public void PrivacySwitches()
    {
        Assert.False(MicrophoneAccess.IsBlockedBySettings(null, null, null));
        Assert.False(MicrophoneAccess.IsBlockedBySettings("Allow", "Allow", "Allow"));
        Assert.True(MicrophoneAccess.IsBlockedBySettings("Deny", "Allow", null));
        Assert.True(MicrophoneAccess.IsBlockedBySettings(null, "Deny", null));
        Assert.True(MicrophoneAccess.IsBlockedBySettings("Allow", null, "Deny"));
    }
}
