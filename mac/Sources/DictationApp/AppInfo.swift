import AppKit

/// App identity and file locations. The display name lives only in the Makefile (Info.plist);
/// everything here reads it from the bundle so a rename is one edit.
package enum AppInfo {
    package static var name: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleDisplayName") as? String
            ?? ProcessInfo.processInfo.environment["APP_NAME"] // set by `make screens`, which runs outside the bundle
            ?? ProcessInfo.processInfo.processName
    }

    /// "Version 1.0 (13)": the release and, when it differs, the build it came from. Shown in the
    /// window's sidebar; the About panel shows the same from the bundle.
    static var versionLine: String {
        let info = Bundle.main.infoDictionary
        // APP_VERSION is set by `make screens`, which runs outside the bundle.
        guard let version = info?["CFBundleShortVersionString"] as? String ?? ProcessInfo.processInfo.environment["APP_VERSION"] else { return "" }
        if let build = info?["CFBundleVersion"] as? String, build != version { return "Version \(version) (\(build))" }
        return "Version \(version)"
    }

    static var bundleID: String { Bundle.main.bundleIdentifier ?? "ai.volvex.cypher" }

    /// ~/Library/Application Support/<bundle id>. Keyed by bundle id, not name, so a rename keeps the data.
    package static var supportDirectory: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent(bundleID, isDirectory: true)
    }

    /// A file from Contents/Resources. `make screens` runs outside the bundle and points
    /// RESOURCES_DIR at the project's art folder instead, so renders show the real icons.
    static func resource(_ name: String, _ ext: String) -> URL? {
        if let url = Bundle.main.url(forResource: name, withExtension: ext) { return url }
        guard let dir = ProcessInfo.processInfo.environment["RESOURCES_DIR"] else { return nil }
        let url = URL(fileURLWithPath: dir).appendingPathComponent("\(name).\(ext)")
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }
}
