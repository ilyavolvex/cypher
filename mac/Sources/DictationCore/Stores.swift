import Foundation
import Observation

/// One saved dictation.
public struct HistoryItem: Codable, Identifiable, Hashable, Sendable {
    public var id: UUID
    public var date: Date
    public var text: String

    public init(id: UUID = UUID(), date: Date, text: String) {
        self.id = id
        self.date = date
        self.text = text
    }
}

/// Every dictation, newest first, kept in one JSON file.
///
/// The file is written on a background queue: the list has no size limit, and encoding and
/// writing it must never hold up the main thread, where the paste happens.
@MainActor @Observable
public final class HistoryStore {
    public private(set) var items: [HistoryItem]
    @ObservationIgnored private let file: JSONFile<[HistoryItem]>
    /// Serial, so the newest state is always the last one written.
    @ObservationIgnored private let writer = DispatchQueue(label: "history.write", qos: .utility)

    public init(fileURL: URL) {
        file = JSONFile(url: fileURL)
        items = file.load() ?? []
    }

    public func add(_ text: String, date: Date = Date()) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        items.insert(HistoryItem(date: date, text: trimmed), at: 0)
        save()
    }

    public func delete(_ id: HistoryItem.ID) {
        items.removeAll { $0.id == id }
        save()
    }

    public func clear() {
        items = []
        save()
    }

    /// Blocks until every queued write is on disk. Called before the app quits.
    public func waitForWrites() {
        writer.sync {}
    }

    private func save() {
        let snapshot = items
        let file = self.file
        writer.async { file.save(snapshot) }
    }

    /// Items whose text contains `query`, ignoring case and accents. A blank query matches all.
    public func search(_ query: String) -> [HistoryItem] {
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return items }
        return items.filter { $0.text.range(of: q, options: [.caseInsensitive, .diacriticInsensitive]) != nil }
    }
}

/// The user's dictionary, in the order the words were added.
@MainActor @Observable
public final class DictionaryStore {
    public private(set) var entries: [DictionaryEntry]
    private let file: JSONFile<[DictionaryEntry]>

    public init(fileURL: URL) {
        file = JSONFile(url: fileURL)
        entries = file.load() ?? []
    }

    public func add(_ entry: DictionaryEntry) {
        entries.append(entry)
        file.save(entries)
    }

    public func update(_ entry: DictionaryEntry) {
        guard let index = entries.firstIndex(where: { $0.id == entry.id }), entries[index] != entry else { return }
        entries[index] = entry
        file.save(entries)
    }

    public func delete(_ id: DictionaryEntry.ID) {
        entries.removeAll { $0.id == id }
        file.save(entries)
    }
}

/// Reads and atomically writes one Codable value. A missing or unreadable file reads as nil,
/// so a damaged store starts fresh instead of crashing the app.
struct JSONFile<Value: Codable>: Sendable {
    let url: URL

    func load() -> Value? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return try? decoder.decode(Value.self, from: data)
    }

    func save(_ value: Value) {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try encoder.encode(value).write(to: url, options: .atomic)
        } catch {
            NSLog("Could not save \(url.lastPathComponent): \(error.localizedDescription)")
        }
    }
}
