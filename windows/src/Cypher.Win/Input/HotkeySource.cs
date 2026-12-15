using System;
using System.Threading;
using Cypher.Logic.Input;
using Cypher.Logic.Interfaces;
using Microsoft.Win32;
using global::Windows.Win32;
using global::Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Cypher.Win.Input;

/// <summary>
/// The hold key on Windows: <see cref="KeyboardHook"/> feeds <see cref="HotkeyMatcher"/>, and
/// what comes out is posted to the controller's thread. Also the capture side of the shortcut
/// recorder, which reads the same hook so Left and Right Ctrl stay distinct (WPF key events
/// cannot tell them apart reliably). Mac counterpart: <c>HotkeyMonitor</c>.
/// </summary>
/// <remarks>
/// The matcher is touched from three threads (hook, poll timer, controller), always under
/// <see cref="gate"/>. Nothing in the hook thread ever waits on the controller: results are
/// posted to the <see cref="SynchronizationContext"/> captured at construction.
/// </remarks>
internal sealed class HotkeySource : IHotkeySource, IDisposable
{
    /// <summary>Same as the Mac's twice-a-second check.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);
    /// <summary>
    /// An elevated window in front this long during a hold ends the hold: Windows hides the key
    /// state there, so the release cannot be seen, and the take would otherwise run to the length cap.
    /// </summary>
    private const long ElevatedHoldLimitMs = 2000;
    /// <summary>Idle reinstall period of the watchdog: cheap insurance against a hook Windows removed silently.</summary>
    private const long IdleReinstallMs = 5 * 60 * 1000;
    /// <summary>The hold key physically down this long while the hook reports nothing means the hook is gone.</summary>
    private const long SilentHookMs = 1000;
    /// <summary>At most one watchdog reinstall for a silent hook in this period.</summary>
    private const long SilentReinstallGapMs = 10_000;

    private readonly object gate = new();
    private readonly HotkeyMatcher matcher;
    private readonly KeyboardHook hook;
    private readonly SynchronizationContext context;
    private Timer? poll;
    private Action<CaptureOutcome>? onCapture;
    // Poll state. The timer callback never overlaps itself (see Poll), so these need no lock.
    private long elevatedSince, keyDownSince, lastReinstall, lastSilentReinstall;
    private int polling;

    /// <summary>Must be created on the controller's thread (the WPF dispatcher thread).</summary>
    public HotkeySource(Shortcut shortcut)
    {
        context = SynchronizationContext.Current ?? throw new InvalidOperationException("HotkeySource needs the dispatcher thread.");
        matcher = new HotkeyMatcher(shortcut, IsPhysicallyDown);
        hook = new KeyboardHook(OnKey, () => { lock (gate) matcher.ForgetKeys(); });
        Shortcut.LayoutKeyName = LayoutKeyName;
    }

    public event Action<HotkeyEvent>? Event;

    /// <summary>
    /// Every key down the hook sees (side-specific virtual key, and whether Cypher sent it), on
    /// the controller's thread. For <c>PasteMemory.NoteKeyDown</c>, wired by the composition root.
    /// </summary>
    public event Action<int, bool>? KeyDownSeen;

    public Shortcut Shortcut
    {
        get { lock (gate) return matcher.Shortcut; }
        set { lock (gate) matcher.Shortcut = value; }
    }

    public bool IsRunning => hook.IsRunning;

    public bool IsHolding { get { lock (gate) return matcher.IsHolding; } }

    /// <summary>
    /// A hands-free take runs: the matcher reports and swallows Escape with no key held, so
    /// Escape still cancels. The matcher clears it itself on that Escape.
    /// </summary>
    public bool Locked { set { lock (gate) matcher.Locked = value; } }

    public bool IsPaused
    {
        get { lock (gate) return matcher.IsPaused; }
        set { lock (gate) matcher.IsPaused = value; }
    }

    public bool Start()
    {
        if (hook.IsRunning) return true;
        if (!hook.Start()) return false;
        // Windows may drop a low-level hook around sleep; a fresh install after resume is the fix.
        // SystemEvents runs its own hidden window for WM_POWERBROADCAST, which a thread with no
        // window (the hook thread) would never receive.
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        lastReinstall = Environment.TickCount64;
        poll = new Timer(_ => Poll(), null, PollInterval, PollInterval);
        return true;
    }

    public void Stop()
    {
        if (!hook.IsRunning) return;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        poll?.Dispose();
        poll = null;
        hook.Stop();
        bool wasHolding;
        lock (gate)
        {
            wasHolding = matcher.IsHolding;
            matcher.EndHold();
            matcher.ForgetKeys();
        }
        // The interface promises a hold in progress ends with Up, so what was said is transcribed.
        if (wasHolding) Event?.Invoke(HotkeyEvent.Up);
    }

    public void EndHold()
    {
        lock (gate) matcher.EndHold();
    }

    /// <summary>
    /// Starts the shortcut recorder: every key is swallowed until a shortcut is accepted, Escape
    /// cancels, or <see cref="EndShortcutCapture"/>. Because the hook is global, the Settings
    /// window must end the capture when it loses focus (as the Mac recorder does).
    /// <paramref name="onOutcome"/> runs on the controller's thread for each accepted, refused or
    /// cancelled key; after Accepted and Cancelled the capture has already ended.
    /// </summary>
    public void BeginShortcutCapture(Action<CaptureOutcome> onOutcome)
    {
        lock (gate)
        {
            onCapture = onOutcome;
            matcher.BeginCapture();
        }
    }

    public void EndShortcutCapture()
    {
        lock (gate)
        {
            matcher.EndCapture();
            onCapture = null;
        }
    }

    public void Dispose() => Stop();

    /// <summary>On the hook thread. Must stay fast (see <see cref="KeyboardHook"/>).</summary>
    private HookVerdict OnKey(KeyInput e)
    {
        HotkeyMatch match;
        Action<CaptureOutcome>? capture;
        lock (gate)
        {
            match = matcher.Handle(e);
            capture = onCapture;
        }
        if (match.Event is { } ev) context.Post(_ => Event?.Invoke(ev), null);
        if (match.Capture is { } outcome && capture is not null) context.Post(_ => capture(outcome), null);
        // Keys the hook swallows (a normal-key shortcut, its repeats, the Escape that cancels)
        // never reach any app, so they are not "the user typed something" for the paste memory;
        // on the Mac the tap removes them before the global monitor sees them.
        if (!e.IsUp && !match.Swallow)
        {
            var key = e.Key;
            var ours = e.IsOurs;
            context.Post(_ => KeyDownSeen?.Invoke(key, ours), null);
        }
        return new HookVerdict(match.Swallow, match.MaskMenu);
    }

    /// <summary>
    /// The 500 ms poll, on a thread-pool thread. During a hold: a hold whose release was missed
    /// ends as released. Otherwise: the hook watchdog.
    /// </summary>
    private void Poll()
    {
        // A System.Threading.Timer callback can start again while a slow one still runs.
        if (Interlocked.Exchange(ref polling, 1) == 1) return;
        try
        {
            var now = Environment.TickCount64;
            bool holding, capturing;
            Shortcut shortcut;
            lock (gate)
            {
                holding = matcher.IsHolding;
                capturing = matcher.IsCapturing;
                shortcut = matcher.Shortcut;
            }
            if (holding) PollHold(now);
            else
            {
                elevatedSince = 0;
                Watchdog(now, capturing, shortcut);
            }
        }
        finally { Volatile.Write(ref polling, 0); }
    }

    private void PollHold(long now)
    {
        keyDownSince = 0;
        // GetAsyncKeyState reads 0 for every key while an elevated window is in front (UIPI), so
        // the release cannot be checked there. A short visit (a UAC prompt, a glance at an admin
        // window) keeps the hold; after ElevatedHoldLimitMs the hold ends as if released, so the
        // take is transcribed and the paste path reports the elevated window, instead of recording
        // on to the length cap.
        if (Elevation.IsForegroundElevated())
        {
            if (elevatedSince == 0) elevatedSince = now;
            if (now - elevatedSince < ElevatedHoldLimitMs) return;
            elevatedSince = 0;
            bool ended;
            lock (gate)
            {
                ended = matcher.IsHolding;
                if (ended)
                {
                    matcher.EndHold();
                    // The release happens unseen in that window; a key left in the matcher's
                    // "down" set would make the next real press look like a repeat.
                    matcher.ForgetKeys();
                }
            }
            if (ended) context.Post(_ => Event?.Invoke(HotkeyEvent.Up), null);
            return;
        }
        elevatedSince = 0;
        HotkeyEvent? ev;
        lock (gate) ev = matcher.CheckHeldKey();
        if (ev is { } up) context.Post(_ => Event?.Invoke(up), null);
    }

    /// <summary>
    /// Windows removes a low-level hook silently when a callback runs past its timeout, and only a
    /// resume reinstalled it. Outside a hold (and outside the shortcut recorder) the hook is put
    /// back every few minutes, and at once when the hold key has been physically down for over a
    /// second with no event from the hook at all (a live hook sees the press and the key repeats).
    /// A reinstall puts the new hook in before removing the old one, and never runs during a hold,
    /// so a hold is neither dropped nor doubled.
    /// </summary>
    private void Watchdog(long now, bool capturing, Shortcut shortcut)
    {
        if (capturing) return;
        // A swallowed normal key never reaches the system key state, so for such a shortcut a
        // "down" here means the hook did not swallow it, which is the same symptom.
        if (IsPhysicallyDown(shortcut.Key))
        {
            if (keyDownSince == 0) keyDownSince = now;
            else if (now - keyDownSince >= SilentHookMs && now - hook.LastEventTick >= SilentHookMs
                     && now - lastSilentReinstall >= SilentReinstallGapMs)
            {
                lastSilentReinstall = lastReinstall = now;
                hook.Reinstall(forgetKeys: true);
                return;
            }
        }
        else keyDownSince = 0;

        if (keyDownSince == 0 && now - lastReinstall >= IdleReinstallMs)
        {
            lastReinstall = now;
            // The old hook was working (or this changes nothing), so no event was missed and the
            // matcher keeps what it knows.
            hook.Reinstall(forgetKeys: false);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) hook.Reinstall(forgetKeys: true);
    }

    /// <summary>
    /// GetAsyncKeyState: the high bit is the physical state now (the low bit, "pressed since the
    /// last call", is shared with every other caller and useless). Takes left and right virtual
    /// keys. Returns 0 when the desktop is not the active one (lock screen, UAC prompt) or when
    /// UIPI blocks access to the foreground thread.
    /// </summary>
    private static bool IsPhysicallyDown(int vk) => (PInvoke.GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>
    /// MapVirtualKey(MAPVK_VK_TO_CHAR): the unshifted character of a key in the layout of the
    /// calling thread. A dead key (a ´ waiting for its letter) has the top bit set, which is
    /// masked off here. Returns 0 for keys with no character.
    /// </summary>
    private static string? LayoutKeyName(int vk)
    {
        var ch = PInvoke.MapVirtualKey((uint)vk, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_CHAR) & 0x7FFFFFFF;
        return ch == 0 ? null : ((char)ch).ToString();
    }
}
