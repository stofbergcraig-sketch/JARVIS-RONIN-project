# RONIN offline Workshop and knowledge update

## Start here

Open the dashboard, press **F1** for examples or type **Show the model catalogue**. Search for **aircraft parts**, **car parts**, **everyday objects**, **M6 hex** or a specific name. The preview rotates by dragging or with the arrow keys. Use **Separate** to inspect a model with multiple groups, **Rejoin** to restore it and **Sizes** to browse dimensional variants. Escape returns to the results from the size list.

| Try this | What to expect |
| --- | --- |
| Show off a jet engine and explode it | A 28-part illustrative assembly |
| Show off a car and explode it | A 48-part saloon |
| Show off a V8 and explode it | A 37-part engine |
| Make me a mouse in CAD | A local 3D design you can inspect |
| Now make it in Blender | A Blender project for the selected model, if both native tools are installed |
| Make me a keyboard in Free CAD | A FreeCAD study with separate parts |
| Show off an acoustic guitar | A 13-group reference model |
| Show off a computer | The original CPU walkthrough |
| What does knackered mean? | An informal British expression explained locally |
| Translate slang: ngl ur laptop is dodgy | Plain English. It does not change a saved draft or run a command |
| Give me another word for automobile | Sense-specific alternatives where available |
| Who won the 2024 British Grand Prix? | Follow up with “And 2023?” or “What's your source?” |

### What the numbers mean

The local quiz grew from **3,133 to 16,784 questions**. These include 6,000 vocabulary questions and selected questions from a 15,800-record factual index. Questions, source records and word senses overlap. They should not be added together. The [source notes](OFFLINE-SOURCES.md) explain coverage, credits and dates. Results through 2025 are historical.

The dictionary indexes 146,951 terms. 110,055 have direct synonym links and 6,617 have direct opposites. The additional phrase list covers 2,175 informal expressions and technical terms, with separate rules for plain-English rewrites. A word can have multiple meanings and regional usage changes. Spelling variations, slang and model names are not universally covered.

The catalogue displays **6,133 entries**. Its 836 solid entries include the original components and 300 design families shown once each. Each of those families has 100 supported dimension pairs. The 30,525 recipe geometries include sizes. The 5,297 3D reference models include variants, with 3,328 supporting mesh-group separation. Each source is credited in the picker. A mesh group is a modelling convenience, not necessarily a separable mechanical part. A one-piece reference stays intact.

FreeCAD and Blender are optional. Supported solids can produce a FreeCAD document, OBJ and STEP file. Reference meshes can produce a FreeCAD mesh document and OBJ, without invented volume or STEP solids. Treat all geometry, scale, clearances and part separations as teaching illustrations. Use manufacturer drawings and qualified checks for fabrication or maintenance. Some unsupported objects have vocabulary diagrams instead. The catalogue does not cover every vehicle or part.

## Rebuilding and verification

Source builds require Python 3.11 or later and Git in addition to the Windows prerequisites. The restore script fetches WordNet and only the listed model objects into a local build cache, checks the data and regenerates the two ignored packs. Those downloads are unnecessary at runtime. The factual table is already in the repository. Updating it separately requires the pinned snapshots in the [source notes](OFFLINE-SOURCES.md).

```powershell
python -I -B scripts/restore-offline.py
```

Checks on Windows used temporary profiles and muted audio. The language suite exercised the 16,784 cards, 16,104 alternate questions, 23,692 city lookups and 2,175 informal and technical phrases. The catalogue check rendered 6,133 previews, exercised all three tool routes and compared the separated view for all 4,164 movable entries. A separate geometry test checked 30,525 assembled recipes and 275,149 closed parts.

Native testing used FreeCAD 26.3 and Blender 5.3.1. It covered one size per new family, eight further designs or sizes and ten targeted checks, including single-mesh and multi-group references. The native checks reopened files and validated the animation and geometry. They did not export every possible size. The public installer contains local dictation and text replies. It does not distribute anyone's trained voice, recordings or profile.
