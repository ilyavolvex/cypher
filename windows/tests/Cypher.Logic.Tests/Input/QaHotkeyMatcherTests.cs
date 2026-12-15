using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using static Cypher.Logic.Tests.Input.HotkeyMatcherTests;

namespace Cypher.Logic.Tests.Input;

// QA additions for HotkeyMatcher: random keyboards against invariants that must hold for every
// sequence (an up is swallowed exactly when its down was; Down, Up and Escape alternate; a
// modifier-only shortcut swallows nothing but Escape), plus a few fixed sequences the existing
// tests leave out (AltGr against a Left Ctrl hold, repeats after a chord, pause mid-hold).
public class QaHotkeyMatcherTests
{
    /// <summary>A physical key and how the hook reports it.</summary>
    private sealed record PhysicalKey(string Name, Func<bool, KeyInput[]> Press, Func<KeyInput[]> Release);

    private static PhysicalKey Simple(string name, int vk, int scan, bool extended = false) =>
        new(name, _ => [Key(vk, scan, extended: extended)], () => [Key(vk, scan, up: true, extended: extended)]);

    /// <summary>AltGr on a German layout: Windows sends a fake Left Ctrl (scan 0x21D) with every Right Alt down, repeats included.</summary>
    private static readonly PhysicalKey AltGr = new("AltGr", _ => [AltGrCtrl(), RAlt()], () => [AltGrCtrl(up: true), RAlt(up: true)]);

    private static readonly PhysicalKey[] Keyboard =
    [
        Simple("RCtrl", Vk.RControl, 0x1D, extended: true),
        Simple("LCtrl", Vk.LControl, 0x1D),
        Simple("LShift", Vk.LShift, 0x2A),
        Simple("LAlt", Vk.LMenu, 0x38),
        AltGr,
        Simple("Space", Vk.Space, 0x39),
        Simple("A", 'A', 0x1E),
        Simple("F8", Vk.F1 + 7, 0x42),
        Simple("Esc", Vk.Escape, 0x01),
    ];

    public static TheoryData<int, int> Shortcuts() => new()
    {
        { Vk.RControl, 0 },
        { Vk.LControl, 0 },
        { Vk.RMenu, 0 },
        { Vk.LShift, 0 },
        { Vk.Space, (int)ShortcutModifiers.Ctrl },
        { Vk.F1 + 7, 0 },
        { Vk.F1 + 7, (int)ShortcutModifiers.Alt },
    };

    [Theory]
    [MemberData(nameof(Shortcuts))]
    public void RandomTypingKeepsEveryInvariant(int key, int modifiers)
    {
        var shortcut = new Shortcut(key, (ShortcutModifiers)modifiers);
        for (int seed = 0; seed < 300; seed++)
            RunOneKeyboard(shortcut, new Random(seed), steps: 120);
    }

    private static void RunOneKeyboard(Shortcut shortcut, Random random, int steps)
    {
        // The system's key state: keys whose last event reached the system (was not swallowed).
        // GetAsyncKeyState in the hook reads it as it was before the event in hand.
        var system = new HashSet<int>();
        var matcher = new HotkeyMatcher(shortcut, system.Contains);
        var held = new HashSet<PhysicalKey>();
        var lastDownSwallowed = new Dictionary<int, bool>();
        bool outstanding = false;
        var log = new List<string>();

        void Feed(KeyInput e)
        {
            var match = matcher.Handle(e);
            log.Add($"{(e.IsUp ? "up" : "down")} {e.VirtualKey:X2}/{e.ScanCode:X3} -> {match.Event?.ToString() ?? "-"}{(match.Swallow ? " swallowed" : "")}");
            string Where() => string.Join("\n", log);
            var k = e.Key;
            // The AltGr fake Ctrl shares Left Ctrl's key code but is not that key: never swallowed, tracked apart.
            if (e.IsAltGrCtrl)
            {
                Assert.True(match == default, $"AltGr Ctrl did something\n{Where()}");
                return;
            }
            if (e.IsUp)
            {
                var expected = lastDownSwallowed.GetValueOrDefault(k);
                Assert.True(expected == match.Swallow, $"up of {k:X2} swallowed={match.Swallow}, its down swallowed={expected}\n{Where()}");
                lastDownSwallowed.Remove(k);
            }
            else
            {
                lastDownSwallowed[k] = match.Swallow;
            }
            if (shortcut.IsModifierOnly && match.Swallow)
                Assert.True(k == Vk.Escape, $"modifier-only shortcut swallowed {k:X2}\n{Where()}");
            if (!match.Swallow && !e.IsAltGrCtrl)
            {
                if (e.IsUp) system.Remove(k); else system.Add(k);
            }
            switch (match.Event)
            {
                case HotkeyEvent.Down:
                    Assert.False(outstanding, $"second Down without an Up\n{Where()}");
                    Assert.True(k == shortcut.Key && !e.IsUp && !e.IsAltGrCtrl, $"Down from the wrong key\n{Where()}");
                    outstanding = true;
                    break;
                case HotkeyEvent.Up:
                    Assert.True(outstanding, $"Up without a Down\n{Where()}");
                    Assert.True(k == shortcut.Key && e.IsUp, $"Up from the wrong key\n{Where()}");
                    outstanding = false;
                    break;
                case HotkeyEvent.Escape:
                    Assert.True(outstanding && k == Vk.Escape, $"stray Escape\n{Where()}");
                    outstanding = false;
                    break;
                case HotkeyEvent.OtherKey:
                    Assert.True(outstanding, $"OtherKey without a hold\n{Where()}");
                    break;
            }
            Assert.Equal(outstanding, matcher.IsHolding);
            // The hold key of a modifier-only shortcut released while held must end the hold.
            if (shortcut.IsModifierOnly && e.IsUp && k == shortcut.Key)
                Assert.False(matcher.IsHolding, $"release of the hold key left a hold\n{Where()}");
        }

        for (int i = 0; i < steps; i++)
        {
            var key = Keyboard[random.Next(Keyboard.Length)];
            if (held.Contains(key))
            {
                // Held: either it repeats or it goes up.
                if (random.Next(3) == 0) foreach (var e in key.Press(true)) Feed(e);
                else { foreach (var e in key.Release()) Feed(e); held.Remove(key); }
            }
            else
            {
                foreach (var e in key.Press(false)) Feed(e);
                held.Add(key);
            }
            // Now and then the flow ends a hold on its own (a chord, the cap, a dead microphone).
            if (outstanding && random.Next(25) == 0)
            {
                matcher.EndHold();
                outstanding = false;
                log.Add("EndHold");
            }
        }
        foreach (var key in held.ToList()) foreach (var e in key.Release()) Feed(e);
        Assert.False(matcher.IsHolding);
    }

    [Fact]
    public void AltGrNeverStartsALeftCtrlHold()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.LControl));
        var all = new[] { AltGrCtrl(), RAlt(), AltGrCtrl(), RAlt(), AltGrCtrl(up: true), RAlt(up: true) }.Select(m.Handle).ToList();
        Assert.All(all, r => Assert.Null(r.Event));
        Assert.All(all, r => Assert.False(r.Swallow));
        Assert.Equal(HotkeyEvent.Down, m.Handle(LCtrl()).Event);
    }

    [Fact]
    public void AltGrDuringALeftCtrlHoldIsAChordFromRightAltOnly()
    {
        // The fake Ctrl is not a second Ctrl press; Right Alt is a real other key.
        var m = new HotkeyMatcher(new Shortcut(Vk.LControl));
        Assert.Equal(HotkeyEvent.Down, m.Handle(LCtrl()).Event);
        Assert.Null(m.Handle(AltGrCtrl()).Event);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(RAlt()).Event);
        Assert.Null(m.Handle(AltGrCtrl(up: true)).Event);
        Assert.Null(m.Handle(RAlt(up: true)).Event);
        Assert.Equal(HotkeyEvent.Up, m.Handle(LCtrl(up: true)).Event);
    }

    [Fact]
    public void RightCtrlRepeatsAfterAChordStartNothing()
    {
        // The flow cancels a chord with EndHold while Right Ctrl stays down; its repeats must not
        // start a new take (the system saw the down, so the physical state says "down").
        var physical = new HashSet<int>();
        var m = new HotkeyMatcher(Shortcut.RightCtrl, physical.Contains);
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        physical.Add(Vk.RControl);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Letter('C')).Event);
        m.EndHold();
        for (int i = 0; i < 5; i++) Assert.Null(m.Handle(RCtrl()).Event);
        Assert.Null(m.Handle(RCtrl(up: true)).Event);
        physical.Remove(Vk.RControl);
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
    }

    [Fact]
    public void InjectedKeysWithoutOurMarkerCount()
    {
        // Another program's SendInput is the user's doing as far as a hold is concerned; only the
        // marker plus the injected flag together mean "ours".
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.Handle(RCtrl());
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key('V', 0x2F, injected: true)).Event);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(Key('V', 0x2F, extra: SyntheticInput.Marker)).Event);
        Assert.Null(m.Handle(Key('V', 0x2F, injected: true, extra: SyntheticInput.Marker)).Event);
    }

    [Fact]
    public void ShiftHeldBeforeAModifierOnlyHoldBlocksItButShiftAfterwardsIsAChord()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        Assert.Equal(HotkeyEvent.Down, m.Handle(RCtrl()).Event);
        Assert.Equal(HotkeyEvent.OtherKey, m.Handle(LShift()).Event);
        // Shift's own repeats while both are held are not more chord keys.
        Assert.Null(m.Handle(LShift()).Event);
        Assert.Null(m.Handle(LShift()).Event);
    }

    [Fact]
    public void KeyShortcutWithExtraModifierDoesNotStart()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.F1 + 7, ShortcutModifiers.Alt));
        m.Handle(LAlt());
        m.Handle(LShift());
        var f8 = m.Handle(Key(Vk.F1 + 7, 0x42));
        Assert.Null(f8.Event);
        Assert.False(f8.Swallow);
        Assert.False(m.Handle(Key(Vk.F1 + 7, 0x42, up: true)).Swallow);
    }

    [Fact]
    public void ReleaseWhilePausedKeepsTheHoldUntilTheNextRelease()
    {
        // Same as the Mac's HotkeyMonitor: the shortcut recorder pauses the hook while the key
        // shortcut is down (user holds F8 and clicks the recorder field). That release is not
        // reported, so the take keeps recording through the pause; the next F8 press is taken as
        // a repeat and its release ends the take.
        var m = new HotkeyMatcher(new Shortcut(Vk.F1 + 7));
        var f8 = Key(Vk.F1 + 7, 0x42);
        var f8Up = Key(Vk.F1 + 7, 0x42, up: true);
        Assert.Equal(HotkeyEvent.Down, m.Handle(f8).Event);
        m.IsPaused = true;
        Assert.Null(m.Handle(f8Up).Event);
        m.IsPaused = false;
        Assert.True(m.IsHolding);
        Assert.Null(m.Handle(f8).Event);
        Assert.Equal(HotkeyEvent.Up, m.Handle(f8Up).Event);
        Assert.Equal(HotkeyEvent.Down, m.Handle(f8).Event);
    }
}
