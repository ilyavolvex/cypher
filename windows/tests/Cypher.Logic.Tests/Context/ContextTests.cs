using Cypher.Core;
using Cypher.Logic.Context;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Tests.Paste;

namespace Cypher.Logic.Tests.Context;

// Test list (Mac: ContextProbe in InsertionPoint.swift):
// - a password field is secure and nothing is read from it
// - a list item, button or table cell is "no text field"; an unknown control type reads nothing
// - an edit field at its start is known empty; mid text gives the tail, capped at 64 units,
//   without a lone surrogate half
// - after the cursor: empty is the field end, else the first text element; not read is unknown
// - the probe: terminals are never read (skipped, safe for History); the read finishes whenever
//   the reader answers, the 50 ms limit is the controller's at the point of use; a reader that
//   throws (at once or later) is a failed read, never safe for History; no focused element is
//   a finished read that found nothing, safe for History; a password field is never safe
public class ContextTests
{
    private const string App = "notepad";

    [Fact]
    public void PasswordFieldIsSecureAndUnread()
    {
        var read = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, IsPassword: true, Before: "secret"));
        Assert.True(read.IsSecureField);
        Assert.IsType<Joiner.Context.Unknown>(read.Context);
    }

    [Theory]
    [InlineData(FocusReading.ListItem)]
    [InlineData(FocusReading.Button)]
    [InlineData(FocusReading.DataItem)]
    public void NonTextElementHasNoTextField(int type)
    {
        var read = FocusReading.Interpret(App, new FocusSnapshot(type, false));
        Assert.True(read.HasNoTextField);
        Assert.IsType<Joiner.Context.Unknown>(read.Context);
    }

    [Fact]
    public void UnknownControlTypeReadsNothing()
    {
        const int pane = 50033;
        var read = FocusReading.Interpret(App, new FocusSnapshot(pane, false, Before: "", After: ""));
        Assert.False(read.HasNoTextField);
        Assert.IsType<Joiner.Context.Unknown>(read.Context);
        Assert.IsType<Joiner.Following.Unknown>(read.Following);
    }

    [Fact]
    public void FieldStartIsKnownEmpty()
    {
        var read = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, false, Before: "", After: ""));
        Assert.Equal(new Joiner.Context.Known(""), read.Context);
        Assert.IsType<Joiner.Following.End>(read.Following);
    }

    [Fact]
    public void BeforeIsCappedAt64()
    {
        var before = new string('a', 100) + "end.";
        var read = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Document, false, Before: before));
        var known = Assert.IsType<Joiner.Context.Known>(read.Context);
        Assert.Equal(64, known.Before.Length);
        Assert.EndsWith("end.", known.Before);
    }

    [Fact]
    public void CutThroughASurrogatePairDropsTheHalf()
    {
        var before = "\U0001F600" + new string('b', 63);
        Assert.Equal(65, before.Length);
        Assert.Equal(new string('b', 63), FocusReading.Tail(before));
    }

    [Fact]
    public void FollowingIsTheFirstTextElement()
    {
        var read = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, false, Before: "Hi", After: "éx"));
        Assert.Equal(new Joiner.Following.Character("é"), read.Following);
        var unread = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, false, Before: "Hi"));
        Assert.IsType<Joiner.Following.Unknown>(unread.Following);
    }

    [Fact]
    public void FinalParagraphMarkCountsAsTheEnd()
    {
        var last = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Document, false, Before: "Hi", After: "\r", AfterIsLast: true));
        Assert.IsType<Joiner.Following.End>(last.Following);
        var inner = FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Document, false, Before: "Hi", After: "\r"));
        Assert.Equal(new Joiner.Following.Character("\r"), inner.Following);
    }

    [Fact]
    public void NoFocusedElementIsAFinishedReadThatFoundNothing()
    {
        var read = FocusReading.Interpret(App, null);
        Assert.Equal(ContextRead.Unknown(App) with { Status = ContextReadStatus.NothingFocused }, read);
        Assert.True(read.IsSafeForHistory);
    }

    [Fact]
    public void PasswordFieldIsNeverSafeForHistory()
    {
        Assert.False(FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, IsPassword: true)).IsSafeForHistory);
        Assert.False(ContextRead.Failed(App).IsSafeForHistory);
        Assert.True(FocusReading.Interpret(App, new FocusSnapshot(FocusReading.Edit, false, Before: "")).IsSafeForHistory);
    }

    private sealed class FakeReader(string app) : IFocusReader
    {
        public TaskCompletionSource<FocusSnapshot?> Pending { get; } = new();
        public Exception? ThrowAtOnce { get; set; }
        public int Reads { get; private set; }
        public string ForegroundApp() => app;

        public Task<FocusSnapshot?> ReadAsync()
        {
            Reads++;
            if (ThrowAtOnce is { } e) throw e;
            return Pending.Task;
        }
    }

    [Fact]
    public void TerminalsAreNeverRead()
    {
        var reader = new FakeReader("WindowsTerminal");
        var pending = new ContextProbe(reader, new ManualClock()).Start();
        Assert.True(pending.Finished.IsCompletedSuccessfully);
        Assert.Equal(0, reader.Reads);
        var read = pending.Finished.Done();
        Assert.True(read.IsTerminal);
        Assert.Equal(ContextReadStatus.Skipped, read.Status);
        Assert.True(read.IsSafeForHistory);
        Assert.IsType<Joiner.Context.Unknown>(read.Context);
    }

    [Fact]
    public void ReadFinishesWhenTheReaderAnswersHoweverLate()
    {
        var clock = new ManualClock();
        clock.AdvanceMs(1000);
        var reader = new FakeReader(App);
        var pending = new ContextProbe(reader, clock).Start();
        Assert.Equal(App, pending.App);
        Assert.Equal(1.0, pending.StartedAt);
        clock.AdvanceMs(500);
        Assert.False(pending.Finished.IsCompleted);
        reader.Pending.SetResult(new FocusSnapshot(FocusReading.Edit, false, Before: "Hello", After: ""));
        var read = pending.Finished.Done();
        Assert.Equal(new Joiner.Context.Known("Hello"), read.Context);
        Assert.Equal(ContextReadStatus.Read, read.Status);
    }

    [Fact]
    public void FailedReadIsFailedNotUnknown()
    {
        var reader = new FakeReader(App);
        var pending = new ContextProbe(reader, new ManualClock()).Start();
        reader.Pending.SetException(new InvalidOperationException("UIA gone"));
        Assert.Equal(ContextRead.Failed(App), pending.Finished.Done());
        Assert.False(pending.Finished.Done().IsSafeForHistory);
    }

    [Fact]
    public void ReaderThatThrowsAtOnceIsAFailedRead()
    {
        var reader = new FakeReader(App) { ThrowAtOnce = new InvalidOperationException("busy") };
        var pending = new ContextProbe(reader, new ManualClock()).Start();
        Assert.Equal(ContextReadStatus.Failed, pending.Finished.Done().Status);
    }

    [Fact]
    public void LateReadFallsBackToTheLastPaste()
    {
        // What the controller does with a read that missed the limit: unknown context, so the
        // Joiner uses the last paste.
        var clock = new ManualClock();
        var read = ContextRead.Failed(App);
        var memory = new Cypher.Logic.Paste.PasteMemory();
        memory.Remember(App, "We met. ", clock.Now);
        var join = Joiner.Decide(read.Context, read.App, clock.Now, memory.Last, memory.Activity, "Then we left.",
                                 following: read.Following);
        Assert.StartsWith("fallback", join.Reason);
    }
}
