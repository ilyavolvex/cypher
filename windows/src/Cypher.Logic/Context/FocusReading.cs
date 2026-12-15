using System.Globalization;
using Cypher.Core;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Context;

/// <summary>
/// What UI Automation reported about the focused element, unprocessed. The Windows reader fills
/// it; <see cref="FocusReading.Interpret"/> turns it into what the Joiner needs.
/// </summary>
/// <param name="ControlType">The UIA control type ID (<c>UIA_EditControlTypeId</c> and so on).</param>
/// <param name="IsPassword">UIA <c>IsPassword</c>. When true the reader reads no text at all.</param>
/// <param name="Before">
/// The text from up to <see cref="FocusReading.TailLength"/> characters before the cursor (or the
/// selection start) up to it. Empty at the start of the field. Null: not read.
/// </param>
/// <param name="After">
/// The text of one character after the cursor (or the selection end). Empty at the end of the
/// field. Null: not read.
/// </param>
/// <param name="AfterIsLast">Nothing follows <paramref name="After"/>: it is the last character of the field.</param>
public sealed record FocusSnapshot(int ControlType, bool IsPassword, string? Before = null, string? After = null,
                                   bool AfterIsLast = false);

/// <summary>Reads the focused element. Windows: <c>Cypher.Win.Context.UiaFocusReader</c>.</summary>
public interface IFocusReader
{
    /// <summary>Process name of the window in front, without <c>.exe</c>. Called on the controller's thread; fast.</summary>
    string ForegroundApp();

    /// <summary>
    /// Starts a read on the reader's own thread and returns at once. Completes with null only when
    /// UI Automation answered that no element has focus. Every failure (UI Automation unavailable,
    /// a COM error, an earlier read still busy) must fault the task instead: a null is taken as a
    /// finished read that found nothing, which lets the dictation into History, while a fault keeps
    /// it out because a password field cannot be ruled out. May complete long after the limit.
    /// </summary>
    Task<FocusSnapshot?> ReadAsync();
}

/// <summary>
/// The rules of the Mac's <c>ContextProbe</c> (<c>InsertionPoint.swift</c>), on UI Automation data.
/// </summary>
public static class FocusReading
{
    /// <summary>Upper bound for the read, counted from key up (Mac: <c>limit</c>, 50 ms).</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(50);

    /// <summary>Only the end of the text matters (Mac: <c>tailLength</c>).</summary>
    public const int TailLength = 64;

    // UIA control type IDs, from UIAutomationClient.h.
    public const int Button = 50000, CheckBox = 50002, Edit = 50004, Image = 50006, ListItem = 50007, List = 50008,
                     RadioButton = 50013, Slider = 50015, ToolBar = 50021, Tree = 50023, TreeItem = 50024,
                     DataGrid = 50028, DataItem = 50029, Document = 50030, Table = 50036;

    /// <summary>
    /// Fields whose selection is trusted (Mac: <c>textRoles</c>). Anything else, a web page's
    /// group or pane for example, can report an empty selection at 0, which would wrongly read as
    /// "start of an empty field".
    /// </summary>
    public static readonly IReadOnlySet<int> TextTypes = new HashSet<int> { Edit, Document };

    /// <summary>
    /// Focused elements that certainly take no pasted text (Mac: <c>nonTextRoles</c>). Deliberately
    /// short: anything not on it counts as "may take text" and never triggers the "no text field"
    /// message. The item types are here because a Windows list has focus on its item (a file in
    /// Explorer), where a Mac list has it on the list.
    /// </summary>
    public static readonly IReadOnlySet<int> NonTextTypes = new HashSet<int>
        { List, ListItem, Tree, TreeItem, Table, DataGrid, DataItem, Image, Button, CheckBox, RadioButton, Slider, ToolBar };

    public static ContextRead Interpret(string app, FocusSnapshot? read)
    {
        if (read is null) return ContextRead.Unknown(app) with { Status = ContextReadStatus.NothingFocused };
        // A password field is never read, and the flag keeps the dictation out of History.
        if (read.IsPassword) return ContextRead.Unknown(app) with { IsSecureField = true };
        if (NonTextTypes.Contains(read.ControlType)) return ContextRead.Unknown(app) with { HasNoTextField = true };
        if (!TextTypes.Contains(read.ControlType)) return ContextRead.Unknown(app);

        Joiner.Context context = read.Before is { } before ? new Joiner.Context.Known(Tail(before)) : new Joiner.Context.Unknown();
        Joiner.Following following = read.After switch
        {
            null => new Joiner.Following.Unknown(),
            "" => new Joiner.Following.End(),
            // Rich edit controls and Word end every document with a paragraph mark the user never
            // typed; the cursor in front of it is at the end, so the trailing space still goes on.
            "\r" or "\n" when read.AfterIsLast => new Joiner.Following.End(),
            var after => new Joiner.Following.Character(StringInfo.GetNextTextElement(after)),
        };
        return new ContextRead(app, context, following, false, false);
    }

    /// <summary>
    /// The last <see cref="TailLength"/> UTF-16 units. Providers differ in what one UIA
    /// "character" is (a code unit or a whole text element), so the length is capped here, and a
    /// cut through a surrogate pair drops the lone half.
    /// </summary>
    public static string Tail(string text)
    {
        if (text.Length <= TailLength) return text;
        var tail = text[^TailLength..];
        return char.IsLowSurrogate(tail[0]) ? tail[1..] : tail;
    }
}
