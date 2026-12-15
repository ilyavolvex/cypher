namespace Cypher.Engine;

/// <summary>
/// 16 kHz mono samples to the normalized log-mel features Parakeet TDT 0.6B v3 was trained on
/// (NeMo's AudioToMelSpectrogramPreprocessor at inference). Every constant below and its source is
/// listed in THIRD-PARTY-NOTICES; in short: 25 ms symmetric Hann window inside a 512-point FFT,
/// 10 ms hop, centered frames padded with zeros, 0.97 pre-emphasis on the whole signal, 128 Slaney
/// mel bands from 0 to 8000 Hz, power spectrum, log with an additive 2^-24 guard, then per-band
/// mean and standard deviation over the valid frames. No dither: NeMo turns it off in eval mode.
/// </summary>
public static class MelFrontEnd
{
    public const int SampleRate = 16_000;
    public const int MelCount = 128;
    const int FftSize = 512;
    const int WindowLength = 400;
    const int Hop = 160;
    const float PreEmphasis = 0.97f;
    const double LogGuard = 1.0 / (1 << 24);
    const double StdGuard = 1e-5;
    const int Bins = FftSize / 2 + 1;

    // Static fields initialize in text order; the filter build below needs LogStep already set.
    static readonly double LogStep = Math.Log(6.4) / 27;
    static readonly double[] Window = BuildWindow();
    static readonly (int First, double[] Weights)[] Filters = BuildFilters();
    static readonly double[] Cos = new double[FftSize / 2], Sin = new double[FftSize / 2];
    static readonly int[] BitReverse = new int[FftSize];

    static MelFrontEnd()
    {
        for (int i = 0; i < FftSize / 2; i++)
        {
            Cos[i] = Math.Cos(2 * Math.PI * i / FftSize);
            Sin[i] = -Math.Sin(2 * Math.PI * i / FftSize);
        }
        int bits = (int)Math.Log2(FftSize);
        for (int i = 0; i < FftSize; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++) r |= ((i >> b) & 1) << (bits - 1 - b);
            BitReverse[i] = r;
        }
    }

    /// <summary>
    /// Features laid out as the encoder input wants them: [MelCount, frames], row major.
    /// <paramref name="validFrames"/> is the length the encoder is told; NeMo computes one frame
    /// more than that (the centered STFT) and zeroes it, and so do we.
    /// </summary>
    public static float[] Compute(ReadOnlySpan<float> samples, out int frames, out int validFrames)
    {
        int n = samples.Length;
        frames = 1 + n / Hop;
        validFrames = n / Hop;

        // Pre-emphasis runs on the whole signal before framing, as in NeMo (not per frame as in Kaldi).
        var padded = new double[n + FftSize];
        int offset = FftSize / 2;
        for (int i = 0; i < n; i++)
            padded[offset + i] = i == 0 ? samples[0] : samples[i] - PreEmphasis * (double)samples[i - 1];

        var logMel = new double[MelCount * frames];
        var re = new double[FftSize];
        var im = new double[FftSize];
        var power = new double[Bins];
        for (int t = 0; t < frames; t++)
        {
            int start = t * Hop;
            for (int i = 0; i < FftSize; i++)
            {
                re[BitReverse[i]] = padded[start + i] * Window[i];
                im[BitReverse[i]] = 0;
            }
            Fft(re, im);
            for (int k = 0; k < Bins; k++) power[k] = re[k] * re[k] + im[k] * im[k];
            for (int m = 0; m < MelCount; m++)
            {
                var (first, w) = Filters[m];
                double sum = 0;
                for (int j = 0; j < w.Length; j++) sum += w[j] * power[first + j];
                logMel[m * frames + t] = Math.Log(sum + LogGuard);
            }
        }

        // Per-band normalization over the valid frames only, unbiased variance as torch.std; the
        // frames past the valid length are set to zero, which is what NeMo's mask does.
        var features = new float[MelCount * frames];
        int valid = validFrames;
        for (int m = 0; m < MelCount; m++)
        {
            int row = m * frames;
            double mean = 0;
            for (int t = 0; t < valid; t++) mean += logMel[row + t];
            mean /= Math.Max(valid, 1);
            double var = 0;
            for (int t = 0; t < valid; t++) { double d = logMel[row + t] - mean; var += d * d; }
            var /= Math.Max(valid - 1, 1);
            double scale = 1 / (Math.Sqrt(var) + StdGuard);
            for (int t = 0; t < valid; t++) features[row + t] = (float)((logMel[row + t] - mean) * scale);
        }
        return features;
    }

    /// <summary>In-place radix-2 FFT; the input is already in bit-reversed order.</summary>
    static void Fft(double[] re, double[] im)
    {
        for (int size = 2; size <= FftSize; size <<= 1)
        {
            int half = size / 2, step = FftSize / size;
            for (int s = 0; s < FftSize; s += size)
            {
                for (int k = 0; k < half; k++)
                {
                    double c = Cos[k * step], si = Sin[k * step];
                    int a = s + k, b = a + half;
                    double tr = re[b] * c - im[b] * si;
                    double ti = re[b] * si + im[b] * c;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                }
            }
        }
    }

    /// <summary>
    /// torch.hann_window(400, periodic=False), centered in the 512-point frame with zeros on both
    /// sides, as torch.stft does when win_length is shorter than n_fft.
    /// </summary>
    static double[] BuildWindow()
    {
        var w = new double[FftSize];
        int left = (FftSize - WindowLength) / 2;
        for (int i = 0; i < WindowLength; i++)
            w[left + i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (WindowLength - 1));
        return w;
    }

    /// <summary>
    /// librosa.filters.mel(sr=16000, n_fft=512, n_mels=128, fmin=0, fmax=8000, htk=False,
    /// norm="slaney"): triangles on the Slaney mel scale, each scaled to unit area. Only the
    /// non-zero span of each triangle is kept, to skip the zeros in the per-frame product.
    /// </summary>
    static (int, double[])[] BuildFilters()
    {
        double lo = HzToMel(0), hi = HzToMel(SampleRate / 2.0);
        var edges = new double[MelCount + 2];
        for (int i = 0; i < edges.Length; i++) edges[i] = MelToHz(lo + (hi - lo) * i / (MelCount + 1));
        var filters = new (int, double[])[MelCount];
        for (int m = 0; m < MelCount; m++)
        {
            double left = edges[m], centre = edges[m + 1], right = edges[m + 2];
            double norm = 2.0 / (right - left);
            var weights = new double[Bins];
            int first = -1, last = -1;
            for (int k = 0; k < Bins; k++)
            {
                double f = k * (double)SampleRate / FftSize;
                double w = Math.Max(0, Math.Min((f - left) / (centre - left), (right - f) / (right - centre)));
                weights[k] = w * norm;
                if (w > 0) { if (first < 0) first = k; last = k; }
            }
            if (first < 0) { filters[m] = (0, []); continue; }
            filters[m] = (first, weights[first..(last + 1)]);
        }
        return filters;
    }

    // Slaney's Auditory Toolbox scale: linear below 1 kHz, logarithmic above (librosa htk=False).
    const double FSp = 200.0 / 3, MinLogHz = 1000, MinLogMel = MinLogHz / FSp;
    static double HzToMel(double hz) => hz >= MinLogHz ? MinLogMel + Math.Log(hz / MinLogHz) / LogStep : hz / FSp;
    static double MelToHz(double mel) => mel >= MinLogMel ? MinLogHz * Math.Exp(LogStep * (mel - MinLogMel)) : mel * FSp;
}
