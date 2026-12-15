using System;
using Cypher.Logic.Overlay;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.Graphics.Gdi;
using global::Windows.Win32.UI.HiDpi;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Cypher.Win.Overlay;

/// <summary>The Win32 calls the pill and the toast share: window styles, placement, the active monitor.</summary>
internal static class OverlayNative
{
    private static readonly HWND Topmost = new((nint)(-1));

    /// <summary>
    /// The monitor the pill was last placed on. The live text frame goes on the same one, even if
    /// the foreground window moved to another monitor since the take started. Dispatcher thread only.
    /// </summary>
    public static (PixelRect WorkArea, double Scale)? PillMonitor { get; set; }

    /// <summary>
    /// Makes a window an overlay that never takes focus and is not in Alt+Tab or the taskbar.
    /// Called from SourceInitialized, before the window is first shown.
    /// </summary>
    /// <remarks>
    /// WS_EX_NOACTIVATE: a click does not make it the foreground window (it can still be
    /// activated by code, which we never do). WS_EX_TOOLWINDOW: out of Alt+Tab and the taskbar.
    /// WS_EX_TRANSPARENT: on its own this is only a paint-order flag; together with WS_EX_LAYERED
    /// (which WPF sets for AllowsTransparency) it makes the window click-through.
    /// WS_EX_TOPMOST: per the docs, the style is only added or removed through SetWindowPos with
    /// HWND_TOPMOST, so it is applied in <see cref="Place"/>, not here.
    /// SetWindowLong: ex-styles are cached, so the change only takes effect after a SetWindowPos
    /// with SWP_FRAMECHANGED.
    /// </remarks>
    public static void MakeOverlay(nint handle, bool clickThrough)
    {
        var hwnd = new HWND(handle);
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        style |= WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        if (clickThrough) style |= WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        else style &= ~WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)style);
        PInvoke.SetWindowPos(hwnd, HWND.Null, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED);
    }

    /// <summary>
    /// Moves and sizes the window in physical pixels and puts it at the top of the topmost band.
    /// </summary>
    /// <remarks>
    /// Called on every show: another app's topmost window shown later sits above ours, and the
    /// docs name no event for that, so topmost is reasserted each time instead of once.
    /// SWP_NOACTIVATE is required: without it SetWindowPos activates the window.
    /// </remarks>
    public static void Place(nint handle, PixelRect rect) =>
        PInvoke.SetWindowPos(new HWND(handle), Topmost, rect.Left, rect.Top, rect.Width, rect.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);

    /// <summary>
    /// The work area and scale of the monitor the user is looking at: the one holding the
    /// foreground window, or the primary when nothing is in front.
    /// </summary>
    /// <remarks>
    /// MONITOR_DEFAULTTONEAREST: without it a window that touches no monitor (minimised, moved
    /// off screen) gives NULL. rcWork leaves out the taskbar and is in virtual-screen coordinates,
    /// negative on a monitor left of or above the primary. The process is PerMonitorV2 (manifest),
    /// so these are physical pixels.
    /// </remarks>
    public static (PixelRect WorkArea, double Scale) ActiveMonitor()
    {
        var foreground = PInvoke.GetForegroundWindow();
        var monitor = foreground == HWND.Null
            ? PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY)
            : PInvoke.MonitorFromWindow(foreground, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        return Describe(monitor);
    }

    public static (PixelRect WorkArea, double Scale) Describe(HMONITOR monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        PInvoke.GetMonitorInfo(monitor, ref info);
        var r = info.rcWork;
        return (new PixelRect(r.left, r.top, r.right - r.left, r.bottom - r.top), Scale(monitor));
    }

    /// <summary>
    /// Effective DPI of the monitor over 96 (it includes the user's scale setting). GetDpiForMonitor
    /// answers with the real DPI only for a per-monitor aware caller, which this process is; it
    /// needs Windows 8.1; Cypher needs Windows 10 anyway, and anything older gets 1.
    /// </summary>
    private static double Scale(HMONITOR monitor)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10)) return 1;
        return PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out var dpiX, out _).Succeeded ? dpiX / 96.0 : 1;
    }
}
