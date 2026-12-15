using Cypher.Core;
using Cypher.Logic.Paste;

namespace Cypher.Logic.Tests.Paste;

// Test list (Mac: PasteMemory in InsertionPoint.swift):
// - remembering a paste stores app, time and text and clears the activity
// - Return after a paste is typedReturn; any other key is other
// - our own paste keys and lone modifiers (the hold key) change nothing
// - keys before any paste change nothing; clicks and app switches are other
public class PasteMemoryTests
{
    [Fact]
    public void RememberStoresThePasteAndClearsActivity()
    {
        var memory = new PasteMemory();
        memory.NoteClick();
        memory.Remember("notepad", "Hello there. ", 12.5);
        Assert.Equal(new Joiner.LastPaste("notepad", 12.5, "Hello there. "), memory.Last);
        Assert.Equal(Joiner.Activity.None, memory.Activity);
    }

    [Theory]
    [InlineData(0x0D, Joiner.Activity.TypedReturn)]
    [InlineData(0x41, Joiner.Activity.Other)]
    [InlineData(0x25, Joiner.Activity.Other)]
    public void KeysAfterAPaste(int vk, Joiner.Activity expected)
    {
        var memory = new PasteMemory();
        memory.Remember("notepad", "text ", 1);
        memory.NoteKeyDown(vk, ourOwn: false);
        Assert.Equal(expected, memory.Activity);
    }

    [Theory]
    [InlineData(0x56, true)]   // our own V
    [InlineData(0xA3, false)]  // Right Ctrl, the default hold key
    [InlineData(0x10, false)]
    [InlineData(0x5B, false)]
    public void OwnKeysAndModifiersChangeNothing(int vk, bool ourOwn)
    {
        var memory = new PasteMemory();
        memory.Remember("notepad", "text ", 1);
        memory.NoteKeyDown(vk, ourOwn);
        Assert.Equal(Joiner.Activity.None, memory.Activity);
    }

    [Fact]
    public void KeysBeforeAnyPasteChangeNothing()
    {
        var memory = new PasteMemory();
        memory.NoteKeyDown(0x41, ourOwn: false);
        Assert.Equal(Joiner.Activity.None, memory.Activity);
    }

    [Fact]
    public void ClicksAndAppSwitchesAreOther()
    {
        var memory = new PasteMemory();
        memory.Remember("notepad", "text ", 1);
        memory.NoteClick();
        Assert.Equal(Joiner.Activity.Other, memory.Activity);
        memory.Remember("notepad", "text ", 2);
        memory.NoteAppSwitch();
        Assert.Equal(Joiner.Activity.Other, memory.Activity);
    }
}
