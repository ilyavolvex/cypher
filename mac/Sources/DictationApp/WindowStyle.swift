import AppKit
import SwiftUI

/// The look of the app's window: black and white only, the same family as the recording pill
/// (near black fill, hairline white edges, corner radius 10). State is shown with brightness and
/// weight, never with a colour, so nothing here reads the system accent.
enum Ink {
    /// The pill's fill, 13/255.
    static let window = Color(white: 13.0 / 255)
    /// One step darker, so the sidebar sits behind the content.
    static let sidebar = Color(white: 9.0 / 255)

    /// White at the given strength. Every foreground, fill and line in the window is one of these.
    static func white(_ alpha: Double) -> Color { Color.white.opacity(alpha) }

    static let text = white(0.92)
    static let secondary = white(0.56)
    static let tertiary = white(0.36)
    static let hairline = white(0.08)
    static let border = white(0.11)
    static let card = white(0.03)
}

/// Positions shared by all three sections. They live in one place because the sections must not
/// move against each other: the sidebar, the title line and the content origin are fixed here.
enum Grid {
    static let sidebarWidth: CGFloat = 216
    /// Height of the zone above the content. The word mark, the section title and the History
    /// search field are all centred on `headerLine`.
    static let headerHeight: CGFloat = 76
    static let headerLine: CGFloat = 48
    static let gutter: CGFloat = 32
    /// Widest the content column gets; beyond it lines become too long to read comfortably.
    static let columnMax: CGFloat = 680
    static let cardRadius: CGFloat = 10
    static let controlRadius: CGFloat = 6
    static let controlHeight: CGFloat = 26
    static let rowInset: CGFloat = 16

    static let defaultSize = CGSize(width: 900, height: 660)
    static let minimumSize = CGSize(width: 760, height: 520)
}

extension View {
    /// Places the view in the content column: centred, readable width, the same gutters everywhere.
    func column() -> some View {
        frame(maxWidth: Grid.columnMax)
            .padding(.horizontal, Grid.gutter)
            .frame(maxWidth: .infinity)
    }

    /// A one pixel edge inside the shape, so it stays a hairline on every display scale.
    func hairlineBorder(_ shape: some InsettableShape, _ alpha: Double = 0.08) -> some View {
        modifier(HairlineBorder(shape: shape, alpha: alpha))
    }

    /// The window's own keyboard focus ring: a white outline instead of the system's blue one
    /// (which the window switches off at its root).
    func whiteFocusRing(_ shape: some InsettableShape) -> some View {
        modifier(WhiteFocusRing(shape: shape))
    }
}

private struct HairlineBorder<S: InsettableShape>: ViewModifier {
    let shape: S
    let alpha: Double
    @Environment(\.pixelLength) private var pixel

    func body(content: Content) -> some View {
        content.overlay(shape.strokeBorder(Ink.white(alpha), lineWidth: pixel).allowsHitTesting(false))
    }
}

/// Reads the focus of the control it is drawn inside (a button's label sees its button), which
/// is why it is applied within labels and button styles, never around a whole control.
private struct WhiteFocusRing<S: InsettableShape>: ViewModifier {
    let shape: S
    @Environment(\.isFocused) private var focused

    func body(content: Content) -> some View {
        content.overlay(shape.inset(by: -3).strokeBorder(Ink.white(focused ? 0.7 : 0), lineWidth: 1.5).allowsHitTesting(false))
    }
}

/// A one pixel horizontal rule.
struct Hairline: View {
    var alpha = 0.08
    @Environment(\.pixelLength) private var pixel

    var body: some View {
        Ink.white(alpha).frame(height: pixel)
    }
}

/// The Cypher mark: seven identical segments on an octagonal ring, the eighth position open on
/// the right. Same geometry as the app icon's mark (472 unit canvas), drawn as a vector so it is
/// sharp at any size.
struct CypherMark: Shape {
    private static let segments: [[CGPoint]] = [
        [.init(x: 465.877, y: 339.877), .init(x: 339.877, y: 465.877), .init(x: 298.456, y: 365.877), .init(x: 365.877, y: 298.456)],
        [.init(x: 325.095, y: 472), .init(x: 146.905, y: 472), .init(x: 188.326, y: 372), .init(x: 283.674, y: 372)],
        [.init(x: 132.123, y: 465.877), .init(x: 6.123, y: 339.877), .init(x: 106.123, y: 298.456), .init(x: 173.544, y: 365.877)],
        [.init(x: 0, y: 325.095), .init(x: 0, y: 146.905), .init(x: 100, y: 188.326), .init(x: 100, y: 283.674)],
        [.init(x: 6.123, y: 132.123), .init(x: 132.123, y: 6.123), .init(x: 173.544, y: 106.123), .init(x: 106.123, y: 173.544)],
        [.init(x: 146.905, y: 0), .init(x: 325.095, y: 0), .init(x: 283.674, y: 100), .init(x: 188.326, y: 100)],
        [.init(x: 339.877, y: 6.123), .init(x: 465.877, y: 132.123), .init(x: 365.877, y: 173.544), .init(x: 298.456, y: 106.123)],
    ]

    func path(in rect: CGRect) -> Path {
        let side = min(rect.width, rect.height)
        let scale = side / 472
        let origin = CGPoint(x: rect.midX - side / 2, y: rect.midY - side / 2)
        var path = Path()
        for segment in Self.segments {
            path.addLines(segment.map { CGPoint(x: origin.x + $0.x * scale, y: origin.y + $0.y * scale) })
            path.closeSubpath()
        }
        return path
    }
}

/// Small capital label above a card or a group of rows.
struct SectionLabel: View {
    let title: String

    var body: some View {
        Text(title.uppercased())
            .font(.system(size: 11, weight: .medium))
            .tracking(0.7)
            .foregroundStyle(Ink.tertiary)
            .accessibilityAddTraits(.isHeader)
            .accessibilityLabel(title)
    }
}

/// A group of rows on one raised surface.
struct Card<Content: View>: View {
    @ViewBuilder var content: Content

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Grid.cardRadius, style: .continuous)
        VStack(spacing: 0) { content }
            .background(shape.fill(Ink.card))
            .clipShape(shape) // row highlights follow the rounded corners
            .hairlineBorder(shape)
    }
}

/// The rule between two rows of a card, inset like the rows' text.
struct RowDivider: View {
    var body: some View {
        Hairline(alpha: 0.07).padding(.horizontal, Grid.rowInset)
    }
}

/// One setting: what it is, one quiet line about what it does, and its control on the right.
struct SettingRow<Control: View>: View {
    let title: String
    var detail: String?
    /// Takes the detail line's place while the control has something to say (a refused
    /// shortcut). Same position and size, only brighter, so the row does not move.
    var notice: String?
    @ViewBuilder var control: Control

    var body: some View {
        HStack(alignment: .center, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(title)
                    .font(.system(size: 13, weight: .medium))
                    .foregroundStyle(Ink.text)
                if let line = notice ?? detail {
                    Text(line)
                        .font(.system(size: 12, weight: notice == nil ? .regular : .medium))
                        .foregroundStyle(notice == nil ? Ink.secondary : Ink.text)
                        .lineSpacing(1.5)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            control
        }
        .padding(.horizontal, Grid.rowInset)
        .padding(.vertical, 12)
        .frame(minHeight: 48)
    }
}

/// On is a white track with a black knob, off is a dim track with a grey knob.
struct InkToggleStyle: ToggleStyle {
    func makeBody(configuration: Configuration) -> some View {
        InkToggle(configuration: configuration)
    }
}

private struct InkToggle: View {
    let configuration: ToggleStyleConfiguration
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.isEnabled) private var enabled
    @State private var hovering = false

    var body: some View {
        let on = configuration.isOn
        Button { configuration.isOn.toggle() } label: {
            ZStack(alignment: on ? .trailing : .leading) {
                Capsule().fill(Ink.white(on ? (hovering ? 1 : 0.92) : (hovering ? 0.17 : 0.12)))
                Circle()
                    .fill(on ? Ink.window : Ink.white(0.62))
                    .frame(width: 14, height: 14)
                    .padding(2)
            }
            .frame(width: 32, height: 18)
            .hairlineBorder(Capsule(), on ? 0 : 0.1)
            .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: on)
            .contentShape(Capsule())
            .whiteFocusRing(Capsule())
        }
        .buttonStyle(.plain)
        .opacity(enabled ? 1 : 0.4)
        .onHover { hovering = $0 }
        // VoiceOver hears a real switch with the row's title, not an unnamed button.
        .accessibilityRepresentation {
            Toggle(isOn: configuration.$isOn) { configuration.label }
                .toggleStyle(.switch)
        }
    }
}

/// The window's push button. `quiet` has no surface until the pointer is over it, for actions
/// that must stay in the background (Clear History). `prominent` is the one white button of a
/// confirmation: the choice Return takes.
struct InkButtonStyle: ButtonStyle {
    var quiet = false
    var prominent = false
    var height = Grid.controlHeight
    var minWidth: CGFloat = 0

    func makeBody(configuration: Configuration) -> some View {
        InkButton(configuration: configuration, quiet: quiet, prominent: prominent, height: height, minWidth: minWidth)
    }
}

private struct InkButton: View {
    let configuration: ButtonStyleConfiguration
    let quiet: Bool
    let prominent: Bool
    let height: CGFloat
    let minWidth: CGFloat
    @Environment(\.isEnabled) private var enabled
    @State private var hovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Grid.controlRadius, style: .continuous)
        let lift = configuration.isPressed ? 0.08 : (hovering ? 0.04 : 0)
        let ink = prominent ? Ink.window : (enabled ? (quiet && !hovering ? Ink.white(0.45) : Ink.text) : Ink.white(0.3))
        let surface = prominent ? Ink.white(configuration.isPressed ? 0.78 : (hovering ? 1 : 0.92)) : Ink.white(quiet ? lift * 1.5 : 0.07 + lift)
        configuration.label
            .font(.system(size: 12, weight: prominent ? .semibold : .medium))
            .lineLimit(1)
            .foregroundStyle(ink)
            .padding(.horizontal, prominent ? 12 : 10)
            .frame(minWidth: minWidth)
            .frame(height: height)
            .background(shape.fill(surface))
            .hairlineBorder(shape, quiet || prominent ? 0 : 0.11)
            .contentShape(shape)
            .onHover { hovering = $0 }
            .whiteFocusRing(shape)
    }
}

/// A square button with only a symbol, for the actions on a list row.
struct IconButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        IconButton(configuration: configuration)
    }
}

private struct IconButton: View {
    let configuration: ButtonStyleConfiguration
    @State private var hovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 5, style: .continuous)
        configuration.label
            .font(.system(size: 12, weight: .medium))
            .foregroundStyle(hovering ? Ink.text : Ink.secondary)
            .frame(width: 24, height: 24)
            .background(shape.fill(Ink.white(configuration.isPressed ? 0.14 : (hovering ? 0.09 : 0))))
            .contentShape(shape)
            .onHover { hovering = $0 }
            .whiteFocusRing(shape)
    }
}

/// The face of a pop-up button: the current value and a small chevron on the same surface as a
/// push button. Used by the menu below and by the languages picker.
struct PopupLabel: View {
    let value: String
    let hovering: Bool

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Grid.controlRadius, style: .continuous)
        HStack(spacing: 7) {
            Text(value)
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(Ink.text)
                .lineLimit(1)
                .truncationMode(.tail)
            Image(systemName: "chevron.up.chevron.down")
                .font(.system(size: 8.5, weight: .semibold))
                .foregroundStyle(Ink.tertiary)
        }
        .padding(.leading, 10)
        .padding(.trailing, 8)
        .frame(height: Grid.controlHeight)
        .background(shape.fill(Ink.white(hovering ? 0.11 : 0.07)))
        .hairlineBorder(shape, 0.11)
        .contentShape(shape)
        .whiteFocusRing(shape)
    }
}

/// A pop-up button for one choice out of a few. The choices open in the same kind of list as
/// the languages, not in a system menu: a menu highlights its rows in the user's accent colour,
/// the one thing this window never shows.
package struct PopupOption<ID: Hashable>: Identifiable {
    package let id: ID
    let title: String
    /// A rule above this row, to set a group apart.
    var separated = false

    package init(id: ID, title: String, separated: Bool = false) {
        self.id = id
        self.title = title
        self.separated = separated
    }
}

struct InkPopup<ID: Hashable>: View {
    let label: String
    let options: [PopupOption<ID>]
    let selected: ID
    let pick: (ID) -> Void
    @State private var open = false
    @State private var hovering = false

    private var value: String { options.first { $0.id == selected }?.title ?? "" }

    var body: some View {
        Button { open.toggle() } label: {
            PopupLabel(value: value, hovering: hovering || open)
        }
        .buttonStyle(.plain)
        .frame(maxWidth: 240, alignment: .trailing)
        .onHover { hovering = $0 }
        .accessibilityLabel(label)
        .accessibilityValue(value)
        .popover(isPresented: $open, arrowEdge: .bottom) {
            PopupList(options: options, selected: selected) { id in
                pick(id)
                open = false
            }
            .presentationBackground(Ink.window)
            .environment(\.colorScheme, .dark)
            .focusEffectDisabled()
        }
    }
}

/// The open list of an `InkPopup`. Arrow keys move a highlight, Return or Space picks it,
/// Escape closes the popover without a change.
package struct PopupList<ID: Hashable>: View {
    let options: [PopupOption<ID>]
    let selected: ID
    let pick: (ID) -> Void
    @State private var highlight: ID?
    @FocusState private var focused: Bool

    package init(options: [PopupOption<ID>], selected: ID, pick: @escaping (ID) -> Void) {
        self.options = options
        self.selected = selected
        self.pick = pick
    }

    package var body: some View {
        VStack(spacing: 1) {
            ForEach(options) { option in
                if option.separated { Hairline().padding(.vertical, 4).padding(.horizontal, 8) }
                PopupRow(name: option.title, ticked: option.id == selected, highlighted: option.id == highlight) { pick(option.id) }
            }
        }
        .padding(6)
        .frame(minWidth: 200)
        .fixedSize() // as wide as its longest name, never cut
        // The keyboard target lies behind the rows, not around them: a row draws a ring when
        // its nearest focusable ancestor has the keyboard, and that must not be the whole list.
        .background {
            Color.clear
                .focusable()
                .focused($focused)
                .onKeyPress(.downArrow) { step(1) }
                .onKeyPress(.upArrow) { step(-1) }
                .onKeyPress(keys: [.return, .space]) { _ in
                    guard let highlight else { return .ignored }
                    pick(highlight)
                    return .handled
                }
        }
        .onAppear { focused = true }
    }

    /// The first arrow press lands on the current choice; from there one row per press.
    private func step(_ by: Int) -> KeyPress.Result {
        let ids = options.map(\.id)
        if let highlight, let index = ids.firstIndex(of: highlight) {
            self.highlight = ids[min(max(index + by, 0), ids.count - 1)]
        } else {
            highlight = ids.contains(selected) ? selected : ids.first
        }
        return .handled
    }
}

/// One row of a pop-up list: a name and a tick. Lit by the pointer or by the arrow keys.
struct PopupRow: View {
    let name: String
    let ticked: Bool
    var highlighted = false
    let action: () -> Void
    @State private var hovering = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 5, style: .continuous)
        Button(action: action) {
            HStack(spacing: 12) {
                Text(name)
                    .font(.system(size: 13, weight: ticked ? .medium : .regular))
                    .foregroundStyle(ticked ? Ink.text : Ink.white(0.7))
                    .lineLimit(1)
                Spacer(minLength: 0)
                RowGlyph(.tick)
                    .frame(width: 11, height: 11)
                    .foregroundStyle(Ink.text)
                    .opacity(ticked ? 1 : 0)
            }
            .padding(.horizontal, 8)
            .frame(height: 28)
            .background(shape.fill(Ink.white(highlighted ? 0.11 : (hovering ? 0.08 : 0))))
            .contentShape(shape)
            .whiteFocusRing(shape)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityAddTraits(ticked ? .isSelected : [])
    }
}

/// The window's own small symbols for row actions, drawn as thin lines with round ends in the
/// weight of the hairlines around them. Stock symbols are heavier and read as system chrome.
struct RowGlyph: View {
    enum Kind { case copy, bin, tick }
    let kind: Kind

    init(_ kind: Kind) { self.kind = kind }

    var body: some View {
        RowGlyphShape(kind: kind)
            .stroke(style: StrokeStyle(lineWidth: 1.15, lineCap: .round, lineJoin: .round))
            .aspectRatio(1, contentMode: .fit)
            .accessibilityHidden(true)
    }
}

private struct RowGlyphShape: Shape {
    let kind: RowGlyph.Kind

    /// Drawn on a 14 unit square and scaled to the frame.
    func path(in rect: CGRect) -> Path {
        var path = Path()
        switch kind {
        case .copy:
            // The sheet in front, and the two visible edges of the one behind it.
            path.addRoundedRect(in: CGRect(x: 4.5, y: 4.5, width: 8, height: 8), cornerSize: CGSize(width: 2, height: 2))
            path.move(to: CGPoint(x: 9.5, y: 2.5))
            path.addLine(to: CGPoint(x: 9.5, y: 2.3))
            path.addQuadCurve(to: CGPoint(x: 8.7, y: 1.5), control: CGPoint(x: 9.5, y: 1.5))
            path.addLine(to: CGPoint(x: 3, y: 1.5))
            path.addQuadCurve(to: CGPoint(x: 1.5, y: 3), control: CGPoint(x: 1.5, y: 1.5))
            path.addLine(to: CGPoint(x: 1.5, y: 8.7))
            path.addQuadCurve(to: CGPoint(x: 2.3, y: 9.5), control: CGPoint(x: 1.5, y: 9.5))
            path.addLine(to: CGPoint(x: 2.5, y: 9.5))
        case .bin:
            // Lid, handle, and a body that narrows a little towards the foot.
            path.move(to: CGPoint(x: 2, y: 3.75))
            path.addLine(to: CGPoint(x: 12, y: 3.75))
            path.move(to: CGPoint(x: 5.25, y: 3.75))
            path.addLine(to: CGPoint(x: 5.25, y: 2.5))
            path.addQuadCurve(to: CGPoint(x: 6.25, y: 1.5), control: CGPoint(x: 5.25, y: 1.5))
            path.addLine(to: CGPoint(x: 7.75, y: 1.5))
            path.addQuadCurve(to: CGPoint(x: 8.75, y: 2.5), control: CGPoint(x: 8.75, y: 1.5))
            path.addLine(to: CGPoint(x: 8.75, y: 3.75))
            path.move(to: CGPoint(x: 3.25, y: 3.75))
            path.addLine(to: CGPoint(x: 3.8, y: 11.2))
            path.addQuadCurve(to: CGPoint(x: 5.2, y: 12.5), control: CGPoint(x: 3.9, y: 12.5))
            path.addLine(to: CGPoint(x: 8.8, y: 12.5))
            path.addQuadCurve(to: CGPoint(x: 10.2, y: 11.2), control: CGPoint(x: 10.1, y: 12.5))
            path.addLine(to: CGPoint(x: 10.75, y: 3.75))
            path.move(to: CGPoint(x: 5.9, y: 6.25))
            path.addLine(to: CGPoint(x: 5.9, y: 10))
            path.move(to: CGPoint(x: 8.1, y: 6.25))
            path.addLine(to: CGPoint(x: 8.1, y: 10))
        case .tick:
            path.move(to: CGPoint(x: 2.5, y: 7.5))
            path.addLine(to: CGPoint(x: 5.6, y: 10.5))
            path.addLine(to: CGPoint(x: 11.5, y: 3.5))
        }
        let side = min(rect.width, rect.height)
        return path.applying(CGAffineTransform(translationX: rect.midX - side / 2, y: rect.midY - side / 2).scaledBy(x: side / 14, y: side / 14))
    }
}

extension View {
    /// The surface of a text field: dim at rest, a brighter edge while it has the keyboard.
    func fieldChrome(focused: Bool, height: CGFloat = 28) -> some View {
        let shape = RoundedRectangle(cornerRadius: 7, style: .continuous)
        return padding(.horizontal, 9)
            .frame(height: height)
            .background(shape.fill(Ink.white(focused ? 0.07 : 0.045)))
            .hairlineBorder(shape, focused ? 0.5 : 0.11)
    }
}

/// What a list shows when it has nothing: a boxed symbol, a title and one line of help.
struct EmptyState: View {
    let symbol: String
    let title: String
    let message: String
    /// One worked example under the message, set a little apart from it.
    var example: String?

    var body: some View {
        let box = RoundedRectangle(cornerRadius: Grid.cardRadius, style: .continuous)
        VStack(spacing: 0) {
            Image(systemName: symbol)
                .font(.system(size: 16, weight: .regular))
                .foregroundStyle(Ink.secondary)
                .frame(width: 44, height: 44)
                .background(box.fill(Ink.card))
                .hairlineBorder(box, 0.11)
                .accessibilityHidden(true)
            Text(title)
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(Ink.text)
                .padding(.top, 16)
            Text(message)
                .font(.system(size: 12))
                .foregroundStyle(Ink.secondary)
                .lineSpacing(2)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 300)
                .padding(.top, 6)
            if let example {
                Text(example)
                    .font(.system(size: 12))
                    .foregroundStyle(Ink.tertiary)
                    .multilineTextAlignment(.center)
                    .frame(maxWidth: 300)
                    .padding(.top, 10)
            }
        }
        .padding(.bottom, 40) // sits a little above the centre, where the eye expects it
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .accessibilityElement(children: .combine)
    }
}
