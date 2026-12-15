using System.Globalization;
using System.Text;
using Cypher.Logic.Views;
using SkiaSharp;
using LogicGrid = Cypher.Logic.Views.Grid;

namespace WindowPreview;

/// <summary>
/// Compares a preview with the Mac's screenshot by structure, not by pixels (the fonts differ):
/// the horizontal lines a narrow probe crosses (card tops and bottoms, rules, note bands,
/// selection), the vertical edges along a band inside the first card, and the box of the
/// title's ink. Both images are 2x; results are in points.
/// </summary>
internal static class Measure
{
    private const double Scale = 2;

    public static string Report(string name, string macName, SKBitmap mac, SKBitmap mine)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"  {name} vs {macName}");
        if (mac.Width != mine.Width || mac.Height != mine.Height)
            text.AppendLine(CultureInfo.InvariantCulture, $"    size: Mac {mac.Width}x{mac.Height}, mine {mine.Width}x{mine.Height} px");
        bool setup = name.StartsWith("setup", StringComparison.Ordinal);
        double width = mine.Width / Scale;
        double colX = setup ? SetupMetrics.Gutter : Screens.Column(LogicGrid.SidebarWidth + LogicGrid.Hairline, width - LogicGrid.SidebarWidth - LogicGrid.Hairline).X;

        // Between the cards' rounded corners and the row text: card edges, note bands, rules.
        double probe = colX + LogicGrid.CardRadius + 0.5, probeEnd = colX + LogicGrid.RowInset - 1;
        var mineRows = Rows(mine, probe, probeEnd);
        Compare(text, "lines at the column's left padding", Rows(mac, probe, probeEnd), mineRows);
        if (!setup)
        {
            // Just left of the sidebar symbols, past the selection's corner: the selected item's band, the rule above Pro.
            double s0 = SidebarMetrics.ItemsInset + LogicGrid.ControlRadius + 0.5, s1 = SidebarMetrics.ItemsInset + SidebarMetrics.ItemPadding - 0.5;
            Compare(text, "lines in the sidebar", Rows(mac, s0, s1), Rows(mine, s0, s1));
        }
        // A band just inside the first card's top padding, where no row has text yet.
        double band = mineRows.Count > 0 ? mineRows[0] + LogicGrid.CardRadius + 1 : 300;
        Compare(text, $"edges across y {band:0.#}", Columns(mac, band, band + 5), Columns(mine, band, band + 5));
        var macTitle = Ink(mac, colX - 8, setup ? 76 : 20, colX + 260, setup ? 120 : 70);
        var mineTitle = Ink(mine, colX - 8, setup ? 76 : 20, colX + 260, setup ? 120 : 70);
        if (macTitle is { } a && mineTitle is { } b)
            text.AppendLine(CultureInfo.InvariantCulture, $"    title ink: Mac x {a.Left:0.#} y {a.Top:0.#}-{a.Bottom:0.#}, mine x {b.Left:0.#} y {b.Top:0.#}-{b.Bottom:0.#} (dx {b.Left - a.Left:+0.#;-0.#;0}, top {b.Top - a.Top:+0.#;-0.#;0}, bottom {b.Bottom - a.Bottom:+0.#;-0.#;0})");
        return text.ToString().TrimEnd();
    }

    private static double Luma(SKColor c) => 0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue;

    /// <summary>Rows (points) where a uniform strip between x0 and x1 changes brightness: the lines a probe crosses.</summary>
    private static List<double> Rows(SKBitmap image, double x0, double x1)
    {
        int a = (int)(x0 * Scale), b = (int)(x1 * Scale);
        var found = new List<double>();
        (double Mean, double Spread) Strip(int y)
        {
            double sum = 0, min = double.MaxValue, max = double.MinValue;
            for (int x = a; x < b; x++) { double l = Luma(image.GetPixel(x, y)); sum += l; min = Math.Min(min, l); max = Math.Max(max, l); }
            return (sum / (b - a), max - min);
        }
        var previous = Strip(0);
        for (int y = 1; y < image.Height; y++)
        {
            var now = Strip(y);
            if (Math.Abs(now.Mean - previous.Mean) > 2.5 && now.Spread < 4 && previous.Spread < 4
                && (found.Count == 0 || y / Scale - found[^1] > 1.5))
                found.Add(y / Scale);
            previous = now;
        }
        return found;
    }

    /// <summary>Columns (points) where a uniform band between y0 and y1 changes brightness.</summary>
    private static List<double> Columns(SKBitmap image, double y0, double y1)
    {
        int a = (int)(y0 * Scale), b = (int)(y1 * Scale);
        var found = new List<double>();
        (double Mean, double Spread) Strip(int x)
        {
            double sum = 0, min = double.MaxValue, max = double.MinValue;
            for (int y = a; y < b; y++) { double l = Luma(image.GetPixel(x, y)); sum += l; min = Math.Min(min, l); max = Math.Max(max, l); }
            return (sum / (b - a), max - min);
        }
        var previous = Strip(0);
        for (int x = 1; x < image.Width; x++)
        {
            var now = Strip(x);
            if (Math.Abs(now.Mean - previous.Mean) > 2.5 && now.Spread < 4 && previous.Spread < 4
                && (found.Count == 0 || x / Scale - found[^1] > 1.5))
                found.Add(x / Scale);
            previous = now;
        }
        return found;
    }

    /// <summary>The box of bright ink (text) inside a region, in points.</summary>
    private static SKRect? Ink(SKBitmap image, double x0, double y0, double x1, double y1)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = (int)(y0 * Scale); y < Math.Min(image.Height, (int)(y1 * Scale)); y++)
            for (int x = (int)(x0 * Scale); x < Math.Min(image.Width, (int)(x1 * Scale)); x++)
            {
                if (Luma(image.GetPixel(x, y)) < 150) continue;
                left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y);
            }
        if (right < 0) return null;
        return new SKRect((float)(left / Scale), (float)(top / Scale), (float)((right + 1) / Scale), (float)((bottom + 1) / Scale));
    }

    /// <summary>Pairs each Mac line with the nearest preview line within 8 points and prints the differences.</summary>
    private static void Compare(StringBuilder text, string what, List<double> mac, List<double> mine)
    {
        var free = new List<double>(mine);
        var pairs = new List<string>();
        var missing = new List<double>();
        double worst = 0;
        foreach (var m in mac)
        {
            var nearest = free.OrderBy(v => Math.Abs(v - m)).FirstOrDefault(double.NaN);
            if (double.IsNaN(nearest) || Math.Abs(nearest - m) > 8) { missing.Add(m); continue; }
            free.Remove(nearest);
            double d = nearest - m;
            worst = Math.Max(worst, Math.Abs(d));
            pairs.Add(d == 0 ? $"{m:0.#}" : $"{m:0.#}{d:+0.#;-0.#}");
        }
        text.AppendLine(CultureInfo.InvariantCulture, $"    {what}: {pairs.Count} matched, worst {worst:0.#} pt: {string.Join(" ", pairs)}");
        if (missing.Count > 0) text.AppendLine(CultureInfo.InvariantCulture, $"      only on the Mac: {string.Join(" ", missing.Select(v => v.ToString("0.#", CultureInfo.InvariantCulture)))}");
        if (free.Count > 0) text.AppendLine(CultureInfo.InvariantCulture, $"      only in the preview: {string.Join(" ", free.Select(v => v.ToString("0.#", CultureInfo.InvariantCulture)))}");
    }
}
