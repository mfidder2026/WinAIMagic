<p align="center">
  <img src="docs/screenshots/icon.png" width="96" alt="WinAIMagic icon">
</p>

<h1 align="center">WinAIMagic</h1>

<p align="center">
  <strong>Local AI on your own Windows 11 PC. An ordinary laptop is enough to start.</strong><br>
  No subscription, no account, no command line. Your conversations stay on your computer.
</p>

<p align="center">
  <a href="https://github.com/mfidder2026/WinAIMagic/releases/latest"><strong>Download for Windows 11</strong></a> ·
  <a href="#install-in-five-minutes">Install</a> ·
  <a href="#which-model-for-my-pc">Which model?</a> ·
  <a href="docs/README.nl.md">Nederlands</a>
</p>

![A chat with Ling-3.0-tiny, running on a laptop processor without a graphics card](docs/screenshots/chat.png)

*A real answer from a 5 GB model on a laptop processor (AMD Ryzen 9 4900H), without a graphics card: 24 tokens per second, faster than most people read.*

WinAIMagic is one app that downloads an AI model, starts it and lets you work with it: chat, make files in a folder, write Word documents, make images. Small models run on a laptop. Very large ones start too: what does not fit in the graphics card and memory streams from the SSD, slower but working.

## Install in five minutes

1. **[Download WinAIMagic-Setup](https://github.com/mfidder2026/WinAIMagic/releases/latest)** (174 MB) and run it. No administrator rights are needed.
2. Windows may show a blue SmartScreen warning, because the setup is not code-signed yet. Choose **More info**, then **Run anyway**. The `.sha256` beside the download lets you check the file.
3. Open **Models**, choose a model and press **Download**. On a laptop, start with **Ling-3.0-tiny Q4** (5 GB).
4. Press **Start this model** and ask your first question.

**With an NVIDIA card:** open **System** and install the NVIDIA pack (1.7 GB), then restart the app. Without it the app uses the processor or Vulkan. The System page also tells you what else your PC needs, such as a larger Windows page file, with a button for it.

**Without installing:** `WinAIMagic-Portable` on the [release page](https://github.com/mfidder2026/WinAIMagic/releases/latest) runs from a folder or a USB drive.

A newer setup installs over an older version and keeps your settings, conversations and models.

## Which model for my PC?

| Your PC | Start with | Download |
|---|---|---|
| Laptop with 8 GB of RAM | **Ling-3.0-tiny Q4** | 5 GB |
| Laptop with 16 GB of RAM | **Ling-3.0-tiny Q4** for speed, **Ministral-3-8B Q4** also reads images | 5 GB each |
| 32 GB of RAM | **Qwen4-35B-A3B Q4**: a larger model, slower, also reads images | 36 GB |
| 16 GB graphics card | **Qwen3.6-35B-A3B Q4** | 22 GB |
| 64 GB of RAM | **Mistral-5-Nano Q4** (new, not yet run on a PC by us) | 53 GB |
| 128 GB of RAM and a graphics card | **GLM-5.3-Flash Compact 24** | 95 GB |

The Models page shows for every model whether it fits in your PC's memory or streams from the SSD. A model is never called "too big". All models and their licences are [below](#models).

![The Models page](docs/screenshots/models.png)

## What you can do with it

**Let it work in a folder.** The model reads and writes files and runs commands there, after your approval. Commands can change files only in that folder, and under each answer you can put every change back.

![Qwen4-35B made a small website in a work folder, on a PC without a graphics card](docs/screenshots/work-folder.png)

*The page it made, on the same PC without a graphics card. This took about 5 minutes from question to finished file.*

<p align="center"><img src="docs/screenshots/bakery.png" width="620" alt="The bakery website the model made"></p>

**Record a conversation.** You get a transcript with speakers, and a report with chapters, decisions, actions and open questions. The sound and the text stay on this PC.

![The report of a recording, written by Qwen4-35B on a PC without a graphics card](docs/screenshots/recording-report.png)

![The transcript of the same recording](docs/screenshots/recording-transcript.png)

*An invented conversation, spoken by three of Windows' voices; two that are much alike were heard as one speaker. Not yet tried by us with real people or a microphone. Compare the report with the transcript before you rely on it.*

**See what your PC does.** Speed, processor, memory and SSD, live.

![The Live page while a model writes](docs/screenshots/live.png)

**Give a project to a team.** In the Studio a director divides the work over a designer, a programmer, a tester and a reviewer, all running on your PC. It wants a strong model; a small laptop model is not enough.

![The Studio page](docs/screenshots/studio.png)

**And also:**

- **Documents:** from notes and attachments to a Word file in your own house style.
- **Images** from a description. Seconds on a graphics card, minutes on a processor.
- **Tasks** at a set time, with a Windows notification.
- **Search** in all your conversations, and an optional memory.
- **Sharing** with colleagues in their browser, with VS Code, or with your own phone.
- **Connectors (MCP)**, Telegram, Outlook, speech, and system management with your approval per plan.
- **A local API** (OpenAI and Anthropic compatible) on `http://127.0.0.1:8080`.

The app speaks English, Dutch, German and French. Everything in detail: [docs/FEATURES.md](docs/FEATURES.md).

## How fast is it?

| PC | Model | Writing |
|---|---|---|
| Laptop processor (Ryzen 9 4900H, 32 GB), no graphics card | Ling-3.0-tiny Q4 | **27.7 tok/s** |
| The same PC | Qwen4-35B-A3B Q4 | **7.9 tok/s** |
| Desktop with an RTX 5060 Ti 16 GB, 128 GB | Ministral-3-8B Q4 | **68.0 tok/s** |
| The same desktop | Qwen3.6-35B-A3B Q4 | **39.5 tok/s** |
| The same desktop | GLM-5.3-Flash Compact 24 (321B) | **8.9 tok/s** |

Measured with the app's own **Compare** page: a long prompt read, then 300 tokens written. The first PC is a mini PC with a laptop processor. The first question in a conversation takes longer, because the model first reads the app's instructions: about 40 seconds with Ling on that PC. After that, answers start much sooner.

![The Compare page with both measurements](docs/screenshots/compare.png)

All measurements, also of images and of PCs with less memory: [docs/SPEED.md](docs/SPEED.md). Measure your own PC under **Compare** and [share your numbers](https://github.com/mfidder2026/WinAIMagic/issues/new?template=meting.yml).

## Good to know

- **A small model makes mistakes.** Ling is quick and handy for texts and simple questions, but check facts. Larger models answer better and need more memory.
- **What goes out:** web search when you turn it on, model downloads, and online services you connect yourself. There is no telemetry.
- **Sharing is off** until you switch it on. It uses your own network without encryption, so use it on a network you trust. What a colleague asks in the shared chat cannot open web addresses on your PC or in your own network. From version 1.14.57 on, a colleague can read and write files in a folder that you share, but not run commands.
- **Not tested by us:** the newest NVIDIA pack (unchanged since 1.14.54) on an NVIDIA card, AMD graphics cards, and the real Mistral 5 and Glimmer models. Which PC can hold them is computed. Tell us how it goes in the [issues](https://github.com/mfidder2026/WinAIMagic/issues).

## How large models fit

A Mac has one memory pool. A PC has three layers: VRAM, RAM and SSD. WinAIMagic plans over all three and starts the model anyway when it does not fit: the experts used most stay in VRAM and RAM, and the rest stream from the SSD. A model is never called "too big".

Two engines do the work. The main engine handles large mixture-of-experts models across the three layers. The second engine, based on llama.cpp, runs smaller models, the cluster, and PCs without a supported card.

| Video card | Main engine | Second engine |
|---|---|---|
| NVIDIA RTX 20 series and newer | Yes | CUDA |
| AMD | Not in this version | Vulkan |
| Intel Arc and others | No | Vulkan |
| No usable card | No | CPU |

## Models

| Model | Download | Licence |
|---|---|---|
| Ministral-3-8B Q4 | 5 GB | Apache 2.0 |
| Ling-3.0-tiny Q4 | 5 GB | MIT |
| Inkling-2-Mini Q4 (Thinking Machines) | 18 GB | Apache 2.0 |
| FLUX.2 Klein 4B (images) | 5 GB | Apache 2.0 |
| Qwen3.6-35B-A3B Q4 | 22 GB | Qwen community licence, shown before download |
| Qwen3.6-35B-A3B Heretic Q4 (Qwen3.6 without refusals) | 21 GB | Qwen community licence, shown before download |
| Qwen4-35B-A3B Q4 | 36 GB (25 GB in memory) | Apache 2.0 |
| Qwen4-35B-A3B IQ4_XS (the same model, smaller, for a PC with little memory) | 32 GB (21 GB in memory) | Apache 2.0 |
| Muse-Glimmer-1.5-30B Q4 (Meta, text only here, for a 24 GB card) | 16 GB | Apache 2.0 |
| Mistral-5-Nano Compact (95B, experts 2 bit) | 27 GB | Mistral 5 Ecosystem Open-Weight License, shown before download |
| Mistral-5-Nano Q4 (95B, the experts as Mistral released them) | 53 GB | Mistral 5 Ecosystem Open-Weight License, shown before download |
| Mistral-5-Flash Compact (422B, experts 2 bit) | 125 GB (118 GB in memory) | Mistral 5 Ecosystem Open-Weight License, shown before download |
| Qwen3-Coder-Next Q4 (80B, made for programming with tools, does not think) | 48 GB | Apache 2.0 |
| GLM-5.3-Flash Compact 24 | 95 GB | MIT |
| MiniMax-M3.1-Flash Compact | 93 GB | MiniMax community licence, shown before download |
| GLM-5.3-Flash Compact | 109 GB | MIT |
| Qwen3.8-Flash-Next Q4 | 111 GB | Qwen community licence, shown before download |
| GLM-5.3-Flash Q4 | 200 GB | MIT |
| DeepSeek-V4.1-Flash Compact | 277 GB | MIT |
| DeepSeek-V4.1-Flash-1214 Compact (after DeepSeek's December 2026 update) | 233 GB | MIT |
| DeepSeek-V4.1-Flash Q4 | 459 GB | MIT |

Read the model licences before using a model commercially. Only Ling, Ministral, Inkling-2-Mini, Qwen3.6 and GLM-5.3-Flash Compact 24 have been run on the test PC so far, and Qwen4-35B-A3B on the processor of a PC without an NVIDIA card. Mistral 5 and Glimmer have not been loaded on a PC yet: what fits is computed, and the engine's part for Mistral 5 was run here only on a miniature model with random weights.

## Privacy

There is no telemetry and no update check. API keys are encrypted for your Windows account, so on another PC you enter them again. With web search on, only the search and the pages the model reads go out.

## Build from source

You need Visual Studio 2022 Build Tools with C++, the CUDA Toolkit, CMake, Ninja, the Vulkan SDK, the .NET 10 SDK, Python 3 and Inno Setup.

```bash
sh scripts/fetch-llama-tiered.sh
sh scripts/fetch-llama-engine.sh
scripts\build-tiered-cuda.bat "75;80;86;89;120"
scripts\build-vision-cuda.bat "75;80;86;89;120"
scripts\build-llama.bat cuda
scripts\build-llama.bat vulkan
scripts\build-llama.bat cpu
python scripts/package.py
```

Tests: `dotnet test tests/WinAIMagic.Chat.Tests -c Debug -p:Platform=x64`, and likewise for `Engine`, `Documents` and `Studio`.

See [docs/PARITY.md](docs/PARITY.md) for how this version relates to MacAIMagic and what is still open, and [docs/RESEARCH.md](docs/RESEARCH.md) for the measurements.

## Licence

MIT, see [LICENSE](LICENSE). Included third-party software is listed in `THIRD_PARTY_NOTICES.md`, which is also in the installation folder.
