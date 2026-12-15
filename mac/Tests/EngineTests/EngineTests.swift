// Test list, written before the code:
// - a sentence spoken by the system voice comes back with its words (no microphone needed)
// - silence comes back empty, not as invented words
// - a very short clip does not throw (the engine pads it)
// - word boosting with a dictionary does not damage an ordinary sentence
// - sentences, a question mark and sentence capitals come back intact through engine and tidy
// - the setting offers exactly the languages the engine's hint accepts
// - English speech with the English hint has no Cyrillic letters
// - reproduction: English read by the Ukrainian and Russian system voices comes back in Cyrillic
//   without a hint and in Latin letters with the English hint
// - timing: transcription time for about 5 s and about 30 s of speech, printed for the report
// - live text: the final text of a take is byte-identical with and without preview decodes run
//   before and alongside it (one alphabet and two), and the decision is the same
// - live text: a preview decode is skipped while a final transcription runs
// - live text: a final started while a preview decode is in flight waits for it, and its text is
//   byte-identical to the same final with no preview (forced overlap, several rounds)
// - a model already on disk loads without ever reporting a download: the interface opens the
//   setup window for a download, so a cached load must stay "loading" until ready
// - live text cost: wall and CPU time of a preview decode of 1, 5 and 15 s, and how much a
//   preview decode already running at key up delays the final decode, printed for the report
//
// The first run downloads the model (about 460 MB) into FluidAudio's cache.

import AVFoundation
import DictationCore
import DictationEngine
import Foundation
import Testing

@Suite(.serialized)
struct EngineTests {
    static let engine = Transcriber()

    /// Speaks `text` with the macOS `say` command into a 16 kHz float WAV and returns its samples.
    static func speak(_ text: String, rate: Int = 180, voice: String? = nil) throws -> [Float] {
        let url = FileManager.default.temporaryDirectory.appendingPathComponent("engine-\(UUID().uuidString).wav")
        defer { try? FileManager.default.removeItem(at: url) }
        let say = Process()
        say.executableURL = URL(fileURLWithPath: "/usr/bin/say")
        say.arguments = (voice.map { ["-v", $0] } ?? []) + ["-r", String(rate), "-o", url.path, "--data-format=LEF32@16000", text]
        try say.run()
        say.waitUntilExit()
        let file = try AVAudioFile(forReading: url)
        let buffer = AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length))!
        try file.read(into: buffer)
        return Array(UnsafeBufferPointer(start: buffer.floatChannelData![0], count: Int(buffer.frameLength)))
    }

    static func words(_ text: String) -> Set<String> {
        Set(text.lowercased().components(separatedBy: CharacterSet.letters.inverted).filter { !$0.isEmpty })
    }

    /// Every phase the shared engine reported while it loaded, whichever test loaded it first.
    static let loadPhases = PhaseLog()

    static func ready() async throws {
        try await engine.prepare { loadPhases.add($0) }
    }

    /// Reproduces the setup window that opened at every launch: FluidAudio reports its cached
    /// fast path as a finished download step, which the app showed as a running download.
    @Test func cachedLoadNeverReportsDownloading() async throws {
        try await Self.ready()
        let log = Self.loadPhases.all
        // The first phase says whether the model was on disk when the load began; a first run
        // that really downloads it is allowed its progress.
        guard log.first == .loading else { return }
        let downloads = log.filter { if case .downloading = $0 { true } else { false } }
        #expect(downloads.isEmpty, "cached load reported \(downloads)")
        #expect(log.last == .ready)
    }

    @Test func spokenSentenceComesBack() async throws {
        try await Self.ready()
        let audio = try Self.speak("The quick brown fox jumps over the lazy dog near the river bank.")
        let text = try await Self.engine.transcribe(audio, language: .english)
        print("ENGINE spoken: \(text)")
        let heard = Self.words(text)
        for word in ["quick", "brown", "fox", "jumps", "lazy", "dog", "river"] {
            #expect(heard.contains(word), "missing \(word) in \(text)")
        }
    }

    /// Sentences, a question and capitals must survive the whole text path (engine, then tidy).
    @Test func punctuationAndCapitals() async throws {
        try await Self.ready()
        let input = "We finished the edit this morning. Can you send the file to Anna before lunch? Thanks, that helps a lot."
        // The system voice barely pauses between sentences; a person does. A short pause at each
        // sentence end (as in natural speech) is what lets the model place full stops.
        let spoken = input
            .replacingOccurrences(of: ". ", with: ". [[slnc 350]] ")
            .replacingOccurrences(of: "? ", with: "? [[slnc 350]] ")
        let audio = try Self.speak(spoken)
        let raw = try await Self.engine.transcribe(audio, language: .english)
        let text = TextTidy.apply(raw)
        let unpaused = TextTidy.apply(try await Self.engine.transcribe(try Self.speak(input), language: .english))
        print("ENGINE punctuation no pauses: \(unpaused)")
        print("ENGINE punctuation in:  \(input)")
        print("ENGINE punctuation out: \(text)")
        #expect(text.contains("?"), "no question mark in \(text)")
        let fullStops = text.filter { $0 == "." }.count
        #expect(fullStops >= 2, "missing full stops in \(text)")
        #expect(text.contains("Anna"))
        // Every sentence starts with a capital letter.
        let starts = text.split(whereSeparator: { ".?!".contains($0) }).compactMap { $0.trimmingCharacters(in: .whitespaces).first }
        let allCapitalised = starts.allSatisfy { $0.isUppercase }
        #expect(allCapitalised, "lower-case sentence start in \(text)")
        #expect(starts.count >= 3)
        #expect(raw == text, "tidy changed clean engine text")
    }

    /// A long take (over one 15 s model window) must still end with the model's full stop.
    /// Reproduction: with silent padding FluidAudio cut the padding off the last window and about
    /// a quarter of such English takes ended on a bare word (build-15 experiments).
    @Test func longTakeKeepsFinalMark() async throws {
        try await Self.ready()
        func trimmed(_ s: [Float]) -> [Float] {
            guard let first = s.firstIndex(where: { abs($0) > 0.005 }), let last = s.lastIndex(where: { abs($0) > 0.005 }) else { return s }
            return Array(s[first...last])
        }
        let talk = [
            "so today I want to talk about the dictation app and how it works on the laptop",
            "the idea is simple you hold a key you speak and the text appears where the cursor is",
            "I have been using it every day for a couple of weeks and it is getting really good",
            "there are still some small problems with punctuation and with the way it joins text",
            "the model is fast it runs on the neural engine and it does not need the internet at all",
        ]
        var stream: [Float] = []
        for line in talk + talk + talk { stream += trimmed(try Self.speak(line, rate: 200)) + [Float](repeating: 0, count: 1_920) }
        let final = trimmed(try Self.speak("It is not like super long but just a bit longer", rate: 200))
        var closed = 0
        let seconds = [16, 25, 28, 31, 37, 43, 52, 61].filter { $0 * 16_000 <= stream.count }
        for s in seconds {
            // 250 ms pause before the last sentence, 150 ms of the recorder's tail after it.
            let take = Array(stream.prefix(s * 16_000)) + [Float](repeating: 0, count: 4_000) + final + [Float](repeating: 0, count: 2_400)
            let text = try await Self.engine.transcribe(take, language: .english)
            print("ENGINE long take \(s) s: ...\(text.suffix(50))")
            if let last = text.last, ".?!".contains(last) { closed += 1 }
        }
        #expect(seconds.count >= 6)
        #expect(closed >= seconds.count - 1, "\(closed) of \(seconds.count) long takes ended with a mark")
    }

    static func hasCyrillic(_ text: String) -> Bool {
        text.unicodeScalars.contains { (0x0400...0x052F).contains($0.value) }
    }

    /// The setting offers the model's 25 languages, each one a hint the engine accepts, in the
    /// engine's alphabets. The engine's hint list is longer by three (Bosnian, Belarusian,
    /// Serbian): it filters by alphabet and knows those alphabets, but the model was never
    /// trained on those languages, so the setting must not offer them.
    @Test func settingMatchesEngineLanguages() {
        let offered = Set(DictationLanguage.allCases.map(\.rawValue))
        #expect(offered.count == 25)
        #expect(offered.isSubset(of: Transcriber.supportedHints))
        #expect(Transcriber.supportedHints.subtracting(offered) == ["bs", "be", "sr"])
        for language in DictationLanguage.allCases {
            #expect(Transcriber.engineScript(language) == language.script.rawValue, "\(language)")
        }
    }

    /// English speech with the English hint never comes back in Cyrillic.
    @Test func englishHintKeepsLatin() async throws {
        try await Self.ready()
        let audio = try Self.speak("Bro, do you get it? Post it on the app, then send me the link.")
        let text = try await Self.engine.transcribe(audio, language: .english)
        print("ENGINE english hint: \(text)")
        #expect(!text.isEmpty)
        #expect(!Self.hasCyrillic(text), "Cyrillic in \(text)")
    }

    /// Accented English that the unhinted model wrote in Cyrillic when this test was written
    /// (Lesya: "Броу, до аугет." and "И донт но, ми эбиляйтер."; Milena: "Хлозай.").
    @Test func englishHintFixesCyrillicOnAccentedEnglish() async throws {
        try await Self.ready()
        let cases: [(String, Int, String)] = [
            ("Lesya", 150, "Bro, do you get it?"),
            ("Lesya", 150, "I don't know, maybe later."),
            ("Lesya", 150, "Send it to me tomorrow."),
            ("Milena", 200, "Hello there."),
        ]
        var plainCyrillic = 0
        var spoken = 0
        for (voice, rate, sentence) in cases {
            // Voices are optional downloads; a Mac without them skips that case.
            guard let audio = try? Self.speak(sentence, rate: rate, voice: voice), !audio.isEmpty else { continue }
            spoken += 1
            let plain = try await Self.engine.transcribe(audio, language: nil)
            let hinted = try await Self.engine.transcribe(audio, language: .english)
            print("ENGINE script [\(voice)] \(sentence) => automatic: \(plain) | english: \(hinted)")
            if Self.hasCyrillic(plain) { plainCyrillic += 1 }
            #expect(!Self.hasCyrillic(hinted), "Cyrillic with the English hint: \(hinted)")
        }
        if spoken > 0 { #expect(plainCyrillic > 0, "no case reproduced Cyrillic without a hint") }
    }

    @Test func silenceIsEmpty() async throws {
        try await Self.ready()
        let text = try await Self.engine.transcribe([Float](repeating: 0, count: 16_000 * 2), language: .english)
        #expect(text.isEmpty, "got \(text)")
    }

    @Test func shortClipDoesNotThrow() async throws {
        try await Self.ready()
        _ = try await Self.engine.transcribe([Float](repeating: 0, count: 1_600), language: .english)
    }

    @Test func timings() async throws {
        try await Self.ready()
        let five = try Self.speak("Please send the draft to Anna before lunch today, and ask her what she thinks about the budget for next month.")
        let thirty = try Self.speak(String(repeating: "We tested the new recording setup this morning and the sound was clean, so the next step is to write the script and film the first take. ", count: 4))
        for (label, audio) in [("5s", five), ("30s", thirty)] {
            var best = Double.infinity
            for _ in 0..<3 {
                let start = Date()
                let text = try await Self.engine.transcribe(audio, language: .english)
                best = min(best, Date().timeIntervalSince(start))
                #expect(!text.isEmpty)
            }
            print(String(format: "ENGINE timing %@: audio %.1f s, transcription %.0f ms (best of 3)", label, Double(audio.count) / 16_000, best * 1000))
        }
    }

    @Test func boostingKeepsOrdinaryText() async throws {
        try await Self.ready()
        await Self.engine.setBoostedWords([
            DictionaryEntry(written: "Acme", heard: "akme"),
            DictionaryEntry(written: "Parakeet"),
            DictionaryEntry(written: "Kubernetes"),
        ])
        let audio = try Self.speak("I deploy the service with Kubernetes every morning before coffee.")
        let start = Date()
        let text = try await Self.engine.transcribe(audio, language: .english)
        print(String(format: "ENGINE boosted (%.0f ms): %@", Date().timeIntervalSince(start) * 1000, text))
        let heard = Self.words(text)
        for word in ["deploy", "service", "kubernetes", "morning", "coffee"] {
            #expect(heard.contains(word), "missing \(word) in \(text)")
        }
        await Self.engine.setBoostedWords([])
    }

    // MARK: Live text

    /// About 40 s of plain talk, longer than two model windows.
    static func longTalk() throws -> [Float] {
        let lines = [
            "so today I want to talk about the dictation app and how it works on the laptop",
            "the idea is simple you hold a key you speak and the text appears where the cursor is",
            "I have been using it every day for a couple of weeks and it is getting really good",
            "there are still some small problems with punctuation and with the way it joins text",
            "the model is fast it runs on the neural engine and it does not need the internet at all",
        ]
        var audio: [Float] = []
        for line in lines + lines { audio += try speak(line, rate: 190) + [Float](repeating: 0, count: 4_000) }
        return audio
    }

    /// The preview's decodes of a take, the way the app's ticks make them: one per second of
    /// audio, finished 15 s windows once, the growing window each time.
    static func previewTicks(_ take: [Float], hint: DictationLanguage?) async throws -> [String] {
        var shown: [String] = []
        var start = 0
        var end = 16_000
        while end <= take.count {
            var window = Array(take[start..<end])
            while window.count >= PreviewWindow.samples {
                let cut = PreviewWindow.cut(window[...])
                _ = try await engine.previewDecode(Array(window[..<cut]), hint: hint)
                start += cut
                window = Array(take[start..<end])
            }
            if let text = try await engine.previewDecode(window, hint: hint) { shown.append(text) }
            end += 16_000
        }
        return shown
    }

    @Test func liveTextLeavesFinalTextUnchanged() async throws {
        try await Self.ready()
        let take = try Self.longTalk()
        for languages in [[DictationLanguage.english], [.english, .russian]] {
            let off = try await Self.engine.transcribe(take, languages: languages, previous: nil)
            let shown = try await Self.previewTicks(take, hint: .english)
            // A tick that was running at key up, and the final decode right behind it.
            async let tick = Self.engine.previewDecode(Array(take.suffix(PreviewWindow.samples)), hint: .english)
            let on = try await Self.engine.transcribe(take, languages: languages, previous: nil)
            _ = try await tick
            let again = try await Self.engine.transcribe(take, languages: languages, previous: nil)
            print("ENGINE live text \(languages.map(\.rawValue)): \(shown.count) ticks, last preview: ...\(shown.last?.suffix(60) ?? "")")
            print("ENGINE live text final: ...\(on.text.suffix(60))")
            for i in [0, 4, 14, 15, 16, 29, 30, 31, shown.count - 1] where i < shown.count { print("ENGINE live text tick \(i + 1): \(shown[i])") }
            #expect(shown.filter(\.isEmpty).count <= 2, "empty previews: \(shown.filter(\.isEmpty).count) of \(shown.count)")
            #expect(Array(on.text.utf8) == Array(off.text.utf8), "final text changed with the preview: \(off.text) | \(on.text)")
            #expect(Array(again.text.utf8) == Array(off.text.utf8))
            #expect(on.decision?.language == off.decision?.language)
        }
    }

    /// Starts a preview decode of a full window and returns once it is inside the engine.
    static func previewInFlight(_ audio: [Float]) async throws -> Task<String?, Error> {
        let tick = Task { try await engine.previewDecode(audio, hint: .english) }
        while !(await engine.previewInFlight) { await Task.yield() }
        return tick
    }

    @Test func finalWaitsForPreviewInFlight() async throws {
        try await Self.ready()
        let take = try Self.longTalk()
        let final = Array(take.prefix(20 * 16_000))
        let window = Array(take.suffix(PreviewWindow.samples))
        for languages in [[DictationLanguage.english], [.english, .russian]] {
            let alone = try await Self.engine.transcribe(final, languages: languages, previous: nil)
            for _ in 0..<3 {
                let tick = try await Self.previewInFlight(window)
                let overlapped = try await Self.engine.transcribe(final, languages: languages, previous: nil)
                let preview = try await tick.value
                #expect(preview?.isEmpty == false)
                #expect(Array(overlapped.text.utf8) == Array(alone.text.utf8), "\(alone.text) | \(overlapped.text)")
                #expect(overlapped.decision?.language == alone.decision?.language)
            }
        }
    }

    @Test func previewSkipsWhileFinalRuns() async throws {
        try await Self.ready()
        let take = try Self.longTalk()
        async let final = Self.engine.transcribe(take, languages: [.english], previous: nil)
        // Give the final a moment to start, then ask for a preview: it must not decode.
        try await Task.sleep(for: .milliseconds(30))
        let skipped = try await Self.engine.previewDecode(Array(take.prefix(5 * 16_000)), hint: .english)
        _ = try await final
        #expect(skipped == nil)
        let after = try await Self.engine.previewDecode(Array(take.prefix(5 * 16_000)), hint: .english)
        #expect(after?.isEmpty == false)
    }

    /// CPU seconds this process has used so far, user and system.
    static func cpuSeconds() -> Double {
        var usage = rusage()
        getrusage(RUSAGE_SELF, &usage)
        func seconds(_ t: timeval) -> Double { Double(t.tv_sec) + Double(t.tv_usec) / 1_000_000 }
        return seconds(usage.ru_utime) + seconds(usage.ru_stime)
    }

    @Test func liveTextCost() async throws {
        try await Self.ready()
        let take = try Self.longTalk()
        for seconds in [1, 5, 15] {
            let window = Array(take.prefix(seconds * 16_000))
            var walls: [Double] = [], cpus: [Double] = []
            for _ in 0..<5 {
                let cpu = Self.cpuSeconds(), wall = Date()
                _ = try await Self.engine.previewDecode(window, hint: .english)
                walls.append(Date().timeIntervalSince(wall))
                cpus.append(Self.cpuSeconds() - cpu)
            }
            print(String(format: "ENGINE live text tick %2d s window: wall %.0f ms (median of 5), CPU %.0f ms", seconds,
                         walls.sorted()[2] * 1000, cpus.sorted()[2] * 1000))
        }
        // Key up: the final decode of a 10 s take, alone and behind a preview decode of a full
        // window that started at key up (worst case), and one that started 150 ms earlier (the
        // recorder's tail after key up runs first in the app).
        let final = Array(take.prefix(10 * 16_000))
        let tickWindow = Array(take.prefix(PreviewWindow.samples))
        func timedFinal() async throws -> Double {
            let start = Date()
            _ = try await Self.engine.transcribe(final, languages: [.english], previous: nil)
            return Date().timeIntervalSince(start)
        }
        var alone: [Double] = [], behind: [Double] = [], afterTail: [Double] = []
        for _ in 0..<5 {
            alone.append(try await timedFinal())
            // Worst case: a preview decode of a full window is already inside the engine.
            let tick = try await Self.previewInFlight(tickWindow)
            behind.append(try await timedFinal())
            _ = try await tick.value
            async let early = Self.engine.previewDecode(tickWindow, hint: .english)
            try await Task.sleep(for: .milliseconds(150))
            afterTail.append(try await timedFinal())
            _ = try await early
        }
        let a = alone.sorted()[2], b = behind.sorted()[2], c = afterTail.sorted()[2]
        print(String(format: "ENGINE live text key up: final of 10 s alone %.0f ms, with a tick in flight at key up %.0f ms (+%.0f), with a tick started 150 ms before %.0f ms (+%.0f), medians of 5",
                     a * 1000, b * 1000, (b - a) * 1000, c * 1000, (c - a) * 1000))
    }

    /// Opt-in (DOWNLOAD_TEST=1): downloads a fresh copy of the model into .build and checks the
    /// phases the interface shows: download progress rising to 100%, then loading, then ready.
    @Test(.enabled(if: ProcessInfo.processInfo.environment["DOWNLOAD_TEST"] == "1"))
    func freshDownloadReportsProgress() async throws {
        let dir = URL(fileURLWithPath: #filePath).deletingLastPathComponent()
            .appendingPathComponent("../../.build/download-test/parakeet-tdt-0.6b-v3").standardized
        let fresh = Transcriber(modelDirectory: dir)
        #expect(await !fresh.isModelDownloaded)
        let phases = PhaseLog()
        let start = Date()
        try await fresh.prepare { phases.add($0) }
        let log = phases.all
        let fractions = log.compactMap { if case .downloading(let f) = $0 { f } else { nil } }
        print(String(format: "ENGINE download: %.0f s, %d progress updates, max %.2f, last phase %@", Date().timeIntervalSince(start), fractions.count, fractions.max() ?? -1, String(describing: log.last!)))
        #expect(fractions.count > 5)
        #expect((fractions.max() ?? 0) > 0.95)
        #expect(log.last == .ready)
        #expect(log.contains(.loading))
        let text = try await fresh.transcribe(try Self.speak("Download works."), language: .english)
        #expect(text.lowercased().contains("download"))
    }
}

final class PhaseLog: @unchecked Sendable {
    private let lock = NSLock()
    private var phases: [ModelPhase] = []
    func add(_ p: ModelPhase) { lock.withLock { phases.append(p) } }
    var all: [ModelPhase] { lock.withLock { phases } }
}
