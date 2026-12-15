// Test list, written before the code. The seven bands are Core's BandSplitter, a verbatim port of
// the Mac's (second-order band-pass filters, not an FFT). These check it at the device rates the
// Windows meter feeds it, with synthetic tones:
// - a tone at each band's centre is strongest in that band, at 48000, 44100 and 16000 Hz
// - the centres are the Mac's: 90 Hz to 4500 Hz in seven equal ratios, the first at 90 * ratio^0.5
// - a speech-like signal through LevelMeter raises the bars, silence leaves them at rest

using Cypher.Core;

namespace Cypher.Logic.Tests.Audio;

public class BandTests
{
    [Theory]
    [InlineData(48000)]
    [InlineData(44100)]
    [InlineData(16000)]
    public void ToneAtEachCentreIsStrongestInItsBand(int rate)
    {
        var centres = new BandSplitter(rate).Centres;
        for (int band = 0; band < centres.Count; band++)
        {
            var splitter = new BandSplitter(rate);
            var tone = Enumerable.Range(0, rate / 4).Select(i => (float)(0.3 * Math.Sin(2 * Math.PI * centres[band] * i / rate))).ToArray();
            var powers = splitter.Powers(tone);
            Assert.Equal(band, Array.IndexOf(powers, powers.Max()));
        }
    }

    [Fact]
    public void CentresAreTheMacs()
    {
        var ratio = Math.Pow(4500.0 / 90, 1 / 7.0);
        var centres = new BandSplitter(48000).Centres;
        Assert.Equal(90 * Math.Sqrt(ratio), centres[0], 9);
        Assert.Equal(90 * Math.Pow(ratio, 6.5), centres[6], 9);
    }

    [Fact]
    public void SpeechRaisesBarsAndSilenceRests()
    {
        var meter = new LevelMeter();
        const int rate = 48000, frame = 800; // 60 fps
        var random = new Random(1);
        double t = 0;
        double tallest = 0;
        for (int f = 0; f < 60; f++)
        {
            // A vowel-like buzz: 140 Hz with harmonics, at -14 dBFS peaks.
            var chunk = new float[frame];
            for (int i = 0; i < frame; i++, t += 1.0 / rate)
                chunk[i] = (float)(0.2 * (Math.Sin(2 * Math.PI * 140 * t) + 0.5 * Math.Sin(2 * Math.PI * 700 * t) + 0.3 * Math.Sin(2 * Math.PI * 2200 * t)) / 1.8
                                   + 0.001 * (random.NextDouble() - 0.5));
            meter.Input(chunk, rate);
            meter.Tick(1.0 / 60);
            tallest = Math.Max(tallest, meter.Levels.Max());
        }
        Assert.True(tallest > 0.5, $"tallest {tallest}");

        var rest = new LevelMeter();
        for (int f = 0; f < 60; f++)
        {
            rest.Input(new float[frame], rate);
            rest.Tick(1.0 / 60);
        }
        Assert.All(rest.Levels, l => Assert.Equal(0, l));
    }
}
