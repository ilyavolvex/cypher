namespace Cypher.Core;

/// <summary>
/// Turns microphone audio into how far each of the pill's seven bars is raised (0 at rest, 1 at
/// full height).
///
/// Every bar has its own signal: the audio is split into seven frequency bands across the range
/// of speech, and a bar shows the loudness of one band. A vowel, an "s" and a "m" put their
/// energy in different bands, so the bars rise and fall at different moments and the outline of
/// the row keeps changing with the voice, instead of one loudness value moving all of them.
///
/// How tall the row stands comes from the loudness of the whole signal. A fixed decibel window
/// cannot size that: the same sentence arrives 20 dB apart depending on the microphone, its gain
/// and the distance of the speaker. So the loudness is read in a window that follows the
/// speaker: its top tracks the recent peaks of the voice, its bottom stays clear of the room's
/// noise. Within it the level is read in decibels, which is how loudness is heard. Without
/// speech in that window every bar rests.
///
/// How that height is shared out among the bars comes from the bands: a bar gets the full height
/// while its band is as strong, next to the whole signal, as it ever is in this voice, and less
/// the further it is below that. What "as strong as it ever is" means for a band is learned
/// slowly, over seconds (a voice has far less energy at 4 kHz than at 400 Hz, and microphones
/// differ). Slowly on purpose: a measure that followed each band quickly would call every band
/// strong whenever it sounds, and all seven bars would stand at full height together.
/// </summary>
public sealed class LevelMeter
{
    public const int BarCount = 7;
    /// <summary>
    /// Quieter than this counts as silence when the recorder adds up how much of a take was
    /// voiced. The bars do not use it; their floor adapts (see <see cref="Range"/>).
    /// </summary>
    public const float SilenceDecibels = -42;

    /// <summary>The window one level is read in, in dBFS.</summary>
    /// <param name="Peak">Follows the loudest recent speech.</param>
    /// <param name="Noise">Follows the quietest recent sound: the room.</param>
    public record struct Range(double Peak, double Noise)
    {
        /// <summary>
        /// The level that raises a bar fully. A little under the peak, so stressed syllables
        /// reach the top instead of only the single loudest one.
        /// </summary>
        public readonly double Full => Peak - Headroom;

        /// <summary>
        /// The level at and below which a bar rests. Normally <c>Span</c> under <see cref="Full"/>;
        /// higher when the room is noisy, so that noise stays under it; but never so high that
        /// speech has less than <c>NarrowestSpan</c> to move in.
        /// </summary>
        public readonly double Floor => Math.Min(Math.Max(Full - Span, Noise + NoiseMargin), Full - NarrowestSpan);
    }

    /// <summary>
    /// The window of the whole signal and the shift of each of the seven bands (dB, lowest band
    /// first; negative, since a band holds only part of the signal). Kept from one dictation to
    /// the next (see the constructor) so the first word of a take is already shown at the right size.
    /// </summary>
    public sealed record Windows(Range Overall, IReadOnlyList<double> Shifts)
    {
        /// <summary>A guess for the very first dictation: a normal voice at a laptop microphone.</summary>
        public static readonly Windows Typical = new(new Range(-26, -60), [-10, -5, -4, -7, -10, -13, -16]);

        // Value equality over the shifts, as Swift's synthesized Equatable compares arrays.
        public bool Equals(Windows? other) => other is not null && Overall == other.Overall && Shifts.SequenceEqual(other.Shifts);
        public override int GetHashCode() => HashCode.Combine(Overall, Shifts.Count);
    }

    // The windows. Tuned on synthetic speech at sample peaks of -30, -20 and -10 dBFS over room
    // noise (the Mac app's `RenderScreens pillv6` prints the numbers).
    internal const double Headroom = 1.0;
    /// <summary>
    /// Decibels from rest to full. Syllables of one sentence differ by 10 to 15 dB, so this keeps
    /// the quiet ones visible without the loud ones all hitting the top.
    /// </summary>
    internal const double Span = 16.0;
    internal const double NarrowestSpan = 9.0;
    /// <summary>The floor stays this far above the room noise. Noise is not steady; this covers its bumps.</summary>
    internal const double NoiseMargin = 9.0;
    /// <summary>
    /// The peak never adapts below this, nor below the level at which the window above the noise
    /// would get narrower than <see cref="NarrowestSpan"/> (see <c>Channel.Adapt</c>). Without a
    /// limit a long pause would let it sink until the room noise filled the bars.
    /// </summary>
    internal const double LowestPeak = -45.0;
    /// <summary>
    /// The peak rises towards a louder level with this time constant: fast enough that the first
    /// syllable of a louder voice is already in range, slow enough that a single click does not
    /// carry it all the way.
    /// </summary>
    internal const double PeakRise = 0.05;
    /// <summary>
    /// While the voice keeps coming close to the peak, the peak sinks slowly (dB per second). A
    /// fast fall here would lift every syllable to the top and flatten the difference between
    /// stressed and unstressed ones.
    /// </summary>
    internal const double PeakFall = 3.0;
    /// <summary>
    /// "Close" is within this many decibels of the peak, and "keeps" is within this many seconds
    /// of speech. Once the level has stayed lower for longer, the speaker has become quieter (or
    /// the peak came from a cough or a click) and the peak sinks fast to find the voice again.
    /// </summary>
    internal const double NearPeak = 4.0;
    internal const double NearPeakPatience = 0.5;
    internal const double PeakFallWhenLost = 14.0;
    /// <summary>
    /// In a pause it barely sinks: the speaker has not changed, and the range found for the voice
    /// should still be there when the next sentence starts.
    /// </summary>
    internal const double PeakFallInPause = 1.0;
    /// <summary>
    /// The noise estimate drops to a quieter level almost at once and creeps up slowly (dB per
    /// second), so the gaps between words keep it down at the level of the room. It still has to
    /// creep faster than the peak sinks in a pause, or a noisy room would catch up with the
    /// window before the estimate has learned it.
    /// </summary>
    internal const double NoiseDrop = 0.05;
    internal const double NoiseCreep = 2.0;
    internal const double NoiseLimitLow = -100.0, NoiseLimitHigh = -30.0;

    // The bands.
    /// <summary>
    /// The band each bar shows, left to right (0 is the lowest band). Neighbouring bands rise and
    /// fall together more than distant ones, so neighbouring bars get bands that are apart.
    /// </summary>
    public static readonly IReadOnlyList<int> BandOfBar = [0, 3, 5, 1, 4, 2, 6];
    /// <summary>
    /// A band's shift is its strongest usual showing next to the whole signal, in dB. It rises
    /// towards a stronger showing with this time constant and sinks at this rate (dB per second)
    /// otherwise, both only while there is speech. Slow on purpose, see the note at the top.
    /// </summary>
    internal const double ShiftRise = 0.25;
    internal const double ShiftFall = 0.8;
    internal const double ShiftLimitLow = -45.0, ShiftLimitHigh = 0.0;
    /// <summary>
    /// A bar is at the full height of the row when its band is this close to its strongest usual
    /// showing, and loses height over this many decibels below that, down to <see cref="LeastShare"/>
    /// of the row's height. Never to nothing: a bar that dropped out during a loud vowel would
    /// leave a hole in the row.
    /// </summary>
    internal const double ShowingHeadroom = 0.0;
    internal const double ShowingSpan = 9.0;
    internal const double LeastShare = 0.2;
    /// <summary>
    /// When no band is even this strong (a sound unlike the voice so far), the row is not
    /// stretched all the way; dividing by almost nothing would turn noise into tall bars.
    /// </summary>
    internal const double WeakestLeader = 0.4;
    /// <summary>
    /// A bar's share of the height moves towards its new value with this time constant. The
    /// strength of a single band wobbles from frame to frame far more than the loudness of the
    /// whole signal; unsmoothed, that wobble is the pixel flicker at the ends of the bars.
    /// </summary>
    internal const double ShareGlide = 0.05;

    // The motion of one bar.
    /// <summary>Rise: with the smoothing below, a syllable is up within about 50 ms.</summary>
    public const double Attack = 0.008;
    /// <summary>
    /// That speed is for a real rise, of at least <see cref="ClearRise"/> of the full height. A
    /// smaller one is followed more slowly, down to this time constant for the smallest: a held
    /// sound wobbles in every band, and chasing each wobble at full speed is what makes a bar jitter.
    /// </summary>
    internal const double GentleAttack = 0.09;
    internal const double ClearRise = 0.15;
    /// <summary>
    /// Fall: an exponential with this time constant, so a bar drops quickly at first and then
    /// eases; from full height to rest in about a quarter of a second.
    /// </summary>
    public const double Release = 0.07;
    /// <summary>
    /// The fall is never slower than this (share of the full height per second). An exponential
    /// fall alone crawls through its last pixels, which reads as the bars fidgeting at rest.
    /// </summary>
    internal const double SlowestFall = 2.0;
    /// <summary>
    /// A lower level only starts the fall after this long. Dips of a frame or two inside a sound
    /// (a band's loudness wobbles more than the whole signal's) would show as a twitch.
    /// </summary>
    public const double Hold = 0.05;
    /// <summary>
    /// A bar ignores movements of its envelope smaller than this (share of the full height; 0.08
    /// is 1.3 pt). It turns around only when the envelope has come back by that much, so a level
    /// that wobbles a little cannot make the end of a bar flicker by a pixel.
    /// </summary>
    internal const double Play = 0.1;
    /// <summary>
    /// The result is smoothed once more with this time constant. It rounds the corners of the
    /// motion: a bar eases into every change of direction instead of flipping within a frame.
    /// </summary>
    public const double Smoothing = 0.02;

    /// <summary>The loudness of the whole signal with its window.</summary>
    internal struct Channel
    {
        public Range Range;
        public double? Latest;
        /// <summary>Seconds of speech since the level was last near the peak.</summary>
        public double SinceNearPeak;

        public Channel(Range range) { Range = range; Latest = null; SinceNearPeak = 0; }

        /// <summary>
        /// Moves the window after <paramref name="dt"/> seconds at the latest level and returns
        /// that level's place in it, 0 to 1.
        /// </summary>
        public double Adapt(double dt)
        {
            if (Latest is not { } db) return 0;
            if (db < Range.Noise)
                Range.Noise += (db - Range.Noise) * (1 - Math.Exp(-dt / NoiseDrop));
            else
                Range.Noise += Math.Min(NoiseCreep * dt, db - Range.Noise);
            Range.Noise = Math.Min(Math.Max(Range.Noise, NoiseLimitLow), NoiseLimitHigh);

            if (db > Range.Peak)
            {
                Range.Peak += (db - Range.Peak) * (1 - Math.Exp(-dt / PeakRise));
                SinceNearPeak = 0;
            }
            else if (db > Range.Floor)
            {
                SinceNearPeak = db > Range.Peak - NearPeak ? 0 : SinceNearPeak + dt;
                Range.Peak -= (SinceNearPeak > NearPeakPatience ? PeakFallWhenLost : PeakFall) * dt;
            }
            else
            {
                Range.Peak -= PeakFallInPause * dt;
            }
            Range.Peak = Math.Max(Math.Max(Range.Peak, LowestPeak), Range.Noise + NoiseMargin + NarrowestSpan + Headroom);

            var floor = Range.Floor;
            return Math.Min(Math.Max((db - floor) / (Range.Full - floor), 0), 1);
        }
    }

    /// <summary>One bar: follows its target with a fast rise, a hold, an eased fall, then the smoothing.</summary>
    internal struct Bar
    {
        public double Envelope;
        public double SinceHigh;
        /// <summary>Where the envelope last dragged the bar to (see <see cref="Play"/>).</summary>
        public double Anchor;
        public double Shown;

        public void Move(double target, double dt)
        {
            if (target >= Envelope)
            {
                var clear = Math.Min((target - Envelope) / ClearRise, 1);
                var tau = GentleAttack + (Attack - GentleAttack) * clear;
                Envelope += (target - Envelope) * (1 - Math.Exp(-dt / tau));
                SinceHigh = 0;
            }
            else
            {
                SinceHigh += dt;
                if (SinceHigh > Hold)
                {
                    var fall = Math.Max((Envelope - target) * (1 - Math.Exp(-dt / Release)), SlowestFall * dt);
                    Envelope = Math.Max(Envelope - fall, target);
                }
            }
            // Play: the bar is dragged along only once the envelope has moved `Play` away from
            // where it last dragged it, like a peg in a slot.
            var slack = Play / 2;
            if (Envelope > Anchor + slack) Anchor = Envelope - slack;
            else if (Envelope < Anchor - slack) Anchor = Envelope + slack;
            // Rest is exact (the slot would stop half its width short), and so is the top.
            var wanted = Envelope == 0 ? 0 : Math.Min(Anchor / (1 - slack), 1);
            Shown += (wanted - Shown) * (1 - Math.Exp(-dt / Smoothing));
            // An exponential approach never arrives; end it once it is far below a pixel.
            if (Math.Abs(wanted - Shown) < 0.002) Shown = wanted;
        }
    }

    private Channel _overall;
    private readonly double[] _shifts;
    /// <summary>Latest level of each band in dBFS, lowest band first.</summary>
    private double[]? _inBand;
    /// <summary>The share of the row's height each bar has, left to right, smoothed.</summary>
    private readonly double[] _shares = Enumerable.Repeat(1.0, BarCount).ToArray();
    private readonly Bar[] _bars = new Bar[BarCount];
    private BandSplitter? _splitter;

    /// <summary><paramref name="windows"/> is where the previous dictation left them, or the typical ones.</summary>
    public LevelMeter(Windows? windows = null)
    {
        windows ??= Windows.Typical;
        _overall = new Channel(windows.Overall);
        _shifts = windows.Shifts.ToArray();
    }

    /// <summary>A copy, so the caller can keep it for the next dictation while this meter goes on.</summary>
    public Windows CurrentWindows => new(_overall.Range, _shifts.ToArray());

    /// <summary>Converts a linear RMS amplitude (0 to 1) to decibels full scale.</summary>
    public static float Decibels(float rms) => 20 * MathF.Log10(MathF.Max(rms, 1e-7f));

    /// <summary>Feeds the audio captured since the last frame.</summary>
    public void Input(ReadOnlySpan<float> samples, double sampleRate)
    {
        if (samples.IsEmpty) return;
        if (_splitter is null || _splitter.SampleRate != sampleRate) _splitter = new BandSplitter(sampleRate);
        // Summed in float, as on the Mac, so the level comes out the same to the last bit.
        float power = 0;
        foreach (var sample in samples) power += sample * sample;
        _overall.Latest = Decibels(MathF.Sqrt(power / samples.Length));
        _inBand = _splitter.Powers(samples).Select(p => 10 * Math.Log10(Math.Max(p, 1e-14))).ToArray();
    }

    /// <summary>Advances time by <paramref name="dt"/> seconds.</summary>
    public void Tick(double dt)
    {
        // Nothing to adapt to before the microphone has delivered anything.
        if (_overall.Latest is not { } db || _inBand is null || !(dt > 0)) return;
        var level = _overall.Adapt(dt);
        var share = new double[_inBand.Length];
        for (int band = 0; band < _inBand.Length; band++)
        {
            // How strong the band is next to the whole signal right now.
            var showing = _inBand[band] - db;
            if (level > 0)
            {
                if (showing > _shifts[band])
                    _shifts[band] += (showing - _shifts[band]) * (1 - Math.Exp(-dt / ShiftRise));
                else
                    _shifts[band] -= ShiftFall * dt;
                _shifts[band] = Math.Min(Math.Max(_shifts[band], ShiftLimitLow), ShiftLimitHigh);
            }
            share[band] = Math.Min(Math.Max((showing - _shifts[band] + ShowingHeadroom + ShowingSpan) / ShowingSpan, 0), 1);
        }
        // The strongest band of the moment gets the whole height of the row, so the row is as
        // tall as the voice is loud whatever the sound; the others stand below it.
        var strongest = Math.Max(share.Length > 0 ? share.Max() : 1, WeakestLeader);
        for (int band = 0; band < share.Length; band++)
            share[band] = LeastShare + (1 - LeastShare) * share[band] / strongest;
        for (int bar = 0; bar < _bars.Length; bar++)
        {
            // The shares glide; only the loudness is allowed to jump (a syllable starting).
            _shares[bar] += (share[BandOfBar[bar]] - _shares[bar]) * (1 - Math.Exp(-dt / ShareGlide));
            _bars[bar].Move(level * _shares[bar], dt);
        }
    }

    /// <summary>How far each bar is raised, left to right: 0 is the resting height, 1 the full height.</summary>
    public double[] Levels => _bars.Select(b => b.Shown).ToArray();
}

/// <summary>
/// Splits audio into seven bands across the range of speech, each as wide as the next in musical
/// terms (the same ratio from its lower to its upper edge). One band-pass filter of second order
/// per band: cheap enough to run on every frame's audio, and its soft edges are welcome, since a
/// hard split would make a sliding formant jump from bar to bar.
/// </summary>
public sealed class BandSplitter
{
    public const double Lowest = 90.0, Highest = 4500.0;
    public double SampleRate { get; }
    /// <summary>Centre frequency of each band, lowest first.</summary>
    public IReadOnlyList<double> Centres { get; }

    /// <summary>
    /// The power of each band is averaged over about this long (a running average that forgets
    /// exponentially). Without it the answer would depend on how much audio happens to arrive
    /// per frame, and a 10 ms piece holds barely one period of a low voice.
    /// </summary>
    public const double Averaging = 0.025;

    /// <summary>
    /// Filter coefficients (b0, a1, a2; b1 is 0 and b2 is -b0), the two samples of state and the
    /// running average of the output power.
    /// </summary>
    private struct Filter
    {
        public double B0, A1, A2, Z1, Z2, Power;
    }

    private readonly Filter[] _filters;

    public BandSplitter(double sampleRate)
    {
        SampleRate = sampleRate;
        int count = LevelMeter.BarCount;
        var ratio = Math.Pow(Highest / Lowest, 1 / (double)count);
        // A filter this wide passes its band and falls off beyond the edges.
        var q = Math.Sqrt(ratio) / (ratio - 1);
        // A microphone in a low-rate mode (a headset at 8 or 16 kHz) cannot carry the top bands;
        // they are moved down so the filters stay valid.
        Centres = Enumerable.Range(0, count).Select(i => Math.Min(Lowest * Math.Pow(ratio, i + 0.5), sampleRate * 0.45)).ToArray();
        _filters = Centres.Select(centre =>
        {
            var w = 2 * Math.PI * centre / sampleRate;
            var alpha = Math.Sin(w) / (2 * q);
            return new Filter { B0 = alpha / (1 + alpha), A1 = -2 * Math.Cos(w) / (1 + alpha), A2 = (1 - alpha) / (1 + alpha) };
        }).ToArray();
    }

    /// <summary>
    /// Power in each band at the end of <paramref name="samples"/>. The filters and averages keep
    /// their state, so consecutive calls treat the audio as one stream.
    /// </summary>
    public double[] Powers(ReadOnlySpan<float> samples)
    {
        var forget = 1 - Math.Exp(-1 / (Averaging * SampleRate));
        for (int index = 0; index < _filters.Length; index++)
        {
            var f = _filters[index];
            foreach (var sample in samples)
            {
                // Transposed direct form II.
                double x = sample;
                var y = f.B0 * x + f.Z1;
                f.Z1 = -f.A1 * y + f.Z2;
                f.Z2 = -f.B0 * x - f.A2 * y;
                f.Power += (y * y - f.Power) * forget;
            }
            _filters[index] = f;
        }
        return _filters.Select(f => f.Power).ToArray();
    }
}

/// <summary>
/// Collects the levels of a take's audio buffers, to report where its level sat (see the timing
/// log). A fixed table of counts, one per decibel, so that adding a level on the real-time audio
/// thread never allocates.
/// </summary>
public sealed class LevelHistogram
{
    /// <summary>Levels from -100 dBFS (and quieter) to 0, one count per whole decibel.</summary>
    private readonly int[] _counts = new int[101];
    public int Total { get; private set; }

    public void Add(float decibels)
    {
        // Swift's rounded() takes halves away from zero; .NET's default would round them to even.
        _counts[(int)MathF.Min(MathF.Max(-MathF.Round(decibels, MidpointRounding.AwayFromZero), 0), 100)] += 1;
        Total += 1;
    }

    /// <summary>
    /// The level that <paramref name="fraction"/> (0 to 1) of the buffers were at or below, in
    /// whole dBFS. Null when nothing was added.
    /// </summary>
    public int? Percentile(double fraction)
    {
        if (Total == 0) return null;
        var wanted = Math.Max(1, (int)Math.Ceiling(fraction * Total));
        int seen = 0;
        // The table runs from loud (index 0) to quiet, so count up from the quiet end.
        for (int index = _counts.Length - 1; index >= 0; index--)
        {
            seen += _counts[index];
            if (seen >= wanted) return -index;
        }
        return 0;
    }
}
