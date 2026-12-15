using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cypher.Core;
using Cypher.Logic.Audio;
using Cypher.Logic.Interfaces;
using Microsoft.Win32;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Cypher.Win.Audio;

/// <summary>
/// The microphone through WASAPI in shared mode (exclusive mode would lock other apps out of
/// it). Mac counterpart: <c>AudioRecorder.swift</c>. Every rule about the take (what is kept,
/// dropped, resampled, counted) lives in <see cref="TakeBuffer"/>; this class only moves bytes
/// from NAudio into it and follows devices.
/// </summary>
/// <remarks>
/// Threads. Device work (enumerating, opening, closing) runs on one worker thread of our own, an
/// MTA thread, so the dispatcher never waits for Core Audio and calls keep their order: a start
/// queued after a stop runs only once that take is handed back. NAudio raises DataAvailable on
/// its capture thread; that handler only copies into the take under a short lock and posts events
/// to the dispatcher (never Send/Invoke, which would make the capture thread wait for the UI).
/// Must be constructed on the dispatcher thread: its SynchronizationContext carries the events.
/// </remarks>
public sealed class WinRecorder : IRecorder, IDisposable
{
    /// <summary>WASAPI buffer length. NAudio reads it in about half-buffer packets, so the meter gets audio every 10 ms or so.</summary>
    private const int BufferMilliseconds = 20;
    /// <summary>AUDCLNT_E_DEVICE_INVALIDATED: the device was unplugged, disabled or its format changed in Sound settings.</summary>
    private const int DeviceInvalidated = unchecked((int)0x88890004);

    private readonly IClock _clock;
    private readonly SynchronizationContext _ui;
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _worker;

    // Owned by the worker thread.
    private MMDeviceEnumerator? _enumerator;
    private MMDeviceNotificationClient? _notifications;
    private MMDevice? _device;
    private string? _preferredId;
    private WasapiRecorder? _capture;
    private ManualResetEventSlim? _captureStopped;

    // Shared with the capture thread; guarded by _lock.
    private readonly object _lock = new();
    private readonly TakeBuffer _take = new();
    private int _generation;
    private int _session;
    private RecorderTiming _timing = new();
    private byte[] _silence = new byte[8192];

    public event Action<int>? Flowing;
    public event Action<AudioDevice?, IReadOnlyList<AudioDevice>>? DevicesChanged;
    public event Action<int>? Blocked;

    public WinRecorder(IClock clock)
    {
        _clock = clock;
        _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("Create the recorder on the dispatcher thread.");
        _worker = new Thread(Work) { IsBackground = true, Name = "Cypher audio" };
        // MTA: Core Audio objects created here are then usable from this thread without marshaling.
        _worker.SetApartmentState(ApartmentState.MTA);
        _worker.Start();
    }

    private void Work()
    {
        foreach (var action in _queue.GetConsumingEnumerable())
        {
            try { action(); }
            catch (Exception e) { Trace.WriteLine($"Cypher audio: {e}"); }
        }
    }

    private void Enqueue(Action action) => _queue.Add(action);

    private void Post(Action action) => _ui.Post(_ => action(), null);

    public void Select(string? preferredId) => Enqueue(() =>
    {
        _preferredId = preferredId;
        Listen();
        Reconfigure(force: true);
    });

    public Task StartAsync(int session)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            double called = _clock.Now;
            try
            {
                Listen();
                if (_device is null) Reconfigure(force: true);
            }
            catch (Exception e)
            {
                // Core Audio refused even the device list; the take cannot start.
                done.SetException(e);
                return;
            }
            if (_device is not { } device)
            {
                done.SetException(new InvalidOperationException("No microphone is available."));
                return;
            }
            lock (_lock)
            {
                _session = session;
                _timing = new RecorderTiming { Device = device.FriendlyName, StartCalled = called };
            }
            try
            {
                var format = Open(device);
                lock (_lock)
                {
                    _take.Begin(format);
                    _timing = _timing with { SampleRate = format.SampleRate, StartReturned = _clock.Now };
                }
                done.SetResult();
            }
            catch (Exception e)
            {
                Close();
                lock (_lock) _timing = _timing with { StartReturned = _clock.Now, StartError = e.HResult };
                done.SetException(e.HResult == MicrophoneAccess.AccessDenied
                    ? new MicrophoneBlockedException("Windows privacy settings block the microphone.")
                    : e);
            }
        });
        return done.Task;
    }

    public Task<(Recording Recording, RecorderTiming Timing)> StopAsync()
    {
        var done = new TaskCompletionSource<(Recording, RecorderTiming)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            // Sleeping on the worker (not a timer) keeps the order: a new key press queued
            // meanwhile starts only after this take is handed back.
            Thread.Sleep(TimeSpan.FromSeconds(TakeBuffer.Tail));
            // The worker loop swallows exceptions to keep running, so the task is settled here
            // in every path; otherwise the controller would wait on it forever.
            try
            {
                var (take, timing) = Finish();
                var samples = take.Samples;
                done.SetResult((new Recording(samples, TimeSpan.FromSeconds(samples.Length / 16000.0), TimeSpan.FromSeconds(take.VoicedSeconds)), timing));
            }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    public Task<RecorderTiming> CancelAsync()
    {
        var done = new TaskCompletionSource<RecorderTiming>(TaskCreationOptions.RunContinuationsAsynchronously);
        Enqueue(() =>
        {
            try { done.SetResult(Finish().Timing); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    public (float[] Samples, double SampleRate)? TakeNewAudio()
    {
        lock (_lock) return _take.TakeNewAudio();
    }

    public float[] SamplesSince(int session, int start)
    {
        // The session check keeps a new take's preview from reading the tail of the take before it.
        // Same lock as the capture thread's Receive, so a packet is never half written here. In
        // StartAsync the new session is set before the device opens and Begin empties the take;
        // in between the buffer still holds the finished take, but it is inactive (Finish), so
        // this returns nothing rather than that take's samples.
        lock (_lock) return _session == session ? _take.SamplesSince(start) : [];
    }

    public bool IsBlockedBySettings => ReadPrivacy().Blocked;

    public void OpenPrivacySettings() =>
        Process.Start(new ProcessStartInfo(MicrophoneAccess.SettingsUri) { UseShellExecute = true });

    /// <summary>
    /// The three consent store values for the microphone. Packaged apps get a per-app key; a
    /// desktop app like Cypher is governed by NonPackaged under the user's key.
    /// </summary>
    internal static (string? Device, string? User, string? DesktopApps, bool Blocked) ReadPrivacy()
    {
        const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
        static string? Read(RegistryKey root, string path)
        {
            using var k = root.OpenSubKey(path);
            return k?.GetValue("Value") as string;
        }
        var device = Read(Registry.LocalMachine, key);
        var user = Read(Registry.CurrentUser, key);
        var desktop = Read(Registry.CurrentUser, key + @"\NonPackaged");
        return (device, user, desktop, MicrophoneAccess.IsBlockedBySettings(device, user, desktop));
    }

    // MARK: Worker thread

    private (TakeBuffer.Finished Take, RecorderTiming Timing) Finish()
    {
        Close();
        lock (_lock)
        {
            var take = _take.Finish();
            _timing = _timing with
            {
                Stopped = _clock.Now,
                FirstBuffer = _take.FirstBuffer,
                Flowing = _take.Flowing,
                FirstVoice = _take.FirstVoice,
                DeviceChanges = _take.DeviceChanges,
                LevelP50 = take.LevelP50,
                LevelP95 = take.LevelP95,
            };
            return (take, _timing);
        }
    }

    /// <summary>Opens and starts a shared-mode capture on <paramref name="device"/> in its own mix format.</summary>
    private MixFormat Open(MMDevice device)
    {
        // The device's own mix format: Windows then inserts no converter and changes nothing for
        // other apps; Logic does the downmix and resampling.
        WaveFormat mix;
        using (var client = device.CreateAudioClient()) mix = client.MixFormat;
        var format = ToMixFormat(mix);
        var capture = new WasapiRecorderBuilder().WithDevice(device).WithSharedMode().WithEventSync()
            .WithBufferLength(BufferMilliseconds).WithFormat(mix).Build();
        int generation;
        lock (_lock) generation = ++_generation;
        var stopped = new ManualResetEventSlim();
        capture.DataAvailable += (buffer, flags, _, _) => Receive(generation, buffer, flags);
        capture.RecordingStopped += (_, e) =>
        {
            stopped.Set();
            // Our own stop has no exception. Anything else (device invalidated, a driver error)
            // reopens and keeps the audio captured so far.
            if (e.Exception is not null) Enqueue(() => Lost(generation, e.Exception));
        };
        _capture = capture;
        _captureStopped = stopped;
        capture.StartRecording();
        return format;
    }

    private void Close()
    {
        if (_capture is not { } capture) return;
        // Stop first and wait for the last packets, so the tail is kept. Only then does the
        // generation move on: packets that arrive while the capture drains still belong to this
        // take, and anything after this line (a late packet, the stop event) is ignored.
        capture.StopRecording();
        _captureStopped?.Wait(TimeSpan.FromMilliseconds(300));
        lock (_lock) _generation++;
        capture.Dispose();
        _capture = null;
        _captureStopped = null;
    }

    /// <summary>
    /// Capture thread: one packet into the take. A packet flagged Silent must be read as silence
    /// whatever its bytes hold (WASAPI does not promise to zero it), so zeros go in instead.
    /// </summary>
    private void Receive(int generation, ReadOnlySpan<byte> data, AudioClientBufferFlags flags)
    {
        TakeBuffer.Received result;
        int session;
        lock (_lock)
        {
            if (generation != _generation) return;
            if ((flags & AudioClientBufferFlags.Silent) != 0)
            {
                if (_silence.Length < data.Length) _silence = new byte[data.Length];
                data = _silence.AsSpan(0, data.Length);
            }
            result = _take.Receive(data, _clock.Now);
            session = _session;
        }
        if (result.Flowing) Post(() => Flowing?.Invoke(session));
        if (result.Blocked) Post(() => Blocked?.Invoke(session));
    }

    private void Lost(int generation, Exception error)
    {
        lock (_lock) if (generation != _generation) return;
        Trace.WriteLine($"Cypher audio: capture stopped ({(error.HResult == DeviceInvalidated ? "device invalidated" : error.Message)}), reopening");
        Reconfigure(force: true);
    }

    /// <summary>Starts following device changes (once). Handlers only queue work: Core Audio forbids blocking in them.</summary>
    private void Listen()
    {
        if (_enumerator is not null) return;
        _enumerator = new MMDeviceEnumerator();
        _notifications = _enumerator.CreateNotificationClient();
        _notifications.DeviceAdded += (_, _) => Enqueue(() => Reconfigure());
        _notifications.DeviceRemoved += (_, _) => Enqueue(() => Reconfigure());
        _notifications.DeviceStateChanged += (_, _) => Enqueue(() => Reconfigure());
        _notifications.DefaultDeviceChanged += (_, e) =>
        {
            if (e.Flow == DataFlow.Capture && e.Role == Role.Console) Enqueue(() => Reconfigure());
        };
    }

    /// <summary>
    /// Re-picks the device after a change. A take in progress continues on the new device; what
    /// was captured so far is kept (the Mac's <c>reconfigure</c>).
    /// </summary>
    private void Reconfigure(bool force = false)
    {
        // Every MMDevice is a fresh COM wrapper (NAudio 3.3: "call Dispose when finished"), and
        // this runs on every device change, so all but the one kept as _device are released here.
        List<MMDevice> inputs;
        using (var collection = _enumerator!.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            inputs = collection.ToList();
        string? defaultId = null;
        if (_enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var standard))
            using (standard) defaultId = standard.ID;
        var want = MicrophonePolicy.Choose(_preferredId, inputs.Select(d => d.ID).ToList(), defaultId);
        var list = inputs.Select(d => new AudioDevice(d.ID, d.FriendlyName)).ToList();
        bool running = _capture is not null;
        if (!force && want is not null && want == _device?.ID)
        {
            foreach (var d in inputs) d.Dispose();
            Raise(list);
            return;
        }
        if (running) Close();
        // The capture that used the old wrapper is closed (or never ran), so it can go.
        var old = _device;
        _device = inputs.FirstOrDefault(d => d.ID == want);
        foreach (var d in inputs)
            if (!ReferenceEquals(d, _device)) d.Dispose();
        old?.Dispose();
        Raise(list);
        if (!running || _device is not { } device) return;
        try
        {
            var format = Open(device);
            lock (_lock)
            {
                _take.ChangeDevice(format);
                _timing = _timing with { Device = _timing.Device + " then " + device.FriendlyName };
            }
        }
        catch (Exception e)
        {
            // The take keeps what it has; the stop still hands it back.
            Close();
            Trace.WriteLine($"Cypher audio: reopen failed: {e.Message}");
        }
    }

    private void Raise(List<AudioDevice> list)
    {
        var current = _device is null ? null : new AudioDevice(_device.ID, _device.FriendlyName);
        Post(() => DevicesChanged?.Invoke(current, list));
    }

    internal static MixFormat ToMixFormat(WaveFormat format)
    {
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
            || (format is WaveFormatExtensible ext && ext.SubFormat == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        var encoding = isFloat ? SampleEncoding.Float32 : format.BitsPerSample switch
        {
            16 => SampleEncoding.Pcm16,
            24 => SampleEncoding.Pcm24,
            32 => SampleEncoding.Pcm32,
            _ => throw new NotSupportedException($"Unsupported microphone format: {format}"),
        };
        return new MixFormat(format.SampleRate, format.Channels, encoding);
    }

    public void Dispose()
    {
        _queue.Add(() => { Close(); _device?.Dispose(); _device = null; _notifications?.Dispose(); _enumerator?.Dispose(); });
        _queue.CompleteAdding();
    }
}
