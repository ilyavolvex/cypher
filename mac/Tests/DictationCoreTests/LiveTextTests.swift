// Test list, written before the code:
// Window cut:
// - a window is one model window, 15 s at 16 kHz
// - the cut lands in the quietest 20 ms of the last 2 s before the 15 s mark
// - with a pause placed in that span, the cut is inside the pause
// - with a pause placed earlier (outside the span), the cut ignores it and stays in the span
// - the cut never goes past the 15 s mark and never before the span, also for flat audio
// Settled and tail:
// - the first decode of a window is all tail (nothing agreed yet)
// - words that two decodes in a row agree on, from the start, are settled; the rest is tail;
//   case and punctuation do not count as a change
// - a changed early word moves everything after it back to the tail
// - a finished window is settled whole, and the next window starts with no agreement
// - settled windows and the agreed words join with single spaces, empty parts leave no spaces
// - the preview's tick timing: about one second apart, never closer than the rest gap

import Testing
@testable import DictationCore

struct LiveTextTests {
    static let rate = 16_000

    /// Speech-like noise at `level` with a silent stretch from `pauseAt` for `pause` seconds.
    static func audio(seconds: Double, pauseAt: Double? = nil, pause: Double = 0.2, level: Float = 0.3) -> [Float] {
        var state: UInt32 = 1
        return (0..<Int(seconds * Double(rate))).map { i in
            let t = Double(i) / Double(rate)
            if let p = pauseAt, t >= p, t < p + pause { return 0 }
            state = state &* 1_664_525 &+ 1_013_904_223
            return (Float(state >> 8) / Float(1 << 24) * 2 - 1) * level
        }
    }

    @Test func windowIsOneModelWindow() {
        #expect(PreviewWindow.samples == 15 * 16_000)
        #expect(PreviewWindow.search == 2 * 16_000)
    }

    @Test func cutFindsThePause() {
        let a = Self.audio(seconds: 16, pauseAt: 13.6)
        let cut = PreviewWindow.cut(a[...])
        let seconds = Double(cut) / Double(Self.rate)
        #expect(seconds >= 13.6 && seconds <= 13.8, "cut at \(seconds) s")
    }

    @Test func cutIgnoresPauseOutsideTheSpan() {
        let a = Self.audio(seconds: 16, pauseAt: 10)
        let cut = PreviewWindow.cut(a[...])
        #expect(cut >= PreviewWindow.samples - PreviewWindow.search && cut <= PreviewWindow.samples)
    }

    @Test func cutStaysInsideTheSpan() {
        for a in [[Float](repeating: 0, count: 17 * Self.rate), Self.audio(seconds: 15), Self.audio(seconds: 20)] {
            let cut = PreviewWindow.cut(a[...])
            #expect(cut >= PreviewWindow.samples - PreviewWindow.search && cut <= PreviewWindow.samples)
        }
    }

    @Test func cutWorksOnASliceThatDoesNotStartAtZero() {
        let a = Self.audio(seconds: 5) + Self.audio(seconds: 16, pauseAt: 14)
        let slice = a[(5 * Self.rate)...]
        let cut = PreviewWindow.cut(slice)
        let seconds = Double(cut) / Double(Self.rate)
        #expect(seconds >= 14 && seconds <= 14.2, "cut at \(seconds) s")
    }

    @Test func firstDecodeIsAllTail() {
        var s = LiveTextState()
        #expect(s.update(window: "Hello there") == .init(settled: "", tail: "Hello there"))
    }

    @Test func agreedWordsSettle() {
        var s = LiveTextState()
        _ = s.update(window: "Hello there my")
        // Compared without case and punctuation, so a comma the model adds does not unsettle a word.
        #expect(s.update(window: "Hello there, my friend") == .init(settled: "Hello there, my", tail: "friend"))
        #expect(s.update(window: "Hello there, my friend, how") == .init(settled: "Hello there, my friend,", tail: "how"))
    }

    @Test func changedEarlyWordMovesBackToTail() {
        var s = LiveTextState()
        _ = s.update(window: "I scream for")
        _ = s.update(window: "I scream for ice")
        #expect(s.update(window: "Ice cream for ice cream") == .init(settled: "", tail: "Ice cream for ice cream"))
    }

    @Test func finishedWindowSettlesWhole() {
        var s = LiveTextState()
        _ = s.update(window: "First part of the")
        s.settle("First part of the take.")
        #expect(s.update(window: "Second") == .init(settled: "First part of the take.", tail: "Second"))
        #expect(s.update(window: "Second part") == .init(settled: "First part of the take. Second", tail: "part"))
    }

    @Test func emptyPartsLeaveNoSpaces() {
        var s = LiveTextState()
        s.settle("")
        s.settle("One.")
        #expect(s.update(window: "") == .init(settled: "One.", tail: ""))
        #expect(LiveTextState.Display(settled: "", tail: "").isEmpty)
    }

    @Test func tickSpacing() {
        // A quick decode waits for the second to be up; a slow one is followed after a short rest.
        #expect(LivePreviewTiming.wait(afterTickTook: 0.25) == 0.75)
        #expect(LivePreviewTiming.wait(afterTickTook: 0.95) == LivePreviewTiming.minimumRest)
        #expect(LivePreviewTiming.wait(afterTickTook: 3) == LivePreviewTiming.minimumRest)
    }
}
