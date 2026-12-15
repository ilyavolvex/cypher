// Test list, written before the code:
// - names: Right Ctrl, Left Alt, Ctrl+Space, Ctrl+Alt+Shift+D, F5, F24, Num 5, layout lookup for punctuation, fallback
// - keycaps split a combination, a modifier key is one cap
// - settings JSON round trip, with the field names "key" and "modifiers"; default is Right Ctrl
// - rules: only function keys may stand alone; typing keys need Ctrl or Alt (Shift alone does not help);
//   Escape never; the Windows key never, alone or as a modifier
// - reserved Windows combinations refused (Ctrl+C, V, X, Z, A, W, Tab, Alt+Tab, Alt+Space, Alt+F4), others allowed
// - refusal lines: exact wording, short, end with a period, no long dashes, agree with IsAllowed
// - recorder: a modifier pressed and released alone becomes the shortcut, left and right distinct
// - recorder: a combination is accepted on key down; a refused one gives its line and keeps listening
// - recorder: Escape cancels; the Windows key alone, Win+key and the Copilot key (Win+Shift+F23) are refused
// - recorder: AltGr alone records Right Alt
// - recorder: every key is swallowed, but an up whose down passed before listening is not

using System.Text.Json;
using Cypher.Logic.Input;
using static Cypher.Logic.Tests.Input.HotkeyMatcherTests;

namespace Cypher.Logic.Tests.Input;

public class ShortcutTests
{
    [Fact]
    public void Names()
    {
        Assert.Equal("Right Ctrl", Shortcut.RightCtrl.Name);
        Assert.Equal("Left Alt", new Shortcut(Vk.LMenu).Name);
        Assert.Equal("Ctrl+Space", new Shortcut(Vk.Space, ShortcutModifiers.Ctrl).Name);
        Assert.Equal("Ctrl+Alt+Shift+D", new Shortcut('D', ShortcutModifiers.Shift | ShortcutModifiers.Alt | ShortcutModifiers.Ctrl).Name);
        Assert.Equal("F5", new Shortcut(0x74).Name);
        Assert.Equal("F24", new Shortcut(Vk.F24).Name);
        Assert.Equal("Alt+Num 5", new Shortcut(0x65, ShortcutModifiers.Alt).Name);
        Assert.Equal("Key 186", Shortcut.KeyName(0xBA));
    }

    [Fact]
    public void LayoutNamesPunctuation()
    {
        Shortcut.LayoutKeyName = vk => vk == 0xBA ? "ж" : null;
        try
        {
            Assert.Equal("Ctrl+Ж", new Shortcut(0xBA, ShortcutModifiers.Ctrl).Name);
        }
        finally
        {
            Shortcut.LayoutKeyName = null;
        }
    }

    [Fact]
    public void Keycaps()
    {
        Assert.Equal(["Right Ctrl"], Shortcut.RightCtrl.Keycaps);
        Assert.Equal(["Ctrl", "Alt", "D"], new Shortcut('D', ShortcutModifiers.Ctrl | ShortcutModifiers.Alt).Keycaps);
        Assert.True(Shortcut.RightCtrl.IsModifierOnly);
        Assert.False(new Shortcut(0x74).IsModifierOnly);
    }

    [Fact]
    public void JsonRoundTrip()
    {
        var shortcut = new Shortcut(Vk.Space, ShortcutModifiers.Ctrl | ShortcutModifiers.Shift);
        var json = JsonSerializer.Serialize(shortcut);
        Assert.Equal("""{"key":32,"modifiers":5}""", json);
        Assert.Equal(shortcut, JsonSerializer.Deserialize<Shortcut>(json));
        Assert.Equal(Shortcut.RightCtrl, JsonSerializer.Deserialize<Shortcut>("""{"key":163}"""));
    }

    [Fact]
    public void ShortcutRulesMirrorTheMac()
    {
        var none = ShortcutModifiers.None;
        Assert.True(ShortcutRules.IsAllowed(0x74, none)); // F5
        Assert.True(ShortcutRules.IsAllowed(Vk.F24, none));
        foreach (var bare in new[] { Vk.Space, 0x0D, Vk.Tab, 0x08, 0x25, 0x24, 'A', '1', 0x14 })
            Assert.False(ShortcutRules.IsAllowed(bare, none), $"key {bare}");
        Assert.False(ShortcutRules.IsAllowed('A', ShortcutModifiers.Shift));
        Assert.False(ShortcutRules.IsAllowed(Vk.Escape, none));
        Assert.False(ShortcutRules.IsAllowed(Vk.Escape, ShortcutModifiers.Ctrl));
        Assert.True(ShortcutRules.IsAllowed(Vk.Space, ShortcutModifiers.Ctrl));
        Assert.True(ShortcutRules.IsAllowed('D', ShortcutModifiers.Ctrl | ShortcutModifiers.Shift));
        Assert.True(ShortcutRules.IsAllowed('A', ShortcutModifiers.Alt));
    }

    [Fact]
    public void WindowsKeysAreRefused()
    {
        Assert.False(ShortcutRules.IsAllowed(Vk.LWin, ShortcutModifiers.None));
        Assert.False(ShortcutRules.IsAllowed(Vk.RWin, ShortcutModifiers.None));
        Assert.False(ShortcutRules.IsAllowed('D', ShortcutModifiers.Win));
        Assert.False(ShortcutRules.IsAllowed(0x86, ShortcutModifiers.Win | ShortcutModifiers.Shift)); // Copilot key
    }

    [Fact]
    public void ReservedCombinationsAreRefused()
    {
        foreach (var owned in new[] { 'C', 'V', 'X', 'Z', 'A', 'W', Vk.Tab })
            Assert.False(ShortcutRules.IsAllowed(owned, ShortcutModifiers.Ctrl), $"Ctrl {owned}");
        foreach (var owned in new[] { Vk.Tab, Vk.Space, Vk.F4 })
            Assert.False(ShortcutRules.IsAllowed(owned, ShortcutModifiers.Alt), $"Alt {owned}");
        Assert.True(ShortcutRules.IsAllowed('C', ShortcutModifiers.Ctrl | ShortcutModifiers.Alt));
        Assert.True(ShortcutRules.IsAllowed('C', ShortcutModifiers.Alt));
        Assert.True(ShortcutRules.IsAllowed(Vk.F4, ShortcutModifiers.None));
    }

    [Fact]
    public void RefusalLines()
    {
        Assert.Null(ShortcutRules.Refusal(0x74, ShortcutModifiers.None));
        Assert.Equal("Space alone would stop working in other apps. Add Ctrl or Alt.", ShortcutRules.Refusal(Vk.Space, ShortcutModifiers.None));
        Assert.Equal("Shift+Space alone would stop working in other apps. Add Ctrl or Alt.", ShortcutRules.Refusal(Vk.Space, ShortcutModifiers.Shift));
        Assert.Equal("Ctrl+C belongs to Windows. Choose another shortcut.", ShortcutRules.Refusal('C', ShortcutModifiers.Ctrl));
        Assert.Equal("Alt+F4 belongs to Windows. Choose another shortcut.", ShortcutRules.Refusal(Vk.F4, ShortcutModifiers.Alt));
        Assert.Equal("Escape cancels a dictation. Choose another key.", ShortcutRules.Refusal(Vk.Escape, ShortcutModifiers.Alt));
        Assert.Equal("The Windows key belongs to Windows. Choose another key.", ShortcutRules.Refusal(Vk.LWin, ShortcutModifiers.None));
    }

    [Fact]
    public void RefusalLinesAreShortAndPlainAndAgreeWithIsAllowed()
    {
        var mods = new[] { ShortcutModifiers.None, ShortcutModifiers.Shift, ShortcutModifiers.Ctrl, ShortcutModifiers.Alt,
            ShortcutModifiers.Ctrl | ShortcutModifiers.Shift, ShortcutModifiers.Win };
        foreach (var key in new[] { Vk.Space, 0x0D, Vk.Tab, 'Q', 'C', Vk.F1, Vk.F4, Vk.Escape, 0x25, Vk.LWin })
        foreach (var m in mods)
        {
            var line = ShortcutRules.Refusal(key, m);
            Assert.Equal(line is null, ShortcutRules.IsAllowed(key, m));
            if (line is null) continue;
            Assert.True(line.Length <= 70, line);
            Assert.EndsWith(".", line);
            Assert.DoesNotContain('—', line);
            Assert.DoesNotContain('–', line);
        }
    }

    private static HotkeyMatcher Capturing()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.BeginCapture();
        return m;
    }

    private static Shortcut? Accepted(HotkeyMatch r) => (r.Capture as CaptureOutcome.Accepted)?.Shortcut;

    [Fact]
    public void RecorderTakesAModifierReleasedAlone()
    {
        var m = Capturing();
        var down = m.Handle(RCtrl());
        Assert.True(down.Swallow);
        Assert.Null(down.Capture);
        var up = m.Handle(RCtrl(up: true));
        Assert.Equal(Shortcut.RightCtrl, Accepted(up));
        Assert.True(up.Swallow);
        Assert.False(m.IsCapturing);

        m = Capturing();
        m.Handle(LCtrl());
        Assert.Equal(new Shortcut(Vk.LControl), Accepted(m.Handle(LCtrl(up: true))));
    }

    [Fact]
    public void RecorderModifierWithAnotherDownIsNotTaken()
    {
        var m = Capturing();
        m.Handle(LShift());
        m.Handle(RCtrl());
        Assert.Null(m.Handle(RCtrl(up: true)).Capture);
        Assert.Null(m.Handle(LShift(up: true)).Capture); // Shift went down alone, but Right Ctrl joined before its release
        Assert.True(m.IsCapturing);
    }

    [Fact]
    public void RecorderTakesACombinationOnKeyDown()
    {
        var m = Capturing();
        m.Handle(LCtrl());
        var space = m.Handle(Space());
        Assert.Equal(new Shortcut(Vk.Space, ShortcutModifiers.Ctrl), Accepted(space));
        Assert.False(m.IsCapturing);
        Assert.True(m.Handle(Space(up: true)).Swallow); // its down was swallowed
        Assert.True(m.Handle(LCtrl(up: true)).Swallow);
        Assert.Null(m.Handle(LCtrl(up: true)).Capture);
    }

    [Fact]
    public void RecorderRefusesAndKeepsListening()
    {
        var m = Capturing();
        m.Handle(LCtrl());
        var c = m.Handle(Letter('C'));
        Assert.Equal(new CaptureOutcome.Refused("Ctrl+C belongs to Windows. Choose another shortcut."), c.Capture);
        Assert.True(m.IsCapturing);
        m.Handle(Letter('C', up: true));
        // Ctrl was pressed alone, but a key came in between: releasing it is not a choice.
        Assert.Null(m.Handle(LCtrl(up: true)).Capture);
        Assert.Equal(new Shortcut(0x74), Accepted(m.Handle(Key(0x74, 0x3F))));
    }

    [Fact]
    public void RecorderEscapeCancels()
    {
        var m = Capturing();
        Assert.IsType<CaptureOutcome.Cancelled>(m.Handle(Esc()).Capture);
        Assert.False(m.IsCapturing);
        // With a modifier it is a refused key, not a cancel.
        m = Capturing();
        m.Handle(LCtrl());
        Assert.IsType<CaptureOutcome.Refused>(m.Handle(Esc()).Capture);
    }

    [Fact]
    public void RecorderRefusesWindowsKeys()
    {
        var m = Capturing();
        m.Handle(Key(Vk.LWin, 0x5B, extended: true));
        Assert.Equal(new CaptureOutcome.Refused("The Windows key belongs to Windows. Choose another key."),
            m.Handle(Key(Vk.LWin, 0x5B, up: true, extended: true)).Capture);
        Assert.True(m.IsCapturing);
        m.Handle(Key(Vk.LWin, 0x5B, extended: true));
        Assert.IsType<CaptureOutcome.Refused>(m.Handle(Letter('D')).Capture);
    }

    [Fact]
    public void RecorderRefusesTheCopilotKey()
    {
        // The sequence community reports give for the Copilot key: Left Win, Left Shift, F23, then the releases.
        var m = Capturing();
        var results = new[]
        {
            Key(Vk.LWin, 0x5B, extended: true), LShift(), Key(0x86, 0x6E),
            Key(0x86, 0x6E, up: true), LShift(up: true), Key(Vk.LWin, 0x5B, up: true, extended: true),
        }.Select(m.Handle).Where(r => r.Capture is not null).ToList();
        Assert.Single(results);
        Assert.IsType<CaptureOutcome.Refused>(results[0].Capture);
        Assert.True(m.IsCapturing);
    }

    [Fact]
    public void RecorderAltGrIsRightAlt()
    {
        var m = Capturing();
        m.Handle(AltGrCtrl());
        m.Handle(RAlt());
        m.Handle(AltGrCtrl(up: true));
        Assert.Equal(new Shortcut(Vk.RMenu), Accepted(m.Handle(RAlt(up: true))));
    }

    [Fact]
    public void RecorderLeavesTheUpOfAKeyPressedBeforeIt()
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.Handle(Letter('A')); // reached the app
        m.BeginCapture();
        Assert.False(m.Handle(Letter('A', up: true)).Swallow);
    }
}
