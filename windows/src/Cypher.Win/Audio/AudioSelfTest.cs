using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cypher.Logic.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Cypher.Win.Audio;

/// <summary>The audio part of <c>Cypher.exe --self-test</c>.</summary>
public static class AudioSelfTest
{
    /// <summary>
    /// Privacy switches, every capture device with its mix format, two seconds from the default
    /// microphone through the same take buffer the app uses (peak level and the rate it ran at),
    /// and one click through the sound output. Blocks for about two and a half seconds; run it off
    /// the dispatcher thread.
    /// </summary>
    public static IReadOnlyList<string> Run()
    {
        var lines = new List<string>();
        var privacy = WinRecorder.ReadPrivacy();
        lines.Add($"Microphone privacy: device {privacy.Device ?? "(not set)"}, apps {privacy.User ?? "(not set)"}, desktop apps {privacy.DesktopApps ?? "(not set)"} -> {(privacy.Blocked ? "BLOCKED" : "allowed")}");

        using var enumerator = new MMDeviceEnumerator();
        var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList();
        lines.Add($"Capture devices: {devices.Count}");
        foreach (var device in devices)
        {
            string format;
            try
            {
                using var client = device.CreateAudioClient();
                format = WinRecorder.ToMixFormat(client.MixFormat).ToString();
            }
            catch (Exception e) { format = $"mix format unreadable ({e.Message})"; }
            lines.Add($"  {device.FriendlyName}: {format}");
        }

        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Capture, Role.Console, out var standard))
            lines.Add("Default microphone: none");
        else
            lines.Add(Capture(standard));

        lines.Add(new WinSounds().Probe());
        return lines;
    }

    private static string Capture(MMDevice device)
    {
        try
        {
            var take = new TakeBuffer();
            WaveFormat mix;
            using (var client = device.CreateAudioClient()) mix = client.MixFormat;
            var format = WinRecorder.ToMixFormat(mix);
            using var capture = new WasapiRecorderBuilder().WithDevice(device).WithSharedMode().WithBufferLength(20).WithFormat(mix).Build();
            float peak = 0;
            bool blocked = false;
            var gate = new object();
            take.Begin(format);
            capture.DataAvailable += (buffer, flags, _, _) =>
            {
                lock (gate)
                {
                    var data = (flags & AudioClientBufferFlags.Silent) != 0 ? new byte[buffer.Length] : buffer;
                    blocked |= take.Receive(data, 0).Blocked;
                    if (take.TakeNewAudio() is { } fresh) peak = Math.Max(peak, fresh.Samples.Max(Math.Abs));
                }
            };
            capture.StartRecording();
            Thread.Sleep(2000);
            capture.StopRecording();
            Thread.Sleep(100);
            TakeBuffer.Finished done;
            lock (gate) done = take.Finish();
            string level = peak > 0 ? $"{20 * Math.Log10(peak):0.0} dBFS" : "pure zeros";
            return $"Default microphone {device.FriendlyName}: 2 s at {format.SampleRate} Hz, {done.Samples.Length} samples at 16 kHz, peak {level}{(blocked ? " (counts as BLOCKED or muted)" : "")}";
        }
        catch (Exception e)
        {
            string why = e.HResult == MicrophoneAccess.AccessDenied ? "access denied by privacy settings" : e.Message;
            return $"Default microphone {device.FriendlyName}: capture FAILED ({why}, 0x{e.HResult:X8})";
        }
    }
}
