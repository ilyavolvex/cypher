namespace Cypher.Logic.Shell;

/// <summary>
/// The two per-user registry places that decide whether Cypher starts at login. The Windows side
/// reads and writes HKCU; tests use a dictionary.
/// </summary>
public interface IStartupRegistry
{
    /// <summary><c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>, a REG_SZ command line.</summary>
    string? ReadRun(string name);
    void WriteRun(string name, string command);
    void DeleteRun(string name);

    /// <summary>
    /// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run</c>, the
    /// REG_BINARY that Task Manager's Startup apps page and Settings, Apps, Startup write when the
    /// user switches an entry off or on.
    /// </summary>
    byte[]? ReadApproved(string name);
    void WriteApproved(string name, byte[] data);
}

/// <summary>What the "Open at login" switch shows.</summary>
public enum LoginState
{
    Off,
    On,
    /// <summary>The Run entry is there but the user switched it off in Task Manager or in Settings, Startup.</summary>
    TurnedOffInTaskManager,
}

/// <summary>
/// Start at login through the Run key (Mac: <c>SMAppService.mainApp</c>, off until the user turns
/// it on). The command is the quoted exe path; the stable Velopack launcher when installed, so an
/// update, which replaces the versioned folder, never breaks it.
/// </summary>
/// <remarks>
/// StartupApproved is not documented by Microsoft. What is relied on, from forensic write-ups
/// (windowsir.blogspot.com, 2022-07) and matching every observed machine: 12 bytes, a DWORD then
/// a FILETIME; first DWORD 2 (or 6) means enabled, 3 means disabled with the FILETIME saying
/// when. Only the low bit of the first byte is read, so an unknown even value counts as enabled.
/// </remarks>
public static class LoginItem
{
    public const string ValueName = "Cypher";

    /// <summary>Line under the switch when Task Manager turned it off.</summary>
    public const string TurnedOffNote = "Turned off in Task Manager.";

    /// <summary>What Task Manager writes when the user switches an entry back on.</summary>
    public static byte[] EnabledFlag => [2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static bool IsDisabledByUser(byte[]? approved) => approved is { Length: > 0 } && (approved[0] & 1) == 1;

    public static string Command(string exePath) => "\"" + exePath + "\"";

    /// <summary>
    /// The exe to register. Velopack installs to <c>%LocalAppData%\Cypher\</c> with the real exe in
    /// <c>current\</c>. Cypher is packed with <c>vpk --noStub</c> (scripts/release.sh), so there is
    /// no launcher stub one level up and this returns <c>current\Cypher.exe</c>: the folder's
    /// contents are replaced by an upgrade but its path stays the same, and the Start menu
    /// shortcut points there too. The stub branch only matters for an install made by a build
    /// packed without --noStub, whose stub then launches the same app; Heal rewrites an entry
    /// whose stub is gone. Portable zip and dev builds: the exe itself.
    /// </summary>
    public static string LaunchPath(string processPath, Func<string, bool> fileExists)
    {
        var dir = Parent(processPath);
        if (dir == null || !string.Equals(FileName(dir), "current", StringComparison.OrdinalIgnoreCase)) return processPath;
        var root = Parent(dir);
        if (root == null) return processPath;
        var stub = root + "\\" + FileName(processPath);
        return fileExists(root + "\\Update.exe") && fileExists(stub) ? stub : processPath;
    }

    /// <summary>The exe a Run command starts: the quoted first token, or everything up to ".exe".</summary>
    public static string? TargetOf(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        var c = command.Trim();
        if (c[0] == '"')
        {
            var end = c.IndexOf('"', 1);
            return end > 1 ? c[1..end] : null;
        }
        var exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? c[..(exe + 4)] : c;
    }

    public static LoginState Read(IStartupRegistry registry)
    {
        if (registry.ReadRun(ValueName) == null) return LoginState.Off;
        return IsDisabledByUser(registry.ReadApproved(ValueName)) ? LoginState.TurnedOffInTaskManager : LoginState.On;
    }

    /// <summary>
    /// The switch in Settings. Turning it on after Task Manager turned it off also clears Task
    /// Manager's flag, the same bytes Task Manager writes for Enable: the user's newest choice wins,
    /// and a switch that flips back by itself would look broken. Turning off removes the Run entry
    /// and leaves the flag alone (Windows ignores a flag without an entry).
    /// </summary>
    public static void Set(IStartupRegistry registry, bool on, string launchPath)
    {
        if (!on)
        {
            registry.DeleteRun(ValueName);
            return;
        }
        registry.WriteRun(ValueName, Command(launchPath));
        if (IsDisabledByUser(registry.ReadApproved(ValueName))) registry.WriteApproved(ValueName, EnabledFlag);
    }

    /// <summary>
    /// At launch: points an existing entry back at this copy when its exe is gone (the folder was
    /// moved or renamed), when it is unquoted (a path with spaces would break), or when it names
    /// another file of this same install (the versioned exe instead of the stub). An entry that
    /// starts another existing copy (the portable zip next to an install) is left alone, and an
    /// absent entry is never created: off is the user's choice. Returns whether it rewrote.
    /// </summary>
    public static bool Heal(IStartupRegistry registry, string launchPath, Func<string, bool> fileExists)
    {
        var command = registry.ReadRun(ValueName);
        if (command == null) return false;
        var expected = Command(launchPath);
        if (command == expected) return false;
        var target = TargetOf(command);
        var stale = target == null
            || !fileExists(target)
            || !command.TrimStart().StartsWith('"')
            || SameInstall(target, launchPath);
        if (!stale) return false;
        registry.WriteRun(ValueName, expected);
        return true;
    }

    /// <summary>Both paths are this install: equal, or one is the other's stub or versioned exe.</summary>
    private static bool SameInstall(string a, string b) => string.Equals(InstallRoot(a), InstallRoot(b), StringComparison.OrdinalIgnoreCase);

    private static string InstallRoot(string exe)
    {
        var dir = Parent(exe) ?? exe;
        return string.Equals(FileName(dir), "current", StringComparison.OrdinalIgnoreCase) ? Parent(dir) ?? dir : dir;
    }

    // Windows paths handled as strings: this assembly is tested on the Mac, where System.IO.Path
    // does not treat a backslash as a separator.
    private static string? Parent(string path)
    {
        var i = path.TrimEnd('\\').LastIndexOf('\\');
        return i > 0 ? path[..i] : null;
    }

    private static string FileName(string path)
    {
        var p = path.TrimEnd('\\');
        return p[(p.LastIndexOf('\\') + 1)..];
    }
}
