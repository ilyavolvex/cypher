using System;
using System.Net.NetworkInformation;
using System.Threading;
using Cypher.App;
using Cypher.Win.Input;
using Microsoft.Win32;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.Accessibility;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Cypher.Win.Shell;

/// <summary>
/// What Windows tells the app outside a dictation, posted to the dispatcher: key downs (from the
/// hold key's hook), mouse button downs and foreground switches (for the paste memory, as the
/// Mac's global monitors), the network (the Mac's NWPathMonitor) and a second launch.
/// </summary>
internal sealed class WinSystemEvents : ISystemEvents
{
    private readonly SynchronizationContext _ui;
    private readonly ActivityWatch _watch;

    public WinSystemEvents(HotkeySource hotkeys, SingleInstance? instance)
    {
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create on the dispatcher thread.");
        hotkeys.KeyDownSeen += (vk, ours) => KeyDown?.Invoke(vk, ours);
        if (instance is not null) instance.SecondLaunch += () => SecondLaunch?.Invoke();
        _watch = new ActivityWatch(() => _ui.Post(_ => Click?.Invoke(), null), () => _ui.Post(_ => AppSwitch?.Invoke(), null));
    }

    public event Action<int, bool>? KeyDown;
    public event Action? Click;
    public event Action? AppSwitch;
    public event Action<bool>? ConnectionChanged;
    public event Action? SecondLaunch;

    /// <summary>
    /// No usable network interface (loopback and tunnels do not count). Only matters after a
    /// failed download, which then waits and starts again when this turns false.
    /// </summary>
    public bool IsOffline => !NetworkInterface.GetIsNetworkAvailable();

    public void Start()
    {
        // Raised on a thread-pool thread.
        NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _watch.Start();
    }

    public void Stop()
    {
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _watch.Stop();
    }

    private void OnNetworkChanged(object? sender, NetworkAvailabilityEventArgs e) =>
        _ui.Post(_ => ConnectionChanged?.Invoke(!e.IsAvailable), null);

    /// <summary>Windows may drop a low-level hook around sleep, as with the keyboard hook; a fresh one after resume.</summary>
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) _watch.Reinstall();
    }
}

/// <summary>
/// A <c>WH_MOUSE_LL</c> hook that only notes "a button went down", and a
/// <c>SetWinEventHook(EVENT_SYSTEM_FOREGROUND)</c> for app switches, both on one thread of their
/// own with a message loop (both deliver through the installing thread's loop). Nothing here
/// reads where a click went or which app came forward: the Joiner only needs to know that the
/// cursor may have moved since the last paste.
/// </summary>
internal sealed class ActivityWatch
{
    private const uint WmReinstall = PInvoke.WM_APP + 1;
    private const uint WmLButtonDown = 0x0201, WmRButtonDown = 0x0204;
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventOutOfContext = 0x0000;

    private readonly Action _click, _switch;
    // Kept in fields: native code holds only function pointers to these delegates.
    private readonly HOOKPROC _mouseProc;
    private readonly WINEVENTPROC _foregroundProc;
    private Thread? _thread;
    private uint _threadId;

    public ActivityWatch(Action click, Action appSwitch)
    {
        _click = click;
        _switch = appSwitch;
        _mouseProc = MouseCallback;
        _foregroundProc = ForegroundCallback;
    }

    public void Start()
    {
        if (_thread is not null) return;
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(ready)) { IsBackground = true, Name = "Cypher activity watch" };
        _thread.Start();
        ready.Wait();
    }

    public void Stop()
    {
        if (_thread is null) return;
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
        _thread.Join();
        _thread = null;
    }

    public void Reinstall()
    {
        if (_thread is not null) PInvoke.PostThreadMessage(_threadId, WmReinstall, default, default);
    }

    private void Run(ManualResetEventSlim ready)
    {
        _threadId = PInvoke.GetCurrentThreadId();
        // The thread's message queue must exist before Stop can post WM_QUIT to it.
        PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
        var mouse = InstallMouse();
        // Out of context: the callback runs here, through this loop, never inside another process.
        // Cypher's own windows count too, as the Mac's activation notification counts its own.
        var foreground = PInvoke.SetWinEventHook(EventSystemForeground, EventSystemForeground, null, _foregroundProc, 0, 0, WineventOutOfContext);
        ready.Set();
        while (PInvoke.GetMessage(out var msg, HWND.Null, 0, 0) > 0)
        {
            if (msg.message == WmReinstall)
            {
                mouse.Dispose();
                mouse = InstallMouse();
            }
        }
        mouse.Dispose();
        foreground.Dispose();
    }

    /// <summary>A refused hook (an invalid handle) only costs the click signal; the paste memory then hears keys and switches.</summary>
    private UnhookWindowsHookExSafeHandle InstallMouse()
    {
        using var module = PInvoke.GetModuleHandle((string?)null);
        return PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, _mouseProc, module, 0);
    }

    /// <summary>LowLevelMouseProc. Runs for every mouse move on the system, so it only compares and posts.</summary>
    private LRESULT MouseCallback(int code, WPARAM wParam, LPARAM lParam)
    {
        // Native callbacks: an exception must never unwind into Windows' code. A failure only
        // loses this one click signal; the event always goes on.
        try
        {
            if (code >= 0 && (wParam.Value == WmLButtonDown || wParam.Value == WmRButtonDown)) _click();
        }
        catch (Exception e) { ThreadPool.QueueUserWorkItem(_ => Program.Crash(e, fatal: false)); }
        return PInvoke.CallNextHookEx(null, code, wParam, lParam);
    }

    private void ForegroundCallback(HWINEVENTHOOK hook, uint @event, HWND hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try { _switch(); }
        catch (Exception e) { ThreadPool.QueueUserWorkItem(_ => Program.Crash(e, fatal: false)); }
    }
}
