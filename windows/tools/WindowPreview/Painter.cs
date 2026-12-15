using Cypher.Logic.Views;
using SkiaSharp;
using LogicGrid = Cypher.Logic.Views.Grid;

namespace WindowPreview;

/// <summary>
/// Draws the WPF templates' primitives (Theme.xaml) with Skia, in DIPs on a scaled canvas. Text
/// is laid out the way WPF lays out the app's TextBlocks: a fixed line box (BlockLineHeight) of
/// the Mac's height, with the baseline at Segoe UI's ascent share of it. Segoe UI is not on a Mac, so the
/// glyphs come from a stand-in face, which changes word widths but not the layout model.
/// </summary>
internal sealed class Painter(SKCanvas canvas)
{
    public const double Ascent = Fonts.Ascent, Spacing = Fonts.LineSpacing;

    public SKCanvas Canvas { get; } = canvas;

    public static string FaceName { get; private set; } = "";

    private static readonly Dictionary<(Weight, bool), SKTypeface> Faces = [];

    public static SKTypeface Face(Weight weight, bool condensed = false)
    {
        if (Faces.TryGetValue((weight, condensed), out var face)) return face;
        var style = new SKFontStyle((SKFontStyleWeight)Fonts.WindowsWeight(weight),
            condensed ? SKFontStyleWidth.Condensed : SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
        foreach (var family in new[] { "Segoe UI Variable Text", "Segoe UI", "Helvetica Neue", "Helvetica" })
        {
            var match = SKFontManager.Default.MatchFamily(family, style);
            if (match is null) continue;
            FaceName = match.FamilyName;
            return Faces[(weight, condensed)] = match;
        }
        return Faces[(weight, condensed)] = SKTypeface.Default;
    }

    public static SKColor Color(Shade shade)
    {
        var (a, r, g, b) = shade.Argb;
        return new SKColor(r, g, b, a);
    }

    private static SKFont Font(TextStyle style, bool condensed = false) => new(Face(style.Weight, condensed), (float)style.Size) { Subpixel = true, Edging = SKFontEdging.Antialias };

    public static double Width(string text, TextStyle style, bool condensed = false)
    {
        using var font = Font(style, condensed);
        return font.MeasureText(text);
    }

    /// <summary>A single TextBlock line's box: Res sets the Mac's single-line height on every style.</summary>
    public static double LineBox(TextStyle style) => style.SingleLine;

    /// <summary>Words broken into lines no wider than <paramref name="width"/>.</summary>
    public static List<string> Wrap(string text, TextStyle style, double width)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var trial = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Width(trial, style) > width) { lines.Add(line); line = word; }
                else line = trial;
            }
            lines.Add(line);
        }
        return lines;
    }

    /// <summary>Height of a TextBlock: one line box, or the wrapped lines at the style's line height.</summary>
    public static double TextHeight(string text, TextStyle style, double? wrapWidth, int maxLines = 0)
    {
        if (wrapWidth is null) return LineBox(style);
        int count = Wrap(text, style, wrapWidth.Value).Count;
        if (maxLines > 0) count = Math.Min(count, maxLines);
        return count * style.LineHeight;
    }

    /// <summary>Draws a TextBlock whose top left is (x, y); returns its height.</summary>
    public double Text(string text, TextStyle style, Shade ink, double x, double y, double? wrapWidth = null,
                       int maxLines = 0, bool condensed = false, bool centre = false, double? boxWidth = null, bool natural = false)
    {
        using var font = Font(style, condensed);
        using var paint = new SKPaint { Color = Color(ink), IsAntialias = true };
        if (wrapWidth is null)
        {
            double dx = centre && boxWidth is { } bw ? (bw - font.MeasureText(text)) / 2 : 0;
            // BlockLineHeight puts the baseline at the font's ascent share of the fixed line box;
            // a button's plain content keeps Segoe UI's own box (natural).
            double first = natural ? style.Size * Ascent : style.SingleLine * Ascent / Spacing;
            Canvas.DrawText(text, (float)(x + dx), (float)(y + first), SKTextAlign.Left, font, paint);
            return natural ? style.Size * Spacing : LineBox(style);
        }
        var lines = Wrap(text, style, wrapWidth.Value);
        bool cut = maxLines > 0 && lines.Count > maxLines;
        if (cut)
        {
            lines = lines.Take(maxLines).ToList();
            lines[^1] = lines[^1].TrimEnd() + "…";
        }
        // Res lifts wrapped text by TextStyle.BaselineLift, so each baseline is the Mac's.
        double pitch = style.LineHeight, baseline = pitch * Ascent / Spacing - style.BaselineLift;
        for (int i = 0; i < lines.Count; i++)
        {
            double dx = centre ? (wrapWidth.Value - font.MeasureText(lines[i])) / 2 : 0;
            Canvas.DrawText(lines[i], (float)(x + dx), (float)(y + i * pitch + baseline), SKTextAlign.Left, font, paint);
        }
        return lines.Count * pitch;
    }

    public void Fill(double x, double y, double w, double h, Shade shade, double radius = 0)
    {
        using var paint = new SKPaint { Color = Color(shade), IsAntialias = true };
        if (radius == 0) Canvas.DrawRect((float)x, (float)y, (float)w, (float)h, paint);
        else Canvas.DrawRoundRect((float)x, (float)y, (float)w, (float)h, (float)radius, (float)radius, paint);
    }

    /// <summary>A WPF Border's edge: drawn inside the bounds, one hairline thick.</summary>
    public void Edge(double x, double y, double w, double h, Shade shade, double radius = 0, double thickness = LogicGrid.Hairline)
    {
        using var paint = new SKPaint { Color = Color(shade), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)thickness };
        double t = thickness / 2;
        var rect = new SKRect((float)(x + t), (float)(y + t), (float)(x + w - t), (float)(y + h - t));
        if (radius == 0) Canvas.DrawRect(rect, paint);
        else Canvas.DrawRoundRect(rect, (float)(radius - t), (float)(radius - t), paint);
    }

    public void Card(double x, double y, double w, double h)
    {
        Fill(x, y, w, h, Ink.Card, LogicGrid.CardRadius);
        Edge(x, y, w, h, Ink.Hairline, LogicGrid.CardRadius);
    }

    /// <summary>The rule between two rows, inset like the rows' text.</summary>
    public void RowDivider(double cardX, double cardW, double y) =>
        Fill(cardX + LogicGrid.RowInset, y, cardW - 2 * LogicGrid.RowInset, LogicGrid.Hairline, Ink.RowDivider);

    /// <summary>A Glyph element: path data on a <paramref name="canvasSize"/> unit canvas fitted into a square.</summary>
    public void Glyph(string data, double x, double y, double size, Shade ink, bool filled = false, double canvasSize = Controls.GlyphCanvas)
    {
        using var path = SKPath.ParseSvgPathData(data);
        double scale = size / canvasSize;
        Canvas.Save();
        Canvas.Translate((float)x, (float)y);
        Canvas.Scale((float)scale);
        using var paint = new SKPaint
        {
            Color = Color(ink), IsAntialias = true,
            Style = filled ? SKPaintStyle.Fill : SKPaintStyle.Stroke,
            StrokeWidth = (float)(Controls.GlyphStroke / scale), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        Canvas.DrawPath(path, paint);
        Canvas.Restore();
    }

    public void Mark(double x, double y, double size, Shade ink) =>
        Glyph(WindowGeometry.MarkData, x, y, size, ink, filled: true, canvasSize: WindowGeometry.MarkCanvas);

    public enum Kind { Push, Quiet, Prominent, Step, StepProminent }

    /// <summary>A button of the app's styles, right edge at <paramref name="right"/>; returns its width.</summary>
    public double Button(string label, double right, double top, Kind kind = Kind.Push, double height = LogicGrid.ControlHeight,
                         double minWidth = 0, bool disabled = false, TextStyle? textStyle = null, Shade? inkOverride = null)
    {
        bool prominent = kind is Kind.Prominent or Kind.StepProminent;
        var style = textStyle ?? (prominent ? TypeScale.ButtonProminent : TypeScale.Button);
        double padding = kind switch
        {
            Kind.Step or Kind.StepProminent => SetupMetrics.StepButtonPadding,
            Kind.Prominent => Controls.ButtonPaddingProminent,
            _ => Controls.ButtonPadding,
        };
        double width = Math.Max(minWidth, Width(label, style) + 2 * padding);
        double x = right - width;
        if (prominent) Fill(x, top, width, height, Controls.ProminentSurface, LogicGrid.ControlRadius);
        else if (kind != Kind.Quiet)
        {
            Fill(x, top, width, height, Controls.ButtonSurface, LogicGrid.ControlRadius);
            Edge(x, top, width, height, Ink.Border, LogicGrid.ControlRadius);
        }
        var ink = inkOverride ?? (disabled ? Controls.DisabledInk : prominent ? Ink.Window : kind == Kind.Quiet ? Controls.QuietInk : Ink.Text);
        Text(label, style, ink, x, top + (height - style.Size * Spacing) / 2, centre: true, boxWidth: width, natural: true);
        return width;
    }

    public static double ButtonWidth(string label, Kind kind = Kind.Push, double minWidth = 0)
    {
        bool prominent = kind is Kind.Prominent or Kind.StepProminent;
        double padding = kind switch
        {
            Kind.Step or Kind.StepProminent => SetupMetrics.StepButtonPadding,
            Kind.Prominent => Controls.ButtonPaddingProminent,
            _ => Controls.ButtonPadding,
        };
        return Math.Max(minWidth, Width(label, prominent ? TypeScale.ButtonProminent : TypeScale.Button) + 2 * padding);
    }

    /// <summary>The InkToggle: white track and black knob when on, dim track and grey knob when off.</summary>
    public void Toggle(double x, double y, bool on)
    {
        double w = Controls.ToggleWidth, h = Controls.ToggleHeight, k = Controls.ToggleKnob, inset = Controls.ToggleKnobInset;
        Fill(x, y, w, h, on ? Controls.ToggleOn : Controls.ToggleOff, h / 2);
        if (!on) Edge(x, y, w, h, Controls.ToggleOffEdge, h / 2);
        double knobX = on ? x + w - inset - k : x + inset;
        Fill(knobX, y + inset, k, k, on ? Ink.Window : Controls.ToggleKnobOff, k / 2);
    }

    /// <summary>The PRO badge: a white block with cut corners and heavy capitals knocked out.</summary>
    public double Badge(double x, double centreY, double height, double opacity = 1)
    {
        var style = new TextStyle(height * BadgeMetrics.FontSize, Weight.Black);
        double width = Width("PRO", style) + 2 * height * BadgeMetrics.Padding;
        double y = centreY - height / 2;
        Canvas.Save();
        Canvas.Translate((float)x, (float)y);
        using var path = SKPath.ParseSvgPathData(WindowGeometry.CutCornersPath(width, height, height * BadgeMetrics.Cut));
        using var paint = new SKPaint { Color = Color(Ink.WhiteFull).WithAlpha((byte)(255 * opacity)), IsAntialias = true };
        Canvas.DrawPath(path, paint);
        Canvas.Restore();
        Text("PRO", style, Ink.Window, x, y + (height - LineBox(style)) / 2, centre: true, boxWidth: width);
        return width;
    }

    /// <summary>A small key label (KeycapTemplate).</summary>
    public double Keycap(string label, double x, double centreY)
    {
        double w = Math.Max(RecorderMetrics.KeycapMinWidth, Width(label, TypeScale.Keycap) + 2 * RecorderMetrics.KeycapPadding);
        double h = Math.Max(RecorderMetrics.KeycapMinHeight, LineBox(TypeScale.Keycap));
        double y = centreY - h / 2;
        Fill(x, y, w, h, RecorderMetrics.KeycapSurface, RecorderMetrics.KeycapRadius);
        Edge(x, y, w, h, RecorderMetrics.KeycapEdge, RecorderMetrics.KeycapRadius);
        Text(label, TypeScale.Keycap, Ink.Text, x, centreY - LineBox(TypeScale.Keycap) / 2, centre: true, boxWidth: w);
        return w;
    }
}
