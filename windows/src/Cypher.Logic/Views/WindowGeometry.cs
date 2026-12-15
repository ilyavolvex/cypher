using System.Globalization;
using System.Text;
using Cypher.Logic.Overlay;

namespace Cypher.Logic.Views;

/// <summary>
/// Vector art of the windows: the Cypher mark, the PRO badge outline and the small symbols, as
/// SVG path data. WPF reads this syntax as path markup and Skia parses it too, so the Windows
/// views and the PNG preview draw the same shapes and no symbol depends on an installed font.
/// </summary>
public static class WindowGeometry
{
    /// <summary>
    /// The Cypher mark as the Mac window draws it (WindowStyle.swift:98-120): the icon's mark on a
    /// 472 unit canvas, a ring 100 units deep with 16 unit gaps. Built by the pill's own
    /// <see cref="PillArt.MarkSegments"/>, so there is one mark construction in the app; only
    /// the proportions differ, because the pill thickens its ring for 18 pixels on screen while
    /// the window keeps the icon's.
    /// </summary>
    public static Point[][] Mark(double size) =>
        PillArt.MarkSegments(size, size * MarkRing / MarkCanvas, size * MarkGap / MarkCanvas);

    public const double MarkCanvas = 472, MarkRing = 100, MarkGap = 16;

    /// <summary>The mark on its own 472 unit canvas, for drawing scaled to any size.</summary>
    public static readonly string MarkData = MarkPath(MarkCanvas);

    public static string MarkPath(double size)
    {
        var sb = new StringBuilder();
        foreach (var segment in Mark(size))
        {
            sb.Append('M').Append(P(segment[0]));
            for (int i = 1; i < segment.Length; i++) sb.Append(" L").Append(P(segment[i]));
            sb.Append(" Z ");
        }
        return sb.ToString().Trim();
    }

    /// <summary>A rectangle with all four corners cut off straight (SettingsView.swift:377-395, CutCorners).</summary>
    public static string CutCornersPath(double width, double height, double cut)
    {
        var c = Math.Max(0, cut);
        return $"M{N(c)},0 L{N(width - c)},0 L{N(width)},{N(c)} L{N(width)},{N(height - c)} L{N(width - c)},{N(height)} " +
               $"L{N(c)},{N(height)} L0,{N(height - c)} L0,{N(c)} Z";
    }

    // The symbols below are drawn on a 14 unit square (WindowStyle.swift:477) and stroked with
    // round caps and joins at Controls.GlyphStroke, scaled with the frame.

    /// <summary>Copy: the sheet in front and the two visible edges of the one behind (WindowStyle.swift:481-491).</summary>
    public const string Copy =
        "M6.5,4.5 L10.5,4.5 Q12.5,4.5 12.5,6.5 L12.5,10.5 Q12.5,12.5 10.5,12.5 L6.5,12.5 Q4.5,12.5 4.5,10.5 L4.5,6.5 Q4.5,4.5 6.5,4.5 Z " +
        "M9.5,2.5 L9.5,2.3 Q9.5,1.5 8.7,1.5 L3,1.5 Q1.5,1.5 1.5,3 L1.5,8.7 Q1.5,9.5 2.3,9.5 L2.5,9.5";

    /// <summary>Bin: lid, handle and a body that narrows towards the foot (WindowStyle.swift:492-511).</summary>
    public const string Bin =
        "M2,3.75 L12,3.75 M5.25,3.75 L5.25,2.5 Q5.25,1.5 6.25,1.5 L7.75,1.5 Q8.75,1.5 8.75,2.5 L8.75,3.75 " +
        "M3.25,3.75 L3.8,11.2 Q3.9,12.5 5.2,12.5 L8.8,12.5 Q10.1,12.5 10.2,11.2 L10.75,3.75 " +
        "M5.9,6.25 L5.9,10 M8.1,6.25 L8.1,10";

    /// <summary>Tick (WindowStyle.swift:512-515).</summary>
    public const string Tick = "M2.5,7.5 L5.6,10.5 L11.5,3.5";

    // Stand-ins for SF Symbols the Mac window uses (gearshape, character.book.closed, clock,
    // magnifyingglass, info.circle, xmark.circle.fill, chevron.up.chevron.down, checkmark). Drawn
    // in the same thin line as the glyphs above, which is the window's own idiom for symbols.

    /// <summary>gearshape: eight teeth round a ring, with the hub left open.</summary>
    public static readonly string Gear = BuildGear();

    /// <summary>character.book.closed: a closed book with its spine and an initial line.</summary>
    public const string Book =
        "M3.5,1.5 L11,1.5 Q11.5,1.5 11.5,2 L11.5,12 Q11.5,12.5 11,12.5 L3.5,12.5 Q2.5,12.5 2.5,11.5 L2.5,2.5 Q2.5,1.5 3.5,1.5 Z " +
        "M4.5,1.5 L4.5,12.5 M6.8,5 L9.6,5 M6.8,7.2 L9.6,7.2";

    /// <summary>clock: a dial with two hands.</summary>
    public const string Clock = "M7,1.5 A5.5,5.5 0 1 1 6.99,1.5 Z M7,4 L7,7 L9.2,8.4";

    /// <summary>magnifyingglass.</summary>
    public const string Magnifier = "M6,1.75 A4.25,4.25 0 1 1 5.99,1.75 Z M9.1,9.1 L12.5,12.5";

    /// <summary>info.circle.</summary>
    public const string Info = "M7,1.5 A5.5,5.5 0 1 1 6.99,1.5 Z M7,6.4 L7,10.2 M7,4.2 L7,4.3";

    /// <summary>The disc of xmark.circle.fill (filled), and its cross (stroked in the window's black over it).</summary>
    public const string ClearDisc = "M7,1 A6,6 0 1 1 6.99,1 Z";
    public const string ClearCross = "M4.9,4.9 L9.1,9.1 M9.1,4.9 L4.9,9.1";

    /// <summary>chevron.up.chevron.down.</summary>
    public const string UpDown = "M4.5,5.5 L7,3 L9.5,5.5 M4.5,8.5 L7,11 L9.5,8.5";

    /// <summary>Windows caption buttons (no Mac source; the Mac shows traffic lights): minimize, maximize, restore, close.</summary>
    public const string CaptionMinimize = "M2,7 L12,7";
    public const string CaptionMaximize = "M2.5,2.5 L11.5,2.5 L11.5,11.5 L2.5,11.5 Z";
    public const string CaptionRestore = "M2.5,4.5 L9.5,4.5 L9.5,11.5 L2.5,11.5 Z M4.5,4.5 L4.5,2.5 L11.5,2.5 L11.5,9.5 L9.5,9.5";
    public const string CaptionClose = "M2.5,2.5 L11.5,11.5 M11.5,2.5 L2.5,11.5";

    private static string BuildGear()
    {
        // Eight teeth: outer radius 6, root radius 4.6, each tooth a quarter of its pitch wide at the tip.
        const double cx = 7, cy = 7, outer = 6, root = 4.7, hub = 2;
        var sb = new StringBuilder();
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            double[] angles = [a - 0.30, a - 0.17, a + 0.17, a + 0.30];
            double[] radii = [root, outer, outer, root];
            for (int k = 0; k < 4; k++)
            {
                var p = new Point(cx + radii[k] * Math.Cos(angles[k]), cy + radii[k] * Math.Sin(angles[k]));
                sb.Append(i == 0 && k == 0 ? "M" : " L").Append(P(p));
            }
        }
        sb.Append(" Z M").Append(N(cx + hub)).Append(',').Append(N(cy))
          .Append($" A{N(hub)},{N(hub)} 0 1 1 {N(cx + hub)},{N(cy - 0.01)} Z");
        return sb.ToString();
    }

    private static string P(Point p) => N(p.X) + "," + N(p.Y);
    private static string N(double v) => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture);
}
