using System.IO;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.System.Threading;

namespace Cypher.Win.Context;

/// <summary>The process that owns the window in front, by file name, for the terminal list and the paste memory.</summary>
internal static unsafe class ForegroundProcess
{
    public const string Unknown = "unknown";

    /// <summary>For example <c>WindowsTerminal</c> or <c>chrome</c>; <see cref="Unknown"/> when it cannot be told.</summary>
    public static string Name()
    {
        var window = PInvoke.GetForegroundWindow();
        if (window == HWND.Null) return Unknown;
        PInvoke.GetWindowThreadProcessId(window, out var pid);
        if (pid == 0) return Unknown;
        // Limited information is granted even for elevated processes, so an admin terminal still
        // gets its name (and with it its paste keys and the no-read rule).
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == HANDLE.Null) return Unknown;
        try
        {
            var buffer = stackalloc char[1024];
            uint size = 1024;
            if (!PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, new PWSTR(buffer), &size)) return Unknown;
            return Path.GetFileNameWithoutExtension(new string(buffer, 0, (int)size));
        }
        finally { PInvoke.CloseHandle(process); }
    }
}
