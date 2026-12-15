using System;
using System.Runtime.InteropServices;
using System.Threading;
using Cypher.Logic.Input;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.Input.KeyboardAndMouse;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Cypher.Win.Input;

/// <summary>What the hook does with one key event.</summary>
internal readonly record struct HookVerdict(bool Swallow, bool MaskMenu);

/// <summary>
/// A <c>WH_KEYBOARD_LL</c> hook on a thread of its own. It owns no rules: each event goes to
/// <c>onKey</c> (on the hook thread) and the verdict is applied. Mac counterpart: the event tap
/// in <c>HotkeyMonitor.start</c>.
/// </summary>
internal sealed class KeyboardHook
{
    private const uint WmReinstall = PInvoke.WM_APP + 1;
    private const uint WmMaskMenu = PInvoke.WM_APP + 2;

    private readonly Func<KeyInput, HookVerdict> onKey;
    private readonly Action? onReinstalled;
    // Kept in a field: the native side holds only a function pointer to this delegate, and a
    // collected delegate crashes the process at the next key press.
    private readonly HOOKPROC proc;
    private Thread? thread;
    private uint threadId;
    private UnhookWindowsHookExSafeHandle? hook;
    // Environment.TickCount64 of the last event the callback saw; read by the watchdog.
    private long lastEventTick;
    // The last event and how long a repeat of it counts as the same event seen twice (hook thread only).
    private (uint Vk, uint Scan, uint Flags, uint Time, nuint Extra) lastEvent;
    private long dedupeUntil;

    public KeyboardHook(Func<KeyInput, HookVerdict> onKey, Action? onReinstalled = null)
    {
        this.onKey = onKey;
        this.onReinstalled = onReinstalled;
        proc = Callback;
    }

    public bool IsRunning => thread is not null;

    /// <summary>When the callback last ran (Environment.TickCount64), for the watchdog in <see cref="HotkeySource"/>.</summary>
    public long LastEventTick => Interlocked.Read(ref lastEventTick);

    /// <summary>Starts the hook thread and waits until the hook is in place. False when Windows refused it.</summary>
    public bool Start()
    {
        if (thread is not null) return true;
        using var ready = new ManualResetEventSlim();
        var t = new Thread(() => Run(ready)) { IsBackground = true, Name = "Cypher keyboard hook" };
        t.Start();
        ready.Wait();
        if (hook is null || hook.IsInvalid)
        {
            t.Join();
            return false;
        }
        thread = t;
        return true;
    }

    /// <summary>Removes the hook and ends its thread.</summary>
    public void Stop()
    {
        if (thread is null) return;
        // PostThreadMessage: fails if the thread has no message queue yet; Run creates one
        // (PeekMessage) before it signals ready, so by now it exists.
        PInvoke.PostThreadMessage(threadId, PInvoke.WM_QUIT, default, default);
        thread.Join();
        thread = null;
    }

    /// <summary>
    /// Puts a fresh hook in place: after a resume from sleep, and from the watchdog. Windows can
    /// drop a low-level hook without telling anyone (a callback over the timeout), and a fresh
    /// install is the only cure there is. The new hook goes in before the old one comes out, so
    /// no key event falls into a gap between them. <paramref name="forgetKeys"/>: events may have
    /// been missed (the old hook was likely dead), so <c>onReinstalled</c> runs afterwards.
    /// </summary>
    public void Reinstall(bool forgetKeys = true)
    {
        if (thread is not null) PInvoke.PostThreadMessage(threadId, WmReinstall, new WPARAM(forgetKeys ? 1u : 0u), default);
    }

    private void Run(ManualResetEventSlim ready)
    {
        threadId = PInvoke.GetCurrentThreadId();
        // PeekMessage: a thread gets its message queue on its first message call. Without it,
        // PostThreadMessage from Stop would fail with ERROR_INVALID_THREAD_ID.
        PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
        hook = Install();
        var installed = !hook.IsInvalid;
        ready.Set();
        if (!installed) return;

        // GetMessage: the low-level hook is called by Windows through this thread's message
        // loop, so the loop must keep running for every key on the system to go on. Returns 0
        // on WM_QUIT and -1 on an error (an invalid handle), so "> 0" and not "!= 0" ends it.
        while (PInvoke.GetMessage(out var msg, HWND.Null, 0, 0) > 0)
        {
            if (msg.message == WmReinstall)
            {
                var fresh = Install();
                if (fresh.IsInvalid)
                {
                    // Keep the old one: it may still work, and no hook at all certainly does not.
                    fresh.Dispose();
                }
                else
                {
                    // An event already in flight while both were installed could reach the
                    // callback through each of them; for a moment an identical repeat is dropped.
                    dedupeUntil = Environment.TickCount64 + 2000;
                    var old = hook;
                    hook = fresh;
                    old?.Dispose();
                }
                if (msg.wParam.Value != 0) onReinstalled?.Invoke();
            }
            else if (msg.message == WmMaskMenu)
            {
                SendKey(SyntheticInput.MenuMaskKey);
            }
        }
        // UnhookWindowsHookEx (through the safe handle): must be called on any thread, but the
        // hook stays live until then; done here so it is gone before Stop returns.
        hook?.Dispose();
        hook = null;
    }

    private UnhookWindowsHookExSafeHandle Install()
    {
        // SetWindowsHookEx(WH_KEYBOARD_LL): the hook is global without a DLL (dwThreadId 0) and
        // runs in this process on this thread. hMod is our own module; it is not used for
        // low-level hooks but must not be null for some Windows versions. Returns an invalid
        // handle on failure (GetLastError says why).
        using var module = PInvoke.GetModuleHandle((string?)null);
        return PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, proc, module, 0);
    }

    /// <summary>
    /// LowLevelKeyboardProc. Must return fast: past <c>LowLevelHooksTimeout</c> (about 1 s,
    /// capped at 1000 ms since Windows 10 1709) Windows passes the key on and, since Windows 7,
    /// silently removes the hook. So it only runs the matcher (pure, microseconds) and posts work
    /// elsewhere. GetAsyncKeyState read in here still shows the state from before this event.
    /// </summary>
    private unsafe LRESULT Callback(int code, WPARAM wParam, LPARAM lParam)
    {
        // nCode below zero (none defined for this hook today) must be passed on untouched.
        if (code < 0) return PInvoke.CallNextHookEx(null, code, wParam, lParam);
        // This runs inside a native callback: an exception unwinding into Windows' code would
        // take the process down. Any failure lets the key through as if Cypher were not there.
        try
        {
            var info = (KBDLLHOOKSTRUCT*)lParam.Value;
            var now = Environment.TickCount64;
            Interlocked.Exchange(ref lastEventTick, now);
            var seen = (info->vkCode, info->scanCode, (uint)info->flags, info->time, info->dwExtraInfo);
            if (now < dedupeUntil && seen == lastEvent) return PInvoke.CallNextHookEx(null, code, wParam, lParam);
            lastEvent = seen;
            var input = KeyInput.FromHook(info->vkCode, info->scanCode, (uint)info->flags, info->dwExtraInfo, info->time);
            var verdict = onKey(input);
            // SendInput from inside the callback would queue the mask key behind this event anyway;
            // posting it to our own loop keeps the callback short.
            if (verdict.MaskMenu) PInvoke.PostThreadMessage(threadId, WmMaskMenu, default, default);
            // A nonzero return keeps the key from every app; CallNextHookEx lets it through. The
            // hHook argument of CallNextHookEx is ignored since Windows NT.
            if (verdict.Swallow) return new LRESULT(1);
        }
        catch (Exception e)
        {
            // Written off this thread: a disk write here could push the callback past the timeout.
            ThreadPool.QueueUserWorkItem(_ => Program.Crash(e, fatal: false));
        }
        return PInvoke.CallNextHookEx(null, code, wParam, lParam);
    }

    /// <summary>
    /// Sends one key down and up, marked as ours. SendInput returns the number of events
    /// inserted; it is blocked without an error (returns 0 or not) when the window in front is
    /// elevated (UIPI), so a return value is no proof of delivery.
    /// </summary>
    public static void SendKey(int vk)
    {
        Span<INPUT> inputs = stackalloc INPUT[2];
        for (var i = 0; i < 2; i++)
        {
            inputs[i].type = INPUT_TYPE.INPUT_KEYBOARD;
            inputs[i].Anonymous.ki = new KEYBDINPUT
            {
                wVk = (VIRTUAL_KEY)vk,
                dwFlags = i == 0 ? 0 : KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP,
                dwExtraInfo = SyntheticInput.Marker,
            };
        }
        PInvoke.SendInput(inputs, Marshal.SizeOf<INPUT>());
    }
}
