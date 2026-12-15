namespace Cypher.Logic.Input;

/// <summary>Marks the keys Cypher itself sends, so its own hook can tell them from the user's.</summary>
public static class SyntheticInput
{
    /// <summary>
    /// Goes into <c>KEYBDINPUT.dwExtraInfo</c> of every key Cypher sends (the paste, the menu mask
    /// key, the self-test F24) and comes back in <c>KBDLLHOOKSTRUCT.dwExtraInfo</c>. "CYPH" in
    /// ASCII, the same value as the Mac's event marker.
    /// </summary>
    public const nuint Marker = 0x43595048;

    /// <summary>
    /// The unassigned virtual key sent while Alt is down, so the Alt release does not open the
    /// front app's menu bar. 0xE8 is listed as "unassigned" in the virtual key code table.
    /// </summary>
    public const int MenuMaskKey = 0xE8;
}

/// <summary>
/// One event from the low-level keyboard hook, as plain values: the fields of
/// <c>KBDLLHOOKSTRUCT</c>. Built by <see cref="FromHook"/> so the flag parsing is tested here.
/// </summary>
/// <param name="VirtualKey">The <c>vkCode</c> as Windows gave it.</param>
/// <param name="ScanCode">The <c>scanCode</c>. The AltGr fake Left Ctrl carries 0x21D.</param>
/// <param name="Extended">LLKHF_EXTENDED: the right-hand Ctrl and Alt are extended keys.</param>
/// <param name="Injected">LLKHF_INJECTED: sent by SendInput, by us or by another program.</param>
/// <param name="ExtraInfo">The <c>dwExtraInfo</c>; <see cref="SyntheticInput.Marker"/> on ours.</param>
/// <param name="IsUp">LLKHF_UP: a release.</param>
/// <param name="Time">The event's tick count in ms (the message time), for latency measurements.</param>
public readonly record struct KeyInput(int VirtualKey, int ScanCode, bool Extended, bool Injected, nuint ExtraInfo, bool IsUp, uint Time)
{
    private const uint LlkhfExtended = 0x01;
    private const uint LlkhfInjected = 0x10;
    private const uint LlkhfUp = 0x80;

    public static KeyInput FromHook(uint vkCode, uint scanCode, uint flags, nuint extraInfo, uint time) =>
        new((int)vkCode, (int)scanCode, (flags & LlkhfExtended) != 0, (flags & LlkhfInjected) != 0, extraInfo, (flags & LlkhfUp) != 0, time);

    /// <summary>A key Cypher sent itself. Both conditions: another program could copy the number, but not the injected flag away.</summary>
    public bool IsOurs => Injected && ExtraInfo == SyntheticInput.Marker;

    /// <summary>
    /// The Left Ctrl that Windows sends along with Right Alt on layouts with AltGr (German,
    /// Polish and many more). Its scan code has the 0x200 bit set (0x21D); a real Ctrl never does.
    /// </summary>
    public bool IsAltGrCtrl => Vk.IsCtrl(VirtualKey) && (ScanCode & 0x200) != 0;

    /// <summary>
    /// The side-specific key. Ctrl and Alt are told apart by the extended flag (the right ones
    /// are extended), Shift by its scan code (0x36 is Right Shift), so a generic VK_CONTROL
    /// from another program's injected input lands on the right side too.
    /// </summary>
    public int Key => VirtualKey switch
    {
        Vk.Control or Vk.LControl or Vk.RControl => Extended ? Vk.RControl : Vk.LControl,
        Vk.Menu or Vk.LMenu or Vk.RMenu => Extended ? Vk.RMenu : Vk.LMenu,
        Vk.Shift => ScanCode == 0x36 ? Vk.RShift : Vk.LShift,
        _ => VirtualKey,
    };
}

/// <summary>The Windows virtual key codes the input rules need by name.</summary>
public static class Vk
{
    public const int Tab = 0x09;
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Menu = 0x12;
    public const int Pause = 0x13;
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int LWin = 0x5B;
    public const int RWin = 0x5C;
    /// <summary>The Menu (context menu, VK_APPS) key.</summary>
    public const int Apps = 0x5D;
    public const int F1 = 0x70;
    public const int F4 = 0x73;
    public const int F24 = 0x87;
    public const int ScrollLock = 0x91;
    public const int LShift = 0xA0;
    public const int RShift = 0xA1;
    public const int LControl = 0xA2;
    public const int RControl = 0xA3;
    public const int LMenu = 0xA4;
    public const int RMenu = 0xA5;

    public static bool IsCtrl(int vk) => vk is Control or LControl or RControl;

    /// <summary>The eight side-specific modifier keys, the Windows keys included.</summary>
    public static bool IsModifier(int vk) => vk is LShift or RShift or LControl or RControl or LMenu or RMenu or LWin or RWin;

    public static bool IsWin(int vk) => vk is LWin or RWin;

    public static bool IsAlt(int vk) => vk is LMenu or RMenu;

    public static bool IsFunctionKey(int vk) => vk is >= F1 and <= F24;

    /// <summary>
    /// Keys that type nothing and that most people never use, so they may be the shortcut on their
    /// own: the function keys, plus Menu, Pause and Scroll Lock for keyboards without a Right Ctrl
    /// (a Surface laptop has Menu in its place). Swallowed as the shortcut, so the context menu
    /// does not open.
    /// </summary>
    public static bool StandsAlone(int vk) => IsFunctionKey(vk) || vk is Apps or Pause or ScrollLock;
}
