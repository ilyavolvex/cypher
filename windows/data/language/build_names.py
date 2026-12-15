"""Experiment, not shipped: name lists for the name check from the Common Voice sentences (CC0 1.0).
Measured 2026-12-04 on the 200-dictation test set it agreed more with the Mac's NLTagger in
English (83 vs 78 of 100) but marked common words as names ("Grace", "Max", "Doctor") and lost
8 points against the intended answers, so the app uses the Hunspell rule in NameTagger.cs alone.

Run:  python3 -I build_names.py <download-cache-dir> <output-dir> <lang> [<lang> ...]
Writes <lang>.names.gz in the word list format of build_words.py.

A word goes in when, in the middle of a sentence (not first, not after . ! ? or a quote), it is
written with a capital in most of its occurrences: that is how writers mark names of people,
places and organisations, and it settles words that are both a name and a common word by how
they are actually used ("Peter" is a name, "Will" mostly is not). Run build_cv_words.py first or
let this script download the same pinned files.
"""
import collections
import gzip
import os
import sys
import unicodedata

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_words import encode  # noqa: E402
from build_cv_words import FOLDER, files  # noqa: E402

MIN_MIDDLE = 3      # mid-sentence occurrences needed to judge a word at all
MIN_CAPITAL = 0.6   # share of them written with a capital
SENTENCE_BREAKS = set(".!?…\"«»“”„")


def tokens(line):
    """(word, starts_sentence) pairs; a word starts a sentence at the line start or after . ! ?"""
    run, start, out = [], True, []
    for ch in line:
        if unicodedata.category(ch)[0] in "LM":
            run.append(ch)
            continue
        if run:
            out.append(("".join(run), start))
            run, start = [], False
        if ch in SENTENCE_BREAKS:
            start = True
    if run:
        out.append(("".join(run), start))
    return out


def build(cache, out, code):
    middle = collections.Counter()
    capital = collections.Counter()
    form = collections.defaultdict(collections.Counter)
    for path in files(cache, FOLDER.get(code, code)):
        for line in open(path, encoding="utf-8", errors="replace"):
            for w, start in tokens(unicodedata.normalize("NFC", line)):
                if start:
                    continue
                w = w.replace("ё", "е").replace("Ё", "Е")
                key = w.lower()
                middle[key] += 1
                # Capitalised, not all capitals: "NASA" is an abbreviation, not evidence of a name.
                if w[0].isupper() and not (len(w) > 1 and w.isupper()):
                    capital[key] += 1
                    form[key][w] += 1
    names = sorted(form[k].most_common(1)[0][0].encode("utf-8") for k, n in middle.items()
                   if n >= MIN_MIDDLE and capital[k] / n >= MIN_CAPITAL)
    names = [n for n in names if len(n) < 256]
    data = encode(names)
    path = os.path.join(out, f"{code}.names.gz")
    with open(path, "wb") as f:
        with gzip.GzipFile(fileobj=f, mode="wb", compresslevel=9, mtime=0) as g:
            g.write(data)
    print(f"{code}: {len(names)} names, {os.path.getsize(path) / 1e6:.2f} MB gz")


def main():
    cache, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    for code in sys.argv[3:]:
        build(cache, out, code)


if __name__ == "__main__":
    main()
