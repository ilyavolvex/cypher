using Cypher.Logic.Input;
using Cypher.Logic.Model;

namespace Cypher.Logic.Flow;

/// <summary>
/// What is missing right now, for the first-run window and the tray menu. Mac counterpart:
/// <c>SetupCheck.swift</c> without the macOS-only steps (Accessibility, the Globe key). On
/// Windows two steps are left: the microphone privacy switches and the speech model.
/// </summary>
public sealed record SetupCheck(bool MicrophoneAllowed, SetupCheck.ModelStatus Model)
{
    public abstract record ModelStatus
    {
        private ModelStatus() { }
        public sealed record Ready : ModelStatus;
        /// <summary>Loading an already downloaded model; nothing the user must act on.</summary>
        public sealed record Loading : ModelStatus;
        public sealed record Downloading(double Fraction, long TotalBytes) : ModelStatus;
        /// <summary><see cref="Offline"/>: there is no connection, and the download starts again by itself once there is.</summary>
        public sealed record Failed(bool Offline, DownloadFailure? Failure, long TotalBytes) : ModelStatus;
    }

    public abstract record Step
    {
        private Step() { }
        public sealed record Microphone(bool Allowed) : Step;
        public sealed record SpeechModel(ModelStatus Status) : Step;

        public bool IsDone => this switch
        {
            Microphone m => m.Allowed,
            SpeechModel s => s.Status is ModelStatus.Ready,
            _ => false,
        };

        /// <summary>The step needs the user, not just time. A running download or a load does not.</summary>
        public bool WaitsForUser => this is not SpeechModel { Status: not ModelStatus.Failed { Offline: false } };
    }

    /// <summary>Builds the check from the live state (Mac: <c>AppModel.setup</c>).</summary>
    public static SetupCheck From(bool microphoneBlocked, ModelPhase phase, bool offline, long modelBytes) => new(
        !microphoneBlocked,
        phase switch
        {
            ModelPhase.Ready => new ModelStatus.Ready(),
            ModelPhase.Downloading d => new ModelStatus.Downloading(d.Progress.Fraction, modelBytes),
            ModelPhase.Failed f => new ModelStatus.Failed(offline, f.Failure, modelBytes),
            _ => new ModelStatus.Loading(),
        });

    /// <summary>Every step, in a fixed order. The model comes last because it is the one the user waits for.</summary>
    public IReadOnlyList<Step> Steps => [new Step.Microphone(MicrophoneAllowed), new Step.SpeechModel(Model)];

    public int Remaining => Steps.Count(s => !s.IsDone);

    /// <summary>Dictation works: every step is done, the model included.</summary>
    public bool IsComplete => Remaining == 0;

    /// <summary>
    /// Whether the setup window has to open by itself. A model that is only loading from disk
    /// does not open it (returning users get a quiet start), everything else that is not done does.
    /// </summary>
    public bool NeedsWindow => Steps.Any(s => !s.IsDone && s is not Step.SpeechModel { Status: ModelStatus.Loading });

    /// <summary>The app is waiting for the user: the microphone or a failed download. Drives the tray icon.</summary>
    public bool NeedsAttention => Steps.Any(s => s is Step.SpeechModel m ? m.Status is ModelStatus.Failed : !s.IsDone);

    /// <summary>What is left, in words. The model is not counted while it only needs time.</summary>
    public string ProgressLine
    {
        get
        {
            int left = Steps.Count(s => !s.IsDone && s.WaitsForUser);
            return left switch
            {
                // Offline, the download is not on its way; say what it waits for.
                0 => Model is ModelStatus.Failed { Offline: true } ? "Waiting for a connection to get the speech model."
                    : "Nothing left for you to do. The speech model is on its way.",
                1 => "One step left.",
                _ => "Two steps left.",
            };
        }
    }

    /// <summary>The step that gets the bright button: the first one waiting for the user.</summary>
    public int? ProminentStep
    {
        get
        {
            for (int i = 0; i < Steps.Count; i++) if (!Steps[i].IsDone && Steps[i].WaitsForUser) return i;
            return null;
        }
    }

    public const string Title = "Set up Cypher";
    public const string PrivacyLine = "Speech is turned into text on this PC. Audio never leaves it.";

    /// <summary>What a row says and its one button (null: none). Mac: <c>SetupView.row</c>.</summary>
    public enum RowAction { None, OpenPrivacySettings, TryAgain }

    public sealed record Row(string Title, string Detail, bool Done, RowAction Action, double? Progress = null);

    public static Row RowFor(Step step) => step switch
    {
        Step.Microphone { Allowed: true } => new("Microphone", "Allowed.", true, RowAction.None),
        Step.Microphone => new("Microphone", "Microphone access is off. Turn it on in Settings.", false, RowAction.OpenPrivacySettings),
        Step.SpeechModel { Status: ModelStatus.Ready } => new("Speech model", "Ready.", true, RowAction.None),
        Step.SpeechModel { Status: ModelStatus.Downloading d } =>
            new("Speech model", $"Downloading, {(int)(d.Fraction * 100)}% of {ModelDownloader.Megabytes(d.TotalBytes)} MB. One time only.", false, RowAction.None, d.Fraction),
        Step.SpeechModel { Status: ModelStatus.Failed { Offline: true } } =>
            new("Speech model", "Download paused. Waiting for a connection.", false, RowAction.None),
        Step.SpeechModel { Status: ModelStatus.Failed f } =>
            new("Speech model", f.Failure is { } failure ? ModelDownloader.Describe(failure, f.TotalBytes) : "Download failed. Check your connection.", false, RowAction.TryAgain),
        _ => new("Speech model", "Getting ready. About a minute the first time.", false, RowAction.None),
    };

    /// <summary>The button title for a row's action.</summary>
    public static string ActionTitle(RowAction action) => action switch
    {
        RowAction.OpenPrivacySettings => "Open Settings",
        RowAction.TryAgain => "Try Again",
        _ => "",
    };

    /// <summary>One line for the tray menu (Mac: <c>AppModel.statusLine</c>).</summary>
    public static string StatusLine(bool microphoneBlocked, ModelPhase phase, bool offline, Shortcut hotkey) =>
        microphoneBlocked ? "Microphone access needed" : phase switch
        {
            ModelPhase.Downloading d => $"Downloading speech model {(int)(d.Progress.Fraction * 100)}%",
            ModelPhase.Failed => offline ? "Waiting for a connection" : "Speech model download failed",
            ModelPhase.Ready => $"Hold {hotkey.Name} and speak",
            _ => "Getting the speech model ready…",
        };
}
