// Test list, written before the code:
// Live text geometry:
// - one line is exactly the pill's height (38); eight lines at most; fewer than one counts as one
// - width 420 on a normal screen, narrower on a small work area, 16 clear on each side
// - at 100, 125, 150 and 200 percent the frame is centred on the pill's own pixel rectangle
//   (left and right gaps equal within one pixel), its bottom 8 units above the pill's top,
//   every edge a whole pixel, the window grown by the shadow margin
// - the surface is anchored at the bottom: taller frames only move its top
// - a monitor with a negative origin gives the same frame shifted
// Live text states:
// - Show alone puts nothing on screen; empty updates keep it off; the first words present it at
//   their size with the pill's fade in
// - a new line grows the height over 0.14 s with ease out, never past the target (no bounce)
// - more than eight lines: height stays at eight, Overflowing is set
// - an update that empties the text keeps the size
// - Hide fades out over 0.09 s, then removes; updates after Hide are ignored; Hide when never
//   shown does nothing
// - a new take while the old one fades out keeps the window and fades back in
// - Join puts one space between settled and tentative only when neither side has one
// Pill lock:
// - Locked during recording adds an eighth segment that closes the ring on the right, the same
//   cut as the others; it is static (no alpha change) and cleared by processing, hide and a new take
// - Locked outside recording is ignored

using Cypher.Logic.Overlay;

namespace Cypher.Logic.Tests.Overlay;

public class LiveTextTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1040);

    [Fact]
    public void HeightsFollowTheLineCount()
    {
        Assert.Equal(PillMetrics.Height, LiveTextLayout.HeightFor(1));
        Assert.Equal(PillMetrics.Height, LiveTextLayout.HeightFor(0));
        Assert.Equal(3 * 19 + 19, LiveTextLayout.HeightFor(3));
        Assert.Equal(LiveTextLayout.HeightFor(8), LiveTextLayout.HeightFor(40));
        Assert.Equal(171, LiveTextLayout.MaxHeight);
    }

    [Fact]
    public void WidthNarrowsOnSmallScreens()
    {
        Assert.Equal(420, LiveTextLayout.SurfaceWidth(Screen, 1));
        Assert.Equal(420, LiveTextLayout.SurfaceWidth(new PixelRect(0, 0, 1280, 760), 1.5));
        // 400 pixels at 100 percent: 16 clear each side.
        Assert.Equal(368, LiveTextLayout.SurfaceWidth(new PixelRect(0, 0, 400, 700), 1));
        Assert.Equal(392, LiveTextLayout.TextWidth(420));
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2.0)]
    public void FrameSitsCentredAboveThePill(double scale)
    {
        var work = new PixelRect(0, 0, (int)(1920 * scale), (int)(1040 * scale));
        var pill = OverlayPlacement.Pill(work, scale);
        var frame = LiveTextLayout.Place(work, scale);
        int margin = (int)PillScene.R(10 * scale);
        Assert.Equal(margin, frame.Margin);
        int left = frame.Window.Left + margin, right = left + frame.SurfaceWidth;
        Assert.InRange(Math.Abs((left - pill.Left) - (pill.Right - right)), 0, 1);
        Assert.Equal(pill.Top - (int)PillScene.R(8 * scale), frame.Window.Top + frame.SurfaceBottom);
        Assert.Equal((int)PillScene.R(420 * scale), frame.SurfaceWidth);
        Assert.Equal(frame.SurfaceWidth + 2 * margin, frame.Window.Width);
        Assert.Equal(frame.MaxSurfaceHeight + 2 * margin, frame.Window.Height);

        // Bottom anchored: taller frames move only the top.
        var one = frame.Surface(LiveTextLayout.HeightFor(1));
        var three = frame.Surface(LiveTextLayout.HeightFor(3));
        Assert.Equal(one.Y + one.Height, three.Y + three.Height);
        Assert.True(three.Y < one.Y);
        Assert.Equal((int)PillScene.R(38 * scale), one.Height);
        // The text column sits inside the paddings.
        Assert.Equal(margin + (int)PillScene.R(14 * scale), frame.TextLeft);
        Assert.Equal(frame.SurfaceBottom - (int)PillScene.R(9.5 * scale), frame.TextBottom);
        Assert.Equal(one.Y + (int)PillScene.R(9.5 * scale), frame.TextTop(LiveTextLayout.HeightFor(1)));
    }

    [Fact]
    public void MonitorWithNegativeOriginShiftsTheFrame()
    {
        var a = LiveTextLayout.Place(Screen, 1.25);
        var b = LiveTextLayout.Place(Screen with { Left = -1920, Top = -1040 }, 1.25);
        Assert.Equal(a.Window with { Left = a.Window.Left - 1920, Top = a.Window.Top - 1040 }, b.Window);
    }

    [Fact]
    public void NothingShowsUntilTheFirstWords()
    {
        var m = new LiveTextModel();
        int presented = 0;
        m.Presented += () => presented++;
        m.Show();
        Assert.False(m.IsOnScreen);
        Assert.False(m.SetText("", "", 1, 0.5));
        Assert.False(m.IsOnScreen);
        Assert.True(m.SetText("", "Hello", 1, 1.0));
        Assert.Equal(1, presented);
        Assert.True(m.IsOnScreen);
        Assert.Equal(LiveTextLayout.HeightFor(1), m.Height(1.0));
        Assert.Equal(0, m.Opacity(1.0));
        Assert.Equal(1, m.Opacity(1.0 + LiveTextLayout.FadeIn));
    }

    [Fact]
    public void FirstWordsAppearAtTheirSize()
    {
        var m = new LiveTextModel();
        m.Show();
        m.SetText("A long first sentence", "that already wraps", 3, 2);
        Assert.Equal(LiveTextLayout.HeightFor(3), m.Height(2));
    }

    [Fact]
    public void NewLinesGrowSmoothlyWithoutBounce()
    {
        var m = new LiveTextModel();
        m.Show();
        m.SetText("One line", "", 1, 0);
        m.SetText("One line and then", " a second", 2, 1);
        double from = LiveTextLayout.HeightFor(1), to = LiveTextLayout.HeightFor(2);
        Assert.True(m.NeedsFrames(1.05));
        double previous = from;
        for (double t = 1; t <= 1 + LiveTextLayout.Grow + 0.02; t += 0.01)
        {
            double h = m.Height(t);
            Assert.InRange(h, previous, to);
            previous = h;
        }
        Assert.Equal(to, m.Height(1 + LiveTextLayout.Grow));
        // Ease out: ahead of a straight line at a third of the time.
        Assert.True(m.Height(1 + LiveTextLayout.Grow / 3) > from + (to - from) / 3);
        Assert.False(m.NeedsFrames(2));
    }

    [Fact]
    public void OverflowKeepsEightLines()
    {
        var m = new LiveTextModel();
        m.Show();
        m.SetText("words", "", 12, 0);
        Assert.True(m.Overflowing);
        Assert.Equal(LiveTextLayout.MaxHeight, m.Height(0));
        m.SetText("words", "more", 8, 1);
        Assert.False(m.Overflowing);
    }

    [Fact]
    public void EmptiedTextKeepsTheSize()
    {
        var m = new LiveTextModel();
        m.Show();
        m.SetText("", "Two lines of tentative words", 2, 0);
        m.SetText("", "", 1, 1);
        Assert.Equal(2, m.Lines);
        Assert.Equal(LiveTextLayout.HeightFor(2), m.Height(2));
        Assert.True(m.IsOnScreen);
    }

    [Fact]
    public void HideFadesOutThenRemoves()
    {
        var m = new LiveTextModel();
        int removed = 0;
        m.Removed += () => removed++;
        m.Show();
        m.SetText("Hello", "", 1, 0);
        m.Hide(1);
        Assert.False(m.IsActive);
        Assert.Equal(1, m.Opacity(1));
        Assert.Equal(0.5, m.Opacity(1 + LiveTextLayout.FadeOut / 2), 6);
        m.Frame(1 + LiveTextLayout.FadeOut / 2);
        Assert.Equal(0, removed);
        m.Frame(1 + LiveTextLayout.FadeOut);
        Assert.Equal(1, removed);
        Assert.False(m.IsOnScreen);
        Assert.False(m.NeedsFrames(2));

        // Late update after Hide: nothing.
        Assert.False(m.SetText("Hello again", "", 1, 3));
        Assert.False(m.IsOnScreen);
    }

    [Fact]
    public void HideWithoutWordsDoesNothing()
    {
        var m = new LiveTextModel();
        int removed = 0;
        m.Removed += () => removed++;
        m.Hide(0);
        m.Show();
        m.Hide(1);
        m.Frame(5);
        Assert.Equal(0, removed);
        Assert.False(m.NeedsFrames(5));
    }

    [Fact]
    public void NewTakeDuringTheFadeOutFadesBackIn()
    {
        var m = new LiveTextModel();
        int removed = 0;
        m.Removed += () => removed++;
        m.Show();
        m.SetText("First take", "", 1, 0);
        m.Hide(1);
        m.Show();
        m.SetText("Second", "", 1, 1.05);
        m.Frame(1 + LiveTextLayout.FadeOut + 0.01);
        Assert.Equal(0, removed);
        Assert.True(m.IsOnScreen);
        Assert.Equal(1, m.Opacity(2));
    }

    [Theory]
    [InlineData("Hello", "world", "Hello", " world")]
    [InlineData("Hello ", "world", "Hello ", "world")]
    [InlineData("Hello", " world", "Hello", " world")]
    [InlineData("", "world", "", "world")]
    [InlineData("Hello", "", "Hello", "")]
    [InlineData("Привет", "мир", "Привет", " мир")]
    public void JoinSpacesTheTwoParts(string settled, string tentative, string expectedSettled, string expectedTentative)
    {
        var (s, t) = LiveTextModel.Join(settled, tentative);
        Assert.Equal(expectedSettled, s);
        Assert.Equal(expectedTentative, t);
    }

    [Fact]
    public void LockedClosesTheRing()
    {
        var model = new PillModel();
        model.Show(0);
        Assert.Equal(7, PillScene.Build(model.Content, 2).Mark.Count);
        model.Locked = true;
        var scene = PillScene.Build(model.Content, 2);
        Assert.Equal(8, scene.Mark.Count);
        var lockSegment = scene.Mark[7];
        Assert.Equal(1, lockSegment.Alpha);
        // On the right side of the mark, the opening, and mirror symmetric about the mark's centre line.
        double markLeft = scene.Mark.Take(7).SelectMany(s => s.Points).Min(p => p.X);
        double markRight = scene.Mark.Take(7).SelectMany(s => s.Points).Max(p => p.X);
        double centreY = scene.Mark.Take(7).SelectMany(s => s.Points).Average(p => p.Y);
        Assert.True(lockSegment.Points.Min(p => p.X) > (markLeft + markRight) / 2);
        Assert.Equal(centreY, lockSegment.Points.Average(p => p.Y), 6);
        // The same cut as the left side (position 4), mirrored.
        var left = scene.Mark[3].Points.Select(p => p.Y).OrderBy(y => y).ToArray();
        var right = lockSegment.Points.Select(p => p.Y).OrderBy(y => y).ToArray();
        Assert.Equal(left, right, (a, b) => Math.Abs(a - b) < 1e-9);

        // Still while the bars move.
        model.Frame(0.5);
        Assert.Equal(8, PillScene.Build(model.Content, 2).Mark.Count);

        model.ShowProcessing(1, 1);
        Assert.False(model.Locked);
        Assert.Equal(7, PillScene.Build(model.Content, 2).Mark.Count);
    }

    [Fact]
    public void LockedClearsOnHideAndNewTakeAndIsIgnoredOutsideRecording()
    {
        var model = new PillModel();
        model.Locked = true;
        Assert.False(model.Locked);
        model.Show(0);
        model.Locked = true;
        model.Hide(false, 1);
        Assert.False(model.Locked);
        model.Show(2);
        Assert.False(model.Locked);
        Assert.Equal(7, PillScene.Build(model.Content, 1).Mark.Count);
    }
}
