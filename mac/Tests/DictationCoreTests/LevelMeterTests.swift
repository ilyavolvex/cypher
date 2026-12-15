// Test list, written before the code:
// - RMS converts to decibels, silence clamps to a finite floor
// - the splitter puts a tone in its own band, and stays valid at a headset's low sample rate
// - a fresh meter rests; silence, room noise and louder room noise all stay at rest
// - a long pause after speech does not pump the room noise up into the bars
// - a quiet voice and a loud voice both reach the top, and all bars rest between words
// - the bars move separately: neighbours are not copies, and at a loud moment heights differ
// - attack: a syllable is up within about 60 ms
// - release: every bar falls without turning back and is at rest within 350 ms
// - a held sound gives steady bars: no bar turns around
// - the windows carried over from the last take put the first syllable of the next in range
// - the histogram reports percentiles of what it was given, and nothing when empty

import Foundation
import Testing
@testable import DictationCore

struct LevelMeterTests {
    /// A low sample rate keeps the tests quick; the meter builds its filters for any rate.
    static let rate = 16_000.0
    static let fps = 60.0
    static let room: Float = 0.00126 // -58 dBFS

    /// White noise at `rms`, deterministic.
    static func noise(seconds: Double, rms: Float, seed: UInt32 = 3) -> [Float] {
        var state = seed
        return (0..<Int(seconds * rate)).map { _ in
            state = state &* 1_664_525 &+ 1_013_904_223
            // Uniform in -1...1 has an RMS of 0.577.
            return (Float(state >> 8) / Float(1 << 23) - 1) * rms / 0.577
        }
    }

    /// A sound with energy at `partials` (Hz), RMS `rms`, with short fades so it does not click.
    static func sound(_ partials: [Double], seconds: Double, rms: Float) -> [Float] {
        let count = Int(seconds * rate)
        let fade = Int(0.01 * rate)
        return (0..<count).map { n in
            let t = Double(n) / rate
            let sum = partials.reduce(0) { $0 + sin(2 * .pi * $1 * t) }
            let edge = min(1, Double(min(n, count - 1 - n)) / Double(fade))
            return Float(sum / (Double(partials.count) / 2).squareRoot() * edge) * rms
        }
    }

    static let ah: [Double] = [120, 240, 720, 1200]
    static let ee: [Double] = [120, 300, 2300, 3000]
    static let oo: [Double] = [120, 360, 800]

    /// A sentence: sounds of 160 ms that differ in where their energy is, the first of every
    /// three stressed and the others 6 dB under it, 200 ms apart, over room noise.
    static func sentence(seconds: Double, rms: Float) -> [Float] {
        var out: [Float] = []
        var index = 0
        while Double(out.count) / rate < seconds {
            let level = index % 3 == 0 ? rms : rms / 2
            switch index % 4 {
            case 0: out += sound(ah, seconds: 0.16, rms: level)
            case 1: out += sound(ee, seconds: 0.16, rms: level)
            case 2: out += noise(seconds: 0.16, rms: level / 2, seed: UInt32(index + 1))
            default: out += sound(oo, seconds: 0.16, rms: level)
            }
            out += [Float](repeating: 0, count: Int(0.2 * rate))
            index += 1
        }
        let under = noise(seconds: Double(out.count) / rate, rms: room)
        return zip(out, under).map { $0 + $1 }
    }

    /// Feeds `samples` a frame at a time and returns the seven levels after every frame.
    @discardableResult
    static func run(_ meter: inout LevelMeter, _ samples: [Float]) -> [[Double]] {
        let chunk = Int(rate / fps)
        return stride(from: 0, to: samples.count - chunk + 1, by: chunk).map { start in
            meter.input(samples: Array(samples[start..<start + chunk]), sampleRate: rate)
            meter.tick(dt: 1 / fps)
            return meter.levels
        }
    }

    static func correlation(_ a: [Double], _ b: [Double]) -> Double {
        let meanA = a.reduce(0, +) / Double(a.count), meanB = b.reduce(0, +) / Double(b.count)
        var both = 0.0, squareA = 0.0, squareB = 0.0
        for (x, y) in zip(a, b) {
            both += (x - meanA) * (y - meanB)
            squareA += (x - meanA) * (x - meanA)
            squareB += (y - meanB) * (y - meanB)
        }
        return both / (squareA * squareB).squareRoot()
    }

    @Test func rmsToDecibels() {
        #expect(abs(LevelMeter.decibels(rms: 1) - 0) < 0.001)
        #expect(abs(LevelMeter.decibels(rms: 0.1) - -20) < 0.001)
        #expect(LevelMeter.decibels(rms: 0).isFinite)
    }

    @Test func splitterSeparatesTones() {
        var splitter = BandSplitter(sampleRate: 48_000)
        #expect(splitter.centres.count == 7)
        #expect(splitter.centres == splitter.centres.sorted())
        for (band, centre) in splitter.centres.enumerated() {
            let tone = (0..<9600).map { Float(sin(2 * .pi * centre * Double($0) / 48_000)) }
            let powers = splitter.powers(of: tone)
            #expect(powers.firstIndex(of: powers.max()!) == band)
            // A tone in the middle of a band comes through at full strength (power 0.5).
            #expect(abs(powers[band] - 0.5) < 0.05)
        }
        // A headset in call mode: 8 kHz. Every filter must stay under half the sample rate.
        #expect(BandSplitter(sampleRate: 8000).centres.max()! < 4000)
        var low = BandSplitter(sampleRate: 8000)
        let finite = low.powers(of: [Float](repeating: 0.5, count: 800)).allSatisfy(\.isFinite)
        #expect(finite)
    }

    @Test func restsInSilenceAndRoomNoise() {
        #expect(LevelMeter().levels == Array(repeating: 0, count: 7))
        // Digital silence, a quiet room, a room with a fan. Thirty seconds: long enough for
        // the window to sink as far as it ever does.
        for rms in [Float(0), Self.room, Self.room * 3.2] {
            var meter = LevelMeter()
            let frames = Self.run(&meter, Self.noise(seconds: 30, rms: rms))
            let tallest = frames.map { $0.max()! }.max()!
            #expect(tallest == 0, "bars moved on noise at \(rms)")
        }
    }

    @Test func pauseDoesNotPumpNoise() {
        var meter = LevelMeter()
        Self.run(&meter, Self.sentence(seconds: 3, rms: 0.05))
        let pause = Self.run(&meter, Self.noise(seconds: 40, rms: Self.room))
        // The last sound has half a second to fall; after that nothing but the room.
        let tallest = pause.dropFirst(30).map { $0.max()! }.max()!
        #expect(tallest == 0)
        #expect(meter.windows.overall.floor > -52)
    }

    @Test func quietAndLoudVoicesBothReachTheTop() {
        // RMS of the stressed sounds from -38 dBFS (a quiet voice far away) to -14 dBFS.
        for rms in [Float(0.0125), 0.025, 0.08, 0.2] {
            var meter = LevelMeter()
            Self.run(&meter, Self.sentence(seconds: 3, rms: rms))
            let tallest = Self.run(&meter, Self.sentence(seconds: 3, rms: rms)).map { $0.max()! }
            #expect(tallest.max()! >= 0.85, "rms \(rms): reached only \(tallest.max()!)")
            // And it is motion, not a block: between the sounds every bar is back near rest.
            #expect(tallest.min()! <= 0.2, "rms \(rms): never fell below \(tallest.min()!)")
        }
    }

    @Test func barsMoveSeparately() {
        var meter = LevelMeter()
        Self.run(&meter, Self.sentence(seconds: 3, rms: 0.08))
        let frames = Self.run(&meter, Self.sentence(seconds: 4, rms: 0.08))
        let alike = (0..<6).map { bar in Self.correlation(frames.map { $0[bar] }, frames.map { $0[bar + 1] }) }
        #expect(alike.reduce(0, +) / 6 < 0.8, "neighbours correlate at \(alike)")
        // While the row is tall, its bars are at clearly different heights.
        let loud = frames.filter { $0.max()! > 0.7 }
        let spread = loud.map { $0.max()! - $0.min()! }.reduce(0, +) / Double(loud.count)
        #expect(spread > 0.3, "spread \(spread)")
        // No bar is left out: each one gets above half height at some point.
        for bar in 0..<7 {
            let highest = frames.map { $0[bar] }.max()!
            #expect(highest > 0.5, "bar \(bar) stayed low")
        }
    }

    @Test func attackIsFast() {
        var meter = LevelMeter()
        Self.run(&meter, Self.sentence(seconds: 3, rms: 0.08))
        Self.run(&meter, Self.noise(seconds: 0.5, rms: Self.room))
        let rise = Self.run(&meter, Self.sound(Self.ah, seconds: 0.2, rms: 0.08)).map { $0.max()! }
        // Four frames at 60 Hz are 67 ms, of which the sound's own fade in takes 10.
        #expect(rise[3] >= 0.6, "after four frames \(rise[3])")
        #expect(rise.max()! >= 0.85)
    }

    @Test func releaseIsMonotonicAndFinishes() {
        var meter = LevelMeter()
        Self.run(&meter, Self.sentence(seconds: 3, rms: 0.08))
        Self.run(&meter, Self.sound(Self.ah, seconds: 0.4, rms: 0.08))
        var previous = meter.levels
        #expect(previous.max()! > 0.8)
        var atRest: Int?
        for (frame, now) in Self.run(&meter, Self.noise(seconds: 0.6, rms: Self.room)).enumerated() {
            // The first frames still hold the end of the sound in the filters.
            if frame >= 3 { for bar in 0..<7 { #expect(now[bar] <= previous[bar] + 1e-9) } }
            if atRest == nil, now.max()! == 0 { atRest = frame }
            previous = now
        }
        // Not a drop in one frame, and not a crawl.
        #expect(atRest != nil && atRest! >= 6 && atRest! <= 21, "at rest after \(String(describing: atRest)) frames")
    }

    @Test func heldSoundIsSteady() {
        var meter = LevelMeter()
        Self.run(&meter, Self.sentence(seconds: 3, rms: 0.08))
        // Two seconds of one sound with a little noise in it, as a held vowel has.
        let held = zip(Self.sound(Self.ah, seconds: 2, rms: 0.08), Self.noise(seconds: 2, rms: 0.01)).map { $0 + $1 }
        let frames = Array(Self.run(&meter, held).dropFirst(20))
        for bar in 0..<7 {
            var turns = 0, direction = 0.0
            for (a, b) in zip(frames, frames.dropFirst()) where b[bar] != a[bar] {
                let change = b[bar] - a[bar]
                if direction != 0, (change > 0) != (direction > 0) { turns += 1 }
                direction = change
            }
            #expect(turns <= 1, "bar \(bar) turned \(turns) times on a held sound")
        }
    }

    @Test func carriedWindowsPutTheFirstSyllableInRange() {
        var first = LevelMeter()
        Self.run(&first, Self.sentence(seconds: 4, rms: 0.0125))
        Self.run(&first, Self.noise(seconds: 1, rms: Self.room))

        var fresh = LevelMeter()
        var carried = LevelMeter(windows: first.windows)
        let syllable = zip(Self.sound(Self.ah, seconds: 0.1, rms: 0.0125), Self.noise(seconds: 0.1, rms: Self.room)).map { $0 + $1 }
        Self.run(&fresh, Self.noise(seconds: 0.2, rms: Self.room))
        Self.run(&carried, Self.noise(seconds: 0.2, rms: Self.room))
        let unprepared = Self.run(&fresh, syllable).map { $0.max()! }.max()!
        let prepared = Self.run(&carried, syllable).map { $0.max()! }.max()!
        #expect(prepared >= 0.75, "prepared \(prepared), unprepared \(unprepared)")
        #expect(prepared > unprepared + 0.3)
    }

    @Test func histogramPercentiles() {
        var histogram = LevelHistogram()
        #expect(histogram.percentile(0.5) == nil)
        // 100 buffers: 60 of room noise, 35 of speech, 5 loud.
        for _ in 0..<60 { histogram.add(decibels: -57.6) }
        for _ in 0..<35 { histogram.add(decibels: -30.2) }
        for _ in 0..<5 { histogram.add(decibels: -18.9) }
        #expect(histogram.total == 100)
        #expect(histogram.percentile(0.5) == -58)
        #expect(histogram.percentile(0.95) == -30)
        #expect(histogram.percentile(0.96) == -19)
        #expect(histogram.percentile(1) == -19)
        // Out of range levels land on the ends instead of trapping.
        histogram.add(decibels: 3)
        histogram.add(decibels: -140)
        #expect(histogram.percentile(1) == 0)
        #expect(histogram.percentile(0) == -100)
    }
}
