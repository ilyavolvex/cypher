import AppKit
import DictationApp
import DictationCore
import DictationEngine
import SwiftUI

/// Stills of the app's window in every state, and the two proof sheets of the window redesign.
///
///     RenderScreens window <folder>
///
/// Writes the states as PNG at 2x. If `<folder>/before/` holds general.png, dictionary.png and
/// history.png of the previous window, it also writes before-after.png; tab-overlay.png (the
/// three sections laid over each other, with guides and measured positions) is always written.
enum WindowProof {
    @MainActor static func render(to folder: URL) throws {
        NSApplication.shared.setActivationPolicy(.accessory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let shots = try states(to: folder)
        try tabOverlay(shots, to: folder.appendingPathComponent("tab-overlay.png"))
        try beforeAfter(shots, before: folder.appendingPathComponent("before"), to: folder.appendingPathComponent("before-after.png"))
        try sheet([("General, minimum size", shots["general-minimum"]!), ("Dictionary, minimum size", shots["dictionary-minimum"]!),
                   ("History, minimum size", shots["history-minimum"]!)], columns: 3, to: folder.appendingPathComponent("minimum-size.png"))
        try sheet([("Dictionary, empty", shots["dictionary-empty"]!), ("History, empty", shots["history-empty"]!),
                   ("History, no results", shots["history-no-results"]!), ("History, row under the pointer, search focused", shots["history-hover"]!),
                   ("General, model downloading, shortcut listening", shots["general-downloading"]!), ("General, model failed", shots["general-failed"]!),
                   ("General, model getting ready", shots["general-loading"]!), ("Languages list (opens in a popover)", shots["languages-list"]!)],
                  columns: 2, to: folder.appendingPathComponent("states.png"))
        try finishing(to: folder.appendingPathComponent("sheet.png"))
    }

    // MARK: Finishing round

    /// The states added in the finishing round (window-v3), on one sheet: History's row actions,
    /// long text and confirmation, the Dictionary at three lengths, a refused shortcut, and the
    /// two lists that open in popovers.
    @MainActor static func finishing(to url: URL) throws {
        let history = filledModel(longTake: true)
        var items: [(String, NSBitmapImageRep)] = []
        func add(_ caption: String, _ model: AppModel, _ pane: SettingsPane, _ edit: (inout WindowPreview) -> Void = { _ in }) {
            var preview = WindowPreview()
            edit(&preview)
            items.append((caption, shot(model, pane, preview)))
        }

        add("History", history, .history)
        add("History, pointer on a row (actions), another row selected with the keyboard", history, .history) {
            $0.hoveredHistoryRow = 3
            $0.selectedHistoryRow = 5
            $0.listFocused = true
        }
        add("History, long dictation opened in full", history, .history) { $0.expandedHistoryRow = 1 }
        add("History, just copied (row 1), delete pressed once (row 3)", history, .history) {
            $0.copiedHistoryRow = 0
            $0.armedHistoryRow = 2
        }
        add("History, Clear History confirmation", history, .history) { $0.confirmClear = true }
        add("History, search with no results", history, .history) { $0.query = "zebra" }

        let empty = model()
        empty.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready)
        add("Dictionary, empty", empty, .dictionary)
        let two = model()
        two.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready)
        for (w, h) in sampleWords.suffix(2) { two.dictionary.add(DictionaryEntry(written: w, heard: h)) }
        add("Dictionary, 2 words", two, .dictionary)
        let full = filledModel()
        for (w, h) in moreWords { full.dictionary.add(DictionaryEntry(written: w, heard: h)) }
        add("Dictionary, full (scroller shown)", full, .dictionary) { $0.scrollerVisible = true }

        add("General, shortcut refused", filledModel(), .general) {
            $0.recorderListening = true
            $0.shortcutRefusal = "Space alone would stop working in other apps. Add ⌘, ⌥ or ⌃."
        }

        items.append(("Languages list (opens in a popover)", floating(LanguageList(selection: .constant([.english, .russian])))))
        let microphones: [PopupOption<String?>] = [
            PopupOption(id: nil, title: "Automatic"),
            PopupOption(id: "a", title: "MacBook Air Microphone", separated: true),
            PopupOption(id: "b", title: "Studio Display Microphone"),
            PopupOption(id: "c", title: "USB Microphone (not connected)"),
        ]
        items.append(("Microphone list (opens in a popover)", floating(PopupList(options: microphones, selected: "a") { _ in })))
        try sheet(items, columns: 2, to: url)
        // Each still also on its own, for a close look.
        let stills = url.deletingLastPathComponent().appendingPathComponent("stills")
        try FileManager.default.createDirectory(at: stills, withIntermediateDirectories: true)
        for (index, item) in items.enumerated() {
            try item.1.representation(using: .png, properties: [:])!.write(to: stills.appendingPathComponent(String(format: "%02d.png", index + 1)))
        }
        try pro(to: url.deletingLastPathComponent())
    }

    /// The Cypher Pro teaser: the sidebar item at rest, under the pointer and selected, the pane,
    /// and the two treatments of "PRO" that were weighed (the white block is the one built in).
    @MainActor static func pro(to folder: URL) throws {
        let ready = model()
        ready.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready)
        var hover = WindowPreview()
        hover.hoveredPro = true
        let badges = floating(VStack(alignment: .leading, spacing: 18) {
            ForEach([false, true], id: \.self) { outlined in
                HStack(spacing: 28) {
                    ProBadge(height: 15, outlined: outlined)
                    ProBadge(height: 20, outlined: outlined)
                    ProBadge(height: 60, outlined: outlined)
                    Text(outlined ? "outlined (not used)" : "white block (built in)")
                        .font(.system(size: 12))
                        .foregroundStyle(Color.white.opacity(0.56))
                }
            }
        }
        .padding(28)
        // At its own ideal size: the panel's window otherwise starts at zero width and squeezes
        // every badge down to its first letter.
        .fixedSize())
        let items = [("Sidebar item at rest", shot(ready, .general)), ("Sidebar item under the pointer", shot(ready, .general, hover)),
                     ("Selected: the Cypher Pro pane", shot(ready, .pro)), ("PRO at 15, 20 and 60 pt, both treatments", badges)]
        try sheet(items, columns: 2, to: folder.appendingPathComponent("pro.png"))
        // The one line pane beside General, to compare its left edge and top offset.
        try sheet([("General", shot(ready, .general)), ("Selected: the Cypher Pro pane", items[2].1)], columns: 2,
                  to: folder.appendingPathComponent("pro-v2.png"))
        try items[2].1.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("stills/pro-pane.png"))
        try items[1].1.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("stills/pro-hover.png"))
        try badges.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("stills/pro-badges.png"))
    }

    static let moreWords = [("Core ML", "core em el"), ("Xcode", "ex code"), ("TestFlight", "test flight"), ("OAuth", "oh auth"),
                            ("WebSocket", "web socket"), ("Figma", ""), ("Notion", ""), ("Tailscale", "tail scale"),
                            ("Hetzner", "hetsner"), ("ffmpeg", "eff eff em peg")]

    static let longTake = "Here is the plan for the week. On Monday I record the first half of the video and send the takes over, so the cut can start while I am at work. On Tuesday evening I look at the first cut and write down every place where the pacing drops, where a pop-up comes too late, and where the music is louder than my voice. Wednesday is for the second half and the screen recordings, which need the window cropped to the app and nothing else in the frame. On Thursday the two halves are joined and the sound gets its pass. Friday is for the thumbnail, the title and the description, and on Saturday morning I watch the whole thing once more on the phone before it goes up."

    /// A view that opens in a popover, drawn on its own: no still of the window can hold one.
    @MainActor static func floating(_ content: some View) -> NSBitmapImageRep {
        let view = content
            .environment(\.colorScheme, .dark)
            .background(Color(white: 13.0 / 255))
            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
            .padding(24)
            .background(Color(white: 0.16))
        let panel = ScreenRenderer.OffscreenWindow(contentViewController: NSHostingController(rootView: view))
        panel.styleMask = [.borderless]
        panel.appearance = NSAppearance(named: .darkAqua)
        panel.setFrameOrigin(NSPoint(x: -20_000, y: -20_000))
        panel.orderFrontRegardless()
        RunLoop.main.run(until: Date().addingTimeInterval(0.6))
        let host = panel.contentView!
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(host.bounds.width * 2), pixelsHigh: Int(host.bounds.height * 2),
                                   bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                   bytesPerRow: 0, bitsPerPixel: 0)!
        rep.size = host.bounds.size
        host.cacheDisplay(in: host.bounds, to: rep)
        panel.orderOut(nil)
        return rep
    }

    // MARK: States

    /// The window in every state worth looking at. Also used by `screens`.
    @MainActor static func states(to folder: URL) throws -> [String: NSBitmapImageRep] {
        var shots: [String: NSBitmapImageRep] = [:]
        func add(_ name: String, _ model: AppModel, _ pane: SettingsPane, _ preview: WindowPreview = WindowPreview(), size: CGSize? = nil) throws {
            let rep = shot(model, pane, preview, size: size)
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("window-\(name).png"))
            print("wrote window-\(name).png")
            shots[name] = rep
        }

        let filled = filledModel()
        let empty = model()
        empty.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready)
        let minimum = CGSize(width: 760, height: 520)
        // The sidebar's version line needs a value outside the bundle; `make window` passes APP_VERSION.

        try add("general", filled, .general)
        try add("dictionary", filled, .dictionary)
        try add("history", filled, .history)
        try add("general-minimum", filled, .general, size: minimum)
        try add("dictionary-minimum", filled, .dictionary, size: minimum)
        try add("history-minimum", filled, .history, size: minimum)
        try add("general-wide", filled, .general, size: CGSize(width: 1280, height: 800))
        let liveOn = filledModel()
        liveOn.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeKeyConflict: true, liveText: true)
        try add("general-live-text-on", liveOn, .general)

        try add("dictionary-empty", empty, .dictionary)
        try add("history-empty", empty, .history)

        var hover = WindowPreview()
        hover.hoveredHistoryRow = 1
        hover.selectedHistoryRow = 3
        hover.searchFocused = true
        try add("history-hover", filled, .history, hover)
        var wordHover = WindowPreview()
        wordHover.hoveredWord = 2
        try add("dictionary-hover", filled, .dictionary, wordHover)
        var search = WindowPreview()
        search.query = "render"
        try add("history-search", filled, .history, search)
        search.query = "zebra"
        try add("history-no-results", filled, .history, search)

        let downloading = model()
        downloading.setPreviewState(microphone: .authorized, accessibility: true, phase: .downloading(0.42))
        var listening = WindowPreview()
        listening.recorderListening = true
        try add("general-downloading", downloading, .general, listening)
        let failed = model()
        failed.setPreviewState(microphone: .notDetermined, accessibility: false, phase: .failed("offline"))
        try add("general-failed", failed, .general)
        let loading = model()
        loading.setPreviewState(microphone: .authorized, accessibility: true, phase: .loading)
        try add("general-loading", loading, .general)

        // The languages list opens in a popover, which no still of the window can hold; it is drawn on its own.
        let rep = floating(LanguageList(selection: .constant([.english, .russian])))
        try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent("window-languages-list.png"))
        print("wrote window-languages-list.png")
        shots["languages-list"] = rep
        return shots
    }

    @MainActor static func model() -> AppModel {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("render-\(UUID().uuidString)")
        let defaults = UserDefaults(suiteName: "render-\(UUID().uuidString)")!
        return AppModel(live: false, settings: Settings(defaults: defaults), supportDirectory: dir)
    }

    /// Neutral sample data: no personal names.
    @MainActor static func filledModel(longTake: Bool = false) -> AppModel {
        let filled = model()
        filled.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeKeyConflict: true)
        for (w, h) in sampleWords { filled.dictionary.add(DictionaryEntry(written: w, heard: h)) }
        let now = Date()
        for (offset, text) in sampleHistory { filled.history.add(text, date: now.addingTimeInterval(offset)) }
        // One take long enough to be cut, second from the top.
        if longTake {
            filled.history.add(Self.longTake, date: now.addingTimeInterval(-60 * 18))
            filled.history.add("Just upload both versions, please.", date: now.addingTimeInterval(-60 * 3))
        }
        return filled
    }

    static let sampleWords = [("Acme Labs", "acme"), ("Kubernetes", "cooper netties"), ("Parakeet", ""), ("FluidAudio", "fluid audio"),
                              ("PostgreSQL", "postgres sequel"), ("macOS", ""), ("GitHub", "git hub"), ("SwiftUI", "swift you eye")]

    static let sampleHistory: [(TimeInterval, String)] = [
        (-86_400 * 1.3, "Remind me to send the invoice to the new client on Monday."),
        (-86_400 * 1.2, "The render finished in eleven minutes, which is twice as fast as the old setup."),
        (-86_400 * 1.1, "Add a note to the changelog: the menu bar icon now follows the system appearance."),
        (-3_600 * 5, "Can you move the review call to Thursday afternoon? Friday does not work for me."),
        (-3_600 * 3, "Thanks for the notes. I will fix the intro and send the next cut tonight."),
        (-3_600 * 2, "Open the pull request, check that the tests pass, and merge it if nothing else changed."),
        (-60 * 31, "Let's keep the pill small and quiet. No glow, no colour, just seven bars that follow my voice, and a short click when it starts and when it stops so I never have to look at the screen to know that it is listening."),
        (-60 * 4, "Just upload both versions, please."),
    ]

    @MainActor static func shot(_ model: AppModel, _ pane: SettingsPane, _ preview: WindowPreview = WindowPreview(), size: CGSize? = nil) -> NSBitmapImageRep {
        let window = SettingsWindow(rootView: SettingsView(model: model, pane: pane, preview: preview))
        window.staysOffscreen = true
        if let size { window.setContentSize(size) }
        window.setFrameOrigin(NSPoint(x: -20_000, y: -20_000))
        window.orderFrontRegardless()
        window.clearInitialFocus()
        // Let SwiftUI lay out, load symbols and settle.
        RunLoop.main.run(until: Date().addingTimeInterval(0.8))
        let frameView = window.contentView!.superview!
        let bounds = frameView.bounds
        // Always 2x, whatever display the tool happens to run on.
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(bounds.width * 2), pixelsHigh: Int(bounds.height * 2),
                                   bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                   bytesPerRow: 0, bitsPerPixel: 0)!
        rep.size = bounds.size
        frameView.cacheDisplay(in: bounds, to: rep)
        window.orderOut(nil)
        return rep
    }

    // MARK: Sheets

    /// A canvas in pixels with the origin at the top left, like the stills it shows.
    @MainActor private static func canvas(_ width: Int, _ height: Int, draw: () -> Void) -> NSBitmapImageRep {
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8, samplesPerPixel: 4,
                                   hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        let context = NSGraphicsContext(bitmapImageRep: rep)!
        NSGraphicsContext.current = context
        context.cgContext.translateBy(x: 0, y: CGFloat(height))
        context.cgContext.scaleBy(x: 1, y: -1)
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context.cgContext, flipped: true)
        NSColor(white: 0.16, alpha: 1).setFill()
        NSRect(x: 0, y: 0, width: width, height: height).fill()
        draw()
        NSGraphicsContext.restoreGraphicsState()
        return rep
    }

    /// Draws a still pixel for pixel with its top left corner at `origin`, optionally cropped
    /// to a top-left region given in pixels.
    @MainActor private static func place(_ rep: NSBitmapImageRep, at origin: CGPoint, alpha: CGFloat = 1, crop: CGSize? = nil) {
        let full = CGSize(width: rep.pixelsWide, height: rep.pixelsHigh)
        let size = crop ?? full
        // Source rectangles are in the rep's own points, origin bottom left.
        let k = rep.size.width / full.width
        let source = NSRect(x: 0, y: (full.height - size.height) * k, width: size.width * k, height: size.height * k)
        rep.draw(in: NSRect(origin: origin, size: size), from: source, operation: .sourceOver, fraction: alpha, respectFlipped: true, hints: [.interpolation: NSImageInterpolation.none.rawValue])
    }

    @MainActor private static func label(_ text: String, at point: CGPoint, size: CGFloat = 30, weight: NSFont.Weight = .medium, color: NSColor = .white) {
        (text as NSString).draw(at: point, withAttributes: [.font: NSFont.monospacedDigitSystemFont(ofSize: size, weight: weight), .foregroundColor: color])
    }

    private static func write(_ rep: NSBitmapImageRep, _ url: URL) throws {
        try rep.representation(using: .png, properties: [:])!.write(to: url)
        print("wrote \(url.lastPathComponent)")
    }

    /// A plain contact sheet: stills side by side with a caption above each.
    @MainActor private static func sheet(_ items: [(String, NSBitmapImageRep)], columns: Int, to url: URL) throws {
        let margin = 60, caption = 70
        let cellW = items.map { $0.1.pixelsWide }.max()!, cellH = items.map { $0.1.pixelsHigh }.max()!
        let rows = (items.count + columns - 1) / columns
        let rep = canvas(margin + columns * (cellW + margin), margin + rows * (caption + cellH + margin)) {
            for (index, item) in items.enumerated() {
                let x = margin + (index % columns) * (cellW + margin), y = margin + (index / columns) * (caption + cellH + margin)
                label(item.0, at: CGPoint(x: x, y: y))
                place(item.1, at: CGPoint(x: x, y: y + caption))
            }
        }
        try write(rep, url)
    }

    @MainActor private static func beforeAfter(_ shots: [String: NSBitmapImageRep], before: URL, to url: URL) throws {
        let names = ["general", "dictionary", "history"]
        let old = names.compactMap { NSBitmapImageRep(data: (try? Data(contentsOf: before.appendingPathComponent("\($0).png"))) ?? Data()) }
        guard old.count == names.count else { print("no before/ stills, skipped before-after.png"); return }
        let margin = 60, caption = 70
        let oldW = old.map(\.pixelsWide).max()!, newW = shots["general"]!.pixelsWide
        let cellH = max(old.map(\.pixelsHigh).max()!, shots["general"]!.pixelsHigh)
        let rep = canvas(margin * 3 + oldW + newW, margin + names.count * (caption + cellH + margin)) {
            for (row, name) in names.enumerated() {
                let y = margin + row * (caption + cellH + margin)
                label("\(name.capitalized), before (build-12)", at: CGPoint(x: margin, y: y))
                place(old[row], at: CGPoint(x: margin, y: y + caption))
                label("\(name.capitalized), after (build-13)", at: CGPoint(x: margin * 2 + oldW, y: y))
                place(shots[name]!, at: CGPoint(x: margin * 2 + oldW, y: y + caption))
            }
        }
        try write(rep, url)
    }

    /// Proof that nothing moves between sections: the three stills laid over each other (anything
    /// that moved would show as a ghost), their top left corners stacked under shared guides, and
    /// positions measured from the pixels.
    @MainActor private static func tabOverlay(_ shots: [String: NSBitmapImageRep], to url: URL) throws {
        let names = ["general", "dictionary", "history"]
        let reps = names.map { shots[$0]! }
        let width = reps[0].pixelsWide, height = reps[0].pixelsHigh
        let margin = 60, caption = 70
        let crop = CGSize(width: 1240, height: 320)
        let guide = NSColor(srgbRed: 1, green: 0.2, blue: 0.7, alpha: 0.9)
        // Guides in points of the window: sidebar edge, title's left edge, the line the word mark,
        // title and search field are centred on, and where the content starts.
        let sidebarEdge = 216.0, titleLeft = 216.0 + 1 + 32, headerLine = 48.0, contentTop = 76.0

        let measures = reps.map(measure)
        let same = Set(measures.map(\.firstItemTop)).count == 1
        let frameDiff = max(differingPixels(reps[0], reps[1]), differingPixels(reps[0], reps[2]))

        let rightX = margin * 2 + width
        let rep = canvas(rightX + Int(crop.width) + margin, margin + caption + max(height, 3 * (Int(crop.height) + 50) + 180) + margin) {
            label("General, Dictionary and History laid over each other", at: CGPoint(x: margin, y: margin))
            for (index, rep) in reps.enumerated() {
                place(rep, at: CGPoint(x: margin, y: margin + caption), alpha: 1 / CGFloat(index + 1))
            }
            label("Top left corner of each section, shared guides", at: CGPoint(x: rightX, y: margin))
            var y = margin + caption
            for (index, rep) in reps.enumerated() {
                place(rep, at: CGPoint(x: rightX, y: y), crop: crop)
                guide.setFill()
                for line in [headerLine, contentTop] {
                    NSRect(x: CGFloat(rightX), y: CGFloat(y) + line * 2, width: crop.width, height: 1).fill()
                }
                let m = measures[index]
                label("\(names[index].capitalized): first sidebar ink at y \(m.firstItemTop) px; title ink from x \(m.titleLeft), y \(m.titleCapTop) px; content ink from y \(m.contentTop) px",
                      at: CGPoint(x: rightX, y: y + Int(crop.height) + 10), size: 20, weight: .regular)
                y += Int(crop.height) + 50
            }
            guide.setFill()
            for line in [sidebarEdge, titleLeft] {
                NSRect(x: CGFloat(rightX) + line * 2, y: CGFloat(margin + caption), width: 1, height: CGFloat(y - margin - caption - 50)).fill()
            }
            label("Guides: x = 216 pt sidebar edge, x = 249 pt title, y = 48 pt header line, y = 76 pt content origin.", at: CGPoint(x: rightX, y: y + 10), size: 20, weight: .regular)
            label(same ? "Sidebar items start on the same pixel row in all three sections." : "SIDEBAR ITEMS MOVE BETWEEN SECTIONS.", at: CGPoint(x: rightX, y: y + 44), size: 20, weight: .semibold)
            label("Pixels that differ in the fixed frame (word mark, version, sidebar edge, title bar strip): \(frameDiff).", at: CGPoint(x: rightX, y: y + 78), size: 20, weight: .semibold)
            label("Title and content ink differ by a pixel or a few only through letter shape (G, D, H) and kind (label or field);", at: CGPoint(x: rightX, y: y + 112), size: 20, weight: .regular)
            label("their boxes are one header view and one origin in code (Grid.headerLine, Grid.headerHeight).", at: CGPoint(x: rightX, y: y + 140), size: 20, weight: .regular)
        }
        try write(rep, url)
    }

    /// Positions read from the pixels of a still, in pixels from the top left.
    private static func measure(_ rep: NSBitmapImageRep) -> (titleLeft: Int, titleCapTop: Int, firstItemTop: Int, contentTop: Int) {
        func bright(_ x: Int, _ y: Int, over level: CGFloat) -> Bool {
            guard let c = rep.colorAt(x: x, y: y) else { return false }
            return (c.redComponent + c.greenComponent + c.blueComponent) / 3 > level
        }
        // Title: first bright column and row in the header zone right of the sidebar.
        var left = Int.max, top = Int.max
        for y in 40..<140 { for x in 440..<900 where bright(x, y, over: 0.5) { left = min(left, x); top = min(top, y) } }
        // First sidebar item: first row below the header zone holding icon or label ink.
        var itemTop = -1
        search: for y in 152..<320 { for x in 40..<400 where bright(x, y, over: 0.3) { itemTop = y; break search } }
        // Content: first row below the header zone that is not plain background, in the column.
        var contentTop = -1
        let base = rep.colorAt(x: 500, y: 150)
        scan: for y in 152..<400 { for x in 500..<1700 where rep.colorAt(x: x, y: y) != base { contentTop = y; break scan } }
        return (left, top, itemTop, contentTop)
    }

    /// Pixels that differ between two stills in the parts of the frame that hold no section
    /// content: the sidebar outside its three items, and the strip above the header line's text.
    private static func differingPixels(_ a: NSBitmapImageRep, _ b: NSBitmapImageRep) -> Int {
        var count = 0
        for y in 0..<a.pixelsHigh {
            for x in 0..<434 where !(152..<360).contains(y) && a.colorAt(x: x, y: y) != b.colorAt(x: x, y: y) { count += 1 }
        }
        for y in 0..<56 { for x in 434..<a.pixelsWide where a.colorAt(x: x, y: y) != b.colorAt(x: x, y: y) { count += 1 } }
        return count
    }
}
