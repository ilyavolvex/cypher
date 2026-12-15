import Foundation

/// The level meter of build-12, kept only for the development renders (the middle column of
/// `RenderScreens pillv6` and the pill-v4 video). The app uses `LevelMeter` in DictationCore.
///
/// Turns microphone levels into how far each of the pill's seven bars is raised (0 at rest, 1 at
/// full height).
///
/// A fixed decibel window cannot do this: the same sentence arrives 20 dB apart depending on the
/// microphone, its gain and how far away the speaker sits, and with a window wide enough for all
/// of them an ordinary voice only ever uses the lower half of the bars. So the window follows the
/// speaker. Its top tracks the recent peaks of the voice and its bottom stays clear of the room's
/// noise; within it the level is read in decibels, which is how loudness is heard.
///
/// The motion on top of that is one envelope with a fast attack and a slower release. All seven
/// bars show that one envelope, scaled to an arch, so the row moves as a single shape.
struct Build12LevelMeter: Sendable {
    static let barCount = 7
    /// Quieter than this counts as silence when the recorder adds up how much of a take was
    /// voiced. The bars do not use it; their floor adapts (see `Range`).
    static let silenceDecibels: Float = -42

    /// The window the level is read in, in dBFS. Kept from one dictation to the next (see
    /// `init(range:)`) so the first word of a take is already shown at the right size.
    struct Range: Sendable, Equatable {
        /// Follows the loudest recent speech.
        var peak: Double
        /// Follows the quietest recent sound: the room.
        var noise: Double

        init(peak: Double, noise: Double) {
            self.peak = peak
            self.noise = noise
        }

        /// A guess for the very first dictation: a normal voice at a laptop microphone.
        static let typical = Range(peak: -26, noise: -60)

        /// The level that raises the centre bar fully. A little under the peak, so stressed
        /// syllables reach the top instead of only the single loudest one.
        var full: Double { peak - Build12LevelMeter.headroom }

        /// The level at and below which the bars rest. Normally `span` under `full`; higher when
        /// the room is noisy, so that noise stays under it; but never so high that speech has
        /// less than `narrowestSpan` to move in.
        var floor: Double {
            min(max(full - Build12LevelMeter.span, noise + Build12LevelMeter.noiseMargin), full - Build12LevelMeter.narrowestSpan)
        }
    }

    // The window. Tuned on synthetic speech at sample peaks of -30, -20 and -10 dBFS over room
    // noise (`RenderScreens pillv5` prints the numbers).
    static let headroom = 1.0
    /// Decibels from rest to full. Syllables of one sentence differ by 10 to 15 dB, so this
    /// keeps the quiet ones visible without the loud ones all hitting the top.
    static let span = 16.0
    static let narrowestSpan = 9.0
    /// The floor stays this far above the room noise. Noise is not steady; this covers its bumps.
    static let noiseMargin = 9.0
    /// The peak never adapts below this, nor below the level at which the window above the
    /// noise would get narrower than `narrowestSpan` (see `tick`). Without a
    /// limit a long pause would let it sink until the room noise itself filled the bars.
    static let lowestPeak = -45.0
    /// The peak rises towards a louder level with this time constant: fast enough that the
    /// first syllable of a louder voice is already in range, slow enough that a single click
    /// does not carry it all the way.
    static let peakRise = 0.05
    /// While the voice keeps coming close to the peak, the peak sinks slowly (dB per second).
    /// A fast fall here would lift every syllable to the top and flatten the difference between
    /// stressed and unstressed ones.
    static let peakFall = 3.0
    /// "Close" is within this many decibels of the peak, and "keeps" is within this many seconds
    /// of speech. Once the voice has stayed lower for longer, the speaker has become quieter (or
    /// the peak came from a cough or a click) and the peak sinks fast to find the voice again.
    static let nearPeak = 4.0
    static let nearPeakPatience = 0.5
    static let peakFallWhenLost = 14.0
    /// In a pause it barely sinks: the speaker has not changed, and the range found for the
    /// voice should still be there when the next sentence starts.
    static let peakFallInPause = 1.0
    /// The noise estimate drops to a quieter level almost at once and creeps up slowly (dB per
    /// second), so the gaps between words keep it down at the level of the room. It still has
    /// to creep faster than the peak sinks in a pause, or a noisy room would catch up with the
    /// window before the estimate has learned it.
    static let noiseDrop = 0.05
    static let noiseCreep = 2.0
    static let noiseLimits = -80.0 ... -30.0

    // The motion.
    /// Rise: about 90 percent of a step within 35 ms (two frames at 60 Hz), so a syllable lands
    /// with the voice.
    static let attack = 0.015
    /// Fall: an exponential with this time constant, so the bars drop quickly at first and
    /// then ease. From full height to rest takes about 180 ms including the hold. Slower than
    /// that and the bars are still up when the next syllable starts, so a sentence looks like
    /// one block pinned at the top.
    static let release = 0.05
    /// The fall is never slower than this (share of the full height per second). An exponential
    /// fall alone crawls through its last pixels, which reads as the bars fidgeting at rest.
    static let slowestFall = 2.5
    /// A lower level only starts the fall after this long. Dips of one or two frames inside a
    /// word (a consonant, the wobble of a held vowel) would otherwise show as a twitch.
    static let hold = 0.03
    /// Each bar further out rises this much later than its neighbour, so a syllable opens from
    /// the centre. They all fall together.
    static let bloom = 0.012
    /// How much of the envelope each bar shows: an arch, tallest in the centre.
    static let shape = [0.42, 0.68, 0.9, 1, 0.9, 0.68, 0.42]

    private(set) var range: Range
    private var latest: Double?
    private var envelope = 0.0
    private var sinceHigh = 0.0
    /// Seconds of speech since the level was last near the peak.
    private var sinceNearPeak = 0.0
    /// The envelope as the bars one, two and three places from the centre show it.
    private var rings = [0.0, 0.0, 0.0]

    /// `range` is where the previous dictation left the window, or the typical one.
    init(range: Range = .typical) {
        self.range = range
    }

    /// Converts a linear RMS amplitude (0...1) to decibels full scale.
    static func decibels(rms: Float) -> Float {
        20 * log10(max(rms, 1e-7))
    }

    /// Feeds the level measured since the last frame (RMS over that stretch, in dBFS).
    mutating func input(decibels db: Float) {
        latest = Double(db)
    }

    /// Advances time by `dt` seconds.
    mutating func tick(dt: Double) {
        // Nothing to adapt to before the microphone has delivered anything.
        guard let db = latest, dt > 0 else { return }

        if db < range.noise {
            range.noise += (db - range.noise) * (1 - exp(-dt / Self.noiseDrop))
        } else {
            range.noise += min(Self.noiseCreep * dt, db - range.noise)
        }
        range.noise = min(max(range.noise, Self.noiseLimits.lowerBound), Self.noiseLimits.upperBound)

        if db > range.peak {
            range.peak += (db - range.peak) * (1 - exp(-dt / Self.peakRise))
            sinceNearPeak = 0
        } else if db > range.floor {
            sinceNearPeak = db > range.peak - Self.nearPeak ? 0 : sinceNearPeak + dt
            range.peak -= (sinceNearPeak > Self.nearPeakPatience ? Self.peakFallWhenLost : Self.peakFall) * dt
        } else {
            range.peak -= Self.peakFallInPause * dt
        }
        range.peak = max(range.peak, Self.lowestPeak, range.noise + Self.noiseMargin + Self.narrowestSpan + Self.headroom)

        let floor = range.floor
        let target = min(max((db - floor) / (range.full - floor), 0), 1)

        if target >= envelope {
            envelope += (target - envelope) * (1 - exp(-dt / Self.attack))
            sinceHigh = 0
        } else {
            sinceHigh += dt
            if sinceHigh > Self.hold {
                let fall = max((envelope - target) * (1 - exp(-dt / Self.release)), Self.slowestFall * dt)
                envelope = max(envelope - fall, target)
            }
        }

        for ring in rings.indices {
            // Never above the centre: the row stays an arch while it falls.
            if envelope - rings[ring] > 0.001 {
                rings[ring] += (envelope - rings[ring]) * (1 - exp(-dt / (Self.bloom * Double(ring + 1))))
            } else {
                // Arrived (an exponential approach never quite does), or the centre is falling.
                rings[ring] = envelope
            }
        }
    }

    /// How far each bar is raised, left to right: 0 is the resting height, 1 the full height.
    var levels: [Double] {
        let centre = Self.barCount / 2
        return (0..<Self.barCount).map { bar in
            let distance = abs(bar - centre)
            return Self.shape[bar] * (distance == 0 ? envelope : rings[distance - 1])
        }
    }
}

/// The build-12 mapping from levels to bar heights, with its snapping to whole pixels.
///
/// Turns the level meter's output into the seven bar heights and snaps them for drawing.
struct Build12PillBars {
    static let minBarHeight = 4.0
    static let maxBarHeight = 20.0

    /// Bars grow from the vertical centre, so a height must be an even number of device pixels
    /// for both ends to sit on pixel edges. This is that step in points.
    let step: Double
    private var shown = Array(repeating: Build12PillBars.minBarHeight, count: 7)
    /// Which way each bar last moved: 1 up, -1 down, 0 not yet.
    private var direction = Array(repeating: 0.0, count: 7)

    init(scale: Double) { step = 2 / scale }

    /// Continuous heights in points for the meter's levels (0 at rest, 1 at full height).
    static func heights(levels: [Double]) -> [Double] {
        levels.map { Build12PillBars.minBarHeight + $0 * (Build12PillBars.maxBarHeight - Build12PillBars.minBarHeight) }
    }

    /// Snapped heights. A bar carries on in the direction it was going as soon as its target is
    /// half a step further (plain rounding), but turns around only for a whole step. A level that wobbles
    /// around the border between two heights therefore cannot make the bar flicker between them,
    /// while a rise or a fall is still followed step by step.
    mutating func snap(_ heights: [Double]) -> [Double] {
        for (index, target) in heights.enumerated() {
            let away = target - shown[index]
            let turning = away * direction[index] < 0
            if abs(away) >= (turning ? 1 : 0.5) * step {
                shown[index] = max((target / step).rounded() * step, Build12PillBars.minBarHeight)
                direction[index] = away > 0 ? 1 : -1
            } else if target <= Build12PillBars.minBarHeight, shown[index] != Build12PillBars.minBarHeight {
                // Silence always brings a bar back to rest, whichever way it last moved.
                shown[index] = Build12PillBars.minBarHeight
                direction[index] = -1
            }
        }
        return shown
    }
}
