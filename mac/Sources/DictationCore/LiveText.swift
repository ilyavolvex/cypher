import Foundation

/// How the live text preview cuts a long take into windows. The speech model reads at most one
/// 15 s window at a time, and every decode costs about the same whatever its length (the engine
/// pads to a full window). So the take is cut into windows of up to 15 s: a finished window is
/// decoded once and kept, and only the window still growing is decoded again on every tick.
///
/// The cut is placed in the quietest 20 ms of the last 2 s before the 15 s mark, so it falls in a
/// pause between words when there is one and a word is rarely split between two windows.
public enum PreviewWindow {
    /// 15 s at 16 kHz: one model window.
    public static let samples = 240_000
    /// The stretch before the 15 s mark that the cut may fall in.
    public static let search = 32_000
    /// Loudness is compared in steps of this many samples (20 ms).
    public static let frame = 320

    /// Where a window that has reached `samples` ends, counted from the slice's start. The slice
    /// must hold at least `samples` samples.
    public static func cut(_ audio: ArraySlice<Float>) -> Int {
        let base = audio.startIndex
        let from = samples - search
        var best = samples
        var quietest = Float.infinity
        var start = from
        while start + frame <= samples {
            var energy: Float = 0
            for i in (base + start)..<(base + start + frame) { energy += audio[i] * audio[i] }
            // Strictly quieter only: of several equally quiet frames, the earliest wins, which
            // leaves the most room for the next window.
            if energy < quietest {
                quietest = energy
                best = start + frame / 2
            }
            start += frame
        }
        return best
    }
}

/// What the live text panel shows for a take: words that are not expected to change, then the
/// latest words that may. Display only; the pasted text never comes from here.
///
/// Finished windows are settled whole. In the growing window, the words that the last two decodes
/// agree on from its start are shown as settled too, so the dim tail is the few words still being
/// worked out rather than everything since the last window cut.
public struct LiveTextState: Sendable {
    public struct Display: Equatable, Sendable {
        public var settled: String
        public var tail: String

        public init(settled: String, tail: String) {
            self.settled = settled
            self.tail = tail
        }

        public var isEmpty: Bool { settled.isEmpty && tail.isEmpty }
    }

    /// Text of each finished window, in order.
    private var windows: [String] = []
    /// The previous decode of the growing window, to compare the next one against.
    private var previous: [String] = []

    public init() {}

    /// A window is finished: its text joins the settled part and the next window starts fresh.
    public mutating func settle(_ text: String) {
        windows.append(text)
        previous = []
    }

    /// The newest decode of the growing window.
    public mutating func update(window text: String) -> Display {
        let words = Self.words(text)
        let agreed = zip(previous, words).prefix { Self.key($0) == Self.key($1) }.count
        previous = words
        let settled = (windows + [words.prefix(agreed).joined(separator: " ")]).filter { !$0.isEmpty }
        return Display(settled: settled.joined(separator: " "), tail: words.dropFirst(agreed).joined(separator: " "))
    }

    private static func words(_ text: String) -> [String] {
        text.split(whereSeparator: \.isWhitespace).map(String.init)
    }

    /// A word without case and punctuation, so "there" and "There," count as the same word.
    private static func key(_ word: String) -> String {
        String(word.lowercased().unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) }.map(Character.init))
    }
}

/// When the next preview tick runs: about once a second, and never back to back, so a slow Mac
/// is not kept busy decoding without a break.
public enum LivePreviewTiming {
    public static let interval: TimeInterval = 1
    public static let minimumRest: TimeInterval = 0.25

    /// Seconds to wait after a tick that took `duration`.
    public static func wait(afterTickTook duration: TimeInterval) -> TimeInterval {
        max(minimumRest, interval - duration)
    }
}
