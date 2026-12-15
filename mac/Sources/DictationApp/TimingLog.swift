import DictationCore
import Foundation

/// A development instrument, off unless switched on by hand:
///
///     defaults write <bundle id> timingLog -bool true     (then restart the app)
///
/// One line per dictation with how long the microphone took to open, so a slow start can be
/// measured on the real hardware instead of guessed. Lives next to the history in
/// ~/Library/Application Support/<bundle id>/timing.log and keeps only the newest `maxLines`.
///
/// A line holds the time, the microphone's name, the timings, the input level, the languages and
/// how the text was joined. Never any text, and never which app the text went into. When secure
/// input is on during a take, one extra line names the process holding it and the decision
/// (SecureInputCheck), so a refused or allowed paste can be traced.
enum TimingLog {
    static var url: URL { AppInfo.supportDirectory.appendingPathComponent("timing.log") }
    static let maxLines = 500
    /// Read once at launch. Off for everyone else: nobody's disk gets a log they did not ask for.
    static let isEnabled = UserDefaults.standard.bool(forKey: "timingLog")
    /// File work happens here, off the main thread.
    private static let queue = DispatchQueue(label: "timing.log", qos: .utility)

    /// `keyDown` and the timing's times are CACurrentMediaTime seconds. `stamp` is given when
    /// something else (the kept debug audio) must carry the same time as this line.
    static func dictation(keyDown: Double, keyUp: Double?, announced: Double?, timing: AudioRecorder.Timing,
                           languages: [DictationLanguage], result: String, stamp: String = TimingLog.stamp()) {
        func ms(_ t: Double?) -> String {
            guard let t, t > 0 else { return "-" }
            return String(format: "%.0f", (t - keyDown) * 1000)
        }
        let captured = timing.stopped > 0 && timing.flowing > 0 ? String(format: "%.2f s", timing.stopped - timing.flowing) : "-"
        var line = "\(stamp) \(timing.device) (\(timing.transport), \(Int(timing.sampleRate)) Hz)"
        line += " | ms after key down: start called \(ms(timing.startCalled)), start returned \(ms(timing.startReturned))"
        line += ", first buffer \(ms(timing.firstBuffer)), audio flowing \(ms(timing.flowing)), first voice \(ms(timing.firstVoice))"
        line += ", click and pill \(ms(announced)), key up \(ms(keyUp)), stopped \(ms(timing.stopped))"
        line += " | audio after flowing \(captured)"
        // Median and 95th percentile of the raw input level, to tune the pill's meter against
        // real voices and microphones.
        if let p50 = timing.levelP50, let p95 = timing.levelP95 { line += " | level p50 \(p50) dB, p95 \(p95) dB" }
        if timing.startError != 0 { line += " | start error \(timing.startError)" }
        if timing.renderErrors > 0 { line += " | render errors \(timing.renderErrors)" }
        if timing.deviceChanges > 0 { line += " | device changes \(timing.deviceChanges)" }
        line += " | languages \(languages.map(\.rawValue).joined(separator: "+"))"
        line += " | \(result)"
        append(line)
    }

    static func note(_ text: String) {
        append("\(stamp()) \(text)")
    }

    static func stamp() -> String {
        Date().formatted(.iso8601.year().month().day().dateSeparator(.dash).time(includingFractionalSeconds: false).timeSeparator(.colon))
    }

    private static func append(_ line: String) {
        guard isEnabled else { return }
        let url = self.url
        queue.async { write(line, to: url) }
    }

    /// Appends `line` and drops the oldest lines beyond `keep`. At 500 lines the file stays well
    /// under a megabyte, so rewriting it whole is simpler than trimming in place.
    static func write(_ line: String, to url: URL, keep: Int = maxLines) {
        let existing = (try? String(contentsOf: url, encoding: .utf8)) ?? ""
        var lines = existing.split(separator: "\n").map(String.init)
        lines.append(line)
        if lines.count > keep { lines.removeFirst(lines.count - keep) }
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? Data((lines.joined(separator: "\n") + "\n").utf8).write(to: url, options: .atomic)
    }
}
