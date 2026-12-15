using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.Security;
using global::Windows.Win32.System.Threading;

namespace Cypher.Win.Input;

/// <summary>
/// Whether the window in front runs elevated. Windows drops synthetic keys sent into a higher
/// integrity window without an error (UIPI), so the paste slice leaves the text on the clipboard
/// instead, and the hold poll does not trust GetAsyncKeyState there.
/// </summary>
internal static class Elevation
{
    /// <summary>
    /// True when the foreground process is elevated, and also when it cannot be checked (no
    /// foreground window, a process we may not open): a paste there would be lost the same way.
    /// </summary>
    public static unsafe bool IsForegroundElevated()
    {
        // GetForegroundWindow: null while focus is changing or the secure desktop is up.
        var window = PInvoke.GetForegroundWindow();
        if (window.IsNull) return true;
        uint pid;
        // GetWindowThreadProcessId: the return value is the thread id; the process id comes out
        // through the pointer. 0 means the window was already gone.
        if (PInvoke.GetWindowThreadProcessId(window, &pid) == 0) return true;
        // OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION): the one right a medium integrity
        // process is granted on an elevated one, so a failure here means protected or gone.
        using var process = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsInvalid) return true;
        // OpenProcessToken: TOKEN_QUERY is enough for TokenElevation.
        if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out var token)) return true;
        using (token)
        {
            // GetTokenInformation(TokenElevation): TokenIsElevated is nonzero for an elevated
            // token. A filtered admin token (UAC on, not elevated) reads 0, which is what we want.
            TOKEN_ELEVATION elevation;
            if (!PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, &elevation, (uint)sizeof(TOKEN_ELEVATION), out _))
                return true;
            return elevation.TokenIsElevated != 0;
        }
    }
}
