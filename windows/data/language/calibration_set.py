"""Builds the calibration word set for comparing the shipped word lists with the macOS spell checker.

Run: python3 -I calibration_set.py <dictation-own dir> <engine-test dir> <tatoeba dir> > calibration-v1.tsv
Columns: set, sentence id, language whose checker judges it, word.
Sets: corpus (the Mac language corpus sentences), wrong (decodes held to the wrong alphabet,
from engine-test/run-v1.log), tatoeba (2000 random word tokens per language from Tatoeba
sentences, seeded, used only for measuring and never shipped).
"""
import bz2
import random
import re
import sys
import unicodedata


def words(text):
    # Same as LanguageChoice.Words: runs of Unicode letters and marks.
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


def lang_of(text):
    return "ru" if re.search("[Ѐ-ӿ]", text) else "en"


def main():
    own, engine, tatoeba = sys.argv[1:4]
    rows = []
    corpus = open(f"{own}/Tests/EngineTests/LanguageCorpus.swift", encoding="utf-8").read()
    for i, s in enumerate(sorted(set(re.findall(r'^\s*"([^"]+)"', corpus, re.M)
                                 + re.findall(r'"([^"]{3,}[.?!])"', corpus)))):
        if " (" in s:  # voice names, not sentences
            continue
        rows += [("corpus", f"c{i}", lang_of(s), w) for w in words(s)]
    log = open(f"{engine}/run-v1.log", encoding="utf-8").read().splitlines()
    for i, line in enumerate(log):
        m = re.search(r'=> (en|ru): (.+)$', line)
        if m:
            rows += [("wrong", f"w{i}", m.group(1), w) for w in words(m.group(2))]
    rnd = random.Random(7)
    for code, name in (("en", "eng"), ("ru", "rus")):
        sentences = [l.split("\t")[2] for l in bz2.open(f"{tatoeba}/{name}.tsv.bz2", "rt", encoding="utf-8")]
        tokens = []
        while len(tokens) < 2000:
            s = rnd.choice(sentences)
            ws = words(s)
            if ws:
                tokens.append((s, rnd.choice(ws)))
        rows += [("tatoeba", f"t{code}{j}", code, w) for j, (_, w) in enumerate(tokens)]
    print("set\tid\tlang\tword")
    for r in rows:
        print("\t".join(r))


if __name__ == "__main__":
    main()
