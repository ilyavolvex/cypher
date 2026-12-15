using Cypher.Logic.Interfaces;

namespace Cypher.Logic.Model;

/// <summary>Where the speech model is. Mac counterpart: <c>ModelPhase</c> in <c>Transcriber.swift</c>.</summary>
public abstract record ModelPhase
{
    private ModelPhase() { }
    public sealed record Idle : ModelPhase;
    /// <summary>Downloading files; <see cref="Progress"/> carries fraction, bytes and speed.</summary>
    public sealed record Downloading(DownloadProgress Progress) : ModelPhase;
    /// <summary>Loading into ONNX Runtime.</summary>
    public sealed record Loading : ModelPhase;
    public sealed record Ready : ModelPhase;
    /// <summary><see cref="Failure"/> is null when the download was fine and loading failed.</summary>
    public sealed record Failed(DownloadFailure? Failure, string Message) : ModelPhase;
}

/// <summary>
/// Gets the speech model ready: download what is missing, then load it. The model part of the
/// Mac's <c>AppModel</c> (<c>loadModel</c>, <c>setPhase</c>, <c>connectionChanged</c>).
/// </summary>
/// <remarks>
/// Single-threaded like the controller: every member is called on the controller's thread and the
/// awaits come back to it. The composition root reports connection changes (Windows'
/// <c>NetworkChange.NetworkAvailabilityChanged</c>) through <see cref="ConnectionChanged"/>.
/// </remarks>
public sealed class ModelLoader
{
    private readonly ModelDownloader _downloader;
    private readonly ITranscriber _transcriber;
    private readonly IToast _toast;
    private bool _running;

    public ModelLoader(ModelDownloader downloader, ModelManifest manifest, string folder, ITranscriber transcriber, IToast toast)
    {
        _downloader = downloader;
        Manifest = manifest;
        Folder = folder;
        _transcriber = transcriber;
        _toast = toast;
    }

    public ModelManifest Manifest { get; }
    public string Folder { get; }
    public ModelPhase Phase { get; private set; } = new ModelPhase.Idle();

    /// <summary>No network connection, as far as Windows knows. Only matters after a failed download.</summary>
    public bool IsOffline { get; private set; }

    /// <summary>While the setup window is up it already shows what a message would say.</summary>
    public bool SetupWindowVisible { get; set; }

    /// <summary>Opens the setup window; the failure message calls it on click.</summary>
    public Action? OpenSetup { get; set; }

    /// <summary>Something the menu or the setup window shows changed.</summary>
    public event Action? Changed;

    public void Load() => _ = LoadAsync();

    public async Task LoadAsync()
    {
        if (Phase is ModelPhase.Ready) return;
        // One load at a time: the retry button, the reconnect and the launch can all ask.
        if (_running) return;
        _running = true;
        if (Phase is ModelPhase.Failed) SetPhase(new ModelPhase.Loading());
        try
        {
            if (!await _downloader.IsCompleteAsync(Manifest, Folder))
                await _downloader.DownloadAsync(Manifest, Folder, p => SetPhase(new ModelPhase.Downloading(p)));
            SetPhase(new ModelPhase.Loading());
            await _transcriber.LoadAsync(Folder);
            SetPhase(new ModelPhase.Ready());
        }
        catch (Exception e)
        {
            var failure = (e as ModelDownloadException)?.Failure;
            SetPhase(new ModelPhase.Failed(failure, e.Message));
            // The setup window, when open, already shows this on the model's row.
            if (!SetupWindowVisible) _toast.Show(FailureToast(failure, Manifest.TotalBytes), OpenSetup);
        }
        finally
        {
            _running = false;
        }
    }

    /// <summary>The Mac's sentence where it fits; the failures it never had get their own.</summary>
    public static string FailureToast(DownloadFailure? failure, long totalBytes) => failure switch
    {
        DownloadFailure.DiskFull or DownloadFailure.HashMismatch or DownloadFailure.CannotWrite => ModelDownloader.Describe(failure.Value, totalBytes),
        _ => "The speech model could not be downloaded. Check your connection.",
    };

    /// <summary>
    /// Follows the network state, so a download that failed without a connection starts again
    /// by itself when the connection is back.
    /// </summary>
    public void ConnectionChanged(bool offline)
    {
        if (offline == IsOffline) return;
        IsOffline = offline;
        Changed?.Invoke();
        if (!offline && Phase is ModelPhase.Failed) Load();
    }

    private void SetPhase(ModelPhase phase)
    {
        // Late progress callbacks must not move a finished model back to "loading".
        if (Phase is ModelPhase.Ready && phase is not ModelPhase.Ready) return;
        // The same goes for progress that arrives after a failure: the failure stays on screen
        // until a new attempt starts.
        if (!_running && phase is not ModelPhase.Ready) return;
        // Downloads report thousands of tiny steps; the interface only needs whole percents.
        if (Phase is ModelPhase.Downloading(var old) && phase is ModelPhase.Downloading(var now)
            && (int)(old.Fraction * 100) == (int)(now.Fraction * 100)) return;
        Phase = phase;
        Changed?.Invoke();
    }
}
