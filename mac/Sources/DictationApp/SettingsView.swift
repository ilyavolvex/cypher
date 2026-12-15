import DictationEngine
import SwiftUI

/// The sections of the window: three with settings, and the teaser for the paid version, which
/// has none and sits apart at the foot of the sidebar.
package enum SettingsPane: String, CaseIterable, Identifiable {
    case general = "General"
    case dictionary = "Dictionary"
    case history = "History"
    case pro = "Cypher Pro"

    package var id: Self { self }

    /// The sections that hold settings, in sidebar order.
    static let settings: [SettingsPane] = [.general, .dictionary, .history]

    /// The stock symbol of a settings section. The teaser carries the app's own mark instead.
    var symbol: String {
        switch self {
        case .general: "gearshape"
        case .dictionary: "character.book.closed"
        case .history: "clock"
        case .pro: ""
        }
    }
}

/// States that only a pointer or the keyboard can produce, set by the development renderer so
/// its stills can show them. The app always uses the default, which changes nothing.
package struct WindowPreview {
    package var query = ""
    package var hoveredHistoryRow: Int?
    package var selectedHistoryRow: Int?
    package var hoveredWord: Int?
    package var recorderListening = false
    package var searchFocused = false
    package var expandedHistoryRow: Int?
    package var copiedHistoryRow: Int?
    package var armedHistoryRow: Int?
    /// The History list has the keyboard.
    package var listFocused = false
    package var confirmClear = false
    package var shortcutRefusal: String?
    /// Shows the scroller as it looks while scrolling.
    package var scrollerVisible = false
    /// The sidebar's Cypher Pro item as it looks under the pointer.
    package var hoveredPro = false

    package init() {}
}

/// The app's one window: a fixed sidebar on the left, and on the right a header zone that is the
/// same in every section with the section's content below it. Nothing in the frame depends on
/// the section, so switching sections moves nothing.
package struct SettingsView: View {
    let model: AppModel
    let preview: WindowPreview
    @State var pane: SettingsPane
    @State private var query: String
    /// True once the section's content has scrolled under the header, which then gets its rule.
    @State private var scrolled = false
    /// The Clear History confirmation is up. It belongs to the window, not to the History
    /// section, because it covers and blocks all of it.
    @State private var confirmClear: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    package init(model: AppModel, pane: SettingsPane = .general, preview: WindowPreview = WindowPreview()) {
        self.model = model
        self.preview = preview
        _pane = State(initialValue: pane)
        _query = State(initialValue: preview.query)
        _confirmClear = State(initialValue: preview.confirmClear)
    }

    package var body: some View {
        HStack(spacing: 0) {
            Sidebar(pane: $pane, model: model, previewHoverPro: preview.hoveredPro)
            Ink.hairline.frame(width: 1)
            VStack(spacing: 0) {
                header
                Group {
                    switch pane {
                    case .general: GeneralPane(model: model, scrolled: $scrolled, preview: preview)
                    case .dictionary: DictionaryPane(model: model, scrolled: $scrolled, preview: preview)
                    case .history: HistoryPane(model: model, query: $query, scrolled: $scrolled, confirmClear: $confirmClear, preview: preview)
                    case .pro: ProPane()
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            }
        }
        .frame(minWidth: Grid.minimumSize.width, minHeight: Grid.minimumSize.height)
        .background(Ink.window)
        // Nothing behind the confirmation takes a click or the keyboard while it is up.
        .disabled(confirmClear)
        .overlay {
            if confirmClear {
                ClearHistoryConfirmation(count: model.history.items.count,
                                         cancel: { confirmClear = false },
                                         clear: {
                                             model.history.clear()
                                             confirmClear = false
                                         })
                    .transition(.opacity)
            }
        }
        .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: confirmClear)
        // The frame is laid out from the window's top edge, under the transparent title bar.
        .ignoresSafeArea()
        // Always dark, like the pill; white stands in for the accent wherever the system asks for one.
        .environment(\.colorScheme, .dark)
        .tint(.white)
        .focusEffectDisabled()
        .onChange(of: pane) { scrolled = false }
    }

    /// Title on the left, the section's one tool on the right. Its height never changes: the
    /// History search field lives inside it instead of adding a toolbar.
    private var header: some View {
        HStack(spacing: 16) {
            HStack(spacing: 8) {
                // The teaser's title is the same text in the same place; only "Pro" is drawn as its badge.
                Text(pane == .pro ? AppInfo.name : pane.rawValue)
                    .font(.system(size: 20, weight: .semibold))
                    .tracking(-0.2)
                    .foregroundStyle(Ink.text)
                if pane == .pro { ProBadge(height: 20) }
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(pane.rawValue)
            .accessibilityAddTraits(.isHeader)
            Spacer(minLength: 0)
            if pane == .history {
                SearchField(text: $query, previewFocused: preview.searchFocused)
                    .frame(width: 220)
            }
        }
        .frame(height: 28)
        .padding(.top, Grid.headerLine - 14)
        .padding(.bottom, Grid.headerHeight - Grid.headerLine - 14)
        .column()
        // The whole header zone moves the window, like the title bar it stands in for.
        .background(WindowDragArea())
        .overlay(alignment: .bottom) { Hairline().opacity(scrolled ? 1 : 0) }
    }
}

/// Asks before every saved dictation is removed. Drawn by the window itself, over all of it, in
/// place of the system alert. Cancel is the white button and takes both Return and Escape, so
/// no stray key press clears anything; clearing takes a click on the button that says so.
struct ClearHistoryConfirmation: View {
    let count: Int
    let cancel: () -> Void
    let clear: () -> Void

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 12, style: .continuous)
        ZStack {
            Color.black.opacity(0.55)
                .contentShape(Rectangle())
                .onTapGesture(perform: cancel)
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 0) {
                Text("Clear all history?")
                    .font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(Ink.text)
                    .accessibilityAddTraits(.isHeader)
                Text(message)
                    .font(.system(size: 12))
                    .foregroundStyle(Ink.secondary)
                    .lineSpacing(2)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 6)
                HStack(spacing: 8) {
                    Spacer(minLength: 0)
                    Button("Clear History", action: clear)
                        .buttonStyle(InkButtonStyle(height: 28))
                    Button("Cancel", action: cancel)
                        .buttonStyle(InkButtonStyle(prominent: true, height: 28, minWidth: 64))
                        .keyboardShortcut(.defaultAction)
                }
                .padding(.top, 20)
            }
            // Escape cancels too. A key equivalent needs a button to carry it; this one is never seen.
            .background {
                Button("Cancel", action: cancel)
                    .keyboardShortcut(.cancelAction)
                    .opacity(0)
                    .accessibilityHidden(true)
            }
            .padding(20)
            .frame(width: 340)
            .background(shape.fill(Color(white: 22.0 / 255)))
            .hairlineBorder(shape, 0.14)
            .shadow(color: .black.opacity(0.5), radius: 30, y: 12)
            .accessibilityElement(children: .contain)
            .accessibilityAddTraits(.isModal)
        }
    }

    private var message: String {
        let what = count == 1 ? "The 1 saved dictation is" : "All \(count) saved dictations are"
        return "\(what) removed from this Mac. This cannot be undone."
    }
}

/// Mark and word mark, the three sections, the Cypher Pro teaser at the foot, the version. Arrow
/// keys move between all four while the sidebar has the keyboard, as in a system sidebar.
private struct Sidebar: View {
    @Binding var pane: SettingsPane
    let model: AppModel
    var previewHoverPro = false
    @FocusState private var focused: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 9) {
                CypherMark()
                    .fill(Color.white)
                    .frame(width: 18, height: 18)
                    .accessibilityHidden(true)
                // Heavy and slightly condensed: the weight of the mark's segments, in the system face.
                Text(AppInfo.name)
                    .font(.system(size: 18, weight: .heavy))
                    .fontWidth(.condensed)
                    .tracking(0.3)
                    .foregroundStyle(Color.white)
            }
            .frame(height: 28)
            .padding(.top, Grid.headerLine - 14)
            .padding(.bottom, Grid.headerHeight - Grid.headerLine - 14)
            .padding(.leading, 20)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(WindowDragArea())

            // One keyboard target from the first section down to the teaser, so the arrow
            // keys walk all four although they sit at opposite ends of the sidebar.
            VStack(spacing: 0) {
                VStack(spacing: 2) {
                    ForEach(SettingsPane.settings) { item in
                        SidebarItem(pane: item, selected: item == pane, keyboard: focused) { select(item) }
                    }
                }
                .padding(.horizontal, 12)

                Spacer(minLength: 0)

                // Lives here, not in a section: it shows whichever section is open, and when the
                // model is ready and it goes away, nothing in the window moves.
                ModelStatus(phase: model.modelPhase, retry: model.loadModel)
                    .padding(.horizontal, 12)
                    .padding(.bottom, 14)

                // Not a fourth setting: pinned to the foot, under a rule of its own.
                Hairline()
                    .padding(.horizontal, 20)
                    .padding(.bottom, 10)
                SidebarItem(pane: .pro, selected: pane == .pro, keyboard: focused, previewHover: previewHoverPro) { select(.pro) }
                    .padding(.horizontal, 12)
                    .padding(.bottom, 12)
            }
            // The keyboard target lies behind the items instead of around them, so the button in
            // the model status does not take the sidebar's focus for its own and draw a ring.
            .background {
                Color.clear
                    .focusable()
                    .focused($focused)
                    .onMoveCommand(perform: move)
            }
            .accessibilityElement(children: .contain)
            .accessibilityLabel("Sections")

            Text(AppInfo.versionLine)
                .font(.system(size: 11))
                .monospacedDigit()
                .foregroundStyle(Ink.tertiary)
                .lineLimit(1)
                .padding(.leading, 20)
                .padding(.bottom, 16)
        }
        .frame(width: Grid.sidebarWidth, alignment: .leading)
        .frame(maxHeight: .infinity)
        .background(Ink.sidebar)
    }

    private func select(_ item: SettingsPane) {
        pane = item
        focused = true
    }

    private func move(_ direction: MoveCommandDirection) {
        let all = SettingsPane.allCases
        guard let index = all.firstIndex(of: pane) else { return }
        switch direction {
        case .up where index > 0: pane = all[index - 1]
        case .down where index < all.count - 1: pane = all[index + 1]
        default: break
        }
    }
}

private struct SidebarItem: View {
    let pane: SettingsPane
    let selected: Bool
    /// The sidebar has the keyboard: the selected item is a step brighter, so arrow keys have a visible target.
    let keyboard: Bool
    var previewHover = false
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        let hot = hovering || previewHover
        let shape = RoundedRectangle(cornerRadius: Grid.controlRadius, style: .continuous)
        HStack(spacing: 10) {
            Group {
                if pane == .pro {
                    CypherMark().fill(.foreground).frame(width: 13, height: 13)
                } else {
                    Image(systemName: pane.symbol).font(.system(size: 13, weight: .medium))
                }
            }
            .frame(width: 16, height: 16)
            Text(pane == .pro ? AppInfo.name : pane.rawValue)
                .font(.system(size: 13, weight: .medium))
            if pane == .pro {
                ProBadge(height: 15)
                    .opacity(selected ? 1 : (hot ? 0.9 : 0.72))
                    .padding(.leading, -3)
            }
            Spacer(minLength: 0)
        }
        .foregroundStyle(selected ? Ink.white(0.96) : Ink.white(hot ? 0.8 : 0.56))
        .padding(.horizontal, 8)
        .frame(height: 30)
        .background(shape.fill(Ink.white(selected ? (keyboard ? 0.13 : 0.09) : (hot ? 0.045 : 0))))
        .contentShape(shape)
        .onHover { hovering = $0 }
        .onTapGesture(perform: action)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(pane == .pro ? "\(pane.rawValue), coming soon" : pane.rawValue)
        .accessibilityAddTraits(selected ? [.isButton, .isSelected] : .isButton)
        .accessibilityAction(.default, action)
    }
}

/// "PRO" as a badge: a white block with its corners cut at 45 degrees, like the segments of the
/// mark, and heavy wide capitals knocked out in the window's black. Black and white only. The
/// same drawing at every size; `height` is the block's height in points.
package struct ProBadge: View {
    let height: CGFloat
    /// The alternative considered: the same block as an outline with white letters.
    var outlined = false

    package init(height: CGFloat, outlined: Bool = false) {
        self.height = height
        self.outlined = outlined
    }

    package var body: some View {
        let shape = CutCorners(cut: height * 0.28)
        Text("PRO")
            .font(.system(size: height * 0.62, weight: .black))
            .fontWidth(.expanded)
            .tracking(height * 0.035)
            .lineLimit(1)
            .fixedSize()
            .foregroundStyle(outlined ? Color.white : Ink.window)
            .padding(.horizontal, height * 0.36)
            .frame(height: height)
            .background(outlined ? AnyShapeStyle(Color.clear) : AnyShapeStyle(Color.white), in: shape)
            .overlay { if outlined { shape.strokeBorder(Color.white, lineWidth: max(1, height / 15)) } }
            .accessibilityLabel("Pro")
    }
}

/// A rectangle with all four corners cut off straight.
struct CutCorners: InsettableShape {
    let cut: CGFloat
    var inset: CGFloat = 0

    func path(in rect: CGRect) -> Path {
        let r = rect.insetBy(dx: inset, dy: inset)
        let c = max(0, cut - inset * 0.4)
        var path = Path()
        path.addLines([
            CGPoint(x: r.minX + c, y: r.minY), CGPoint(x: r.maxX - c, y: r.minY), CGPoint(x: r.maxX, y: r.minY + c),
            CGPoint(x: r.maxX, y: r.maxY - c), CGPoint(x: r.maxX - c, y: r.maxY), CGPoint(x: r.minX + c, y: r.maxY),
            CGPoint(x: r.minX, y: r.maxY - c), CGPoint(x: r.minX, y: r.minY + c),
        ])
        path.closeSubpath()
        return path
    }

    func inset(by amount: CGFloat) -> CutCorners { CutCorners(cut: cut, inset: inset + amount) }
}

/// The teaser for the paid version. It has no settings, stores nothing and talks to nothing:
/// one line where the other sections start their content, in the type of their row titles.
struct ProPane: View {
    var body: some View {
        Text("Coming soon ??? $$$")
            .font(.system(size: 13, weight: .medium))
            .foregroundStyle(Ink.text)
            .frame(maxWidth: .infinity, alignment: .leading)
            // General's first line sits 4 pt under the header, on the column's left edge.
            .padding(.top, 4)
            .column()
            .frame(maxHeight: .infinity, alignment: .top)
            .accessibilityLabel("Coming soon")
    }
}

/// The History search field, drawn to sit in the header zone.
struct SearchField: View {
    @Binding var text: String
    var previewFocused = false
    @FocusState private var focused: Bool

    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: "magnifyingglass")
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(Ink.tertiary)
                .accessibilityHidden(true)
            TextField("Search", text: $text, prompt: Text("Search").foregroundStyle(Ink.tertiary))
                .textFieldStyle(.plain)
                .font(.system(size: 13))
                .foregroundStyle(Ink.text)
                .focused($focused)
            if !text.isEmpty {
                Button { text = "" } label: {
                    Image(systemName: "xmark.circle.fill")
                        .font(.system(size: 12))
                        .foregroundStyle(Ink.tertiary)
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Clear search")
            }
        }
        .fieldChrome(focused: focused || previewFocused)
        .onExitCommand { text = "" }
    }
}

/// The speech model's state, shown only while it matters: during the first download, while the
/// model is getting ready after launch, and after a failure. A ready model says nothing.
struct ModelStatus: View {
    let phase: ModelPhase
    let retry: () -> Void

    var body: some View {
        switch phase {
        case .ready:
            EmptyView()
        case .idle, .loading:
            block("Getting ready. About a minute the first time.") {
                ProgressView()
                    .controlSize(.small)
                    .scaleEffect(0.8)
                    .frame(width: 14, height: 14)
            } below: {
                EmptyView()
            }
        case .downloading(let fraction):
            block("Downloading, \(Int(fraction * 100))% of 460 MB. One time only.") {
                EmptyView()
            } below: {
                GeometryReader { bar in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Ink.white(0.14))
                        Capsule().fill(Ink.white(0.92)).frame(width: max(2, bar.size.width * fraction))
                    }
                }
                .frame(height: 2)
                .accessibilityHidden(true)
            }
        case .failed:
            block("Download failed. Check your connection.") {
                EmptyView()
            } below: {
                Button("Try Again", action: retry)
                    .buttonStyle(InkButtonStyle())
            }
        }
    }

    private func block(_ detail: String, @ViewBuilder trailing: () -> some View, @ViewBuilder below: () -> some View) -> some View {
        let shape = RoundedRectangle(cornerRadius: 8, style: .continuous)
        return VStack(alignment: .leading, spacing: 8) {
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text("Speech model")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(Ink.text)
                    Spacer(minLength: 0)
                    trailing()
                }
                Text(detail)
                    .font(.system(size: 11))
                    .monospacedDigit()
                    .foregroundStyle(Ink.secondary)
                    .lineSpacing(1.5)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .accessibilityElement(children: .combine)
            below()
        }
        .padding(10)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(shape.fill(Ink.card))
        .hairlineBorder(shape, 0.11)
    }
}
