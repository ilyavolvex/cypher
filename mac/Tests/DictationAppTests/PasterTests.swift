// Test list, written before the code. Every test uses its own private pasteboard and a stand-in
// for Command V, so the user's clipboard and front app are never touched.
// - a paste puts the transcript on the clipboard with the transient and concealed markers,
//   posts Command V once, and the user's clipboard is back after the restore delay
// - waiting for the restore (what quitting does) returns with the user's clipboard back
// - two pastes in quick succession give back the clipboard from before the first one
// - a clipboard changed by someone else after the paste is not overwritten by the restore
// - copy only (no Accessibility): the transcript stays with its markers, no
//   Command V, nothing is restored later, also when a restore from an earlier paste was pending
// - secure input on: the paste is still attempted (Command V once), and while the transcript is
//   kept under secure input it stays on the clipboard with no restore, also over a pending one
// - copy only with a separate clipboard text: that text is what stays (the dictation without
//   its trailing space), while a real paste uses the text with it
// - a clipboard marked concealed (a password manager's secret) is not restored: it is left empty
// - the timing log keeps only the newest lines
// - secure input held by a background app, left stale, or on while a plain field is focused does
//   not count as secure input for the paste: the user's clipboard comes back; a password context
//   (a password field, the front app holding it) still keeps the transcript

import AppKit
import Foundation
import Testing
import DictationCore
@testable import DictationApp

@MainActor
struct PasterTests {
    final class Keys {
        var pastes = 0
    }

    private func make(blocker: Paster.Blocker? = nil) -> (Paster, NSPasteboard, Keys) {
        let board = NSPasteboard(name: .init("cypher-test-\(UUID().uuidString)"))
        board.clearContents()
        board.setString("user clipboard", forType: .string)
        let keys = Keys()
        let paster = Paster(pasteboard: board, blocker: { blocker }, sendPaste: { keys.pastes += 1 })
        return (paster, board, keys)
    }

    private func isMarked(_ board: NSPasteboard) -> Bool {
        let types = board.types ?? []
        return types.contains(Paster.transientType) && types.contains(Paster.concealedType)
    }

    @Test func pasteThenRestore() async {
        let (paster, board, keys) = make()
        #expect(paster.paste("dictated text") == .pasted)
        #expect(board.string(forType: .string) == "dictated text")
        #expect(isMarked(board))
        #expect(keys.pastes == 1)
        #expect(paster.hasPendingRestore)
        await paster.finishRestore()
        #expect(board.string(forType: .string) == "user clipboard")
        #expect(!isMarked(board))
        #expect(!paster.hasPendingRestore)
        board.releaseGlobally()
    }

    @Test func quickSuccessionRestoresTheOriginal() async {
        let (paster, board, keys) = make()
        _ = paster.paste("first")
        _ = paster.paste("second")
        #expect(board.string(forType: .string) == "second")
        await paster.finishRestore()
        #expect(board.string(forType: .string) == "user clipboard")
        #expect(keys.pastes == 2)
        board.releaseGlobally()
    }

    @Test func newerClipboardWins() async {
        let (paster, board, _) = make()
        _ = paster.paste("dictated text")
        board.clearContents()
        board.setString("copied meanwhile", forType: .string)
        await paster.finishRestore()
        #expect(board.string(forType: .string) == "copied meanwhile")
        board.releaseGlobally()
    }

    @Test func copyOnlyKeepsTheTranscript() async {
        let (paster, board, keys) = make(blocker: .noAccessibility)
        #expect(paster.paste("dictated text") == .copiedOnly(.noAccessibility))
        #expect(keys.pastes == 0)
        #expect(!paster.hasPendingRestore)
        await paster.finishRestore()
        #expect(board.string(forType: .string) == "dictated text")
        #expect(isMarked(board))
        board.releaseGlobally()
    }

    @Test func secureInputStillPastes() async {
        let (paster, board, keys) = make()
        _ = paster.paste("earlier")
        #expect(paster.paste("dictated text", secureInputOn: true) == .pasted)
        #expect(keys.pastes == 2)
        if Paster.keepTranscriptUnderSecureInput {
            #expect(!paster.hasPendingRestore)
            try? await Task.sleep(for: Paster.restoreDelay + .milliseconds(200))
            #expect(board.string(forType: .string) == "dictated text")
            #expect(isMarked(board))
        } else {
            await paster.finishRestore()
            #expect(board.string(forType: .string) == "user clipboard")
        }
        board.releaseGlobally()
    }

    @Test func copyOnlyCancelsAPendingRestore() async {
        final class Field { var blocker: Paster.Blocker? }
        let field = Field()
        let board = NSPasteboard(name: .init("cypher-test-\(UUID().uuidString)"))
        board.clearContents()
        board.setString("user clipboard", forType: .string)
        let paster = Paster(pasteboard: board, blocker: { field.blocker }, sendPaste: {})
        _ = paster.paste("pasted")
        field.blocker = .noAccessibility
        _ = paster.paste("into a password field")
        try? await Task.sleep(for: Paster.restoreDelay + .milliseconds(200))
        #expect(board.string(forType: .string) == "into a password field")
        board.releaseGlobally()
    }

    @Test func copyOnlyKeepsTheTextWithoutTheTrailingSpace() async {
        let (paster, board, _) = make(blocker: .noAccessibility)
        _ = paster.paste("dictated text ", clipboardText: "dictated text")
        #expect(board.string(forType: .string) == "dictated text")
        let (live, liveBoard, _) = make()
        _ = live.paste("dictated text ", clipboardText: "dictated text")
        #expect(liveBoard.string(forType: .string) == "dictated text ")
        await live.finishRestore()
        board.releaseGlobally()
        liveBoard.releaseGlobally()
    }

    @Test func concealedClipboardIsNotRestored() async {
        let (paster, board, _) = make()
        board.clearContents()
        board.setString("hunter2", forType: .string)
        board.setData(Data(), forType: Paster.concealedType)
        _ = paster.paste("dictated text")
        await paster.finishRestore()
        #expect(board.string(forType: .string) == nil)
        board.releaseGlobally()
    }

    private func reading(_ verdict: SecureInput.Verdict) -> SecureInputCheck.Reading {
        let facts = SecureInput.Facts(flagOn: verdict != .off, focus: .unreadable, holderPID: 42, holderRunning: true,
                                      holderName: "Terminal", holderLineage: [42], holderInFrontBundle: false, frontmostPID: 7)
        return SecureInputCheck.Reading(verdict: verdict, facts: facts, focusedRole: nil)
    }

    @Test func onlyAPasswordContextKeepsTheTranscript() {
        for verdict in [SecureInput.Verdict.off, .focusedNotSecure, .stale, .backgroundApp] {
            #expect(!reading(verdict).keepsTranscriptOnClipboard, "\(verdict)")
        }
        for verdict in [SecureInput.Verdict.secureField, .noHolder, .systemAuthentication, .frontmostUnknown, .frontmostApp] {
            #expect(reading(verdict).keepsTranscriptOnClipboard, "\(verdict)")
        }
    }

    @Test func backgroundSecureInputRestoresTheClipboard() async {
        let (paster, board, keys) = make()
        let background = reading(.backgroundApp)
        #expect(background.facts.flagOn)
        #expect(paster.paste("dictated text", secureInputOn: background.keepsTranscriptOnClipboard) == .pasted)
        #expect(keys.pastes == 1)
        #expect(paster.hasPendingRestore)
        await paster.finishRestore()
        #expect(board.string(forType: .string) == "user clipboard")
        board.releaseGlobally()
    }

    @Test func timingLogKeepsNewestLines() throws {
        let url = FileManager.default.temporaryDirectory
            .appendingPathComponent("cypher-tests-\(UUID().uuidString)").appendingPathComponent("timing.log")
        for i in 0..<510 { TimingLog.write("line \(i)", to: url) }
        let lines = try String(contentsOf: url, encoding: .utf8).split(separator: "\n")
        #expect(lines.count == TimingLog.maxLines)
        #expect(lines.first == "line 10")
        #expect(lines.last == "line 509")
        try? FileManager.default.removeItem(at: url.deletingLastPathComponent())
    }
}
