namespace Cypher.Logic.Overlay;

/// <summary>A rounded rectangle in device pixels, y down.</summary>
public readonly record struct RoundRect(double X, double Y, double Width, double Height, double Radius)
{
    public RoundRect Inflate(double by) => new(X - by, Y - by, Width + 2 * by, Height + 2 * by, Radius + by);
}

/// <summary>A filled shape in white (or black for the shadow) at an opacity.</summary>
public readonly record struct Layer(RoundRect Rect, double Alpha);

/// <summary>One segment of the mark: a polygon in device pixels, white at <c>Alpha</c>.</summary>
public sealed record Segment(Point[] Points, double Alpha);

/// <summary>
/// The pill's (or the toast's) surface: the stacked shadow (black), the near-black fill, and the
/// edge ring between <c>Outer</c> and <c>Inner</c> filled with a vertical white gradient whose
/// stops are at absolute y positions.
/// </summary>
public sealed record Surface(IReadOnlyList<Layer> Shadow, RoundRect Outer, RoundRect Inner, double FillWhite,
                             IReadOnlyList<(double Y, double Alpha)> EdgeStops);

/// <summary>
/// Everything one frame of the pill draws, in device pixels with y down, relative to the
/// window's top left (the window includes the shadow margin). The WPF window and the PNG preview
/// both draw exactly this list, so the preview proves what Windows puts on screen.
/// </summary>
/// <remarks>
/// Pixel snapping: at 100 and 200 percent every number equals the Mac's at 1x and 2x. At 125,
/// 150 and 175 percent the pill's size, the mark's square and ring, and the bars' width and pitch
/// are rounded to whole pixels, so edges stay crisp instead of falling between pixels; the bar
/// row stays centred on its exact place. The edge ring is <c>round(scale)</c> pixels, never less than one.
/// </remarks>
public sealed record PillScene(int WindowWidth, int WindowHeight, Surface Surface,
                               IReadOnlyList<Segment> Mark, IReadOnlyList<Layer> Bars)
{
    /// <summary>Swift's <c>rounded()</c>: halves away from zero.</summary>
    public static double R(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

    /// <summary>Pixel size of the pill and its margin at <paramref name="scale"/>.</summary>
    public static (int Width, int Height, int Margin) Size(double scale) =>
        ((int)R(PillMetrics.Width * scale), (int)R(PillMetrics.Height * scale), (int)R(PillMetrics.Margin * scale));

    public static PillScene Build(PillContent content, double scale)
    {
        var (w, h, m) = Size(scale);
        var surface = BuildSurface(m, m, w, h, scale);

        double? wave = null;
        bool dimmed = false, locked = false;
        IReadOnlyList<double> heights = Enumerable.Repeat(PillMetrics.MinBarHeight, PillMetrics.BarCount).ToArray();
        switch (content)
        {
            case PillContent.Bars given: heights = given.Heights; locked = given.Locked; break;
            case PillContent.Processing p: wave = p.Wave; break;
            case PillContent.Starting: dimmed = true; break;
        }

        double markSize = R(PillMetrics.MarkSize * scale);
        double markX = m + R(PillMetrics.MarkX * scale), markY = m + R((h - markSize) / 2);
        var mark = BuildMark(markX, markY, scale,
            index => wave is { } v ? PillArt.SegmentAlpha(index, v) : dimmed ? PillArt.RestAlpha : 1);
        if (locked) mark = [.. mark, BuildLock(markX, markY, scale)];

        double barAlpha = wave is null && !dimmed ? 1 : PillArt.RestAlpha;
        double barWidth = R(PillMetrics.BarWidth * scale), pitch = R(PillMetrics.BarPitch * scale);
        double span = (PillMetrics.BarCount - 1) * pitch + barWidth;
        double centre = (PillMetrics.BarX(0) + ((PillMetrics.BarCount - 1) * PillMetrics.BarPitch + PillMetrics.BarWidth) / 2) * scale;
        double first = m + R(centre - span / 2);
        var bars = new Layer[Math.Min(heights.Count, PillMetrics.BarCount)];
        for (int i = 0; i < bars.Length; i++)
        {
            // Fractional heights, both ends the same distance from the centre line (see PillMetrics.Heights).
            double hp = heights[i] * scale;
            bars[i] = new Layer(new RoundRect(first + i * pitch, m + (h - hp) / 2, barWidth, hp, Math.Min(barWidth, hp) / 2), barAlpha);
        }
        return new PillScene(w + 2 * m, h + 2 * m, surface, mark, bars);
    }

    /// <summary>The mark's seven segments with the small-size cut, its square's top left at (x, y) in pixels.</summary>
    public static Segment[] BuildMark(double x, double y, double scale, Func<int, double> alpha)
    {
        var shapes = PillArt.MarkSegments(R(PillMetrics.MarkSize * scale), R(PillMetrics.MarkRing * scale), PillMetrics.MarkGap * scale);
        return shapes.Select((points, index) =>
            new Segment(points.Select(p => new Point(x + p.X, y + p.Y)).ToArray(), alpha(index))).ToArray();
    }

    /// <summary>The locked sign (the ring's eighth side) for a mark whose square's top left is at (x, y) in pixels.</summary>
    public static Segment BuildLock(double x, double y, double scale) =>
        new(PillArt.LockSegment(R(PillMetrics.MarkSize * scale), R(PillMetrics.MarkRing * scale), PillMetrics.MarkGap * scale)
            .Select(p => new Point(x + p.X, y + p.Y)).ToArray(), 1);

    /// <summary>
    /// The surface of a pill or toast whose rounded rectangle is (x, y, w, h) in pixels. The edge
    /// stops sit at fixed depths, so a taller toast keeps the same lit top.
    /// </summary>
    public static Surface BuildSurface(double x, double y, double w, double h, double scale)
    {
        double radius = PillMetrics.CornerRadius * scale;
        var outer = new RoundRect(x, y, w, h, radius);
        double ring = Math.Max(1, R(scale));
        var inner = outer.Inflate(-ring);

        // Stacked outlines instead of a blur: the same shadow at every scale and in every renderer.
        // Each outline adds what is needed to reach an even share of the full strength.
        var shadow = new List<Layer>();
        var baseRect = outer with { Y = y + PillArt.ShadowDrop * scale };
        int steps = PillArt.ShadowQuantiles.Count;
        for (int step = 0; step < steps; step++)
        {
            double before = PillArt.ShadowStrength * step / steps;
            double after = PillArt.ShadowStrength * (step + 1) / steps;
            double grow = PillArt.ShadowQuantiles[step] * PillArt.ShadowSigma * scale;
            shadow.Add(new Layer(baseRect.Inflate(grow), (after - before) / (1 - before)));
        }

        var stops = PillArt.EdgeStops.Select(s => (y + s.Depth * scale, s.Alpha)).ToList();
        stops.Add((y + h, PillArt.EdgeBottomAlpha));
        return new Surface(shadow, outer, inner, PillArt.FillWhite, stops);
    }
}
