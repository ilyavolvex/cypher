// Test list, written before the code. Every test writes into its own temporary folder.
// - the WAV is 16-bit PCM mono at 16 kHz with a correct header, and its samples read back as
//   the input within one 16-bit step; values beyond full scale are clipped
// - writing 25 takes leaves the newest 20, named by the stamp, oldest removed first
// - a file the feature did not write (another name, another extension) is never removed
// - two takes with the same stamp both stay

import Foundation
import Testing
@testable import DictationApp

struct DebugAudioTests {
    private func tempFolder() -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("cypher-debug-audio-\(UUID().uuidString)", isDirectory: true)
    }

    private func names(_ folder: URL) -> Set<String> {
        Set((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? [])
    }

    @Test func wavHeaderAndSamples() {
        let samples: [Float] = [0, 0.5, -0.5, 1, -1, 2, -2, 0.25]
        let data = DebugAudio.wav(samples, sampleRate: 16_000)
        func u32(_ at: Int) -> UInt32 { data.subdata(in: at..<at + 4).withUnsafeBytes { $0.loadUnaligned(as: UInt32.self) } }
        func u16(_ at: Int) -> UInt16 { data.subdata(in: at..<at + 2).withUnsafeBytes { $0.loadUnaligned(as: UInt16.self) } }
        #expect(String(decoding: data[0..<4], as: UTF8.self) == "RIFF")
        #expect(String(decoding: data[8..<12], as: UTF8.self) == "WAVE")
        #expect(u32(4) == UInt32(data.count - 8))
        #expect(u16(20) == 1 && u16(22) == 1)          // PCM, mono
        #expect(u32(24) == 16_000 && u32(28) == 32_000)
        #expect(u16(32) == 2 && u16(34) == 16)
        #expect(String(decoding: data[36..<40], as: UTF8.self) == "data")
        #expect(u32(40) == UInt32(samples.count * 2))
        let back = (0..<samples.count).map { Float(Int16(bitPattern: u16(44 + 2 * $0))) / 32767 }
        let clipped = samples.map { max(-1, min(1, $0)) }
        for (a, b) in zip(back, clipped) { #expect(abs(a - b) <= 1 / 32767) }
    }

    @Test func keepsTheNewestTwentyAndNothingElseIsTouched() throws {
        let folder = tempFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let foreign = ["notes.txt", "my-recording.wav", "2026-12-03T10:00:00.mp3"]
        for name in foreign { try Data("x".utf8).write(to: folder.appendingPathComponent(name)) }
        let stamps = (0..<25).map { String(format: "2026-12-03T10:%02d:00", $0) }
        for stamp in stamps {
            DebugAudio.write([0.1, 0.2], stamp: stamp, to: folder)
            // Distinct modification times, as real takes have.
            Thread.sleep(forTimeInterval: 0.01)
        }
        let expected = Set(stamps.suffix(20).map { "\($0).wav" }).union(foreign)
        #expect(names(folder) == expected)
    }

    @Test func sameStampKeepsBoth() {
        let folder = tempFolder()
        defer { try? FileManager.default.removeItem(at: folder) }
        DebugAudio.write([0.1], stamp: "2026-12-03T10:00:00", to: folder)
        DebugAudio.write([0.2], stamp: "2026-12-03T10:00:00", to: folder)
        #expect(names(folder) == ["2026-12-03T10:00:00.wav", "2026-12-03T10:00:00-2.wav"])
    }

    @Test func stampFromTheTimingLogIsAnOwnName() {
        #expect(DebugAudio.isOwnName(TimingLog.stamp() + ".wav"))
        #expect(!DebugAudio.isOwnName("notes.wav"))
    }
}
