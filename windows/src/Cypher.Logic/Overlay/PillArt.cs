namespace Cypher.Logic.Overlay;

/// <summary>What the pill shows. Mac: <c>PillContent</c>.</summary>
public abstract record PillContent
{
    private PillContent() { }

    /// <summary>
    /// Recording: bar heights in units, left to right. The mark is plain white. <c>Locked</c>: the
    /// take runs hands free (double-tap), and the mark's opening is closed (see <see cref="PillArt.LockSegment"/>).
    /// </summary>
    public sealed record Bars(IReadOnlyList<double> Heights, bool Locked = false) : PillContent;

    /// <summary>
    /// Processing: the bars rest, dimmed, and a bright point travels round the mark. <c>Wave</c>
    /// is its position in segments along the stroke of the C (0 the first segment, 7 the opening).
    /// </summary>
    public sealed record Processing(double Wave) : PillContent;

    /// <summary>Key held, microphone not delivering yet: mark and bars rest dimmed and nothing moves.</summary>
    public sealed record Starting : PillContent;

    public static readonly PillContent Resting = new Bars(Enumerable.Repeat(PillMetrics.MinBarHeight, PillMetrics.BarCount).ToArray());
}

/// <summary>
/// The pill's colours and motion numbers, copied from <c>Pill.swift</c> (<c>PillArt</c>), and the
/// shapes of the mark. Strictly white and black at various opacities.
/// </summary>
public static class PillArt
{
    /// <summary>Near black, opaque: sRGB 13/255.</summary>
    public const double FillWhite = 13.0 / 255;

    /// <summary>
    /// Edge brightness as white alpha by depth from the top: brightest along the top, settling to
    /// a faint hairline from 15 down. The last stop sits at the surface's height.
    /// </summary>
    public static readonly IReadOnlyList<(double Depth, double Alpha)> EdgeStops = [(0, 0.18), (4, 0.17), (12, 0.11), (15, 0.066)];
    public const double EdgeBottomAlpha = 0.066;

    /// <summary>
    /// Processing brightness: the level of everything at rest, what the travelling point adds at
    /// its centre, and how many segments it reaches to either side. With a reach of 2 one segment
    /// is white and its two neighbours half way; a single lit segment would read as a spinner.
    /// </summary>
    public const double RestAlpha = 0.35;
    public const double PeakAlpha = 0.65;
    public const double WaveReach = 2.0;
    /// <summary>Segments per second. Eight positions (seven segments and the opening), so a lap is one second.</summary>
    public const double WaveSpeed = 8.0;
    public const double RingPositions = 8.0;

    /// <summary>The soft shadow: 2 down, a blur of about 2 sigma, 0.65 black at full strength.</summary>
    public const double ShadowStrength = 0.65, ShadowSigma = 2.0, ShadowDrop = 2;
    /// <summary>Normal distribution quantiles for 12 equal steps, widest outline first.</summary>
    public static readonly IReadOnlyList<double> ShadowQuantiles =
        [1.732, 1.150, 0.812, 0.549, 0.319, 0.105, -0.105, -0.319, -0.549, -0.812, -1.150, -1.732];

    /// <summary>
    /// Where the bright point is this long after processing began. It starts on the first
    /// segment, so even a very short wait shows a lit mark, and passes the opening between laps.
    /// </summary>
    public static double Wave(double seconds) => (seconds * WaveSpeed) % RingPositions;

    /// <summary>
    /// Brightness of one segment: the resting level plus a triangle that peaks where the wave is.
    /// Distance is measured round the ring, so leaving the last segment is arriving at the first.
    /// </summary>
    public static double SegmentAlpha(int index, double wave)
    {
        // Swift's truncatingRemainder is C#'s %: both keep the sign of the dividend.
        var apart = Math.Abs(index - wave) % RingPositions;
        var distance = Math.Min(apart, RingPositions - apart);
        return RestAlpha + PeakAlpha * Math.Max(0, 1 - distance / WaveReach);
    }

    /// <summary>
    /// The seven segments of the Cypher mark as four-point polygons in a square of
    /// <paramref name="size"/>, y pointing DOWN, in the order a C is written: from the upper end of
    /// the opening, over the top, down the left side and round to the lower end.
    ///
    /// The mark is an octagonal ring whose eighth side, on the right, is left out. A segment is
    /// one side of the ring, cut back at both ends by half a gap measured across the gap. Built
    /// as on the Mac (y up), then flipped.
    /// </summary>
    public static Point[][] MarkSegments(double size, double ring, double gap)
    {
        var segments = new Point[7][];
        for (int position = 1; position <= 7; position++) segments[position - 1] = Side(size, ring, gap, position);
        return segments;
    }

    /// <summary>
    /// The locked sign: the eighth side of the ring, the one the C leaves out, cut exactly like
    /// the other seven. With it the C closes into a full ring while a take runs hands free: a
    /// change of shape in the mark's own language, with no colour, glow or text, and nothing
    /// that moves. Same square and coordinates as <see cref="MarkSegments"/>.
    /// </summary>
    public static Point[] LockSegment(double size, double ring, double gap) => Side(size, ring, gap, 0);

    /// <summary>Side <paramref name="position"/> of the octagonal ring (0 the right side, counting anticlockwise on the Mac's y-up axes).</summary>
    private static Point[] Side(double size, double ring, double gap, int position)
    {
        double outer = size / 2, inner = outer - ring;
        double half = Math.PI / 8;
        double side = Math.Tan(half), cut = gap / 2 / Math.Cos(half);
        var corners = new[]
        {
            (outer, -(outer * side - cut)), (outer, outer * side - cut),
            (inner, inner * side - cut), (inner, -(inner * side - cut)),
        };
        double turn = position * Math.PI / 4, cos = Math.Cos(turn), sin = Math.Sin(turn);
        return corners.Select(c =>
        {
            double x = outer + c.Item1 * cos - c.Item2 * sin;
            double yUp = outer + c.Item1 * sin + c.Item2 * cos;
            return new Point(x, size - yUp);
        }).ToArray();
    }
}

public readonly record struct Point(double X, double Y);
