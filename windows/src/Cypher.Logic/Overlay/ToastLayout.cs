using System.Globalization;

namespace Cypher.Logic.Overlay;

/// <summary>
/// The toast's numbers, copied from <c>Toast.swift</c>: a short message in the pill's look
/// (same fill, edge, radius and shadow, the mark on the left), at most two lines.
/// </summary>
public static class ToastLayout
{
    /// <summary>Space between the pill's top edge and the message.</summary>
    public const double GapAbovePill = 8;
    /// <summary>Transparent room round the surface for the shadow.</summary>
    public const double ShadowMargin = 10;
    public const double MaxWidth = 420;
    /// <summary>The mark, its gap and the paddings take this much of the surface's width.</summary>
    public const double Chrome = 52;
    public const double PaddingLeft = PillMetrics.MarkX, PaddingRight = 14, PaddingVertical = 9;
    public const double MarkGap = 8;
    public const double MinHeight = PillMetrics.Height;
    public const double FontSize = 13;
    public const double LineSpacing = 1;
    public const int MaxLines = 2;
    public const double FadeIn = 0.15, FadeOut = 0.25;

    /// <summary>Long enough to read: a little over three seconds, more for a message of two lines.</summary>
    public static double Duration(string message) =>
        // Swift counts characters as grapheme clusters, as text elements do.
        Math.Min(7, Math.Max(3.2, new StringInfo(message).LengthInTextElements * 0.06));

    /// <summary>
    /// The text's width from its measured one-line width: its own when it fits one line; for a
    /// longer message, the width that splits it into two lines of about the same length (a full
    /// first line with one stray word under it looks like a mistake).
    /// </summary>
    public static double TextWidth(double measuredOneLine)
    {
        double widest = MaxWidth - Chrome;
        double natural = Math.Ceiling(measuredOneLine) + 1;
        if (natural <= widest) return natural;
        return Math.Min(widest, Math.Ceiling(natural / 2) + 28);
    }
}
