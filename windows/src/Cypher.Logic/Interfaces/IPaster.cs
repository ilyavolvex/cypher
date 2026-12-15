namespace Cypher.Logic.Interfaces;

/// <summary>Why a paste could not be sent.</summary>
public enum PasteBlocker
{
    /// <summary>
    /// The window in front runs elevated (or could not be checked). Windows drops synthetic keys
    /// sent into it without an error (UIPI). Takes the place of the Mac's noAccessibility and
    /// secureInput. The text was left on the clipboard.
    /// </summary>
    ElevatedTarget,

    /// <summary>
    /// <c>SendInput</c> inserted fewer key events than it was given (another thread blocked input).
    /// The text was left on the clipboard.
    /// </summary>
    InjectionFailed,

    /// <summary>
    /// Another app held the clipboard open through every retry. Nothing was pasted and the
    /// text is NOT on the clipboard; the user's clipboard is untouched. History still has it.
    /// </summary>
    ClipboardUnavailable,
}

/// <summary>What a paste did. <see cref="Blocker"/> is null when the paste was sent.</summary>
/// <param name="PreviousClipboardLost">
/// The paste was sent, but the user's clipboard from before was too large or too slow to keep, so
/// it will not come back. The dictation itself is unaffected.
/// </param>
public readonly record struct PasteOutcome(PasteBlocker? Blocker, bool PreviousClipboardLost = false)
{
    public static PasteOutcome Pasted => new(null);
    public bool WasPasted => Blocker is null;

    /// <summary>The text is on the clipboard for the user to paste by hand (the Mac's copiedOnly).</summary>
    public bool CopiedOnly => Blocker is PasteBlocker.ElevatedTarget or PasteBlocker.InjectionFailed;
}

/// <summary>
/// Puts text into the window in front through the clipboard, then gives the user's clipboard
/// back. Mac counterpart: <c>Paster.swift</c>. On Windows: clipboard snapshot, our text marked
/// for no history and no cloud, held modifiers waited out, <c>SendInput</c> of the paste keys the
/// target takes (Ctrl+V, or the terminal's own), restore after 600 ms.
/// Implementation: <c>Cypher.Logic.Paste.Paster</c> over a Windows clipboard and key injector.
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread (the WPF dispatcher thread, which also pumps the
/// messages Windows sends to the clipboard owner window). The returned task completes once the
/// keys are sent (normally at once, at most about 0.5 s when a modifier is still held or the
/// clipboard is busy); the restore happens later on the same thread. Pastes must not overlap:
/// the controller awaits one before starting the next, as the Mac's paste tail does.
/// </remarks>
public interface IPaster
{
    /// <summary>
    /// Pastes <paramref name="text"/>. When blocked, leaves <paramref name="clipboardText"/> (or
    /// <paramref name="text"/> when null) on the clipboard for the user and drops any pending restore.
    /// </summary>
    Task<PasteOutcome> PasteAsync(string text, string? clipboardText = null);

    /// <summary>The user's clipboard is still waiting to be put back.</summary>
    bool HasPendingRestore { get; }

    /// <summary>Waits out a pending restore (the full delay), so the clipboard is back before quitting.</summary>
    Task FinishRestoreAsync();
}
