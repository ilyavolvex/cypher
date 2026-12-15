using global::Windows.Win32;

namespace Cypher.Win;

/// <summary>
/// Stub that proves the CsWin32 source generator ran: <c>PInvoke.GetForegroundWindow</c> exists
/// only because NativeMethods.txt asked for it. Replaced by real callers in Overlay and Context.
/// </summary>
/// <remarks>
/// <c>global::</c> is needed because the <c>Windows/</c> folder gives this project a
/// <c>Cypher.Win.Windows</c> namespace, which would otherwise shadow CsWin32's <c>Windows.Win32</c>.
/// </remarks>
internal static class NativeProbe
{
    public static nint ForegroundWindow() => PInvoke.GetForegroundWindow();
}
