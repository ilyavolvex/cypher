// Ported from dictation-own/Tests/DictationCoreTests/HoldGestureTests.swift, case for case.
// Test list, written before the code (Mac):
// - key down starts, key up finishes with the held duration
// - auto-repeat key downs while held do nothing
// - key up without a key down does nothing
// - Escape while held cancels, the following key up does nothing
// - another key early in the hold cancels (it was a chord)
// - another key later in the hold is ignored: the hold goes on and finishes normally
// - a short press with no speech is discarded, a short press with real speech is kept
// - a long press with no speech is discarded, a long press with speech is kept
// - a keyboard click (very short voiced burst) in a quick tap does not count as speech
// - feedback: nothing before the hold threshold, then the click and the pill together; a chord
//   before the threshold has shown nothing, a chord after it (up to the chord window) still
//   cancels, and the app ends that one silently

using A = Cypher.Core.HoldGesture.Action;

namespace Cypher.Core.Tests;

public class HoldGestureTests
{
    [Fact]
    public void PressAndRelease()
    {
        var g = new HoldGesture();
        Assert.Equal(new A.Start(), g.KeyDown(10));
        Assert.Equal(new A.Finish(2.5), g.KeyUp(12.5));
        Assert.False(g.IsHeld);
    }

    [Fact]
    public void RepeatsIgnored()
    {
        var g = new HoldGesture();
        g.KeyDown(1);
        Assert.Equal(new A.None(), g.KeyDown(1.2));
        Assert.Equal(new A.Finish(1), g.KeyUp(2));
    }

    [Fact]
    public void StrayKeyUp() => Assert.Equal(new A.None(), new HoldGesture().KeyUp(3));

    [Fact]
    public void EscapeCancels()
    {
        var g = new HoldGesture();
        g.KeyDown(0);
        Assert.Equal(new A.Cancel(), g.Escape());
        Assert.Equal(new A.None(), g.KeyUp(1));
        Assert.Equal(new A.None(), g.Escape());
    }

    [Fact]
    public void ChordCancels()
    {
        var g = new HoldGesture();
        g.KeyDown(0);
        Assert.Equal(new A.Cancel(), g.OtherKey(0.2));
        Assert.Equal(new A.None(), g.KeyUp(0.5));
        Assert.Equal(new A.None(), g.OtherKey(0.6));
    }

    [Fact]
    public void LaterKeyIsIgnored()
    {
        var g = new HoldGesture();
        g.KeyDown(10);
        Assert.Equal(new A.None(), g.OtherKey(10 + HoldGesture.ChordWindow));
        Assert.Equal(new A.None(), g.OtherKey(70));
        Assert.True(g.IsHeld);
        Assert.Equal(new A.Finish(65), g.KeyUp(75));
    }

    [Fact]
    public void ShortPressNeedsRealSpeech()
    {
        Assert.False(HoldGesture.ShouldTranscribe(0.2, 0));
        Assert.False(HoldGesture.ShouldTranscribe(0.25, 0.05)); // key click
        Assert.True(HoldGesture.ShouldTranscribe(0.28, 0.2));
    }

    [Fact]
    public void LongPressNeedsSomeSpeech()
    {
        Assert.False(HoldGesture.ShouldTranscribe(3, 0));
        Assert.True(HoldGesture.ShouldTranscribe(3, 0.4));
    }

    [Fact]
    public void ClickAndPillTogetherAtTheThreshold()
    {
        Assert.Equal(HoldGesture.Feedback.Nothing, HoldGesture.FeedbackAfter(0.1));
        Assert.Equal(HoldGesture.Feedback.PillAndClick, HoldGesture.FeedbackAfter(HoldGesture.AnnounceAfter));
        Assert.Equal(HoldGesture.Feedback.PillAndClick, HoldGesture.FeedbackAfter(0.3));
        Assert.True(HoldGesture.AnnounceAfter < HoldGesture.ChordWindow);
        // A chord after the feedback, inside the chord window, still cancels.
        var g = new HoldGesture();
        g.KeyDown(0);
        Assert.Equal(new A.Cancel(), g.OtherKey(HoldGesture.ChordWindow - 0.01));
    }
}
