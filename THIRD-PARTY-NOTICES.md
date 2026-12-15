# Third-party notices

Cypher is MIT licensed (see [LICENSE](LICENSE)). Each app is built on open source software and an
open speech model, and their licenses apply to those parts. The full notices, with versions and
license texts, sit next to each app's source:

- Mac: [mac/THIRD-PARTY-NOTICES.md](mac/THIRD-PARTY-NOTICES.md)
- Windows: [windows/THIRD-PARTY-NOTICES.md](windows/THIRD-PARTY-NOTICES.md)

The main parts:

| Part | Used in | License | Link |
|---|---|---|---|
| Parakeet TDT 0.6B v3 speech model (NVIDIA) | Mac, Windows (downloaded on first launch, not in this repository) | CC BY 4.0 | https://huggingface.co/nvidia/parakeet-tdt-0.6b-v3 |
| Parakeet TDT-CTC 110M model (NVIDIA), for the dictionary | Mac (downloaded when needed) | CC BY 4.0 | https://huggingface.co/nvidia/parakeet-tdt_ctc-110m |
| FluidAudio (FluidInference) | Mac | Apache 2.0 | https://github.com/FluidInference/FluidAudio |
| ONNX Runtime (Microsoft) | Windows | MIT | https://github.com/microsoft/onnxruntime |
| NAudio (Mark Heath) | Windows | MIT | https://github.com/naudio/NAudio |
| Velopack | Windows installer | MIT | https://github.com/velopack/velopack |
| .NET runtime, WPF, Windows Forms (Microsoft) | Windows | MIT | https://github.com/dotnet/runtime |
| Microsoft Visual C++ runtime | Windows | Microsoft redistribution terms | https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files |
| Word lists for language choice (SCOWL, OpenTaal, Common Voice and others) | Windows | See the Windows notices | [windows/src/Cypher.Logic/Language/THIRD-PARTY-NOTICES](windows/src/Cypher.Logic/Language/THIRD-PARTY-NOTICES) |
