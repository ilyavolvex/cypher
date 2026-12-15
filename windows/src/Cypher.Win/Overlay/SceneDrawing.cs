using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Cypher.Logic.Overlay;
using LogicPoint = Cypher.Logic.Overlay.Point;

namespace Cypher.Win.Overlay;

/// <summary>
/// Draws Cypher.Logic's scene lists with WPF, in device pixels. The same order and primitives as
/// <c>tools/PillPreview</c> (shadow, fill, edge ring, mark segments, bars), so the PNG proofs
/// made on the Mac show what this draws.
/// </summary>
internal static class SceneDrawing
{
    /// <summary>
    /// Makes one drawing unit one device pixel. Every whole-pixel coordinate in the scene then
    /// lands on a pixel edge, which is what keeps the hairline and the bar sides crisp at every DPI.
    /// </summary>
    public static void PushPixels(DrawingContext dc, Visual visual)
    {
        var dpi = VisualTreeHelper.GetDpi(visual);
        dc.PushTransform(new ScaleTransform(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY));
    }

    public static void Surface(DrawingContext dc, Surface surface)
    {
        foreach (var layer in surface.Shadow)
            dc.DrawGeometry(Brush(0, layer.Alpha), null, Rounded(layer.Rect));
        dc.DrawGeometry(Brush(surface.FillWhite, 1), null, Rounded(surface.Outer));

        // The edge: the ring between the outline and its inset, filled with the vertical gradient.
        var ring = new GeometryGroup { FillRule = FillRule.EvenOdd };
        ring.Children.Add(Rounded(surface.Outer));
        ring.Children.Add(Rounded(surface.Inner));
        double top = surface.EdgeStops[0].Y, bottom = surface.EdgeStops[^1].Y;
        var stops = new GradientStopCollection();
        foreach (var (y, alpha) in surface.EdgeStops)
            stops.Add(new GradientStop(Gray(1, alpha), (y - top) / (bottom - top)));
        var gradient = new LinearGradientBrush(stops, new System.Windows.Point(0, top), new System.Windows.Point(0, bottom))
        {
            MappingMode = BrushMappingMode.Absolute,
        };
        gradient.Freeze();
        dc.DrawGeometry(gradient, null, ring);
    }

    public static void Mark(DrawingContext dc, IReadOnlyList<Segment> segments)
    {
        foreach (var segment in segments)
            dc.DrawGeometry(Brush(1, segment.Alpha), null, Polygon(segment.Points));
    }

    public static void Bars(DrawingContext dc, IReadOnlyList<Layer> bars)
    {
        foreach (var bar in bars)
            dc.DrawGeometry(Brush(1, bar.Alpha), null, Rounded(bar.Rect));
    }

    private static Geometry Rounded(RoundRect r)
    {
        var g = new RectangleGeometry(new Rect(r.X, r.Y, r.Width, r.Height), r.Radius, r.Radius);
        g.Freeze();
        return g;
    }

    private static Geometry Polygon(LogicPoint[] points)
    {
        var figure = new PathFigure { StartPoint = new System.Windows.Point(points[0].X, points[0].Y), IsClosed = true, IsFilled = true };
        for (int i = 1; i < points.Length; i++)
            figure.Segments.Add(new LineSegment(new System.Windows.Point(points[i].X, points[i].Y), false));
        var g = new PathGeometry([figure]);
        g.Freeze();
        return g;
    }

    /// <summary>A neutral sRGB gray at an opacity; WPF blends in sRGB, as Core Graphics and Skia do here.</summary>
    private static Color Gray(double white, double alpha)
    {
        byte w = (byte)System.Math.Round(white * 255), a = (byte)System.Math.Round(alpha * 255);
        return Color.FromArgb(a, w, w, w);
    }

    private static SolidColorBrush Brush(double white, double alpha)
    {
        var b = new SolidColorBrush(Gray(white, alpha));
        b.Freeze();
        return b;
    }
}
