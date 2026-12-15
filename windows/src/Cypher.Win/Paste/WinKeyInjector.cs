using System;
using Cypher.Logic.Input;
using Cypher.Logic.Paste;
using Cypher.Win.Context;
using Cypher.Win.Input;
using global::Windows.Win32;
using global::Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Cypher.Win.Paste;

/// <summary>The paste keys through <c>SendInput</c>, for <see cref="Paster"/>.</summary>
internal sealed class WinKeyInjector : IKeyInjector
{
    public string ForegroundApp() => ForegroundProcess.Name();

    // TRAP: SendInput into a window of higher integrity fails, and neither its return value nor
    // GetLastError says so (SendInput docs, UIPI). The only way to know is to check the target first.
    public bool ForegroundIsElevated() => Elevation.IsForegroundElevated();

    public bool AnyModifierHeld() =>
        IsDown(VIRTUAL_KEY.VK_SHIFT) || IsDown(VIRTUAL_KEY.VK_CONTROL) || IsDown(VIRTUAL_KEY.VK_MENU)
        || IsDown(VIRTUAL_KEY.VK_LWIN) || IsDown(VIRTUAL_KEY.VK_RWIN);

    public bool Send(PasteKeys keys)
    {
        // Left-hand modifiers, so nothing we send looks like the default Right Ctrl hold key.
        // The letter keys are virtual keys, which stay Latin on Russian and Dvorak layouts.
        ReadOnlySpan<(VIRTUAL_KEY Key, bool Extended)> chord = keys switch
        {
            PasteKeys.ShiftInsert => [(VIRTUAL_KEY.VK_LSHIFT, false), (VIRTUAL_KEY.VK_INSERT, true)],
            PasteKeys.CtrlShiftV => [(VIRTUAL_KEY.VK_LCONTROL, false), (VIRTUAL_KEY.VK_LSHIFT, false), (VIRTUAL_KEY.VK_V, false)],
            _ => [(VIRTUAL_KEY.VK_LCONTROL, false), (VIRTUAL_KEY.VK_V, false)],
        };
        Span<INPUT> inputs = stackalloc INPUT[chord.Length * 2];
        for (var i = 0; i < chord.Length; i++)
        {
            inputs[i] = Key(chord[i].Key, chord[i].Extended, up: false);
            // Released in reverse order: the letter first, then the modifiers.
            inputs[inputs.Length - 1 - i] = Key(chord[i].Key, chord[i].Extended, up: true);
        }
        // One call, so no user keystroke can land between our down and up events (SendInput docs).
        return PInvoke.SendInput(inputs, System.Runtime.CompilerServices.Unsafe.SizeOf<INPUT>()) == inputs.Length;
    }

    private static bool IsDown(VIRTUAL_KEY key) => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;

    private static INPUT Key(VIRTUAL_KEY key, bool extended, bool up)
    {
        var flags = (up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0)
                    // TRAP: without the extended flag Insert arrives as Numpad 0 when Num Lock is off.
                    | (extended ? KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY : 0);
        return new INPUT
        {
            type = INPUT_TYPE.INPUT_KEYBOARD,
            Anonymous = new INPUT._Anonymous_e__Union
            {
                ki = new KEYBDINPUT
                {
                    wVk = key,
                    // Some apps (terminals among them) read the scan code, not the virtual key.
                    wScan = (ushort)PInvoke.MapVirtualKey((uint)key, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC),
                    dwFlags = flags,
                    // Our hotkey hook and PasteMemory skip keys carrying this marker.
                    dwExtraInfo = SyntheticInput.Marker,
                },
            },
        };
    }
}
