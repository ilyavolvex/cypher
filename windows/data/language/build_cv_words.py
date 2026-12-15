"""Builds word lists for languages without a permissively licensed Hunspell dictionary, from the
Common Voice sentence collection (CC0 1.0, common-voice/common-voice server/data, pinned commit).

Run:  python3 -I build_cv_words.py <download-cache-dir> <output-dir> <lang> [<lang> ...]
Writes <lang>.words.gz in the same format as build_words.py.

These are surface forms seen in real sentences, so inflected forms are covered as far as the
corpus uses them. Forms seen once are dropped (typos and one-off names), then the most frequent
MAX_FORMS are kept. A form seen in lower case is stored in lower case and matches in any case;
a form only ever seen with a capital (German nouns, names) is stored capitalised and matches only
with a capital, as the Mac checker does.
"""
import collections
import gzip
import json
import os
import sys
import unicodedata
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from build_words import encode  # noqa: E402

COMMIT = "bc5d2c4cc31f2fd853f7ef0026581fe50c67779b"  # common-voice main, 2025-03-13
REPO = "common-voice/common-voice"
MAX_FORMS = 400_000
# Common Voice folder names that differ from the engine's language code.
FOLDER = {"sv": "sv-SE"}


def words(text):
    # Same as LanguageChoice.Words: runs of Unicode letters and marks.
    out, run = [], []
    for ch in text:
        if unicodedata.category(ch)[0] in "LM":
            run.append(ch)
        elif run:
            out.append("".join(run))
            run = []
    if run:
        out.append("".join(run))
    return out


def files(cache, folder):
    tree_path = os.path.join(cache, "cv-tree.json")
    if not os.path.exists(tree_path):
        api = f"https://api.github.com/repos/{REPO}/git/trees/{COMMIT}?recursive=1"
        urllib.request.urlretrieve(api, tree_path)
    tree = json.load(open(tree_path))["tree"]
    prefix = f"server/data/{folder}/"
    for item in tree:
        if item["type"] == "blob" and item["path"].startswith(prefix) and item["path"].endswith(".txt"):
            local = os.path.join(cache, "cv", item["path"])
            if not os.path.exists(local):
                os.makedirs(os.path.dirname(local), exist_ok=True)
                urllib.request.urlretrieve(f"https://raw.githubusercontent.com/{REPO}/{COMMIT}/{item['path']}", local)
            yield local


def build(cache, out, code):
    total = collections.Counter()
    lower_seen = collections.Counter()
    casing = collections.defaultdict(collections.Counter)
    for path in files(cache, FOLDER.get(code, code)):
        for line in open(path, encoding="utf-8", errors="replace"):
            for w in words(unicodedata.normalize("NFC", line)):
                key = w.lower().replace("ё", "е")
                total[key] += 1
                if w == w.lower():
                    lower_seen[key] += 1
                else:
                    casing[key][w.replace("ё", "е").replace("Ё", "Е")] += 1
    kept = [k for k, n in total.most_common(MAX_FORMS) if n >= 2]
    forms = set()
    for k in kept:
        if lower_seen[k]:
            forms.add(k)
        else:
            # All capital spellings are kept as their capitalised form ("NASA" stays, matched exactly).
            forms.add(casing[k].most_common(1)[0][0])
    encoded = sorted((w.encode("utf-8") for w in forms if len(w.encode("utf-8")) < 256))
    data = encode(encoded)
    path = os.path.join(out, f"{code}.words.gz")
    with open(path, "wb") as f:
        with gzip.GzipFile(fileobj=f, mode="wb", compresslevel=9, mtime=0) as g:
            g.write(data)
    print(f"{code}: {len(encoded)} forms from {sum(total.values())} tokens, "
          f"{len(data) / 1e6:.1f} MB front coded, {os.path.getsize(path) / 1e6:.2f} MB gz")


def main():
    cache, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    for code in sys.argv[3:]:
        build(cache, out, code)


if __name__ == "__main__":
    main()
