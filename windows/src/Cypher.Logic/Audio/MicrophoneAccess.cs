namespace Cypher.Logic.Audio;

/// <summary>
/// Whether Windows privacy settings keep the microphone from Cypher. The Mac asks for permission
/// once; Windows has three switches instead, and a blocked desktop app is not always told: it may
/// get an access error when it opens the device, or it may get a stream of silence.
/// </summary>
public static class MicrophoneAccess
{
    /// <summary>The Settings page with the switches, opened when the microphone is blocked.</summary>
    public const string SettingsUri = "ms-settings:privacy-microphone";

    /// <summary>
    /// Silence of exactly zero for this long, with no other sample in the take, counts as blocked.
    /// A working microphone always carries some noise. A microphone muted in Windows also sends
    /// true zeros, so the message for this case has to name both causes. As long as the start
    /// gate's wait (Mac: 3 s), so a Bluetooth headset that sends zeros while it switches over is
    /// given the same time as one that sends nothing at all.
    /// </summary>
    public const double ZeroAudioLimit = Cypher.Core.StartGate.Timeout;

    /// <summary>HRESULT E_ACCESSDENIED, what opening the device returns when access is refused.</summary>
    public const int AccessDenied = unchecked((int)0x80070005);

    /// <summary>
    /// Reads the consent store values (the <c>Value</c> strings, "Allow" or "Deny", null when
    /// missing). <paramref name="device"/> is HKLM's switch for the whole machine ("Microphone
    /// access"), <paramref name="user"/> is HKCU's "Let apps access your microphone",
    /// <paramref name="desktopApps"/> is HKCU's NonPackaged key, "Let desktop apps access your
    /// microphone". Any one of them at Deny blocks Cypher; a missing value means the default, allowed.
    /// </summary>
    public static bool IsBlockedBySettings(string? device, string? user, string? desktopApps) =>
        IsDeny(device) || IsDeny(user) || IsDeny(desktopApps);

    private static bool IsDeny(string? value) => string.Equals(value, "Deny", StringComparison.OrdinalIgnoreCase);
}
