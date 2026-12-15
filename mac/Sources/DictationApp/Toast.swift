import AppKit
import SwiftUI

/// A short, quiet message right above the place of the pill, for things the user should know
/// about. It needs no notification permission and never takes focus.
///
/// It is drawn in the pill's language (same fill, edge, corner radius and shadow, the mark on the
/// left) and sits a fixed gap above the pill's top edge, so a recording that starts while a
/// message is up never covers it.
@MainActor
final class Toast {
    /// Space between the pill's top edge and the message.
    static let gapAbovePill: CGFloat = 8

    private var panel: NSPanel?
    private var hideTask: Task<Void, Never>?

    /// `onClick` makes the message a button, for messages that name a place to go (setup). Without
    /// it clicks pass through to whatever is underneath.
    func show(_ message: String, onClick: (() -> Void)? = nil) {
        hideTask?.cancel()
        panel?.orderOut(nil)

        let host = ToastHost(rootView: ToastView(message: message).padding(ToastView.shadowMargin))
        host.frame.size = host.fittingSize
        host.onClick = onClick.map { action in
            { [weak self] in
                self?.dismiss()
                action()
            }
        }
        let panel = NSPanel(contentRect: host.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        panel.contentView = host
        panel.isOpaque = false
        panel.backgroundColor = .clear
        // The window shadow would follow the square window; the view draws its own, like the pill.
        panel.hasShadow = false
        panel.ignoresMouseEvents = onClick == nil
        panel.level = .statusBar
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        if let screen = PillPanel.activeScreen() {
            panel.setFrameOrigin(Self.origin(for: host.frame.size, in: screen.visibleFrame))
        }
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { $0.duration = 0.15; panel.animator().alphaValue = 1 }
        self.panel = panel

        // The panel is invisible to VoiceOver (it never takes focus), so the message is spoken.
        NSAccessibility.post(element: NSApp as Any, notification: .announcementRequested,
                             userInfo: [.announcement: message, .priority: NSAccessibilityPriorityLevel.high.rawValue])

        hideTask = Task { [weak self, weak panel] in
            try? await Task.sleep(for: .seconds(Self.duration(of: message)))
            guard !Task.isCancelled, let panel else { return }
            await NSAnimationContext.runAnimationGroup { $0.duration = 0.25; panel.animator().alphaValue = 0 }
            panel.orderOut(nil)
            if self?.panel === panel { self?.panel = nil }
        }
    }

    private func dismiss() {
        hideTask?.cancel()
        panel?.orderOut(nil)
        panel = nil
    }

    /// Long enough to read: a little over three seconds, more for a message of two lines.
    static func duration(of message: String) -> Double {
        min(7, max(3.2, Double(message.count) * 0.06))
    }

    /// Window origin (the window includes the shadow margin) that centres the message and puts
    /// its bottom edge `gapAbovePill` above the pill's top edge.
    static func origin(for size: CGSize, in area: CGRect) -> NSPoint {
        let bottom = area.minY + PillMetrics.bottomGap + PillMetrics.size.height + gapAbovePill
        return NSPoint(x: (area.midX - size.width / 2).rounded(), y: bottom.rounded() - ToastView.shadowMargin)
    }
}

/// Lets a click reach the message although its panel never becomes key.
private final class ToastHost<Content: View>: NSHostingView<Content> {
    var onClick: (() -> Void)?

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
    override func hitTest(_ point: NSPoint) -> NSView? { onClick == nil ? nil : self }
    override func mouseDown(with event: NSEvent) { onClick?() }
}

/// The message itself: the pill's surface, the mark, and at most two lines of text.
package struct ToastView: View {
    let message: String

    /// Transparent room around the surface, so the soft shadow is not clipped by the window.
    static let shadowMargin: CGFloat = 10
    static let maxWidth: CGFloat = 420

    package init(message: String) {
        self.message = message
    }

    /// The text's width: its own for a message that fits on one line, and for a longer one the
    /// width that splits it into two lines of about the same length (a full first line with one
    /// stray word under it looks like a mistake).
    static func textWidth(of message: String) -> CGFloat {
        // The mark, its gap and the paddings take 52 pt of the surface's width.
        let widest = maxWidth - 52
        let natural = ceil((message as NSString).size(withAttributes: [.font: NSFont.systemFont(ofSize: 13, weight: .medium)]).width) + 1
        if natural <= widest { return natural }
        return min(widest, ceil(natural / 2) + 28)
    }

    package var body: some View {
        // Circular corners, like the pill's Core Graphics outline.
        let shape = RoundedRectangle(cornerRadius: PillMetrics.cornerRadius, style: .circular)
        HStack(alignment: .center, spacing: 8) {
            PillMark()
                .frame(width: PillMetrics.markSize, height: PillMetrics.markSize)
                .accessibilityHidden(true)
            Text(message)
                .font(.system(size: 13, weight: .medium))
                .foregroundStyle(.white)
                .lineLimit(2)
                .lineSpacing(1)
                .multilineTextAlignment(.leading)
                // Height first, then the width: the other way round the text measures itself
                // on one endless line and the second line is cut off.
                .fixedSize(horizontal: false, vertical: true)
                .frame(width: Self.textWidth(of: message), alignment: .leading)
        }
        .padding(.leading, PillMetrics.markOrigin.x)
        .padding(.trailing, 14)
        .padding(.vertical, 9)
        .frame(minHeight: PillMetrics.size.height)
        .background(shape.fill(Color(cgColor: PillArt.fill)))
        .overlay(PillEdge(shape: shape))
        // The pill's shadow: 2 pt down, about 2 pt sigma, black at 0.65.
        .shadow(color: .black.opacity(0.65), radius: 4, x: 0, y: 2)
    }
}

/// The pill's own small-size cut of the mark (wider gaps than the master art), from the same
/// paths the pill fills.
struct PillMark: View {
    var body: some View {
        Canvas { context, size in
            // The segment paths have y pointing up.
            context.translateBy(x: 0, y: size.height)
            context.scaleBy(x: 1, y: -1)
            for segment in PillArt.markSegments(size: min(size.width, size.height)) {
                context.fill(Path(segment), with: .color(.white))
            }
        }
    }
}

/// The pill's edge: a 1 pt ring inside the outline, brightest along the top and settling to a
/// faint hairline from 15 pt down. The stops are at fixed depths in points, so a taller surface
/// keeps the same lit top instead of a stretched one.
private struct PillEdge: View {
    let shape: RoundedRectangle

    var body: some View {
        GeometryReader { box in
            let height = max(box.size.height, 16)
            let stops: [(CGFloat, Double)] = [(0, 0.18), (4, 0.17), (12, 0.11), (15, 0.066), (height, 0.066)]
            shape.strokeBorder(
                LinearGradient(stops: stops.map { .init(color: .white.opacity($0.1), location: $0.0 / height) },
                               startPoint: .top, endPoint: .bottom),
                lineWidth: 1)
        }
        .allowsHitTesting(false)
    }
}
