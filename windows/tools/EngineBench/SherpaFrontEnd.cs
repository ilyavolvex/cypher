/// <summary>
/// The features sherpa-onnx 2.0.3 computes for its NeMo transducers (kaldi-native-fbank 1.23.1 with
/// the options sherpa sets in OfflineRecognizerTransducerNeMoImpl::PostInit and OfflineStream). Used
/// only to prove the decode loop: with the same features, our decode must give sherpa's text.
/// Differences from NeMo: a Povey window over 400 samples at the start of the 512-point frame,
/// pre-emphasis inside each frame, Kaldi framing (reflection at the edges, round(n / 160) frames),
/// mel bands up to 7600 Hz, and population variance over all frames.
/// </summary>
public static class SherpaFrontEnd
{
    const int Fft = 512, Length = 400, Hop = 160, Mels = 128, Bins = Fft / 2 + 1;
    static readonly double[] Window = Enumerable.Range(0, Length)
        .Select(i => Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Length - 1)), 0.85)).ToArray();
    static readonly (int First, double[] W)[] Filters = BuildFilters();

    public static float[] Compute(float[] x, out int frames)
    {
        int n = x.Length;
        frames = (n + Hop / 2) / Hop;
        var logMel = new double[frames, Mels];
        var frame = new double[Length];
        for (int t = 0; t < frames; t++)
        {
            int start = t * Hop + Hop / 2 - Length / 2;
            for (int s = 0; s < Length; s++)
            {
                int i = s + start;
                while (i < 0 || i >= n) i = i < 0 ? -i - 1 : 2 * n - 1 - i;
                frame[s] = x[i];
            }
            for (int s = Length - 1; s > 0; s--) frame[s] -= 0.97 * frame[s - 1];
            frame[0] -= 0.97 * frame[0];
            var power = new double[Bins];
            for (int k = 0; k < Bins; k++)
            {
                double re = 0, im = 0;
                for (int s = 0; s < Length; s++)
                {
                    double v = frame[s] * Window[s], a = -2 * Math.PI * k * s / Fft;
                    re += v * Math.Cos(a); im += v * Math.Sin(a);
                }
                power[k] = re * re + im * im;
            }
            for (int m = 0; m < Mels; m++)
            {
                double sum = 0;
                var (first, w) = Filters[m];
                for (int j = 0; j < w.Length; j++) sum += w[j] * power[first + j];
                logMel[t, m] = Math.Log(sum + 1.0 / (1 << 24));
            }
        }
        var features = new float[Mels * frames];
        for (int m = 0; m < Mels; m++)
        {
            double mean = 0, var = 0;
            for (int t = 0; t < frames; t++) mean += logMel[t, m];
            mean /= frames;
            for (int t = 0; t < frames; t++) var += (logMel[t, m] - mean) * (logMel[t, m] - mean);
            double inv = 1 / (Math.Sqrt(var / frames) + 1e-5);
            for (int t = 0; t < frames; t++) features[m * frames + t] = (float)((logMel[t, m] - mean) * inv);
        }
        return features;
    }

    static (int, double[])[] BuildFilters()
    {
        static double Mel(double f) => f <= 1000 ? f * 3 / 200.0 : 15 + 27 / Math.Log(6.4) * Math.Log(f / 1000);
        static double Hz(double m) => m <= 15 ? 200.0 / 3 * m : 1000 * Math.Exp((m - 15) * Math.Log(6.4) / 27);
        double lo = Mel(0), hi = Mel(7600), delta = (hi - lo) / (Mels + 1);
        var result = new (int, double[])[Mels];
        for (int b = 0; b < Mels; b++)
        {
            double l = Hz(lo + b * delta), c = Hz(lo + (b + 1) * delta), r = Hz(lo + (b + 2) * delta);
            var w = new double[Bins];
            int first = -1, last = -1;
            for (int i = 0; i < Bins; i++)
            {
                double hz = 16000.0 / Fft * i;
                if (hz > l && hz < r)
                {
                    w[i] = (hz <= c ? (hz - l) / (c - l) : (r - hz) / (r - c)) * 2 / (r - l);
                    if (first < 0) first = i;
                    last = i;
                }
            }
            result[b] = first < 0 ? (0, []) : (first, w[first..(last + 1)]);
        }
        return result;
    }
}
