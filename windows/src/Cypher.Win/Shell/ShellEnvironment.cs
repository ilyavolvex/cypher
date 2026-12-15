using System;
using System.IO;
using Cypher.Logic.Shell;
using Microsoft.Win32;
using global::Windows.Win32;

namespace Cypher.Win.Shell;

/// <summary>Data folders, start at login and the app's identity, as the composition root uses them.</summary>
public static class ShellEnvironment
{
    public static DataLocations Data { get; } = DataLocations.For(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    /// <summary>What the Run entry should start: this exe (installed: <c>current\Cypher.exe</c>, see <see cref="LoginItem.LaunchPath"/>).</summary>
    public static string LaunchPath => LoginItem.LaunchPath(Environment.ProcessPath!, File.Exists);

    public static LoginState LoginState => LoginItem.Read(new StartupRegistry());

    /// <summary>The "Open at login" switch.</summary>
    public static void SetOpenAtLogin(bool on) => LoginItem.Set(new StartupRegistry(), on, LaunchPath);

    /// <summary>Call once at launch: points an existing entry back at this copy when it moved.</summary>
    public static bool HealLoginItem() => LoginItem.Heal(new StartupRegistry(), LaunchPath, File.Exists);

    /// <summary>For Velopack's uninstall hook: removes the model folder, timing log and Run entry.</summary>
    public static void CleanUpForUninstall() => UninstallCleanup.Run(Data, new StartupRegistry());

    /// <summary>
    /// Sets the process AppUserModelID. Call before the first window, so the taskbar groups it with
    /// the Start menu shortcut (which Velopack stamps with the same ID when packed with --aumid).
    /// </summary>
    public static void ApplyAppUserModelId() => PInvoke.SetCurrentProcessExplicitAppUserModelID(AppIdentity.AppUserModelId).ThrowOnFailure();
}

/// <summary>HKCU Run and StartupApproved\Run. Per user, so no admin rights are involved.</summary>
public sealed class StartupRegistry : IStartupRegistry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public string? ReadRun(string name) => Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue(name) as string;

    public void WriteRun(string name, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(name, command, RegistryValueKind.String);
    }

    public void DeleteRun(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public byte[]? ReadApproved(string name) => Registry.CurrentUser.OpenSubKey(ApprovedKey)?.GetValue(name) as byte[];

    public void WriteApproved(string name, byte[] data)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ApprovedKey);
        key.SetValue(name, data, RegistryValueKind.Binary);
    }
}
