"""Measures how Parakeet TDT 0.6B v3 (int8, sherpa-onnx) picks English or Russian by itself.

Decodes every corpus take once with no language control, serially, and writes results-v1.csv.
Then: thread timing on 10 takes, peak memory, word error rate, and a cheap lever check on the
wrong takes. Run from this folder with `.venv/bin/python -I run.py`.
"""

import csv
import re
import resource
import statistics
import sys
import time
from collections import OrderedDict
from pathlib import Path

import numpy as np
import sherpa_onnx
import soundfile as sf

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import corpus  # noqa: E402

MODEL = HERE.parent / "models" / "sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8"
AUDIO = HERE / "audio"
CSV_OUT = HERE / "results-v1.csv"
THREADS = 4

LATIN = re.compile(r"[A-Za-z]")
CYRILLIC = re.compile(r"[Ѐ-ӿ]")


def recognizer(threads=THREADS, method="greedy_search", blank_penalty=0.0):
    return sherpa_onnx.OfflineRecognizer.from_transducer(
        encoder=str(MODEL / "encoder.int8.onnx"),
        decoder=str(MODEL / "decoder.int8.onnx"),
        joiner=str(MODEL / "joiner.int8.onnx"),
        tokens=str(MODEL / "tokens.txt"),
        model_type="nemo_transducer",
        num_threads=threads,
        decoding_method=method,
        blank_penalty=blank_penalty,
    )


def load(path):
    audio, sr = sf.read(str(path), dtype="float32", always_2d=True)
    assert sr == 16000, sr
    return audio[:, 0]


def decode(rec, samples):
    t = time.perf_counter()
    stream = rec.create_stream()
    stream.accept_waveform(16000, samples)
    rec.decode_stream(stream)
    return stream.result.text.strip(), time.perf_counter() - t


def alphabet(text):
    """Returns (label, majority, latin count, cyrillic count). Majority is en, ru or none."""
    lat, cyr = len(LATIN.findall(text)), len(CYRILLIC.findall(text))
    if lat == 0 and cyr == 0:
        return "empty", "none", 0, 0
    label = "latin" if cyr == 0 else "cyrillic" if lat == 0 else "mixed"
    majority = "en" if lat > cyr else "ru" if cyr > lat else "none"
    return label, majority, lat, cyr


def norm_words(text):
    text = text.lower().replace("ё", "е")
    return re.findall(r"[a-zа-я0-9']+", text)


def edit_distance(a, b):
    prev = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        cur = [i]
        for j, y in enumerate(b, 1):
            cur.append(min(prev[j] + 1, cur[j - 1] + 1, prev[j - 1] + (x != y)))
        prev = cur
    return prev[-1]


def terms_in_latin(text, terms):
    """How many expected English terms appear in Latin letters (case, hyphens, spaces ignored)."""
    flat = re.sub(r"[^a-z0-9]", "", text.lower())
    return sum(1 for t in terms if t.lower() in flat)


def peak_rss_mb():
    # ru_maxrss is in bytes on macOS.
    return resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / 1e6


def main():
    have = corpus.installed_voices()
    all_takes = corpus.takes() + corpus.holdout()
    skipped = sorted({t.voice for t in all_takes if t.voice not in have})
    print(f"voices skipped (not installed): {skipped or 'none'}")
    all_takes = [t for t in all_takes if t.voice in have]

    print(f"synthesizing {len(all_takes)} takes (cached in audio/)")
    paths = [corpus.wav_for(t, AUDIO) for t in all_takes]

    t0 = time.perf_counter()
    rec = recognizer()
    load_s = time.perf_counter() - t0
    print(f"model load {load_s:.2f} s with {THREADS} threads, rss after load {peak_rss_mb():.0f} MB")

    # Warm-up so the first take's time is not the session setup.
    decode(rec, load(paths[0]))

    rows = []
    for i, (take, path) in enumerate(zip(all_takes, paths)):
        samples = load(path)
        dur = len(samples) / 16000
        # The Swift test skips takes of 1600 samples or fewer (0.1 s).
        if len(samples) <= 1600:
            continue
        text, secs = decode(rec, samples)
        label, majority, lat, cyr = alphabet(text)
        rows.append(OrderedDict(
            set=take.set, group=take.group, voice=take.voice, rate=take.rate, words=take.words,
            truth=take.truth, picked=majority, wrong=int(majority != take.truth), alphabet=label,
            latin_letters=lat, cyrillic_letters=cyr,
            terms_expected=len(take.terms), terms_latin=terms_in_latin(text, take.terms) if take.terms else "",
            audio_s=round(dur, 3), decode_s=round(secs, 4), rtf=round(secs / dur, 4),
            source=take.text, output=text, wav=path.name,
        ))
        if (i + 1) % 50 == 0:
            print(f"  {i + 1}/{len(all_takes)}")

    with open(CSV_OUT, "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
        w.writeheader()
        w.writerows(rows)
    print(f"wrote {CSV_OUT.name}, {len(rows)} rows")

    # Wrong picks per set and group.
    print("\nWRONG PICKS (set / group: wrong/total)")
    for s in ["tuning", "holdout"]:
        groups = OrderedDict()
        for r in rows:
            if r["set"] == s:
                groups.setdefault(r["group"], []).append(r)
        for g, rs in groups.items():
            print(f"  {s:8} {g}: {sum(r['wrong'] for r in rs)}/{len(rs)}")
        long = [r for r in rows if r["set"] == s and r["words"] >= 4]
        print(f"  {s:8} 4+ words: {sum(r['wrong'] for r in long)}/{len(long)} wrong")

    print("\nWRONG TAKES")
    for r in rows:
        if r["wrong"]:
            print(f"  [{r['set']}] [{r['group']}] [{r['voice']}] \"{r['source']}\" => {r['picked']}: {r['output']}")

    print("\nRUSSIAN WITH ENGLISH TERMS (terms in Latin / expected)")
    for r in rows:
        if r["terms_expected"]:
            print(f"  {r['terms_latin']}/{r['terms_expected']}  {r['output']}")
    mixed = [r for r in rows if r["terms_expected"]]
    print(f"  total {sum(r['terms_latin'] for r in mixed)}/{sum(r['terms_expected'] for r in mixed)} terms in Latin")

    print("\nWER (case and punctuation ignored, all sentence takes of the group, both sets)")
    for label, groups in [("english", [corpus.G_EN, corpus.G_EN_ACC]), ("russian", [corpus.G_RU, corpus.G_RU_OTHER])]:
        for g in groups:
            rs = [r for r in rows if r["group"] == g]
            errs = sum(edit_distance(norm_words(r["source"]), norm_words(r["output"])) for r in rs)
            n = sum(len(norm_words(r["source"])) for r in rs)
            print(f"  {label} / {g}: {100 * errs / n:.1f}% over {n} words")
        rs = [r for r in rows if r["group"] in groups]
        errs = sum(edit_distance(norm_words(r["source"]), norm_words(r["output"])) for r in rs)
        n = sum(len(norm_words(r["source"])) for r in rs)
        print(f"  {label} ALL: {100 * errs / n:.1f}% over {n} words")

    print(f"\nPEAK RSS after the main decode loop (one recognizer): {peak_rss_mb():.0f} MB")
    rtfs = [r["rtf"] for r in rows]
    print(f"\nRTF {THREADS} threads, all takes: median {statistics.median(rtfs):.3f}, max {max(rtfs):.3f}")

    # Thread timing on a fixed 10-take subset (every 40th take), best of 2 per take.
    subset = [load(AUDIO / rows[i]["wav"]) for i in range(0, len(rows), max(1, len(rows) // 10))][:10]
    audio_total = sum(len(s) for s in subset) / 16000
    print(f"\nTHREADS (10 takes, {audio_total:.1f} s audio)")
    del rec
    for n in [1, 2, 4]:
        t0 = time.perf_counter()
        r = recognizer(threads=n)
        lt = time.perf_counter() - t0
        decode(r, subset[0])
        total = 0.0
        for s in subset:
            total += min(decode(r, s)[1] for _ in range(2))
        print(f"  {n} threads: load {lt:.2f} s, decode {total:.2f} s, RTF {total / audio_total:.3f}")
        del r

    # Cheap levers, on the wrong takes only.
    wrong = [r for r in rows if r["wrong"]]
    if wrong:
        print(f"\nLEVERS on {len(wrong)} wrong takes (number still wrong)")
        for name, kw in [("blank_penalty 1.0", dict(blank_penalty=1.0)),
                         ("blank_penalty 2.0", dict(blank_penalty=2.0)),
                         ("modified_beam_search 4", dict(method="modified_beam_search"))]:
            r = recognizer(**kw)
            still = 0
            for row in wrong:
                text, _ = decode(r, load(AUDIO / row["wav"]))
                still += int(alphabet(text)[1] != row["truth"])
            print(f"  {name}: {still}/{len(wrong)}")
            del r

    print(f"\nPEAK RSS {peak_rss_mb():.0f} MB")


if __name__ == "__main__":
    main()
