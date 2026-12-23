using System.Text.Json.Nodes;
using Cypher.Core;
using Cypher.Logic.Input;
using Cypher.Logic.Settings;

namespace Cypher.Logic.Tests.Settings;

// Test list (Mac: Settings.swift):
// - defaults: Right Ctrl, sounds on, fillers removed, Automatic microphone, timing log off
// - first run seeds languages from Windows' languages and keyboards and writes them at once
// - every change is written and read back by a new instance
// - keys this version does not know are kept
// - a corrupt file gives defaults and is kept beside as settings.json.bad
// - one value of the wrong type falls back to its default only
// - no temp files are left behind
public sealed class AppSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cypher-settings-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "settings.json");

    public AppSettingsTests() => Directory.CreateDirectory(_folder);
    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private AppSettings Open(string[]? preferred = null, string[]? keyboards = null) => new(FilePath, preferred ?? ["en-US"], keyboards ?? []);

    [Fact]
    public void Defaults()
    {
        var s = Open();
        Assert.Equal(Shortcut.RightCtrl, s.Hotkey);
        Assert.True(s.PlaySounds);
        Assert.True(s.RemoveFillers);
        Assert.False(s.RemoveVerbalFillers);
        Assert.Null(s.MicrophoneId);
        Assert.False(s.TimingLog);
        Assert.False(s.RightCtrlSeen);
        Assert.Equal([DictationLanguage.English], s.Languages);
    }

    [Fact]
    public void FirstRunSeedsLanguagesAndWritesThem()
    {
        Open(["en-GB"], ["ru-RU"]);
        var root = JsonNode.Parse(File.ReadAllText(FilePath))!;
        Assert.Equal("""["en","ru"]""", root["languages"]!.ToJsonString());
        // Later launches use what is stored, whatever Windows says.
        Assert.Equal([DictationLanguage.English, DictationLanguage.Russian], Open(["fi-FI"]).Languages);
    }

    [Fact]
    public void ChangesSurviveARestart()
    {
        var s = Open();
        s.Hotkey = new Shortcut(0x74);
        s.PlaySounds = false;
        s.RemoveFillers = false;
        s.RemoveVerbalFillers = true;
        s.MicrophoneId = "{0.0.1.00000000}.{abc}";
        s.MicrophoneName = "USB Mic";
        s.RightCtrlSeen = true;
        var t = Open();
        Assert.Equal(new Shortcut(0x74), t.Hotkey);
        Assert.False(t.PlaySounds);
        Assert.False(t.RemoveFillers);
        Assert.True(t.RemoveVerbalFillers);
        Assert.Equal("{0.0.1.00000000}.{abc}", t.MicrophoneId);
        Assert.Equal("USB Mic", t.MicrophoneName);
        Assert.True(t.RightCtrlSeen);
        Assert.Contains("\"hotkey\": {", File.ReadAllText(FilePath));
        Assert.Contains("\"key\": 116", File.ReadAllText(FilePath));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void UnknownKeysAreKept()
    {
        File.WriteAllText(FilePath, """{"timingLog": true, "fromTheFuture": {"x": 1}}""");
        var s = Open();
        Assert.True(s.TimingLog);
        s.PlaySounds = false;
        var root = JsonNode.Parse(File.ReadAllText(FilePath))!;
        Assert.Equal(1, (int)root["fromTheFuture"]!["x"]!);
        Assert.True((bool)root["timingLog"]!);
    }

    [Fact]
    public void CorruptFileGivesDefaultsAndIsKeptBeside()
    {
        File.WriteAllText(FilePath, "{not json");
        var s = Open();
        Assert.True(s.PlaySounds);
        Assert.Equal("{not json", File.ReadAllText(FilePath + ".bad"));
        Assert.NotNull(JsonNode.Parse(File.ReadAllText(FilePath)));
    }

    [Fact]
    public void WrongTypeFallsBackForThatKeyOnly()
    {
        File.WriteAllText(FilePath, """{"playSounds": "loud", "removeFillers": false}""");
        var s = Open();
        Assert.True(s.PlaySounds);
        Assert.False(s.RemoveFillers);
    }
}
