import AppKit
import DictationApp
import DictationCore

/// Proof sheets for 1.1: the locked pill and the live text panel. Everything goes through
/// `PillArt` and `LiveTextArt`, the code the app draws with, and the panel's place comes from
/// `PillPanel.origin(in:)` and `LiveTextPanel.frame(abovePill:lines:)`, the app's own math.
///
///     RenderScreens pillv7 <folder>     pill-normal / pill-locked at 1x and 2x, compare.png
///                                       (1x, 2x and the 1x pixels at 6x), view-check-locked.png
///     RenderScreens livetext <folder>   the panel above the pill at 1, 4 and 8+ lines (2x and
///                                       1x), sheet.png, and screens.png (the place on a small and
///                                       a large screen, to scale)
enum LockAndLiveTextProof {
    static let desktop = CGColor(srgbRed: 0.055, green: 0.07, blue: 0.11, alpha: 1)
    static let paper = CGColor(srgbRed: 0.035, green: 0.04, blue: 0.055, alpha: 1)
    /// A word at its peak, as on the other pill sheets.
    static let speaking = PillContent.bars([6, 10, 14, 16, 14, 10, 6])

    // MARK: Pill

    static func pill(to folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let tile = CGSize(width: 119, height: 62)
        func render(_ content: PillContent, locked: Bool, scale: CGFloat) -> CGImage {
            let context = bitmap(Int(tile.width * scale), Int(tile.height * scale))
            context.setFillColor(desktop)
            context.fill(CGRect(x: 0, y: 0, width: context.width, height: context.height))
            context.scaleBy(x: scale, y: scale)
            context.translateBy(x: 12, y: 12)
            PillArt.draw(content, in: context, scale: scale, locked: locked)
            return context.makeImage()!
        }
        let rows: [(String, PillContent, Bool)] = [
            ("Recording", speaking, false),
            ("Recording, locked (double-tap)", speaking, true),
            ("Recording, locked, quiet", .resting, true),
            ("Starting (microphone waking), locked", .starting, true),
            ("Processing after the stop tap (no lock sign)", .processing(wave: 3), true),
        ]
        for (name, locked) in [("normal", false), ("locked", true)] {
            try write(render(speaking, locked: locked, scale: 1), folder.appendingPathComponent("pill-\(name)@1x.png"))
            try write(render(speaking, locked: locked, scale: 2), folder.appendingPathComponent("pill-\(name)@2x.png"))
        }

        // Sheet: one row per state; 1x, 2x, then the 1x pixels enlarged with hard edges.
        let zoom: CGFloat = 6, pad: CGFloat = 40, label: CGFloat = 30, gap: CGFloat = 30
        let w1 = tile.width, w2 = tile.width * 2, wz = tile.width * zoom
        let rowH = tile.height * zoom
        let width = pad * 2 + w1 + gap + w2 + gap + wz
        let height = pad + CGFloat(rows.count) * (label + rowH + pad)
        let sheet = bitmap(Int(width), Int(height))
        sheet.setFillColor(paper)
        sheet.fill(CGRect(x: 0, y: 0, width: width, height: height))
        sheet.interpolationQuality = .none
        for (index, row) in rows.enumerated() {
            let top = height - pad - CGFloat(index) * (label + rowH + pad)
            text("\(row.0): 1x, 2x, 1x at \(Int(zoom))x", at: CGPoint(x: pad, y: top - 20), in: sheet)
            let y = top - label - rowH
            let one = render(row.1, locked: row.2, scale: 1), two = render(row.1, locked: row.2, scale: 2)
            sheet.draw(one, in: CGRect(x: pad, y: y + rowH - tile.height, width: w1, height: tile.height))
            sheet.draw(two, in: CGRect(x: pad + w1 + gap, y: y + rowH - tile.height * 2, width: w2, height: tile.height * 2))
            sheet.draw(one, in: CGRect(x: pad + w1 + gap + w2 + gap, y: y, width: wz, height: rowH))
        }
        try write(sheet.makeImage()!, folder.appendingPathComponent("compare.png"))

        // The app's view, drawn by AppKit, as a check that it shows what the sheet shows.
        try MainActor.assumeIsolated {
            let view = RecordingPillView()
            view.content = speaking
            view.locked = true
            let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds)!
            view.cacheDisplay(in: view.bounds, to: rep)
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("view-check-locked.png"))
            print("wrote view-check-locked.png")
        }
    }

    // MARK: Live text

    static let samples: [(name: String, display: LiveTextState.Display, locked: Bool)] = [
        ("1-line", .init(settled: "Okay, so the plan for", tail: "today is"), false),
        ("4-lines", .init(settled: "Okay, so the plan for today is simple. First I record the intro at the desk, then the screen part with the new build, and after lunch I go through the takes and mark the ones that", tail: "work for the cut"), true),
        ("8-plus-lines", .init(settled: "Okay, so the plan for today is simple. First I record the intro at the desk, then the screen part with the new build, and after lunch I go through the takes and mark the ones that work for the cut. The thumbnail can wait until tomorrow morning, because I want to see the edit before I decide what goes on it. Then I write the description, check the links in it, and look at the chapters once more. If there is time left in the evening, I start on the script for the next one and send the outline to", tail: "the team so they can"), false),
    ]

    static func liveText(to folder: URL) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var tiles: [(String, CGImage)] = []
        for sample in samples {
            let lines = LiveTextArt.lineCount(sample.display)
            for scale: CGFloat in [2, 1] {
                let image = composite(sample.display, lines: lines, locked: sample.locked, scale: scale)
                try write(image, folder.appendingPathComponent("live-text-\(sample.name)@\(Int(scale))x.png"))
                if scale == 2 {
                    tiles.append(("\(sample.name.replacingOccurrences(of: "-", with: " ")): \(lines) line\(lines == 1 ? "" : "s") of text, \(min(lines, LiveTextMetrics.maxLines)) shown" + (sample.locked ? ", pill locked" : ""), image))
                }
            }
        }
        try write(sheet(tiles), folder.appendingPathComponent("sheet.png"))
        try write(screens(), folder.appendingPathComponent("screens.png"))
    }

    /// The pill at the bottom and the panel above it, placed with the app's own frame math, on a
    /// desktop colour.
    static func composite(_ display: LiveTextState.Display, lines: Int, locked: Bool, scale: CGFloat) -> CGImage {
        let canvas = CGSize(width: LiveTextMetrics.width + 80, height: LiveTextMetrics.plateSize(lines: LiveTextMetrics.maxLines).height + 160)
        let area = NSRect(origin: .zero, size: canvas)
        let pill = pillRect(in: area)
        let panel = LiveTextPanel.frame(abovePill: pill, lines: lines).insetBy(dx: PillMetrics.margin, dy: PillMetrics.margin)
        let context = bitmap(Int(canvas.width * scale), Int(canvas.height * scale))
        context.setFillColor(desktop)
        context.fill(CGRect(x: 0, y: 0, width: context.width, height: context.height))
        context.scaleBy(x: scale, y: scale)
        context.saveGState()
        context.translateBy(x: pill.minX, y: pill.minY)
        PillArt.draw(speaking, in: context, scale: scale, locked: locked)
        context.restoreGState()
        context.saveGState()
        context.translateBy(x: panel.minX, y: panel.minY)
        LiveTextArt.draw(display, in: context, size: panel.size)
        context.restoreGState()
        return context.makeImage()!
    }

    /// The pill's surface in a usable area, from the app's placement.
    static func pillRect(in area: NSRect) -> NSRect {
        let origin = PillPanel.origin(in: area)
        let m = PillMetrics.margin
        return NSRect(x: origin.x + m, y: origin.y + m, width: PillMetrics.size.width, height: PillMetrics.size.height)
    }

    /// A 13 inch MacBook Air (1470 x 956, Dock at the bottom) and a 27 inch display at 2560 x 1440
    /// (Dock hidden), each drawn at a quarter of its size, with the pill and an 8 line panel where
    /// the app puts them, and the distances printed below.
    static func screens() -> CGImage {
        let cases: [(String, NSRect, NSRect)] = [
            ("1470 x 956, Dock 70 pt, menu bar 37 pt", NSRect(x: 0, y: 0, width: 1470, height: 956), NSRect(x: 0, y: 70, width: 1470, height: 849)),
            ("2560 x 1440, Dock hidden, menu bar 25 pt", NSRect(x: 0, y: 0, width: 2560, height: 1440), NSRect(x: 0, y: 4, width: 2560, height: 1411)),
        ]
        let k: CGFloat = 0.5, pad: CGFloat = 40, label: CGFloat = 70
        let width = cases.map { $0.1.width * k }.reduce(pad) { $0 + $1 + pad }
        let height = (cases.map { $0.1.height * k }.max() ?? 0) + pad * 2 + label * 2
        let context = bitmap(Int(width), Int(height))
        context.setFillColor(paper)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        var x = pad
        for (name, screen, visible) in cases {
            let y0 = pad + label
            context.saveGState()
            context.translateBy(x: x, y: y0)
            context.scaleBy(x: k, y: k)
            context.setFillColor(desktop)
            context.fill(screen)
            context.setStrokeColor(CGColor(gray: 1, alpha: 0.25))
            context.setLineWidth(2)
            context.stroke(visible)
            let pill = pillRect(in: visible)
            let panel = LiveTextPanel.frame(abovePill: pill, lines: LiveTextMetrics.maxLines).insetBy(dx: PillMetrics.margin, dy: PillMetrics.margin)
            context.saveGState()
            context.translateBy(x: pill.minX, y: pill.minY)
            PillArt.draw(speaking, in: context, scale: 1)
            context.restoreGState()
            context.saveGState()
            context.translateBy(x: panel.minX, y: panel.minY)
            LiveTextArt.draw(samples[2].display, in: context, size: panel.size)
            context.restoreGState()
            context.restoreGState()
            text(name, at: CGPoint(x: x, y: y0 + screen.height * k + 16), in: context)
            let line = String(format: "panel %.0f x %.0f pt, %.0f pt above the pill, centres %.1f pt apart, top %.0f pt below the usable area",
                              panel.width, panel.height, panel.minY - pill.maxY, abs(panel.midX - pill.midX), visible.maxY - panel.maxY)
            text(line, at: CGPoint(x: x, y: pad + 30), in: context)
            text(String(format: "pill bottom %.0f pt above the usable area's bottom, panel left edge %.0f pt from the screen edge",
                        pill.minY - visible.minY, panel.minX - screen.minX), at: CGPoint(x: x, y: pad + 8), in: context)
            x += screen.width * k + pad
        }
        return context.makeImage()!
    }

    static func sheet(_ tiles: [(String, CGImage)]) -> CGImage {
        let pad: CGFloat = 40, label: CGFloat = 36
        let cellW = CGFloat(tiles.map(\.1.width).max()!), cellH = CGFloat(tiles.map(\.1.height).max()!)
        let width = pad + CGFloat(tiles.count) * (cellW + pad)
        let height = pad * 2 + label + cellH
        let context = bitmap(Int(width), Int(height))
        context.setFillColor(paper)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        for (index, tile) in tiles.enumerated() {
            let x = pad + CGFloat(index) * (cellW + pad)
            text(tile.0, at: CGPoint(x: x, y: height - pad - 20), in: context, size: 22)
            context.draw(tile.1, in: CGRect(x: x, y: pad + cellH - CGFloat(tile.1.height), width: CGFloat(tile.1.width), height: CGFloat(tile.1.height)))
        }
        return context.makeImage()!
    }

    // MARK: Helpers

    private static func text(_ string: String, at point: CGPoint, in context: CGContext, size: CGFloat = 16) {
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: false)
        NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: size), .foregroundColor: NSColor(white: 0.65, alpha: 1)]).draw(at: point)
        NSGraphicsContext.restoreGraphicsState()
    }

    private static func bitmap(_ width: Int, _ height: Int) -> CGContext {
        CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    }

    private static func write(_ image: CGImage, _ url: URL) throws {
        try NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])!.write(to: url)
        print("wrote \(url.lastPathComponent)")
    }
}
