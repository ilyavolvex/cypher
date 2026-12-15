"""Writes src/Cypher.Logic/Language/THIRD-PARTY-NOTICES from the licence files downloaded by
build_words.py, so the licence texts in the notices are verbatim copies.

Run: python3 -I make_notices.py <download-cache-dir> <notices path> <code> [<code> ...]
The codes are the Common Voice lists that ship (build_cv_words.py), for the CC0 entry.
"""
import os
import sys

HEADER = """Cypher.Logic language data: third-party notices

The word lists in Language/Data (<code>.words.gz) ship with the app. They are used by the
real-word check (RealWords) that helps choose the spoken language, and by the name check
(NameTagger) that keeps a capital on names.

The lists marked "modified" below are modified versions of the named dictionaries: the Hunspell
affix rules were expanded into a plain list of word forms, forms containing characters other than
letters were removed, "ё" was replaced by "е", and the list was re-encoded (sorted, front coded,
gzip). The build is data/language/build_words.py in the Cypher source.
"""

HUNSPELL = [
    ("en", "en.words.gz (English), modified",
     "SCOWL-derived en_US and en_GB Hunspell dictionaries, version 2020.12.07, by Kevin Atkinson and\n"
     "the sources credited below; taken from wooorm/dictionaries (dictionaries/en and dictionaries/en-GB)\n"
     "at commit 8cfea406b505e4d7df52d5a19bce525df98c54ab. Licence: MIT AND BSD (SCOWL licence, Ispell BSD\n"
     "licence, WordNet licence). The en and en-GB licence files are identical apart from their build\n"
     "lines; the en_US file follows verbatim.",
     "en"),
    ("ru", "ru.words.gz (Russian), modified",
     "ru_RU Hunspell dictionary by Alexander I. Lebedev, taken from wooorm/dictionaries (dictionaries/ru)\n"
     "at commit 8cfea406b505e4d7df52d5a19bce525df98c54ab. Licence: BSD-3-Clause style, verbatim below.",
     "ru"),
    ("nl", "nl.words.gz (Dutch), modified",
     "OpenTaal Dutch Hunspell dictionary (https://github.com/OpenTaal/opentaal-hunspell), taken from\n"
     "wooorm/dictionaries (dictionaries/nl) at commit 8cfea406b505e4d7df52d5a19bce525df98c54ab.\n"
     "Dual licensed Revised BSD License or CC BY 3.0; used under the Revised BSD License. Licence file\n"
     "verbatim below.",
     "nl"),
]


def main():
    cache, path, cv = sys.argv[1], sys.argv[2], sys.argv[3:]
    parts = [HEADER]
    for _, title, text, folder in HUNSPELL:
        licence = open(os.path.join(cache, folder, "license"), encoding="utf-8").read().rstrip()
        parts.append("=" * 100 + f"\n{title}\n\n{text}\n\n" + licence + "\n")
    if cv:
        names = ", ".join(f"{c}.words.gz" for c in cv)
        parts.append("=" * 100 + f"\n{names}\n\n"
                     "Word forms counted in the Common Voice sentence collection (Mozilla Common Voice,\n"
                     "https://github.com/common-voice/common-voice, server/data, commit\n"
                     "bc5d2c4cc31f2fd853f7ef0026581fe50c67779b), released under CC0 1.0 Universal\n"
                     "(https://creativecommons.org/publicdomain/zero/1.0/). No attribution is required;\n"
                     "it is given here as a courtesy. Built by data/language/build_cv_words.py.\n")
    open(path, "w", encoding="utf-8").write("\n".join(parts))


if __name__ == "__main__":
    main()
