using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Tests.Paste;

namespace Cypher.Logic.Tests.Flow;

// Test list, written before the code (1.1.0, live text in the dictation flow):
// - setting off: no preview is started and the view is never called, even with both available
// - setting on: the view shows at the click, then one tick a second while the take runs; each
//   tick's words reach the view after the text rules; the view hides at key up, before the stop
//   click and the paste
// - a tick still decoding when the next second comes: never two at once, the next one waits
//   (1.1.0 pacing: until LivePacing.NextStart after the slow one ended)
// - pacing with the fake clock: fast ticks keep one a second; slow ticks rest twice their own
//   length (the expected schedule, a third of the time busy); mixed lengths follow tick by tick
// - audio of a skipped tick is not lost: every sample reaches the preview once, in order, and
//   the tick after a skip gets the audio since the skipped one
// - v1.2: the words run through the same TextPipeline as the paste (repeats, verbal fillers
//   when switched on) and get no final full stop
// - LivePacing.NextStart itself: one second at most, twice the tick's length after it ends
// - a tick that finishes after the take ended updates nothing
// - a preview that fails or skips (null) shows nothing new and the take goes on
// - no preview available (model not loaded, a transcriber without one): no view at all
public class LiveTextFlowTests
{
    private static FlowRig Rig(FakeView view, ILivePreview? preview, bool on = true)
    {
        var rig = new FlowRig(liveText: view);
        if (preview is ScriptedPreview scripted) scripted.Clock = rig.Clock;
        rig.Transcriber.Preview = preview;
        rig.Settings.LiveText = on;
        rig.Script.Clear();
        return rig;
    }

    [Fact]
    public void SettingOffStartsNothing()
    {
        var view = new FakeView();
        using var rig = Rig(view, new ScriptedPreview(), on: false);
        rig.Dictate("Hello there", holdMs: 3200);
        Assert.Empty(view.Log);
        Assert.DoesNotContain("preview start", rig.Script.Select(l => l[(l.IndexOf(' ') + 1)..]));
    }

    [Fact]
    public void ShowsAtTheClickTicksEachSecondAndHidesAtKeyUp()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview();
        using var rig = Rig(view, preview);
        rig.Transcriber.NextText = "Hello there";
        rig.Down();
        rig.Flow();
        rig.Ms(3200);
        rig.Up();
        rig.Ms(100);
        Assert.Equal(5, view.Log.Count);
        Assert.Equal("show", view.Log[0]);
        Assert.Equal("hide", view.Log[4]);
        // The filler is gone and the tentative words follow the settled sentence's capital rules.
        Assert.Equal("update [So this is.|The take]", view.Log[1]);
        Assert.Equal(3, preview.Ticks);
        Assert.Equal(["0 recorder start 1", "150 sound start", "150 pill show", "150 preview start"], rig.Script.Take(4));
        Assert.Single(rig.Paster.Pasted);
    }

    [Fact]
    public void TickStillRunningDelaysTheNext()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Hold = new TaskCompletionSource<(string, string)?>() };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(3200);
        // The first tick started at 1.15 s and never finished: no second one meanwhile.
        Assert.Equal(1, preview.Ticks);
        preview.Hold.SetResult(("Late words.", ""));
        Assert.Equal(["show", "update [Late words.|]"], view.Log);
        // It took 2.05 s, so the next starts 4.1 s after it ended: at 7.3 s.
        rig.Ms(4050);
        Assert.Equal(1, preview.Ticks);
        rig.Ms(100);
        Assert.Equal(2, preview.Ticks);
        Assert.Equal([1150, 7300], preview.StartsMs);
    }

    [Fact]
    public void FastTicksKeepOneASecond()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Seconds = [0.3] };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(6000);
        // A third of a second is the most that still fits: 0.3 s plus twice that is under a second.
        Assert.Equal([1150, 2150, 3150, 4150, 5150], preview.StartsMs);
    }

    [Fact]
    public void SlowTicksStretchTheRhythmToAThirdOfTheTime()
    {
        var view = new FakeView();
        // About what a machine three times slower than the M4 takes per tick.
        var preview = new ScriptedPreview { Seconds = [0.75] };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(12_000);
        Assert.Equal([1150, 3400, 5650, 7900, 10150], preview.StartsMs);
        // Busy 0.75 s of every 2.25 s.
        var gaps = preview.StartsMs.Zip(preview.StartsMs.Skip(1), (a, b) => b - a);
        Assert.All(gaps, g => Assert.Equal(1.0 / 3, 0.75 / (g / 1000.0), 6));
        Assert.Equal(5, view.Log.Count(l => l.StartsWith("update", StringComparison.Ordinal)));
    }

    [Fact]
    public void EachTickIsPacedByItsOwnLength()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Seconds = [0.2, 1.5, 0.4, 0.1] };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(9000);
        // 1.15 + 1; 2.15 + 1.5 + 3; 6.65 + 1.2 (0.4 s plus its 0.8 s rest is more than a second); then a second.
        Assert.Equal([1150, 2150, 6650, 7850, 8850], preview.StartsMs);
    }

    [Fact]
    public void SkippedTickLosesNoAudio()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Skip = [2, 3] };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(4200);
        Assert.Equal(4, preview.Ticks);
        // A skipped tick still rested only the one second.
        Assert.Equal([1150, 2150, 3150, 4150], preview.StartsMs);
        // Each tick got the audio since the previous one, skipped or not; together, the whole take
        // so far, once and in order. The preview keeps what a skipped tick was handed (the
        // engine's side of this is LiveTextEngineTests.TickWhileTheEngineIsBusyIsSkippedAndKeepsItsAudio).
        Assert.Equal([1150 * 16, 1000 * 16, 1000 * 16, 1000 * 16], preview.Received.Select(r => r.Length));
        var all = preview.Received.SelectMany(r => r).ToArray();
        Assert.Equal(Enumerable.Range(0, 4150 * 16).Select(i => (float)i), all);
        Assert.Equal(["show", "update [So this is.|The take]", "update [So this is.|The take]"], view.Log);
    }

    [Fact]
    public void NextStartIsASecondOrTwiceTheTickAfterIt()
    {
        Assert.Equal(11, LivePacing.NextStart(10, 10.2), 9);
        Assert.Equal(11, LivePacing.NextStart(10, 10 + 1.0 / 3), 9);
        Assert.Equal(12.25, LivePacing.NextStart(10, 10.75), 9);
        Assert.Equal(14.5, LivePacing.NextStart(10, 11.5), 9);
        Assert.Equal(13, LivePacing.NextStart(10, 11), 9);
    }

    [Fact]
    public void TickFinishingAfterTheTakeUpdatesNothing()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Hold = new TaskCompletionSource<(string, string)?>() };
        using var rig = Rig(view, preview);
        rig.Down();
        rig.Flow();
        rig.Ms(1500);
        rig.Up();
        preview.Hold.SetResult(("Too late.", ""));
        rig.Ms(100);
        Assert.Equal(["show", "hide"], view.Log);
    }

    [Fact]
    public void FailedOrSkippedTicksShowNothingNew()
    {
        var view = new FakeView();
        var preview = new ScriptedPreview { Fail = true };
        using var rig = Rig(view, preview);
        rig.Transcriber.NextText = "Still pasted";
        rig.Dictate("Still pasted", holdMs: 2500);
        Assert.Equal(["show", "hide"], view.Log);
        Assert.Single(rig.Paster.Pasted);
    }

    [Theory]
    [InlineData(true, "update [So I think it works|the take]")]
    [InlineData(false, "update [So, you know, I think it works|the take]")]
    public void PreviewRunsTheTextPipeline(bool verbal, string expected)
    {
        var view = new FakeView();
        // Four words and no period: the full stop stays a paste-only step.
        var preview = new ScriptedPreview { Text = ("so, you know, I I think it works", "the take") };
        using var rig = Rig(view, preview);
        rig.Settings.RemoveVerbalFillers = verbal;
        rig.Down();
        rig.Flow();
        rig.Ms(1200);
        Assert.Equal(expected, view.Log[1]);
        rig.Up();
        rig.Ms(100);
    }

    [Fact]
    public void NoPreviewNoView()
    {
        var view = new FakeView();
        using var rig = Rig(view, preview: null);
        rig.Dictate("Hello", holdMs: 2500);
        Assert.Empty(view.Log);
    }

    private sealed class FakeView : ILiveText
    {
        public readonly List<string> Log = [];
        public void Show() => Log.Add("show");
        public void Update(string settled, string tentative) => Log.Add($"update [{settled}|{tentative}]");
        public void Hide() => Log.Add("hide");
    }

    private sealed class ScriptedPreview : ILivePreview
    {
        public int Ticks;
        public bool Fail;
        /// <summary>When set, the next tick waits for the test.</summary>
        public TaskCompletionSource<(string, string)?>? Hold;
        /// <summary>How long each tick takes on the rig's clock, in order; the last repeats. None: instant.</summary>
        public double[] Seconds = [];
        /// <summary>Ticks (counted from 1) that come back skipped, as when the engine is busy.</summary>
        public int[] Skip = [];
        public readonly List<double> StartsMs = [];
        public readonly List<float[]> Received = [];
        public int ReusedWindows => 0;

        public async Task<(string Settled, string Tentative)?> TickAsync(float[] newSamples, CancellationToken cancellation)
        {
            int tick = ++Ticks;
            var clock = Clock!;
            StartsMs.Add(Math.Round(clock.Now * 1000));
            Received.Add(newSamples);
            if (Fail) throw new InvalidOperationException("engine");
            if (Hold is { Task.IsCompleted: false } hold) return await hold.Task;
            if (Seconds.Length > 0) await clock.Delay(TimeSpan.FromSeconds(Seconds[Math.Min(tick, Seconds.Length) - 1]));
            if (Skip.Contains(tick)) return null;
            return Text;
        }

        public ManualClock? Clock;
        /// <summary>What every tick returns: settled and tentative words.</summary>
        public (string, string) Text = ("so uh this is.", "the take");
    }
}
