// Test list, written before the code:
// Geometry and art (port of PillBarsTests.swift plus the Mac's numbers):
// - levels map to heights: 0 rest, 1 maximum, linear, not snapped
// - the tallest bar leaves at least 8 above and below
// - at 100 and 200 percent the scene is the Mac's at 1x and 2x: pill 95 x 38 at the margin, mark
//   square at (12, 10), bars at 38 + 7i, 3 wide, edge ring one unit, radius 10, fill 13/255
// - at 125, 150 and 175 percent every vertical edge of pill, mark square and bars is a whole pixel
//   and the bar row stays inside the pill with the mark clear of it
// - segment brightness: the point's segment is white, its neighbours half way, the rest at 0.35,
//   measured round the ring; the wave makes one lap per second and starts on the first segment
// - the mark has seven segments, mirror symmetric top to bottom, with the opening on the right
// - the shadow's layers add up to 0.65 black
// Placement:
// - 100, 125, 150 and 200 percent: centred, bottom 33 units above the work area bottom, margin round it
// - a monitor left of and above the primary (negative origin) gives the same result shifted
// - the toast sits 8 units above the pill's top
// States (port of PillPanel):
// - show presents and fades in over 0.12 s with ease out; bars are live
// - processing shows the travelling point; end of that dictation fades out over 0.09 s, then removes
// - a new recording during the fade out keeps the window on screen
// - an older dictation still processing comes back when the newer one is hidden
// - an immediate hide removes at once; starting never replaces live bars; frames stop when still
// Toast:
// - duration from the length (3.2 to 7 s); text width keeps one line or splits into two even lines

using Cypher.Logic.Overlay;

namespace Cypher.Logic.Tests.Overlay;

public class PillTests
{
    [Fact]
    public void LevelsMapToHeights()
    {
        Assert.Equal([4, 12, 20], PillMetrics.Heights([0, 0.5, 1]));
        var h = PillMetrics.Heights([0.33])[0];
        Assert.NotEqual(Math.Round(h), h);
        Assert.True((PillMetrics.Height - PillMetrics.MaxBarHeight) / 2 >= 8);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(2.0)]
    public void SceneIsTheMacsAtOneAndTwoX(double s)
    {
        var scene = PillScene.Build(new PillContent.Bars([4, 6, 8, 10, 12, 14, 20]), s);
        Assert.Equal((95 + 20) * s, scene.WindowWidth);
        Assert.Equal((38 + 20) * s, scene.WindowHeight);
        Assert.Equal(new RoundRect(10 * s, 10 * s, 95 * s, 38 * s, 10 * s), scene.Surface.Outer);
        Assert.Equal(new RoundRect(10 * s + s, 10 * s + s, 95 * s - 2 * s, 38 * s - 2 * s, 9 * s), scene.Surface.Inner);
        Assert.Equal(13.0 / 255, scene.Surface.FillWhite);
        for (int i = 0; i < 7; i++)
        {
            var bar = scene.Bars[i].Rect;
            Assert.Equal((10 + 38 + 7 * i) * s, bar.X);
            Assert.Equal(3 * s, bar.Width);
            Assert.Equal(1, scene.Bars[i].Alpha);
        }
        var tallest = scene.Bars[6].Rect;
        Assert.Equal((10 + 9) * s, tallest.Y);
        Assert.Equal(20 * s, tallest.Height);
        // The mark's square: x from 12 to 30, y from 10 to 28 inside the pill.
        var xs = scene.Mark.SelectMany(m => m.Points).Select(p => p.X).ToArray();
        var ys = scene.Mark.SelectMany(m => m.Points).Select(p => p.Y).ToArray();
        Assert.Equal((10 + 12) * s, xs.Min(), 6);
        Assert.Equal((10 + 10) * s, ys.Min(), 6);
        Assert.Equal((10 + 28) * s, ys.Max(), 6);
        Assert.All(scene.Mark, m => Assert.Equal(1, m.Alpha));
        Assert.Equal([(10 * s, 0.18), (14 * s, 0.17), (22 * s, 0.11), (25 * s, 0.066), (48 * s, 0.066)], scene.Surface.EdgeStops);
    }

    [Theory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    public void FractionalScalesKeepEdgesOnPixels(double s)
    {
        var scene = PillScene.Build(PillContent.Resting, s);
        var pill = scene.Surface.Outer;
        foreach (var v in new[] { pill.X, pill.Y, pill.Width, pill.Height })
            Assert.Equal(Math.Round(v), v);
        foreach (var bar in scene.Bars)
        {
            Assert.Equal(Math.Round(bar.Rect.X), bar.Rect.X);
            Assert.Equal(Math.Round(bar.Rect.Width), bar.Rect.Width);
            Assert.True(bar.Rect.X + bar.Rect.Width <= pill.X + pill.Width - 10 * s);
        }
        // The mark's left side (a straight vertical segment) starts on a whole pixel.
        double markLeft = scene.Mark.SelectMany(m => m.Points).Min(p => p.X);
        Assert.Equal(Math.Round(markLeft), markLeft, 6);
        double markRight = scene.Mark.SelectMany(m => m.Points).Max(p => p.X);
        Assert.True(scene.Bars[0].Rect.X - markRight >= 7 * s);
    }

    [Fact]
    public void SegmentBrightness()
    {
        Assert.Equal(1.0, PillArt.SegmentAlpha(3, 3), 9);
        Assert.Equal(0.675, PillArt.SegmentAlpha(2, 3), 9);
        Assert.Equal(0.675, PillArt.SegmentAlpha(4, 3), 9);
        Assert.Equal(0.35, PillArt.SegmentAlpha(0, 3), 9);
        // Round the ring: the opening (7) sits between the last segment (6) and the first (0).
        Assert.Equal(0.675, PillArt.SegmentAlpha(0, 7), 9);
        Assert.Equal(0.675, PillArt.SegmentAlpha(6, 7), 9);
        Assert.Equal(0, PillArt.Wave(0));
        Assert.Equal(1, PillArt.Wave(0.125), 9);
        Assert.Equal(0, PillArt.Wave(1.0), 9);
    }

    [Fact]
    public void MarkHasSevenSegmentsOpenOnTheRight()
    {
        var segments = PillArt.MarkSegments(18, 4, 1.5);
        Assert.Equal(7, segments.Length);
        var centroids = segments.Select(s => (X: s.Average(p => p.X), Y: s.Average(p => p.Y))).ToArray();
        // The first segment is upper right (y down: above the centre), then over the top.
        Assert.True(centroids[0].X > 9 && centroids[0].Y < 9);
        Assert.True(Math.Abs(centroids[1].X - 9) < 1e-9 && centroids[1].Y < 9);
        Assert.True(centroids[3].X < 9);
        // No segment on the right middle: that is the opening.
        Assert.DoesNotContain(centroids, c => c.X > 13 && Math.Abs(c.Y - 9) < 2);
        // Top and bottom mirror each other: segment i and 6 - i.
        for (int i = 0; i < 7; i++)
        {
            Assert.Equal(centroids[i].X, centroids[6 - i].X, 9);
            Assert.Equal(centroids[i].Y, 18 - centroids[6 - i].Y, 9);
        }
    }

    [Fact]
    public void ShadowAddsUpToItsStrength()
    {
        var layers = PillScene.Build(PillContent.Resting, 1).Surface.Shadow;
        Assert.Equal(12, layers.Count);
        // Where every layer overlaps, the black stacks to 0.65.
        double clear = layers.Aggregate(1.0, (left, l) => left * (1 - l.Alpha));
        Assert.Equal(0.35, clear, 9);
    }
}
