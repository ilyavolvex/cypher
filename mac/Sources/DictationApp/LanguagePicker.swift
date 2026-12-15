import DictationCore
import SwiftUI

/// The languages the user speaks: a button showing the choice, and a list that stays open while
/// several are ticked (a menu would close after every tick).
struct LanguagePicker: View {
    @Binding var selection: [DictationLanguage]
    @State private var open = false
    @State private var hovering = false

    var body: some View {
        Button { open.toggle() } label: {
            PopupLabel(value: Self.summary(selection), hovering: hovering || open)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityLabel("Languages you speak")
        .accessibilityValue(selection.map(\.name).joined(separator: ", "))
        .popover(isPresented: $open, arrowEdge: .bottom) {
            LanguageList(selection: $selection)
                .presentationBackground(Ink.window)
                .environment(\.colorScheme, .dark)
                .focusEffectDisabled()
        }
    }

    /// Up to two names in full, beyond that the first and a count, so the button keeps its size.
    static func summary(_ languages: [DictationLanguage]) -> String {
        languages.count <= 2
            ? languages.map(\.name).joined(separator: ", ")
            : "\(languages[0].name) + \(languages.count - 1)"
    }
}

/// Every language with a tick, the chosen ones first, and a field that narrows the list. The
/// keyboard stays in the field: arrow keys move a highlight through the list and Return ticks it.
package struct LanguageList: View {
    @Binding var selection: [DictationLanguage]
    /// Fixed when the list opens: chosen languages on top, the rest by name. Rows do not jump
    /// under the pointer while they are being ticked.
    @State private var order: [DictationLanguage]
    @State private var query = ""
    @State private var highlight: DictationLanguage?
    @State private var scroll = ScrollPosition()
    @FocusState private var searching: Bool

    package init(selection: Binding<[DictationLanguage]>) {
        _selection = selection
        let chosen = selection.wrappedValue
        let all = DictationLanguage.pickerOrder
        _order = State(initialValue: all.filter(chosen.contains) + all.filter { !chosen.contains($0) }.sorted { $0.name < $1.name })
    }

    private var shown: [DictationLanguage] {
        order.filter { query.isEmpty || $0.name.localizedCaseInsensitiveContains(query) }
    }

    package var body: some View {
        let shown = shown
        VStack(spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(Ink.tertiary)
                    .accessibilityHidden(true)
                TextField("Search", text: $query, prompt: Text("Search").foregroundStyle(Ink.tertiary))
                    .textFieldStyle(.plain)
                    .font(.system(size: 13))
                    .foregroundStyle(Ink.text)
                    .focused($searching)
                    .onKeyPress(.downArrow) { step(1) }
                    .onKeyPress(.upArrow) { step(-1) }
                    .onSubmit { if let highlight { toggle(highlight) } }
            }
            .padding(.horizontal, 12)
            .frame(height: 36)
            Hairline()
            ScrollView {
                VStack(spacing: 1) {
                    ForEach(shown, id: \.self) { language in
                        PopupRow(name: language.name, ticked: selection.contains(language), highlighted: language == highlight) { toggle(language) }
                            .id(language)
                    }
                    if shown.isEmpty {
                        Text("No language found")
                            .font(.system(size: 12))
                            .foregroundStyle(Ink.tertiary)
                            .frame(maxWidth: .infinity)
                            .frame(height: 28)
                    }
                }
                .scrollTargetLayout() // lets the arrow keys bring a row into view by its id
                .padding(6)
                .padding(.trailing, 4) // the ticks stay clear of the scroller
            }
            .inkScroller($scroll)
            .frame(height: 296)
        }
        .frame(width: 232)
        .background(FieldInkWatcher())
        .tint(.white)
        .onAppear { searching = true } // type straight away to narrow the list
        // A narrowed list puts the highlight on its best match, so Return ticks what was typed.
        .onChange(of: query) { highlight = query.isEmpty ? nil : self.shown.first }
    }

    /// Moves the highlight one row and keeps it in view.
    private func step(_ by: Int) -> KeyPress.Result {
        let shown = shown
        guard !shown.isEmpty else { return .handled }
        if let highlight, let index = shown.firstIndex(of: highlight) {
            self.highlight = shown[min(max(index + by, 0), shown.count - 1)]
        } else {
            highlight = by > 0 ? shown.first : shown.last
        }
        scroll.scrollTo(id: highlight)
        return .handled
    }

    /// Ticks a language on or off; the last one cannot be unticked.
    private func toggle(_ language: DictationLanguage) {
        let rest = selection.filter { $0 != language }
        if rest.count == selection.count {
            selection = LanguageSelection.ordered(rest + [language])
        } else if !rest.isEmpty {
            selection = rest
        }
    }
}
