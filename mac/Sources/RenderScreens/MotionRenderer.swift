import DictationApp
import AVFoundation
import AppKit
import DictationCore

/// Development tool: renders the pill reacting to a real spoken sample, frame by frame through
/// the previous pill's PillView and the meter and snapper of build-11 (`Build11Motion.swift`), into
/// a 60 fps video with the speech as its sound track. The same trace through the build-01
/// behaviour goes into a second video. For the pill the app shows now, see `PillMotionRenderer`.
enum MotionRenderer {
    static let fps = 60.0
    static let sampleRate = 48_000.0
    /// Size of the hardware buffers the sink node receives on a Mac (about 10 ms).
    static let ioBuffer = 512

    @MainActor static func render(to folder: URL) throws {
        let work = URL(fileURLWithPath: ".build/motion-work").standardizedFileURL
        try? FileManager.default.removeItem(at: work)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)

        let speech = work.appendingPathComponent("speech.wav")
        let samples = try speak(to: speech)
        let frameLength = Int(sampleRate / fps)
        let frames = samples.count / frameLength

        // New behaviour: RMS over everything since the last frame, smoothed, snapped with hysteresis.
        var meter = Build11LevelMeter()
        var snapper = BarSnapper(scale: 2)
        try writeFrames(count: frames, to: work.appendingPathComponent("new")) { f in
            let window = samples[(f * frameLength)..<((f + 1) * frameLength)]
            let power = window.reduce(0) { $0 + $1 * $1 } / Float(window.count)
            meter.input(decibels: Build11LevelMeter.decibels(rms: power.squareRoot()))
            meter.tick(dt: 1 / fps)
            return snapper.snap(meter.barHeights)
        }

        // build-01 behaviour: loudest 10 ms buffer per frame, instant attack, 80 ms release, whole points.
        var old = LegacyLevelMeter()
        try writeFrames(count: frames, to: work.appendingPathComponent("old")) { f in
            var peak = Build11LevelMeter.silenceDecibels
            var start = f * frameLength
            while start < (f + 1) * frameLength {
                let chunk = samples[start..<min(start + ioBuffer, samples.count)]
                let power = chunk.reduce(0) { $0 + $1 * $1 } / Float(max(chunk.count, 1))
                peak = max(peak, Build11LevelMeter.decibels(rms: power.squareRoot()))
                start += ioBuffer
            }
            old.input(decibels: peak)
            old.tick(dt: 1 / fps)
            return old.barHeights.map(Double.init)
        }

        try encode(frames: work.appendingPathComponent("new"), audio: speech, to: folder.appendingPathComponent("pill-motion.mp4"))
        try encode(frames: work.appendingPathComponent("old"), audio: speech, to: folder.appendingPathComponent("pill-motion-old.mp4"))
        try? FileManager.default.removeItem(at: work)
    }

    /// About nine seconds of speech with natural pauses, levelled to a typical laptop microphone:
    /// speech around -24 dBFS RMS over a -62 dBFS noise floor.
    static func speak(to url: URL) throws -> [Float] {
        let text = "So here is the plan for today. [[slnc 700]] First, we record the intro, [[slnc 300]] then we film the demo on the laptop. [[slnc 900]] Does that work for you? [[slnc 500]] Great, let's go."
        let say = Process()
        say.executableURL = URL(fileURLWithPath: "/usr/bin/say")
        say.arguments = ["-r", "175", "-o", url.path, "--data-format=LEF32@48000", text]
        try say.run()
        say.waitUntilExit()
        let file = try AVAudioFile(forReading: url)
        let buffer = AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length))!
        try file.read(into: buffer)
        var samples = Array(UnsafeBufferPointer(start: buffer.floatChannelData![0], count: Int(buffer.frameLength)))
        // Level the voiced parts to the target, then add a quiet, deterministic noise floor.
        let voiced = samples.filter { abs($0) > 0.01 }
        let rms = (voiced.reduce(0) { $0 + $1 * $1 } / Float(max(voiced.count, 1))).squareRoot()
        let gain = pow(10, -24 / 20) / max(rms, 1e-6)
        var seed: UInt32 = 1
        for i in samples.indices {
            seed = seed &* 1_664_525 &+ 1_013_904_223
            let noise = (Float(seed >> 8) / Float(1 << 24) - 0.5) * 2 * pow(10, -62 / 20) * 1.7
            samples[i] = samples[i] * gain + noise
        }
        // Write the levelled audio back so the video's sound matches what drove the bars.
        let out = try AVAudioFile(forWriting: url, settings: file.processingFormat.settings)
        samples.withUnsafeBufferPointer { buffer.floatChannelData![0].update(from: $0.baseAddress!, count: samples.count) }
        try out.write(from: buffer)
        return samples
    }

    @MainActor static func writeFrames(count: Int, to folder: URL, heights: (Int) -> [Double]) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var all: [[Double]] = []
        defer { printTwitch(all, label: folder.lastPathComponent) }
        let style = PillStyle.baseline
        let canvas = NSSize(width: 200, height: 100)
        let pill = PillView(style: style)
        for f in 0..<count {
            let h = heights(f)
            all.append(h)
            pill.apply(h, scale: 2)
            let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(canvas.width * 2), pixelsHigh: Int(canvas.height * 2),
                                       bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                       bytesPerRow: 0, bitsPerPixel: 0)!
            rep.size = canvas
            NSGraphicsContext.saveGraphicsState()
            let context = NSGraphicsContext(bitmapImageRep: rep)!
            NSGraphicsContext.current = context
            NSColor(white: 0.55, alpha: 1).setFill() // a neutral desktop behind the pill
            NSRect(origin: .zero, size: canvas).fill()
            context.cgContext.translateBy(x: ((canvas.width - style.width) / 2).rounded(), y: ((canvas.height - style.height) / 2).rounded())
            pill.layer!.render(in: context.cgContext)
            NSGraphicsContext.restoreGraphicsState()
            try rep.representation(using: .png, properties: [:])!
                .write(to: folder.appendingPathComponent(String(format: "f%05d.png", f)))
        }
    }

    /// How restless the bars are: average change per frame (points) and how often a bar turns
    /// around (up then down) per second, over all bars, plus a coarse text trace of the centre bar.
    static func printTwitch(_ frames: [[Double]], label: String) {
        guard frames.count > 2 else { return }
        var change = 0.0, reversals = 0
        for b in 0..<Build11LevelMeter.barCount {
            var lastDirection = 0.0
            for f in 1..<frames.count {
                let d = frames[f][b] - frames[f - 1][b]
                change += abs(d)
                if d != 0 {
                    if lastDirection != 0, (d > 0) != (lastDirection > 0) { reversals += 1 }
                    lastDirection = d
                }
            }
        }
        let seconds = Double(frames.count) / fps
        print(String(format: "%@: mean change %.2f pt/frame/bar, %.1f reversals per second per bar",
                     label, change / Double(frames.count * Build11LevelMeter.barCount), Double(reversals) / seconds / Double(Build11LevelMeter.barCount)))
        let trace = stride(from: 0, to: frames.count, by: 6).map { f -> Character in
            let h = frames[f][3]
            return Array(" .:-=+*#%@")[min(9, Int((h - 2) / 18 * 9.99))]
        }
        print("  centre: " + String(trace))
    }

    /// PNG frames plus the speech into H.264, enlarged 3x with nearest neighbour so single
    /// pixels stay visible when judging crispness.
    static func encode(frames: URL, audio: URL, to output: URL) throws {
        let ffmpeg = Process()
        ffmpeg.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        ffmpeg.arguments = ["ffmpeg", "-y", "-loglevel", "error", "-framerate", "60",
                            "-i", frames.appendingPathComponent("f%05d.png").path, "-i", audio.path,
                            "-vf", "scale=iw*3:ih*3:flags=neighbor", "-c:v", "libx264", "-crf", "16",
                            "-pix_fmt", "yuv420p", "-r", "60", "-c:a", "aac", "-shortest", output.path]
        try ffmpeg.run()
        ffmpeg.waitUntilExit()
        guard ffmpeg.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown) }
        print("wrote \(output.lastPathComponent)")
    }
}

/// The build-01 meter, kept only to render the comparison video.
private struct LegacyLevelMeter {
    private var envelope = Build11LevelMeter.silenceDecibels
    private var target = Build11LevelMeter.silenceDecibels
    private var history = [Float](repeating: Build11LevelMeter.silenceDecibels, count: 3)
    private var sinceStep = 0.0

    mutating func input(decibels db: Float) {
        target = max(db, Build11LevelMeter.silenceDecibels)
        if target > envelope { envelope = target }
    }

    mutating func tick(dt: Double) {
        sinceStep += dt
        if sinceStep >= 0.06 {
            sinceStep = 0
            history.removeLast()
            history.insert(envelope, at: 0)
        }
        if target < envelope { envelope += (target - envelope) * Float(1 - exp(-dt / 0.08)) }
    }

    private static func height(_ db: Float) -> Int {
        let f = min(max((db - Build11LevelMeter.silenceDecibels) / (Build11LevelMeter.fullDecibels - Build11LevelMeter.silenceDecibels), 0), 1)
        return Int((2 + f * 18).rounded())
    }

    var barHeights: [Int] {
        let sides = history.map(Self.height)
        return sides.reversed() + [Self.height(envelope)] + sides
    }
}
