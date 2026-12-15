namespace Cypher.Logic.Shell;

/// <summary>
/// Where Cypher keeps its files on Windows (Mac: <c>AppInfo.supportDirectory</c> plus the model folder).
/// </summary>
/// <remarks>
/// <para>Roaming <c>%APPDATA%\Cypher</c>: settings.json and dictionary.json. Small, and the user's
/// own choices, so they survive an uninstall the way the Mac keeps Application Support (Velopack's
/// docs name <c>%AppData%\{packId}</c> as the place that survives it).</para>
/// <para>Local <c>%LOCALAPPDATA%\Cypher Data</c>: history.json, the speech model (hundreds of MB,
/// so never roamed) and timing.log. History is every word dictated, so it stays on this PC (a
/// roaming profile would copy it to a server and onto other machines) and goes with an uninstall. Not <c>%LOCALAPPDATA%\Cypher</c>: that is Velopack's install folder, and its
/// Setup.exe, run again over an install (how Cypher upgrades), renames that whole folder aside and
/// deletes it after a successful install (velopack <c>src/bins/src/commands/install.rs</c>), so a
/// model kept inside would be downloaded again on every upgrade. Velopack's uninstaller also removes
/// only that folder, so the uninstall hook removes this one (<see cref="UninstallCleanup"/>).</para>
/// </remarks>
public sealed record DataLocations(string RoamingFolder, string LocalFolder)
{
    public const string RoamingName = "Cypher";
    public const string LocalName = "Cypher Data";

    /// <param name="appData"><c>Environment.SpecialFolder.ApplicationData</c>.</param>
    /// <param name="localAppData"><c>Environment.SpecialFolder.LocalApplicationData</c>.</param>
    public static DataLocations For(string appData, string localAppData) =>
        new(Path.Join(appData, RoamingName), Path.Join(localAppData, LocalName));

    public string Settings => Path.Join(RoamingFolder, "settings.json");
    public string History => Path.Join(LocalFolder, "history.json");
    public string Dictionary => Path.Join(RoamingFolder, "dictionary.json");
    public string Models => Path.Join(LocalFolder, "models");
    public string ModelFolder(string modelName) => Path.Join(Models, modelName);
    public string TimingLog => Path.Join(LocalFolder, "timing.log");
}

/// <summary>
/// What Velopack's uninstall hook does (<c>--veloapp-uninstall</c>, C#
/// <c>OnBeforeUninstallFastCallback</c>; it must show no UI and return quickly, and cannot cancel).
/// Velopack itself removes the install folder, its shortcuts and its uninstall entry; it knows
/// nothing of the data folder (model, history, timing log) or of our Run entry, which would
/// otherwise point at a deleted exe. Settings and dictionary in roaming AppData stay, as on the Mac.
/// </summary>
public static class UninstallCleanup
{
    public static void Run(DataLocations locations, IStartupRegistry registry)
    {
        registry.DeleteRun(LoginItem.ValueName);
        // Each step on its own: an uninstall must finish even when a file is locked (a second
        // copy still running from the portable zip), and the rest should still go.
        try
        {
            if (Directory.Exists(locations.LocalFolder)) Directory.Delete(locations.LocalFolder, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
