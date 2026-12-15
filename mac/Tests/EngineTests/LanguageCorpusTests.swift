// Test list, written before the code:
// - always: English and Russian sentences, including accented English and Russian with English
//   terms, come back in the spoken language with English and Russian selected
// - always: Russian with English terms keeps the terms in Latin letters ("iPhone", "FBS")
// - always: a single selected language runs one decode, as before
// - opt-in (LANGUAGE_CORPUS=1): the whole corpus and the held-out set, a confusion table per group,
//   the worst failures and the added time, with the target of 95 percent on takes of 4+ words
//
// The corpus audio comes from the macOS `say` voices, generated on the fly and deleted again.

import DictationCore
import DictationEngine
import Foundation
import Testing

@Suite(.serialized)
struct LanguageChoiceEngineTests {
    static let enRu: [DictationLanguage] = [.english, .russian]

    static func run(_ take: LanguageCorpus.Take, previous: (language: DictationLanguage, at: Date)? = nil) async throws -> Transcriber.Transcription? {
        guard let audio = try? EngineTests.speak(take.text, rate: take.rate, voice: take.voice), audio.count > 1600 else { return nil }
        return try await EngineTests.engine.transcribe(audio, languages: enRu, previous: previous)
    }

    @Test func spokenLanguageWins() async throws {
        try await EngineTests.ready()
        let takes = [
            LanguageCorpus.Take(group: "", voice: "Samantha", rate: 180, text: "Can you send me the final version of the script before lunch?", truth: .english),
            LanguageCorpus.Take(group: "", voice: "Milena (Russian (Russia))", rate: 170, text: "Damn, that sounds kind of cool, let me try it again.", truth: .english),
            LanguageCorpus.Take(group: "", voice: "Milena (Russian (Russia))", rate: 185, text: "Так, окей, давай разберёмся, что здесь вообще происходит.", truth: .russian),
            LanguageCorpus.Take(group: "", voice: "Milena (Russian (Russia))", rate: 185, text: "Заказы FBS пришли на триста сорок тысяч рублей.", truth: .russian),
        ]
        for take in takes {
            guard let result = try await Self.run(take) else { continue }
            print("LANG \(take.text) => \(result.decision?.language.rawValue ?? "-"): \(result.text)")
            #expect(result.decision?.language == take.truth, "\(take.text) => \(result.text)")
        }
    }

    @Test func englishTermsStayLatin() async throws {
        try await EngineTests.ready()
        let take = LanguageCorpus.Take(group: "", voice: "Milena (Russian (Russia))", rate: 185, text: "Купи iPhone 16 Pro, он стоит 1200 евро.", truth: .russian)
        guard let result = try await Self.run(take) else { return }
        print("LANG terms: \(result.text)")
        #expect(result.decision?.language == .russian)
        #expect(result.text.contains("iPhone"), "\(result.text)")
    }

    @Test func singleLanguageIsOneDecode() async throws {
        try await EngineTests.ready()
        let audio = try EngineTests.speak("Send it to me tomorrow.")
        let result = try await EngineTests.engine.transcribe(audio, languages: [.english], previous: nil)
        #expect(result.decodes == 1)
        #expect(result.decision == nil)
        #expect(result.text.lowercased().contains("tomorrow"))
        // English and German share the Latin decode: still one decode.
        let shared = try await EngineTests.engine.transcribe(audio, languages: [.english, .german], previous: nil)
        #expect(shared.decodes == 1)
    }

    /// The full measurement. Opt-in because it speaks and decodes about 450 takes (several minutes).
    @Test(.enabled(if: ProcessInfo.processInfo.environment["LANGUAGE_CORPUS"] == "1"))
    func corpus() async throws {
        try await EngineTests.ready()
        for (name, takes) in [("TUNING SET", LanguageCorpus.takes), ("HELD-OUT SET", LanguageCorpus.holdout)] {
            var table: [String: (right: Int, total: Int)] = [:]
            var order: [String] = []
            var failures: [String] = []
            var long = (right: 0, total: 0)
            var extra: [Double] = []
            for take in takes {
                guard let result = try await Self.run(take) else { continue }
                let right = result.decision?.language == take.truth
                if table[take.group] == nil { order.append(take.group) }
                table[take.group, default: (0, 0)].right += right ? 1 : 0
                table[take.group, default: (0, 0)].total += 1
                if take.words >= 4 { long.right += right ? 1 : 0; long.total += 1 }
                extra.append(result.choiceMilliseconds)
                if !right {
                    let scores = result.decision?.scores.map { String(format: "%@ %.2f", $0.language.rawValue, $0.total) }.joined(separator: ", ") ?? ""
                    failures.append("[\(take.voice)] \"\(take.text)\" => \(result.decision?.language.rawValue ?? "-") (\(scores)): \(result.text)")
                }
            }
            print("CORPUS \(name)")
            for group in order { print("CORPUS   \(group): \(table[group]!.right)/\(table[group]!.total)") }
            print(String(format: "CORPUS   4+ words: %d/%d (%.1f%%)", long.right, long.total, 100 * Double(long.right) / Double(max(long.total, 1))))
            let sorted = extra.sorted()
            if !sorted.isEmpty {
                print(String(format: "CORPUS   added ms: median %.0f, max %.0f", sorted[sorted.count / 2], sorted.last!))
            }
            for f in failures { print("CORPUS   FAIL \(f)") }
            #expect(Double(long.right) >= 0.95 * Double(long.total), "\(name): \(long.right)/\(long.total)")
        }

        // Added time on longer dictations: one decode versus the language choice.
        for (label, text, voice) in [
            ("5 s English", "Please send the draft to Anna before lunch today, and ask her what she thinks about the budget for next month.", "Samantha"),
            ("30 s English", String(repeating: "We tested the new recording setup this morning and the sound was clean, so the next step is to write the script and film the first take. ", count: 4), "Samantha"),
            ("30 s Russian", String(repeating: "Мы проверили новую запись сегодня утром, звук был чистый, так что дальше пишем сценарий и снимаем первый дубль. ", count: 4), "Milena (Russian (Russia))"),
        ] {
            let audio = try EngineTests.speak(text, voice: voice)
            var single = Double.infinity, both = Double.infinity
            for _ in 0..<3 {
                var t = Date()
                _ = try await EngineTests.engine.transcribe(audio, language: .english)
                single = min(single, Date().timeIntervalSince(t))
                t = Date()
                _ = try await EngineTests.engine.transcribe(audio, languages: Self.enRu, previous: nil)
                both = min(both, Date().timeIntervalSince(t))
            }
            print(String(format: "CORPUS timing %@ (%.1f s audio): one language %.0f ms, English + Russian %.0f ms, added %.0f ms",
                         label, Double(audio.count) / 16_000, single * 1000, both * 1000, (both - single) * 1000))
        }
    }
}
