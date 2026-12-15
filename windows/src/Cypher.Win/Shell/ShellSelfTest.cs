using System;
using System.Collections.Generic;
using System.IO;
using Cypher.Logic.Shell;
using Microsoft.Win32;
using global::Windows.Win32;
using Forms = System.Windows.Forms;

namespace Cypher.Win.Shell;

/// <summary>The shell part of <c>Cypher.exe --self-test</c>. Run it after the tray and the single instance claim exist.</summary>
public static class ShellSelfTest
{
    public static IReadOnlyList<string> Run()
    {
        var lines = new List<string>();

        var tray = TrayIcon.Current;
        lines.Add(tray == null
            ? "Tray icon: NOT created"
            : $"Tray icon: {(tray.Visible ? "added" : "NOT visible")}, showing {tray.IconName}, small icon size {Forms.SystemInformation.SmallIconSize.Width} px");
        lines.Add($"Tray icon pinned to the taskbar (not in the overflow): {Promoted()}");

        var theme = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")?.GetValue("SystemUsesLightTheme");
        lines.Add($"Taskbar theme: {(TrayIconChoice.IsLightTaskbar(theme) ? "light" : "dark")} (SystemUsesLightTheme = {theme ?? "missing"})");

        var registry = new StartupRegistry();
        var run = registry.ReadRun(LoginItem.ValueName);
        var approved = registry.ReadApproved(LoginItem.ValueName);
        lines.Add($"Start at login: {LoginItem.Read(registry)}; Run = {run ?? "none"}; StartupApproved = {(approved == null ? "none" : Convert.ToHexString(approved))}");
        var target = LoginItem.TargetOf(run);
        if (target != null) lines.Add($"Start at login target exists: {(File.Exists(target) ? "yes" : "NO")}");
        lines.Add($"Launch path that would be registered: {ShellEnvironment.LaunchPath}");

        lines.Add($"AppUserModelID of this process: {CurrentAppUserModelId()}");

        var data = ShellEnvironment.Data;
        lines.Add($"Data folder (roaming) writable: {Writable(data.RoamingFolder)}");
        lines.Add($"Data folder (local) writable: {Writable(data.LocalFolder)}");

        var instance = SingleInstance.Current;
        lines.Add(instance == null ? "Single instance: NOT claimed" : $"Single instance: held ({instance.MutexName})");
        return lines;
    }

    /// <summary>Writes and removes a small file of its own, the way the app writes settings.</summary>
    private static string Writable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Join(folder, $"self-test-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return $"yes ({folder})";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"NO ({folder}: {e.Message})";
        }
    }

    /// <summary>
    /// Windows 11 keeps one subkey per tray icon under HKCU\Control Panel\NotifyIconSettings, with
    /// ExecutablePath and IsPromoted (1: shown on the taskbar). Not documented by Microsoft, so
    /// this line is information, never a failure.
    /// </summary>
    private static string Promoted()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
        if (root == null) return "unknown (no NotifyIconSettings key; Windows 10?)";
        foreach (var id in root.GetSubKeyNames())
        {
            using var key = root.OpenSubKey(id);
            if (key?.GetValue("ExecutablePath") is string path && string.Equals(path, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
                return key.GetValue("IsPromoted") is int p ? (p == 1 ? "yes" : "no") : "no (never promoted)";
        }
        return "unknown (no entry for this exe yet)";
    }

    private static unsafe string CurrentAppUserModelId()
    {
        var hr = PInvoke.GetCurrentProcessExplicitAppUserModelID(out var id);
        if (hr.Failed) return "none set";
        try { return id.ToString(); }
        finally { PInvoke.CoTaskMemFree(id.Value); }
    }
}
