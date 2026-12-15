using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using Cypher.Logic.Context;
using Cypher.Logic.Interfaces;
using Cypher.Win.Paste;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;

namespace Cypher.Win.Context;

/// <summary>
/// Paste and read-back check for <c>Cypher.exe --self-test</c>: the real paste goes into the
/// self-test window's empty, focused text box, and UI Automation reads the text before the cursor.
/// </summary>
internal static class ContextSelfTest
{
    public const string Sample = "Cypher self-test.";

    /// <summary>
    /// Run on the dispatcher thread (awaiting keeps it pumping, which the paste and UIA both need).
    /// <paramref name="window"/> is the self-test window; its empty text box must have keyboard focus.
    /// </summary>
    public static async Task<string> RunAsync(IntPtr window, IClock clock)
    {
        var report = new StringBuilder();
        void Check(bool ok, string what) => report.AppendLine((ok ? "ok   " : "FAIL ") + "paste and context: " + what);

        // Windows may refuse to bring a window forward (the foreground lock: another app the user
        // is typing in keeps it). Then the paste would land in that other app, so nothing is
        // pasted or read unless our own window is the one in front, checked right before each step.
        PInvoke.SetForegroundWindow(new HWND(window));
        await clock.Delay(TimeSpan.FromMilliseconds(200));
        bool OursInFront() => PInvoke.GetForegroundWindow() == new HWND(window);
        const string NotInFront = "SKIPPED paste and context: the self-test window is not in front (Windows kept another window in front), so nothing was pasted or read. Run the self-test again and leave the keyboard and mouse alone while it runs.";
        if (!OursInFront()) return NotInFront + Environment.NewLine;

        using var reader = new UiaFocusReader();
        report.AppendLine("     foreground process: " + reader.ForegroundApp());
        var (empty, emptyError) = await Read(reader);
        Check(empty is { Before: "" }, "empty text box reads as the field start" + emptyError);

        if (!OursInFront()) return report + NotInFront + Environment.NewLine;
        var paster = WinPaster.Create(clock);
        var outcome = await paster.PasteAsync(Sample + " ");
        Check(outcome.WasPasted, "paste sent" + (outcome.WasPasted ? "" : $" ({outcome.Blocker})"));
        await clock.Delay(TimeSpan.FromMilliseconds(300));

        var timer = Stopwatch.StartNew();
        var (read, readError) = await Read(reader);
        var ms = timer.Elapsed.TotalMilliseconds;
        if (readError != "") Check(false, "read back" + readError);
        Check(read?.Before == Sample + " ", $"text before the cursor reads back as \"{read?.Before}\"");
        Check(read?.After == "", "cursor is at the end of the field");
        Check(ms <= FocusReading.Limit.TotalMilliseconds, $"read took {ms:0.0} ms (limit {FocusReading.Limit.TotalMilliseconds:0} ms)");
        await paster.FinishRestoreAsync();
        return report.ToString();
    }

    /// <summary>A failed read faults (FocusReading's contract); here it becomes a FAIL line, not an exception.</summary>
    private static async Task<(FocusSnapshot? Read, string Error)> Read(UiaFocusReader reader)
    {
        try { return (await reader.ReadAsync(), ""); }
        catch (Exception e) { return (null, $" (read failed: {e.GetType().Name}: {e.Message})"); }
    }
}
