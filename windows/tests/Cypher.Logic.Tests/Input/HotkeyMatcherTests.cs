// Test list, written before the code:
// - Right Ctrl pressed and released alone reports down, then up, and nothing is swallowed
// - Left Ctrl does not match a Right Ctrl shortcut and the other way round (extended flag);
//   a generic VK_CONTROL is placed by the extended flag too
// - key repeat: the hook has no repeat flag, so the downs that follow while held do nothing
// - our own injected Ctrl+V (injected flag plus marker) during a hold: ignored, not swallowed;
//   another program's injected key counts as a key
// - AltGr: the fake Left Ctrl (scan 0x21D) does not match a Left Ctrl shortcut, does not block
//   a Right Alt hold as "another modifier", and AltGr+A does not match Alt+A
// - a modifier-only shortcut is never swallowed
// - a modifiers-plus-key shortcut: its key is swallowed on down, on every repeat and on up;
//   the modifiers pass
// - the hold key released while another key is still down: otherKey, then up; the other key's up is nothing
// - Escape during a hold: escape, its down and up swallowed, the hold key's release is then nothing
// - a second key within the chord window cancels (with HoldGesture); later it is ignored
// - a stuck hold: the poll ends it with up once the key is physically up; never before
// - the poll never ends a normal-key hold (the system never saw the swallowed key down)
// - after the flow ends a normal-key hold (the cap), repeats are swallowed and start nothing; a fresh press starts again
// - a modifier whose release was missed (secure desktop) does not block the hold key once it is physically up
// - a hold key whose release was missed starts again on the next fresh press
// - another modifier already down: the hold does not start (a shortcut like Shift+Right Ctrl)
// - paused (recorder listening elsewhere): no events
// - Alt as the shortcut asks for the menu mask key at hold start
// - a repeat that passes to the app because the modifiers changed: its up passes too
// - hook flags are parsed: extended, injected, up
// - key between taps (1.2): after a release, the first other key down (letter, Escape, another
//   modifier for a modifier-only shortcut) is reported once and never swallowed; nothing before
//   any release, nothing while locked, nothing for a modifier between taps of a normal-key
//   shortcut, but its key with other modifiers counts; a fresh press re-arms it

using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Tests.Input;

public class HotkeyMatcherTests
{
    // Realistic hook events: virtual key, scan code and extended flag as a keyboard sends them.
    internal static KeyInput Key(int vk, int scan, bool up = false, bool extended = false, bool injected = false, nuint extra = 0) =>
        new(vk, scan, extended, injected, extra, up, 0);

    internal static KeyInput RCtrl(bool up = false) => Key(Vk.RControl, 0x1D, up, extended: true);
    internal static KeyInput LCtrl(bool up = false) => Key(Vk.LControl, 0x1D, up);
    internal static KeyInput AltGrCtrl(bool up = false) => Key(Vk.LControl, 0x21D, up);
    internal static KeyInput RAlt(bool up = false) => Key(Vk.RMenu, 0x38, up, extended: true);
    internal static KeyInput LAlt(bool up = false) => Key(Vk.LMenu, 0x38, up);
    internal static KeyInput LShift(bool up = false) => Key(Vk.LShift, 0x2A, up);
    internal static KeyInput Letter(char c, bool up = false) => Key(c, 0x1E, up);
    internal static KeyInput Space(bool up = false) => Key(Vk.Space, 0x39, up);
    internal static KeyInput Esc(bool up = false) => Key(Vk.Escape, 0x01, up);

    private static readonly Shortcut CtrlSpace = new(Vk.Space, ShortcutModifiers.Ctrl);

    private static List<HotkeyEvent> Events(HotkeyMatcher m, params KeyInput[] keys) =>
        keys.Select(m.Handle).Where(r => r.Event is not null).Select(r => r.Event!.Value).ToList();

    [Fact]
    public void KeyBetweenIsReportedOnceAfterARelease()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Empty(Events(m, Letter('A'), Letter('A', up: true)));
        Events(m, RCtrl(), RCtrl(up: true));
        var between = m.Handle(Letter('B'));
        Assert.Equal(HotkeyEvent.KeyBetween, between.Event);
        Assert.False(between.Swallow);
        Assert.Empty(Events(m, Letter('B', up: true), Letter('C'), Letter('C', up: true)));
        // The next release arms it again; Escape and another modifier count as keys.
        Events(m, RCtrl(), RCtrl(up: true));
        Assert.Equal([HotkeyEvent.KeyBetween], Events(m, Esc(), Esc(up: true)));
        Events(m, RCtrl(), RCtrl(up: true));
        Assert.Equal([HotkeyEvent.KeyBetween], Events(m, LShift(), LShift(up: true)));
    }

    [Fact]
    public void KeyBetweenIsNotReportedWhileLocked()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Events(m, RCtrl(), RCtrl(up: true));
        m.Locked = true;
        Assert.False(m.Handle(Letter('A')).Event.HasValue);
        m.Handle(Letter('A', up: true));
        m.Locked = false;
        Assert.Equal([HotkeyEvent.KeyBetween], Events(m, Letter('A'), Letter('A', up: true)));
    }

    [Fact]
    public void KeyBetweenForANormalKeyShortcutSkipsModifiersButCountsItsKeyWithOtherOnes()
    {
        var m = new HotkeyMatcher(CtrlSpace);
        Events(m, LCtrl(), Space(), Space(up: true), LCtrl(up: true));
        // Ctrl again for the next press: not a key between.
        Assert.Empty(Events(m, LCtrl(), LCtrl(up: true)));
        // Shift+Space is another shortcut.
        var shiftSpace = Events(m, LShift(), Space(), Space(up: true), LShift(up: true));
        Assert.Equal([HotkeyEvent.KeyBetween], shiftSpace);
    }

    [Fact]
    public void RightCtrlHoldReportsDownAndUp()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        var down = m.Handle(RCtrl());
        Assert.True(m.IsHolding);
        var up = m.Handle(RCtrl(up: true));
        Assert.Equal(HotkeyEvent.Down, down.Event);
        Assert.Equal(HotkeyEvent.Up, up.Event);
        Assert.False(down.Swallow || up.Swallow || down.MaskMenu);
    }

    [Fact]
    public void LeftAndRightCtrlAreToldApartByTheExtendedFlag()
    {
        var right = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Empty(Events(right, LCtrl(), LCtrl(up: true)));
        var left = new HotkeyMatcher(new Shortcut(Vk.LControl));
        Assert.Empty(Events(left, RCtrl(), RCtrl(up: true)));
        // Generic VK_CONTROL, as another program's SendInput may send it.
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up],
            Events(right, Key(Vk.Control, 0x1D, extended: true), Key(Vk.Control, 0x1D, up: true, extended: true)));
    }

    [Fact]
    public void RepeatsWhileHeldAreIgnored()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], Events(m, RCtrl(), RCtrl(), RCtrl(), RCtrl(), RCtrl(up: true)));
    }

    [Fact]
    public void OwnPasteDuringHoldIsIgnored()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.Handle(RCtrl());
        var ours = new[]
        {
            Key(Vk.LControl, 0x1D, injected: true, extra: SyntheticInput.Marker),
            Key('V', 0x2F, injected: true, extra: SyntheticInput.Marker),
            Key('V', 0x2F, up: true, injected: true, extra: SyntheticInput.Marker),
            Key(Vk.LControl, 0x1D, up: true, injected: true, extra: SyntheticInput.Marker),
        };
        foreach (var k in ours) Assert.Equal(default, m.Handle(k));
        Assert.Equal(HotkeyEvent.Up, m.Handle(RCtrl(up: true)).Event);

        // The marker alone, without the injected flag, is not ours; neither is another program's injected key.
        m.Handle(RCtrl());
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key('V', 0x2F, extra: SyntheticInput.Marker)).Event);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key('B', 0x30, injected: true)).Event);
    }

    [Fact]
    public void AltGrIsNotLeftCtrl()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.LControl));
        Assert.Empty(Events(m, AltGrCtrl(), RAlt(), AltGrCtrl(up: true), RAlt(up: true)));
    }

    [Fact]
    public void AltGrHoldsAsRightAltWithoutAChord()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.RMenu));
        var first = m.Handle(AltGrCtrl());
        var down = m.Handle(RAlt());
        Assert.Equal(default, first);
        Assert.Equal(HotkeyEvent.Down, down.Event);
        Assert.True(down.MaskMenu);
        // Release order differs between reports; neither order makes an otherKey.
        Assert.Equal([HotkeyEvent.Up], Events(m, AltGrCtrl(up: true), RAlt(up: true)));
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], Events(m, AltGrCtrl(), RAlt(), RAlt(up: true), AltGrCtrl(up: true)));
    }

    [Fact]
    public void AltGrDuringARightCtrlHoldIsOneOtherKey()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.OtherKey, HotkeyEvent.Up],
            Events(m, RCtrl(), AltGrCtrl(), RAlt(), RAlt(), AltGrCtrl(up: true), RAlt(up: true), RCtrl(up: true)));
    }

    [Fact]
    public void AltGrLetterDoesNotMatchAnAltShortcut()
    {
        var m = new HotkeyMatcher(new Shortcut('A', ShortcutModifiers.Alt));
        m.Handle(AltGrCtrl());
        m.Handle(RAlt());
        var a = m.Handle(Letter('A'));
        Assert.Null(a.Event);
        Assert.False(a.Swallow); // the user types an AltGr character, such as the Polish one on A
        Assert.False(m.Handle(Letter('A', up: true)).Swallow);
        m.Handle(AltGrCtrl(up: true));
        m.Handle(RAlt(up: true));

        m.Handle(LAlt());
        var real = m.Handle(Letter('A'));
        Assert.Equal(HotkeyEvent.Down, real.Event);
        Assert.True(real.Swallow && real.MaskMenu);
    }

    [Fact]
    public void ModifierOnlyShortcutIsNeverSwallowed()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        var sequence = new[] { RCtrl(), RCtrl(), Letter('A'), Letter('A', up: true), RCtrl(up: true), RCtrl(), Esc(up: true), RCtrl(up: true) };
        Assert.All(sequence.Select(m.Handle), r => Assert.False(r.Swallow));
    }

    [Fact]
    public void KeyShortcutIsSwallowedOnDownRepeatAndUp()
    {
        var m = new HotkeyMatcher(CtrlSpace);
        var results = new[] { LCtrl(), Space(), Space(), Space(), Space(up: true), LCtrl(up: true) }.Select(m.Handle).ToList();
        Assert.Equal([false, true, true, true, true, false], results.Select(r => r.Swallow));
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], results.Where(r => r.Event is not null).Select(r => r.Event!.Value));
        Assert.DoesNotContain(results, r => r.MaskMenu);
    }

    [Fact]
    public void ModifiersMustMatchExactly()
    {
        var m = new HotkeyMatcher(CtrlSpace);
        Assert.Empty(Events(m, Space(), Space(up: true)));
        Assert.Empty(Events(m, LCtrl(), LShift(), Space(), Space(up: true), LShift(up: true), LCtrl(up: true)));
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], Events(m, RCtrl(), Space(), Space(up: true), RCtrl(up: true)));
    }

    [Fact]
    public void HoldKeyReleasedWhileAnotherKeyIsDown()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.OtherKey, HotkeyEvent.Up],
            Events(m, RCtrl(), Letter('A'), RCtrl(up: true), Letter('A', up: true)));
        Assert.False(m.IsHolding);
    }

    [Fact]
    public void EscapeDuringHoldIsSwallowedAndEndsIt()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.Handle(RCtrl());
        var esc = m.Handle(Esc());
        Assert.Equal(HotkeyEvent.Escape, esc.Event);
        Assert.True(esc.Swallow);
        Assert.True(m.Handle(Esc(up: true)).Swallow); // the app never sees half an Escape
        Assert.Equal(default, m.Handle(RCtrl(up: true)));
        // Escape without a hold belongs to the app.
        Assert.Equal(default, m.Handle(Esc()));
    }

    [Fact]
    public void SecondKeyInsideTheChordWindowCancels()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        var gesture = new HoldGesture();
        Assert.IsType<HoldGesture.Action.Start>(gesture.KeyDown(10.0));
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key(Vk.Tab, 0x0F)).Event);
        Assert.IsType<HoldGesture.Action.Cancel>(gesture.OtherKey(10.2));
        m.EndHold(); // what the flow does on a chord
        Assert.Equal(default, m.Handle(RCtrl(up: true)));

        // The same key late in a long dictation is ignored and the hold finishes normally.
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        gesture.KeyDown(20.0);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key(Vk.Tab, 0x0F)).Event);
        Assert.IsType<HoldGesture.Action.None>(gesture.OtherKey(20.0 + HoldGesture.ChordWindow));
        Assert.Equal(HotkeyEvent.Up, m.Handle(RCtrl(up: true)).Event);
        Assert.IsType<HoldGesture.Action.Finish>(gesture.KeyUp(30.0));
    }

    [Fact]
    public void PollEndsAStuckHoldOnlyWhenTheKeyIsUp()
    {
        var physical = new HashSet<int>();
        var m = new HotkeyMatcher(Shortcut.RightCtrl, physical.Contains);
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        physical.Add(Vk.RControl); // the system state catches up after the hook
        Assert.Null(m.CheckHeldKey());
        Assert.True(m.IsHolding);
        physical.Remove(Vk.RControl); // released, but the up event never came
        Assert.Equal(HotkeyEvent.Up, m.CheckHeldKey());
        Assert.Null(m.CheckHeldKey());
        Assert.Equal(default, m.Handle(RCtrl(up: true))); // a late up does nothing more
    }

    [Fact]
    public void PollNeverEndsAKeyShortcutHold()
    {
        // Ctrl reached the system; the swallowed Space never did, so the system reads it as up.
        var m = new HotkeyMatcher(CtrlSpace, vk => vk != Vk.Space);
        m.Handle(LCtrl());
        Assert.Equal(HotkeyEvent.Down, m.Handle(Space()).Event);
        Assert.Null(m.CheckHeldKey());
        Assert.True(m.IsHolding);
    }

    [Fact]
    public void RepeatsAfterTheCapStartNothing()
    {
        var m = new HotkeyMatcher(CtrlSpace);
        m.Handle(LCtrl());
        Assert.Equal(HotkeyEvent.Down, m.Handle(Space()).Event);
        m.EndHold();
        var repeat = m.Handle(Space());
        Assert.True(repeat.Swallow);
        Assert.Null(repeat.Event);
        Assert.False(m.IsHolding);
        var up = m.Handle(Space(up: true));
        Assert.True(up.Swallow);
        Assert.Null(up.Event);
        Assert.Equal(HotkeyEvent.Down, m.Handle(Space()).Event);
    }

    [Fact]
    public void RepeatThatReachesTheAppKeepsItsUp()
    {
        var m = new HotkeyMatcher(CtrlSpace);
        m.Handle(LCtrl());
        m.Handle(Space());
        m.EndHold();
        m.Handle(LCtrl(up: true));
        // Ctrl is gone, so the repeating Space types into the app again; its up must reach the app too.
        Assert.False(m.Handle(Space()).Swallow);
        Assert.False(m.Handle(Space(up: true)).Swallow);
    }

    [Fact]
    public void MissedModifierReleaseDoesNotBlockTheHold()
    {
        var physical = new HashSet<int> { Vk.LMenu, Vk.LControl };
        var m = new HotkeyMatcher(Shortcut.RightCtrl, physical.Contains);
        m.Handle(LCtrl());
        m.Handle(LAlt());
        // Ctrl+Alt+Delete: both releases happen on the secure desktop, out of the hook's sight.
        physical.Clear();
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
    }

    [Fact]
    public void MissedHoldKeyReleaseStartsAgainOnAFreshPress()
    {
        var physical = new HashSet<int>();
        var m = new HotkeyMatcher(Shortcut.RightCtrl, physical.Contains);
        m.Handle(RCtrl());
        m.EndHold();
        // The up was lost; the next press reads "up" before its own event, so it is fresh.
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        // A true repeat reads "down" before its event.
        physical.Add(Vk.RControl);
        Assert.Null(m.Handle(RCtrl()).Event);
    }

    [Fact]
    public void AnotherModifierAlreadyDownBlocksTheHold()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Empty(Events(m, LShift(), RCtrl(), RCtrl(up: true), LShift(up: true)));
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], Events(m, RCtrl(), RCtrl(up: true)));
    }

    [Fact]
    public void ForgetKeysDropsStaleState()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.Handle(LShift()); // its up is lost while the hook is reinstalled
        m.ForgetKeys();
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
    }

    [Fact]
    public void PausedReportsNothing()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl) { IsPaused = true };
        Assert.Empty(Events(m, RCtrl(), Esc(), RCtrl(up: true)));
        m.IsPaused = false;
        Assert.Equal([HotkeyEvent.Down, HotkeyEvent.Up], Events(m, RCtrl(), RCtrl(up: true)));
    }

    [Fact]
    public void AltShortcutAsksForTheMenuMask()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.LMenu));
        var down = m.Handle(LAlt());
        Assert.True(down.MaskMenu);
        Assert.False(down.Swallow);
        Assert.False(m.Handle(LAlt()).MaskMenu); // once per hold, not per repeat
        Assert.False(new HotkeyMatcher(Shortcut.RightCtrl).Handle(RCtrl()).MaskMenu);
    }

    [Fact]
    public void HookFlagsAreParsed()
    {
        var e = KeyInput.FromHook(0xA3, 0x1D, 0x01 | 0x10 | 0x80, SyntheticInput.Marker, 1234);
        Assert.True(e.Extended && e.Injected && e.IsUp && e.IsOurs);
        Assert.Equal(Vk.RControl, e.Key);
        Assert.Equal(1234u, e.Time);
        var plain = KeyInput.FromHook(0xA2, 0x21D, 0x00, 0, 0);
        Assert.True(plain.IsAltGrCtrl);
        Assert.False(plain.Extended || plain.Injected || plain.IsUp || plain.IsOurs);
        Assert.Equal(Vk.RShift, KeyInput.FromHook(Vk.Shift, 0x36, 0, 0, 0).Key);
        Assert.Equal(Vk.LShift, KeyInput.FromHook(Vk.Shift, 0x2A, 0, 0, 0).Key);
    }
}
