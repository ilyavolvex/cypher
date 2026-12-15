namespace Cypher.Logic.Audio;

/// <summary>
/// Converts mono audio at any rate to 16 kHz for the engine, one capture buffer at a time.
///
/// The Mac converts the whole take at key up with AVAudioConverter. Here the conversion runs
/// while the audio arrives, so key up only has to flush the last few milliseconds, and the take
/// is held at 16 kHz (a third of the memory at 48 kHz).
///
/// Each output sample is a windowed-sinc interpolation of the input around its exact position
/// in input time: output n sits at input position n * inRate / 16000, with no delay. The filter
/// keeps its own history across calls, so cutting the input into chunks of any size gives the
/// same samples as converting it in one piece: no clicks at chunk borders.
/// </summary>
public sealed class StreamingResampler
{
    public const int OutputRate = 16_000;

    /// <summary>Zero crossings of the sinc on each side. 16 gives a steep edge for a cheap filter.</summary>
    private const int ZeroCrossings = 16;
    /// <summary>Kaiser window shape: about 80 dB of stopband, far under anything a microphone carries.</summary>
    private const double KaiserBeta = 8.0;
    /// <summary>Filter table points per input sample; linear interpolation between them.</summary>
    private const int TableDensity = 512;
    /// <summary>
    /// The cutoff as a share of the lower Nyquist frequency: 7.6 kHz for a 16 kHz output. Speech
    /// above that does not matter to the engine, and the margin keeps aliasing out.
    /// </summary>
    private const double CutoffShare = 0.95;

    public double InputRate { get; }
    private readonly double _step;
    /// <summary>Reach of the filter on each side, in input samples.</summary>
    private readonly double _halfWidth;
    private readonly float[] _table;

    /// <summary>Input not yet used up; <c>_history[0]</c> is input sample <c>_base</c>.</summary>
    private float[] _history = new float[4096];
    private int _historyCount;
    private long _base;
    private long _inputCount;
    private long _outputCount;

    public StreamingResampler(double inputRate)
    {
        InputRate = inputRate;
        _step = inputRate / OutputRate;
        // Cutoff in cycles per input sample.
        double cutoff = CutoffShare * 0.5 * Math.Min(1.0, OutputRate / inputRate);
        _halfWidth = ZeroCrossings / (2 * cutoff);
        int points = (int)Math.Ceiling(_halfWidth * TableDensity) + 2;
        _table = new float[points];
        double norm = Bessel0(KaiserBeta);
        for (int i = 0; i < points; i++)
        {
            double u = (double)i / TableDensity;
            double x = u / _halfWidth;
            double window = x >= 1 ? 0 : Bessel0(KaiserBeta * Math.Sqrt(1 - x * x)) / norm;
            double arg = 2 * cutoff * u;
            double sinc = u == 0 ? 1 : Math.Sin(Math.PI * arg) / (Math.PI * arg);
            _table[i] = (float)(2 * cutoff * sinc * window);
        }
    }

    /// <summary>Upper bound of the output samples <see cref="Process"/> can write for <paramref name="frames"/> input samples.</summary>
    public int MaxOutput(int frames) => (int)Math.Ceiling((frames + 2 * _halfWidth + 2) / _step) + 1;

    /// <summary>Adds input and writes every output sample whose window is now complete. Returns the count written.</summary>
    public int Process(ReadOnlySpan<float> input, Span<float> output)
    {
        Append(input);
        return Emit(output, long.MaxValue);
    }

    /// <summary>
    /// The end of the stream: writes the remaining outputs, treating the input after the end as
    /// silence. The total is ceil(input length / step), the same for any chunking.
    /// </summary>
    public int Flush(Span<float> output)
    {
        long total = (long)Math.Ceiling(_inputCount / _step - 1e-9);
        int pad = (int)Math.Ceiling(_halfWidth) + 2;
        long real = _inputCount;
        Append(new float[pad]);
        int written = Emit(output, total);
        _inputCount = real;
        return written;
    }

    private void Append(ReadOnlySpan<float> input)
    {
        if (_historyCount + input.Length > _history.Length)
            Array.Resize(ref _history, Math.Max(_history.Length * 2, _historyCount + input.Length));
        input.CopyTo(_history.AsSpan(_historyCount));
        _historyCount += input.Length;
        _inputCount += input.Length;
    }

    private int Emit(Span<float> output, long limit)
    {
        int written = 0;
        long available = _base + _historyCount;
        while (_outputCount < limit && written < output.Length)
        {
            double t = _outputCount * _step;
            long last = (long)Math.Floor(t + _halfWidth);
            if (last >= available) break;
            long first = (long)Math.Ceiling(t - _halfWidth);
            double sum = 0;
            for (long k = Math.Max(first, 0); k <= last; k++)
                sum += _history[k - _base] * Tap(t - k);
            output[written++] = (float)sum;
            _outputCount++;
        }
        // Drop the input no later output can reach.
        long keepFrom = Math.Max(0, (long)Math.Ceiling(_outputCount * _step - _halfWidth));
        int drop = (int)Math.Min(keepFrom - _base, _historyCount);
        if (drop > 0)
        {
            Array.Copy(_history, drop, _history, 0, _historyCount - drop);
            _historyCount -= drop;
            _base += drop;
        }
        return written;
    }

    private float Tap(double u)
    {
        double at = Math.Abs(u) * TableDensity;
        int i = (int)at;
        if (i + 1 >= _table.Length) return 0;
        float frac = (float)(at - i);
        return _table[i] + (_table[i + 1] - _table[i]) * frac;
    }

    /// <summary>Modified Bessel function of the first kind, order zero, by its power series.</summary>
    private static double Bessel0(double x)
    {
        double sum = 1, term = 1, half = x / 2;
        for (int k = 1; k < 50; k++)
        {
            term *= half / k * (half / k);
            sum += term;
            if (term < sum * 1e-17) break;
        }
        return sum;
    }
}
