// Labels each test dictation with the Mac's answer: the same NLTagger call as the Swift Joiner
// (nameType scheme, no language set, tag of the first word).
// Run: swift label_names.swift <names-v1.txt> > names-v1-mac.tsv
import Foundation
import NaturalLanguage

let lines = try! String(contentsOfFile: CommandLine.arguments[1], encoding: .utf8).split(separator: "\n")
print("lang\tintended\tmac\ttag\ttext")
for line in lines where !line.hasPrefix("#") {
    let parts = line.split(separator: "\t", maxSplits: 2).map(String.init)
    let text = parts[2]
    let tagger = NLTagger(tagSchemes: [.nameType])
    tagger.string = text
    let (tag, _) = tagger.tag(at: text.startIndex, unit: .word, scheme: .nameType)
    let isName = tag.map { [.personalName, .placeName, .organizationName].contains($0) } ?? false
    print("\(parts[0])\t\(parts[1])\t\(isName ? "name" : "word")\t\(tag?.rawValue ?? "-")\t\(text)")
}
