namespace Cypher.Logic.Input;

/// <summary>
/// Which keys the shortcut recorder accepts. Mac counterpart: <c>Hotkey.isAllowed</c> and
/// <c>Hotkey.refusal</c>, with the reserved combinations swapped for their Windows meaning.
/// </summary>
public static class ShortcutRules
{
    /// <summary>
    /// Ctrl or Alt combinations Windows and every app rely on. The matcher swallows the shortcut
    /// everywhere, so recording Ctrl+C would remove Copy from every app, and Alt+Tab the app switcher.
    /// </summary>
    private static readonly HashSet<(ShortcutModifiers, int)> Reserved =
    [
        (ShortcutModifiers.Ctrl, 'C'), (ShortcutModifiers.Ctrl, 'V'), (ShortcutModifiers.Ctrl, 'X'),
        (ShortcutModifiers.Ctrl, 'Z'), (ShortcutModifiers.Ctrl, 'A'), (ShortcutModifiers.Ctrl, 'W'),
        (ShortcutModifiers.Ctrl, Vk.Tab),
        (ShortcutModifiers.Alt, Vk.Tab), (ShortcutModifiers.Alt, Vk.Space), (ShortcutModifiers.Alt, Vk.F4),
    ];

    /// <summary>
    /// Whether a normal key pressed in the recorder may become the shortcut. A key used for
    /// typing (Space, Enter, Tab, a letter or digit, also with only Shift) would stop working in
    /// every app, so only the keys of <see cref="Vk.StandsAlone"/> may stand alone. Escape cancels a dictation. The
    /// Windows key belongs to the system and its shortcuts.
    /// </summary>
    public static bool IsAllowed(int vk, ShortcutModifiers held) => Refusal(vk, held) is null;

    /// <summary>One short line saying why a key is turned down; null when it may become the shortcut.</summary>
    public static string? Refusal(int vk, ShortcutModifiers held)
    {
        if (vk == Vk.Escape) return "Escape cancels a dictation. Choose another key.";
        if (Vk.IsWin(vk) || held.HasFlag(ShortcutModifiers.Win)) return "The Windows key belongs to Windows. Choose another key.";
        var name = new Shortcut(vk, held).Name;
        if (Reserved.Contains((held, vk))) return $"{name} belongs to Windows. Choose another shortcut.";
        if (Vk.StandsAlone(vk)) return null;
        if ((held & (ShortcutModifiers.Ctrl | ShortcutModifiers.Alt)) != 0) return null;
        return $"{name} alone would stop working in other apps. Add Ctrl or Alt.";
    }
}
