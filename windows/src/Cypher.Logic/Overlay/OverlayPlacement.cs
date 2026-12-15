namespace Cypher.Logic.Overlay;

/// <summary>A rectangle in whole physical pixels, in virtual-screen coordinates (can be negative).</summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

/// <summary>
/// Where the pill and the toast go on a monitor. Input: the monitor's work area (rcWork, which
/// leaves out the taskbar) in physical pixels and its scale (effective DPI / 96). Output: window
/// rectangles in physical pixels, ready for SetWindowPos. Mac: <c>PillPanel.origin</c> and
/// <c>Toast.origin</c>, with y turned to point down.
/// </summary>
public static class OverlayPlacement
{
    /// <summary>
    /// The pill's window: the pill centred, its bottom edge <see cref="PillMetrics.BottomGap"/>
    /// units above the work area's bottom, grown by the shadow margin on every side.
    /// </summary>
    public static PixelRect PillWindow(PixelRect workArea, double scale)
    {
        var pill = Pill(workArea, scale);
        var (_, _, margin) = PillScene.Size(scale);
        return new PixelRect(pill.Left - margin, pill.Top - margin, pill.Width + 2 * margin, pill.Height + 2 * margin);
    }

    /// <summary>The pill's own rectangle (without the shadow margin).</summary>
    public static PixelRect Pill(PixelRect workArea, double scale)
    {
        var (w, h, _) = PillScene.Size(scale);
        int left = workArea.Left + (int)PillScene.R((workArea.Width - w) / 2.0);
        int bottom = workArea.Bottom - (int)PillScene.R(PillMetrics.BottomGap * scale);
        return new PixelRect(left, bottom - h, w, h);
    }

    /// <summary>
    /// The toast's window for a surface of <paramref name="surfaceWidth"/> by
    /// <paramref name="surfaceHeight"/> pixels: centred, its bottom edge
    /// <see cref="ToastLayout.GapAbovePill"/> above the pill's top edge, so a recording that
    /// starts while a message is up never covers it.
    /// </summary>
    public static PixelRect ToastWindow(PixelRect workArea, double scale, int surfaceWidth, int surfaceHeight)
    {
        var pill = Pill(workArea, scale);
        int margin = (int)PillScene.R(ToastLayout.ShadowMargin * scale);
        int bottom = pill.Top - (int)PillScene.R(ToastLayout.GapAbovePill * scale);
        int left = workArea.Left + (int)PillScene.R((workArea.Width - surfaceWidth) / 2.0);
        return new PixelRect(left - margin, bottom - surfaceHeight - margin, surfaceWidth + 2 * margin, surfaceHeight + 2 * margin);
    }
}
