namespace Cypher.Logic.Paste;

/// <summary>One clipboard format and its bytes, as copied out of the clipboard.</summary>
public sealed record ClipboardItem(uint Format, byte[] Data);

/// <summary>
/// The user's clipboard as it was before our paste, deep copied so it survives our own write.
/// </summary>
/// <param name="Items">Every memory-backed format, in the order the clipboard listed them.</param>
/// <param name="CarriesExclusionMarker">
/// The clipboard asked to stay out of history or the cloud (a password manager's secret). Such a
/// clipboard is never put back, the same rule as the Mac's concealed marker.
/// </param>
public sealed record ClipboardSnapshot(IReadOnlyList<ClipboardItem> Items, bool CarriesExclusionMarker);

/// <summary>What one attempt to copy the user's clipboard came to.</summary>
public enum SnapshotOutcome
{
    /// <summary>Copied; the snapshot is what to put back later.</summary>
    Kept,
    /// <summary>Another app had the clipboard open (or any other failure to open it). Nothing was read.</summary>
    Busy,
    /// <summary>
    /// Read, but too large or too slow to keep (past the size or time limit). There is nothing to
    /// put back, so the paste goes on and the user is told once that the old clipboard is gone.
    /// </summary>
    NotKept,
}

/// <summary>
/// The system clipboard, one attempt per call. Every call returns false when another app has the
/// clipboard open (or any other failure), and <see cref="Paster"/> decides about retries.
/// Windows: <c>Cypher.Win.Paste.WinClipboard</c>.
/// </summary>
public interface IClipboard
{
    /// <summary>Changes every time anything writes the clipboard (Mac: <c>changeCount</c>).</summary>
    uint SequenceNumber { get; }

    /// <summary>
    /// Copies the clipboard. True with a null snapshot means it was read but cannot be kept (over
    /// the size or time limit), so there is nothing to restore later.
    /// </summary>
    bool TrySnapshot(out ClipboardSnapshot? snapshot);

    /// <summary>
    /// Copies the clipboard and says how that went. <paramref name="snapshot"/> is set only for
    /// <see cref="SnapshotOutcome.Kept"/>. <see cref="Paster"/> calls this one; the body here maps
    /// the older <see cref="TrySnapshot"/> for an adapter that does not implement it yet.
    /// </summary>
    SnapshotOutcome Snapshot(out ClipboardSnapshot? snapshot)
    {
        if (!TrySnapshot(out snapshot)) return SnapshotOutcome.Busy;
        return snapshot is null ? SnapshotOutcome.NotKept : SnapshotOutcome.Kept;
    }

    /// <summary>Replaces the clipboard with <paramref name="text"/> plus the three no-history, no-cloud markers.</summary>
    bool TrySetText(string text);

    /// <summary>Replaces the clipboard with a snapshot; an empty snapshot leaves it empty.</summary>
    bool TryRestore(ClipboardSnapshot snapshot);

    /// <summary>Empties the clipboard.</summary>
    bool TryClear();
}

/// <summary>Synthetic keys into the window in front. Windows: <c>Cypher.Win.Paste.WinKeyInjector</c>.</summary>
public interface IKeyInjector
{
    /// <summary>Process name of the window in front, without <c>.exe</c>; picks the paste keys.</summary>
    string ForegroundApp();

    /// <summary>The window in front is elevated or could not be checked (UIPI would drop our keys).</summary>
    bool ForegroundIsElevated();

    /// <summary>Shift, Ctrl, Alt or a Windows key is physically down right now.</summary>
    bool AnyModifierHeld();

    /// <summary>Sends the key strokes; false when Windows inserted fewer events than given.</summary>
    bool Send(PasteKeys keys);
}
