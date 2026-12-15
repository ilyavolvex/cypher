using System;
using System.IO;
using Cypher.Win.Shell;
using Velopack;

namespace Cypher.Win.Packaging;

/// <summary>
/// Velopack's install, update and uninstall events. The composition root calls <see cref="Run"/>
/// as the very first line of Main, before the single instance check and before any window:
/// Setup.exe and Update.exe start Cypher.exe with <c>--veloapp-install</c>,
/// <c>--veloapp-updated</c>, <c>--veloapp-obsolete</c> or <c>--veloapp-uninstall</c>, and in those
/// cases Run() handles the event and ends the process itself.
/// </summary>
/// <remarks>
/// <para>No update check exists anywhere: there is no UpdateManager and no update source.
/// VelopackApp.Run() makes no network request (it sets the AppUserModelID, runs a hook, deletes
/// old local packages); Velopack's only HTTP code sits in UpdateManager and its sources
/// (velopack 1.3.39-g8d2844f, src/lib-csharp/VelopackApp.cs and UpdateManager.cs).</para>
/// <para>Run() also opens a log at %LocalAppData%\velopack\velopack_Cypher.log, so it is only
/// called inside a Velopack install. The portable zip has no Update.exe in the folder above, and
/// then Velopack is skipped entirely and writes nothing.</para>
/// </remarks>
public static class Installer
{
    public static void Run()
    {
        if (!IsVelopackInstall()) return;

        VelopackApp.Build()
            // Updates only ever come from running a newer Setup.exe, so no downloaded package
            // can be waiting; off anyway so nothing is ever applied behind the user's back.
            .SetAutoApplyOnStartup(false)
            // Update.exe waits at most 60 s and then kills the process, and the uninstall goes
            // on either way, so the cleanup must stay quick and must not throw or show UI.
            .OnBeforeUninstallFastCallback(_ => ShellEnvironment.CleanUpForUninstall())
            .Run();
    }

    /// <summary>
    /// The installed layout is <c>%LocalAppData%\Cypher\current\Cypher.exe</c> with Update.exe one
    /// level up; the same test Velopack's own locator starts with.
    /// </summary>
    private static bool IsVelopackInstall()
    {
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        return exeDir != null && File.Exists(Path.Combine(exeDir, "..", "Update.exe"));
    }
}
