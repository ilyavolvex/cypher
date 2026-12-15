using System;
using System.IO;
using Cypher.Logic.Interfaces;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Cypher.Win.Audio;

/// <summary>
/// The start and stop clicks, one pair for everyone (the Mac's <c>Sounds.swift</c>, same files).
/// Both wav files are read into memory once, so a click never waits for the disk.
/// </summary>
/// <remarks>
/// Each play opens a fresh <see cref="WaveOut"/> on the default output (WAVE_MAPPER). A
/// player kept open would stay on the device it opened, so a headset plugged in later would not
/// get the click; opening a waveOut stream takes a few milliseconds. The volume is applied to the
/// samples (<see cref="VolumeSampleProvider"/>), not with WaveOut.Volume: waveOutSetVolume
/// may act on more than this one stream (its documentation does not say), and the gain on the
/// samples is the same linear 0.3 the Mac's NSSound volume applies.
/// </remarks>
public sealed class WinSounds : ISounds
{
    private const float Volume = 0.3f;

    private readonly (WaveFormat Format, byte[] Data)? _start, _stop;
    private WaveOut? _playing;

    public WinSounds()
    {
        _start = Load("start.wav");
        _stop = Load("stop.wav");
    }

    /// <summary>
    /// Null when the file is missing or unreadable (a damaged install, antivirus holding it):
    /// dictation works without its click, so a bad sound file must never stop the app starting.
    /// </summary>
    private static (WaveFormat, byte[])? Load(string name)
    {
        try
        {
            using var reader = new WaveFileReader(Path.Combine(AppContext.BaseDirectory, "Assets", name));
            var data = new byte[reader.Length];
            reader.ReadExactly(data);
            return (reader.WaveFormat, data);
        }
        // Any exception: NAudio's reader throws several types for a damaged file, and none of
        // them may cost the user the app.
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine($"Cypher sounds: {name} not loaded ({e.GetType().Name}: {e.Message})");
            return null;
        }
    }

    public void PlayStart() => Play(_start);
    public void PlayStop() => Play(_stop);

    /// <summary>A new click cuts the previous one off, as the Mac's <c>stop()</c> then <c>play()</c> does.</summary>
    private void Play((WaveFormat Format, byte[] Data)? loaded)
    {
        if (loaded is not { } sound) return;
        _playing?.Dispose();
        var source = new RawSourceWaveStream(sound.Data, 0, sound.Data.Length, sound.Format);
        var output = new WaveOut();
        output.Init(new VolumeSampleProvider(source.ToSampleProvider()) { Volume = Volume });
        output.PlaybackStopped += (_, _) => source.Dispose();
        output.Play();
        _playing = output;
    }

    /// <summary>For the self-test: plays the start click and reports whether the output opened.</summary>
    internal string Probe()
    {
        try
        {
            if (_start is null) return "Sound output: FAILED (Assets\\start.wav missing or unreadable)";
            PlayStart();
            return "Sound output: start click played (default device)";
        }
        catch (Exception e)
        {
            return $"Sound output: FAILED ({e.GetType().Name}: {e.Message})";
        }
    }
}
