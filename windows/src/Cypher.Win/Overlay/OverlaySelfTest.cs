using System;
using System.Collections.Generic;
using Cypher.Logic.Overlay;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.Graphics.Gdi;
using global::Windows.Win32.UI.HiDpi;

namespace Cypher.Win.Overlay;

/// <summary>The overlay part of <c>Cypher.exe --self-test</c>.</summary>
public static class OverlaySelfTest
{
    /// <summary>The process's DPI awareness, then every monitor's work area and scale and where the pill would go on it.</summary>
    public static IReadOnlyList<string> Run()
    {
        var lines = new List<string>();
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 14393))
        {
            var awareness = PInvoke.GetAwarenessFromDpiAwarenessContext(PInvoke.GetThreadDpiAwarenessContext());
            // PerMonitorV2 and PerMonitor both report DPI_AWARENESS_PER_MONITOR_AWARE here.
            lines.Add($"DPI awareness: {awareness}");
        }
        else
        {
            lines.Add("DPI awareness: not readable before Windows 10 1607");
        }

        var monitors = new List<HMONITOR>();
        unsafe
        {
            PInvoke.EnumDisplayMonitors(HDC.Null, (RECT?)null, (monitor, _, _, _) =>
            {
                monitors.Add(monitor);
                return true;
            }, default);
        }
        lines.Add($"Monitors: {monitors.Count}");
        foreach (var monitor in monitors)
        {
            var (work, scale) = OverlayNative.Describe(monitor);
            var pill = OverlayPlacement.PillWindow(work, scale);
            lines.Add($"  work area {work.Left},{work.Top} {work.Width}x{work.Height} px at {scale * 100:0} percent -> pill window {pill.Left},{pill.Top} {pill.Width}x{pill.Height} px");
        }
        var (activeWork, activeScale) = OverlayNative.ActiveMonitor();
        lines.Add($"Active monitor (foreground window): work area {activeWork.Left},{activeWork.Top} at {activeScale * 100:0} percent");
        return lines;
    }
}
