using Cypher.Logic.Tests.Paste;
using Cypher.Logic.Views;

namespace Cypher.Logic.Tests.Views;

// Test list (Mac: HistoryPane.swift):
// - no history: its own empty state naming the shortcut, no footer
// - rows grouped by day: Today, Yesterday, weekday and date this year, date with year before;
//   each row knows whether it opens or closes its day's card
// - count label, and "n of total" while searching; no results names the query
// - search ignores case and accents, Russian included
// - copy: clipboard, "Copied" for 1.4 s, announced
// - delete button: first press asks ("Delete?") for 3 s, second removes; context menu removes at once
// - keyboard: focus selects the first row; arrows move and clamp and scroll; Enter toggles a row;
//   Delete removes and moves the selection to the neighbour; Ctrl+C copies the selection
// - a click opens a long row only when it overflows; Show all / Show less
// - 500 rows build into one flat list
// - reload picks up a new dictation and keeps the selection
public class HistoryViewModelTests : IDisposable
{
    private readonly ManualClock _clock = new();
    private readonly TempStores _stores = new();
    private readonly FakeBackend _backend = new();
    private int _clearRequests;

    public void Dispose() => _stores.Dispose();

    /// <summary>"Now" for the clock is 2026-12-04 15:00 UTC; the history runs in UTC.</summary>
    private HistoryViewModel Make()
    {
        _clock.Advance(TimeSpan.FromSeconds(new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds()));
        return new HistoryViewModel(_stores.History, _backend, _clock, () => _stores.Settings.Hotkey, "HH:mm", () => _clearRequests++, TimeZoneInfo.Utc);
    }

    private void Add(string text, int year, int month, int day, int hour, int minute) =>
        _stores.History.Add(text, new DateTimeOffset(year, month, day, hour, minute, 0, TimeSpan.Zero));

    private HistoryViewModel Sample()
    {
        Add("Old note from last year.", 2025, 6, 1, 9, 0);
        Add("Wednesday thing.", 2026, 12, 2, 12, 28);
        Add("Add a note to the changelog.", 2026, 12, 3, 15, 4);
        Add("Can you move the review call to Thursday afternoon?", 2026, 12, 4, 12, 28);
        Add("Just upload both versions, please.", 2026, 12, 4, 17, 25);
        return Make();
    }

    [Fact]
    public void NoHistory()
    {
        var vm = Make();
        Assert.True(vm.ShowsNoHistory);
        Assert.False(vm.ShowsFooter);
        Assert.Equal("No History", vm.NoHistoryTitle);
        Assert.Equal("Hold Right Ctrl and speak. Everything you dictate is kept here.", vm.NoHistoryMessage);
    }

    [Fact]
    public void GroupsByDay()
    {
        var vm = Sample();
        var days = vm.Entries.OfType<HistoryDay>().Select(d => d.Title).ToList();
        Assert.Equal(["Today", "Yesterday", "Wednesday 2 December", "1 June 2025"], days);
        Assert.True(vm.Entries.OfType<HistoryDay>().First().First);
        Assert.Equal("17:25", vm.Rows[0].Time);
        Assert.True(vm.Rows[0].IsFirstInDay);
        Assert.False(vm.Rows[0].IsLastInDay);
        Assert.True(vm.Rows[1].IsLastInDay);
        Assert.True(vm.Rows[2].IsFirstInDay && vm.Rows[2].IsLastInDay);
        Assert.Equal("5 dictations", vm.CountLabel);
        Assert.Equal("22:00", vm.TimeSample);
        Assert.True(vm.ShowsList);
    }

    [Fact]
    public void SearchAndNoResults()
    {
        var vm = Sample();
        vm.Query = "UPLOAD";
        Assert.Single(vm.Rows);
        Assert.Equal("1 of 5 dictations", vm.CountLabel);
        vm.Query = " zebra ";
        Assert.True(vm.ShowsNoResults);
        Assert.False(vm.ShowsList);
        Assert.True(vm.ShowsFooter);
        Assert.Equal("Nothing in your history matches “zebra”.", vm.NoResultsMessage);
        Assert.Equal("0 of 5 dictations", vm.CountLabel);
    }

    [Fact]
    public void RussianSearchIgnoresCaseAndAccents()
    {
        Add("Привет, это ёлка.", 2026, 12, 4, 10, 0);
        var vm = Make();
        vm.Query = "ЕЛКА";
        Assert.Single(vm.Rows);
        Assert.Equal("1 dictation", new HistoryViewModel(_stores.History, _backend, _clock, () => _stores.Settings.Hotkey, "HH:mm", () => { }, TimeZoneInfo.Utc).CountLabel);
    }

    [Fact]
    public void CopyShowsCopiedForAMoment()
    {
        var vm = Sample();
        string? announced = null;
        vm.Announcement += s => announced = s;
        var row = vm.Rows[0];
        row.Copy.Execute(null);
        Assert.Equal("copy Just upload both versions, please.", _backend.Calls[^1]);
        Assert.True(row.Copied);
        Assert.False(row.ShowsButtons);
        Assert.True(row.ActionsPinned);
        Assert.Equal("Copied", announced);
        _clock.Advance(TimeSpan.FromSeconds(1.3));
        Assert.True(row.Copied);
        _clock.Advance(TimeSpan.FromSeconds(0.2));
        Assert.False(row.Copied);
        Assert.True(row.ShowsButtons);
    }

    [Fact]
    public void DeleteAsksFirst()
    {
        var vm = Sample();
        var row = vm.Rows[2];
        row.Delete.Execute(null);
        Assert.True(row.Armed);
        Assert.Equal("Delete?", row.ConfirmText);
        Assert.StartsWith("Confirm delete: ", row.ConfirmAutomationName);
        _clock.Advance(TimeSpan.FromSeconds(3.1));
        Assert.False(row.Armed);

        row.Delete.Execute(null);
        row.Delete.Execute(null);
        Assert.Equal(4, vm.Rows.Count);
        Assert.Equal(4, _stores.History.Items.Count);

        vm.Rows[0].DeleteNow.Execute(null);
        Assert.Equal(3, vm.Rows.Count);
        Assert.Equal("3 dictations", vm.CountLabel);
    }

    [Fact]
    public void Keyboard()
    {
        var vm = Sample();
        HistoryRow? scrolled = null;
        vm.ScrollTo += r => scrolled = r;
        vm.ListFocused = true;
        Assert.True(vm.Rows[0].Selected);
        Assert.True(vm.Rows[0].SelectedWithKeyboard);
        vm.Move(-1);
        Assert.True(vm.Rows[0].Selected);
        vm.Move(1);
        vm.Move(1);
        Assert.True(vm.Rows[2].Selected);
        Assert.Same(vm.Rows[2], scrolled);

        Assert.True(vm.CopySelected());
        Assert.Equal("copy Add a note to the changelog.", _backend.Calls[^1]);

        var next = vm.Rows[3];
        Assert.True(vm.DeleteSelected());
        Assert.True(next.Selected);
        // Last row: the selection moves up.
        vm.Move(10);
        var last = vm.Rows[^1];
        var before = vm.Rows[^2];
        vm.DeleteSelected();
        Assert.True(before.Selected);
        Assert.DoesNotContain(last, vm.Rows);

        vm.ListFocused = false;
        Assert.False(vm.Selected!.SelectedWithKeyboard);
    }

    [Fact]
    public void LongRowsOpenOnlyWhenTheyOverflow()
    {
        var vm = Sample();
        var row = vm.Rows[1];
        row.Tap.Execute(null);
        Assert.True(row.Selected);
        Assert.False(row.Expanded); // fits in four lines: a click only selects

        row.Overflows = true;
        Assert.True(row.CanExpand);
        Assert.Equal("Show all", row.ShowAllText);
        Assert.Equal(4, row.LineLimit);
        vm.Rows[0].Tap.Execute(null);
        row.Tap.Execute(null);
        Assert.True(row.Expanded);
        Assert.Equal("Show less", row.ShowAllText);
        Assert.Equal("Show Less", row.ShowAllMenuText);
        Assert.Equal(0, row.LineLimit);
        vm.ToggleSelected();
        Assert.False(row.Expanded);
    }

    [Fact]
    public void FiveHundredRows()
    {
        for (int i = 0; i < 500; i++)
            _stores.History.Add($"Dictation number {i}, {new string('x', i % 300)}", new DateTimeOffset(2026, 12, 4, 10, i % 60, 0, TimeSpan.Zero).AddDays(-(i / 100)));
        var vm = Make();
        Assert.Equal(500, vm.Rows.Count);
        Assert.Equal(505, vm.Entries.Count); // five day titles
        Assert.Equal("500 dictations", vm.CountLabel);
    }

    [Fact]
    public void ReloadKeepsSelection()
    {
        var vm = Sample();
        vm.Rows[1].Tap.Execute(null);
        var selected = vm.Rows[1];
        Add("Brand new.", 2026, 12, 4, 18, 0);
        vm.Reload();
        Assert.Equal("Brand new.", vm.Rows[0].Text);
        Assert.Same(selected, vm.Selected);
        vm.Clear.Execute(null);
        Assert.Equal(1, _clearRequests);
        Assert.Equal("Clear History…", vm.ClearTitle);
    }
}
