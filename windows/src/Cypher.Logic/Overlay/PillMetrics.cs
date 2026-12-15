using Cypher.Core;

namespace Cypher.Logic.Overlay;

/// <summary>
/// Geometry of the recording pill in device-independent units (the Mac's points), copied from
/// <c>Pill.swift</c> (<c>PillMetrics</c>). The paddings, the mark size and the bar width and
/// pitch are whole units so that every vertical edge is a pixel edge at 100 and 200 percent.
/// </summary>
public static class PillMetrics
{
    /// <summary>Width follows from the content: 12 padding, 18 mark, 8 gap, 45 of bars, 12 padding.</summary>
    public const double Width = 95, Height = 38;
    /// <summary>Not a capsule: a tight corner sits better next to the angular mark.</summary>
    public const double CornerRadius = 10;
    /// <summary>Bottom edge of the pill above the work area's bottom (the taskbar).</summary>
    public const double BottomGap = 33;
    /// <summary>Transparent room around the pill inside its window, so the soft shadow is not clipped.</summary>
    public const double Margin = 10;

    /// <summary>The mark is an 18 unit square, 12 from the left edge and centred vertically.</summary>
    public const double MarkX = 12, MarkY = 10;
    public const double MarkSize = 18;
    /// <summary>
    /// Small-size cut of the mark: a whole 4 unit ring so the straight segments end on pixel
    /// edges, and gaps wide enough that all seven segments stay separate.
    /// </summary>
    public const double MarkRing = 4;
    public const double MarkGap = 1.5;

    /// <summary>Seven bars, one for each segment of the mark, 3 wide on a 7 pitch, the first 8 after the mark.</summary>
    public const int BarCount = LevelMeter.BarCount;
    public const double BarsX = 38;
    public const double BarWidth = 3;
    public const double BarPitch = 7;
    public const double MinBarHeight = 4.0;
    /// <summary>At 20 a full bar stands 1 above and below the mark and 9 clear of the pill's edges.</summary>
    public const double MaxBarHeight = 20.0;

    /// <summary>Fixed left edge of bar <paramref name="index"/>. Only heights and brightness ever change, never x.</summary>
    public static double BarX(int index) => BarsX + index * BarPitch;

    /// <summary>
    /// Heights for the meter's levels (0 at rest, 1 at full height). Not snapped to pixels: a bar
    /// grows from the centre, so a snapped bar steps two pixels at a time and twitches; fractional
    /// heights with antialiased ends glide. Mac: <c>PillBars.heights</c>.
    /// </summary>
    public static double[] Heights(IReadOnlyList<double> levels)
    {
        var heights = new double[levels.Count];
        for (int i = 0; i < heights.Length; i++)
            heights[i] = MinBarHeight + levels[i] * (MaxBarHeight - MinBarHeight);
        return heights;
    }
}
