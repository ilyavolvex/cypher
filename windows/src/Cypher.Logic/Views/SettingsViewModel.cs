using Cypher.Logic.Flow;
using Cypher.Logic.Interfaces;
using Cypher.Logic.Model;
using Cypher.Logic.Settings;
using Cypher.Core;

namespace Cypher.Logic.Views;

/// <summary>The sections of the window, in sidebar order; Cypher Pro sits apart at the foot (SettingsView.swift:6-26).</summary>
public enum Pane { General, Dictionary, History, Pro }

/// <summary>
/// The Settings window: a fixed sidebar on the left, a header zone that is the same in every
/// section, and the section below it. Mac counterpart: <c>SettingsView.swift</c>.
/// </summary>
public sealed class SettingsViewModel : Observable
{
    private readonly IWindowBackend _backend;
    private readonly HistoryStore _history;
    private Pane _pane;
    private bool _scrolled;
    private bool _confirmClear;

    /// <param name="versionLine">"Version 1.0", from the executable's version resource (Mac: <c>AppInfo.versionLine</c>).</param>
    /// <param name="timePattern">The user's short time format as a .NET pattern, for History.</param>
    public SettingsViewModel(IWindowBackend backend, AppSettings settings, DictionaryStore dictionary, HistoryStore history,
                             IClock clock, string versionLine, string timePattern, TimeZoneInfo? zone = null)
    {
        _backend = backend;
        _history = history;
        VersionLine = versionLine;
        General = new GeneralViewModel(backend, settings);
        Dictionary = new DictionaryViewModel(dictionary, backend, clock);
        History = new HistoryViewModel(history, backend, clock, () => settings.Hotkey, timePattern, () => ConfirmClear = true, zone);
        ModelStatus = new ModelStatusViewModel(backend);
        Sections = [new(this, Pane.General), new(this, Pane.Dictionary), new(this, Pane.History)];
        ProItem = new SidebarItem(this, Pane.Pro);
        CancelClear = new Command(() => ConfirmClear = false);
        PreviousPane = new Command(() => MovePane(-1));
        NextPane = new Command(() => MovePane(1));
        ConfirmClearHistory = new Command(() =>
        {
            _history.Clear();
            ConfirmClear = false;
            History.Reload();
        });
        backend.StatusChanged += Refresh;
        backend.Pasted += (_, _) => History.Reload();
    }

    public GeneralViewModel General { get; }
    public DictionaryViewModel Dictionary { get; }
    public HistoryViewModel History { get; }
    public ProViewModel Pro { get; } = new();
    public ModelStatusViewModel ModelStatus { get; }

    public IReadOnlyList<SidebarItem> Sections { get; }
    public SidebarItem ProItem { get; }
    public string SectionsName => "Sections";
    public string AppName => "Cypher";
    public string VersionLine { get; }
    /// <summary>Window title for the taskbar, Alt+Tab and screen readers; not drawn (SettingsWindow.swift:20).</summary>
    public string WindowTitle => "Cypher";

    public Pane Pane
    {
        get => _pane;
        set
        {
            if (!Set(ref _pane, value)) return;
            // Leaving General must not leave the recorder listening to every key.
            if (value != Pane.General) General.Recorder.Stop();
            General.Languages = null;
            General.Microphones = null;
            Scrolled = false;
            foreach (var item in Sections) item.Update();
            ProItem.Update();
            Raise(nameof(Content), nameof(Title), nameof(ShowsBadge), nameof(ShowsSearch), nameof(TitleAutomationName));
        }
    }

    /// <summary>The open section's view model, which the window shows with that type's template.</summary>
    public object Content => _pane switch
    {
        Pane.General => General,
        Pane.Dictionary => Dictionary,
        Pane.History => History,
        _ => Pro,
    };

    /// <summary>The teaser's title is the app's name in the same place, with PRO drawn as its badge (SettingsView.swift:122-127).</summary>
    public string Title => _pane == Pane.Pro ? "Cypher" : Name(_pane);
    public bool ShowsBadge => _pane == Pane.Pro;
    public string TitleAutomationName => Name(_pane);
    public bool ShowsSearch => _pane == Pane.History;

    /// <summary>The section's content has scrolled under the header, which then gets its rule. Set by the view.</summary>
    public bool Scrolled
    {
        get => _scrolled;
        set => Set(ref _scrolled, value);
    }

    public Command PreviousPane { get; }
    public Command NextPane { get; }

    /// <summary>Arrow keys in the sidebar walk all four items, though they sit at opposite ends (SettingsView.swift:291-299).</summary>
    public void MovePane(int by)
    {
        int next = (int)_pane + by;
        if (next >= 0 && next <= (int)Pane.Pro) Pane = (Pane)next;
    }

    // Clear History confirmation (SettingsView.swift:94-107, 151-205). It belongs to the window,
    // not to History, because it covers and blocks all of it.

    public bool ConfirmClear
    {
        get => _confirmClear;
        set { if (Set(ref _confirmClear, value)) Raise(nameof(ConfirmMessage), nameof(ContentEnabled)); }
    }

    /// <summary>Nothing behind the confirmation takes a click or the keyboard while it is up (SettingsView.swift:95).</summary>
    public bool ContentEnabled => !_confirmClear;

    public string ConfirmTitle => "Clear all history?";
    /// <summary>Mac: "... removed from this Mac. This cannot be undone."</summary>
    public string ConfirmMessage
    {
        get
        {
            int count = _history.Items.Count;
            var what = count == 1 ? "The 1 saved dictation is" : $"All {count} saved dictations are";
            return $"{what} removed from this PC. This cannot be undone.";
        }
    }
    public string ConfirmClearTitle => "Clear History";
    public string CancelTitle => "Cancel";
    /// <summary>Cancel is the white button and takes both Enter and Escape, so no stray key clears anything.</summary>
    public Command CancelClear { get; }
    public Command ConfirmClearHistory { get; }

    /// <summary>The window lost the keyboard: the recorder stops (the hook is global) and open lists close.</summary>
    public void Deactivated()
    {
        General.Recorder.Stop();
        General.Languages = null;
        General.Microphones = null;
    }

    /// <summary>The window was shown or came back: read everything again.</summary>
    public void Activated()
    {
        History.Reload();
        Refresh();
    }

    private void Refresh()
    {
        General.Refresh();
        ModelStatus.Refresh();
    }

    public static string Name(Pane pane) => pane switch
    {
        Pane.General => "General",
        Pane.Dictionary => "Dictionary",
        Pane.History => "History",
        _ => "Cypher Pro",
    };
}

/// <summary>One sidebar item (SettingsView.swift:302-344).</summary>
public sealed class SidebarItem : Observable
{
    private readonly SettingsViewModel _owner;

    internal SidebarItem(SettingsViewModel owner, Pane pane)
    {
        _owner = owner;
        Pane = pane;
        Select = new Command(() => owner.Pane = pane);
    }

    public Pane Pane { get; }
    /// <summary>The teaser shows the app's name and a PRO badge instead of its own name.</summary>
    public string Title => Pane == Pane.Pro ? "Cypher" : SettingsViewModel.Name(Pane);
    public bool IsPro => Pane == Pane.Pro;
    public bool IsSelected => _owner.Pane == Pane;
    public string AutomationName => Pane == Pane.Pro ? "Cypher Pro, coming soon" : SettingsViewModel.Name(Pane);
    /// <summary>Path data of the item's symbol; the teaser carries the mark instead.</summary>
    public string Symbol => Pane switch
    {
        Pane.General => WindowGeometry.Gear,
        Pane.Dictionary => WindowGeometry.Book,
        Pane.History => WindowGeometry.Clock,
        _ => "",
    };
    public Command Select { get; }

    internal void Update() => Raise(nameof(IsSelected));
}

/// <summary>The teaser for the paid version: no settings, one line (SettingsView.swift:399-411).</summary>
public sealed class ProViewModel
{
    public string Line => "Coming soon ??? $$$";
    public string AutomationName => "Coming soon";
}

/// <summary>
/// The speech model's state at the foot of the sidebar, shown only while it matters: during the
/// first download, while the model gets ready, and after a failure (SettingsView.swift:447-512).
/// </summary>
public sealed class ModelStatusViewModel : Observable
{
    private readonly IWindowBackend _backend;

    internal ModelStatusViewModel(IWindowBackend backend)
    {
        _backend = backend;
        Retry = new Command(backend.RetryModel);
    }

    private SetupCheck.Row Row => SetupCheck.RowFor(new SetupCheck.Step.SpeechModel(_backend.Setup.Model));

    public bool IsVisible => _backend.ModelPhase is not ModelPhase.Ready;
    public string Title => "Speech model";
    /// <summary>
    /// The same words as the model's row in the first-run window. The Mac sidebar says "Download
    /// failed. Check your connection." for every failure; Windows names the five kinds apart and
    /// says when it only waits for a connection.
    /// </summary>
    public string Detail => Row.Detail;
    public bool ShowsSpinner => _backend.ModelPhase is ModelPhase.Idle or ModelPhase.Loading;
    public bool ShowsBar => Row.Progress is not null;
    public double Fraction => Row.Progress ?? 0;
    public bool ShowsRetry => _backend.Setup.Model is SetupCheck.ModelStatus.Failed { Offline: false };
    public string RetryTitle => "Try Again";
    public Command Retry { get; }
    public string AutomationName => $"{Title}. {Detail}";

    public void Refresh() => Raise("");
}
