import AppKit
import SwiftUI

// How the window scrolls, moves and types. The look of its controls is in WindowStyle.swift.

// MARK: Scrolling

/// What the window's scroller needs to know about a scroll view.
private struct ScrollMetrics: Equatable {
    var offset: CGFloat = 0
    var content: CGFloat = 0
    var visible: CGFloat = 0
}

extension View {
    /// Replaces a scroll view's system scroller with the window's own: a thin white bar laid
    /// over the right gutter. The system one is switched off in both of its modes, because with
    /// "Show scroll bars: Always" it takes a strip of its own and pushes the content sideways.
    /// This one never takes space; with that setting it stays visible, otherwise it shows while
    /// scrolling and under the pointer.
    func inkScroller(_ position: Binding<ScrollPosition>, previewVisible: Bool = false) -> some View {
        modifier(InkScroller(position: position, previewVisible: previewVisible))
    }
}

private struct InkScroller: ViewModifier {
    @Binding var position: ScrollPosition
    let previewVisible: Bool
    @State private var metrics = ScrollMetrics()
    @State private var always = NSScroller.preferredScrollerStyle == .legacy
    @State private var awake = false
    @State private var hovering = false
    /// Scroll offset at the start of a drag on the bar; nil when it is not being dragged.
    @State private var dragOrigin: CGFloat?
    @State private var sleep: Task<Void, Never>?

    private static let inset: CGFloat = 3
    private static let minimumLength: CGFloat = 28

    func body(content: Content) -> some View {
        content
            .scrollIndicators(.never)
            .scrollPosition($position)
            .onScrollGeometryChange(for: ScrollMetrics.self) {
                ScrollMetrics(offset: $0.contentOffset.y + $0.contentInsets.top,
                              content: $0.contentSize.height + $0.contentInsets.top + $0.contentInsets.bottom,
                              visible: $0.containerSize.height)
            } action: { old, new in
                metrics = new
                if old.offset != new.offset { wake() }
            }
            .overlay(alignment: .topTrailing) { bar }
            .onReceive(NotificationCenter.default.publisher(for: NSScroller.preferredScrollerStyleDidChangeNotification)) { _ in
                always = NSScroller.preferredScrollerStyle == .legacy
            }
    }

    @ViewBuilder private var bar: some View {
        let track = metrics.visible - 2 * Self.inset
        let travel = metrics.content - metrics.visible
        if travel > 1, track > Self.minimumLength {
            let length = max(Self.minimumLength, track * metrics.visible / metrics.content)
            let progress = min(max(metrics.offset / travel, 0), 1)
            let active = hovering || dragOrigin != nil
            Capsule()
                .fill(Ink.white(active ? 0.42 : 0.24))
                .frame(width: active ? 7 : 5, height: length)
                .padding(.trailing, Self.inset)
                .frame(width: 14, height: length, alignment: .trailing)
                .contentShape(Rectangle())
                .onHover { hovering = $0 }
                .gesture(DragGesture(minimumDistance: 0, coordinateSpace: .global)
                    .onChanged { drag in
                        let origin = dragOrigin ?? metrics.offset
                        dragOrigin = origin
                        let target = origin + drag.translation.height * travel / max(track - length, 1)
                        position.scrollTo(y: min(max(target, 0), travel))
                    }
                    .onEnded { _ in
                        dragOrigin = nil
                        wake()
                    })
                .offset(y: Self.inset + progress * (track - length))
                .opacity(always || awake || active || previewVisible ? 1 : 0)
                .animation(.easeOut(duration: 0.18), value: awake)
                .animation(.easeOut(duration: 0.12), value: active)
                .accessibilityHidden(true)
        }
    }

    /// Shows the bar now and lets it fade a moment after the last movement.
    private func wake() {
        awake = true
        sleep?.cancel()
        sleep = Task {
            try? await Task.sleep(for: .seconds(1.1))
            if !Task.isCancelled { awake = false }
        }
    }
}

// MARK: Window behaviour

/// An empty area that moves the window when dragged, like a title bar. The window's real title
/// bar is only its top 28 points; the header zone and the word mark are taller than that, and a
/// drag that starts on them should not fall through to nothing.
struct WindowDragArea: NSViewRepresentable {
    func makeNSView(context: Context) -> NSView { Handle() }
    func updateNSView(_ view: NSView, context: Context) {}

    private final class Handle: NSView {
        override func mouseDown(with event: NSEvent) {
            guard let window else { return }
            if event.clickCount == 2 {
                // The title bar's double click, as the user set it in System Settings.
                let action = UserDefaults.standard.string(forKey: "AppleActionOnDoubleClick")
                if action != "None", action != "Minimize" { window.zoom(nil) }
            } else {
                window.performDrag(with: event)
            }
        }
    }
}

/// Keeps the caret white and the selection grey in a window that is not a `SettingsWindow`:
/// a popover is a window of its own and gets the system's field editor with the accent colour.
/// Placed behind the popover's content; it recolours whatever editor takes the keyboard.
struct FieldInkWatcher: NSViewRepresentable {
    func makeNSView(context: Context) -> NSView { Watcher() }
    func updateNSView(_ view: NSView, context: Context) {}

    private final class Watcher: NSView {
        private var observation: NSKeyValueObservation?

        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            observation = window?.observe(\.firstResponder, options: [.initial, .new]) { window, _ in
                // AppKit changes the first responder on the main thread only.
                MainActor.assumeIsolated {
                    if let editor = window.firstResponder as? NSTextView { FieldInk.apply(to: editor) }
                }
            }
        }
    }
}
