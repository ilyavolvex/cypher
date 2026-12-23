import AppKit
import CoreML
import DictationCore
import FluidAudio
import Foundation

/// Where the speech model is in its life, for the interface.
public enum ModelPhase: Sendable, Equatable {
    case idle
    /// Downloading files; fraction in 0...1.
    case downloading(Double)
    /// Compiling and loading into the Neural Engine.
    case loading
    case ready
    case failed(String)
}

/// Parakeet TDT v3 through FluidAudio, loaded once and kept warm.
///
/// Optional word boosting uses FluidAudio's CTC keyword spotter, which needs a second small
/// model. It is only downloaded and run when the dictionary has entries.
public actor Transcriber {
    public static let sampleRate = 16_000

    private var manager: AsrManager?
    private var decoderLayers = 2
    private var boosting: VocabularyBoostingSession?
    private var ctcModels: CtcModels?
    private var boostedTerms: [CustomVocabularyTerm] = []
    /// Finished dictations being transcribed right now. While there is one, live text preview
    /// decodes are skipped: the text about to be pasted has the engine to itself.
    private var finalsRunning = 0
    /// Preview decodes in flight. A final transcription waits for these to finish before its
    /// first decode, so a paste never shares the engine with a preview.
    private var previewsRunning = 0

    /// Whether a preview decode is running right now; lets a test force the overlap at key up.
    public var previewInFlight: Bool { previewsRunning > 0 }

    /// Where the model lives. FluidAudio's shared cache by default, so apps built on it share one copy.
    private let modelDirectory: URL

    /// Fixed commits of the model repositories on Hugging Face. FluidAudio otherwise downloads
    /// whatever their `main` branch holds at the time, so a change there would reach every new
    /// install unreviewed. A commit's files cannot change. Raising these is a deliberate update.
    /// A cache downloaded earlier from `main` is checked file by file against the commit's hashes
    /// once, then marked; only files that differ are downloaded again.
    public static let modelRevisions = [
        "FluidInference/parakeet-tdt-0.6b-v3-coreml": "7dd20fe6b1797d35f5e3307e8b1732d9a178edfe",
        "FluidInference/parakeet-ctc-110m-coreml": "accdafd8cf8a2ff1cabe3c11e54416b405d409aa",
    ]

    public init(modelDirectory: URL? = nil) {
        self.modelDirectory = modelDirectory ?? AsrModels.defaultCacheDirectory(for: .v3)
        // Set before any download. The host is fixed too, so environment variables such as
        // REGISTRY_URL cannot point the app at another server.
        ModelRegistry.baseURL = "https://huggingface.co"
        ModelRegistry.revisionOverrides.merge(Self.modelRevisions) { _, pinned in pinned }
    }

    /// True when the model files are already on disk, so no download is needed.
    public var isModelDownloaded: Bool {
        AsrModels.modelsExist(at: modelDirectory, version: .v3)
    }

    /// Downloads the model if needed, loads it and runs one warm-up pass so the first real
    /// dictation does not pay for Neural Engine compilation.
    public func prepare(onPhase: @escaping @Sendable (ModelPhase) -> Void) async throws {
        if manager != nil { onPhase(.ready); return }
        onPhase(isModelDownloaded ? .loading : .downloading(0))
        let models = try await AsrModels.downloadAndLoad(to: modelDirectory, version: .v3) { progress in
            switch progress.phase {
            case .listing:
                onPhase(.downloading(0))
            case .downloading(_, let totalFiles) where totalFiles == 0:
                // FluidAudio's cached fast path: the model is on disk and nothing is fetched, but
                // it is reported as a finished download step (0 of 0 files). Shown as a download it
                // opened the setup window at every launch, so it stays "loading".
                break
            case .downloading:
                // FluidAudio reports download as the first half of its progress, compile as the second.
                onPhase(.downloading(min(progress.fractionCompleted / 0.5, 1)))
            case .compiling:
                onPhase(.loading)
            }
        }
        onPhase(.loading)
        let asr = AsrManager(config: .default)
        try await asr.loadModels(models)
        decoderLayers = await asr.decoderLayerCount
        manager = asr
        _ = try? await run(samples: [Float](repeating: 0, count: Self.sampleRate), language: nil)
        onPhase(.ready)
    }

    /// Language codes the engine's hint accepts, so a test can check the setting offers exactly these.
    public static var supportedHints: Set<String> { Set(Language.allCases.map(\.rawValue)) }

    /// A language's alphabet as the engine's hint sees it, so a test can check `DictationLanguage.script` agrees.
    public static func engineScript(_ language: DictationLanguage) -> String? {
        Language(rawValue: language.rawValue).map { "\($0.script)" }
    }

    /// One decode of the audio with one alphabet hint, before word boosting.
    public struct Decode: Sendable {
        /// The hint the decode ran with; nil means the model picked the alphabet freely.
        public let hint: DictationLanguage?
        public let text: String
        /// Kept for word boosting, which rescores the chosen decode against the audio.
        let tokenTimings: [TokenTiming]

        /// The model's probability for each emitted token. Where the hint had to replace the
        /// model's favourite token with one in its own alphabet, this is low, which is the
        /// evidence that the speech was in another language.
        public var tokenConfidences: [Float] { tokenTimings.map(\.confidence) }
    }

    /// Decodes 16 kHz mono samples once with `hint`. The audio is padded first (see `padded`):
    /// the model needs a minimum length, and room after the last word to finish it and its mark.
    ///
    /// The hint is passed to FluidAudio as a script hint: whenever the model's best token is in
    /// another alphabet, the best token in the hint's alphabet among its top candidates is used
    /// instead. It does not choose between languages that share an alphabet.
    public func decode(_ samples: [Float], hint: DictationLanguage?) async throws -> Decode {
        let result = try await run(samples: Self.padded(samples), language: hint.flatMap { Language(rawValue: $0.rawValue) })
        return Decode(hint: hint, text: result.text.trimmingCharacters(in: .whitespacesAndNewlines),
                      tokenTimings: result.tokenTimings ?? [])
    }

    /// Transcribes with one language hint, then applies word boosting. The single-language path.
    public func transcribe(_ samples: [Float], language: DictationLanguage?) async throws -> String {
        await boosted(try await decode(samples, hint: language), samples: samples)
    }

    /// A finished dictation: the text and, with several alphabets selected, how its language was chosen.
    public struct Transcription: Sendable {
        public let text: String
        /// Nil when the selection has one alphabet and there was nothing to choose.
        public let decision: LanguageChoice.Decision?
        /// Decodes run for this dictation (the unhinted one included).
        public let decodes: Int
        /// Time spent beyond the one decode a single language needs: the other decodes and the scoring.
        public let choiceMilliseconds: Double
    }

    /// Transcribes in whichever of `languages` was spoken.
    ///
    /// One alphabet selected: one decode with that hint, as before. Several: the audio is decoded
    /// once without a hint, then once per other alphabet with its hint (a hinted decode is only run
    /// when the unhinted text is not already all in that alphabet, because it would come out
    /// identical). `LanguageChoice` scores the decodes and the winner's text is returned.
    public func transcribe(_ samples: [Float], languages: [DictationLanguage],
                           previous: (language: DictationLanguage, at: Date)?) async throws -> Transcription {
        // Counted first, so no new preview starts from here on; then the one in flight, if any,
        // is let finish (at most one decode of one window, about a quarter of a second).
        finalsRunning += 1
        defer { finalsRunning -= 1 }
        while previewsRunning > 0 { try? await Task.sleep(for: .milliseconds(5)) }
        let alphabets = LanguageSelection.decodes(for: languages)
        guard alphabets.count > 1 else {
            let text = try await transcribe(samples, language: alphabets.first ?? .english)
            return Transcription(text: text, decision: nil, decodes: 1, choiceMilliseconds: 0)
        }
        let start = Date()
        let unhinted = try await decode(samples, hint: nil)
        let single = Date().timeIntervalSince(start)
        var decodes = 1
        var hinted: [DictationLanguage: Decode] = [:]
        for language in alphabets {
            // Czech and Slovak hints also ban some Latin letters, so their decode can differ even
            // when the unhinted text is all Latin.
            if language.script.allows(unhinted.text), language != .czech, language != .slovak {
                hinted[language] = unhinted
            } else {
                hinted[language] = try await decode(samples, hint: language)
                decodes += 1
            }
        }
        let texts = alphabets.map { hinted[$0]!.text }
        let shares = await Self.realWordShares(texts, languages: alphabets)
        let candidates = alphabets.enumerated().map { i, language in
            let d = hinted[language]!
            return LanguageChoice.Candidate(language: language,
                                            meanLogConfidence: LanguageChoice.meanLogConfidence(d.tokenConfidences),
                                            realWordShare: shares[i],
                                            wordCount: LanguageChoice.words(in: d.text).count)
        }
        let decision = LanguageChoice.choose(candidates, selection: languages, previous: previous, now: Date())
        let winner = hinted[decision.language]!
        let text = LanguageChoice.outputText(winner: decision.language, hinted: winner.text, unhinted: unhinted.text)
        let chosen = text == unhinted.text ? unhinted : winner
        let extra = (Date().timeIntervalSince(start) - single) * 1000
        return Transcription(text: await boosted(chosen, samples: samples), decision: decision,
                             decodes: decodes, choiceMilliseconds: extra)
    }

    /// One display-only decode for the live text preview: at most one model window (15 s) of
    /// audio, with one alphabet hint, no word boosting. Returns nil without decoding while a
    /// finished dictation is being transcribed, so the preview never competes with a paste.
    ///
    /// The audio gets the same silent padding as a short take where it fits; a full window gets
    /// none, so the decode always stays a single model window.
    ///
    /// FluidAudio's `AsrManager` is an actor, but it gives up the actor at every Core ML call, so
    /// calls from two tasks can interleave. That is memory safe (each call brings its own decoder
    /// state and decoder; the shared array cache is an actor of its own; the progress stream is
    /// only used for audio longer than one window, which a preview never is). Still the two
    /// would share the Neural Engine, and the final text must not depend on timing, so they never
    /// run together: a preview is skipped while a final transcription waits or runs, and a final
    /// waits for a preview already in flight.
    public func previewDecode(_ samples: [Float], hint: DictationLanguage?) async throws -> String? {
        guard finalsRunning == 0, !samples.isEmpty else { return nil }
        previewsRunning += 1
        defer { previewsRunning -= 1 }
        let room = ASRConstants.maxModelSamples - samples.count
        let silent = min(max(Self.sampleRate - samples.count, Self.sampleRate / 4), max(room, 0))
        let window = Array(samples.prefix(ASRConstants.maxModelSamples)) + [Float](repeating: 0, count: silent)
        let result = try await run(samples: window, language: hint.flatMap { Language(rawValue: $0.rawValue) })
        return result.text.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Share of real words in each text, judged by the macOS spelling dictionary of its language.
    /// Nil for a language without an installed dictionary; a text without words has none. The spell
    /// checker is used on the main thread, where AppKit expects it.
    @MainActor static func realWordShares(_ texts: [String], languages: [DictationLanguage]) -> [Double?] {
        let checker = NSSpellChecker.shared
        let available = checker.availableLanguages
        return zip(texts, languages).map { text, language in
            let code = language.rawValue
            guard available.contains(where: { $0 == code || $0.hasPrefix(code + "_") }) else { return nil }
            return LanguageChoice.realWordShare(text) { word in
                checker.checkSpelling(of: word, startingAt: 0, language: code, wrap: false,
                                      inSpellDocumentWithTag: 0, wordCount: nil).location == NSNotFound
            } ?? 0
        }
    }

    /// The decode's text after word boosting (unchanged when the dictionary is empty).
    public func boosted(_ decode: Decode, samples: [Float]) async -> String {
        guard let boosting, !decode.tokenTimings.isEmpty,
              boosting.hasCTCRescoringCandidates(text: decode.text, tokenTimings: decode.tokenTimings),
              let rescored = await boosting.rescore(text: decode.text, tokenTimings: decode.tokenTimings,
                                                    audioSamples: Self.padded(samples)),
              rescored.wasModified else { return decode.text }
        return rescored.text.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// Pads the audio after the last word so the model has room to write the closing mark: the
    /// model emits a sentence's full stop some time after the word ends, not on the word.
    ///
    /// Up to one model window (15 s) the padding is silence, as before. A longer take is cut into
    /// windows by FluidAudio, which ends the last window at the last frame louder than about
    /// -66 dBFS; digital silence after the speech is cut off there, so the decoder never sees it.
    /// Measured on 240 synthetic long takes per row, final mark present, old silent
    /// padding against 600 ms of quiet noise: English 74% to 100%, Russian 35% to 94%; with room
    /// tone under the speech, English 90% to 99%, Russian 73% to 85%. Short takes were 94% to 100%
    /// already. Noise at -60 dBFS is above that cut and below anything the model hears as speech;
    /// no words were added, 1000 and 1500 ms did no better, and decode time rose by 0 to 30 ms.
    /// Short takes keep silence: noise there once came back as an extra "Pfft."
    private static func padded(_ samples: [Float]) -> [Float] {
        let silent = max(sampleRate - samples.count, sampleRate / 4)
        if samples.count + silent <= ASRConstants.maxModelSamples {
            return samples + [Float](repeating: 0, count: silent)
        }
        return samples + quietTail
    }

    /// 600 ms of white noise at about -60 dBFS (RMS 0.001), from a fixed seed so a take always
    /// decodes the same way.
    private static let quietTail: [Float] = {
        var state: UInt64 = 0x5EED
        return (0..<(sampleRate * 6 / 10)).map { _ in
            state = state &* 6364136223846793005 &+ 1442695040888963407
            // Uniform in -1...1 has RMS 1/sqrt(3); scale to RMS 0.001.
            let uniform = Float(Int64(bitPattern: state >> 11) % 2_000_001 - 1_000_000) / 1_000_000
            return uniform * 0.001 * Float(3).squareRoot()
        }
    }()

    private func run(samples: [Float], language: Language?) async throws -> ASRResult {
        guard let manager else { throw ASRError.notInitialized }
        var state = TdtDecoderState.make(decoderLayers: decoderLayers)
        return try await manager.transcribe(samples, decoderState: &state, language: language)
    }

    /// The boosting terms for the dictionary: each written form of 3 or more characters, with its
    /// heard aliases.
    static func vocabulary(for entries: [DictionaryEntry]) -> [CustomVocabularyTerm] {
        entries.compactMap { entry -> CustomVocabularyTerm? in
            let written = entry.written.trimmingCharacters(in: .whitespacesAndNewlines)
            guard written.count >= 3 else { return nil }
            let aliases = entry.heardAliases
            return CustomVocabularyTerm(text: written, aliases: aliases.isEmpty ? nil : aliases)
        }
    }

    /// Terms and aliases both count: a changed alias alone must rebuild the session.
    static func sameVocabulary(_ a: [CustomVocabularyTerm], _ b: [CustomVocabularyTerm]) -> Bool {
        a.map(\.text) == b.map(\.text) && a.map(\.aliases) == b.map(\.aliases)
    }

    /// Sets the words to boost. Each entry's written form is the term and its heard aliases (the
    /// comma separated pieces of "Heard as") are its aliases.
    /// The CTC model is fetched on first use; an empty list turns boosting off.
    public func setBoostedWords(_ entries: [DictionaryEntry]) async {
        let terms = Self.vocabulary(for: entries)
        guard !Self.sameVocabulary(terms, boostedTerms) else { return }
        boostedTerms = terms
        guard !terms.isEmpty else { boosting = nil; return }
        do {
            if ctcModels == nil { ctcModels = try await CtcModels.downloadAndLoad() }
            // A newer call may have changed the words while the model loaded; that call builds.
            guard let ctcModels, Self.sameVocabulary(terms, boostedTerms) else { return }
            // Strict thresholds: in dictation most listed words are not in any given sentence, and
            // a wrong replacement of a correctly heard word costs more than a missed one.
            boosting = try await VocabularyBoostingSession(
                vocabulary: CustomVocabularyContext(terms: terms),
                ctcModels: ctcModels,
                thresholds: .init(cbw: 0, minSimilarity: 0.7))
        } catch {
            // Boosting is an extra; the plain replacement pairs still apply without it. Forgetting
            // the terms lets the next call try again (for example once the Mac is back online).
            boosting = nil
            boostedTerms = []
            NSLog("Word boosting unavailable: \(error.localizedDescription)")
        }
    }
}
