namespace Cypher.Logic.Overlay;

/// <summary>
/// An opacity change over time, evaluated per frame. The Mac animates the panel's alpha with
/// NSAnimationContext; here the window's opacity is set from this on every rendered frame.
/// </summary>
public readonly record struct Fade(double From, double To, double Start, double Duration, bool EaseOut)
{
    public static Fade Steady(double opacity) => new(opacity, opacity, 0, 0, false);

    public double At(double now)
    {
        if (Duration <= 0 || now >= Start + Duration) return To;
        double t = Math.Max(0, (now - Start) / Duration);
        return From + (To - From) * (EaseOut ? Easing.EaseOut(t) : t);
    }

    public bool IsDone(double now) => Duration <= 0 || now >= Start + Duration;
}

/// <summary>Core Animation's timing curves, for fades that match the Mac.</summary>
public static class Easing
{
    /// <summary>
    /// <c>kCAMediaTimingFunctionEaseOut</c>: the cubic Bezier with control points (0, 0) and
    /// (0.58, 1). Solves the curve's x for the time, then returns its y.
    /// </summary>
    public static double EaseOut(double time) => Bezier(0, 0, 0.58, 1, time);

    private static double Bezier(double x1, double y1, double x2, double y2, double x)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        // x(s) is monotonic for these control points, so bisection always finds s.
        double lo = 0, hi = 1, s = x;
        for (int i = 0; i < 40; i++)
        {
            s = (lo + hi) / 2;
            if (Curve(x1, x2, s) < x) lo = s; else hi = s;
        }
        return Curve(y1, y2, s);
    }

    private static double Curve(double p1, double p2, double s)
    {
        double u = 1 - s;
        return 3 * u * u * s * p1 + 3 * u * s * s * p2 + s * s * s;
    }
}
