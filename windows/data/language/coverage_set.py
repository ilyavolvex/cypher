"""2000 random word tokens per language from Tatoeba sentences (seeded), in the calibration_set.py
format, for measuring a candidate list against the macOS spell checker before shipping it.

Run: python3 -I coverage_set.py <tatoeba dir> <code>=<tatoeba code> ... > coverage.tsv
The Tatoeba files are <tatoeba code>_sentences.tsv.bz2 from downloads.tatoeba.org/exports/per_language.
"""
import bz2
import random
import sys
import unicodedata


def words(text):
    out, run = [], ""
    for ch in text:
        if unicodedata.category(ch)[0] in "LM":
            run += ch
        elif run:
            out.append(run)
            run = ""
    if run:
        out.append(run)
    return out


def main():
    print("set\tid\tlang\tword")
    for pair in sys.argv[2:]:
        code, name = pair.split("=")
        sentences = [l.split("\t")[2] for l in bz2.open(f"{sys.argv[1]}/{name}_sentences.tsv.bz2", "rt", encoding="utf-8")]
        rnd = random.Random(7)
        for j in range(2000):
            ws = []
            while not ws:
                ws = words(rnd.choice(sentences))
            print(f"tatoeba\tt{code}{j}\t{code}\t{rnd.choice(ws)}")


if __name__ == "__main__":
    main()
