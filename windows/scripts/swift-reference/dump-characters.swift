// Prints, for every Unicode scalar, how Swift's Character judges it (isLetter, isNumber,
// isUppercase, isWhitespace, isNewline as bits) and what uppercased() and lowercased() make of
// it. gen-tables.cs turns this into SwiftCharacterTables.g.cs.
import Foundation
var out = ""
out.reserveCapacity(40_000_000)
let hex = { (t: String) in t.unicodeScalars.map { String($0.value, radix: 16) }.joined(separator: ",") }
for v in 0...0x10FFFF {
    guard let s = Unicode.Scalar(v) else { continue }
    let c = Character(s)
    let bits = (c.isLetter ? 1 : 0) | (c.isNumber ? 2 : 0) | (c.isUppercase ? 4 : 0) | (c.isWhitespace ? 8 : 0) | (c.isNewline ? 16 : 0)
    out += "\(String(v, radix: 16)) \(bits) \(hex(String(c).uppercased())) \(hex(String(c).lowercased()))\n"
}
try! out.write(toFile: "swiftprops.txt", atomically: true, encoding: .utf8)

// ICU's case-insensitive regex matching (what NSRegularExpression does with .caseInsensitive):
// for every scalar that has a case, every other cased scalar the one-letter pattern matches.
var cased = Set<UInt32>()
for v in 0...0x10FFFF {
    guard let s = Unicode.Scalar(v) else { continue }
    let t = String(s)
    if t.uppercased() != t || t.lowercased() != t {
        cased.insert(UInt32(v))
        for x in (t.uppercased() + t.lowercased()).unicodeScalars { cased.insert(x.value) }
    }
}
let casedList = cased.sorted()
var caseless: [String] = []
for p in casedList {
    let ps = String(Unicode.Scalar(p)!)
    let re = try! NSRegularExpression(pattern: "^" + NSRegularExpression.escapedPattern(for: ps) + "$", options: .caseInsensitive)
    var matches: [String] = []
    for t in casedList where t != p {
        let ts = String(Unicode.Scalar(t)!)
        if re.firstMatch(in: ts, range: NSRange(location: 0, length: (ts as NSString).length)) != nil { matches.append(String(t, radix: 16)) }
    }
    caseless.append(String(p, radix: 16) + " " + matches.joined(separator: ","))
}
try! caseless.joined(separator: "\n").write(toFile: "icu-caseless.txt", atomically: true, encoding: .utf8)
