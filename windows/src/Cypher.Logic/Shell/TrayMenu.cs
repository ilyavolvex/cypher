using Cypher.Logic.Flow;
using Cypher.Logic.Input;
using Cypher.Logic.Model;

namespace Cypher.Logic.Shell;

/// <summary>What a tray menu item asks the app to do. The tray only raises these; the composition root acts.</summary>
public enum TrayCommand
{
    /// <summary>The status line and separators: nothing to do.</summary>
    None,
    /// <summary>Open the first-run window (Mac: <c>openSetup</c>, which also clears "dismissed").</summary>
    FinishSetup,
    /// <summary>Put the newest dictation on the clipboard as a plain copy.</summary>
    CopyLastDictation,
    Settings,
    About,
    /// <summary>Quit, after an unfinished dictation is pasted (Mac: <c>applicationShouldTerminate</c>).</summary>
    Quit,
}

/// <summary>One row of the tray menu. A separator has no text.</summary>
public sealed record TrayMenuItem(string Text, TrayCommand Command, bool Enabled, bool Visible = true)
{
    public bool IsSeparator => Text.Length == 0;
    public static readonly TrayMenuItem Separator = new("", TrayCommand.None, false);
}

/// <summary>
/// Everything the tray shows, built from the live app state. Mac: <c>StatusMenu.refresh</c>
/// reading <c>AppModel.statusLine</c>, <c>setup</c> and <c>lastDictation</c>.
/// </summary>
/// <remarks>
/// The hotkey pause while Settings records a new shortcut is deliberately not an input: the Mac
/// menu does not change during it, so neither does this one.
/// </remarks>
public sealed record TrayState(string StatusLine, bool SetupNeedsWindow, bool NeedsAttention, bool HasLastDictation)
{
    public static TrayState From(bool microphoneBlocked, ModelPhase phase, bool offline, long modelBytes, Shortcut hotkey, string? lastDictation)
    {
        var setup = SetupCheck.From(microphoneBlocked, phase, offline, modelBytes);
        return new(SetupCheck.StatusLine(microphoneBlocked, phase, offline, hotkey), setup.NeedsWindow, setup.NeedsAttention, lastDictation != null);
    }

    /// <summary>The status line while a returning launch settles and a step does not read as ready yet.</summary>
    public const string StartingLine = "Starting…";

    /// <summary>
    /// The same state during a returning launch's settle time (<c>SetupWindowPolicy.Settling</c>):
    /// a step that is not ready yet may only be Windows still starting, so the icon shows no
    /// attention and the line names no missing step. Finish Setup stays, as the user opens the
    /// menu on purpose and setup is the right place if something really is missing.
    /// </summary>
    public TrayState Settling() => SetupNeedsWindow || NeedsAttention ? this with { StatusLine = StartingLine, NeedsAttention = false } : this;
}

/// <summary>
/// The tray menu: texts, order and enabled states, copied from <c>StatusMenu.swift</c>. Top to
/// bottom: what the app is doing (a label, never a button), the way into setup while something
/// is missing, the last dictation, then Settings, About and Quit.
/// </summary>
public static class TrayMenu
{
    public const string AppName = "Cypher";
    public const string FinishSetupText = "Finish Setup…";
    public const string CopyLastText = "Copy Last Dictation";
    public const string SettingsText = "Settings…";
    public const string AboutText = "About " + AppName;
    public const string QuitText = "Quit " + AppName;

    /// <summary>
    /// The shell refuses a tooltip longer than 127 characters (NOTIFYICONDATA.szTip holds 128
    /// with the terminator), and WinForms throws instead of cutting, so the line is cut here.
    /// </summary>
    public const int MaxTooltip = 127;

    public static IReadOnlyList<TrayMenuItem> Items(TrayState state) =>
    [
        new(state.StatusLine, TrayCommand.None, Enabled: false),
        // Hidden, not disabled, once setup is done: the Mac hides it too.
        new(FinishSetupText, TrayCommand.FinishSetup, Enabled: true, Visible: state.SetupNeedsWindow),
        new(CopyLastText, TrayCommand.CopyLastDictation, Enabled: state.HasLastDictation),
        TrayMenuItem.Separator,
        new(SettingsText, TrayCommand.Settings, Enabled: true),
        new(AboutText, TrayCommand.About, Enabled: true),
        TrayMenuItem.Separator,
        new(QuitText, TrayCommand.Quit, Enabled: true),
    ];

    /// <summary>"Cypher" over the status line. The Mac's accessibility label says "needs attention"
    /// instead; here the status line already names what is missing.</summary>
    public static string Tooltip(TrayState state)
    {
        var text = AppName + "\n" + state.StatusLine;
        return text.Length <= MaxTooltip ? text : text[..MaxTooltip];
    }

    /// <summary>
    /// What a second launch opens (Mac: <c>applicationShouldHandleReopen</c>): setup while
    /// something is missing, Settings otherwise.
    /// </summary>
    public static TrayCommand OnSecondLaunch(TrayState state) => state.SetupNeedsWindow ? TrayCommand.FinishSetup : TrayCommand.Settings;
}

/// <summary>Which tray mark to show.</summary>
public static class TrayIconChoice
{
    /// <summary>
    /// <c>SystemUsesLightTheme</c> under <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize</c>
    /// is the taskbar's theme (<c>AppsUseLightTheme</c> is the apps' one). 1 is light. Missing
    /// means a Windows 10 build from before the light taskbar existed, which is always dark.
    /// </summary>
    public static bool IsLightTaskbar(object? systemUsesLightTheme) => systemUsesLightTheme is int v && v != 0;

    /// <summary>
    /// The icon's name in <c>TrayIconData</c> (and in Assets/Icons with ".ico"): a black mark on a
    /// light taskbar, a white one on a dark taskbar; the attention form while the app waits for
    /// the user (Mac: the dimmed glyph with a dot).
    /// </summary>
    public static string Name(bool lightTaskbar, bool attention) =>
        (lightTaskbar ? "TrayBlack" : "TrayWhite") + (attention ? "Attention" : "");
}
