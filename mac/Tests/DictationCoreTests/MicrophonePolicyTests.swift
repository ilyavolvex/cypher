// Test list, written before the code:
// Device choice (table: user choice, connected devices, system default -> device used)
// - Automatic follows the system default, also when that default is Bluetooth (AirPods)
// - an explicit choice is used while connected, whatever the default is
// - an explicit choice that is unplugged falls back to the system default
// - a system default that is not an input any more falls back to the first connected input
// - nothing connected: no device
// Start gate
// - waits after key down; the click comes once, on the first audio
// - key up after the click finishes; key up before any audio discards
// - times out only while waiting, after the timeout
// - every dictation starts fresh

import Testing
@testable import DictationCore

struct MicrophonePolicyTests {
    struct Row: Sendable, CustomTestStringConvertible {
        let preferred: String?
        let connected: [String]
        let systemDefault: String?
        let expected: String?
        var testDescription: String { "\(preferred ?? "Automatic") / default \(systemDefault ?? "none") -> \(expected ?? "none")" }
    }

    static let table: [Row] = [
        Row(preferred: nil, connected: ["builtin", "airpods"], systemDefault: "airpods", expected: "airpods"),
        Row(preferred: nil, connected: ["builtin", "airpods"], systemDefault: "builtin", expected: "builtin"),
        Row(preferred: nil, connected: ["usb"], systemDefault: "usb", expected: "usb"),
        Row(preferred: "usb", connected: ["builtin", "airpods", "usb"], systemDefault: "airpods", expected: "usb"),
        Row(preferred: "airpods", connected: ["builtin", "airpods"], systemDefault: "builtin", expected: "airpods"),
        Row(preferred: "usb", connected: ["builtin", "airpods"], systemDefault: "airpods", expected: "airpods"),
        Row(preferred: nil, connected: ["builtin"], systemDefault: "gone", expected: "builtin"),
        Row(preferred: nil, connected: ["builtin"], systemDefault: nil, expected: "builtin"),
        Row(preferred: "usb", connected: [], systemDefault: nil, expected: nil),
    ]

    @Test(arguments: table) func choice(_ row: Row) {
        #expect(MicrophonePolicy.choose(preferredUID: row.preferred, connectedUIDs: row.connected,
                                        systemDefaultUID: row.systemDefault) == row.expected)
    }

    @Test func automaticIsTheSystemDefault() {
        for system in ["airpods", "builtin", "usb"] {
            #expect(MicrophonePolicy.choose(preferredUID: nil, connectedUIDs: ["builtin", "airpods", "usb"],
                                            systemDefaultUID: system) == system)
        }
    }
}

struct StartGateTests {
    @Test func clicksOnceOnFirstAudio() {
        var gate = StartGate()
        gate.begin(at: 10)
        #expect(gate.phase == .waiting(since: 10))
        let clicked = gate.audioFlowing()
        #expect(clicked)
        let clickedAgain = gate.audioFlowing()
        #expect(!clickedAgain)
        #expect(gate.phase == .listening)
    }

    @Test func keyUpAfterClickFinishes() {
        var gate = StartGate()
        gate.begin(at: 0)
        _ = gate.audioFlowing()
        let finished = gate.end() == .finish
        #expect(finished)
        #expect(gate.phase == .idle)
    }

    @Test func keyUpBeforeAudioDiscards() {
        var gate = StartGate()
        gate.begin(at: 0)
        let discarded = gate.end() == .discard
        #expect(discarded)
        // Audio that shows up after the key was released must not click.
        let lateClick = gate.audioFlowing()
        #expect(!lateClick)
    }

    @Test func timesOutOnlyWhileWaiting() {
        var gate = StartGate()
        #expect(!gate.timedOut(at: 100))
        gate.begin(at: 1)
        #expect(!gate.timedOut(at: 1 + StartGate.timeout - 0.01))
        #expect(gate.timedOut(at: 1 + StartGate.timeout))
        _ = gate.audioFlowing()
        #expect(!gate.timedOut(at: 100))
    }

    @Test func everyDictationStartsFresh() {
        var gate = StartGate()
        gate.begin(at: 0)
        _ = gate.audioFlowing()
        _ = gate.end()
        gate.begin(at: 5)
        #expect(gate.phase == .waiting(since: 5))
        let clicked = gate.audioFlowing()
        #expect(clicked)
    }
}
