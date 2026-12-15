import DictationApp
import AppKit
import DictationCore

/// Development tool: the proof sheets for the recording pill (`RenderScreens pillv4 <folder>`).
///
/// Everything here goes through `PillArt`, the same code the app draws with, so the sheets show
/// the pixels the app puts on screen. Written to `<folder>`:
///
///     compare.png     the build-08 pill next to this one, recording and processing, at 1x and
///                     at 4x with hard pixels, and seven steps of the processing mark
///     options.png     the choices behind two numbers: corner radius and the small cut of the mark
///     processing.mp4  two seconds of recording, then two of processing (needs ffmpeg)
///
/// The build-08 tiles are not drawn here (that drawing code is gone); they are the 1x renders
/// that build made, read from `<folder>/../pill-v3`.
enum PillCompareRenderer {
    /// Size of one tile in points and where the pill sits in it (from the top left), matching
    /// the build-08 renders.
    static let tile = CGSize(width: 140, height: 62)
    static let inset: CGFloat = 12
    /// A flat stand-in for a dark desktop.
    static let desktop = CGColor(srgbRed: 0.055, green: 0.07, blue: 0.11, alpha: 1)
    static let paper = CGColor(srgbRed: 0.035, green: 0.04, blue: 0.055, alpha: 1)

    /// Bar heights of the recording still: a word at its peak, symmetric like the live bars.
    static let recording = PillContent.bars([6, 10, 14, 16, 14, 10, 6])
    /// The processing still: the bright point on the fourth segment, the left side of the C.
    static let processing = PillContent.processing(wave: 3)

    static func render(to folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var rows: [(name: String, before: CGImage, after: CGImage)] = []
        for (name, content) in [("recording", recording), ("processing", processing)] {
            let url = folder.appendingPathComponent("../pill-v3/cypher-\(name).png").standardizedFileURL
            guard let source = CGImageSourceCreateWithURL(url as CFURL, nil), let before = CGImageSourceCreateImageAtIndex(source, 0, nil) else {
                throw CocoaError(.fileReadNoSuchFile, userInfo: [NSFilePathErrorKey: url.path])
            }
            try write(pill(content, scale: 2), to: folder.appendingPathComponent("cypher-\(name)@2x.png"))
            rows.append((name, before, pill(content, scale: 1)))
        }
        try write(sheet(rows), to: folder.appendingPathComponent("compare.png"))
        try write(options(), to: folder.appendingPathComponent("options.png"))
        try MainActor.assumeIsolated { try checkView(recording, in: folder) }
        try video(to: folder.appendingPathComponent("processing.mp4"))
    }

    /// Draws the app's own view the way AppKit does and saves it, as a check that the view shows
    /// what `PillArt` draws (the sheets bypass the view).
    @MainActor private static func checkView(_ content: PillContent, in folder: URL) throws {
        let view = RecordingPillView()
        view.content = content
        let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
        view.cacheDisplay(in: view.bounds, to: rep)
        try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("cypher-view-check.png"))
        print("wrote cypher-view-check.png (\(rep.pixelsWide) x \(rep.pixelsHigh) px)")
    }

    /// One tile with the pill on the desktop colour, at `scale` device pixels per point.
    static func pill(_ content: PillContent, scale: CGFloat, tile: CGSize = tile, inset: CGFloat = inset,
                     radius: CGFloat = PillMetrics.cornerRadius) -> CGImage {
        let context = bitmap(width: Int(tile.width * scale), height: Int(tile.height * scale))
        context.setFillColor(desktop)
        context.fill(CGRect(x: 0, y: 0, width: context.width, height: context.height))
        context.scaleBy(x: scale, y: scale)
        context.translateBy(x: inset, y: tile.height - inset - PillMetrics.size.height)
        PillArt.draw(content, in: context, scale: scale, radius: radius)
        return context.makeImage()!
    }

    /// Two rows (recording, processing), two columns (build-08, now); every cell shows the tile
    /// at 1x above the same pixels at 4x. Below them, the processing mark on each of its seven
    /// segments in turn.
    static func sheet(_ rows: [(name: String, before: CGImage, after: CGImage)]) -> CGImage {
        let zoom: CGFloat = 4, pad: CGFloat = 40, label: CGFloat = 26, gap: CGFloat = 14
        let cellWidth = tile.width * zoom
        let rowHeight = label + tile.height + gap + tile.height * zoom + pad
        // The steps are cropped closer than the tiles above so four fit across the sheet.
        let stepTile = CGSize(width: PillMetrics.size.width + 16, height: PillMetrics.size.height + 18)
        let stepsAcross = 4
        let stepRows = 2
        let stepRowHeight = label + stepTile.height * zoom + gap
        let width = max(pad + 2 * (cellWidth + pad), pad + CGFloat(stepsAcross) * (stepTile.width * zoom + gap) - gap + pad)
        let height = pad + CGFloat(rows.count) * rowHeight + label + CGFloat(stepRows) * stepRowHeight + pad
        let context = bitmap(width: Int(width), height: Int(height))
        context.setFillColor(paper)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        context.interpolationQuality = .none // the zoomed copies must show the real pixels

        for (r, row) in rows.enumerated() {
            let top = height - pad - CGFloat(r) * rowHeight
            for (c, cell) in [("build-08", row.before), ("build-09", row.after)].enumerated() {
                let x = pad + CGFloat(c) * (cellWidth + pad)
                text("\(cell.0), \(row.name), 1x above and 4x below", at: CGPoint(x: x, y: top - 16), in: context)
                let small = CGRect(x: x, y: top - label - tile.height, width: tile.width, height: tile.height)
                context.draw(cell.1, in: small)
                context.draw(cell.1, in: CGRect(x: x, y: small.minY - gap - tile.height * zoom, width: cellWidth, height: tile.height * zoom))
            }
        }

        var top = height - pad - CGFloat(rows.count) * rowHeight
        let stepTime = Int((1000 / PillArt.waveSpeed).rounded())
        text("build-09, processing: the bright point on each segment in turn, one step every \(stepTime) ms, 1x pixels at 4x", at: CGPoint(x: pad, y: top - 16), in: context)
        top -= label
        for step in 0..<7 {
            let x = pad + CGFloat(step % stepsAcross) * (stepTile.width * zoom + gap)
            let y = top - CGFloat(step / stepsAcross) * stepRowHeight
            text("\(step * stepTime) ms", at: CGPoint(x: x, y: y - 16), in: context)
            let image = pill(.processing(wave: Double(step)), scale: 1, tile: stepTile, inset: 8)
            context.draw(image, in: CGRect(x: x, y: y - label - stepTile.height * zoom, width: stepTile.width * zoom, height: stepTile.height * zoom))
        }
        return context.makeImage()!
    }

    /// The alternatives that were looked at for the corner radius and for the small cut of the
    /// mark, so the two numbers in `PillMetrics` can be checked again without guessing.
    static func options() -> CGImage {
        let zoom: CGFloat = 4, pad: CGFloat = 40, label: CGFloat = 26, gap: CGFloat = 14
        let radii: [CGFloat] = [8, 10, 12, 19]
        // Ring thickness and gap in points at 18 pt; the first is the master's own proportion.
        let marks: [(name: String, ring: CGFloat, gap: CGFloat)] = [
            ("master: ring 3.81, gap 0.61", 3.81, 0.61), ("ring 4, gap 1", 4, 1), ("ring 4, gap 1.5", 4, 1.5), ("ring 4, gap 2", 4, 2),
        ]
        let cellWidth = tile.width * zoom
        let radiusRow = label + tile.height + gap + tile.height * zoom + pad
        let markBox: CGFloat = 26, markZoom: CGFloat = 8
        let markRow = label + markBox * markZoom + gap + markBox * markZoom + pad
        let width = pad + CGFloat(radii.count) * (cellWidth + pad)
        let height = pad + radiusRow + markRow
        let context = bitmap(width: Int(width), height: Int(height))
        context.setFillColor(paper)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        context.interpolationQuality = .none

        var top = height - pad
        for (c, radius) in radii.enumerated() {
            let x = pad + CGFloat(c) * (cellWidth + pad)
            text("radius \(Int(radius))\(radius == PillMetrics.size.height / 2 ? " (capsule, as before)" : "")", at: CGPoint(x: x, y: top - 16), in: context)
            let image = pill(recording, scale: 1, radius: radius)
            let small = CGRect(x: x, y: top - label - tile.height, width: tile.width, height: tile.height)
            context.draw(image, in: small)
            context.draw(image, in: CGRect(x: x, y: small.minY - gap - tile.height * zoom, width: cellWidth, height: tile.height * zoom))
        }

        top -= radiusRow
        for (c, mark) in marks.enumerated() {
            let x = pad + CGFloat(c) * (cellWidth + pad)
            text("\(mark.name): 1x above, 2x below", at: CGPoint(x: x, y: top - 16), in: context)
            // The same 18 pt mark on a 1x and on a 2x display, both enlarged to the same size.
            for (row, scale) in [CGFloat(1), 2].enumerated() {
                let image = self.mark(ring: mark.ring, gap: mark.gap, box: markBox, scale: scale)
                let y = top - label - markBox * markZoom - CGFloat(row) * (markBox * markZoom + gap)
                context.draw(image, in: CGRect(x: x, y: y, width: markBox * markZoom, height: markBox * markZoom))
            }
        }
        return context.makeImage()!
    }

    /// The 18 pt mark alone on the pill's fill, centred in a square of `box` points.
    private static func mark(ring: CGFloat, gap: CGFloat, box: CGFloat, scale: CGFloat) -> CGImage {
        let context = bitmap(width: Int(box * scale), height: Int(box * scale))
        context.setFillColor(PillArt.fill)
        context.fill(CGRect(x: 0, y: 0, width: context.width, height: context.height))
        context.scaleBy(x: scale, y: scale)
        let offset = (box - PillMetrics.markSize) / 2
        context.translateBy(x: offset, y: offset)
        context.setFillColor(CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1))
        for segment in PillArt.markSegments(size: PillMetrics.markSize, ring: ring, gap: gap) {
            context.addPath(segment)
            context.fillPath()
        }
        return context.makeImage()!
    }

    // MARK: Video

    static let fps = 60.0

    /// A made-up sentence as microphone levels: syllables as (start, length, peak dB), silence
    /// between them. Only there to make the bars move the way speech moves them.
    private static let syllables: [(start: Double, length: Double, peak: Double)] = [
        (0.08, 0.16, -20), (0.28, 0.14, -25), (0.46, 0.22, -16), (0.74, 0.12, -27), (0.90, 0.20, -18),
        (1.34, 0.15, -22), (1.52, 0.22, -15), (1.78, 0.14, -24),
    ]

    private static func decibels(at time: Double) -> Float {
        for s in syllables where time >= s.start && time < s.start + s.length {
            // A rounded hump over the syllable, 14 dB quieter at its edges than at its peak.
            return Float(s.peak - 14 * (1 - sin(.pi * (time - s.start) / s.length)))
        }
        return -60
    }

    /// Two seconds of recording driven through the meter and bars of build-12 (the app's own now
    /// take audio, not levels; see `PillMotionRenderer` for those), then
    /// two seconds of processing on the app's own clock (`PillArt.wave`). Drawn for a 2x display
    /// and enlarged twice with hard pixels, so the video shows real Retina pixels at 4x.
    static func video(to url: URL) throws {
        let work = URL(fileURLWithPath: ".build/pillv4-work").standardizedFileURL
        try? FileManager.default.removeItem(at: work)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: work) }

        // The same whole-point margin on every side, so nothing lands between pixels.
        let margin: CGFloat = 21
        let frameTile = CGSize(width: PillMetrics.size.width + 2 * margin, height: PillMetrics.size.height + 2 * margin)
        var meter = Build12LevelMeter()
        var bars = Build12PillBars(scale: 2)
        let half = Int(2 * fps)
        for frame in 0..<(2 * half) {
            let content: PillContent
            if frame < half {
                meter.input(decibels: decibels(at: Double(frame) / fps))
                meter.tick(dt: 1 / fps)
                content = .bars(bars.snap(Build12PillBars.heights(levels: meter.levels)))
            } else {
                content = .processing(wave: PillArt.wave(after: Double(frame - half) / fps))
            }
            let image = pill(content, scale: 2, tile: frameTile, inset: margin)
            try NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!
                .write(to: work.appendingPathComponent(String(format: "%04d.png", frame)))
        }

        let ffmpeg = Process()
        ffmpeg.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        ffmpeg.arguments = ["ffmpeg", "-y", "-loglevel", "error", "-framerate", "60", "-i", work.appendingPathComponent("%04d.png").path,
                            "-vf", "scale=iw*2:ih*2:flags=neighbor", "-c:v", "libx264", "-crf", "12", "-pix_fmt", "yuv420p", url.path]
        try ffmpeg.run()
        ffmpeg.waitUntilExit()
        guard ffmpeg.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown) }
        print("wrote \(url.lastPathComponent)")
    }

    private static func text(_ string: String, at point: CGPoint, in context: CGContext) {
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor(white: 0.6, alpha: 1)]).draw(at: point)
        NSGraphicsContext.restoreGraphicsState()
    }

    private static func bitmap(width: Int, height: Int) -> CGContext {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    }

    private static func write(_ image: CGImage, to url: URL) throws {
        try NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!.write(to: url)
        print("wrote \(url.lastPathComponent)")
    }
}
