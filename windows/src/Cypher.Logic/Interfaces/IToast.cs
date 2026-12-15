namespace Cypher.Logic.Interfaces;

/// <summary>
/// A short message just above the pill's place that never takes focus. Mac counterpart:
/// <c>Toast.swift</c>. On Windows: a no-activate topmost WPF window in the pill's look.
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread; <c>onClick</c> runs on that thread too. A new
/// message replaces the one on screen.
/// </remarks>
public interface IToast
{
    /// <summary>
    /// Shows <paramref name="message"/> for a time that depends on its length. With
    /// <paramref name="onClick"/> the message is a button; without it clicks pass through.
    /// </summary>
    void Show(string message, Action? onClick = null);
}
