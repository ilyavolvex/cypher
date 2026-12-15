// Test list, written before the code:
// - a new store on a missing file is empty
// - added items come back newest first
// - blank text is not saved
// - items survive a reload from disk
// - delete removes exactly one item
// - clear removes everything, also on disk
// - search is case-insensitive and empty search returns everything
// - a corrupt file does not crash and starts empty
// - writes happen in the background; waitForWrites makes them visible on disk
// - the dictionary store keeps entries in insertion order and persists edits

import Foundation
import Testing
@testable import DictationCore

@MainActor
struct HistoryStoreTests {
    private func tempFile() -> URL {
        FileManager.default.temporaryDirectory
            .appendingPathComponent("dictation-tests-\(UUID().uuidString)")
            .appendingPathComponent("history.json")
    }

    @Test func emptyOnMissingFile() {
        #expect(HistoryStore(fileURL: tempFile()).items.isEmpty)
    }

    @Test func newestFirst() {
        let store = HistoryStore(fileURL: tempFile())
        store.add("first", date: Date(timeIntervalSince1970: 1))
        store.add("second", date: Date(timeIntervalSince1970: 2))
        #expect(store.items.map(\.text) == ["second", "first"])
    }

    @Test func blankTextNotSaved() {
        let store = HistoryStore(fileURL: tempFile())
        store.add("   \n")
        #expect(store.items.isEmpty)
    }

    @Test func survivesReload() {
        let url = tempFile()
        let store = HistoryStore(fileURL: url)
        store.add("hello", date: Date(timeIntervalSince1970: 10))
        store.add("world", date: Date(timeIntervalSince1970: 20))
        store.waitForWrites()
        let reloaded = HistoryStore(fileURL: url)
        #expect(reloaded.items.map(\.text) == ["world", "hello"])
        #expect(reloaded.items.first?.date == Date(timeIntervalSince1970: 20))
    }

    @Test func deleteRemovesOne() {
        let url = tempFile()
        let store = HistoryStore(fileURL: url)
        store.add("a"); store.add("b"); store.add("c")
        let b = store.items.first { $0.text == "b" }!
        store.delete(b.id)
        #expect(store.items.map(\.text) == ["c", "a"])
        store.waitForWrites()
        #expect(HistoryStore(fileURL: url).items.map(\.text) == ["c", "a"])
    }

    @Test func clearRemovesAll() {
        let url = tempFile()
        let store = HistoryStore(fileURL: url)
        store.add("a"); store.add("b")
        store.clear()
        #expect(store.items.isEmpty)
        store.waitForWrites()
        #expect(HistoryStore(fileURL: url).items.isEmpty)
    }

    @Test func searchIgnoresCase() {
        let store = HistoryStore(fileURL: tempFile())
        store.add("Meeting with Anna"); store.add("buy milk"); store.add("anna's birthday")
        #expect(store.search("ANNA").map(\.text) == ["anna's birthday", "Meeting with Anna"])
        #expect(store.search("  ").count == 3)
    }

    @Test func corruptFileStartsEmpty() throws {
        let url = tempFile()
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data("not json".utf8).write(to: url)
        let store = HistoryStore(fileURL: url)
        #expect(store.items.isEmpty)
        store.add("works again")
        store.waitForWrites()
        #expect(HistoryStore(fileURL: url).items.count == 1)
    }

    @Test func dictionaryStorePersists() {
        let url = tempFile()
        let store = DictionaryStore(fileURL: url)
        store.add(DictionaryEntry(written: "Acme", heard: "akme"))
        store.add(DictionaryEntry(written: "Maria"))
        var first = store.entries[0]
        first.written = "Acme Labs"
        store.update(first)
        let reloaded = DictionaryStore(fileURL: url)
        #expect(reloaded.entries.map(\.written) == ["Acme Labs", "Maria"])
        store.delete(first.id)
        #expect(DictionaryStore(fileURL: url).entries.map(\.written) == ["Maria"])
    }
}
