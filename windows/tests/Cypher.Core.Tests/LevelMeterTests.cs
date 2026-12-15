// Ported from dictation-own/Tests/DictationCoreTests/LevelMeterTests.swift, case for case, with
// the same synthetic audio (same generator, same seeds, same sounds).
// Test list, written before the code (Mac):
// - RMS converts to decibels, silence clamps to a finite floor
// - the splitter puts a tone in its own band, and stays valid at a headset's low sample rate
// - a fresh meter rests; silence, room noise and louder room noise all stay at rest
// - a long pause after speech does not pump the room noise up into the bars
// - a quiet voice and a loud voice both reach the top, and all bars rest between words
// - the bars move separately: neighbours are not copies, and at a loud moment heights differ
// - attack: a syllable is up within about 60 ms
// - release: every bar falls without turning back and is at rest within 350 ms
// - a held sound gives steady bars: no bar turns around
// - the windows carried over from the last take put the first syllable of the next in range
// - the histogram reports percentiles of what it was given, and nothing when empty

namespace Cypher.Core.Tests;

public class LevelMeterTests
{
    /// <summary>A low sample rate keeps the tests quick; the meter builds its filters for any rate.</summary>
    private const double Rate = 16_000.0;
    private const double Fps = 60.0;
    private const float Room = 0.00126f; // -58 dBFS

    /// <summary>White noise at <paramref name="rms"/>, deterministic (the Mac test's generator, wrapping uint arithmetic).</summary>
    internal static float[] Noise(double seconds, float rms, uint seed = 3)
    {
        var state = seed;
        var count = (int)(seconds * Rate);
        var out_ = new float[count];
        for (int i = 0; i < count; i++)
        {
            state = unchecked(state * 1_664_525 + 1_013_904_223);
            // Uniform in -1...1 has an RMS of 0.577.
            out_[i] = ((float)(state >> 8) / (float)(1 << 23) - 1) * rms / 0.577f;
        }
        return out_;
    }

    /// <summary>A sound with energy at <paramref name="partials"/> (Hz), RMS <paramref name="rms"/>, with short fades so it does not click.</summary>
    internal static float[] Sound(double[] partials, double seconds, float rms)
    {
        var count = (int)(seconds * Rate);
        var fade = (int)(0.01 * Rate);
        var out_ = new float[count];
        for (int n = 0; n < count; n++)
        {
            var t = n / Rate;
            var sum = partials.Aggregate(0.0, (acc, p) => acc + Math.Sin(2 * Math.PI * p * t));
            var edge = Math.Min(1, (double)Math.Min(n, count - 1 - n) / fade);
            out_[n] = (float)(sum / Math.Sqrt(partials.Length / 2.0) * edge) * rms;
        }
        return out_;
    }

    private static readonly double[] Ah = [120, 240, 720, 1200];
    private static readonly double[] Ee = [120, 300, 2300, 3000];
    private static readonly double[] Oo = [120, 360, 800];

    /// <summary>
    /// A sentence: sounds of 160 ms that differ in where their energy is, the first of every three
    /// stressed and the others 6 dB under it, 200 ms apart, over room noise.
    /// </summary>
    private static float[] Sentence(double seconds, float rms)
    {
        var out_ = new List<float>();
        int index = 0;
        while (out_.Count / Rate < seconds)
        {
            var level = index % 3 == 0 ? rms : rms / 2;
            switch (index % 4)
            {
                case 0: out_.AddRange(Sound(Ah, 0.16, level)); break;
                case 1: out_.AddRange(Sound(Ee, 0.16, level)); break;
                case 2: out_.AddRange(Noise(0.16, level / 2, (uint)(index + 1))); break;
                default: out_.AddRange(Sound(Oo, 0.16, level)); break;
            }
            out_.AddRange(new float[(int)(0.2 * Rate)]);
            index++;
        }
        var under = Noise(out_.Count / Rate, Room);
        return out_.Zip(under, (a, b) => a + b).ToArray();
    }

    private static float[] Mix(float[] a, float[] b) => a.Zip(b, (x, y) => x + y).ToArray();

    /// <summary>Feeds <paramref name="samples"/> a frame at a time and returns the seven levels after every frame.</summary>
    private static List<double[]> Run(LevelMeter meter, float[] samples)
    {
        var chunk = (int)(Rate / Fps);
        var frames = new List<double[]>();
        for (int start = 0; start < samples.Length - chunk + 1; start += chunk)
        {
            meter.Input(samples.AsSpan(start, chunk), Rate);
            meter.Tick(1 / Fps);
            frames.Add(meter.Levels);
        }
        return frames;
    }

    private static double Correlation(double[] a, double[] b)
    {
        double meanA = a.Average(), meanB = b.Average();
        double both = 0, squareA = 0, squareB = 0;
        foreach (var (x, y) in a.Zip(b))
        {
            both += (x - meanA) * (y - meanB);
            squareA += (x - meanA) * (x - meanA);
            squareB += (y - meanB) * (y - meanB);
        }
        return both / Math.Sqrt(squareA * squareB);
    }

    [Fact]
    public void RmsToDecibels()
    {
        Assert.True(Math.Abs(LevelMeter.Decibels(1) - 0) < 0.001);
        Assert.True(Math.Abs(LevelMeter.Decibels(0.1f) - -20) < 0.001);
        Assert.True(float.IsFinite(LevelMeter.Decibels(0)));
    }

    [Fact]
    public void SplitterSeparatesTones()
    {
        var splitter = new BandSplitter(48_000);
        Assert.Equal(7, splitter.Centres.Count);
        Assert.Equal(splitter.Centres.Order(), splitter.Centres);
        for (int band = 0; band < splitter.Centres.Count; band++)
        {
            var centre = splitter.Centres[band];
            var tone = Enumerable.Range(0, 9600).Select(i => (float)Math.Sin(2 * Math.PI * centre * i / 48_000)).ToArray();
            var powers = splitter.Powers(tone);
            Assert.Equal(band, Array.IndexOf(powers, powers.Max()));
            // A tone in the middle of a band comes through at full strength (power 0.5).
            Assert.True(Math.Abs(powers[band] - 0.5) < 0.05, $"band {band}: {powers[band]}");
        }
        // A headset in call mode: 8 kHz. Every filter must stay under half the sample rate.
        Assert.True(new BandSplitter(8000).Centres.Max() < 4000);
        var low = new BandSplitter(8000);
        Assert.All(low.Powers(Enumerable.Repeat(0.5f, 800).ToArray()), p => Assert.True(double.IsFinite(p)));
    }

    [Fact]
    public void RestsInSilenceAndRoomNoise()
    {
        Assert.Equal(new double[7], new LevelMeter().Levels);
        // Digital silence, a quiet room, a room with a fan. Thirty seconds: long enough for the
        // window to sink as far as it ever does.
        foreach (var rms in new[] { 0f, Room, Room * 3.2f })
        {
            var frames = Run(new LevelMeter(), Noise(30, rms));
            var tallest = frames.Max(f => f.Max());
            Assert.True(tallest == 0, $"bars moved on noise at {rms}");
        }
    }

    [Fact]
    public void PauseDoesNotPumpNoise()
    {
        var meter = new LevelMeter();
        Run(meter, Sentence(3, 0.05f));
        var pause = Run(meter, Noise(40, Room));
        // The last sound has half a second to fall; after that nothing but the room.
        Assert.Equal(0, pause.Skip(30).Max(f => f.Max()));
        Assert.True(meter.CurrentWindows.Overall.Floor > -52);
    }

    [Fact]
    public void QuietAndLoudVoicesBothReachTheTop()
    {
        // RMS of the stressed sounds from -38 dBFS (a quiet voice far away) to -14 dBFS.
        foreach (var rms in new[] { 0.0125f, 0.025f, 0.08f, 0.2f })
        {
            var meter = new LevelMeter();
            Run(meter, Sentence(3, rms));
            var tallest = Run(meter, Sentence(3, rms)).Select(f => f.Max()).ToList();
            Assert.True(tallest.Max() >= 0.85, $"rms {rms}: reached only {tallest.Max()}");
            // And it is motion, not a block: between the sounds every bar is back near rest.
            Assert.True(tallest.Min() <= 0.2, $"rms {rms}: never fell below {tallest.Min()}");
        }
    }

    [Fact]
    public void BarsMoveSeparately()
    {
        var meter = new LevelMeter();
        Run(meter, Sentence(3, 0.08f));
        var frames = Run(meter, Sentence(4, 0.08f));
        var alike = Enumerable.Range(0, 6).Select(bar => Correlation(frames.Select(f => f[bar]).ToArray(), frames.Select(f => f[bar + 1]).ToArray())).ToList();
        Assert.True(alike.Sum() / 6 < 0.8, $"neighbours correlate at {string.Join(", ", alike)}");
        // While the row is tall, its bars are at clearly different heights.
        var loud = frames.Where(f => f.Max() > 0.7).ToList();
        var spread = loud.Sum(f => f.Max() - f.Min()) / loud.Count;
        Assert.True(spread > 0.3, $"spread {spread}");
        // No bar is left out: each one gets above half height at some point.
        for (int bar = 0; bar < 7; bar++)
            Assert.True(frames.Max(f => f[bar]) > 0.5, $"bar {bar} stayed low");
    }

    [Fact]
    public void AttackIsFast()
    {
        var meter = new LevelMeter();
        Run(meter, Sentence(3, 0.08f));
        Run(meter, Noise(0.5, Room));
        var rise = Run(meter, Sound(Ah, 0.2, 0.08f)).Select(f => f.Max()).ToList();
        // Four frames at 60 Hz are 67 ms, of which the sound's own fade in takes 10.
        Assert.True(rise[3] >= 0.6, $"after four frames {rise[3]}");
        Assert.True(rise.Max() >= 0.85);
    }

    [Fact]
    public void ReleaseIsMonotonicAndFinishes()
    {
        var meter = new LevelMeter();
        Run(meter, Sentence(3, 0.08f));
        Run(meter, Sound(Ah, 0.4, 0.08f));
        var previous = meter.Levels;
        Assert.True(previous.Max() > 0.8);
        int? atRest = null;
        var frames = Run(meter, Noise(0.6, Room));
        for (int frame = 0; frame < frames.Count; frame++)
        {
            var now = frames[frame];
            // The first frames still hold the end of the sound in the filters.
            if (frame >= 3) for (int bar = 0; bar < 7; bar++) Assert.True(now[bar] <= previous[bar] + 1e-9);
            if (atRest is null && now.Max() == 0) atRest = frame;
            previous = now;
        }
        // Not a drop in one frame, and not a crawl.
        Assert.True(atRest is >= 6 and <= 21, $"at rest after {atRest} frames");
    }

    [Fact]
    public void HeldSoundIsSteady()
    {
        var meter = new LevelMeter();
        Run(meter, Sentence(3, 0.08f));
        // Two seconds of one sound with a little noise in it, as a held vowel has.
        var held = Mix(Sound(Ah, 2, 0.08f), Noise(2, 0.01f));
        var frames = Run(meter, held).Skip(20).ToList();
        for (int bar = 0; bar < 7; bar++)
        {
            int turns = 0;
            double direction = 0;
            foreach (var (a, b) in frames.Zip(frames.Skip(1)))
            {
                if (b[bar] == a[bar]) continue;
                var change = b[bar] - a[bar];
                if (direction != 0 && (change > 0) != (direction > 0)) turns++;
                direction = change;
            }
            Assert.True(turns <= 1, $"bar {bar} turned {turns} times on a held sound");
        }
    }

    [Fact]
    public void CarriedWindowsPutTheFirstSyllableInRange()
    {
        var first = new LevelMeter();
        Run(first, Sentence(4, 0.0125f));
        Run(first, Noise(1, Room));

        var fresh = new LevelMeter();
        var carried = new LevelMeter(first.CurrentWindows);
        var syllable = Mix(Sound(Ah, 0.1, 0.0125f), Noise(0.1, Room));
        Run(fresh, Noise(0.2, Room));
        Run(carried, Noise(0.2, Room));
        var unprepared = Run(fresh, syllable).Max(f => f.Max());
        var prepared = Run(carried, syllable).Max(f => f.Max());
        Assert.True(prepared >= 0.75, $"prepared {prepared}, unprepared {unprepared}");
        Assert.True(prepared > unprepared + 0.3);
    }

    [Fact]
    public void HistogramPercentiles()
    {
        var histogram = new LevelHistogram();
        Assert.Null(histogram.Percentile(0.5));
        // 100 buffers: 60 of room noise, 35 of speech, 5 loud.
        for (int i = 0; i < 60; i++) histogram.Add(-57.6f);
        for (int i = 0; i < 35; i++) histogram.Add(-30.2f);
        for (int i = 0; i < 5; i++) histogram.Add(-18.9f);
        Assert.Equal(100, histogram.Total);
        Assert.Equal(-58, histogram.Percentile(0.5));
        Assert.Equal(-30, histogram.Percentile(0.95));
        Assert.Equal(-19, histogram.Percentile(0.96));
        Assert.Equal(-19, histogram.Percentile(1));
        // Out of range levels land on the ends instead of trapping.
        histogram.Add(3);
        histogram.Add(-140);
        Assert.Equal(0, histogram.Percentile(1));
        Assert.Equal(-100, histogram.Percentile(0));
    }
}
