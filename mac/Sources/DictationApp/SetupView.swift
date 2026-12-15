import AppKit
import DictationCore
import SwiftUI

/// States that only time or a real dictation can produce, set by the development renderer so its
/// stills can show them. The app always uses the default, which changes nothing.
package struct SetupPreview {
    package var tryText = ""
    package var dictated = false
    package var fnHint = false

    package init() {}
}

/// First launch, and the place to fix whatever goes missing later. Same look as the main window:
/// near black, hairlines, the mark and word mark, no colour.
///
/// It has two stages in one window of fixed size, so nothing jumps:
/// 1. every step with its state (microphone, Accessibility, the Globe key when fn is the
///    shortcut, the speech model), each with one action;
/// 2. once all of them are done, a place to try it: hold the key, speak, see the words land.
/// During a first setup the window never closes by itself. Only "Done" or its close button does
/// that, so the user is never left wondering whether setup finished. For a returning user a
/// window that opened by itself closes by itself once every step is done (see LaunchSetup).
package struct SetupView: View {
    let model: AppModel
    let preview: SetupPreview
    let openShortcutSettings: () -> Void
    let done: () -> Void

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var tryText: String
    @State private var dictated: Bool
    @State private var fnHint: Bool
    /// `model.completedDictations` when the try stage came up; a paste above it counts as a
    /// success only once its text is in the field.
    @State private var dictationsAtStart: Int?
    /// A dictation was pasted but did not arrive in the field: another window had the keyboard.
    @State private var missedField = false

    static let size = CGSize(width: 560, height: 560)
    private static let gutter: CGFloat = 28

    package init(model: AppModel, preview: SetupPreview = SetupPreview(),
                 openShortcutSettings: @escaping () -> Void = {}, done: @escaping () -> Void = {}) {
        self.model = model
        self.preview = preview
        self.openShortcutSettings = openShortcutSettings
        self.done = done
        _tryText = State(initialValue: preview.tryText)
        _dictated = State(initialValue: preview.dictated)
        _fnHint = State(initialValue: preview.fnHint)
    }

    package var body: some View {
        let setup = model.setup
        VStack(alignment: .leading, spacing: 0) {
            wordMark
            Group {
                if setup.isComplete {
                    tryStage.transition(.opacity)
                } else {
                    stepsStage(setup).transition(.opacity)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        }
        .padding(.horizontal, Self.gutter)
        .padding(.bottom, 24)
        .frame(width: Self.size.width, height: Self.size.height)
        .background(Ink.window)
        // Laid out from the window's top edge, under the transparent title bar.
        .ignoresSafeArea()
        .environment(\.colorScheme, .dark)
        .tint(.white)
        .focusEffectDisabled()
        .animation(reduceMotion ? nil : .easeOut(duration: 0.2), value: setup.isComplete)
    }

    /// Mark and word mark at the same place and size as in the main window's sidebar.
    private var wordMark: some View {
        HStack(spacing: 9) {
            CypherMark()
                .fill(Color.white)
                .frame(width: 18, height: 18)
                .accessibilityHidden(true)
            Text(AppInfo.name)
                .font(.system(size: 18, weight: .heavy))
                .fontWidth(.condensed)
                .tracking(0.3)
                .foregroundStyle(Color.white)
        }
        .frame(height: 28)
        .padding(.top, Grid.headerLine - 14)
        .padding(.bottom, Grid.headerHeight - Grid.headerLine - 14)
    }

    private func heading(_ title: String, _ line: String) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title)
                .font(.system(size: 20, weight: .semibold))
                .tracking(-0.2)
                .foregroundStyle(Ink.text)
                .accessibilityAddTraits(.isHeader)
            Text(line)
                .font(.system(size: 13))
                .foregroundStyle(Ink.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    // MARK: Stage 1, the steps

    private func stepsStage(_ setup: SetupCheck) -> some View {
        let steps = setup.steps
        // The first step that waits for the user gets the bright button: one obvious next thing.
        let next = steps.firstIndex { !$0.isDone && Self.waitsForUser($0) }
        return VStack(alignment: .leading, spacing: 0) {
            heading("Set up \(AppInfo.name)", Self.progressLine(steps))
                .padding(.top, 8)
                .padding(.bottom, 22)
            Card {
                ForEach(Array(steps.enumerated()), id: \.offset) { index, step in
                    if index > 0 { RowDivider() }
                    row(step, number: index + 1, prominent: index == next)
                }
            }
            Spacer(minLength: 0)
            Text("Speech is turned into text on this Mac. Audio never leaves it.")
                .font(.system(size: 11))
                .foregroundStyle(Ink.tertiary)
        }
    }

    private static func waitsForUser(_ step: SetupCheck.Step) -> Bool {
        switch step {
        case .model(let status): status == .failed(offline: false)
        default: true
        }
    }

    /// What is left, in words. The model is not counted while it only needs time.
    static func progressLine(_ steps: [SetupCheck.Step]) -> String {
        let left = steps.count { !$0.isDone && waitsForUser($0) }
        switch left {
        case 0:
            // Offline, the download is not on its way; say what it waits for.
            return steps.contains(.model(.failed(offline: true))) ? "Waiting for a connection to get the speech model."
                : "Nothing left for you to do. The speech model is on its way."
        case 1: return "One step left."
        default: return "\(["Two", "Three", "Four"][min(left, 4) - 2]) steps left."
        }
    }

    @ViewBuilder private func row(_ step: SetupCheck.Step, number: Int, prominent: Bool) -> some View {
        switch step {
        case .microphone(let permission):
            switch permission {
            case .granted:
                StepRow(number: number, done: true, title: "Microphone", detail: "Allowed.")
            case .notAsked:
                StepRow(number: number, title: "Microphone", detail: "Hears you while you hold the key.") {
                    Button("Allow", action: model.requestMicrophone).buttonStyle(StepButtonStyle(prominent: prominent))
                }
            case .denied:
                StepRow(number: number, title: "Microphone", detail: "Microphone access is off. Turn it on in System Settings.") {
                    Button("Open System Settings", action: model.requestMicrophone).buttonStyle(StepButtonStyle(prominent: prominent))
                }
            }
        case .accessibility(let state):
            switch state {
            case .granted:
                StepRow(number: number, done: true, title: "Accessibility", detail: "Allowed.")
            case .needed, .waitedLong:
                StepRow(number: number, title: "Accessibility", detail: "Needed for the shortcut and for pasting.") {
                    Button("Open System Settings", action: model.requestAccessibility).buttonStyle(StepButtonStyle(prominent: prominent))
                } below: {
                    // Only after a good while: the grant can exist without reaching this process.
                    if state == .waitedLong {
                        HStack(spacing: 6) {
                            Text("Switched it on and nothing happened?")
                                .font(.system(size: 12))
                                .foregroundStyle(Ink.secondary)
                            Button("Restart \(AppInfo.name)", action: model.relaunch).buttonStyle(LinkButtonStyle())
                        }
                    }
                }
            case .broken:
                StepRow(number: number, title: "Accessibility",
                        detail: "Already on? macOS has not passed it on yet. Restart \(AppInfo.name).") {
                    Button("Restart \(AppInfo.name)", action: model.relaunch).buttonStyle(StepButtonStyle(prominent: prominent))
                }
            }
        case .globeKey(let done):
            if done {
                StepRow(number: number, done: true, title: "Globe key", detail: globeDoneLine)
            } else {
                StepRow(number: number, title: "Globe key",
                        detail: "macOS also reacts to fn. Set \u{201C}Press Globe key to\u{201D} to Do Nothing.") {
                    Button("Open Keyboard Settings", action: GlobeKeySetting.openKeyboardSettings).buttonStyle(StepButtonStyle(prominent: prominent))
                } below: {
                    HStack(spacing: 14) {
                        Button("Use Right Option instead") { model.setHotkey(.rightOption) }.buttonStyle(LinkButtonStyle())
                        Button("Skip", action: model.skipGlobeKey).buttonStyle(LinkButtonStyle())
                    }
                }
            }
        case .model(let status):
            switch status {
            case .ready:
                StepRow(number: number, done: true, title: "Speech model", detail: "Ready.")
            case .loading:
                StepRow(number: number, title: "Speech model", detail: "Getting ready. About a minute the first time.") {
                    ProgressView()
                        .controlSize(.small)
                        .scaleEffect(0.8)
                        .frame(width: 16, height: 16)
                }
            case .downloading(let fraction):
                StepRow(number: number, title: "Speech model",
                        detail: "Downloading, \(Int(fraction * 100))% of 460 MB. One time only.") {
                    EmptyView()
                } below: {
                    GeometryReader { bar in
                        ZStack(alignment: .leading) {
                            Capsule().fill(Ink.white(0.14))
                            Capsule().fill(Ink.white(0.92)).frame(width: max(2, bar.size.width * fraction))
                        }
                    }
                    .frame(height: 2)
                    .padding(.top, 2)
                    .accessibilityHidden(true)
                }
            case .failed(let offline):
                if offline {
                    StepRow(number: number, title: "Speech model", detail: "Download paused. Waiting for a connection.")
                } else {
                    StepRow(number: number, title: "Speech model", detail: "Download failed. Check your connection.") {
                        Button("Try Again", action: model.loadModel).buttonStyle(StepButtonStyle(prominent: prominent))
                    }
                }
            }
        }
    }

    private var globeDoneLine: String {
        if model.settings.hotkey != .fn { return "Not needed with your shortcut." }
        return model.settings.globeKeySkipped ? "Left as it is." : "Set to Do Nothing."
    }

    // MARK: Stage 2, try it

    private var tryStage: some View {
        let hotkey = model.settings.hotkey
        return VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                ForEach(hotkey.keycaps, id: \.self) { LargeKeycap(label: $0) }
            }
            .padding(.top, 8)
            .padding(.bottom, 20)
            .accessibilityHidden(true)

            heading("Ready", "Hold \(hotkey.name) and speak. Let go and your words appear.")
                .padding(.bottom, 18)

            TryField(text: $tryText)
                .frame(height: 220)
                .overlay(alignment: .topLeading) {
                    if tryText.isEmpty {
                        Text("Try it here")
                            .font(.system(size: 14))
                            .foregroundStyle(Ink.tertiary)
                            .padding(.leading, 12)
                            .padding(.top, 10)
                            .allowsHitTesting(false)
                    }
                }
                .background(RoundedRectangle(cornerRadius: Grid.cardRadius, style: .continuous).fill(Ink.white(0.045)))
                .hairlineBorder(RoundedRectangle(cornerRadius: Grid.cardRadius, style: .continuous), 0.2)

            tryLine
                .frame(minHeight: 18, alignment: .leading)
                .padding(.top, 12)

            Spacer(minLength: 0)

            HStack {
                Button("Change Shortcut…", action: openShortcutSettings).buttonStyle(InkButtonStyle(quiet: true))
                    .padding(.leading, -10) // the quiet button's text starts on the column's edge
                Spacer()
                Button("Done", action: done)
                    .buttonStyle(StepButtonStyle(prominent: true, minWidth: 76))
                    .keyboardShortcut(.defaultAction)
            }
        }
        .onAppear { dictationsAtStart = model.completedDictations }
        .onChange(of: tryText) { checkTry() }
        .onChange(of: model.completedDictations) { _, count in
            guard let start = dictationsAtStart, count > start else { return }
            fnHint = false
            checkTry()
            // The paste reaches the field a moment after it is sent. Still not there by then: it
            // went to the window that had the keyboard.
            Task {
                try? await Task.sleep(for: .seconds(1))
                if !dictated, model.completedDictations == count { missedField = true }
            }
        }
        .task {
            // Most keyboards without Apple's layout never send fn to macOS. If nothing has
            // happened for a while and the key has never been seen, say so and offer a way out.
            try? await Task.sleep(for: .seconds(20))
            if !Task.isCancelled, !dictated, model.settings.hotkey == .fn, !model.settings.fnKeySeen { fnHint = true }
        }
    }

    /// Success only when the words are in this field: a paste anywhere else (System Settings
    /// still had the keyboard) is not the moment to say the user is done.
    private func checkTry() {
        guard !dictated, let start = dictationsAtStart, model.completedDictations > start,
              let text = model.lastPastedText, !text.isEmpty, tryText.contains(text) else { return }
        dictated = true
        missedField = false
    }

    /// One quiet line under the field: nothing at first, the hint when fn seems to be missing,
    /// where to click when a dictation went to another window, and the closing words once one
    /// arrived here.
    @ViewBuilder private var tryLine: some View {
        if dictated {
            Text("That is all there is to it. \(AppInfo.name) lives in the menu bar.")
                .font(.system(size: 12))
                .foregroundStyle(Ink.secondary)
        } else if missedField {
            Text("Click the field, then hold \(model.settings.hotkey.name) again.")
                .font(.system(size: 12))
                .foregroundStyle(Ink.secondary)
        } else if fnHint, model.settings.hotkey == .fn {
            HStack(spacing: 6) {
                Text("Nothing happening? Your keyboard may not send fn.")
                    .font(.system(size: 12))
                    .foregroundStyle(Ink.secondary)
                Button("Use Right Option instead") { model.setHotkey(.rightOption); fnHint = false }.buttonStyle(LinkButtonStyle())
            }
        } else {
            Color.clear.frame(height: 1)
        }
    }
}

// MARK: Parts

/// One step: its number (a check mark once done), what it is, one line about it, its one action
/// on the right, and room below the line for a second, quieter way out.
private struct StepRow<Trailing: View, Below: View>: View {
    let number: Int
    var done = false
    let title: String
    let detail: String
    @ViewBuilder var trailing: Trailing
    @ViewBuilder var below: Below

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(alignment: .center, spacing: 12) {
                indicator
                VStack(alignment: .leading, spacing: 3) {
                    Text(title)
                        .font(.system(size: 13, weight: .medium))
                        .foregroundStyle(done ? Ink.secondary : Ink.text)
                    Text(detail)
                        .font(.system(size: 12))
                        .monospacedDigit()
                        .foregroundStyle(done ? Ink.tertiary : Ink.secondary)
                        .lineSpacing(1.5)
                        .fixedSize(horizontal: false, vertical: true)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .accessibilityElement(children: .combine)
                .accessibilityLabel("Step \(number), \(title). \(done ? "Done." : detail)")
                trailing
            }
            // Under the text, across the row's full width, so a second line never has to fit
            // beside the button.
            below.padding(.leading, 32)
        }
        .padding(.horizontal, Grid.rowInset)
        .padding(.vertical, 13)
        .frame(minHeight: 60)
    }

    /// Done is a filled white disc with a dark check; to do is an outlined disc with the number.
    private var indicator: some View {
        ZStack {
            if done {
                Circle().fill(Ink.white(0.9))
                Image(systemName: "checkmark")
                    .font(.system(size: 9, weight: .heavy))
                    .foregroundStyle(Ink.window)
            } else {
                Circle().strokeBorder(Ink.white(0.22), lineWidth: 1)
                Text("\(number)")
                    .font(.system(size: 11, weight: .medium))
                    .monospacedDigit()
                    .foregroundStyle(Ink.secondary)
            }
        }
        .frame(width: 20, height: 20)
        .accessibilityHidden(true)
    }
}

extension StepRow where Below == EmptyView {
    init(number: Int, done: Bool = false, title: String, detail: String, @ViewBuilder trailing: () -> Trailing) {
        self.init(number: number, done: done, title: title, detail: detail, trailing: trailing, below: { EmptyView() })
    }
}

extension StepRow where Trailing == EmptyView, Below == EmptyView {
    init(number: Int, done: Bool = false, title: String, detail: String) {
        self.init(number: number, done: done, title: title, detail: detail, trailing: { EmptyView() }, below: { EmptyView() })
    }
}

/// A step's action. `prominent` is the window's one bright button (white with dark text): the
/// next thing to do. The rest look like the main window's push buttons.
struct StepButtonStyle: ButtonStyle {
    var prominent = false
    var minWidth: CGFloat = 0

    func makeBody(configuration: Configuration) -> some View {
        StepButton(configuration: configuration, prominent: prominent, minWidth: minWidth)
    }
}

private struct StepButton: View {
    let configuration: ButtonStyleConfiguration
    let prominent: Bool
    let minWidth: CGFloat
    @State private var hovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Grid.controlRadius, style: .continuous)
        let lift = configuration.isPressed ? 0.08 : (hovering ? 0.04 : 0)
        configuration.label
            .font(.system(size: 12, weight: prominent ? .semibold : .medium))
            .lineLimit(1)
            .foregroundStyle(prominent ? Ink.window : Ink.text)
            .padding(.horizontal, 11)
            .frame(minWidth: minWidth)
            .frame(height: Grid.controlHeight)
            .background(shape.fill(prominent ? Ink.white(configuration.isPressed ? 0.78 : (hovering ? 1 : 0.92)) : Ink.white(0.07 + lift)))
            .hairlineBorder(shape, prominent ? 0 : 0.11)
            .contentShape(shape)
            .onHover { hovering = $0 }
            .whiteFocusRing(shape)
    }
}

/// A second, quieter way out inside a step: underlined text, brighter under the pointer.
struct LinkButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        LinkButton(configuration: configuration)
    }
}

private struct LinkButton: View {
    let configuration: ButtonStyleConfiguration
    @State private var hovering = false

    var body: some View {
        configuration.label
            .font(.system(size: 12, weight: .medium))
            .underline(true, color: Ink.white(hovering ? 0.6 : 0.28))
            .foregroundStyle(hovering || configuration.isPressed ? Ink.text : Ink.white(0.74))
            .contentShape(Rectangle())
            .onHover { hovering = $0 }
            .whiteFocusRing(RoundedRectangle(cornerRadius: 3, style: .continuous))
    }
}

/// The shortcut as a key the size of a real one, the first thing seen on the try stage.
private struct LargeKeycap: View {
    let label: String

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 9, style: .continuous)
        Text(label)
            .font(.system(size: 16, weight: .medium))
            .foregroundStyle(Ink.text)
            .padding(.horizontal, 14)
            .frame(minWidth: 48, minHeight: 44)
            .background(shape.fill(Ink.white(0.1)))
            .hairlineBorder(shape, 0.2)
    }
}

/// The try-out field: a plain multi-line text view that takes the keyboard as soon as it is in
/// the window, so the first dictation lands in it without a click. AppKit, not `TextEditor`,
/// for a white caret and grey selection where the system would use the accent colour.
private struct TryField: NSViewRepresentable {
    @Binding var text: String

    func makeCoordinator() -> Coordinator { Coordinator(text: $text) }

    func makeNSView(context: Context) -> NSScrollView {
        let view = FocusingTextView()
        view.delegate = context.coordinator
        view.string = text
        view.font = .systemFont(ofSize: 14)
        view.textColor = NSColor(white: 1, alpha: 0.92)
        view.insertionPointColor = .white
        view.selectedTextAttributes = [.backgroundColor: NSColor(white: 1, alpha: 0.24)]
        view.drawsBackground = false
        view.isRichText = false
        view.allowsUndo = true
        view.textContainerInset = NSSize(width: 7, height: 10)
        view.isVerticallyResizable = true
        view.autoresizingMask = [.width]
        view.textContainer?.widthTracksTextView = true
        view.setAccessibilityLabel("Try it here")

        let scroll = NSScrollView()
        scroll.documentView = view
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        guard let view = scroll.documentView as? NSTextView, view.string != text else { return }
        view.string = text
    }

    final class Coordinator: NSObject, NSTextViewDelegate {
        let text: Binding<String>
        init(text: Binding<String>) { self.text = text }

        func textDidChange(_ notification: Notification) {
            guard let view = notification.object as? NSTextView else { return }
            text.wrappedValue = view.string
        }
    }

    private final class FocusingTextView: NSTextView {
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            window?.makeFirstResponder(self)
        }
    }
}

/// The setup window: fixed size, always dark, its content drawn right up to the top edge.
package final class SetupWindow: NSWindow {
    /// Development renders keep the window outside every screen so it never shows.
    package var staysOffscreen = false

    package convenience init(rootView: SetupView) {
        self.init(contentRect: NSRect(origin: .zero, size: SetupView.size),
                  styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: true)
        let controller = NSHostingController(rootView: rootView)
        controller.sizingOptions = [] // fixed size: nothing in the window resizes it
        contentViewController = controller
        title = "\(AppInfo.name) Setup" // for Mission Control and VoiceOver; not drawn
        titleVisibility = .hidden
        titlebarAppearsTransparent = true
        isMovableByWindowBackground = true
        appearance = NSAppearance(named: .darkAqua)
        backgroundColor = NSColor(srgbRed: 13.0 / 255, green: 13.0 / 255, blue: 13.0 / 255, alpha: 1)
        setContentSize(SetupView.size)
        isReleasedWhenClosed = false
    }

    override package func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        staysOffscreen ? frameRect : super.constrainFrameRect(frameRect, to: screen)
    }
}
