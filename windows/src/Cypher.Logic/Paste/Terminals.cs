namespace Cypher.Logic.Paste;

/// <summary>Which key stroke makes the target paste the clipboard.</summary>
public enum PasteKeys
{
    /// <summary>Every ordinary Windows app, Windows Terminal and the VS Code terminal.</summary>
    CtrlV,

    /// <summary>
    /// Console windows (cmd, PowerShell, WSL in the classic console host) and mintty (Git Bash),
    /// where Ctrl+V reaches the shell as a control character: mintty never pastes on it by
    /// default, and the console host passes it through when a program asked for raw VT input (WSL).
    /// </summary>
    ShiftInsert,

    /// <summary>WezTerm and Alacritty: their Shift+Insert pastes the selection, not the clipboard.</summary>
    CtrlShiftV,
}

/// <summary>
/// Terminals by process name (Mac: <c>ContextProbe.terminals</c> by bundle ID). In a terminal the
/// text before the cursor is never read (the caret UI Automation reports is not the prompt
/// cursor), a dictation gets no final period, and the paste uses the terminal's own keys.
/// The VS Code terminal cannot be told apart from the editor (both are <c>Code</c>); Ctrl+V
/// pastes in both, so it is handled as a normal app.
/// </summary>
public static class Terminals
{
    private static readonly Dictionary<string, PasteKeys> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows Terminal binds ctrl+v, ctrl+shift+v and shift+insert to paste by default; Ctrl+V
        // is the one its own docs show, but users who run Vim are told to unbind it, and
        // Shift+Insert stays bound. Shift+Insert is used for the same reason as in the console.
        ["WindowsTerminal"] = PasteKeys.ShiftInsert,
        ["OpenConsole"] = PasteKeys.ShiftInsert,
        // A classic console window reports the process that owns it, which is the shell, not conhost.
        ["conhost"] = PasteKeys.ShiftInsert,
        ["cmd"] = PasteKeys.ShiftInsert,
        ["powershell"] = PasteKeys.ShiftInsert,
        ["pwsh"] = PasteKeys.ShiftInsert,
        ["wsl"] = PasteKeys.ShiftInsert,
        ["mintty"] = PasteKeys.ShiftInsert,
        ["wezterm"] = PasteKeys.CtrlShiftV,
        ["wezterm-gui"] = PasteKeys.CtrlShiftV,
        ["alacritty"] = PasteKeys.CtrlShiftV,
    };

    public static bool Contains(string app) => Keys.ContainsKey(app);

    /// <summary>The paste keys for <paramref name="app"/>; Ctrl+V for anything not on the list.</summary>
    public static PasteKeys KeysFor(string app) => Keys.GetValueOrDefault(app, PasteKeys.CtrlV);
}
