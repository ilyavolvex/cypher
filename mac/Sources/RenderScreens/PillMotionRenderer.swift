import AppKit
import AVFoundation
import DictationApp
import DictationCore

/// Development tool: measures and shows how the pill's bars move on speech
/// (`RenderScreens pillv6 <folder>`, needs ffmpeg and the system voices Samantha and Milena).
///
/// Spoken samples from `say` are scaled to a chosen peak level, laid over room noise and fed
/// through the same steps as in the app: the audio the recorder hands over on every display frame
/// (the whole buffers that arrived since the last one), `LevelMeter`, `PillBars` and `PillArt`.
/// The same audio also goes through the meters of build-11 and build-12 (`Build11Motion.swift`,
/// `Build12Motion.swift`), which took one loudness value per frame.
///
/// Printed for the three: how much of its range each bar uses during speech, how alike
/// neighbouring bars move (correlation), and how often a bar flickers by a pixel. Written to
/// `<folder>`: motion-compare.mp4, the three side by side on the same audio, with the audio.
///
/// Scratch files go to the folder in the environment variable PILLV5_WORK, or .build/pillv5-work,
/// among them video-trace.csv with the bar heights of every video frame. With PILLV5_NO_VIDEO set
/// the video itself is skipped, for quick tuning runs.
enum PillMotionRenderer {
    static let sampleRate = 48_000.0
    /// Frames the recorder's audio unit delivers at a time on a Mac at 48 kHz (about 10.7 ms).
    static let ioBuffer = 512
    /// Room noise under every sample, RMS in dBFS. A quiet room at a laptop microphone.
    static let roomNoise: Float = -58

    static func render(to folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let work = URL(fileURLWithPath: ProcessInfo.processInfo.environment["PILLV5_WORK"] ?? ".build/pillv5-work").standardizedFileURL
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)

        try measure(work: work)
        try video(to: folder.appendingPathComponent("motion-compare.mp4"), work: work)
    }

    // MARK: Audio

    /// One voice saying `text`, as mono samples at 48 kHz, exactly as `say` made them.
    static func speak(_ text: String, voice: String, name: String, work: URL) throws -> [Float] {
        let url = work.appendingPathComponent("\(name).wav")
        if !FileManager.default.fileExists(atPath: url.path) {
            let say = Process()
            say.executableURL = URL(fileURLWithPath: "/usr/bin/say")
            say.arguments = ["-v", voice, "-r", "175", "-o", url.path, "--data-format=LEF32@48000", text]
            try say.run()
            say.waitUntilExit()
            guard say.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown, userInfo: [NSFilePathErrorKey: url.path]) }
        }
        let file = try AVAudioFile(forReading: url)
        let buffer = AVAudioPCMBuffer(pcmFormat: file.processingFormat, frameCapacity: AVAudioFrameCount(file.length))!
        try file.read(into: buffer)
        return Array(UnsafeBufferPointer(start: buffer.floatChannelData![0], count: Int(buffer.frameLength)))
    }

    /// `samples` scaled so that their largest sample is at `peak` dBFS.
    static func scaled(_ samples: [Float], peak: Float) -> [Float] {
        let largest = samples.reduce(0) { max($0, abs($1)) }
        let gain = pow(10, peak / 20) / max(largest, 1e-6)
        return samples.map { $0 * gain }
    }

    /// Room noise: white noise through a one-pole low-pass (rooms rumble more than they hiss),
    /// with a slow swell of a couple of decibels so it is not perfectly steady. Deterministic.
    static func noise(count: Int, rms: Float = roomNoise) -> [Float] {
        var seed: UInt32 = 7
        var low: Float = 0
        var out = [Float](repeating: 0, count: count)
        for i in 0..<count {
            seed = seed &* 1_664_525 &+ 1_013_904_223
            let white = Float(seed >> 8) / Float(1 << 24) - 0.5
            low += 0.15 * (white - low)
            let swell = 1 + 0.25 * sin(2 * Float.pi * Float(i) / Float(sampleRate) * 0.7)
            out[i] = low * swell
        }
        let measured = (out.reduce(0) { $0 + $1 * $1 } / Float(max(count, 1))).squareRoot()
        let gain = pow(10, rms / 20) / max(measured, 1e-9)
        return out.map { $0 * gain }
    }

    static func silence(_ seconds: Double) -> [Float] {
        [Float](repeating: 0, count: Int(seconds * sampleRate))
    }

    // MARK: The paths from audio to bar heights

    /// What `AudioRecorder.takeNewAudio` hands the pill on every display frame: the whole audio
    /// buffers that arrived since the previous frame, or nil when none did.
    static func recorderAudio(_ samples: [Float], fps: Double) -> [[Float]?] {
        let frames = Int(Double(samples.count) / sampleRate * fps)
        var taken = 0
        return (0..<frames).map { frame in
            // Buffers that are complete by the time this frame is drawn.
            let arrived = Int(Double(frame + 1) / fps * sampleRate) / ioBuffer * ioBuffer
            guard arrived > taken else { return nil }
            defer { taken = arrived }
            return Array(samples[taken..<arrived])
        }
    }

    /// What the recorder handed the pill up to build-12: the RMS of the same audio, in dB.
    static func decibels(_ audio: [[Float]?]) -> [Float?] {
        audio.map { chunk in
            chunk.map { LevelMeter.decibels(rms: ($0.reduce(0) { $0 + $1 * $1 } / Float($0.count)).squareRoot()) }
        }
    }

    /// Bar heights for every frame as the app shows them now. `windows` is where the meter
    /// starts and, on return, where it ended, the way the app carries it from take to take.
    static func heightsNow(_ audio: [[Float]?], fps: Double, windows: inout LevelMeter.Windows) -> [[Double]] {
        var meter = LevelMeter(windows: windows)
        defer { windows = meter.windows }
        return audio.map { chunk in
            if let chunk { meter.input(samples: chunk, sampleRate: sampleRate) }
            meter.tick(dt: 1 / fps)
            return PillBars.heights(levels: meter.levels)
        }
    }

    static func heightsNow(_ audio: [[Float]?], fps: Double) -> [[Double]] {
        var windows = LevelMeter.Windows.typical
        return heightsNow(audio, fps: fps, windows: &windows)
    }

    /// Bar heights for every frame as build-12 showed them.
    static func heightsBuild12(_ levels: [Float?], fps: Double, scale: Double) -> [[Double]] {
        var meter = Build12LevelMeter()
        var bars = Build12PillBars(scale: scale)
        return levels.map { level in
            if let level { meter.input(decibels: level) }
            meter.tick(dt: 1 / fps)
            return bars.snap(Build12PillBars.heights(levels: meter.levels))
        }
    }

    /// Bar heights for every frame as build-11 showed them.
    static func heightsBuild11(_ levels: [Float?], fps: Double, scale: Double) -> [[Double]] {
        var meter = Build11LevelMeter()
        var bars = Build11PillBars(scale: scale)
        return levels.map { level in
            if let level { meter.input(decibels: level) }
            meter.tick(dt: 1 / fps)
            return bars.snap(Build11PillBars.heights(meter: meter.barHeights))
        }
    }

    // MARK: Numbers

    struct Stats {
        /// For each bar, the height it reaches during speech as a share of its range (95th
        /// percentile), and the median over the bars of their median height.
        var reach = [Double](repeating: 0, count: 7)
        var median = 0.0
        /// Correlation of the heights of neighbouring bars during speech, mean of the six pairs.
        /// 1 means the row moves as one shape.
        var alike = 0.0
        /// Direction changes per second, averaged over the seven bars.
        var turns = 0.0
        /// The same, counting only turns after an end of the bar moved by a pixel or less on a
        /// 1x display (and by at least a tenth of a pixel): the flicker.
        var flicker = 0.0
        /// Of those, the ones where the move lasted three frames or less: a jump there and back,
        /// which is what reads as a twitching pixel. The slower ones are small eased dips.
        var twitch = 0.0
        /// Mean difference in height between neighbouring bars during speech, in points.
        var apart = 0.0
        /// Tallest bar at any time, in points.
        var tallest = 0.0
    }

    /// `speech` marks the frames that count as speech.
    static func stats(_ frames: [[Double]], speech: [Bool], rest: Double, full: Double, fps: Double) -> Stats {
        var result = Stats()
        let spoken = zip(frames, speech).filter(\.1).map(\.0)
        var medians: [Double] = []
        for bar in 0..<7 where !spoken.isEmpty {
            let sorted = spoken.map { ($0[bar] - rest) / (full - rest) }.sorted()
            result.reach[bar] = sorted[min(sorted.count - 1, Int(Double(sorted.count) * 0.95))]
            medians.append(sorted[sorted.count / 2])
        }
        result.median = medians.isEmpty ? 0 : medians.sorted()[medians.count / 2]
        if spoken.count > 2 {
            result.alike = (0..<6).map { pair($0, spoken) }.reduce(0, +) / 6
            result.apart = spoken.reduce(0) { sum, h in sum + (0..<6).reduce(0) { $0 + abs(h[$1] - h[$1 + 1]) } / 6 } / Double(spoken.count)
        }
        var turns = 0, small = 0, quick = 0
        for bar in 0..<7 {
            var direction = 0.0, run = 0.0, since = 0
            for f in 1..<frames.count {
                let change = frames[f][bar] - frames[f - 1][bar]
                guard change != 0 else { continue }
                if direction != 0, (change > 0) != (direction > 0) {
                    turns += 1
                    // Both ends move by half the change in height; at 1x a point is a pixel.
                    if abs(run) / 2 <= 1.01, abs(run) / 2 >= 0.1 {
                        small += 1
                        if f - since <= 3 { quick += 1 }
                    }
                    run = 0
                    since = f
                }
                direction = change
                run += change
            }
        }
        let seconds = Double(frames.count) / fps
        result.turns = Double(turns) / seconds / 7
        result.flicker = Double(small) / seconds / 7
        result.twitch = Double(quick) / seconds / 7
        result.tallest = frames.reduce(0) { max($0, $1.max() ?? 0) }
        return result
    }

    /// Correlation of bar `bar` with its right-hand neighbour over `frames`.
    static func pair(_ bar: Int, _ frames: [[Double]]) -> Double {
        correlation(frames.map { $0[bar] }, frames.map { $0[bar + 1] })
    }

    static func correlation(_ a: [Double], _ b: [Double]) -> Double {
        guard a.count == b.count, a.count > 1 else { return 0 }
        let meanA = a.reduce(0, +) / Double(a.count), meanB = b.reduce(0, +) / Double(b.count)
        var both = 0.0, squareA = 0.0, squareB = 0.0
        for (x, y) in zip(a, b) {
            both += (x - meanA) * (y - meanB)
            squareA += (x - meanA) * (x - meanA)
            squareB += (y - meanB) * (y - meanB)
        }
        // A bar that never moved has nothing to correlate.
        return squareA > 0 && squareB > 0 ? both / (squareA * squareB).squareRoot() : 0
    }

    /// Frames in which the clean voice (before noise) is within 30 dB of its loudest frame.
    static func speechFrames(_ clean: [Float], fps: Double) -> [Bool] {
        let levels = decibels(recorderAudio(clean, fps: fps)).map { $0 ?? -200 }
        let loudest = levels.max() ?? -200
        return levels.map { $0 > loudest - 30 }
    }

    static let english = "So here is the plan for today. First, we record the intro, then we film the demo on the laptop. Does that work for you? Great, let's go."
    static let russian = "Вот план на сегодня. Сначала записываем вступление, потом снимаем демонстрацию на ноутбуке. Тебя это устраивает? Отлично, поехали."

    static func line(_ label: String, _ s: Stats) {
        print(String(format: "    %@  alike %.2f  apart %.1f pt   flicker %.2f per s, quick %.2f (all turns %.1f)   median %3.0f%%   reach per bar %@", label, s.alike, s.apart, s.flicker, s.twitch, s.turns,
                     s.median * 100, s.reach.map { String(format: "%3.0f", $0 * 100) }.joined(separator: " ")))
    }

    static func measure(work: URL) throws {
        let voices = [("English", try speak(english, voice: "Samantha", name: "measure-en", work: work)),
                      ("Russian", try speak(russian, voice: "Milena", name: "measure-ru", work: work))]
        print("alike: correlation of neighbouring bars during speech (1 is one shape). flicker: turns after a bar end moved a pixel or less at 1x; quick: those within 3 frames.")
        print("apart: mean height difference between neighbouring bars during speech.")
        print("median: of the bars' median heights in speech, share of the range. reach: each bar's 95th percentile height, left to right.")
        // A 1x external display at 50 Hz, the built-in Retina display, and a 120 Hz display,
        // where a frame is shorter than an audio buffer and some frames get no new audio.
        for (display, fps, scale) in [("1x display, 50 Hz", 50.0, 1.0), ("2x display, 60 Hz", 60.0, 2.0), ("2x display, 120 Hz", 120.0, 2.0)] {
            print("\n\(display)")
            for (language, voice) in voices {
                for peak in [Float(-30), -20, -10] {
                    let clean = silence(0.4) + scaled(voice, peak: peak) + silence(0.6)
                    let mixed = zip(clean, noise(count: clean.count)).map { $0 + $1 }
                    let audio = recorderAudio(mixed, fps: fps)
                    let levels = decibels(audio)
                    let speech = speechFrames(clean, fps: fps)
                    print("  \(language), peak \(Int(peak)) dBFS")
                                        line("build-12          ", stats(heightsBuild12(levels, fps: fps, scale: scale), speech: speech, rest: 4, full: 20, fps: fps))
                    // The first take after launch starts from guessed windows; the next one
                    // starts where the first left them.
                    var windows = LevelMeter.Windows.typical
                    line("new, first take   ", stats(heightsNow(audio, fps: fps, windows: &windows), speech: speech, rest: 4, full: 20, fps: fps))
                    line("new, second take  ", stats(heightsNow(audio, fps: fps, windows: &windows), speech: speech, rest: 4, full: 20, fps: fps))
                }
            }
            for rms in [roomNoise, -48] {
                // Long enough for the meter's windows to sink as far as they go.
                let audio = recorderAudio(noise(count: Int(40 * sampleRate), rms: rms), fps: fps)
                let none = [Bool](repeating: false, count: audio.count)
                let now = stats(heightsNow(audio, fps: fps), speech: none, rest: 4, full: 20, fps: fps)
                print(String(format: "  room noise only at %.0f dBFS for 40 s: tallest bar %.2f pt (rest is 4), turns %.2f per s", rms, now.tallest, now.turns))
            }
        }
        print("")
    }

    // MARK: Video

    static let paper = CGColor(srgbRed: 0.035, green: 0.04, blue: 0.055, alpha: 1)
    /// A flat stand-in for a dark desktop, as in the other pill sheets.
    static let desktop = CGColor(srgbRed: 0.055, green: 0.07, blue: 0.11, alpha: 1)
    /// Room around the pill inside its tile, in points. Whole, so nothing lands between pixels.
    static let margin: CGFloat = 20
    static let tile = CGSize(width: PillMetrics.size.width + 2 * margin, height: PillMetrics.size.height + 2 * margin)

    /// The pill on the desktop colour at `scale` device pixels per point.
    static func pill(_ heights: [Double], scale: CGFloat) -> CGImage {
        let context = bitmap(width: Int(tile.width * scale), height: Int(tile.height * scale))
        context.setFillColor(desktop)
        context.fill(CGRect(x: 0, y: 0, width: context.width, height: context.height))
        context.scaleBy(x: scale, y: scale)
        context.translateBy(x: margin, y: margin)
        PillArt.draw(.bars(heights), in: context, scale: scale)
        return context.makeImage()!
    }

    static let fps = 60.0

    /// Build-11, build-12 and now, driven by the same audio: a normal voice, a quiet one, a
    /// pause, Russian. Three rows for each: the pixels of a 1x display at their real size, the
    /// same pixels enlarged four times, and the pixels of a 2x display enlarged twice.
    static func video(to url: URL, work: URL) throws {
        let parts: [(caption: String, samples: [Float])] = [
            ("room noise", silence(0.4)),
            ("normal voice, peaks at -14 dBFS", scaled(try speak("Okay, let's record the intro for the new video.", voice: "Samantha", name: "video-1", work: work), peak: -14)),
            ("room noise", silence(0.45)),
            ("quiet voice, peaks at -26 dBFS", scaled(try speak("And this one I say much more quietly.", voice: "Samantha", name: "video-2", work: work), peak: -26)),
            ("pause, room noise only", silence(1.8)),
            ("Russian, peaks at -14 dBFS", scaled(try speak("Привет, это проверка записи голоса на русском языке.", voice: "Milena", name: "video-3", work: work), peak: -14)),
            ("room noise", silence(0.6)),
        ]
        let clean = parts.flatMap(\.samples)
        let mixed = zip(clean, noise(count: clean.count)).map { $0 + $1 }
        let sound = work.appendingPathComponent("video.wav")
        try writeWav(mixed, to: sound)

        let audio = recorderAudio(mixed, fps: fps)
        let levels = decibels(audio)
        let now = heightsNow(audio, fps: fps)
        // (heights on a 1x display, heights on a 2x display) for each column.
        let columns = [("build-11", heightsBuild11(levels, fps: fps, scale: 1), heightsBuild11(levels, fps: fps, scale: 2)),
                       ("build-12", heightsBuild12(levels, fps: fps, scale: 1), heightsBuild12(levels, fps: fps, scale: 2)),
                       ("new (build-14)", now, now)]

        // The numbers behind the picture, one line per frame, for plotting.
        let trace = audio.indices.map { f in
            "\(f),\(levels[f].map { String(format: "%.1f", $0) } ?? "")," + columns[1].1[f].map { String(format: "%.0f", $0) }.joined(separator: ",")
                + "," + now[f].map { String(format: "%.2f", $0) }.joined(separator: ",")
        }
        try ("frame,level dB,build-12 bars 1x (7),new bars (7)\n" + trace.joined(separator: "\n") + "\n")
            .write(to: work.appendingPathComponent("video-trace.csv"), atomically: true, encoding: .utf8)
        if ProcessInfo.processInfo.environment["PILLV5_NO_VIDEO"] != nil { return }

        let frames = work.appendingPathComponent("video-frames")
        try? FileManager.default.removeItem(at: frames)
        try FileManager.default.createDirectory(at: frames, withIntermediateDirectories: true)

        let size = CGSize(width: 1920, height: 1080)
        let big = CGSize(width: tile.width * 4, height: tile.height * 4)
        let context = bitmap(width: Int(size.width), height: Int(size.height))
        context.interpolationQuality = .none
        for frame in 0..<audio.count {
            context.setFillColor(paper)
            context.fill(CGRect(origin: .zero, size: size))
            for (index, column) in columns.enumerated() {
                let x = (size.width * (CGFloat(index) + 0.5) / 3 - big.width / 2).rounded()
                text(column.0, size: 26, at: CGPoint(x: x, y: 1020), in: context)
                text("1x display, real size (watch the video at 100%)", at: CGPoint(x: x, y: 968), in: context)
                context.draw(pill(column.1[frame], scale: 1), in: CGRect(x: x + (big.width - tile.width) / 2, y: 876, width: tile.width, height: tile.height))
                text("1x display, the same pixels four times larger", at: CGPoint(x: x, y: 826), in: context)
                context.draw(pill(column.1[frame], scale: 1), in: CGRect(x: x, y: 502, width: big.width, height: big.height))
                text("2x display, twice larger", at: CGPoint(x: x, y: 452), in: context)
                context.draw(pill(column.2[frame], scale: 2), in: CGRect(x: x, y: 128, width: big.width, height: big.height))
            }
            // Which part of the audio is playing.
            var end = 0
            let sample = Int(Double(frame) / fps * sampleRate)
            let caption = parts.first { part in end += part.samples.count; return sample < end }?.caption ?? ""
            text(caption, size: 26, at: CGPoint(x: (size.width / 6 - big.width / 2).rounded(), y: 60), in: context)
            try NSBitmapImageRep(cgImage: context.makeImage()!).representation(using: .png, properties: [:])!
                .write(to: frames.appendingPathComponent(String(format: "%04d.png", frame)))
        }

        let ffmpeg = Process()
        ffmpeg.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        // 4:4:4 would keep the pixels exact but does not play everywhere; at this quality the
        // grey bars survive 4:2:0 without visible change.
        ffmpeg.arguments = ["ffmpeg", "-y", "-loglevel", "error", "-framerate", "60", "-i", frames.appendingPathComponent("%04d.png").path,
                            "-i", sound.path, "-c:v", "libx264", "-crf", "10", "-pix_fmt", "yuv420p", "-r", "60",
                            "-c:a", "aac", "-b:a", "192k", "-shortest", url.path]
        try ffmpeg.run()
        ffmpeg.waitUntilExit()
        guard ffmpeg.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown) }
        print("wrote \(url.lastPathComponent) (\(audio.count) frames)")
    }

    // MARK: Helpers

    static func writeWav(_ samples: [Float], to url: URL) throws {
        let format = AVAudioFormat(standardFormatWithSampleRate: sampleRate, channels: 1)!
        let buffer = AVAudioPCMBuffer(pcmFormat: format, frameCapacity: AVAudioFrameCount(samples.count))!
        buffer.frameLength = AVAudioFrameCount(samples.count)
        samples.withUnsafeBufferPointer { buffer.floatChannelData![0].update(from: $0.baseAddress!, count: samples.count) }
        try? FileManager.default.removeItem(at: url)
        let file = try AVAudioFile(forWriting: url, settings: format.settings)
        try file.write(from: buffer)
    }

    private static func text(_ string: String, size: CGFloat = 18, at point: CGPoint, in context: CGContext) {
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: size), .foregroundColor: NSColor(white: 0.6, alpha: 1)]).draw(at: point)
        NSGraphicsContext.restoreGraphicsState()
    }

    private static func bitmap(width: Int, height: Int) -> CGContext {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    }
}
