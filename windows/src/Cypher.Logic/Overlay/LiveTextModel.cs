namespace Cypher.Logic.Overlay;

/// <summary>
/// Numbers of the live text frame: the words of the running take in a read-only frame above the
/// pill, in the pill's look (same fill, edge, radius and shadow). Units are DIPs.
/// </summary>
/// <remarks>
/// One line plus the paddings is exactly the pill's height (38), so the frame starts as a wide
/// sibling of the pill and grows upward from there one line at a time.
/// </remarks>
public static class LiveTextLayout
{
    /// <summary>Wide enough for about 60 Latin or Cyrillic characters a line at 13: a sentence reads in two or three lines.</summary>
    public const double Width = 420;
    /// <summary>On a narrow work area the frame keeps this much clear on each side.</summary>
    public const double SideMargin = 16;
    public const double PaddingHorizontal = 14;
    /// <summary>Half of 38 minus one line of 19: one line sits in a frame as tall as the pill.</summary>
    public const double PaddingVertical = 9.5;
    public const double FontSize = 13;
    /// <summary>A fixed line box (WPF BlockLineHeight), so a line count gives the height exactly.</summary>
    public const double LineHeight = 19;
    /// <summary>Past this the oldest lines leave at the top under a fade.</summary>
    public const int MaxLines = 8;
    /// <summary>Space between the pill's top edge and the frame, the toast's gap.</summary>
    public const double GapAbovePill = ToastLayout.GapAbovePill;
    /// <summary>Transparent room round the surface for the shadow.</summary>
    public const double ShadowMargin = PillMetrics.Margin;
    /// <summary>Height change per new line: short and ease-out, no overshoot.</summary>
    public const double Grow = 0.14;
    /// <summary>The pill's own fade lengths.</summary>
    public const double FadeIn = PillModel.FadeIn, FadeOut = PillModel.FadeOut;
    /// <summary>White for words that will not change; this much white for the latest words that may.</summary>
    public const double SettledAlpha = 1, TentativeAlpha = 0.5;
    /// <summary>
    /// When lines are cut off at the top, the text fades in over this height from the clip's top:
    /// one and a half lines, so the top line reads clearly dimmed (about a third of its brightness)
    /// and the edge says "more above" instead of looking like a cut.
    /// </summary>
    public const double TopFade = 1.5 * LineHeight;

    /// <summary>Surface width on a work area: <see cref="Width"/>, narrower when the screen is.</summary>
    public static double SurfaceWidth(PixelRect workArea, double scale) =>
        Math.Max(160, Math.Min(Width, workArea.Width / scale - 2 * SideMargin));

    /// <summary>Width the text wraps at.</summary>
    public static double TextWidth(double surfaceWidth) => surfaceWidth - 2 * PaddingHorizontal;

    /// <summary>Surface height for a number of wrapped lines: one line at least, <see cref="MaxLines"/> at most.</summary>
    public static double HeightFor(int lines) => Math.Clamp(lines, 1, MaxLines) * LineHeight + 2 * PaddingVertical;

    public static double MaxHeight => HeightFor(MaxLines);

    /// <summary>
    /// The frame's window on a monitor, sized for the tallest frame so a new line never moves or
    /// resizes the window: the surface grows inside it, anchored at the bottom. Centred on the
    /// pill's own pixel rectangle (not on the work area) so both share a centre line to the pixel.
    /// </summary>
    public static LiveTextFrame Place(PixelRect workArea, double scale)
    {
        var pill = OverlayPlacement.Pill(workArea, scale);
        int width = (int)PillScene.R(SurfaceWidth(workArea, scale) * scale);
        int maxHeight = (int)PillScene.R(MaxHeight * scale);
        int margin = (int)PillScene.R(ShadowMargin * scale);
        int left = pill.Left + (int)PillScene.R((pill.Width - width) / 2.0);
        int bottom = pill.Top - (int)PillScene.R(GapAbovePill * scale);
        var window = new PixelRect(left - margin, bottom - maxHeight - margin, width + 2 * margin, maxHeight + 2 * margin);
        return new LiveTextFrame(window, scale, margin, width, maxHeight);
    }
}

/// <summary>
/// The live text window on one monitor, in physical pixels. Surface coordinates are relative to
/// the window's top left.
/// </summary>
public sealed record LiveTextFrame(PixelRect Window, double Scale, int Margin, int SurfaceWidth, int MaxSurfaceHeight)
{
    /// <summary>The surface's bottom edge in the window; fixed, the surface grows upward from it.</summary>
    public int SurfaceBottom => Margin + MaxSurfaceHeight;

    /// <summary>The surface at <paramref name="height"/> DIPs, in whole pixels so the hairline stays crisp.</summary>
    public (int X, int Y, int Width, int Height) Surface(double height)
    {
        int h = (int)PillScene.R(height * Scale);
        return (Margin, SurfaceBottom - h, SurfaceWidth, h);
    }

    /// <summary>Left edge of the text in the window, whole pixels.</summary>
    public int TextLeft => Margin + (int)PillScene.R(LiveTextLayout.PaddingHorizontal * Scale);

    /// <summary>Bottom of the last line in the window, whole pixels: the text is anchored here.</summary>
    public int TextBottom => SurfaceBottom - (int)PillScene.R(LiveTextLayout.PaddingVertical * Scale);

    /// <summary>Top of the visible text area for a surface of <paramref name="height"/> DIPs (text above it is clipped).</summary>
    public int TextTop(double height) => Surface(height).Y + (int)PillScene.R(LiveTextLayout.PaddingVertical * Scale);
}

/// <summary>
/// The live text frame's states and motion without a window, like <see cref="PillModel"/>. The
/// window lays the text out, counts its wrapped lines and passes them to <see cref="SetText"/>;
/// then once per rendered frame it calls <see cref="Frame"/> and draws the surface at
/// <see cref="Height"/> and <see cref="Opacity"/>. Time is passed in, so tests drive it without waiting.
/// </summary>
/// <remarks>
/// The frame stays off screen until the first words arrive: the pill already says it listens,
/// and a take shorter than the first preview (about a second) would otherwise flash an empty box.
/// </remarks>
public sealed class LiveTextModel
{
    private enum Phase { Hidden, Waiting, Showing }

    private Phase _phase = Phase.Hidden;
    private Fade _fade = Fade.Steady(0);
    private Fade _height = Fade.Steady(LiveTextLayout.HeightFor(1));
    private bool _removing;

    /// <summary>Place the window on the pill's monitor and show it without activation.</summary>
    public event Action? Presented;
    /// <summary>Take the window off screen.</summary>
    public event Action? Removed;

    /// <summary>The text as last set, settled words first.</summary>
    public string Settled { get; private set; } = "";
    public string Tentative { get; private set; } = "";
    /// <summary>Wrapped lines of the whole text, as the window counted them.</summary>
    public int Lines { get; private set; }
    /// <summary>More lines than fit: the oldest are cut off at the top under a fade.</summary>
    public bool Overflowing => Lines > LiveTextLayout.MaxLines;
    public bool IsOnScreen { get; private set; }
    /// <summary>A take is running and its text is wanted (shown or waiting for the first words).</summary>
    public bool IsActive => _phase != Phase.Hidden;

    public double Opacity(double now) => _fade.At(now);
    public double Height(double now) => _height.At(now);
    public double TargetHeight => _height.To;

    /// <summary>
    /// The height is still moving to its target. While it grows, the newest top line is revealed
    /// through the surface's top padding under a soft fade, instead of being sliced at the text
    /// edge; at rest that band is empty, so nothing changes when the growth ends.
    /// </summary>
    public bool Growing(double now) => !_height.IsDone(now);

    public bool NeedsFrames(double now) => !_fade.IsDone(now) || !_height.IsDone(now) || _removing;

    /// <summary>A take started: an empty frame waits, off screen, for its first words.</summary>
    /// <remarks>A frame still fading out from the previous take stays until then, and fades back in with the new words.</remarks>
    public void Show()
    {
        _phase = Phase.Waiting;
        Settled = Tentative = "";
        Lines = 0;
    }

    /// <summary>
    /// New text and its wrapped line count. Ignored when no take is running (an update that
    /// arrives after Hide). Returns true when the window must lay out and redraw.
    /// </summary>
    public bool SetText(string settled, string tentative, int lines, double now)
    {
        if (_phase == Phase.Hidden) return false;
        bool empty = settled.Length == 0 && tentative.Length == 0;
        if (_phase == Phase.Waiting && empty) return false;
        bool changed = settled != Settled || tentative != Tentative || lines != Lines;
        Settled = settled;
        Tentative = tentative;
        // An update that empties the text (the preview took a word back) keeps the frame's size:
        // shrinking to nothing and growing again a second later would flicker.
        if (!empty) Lines = lines;
        double target = LiveTextLayout.HeightFor(Lines);
        if (_phase == Phase.Waiting)
        {
            _phase = Phase.Showing;
            // The first words appear at their size; only later lines animate.
            _height = Fade.Steady(target);
            Present(now);
            return true;
        }
        if (target != _height.To) _height = new Fade(_height.At(now), target, now, LiveTextLayout.Grow, EaseOut: true);
        return changed;
    }

    /// <summary>The take ended: the frame fades out. Safe when nothing is shown.</summary>
    public void Hide(double now)
    {
        var was = _phase;
        _phase = Phase.Hidden;
        if (was != Phase.Showing || !IsOnScreen) return;
        _fade = new Fade(_fade.At(now), 0, now, LiveTextLayout.FadeOut, EaseOut: false);
        _removing = true;
    }

    /// <summary>One rendered frame: finishes a fade out.</summary>
    public void Frame(double now)
    {
        if (!_removing || !_fade.IsDone(now)) return;
        _removing = false;
        IsOnScreen = false;
        Removed?.Invoke();
    }

    private void Present(double now)
    {
        _removing = false;
        double current = IsOnScreen ? _fade.At(now) : 0;
        IsOnScreen = true;
        Presented?.Invoke();
        _fade = new Fade(current, 1, now, LiveTextLayout.FadeIn, EaseOut: true);
    }

    /// <summary>
    /// The text as one run of words: settled, then tentative, with one space between them when
    /// neither side brings its own. The preview decode hands over the two parts separately.
    /// </summary>
    public static (string Settled, string Tentative) Join(string settled, string tentative)
    {
        if (settled.Length > 0 && tentative.Length > 0 && !char.IsWhiteSpace(settled[^1]) && !char.IsWhiteSpace(tentative[0]))
            tentative = " " + tentative;
        return (settled, tentative);
    }
}
