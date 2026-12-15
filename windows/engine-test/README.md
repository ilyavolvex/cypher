# Engine test: does Parakeet v3 pick English or Russian by itself?

Parakeet TDT 0.6B v3 int8 through sherpa-onnx (Python), greedy search, no language control,
on the Mac app's spoken corpus (`dictation-own/Tests/EngineTests/LanguageCorpus.swift`,
tuning set plus held-out set, audio made with `say` at 16 kHz).

Setup once:

```
python3 -m venv .venv && .venv/bin/pip install sherpa-onnx numpy soundfile
```

Run (from this folder; needs `../models/sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8/`):

```
.venv/bin/python -I run.py | tee run-v1.log
```

Output: `results-v1.csv` (one row per take), summary on stdout. Synthesized audio is cached in
`audio/` and can be deleted at any time.
