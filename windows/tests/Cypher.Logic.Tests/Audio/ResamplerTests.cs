// Test list, written before the code:
// - downmix averages channels, for float, 16, 24 and 32-bit input and 1 to 8 channels
// - a sine through the chunked resampler (random chunk sizes, single samples included) equals the
//   one-shot result within 1e-6, for 48000, 44100, 22050 and 8000 Hz input
// - the same output stays within 1e-3 of the ideal 16 kHz sine (zero delay: output n is input time n / 16000)
// - output length is ceil(input / step) whatever the chunking
// - a tone above 8 kHz is removed (more than 60 dB down), so nothing aliases into speech
// - DC passes at gain 1

using Cypher.Logic.Audio;

namespace Cypher.Logic.Tests.Audio;

public class ResamplerTests
{
    [Fact]
    public void DownmixAveragesChannels()
    {
        var stereo = new MixFormat(48000, 2, SampleEncoding.Float32);
        var bytes = new byte[16];
        BitConverter.TryWriteBytes(bytes.AsSpan(0), 0.5f);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), 0.1f);
        BitConverter.TryWriteBytes(bytes.AsSpan(8), -1f);
        BitConverter.TryWriteBytes(bytes.AsSpan(12), 1f);
        var mono = new float[2];
        Assert.Equal(2, stereo.Downmix(bytes, mono));
        Assert.Equal(0.3f, mono[0], 6);
        Assert.Equal(0f, mono[1], 6);
    }

    [Theory]
    [InlineData(SampleEncoding.Pcm16, 1)]
    [InlineData(SampleEncoding.Pcm24, 2)]
    [InlineData(SampleEncoding.Pcm32, 6)]
    [InlineData(SampleEncoding.Float32, 8)]
    public void DownmixReadsEveryEncoding(SampleEncoding encoding, int channels)
    {
        var format = new MixFormat(44100, channels, encoding);
        // One frame: every channel at -0.5 full scale.
        var bytes = new byte[format.BytesPerFrame];
        for (int c = 0; c < channels; c++)
        {
            var s = bytes.AsSpan(c * format.BytesPerSample);
            switch (encoding)
            {
                case SampleEncoding.Pcm16: BitConverter.TryWriteBytes(s, (short)-16384); break;
                case SampleEncoding.Pcm24: s[0] = 0x00; s[1] = 0x00; s[2] = 0xC0; break;
                case SampleEncoding.Pcm32: BitConverter.TryWriteBytes(s, int.MinValue / 2); break;
                default: BitConverter.TryWriteBytes(s, -0.5f); break;
            }
        }
        var mono = new float[1];
        format.Downmix(bytes, mono);
        Assert.Equal(-0.5f, mono[0], 6);
    }

    static float[] Sine(double freq, double rate, int count, double amp = 0.5) =>
        Enumerable.Range(0, count).Select(i => (float)(amp * Math.Sin(2 * Math.PI * freq * i / rate))).ToArray();

    static float[] OneShot(float[] input, double rate)
    {
        var r = new StreamingResampler(rate);
        var output = new float[r.MaxOutput(input.Length) + r.MaxOutput(0)];
        int n = r.Process(input, output);
        n += r.Flush(output.AsSpan(n));
        return output[..n];
    }

    static float[] Chunked(float[] input, double rate, int seed)
    {
        var r = new StreamingResampler(rate);
        var random = new Random(seed);
        var result = new List<float>();
        var buffer = new float[100_000];
        for (int at = 0; at < input.Length;)
        {
            int[] choices = [1, 7, 441, 480, 512, 960, 1024, 4410, 8192];
            int size = Math.Min(choices[random.Next(choices.Length)], input.Length - at);
            int n = r.Process(input.AsSpan(at, size), buffer);
            result.AddRange(buffer[..n]);
            at += size;
        }
        result.AddRange(buffer[..r.Flush(buffer)]);
        return result.ToArray();
    }

    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    [InlineData(22050)]
    [InlineData(8000)]
    public void ChunkedEqualsOneShotAndTheIdealSine(int rate)
    {
        const double freq = 440;
        int count = rate * 2;
        var input = Sine(freq, rate, count);
        var whole = OneShot(input, rate);
        var parts = Chunked(input, rate, seed: rate);

        Assert.Equal((int)Math.Ceiling(count * 16000.0 / rate), whole.Length);
        Assert.Equal(whole.Length, parts.Length);
        Assert.True(whole.Zip(parts).Max(p => Math.Abs(p.First - p.Second)) < 1e-6);

        // Away from the two ends (where the input stops), every sample sits on the ideal sine.
        int edge = 200;
        double worst = 0;
        for (int n = edge; n < whole.Length - edge; n++)
            worst = Math.Max(worst, Math.Abs(whole[n] - 0.5 * Math.Sin(2 * Math.PI * freq * n / 16000)));
        Assert.True(worst < 1e-3, $"worst deviation {worst}");
    }

    [Fact]
    public void ToneAboveTheOutputBandIsRemoved()
    {
        var output = OneShot(Sine(12000, 48000, 48000), 48000);
        double peak = output.Skip(200).Take(output.Length - 400).Max(v => Math.Abs(v));
        Assert.True(peak < 0.5 * 1e-3, $"peak {peak}");
    }

    [Fact]
    public void DirectCurrentPassesAtUnityGain()
    {
        var output = OneShot(Enumerable.Repeat(0.25f, 44100).ToArray(), 44100);
        Assert.True(output.Skip(200).Take(output.Length - 400).All(v => Math.Abs(v - 0.25f) < 1e-4));
    }
}
