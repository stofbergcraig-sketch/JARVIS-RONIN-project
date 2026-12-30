# R.O.N.I.N. · Windows Community Preview

**A local desktop assistant with a 3D workshop, an interactive globe and a calendar.** Ask a question, dictate a draft, or take a mechanical assembly apart on screen. The dashboard, mini-player and floating orb share the same conversation.

[**Download the Windows 11 x64 web installer**](https://github.com/stofbergcraig-sketch/JARVIS-RONIN-project/raw/refs/heads/main/downloads/RONIN-Community-Web-Setup.exe) · [SHA-256](downloads/SHA256SUMS.txt) · [Build it yourself](DEVELOPMENT.md) · [Setup help](installer/community/START.txt)

![The desktop dashboard with the gold orb](docs/images/ronin-desktop.png)

## Install

1. Download **RONIN-Community-Web-Setup.exe** (49.6 MB). This preview is unsigned. Compare the output of `Get-FileHash .\RONIN-Community-Web-Setup.exe` with the linked checksum. Keep Windows protections on.
2. Run setup on an updated Windows 11 x64 PC. It needs .NET Framework 4.8.1 and the Windows SQLite component. It downloads **372 MB** of verified recognition models from Hugging Face, even if you deselect the optional components.
3. Keep **Microsoft components** and **Ollama and Qwen** selected for 3D scenes, dictation and local AI chat. Allow 12 GB of free disk space for AI setup. A new Ollama installation and Qwen 3.5 4B can download about 6.5 GB. Microsoft may ask for permission. Existing supported components are reused.
4. Choose **FreeCAD** and **Blender** for native engineering files, or **Node.js** to enable Local Link. These tools need additional disk space. Installation does not pair a phone.
5. Open **RONIN Community** from Start, expand the mini-player and type **What’s 15% of £250?** You should see **£37.50**. Press **F1** for the feature guide.

### What runs locally

- **Without a chat model** you can do arithmetic, quiz yourself, manage local reminders and explore built-in assemblies.
- **With [Ollama](https://docs.ollama.com/windows)** you can ask free-form questions. Setup checks for [Qwen 3.5 4B](https://ollama.com/library/qwen3.5:4b) at `127.0.0.1:11434`. Open Ollama from Start if the service is stopped. Full model loading is a separate test from downloading it.
- **Keep at least 4 GB of RAM available.** Cold Qwen requests check for 4,300 MiB of available system memory and 3,600 MiB of free video memory on GPU. CPU startup can require 7,200 MiB of available system memory.
- **Voice input and output differ.** The installer includes local English dictation and a multilingual recognition model. Start muted, enable the microphone deliberately, then review your draft before sending. This edition replies in text. The owner’s trained voice, recordings, private replies and personal data are excluded. Screenshots show the personal edition.
- **Online features** including weather, live travel and web research need a connection. Confirm the destination before sharing data.

## Dream Mode

Keep the dashboard visible on display 1 with **Settings → Dream & startup → After 5 idle minutes on this PC** enabled. RONIN waits until the computer has been idle for five minutes and there is no active turn, open draft or blocking task. You can also say **Start Dream Mode**.

Celestial and Deep Space feature an animated eclipse, flowing starlight and the current orb. Minimalist keeps a quieter clock. To return, move the mouse continuously for more than two seconds, click or press Esc. This display mode does not lock your computer.

![Celestial Dream Mode with an illuminated planetary horizon and orbital trails](docs/images/ronin-dream.png)

## Explore the offline Workshop

Type **Show the model catalogue** and search for **aircraft parts**, **car parts** or **everyday objects**. Drag to rotate, choose **Separate** to see the groups and **Rejoin** to put them back together. Try **Show off a jet engine and explode it**, then **Make it in Blender** if you have the native tools installed.

![Jet engine separated into 28 parts in the RONIN catalogue](docs/images/ronin-jet-engine.png)

The catalogue includes 836 solid designs and 5,297 reference models. Of those 6,133 entries, 4,164 have separate parts or groups. The offline quiz now has **16,784 questions**. You can also ask for definitions, synonyms and plain-English explanations of slang.

[Workshop examples and test results](docs/OFFLINE-UPDATE.md) · [Data sources and credits](docs/OFFLINE-SOURCES.md)

## Controls

| Control | Action |
|---|---|
| F1 | See features and example commands |
| Ctrl+, | Find a setting |
| Ctrl+K | Search commands and insert an unsent example |
| Ctrl+G | Open the orb gallery |
| F8 | Talk using the current voice controls |
| Ctrl+M | Toggle microphone and reply sound together |
| Ctrl+Shift+M | Switch mini-player and dashboard |
| Ctrl+plus / Ctrl+minus | Resize the floating orb in Minimalist mode |
| X | Exit the application |

All eight dashboard panels start collapsed. Expand **PC controls** to pin up to 15 shortcuts. **Quick commands** also links to Personal tools and the guided checks. A review score changes only when the tester explicitly grades it.

## Things to try

| Say or type | What to check |
|---|---|
| What is Muay Thai? | An answer from the offline knowledge bank |
| Quiz me on thermodynamics | Ask for a hint, repeat the question or move to the next one |
| What did I ask three messages ago? | Recall up to five recent eligible exchanges in local chat, including calculations |
| What’s tomorrow morning looking like? | Calendar entries and the same local times in the briefing |
| Show off a mechanical pen | Eleven separate parts, orbit controls and a separation slider |
| Take me to Brazil | The globe centres on Brazil. Try London to Tokyo next. |
| Compare these four files | Drop four files on the orb first. Visual questions need a compatible local model. |
| Clear both attachments | With two attached, removes the references and leaves the originals alone |
| Recommend a film | A recommendation and a reviewed route to Letterboxd |
| Mission control | Active work and the controls to stop it |

![Exploded mechanical pen in the Workshop with individual parts and a separation slider](docs/images/ronin-workshop.png)

## About this project

I wanted a desktop assistant that felt a little like JARVIS. I spent just over a month building it with Codex, writing most of the prompts myself and using Qwen to refine some of them. Later I split the work across teams of agents for development and testing. I’d love people to try it and personalise it. [My original project note](https://github.com/stofbergcraig-sketch/JARVIS-RONIN-project/blob/b73cfb3d6b0168c38760169a13cb93d1b1556364/README.md) is in the repository history.

## Privacy and removal

Settings and local history are separate from the original personal edition. Back up `%LOCALAPPDATA%\RONIN Community` before upgrading. Close the app and remove the previous preview via **Settings → Apps** before installing again. The profile, recognition enrolment, shared runtimes, optional tools, Ollama and models remain. For a failed component, use the [individual retry steps](installer/community/START.txt).

## Limits and licensing

This is a community preview. Workshop models are illustrative. Separate mesh groups may represent details of a single part. Verify real parts and loads independently. External services can change. See the [software credits](installer/NOTICES.md), [map sources](docs/ATLAS.md) and [development checks](DEVELOPMENT.md). Upstream components retain their own terms. No separate general redistribution licence has been added.
