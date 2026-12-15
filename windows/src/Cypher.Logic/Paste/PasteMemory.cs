using Cypher.Core;

namespace Cypher.Logic.Paste;

/// <summary>
/// Remembers our last paste and notices, from outside the target app, anything that may have
/// moved its cursor since: a click, typing, or switching apps. Feeds the Joiner's fallback when
/// the text before the cursor cannot be read. Mac: <c>PasteMemory</c> in <c>InsertionPoint.swift</c>.
/// </summary>
/// <remarks>
/// Plain state, called on the controller's thread. The composition root wires the sources the
/// Mac gets from its global monitors: key downs from the keyboard hook (<see cref="NoteKeyDown"/>),
/// mouse button downs (<see cref="NoteClick"/>) and foreground changes (<see cref="NoteAppSwitch"/>).
/// </remarks>
public sealed class PasteMemory
{
    private const int VkReturn = 0x0D;

    public Joiner.LastPaste? Last { get; private set; }
    public Joiner.Activity Activity { get; private set; } = Joiner.Activity.None;

    /// <param name="text">Exactly what was pasted, trailing space included.</param>
    /// <param name="now"><see cref="Interfaces.IClock.Now"/> seconds, the clock the Joiner is called with.</param>
    public void Remember(string app, string text, double now)
    {
        Last = new Joiner.LastPaste(app, now, text);
        Activity = Joiner.Activity.None;
    }

    /// <param name="vk">The virtual key code.</param>
    /// <param name="ourOwn">Carried our injection marker: our own paste keys, which move nothing the Joiner does not know.</param>
    public void NoteKeyDown(int vk, bool ourOwn)
    {
        // Modifiers alone move no cursor, and the Mac's key monitor never sees them (they arrive
        // as flag changes there). This also keeps a modifier hold key (Right Ctrl) from counting.
        if (Last is null || ourOwn || IsModifier(vk)) return;
        // The numeric keypad Enter has the same virtual key as Return.
        Activity = vk == VkReturn ? Joiner.Activity.TypedReturn : Joiner.Activity.Other;
    }

    /// <summary>Shift, Ctrl, Alt (generic and left or right), the Windows keys and Caps Lock.</summary>
    private static bool IsModifier(int vk) =>
        vk is >= 0x10 and <= 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C or 0x14;

    public void NoteClick() => Activity = Joiner.Activity.Other;

    public void NoteAppSwitch() => Activity = Joiner.Activity.Other;
}
