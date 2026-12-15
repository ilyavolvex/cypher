namespace Cypher.Logic.Interfaces;

/// <summary>
/// The start and stop clicks. Mac counterpart: <c>Sounds.swift</c>. On Windows: NAudio
/// <c>WaveOutEvent</c> with both wav files preloaded, volume 0.3.
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread; returns at once, playback runs on NAudio's thread.
/// Whether sounds are on is the controller's call (the playSounds setting), not this one's.
/// </remarks>
public interface ISounds
{
    void PlayStart();
    void PlayStop();
}
