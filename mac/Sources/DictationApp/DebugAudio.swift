import Foundation

/// A development instrument, off unless switched on by hand:
///
///     defaults write <bundle id> keepDebugAudio -bool true     (then restart the app)
///
/// Keeps the audio of the newest `keep` dictations exactly as it was handed to the speech engine
/// (16 kHz mono, written as 16-bit WAV), so a strange transcript can be checked against what was
/// actually recorded instead of guessed at. Each file is named by the same time stamp as the
/// dictation's line in the timing log. Lives in ~/Library/Application Support/<bundle id>/debug-audio
/// and never leaves the Mac. Takes made in a password context (see SecureInput) are never written.
enum DebugAudio {
    static var folder: URL { AppInfo.supportDirectory.appendingPathComponent("debug-audio", isDirectory: true) }
    static let keep = 20
    /// Read once at launch, like the timing log switch.
    static let isEnabled = UserDefaults.standard.bool(forKey: "keepDebugAudio")
    /// Encoding and file work happen here, off the main thread, after the paste.
    private static let queue = DispatchQueue(label: "debug.audio", qos: .utility)

    static func save(_ samples: [Float], stamp: String) {
        guard isEnabled else { return }
        let folder = self.folder
        queue.async { write(samples, stamp: stamp, to: folder) }
    }

    /// Writes one take and removes the oldest of this feature's own files beyond `keep`. Only
    /// names this feature makes are ever counted or removed, so anything else put in the folder
    /// is left alone.
    static func write(_ samples: [Float], stamp: String, to folder: URL, keep: Int = keep) {
        let files = FileManager.default
        try? files.createDirectory(at: folder, withIntermediateDirectories: true)
        // Two takes in the same second get a counter rather than overwriting each other.
        var url = folder.appendingPathComponent("\(stamp).wav")
        var n = 2
        while files.fileExists(atPath: url.path) {
            url = folder.appendingPathComponent("\(stamp)-\(n).wav")
            n += 1
        }
        try? wav(samples, sampleRate: 16_000).write(to: url, options: .atomic)

        let listed = (try? files.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.contentModificationDateKey])) ?? []
        func modified(_ url: URL) -> Date {
            (try? url.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate) ?? .distantPast
        }
        let ours: [(url: URL, date: Date)] = listed.filter { isOwnName($0.lastPathComponent) }.map { ($0, modified($0)) }
        let oldestFirst = ours.sorted { a, b in
            a.date != b.date ? a.date < b.date : a.url.lastPathComponent < b.url.lastPathComponent
        }
        for old in oldestFirst.dropLast(keep) { try? files.removeItem(at: old.url) }
    }

    /// The names `write` makes: the timing log's stamp, an optional counter, ".wav".
    static func isOwnName(_ name: String) -> Bool {
        name.range(of: #"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(Z|[+-]\d{2}:?\d{2})?(-\d+)?\.wav$"#, options: .regularExpression) != nil
    }

    /// 16-bit PCM mono WAV. Samples beyond full scale are clipped.
    static func wav(_ samples: [Float], sampleRate: Int) -> Data {
        var data = Data()
        func u32(_ v: UInt32) { withUnsafeBytes(of: v.littleEndian) { data.append(contentsOf: $0) } }
        func u16(_ v: UInt16) { withUnsafeBytes(of: v.littleEndian) { data.append(contentsOf: $0) } }
        let bytes = UInt32(samples.count * 2)
        data.append(contentsOf: Array("RIFF".utf8)); u32(36 + bytes)
        data.append(contentsOf: Array("WAVE".utf8))
        data.append(contentsOf: Array("fmt ".utf8)); u32(16)
        u16(1); u16(1)                                // PCM, one channel
        u32(UInt32(sampleRate)); u32(UInt32(sampleRate * 2))
        u16(2); u16(16)                               // block align, bits per sample
        data.append(contentsOf: Array("data".utf8)); u32(bytes)
        data.reserveCapacity(data.count + Int(bytes))
        for s in samples { u16(UInt16(bitPattern: Int16((max(-1, min(1, s)) * 32767).rounded()))) }
        return data
    }
}
