"""Compares the shipped word lists with the macOS spell checker's labels.

Run: python3 -I compare.py <calibration-v1-mac.tsv> <words dir>
Mirrors the lookup rule of Cypher.Logic WordList.Contains: exact form, lower case form, and the
capitalised lower case form when the input starts with a capital; "ё" read as "е".
"""
import collections
import gzip
import sys

from build_words import decode


def load(path):
    return set(decode(gzip.open(path).read()))


def in_list(words, w):
    w = w.replace("ё", "е").replace("Ё", "Е")
    low = w.lower()
    if w in words or low in words:
        return True
    return w[0].isupper() and low[0].upper() + low[1:] in words


def contains(lists, lang, w):
    # Mirrors RealWords.CheckerFor: a word in another alphabet passes the Latin checker and is
    # judged by the English list in the Cyrillic checker.
    cyrillic_lang = lang in ("ru", "uk", "bg")
    cyrillic_word = all("\u0400" <= ch <= "\u04ff" for ch in w)
    latin_word = all(ch.isascii() or "\u00a0" <= ch <= "\u024f" or "\u1e00" <= ch <= "\u1eff" for ch in w)
    if cyrillic_lang and not cyrillic_word:
        return latin_word and "en" in lists and in_list(lists["en"], w)
    if not cyrillic_lang and lang != "el" and not latin_word:
        return True
    return in_list(lists[lang], w)


def main():
    rows = [l.rstrip("\n").split("\t") for l in open(sys.argv[1], encoding="utf-8")][1:]
    lists = {code: load(f"{sys.argv[2]}/{code}.words.gz") for code in {r[2] for r in rows} | {"en"}}
    by = collections.defaultdict(lambda: [0, 0, [], []])
    shares = collections.defaultdict(lambda: [0, 0, 0])
    for s, sid, lang, w, mac in rows:
        ours = contains(lists, lang, w)
        mac = mac == "1"
        b = by[(s, lang)]
        b[0] += 1
        b[1] += ours == mac
        if mac and not ours:
            b[2].append(w)
        if ours and not mac:
            b[3].append(w)
        sh = shares[(s, sid, lang)]
        sh[0] += 1
        sh[1] += mac
        sh[2] += ours
    for (s, lang), (n, agree, mac_only, ours_only) in sorted(by.items()):
        print(f"{s:8} {lang}: agree {agree}/{n} = {agree / n:.1%}; Mac only {len(mac_only)}, list only {len(ours_only)}")
        print("   Mac yes, list no:", " ".join(sorted(set(mac_only))[:40]))
        print("   list yes, Mac no:", " ".join(sorted(set(ours_only))[:40]))
    # Sentence-level share difference, the quantity LanguageChoice adds to the score.
    for s in ("corpus", "wrong"):
        diffs = [(o - m) / n for (ss, _, _), (n, m, o) in shares.items() if ss == s]
        if diffs:
            print(f"{s}: sentence share list minus Mac, mean {sum(diffs) / len(diffs):+.3f}, "
                  f"max abs {max(abs(d) for d in diffs):.3f}, over {len(diffs)} sentences")
    for (s, sid, lang), (n, m, o) in sorted(shares.items()):
        if s == "wrong":
            print(f"   wrong {lang} {sid}: Mac {m / n:.2f} list {o / n:.2f}")


if __name__ == "__main__":
    main()
