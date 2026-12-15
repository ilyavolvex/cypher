// Test list, written before the code:
// - English is first in the picker; the rest are sorted by name; every language appears once
// - every language has a plain English name, and no two share a name or a code
// - alphabets: Russian and Ukrainian are Cyrillic, Greek is Greek, English and Polish are Latin
// - the list is the model's 25 languages; Bosnian, Belarusian and Serbian are not offered, and a
//   stored selection that names one of them loads without it

import Testing
@testable import DictationCore

struct DictationLanguageTests {
    @Test func pickerOrder() {
        let order = DictationLanguage.pickerOrder
        #expect(order.first == .english)
        let rest = order.dropFirst().map(\.name)
        #expect(rest == rest.sorted())
        #expect(Set(order) == Set(DictationLanguage.allCases))
        #expect(order.count == DictationLanguage.allCases.count)
    }

    @Test func namesAndCodesAreUnique() {
        let all = DictationLanguage.allCases
        #expect(Set(all.map(\.name)).count == all.count)
        #expect(Set(all.map(\.rawValue)).count == all.count)
        #expect(all.allSatisfy { !$0.name.isEmpty })
        #expect(DictationLanguage.english.name == "English")
    }

    @Test func scripts() {
        #expect(DictationLanguage.russian.script == .cyrillic)
        #expect(DictationLanguage.ukrainian.script == .cyrillic)
        #expect(DictationLanguage.greek.script == .greek)
        #expect(DictationLanguage.english.script == .latin)
        #expect(DictationLanguage.polish.script == .latin)
    }

    @Test func onlyTheModelsLanguages() {
        #expect(DictationLanguage.allCases.count == 25)
        for code in ["bs", "be", "sr"] { #expect(DictationLanguage(rawValue: code) == nil) }
        let loaded = LanguageSelection.load(stored: ["en", "sr", "ru"], legacy: nil, preferred: [], keyboards: [])
        #expect(loaded == [.english, .russian])
    }
}
