using System;
using System.Linq;
using System.Text;
using Cypher.Logic.Paste;
using global::Windows.Win32;

namespace Cypher.Win.Paste;

/// <summary>
/// Clipboard checks for <c>Cypher.exe --self-test</c>: our text with the three exclusion formats
/// set and read back, a multi-format clipboard snapshotted and restored byte for byte, and the
/// sequence number moving on every write. The user's clipboard is put back at the end.
/// </summary>
internal static class PasteSelfTest
{
    /// <summary>Run on the dispatcher thread. Returns report lines, each starting with "ok" or "FAIL".</summary>
    public static string Run()
    {
        var report = new StringBuilder();
        void Check(bool ok, string what) => report.AppendLine((ok ? "ok   " : "FAIL ") + "clipboard: " + what);

        using var board = new WinClipboard();
        if (!board.TrySnapshot(out var users))
        {
            Check(false, "could not open the clipboard (another app holds it)");
            return report.ToString();
        }
        // Writing the test data means the user's clipboard has to be put back afterwards, and
        // these two cases cannot be put back: too large or slow to copy (nothing was kept), or
        // marked private by the app that set it (a password manager). The real paste never
        // republishes such a secret (Paster), and the self-test must not either; it also must not
        // destroy it, so it leaves the clipboard alone.
        if (users is null)
        {
            report.AppendLine("SKIPPED clipboard: the clipboard holds something too large or too slow to copy, so it could not be put back. Copy a short piece of text and run the self-test again.");
            return report.ToString();
        }
        if (users.CarriesExclusionMarker)
        {
            report.AppendLine("SKIPPED clipboard: the clipboard holds something an app marked as private (a password manager does this). Copy a short piece of text and run the self-test again.");
            return report.ToString();
        }
        try
        {
            var before = board.SequenceNumber;
            const string text = "Cypher self-test ✓ привет";
            Check(board.TrySetText(text), "set text with exclusion formats");
            Check(board.SequenceNumber != before, "sequence number moved on write");
            var read = board.ReadFormat(WinClipboard.CfUnicodeText);
            Check(read is not null && Encoding.Unicode.GetString(read).TrimEnd('\0') == text, "text reads back");
            Check(board.ReadFormat(WinClipboard.ExcludeFormat) is not null, "ExcludeClipboardContentFromMonitorProcessing present");
            Check(Dword(board.ReadFormat(WinClipboard.HistoryFormat)) == 0, "CanIncludeInClipboardHistory = 0");
            Check(Dword(board.ReadFormat(WinClipboard.CloudFormat)) == 0, "CanUploadToCloudClipboard = 0");
            Check(board.TrySnapshot(out var ours) && ours is { CarriesExclusionMarker: true }, "our own text counts as marked");

            var custom = PInvoke.RegisterClipboardFormat("Cypher Self Test Format");
            var html = PInvoke.RegisterClipboardFormat("HTML Format");
            var crafted = new ClipboardSnapshot(
            [
                new ClipboardItem(WinClipboard.CfUnicodeText, Encoding.Unicode.GetBytes("plain\0")),
                new ClipboardItem(html, Encoding.UTF8.GetBytes("Version:0.9\r\n<b>bold</b>\0")),
                new ClipboardItem(custom, [1, 2, 3, 4, 5]),
            ], false);
            Check(board.TryRestore(crafted), "write a three-format clipboard");
            Check(board.TrySnapshot(out var copy) && copy is not null && Contains(copy, crafted), "snapshot holds all three formats");
            board.TrySetText("overwritten");
            Check(copy is not null && board.TryRestore(copy) && board.TrySnapshot(out var back) && back is not null && Contains(back, crafted),
                  "restore after an overwrite gives all three back");
        }
        finally
        {
            Check(board.TryRestore(users), "user's clipboard put back");
        }
        return report.ToString();
    }

    private static uint? Dword(byte[]? data) => data is { Length: >= 4 } ? BitConverter.ToUInt32(data) : null;

    /// <summary>
    /// Every crafted item is in the copy with the same leading bytes. GlobalSize may round a block
    /// up, and Windows adds synthesized formats (CF_TEXT, CF_LOCALE), so neither length nor count must match.
    /// </summary>
    private static bool Contains(ClipboardSnapshot copy, ClipboardSnapshot crafted) =>
        crafted.Items.All(want => copy.Items.Any(have => have.Format == want.Format
            && have.Data.Length >= want.Data.Length && have.Data.AsSpan(0, want.Data.Length).SequenceEqual(want.Data)));
}
