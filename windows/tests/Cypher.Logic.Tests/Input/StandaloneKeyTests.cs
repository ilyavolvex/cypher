using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Tests.Input;

// Test list, written before the code (1.1.0, keys that may stand alone):
// - Menu (VK_APPS), Pause and Scroll Lock are allowed alone, also with Ctrl or Alt
// - their names: "Menu", "Pause", "Scroll Lock"
// - the recorder accepts each of them pressed alone (no refusal line)
// - as the shortcut, the Menu key's down, repeats and up are swallowed, so the context menu
//   never opens, and the hold reports down and up
// - neighbours stay refused: Caps Lock, Num Lock, Print Screen, Insert
public class StandaloneKeyTests
{
    public static TheoryData<int, string> Keys => new() { { Vk.Apps, "Menu" }, { Vk.Pause, "Pause" }, { Vk.ScrollLock, "Scroll Lock" } };

    [Theory]
    [MemberData(nameof(Keys))]
    public void AllowedAloneAndNamed(int vk, string name)
    {
        Assert.Null(ShortcutRules.Refusal(vk, ShortcutModifiers.None));
        Assert.True(ShortcutRules.IsAllowed(vk, ShortcutModifiers.Ctrl));
        Assert.True(ShortcutRules.IsAllowed(vk, ShortcutModifiers.Alt));
        Assert.Equal(name, new Shortcut(vk).Name);
        Assert.False(new Shortcut(vk).IsModifierOnly);
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void RecorderAcceptsTheKeyAlone(int vk, string name)
    {
        var m = new HotkeyMatcher(Shortcut.RightCtrl);
        m.BeginCapture();
        var match = m.Handle(HotkeyMatcherTests.Key(vk, 0x5D, extended: vk == Vk.Apps));
        Assert.Equal(new CaptureOutcome.Accepted(new Shortcut(vk)), match.Capture);
        Assert.True(match.Swallow);
        Assert.Equal(name, ((CaptureOutcome.Accepted)match.Capture!).Shortcut.Name);
    }

    [Fact]
    public void MenuKeyShortcutIsSwallowedSoNoContextMenuOpens()
    {
        var m = new HotkeyMatcher(new Shortcut(Vk.Apps));
        KeyInput Menu(bool up = false) => HotkeyMatcherTests.Key(Vk.Apps, 0x5D, up, extended: true);
        var down = m.Handle(Menu());
        var repeat = m.Handle(Menu());
        var up = m.Handle(Menu(up: true));
        Assert.Equal((HotkeyEvent?)HotkeyEvent.Down, down.Event);
        Assert.Null(repeat.Event);
        Assert.Equal((HotkeyEvent?)HotkeyEvent.Up, up.Event);
        Assert.True(down.Swallow && repeat.Swallow && up.Swallow);
    }

    [Fact]
    public void NeighboursStayRefused()
    {
        foreach (var vk in new[] { 0x14, 0x90, 0x2C, 0x2D })
            Assert.Equal($"{new Shortcut(vk).Name} alone would stop working in other apps. Add Ctrl or Alt.",
                         ShortcutRules.Refusal(vk, ShortcutModifiers.None));
    }
}
