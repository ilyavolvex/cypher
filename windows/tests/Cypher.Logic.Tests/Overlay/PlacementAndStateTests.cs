using Cypher.Logic.Overlay;

namespace Cypher.Logic.Tests.Overlay;

public class PlacementTests
{
    /// <summary>A 1920 x 1080 monitor with a 48 px taskbar at the bottom, at 100 percent.</summary>
    static readonly PixelRect Work = new(0, 0, 1920, 1032);

    [Theory]
    // scale, pill w, pill h, margin, bottom gap
    [InlineData(1.0, 95, 38, 10, 33)]
    [InlineData(1.25, 119, 48, 13, 41)]
    [InlineData(1.5, 143, 57, 15, 50)]
    [InlineData(2.0, 190, 76, 20, 66)]
    public void PillSitsCentredAboveTheTaskbar(double scale, int w, int h, int margin, int gap)
    {
        // The work area in physical pixels grows with the scale on a bigger panel.
        var work = new PixelRect(0, 0, (int)(1920 * scale), (int)(1032 * scale));
        var pill = OverlayPlacement.Pill(work, scale);
        Assert.Equal(w, pill.Width);
        Assert.Equal(h, pill.Height);
        Assert.Equal(work.Bottom - gap, pill.Bottom);
        Assert.True(Math.Abs(pill.Left - work.Left - (work.Right - pill.Right)) <= 1);
        var window = OverlayPlacement.PillWindow(work, scale);
        Assert.Equal(new PixelRect(pill.Left - margin, pill.Top - margin, w + 2 * margin, h + 2 * margin), window);
    }

    [Theory]
    [InlineData(-2560, 0, 1.25)]    // left of the primary
    [InlineData(0, -1440, 1.5)]     // above the primary
    [InlineData(-1280, -1024, 1.0)] // left and above
    public void NegativeOriginShiftsTheSameWay(int left, int top, double scale)
    {
        var atZero = new PixelRect(0, 0, 2560, 1392);
        var shifted = atZero with { Left = left, Top = top };
        var a = OverlayPlacement.PillWindow(atZero, scale);
        var b = OverlayPlacement.PillWindow(shifted, scale);
        Assert.Equal(a with { Left = a.Left + left, Top = a.Top + top }, b);
        Assert.True(b.Left < 0 || b.Top < 0);
    }

    [Fact]
    public void ToastSitsEightAbovePill()
    {
        var pill = OverlayPlacement.Pill(Work, 1);
        var toast = OverlayPlacement.ToastWindow(Work, 1, 200, 38);
        Assert.Equal(pill.Top - 8, toast.Bottom - 10);
        Assert.Equal(200 + 20, toast.Width);
    }
}

public class PillModelTests
{
    sealed class Probe
    {
        public int Presented, Removed;
        public Probe(PillModel model)
        {
            model.Presented += () => Presented++;
            model.Removed += () => Removed++;
        }
    }

    [Fact]
    public void ShowFadesInWithEaseOut()
    {
        var model = new PillModel();
        var probe = new Probe(model);
        model.Show(10);
        Assert.Equal(1, probe.Presented);
        Assert.True(model.IsOnScreen);
        Assert.Equal(0, model.Opacity(10));
        double half = model.Opacity(10.06);
        Assert.True(half > 0.5 && half < 1, $"ease out is ahead of linear at half time: {half}");
        Assert.Equal(1, model.Opacity(10.12));
        Assert.IsType<PillContent.Bars>(model.Content);
        Assert.True(model.NeedsFrames(11));
    }

    [Fact]
    public void ProcessingThenEndFadesOutAndRemoves()
    {
        var model = new PillModel();
        var probe = new Probe(model);
        model.Show(0);
        model.Frame(0.5);
        model.ShowProcessing(1, 1);
        model.Frame(1.25);
        Assert.Equal(new PillContent.Processing(2), model.Content);
        model.EndProcessing(1, 2);
        Assert.Equal(0.5, model.Opacity(2.045), 9);
        model.Frame(2.05);
        Assert.Equal(0, probe.Removed);
        model.Frame(2.1);
        Assert.Equal(1, probe.Removed);
        Assert.False(model.IsOnScreen);
        Assert.False(model.NeedsFrames(2.2));
    }

    [Fact]
    public void NewRecordingDuringFadeOutKeepsTheWindow()
    {
        var model = new PillModel();
        var probe = new Probe(model);
        model.Show(0);
        model.Hide(false, 1);
        model.Show(1.05);
        model.Frame(1.2);
        Assert.Equal(0, probe.Removed);
        Assert.True(model.IsOnScreen);
        Assert.Equal(1, model.Opacity(1.2));
    }

    [Fact]
    public void OlderDictationComesBackWhenTheNewerOneEnds()
    {
        var model = new PillModel();
        model.Show(0);
        model.ShowProcessing(1, 1);
        model.Show(2);                  // a new recording takes the pill over
        model.Hide(true, 2.3);          // released early: nothing of its own
        Assert.True(model.IsOnScreen);
        Assert.Equal(PillArt.Wave(1.3), Assert.IsType<PillContent.Processing>(model.Content).Wave, 9);
        model.EndProcessing(1, 3);
        model.Frame(3.2);
        Assert.False(model.IsOnScreen);
    }

    [Fact]
    public void ImmediateHideRemovesAtOnce()
    {
        var model = new PillModel();
        var probe = new Probe(model);
        model.ShowStarting(0);
        Assert.IsType<PillContent.Starting>(model.Content);
        Assert.False(model.NeedsFrames(1));
        model.Show(1);
        model.ShowStarting(1.1);
        Assert.IsType<PillContent.Bars>(model.Content);
        model.Hide(true, 2);
        Assert.Equal(1, probe.Removed);
        Assert.Equal(0, model.Opacity(2));
    }

    [Fact]
    public void LateEndOfAnOlderDictationDoesNothing()
    {
        var model = new PillModel();
        model.Show(0);
        model.ShowProcessing(1, 1);
        model.Show(2);
        model.EndProcessing(1, 2.5);
        Assert.IsType<PillContent.Bars>(model.Content);
        Assert.True(model.IsOnScreen);
    }
}

public class ToastLayoutTests
{
    [Fact]
    public void DurationFollowsLength()
    {
        Assert.Equal(3.2, ToastLayout.Duration("Copied"));
        Assert.Equal(6.0, ToastLayout.Duration(new string('a', 100)), 9);
        Assert.Equal(7, ToastLayout.Duration(new string('a', 300)));
    }

    [Fact]
    public void TextWidthKeepsOneLineOrSplitsEvenly()
    {
        Assert.Equal(201, ToastLayout.TextWidth(199.3));
        Assert.Equal(368, ToastLayout.TextWidth(367));
        Assert.Equal(279, ToastLayout.TextWidth(500)); // ceil(501 / 2) + 28
        Assert.Equal(368, ToastLayout.TextWidth(900));
    }
}
