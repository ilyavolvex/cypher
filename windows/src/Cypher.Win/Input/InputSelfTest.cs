using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Cypher.Logic.Input;

namespace Cypher.Win.Input;

/// <summary>The keyboard part of <c>Cypher.exe --self-test</c>.</summary>
public static class InputSelfTest
{
    /// <summary>
    /// Installs a hook of its own, sends one F24 marked as ours, and reports whether the hook saw
    /// it and how fast; then the elevation of the window in front. F24 is on almost no keyboard
    /// and the test hook swallows it, so no app reacts.
    /// </summary>
    public static IReadOnlyList<string> Run()
    {
        var lines = new List<string>();
        var clock = new Stopwatch();
        using var seen = new ManualResetEventSlim();
        var hook = new KeyboardHook(e =>
        {
            var mine = e.IsOurs && e.Key == Vk.F24;
            if (mine && !e.IsUp)
            {
                clock.Stop();
                seen.Set();
            }
            return new HookVerdict(Swallow: mine, MaskMenu: false);
        });

        if (!hook.Start())
        {
            lines.Add("Keyboard hook: NOT installed (SetWindowsHookEx refused)");
        }
        else
        {
            lines.Add("Keyboard hook: installed");
            clock.Start();
            KeyboardHook.SendKey(Vk.F24);
            lines.Add(seen.Wait(1000)
                ? $"Injected F24 seen through the hook: yes, {clock.Elapsed.TotalMilliseconds:0.0} ms"
                : "Injected F24 seen through the hook: NO, not within 1000 ms");
            hook.Stop();
        }
        lines.Add($"Foreground window elevated (or not checkable): {(Elevation.IsForegroundElevated() ? "yes" : "no")}");
        return lines;
    }
}
