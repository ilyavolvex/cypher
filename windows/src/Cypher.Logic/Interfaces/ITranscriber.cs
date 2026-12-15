using Cypher.Core;

namespace Cypher.Logic.Interfaces;

/// <summary>A finished dictation's text and, with several alphabets selected, how its language was chosen.</summary>
/// <param name="Text">The engine's text, before fillers, tidy and joining.</param>
/// <param name="Decision">Null when the selection has one alphabet and there was nothing to choose.</param>
/// <param name="Decodes">Decodes run for this dictation, the unhinted one included.</param>
/// <param name="ChoiceMilliseconds">Time beyond the one decode a single language needs, for the timing log.</param>
public sealed record Transcription(string Text, LanguageChoice.Decision? Decision, int Decodes, double ChoiceMilliseconds);

/// <summary>
/// Speech to text. Mac counterpart: <c>Transcriber.swift</c> (DictationEngine). On Windows the
/// adapter wraps <c>Cypher.Engine</c> (ONNX Runtime, alphabet-held decodes) and scores the
/// candidates with <see cref="LanguageChoice"/>.
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread; the work runs on a worker thread so the caller
/// never blocks, and the returned tasks complete there (the controller's await brings it back).
/// Transcriptions may overlap; the controller orders the pastes, not this.
/// Downloading the model is not here: the downloader lives in Logic and hands over a folder.
/// </remarks>
public interface ITranscriber
{
    /// <summary>Loads the model from <paramref name="modelFolder"/> and keeps it loaded (Mac: <c>prepare</c>, load part).</summary>
    Task LoadAsync(string modelFolder, CancellationToken cancellation = default);

    /// <summary>
    /// Transcribes 16 kHz mono <paramref name="samples"/> in whichever of <paramref name="languages"/>
    /// was spoken. <paramref name="previous"/> is the last dictation's language and when it was
    /// made, for the tie break on short takes. Mac: <c>transcribe(samples, languages:, previous:)</c>.
    /// </summary>
    Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                        (DictationLanguage Language, DateTimeOffset At)? previous);

    /// <summary>
    /// Starts the live text preview of one take in <paramref name="languages"/>. Null when this
    /// transcriber has none (the default, for fakes) or the model is not loaded.
    /// </summary>
    ILivePreview? StartPreview(IReadOnlyList<DictationLanguage> languages) => null;

    /// <summary>
    /// As <see cref="TranscribeAsync(float[], IReadOnlyList{DictationLanguage}, ValueTuple{DictationLanguage, DateTimeOffset}?)"/>,
    /// with the take's preview, whose finished work the transcriber may reuse. The text is the
    /// same with or without it. The default ignores the preview.
    /// </summary>
    Task<Transcription> TranscribeAsync(float[] samples, IReadOnlyList<DictationLanguage> languages,
                                        (DictationLanguage Language, DateTimeOffset At)? previous, ILivePreview? preview) =>
        TranscribeAsync(samples, languages, previous);
}

/// <summary>
/// The live text of one running take: the audio so far, decoded again about once a second. Display
/// only; the pasted text always comes from the final transcription.
/// </summary>
/// <remarks>
/// Threading: called on the controller's thread; decoding runs on the thread pool. A tick never
/// waits for the engine: when the engine is busy (an earlier take's final decode) the tick is
/// skipped and its audio kept for the next one.
/// </remarks>
public interface ILivePreview
{
    /// <summary>
    /// Adds <paramref name="newSamples"/> (16 kHz, the take's samples since the last call) and
    /// decodes the take so far. Null when skipped: the engine was busy, or <paramref name="cancellation"/>
    /// stopped it.
    /// </summary>
    Task<(string Settled, string Tentative)?> TickAsync(float[] newSamples, CancellationToken cancellation);

    /// <summary>Windows the final transcription took from this preview instead of encoding them again.</summary>
    int ReusedWindows { get; }
}
