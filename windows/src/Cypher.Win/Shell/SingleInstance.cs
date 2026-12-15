using System;
using System.Security.Principal;
using System.Threading;
using System.Windows.Threading;
using Cypher.Logic.Shell;

namespace Cypher.Win.Shell;

/// <summary>
/// One Cypher per user session. A second launch (Start menu, the exe again) sets an event the
/// first one waits on, then exits; the first opens setup or Settings (<see cref="TrayMenu.OnSecondLaunch"/>).
/// </summary>
/// <remarks>
/// Both objects are made with <see cref="NamedWaitHandleOptions"/> current user and current
/// session only (new in .NET 10): they live in the session namespace, and the runtime checks the
/// owner when opening, so another account's object of the same name is never used. The names
/// also carry the user's SID (<see cref="AppIdentity.InstanceMutexName"/>). The mutex is never
/// acquired: whether this process created it is the whole answer, which avoids mutex thread
/// affinity and abandoned-mutex states.
/// </remarks>
public sealed class SingleInstance : IDisposable
{
    private static readonly NamedWaitHandleOptions Scope = new() { CurrentUserOnly = true, CurrentSessionOnly = true };

    /// <summary>The claim held by this process, for the self-test.</summary>
    public static SingleInstance? Current { get; private set; }

    /// <summary>Another launch asked for a window. Raised on the thread that called <see cref="Claim"/>.</summary>
    public event Action? SecondLaunch;

    public string MutexName { get; }

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _signal;
    private readonly RegisteredWaitHandle _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle signal, string mutexName, Dispatcher dispatcher)
    {
        _mutex = mutex;
        _signal = signal;
        MutexName = mutexName;
        _wait = ThreadPool.RegisterWaitForSingleObject(signal,
            (_, _) => dispatcher.BeginInvoke(() => SecondLaunch?.Invoke()), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>
    /// Returns the claim when this is the first Cypher of this user in this session. Otherwise
    /// signals the running one and returns null; the caller then exits without showing anything.
    /// </summary>
    public static SingleInstance? Claim()
    {
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        // The event first: if the first instance is still starting, an auto-reset event that is
        // already set stays set until it starts waiting, so the request is not lost.
        var signal = new EventWaitHandle(false, EventResetMode.AutoReset, AppIdentity.InstanceSignalName(sid), Scope, out _);
        var name = AppIdentity.InstanceMutexName(sid);
        var mutex = new Mutex(false, name, Scope, out var createdNew);
        if (!createdNew)
        {
            signal.Set();
            signal.Dispose();
            mutex.Dispose();
            return null;
        }
        return Current = new SingleInstance(mutex, signal, name, Dispatcher.CurrentDispatcher);
    }

    public void Dispose()
    {
        _wait.Unregister(null);
        _signal.Dispose();
        _mutex.Dispose();
        if (Current == this) Current = null;
    }
}
