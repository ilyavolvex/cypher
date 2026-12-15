namespace Cypher.Logic.Interfaces;

/// <summary>
/// The words of the running take, shown while the user speaks (Settings: live text). The speech
/// model is not a streaming model, so the text arrives about once a second from a preview decode
/// of the audio captured so far. Display only: it never touches the clipboard, history or paste.
/// </summary>
/// <remarks>
/// Threading: every member is called on the controller's thread (the WPF dispatcher thread).
/// <see cref="Show"/> comes at take start, and only when the setting is on; <see cref="Hide"/>
/// comes when the take ends, is cancelled or pastes, after every <see cref="Show"/>.
/// </remarks>
public interface ILiveText
{
    /// <summary>Opens an empty live text view for a new take.</summary>
    void Show();

    /// <summary>
    /// The take's text so far. <paramref name="settled"/> will no longer change; <paramref name="tentative"/>
    /// is the latest words, which the next update may still change. Either may be empty.
    /// </summary>
    void Update(string settled, string tentative);

    /// <summary>Closes the view. Safe to call when it is not shown.</summary>
    void Hide();
}
