import AppKit
import DictationCore
import QuartzCore

/// Geometry of the live text panel, in points.
package enum LiveTextMetrics {
    /// Width of the surface. Wide enough for about 60 characters a line, so eight lines hold
    /// the last 15 to 20 seconds of speech.
    package static let width: CGFloat = 420
    package static let maxLines = 8
    /// One line of text plus the insets is 38 pt, the height of the pill.
    package static let lineHeight: CGFloat = 18
    static let insetX: CGFloat = 14
    static let insetY: CGFloat = 10
    /// Space between the panel's surface and the top of the pill.
    package static let gap: CGFloat = 8
    /// Same corner as the pill: the two read as one family.
    static let cornerRadius = PillMetrics.cornerRadius
    static let fontSize: CGFloat = 13
    /// Only this much of the end of the text is laid out; eight lines never need more, and a
    /// ten minute take stays cheap to draw.
    static let keptCharacters = 1_200

    package static func plateSize(lines: Int) -> CGSize {
        CGSize(width: width, height: 2 * insetY + CGFloat(max(1, min(lines, maxLines))) * lineHeight)
    }
}

/// Draws the live text panel with Core Graphics, for the app's view and the development renderer.
package enum LiveTextArt {
    /// Words still being worked out: white, dimmer than the settled text.
    static let tailAlpha: CGFloat = 0.5

    /// The text as drawn: the end of it, settled in white and the tail dimmer.
    package static func attributed(_ display: LiveTextState.Display) -> NSAttributedString {
        let font = NSFont.systemFont(ofSize: LiveTextMetrics.fontSize)
        let paragraph = NSMutableParagraphStyle()
        paragraph.minimumLineHeight = LiveTextMetrics.lineHeight
        paragraph.maximumLineHeight = LiveTextMetrics.lineHeight
        paragraph.lineBreakMode = .byWordWrapping
        // The line box is taller than the font; lift the glyphs to sit in its middle.
        let lift = (LiveTextMetrics.lineHeight - (font.ascender - font.descender)) / 2
        func attributes(_ alpha: CGFloat) -> [NSAttributedString.Key: Any] {
            [.font: font, .foregroundColor: NSColor(srgbRed: 1, green: 1, blue: 1, alpha: alpha),
             .paragraphStyle: paragraph, .baselineOffset: lift]
        }
        var settled = display.settled
        let tail = display.tail
        let gap = settled.isEmpty || tail.isEmpty ? "" : " "
        // Cut from the front at a word, so the visible end never changes.
        let overflow = settled.count + gap.count + tail.count - LiveTextMetrics.keptCharacters
        if overflow > 0 {
            let dropped = settled.dropFirst(min(overflow, settled.count))
            settled = String(dropped.drop { !$0.isWhitespace }.drop { $0.isWhitespace })
        }
        let text = NSMutableAttributedString(string: settled + (settled.isEmpty ? "" : gap), attributes: attributes(1))
        text.append(NSAttributedString(string: tail, attributes: attributes(tailAlpha)))
        return text
    }

    /// The laid out text and how many lines it takes at the panel's width.
    static func layout(_ text: NSAttributedString) -> (manager: NSLayoutManager, container: NSTextContainer, storage: NSTextStorage, lines: Int) {
        let storage = NSTextStorage(attributedString: text)
        let manager = NSLayoutManager()
        let container = NSTextContainer(size: CGSize(width: LiveTextMetrics.width - 2 * LiveTextMetrics.insetX, height: .greatestFiniteMagnitude))
        container.lineFragmentPadding = 0
        manager.addTextContainer(container)
        storage.addLayoutManager(manager)
        manager.ensureLayout(for: container)
        var lines = 0
        manager.enumerateLineFragments(forGlyphRange: manager.glyphRange(for: container)) { _, _, _, _, _ in lines += 1 }
        return (manager, container, storage, lines)
    }

    package static func lineCount(_ display: LiveTextState.Display) -> Int {
        layout(attributed(display)).lines
    }

    /// Draws the surface and the text with the surface's bottom left corner at the origin of
    /// `context` (y pointing up). The newest line sits at the bottom; older lines run off the top,
    /// so while the panel grows the line being spoken stays where it is.
    package static func draw(_ display: LiveTextState.Display, in context: CGContext, size: CGSize) {
        PillArt.drawPlate(in: context, size: size, radius: LiveTextMetrics.cornerRadius)
        let (manager, container, storage, _) = layout(attributed(display))
        withExtendedLifetime(storage) {
            context.saveGState()
            let inset = CGRect(x: LiveTextMetrics.insetX, y: LiveTextMetrics.insetY,
                               width: size.width - 2 * LiveTextMetrics.insetX, height: size.height - 2 * LiveTextMetrics.insetY)
            context.clip(to: inset)
            // Text is laid out top down: flip, with y = 0 at the surface's top edge.
            context.translateBy(x: 0, y: size.height)
            context.scaleBy(x: 1, y: -1)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: context, flipped: true)
            let used = manager.usedRect(for: container).height
            let top = size.height - LiveTextMetrics.insetY - used
            manager.drawGlyphs(forGlyphRange: manager.glyphRange(for: container), at: CGPoint(x: LiveTextMetrics.insetX, y: top))
            NSGraphicsContext.restoreGraphicsState()
            context.restoreGState()
        }
    }
}

/// The panel as a view: one drawing pass, like the pill.
package final class LiveTextView: NSView {
    package var display = LiveTextState.Display(settled: "", tail: "") {
        didSet { if display != oldValue { needsDisplay = true } }
    }

    package override var isOpaque: Bool { false }

    package override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        let m = PillMetrics.margin
        context.translateBy(x: m, y: m)
        LiveTextArt.draw(display, in: context, size: CGSize(width: bounds.width - 2 * m, height: bounds.height - 2 * m))
    }
}

/// A read-only panel above the pill with the take's text so far. Like the pill it never takes
/// focus, lets every click through, and sits on every Space above full-screen apps. It grows
/// upward a line at a time, up to `LiveTextMetrics.maxLines`, then shows the newest lines.
@MainActor
package final class LiveTextPanel {
    private let panel: NSPanel
    private let view = LiveTextView()
    private var lines = 0
    /// Counts presentations and dismissals, so a fade out overtaken by a new show does not take
    /// the panel off screen.
    private var presentation = 0

    /// The pill's fades, so the two arrive and leave together.
    private static let fadeIn = 0.12, fadeOut = 0.09
    /// A line of growth: short, eased out, no overshoot.
    private static let grow = 0.15

    init() {
        panel = NSPanel(contentRect: NSRect(origin: .zero, size: LiveTextMetrics.plateSize(lines: 1)),
                        styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        view.autoresizingMask = [.width, .height]
        panel.contentView = view
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.level = .statusBar
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.animationBehavior = .none
    }

    /// Window frame for `lines` lines of text, centred above the pill whose surface is `pill`
    /// (screen coordinates). The window is larger than the surface by the shadow margin.
    nonisolated package static func frame(abovePill pill: NSRect, lines: Int) -> NSRect {
        let plate = LiveTextMetrics.plateSize(lines: lines)
        let m = PillMetrics.margin
        let x = (pill.midX - plate.width / 2).rounded()
        return NSRect(x: x - m, y: pill.maxY + LiveTextMetrics.gap - m, width: plate.width + 2 * m, height: plate.height + 2 * m)
    }

    func show(_ display: LiveTextState.Display, abovePill pill: NSRect) {
        view.display = display
        let count = min(LiveTextArt.lineCount(display), LiveTextMetrics.maxLines)
        let frame = Self.frame(abovePill: pill, lines: count)
        defer { lines = count }
        if !panel.isVisible || presentationEnding {
            presentation += 1
            panel.setFrame(frame, display: true)
            if !panel.isVisible { panel.alphaValue = 0 }
            panel.orderFrontRegardless()
            NSAnimationContext.runAnimationGroup { context in
                context.duration = Self.fadeIn
                context.timingFunction = CAMediaTimingFunction(name: .easeOut)
                panel.animator().alphaValue = 1
            }
            presentationEnding = false
            return
        }
        guard frame != panel.frame else { return }
        if count == lines || NSWorkspace.shared.accessibilityDisplayShouldReduceMotion {
            panel.setFrame(frame, display: true)
        } else {
            NSAnimationContext.runAnimationGroup { context in
                context.duration = Self.grow
                context.timingFunction = CAMediaTimingFunction(name: .easeOut)
                panel.animator().setFrame(frame, display: true)
            }
        }
    }

    /// Set while a fade out runs, so a show in that moment fades back in instead of growing.
    private var presentationEnding = false

    var isVisible: Bool { panel.isVisible }

    func hide(immediately: Bool) {
        presentation += 1
        let current = presentation
        guard panel.isVisible else { return }
        if immediately {
            panel.alphaValue = 0
            panel.orderOut(nil)
            view.display = .init(settled: "", tail: "")
            return
        }
        presentationEnding = true
        Task { [panel, view] in
            await NSAnimationContext.runAnimationGroup { context in
                context.duration = Self.fadeOut
                panel.animator().alphaValue = 0
            }
            guard self.presentation == current else { return }
            panel.orderOut(nil)
            view.display = .init(settled: "", tail: "")
            self.presentationEnding = false
        }
    }
}
