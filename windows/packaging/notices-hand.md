### Parakeet TDT 0.6B v3 (speech recognition model)

- Title: parakeet-tdt-0.6b-v3
- Author: NVIDIA
- Source: https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3
- Licence: Creative Commons Attribution 4.0 International (CC BY 4.0),
  https://creativecommons.org/licenses/by/4.0/
- Changes: exported to ONNX by the sherpa-onnx project (encoder, decoder and joiner, int8).
  Cypher does not modify the model.

The model is not included in this repository or in the release downloads. On first launch the
app downloads it and checks every file against a SHA-256 written into the app.

### Start and stop sounds

The start and stop sounds are original: they are synthesized for Cypher by
`scripts/build_sounds.py` and fall under the MIT licence with the rest of the app.
