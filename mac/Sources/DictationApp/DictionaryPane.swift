import DictationCore
import SwiftUI

/// Words and names to spell a certain way. A new word is typed in the bar at the top and added
/// with Return; rows edit in place; hover or right-click to delete. A word that is already in
/// the list is not added twice: a new "Heard as" is added to its row, and the row lights up.
struct DictionaryPane: View {
    let model: AppModel
    @Binding var scrolled: Bool
    let preview: WindowPreview
    @State private var newWritten = ""
    @State private var newHeard = ""
    /// The list has scrolled under the add bar, which then gets a rule along its lower edge.
    @State private var listScrolled = false
    /// The row of a word the user tried to add again, lit for a moment.
    @State private var flashed: DictionaryEntry.ID?
    @State private var scroll = ScrollPosition()
    @FocusState private var focus: Field?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private enum Field { case written, heard }

    init(model: AppModel, scrolled: Binding<Bool>, preview: WindowPreview = WindowPreview()) {
        self.model = model
        _scrolled = scrolled
        self.preview = preview
    }

    var body: some View {
        VStack(spacing: 0) {
            addBar
                .padding(.top, 4)
                .padding(.bottom, 20)
                .column()
                .overlay(alignment: .bottom) { Hairline().opacity(listScrolled ? 1 : 0) }
            if model.dictionary.entries.isEmpty {
                EmptyState(symbol: "character.book.closed", title: "No words yet",
                           message: "Add the names and terms \(AppInfo.name) gets wrong, and they are spelled your way from then on.",
                           example: "Example: Claude Code, heard as \u{201C}cloud code\u{201D}.")
            } else {
                list
            }
        }
    }

    private var addBar: some View {
        HStack(spacing: 8) {
            TextField("Written as", text: $newWritten, prompt: Text("Written as").foregroundStyle(Ink.tertiary))
                .focused($focus, equals: .written)
                .fieldChrome(focused: focus == .written, height: 30)
            TextField("Heard as (optional)", text: $newHeard, prompt: Text("Heard as (optional)").foregroundStyle(Ink.tertiary))
                .focused($focus, equals: .heard)
                .fieldChrome(focused: focus == .heard, height: 30)
            Button("Add", action: add)
                .buttonStyle(InkButtonStyle(height: 30, minWidth: 56))
                .disabled(newWritten.trimmingCharacters(in: .whitespaces).isEmpty)
                .keyboardShortcut(.defaultAction)
        }
        .textFieldStyle(.plain)
        .font(.system(size: 13))
        .foregroundStyle(Ink.text)
        .onSubmit(add)
    }

    private var list: some View {
        let entries = Array(model.dictionary.entries.reversed())
        return ScrollViewReader { proxy in
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    Card {
                        HStack(spacing: 12) {
                            SectionLabel(title: "Written as").frame(maxWidth: .infinity, alignment: .leading)
                            SectionLabel(title: "Heard as").frame(maxWidth: .infinity, alignment: .leading)
                            Color.clear.frame(width: 24, height: 1)
                        }
                        .padding(.leading, Grid.rowInset)
                        .padding(.trailing, 10) // the rows' insets, so the two columns line up with their headers
                        .frame(height: 34)
                        Hairline()
                        ForEach(Array(entries.enumerated()), id: \.element.id) { index, entry in
                            if index > 0 { RowDivider() }
                            DictionaryRow(entry: entry, update: model.updateWord, delete: { model.deleteWord(entry.id) },
                                          previewHover: preview.hoveredWord == index, flashed: flashed == entry.id)
                                .id(entry.id)
                        }
                    }
                    // What the second column is for, said once under the table, where a short
                    // list would otherwise end in nothing.
                    Text("\u{201C}Heard as\u{201D} is optional. Fill it in when \(AppInfo.name) keeps writing a word the same wrong way, separated by commas for several.")
                        .font(.system(size: 12))
                        .foregroundStyle(Ink.tertiary)
                        .lineSpacing(1.5)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.leading, Grid.rowInset)
                }
                .padding(.bottom, 32)
                .column()
            }
            .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 0.5 } action: { _, now in
                listScrolled = now
            }
            .inkScroller($scroll, previewVisible: preview.scrollerVisible)
            .onChange(of: flashed) { _, id in
                if let id { proxy.scrollTo(id) }
            }
        }
    }

    private func add() {
        let written = newWritten.trimmingCharacters(in: .whitespaces)
        guard !written.isEmpty else { return }
        // The same word twice would only make two rows fight over one spelling. New "Heard as"
        // aliases go into the row that is there; with nothing new, that row is shown and what was
        // typed is kept, so the user sees why nothing was added.
        if let existing = model.dictionary.entries.first(where: { $0.written.compare(written, options: .caseInsensitive) == .orderedSame }) {
            guard let merged = existing.addingAliases(newHeard) else {
                flash(existing.id)
                return
            }
            model.updateWord(merged)
            newWritten = ""
            newHeard = ""
            flash(existing.id)
            focus = .written
            return
        }
        withAnimation(reduceMotion ? nil : .easeOut(duration: 0.18)) {
            model.addWord(DictionaryEntry(written: written, heard: newHeard.trimmingCharacters(in: .whitespaces)))
        }
        newWritten = ""
        newHeard = ""
        focus = .written // ready for the next word right away
    }

    private func flash(_ id: DictionaryEntry.ID) {
        flashed = id
        Task {
            try? await Task.sleep(for: .seconds(1.2))
            if flashed == id { flashed = nil }
        }
    }
}

struct DictionaryRow: View {
    let entry: DictionaryEntry
    let update: (DictionaryEntry) -> Void
    let delete: () -> Void
    var previewHover = false
    /// Lit for a moment: the user tried to add this word again.
    var flashed = false
    @State private var written: String
    @State private var heard: String
    @State private var hovering = false
    @FocusState private var editingWritten: Bool

    init(entry: DictionaryEntry, update: @escaping (DictionaryEntry) -> Void, delete: @escaping () -> Void, previewHover: Bool = false,
         flashed: Bool = false) {
        self.entry = entry
        self.update = update
        self.delete = delete
        self.previewHover = previewHover
        self.flashed = flashed
        _written = State(initialValue: entry.written)
        _heard = State(initialValue: entry.heard)
    }

    var body: some View {
        let hot = hovering || previewHover
        HStack(spacing: 12) {
            TextField("Written as", text: $written)
                .font(.system(size: 13, weight: .medium))
                .foregroundStyle(Ink.text)
                .focused($editingWritten)
            TextField("Heard as", text: $heard, prompt: Text(""))
                .font(.system(size: 13))
                .foregroundStyle(Ink.secondary)
            Button(role: .destructive, action: delete) {
                RowGlyph(.bin).frame(width: 14, height: 14)
            }
            .buttonStyle(IconButtonStyle())
            .opacity(hot ? 1 : 0)
            .help("Delete")
            .accessibilityLabel("Delete \(entry.written)")
        }
        .textFieldStyle(.plain)
        .padding(.leading, Grid.rowInset)
        .padding(.trailing, 10)
        .frame(height: 38)
        .background(Ink.white(flashed ? 0.12 : (hot ? 0.035 : 0)))
        .animation(.easeOut(duration: 0.25), value: flashed)
        .onHover { hovering = $0 }
        .onSubmit(save)
        // An emptied word is never saved, so the row must not go on looking empty: when the
        // field is left, the spelling that is still stored comes back.
        .onChange(of: editingWritten) { _, editing in
            if !editing, written.trimmingCharacters(in: .whitespaces).isEmpty { written = entry.written }
        }
        .onChange(of: written) { save() }
        .onChange(of: heard) { save() }
        // The add bar can append aliases to this word; show them without waiting for a redraw
        // from scratch. Saving the same value again is a no-op in the store.
        .onChange(of: entry.heard) { _, stored in
            if heard.trimmingCharacters(in: .whitespaces) != stored { heard = stored }
        }
        .contextMenu {
            Button("Delete", role: .destructive, action: delete)
        }
    }

    private func save() {
        let w = written.trimmingCharacters(in: .whitespaces)
        guard !w.isEmpty else { return } // an emptied word keeps its last spelling
        update(DictionaryEntry(id: entry.id, written: w, heard: heard.trimmingCharacters(in: .whitespaces)))
    }
}
