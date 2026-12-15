"""Scores the list-based name check against the Mac's NLTagger labels and the intended answers.

Run: python3 compare_names.py <names-v1-mac.tsv> <words dir>
Mirrors Cypher.Logic NameTagger: the first word is a name when the language's Hunspell list has
it only with a capital (no lower case entry), "ё" read as "е".
"""
import csv
import gzip
import re
import sys

from build_words import decode


def main():
    rows = list(csv.DictReader(open(sys.argv[1], encoding="utf-8"), delimiter="\t"))
    lists = {c: set(decode(gzip.open(f"{sys.argv[2]}/{c}.words.gz").read())) for c in ("en", "ru")}
    for lang in ("en", "ru"):
        words = lists[lang]
        sub = [r for r in rows if r["lang"] == lang]
        mac = intended = 0
        wrong = []
        for r in sub:
            first = re.match(r"\w+", r["text"]).group(0).replace("ё", "е").replace("Ё", "Е")
            ours = first != first.lower() and first in words and first.lower() not in words
            ours = "name" if ours else "word"
            mac += ours == r["mac"]
            intended += ours == r["intended"]
            if ours != r["intended"]:
                wrong.append(f"{r['intended']}->{ours} (Mac {r['mac']}): {r['text']}")
        print(f"{lang}: agrees with Mac {mac}/{len(sub)}, with intended {intended}/{len(sub)}")
        for w in wrong:
            print("   ", w)


if __name__ == "__main__":
    main()
