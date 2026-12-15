// Adds the macOS spell checker's verdict to each row of a calibration set: the same call as the
// Mac app's Transcriber.realWordShares (NSSpellChecker, language code, no wrap).
// Run: swift label_spelling.swift < calibration-v1.tsv > calibration-v1-mac.tsv
import AppKit

let checker = NSSpellChecker.shared
var first = true
while let line = readLine() {
    if first { print(line + "\tmac"); first = false; continue }
    let parts = line.split(separator: "\t", omittingEmptySubsequences: false).map(String.init)
    let r = checker.checkSpelling(of: parts[3], startingAt: 0, language: parts[2], wrap: false,
                                  inSpellDocumentWithTag: 0, wordCount: nil)
    print(line + "\t" + (r.location == NSNotFound ? "1" : "0"))
}
