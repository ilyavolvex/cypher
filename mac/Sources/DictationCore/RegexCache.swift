import Foundation
import Synchronization

/// Compiled regular expressions, kept for reuse. Compiling a pattern with Unicode classes costs
/// about a millisecond, matching it a few microseconds, and the text rules run the same few dozen
/// patterns on every dictation and every live preview tick. The set of patterns is small and
/// fixed (one per rule and language combination), so the cache never needs trimming.
enum RegexCache {
    private static let compiled = Mutex<[String: NSRegularExpression]>([:])

    static func regex(_ pattern: String, caseInsensitive: Bool = false) -> NSRegularExpression {
        let key = (caseInsensitive ? "i:" : "c:") + pattern
        if let hit = compiled.withLock({ $0[key] }) { return hit }
        // Every pattern is a literal of the text rules or built from them; a bad one is a bug.
        let regex = try! NSRegularExpression(pattern: pattern, options: caseInsensitive ? [.caseInsensitive] : [])
        compiled.withLock { $0[key] = regex }
        return regex
    }

    /// Every match of `pattern` in `text` replaced by `template` ("$1" names a group).
    static func replace(_ text: String, _ pattern: String, _ template: String, caseInsensitive: Bool = false) -> String {
        regex(pattern, caseInsensitive: caseInsensitive)
            .stringByReplacingMatches(in: text, range: NSRange(location: 0, length: (text as NSString).length), withTemplate: template)
    }

    static func contains(_ text: String, _ pattern: String, caseInsensitive: Bool = false) -> Bool {
        regex(pattern, caseInsensitive: caseInsensitive)
            .firstMatch(in: text, range: NSRange(location: 0, length: (text as NSString).length)) != nil
    }
}
