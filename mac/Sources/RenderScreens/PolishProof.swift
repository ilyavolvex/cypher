import AppKit
import DictationApp
import DictationCore
import DictationEngine
import SwiftUI

/// Stills of everything outside the main window: the setup window in every state, the menu bar
/// menu, the menu bar icon with and without its attention mark, and the messages above the pill.
///
///     RenderScreens polish <folder>
///
/// Writes each still as PNG at 2x, plus sheet.png with all of them.
enum PolishProof {
    typealias Shot = (caption: String, rep: NSBitmapImageRep)

    @MainActor static func render(to folder: URL) throws {
        NSApplication.shared.setActivationPolicy(.accessory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let sections = try stills(to: folder)
        try sheet(sections, to: folder.appendingPathComponent("sheet.png"))
    }

    /// Every still, grouped for the sheet. Also used by `screens`.
    @MainActor static func stills(to folder: URL) throws -> [(title: String, shots: [Shot])] {
        func save(_ name: String, _ caption: String, _ rep: NSBitmapImageRep) throws -> Shot {
            try rep.representation(using: .png, properties: [:])!.write(to: folder.appendingPathComponent(name + ".png"))
            print("wrote \(name).png")
            return (caption, rep)
        }

        // MARK: Setup window
        var setup: [Shot] = []
        func state(_ name: String, _ caption: String, preview: SetupPreview = SetupPreview(), _ configure: (AppModel) -> Void) throws {
            let model = WindowProof.model()
            configure(model)
            setup.append(try save("setup-\(name)", caption, setupShot(model, preview)))
        }
        try state("01-first-launch", "First launch: nothing granted, download running") {
            $0.setPreviewState(microphone: .notDetermined, accessibility: false, phase: .downloading(0.12), globeKeyConflict: true)
        }
        try state("02-microphone-denied", "Microphone denied or revoked") {
            $0.setPreviewState(microphone: .denied, accessibility: false, phase: .downloading(0.3), globeKeyConflict: true)
        }
        try state("03-accessibility", "Accessibility is the next step") {
            $0.setPreviewState(microphone: .authorized, accessibility: false, phase: .downloading(0.42), globeKeyConflict: true)
        }
        try state("04-accessibility-waited", "Accessibility, 30 s after Open System Settings") {
            $0.setPreviewState(microphone: .authorized, accessibility: false, phase: .downloading(0.58), globeKeyConflict: true, waitedLong: true)
        }
        try state("05-accessibility-broken", "Accessibility on, key monitor cannot run") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .downloading(0.58), globeKeyConflict: true, tapBroken: true)
        }
        try state("06-globe-key", "Globe key is the next step") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .downloading(0.87), globeKeyConflict: true)
        }
        try state("07-downloading", "Only the download left") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .downloading(0.87), globeSettled: true)
        }
        try state("08-loading", "Downloaded, model getting ready") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .loading, globeSettled: true)
        }
        try state("09-download-failed", "Download failed with a connection") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .failed("failed"), globeSettled: true)
        }
        try state("10-download-offline", "Download interrupted, no connection") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .failed("offline"), globeSettled: true, offline: true)
        }
        try state("11-try-it", "Everything done: try it") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeSettled: true)
        }
        var hint = SetupPreview()
        hint.fnHint = true
        try state("12-try-it-no-fn", "Try it, 20 s without a dictation, fn never seen", preview: hint) {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeSettled: true, fnKeySeen: false)
        }
        var spoken = SetupPreview()
        spoken.tryText = "Okay, this is my first dictation. It showed up right where the cursor was."
        spoken.dictated = true
        try state("13-done", "After the first dictation", preview: spoken) {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeSettled: true)
        }
        try state("14-try-it-right-option", "Try it with Right Option as the shortcut") {
            $0.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, globeSettled: true, rightOptionShortcut: true)
        }

        // MARK: Menu
        var menus: [Shot] = []
        for dark in [true, false] {
            let tone = dark ? "dark" : "light"
            menus.append(try save("menu-ready-\(tone)", "Ready (\(tone))",
                                  snap(MenuMock(status: "Hold fn and speak"), dark: dark)))
            menus.append(try save("menu-needs-setup-\(tone)", "A permission is missing (\(tone))",
                                  snap(MenuMock(status: "Accessibility access needed", finishSetup: true), dark: dark)))
        }
        menus.append(try save("menu-download-failed-dark", "Download failed, nothing dictated yet",
                              snap(MenuMock(status: "Speech model download failed", finishSetup: true, copyEnabled: false), dark: true)))

        // MARK: Menu bar icon
        let icons = [try save("menubar-icon", "Normal and attention, on a dark and a light menu bar, real size and 6x", snap(MenuBarIconProof(), dark: true))]

        // MARK: Messages
        var toasts: [Shot] = []
        let messages: [(String, String, String, PillContent?)] = [
            ("cancelled", "One line, no pill", "Dictation cancelled.", nil),
            ("no-text-field", "Two lines: nothing in front takes text", "No text field in front? Your words are in the menu: Copy Last Dictation.", nil),
            ("secure-input", "Two lines: secure input", "Secure input is on, so \(AppInfo.name) cannot paste. The text is on the clipboard.", nil),
            ("model-missing", "Clickable: opens setup", "The speech model is missing. Click the \(AppInfo.name) icon to fix it.", nil),
            ("over-recording", "A new recording starts under a message", "Stopped at 10 minutes.", .bars([5, 9, 15, 19, 13, 8, 5])),
            ("over-starting", "Pill in its starting state under a message", "The microphone was not ready yet. Wait for the click.", .starting),
        ]
        for (name, caption, message, pill) in messages {
            toasts.append(try save("toast-\(name)", caption, snap(ToastProof(message: message, pill: pill), dark: true)))
        }
        let pills = [try save("pill-states", "Pill: starting (microphone waking up), recording, processing", snap(PillStatesProof(), dark: true))]

        // MARK: General, the note for keyboards without fn
        let general = WindowProof.model()
        general.setPreviewState(microphone: .authorized, accessibility: true, phase: .ready, fnKeySeen: false)
        let note = [try save("general-no-fn-note", "General while fn has never been seen", WindowProof.shot(general, .general))]

        return [("Setup window", setup), ("Menu bar menu", menus), ("Menu bar icon", icons),
                ("Messages, 8 pt above the pill's place", toasts), ("Pill", pills), ("General", note)]
    }

    // MARK: Capture

    @MainActor private static func setupShot(_ model: AppModel, _ preview: SetupPreview) -> NSBitmapImageRep {
        let window = SetupWindow(rootView: SetupView(model: model, preview: preview))
        window.staysOffscreen = true
        window.setFrameOrigin(NSPoint(x: -20_000, y: -20_000))
        window.orderFrontRegardless()
        RunLoop.main.run(until: Date().addingTimeInterval(0.8))
        let frameView = window.contentView!.superview!
        let rep = bitmap(of: frameView)
        window.orderOut(nil)
        return rep
    }

    /// Any view, in a borderless window outside every screen.
    @MainActor private static func snap(_ view: some View, dark: Bool) -> NSBitmapImageRep {
        let root = view.environment(\.colorScheme, dark ? .dark : .light)
        let window = ScreenRenderer.OffscreenWindow(contentViewController: NSHostingController(rootView: root))
        window.styleMask = [.borderless]
        window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        window.setFrameOrigin(NSPoint(x: -20_000, y: -20_000))
        window.orderFrontRegardless()
        RunLoop.main.run(until: Date().addingTimeInterval(0.6))
        let rep = bitmap(of: window.contentView!)
        window.orderOut(nil)
        return rep
    }

    /// Always 2x, whatever display the tool happens to run on.
    @MainActor private static func bitmap(of view: NSView) -> NSBitmapImageRep {
        let bounds = view.bounds
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(bounds.width * 2), pixelsHigh: Int(bounds.height * 2),
                                   bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                                   bytesPerRow: 0, bitsPerPixel: 0)!
        rep.size = bounds.size
        view.cacheDisplay(in: bounds, to: rep)
        return rep
    }

    // MARK: Sheet

    /// All stills on one canvas, pixel for pixel: a heading per section, the stills left to
    /// right with a caption above each, wrapping at the canvas width.
    @MainActor private static func sheet(_ sections: [(title: String, shots: [Shot])], to url: URL) throws {
        let margin = 60, caption = 56, heading = 90, width = 5_600
        // First pass places everything, second pass draws.
        var placed: [(Shot, CGPoint)] = [], headings: [(String, CGPoint)] = []
        var y = margin
        for section in sections {
            headings.append((section.title, CGPoint(x: margin, y: y)))
            y += heading
            var x = margin, rowHeight = 0
            for shot in section.shots {
                if x > margin, x + shot.rep.pixelsWide + margin > width {
                    x = margin
                    y += rowHeight + caption + margin
                    rowHeight = 0
                }
                placed.append((shot, CGPoint(x: x, y: y)))
                x += shot.rep.pixelsWide + margin
                rowHeight = max(rowHeight, shot.rep.pixelsHigh)
            }
            y += rowHeight + caption + margin
        }
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: y, bitsPerSample: 8, samplesPerPixel: 4,
                                   hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        NSGraphicsContext.saveGraphicsState()
        let context = NSGraphicsContext(bitmapImageRep: rep)!
        context.cgContext.translateBy(x: 0, y: CGFloat(y))
        context.cgContext.scaleBy(x: 1, y: -1)
        NSGraphicsContext.current = NSGraphicsContext(cgContext: context.cgContext, flipped: true)
        NSColor(white: 0.16, alpha: 1).setFill()
        NSRect(x: 0, y: 0, width: width, height: y).fill()
        func text(_ string: String, _ point: CGPoint, _ size: CGFloat, _ weight: NSFont.Weight, _ white: CGFloat) {
            (string as NSString).draw(at: point, withAttributes: [.font: NSFont.systemFont(ofSize: size, weight: weight),
                                                                  .foregroundColor: NSColor(white: white, alpha: 1)])
        }
        for (title, point) in headings { text(title, point, 44, .semibold, 1) }
        for (shot, point) in placed {
            text(shot.caption, point, 26, .medium, 0.8)
            let size = CGSize(width: shot.rep.pixelsWide, height: shot.rep.pixelsHigh)
            shot.rep.draw(in: NSRect(origin: CGPoint(x: point.x, y: point.y + CGFloat(caption)), size: size), from: .zero, operation: .sourceOver,
                          fraction: 1, respectFlipped: true, hints: [.interpolation: NSImageInterpolation.none.rawValue])
        }
        NSGraphicsContext.restoreGraphicsState()
        try rep.representation(using: .png, properties: [:])!.write(to: url)
        print("wrote \(url.lastPathComponent)")
    }
}

/// A faithful drawing of the menu bar menu. The real NSMenu cannot be captured without screen
/// recording, so this mirrors its items, order, font, spacing and material.
struct MenuMock: View {
    let status: String
    var finishSetup = false
    var copyEnabled = true

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            item(status, disabled: true)
            if finishSetup { item("Finish Setup…") }
            item("Copy Last Dictation", disabled: !copyEnabled)
            separator
            item("Settings…", shortcut: "⌘,")
            item("About \(AppInfo.name)")
            separator
            item("Quit \(AppInfo.name)", shortcut: "⌘Q")
        }
        .padding(5)
        .frame(width: 250)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.12), lineWidth: 0.5))
        .padding(24)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var separator: some View {
        Divider().padding(.horizontal, 10).padding(.vertical, 5)
    }

    private func item(_ title: String, shortcut: String? = nil, disabled: Bool = false) -> some View {
        HStack {
            Text(title).foregroundStyle(disabled ? .tertiary : .primary)
            Spacer()
            if let shortcut { Text(shortcut).foregroundStyle(.secondary) }
        }
        .font(.system(size: 13))
        .padding(.horizontal, 10)
        .frame(height: 22)
    }
}

/// The menu bar glyph in both states, on a dark and a light bar, at real size and enlarged.
struct MenuBarIconProof: View {
    var body: some View {
        VStack(spacing: 0) {
            bar(dark: true)
            bar(dark: false)
        }
    }

    private func bar(dark: Bool) -> some View {
        HStack(spacing: 40) {
            ForEach([false, true], id: \.self) { attention in
                HStack(spacing: 24) {
                    glyph(attention, side: 18)
                    glyph(attention, side: 108)
                }
            }
        }
        .foregroundStyle(dark ? Color.white : Color.black)
        .padding(28)
        .background(dark ? Color(white: 0.13) : Color(white: 0.9))
    }

    private func glyph(_ attention: Bool, side: CGFloat) -> some View {
        Image(nsImage: Glyph.menuBar(attention: attention))
            .renderingMode(.template)
            .resizable()
            .interpolation(side > 18 ? .none : .high)
            .frame(width: side, height: side)
    }
}

/// The app's pill view with fixed content, for stills.
struct PillStill: NSViewRepresentable {
    let content: PillContent

    func makeNSView(context: Context) -> RecordingPillView {
        let view = RecordingPillView()
        view.content = content
        return view
    }

    func updateNSView(_ view: RecordingPillView, context: Context) {
        view.content = content
    }
}

/// A message where the app puts it: 8 pt above the pill's top edge. Shown over a dark and a
/// light backdrop, with the pill under it when given.
struct ToastProof: View {
    let message: String
    let pill: PillContent?

    var body: some View {
        HStack(spacing: 0) {
            scene.background(Color(white: 0.1))
            scene.background(Color(white: 0.82))
        }
    }

    private var scene: some View {
        // The pill view carries 10 pt of clear margin on every side for its shadow, so the 8 pt
        // gap between the two surfaces is 2 pt of overlap between the views.
        VStack(spacing: -2) {
            ToastView(message: message)
            PillStill(content: pill ?? .processing(wave: 0))
                .frame(width: PillMetrics.size.width + 20, height: PillMetrics.size.height + 20)
                .opacity(pill == nil ? 0 : 1)
        }
        .padding(.horizontal, 30)
        .padding(.top, 30)
        .padding(.bottom, 14)
        .frame(width: 480)
    }
}

/// The pill's three states side by side.
struct PillStatesProof: View {
    var body: some View {
        HStack(spacing: 0) {
            row.background(Color(white: 0.1))
            row.background(Color(white: 0.82))
        }
    }

    private var row: some View {
        HStack(spacing: 6) {
            ForEach(Array([PillContent.starting, .bars([5, 9, 15, 19, 13, 8, 5]), .processing(wave: 2)].enumerated()), id: \.offset) { _, content in
                PillStill(content: content)
                    .frame(width: PillMetrics.size.width + 20, height: PillMetrics.size.height + 20)
            }
        }
        .padding(20)
    }
}
