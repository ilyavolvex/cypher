using Cypher.Logic.Overlay;
using SkiaSharp;

/// <summary>
/// Draws Cypher.Logic's scene lists with Skia in the order and primitives of Cypher.Win's
/// SceneDrawing (shadow, fill, edge ring, mark segments, bars), so a PNG shows what WPF draws.
/// </summary>
internal static class SceneArt
{
    public static void Draw(SKCanvas canvas, PillScene scene)
    {
        Surface(canvas, scene.Surface);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        foreach (var segment in scene.Mark)
        {
            using var path = new SKPath();
            path.AddPoly(segment.Points.Select(p => new SKPoint((float)p.X, (float)p.Y)).ToArray(), true);
            paint.Color = new SKColor(255, 255, 255, Byte(segment.Alpha));
            canvas.DrawPath(path, paint);
        }
        foreach (var bar in scene.Bars)
        {
            paint.Color = new SKColor(255, 255, 255, Byte(bar.Alpha));
            canvas.DrawRoundRect(Rect(bar.Rect), (float)bar.Rect.Radius, (float)bar.Rect.Radius, paint);
        }
    }

    /// <summary>Shadow, fill and the edge ring with its vertical gradient (SceneDrawing.Surface).</summary>
    public static void Surface(SKCanvas canvas, Surface surface)
    {
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
        foreach (var layer in surface.Shadow)
        {
            paint.Color = new SKColor(0, 0, 0, Byte(layer.Alpha));
            canvas.DrawRoundRect(Rect(layer.Rect), (float)layer.Rect.Radius, (float)layer.Rect.Radius, paint);
        }
        byte fill = Byte(surface.FillWhite);
        paint.Color = new SKColor(fill, fill, fill);
        canvas.DrawRoundRect(Rect(surface.Outer), (float)surface.Outer.Radius, (float)surface.Outer.Radius, paint);

        using var ring = new SKPath { FillType = SKPathFillType.EvenOdd };
        ring.AddRoundRect(Rect(surface.Outer), (float)surface.Outer.Radius, (float)surface.Outer.Radius);
        ring.AddRoundRect(Rect(surface.Inner), (float)surface.Inner.Radius, (float)surface.Inner.Radius);
        float top = (float)surface.EdgeStops[0].Y, bottom = (float)surface.EdgeStops[^1].Y;
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, top), new SKPoint(0, bottom),
            surface.EdgeStops.Select(s => new SKColor(255, 255, 255, Byte(s.Alpha))).ToArray(),
            surface.EdgeStops.Select(s => (float)((s.Y - top) / (bottom - top))).ToArray(), SKShaderTileMode.Clamp);
        using var gradient = new SKPaint { IsAntialias = true, Shader = shader };
        canvas.DrawPath(ring, gradient);
    }

    public static SKRect Rect(RoundRect r) => new((float)r.X, (float)r.Y, (float)(r.X + r.Width), (float)(r.Y + r.Height));
    public static byte Byte(double unit) => (byte)Math.Round(Math.Clamp(unit, 0, 1) * 255);
}
