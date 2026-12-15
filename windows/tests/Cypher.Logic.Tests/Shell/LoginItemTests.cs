using Cypher.Logic.Shell;

namespace Cypher.Logic.Tests.Shell;

// Test list (Mac: AppModel.launchAtLogin / setLaunchAtLogin; Windows: Run plus StartupApproved\Run):
// - launch path: current\Cypher.exe in the shipped stub-less install; the Velopack stub only when
//   running from <root>\current with Update.exe and a stub present (installs packed without
//   --noStub); the exe itself for the portable zip or a half layout
// - command: quoted; target parsed from quoted, unquoted and argument-carrying commands
// - state: no entry is Off; entry with no flag, 02 or 06 is On; 03 is turned off in Task Manager
// - switch on writes the quoted command and clears a Task Manager "off" flag, never creates a flag
// - switch off removes the entry and leaves the flag
// - heal at launch: never creates; leaves a matching entry; rewrites a missing target, an
//   unquoted one, or the versioned exe of this install; leaves another existing copy alone
public class LoginItemTests
{
    private const string Root = @"C:\Users\Ann Lee\AppData\Local\Cypher";
    private const string Stub = Root + @"\Cypher.exe";
    private const string Versioned = Root + @"\current\Cypher.exe";

    internal sealed class FakeRegistry : IStartupRegistry
    {
        public readonly Dictionary<string, string> Run = new();
        public readonly Dictionary<string, byte[]> Approved = new();
        public int Writes;
        public string? ReadRun(string name) => Run.GetValueOrDefault(name);
        public void WriteRun(string name, string command) { Run[name] = command; Writes++; }
        public void DeleteRun(string name) => Run.Remove(name);
        public byte[]? ReadApproved(string name) => Approved.GetValueOrDefault(name);
        public void WriteApproved(string name, byte[] data) { Approved[name] = data; Writes++; }
    }

    private static Func<string, bool> Files(params string[] present) => p => present.Contains(p, StringComparer.OrdinalIgnoreCase);

    private static readonly byte[] Off = [3, 0, 0, 0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x01];

    [Fact]
    public void LaunchPathPrefersTheVelopackStub()
    {
        Assert.Equal(Stub, LoginItem.LaunchPath(Versioned, Files(Root + @"\Update.exe", Stub, Versioned)));
        // Case of "current" does not matter on Windows.
        Assert.Equal(Stub, LoginItem.LaunchPath(Root + @"\Current\Cypher.exe", Files(Root + @"\Update.exe", Stub)));
    }

    [Fact]
    public void LaunchPathFallsBackToTheExe()
    {
        Assert.Equal(Versioned, LoginItem.LaunchPath(Versioned, Files(Stub)));                 // no Update.exe
        Assert.Equal(Versioned, LoginItem.LaunchPath(Versioned, Files(Root + @"\Update.exe")));  // no stub
        const string portable = @"D:\Tools\Cypher-1.0.0\Cypher.exe";
        Assert.Equal(portable, LoginItem.LaunchPath(portable, Files(portable)));
        Assert.Equal(@"C:\Cypher.exe", LoginItem.LaunchPath(@"C:\Cypher.exe", Files()));
    }

    [Theory]
    [InlineData("\"C:\\A B\\Cypher.exe\"", "C:\\A B\\Cypher.exe")]
    [InlineData("\"C:\\A B\\Cypher.exe\" --hidden", "C:\\A B\\Cypher.exe")]
    [InlineData("C:\\A B\\Cypher.exe --hidden", "C:\\A B\\Cypher.exe")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    [InlineData("\"", null)]
    public void TargetOf(string? command, string? target) => Assert.Equal(target, LoginItem.TargetOf(command));

    [Fact]
    public void CommandIsQuoted() => Assert.Equal("\"" + Stub + "\"", LoginItem.Command(Stub));

    [Fact]
    public void ReadState()
    {
        var r = new FakeRegistry();
        Assert.Equal(LoginState.Off, LoginItem.Read(r));
        r.Approved["Cypher"] = Off; // a flag alone, with no entry, starts nothing
        Assert.Equal(LoginState.Off, LoginItem.Read(r));
        r.Run["Cypher"] = LoginItem.Command(Stub);
        Assert.Equal(LoginState.TurnedOffInTaskManager, LoginItem.Read(r));
        r.Approved["Cypher"] = LoginItem.EnabledFlag;
        Assert.Equal(LoginState.On, LoginItem.Read(r));
        r.Approved["Cypher"] = [6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(LoginState.On, LoginItem.Read(r));
        r.Approved.Remove("Cypher");
        Assert.Equal(LoginState.On, LoginItem.Read(r));
        r.Approved["Cypher"] = [];
        Assert.Equal(LoginState.On, LoginItem.Read(r));
    }

    [Fact]
    public void SwitchOn()
    {
        var r = new FakeRegistry();
        LoginItem.Set(r, true, Stub);
        Assert.Equal("\"" + Stub + "\"", r.Run["Cypher"]);
        Assert.Empty(r.Approved);
        Assert.Equal(LoginState.On, LoginItem.Read(r));
    }

    [Fact]
    public void SwitchOnAfterTaskManagerTurnedItOff()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(Stub);
        r.Approved["Cypher"] = Off;
        LoginItem.Set(r, true, Stub);
        Assert.Equal(LoginItem.EnabledFlag, r.Approved["Cypher"]);
        Assert.Equal(LoginState.On, LoginItem.Read(r));
    }

    [Fact]
    public void SwitchOff()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(Stub);
        r.Approved["Cypher"] = LoginItem.EnabledFlag;
        LoginItem.Set(r, false, Stub);
        Assert.False(r.Run.ContainsKey("Cypher"));
        Assert.True(r.Approved.ContainsKey("Cypher"));
        Assert.Equal(LoginState.Off, LoginItem.Read(r));
    }

    [Fact]
    public void HealNeverCreates()
    {
        var r = new FakeRegistry();
        Assert.False(LoginItem.Heal(r, Stub, Files(Stub)));
        Assert.Empty(r.Run);
    }

    [Fact]
    public void HealLeavesAMatchingEntry()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(Stub);
        Assert.False(LoginItem.Heal(r, Stub, Files(Stub)));
        Assert.Equal(0, r.Writes);
    }

    [Fact]
    public void HealFollowsAMovedFolder()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = "\"D:\\Old place\\Cypher.exe\"";
        Assert.True(LoginItem.Heal(r, @"E:\New place\Cypher.exe", Files(@"E:\New place\Cypher.exe")));
        Assert.Equal("\"E:\\New place\\Cypher.exe\"", r.Run["Cypher"]);
    }

    [Fact]
    public void HealQuotesAnUnquotedEntry()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = Stub;
        Assert.True(LoginItem.Heal(r, Stub, Files(Stub)));
        Assert.Equal(LoginItem.Command(Stub), r.Run["Cypher"]);
    }

    [Fact]
    public void HealMovesTheVersionedExeToTheStub()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(Versioned);
        Assert.True(LoginItem.Heal(r, Stub, Files(Stub, Versioned)));
        Assert.Equal(LoginItem.Command(Stub), r.Run["Cypher"]);
    }

    // The shipped layout (vpk --noStub): Update.exe and current\ only, no stub in the root.
    [Fact]
    public void StubLessInstallRegistersTheVersionedExe()
    {
        var installed = Files(Root + @"\Update.exe", Versioned);
        Assert.Equal(Versioned, LoginItem.LaunchPath(Versioned, installed));
        var r = new FakeRegistry();
        LoginItem.Set(r, true, LoginItem.LaunchPath(Versioned, installed));
        Assert.Equal(LoginItem.Command(Versioned), r.Run["Cypher"]);
        // An upgrade replaces the contents of current\, not its path: the entry stays valid.
        Assert.False(LoginItem.Heal(r, LoginItem.LaunchPath(Versioned, installed), installed));
        Assert.Equal(1, r.Writes); // only the Set above wrote
    }

    [Fact]
    public void HealMovesAGoneStubToTheVersionedExe()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(Stub);
        Assert.True(LoginItem.Heal(r, Versioned, Files(Root + @"\Update.exe", Versioned)));
        Assert.Equal(LoginItem.Command(Versioned), r.Run["Cypher"]);
    }

    [Fact]
    public void HealLeavesAnotherExistingCopy()
    {
        const string portable = @"D:\Tools\Cypher\Cypher.exe";
        var r = new FakeRegistry();
        r.Run["Cypher"] = LoginItem.Command(portable);
        Assert.False(LoginItem.Heal(r, Stub, Files(Stub, portable)));
        Assert.Equal(LoginItem.Command(portable), r.Run["Cypher"]);
    }

    [Fact]
    public void HealKeepsTaskManagersChoice()
    {
        var r = new FakeRegistry();
        r.Run["Cypher"] = "\"D:\\Gone\\Cypher.exe\"";
        r.Approved["Cypher"] = Off;
        LoginItem.Heal(r, Stub, Files(Stub));
        Assert.Equal(Off, r.Approved["Cypher"]);
        Assert.Equal(LoginState.TurnedOffInTaskManager, LoginItem.Read(r));
    }
}
