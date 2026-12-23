import DictationCore
import DictationEngine
import Foundation

/// Live text while speaking (Settings, off by default): about once a second the audio of the take
/// so far is decoded and shown above the pill. Display only. The text that is pasted still comes
/// from one decode of the whole take at key up, exactly as with the switch off; nothing here
/// reaches the clipboard, History or the paste memory.
///
/// The speech model is not a streaming model, so each tick decodes again. To keep that cheap on a
/// long take, the take is cut into windows of up to 15 s (`PreviewWindow`): a finished window is
/// decoded once and kept, only the growing one is decoded on every tick. Ticks run one after the
/// other in one task, so they never overlap. Nothing runs with the switch off: the app never
/// creates a preview then.
@MainActor
final class LivePreview {
    private var task: Task<Void, Never>?
    /// Numbers the takes, so a tick that finishes after `stop()` shows nothing.
    private var take = 0

    /// Starts ticking for the take that is recording now. `show` gets each new text on the main
    /// actor, for as long as this take's preview runs.
    func start(recorder: AudioRecorder, transcriber: Transcriber, rules: PreviewRules,
               show: @escaping @MainActor @Sendable (LiveTextState.Display) -> Void) {
        stop()
        let current = take
        task = Task.detached(priority: .utility) { [weak self] in
            var worker = PreviewWorker(rules: rules)
            var wait = LivePreviewTiming.interval
            while true {
                try? await Task.sleep(for: .seconds(wait))
                if Task.isCancelled { break }
                let began = ProcessInfo.processInfo.systemUptime
                let display = await worker.tick(recorder: recorder, transcriber: transcriber)
                if Task.isCancelled { break }
                if let display {
                    await MainActor.run {
                        guard let self, self.take == current else { return }
                        show(display)
                    }
                }
                wait = LivePreviewTiming.wait(afterTickTook: ProcessInfo.processInfo.systemUptime - began)
            }
            if worker.decodes > 0 {
                TimingLog.note(String(format: "live text: %d decodes, %.0f ms each on average, %.0f ms the longest",
                                      worker.decodes, worker.decodeSeconds / Double(worker.decodes) * 1000, worker.longestDecode * 1000))
            }
        }
    }

    /// Stops ticking. A decode already running finishes on its own, but its text is not shown.
    func stop() {
        task?.cancel()
        task = nil
        take += 1
    }
}

/// The cheap text rules the preview applies, read once when the take starts: the same text
/// pipeline as the pasted text (TextPipeline), without the language choice and word boosting,
/// which would cost several decodes per tick, and without the final full stop and join.
struct PreviewRules: Sendable {
    /// The alphabet every preview decode is held to: the selected one when there is one, else
    /// the language of the last dictation with text, else none (the model picks freely).
    var hint: DictationLanguage?
    var removeFillers: Bool
    var removeVerbalFillers: Bool
    var languages: [DictationLanguage]
    var entries: [DictionaryEntry]

    func apply(_ text: String) -> String {
        TextPipeline.apply(text, languages: Fillers.candidates(selection: languages, decided: hint),
                           removeFillers: removeFillers, removeVerbalFillers: removeVerbalFillers, entries: entries)
    }
}

/// The state of one take's preview, owned by its task.
private struct PreviewWorker {
    let rules: PreviewRules
    /// The growing window's audio at the device's rate. Kept at that rate and converted whole on
    /// each tick, so there are no seams from converting piece by piece.
    private var audio: [Float] = []
    private var rate = 0.0
    private var generation = 0
    private var text = LiveTextState()
    /// The previous tick was in a password context. The audio of the tick after it ends is
    /// dropped too: some of it was spoken while it still was.
    private var wasSecure = false
    private(set) var decodes = 0
    private(set) var decodeSeconds = 0.0
    private(set) var longestDecode = 0.0

    init(rules: PreviewRules) { self.rules = rules }

    /// Takes the new audio, decodes what is due and returns what to show; nil when there is
    /// nothing new to show (no audio yet, or the engine is busy with a paste).
    mutating func tick(recorder: AudioRecorder, transcriber: Transcriber) async -> LiveTextState.Display? {
        // A password context (see SecureInput): everything so far is forgotten, the text
        // shown and the audio it came from, so words said meanwhile never appear, now or later.
        let secure = SecureInputCheck.isPasswordContext()
        if secure || wasSecure {
            wasSecure = secure
            if let new = recorder.takePreviewAudio() {
                rate = new.sampleRate
                generation = new.generation
            }
            audio = []
            text = LiveTextState()
            return LiveTextState.Display(settled: "", tail: "")
        }
        if let new = recorder.takePreviewAudio() {
            if new.generation != generation || new.sampleRate != rate {
                // Another microphone took over: the window so far ends here, as it is.
                if !audio.isEmpty, let last = await decode(AudioRecorder.resample(audio, from: rate), transcriber) {
                    text.settle(rules.apply(last))
                }
                audio = []
                rate = new.sampleRate
                generation = new.generation
            }
            audio += new.samples
        }
        guard rate > 0 else { return nil }
        var window = AudioRecorder.resample(audio, from: rate)
        while window.count >= PreviewWindow.samples {
            if Task.isCancelled { return nil }
            let cut = PreviewWindow.cut(window[...])
            guard let finished = await decode(Array(window[..<cut]), transcriber) else { return nil }
            text.settle(rules.apply(finished))
            audio.removeFirst(min(audio.count, Int((Double(cut) * rate / Double(Transcriber.sampleRate)).rounded())))
            window = Array(window[cut...])
        }
        // Too little to hold a word yet.
        guard window.count >= Transcriber.sampleRate / 4, !Task.isCancelled,
              let growing = await decode(window, transcriber) else { return nil }
        return text.update(window: rules.apply(growing))
    }

    private mutating func decode(_ samples: [Float], _ transcriber: Transcriber) async -> String? {
        let began = ProcessInfo.processInfo.systemUptime
        guard let decoded = try? await transcriber.previewDecode(samples, hint: rules.hint) else { return nil }
        let took = ProcessInfo.processInfo.systemUptime - began
        decodes += 1
        decodeSeconds += took
        longestDecode = max(longestDecode, took)
        return decoded
    }
}
