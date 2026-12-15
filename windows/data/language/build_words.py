"""Builds the shipped word lists for the real-word check from permissively licensed Hunspell
dictionaries (wooorm/dictionaries, pinned to one commit).

Run:  python3 -I build_words.py <download-cache-dir> <output-dir>
The cache folder receives the downloaded .aff/.dic/license files; the output folder receives one
<code>.words.gz per language.

Format (read by src/Cypher.Logic/Language/WordList.cs), gzip of:
  "CYWL", version byte 1, word count (int32 little endian), block size byte (16),
  then the words sorted by their UTF-8 bytes, front coded in blocks: the first word of a block is
  <length byte><bytes>, every other word <bytes shared with the previous word><suffix length><suffix>.
The app keeps the decompressed bytes as they are and binary searches the block heads, so a list of
1.4 million Russian forms costs its compressed-in-memory size instead of a HashSet of strings.

Why expand the affixes here instead of shipping .aff/.dic: the app then needs no Hunspell engine,
only a sorted list, and the expanded list can be stored compactly and searched without parsing.
Compounding rules (Dutch, the English "ordinal number" rules) are not expanded: a word list cannot
hold every compound, so Dutch compounds read as unknown words (measured in the report).
"""
import gzip
import os
import re
import sys
import urllib.request

COMMIT = "8cfea406b505e4d7df52d5a19bce525df98c54ab"  # wooorm/dictionaries main, 2024-09-09
BASE = f"https://raw.githubusercontent.com/wooorm/dictionaries/{COMMIT}/dictionaries"

# Language code -> wooorm folders whose forms are merged. The Mac's "en" checker is American
# (measured: "colour" fails, "color" passes); British forms are added anyway because a British
# spelling is still English and should not count against the English decode.
# Lithuanian (BSD-3-Clause) is left out: its negation prefixes cross every suffix and the expansion
# is 36 million forms, 91 MB compressed (measured 2026-12-04).
SOURCES = {
    "en": ["en", "en-GB"],
    "ru": ["ru"],
    "nl": ["nl"],
}
BLOCK = 16


def fetch(cache, folder, name):
    path = os.path.join(cache, folder, name)
    if not os.path.exists(path):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        urllib.request.urlretrieve(f"{BASE}/{folder}/{name}", path)
    return path


def split_flags(text, mode):
    if mode == "long":
        return [text[i:i + 2] for i in range(0, len(text), 2)]
    if mode == "num":
        return [f for f in text.split(",") if f]
    return list(text)


def parse_aff(path):
    mode = "char"
    special = {}
    affixes = {}  # flag -> (kind, cross, [(strip, add, regex)])
    lines = open(path, encoding="utf-8").read().splitlines()
    i = 0
    while i < len(lines):
        parts = lines[i].split()
        i += 1
        if not parts:
            continue
        if parts[0] == "FLAG":
            mode = parts[1]
        elif parts[0] in ("NEEDAFFIX", "ONLYINCOMPOUND", "FORBIDDENWORD", "KEEPCASE", "CIRCUMFIX", "NOSUGGEST"):
            special[parts[0]] = parts[1]
        elif parts[0] in ("SFX", "PFX") and len(parts) >= 4 and parts[2] in ("Y", "N"):
            kind, flag, cross, count = parts[0], parts[1], parts[2] == "Y", int(parts[3])
            rules = []
            for _ in range(count):
                p = lines[i].split()
                i += 1
                strip = "" if p[2] == "0" else p[2]
                add = "" if p[3] == "0" else p[3].split("/")[0]
                cond = p[4] if len(p) > 4 else "."
                rx = re.compile(("^" + cond) if kind == "PFX" else (cond + "$"))
                rules.append((strip, add, rx))
            affixes[flag] = (kind, cross, rules)
    return mode, special, affixes


def apply(word, kind, rules):
    out = []
    for strip, add, rx in rules:
        if not rx.search(word):
            continue
        if kind == "SFX":
            if strip and not word.endswith(strip):
                continue
            out.append(word[:len(word) - len(strip)] + add)
        else:
            if strip and not word.startswith(strip):
                continue
            out.append(add + word[len(strip):])
    return out


def expand(cache, folder):
    mode, special, affixes = parse_aff(fetch(cache, folder, "index.aff"))
    skip = {special.get(k) for k in ("NEEDAFFIX", "ONLYINCOMPOUND", "FORBIDDENWORD")} - {None}
    forms = set()
    lines = open(fetch(cache, folder, "index.dic"), encoding="utf-8").read().splitlines()[1:]
    for line in lines:
        entry = line.split("\t")[0].strip()
        if not entry:
            continue
        # A slash escaped as "\/" belongs to the word; the first plain slash starts the flags.
        m = re.match(r"^((?:\\/|[^/])+)(?:/(\S*))?", entry)
        word = m.group(1).replace("\\/", "/")
        flags = split_flags(m.group(2) or "", mode)
        if skip.intersection(flags):
            continue
        forms.add(word)
        sfx = [affixes[f] for f in flags if f in affixes and affixes[f][0] == "SFX"]
        pfx = [affixes[f] for f in flags if f in affixes and affixes[f][0] == "PFX"]
        suffixed = []
        for kind, cross, rules in sfx:
            for w in apply(word, kind, rules):
                forms.add(w)
                if cross:
                    suffixed.append(w)
        for kind, cross, rules in pfx:
            forms.update(apply(word, kind, rules))
            if cross:
                for w in suffixed:
                    forms.update(apply(w, kind, rules))
    return forms


def letters_only(word):
    # The app's check only ever sees letter runs (LanguageChoice.Words), so entries with digits,
    # dots, hyphens or spaces can never match and are dropped to save space.
    return all(ch.isalpha() or ch in "̀ͯ" for ch in word) and len(word) > 0


def normalize(word):
    """Stored form: lower case when the dictionary has it in lower case; names keep their capital.
    "ё" is folded to "е" because the speech model and most Russian text write "е" for both and
    the Mac checker accepts either (measured). The Dutch dictionary stores "ij" as the ligature "ĳ"
    and converts with OCONV; the expanded list applies that conversion."""
    return word.replace("ё", "е").replace("Ё", "Е").replace("ĳ", "ij").replace("Ĳ", "IJ")


def build(cache, out, code, folders):
    forms = set()
    for folder in folders:
        fetch(cache, folder, "license")
        forms |= expand(cache, folder)
    kept = sorted({normalize(w) for w in forms if letters_only(w)}, key=lambda w: w.encode("utf-8"))
    # Lower-case entries are matched in any case; capitalised ones only when the input starts
    # with a capital, as on the Mac ("London" passes, "london" does not). An entry whose lower
    # case form is also present is redundant.
    lower = {w for w in kept if w == w.lower()}
    kept = [w for w in kept if w == w.lower() or w.lower() not in lower]
    encoded = [w.encode("utf-8") for w in kept]
    encoded = [b for b in encoded if len(b) < 256]
    data = encode(encoded)
    path = os.path.join(out, f"{code}.words.gz")
    # mtime=0 keeps the output byte-identical across runs.
    with open(path, "wb") as f:
        with gzip.GzipFile(fileobj=f, mode="wb", compresslevel=9, mtime=0) as g:
            g.write(data)
    print(f"{code}: {len(encoded)} forms, {len(data) / 1e6:.1f} MB front coded, {os.path.getsize(path) / 1e6:.2f} MB gz")


def encode(words):
    out = bytearray(b"CYWL\x01" + len(words).to_bytes(4, "little") + bytes([BLOCK]))
    prev = b""
    for i, w in enumerate(words):
        if i % BLOCK == 0:
            out += bytes([len(w)]) + w
        else:
            shared = 0
            while shared < min(len(w), len(prev)) and w[shared] == prev[shared]:
                shared += 1
            out += bytes([shared, len(w) - shared]) + w[shared:]
        prev = w
    return bytes(out)


def decode(data):
    """The inverse of encode, for compare.py and checks."""
    assert data[:5] == b"CYWL\x01"
    count, block = int.from_bytes(data[5:9], "little"), data[9]
    words, pos, prev = [], 10, b""
    for i in range(count):
        if i % block == 0:
            n = data[pos]
            w = data[pos + 1:pos + 1 + n]
            pos += 1 + n
        else:
            shared, n = data[pos], data[pos + 1]
            w = prev[:shared] + data[pos + 2:pos + 2 + n]
            pos += 2 + n
        words.append(w.decode("utf-8"))
        prev = w
    return words


def main():
    cache, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    for code, folders in SOURCES.items():
        build(cache, out, code, folders)


if __name__ == "__main__":
    main()
