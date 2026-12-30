# RONIN software and data credits

These credits describe the project and its optional dependencies. No personal speech files, installer or external runtime binaries are in the source archive.

## Dependencies and data

- The scene uses [Three.js r187](https://github.com/mrdoob/three.js/tree/r187) and [d3-hierarchy 3.1.2](https://github.com/d3/d3-hierarchy/tree/v3.1.2). Their MIT and ISC terms are in Three.txt and Hierarchy.txt. The lesson geometry is illustrative. RONIN does not include manufacturer CAD files.
- See ATLAS.md, Sources.txt and UNICODE-LICENSE.txt for Natural Earth, GeoNames, OurAirports, CLDR, modifications and mapping credits. Weather, public websites and catalogs are separate, on-request sources. A live web image remains the property of its publisher.
- The WebView2 SDK files and ScottPlot 4.1.71 keep their licences beside RONIN.exe. [NAudio 1.10](https://github.com/naudio/NAudio/tree/v1.10.0) uses the Microsoft Public License for this release.
- [whisper.cpp 1.8.2](https://github.com/ggml-org/whisper.cpp/releases/tag/v1.8.2) with [Whisper](https://github.com/openai/whisper), the base and small.en quantisations, [Silero VAD 5.1.2](https://github.com/snakers4/silero-vad/tree/v5.1.2) and [SDL 2.28.5](https://github.com/libsdl-org/SDL/tree/release-2.28.5) support local recognition. See the individual notices.

## Offline questions

English questions and accepted answers come from [Open Quiz Bank 1.0.1](https://github.com/tamino-martinius/node-open-quiz-bank). The data is CC0 1.0. The local build filters and normalises the English entries. The import script and archive digest are in scripts/compile-trivia.py.

## Offline interruption recognition

- [sherpa-onnx 1.12.23](https://github.com/k2-fsa/sherpa-onnx/tree/v1.12.23), Apache-2.0. See Sherpa-ONNX.txt. This CPU recogniser ships with its own [ONNX Runtime 1.23.2](https://github.com/microsoft/onnxruntime/tree/v1.23.2) from Microsoft. See Cut-In-Runtime.txt and Cut-In-Notices.txt.
- [English Zipformer GigaSpeech, 2023-12-12](https://huggingface.co/k2-fsa/sherpa-onnx-zipformer-gigaspeech-2023-12-12/tree/747909e3f40846af7c487eb4ea7c9954e4979da1), k2-fsa contributors, Apache-2.0 (Sherpa-ONNX.txt). Supplied int8 encoder and joiner, decoder and tokens renamed only. Used for short, uncertain speech controls on the same local engine.
- [NVIDIA NeMo English Conformer CTC Small](https://huggingface.co/nvidia/stt_en_conformer_ctc_small) by NVIDIA, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The [ONNX conversion and int8 quantisation](https://huggingface.co/csukuangfj/sherpa-onnx-nemo-ctc-en-conformer-small/tree/808a1d9d688b060b008b4fb50817e0b1cb51e572) come from csukuangfj and the sherpa-onnx project. RONIN renames the supplied model and token files for packaging and leaves their contents unchanged.
- The small local Stop check uses numeric coefficients learned from a subset of Pete Warden’s [Speech Commands v0.02](https://www.tensorflow.org/datasets/catalog/speech_commands), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). RONIN filters, augments and transforms public examples for learning and quantises its own coefficients. The source recordings are not packaged. The separate developer exercise also uses synthetic examples generated in memory from eSpeak NG 1.52.0.1 during development. These examples and the development tools are excluded from the application. The checked-in weights serve as additional evidence for whole-word recognition.

## Separate integrations

FreeCAD, Blender, Node.js, Bergamot, Applio, Ollama, local chat models and Nous Hermes Agent retain their own terms. Their installers and general model weights are separate. Only the private owner build includes the personal HERMES checkpoint, feature index and six converted clips. Keep that package private. No cloud speech service is used.

The optional developer pronunciation checks use a separately installed [FFmpeg](https://ffmpeg.org/legal.html) with [Flite](https://github.com/festvox/flite/blob/master/COPYING). These tools, their voices and the generated test recordings are excluded from the review package.
