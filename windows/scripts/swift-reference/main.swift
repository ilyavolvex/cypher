// Runs the Mac app's DictationCore over a fixed corpus and writes what it returns, so the C# port
// can be checked against the real Swift behaviour and not only against hand-written test cases.
// Built by make-fixture.sh together with the Mac sources (read only); see that script.
//
// The corpus is the hand-picked tricky strings below plus random strings built from fragments
// that stress the rules (fillers, punctuation, quotes, odd whitespace, emoji, combining marks,
// Turkish i, sharp s). The random part uses its own generator with a fixed seed, so the fixture
// is the same on every run.

import Foundation
import NaturalLanguage

let handPicked: [String] = [
    "", " ", "Hello there.", "We met", "We met ", "Done. ", "Done.", "(It works.)", "He said \u{201C}go.\u{201D}",
    "Uh, I think we should go.", "I think, um, we should go.", "Ah yes, that one.", "Ah! Um, there it is.",
    "Э-э, я думаю, эм, что да.", "Öö, mä luulen, ööh, että joo.", "Er kommt morgen.", "Uh-oh, that broke.",
    "Once it's good I will release it", "Когда всё будет готово, я это выпущу", "Θα σου στείλω το αρχείο αύριο",
    "We will meet at the cafe\u{301}", "We will meet at the caf\u{E9}", "Send me the file 1\u{FE0F}\u{20E3}",
    "That was great \u{1F44D}\u{1F3FD}", "Our family \u{1F468}\u{200D}\u{1F469}\u{200D}\u{1F467} is here",
    "first line\r\n", "first line\r\nsecond", "tab\tseparated\twords here", "no\u{00A0}break space here",
    "line\u{2028}separator here today", "istanbul is a big city. izmir too", "İstanbul is big", "\u{0130}",
    "ßtraße is a street name here", "\u{FB01}ne words are here now", "ᾳ is a Greek letter here",
    "ǅemal said hi to them", "Ⅻ is twelve in roman", "Ⓐ circled letter here now", "五 is five in Chinese",
    "e.g. this one. mr. smith came. dr. who? yes! no", "Bring tools, e.g. a hammer.", "  Hello   world \n again ",
    "Yes , really .", "first. second? third! fourth", "Uh.", "Hmm, mhm.", "um", "UM, OK.", "Ummm, uhh, okay.",
    "To err is human. Hmmph.", "Is it ready, uhm?", "Ну, м-м, ладно.", "We go. Uh. Then we stop.",
    "So what I wanted to say is that", "We met the team of Rene de", "Я хотел сказать, что", "Мы отправим это завтра в",
    "He said it is \"fine\"", "And then he wrote \"", "...", "Dr. Smith", "I told him everything (it was done.)",
    "e\u{301}cole est ici", "\u{301}accent first", "Купи iPhone 16, ok?", "e-mail, it's 25", "Send it at 17:00, okay?",
    "Скинь в 17:00, ладно?", "12 €", "Καλημέρα", "a\u{0345}b", "x\u{2160}y", "Straße", "STRASSE", "Ζ ζ ς σ Σ",
    "Anna Smith came from London.", "London is big.", "Microsoft makes Windows.", "Then we left.", "I'm late.",
    "AI is here.", "iPhone users.", "Acme today.", "Claude Code every day.", "Clouds every day.", "'Tis the season.",
    "’Tis the season.", "O’Neil came by.", "Über alles.", "Éric came.", "E\u{301}ric came.",
    // The fallback texts below, so their tagger answers are recorded too.
    "Then we go.", "I agree.", ", and so", "Anna came.",
    // Letters outside the BMP (surrogate pairs in C#) next to fillers.
    "\u{1D400}uh, we go.", "we go \u{1D400}um", "\u{1D7D9}uh then", "uh\u{10400} there", "\u{1F600}uh, we go.",
    "Uh, hi\n", "Hello\u{2028}uh there",
]

let fragments: [String] = [
    "uh", "Uh", "um", "Um", "UMM", "er", "Er", "erm", "hmm", "Hmmm", "mm", "mhm", "ah", "Ah", "ahh", "э-э", "Э", "эм",
    "мм", "м-м", "öö", "Ööh", "äh", "ähm", "err", "umbrella", "the", "and", "to", "that", "I", "I'm", "AI", "iPhone",
    "Anna", "London", "we", "go", "went", "Then", "so", "это", "да", "и", "в", "что", "Ну", "mä", "Er", "um", "ist",
    "de", "la", "à", "e.g.", "Mr.", "dr.", "etc.", "5", "17:00", "2026", "Ⅻ", "五", "²",
    ",", ".", "?", "!", "…", ":", ";", "-", "(", ")", "[", "]", "«", "»", "\u{201C}", "\u{201D}", "\u{2018}", "\u{2019}", "\"", "'", "¿", "¡",
    " ", " ", " ", " ", "  ", "\n", "\t", "\u{00A0}", "\r\n", "\u{2028}",
    "e\u{301}", "\u{1F44D}\u{1F3FD}", "1\u{FE0F}\u{20E3}", "İ", "ı", "ß", "\u{FB01}", "ǅ", "Ⓐ", "\u{0345}", "ᾳ", "Σ",
]

/// xorshift32: tiny, deterministic, and easy to read.
var rng: UInt32 = 0x9E37_79B9
func next() -> Int {
    rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5
    return Int(rng)
}

var random: [String] = []
for _ in 0..<600 {
    let length = 1 + next() % 12
    random.append((0..<length).map { _ in fragments[next() % fragments.count] }.joined())
}
let corpus = handPicked + random

/// The same question Joiner asks its tagger, so the C# tests can replay the answer.
func startsWithName(_ text: String) -> Bool {
    let tagger = NLTagger(tagSchemes: [.nameType])
    tagger.string = text
    let (tag, _) = tagger.tag(at: text.startIndex, unit: .word, scheme: .nameType)
    if let tag, [.personalName, .placeName, .organizationName].contains(tag) { return true }
    return false
}

func describe(_ e: Joiner.Ending) -> String {
    switch e {
    case .empty: "empty"
    case .lineBreak: "lineBreak"
    case .opener: "opener"
    case .sentenceEnd: "sentenceEnd"
    case .midSentence: "midSentence"
    case .whitespace(let after): "whitespace.\(after)"
    }
}

func langs(_ l: [DictationLanguage]) -> String { l.map(\.rawValue).joined(separator: ",") }

let fillerSets: [[DictationLanguage]] = [[.english], [.russian], [.german], [.finnish], [.english, .german], [.estonian, .finnish], [.english, .russian]]

var texts: [[String: Any]] = []
for t in corpus {
    var row: [String: Any] = [
        "text": t,
        "tidy": TextTidy.apply(t),
        "capitalize": TextTidy.capitalizeSentences(t),
        "close": SentenceEnd.close(t),
        "closeEn": SentenceEnd.close(t, language: .english),
        "closeRu": SentenceEnd.close(t, language: .russian),
        "closeFr": SentenceEnd.close(t, language: .french),
        "wordCount": SentenceEnd.wordCount(t),
        "words": LanguageChoice.words(in: t),
        "latin": DictationLanguage.Script.latin.allows(t),
        "cyrillic": DictationLanguage.Script.cyrillic.allows(t),
        "greek": DictationLanguage.Script.greek.allows(t),
        "ending": describe(Joiner.ending(of: t)),
        "name": startsWithName(t),
        "canLower": Joiner.firstWordCanBeLowercased(t, keepCapitals: ["Acme", "Claude Code", "Café"]),
        "trailing": Joiner.needsTrailingSpace(t, following: .unknown),
        "lowerFirst": Joiner.applyWithoutTrailingSpace(Joiner.Decision(space: false, lowercaseFirst: true, reason: ""), to: t),
    ]
    var fillers: [String: String] = [:]
    for set in fillerSets { fillers[langs(set)] = Fillers.remove(from: t, languages: set) }
    row["fillers"] = fillers
    texts.append(row)
}

// Joining: every hand-picked text after a sample of what may stand before the cursor, and the
// fallback on our last paste with each kind of activity.
let befores = ["", "We met", "We met ", "Done.", "Done. ", "First line\n", "(", "Say \"", "the \"word\"", "Wait…",
               "He said \u{201C}go.\u{201D}", "x\r\n", "word\u{00A0}", "end \u{1F44D}", "Да.", "что", "a\u{2028}"]
var joins: [[String: Any]] = []
func record(_ d: Joiner.Decision, _ text: String) -> [String: Any] {
    ["space": d.space, "lower": d.lowercaseFirst, "trailing": d.trailingSpace, "reason": d.reason, "applied": Joiner.apply(d, to: text)]
}
for before in befores {
    for text in handPicked.prefix(60) + random.prefix(40) {
        let d = Joiner.decide(context: .known(before: before), app: "a", now: 0, last: nil, activity: .none, text: text, keepCapitals: ["Acme"])
        joins.append(["before": before, "text": text, "result": record(d, text)])
    }
}
var fallbacks: [[String: Any]] = []
for last in befores + ["We met. ", "We met and ", "We met and"] {
    for (name, activity) in [("none", Joiner.Activity.none), ("typedReturn", .typedReturn), ("other", .other)] {
        for text in ["Then we go.", "I agree.", ", and so", "Anna came."] {
            let d = Joiner.decide(context: .unknown, app: "notes", now: 100, last: Joiner.LastPaste(app: "notes", time: 90, text: last),
                                  activity: activity, text: text)
            fallbacks.append(["last": last, "activity": name, "text": text, "result": record(d, text)])
        }
    }
}

// Dictionary replacements, including entries of equal pattern length (sort order decides) and
// regex characters.
let entrySets: [[(String, String)]] = [
    [("AI", "ai")], [("Acme Labs", "acme")], [("macOS", "")], [("Maria", "maria"), ("Maria Lindqvist", "maria lindquist")],
    [("One", "abc"), ("Two", "ABC")], [("C++", "c plus plus"), ("$1 (x)", "dollar")], [("a/b", "slash"), ("x}y", "brace")],
    [("Café", "cafe")], [("İstanbul", "istanbul")], [("Straße", "strasse")], [("ﬁne", "fine")], [("Ω", "ohm")], [("Οδός", "ΟΔΟΣ")], [("\u{10428}x", "\u{10400}X")],
]
let replaceTexts = ["\u{1D400}ai and ai\u{1D7D9} and \u{1F600}ai", "στην οδός ΟΔΟΣ οδοσ", "She said ai is fine", "I work at acme", "Update MacOS today", "call maria lindquist and maria",
                    "x abc y ABC one two", "c plus plus and a dollar", "a slash b brace", "the cafe and the Café",
                    "ISTANBUL istanbul İSTANBUL", "STRASSE Straße strasse", "fine FINE ﬁne", "1 ohm or Ω or ω",
                    "maria\u{00A0}lindquist", "maria\nlindquist", "AI-driven ai_x 1ai ai1", "\u{10400}x \u{10428}X \u{10400}X"]
var replacements: [[String: Any]] = []
for (i, set) in entrySets.enumerated() {
    let entries = set.map { DictionaryEntry(written: $0.0, heard: $0.1) }
    for text in replaceTexts {
        replacements.append(["set": i, "entries": set.map { ["written": $0.0, "heard": $0.1] }, "text": text,
                             "result": Replacements.apply(to: text, entries: entries)])
    }
}

// History search: Foundation's case and diacritic insensitive search.
let searchItems = ["Meeting with Anna", "Café au lait", "Straße", "İstanbul trip", "ﬁne print", "Ёлка", "naïve plan", "Ångström",
                   "Знаешь, мой", "œuvre æble", "Øl ved Łódź", "ŉ ǅ ſ ς", "ıi", "Ω"]
let queries = ["anna", "ANNA", "cafe", "CAFÉ", "strasse", "STRASSE", "istanbul", "i̇stanbul", "fine", "елка", "naive", "angstrom", "ß", "e",
               "мои", "МОЙ", "oe", "ae", "ol", "lodz", "n", "dž", "s", "σ", "i", "ı", "ω", "e\u{301}", "\u{301}", "ss"]
var searches: [[String: Any]] = []
for item in searchItems {
    for q in queries {
        searches.append(["item": item, "query": q, "match": item.range(of: q, options: [.caseInsensitive, .diacriticInsensitive]) != nil])
    }
}

let locales = ["ru-FI", "en_GB", "pt-BR", "ja", "zh-Hans", "EN-us", "ukr", "rus_RU", "ger", "cze", "fre", "-ru", "ru-", "", "en-Latn-US",
               "pt_BR@calendar=gregorian", "sr-Latn", "be", "nb-NO", "iw"]
var localeRows: [[String: Any]] = []
for id in locales { localeRows.append(["id": id, "code": DictationLanguage(locale: id)?.rawValue ?? NSNull()]) }

let out: [String: Any] = ["texts": texts, "joins": joins, "fallbacks": fallbacks, "replacements": replacements,
                          "searches": searches, "locales": localeRows]
let data = try JSONSerialization.data(withJSONObject: out, options: [.prettyPrinted, .sortedKeys])
try data.write(to: URL(fileURLWithPath: CommandLine.arguments[1]))
print("texts \(texts.count), joins \(joins.count), fallbacks \(fallbacks.count), replacements \(replacements.count), searches \(searches.count)")
