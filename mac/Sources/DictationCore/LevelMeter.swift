import Foundation

/// Turns microphone audio into how far each of the pill's seven bars is raised (0 at rest, 1 at
/// full height).
///
/// Every bar has its own signal: the audio is split into seven frequency bands across the range
/// of speech, and a bar shows the loudness of one band. A vowel, an "s" and a "m" put their
/// energy in different bands, so the bars rise and fall at different moments and the outline of
/// the row keeps changing with the voice, instead of one loudness value moving all of them.
///
/// How tall the row stands comes from the loudness of the whole signal. A fixed decibel window
/// cannot size that: the same sentence arrives 20 dB apart depending on the microphone, its gain
/// and the distance of the speaker. So the loudness is read in a window that follows the
/// speaker: its top tracks the recent peaks of the voice, its bottom stays clear of the room's
/// noise. Within it the level is read in decibels, which is how loudness is heard. Without
/// speech in that window every bar rests.
///
/// How that height is shared out among the bars comes from the bands: a bar gets the full height
/// while its band is as strong, next to the whole signal, as it ever is in this voice, and less
/// the further it is below that. What "as strong as it ever is" means for a band is learned
/// slowly, over seconds (a voice has far less energy at 4 kHz than at 400 Hz, and microphones
/// differ). Slowly on purpose: a measure that followed each band quickly would call every band
/// strong whenever it sounds, and all seven bars would stand at full height together.
public struct LevelMeter: Sendable {
    public static let barCount = 7
    /// Quieter than this counts as silence when the recorder adds up how much of a take was
    /// voiced. The bars do not use it; their floor adapts (see `Range`).
    public static let silenceDecibels: Float = -42

    /// The window one level is read in, in dBFS.
    public struct Range: Sendable, Equatable {
        /// Follows the loudest recent speech.
        public var peak: Double
        /// Follows the quietest recent sound: the room.
        public var noise: Double

        public init(peak: Double, noise: Double) {
            self.peak = peak
            self.noise = noise
        }

        /// The level that raises a bar fully. A little under the peak, so stressed syllables
        /// reach the top instead of only the single loudest one.
        public var full: Double { peak - LevelMeter.headroom }

        /// The level at and below which a bar rests. Normally `span` under `full`; higher when
        /// the room is noisy, so that noise stays under it; but never so high that speech has
        /// less than `narrowestSpan` to move in.
        public var floor: Double {
            min(max(full - LevelMeter.span, noise + LevelMeter.noiseMargin), full - LevelMeter.narrowestSpan)
        }
    }

    /// The window of the whole signal and the shift of each of the seven bands (dB, lowest band
    /// first; negative, since a band holds only part of the signal). Kept from one dictation to
    /// the next (see `init(windows:)`) so the first word of a take is already shown at the
    /// right size.
    public struct Windows: Sendable, Equatable {
        public var overall: Range
        public var shifts: [Double]

        /// A guess for the very first dictation: a normal voice at a laptop microphone.
        public static let typical = Windows(overall: Range(peak: -26, noise: -60), shifts: [-10, -5, -4, -7, -10, -13, -16])
    }

    // The windows. Tuned on synthetic speech at sample peaks of -30, -20 and -10 dBFS over room
    // noise (`RenderScreens pillv6` prints the numbers).
    static let headroom = 1.0
    /// Decibels from rest to full. Syllables of one sentence differ by 10 to 15 dB, so this
    /// keeps the quiet ones visible without the loud ones all hitting the top.
    static let span = 16.0
    static let narrowestSpan = 9.0
    /// The floor stays this far above the room noise. Noise is not steady; this covers its bumps.
    static let noiseMargin = 9.0
    /// The peak never adapts below this, nor below the level at which the window above the
    /// noise would get narrower than `narrowestSpan` (see `Channel.adapt`). Without a limit a
    /// long pause would let it sink until the room noise filled the bars.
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
    /// of speech. Once the level has stayed lower for longer, the speaker has become quieter (or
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
    static let noiseLimits = -100.0 ... -30.0

    // The bands.
    /// The band each bar shows, left to right (0 is the lowest band). Neighbouring bands rise
    /// and fall together more than distant ones, so neighbouring bars get bands that are apart.
    public static let bandOfBar = [0, 3, 5, 1, 4, 2, 6]
    /// A band's shift is its strongest usual showing next to the whole signal, in dB. It rises
    /// towards a stronger showing with this time constant and sinks at this rate (dB per second)
    /// otherwise, both only while there is speech. Slow on purpose, see the note at the top.
    static let shiftRise = 0.25
    static let shiftFall = 0.8
    static let shiftLimits = -45.0 ... 0.0
    /// A bar is at the full height of the row when its band is this close to its strongest
    /// usual showing, and loses height over this many decibels below that, down to `leastShare`
    /// of the row's height. Never to nothing: a bar that dropped out during a loud vowel would
    /// leave a hole in the row.
    static let showingHeadroom = 0.0
    static let showingSpan = 9.0
    static let leastShare = 0.2
    /// When no band is even this strong (a sound unlike the voice so far), the row is not
    /// stretched all the way; dividing by almost nothing would turn noise into tall bars.
    static let weakestLeader = 0.4
    /// A bar's share of the height moves towards its new value with this time constant. The
    /// strength of a single band wobbles from frame to frame far more than the loudness of the
    /// whole signal; unsmoothed, that wobble is the pixel flicker at the ends of the bars.
    static let shareGlide = 0.05

    // The motion of one bar.
    /// Rise: with the smoothing below, a syllable is up within about 50 ms.
    public static let attack = 0.008
    /// That speed is for a real rise, of at least `clearRise` of the full height. A smaller one
    /// is followed more slowly, down to this time constant for the smallest: a held sound
    /// wobbles in every band, and chasing each wobble at full speed is what makes a bar jitter.
    static let gentleAttack = 0.09
    static let clearRise = 0.15
    /// Fall: an exponential with this time constant, so a bar drops quickly at first and then
    /// eases; from full height to rest in about a quarter of a second.
    public static let release = 0.07
    /// The fall is never slower than this (share of the full height per second). An exponential
    /// fall alone crawls through its last pixels, which reads as the bars fidgeting at rest.
    static let slowestFall = 2.0
    /// A lower level only starts the fall after this long. Dips of a frame or two inside a
    /// sound (a band's loudness wobbles more than the whole signal's) would show as a twitch.
    public static let hold = 0.05
    /// A bar ignores movements of its envelope smaller than this (share of the full height;
    /// 0.08 is 1.3 pt). It turns around only when the envelope has come back by that much, so
    /// a level that wobbles a little cannot make the end of a bar flicker by a pixel.
    static let play = 0.1
    /// The result is smoothed once more with this time constant. It rounds the corners of the
    /// motion: a bar eases into every change of direction instead of flipping within a frame.
    public static let smoothing = 0.02

    /// The loudness of the whole signal with its window.
    struct Channel: Sendable {
        var range: Range
        var latest: Double?
        /// Seconds of speech since the level was last near the peak.
        var sinceNearPeak = 0.0

        /// Moves the window after `dt` seconds at the latest level and returns that level's
        /// place in it, 0...1.
        mutating func adapt(dt: Double) -> Double {
            guard let db = latest else { return 0 }
            if db < range.noise {
                range.noise += (db - range.noise) * (1 - exp(-dt / LevelMeter.noiseDrop))
            } else {
                range.noise += min(LevelMeter.noiseCreep * dt, db - range.noise)
            }
            range.noise = min(max(range.noise, LevelMeter.noiseLimits.lowerBound), LevelMeter.noiseLimits.upperBound)

            if db > range.peak {
                range.peak += (db - range.peak) * (1 - exp(-dt / LevelMeter.peakRise))
                sinceNearPeak = 0
            } else if db > range.floor {
                sinceNearPeak = db > range.peak - LevelMeter.nearPeak ? 0 : sinceNearPeak + dt
                range.peak -= (sinceNearPeak > LevelMeter.nearPeakPatience ? LevelMeter.peakFallWhenLost : LevelMeter.peakFall) * dt
            } else {
                range.peak -= LevelMeter.peakFallInPause * dt
            }
            range.peak = max(range.peak, LevelMeter.lowestPeak, range.noise + LevelMeter.noiseMargin + LevelMeter.narrowestSpan + LevelMeter.headroom)

            let floor = range.floor
            return min(max((db - floor) / (range.full - floor), 0), 1)
        }
    }

    /// One bar: follows its target with a fast rise, a hold, an eased fall, then the smoothing.
    struct Bar: Sendable {
        var envelope = 0.0
        var sinceHigh = 0.0
        /// Where the envelope last dragged the bar to (see `play`).
        var anchor = 0.0
        var shown = 0.0

        mutating func move(to target: Double, dt: Double) {
            if target >= envelope {
                let clear = min((target - envelope) / LevelMeter.clearRise, 1)
                let tau = LevelMeter.gentleAttack + (LevelMeter.attack - LevelMeter.gentleAttack) * clear
                envelope += (target - envelope) * (1 - exp(-dt / tau))
                sinceHigh = 0
            } else {
                sinceHigh += dt
                if sinceHigh > LevelMeter.hold {
                    let fall = max((envelope - target) * (1 - exp(-dt / LevelMeter.release)), LevelMeter.slowestFall * dt)
                    envelope = max(envelope - fall, target)
                }
            }
            // Play: the bar is dragged along only once the envelope has moved `play` away from
            // where it last dragged it, like a peg in a slot.
            let slack = LevelMeter.play / 2
            if envelope > anchor + slack {
                anchor = envelope - slack
            } else if envelope < anchor - slack {
                anchor = envelope + slack
            }
            // Rest is exact (the slot would stop half its width short), and so is the top.
            let wanted = envelope == 0 ? 0 : min(anchor / (1 - slack), 1)
            shown += (wanted - shown) * (1 - exp(-dt / LevelMeter.smoothing))
            // An exponential approach never arrives; end it once it is far below a pixel.
            if abs(wanted - shown) < 0.002 { shown = wanted }
        }
    }

    private var overall: Channel
    private var shifts: [Double]
    /// Latest level of each band in dBFS, lowest band first.
    private var inBand: [Double]?
    /// The share of the row's height each bar has, left to right, smoothed.
    private var shares = Array(repeating: 1.0, count: LevelMeter.barCount)
    private var bars = Array(repeating: Bar(), count: LevelMeter.barCount)
    private var splitter: BandSplitter?

    /// `windows` is where the previous dictation left them, or the typical ones.
    public init(windows: Windows = .typical) {
        overall = Channel(range: windows.overall)
        shifts = windows.shifts
    }

    public var windows: Windows {
        Windows(overall: overall.range, shifts: shifts)
    }

    /// Converts a linear RMS amplitude (0...1) to decibels full scale.
    public static func decibels(rms: Float) -> Float {
        20 * log10(max(rms, 1e-7))
    }

    /// Feeds the audio captured since the last frame.
    public mutating func input(samples: [Float], sampleRate: Double) {
        guard !samples.isEmpty else { return }
        if splitter?.sampleRate != sampleRate { splitter = BandSplitter(sampleRate: sampleRate) }
        var power: Float = 0
        for sample in samples { power += sample * sample }
        overall.latest = Double(Self.decibels(rms: (power / Float(samples.count)).squareRoot()))
        inBand = splitter!.powers(of: samples).map { 10 * log10(max($0, 1e-14)) }
    }

    /// Advances time by `dt` seconds.
    public mutating func tick(dt: Double) {
        // Nothing to adapt to before the microphone has delivered anything.
        guard let db = overall.latest, let inBand, dt > 0 else { return }
        let level = overall.adapt(dt: dt)
        var share = [Double](repeating: 0, count: inBand.count)
        for band in inBand.indices {
            // How strong the band is next to the whole signal right now.
            let showing = inBand[band] - db
            if level > 0 {
                if showing > shifts[band] {
                    shifts[band] += (showing - shifts[band]) * (1 - exp(-dt / Self.shiftRise))
                } else {
                    shifts[band] -= Self.shiftFall * dt
                }
                shifts[band] = min(max(shifts[band], Self.shiftLimits.lowerBound), Self.shiftLimits.upperBound)
            }
            share[band] = min(max((showing - shifts[band] + Self.showingHeadroom + Self.showingSpan) / Self.showingSpan, 0), 1)
        }
        // The strongest band of the moment gets the whole height of the row, so the row is as
        // tall as the voice is loud whatever the sound; the others stand below it.
        let strongest = max(share.max() ?? 1, Self.weakestLeader)
        for band in share.indices {
            share[band] = Self.leastShare + (1 - Self.leastShare) * share[band] / strongest
        }
        for bar in bars.indices {
            // The shares glide; only the loudness is allowed to jump (a syllable starting).
            shares[bar] += (share[Self.bandOfBar[bar]] - shares[bar]) * (1 - exp(-dt / Self.shareGlide))
            bars[bar].move(to: level * shares[bar], dt: dt)
        }
    }

    /// How far each bar is raised, left to right: 0 is the resting height, 1 the full height.
    public var levels: [Double] { bars.map(\.shown) }
}

/// Splits audio into seven bands across the range of speech, 100 Hz to 6 kHz, each as wide as
/// the next in musical terms (the same ratio from its lower to its upper edge). One band-pass
/// filter of second order per band: cheap enough to run on every frame's audio, and its soft
/// edges are welcome, since a hard split would make a sliding formant jump from bar to bar.
public struct BandSplitter: Sendable {
    public static let lowest = 90.0, highest = 4500.0
    public let sampleRate: Double
    /// Centre frequency of each band, lowest first.
    public let centres: [Double]

    /// The power of each band is averaged over about this long (a running average that
    /// forgets exponentially). Without it the answer would depend on how much audio happens to
    /// arrive per frame, and a 10 ms piece holds barely one period of a low voice.
    public static let averaging = 0.025

    /// Filter coefficients (b0, a1, a2; b1 is 0 and b2 is -b0), the two samples of state and
    /// the running average of the output power.
    private var filters: [(b0: Double, a1: Double, a2: Double, z1: Double, z2: Double, power: Double)]

    public init(sampleRate: Double) {
        self.sampleRate = sampleRate
        let count = LevelMeter.barCount
        let ratio = pow(Self.highest / Self.lowest, 1 / Double(count))
        // A filter this wide passes its band and falls off beyond the edges.
        let q = ratio.squareRoot() / (ratio - 1)
        // A microphone in a low-rate mode (a headset at 8 or 16 kHz) cannot carry the top
        // bands; they are moved down so the filters stay valid.
        centres = (0..<count).map { min(Self.lowest * pow(ratio, Double($0) + 0.5), sampleRate * 0.45) }
        filters = centres.map { centre in
            let w = 2 * Double.pi * centre / sampleRate
            let alpha = sin(w) / (2 * q)
            return (alpha / (1 + alpha), -2 * cos(w) / (1 + alpha), (1 - alpha) / (1 + alpha), 0, 0, 0)
        }
    }

    /// Power in each band at the end of `samples`. The filters and averages keep their state,
    /// so consecutive calls treat the audio as one stream.
    public mutating func powers(of samples: [Float]) -> [Double] {
        let forget = 1 - exp(-1 / (Self.averaging * sampleRate))
        for index in filters.indices {
            var f = filters[index]
            for sample in samples {
                // Transposed direct form II.
                let x = Double(sample)
                let y = f.b0 * x + f.z1
                f.z1 = -f.a1 * y + f.z2
                f.z2 = -f.b0 * x - f.a2 * y
                f.power += (y * y - f.power) * forget
            }
            filters[index] = f
        }
        return filters.map(\.power)
    }
}

/// Collects the levels of a take's audio buffers, to report where its level sat (see the timing
/// log). A fixed table of counts, one per decibel, so that adding a level on the real-time audio
/// thread never allocates.
public struct LevelHistogram: Sendable {
    /// Levels from -100 dBFS (and quieter) to 0, one count per whole decibel.
    private var counts = [Int](repeating: 0, count: 101)
    public private(set) var total = 0

    public init() {}

    public mutating func add(decibels db: Float) {
        counts[Int(min(max(-db.rounded(), 0), 100))] += 1
        total += 1
    }

    /// The level that `fraction` (0...1) of the buffers were at or below, in whole dBFS. Nil
    /// when nothing was added.
    public func percentile(_ fraction: Double) -> Int? {
        guard total > 0 else { return nil }
        let wanted = max(1, Int((fraction * Double(total)).rounded(.up)))
        var seen = 0
        // The table runs from loud (index 0) to quiet, so count up from the quiet end.
        for index in counts.indices.reversed() {
            seen += counts[index]
            if seen >= wanted { return -index }
        }
        return 0
    }
}
