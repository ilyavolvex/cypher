namespace Cypher.Logic.Interfaces;

/// <summary>
/// The small recording indicator above the taskbar. Mac counterpart: <c>Pill.swift</c>
/// (<c>PillPanel</c>). On Windows: a no-activate, click-through topmost WPF window.
/// </summary>
/// <remarks>
/// Threading: every member is called on the controller's thread, which is the WPF dispatcher
/// thread the window lives on. Calls return at once; fades run on their own.
/// <c>dictation</c> numbers are the controller's session numbers, so a late call about an older
/// dictation does not touch a newer one.
/// </remarks>
public interface IPill
{
    /// <summary>
    /// Supplies the audio captured since the previous frame (normally <see cref="IRecorder.TakeNewAudio"/>).
    /// Called once per rendered frame while the bars are live.
    /// </summary>
    Func<(float[] Samples, double SampleRate)?>? AudioSource { set; }

    /// <summary>
    /// True while the current take is locked on hands free (double-tap), false otherwise. Set
    /// after <see cref="Show"/> when a take locks, and back to false before the take ends. Only
    /// the look of the recording pill may change with it. The default does nothing, so a pill
    /// without a locked look (test fakes) needs no change.
    /// </summary>
    bool Locked { set { } }

    /// <summary>Shows the live bars. Takes over a pill still processing an earlier dictation.</summary>
    void Show();

    /// <summary>Shows the pill dimmed and still: key held, microphone not delivering audio yet.</summary>
    void ShowStarting();

    /// <summary>Key released, text on its way: bars rest, the point travels round the mark.</summary>
    void ShowProcessing(int dictation);

    /// <summary>Dictation <paramref name="dictation"/> is done: the pill goes, unless it has moved on to a newer one.</summary>
    void EndProcessing(int dictation);

    /// <summary>
    /// Hides the pill, or goes back to an earlier dictation still processing. <paramref name="immediately"/>
    /// skips the fade, for a chord.
    /// </summary>
    void Hide(bool immediately = false);
}
