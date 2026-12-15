import AppKit
import DictationCore
import SwiftUI

/// Past dictations grouped by day, newest first. The search field sits in the window's header
/// zone; the one destructive action lives quietly in the bottom bar and always asks first. Arrow
/// keys move the selection, Return opens a long one in full, Command C copies it and Delete
/// removes it.
struct HistoryPane: View {
    let model: AppModel
    @Binding var query: String
    @Binding var scrolled: Bool
    /// Asks the window to show the Clear History confirmation, which covers the whole window.
    @Binding var confirmClear: Bool
    let preview: WindowPreview
    @State private var selection: HistoryItem.ID?
    /// Long dictations the user opened in full.
    @State private var expanded: Set<HistoryItem.ID>
    /// The row that was just copied and says so for a moment.
    @State private var copied: HistoryItem.ID?
    /// The row whose delete button was pressed once and now asks to be pressed again.
    @State private var armed: HistoryItem.ID?
    @State private var copiedReset: Task<Void, Never>?
    @State private var armedReset: Task<Void, Never>?
    @State private var scroll = ScrollPosition()
    @FocusState private var listFocused: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(model: AppModel, query: Binding<String>, scrolled: Binding<Bool>, confirmClear: Binding<Bool>, preview: WindowPreview = WindowPreview()) {
        self.model = model
        _query = query
        _scrolled = scrolled
        _confirmClear = confirmClear
        self.preview = preview
        let items = model.history.items
        func id(_ index: Int?) -> HistoryItem.ID? { index.flatMap { items.indices.contains($0) ? items[$0].id : nil } }
        _selection = State(initialValue: id(preview.selectedHistoryRow))
        _expanded = State(initialValue: Set([id(preview.expandedHistoryRow)].compactMap { $0 }))
        _copied = State(initialValue: id(preview.copiedHistoryRow))
        _armed = State(initialValue: id(preview.armedHistoryRow))
    }

    var body: some View {
        let items = model.history.search(query)
        VStack(spacing: 0) {
            if model.history.items.isEmpty {
                EmptyState(symbol: "clock", title: "No History",
                           message: "Hold \(keyName) and speak. Everything you dictate is kept here.")
            } else if items.isEmpty {
                EmptyState(symbol: "magnifyingglass", title: "No Results",
                           message: "Nothing in your history matches \u{201C}\(query.trimmingCharacters(in: .whitespaces))\u{201D}.")
            } else {
                list(items)
            }

            if !model.history.items.isEmpty {
                Hairline()
                HStack {
                    Text(countLabel(items.count))
                        .font(.system(size: 12))
                        .monospacedDigit()
                        .foregroundStyle(Ink.tertiary)
                    Spacer()
                    Button("Clear History…") { confirmClear = true }
                        .buttonStyle(InkButtonStyle(quiet: true))
                        .padding(.trailing, -10) // the label, not the button's edge, ends on the column
                }
                .frame(height: 44)
                .column()
            }
        }
    }

    /// The shortcut as it is named in a sentence. Apple prints "fn" on the key, so it is written that way.
    private var keyName: String {
        model.settings.hotkey == .fn ? "fn" : model.settings.hotkey.name
    }

    private func list(_ items: [HistoryItem]) -> some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 24) {
                    ForEach(Self.days(items), id: \.day) { group in
                        VStack(alignment: .leading, spacing: 8) {
                            SectionLabel(title: Self.title(for: group.day))
                            Card {
                                ForEach(Array(group.items.enumerated()), id: \.element.id) { index, item in
                                    if index > 0 { RowDivider() }
                                    HistoryRow(item: item, selected: item.id == selection, keyboard: listFocused || preview.listFocused,
                                               expanded: expanded.contains(item.id), copied: copied == item.id, armed: armed == item.id,
                                               previewHover: preview.hoveredHistoryRow.map { items.indices.contains($0) && items[$0].id == item.id } ?? false,
                                               tap: { tap(item.id, canExpand: $0) },
                                               copy: { copy(item) },
                                               delete: { armed == item.id ? delete(item.id) : arm(item.id) },
                                               deleteNow: { delete(item.id) })
                                        .id(item.id)
                                }
                            }
                        }
                    }
                }
                .padding(.top, 4)
                .padding(.bottom, 24)
                .column()
            }
            .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 0.5 } action: { _, now in
                scrolled = now
            }
            .inkScroller($scroll, previewVisible: preview.scrollerVisible)
            // The keyboard target is a view of its own behind the list, not the list itself: the
            // row buttons draw a ring when their nearest focusable ancestor has the keyboard, and
            // with the list as that ancestor every visible button would light up.
            .background {
                Color.clear
                    .focusable()
                    .focused($listFocused)
                    // Reached with Tab, the list has no row to show the keyboard on yet: take the first.
                    .onChange(of: listFocused) { _, now in
                        if now, selection == nil { selection = items.first?.id }
                    }
                    .onMoveCommand { move($0, in: items, proxy: proxy) }
                    .onKeyPress(keys: [.return, .space]) { _ in
                        guard let selection else { return .ignored }
                        toggleExpanded(selection)
                        return .handled
                    }
                    .onCopyCommand {
                        guard let item = items.first(where: { $0.id == selection }) else { return [] }
                        showCopied(item.id)
                        return [NSItemProvider(object: item.text as NSString)]
                    }
                    .onDeleteCommand {
                        // The Delete key is deliberate, unlike a click that may have slipped: no second press.
                        if let selection { delete(selection, movingSelectionIn: items) }
                    }
            }
            .animation(reduceMotion ? nil : .easeOut(duration: 0.18), value: items)
            .animation(reduceMotion ? nil : .easeOut(duration: 0.16), value: expanded)
        }
    }

    /// A click selects the row; on a long dictation it also opens or closes the full text.
    private func tap(_ id: HistoryItem.ID, canExpand: Bool) {
        selection = id
        listFocused = true
        if armed != id { armed = nil }
        if canExpand { toggleExpanded(id) }
    }

    private func toggleExpanded(_ id: HistoryItem.ID) {
        if expanded.contains(id) { expanded.remove(id) } else { expanded.insert(id) }
    }

    private func copy(_ item: HistoryItem) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(item.text, forType: .string)
        showCopied(item.id)
    }

    /// The row says "Copied" where its actions were, for a moment.
    private func showCopied(_ id: HistoryItem.ID) {
        armed = nil
        copied = id
        copiedReset?.cancel()
        copiedReset = Task {
            try? await Task.sleep(for: .seconds(1.4))
            if !Task.isCancelled { copied = nil }
        }
        AccessibilityNotification.Announcement("Copied").post()
    }

    /// First press on a row's delete button: it turns into "Delete?" and waits a few seconds
    /// for the second press. A dictation cannot be brought back, so one slip must not remove it.
    private func arm(_ id: HistoryItem.ID) {
        armed = id
        armedReset?.cancel()
        armedReset = Task {
            try? await Task.sleep(for: .seconds(3))
            if !Task.isCancelled { armed = nil }
        }
    }

    /// Arrow keys: one row up or down, scrolled into view. With nothing selected, the first row.
    private func move(_ direction: MoveCommandDirection, in items: [HistoryItem], proxy: ScrollViewProxy) {
        guard !items.isEmpty, direction == .up || direction == .down else { return }
        let next: Int
        if let index = items.firstIndex(where: { $0.id == selection }) {
            next = direction == .down ? min(index + 1, items.count - 1) : max(index - 1, 0)
        } else {
            next = 0
        }
        armed = nil
        selection = items[next].id
        proxy.scrollTo(items[next].id)
    }

    /// Removes a dictation. From the keyboard the selection moves to the neighbour, so Delete
    /// can be pressed again without reaching for the arrows.
    private func delete(_ id: HistoryItem.ID, movingSelectionIn items: [HistoryItem]? = nil) {
        if selection == id {
            if let items, let index = items.firstIndex(where: { $0.id == id }), items.count > 1 {
                selection = items[index + 1 < items.count ? index + 1 : index - 1].id
            } else {
                selection = nil
            }
        }
        if armed == id { armed = nil }
        expanded.remove(id)
        model.history.delete(id)
    }

    private func countLabel(_ shown: Int) -> String {
        let total = model.history.items.count
        let noun = total == 1 ? "dictation" : "dictations"
        return query.isEmpty ? "\(total) \(noun)" : "\(shown) of \(total) \(noun)"
    }

    private static func days(_ items: [HistoryItem]) -> [(day: Date, items: [HistoryItem])] {
        let calendar = Calendar.current
        var groups: [(day: Date, items: [HistoryItem])] = []
        for item in items {
            let day = calendar.startOfDay(for: item.date)
            if groups.last?.day == day { groups[groups.count - 1].items.append(item) } else { groups.append((day, [item])) }
        }
        return groups
    }

    private static func title(for day: Date) -> String {
        let calendar = Calendar.current
        if calendar.isDateInToday(day) { return "Today" }
        if calendar.isDateInYesterday(day) { return "Yesterday" }
        let sameYear = calendar.isDate(day, equalTo: Date(), toGranularity: .year)
        return day.formatted(sameYear ? .dateTime.weekday(.wide).day().month(.wide) : .dateTime.day().month(.wide).year())
    }
}

/// One dictation: its time, its text, and on the right its two actions, which show under the
/// pointer and on the selected row. Text longer than four lines is cut and opens on a click.
struct HistoryRow: View {
    let item: HistoryItem
    let selected: Bool
    /// The list has the keyboard, so the selected row is a step brighter.
    let keyboard: Bool
    let expanded: Bool
    let copied: Bool
    let armed: Bool
    var previewHover = false
    /// Called with whether the text has more to show (or is showing it).
    let tap: (Bool) -> Void
    let copy: () -> Void
    /// The row's delete button: the first press asks, the second removes.
    let delete: () -> Void
    /// The context menu's Delete, a choice already made on purpose.
    let deleteNow: () -> Void
    @State private var hovering = false
    /// Heights of the text as shown and in full; the row can open when they differ.
    @State private var shownHeight: CGFloat = 0
    @State private var fullHeight: CGFloat = 0

    static let collapsedLines = 4

    /// Width of the widest time this Mac's clock format produces, in the row's tabular digits,
    /// so every time and every text starts on the same two lines.
    static let timeWidth: CGFloat = {
        let late = Calendar.current.date(from: DateComponents(year: 2000, month: 1, day: 1, hour: 22, minute: 0)) ?? Date()
        let sample = late.formatted(date: .omitted, time: .shortened) as NSString
        let font = NSFont.monospacedDigitSystemFont(ofSize: 12, weight: .regular)
        return ceil(sample.size(withAttributes: [.font: font]).width) + 1
    }()

    private var canExpand: Bool { expanded || fullHeight > shownHeight + 1 }

    var body: some View {
        let hot = hovering || previewHover
        HStack(alignment: .firstTextBaseline, spacing: 14) {
            Text(item.date.formatted(date: .omitted, time: .shortened))
                .font(.system(size: 12))
                .monospacedDigit()
                .foregroundStyle(Ink.white(0.42))
                .frame(width: Self.timeWidth, alignment: .leading)
            VStack(alignment: .leading, spacing: 6) {
                text
                    .lineLimit(expanded ? nil : Self.collapsedLines)
                    .truncationMode(.tail)
                    .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { shownHeight = $0 }
                    // The same text with no limit, never drawn: its height tells whether the
                    // visible one was cut.
                    .background(alignment: .topLeading) {
                        text
                            .fixedSize(horizontal: false, vertical: true)
                            .hidden()
                            .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { fullHeight = $0 }
                            .accessibilityHidden(true)
                    }
                if canExpand {
                    Text(expanded ? "Show less" : "Show all")
                        .font(.system(size: 11, weight: .medium))
                        .foregroundStyle(Ink.white(hot ? 0.62 : 0.36))
                        .accessibilityHidden(true)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .padding(.leading, Grid.rowInset)
        .padding(.trailing, 68) // room for the two actions, so text never runs under them
        .padding(.vertical, 11)
        .background(Ink.white(selected ? (keyboard ? 0.1 : 0.07) : (hot ? 0.035 : 0)))
        .overlay(alignment: .topTrailing) {
            actions
                .animation(.easeOut(duration: 0.12), value: copied)
                .animation(.easeOut(duration: 0.12), value: armed)
                .padding(.top, 7)
                .padding(.trailing, 10)
                .opacity(hot || selected || copied || armed ? 1 : 0)
        }
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture { tap(canExpand) }
        .accessibilityAddTraits(selected ? .isSelected : [])
        .accessibilityAction(named: expanded ? "Show less" : "Show all") { if canExpand { tap(true) } }
        .contextMenu {
            Button("Copy", action: copy)
            if canExpand { Button(expanded ? "Show Less" : "Show All") { tap(true) } }
            Divider()
            Button("Delete", role: .destructive, action: deleteNow)
        }
    }

    private var text: some View {
        Text(item.text)
            .font(.system(size: 13))
            .foregroundStyle(Ink.white(0.88))
            .lineSpacing(3)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// Copy and delete. After a copy the same place says so; after one press on delete it asks
    /// for the second.
    @ViewBuilder private var actions: some View {
        let label = String(item.text.prefix(60))
        if copied {
            HStack(spacing: 5) {
                RowGlyph(.tick).frame(width: 11, height: 11)
                Text("Copied").font(.system(size: 11, weight: .medium))
            }
            .foregroundStyle(Ink.text)
            .frame(height: 24)
            .padding(.trailing, 4)
            .transition(.opacity)
        } else if armed {
            Button("Delete?", action: delete)
                .buttonStyle(InkButtonStyle(height: 22))
                .font(.system(size: 11, weight: .medium))
                .padding(.top, 1)
                .accessibilityLabel("Confirm delete: \(label)")
                .transition(.opacity)
        } else {
            HStack(spacing: 2) {
                Button(action: copy) { RowGlyph(.copy).frame(width: 14, height: 14) }
                    .help("Copy")
                    .accessibilityLabel("Copy: \(label)")
                Button(action: delete) { RowGlyph(.bin).frame(width: 14, height: 14) }
                    .help("Delete")
                    .accessibilityLabel("Delete: \(label)")
            }
            .buttonStyle(IconButtonStyle())
            .transition(.opacity)
        }
    }
}
