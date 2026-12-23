<p align="center">
  <img src="docs/screenshots/icon.png" width="96" alt="WinAIMagic icon">
</p>

<h1 align="center">WinAIMagic</h1>

<p align="center">
  <strong>Run huge AI models entirely on your own Windows 11 PC.</strong><br>
  Models that do not fit in your video card simply stream from RAM and SSD. Nothing leaves your computer.
</p>

<p align="center">
  <a href="https://github.com/mfidder2026/WinAIMagic/releases/latest">Download the setup</a> ·
  <a href="docs/README.nl.md">Nederlands</a>
</p>

![The chat screen with GLM-5.3-Flash running locally](docs/screenshots/chat.png)

WinAIMagic is the Windows version of [MacAIMagic](https://github.com/mfidder2026/MacAIMagic). Install it with one setup file: no Python, no Visual Studio and no CUDA Toolkit needed, just a video card driver. It runs the large mixture-of-experts models (GLM, DeepSeek, Qwen, MiniMax) as well as small models for a laptop, such as Ling-3.0-tiny, which writes about 20 tok/s on four processor threads.

## What it does

- **Chat** with thinking off, low, normal or high, one card per answer with its thinking, text and steps in the order they came, images, web search, and a context meter that summarizes before the model runs out of room. Images have been run on GLM and Qwen3.6; DeepSeek and MiniMax are wired but not yet run with a real image, and each model fetches its image files separately (about 1 to 1.7 GB).
- **Work in a folder.** The model reads and writes files and runs commands there, with your approval per kind of action (read, write, run). It keeps a step list above the input field, keeps going until the job is done, and remembers what it learned. With a model that sees images it checks a program with a window itself, by looking at a screenshot (view_image).
- **Commands behind a fence, and files you can put back.** What the model starts can change files only in the work folder and in a temporary folder of the app; Windows itself guards that. Reading and the internet cannot be closed off this way: the app refuses a command that names a place with keys, passwords, browser profiles or mail, but a script can get around that. Under an answer stands what it changed in the folder, with a button to put a file, or everything, back.
- **Documents.** Turn notes and attachments into a Word file in your own house style, section by section, with sources. You review the draft before the `.docx` is written.
- **Images.** Make images from a description, on your own PC.
- **Compare** models with the same measurement on your own PC, and export the results.
- **A local API** on `http://127.0.0.1:8080`: OpenAI (`/v1`), Anthropic (`/v1/messages`) and Responses (`/v1/responses`), so other tools can use your model.
- **Choose where models live**, on any drive, and move them later without downloading again.
- **Delete or update a model** on its card. A downloaded model has **Controleer op update**: in a few seconds, without reading the model's files, it compares them with this version's catalog and asks the maker's server. An update starts at once; otherwise the card says there is none.
- **System management.** The model can look at this PC (one read-only PowerShell command at a time) and change its settings through a plan you approve, with the current value of each step on the card. Administrator steps share one Windows prompt (UAC), can make a restore point first, and the model can undo a change when you ask. Built-in **skills** give it tested commands per subject (appearance, energy, network, software, startup items, storage, security, diagnosis); add your own. Both are on by default under Settings, Systeembeheer.
- **Help** in the app: a Hulp page, a ? at the top for the page on screen, and F1.
- **Logboek.** When a model does not start, the app says why in words, at the top of every page, in the chat and on a Logboek page in the sidebar. That page also shows the logs of the engines and the app, a line at a time with an icon per kind (error, warning, command, the app's own lines), following the file while a model loads.
- **The app knows itself.** Ask in the chat for what you want done in WinAIMagic ("download the model that suits this PC", "turn thinking off", "make a skill for C64 assembler", "make an image of ...") and the model does it after your approval on a card. It reads the app's own help and state for that. Its own rights, API keys and the server address it cannot change.
- **Connectors (MCP).** Tools of other programs and services, in the mcpServers format of Claude Desktop: Files, Fetch web and GitHub ready to add, your own, or imported from Claude Desktop and Claude Code. The model loads a connector only when it needs it; read-only tools run, others ask first per connector. Online services log in with OAuth in your own browser, and tokens go into the Windows Credential Manager.
- **Tasks and heartbeat.** The model runs a task at a set moment (once, daily or weekdays, weekly, every few hours), planned on the Tasks page or by asking in a chat, each run a conversation of its own with a Windows notification. A heartbeat now and then goes through a checklist and only speaks up when there is something (off by default). With tasks or a heartbeat on, closing the window keeps the app in the notification area; it can start with Windows.
- **Search and memory.** Search all conversations from the sidebar (Ctrl+Shift+F), in titles, questions and answers. A memory across conversations is off until you switch it on; what the model remembers is one readable file per thing, which you can change or let it forget.
- **Sharing (off by default).** Colleagues use the model on your PC from their browser: a chat page of your own name and logo, with an access code, web search and the folders you share, where they approve every change themselves. VS Code and other programs use the same code at `/v1`. Your own phone sees all your conversations, over Tailscale or your own Wi-Fi, once you pair it with a QR code.
- **Studio: a team of agents.** A director hands out one project to a designer, a programmer, an artist, a tester and a reviewer. They work at the same time in the project folder, each on their own files, and the page shows what everyone does, which checks passed, the lessons and the rounds in git. See [below](#studio-a-team-of-agents).
- **Conversations at once.** Each conversation has its own run, approval card and stop button; they take turns for the model. Larger work shows a step list above the input field.
- **Typing while the model works** (as in Claude): Enter puts the message above the input field, and it goes to the model as soon as the current step is done, or as the next question when the answer is done. **Nu sturen** stops the model and sends it at once; ✕ or Stop puts it back in the input field.
- **Telegram.** Talk with the model on your PC through a Telegram bot of your own, also when you are away: pair your account with a code, approve changes with buttons, and get task results there. The token goes into the Windows Credential Manager; the model stays on the PC, the messages go through Telegram.
- **Agent (off by default).** The model reads, searches and drafts mail in classic Outlook (sending always asks), browses in a window of its own with its own cookies (buttons ask, buying and sending ask every time, never a password field), and controls only the programs you allow through UI Automation. Answers can be read aloud with Windows' voices, and you can speak a question: the speech model (Whisper, downloaded once) understands it on this PC, Telegram voice messages too.
- **Cluster** several PCs over USB4, Thunderbolt or ethernet for models on the second engine.

Available in English, Dutch, German and French.

## Screens

| Models | Live dashboard |
|---|---|
| ![Models](docs/screenshots/models.png) | ![Live](docs/screenshots/live.png) |
| **Documents** | **System check** |
| ![Documents](docs/screenshots/documents.png) | ![System check](docs/screenshots/system.png) |

## Install

1. Download `WinAIMagic-Setup-*.exe` from [Releases](https://github.com/mfidder2026/WinAIMagic/releases/latest). The `.sha256` next to it lets you check the file.
2. Run it and choose a folder for the models, ideally on a fast NVMe drive. No administrator rights are needed. A newer setup installs over an older version and keeps your settings, conversations and models.
3. Windows SmartScreen may warn you, because the setup is not code-signed yet: choose **More info** and **Run anyway**.
4. On a PC with an NVIDIA card, the **System** page offers the NVIDIA pack (about 1.6 GB). The app downloads it from the same release and checks it; it counts after a restart. An update with the same NVIDIA engines keeps them. Without the pack the app runs on the processor or through Vulkan, and the large models that need the main engine do not run.
5. In the app, open **Models**, download a model, and press **Start engine**.

API keys are encrypted for your Windows account, so on another PC you enter them again.

The system check tells you what your PC still needs. The most common one: the Windows page file must be at least your VRAM plus 9 GB. The app offers a button for that; it asks for permission and needs a restart.

## How large models fit

A Mac has one memory pool. A PC has three layers: VRAM, RAM and SSD. WinAIMagic plans over all three and starts the model anyway when it does not fit: the experts used most stay in VRAM and RAM, and the rest stream from the SSD. A model is never called "too big".

Two engines do the work. The main engine handles large mixture-of-experts models across the three layers. The second engine, based on llama.cpp, runs smaller models, the cluster, and PCs without a supported card.

| Video card | Main engine | Second engine |
|---|---|---|
| NVIDIA RTX 20 series and newer | Yes | CUDA |
| AMD | Not in this version | Vulkan |
| Intel Arc and others | No | Vulkan |
| No usable card | No | CPU |

## Measured speed

Measured with the app's own method: a 4,000-token prompt read, then 300 tokens written, 64K context.
**PC: RTX 5060 Ti 16 GB on PCIe 3.0 x8, Core i9-10900K, 128 GB DDR4-2400 in two channels, NVMe. Windows 11.**

| Model | Load | Prompt reading | Writing | VRAM | RAM |
|---|---|---|---|---|---|
| Qwen3.6-35B-A3B Q4 (second engine) | 15 s | 380 tok/s | **39.5 tok/s** | 13.6 GB | 38 GB |
| GLM-5.3-Flash Compact 24 (main engine) | 98 s | 354 tok/s | **8.9 tok/s** | 14 GB | 98 GB |
| Ministral-3-8B Q4 (second engine) | 4 s | 3,260 tok/s | **68.0 tok/s** | 13.3 GB | 29 GB |

| Image model | One image of 1024 x 1024, with loading | Image tokens | VRAM |
|---|---|---|---|
| FLUX.2 Klein 4B | **9.1 s** | 5,366 per second | 7.8 GB |

The owner measured all four again with 0.2.6 on 5 November ([raw data](docs/measurements/2026-11-05-app-0.2.6.json)). GLM wrote 8.5 tok/s that time. Qwen3.6 wrote 31.4 tok/s, with the experts of 28 layers on the processor instead of 23; why the plan gave it fewer layers on the card that time has not been looked into.

GLM can write faster on a card short of VRAM: **Skip experts**, a choice beside the Start button on the Models page, reaches 11.3 (light) or 12.2 tok/s (strong) on this PC, but the answers then differ a little from the full model. It is off by default, and Compare shows each choice as its own row.

Your numbers depend mostly on your CPU, your memory channels and your video card's link, so measure on your own PC under **Compare**. The other models in the catalog show "not measured" until you do. This is one PC with one video card; AMD has not been measured at all.

### A laptop with little memory

Ministral-3-8B Q4 is the model for a PC with 8 or 16 GB of RAM. Measured on the same PC with limits that stand in for a laptop, not on a real one. Writing speed on a real laptop's processor will differ.

| Stands in for | Context | Writing |
|---|---|---|
| A 16 GB card | 8K to 32K | **72 tok/s** |
| An 8 GB card: 28 of its 34 layers on the card | 8K | **20 tok/s** |
| No card, 16 GB of RAM: 4 processor threads | 16K in the app | **5 tok/s** |

On 8 GB of RAM without a card the model needs about 5 GB free. With a limit of 5 GB on what it may keep in memory it still writes 5 tok/s; with 4.5 GB it drops to 0.7 tok/s, also at a smaller context, and a real SSD would make that worse. So close other programs there.

**Ling-3.0-tiny Q4** (4.9 GB, MIT) is the model for a PC with 6 to 12 GB of RAM, where Ministral would stream. It is a MoE of 8B with 1B active per token, and 18 of its 24 layers have linear attention, so its cache is small (9 KB per token) and its experts stream well. Measured on the same PC in the same way, a 3,100-token prompt and 300 tokens:

| Stands in for | Context | Prompt reading | Writing |
|---|---|---|---|
| A card, all of it on the card | 16K | 7,770 tok/s | **222 tok/s** (Ministral 65.2) |
| No card: 4 processor threads | 8K | 128 tok/s | **21.0 tok/s** (Ministral 3.3) |
| No card, at most 4.5, 3.5 or 2.5 GB in memory | 8K | 117 to 126 tok/s | **20.5, 19.8 and 17.1 tok/s** |

The file stayed in Windows' file cache on this PC, which has plenty of RAM; a real PC of 8 GB reads its SSD more, and how much slower that is has not been measured. In the app, on a simulated PC of 8 GB without a card, it answered at 19.3 tok/s with 16K of context, of which the system prompt and the tools take 5K, wrote a file and asked before running it. It is a small model and makes mistakes: of five Dutch questions it got the arithmetic and Paris right and named the wrong author for "De avonden". It replaced Nanbeige4.2-3B, which on the same questions wrote poorer Dutch, twice thought without answering, and wrote 2.8 tok/s on the processor. The 6 GB PC is computed only.

**The 8-bit cache.** With a video card the second engine keeps what it remembers of the conversation (the KV cache) in 8 bits instead of 16. Measured with Ministral on this PC:

- At 32K context it uses 8.6 GB of VRAM instead of 10.6; at 8K, 6.8 instead of 7.3.
- On an 8 GB card that room holds 28 layers instead of 24, which writes 20.0 instead of 14.0 tok/s and reads prompts at 1,663 instead of 1,296 tok/s.
- With the whole model on the card it costs a little speed: 72.5 instead of 74.7 tok/s, and prompts 1-2% slower.
- The answers stay the same: on a text of 28,000 tokens the model chose the same next token in 98.8% of the places.

Without a card it stays at 16 bits. With 4 processor threads, 8 bits read a prompt after 4,000 tokens at 8 instead of 23 tok/s. For Qwen3.6 it saves only 0.3 GB at 32K, because that model has little cache. The tables above were measured with the 16-bit cache.

**Inkling-2-Mini Q4** (18 GB, Apache 2.0, by Thinking Machines) is a MoE of 26B with 8 of its 128 experts active per token. Its layers 6 to 17 form a loop that runs three times per token, so about 5B parameters work per token. It needs the second engine of 1.14.17 or later. Because a loop layer runs three times, the app keeps the loop on the card and puts the experts of the other layers in RAM first: with 10 layers in RAM that writes 26.5 instead of 20.0 tok/s on this PC. Measured with the app's own arguments, 64K context, a 3,600-token prompt:

| Load | Prompt reading | Writing | A one-line change in a long file | VRAM |
|---|---|---|---|---|
| 8 s | 565 tok/s | **25.4 tok/s** | **43.4 tok/s** (Write repeated text faster) | 13.4 GB |

It answered Dutch questions correctly (the author of "De avonden", the capital of Australia) and named the colours in a picture. It always thinks a little, also with thinking off: the app then gives it a budget of 64 tokens, because with a budget of 0 it wrote its template's own tokens instead of an answer.

**Qwen4-35B-A3B Q4** (36 GB download, 25 GB in memory, Apache 2.0, by Qwen) is a MoE of 35B with 3B active per token, with vision and an MTP layer of its own. 11.5 GB of the download are per-layer embeddings that stay on the SSD: the engine reads the few rows a token needs. It needs the second engine with patch 0003 (WinAIMagic 1.14.20). It has not been run on a graphics card yet, so it is not recommended. Measured on the development PC without an NVIDIA card (Ryzen 9 4900H, 8 threads, 31 GB RAM), where the app runs it on the processor with 32K context (load and prompts in the app and on its engine; writing with the app's arguments, a Dutch text of 250 tokens):

| Load | Prompt reading | Writing | Writing with MTP | Cache per token |
|---|---|---|---|---|
| 28 s | 25-37 tok/s | **10.0 tok/s** | 8.4 tok/s | 25,600 bytes (16 bits) |

It answered Dutch and English questions correctly, called a tool and used its answer, and read the text and the shape in a picture. On this processor MTP made prose slower and new code a little faster, so the app leaves MTP off when a model runs on the processor alone and lets ngram-mod run alone. Measured with the app's arguments, thinking off, two runs of 300-400 tokens each, in tok/s for ngram-mod alone / MTP with ngram-mod: Dutch prose 9.3 / 7.6 (34% of the drafts accepted), English prose 9.8 / 8.9, new code 9.3 / 10.8, changing a file 19.9 / 19.6. On a card MTP has not been measured.

**Send us your numbers.** Laptops are what we cannot measure ourselves. After a measurement under **Compare**, **Share on GitHub** opens [a form](https://github.com/mfidder2026/WinAIMagic/issues/new?template=meting.yml) where you drop the exported file. Nothing is sent until you send it there.

### Making images

FLUX.2 Klein 4B makes images on the **Images** page. It downloads 5.3 GB (the image model, a text model and a decoder). Measured on the same PC at 4 steps, with limits that stand in for a smaller PC:

| Stands in for | Image | Time | Memory |
|---|---|---|---|
| A 16 GB card | 1024 x 1024 | **8 s** | 8.1 GB on the card |
| An 8 GB card | 1024 x 1024 | **9 s** | 3.9 GB on the card |
| No card, 4 processor threads | 512 x 512 | **2.5 min** | 2.2 GB of its own |
| No card, 4 processor threads | 768 x 768 | **5 min** | 4.4 GB of its own |
| No card, 4 processor threads | 1024 x 1024 | **9 min** | 7.5 GB of its own |
| No card, 4 threads, last step in parts | 1024 x 1024 | **12 min** | 1.4 GB of its own |

FLUX also stands on the Models page (**Kies voor afbeeldingen**) and in **Compare**, which makes the same image of 1024 x 1024 on every PC: 10 s with loading on the test PC, about 5,000 image tokens per second. While it draws, the speed gauge counts those image tokens. The model follows an English description best. **Improve with the web** lets the fast model (Snel) write that English description first, and look up on the web what something looks like; only the search and the pages it reads go out. The page lists every step with the model that does it, and the pill at the top names every model in memory.

Every model card has the same role buttons: **Zwaar** (the chat model), **Snel** (the documents module's fast model) and **Afbeeldingen**. Documents shows all three with a green dot while they run.

Beside what it holds of its own, the engine reads the model files from disk; 512 x 512 took the same time when it might keep only 2.5 GB in memory. A real laptop's processor and SSD will differ. The app picks a size and the way of working that suit the PC, and the chat engine stops while an image is made: there is rarely room for both.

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

## Studio: a team of agents

**Studio** in the sidebar gives one project (a game, a website, a program) to a small development team. Choose a folder, describe what it should become and press **Start the studio**.

- **Roles.** The director divides the work and writes no code itself; the designer writes DESIGN.md with a numbered list of checks; the programmer builds; graphics and sound, the tester and the reviewer do the rest. Each role is a text file you can change (**Edit roles…**), and you can add your own.
- **Several agents at once** on the chat's model (2 to 6), each with its share of the context. The model has to fit in VRAM and RAM completely: one that streams from the SSD or runs on the main engine does the team's work one by one. Computed, not measured: Qwen4-35B-A3B gives four agents about 61,000 tokens each on a 16 GB card.
- **A second model** beside it, on an engine of its own, for the design and the review: it makes other mistakes than the team. On the card when it fits there, else on the processor. Only models that still fit are offered.
- **Learning and checking.** Every mistake becomes a line in LESSONS.md that the next agent gets with its task. The app itself runs the project's fixed check after every agent that changed something. A hard step can be tried by two or three agents, each in a git worktree of its own; the best one stays.
- **Unattended.** With **Agents work in the project folder without asking** the team works on while you are away, inside that folder. What you forbid stays forbidden. You steer it in the director's conversation, or in `WINAIMAGIC.md` in the project folder.

The team, its tools and its screens were tested here with a stand-in for the model, and three agents ran at once on a real small one (Ling-3.0-tiny, on the processor), which is too small to finish such work. The Mac made whole games with the same team. How well one does on a PC with a video card has not been measured.

## Privacy

Only web search, model downloads and connectors on the internet you add yourself go out, and web search can be turned off. There is no telemetry and no update check. With sharing on, the app listens on your own network, without encryption, so use it on a network you trust; it is off until you switch it on.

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
