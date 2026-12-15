#!/usr/bin/env python3
"""Builds Cypher's two key sounds, start.wav (key down) and stop.wav (release).

Both are synthesized here from a sine and filtered noise; nothing is sampled. Each is one short
blip: a damped tone that glides 3% down onto its pitch, plus a faint contact transient. The stop
sits a little lower than the start (540 Hz against 620 Hz), so the pair reads as open and close.

Needs only numpy. Run from anywhere:
    python3 scripts/build_sounds.py [output folder]
The output folder defaults to src/Cypher.Win/Assets. The result is the same file, byte for byte,
on every run: the noise uses a fixed seed and the loudness targets are fixed numbers.
"""
import math
import sys
import wave
from pathlib import Path

import numpy as np

SR = 48000  # 48 kHz, mono, 16-bit PCM
LENGTH_MS = 45
PEAK_CEILING_DB = -3.0
FADE_MS = 6.0

# name: (pitch Hz, decay ms, transient gain, noise seed)
SOUNDS = {
    "start": (620, 6.5, 0.11, 51),
    "stop": (540, 6.5, 0.11, 51),
}

# Loudness each sound is set to, as A-weighted total energy in dB (see `a_weighted_level`).
# These are the levels of the reference pair the sounds were matched to by ear during design,
# kept as numbers so the build needs no other file. The stop is about 1 dB softer.
TARGET_A_DB = {
    "start": -43.5621241066292,
    "stop": -44.53777519952573,
}


def t_axis(ms):
    return np.arange(int(SR * ms / 1000)) / SR


def biquad(x, kind, f0, q=0.707):
    """Causal RBJ biquad. Causal on purpose: no pre-ringing, so nothing sounds before the key press."""
    w0 = 2 * math.pi * f0 / SR
    alpha = math.sin(w0) / (2 * q)
    c = math.cos(w0)
    if kind == "lp":
        b = [(1 - c) / 2, 1 - c, (1 - c) / 2]
    elif kind == "hp":
        b = [(1 + c) / 2, -(1 + c), (1 + c) / 2]
    else:  # band pass, 0 dB peak
        b = [alpha, 0.0, -alpha]
    a0, a1, a2 = 1 + alpha, -2 * c, 1 - alpha
    b0, b1, b2 = (v / a0 for v in b)
    a1, a2 = a1 / a0, a2 / a0
    y = np.zeros(len(x))
    x1 = x2 = y1 = y2 = 0.0
    for i, xi in enumerate(x):
        yi = b0 * xi + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2
        x2, x1, y2, y1 = x1, xi, y1, yi
        y[i] = yi
    return y


def mode(ms, f_start, f_end, tau_ms, glide_ms=10.0):
    """One damped resonance. The pitch glides from f_start to f_end, which is what makes a
    struck object sound solid instead of like a test tone."""
    t = t_axis(ms)
    f = f_end + (f_start - f_end) * np.exp(-t / (glide_ms / 1000))
    phase = 2 * math.pi * np.cumsum(f) / SR
    return np.sin(phase) * np.exp(-t / (tau_ms / 1000))


def burst(ms, lo, hi, tau_ms, seed, attack_ms=0.15):
    """A short band-limited noise burst: the contact transient."""
    rng = np.random.default_rng(seed)
    t = t_axis(ms)
    x = rng.standard_normal(len(t))
    centre = math.sqrt(lo * hi)
    q = centre / (hi - lo)
    x = biquad(biquad(x, "bp", centre, q), "bp", centre, q)
    x /= np.max(np.abs(x)) + 1e-12
    n = max(1, int(SR * attack_ms / 1000))
    env = np.exp(-t / (tau_ms / 1000))
    env[:n] *= np.arange(n) / n
    return x * env


def mix(ms, *parts):
    """Sums (gain, signal, offset_ms) parts into one buffer."""
    out = np.zeros(int(SR * ms / 1000))
    for gain, sig, offset_ms in parts:
        o = int(SR * offset_ms / 1000)
        n = min(len(sig), len(out) - o)
        out[o:o + n] += gain * sig[:n]
    return out


def blip(freq, tau_ms, burst_gain, seed):
    return mix(LENGTH_MS,
               (1.00, mode(LENGTH_MS, freq * 1.03, freq, tau_ms, glide_ms=3), 0),
               (burst_gain, burst(8, 1500, 3500, 1.0, seed=seed), 0))


def a_weighted_level(x):
    """A-weighted total energy in dB. Total energy, not a mean, because the ear sums a sound
    this short as one event, so file length must not change the number."""
    n = 1 << 16
    spec = np.fft.rfft(x, n)
    f = np.fft.rfftfreq(n, 1 / SR)
    f2 = f ** 2
    ra = (12194 ** 2 * f2 ** 2) / ((f2 + 20.6 ** 2) * np.sqrt((f2 + 107.7 ** 2) * (f2 + 737.9 ** 2)) * (f2 + 12194 ** 2) + 1e-30)
    ra *= 10 ** (2.0 / 20)
    energy = np.sum(np.abs(spec * ra) ** 2) / n / SR
    return 10 * math.log10(energy + 1e-30)


def finish(x, target_a_db):
    """Cleans the edges and sets the loudness."""
    x = biquad(x, "hp", 70)          # removes DC and rumble no laptop speaker can play
    x = biquad(x, "lp", 7500)        # keeps the top soft, nothing harsh above 6 kHz
    n = int(SR * FADE_MS / 1000)
    x[-n:] *= 0.5 + 0.5 * np.cos(math.pi * np.arange(n) / n)
    x[-1] = 0.0
    x = x * 10 ** ((target_a_db - a_weighted_level(x)) / 20)
    ceiling = 10 ** (PEAK_CEILING_DB / 20)
    peak = np.max(np.abs(x))
    if peak > ceiling:               # never clip
        x = x * ceiling / peak
    return x


def write_wav(path, x):
    pcm = np.clip(np.round(x * 32767), -32768, 32767).astype("<i2")
    with wave.open(str(path), "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main():
    default = Path(__file__).resolve().parent.parent / "src" / "Cypher.Win" / "Assets"
    out = Path(sys.argv[1]) if len(sys.argv) > 1 else default
    out.mkdir(parents=True, exist_ok=True)
    for name, (freq, tau, burst_gain, seed) in SOUNDS.items():
        path = out / f"{name}.wav"
        write_wav(path, finish(blip(freq, tau, burst_gain, seed), TARGET_A_DB[name]))
        print(f"wrote {path}")


if __name__ == "__main__":
    main()
