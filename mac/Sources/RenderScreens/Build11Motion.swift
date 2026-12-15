import Foundation

/// The level meter as it was up to build-11, kept only for the development renders: the left
/// ("before") side of `RenderScreens pillv5` and the older `motion` videos. The app uses
/// `LevelMeter` in DictationCore.
///
/// Turns microphone levels into the seven bar heights of the recording pill.
///
/// The level is smoothed with a quick attack and a slower release, so the bars follow the voice
/// without twitching on every syllable. The centre bar shows the smoothed level now; each bar
/// further out shows it a little earlier, so a word visibly spreads outward and fades back.
/// Heights are continuous here; `BarSnapper` turns them into crisp whole pixels.
struct Build11LevelMeter: Sendable {
    static let barCount = 7
    /// Anything quieter counts as silence and the bars rest as dots.
    static let silenceDecibels: Float = -42
    /// This level and louder fills a bar completely.
    static let fullDecibels: Float = -15
    static let minHeight = 2.0
    static let maxHeight = 20.0

    /// Time constants, tuned by eye on recorded speech (see the pill motion videos):
    /// rise fast enough to feel live, fall slow enough that gaps between words do not flicker.
    static let attack = 0.06
    static let release = 0.28
    /// Delay between one bar and the next one out.
    static let spread = 0.08

    private var envelope = Double(Build11LevelMeter.silenceDecibels)
    private var target = Double(Build11LevelMeter.silenceDecibels)
    private var now = 0.0
    /// Recent envelope values with their times, newest last, for the delayed outer bars.
    private var trail: [(time: Double, value: Double)] = []

    init() {}

    /// Converts a linear RMS amplitude (0...1) to decibels full scale.
    static func decibels(rms: Float) -> Float {
        20 * log10(max(rms, 1e-7))
    }

    /// Bar height in points for a level, continuous between rest and full.
    static func height(forDecibels db: Float) -> Double {
        height(level: Double(db))
    }

    static func height(level db: Double) -> Double {
        let fraction = (db - Double(silenceDecibels)) / Double(fullDecibels - silenceDecibels)
        return minHeight + min(max(fraction, 0), 1) * (maxHeight - minHeight)
    }

    /// Feeds the level measured over the latest frame (RMS over that window, in dB).
    mutating func input(decibels db: Float) {
        target = max(Double(db), Double(Self.silenceDecibels))
    }

    /// Advances time by `dt` seconds.
    mutating func tick(dt: Double) {
        let tau = target > envelope ? Self.attack : Self.release
        envelope += (target - envelope) * (1 - exp(-dt / tau))
        now += dt
        trail.append((now, envelope))
        // Keep just enough history for the outermost bar.
        let horizon = now - Self.spread * Double(Self.barCount / 2) - 0.05
        if let firstKept = trail.firstIndex(where: { $0.time >= horizon }), firstKept > 1 {
            trail.removeFirst(firstKept - 1)
        }
    }

    /// The envelope as it was `delay` seconds ago, interpolated between frames.
    private func envelope(ago delay: Double) -> Double {
        let t = now - delay
        guard let last = trail.last else { return Double(Self.silenceDecibels) }
        if t >= last.time { return last.value }
        guard let after = trail.firstIndex(where: { $0.time >= t }) else { return last.value }
        if after == 0 { return trail[0].time - t < 1.0 / 30 ? trail[0].value : Double(Self.silenceDecibels) }
        let a = trail[after - 1], b = trail[after]
        let w = (t - a.time) / (b.time - a.time)
        return a.value + (b.value - a.value) * w
    }

    /// Heights in points for all bars, left to right.
    var barHeights: [Double] {
        let sides = (1...Self.barCount / 2).map { Self.height(level: envelope(ago: Double($0) * Self.spread)) }
        return sides.reversed() + [Self.height(level: envelope)] + sides
    }
}

/// Snaps continuous bar heights to whole device pixels, and only moves a bar when its target is
/// at least a full pixel away. That keeps edges crisp and stops a bar flickering between two
/// neighbouring pixel heights on a steady voice.
struct BarSnapper: Sendable {
    let scale: Double
    private var shown: [Double]

    init(scale: Double) {
        self.scale = scale
        shown = Array(repeating: Build11LevelMeter.minHeight, count: Build11LevelMeter.barCount)
    }

    mutating func snap(_ heights: [Double]) -> [Double] {
        for (i, h) in heights.enumerated() where i < shown.count {
            let target = max(h, Build11LevelMeter.minHeight)
            if abs(target - shown[i]) * scale >= 1 {
                shown[i] = max((target * scale).rounded() / scale, Build11LevelMeter.minHeight)
            }
        }
        return shown
    }
}

/// The build-11 mapping from meter output to bar heights (4 to 16 pt), kept with the meter above.
///
/// Turns the level meter's output into the seven bar heights and snaps them for drawing.
///
/// The meter's seven bars are already mirrored about the centre: the middle one shows the level
/// now and each bar further out an earlier moment, so a word spreads outward. The outer bars are
/// also scaled down a little so the row keeps a rounded outline.
struct Build11PillBars {
    static let minBarHeight = 4.0
    static let maxBarHeight = 16.0

    /// How much of its level each bar shows.
    private static let share = [0.6, 0.8, 0.95, 1, 0.95, 0.8, 0.6]

    /// Bars grow from the vertical centre, so a height must be an even number of device pixels
    /// for both ends to sit on pixel edges. This is that step in points.
    let step: Double
    private var shown = Array(repeating: Build11PillBars.minBarHeight, count: Build11LevelMeter.barCount)

    init(scale: Double) { step = 2 / scale }

    /// Continuous heights in points for the meter's seven bar heights.
    static func heights(meter: [Double]) -> [Double] {
        let range = Build11PillBars.maxBarHeight - Build11PillBars.minBarHeight
        return (0..<Build11LevelMeter.barCount).map { bar in
            let level = (meter[bar] - Build11LevelMeter.minHeight) / (Build11LevelMeter.maxHeight - Build11LevelMeter.minHeight)
            return Build11PillBars.minBarHeight + min(max(level, 0), 1) * share[bar] * range
        }
    }

    /// Snapped heights. A bar only moves when its target is three quarters of a step away, so a
    /// steady voice does not make it flicker between two neighbouring heights. Not a full step:
    /// the level only approaches silence and never lands on it, and a bar one step above rest
    /// would then never come back down.
    mutating func snap(_ heights: [Double]) -> [Double] {
        for (index, target) in heights.enumerated() where abs(target - shown[index]) >= 0.75 * step {
            shown[index] = max((target / step).rounded() * step, Build11PillBars.minBarHeight)
        }
        return shown
    }
}
