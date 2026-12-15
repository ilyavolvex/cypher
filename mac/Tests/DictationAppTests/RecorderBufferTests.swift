// Test list, written before the code. The recorder's take buffer is driven exactly as the input
// callback and the stop drive it, with a known signal and no audio device.
// - a 5.3 s take at 48 kHz, fed in callback-sized buffers of varying size (the early buffers
//   before the 150 ms hold threshold go through the same append; the recorder has no separate
//   start-up path), comes out sample for sample once and in order, and the reserved room never
//   has to grow
// - a second take holds only its own audio, nothing of the one before
// - audio that would not fit the reserved room is dropped, never wrapped or written twice
// - the reserved room holds the whole length cap plus the stop tail at 48 kHz
// - the full path to the engine (append, then 48 to 16 kHz): a slow ramp comes out with one
//   third of the samples and every output sample maps to the same input position give or take
//   a millisecond, so no block is repeated, dropped or reordered
// - negative controls: the same check fails when a half second block is repeated, and when two
//   blocks swap places, so the check is able to see the symptom it is looking for
// - after a device change the audio converted before it comes first, then the rest

import Foundation
import Testing
@testable import DictationApp

struct RecorderBufferTests {
    static let rate = 48_000.0

    /// Callback sizes as Core Audio delivers them: mostly 512 or 480 frames, sometimes odd
    /// sizes, a single frame, or the largest slice the unit allows. Fixed seed, so every run
    /// feeds the same sequence.
    static func bufferSizes() -> AnyIterator<Int> {
        let sizes = [512, 480, 471, 1, 1024, 8192, 256, 2048, 333, 4096, 512, 512]
        var state: UInt64 = 0xC0FFEE
        return AnyIterator {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            return sizes[Int(state >> 33) % sizes.count]
        }
    }

    /// Runs one take: reserve at the start, then every buffer through the callback's append.
    static func record(_ input: [Float], into take: inout [Float]) -> Int {
        AudioRecorder.beginTake(&take, rate: rate)
        let reserved = take.capacity
        var at = 0
        let sizes = bufferSizes()
        input.withUnsafeBufferPointer { all in
            while at < all.count {
                let n = min(sizes.next()!, all.count - at)
                let chunk = UnsafeBufferPointer(rebasing: all[at..<at + n])
                #expect(AudioRecorder.appendReserved(chunk, to: &take))
                at += n
            }
        }
        return reserved
    }

    @Test func takeComesOutOnceInOrder() {
        // Sample indices as values: Float holds every integer below 2^24 exactly.
        let input = (0..<Int(5.3 * Self.rate)).map(Float.init)
        var take: [Float] = []
        let reserved = Self.record(input, into: &take)
        #expect(take == input)
        #expect(take.capacity == reserved)
    }

    @Test func secondTakeHoldsOnlyItsOwnAudio() {
        var take: [Float] = []
        _ = Self.record((0..<48_000).map(Float.init), into: &take)
        let second = (0..<30_000).map { Float(-1 - $0) }
        _ = Self.record(second, into: &take)
        #expect(take == second)
    }

    @Test func audioBeyondTheRoomIsDroppedNotWrapped() {
        var take: [Float] = []
        take.reserveCapacity(1000)
        let room = take.capacity
        let block = [Float](repeating: 1, count: room - 10)
        let more = [Float](repeating: 2, count: 20)
        block.withUnsafeBufferPointer { #expect(AudioRecorder.appendReserved($0, to: &take)) }
        more.withUnsafeBufferPointer { #expect(!AudioRecorder.appendReserved($0, to: &take)) }
        #expect(take == block)
        #expect(take.capacity == room)
    }

    @Test func roomHoldsTheWholeCap() {
        let needed = Int(Self.rate * (AudioRecorder.maxDuration + AudioRecorder.tail))
        #expect(AudioRecorder.reservedSamples(rate: Self.rate) >= needed)
    }

    // MARK: Full path to the engine

    /// A slow ramp from -0.5 to 0.5: well inside the resampler's passband, and each value names
    /// its input position, so any output sample can be traced back to where it came from.
    static func ramp(_ count: Int) -> [Float] {
        (0..<count).map { -0.5 + Float($0) / Float(count) }
    }

    /// For every output sample away from the converter's edges, the input position its value
    /// names minus three times its own position. Constant (the converter's delay) when the take
    /// is intact; a repeated, dropped or reordered block shifts it by the block's length.
    static func offsets(_ output: [Float], rampLength: Int) -> [Double] {
        let edge = 200
        guard output.count > 2 * edge else { return [] }
        return (edge..<output.count - edge).map { j in
            (Double(output[j]) + 0.5) * Double(rampLength) - 3 * Double(j)
        }
    }

    /// Whether `output` is the ramp converted once: one third of the length within the
    /// converter's tolerance, and every sample from the same delay within one millisecond.
    static func isIntact(_ output: [Float], rampLength: Int) -> Bool {
        let expected = rampLength / 3
        guard abs(output.count - expected) <= 32 else { return false }
        let d = offsets(output, rampLength: rampLength)
        guard let lo = d.min(), let hi = d.max() else { return false }
        return hi - lo <= Self.rate / 1000
    }

    @Test func fullPathKeepsEveryBlockOnceInOrder() {
        let n = Int(5.3 * Self.rate)
        let input = Self.ramp(n)
        var take: [Float] = []
        _ = Self.record(input, into: &take)
        let output = AudioRecorder.handOff(earlier: [], samples: take, rate: Self.rate)
        #expect(Self.isIntact(output, rampLength: n), "length \(output.count), offsets \(Self.offsets(output, rampLength: n).min() ?? 0)...\(Self.offsets(output, rampLength: n).max() ?? 0)")
    }

    @Test func checkSeesARepeatedBlock() {
        let n = Int(5.3 * Self.rate)
        let clean = Self.ramp(n)
        // Half a second around the middle played twice: what "I will show that I will show" would take.
        let from = n / 2, half = Int(Self.rate / 2)
        let repeated = Array(clean[..<(from + half)]) + Array(clean[from...])
        var take: [Float] = []
        _ = Self.record(repeated, into: &take)
        let output = AudioRecorder.handOff(earlier: [], samples: take, rate: Self.rate)
        #expect(!Self.isIntact(output, rampLength: n))
        // Also with the length kept: the last half second missing as well.
        let sameLength = Array(repeated.prefix(n))
        _ = Self.record(sameLength, into: &take)
        #expect(!Self.isIntact(AudioRecorder.handOff(earlier: [], samples: take, rate: Self.rate), rampLength: n))
    }

    @Test func checkSeesSwappedBlocks() {
        let n = Int(5.3 * Self.rate)
        let clean = Self.ramp(n)
        let a = 48_000, b = 96_000, c = 144_000
        let swapped = Array(clean[..<a]) + Array(clean[b..<c]) + Array(clean[a..<b]) + Array(clean[c...])
        var take: [Float] = []
        _ = Self.record(swapped, into: &take)
        #expect(!Self.isIntact(AudioRecorder.handOff(earlier: [], samples: take, rate: Self.rate), rampLength: n))
    }

    @Test func audioBeforeADeviceChangeComesFirst() {
        let earlier = (0..<16_000).map { Float($0) }
        let rest = [Float](repeating: 0.25, count: 48_000)
        let output = AudioRecorder.handOff(earlier: earlier, samples: rest, rate: Self.rate)
        #expect(Array(output.prefix(earlier.count)) == earlier)
        #expect(abs(output.count - earlier.count - 16_000) <= 32)
    }
}
