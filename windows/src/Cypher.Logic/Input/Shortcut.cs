using System.Text.Json.Serialization;

namespace Cypher.Logic.Input;

/// <summary>Modifiers of a key shortcut, side independent, as on the Mac.</summary>
[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    /// <summary>Only ever seen while recording, to refuse it. A saved shortcut never carries it.</summary>
    Win = 8,
}

/// <summary>
/// The hold-to-talk shortcut. Mac counterpart: <c>Hotkey</c>. Either one modifier key on its
/// own, left and right told apart (Right Ctrl, the default), or a normal key with optional
/// modifiers (F5, Ctrl+Space).
/// </summary>
/// <remarks>Saved in settings.json as <c>{"key": 163, "modifiers": 0}</c>: the side-specific virtual key and the modifier bits.</remarks>
public sealed record Shortcut(
    [property: JsonPropertyName("key")] int Key,
    [property: JsonPropertyName("modifiers")] ShortcutModifiers Modifiers = ShortcutModifiers.None)
{
    public static readonly Shortcut RightCtrl = new(Vk.RControl);

    /// <summary>
    /// The character a key types in the current keyboard layout, for punctuation keys whose
    /// label depends on the layout. Set by the Windows side; null on the Mac (tests).
    /// </summary>
    public static Func<int, string?>? LayoutKeyName { get; set; }

    [JsonIgnore]
    public bool IsModifierOnly => ModifierNames.ContainsKey(Key);

    /// <summary>Name for sentences, such as "Hold Right Ctrl and speak", or "Ctrl+Space".</summary>
    [JsonIgnore]
    public string Name => string.Join("+", Keycaps);

    /// <summary>Parts for drawing as keycaps, for example ["Ctrl", "Space"] or ["Right Ctrl"].</summary>
    [JsonIgnore]
    public IReadOnlyList<string> Keycaps
    {
        get
        {
            if (ModifierNames.TryGetValue(Key, out var name)) return [name];
            var caps = new List<string>();
            // Same order as the Mac (Control, Option, Shift, Command), which is also the
            // order Windows itself prints shortcuts in.
            if (Modifiers.HasFlag(ShortcutModifiers.Ctrl)) caps.Add("Ctrl");
            if (Modifiers.HasFlag(ShortcutModifiers.Alt)) caps.Add("Alt");
            if (Modifiers.HasFlag(ShortcutModifiers.Shift)) caps.Add("Shift");
            if (Modifiers.HasFlag(ShortcutModifiers.Win)) caps.Add("Win");
            caps.Add(KeyName(Key));
            return caps;
        }
    }

    private static readonly Dictionary<int, string> ModifierNames = new()
    {
        [Vk.RControl] = "Right Ctrl",
        [Vk.LControl] = "Left Ctrl",
        [Vk.RMenu] = "Right Alt",
        [Vk.LMenu] = "Left Alt",
        [Vk.RShift] = "Right Shift",
        [Vk.LShift] = "Left Shift",
    };

    private static readonly Dictionary<int, string> SpecialKeys = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x14] = "Caps Lock",
        [0x1B] = "Escape", [0x20] = "Space", [0x21] = "Page Up", [0x22] = "Page Down", [0x23] = "End",
        [0x24] = "Home", [0x25] = "←", [0x26] = "↑", [0x27] = "→", [0x28] = "↓", [0x2C] = "Print Screen",
        [0x2D] = "Insert", [0x2E] = "Delete", [0x5B] = "Left Win", [0x5C] = "Right Win", [0x5D] = "Menu",
        [0x6A] = "Num *", [0x6B] = "Num +", [0x6D] = "Num -", [0x6E] = "Num .", [0x6F] = "Num /",
        [0x90] = "Num Lock", [0x91] = "Scroll Lock",
    };

    /// <summary>Readable name of a key. Letters and digits have layout independent virtual keys (their ASCII code).</summary>
    public static string KeyName(int vk)
    {
        if (ModifierNames.TryGetValue(vk, out var modifier)) return modifier;
        if (SpecialKeys.TryGetValue(vk, out var special)) return special;
        if (vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69) return $"Num {vk - 0x60}";
        if (Vk.IsFunctionKey(vk)) return $"F{vk - Vk.F1 + 1}";
        return LayoutKeyName?.Invoke(vk)?.ToUpperInvariant() ?? $"Key {vk}";
    }
}
