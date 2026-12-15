using Cypher.Logic.Shell;

namespace Cypher.Logic.Tests.Shell;

// Test list:
// - settings and dictionary in roaming Cypher; history, models and timing log in local "Cypher Data"
// - the local data folder is never Velopack's install folder (%LOCALAPPDATA%\Cypher) or inside it
// - uninstall cleanup removes the local data folder (history with it) and the Run entry, keeps roaming data, and
//   finishes when there is nothing to remove
// - identity: AUMID has no spaces and fits 128; single instance names carry the SID and stay in
//   the session namespace (no Global\ prefix)
public class DataLocationsTests
{
    [Fact]
    public void Paths()
    {
        var d = DataLocations.For("/r", "/l");
        Assert.Equal(Path.Join("/r", "Cypher", "settings.json"), d.Settings);
        // History never roams: every word dictated stays on this PC and goes with an uninstall.
        Assert.Equal(Path.Join("/l", "Cypher Data", "history.json"), d.History);
        Assert.Equal(Path.Join("/r", "Cypher", "dictionary.json"), d.Dictionary);
        Assert.Equal(Path.Join("/l", "Cypher Data", "models", "parakeet"), d.ModelFolder("parakeet"));
        Assert.Equal(Path.Join("/l", "Cypher Data", "timing.log"), d.TimingLog);
    }

    [Fact]
    public void LocalDataIsOutsideTheInstallFolder()
    {
        var d = DataLocations.For("/r", "/l");
        var install = Path.Join("/l", "Cypher");
        Assert.NotEqual(install, d.LocalFolder);
        Assert.False(d.LocalFolder.StartsWith(install + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        Assert.False(d.Models.StartsWith(install + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void UninstallRemovesLocalDataAndTheRunEntry()
    {
        var temp = Directory.CreateTempSubdirectory("cypher-shell-");
        try
        {
            var d = DataLocations.For(Path.Join(temp.FullName, "Roaming"), Path.Join(temp.FullName, "Local"));
            Directory.CreateDirectory(d.ModelFolder("m"));
            File.WriteAllText(Path.Join(d.ModelFolder("m"), "encoder.onnx"), "x");
            File.WriteAllText(d.TimingLog, "x");
            File.WriteAllText(d.History, "[]");
            Directory.CreateDirectory(d.RoamingFolder);
            File.WriteAllText(d.Settings, "{}");
            var r = new LoginItemTests.FakeRegistry();
            r.Run["Cypher"] = "\"C:\\x\\Cypher.exe\"";

            UninstallCleanup.Run(d, r);

            Assert.False(Directory.Exists(d.LocalFolder));
            Assert.False(File.Exists(d.History));
            Assert.True(File.Exists(d.Settings));
            Assert.Empty(r.Run);

            UninstallCleanup.Run(d, r); // nothing left: still fine
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void Identity()
    {
        Assert.DoesNotContain(' ', AppIdentity.AppUserModelId);
        Assert.True(AppIdentity.AppUserModelId.Length <= 128);
        const string sid = "S-1-5-21-1-2-3-1001";
        Assert.Contains(sid, AppIdentity.InstanceMutexName(sid));
        Assert.Contains(sid, AppIdentity.InstanceSignalName(sid));
        Assert.NotEqual(AppIdentity.InstanceMutexName(sid), AppIdentity.InstanceSignalName(sid));
        Assert.DoesNotContain('\\', AppIdentity.InstanceMutexName(sid));
        Assert.NotEqual(AppIdentity.InstanceMutexName(sid), AppIdentity.InstanceMutexName("S-1-5-21-1-2-3-1002"));
    }
}
