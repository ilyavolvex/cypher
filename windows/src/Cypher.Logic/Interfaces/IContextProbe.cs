using Cypher.Core;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Interfaces;

/// <summary>How a read of the focused element ended.</summary>
public enum ContextReadStatus
{
    /// <summary>The reader answered: the fields of <see cref="ContextRead"/> say what it found.</summary>
    Read,
    /// <summary>The reader answered that nothing has focus, or the app exposes nothing (no UI Automation element).</summary>
    NothingFocused,
    /// <summary>Not read on purpose: the front app is a terminal.</summary>
    Skipped,
    /// <summary>
    /// The reader threw, was busy with an earlier read, or the read was not back in time. Whether
    /// the field was a password field is not known, so the dictation is not kept in History.
    /// </summary>
    Failed,
}

/// <summary>Everything one read finds out about the focused element.</summary>
/// <param name="App">The front app's process name without <c>.exe</c> (for example <c>WindowsTerminal</c>), for the terminal list and the paste memory.</param>
/// <param name="Context">Text before the cursor (up to 64 characters), or unknown.</param>
/// <param name="Following">The character after the cursor, the end of the field, or unknown.</param>
/// <param name="IsSecureField">The focused field is a password field. Its text is never read.</param>
/// <param name="HasNoTextField">True only when the focused element is known not to take text.</param>
public sealed record ContextRead(string App, Joiner.Context Context, Joiner.Following Following,
                                 bool IsSecureField, bool HasNoTextField)
{
    /// <summary>How the read ended. <see cref="ContextReadStatus.Read"/> unless set otherwise.</summary>
    public ContextReadStatus Status { get; init; } = ContextReadStatus.Read;

    /// <summary>Nothing read: unknown context and following, not secure, may take text.</summary>
    public static ContextRead Unknown(string app) =>
        new(app, new Joiner.Context.Unknown(), new Joiner.Following.Unknown(), false, false);

    /// <summary>A read that failed or came too late: nothing known, and not safe for History.</summary>
    public static ContextRead Failed(string app) => Unknown(app) with { Status = ContextReadStatus.Failed };

    /// <summary>
    /// The front app is a terminal, where a dictation is usually a command: no final period
    /// (Mac: <c>probe.isTerminal</c>), and the context is never read.
    /// </summary>
    public bool IsTerminal => Terminals.Contains(App);

    /// <summary>
    /// The read finished and says this was not a password field, so the words may go into
    /// History. A failed read is never safe: the field may have been a password field.
    /// </summary>
    public bool IsSafeForHistory => Status != ContextReadStatus.Failed && !IsSecureField;
}

/// <summary>A read started at key up (Mac: a <c>ContextProbe</c> instance, whose init starts the read).</summary>
/// <param name="App">The front app at key up, known at once.</param>
/// <param name="StartedAt"><see cref="IClock.Now"/> when the read began; the 50 ms limit counts from here.</param>
/// <param name="Finished">
/// Completes when the reader is done, however long that takes, and never faults: a reader error
/// completes it with <see cref="ContextReadStatus.Failed"/>. The caller decides how long to wait.
/// </param>
public sealed record PendingContextRead(string App, double StartedAt, Task<ContextRead> Finished);

/// <summary>
/// Reads the text around the cursor in the focused field. Mac counterpart: <c>ContextProbe</c>
/// in <c>InsertionPoint.swift</c> (Accessibility). On Windows: UI Automation <c>TextPattern</c>.
/// Implementation: <c>Cypher.Logic.Context.ContextProbe</c> over a Windows focus reader.
/// </summary>
/// <remarks>
/// Threading: <see cref="Start"/> is called on the controller's thread at key up and returns at
/// once; the read runs on the adapter's own thread while the speech is transcribed. The controller
/// takes the result at the point of use, after transcription: at once if it is back, otherwise it
/// waits only what is left of the 50 ms (Mac: <c>finished()</c>). Before adding to History it
/// waits up to 1 s for a read still running, because only a finished read can rule out a password
/// field. When an earlier dictation had not pasted yet at key up, the controller ignores
/// <see cref="ContextRead.Context"/> and <see cref="ContextRead.Following"/> (Mac: <c>contextOutdated</c>).
/// </remarks>
public interface IContextProbe
{
    PendingContextRead Start();
}
