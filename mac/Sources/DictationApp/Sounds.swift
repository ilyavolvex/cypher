import AppKit

/// The start and stop sounds, preloaded so they play without delay. There is one pair for
/// everyone, synthesized for the app (scripts/build_sounds.py); a sound choice stored by an
/// earlier version is ignored.
@MainActor
final class Sounds {
    private static let volume: Float = 0.3
    private var cache: [String: NSSound] = [:]

    init() {
        // NSSound reads its file on the first play. Each click is played once in silence now, so
        // the first real one is not late.
        let sounds = ["start", "stop"].compactMap { sound($0) }
        for s in sounds {
            s.volume = 0
            s.play()
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            for s in sounds { s.volume = Self.volume }
        }
    }

    func playStart() { play("start") }
    func playStop() { play("stop") }

    private func play(_ name: String) {
        guard let s = sound(name) else { return }
        s.stop()
        s.play()
    }

    private func sound(_ name: String) -> NSSound? {
        if let s = cache[name] { return s }
        guard let url = AppInfo.resource(name, "wav"), let s = NSSound(contentsOf: url, byReference: true) else { return nil }
        s.volume = Self.volume
        cache[name] = s
        return s
    }
}
