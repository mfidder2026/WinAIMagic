# Parity with MacAIMagic 1.14.66 (WinAIMagic 1.14.66)

How this version relates to MacAIMagic at commit `63d9a0b`, the last Mac commit taken over. [CLAUDE.md](../CLAUDE.md) says how to take over newer ones. Test cases are listed one by one in [PARITY-tests.md](PARITY-tests.md).

## Questions for the Mac

Things the owner asked on the PC that only the Mac can answer. The Mac Claude reads them when it takes over WinAIMagic's commits, answers them to the owner and notes the answer in its own commit.

Open (asked 2026-12-08): **Looped-Qwen3.8-Flash-Next on Splash.** The owner asked whether [alesha-pro/Looped-Qwen3.8-Flash-Next](https://huggingface.co/alesha-pro/Looped-Qwen3.8-Flash-Next) is something for us. It is a 268 MB FP32 adapter (MIT, sha256 `021b46c8…`) on frozen Qwen3.8-Flash-Next that runs layers 16-31 two or three times (`T=2`/`T=3`, switchable at runtime). Its maker reports, not reproduced by anyone here: with thinking about a third fewer tokens and +1 pp over five suites at 64K (much more under a 24K budget), without thinking slightly worse (keep `T=1` there), and decode about 30% slower per token. On the PC it does not apply now: neither engine here runs it (it needs vLLM or a fork of the code the main engine came from, about 2,500 lines of CUDA), Qwen3.8 runs here on the second engine, and this PC has no NVIDIA card to test it. On the Mac Qwen3.8-Flash-Next already runs on Splash, and a community Splash change (incoai/splash PR 921, branch tamekuniz/splash `feat/looped-qwen38`) reports 96-111 tok/s at `T=2` on an M5 Max. The question: does it run with the Mac's Splash and its Qwen3.8 Q4, and how do answers, thinking tokens and time per answer compare with `T=1` on Dutch prose, code and a thinking task? Answer the owner in plain words; whether it goes into the app is the owner's choice.

The Mac answered the two below in `86fc7b0` (its docs/RESEARCH.md sections 32 and 33), measured on its M3 Max:
- Splash was as fast as the Mac's own engine on Dutch prose and 40-100% faster on code and thinking, but runs only some of its models and no cluster. The owner chose it as a second engine beside the Mac's own for the models it runs (MacAIMagic 1.14.18 and 1.14.19). Apple silicon only, so nothing of it applies here.
- Drafts on the Mac's engine slowed Dutch down there too; the Mac keeps MTP and ngram-mod, as the PC keeps ngram-mod.

The questions as they were asked:

- **Splash as the Mac's engine? (asked 2026-11-29)** [Splash](https://github.com/incoai/splash) is a local inference engine for Apple silicon (M3 or newer, macOS 26.4 or later), C++ and Metal, Apache-2.0. It serves an OpenAI and Anthropic compatible API on localhost, runs GGUF and MLX models (Qwen3.8-27B, Qwen3.6-35B-A3B, Inkling-2-Mini and others), and pairs each model with a trained DFlash2 draft for speculative decoding. Its README claims 175 against 69 tok/s for llama.cpp on Qwen3.6-35B-A3B (M5 Pro), with 97.8-98.1% of next tokens the same as llama.cpp's; none of this was measured by us. It also releases the weights after 10 minutes idle, and keeps a prompt cache on the SSD. The owner asks: can MacAIMagic use Splash as an engine, beside or instead of its own, or learn from it? Look at which of MacAIMagic's models it runs, whether its memory planning fits MacAIMagic's, how it compares measured on the owner's Mac, and what it would cost to ship it (its licence notices, how it is installed). Splash's own note: Inkling-2-Mini still reasons briefly when asked for none, as the PC found (WinAIMagic gives it 64 tokens of thinking instead of 0).
- **Speculative drafts on the Mac's engine.** The PC's second engine at b12828 reads DFlash, DFlash2 and DSpark drafts (`--spec-type draft-dflash2`, `draft-dspark`, a draft file with `--spec-draft-model`). Inkling-2-Mini's own draft is in unsloth's repository (`dspark-Inkling-2-Mini-Q8_0.gguf`, 0.5 GB). Measured on the PC (RTX 5060 Ti 16 GB, the app's arguments, experts of 10 layers in RAM, temperature 0), in tok/s, as none / ngram-mod (what the app uses) / the draft:
  - Inkling-2-Mini with its DSpark draft: a story 27.6 / 27.2 / 22.2 (26% of the drafted tokens accepted), Dutch 27.8 / 27.3 / 16.5 (10%), a one-line change in a long file 27.2 / 43.5 / 43.2. The draft takes 2 GB more VRAM.
  - Qwen3.6-35B-A3B with a DFlash2 draft (`aminya/Qwen3.6-35B-A3B-DFlash2-GGUF` Q8_0, made from incoai's): a story 37.2 / 36.6 / 36.8 (37%), Dutch 37.8 / 37.4 / 26.4 (16%), the one-line change 38.5 / 48.4 / 57.3. Draft and ngram-mod together were no faster than either.
  - With a draft the text at temperature 0 differed slightly from the text without; with ngram-mod it was the same.
  So on this PC the drafts help only on text that repeats, where ngram-mod already helps, and slow down Dutch; the app keeps ngram-mod and uses no draft. A PC on which the whole model fits on the card may differ (not measured). Whether a draft helps on the Mac, where everything is in one memory, is for the Mac to measure.

## Swift files and their counterparts

| Swift | Windows | Status |
|---|---|---|
| `MacAIMagicApp`, `AppState` | `App/App.xaml.cs`, `App/AppState.cs`, `App/ShellWindow.cs` | Done |
| `Chat/ChatClient`, `ChatModels` | `Chat/ChatClient`, `ChatModels`, `ChatTexts`, `StreamThrottle` | Done, tested against real GLM |
| `Chat/WorkspaceTools` | `Chat/WorkspaceTools`, `CommandRunner`, `KillOnCloseJob` | Done, sandbox extended for Windows |
| `Chat/Skills`, `skills/*` | `Chat/Skills`, `Core/Resources/skills/*` | Done, Windows skills with the same names |
| `Chat/SystemTools` | `Chat/SystemTools` | Adapted: PowerShell allowlist, UAC, restore point, registry exports; admin steps not run with a real UAC prompt |
| `Chat/ModelGate`, `Chat/WorkSteps` | `Chat/ModelGate`, `Chat/WorkSteps` | Done; a queue per engine (base address), the folder per run as an AsyncLocal |
| `Chat/MCP/*` (`MCPClient`, `HTTPTransport`, `MCPOAuth`, `MCPManager`) | `Chat/Mcp/*` (`McpClient`, `HttpTransport`, `McpOAuth`, `McpManager`, `McpModels`) | Adapted: cmd /c for what is no .exe, Credential Manager instead of Keychain; tested on the Mac's fake servers, not against a real service |
| `Chat/MCP/CalendarConnector` | none | Not available: macOS calendar and reminders (EventKit) |
| `Chat/Tasks`, `TaskTool`, `TaskRunner` (Heartbeat) | `Chat/Tasks` (TaskSchedule, TaskStore, TaskTool, Heartbeat), `App/AppTasks` | Done; the timer catches up after sleep, no wake event |
| `Support/Notifier`, `Views/MenuBarView` | `App/Notifier` (Windows notifications), `App/TrayIcon` (notification area, Start with Windows) | Adapted |
| `Views/TasksView`, `TasksSettingsView`, `ConnectorsView`, `StepsCard` | `App/Views/TasksPage`, `SettingsDialog` (tab Taken), `ConnectorsTab`, `ChatPage` (steps) | Done; the connector editor and log open inside the tab (no second dialog over Instellingen) |
| `Support/Help`, `help/*` | `Core/Support/HelpCenter`, `App/Views/HelpPage`, `Core/Resources/help/*` | Done, topics written for Windows |
| `Chat/WebTools`, `WorkspaceNotes` | Same names | Done; web parsers tested on fixtures only |
| `Documents/Zip`, `XNode`, `DocxPackage`, `DocxModel`, `DocxBuilder`, `DocxFields`, `DocxCompose`, `MarkdownBlocks` | `Documents/` same names | Done |
| `Documents/DocumentStudio`, `DocumentModels` | `Studio/` same names | Done; one real document on GLM, the fast model beside it only measured by hand |
| `Engine/ModelCatalog`, `GGUFIndex`, `ModelStore` | `Engine/` same names, `Downloader`, `PackBuilder` | Done |
| `Engine/MemoryPlanner` | `Engine/MemoryPlanner` | Redesigned for VRAM + RAM + SSD |
| `Engine/EngineController` | `Engine/IEngine`, `TieredEngine`, `LlamaEngine`, `ChildProcess` | Redesigned, two engines |
| `Engine/SlotKeeper` | `Core/Support/SlotKeeper` | Done for the main engine; not the second engine, not on a cluster |
| `Engine/ClusterController` | `Engine/ClusterController` | Done; real helpers and DNS-SD not run |
| `Engine/BenchmarkRunner` | `Engine/BenchmarkRunner` | Done, plus VRAM, RAM and export |
| `Support/LiveMetrics`, `SystemInfo`, `SystemCheck` | `Engine/` same names, `Engine/Gpu/*` | Done; counters are locale independent |
| `Support/Settings`, `Paths`, `Localization`, `Translations` | `Core/Support/*`, `Core/i18n/*.json` | Done |
| `Views/*` | `App/Views/*` | Done, in code rather than XAML |
| `Chat/Telegram/*` (`TelegramBot`, `TelegramService`, `TelegramBridge`, `TelegramFormat`), `TelegramSettingsView` | `Chat/Telegram/*` (same names), `App/AppTelegram`, `App/Views/TelegramTab` | Done; token in the Credential Manager, accounts and offset in `telegram.json`; voice messages not understood (no recognizer for recordings) |
| `Chat/Agent/AgentTools`, `MailTools` | `Chat/Agent/AgentTools`, `MailTools` (`OutlookMail`) | Adapted: classic Outlook through COM instead of the Mail app; without it a draft goes through mailto: |
| `Chat/Agent/BrowserTools` | `Chat/Agent/BrowserTools`, `App/BrowserWindow` (WebView2) | Done; the page script is the Mac's, its arguments go in as JSON |
| `Chat/Agent/ComputerTools` | `Chat/Agent/ComputerTools` (UI Automation, SendInput) | Adapted: programs by .exe path, a Windows never-list, no Alt+F4 or Windows key |
| `Support/Voice`, `ModernSpeech`, `AgentSettingsView` | `App/Speech`, `App/Microphone`, `Engine/SpeechEngine`, `Chat/Agent/SpeechText`, `App/Views/AgentTab` | Adapted: reading aloud with Windows' voices; speaking and Telegram voice messages through the speech engine with Whisper large-v3-turbo instead of SpeechAnalyzer, both on the PC |
| `Meetings/*`, `Views/MeetingsView`, `MeetingPage`, `MeetingReportView`, `MeetingAskView`, `InfographicView` | `Studio/Meetings/*`, `App/AppMeetings`, `App/MeetingPlayer`, `App/Views/MeetingsPage`, `MeetingPage`, `MeetingReportView` | Adapted: Whisper and two ONNX models on the PC; run with Windows' voices, not with real people or a microphone |
| `Chat/Studio`, `StudioController`, `StudioHarness`, `StudioSprites`, `Views/StudioView`, `StudioChatBar` | `Chat/Team/*` (`StudioRoles`, `StudioTeam`, `StudioHarness`, `StudioTools`, `StudioSprites`), `App/StudioEngines`, `App/Views/TeamPage` | Adapted: the slots and the second model come from `MemoryPlanner.Team` and `Second` (`Studio/` here is the documents' DocumentStudio) |
| `Chat/CommandSandbox`, `GitGuard` | `Chat/CommandSandbox`, `FencedFolders`, `IntegrityLabel`, `SandboxOpener`, `GitGuard`, `SecretNames` | Redesigned: Windows integrity levels instead of sandbox-exec |
| `Chat/FileSnapshots`, `Views/ChangesCard` | `Chat/FileSnapshots`, `TextDiff`, `RestoreSteps`, `App/Views/ChangesCard` | Adapted: a store of the app's own, git is not needed |
| `Chat/ShareServer`, `ShareActivity`, `WebChats`, `OwnerPhone`, `Views/ShareSettingsView`, `web/index.html` | `Chat/Share/*` (same names, `ShareHttp`, `ShareNetwork`, `QrCode`), `App/AppShare`, `App/Views/SharePane`, `Core/Resources/web/index.html` | Adapted: a server on a socket of its own, no URL ACL or administrator needed |
| `Chat/ConversationSearch`, `Memory`, `Views/SearchViews` | `Chat/ConversationSearch` (Microsoft.Data.Sqlite, FTS5), `Memory`, `App/Views/SearchViews`, `MemoryPane` | Done |
| `Support/CodeColors` | `Chat/CodeColors`, `App/Views/CodeInk` | Done |
| `Support/Slowdown` | `Engine/Slowdown`, `App/Views/SlowdownBanner` | Adapted: VRAM taken by another program, RAM, battery and charger, power plan, a processor held back |
| `Support/AppLog`, `Views/LogsView` | `Core/Support/AppLog`, `App/AppLogging`, `App/Views/LogPage` | Done |
| `Support/SuperVoice`, `Views/SuperVoiceViews` | none | Waits until the owner has heard it on the Mac |

## Changed here, for the Mac to take over

Nothing open. The Mac took the one below over in `3970dc9`.

**A skill only when the user asks** (WinAIMagic 1.14.61). Ling-3.0-tiny made a skill of plain questions ("write a short email to my neighbours"), and after a no the email did not always come.

- `create_skill` goes along only from the moment the user's own words in the conversation have "skill" in them (`AppTools.AsksForSkill`), and a call without that gets no card. The system prompt no longer brings it up; the tool's description says it all.
- With the tool gone Ling sometimes refused the email or how to boil an egg, as not being about the app. The app's part of the prompt now begins with what the model is for: answering, explaining and writing texts, itself and right away.
- Measured with Ling-3.0-tiny Q4 on this PC's processor, through the chat code with the skills, app and system tools on, no web and no folder, English and Dutch: before, a skill was tried in 2 of 5 plain questions (5 of 8 in the app the day before); now in 0 of 18, each answered. Both requests for a skill made one. No other model was run.
- The first time the user says "skill" halfway a conversation, the tool list changes and the engine reads that conversation again once.

Released as WinAIMagic 1.14.61 (2026-12-28), with the same NVIDIA pack again (sha256 `cac64cc2…`). The release 1.14.60 is gone from GitHub, its tag stays.

## Taken over since the first port

### Up to `63d9a0b` (Mac 1.14.61 to 1.14.66): online conversations, how long sound stays, the first question at once

**Recording online conversations**, adapted: `Studio/Meetings/CallApps`, `MeetingClock`, `MeetingEcho`, `MeetingRecorder`, `App/AppSounds`, `AppMeetings`, `Notifier`, `Views/MeetingsPage`.

- The sound of the others comes from Windows' process loopback (the chosen app with everything it started, or all apps but WinAIMagic) instead of a Core Audio tap. Windows asks no permission for it, so the Mac's texts about System Settings are gone, and its test `TheRecordingGoesOnWhileMacOSAsks` is `TheRecordingGoesOnWhileTheOthersStart` here.
- Which app is in a call: the sound sessions of Windows that are active on a microphone, with the program's name and its parents. No FaceTime; Edge, Chrome, Firefox and others count as browsers.
- Both tracks are placed on a clock that stands still while the PC sleeps. The app's sound carries Windows' time stamps; the microphone (recorded through the older Windows sound functions, as before) has none, so its place is smoothed from when pieces arrive.
- Run on this PC: the capture itself, on a tone at 0.2% of full level that a test program played: every piece came with a stamp, within 2.2 ms of its end, and stamps and samples agreed. **Not run:** a real call in Teams, Zoom or a browser, a real microphone together with it, a long call, loudspeakers with real echo.

**How long the sound of recordings stays**, taken over (`MeetingStore.DropOldSound`, tests `MeetingSoundKeptTests`). No Time Machine in the texts.

**The first question at once**, adapted (`SlotKeeper`, `ChatClient.PrepareStart`, tests `KeptStartTests`): the fixed start of a conversation is read as soon as the model is loaded, and kept on the SSD. Only on the second engine: the main engine has no slot files. Measured with Ling-3.0-tiny Q4 on this PC's processor (a start of 3,752 tokens): the first word of the first question after loading came after 31.9 s without it; with it the start took 31.3 s in the background and the first word then 0.6 s, and 0.7 s after a restart of the engine. A question asked in an old conversation while the start is being read waited 12.0 s; the chat says why.

**The prompt names `create_skill` once the user has spoken of a skill** (`3970dc9`), taken over. Here with Ling, 12 requests: a skill tool was called in all 12, `create_skill` first in 6 and `use_skill` first in the other 6 (only the first tool was noted, not whether each skill was saved).

**The shared chat's skills say that commands do not run there** (`8a3680a`), taken over.

Not taken over: the banner over the sidebar (`4dca5ea`; it does not overlap here), Splash and MacSeek (Mac only), the pictures and READMEs. The rest of `74f86c4` came from WinAIMagic up to 1.14.61.

Released as WinAIMagic 1.14.66 (2026-12-29), with the same NVIDIA pack again (sha256 `cac64cc2…`), and installed over 1.14.16 on the owner's PC, where Ling-3.0-tiny answered. The release 1.14.61 is gone from GitHub, its tag stays.

### Up to `5bfc546` (Mac 1.14.55 to 1.14.60): Opnames, chat repairs, one style for every page

**Opnames** (`172dd9e`, `44c7abd`, `5f5c1b2`, `2955491`, `746e1ab`, `13e44d8`, `556bc87`, `9404e79`, `d361187`), adapted: `Studio/Meetings/*`, `App/AppMeetings`, `App/MeetingPlayer`, `App/Views/MeetingsPage`, `MeetingPage`, `MeetingReportView`.

- Words come from the speech engine that was here already (Whisper large-v3-turbo) instead of Parakeet. Speakers: pyannote segmentation 3.0 and WeSpeaker ResNet34-LM in Windows' own model runtime, on the processor; silence through Silero VAD. Three new files (33 MB) in the catalog as `meeting-voices`; with Whisper 607 MB.
- Closed to the model: the tools refuse the folder, and it has an integrity label that commands behind the fence cannot read through (test `ToolsAreRefused`). On a drive without NTFS the label does not exist and only the tools' refusal is left.
- BitLocker instead of FileVault, OneDrive and other synced folders instead of iCloud, the notification area instead of the menu bar. No Time Machine switch.
- The picture, PDF and Word file are drawn with Windows' own means; the report's rules and texts are the Mac's.
- The report asks for its shape with a JSON schema on the second engine. The main engine gets the shape in words only.
- **Run with the real models on this PC** (Ryzen 9 4900H, no NVIDIA card, on the processor): an invented English conversation of two and a half minutes, spoken by three Windows voices, put in the recordings folder as a file. Whisper took about 73 s and the voices 9 s. The words were right; numbers come as digits. With a man and two British women the two women were heard as one speaker, also when three were asked for (the third got one paragraph). With an American voice as the third it was still two.
- That run changed three things. A change of speaker one or two words from the end of a sentence moves to that end (`MeetingTranscript.AtTheSentence`, test AChangeOfSpeakerMovesToTheEndOfTheSentence): Whisper stretches a word into the silence beside it. The player reads through a handle of the app's own, because Windows kept the large recording open and it could not go. The lists in the report's JSON shape have a most: Ling-3.0-tiny went on filling one past 4,200 tokens. **Worth a look on the Mac:** the most for each list.
- Reports by real models: Ling-3.0-tiny in about half a minute, readable but with things decided that were only planned, and open questions that had been answered. Qwen4 35B in about three and a half minutes (8 tok/s, with memory almost full): its decisions, actions, owners, days and amounts were right when compared with the text that was spoken; one point called the first speaker "himself". From start to report 299 s for the 152 s of sound.
- Not run: real people, a real microphone, another language than English with real sound, an NVIDIA card, a conversation of an hour.

**Chat, drafts and safety** (`747fa95`, `2f62e3a`): in `d5c501c`; see its message.

**One style for every page** (`b156a19`), adapted: most pages had the shared head and cards here already. Documenten and Hulp now have them too (`Ui.SplitPage`), Taken has its button in the head and two cards, Live has an icon, a main button that cannot be used yet stays readable, and Taken, Opnames and Studio lost their own help button (the ? at the top opens the same topic). Logboek was already in this style. The Mac's picture tests of every page are not here; looked at in the debug app at one size.

**Not needed:** `295a304` (Studio icon has room), `40fd4d6` (research), `ebd5ff7` (checked), the Mac's test copy of the app, and the version commits.

Released as WinAIMagic 1.14.60 (2026-12-27), with the same NVIDIA pack again (sha256 `cac64cc2…`). The release 1.14.57 is gone from GitHub, its tag stays.

### From `747fa95` (in Mac 1.14.56): the shared chat stays out of the own network

Only the security parts of that commit, on the owner's request (2026-12-23). The marker stayed at `ca0b606` then: `295a304` and `08a2050` (Mac 1.14.55), `2f62e3a` (the chat stands still) and `8e7a8f3` (Mac 1.14.56), and the rest of `747fa95` (drafts, questions before losing work, long command output, large files, speed, texts) still have to be looked at.

**The leak.** In a conversation from the shared chat page the model could open any address that this PC can: its own ports, the router, a NAS. Closed for fetch_url and for the browser, also by a redirect, a name that points into the network, or a page that asks for it itself.

| Mac | Here |
|---|---|
| `WebTools.isPrivate`, checked before the request and at each redirect | `OwnNetwork`. Also the networks the PC is on right now (with IPv6 those are ordinary internet addresses), NAT64 and 6to4. Checked again as the connection is made, on the address it connects to, so a name that changes in between gains nothing. A guest's client has no cookies of the owner's |
| `BrowserTools.web`: a web view without stored logins that cancels navigations | The colleagues' private window existed already. It now has a data folder of its own and one way out: `GuestRelay`, a small proxy in the app that looks up every name itself. WebView2's events do not see everything (sockets, a name that changes); the relay does not need them |
| An approval counts for the page as it was; a form asks every time | Taken over |
| Limits of the server | Most were here (time for the head, the body only after the code, a limit per address). New: at most 200 connections, 40 for each address, that did not show the code; a pairing request comes within 10 seconds; a wrong length is no request |
| Page headers, Markdown without a way to an attribute, approval text whole | The policy and the pictures as links were here. The Markdown rules and the whole text are taken over; `X-Frame-Options` is extra |
| Browser, mail and connectors count as reading the web; a system plan then asks each time | Taken over |
| Telegram: ten wrong codes end the code, the whole command is shown | Taken over |
| Connector login only over https, for its own server; risky keys | Taken over, with Windows' keys |

**Only here:** a program on `/v1` cannot name an image, video or sound by its address. The engine would fetch it from this PC, and the second engine does not check where to. It has to be in the request (`data:`), also when it is on the internet.

**Commands in a shared folder** were still open in 1.14.56: one runs as the owner's user after the colleague's own approval, and Windows has no fence for the network without an administrator. Since 1.14.57 (the owner's choice) a conversation from the shared chat page has no run_command, whatever the rights and whoever goes on in it; the model hears in its prompt that it cannot run anything. Reading and writing files in the shared folder stay, except in a `.git` folder, where a hook would be a command after all. **Worth a look on the Mac.**

**Run here:** the tests with a real WebView2, and a server on 127.0.0.1 that plays both the internet and the own network: a redirect, a frame, a picture, a script's request and a socket got nowhere. With the check taken out those tests fail. Not run: a colleague on another PC, a PC behind a company's proxy, real Telegram, a real connector.

Released as WinAIMagic 1.14.56 (2026-12-23), the same number as the Mac's release of that day, with 1.14.54's NVIDIA pack byte for byte (sha256 `cac64cc2…`): no engine changed. Commands off in the shared chat was released as WinAIMagic 1.14.57 the same day, with that same NVIDIA pack; the release 1.14.56 is gone from GitHub, its tag stays.

### Up to `fcf0c5b` (Mac 1.14.52 to 1.14.54): Mistral 5 and Glimmer 1.5

Four commits. The development PC has no video card of its own and 31 GB of RAM, and none of these models was downloaded or loaded here.

**Mistral 5** (`fcf0c5b`), adapted:

- **The second engine gets patch 0004**, the Mac's as it is (upstream's `nemochonk`, its MTP and its image reader), and the Mac's one-line change to 0002. Built for cpu, vulkan and cuda.
- **Other files than the Mac's, chosen for VRAM + RAM.** The Mac's Nano keeps everything but the experts in 16 bits (10.1 GB of dense weights, which belong on the card). Here **Nano Q4** (unsloth UD-Q4_K_XL, 53.4 GB) has the same 47.9 GB of experts with 5.4 GB of dense weights; **Nano Compact** (UD-IQ2_XXS, 26.7 GB) is for 32 GB of RAM. **Flash Compact** is the Mac's file. Nano's image file is ggml-org's Q8_0 (1.8 GB), from the maker whose Flash file the Mac uses. All pinned at one commit; `check_catalog.py`: 78 of 78 right.
- **Plans computed**, VRAM/RAM in GB. Nano Q4 fits on 16/64, 8/64 and 0/64 and streams on 16/32. Nano Compact fits on 16/32 and 8/32, and streams on 0/32 (1 GB short) and 8/16. Flash fits on 24/128 and 16/128 and streams with 64 GB or less.
- **No MTP.** It is not measured on a PC, and its 3.5 GB file would lie on the card without the planner counting it. ngram-mod runs alone.
- The licence (Mistral 5 Ecosystem Open-Weight License) is shown before the download.

**Glimmer 1.5** (`4642b93`, `1e01205`), in part: only the Q4, on the second engine, for text. It is dense, so it is for a card of 24 GB (whole, 64K, computed); a 16 GB card holds 44 of its 52 layers and gets 8K. Left out: BF16 (56 GB dense: no ordinary card holds it), its images (they need upstream's PR 35153), its draft (drafts slowed Dutch down here before, and this one is not measured), and everything about Splash.

**Thinking** (`fdcf9cf`, `fcf0c5b`), taken over: both families get only the efforts their template knows, and thinking off is a short thought (low, at most 256 tokens), in the chat, summaries, lessons, Documents and image descriptions. `ChatClient.ThinksAlways` knows them by the model's id, for Documents and images. That a budget of 0 goes wrong is the Mac's measurement.

**Run here:**

- The patch, on a miniature model made for it: Nano's own header, tokenizer and template, 8 layers, small dimensions, random weights. On the processor and on Vulkan (the AMD chip) it loaded, read 3,154 tokens (past the 2,048 where its index starts to choose), wrote, went on from its cache, and worked with the 8-bit cache, with experts in RAM, with the expert cache and with an MTP draft. Its template took low, high and max and refused medium. This says nothing about answers or speed.
- The engine before and after, on the processor, temperature 0, two prompts of 150 tokens: Ling-3.0-tiny and Qwen4-35B-A3B Q4 wrote exactly the same text.
- Not run: a real Mistral 5 or Glimmer, an image with either, the CUDA build on an NVIDIA card.

**Not needed:** Splash's arguments and texts, `tools/model_compare.py` (it reads the command lines of the Mac app), the Mac's releases, and `ca0b606` (twelve models compared on the Mac, nothing in the app: there Nano was the best new choice, and Flash in 2 bits answered no better and three to four times slower; not measured on a PC).

Released as WinAIMagic 1.14.54 (2026-12-23) with a new NVIDIA pack (sha256 `cac64cc2…`): the second engine's CUDA build changed, so every NVIDIA PC downloads it again. It carries 1.14.44 and 1.14.51 too, which were never published. WinAIMagic Portable was started and listed the new models, and its processor and Vulkan engines ran the miniature model; the setup was not installed.

### Up to `4ddaf31` (Mac 1.14.23 to 1.14.51): the Studio, sharing, a fence around commands, search and memory

59 changes and 28 release commits. Per subject, with the Mac commits it comes from. What was run is what ran on the development PC (no NVIDIA card); a stand-in is a scripted model.

**The Studio** (`5d49fb7`, `2d16a86`, `8e71574`, `665d979`, `929a1b1`, `fe17895`, `4137884`, `a10bad1`, `387d384`, `2b63092`, `68fe7f3`, `4327a66`, `1ac6189`, `ff4010f`, `f122cb2`, `e3ac4f4`, `ad27f00`, `e37d29d`, `44732ee`, `f9663fc`, `f145c3a`), adapted:

- `StudioController` is `Chat/Team/StudioTeam` (without the screen or an engine: `IStudioHost` gives it those, so its 11 tests run on a stand-in), `StudioHarness`, `StudioRoles`, `StudioSprites` and `StudioTools` beside it; `App/StudioEngines` loads the engines and draws; `App/Views/TeamPage` holds the page, the team dialog, the bar above a Studio conversation and the strip of loading models.
- **Memory is the part that differs.** The Mac divides one pool. Here `MemoryPlanner.Team` gives the slots only to a model that lies whole in VRAM + RAM on the second engine: one that streams from the SSD, or runs on the main engine, does the team's work one by one, and the page says so. `MemoryPlanner.Second` puts the second model on the card when it fits beside the team's, else on the processor, whole in memory, else it is not offered. Computed: Qwen4 gives four agents 61,440 tokens each on a 16 GB card and two about 37,000 to 41,000 on 8 GB; its second model goes on the processor there, and beside it on a card of about 80 GB. With 32 GB of RAM and no card there is no room for a second one of that size.
- **draw_image** draws 512 × 512 beside the engines when the card or the RAM has room for it, waits up to ten minutes for that room, and refuses in words otherwise. The sprite converter is the Mac's.
- The director may not change files through the shell (`f122cb2`): the refused commands are PowerShell's (`Set-Content`, `Add-Content`, `Out-File`, `Tee-Object`, `[IO.File]::Write…`, a redirect into a code file) beside `sed -i`. A script it starts can still write: this keeps an honest model to its role, it is no fence.
- Text typed to a director whose engine cannot start stays in the input field. On the Mac it was lost.
- "Klaar" on a project is kept with the conversation (`StudioDone`): the word itself is taken out of the answer, so the page could never read it back. Worth a look on the Mac: `StudioView` looks for an answer that starts with KLAAR.
- The rounds show their age in the app's language; git gives it in English.
- Run with a real model on the development PC, without a card: Ling-3.0-tiny Q4 as the team, three slots of 65,536 on one engine, commands forbidden. The director started three agents in one answer, the three wrote at the same time, and two were refused a file outside their role, as meant. Seven minutes were too short for a finished file; Ling is too small a model for this work.
- Not run: a team with a model that can do the work, a team on a video card, the second engine beside the first with a real model, drawing beside the engines.

**The catalog** (`8e71574`, `362a305`, `c5610ba`, `6d4384b`): DeepSeek-V4.1-Flash-1214 Compact, Qwen4-35B-A3B IQ4_XS and Qwen3-Coder-Next Q4, with the Mac's files and hashes. None was loaded here; what fits where is computed. The IQ4_XS is worth its place on a PC without a card and 32 GB of RAM: it fits with a context of 65,536, where the Q4 gets 8,192. On an 8 GB card with 24 GB of RAM it fits and the Q4 streams.

**MiniMax's image files** had gone from the server: the first maker's repository answers 401, so every version up to 1.14.44 can no longer download them. The catalog now names a mirror at one commit, compared before with MiniMax's own model: the same 523 tensors by name, type and shape, and a piece at the start and in the middle of each byte for byte the same. The whole file was not compared and MiniMax was not run with an image. The Mac does not have MiniMax.

**The engine:**

- An engine whose graphics backend ran out of memory or was lost starts again by itself, at most three times an hour (`4327a66`).
- An error inside the stream is an error in the chat (`a10bad1`), and the gauge counts every busy slot and the Studio's second engine (`2b63092`).
- DeepSeek's context is counted at about 21,500 bytes a token beyond 64K (`8c65f41`): the Mac's measurement, an estimate here.
- `456659a` (room for other programs on the GPU) was here already: the plan starts from the VRAM that is really free and keeps a margin for the display. Its new figure for Qwen's experts was not taken: 16,000 bytes was measured here.
- `359f6f3` (stuck at 98% with address 0.0.0.0): 0.0.0.0 was asked at this pc's own address here already; now also `::` and `*`.

**The chat** (`e309ebb`, `d6aaf86`, `0fe8343`, `c15174d`, `d85dc6d`), taken over: going on past 200 steps, how far the engine is in reading a long conversation, no full read after another folder or a new day, and a summary asked after the conversation the engine already holds.

**Sharing and the owner's phone** (`8c679e8`, `0367669`, `1e90390`, `b52c82c`, `3383519`), adapted; the chat page itself (`web/index.html`) is the Mac's with changes:

- The server speaks HTTP itself on a socket, so it needs no administrator, no URL ACL and no ASP.NET runtime (29 MB). The app adds no firewall rule: Windows asks the owner once.
- A colleague's browser is a private window of its own; in the owner's he would be logged in where the owner is. A picture from elsewhere in an answer is a link on the page: loading it could carry something out in its address. **Worth a look on the Mac.**
- A colleague's empty conversation never becomes the owner's new one, so the owner's folder does not go to him, and a folder that is no longer shared closes for the conversations that had it.
- A colleague's conversation writes no lessons in `WINAIMAGIC.md` and does not make that file: it would do so without anyone's yes, and the owner's own conversations in that folder follow it. Seen with a real model on the release build. **Worth a look on the Mac**, where `learn` runs for the chat page too.
- What a phone writes to the Studio's director or an agent goes to it as that role.
- As on the Mac, an approved command of a colleague ran as the owner's user. Since 1.14.57 the shared chat has no commands here (see above).
- Run against 127.0.0.1 only, with the page in a real WebView2. Not run: the real network and the firewall's question, a phone, Tailscale, VS Code, a real model.

**The fence around commands** (`4407488`, `8856844`, `82c731e`), redesigned, because Windows has no sandbox-exec and the app has no administrator rights:

- A command runs as the user, one step below the normal integrity level (0x1800, between low and medium). Windows then refuses it every change to a file, registry key or program of the normal level, also through a script or a program it starts. The work folder gets a label of that level, and so do a temp folder and build caches of the app's own.
- **The labels are a change to the user's folder.** They change nothing for the user's own programs. They go when the fence is switched off, or when the folder was not used for a month. Uninstalling the app leaves them. A folder on a network drive, a whole drive or user profile, a folder with the app's own data, or one with more than 200,000 files is not marked: commands run there without the fence, and the result and the settings say so.
- **What it does not do, and the Mac's does:** it does not close reading or the internet. The words of a command (and of system_read) are checked for places with keys, passwords, browser profiles and mail; a script can get around that. So the Mac's switch for the internet is not here, and remembering something always counts a command as one that may have read the web.
- `.git/hooks` and `.git/config` are closed to commands, and what a new repository brings is switched off beside it as `….winaimagic-off`. write_file and edit_file do not write in `.git`.
- **On by default**, because of what was run behind it on this PC: PowerShell, git (also a clone over https), Python with pip and venv, node, npm and vite, dotnet, CMake with MSVC, tar, robocopy, a local web server, pygame and tkinter windows all work. winget, ping, apps from the Store started by a command, Git Bash while another window of it is open, and a headless Edge or Chrome without `--no-sandbox` do not. A document, a folder or a web address opens through the app. A restricted token with an entry in the folder's rights, the first plan, broke pip, venv, node's child processes and git over https.
- Measured here, per one-line command (median of 5, other work running): 0.46 s without, 0.65 s with the fence, 0.69 s with the fence and snapshots in a folder of 5,000 files. The first snapshot of a folder takes about 1 s per 1,000 files, once.
- Still open: a drive with FAT32 or exFAT has no labels and stays writable; files in the project that the user's own git settings point to (husky, `core.hooksPath`) are not protected; a hook in a repository that the command makes is looked at after the command, not during it. Not run: git push with a stored login, the app as administrator, go, cargo, gradle, uv, yarn, bun and deno.

**Files that can be put back** (`f899fd8`), adapted: a store of the app's own with each content once, compressed, under its SHA-256, so git is not needed. A file above 50 MB is not kept; a folder with more than 20,000 files or 1 GB gets a snapshot only of what the model writes itself. Putting back never follows a link out of the folder, and never removes something that is not in the snapshot made just before.

**Programs left running** (`cbb8098`), adapted with a Job Object per command. What a Studio agent leaves stops with its task, its next program or the app. In a chat a program without a window (a server) stops the same way; one with a window stays the user's until the model starts that same program again.

**Search, memory, colours, settings, logs** (`285acfd`, `cd0250c`, `9b8b18b`, `c1ac7dc`, `edaa8c2`, `e109554`), taken over, with:

- Microsoft.Data.Sqlite for the index; a damaged index is thrown away and made again. A memory's file name is never a device name of Windows (con, nul).
- What slows the model down (`e109554`) is measured here with Windows' own counters: another program that pushes the model out of the VRAM (named), RAM that runs out, the battery, a charger that cannot keep up, energy saving, a power plan that holds the processor back, and a processor that runs below its speed. The temperature of the card is not read. The watching was tested on described PCs; only a PC without a battery and without a card of its own was there to run it on.
- The Logboek page was here already; it now also has the app's own log, the run before, and all logs in one zip.

**Not taken over:**

- **Supertonic 3** (`36caba2`, `34327db`, `93ddebf`): the Mac's commit says to wait until the owner has heard it there. On Windows it would mean the ONNX files, ONNX Runtime as a new part of the setup (or a download) and the same licence window.
- "Experts rechtstreeks van de SSD lezen" (`c5610ba`, `71f9385`): macOS only (F_NOCACHE). Splash (`044c1de`, `2c4b3e3`): Apple silicon only. Research notes and releases.

Built as WinAIMagic 1.14.51 (2026-12-22), the Mac's number, with 1.14.20's NVIDIA pack again byte for byte (sha256 `07fee7e6…`): no engine changed, so an update from 1.14.20 or later keeps the engines it has.

### Here first (after 1.14.22): why a model did not start, and the Logboek page

The owner: with no NVIDIA pack installed, starting Qwen4 showed only "fout" after the model's name. The pill at the top (`%@: fout`, the Mac has the same text) said nothing more; the reason was only on the Models page and in the chat's banner.
- The pill now says `<model> startte niet · <the gist>`, with the whole message as its tip, and its menu has **Waarom? Bekijk het Logboek**. The chat's model chip and the Live page's pill give the reason too.
- An engine that exits on its own says what a Windows crash code means (`EngineFailure`): 0xC0000135 a DLL not found, 0xC000007B a DLL that does not fit, 0xC0000142 a DLL that could not start, 0xC000001D an instruction the processor lacks, 0xC0000005 / 0xC00000FD a crash, 0xC0000409 an abort, 0xC0000017 / 0xC000012D not enough memory; with the code in hex and the last error line the engine wrote (never the command line). Before it was `Engine gestopt (code -1073741515): <the last line>`, often the command it started with.
- A missing engine file for the chosen backend says what the backend says: on an NVIDIA card before the NVIDIA pack, "Het NVIDIA-pakket is nog niet geïnstalleerd: zie Systeem." instead of "Installeer WinAIMagic opnieuw." `BackendChoice.PackMissing` tells the app when the limited mode is because of that.
- **Logboek** in the sidebar (its icon turns pink while an engine failed). **Nu**: what fails now with its reason and **Opnieuw**, an image or speech problem, a model that cannot start yet, and the engine the app chose (with **Naar Systeem** when the NVIDIA pack is missing). **Logbestanden**: engine.log, engine-fast.log, image.log, speech.log and crash.log, each a tab with its number of errors; a line per row with an icon per kind (`LogLine.Kind`: error, warning, command, the app's own, stack detail), errors on a red band; only errors and warnings at a click; copy, open the file, open the folder. `LogFollower` reads the end of a file and then only what is new, so a loading model's lines come in at the bottom; a file the engine writes anew starts again.
- Tests: AWindowsCrashCodeIsSaidInWords, ALogLineHasAKind, TheLogFollowerReadsOnlyWhatIsNew, ACrashCodeIsSaidInWords (a fake engine exiting with 0xC0000135), WithoutTheNvidiaPackTheEngineSaysSo. UI check in a debug build with `--data`, sample logs and `--fake-state=failed`, seen as pictures: the pill, the Logboek page (the Nu card in pink with three problems, the tabs with their error counts, the lines with icons and bands), the chat's banner with the reason and the pink Logboek icon in the sidebar. Through UI Automation: the filter (13 lines to 6) and a line appended to engine.log appearing with the counts. Screen captures of the window came out black on this PC, so a debug build now draws itself to a PNG with `--shot=file.png[;seconds]` (RenderTargetBitmap; menus and tooltips are not in it). Not run on a PC with an NVIDIA card: the owner's real error is not known here.
- For the Mac: the pill's `%@: fout` and a Logboek page would help there too; macOS has signals instead of these codes.
- Built as WinAIMagic 1.14.44 (2026-12-14), on the owner's choice, before the Mac's work after `9b012bd` is taken over: the Mac was at 1.14.43 (the Studio with a team of agents, sharing with colleagues and VS Code, settings with a sidebar, a few chat points), so this side takes the next number. The marker stays at `9b012bd`; the next take-over starts there.

### Up to `9b012bd` (Mac 1.14.21 and 1.14.22): typing while the model works, a chat that does not jump

- **Typing while the model works** (`2f268fb`, taken over). `ChatClient.Queue`/`Queued`/`TakeQueued`/`Unqueue`/`SendNow`/`Joined` as on the Mac: a message typed while the model works waits above the input field (a clock, ✕ back to the field, **Nu sturen**), goes into the conversation at the start of the next round of steps (right after the last tool result, so the model reads it with that result), takes the place of the app's own nudge, or goes as the next question after the answer; several go as one question. Nu sturen stops the run (a step waiting for approval is refused) and sends once it has stopped; after Stop or an error the input field takes back what waited. Enter and Escape no longer answer an approval card while the field holds text (before, Enter was off only with the field focused and Escape always answered). Tests: the Mac's five (QueuedMessageTests) plus AWaitingMessageReplacesTheNudge. UI check in a debug build with `--data` and `--fake-engine`: the waiting box showed under a running "traag stappen" and its message went in right after the step's result; with the approval card up and text typed, Enter queued the message and the card stayed; Nu sturen stopped the steps and the waiting message went as the next question; after Stop the input field held the waiting message again. As on the Mac, an automatic message with an image (view_image) stays when a waiting message follows it.
- **A chat that does not jump** (`cde5e3c`, adapted). The folded long answer (`LongText.Folded`) had the same cause: its end moved with every character, so the answer grew and shrank a line while it was written. Its end now starts at a multiple of 1,000 characters, as on the Mac. Test: TheEndOfAGrowingTextDoesNotMoveWithEveryLine. The line above the chat does not apply here: it is a grid row of single-line texts (the model's name does not wrap) with a sparkline of fixed width, so a narrow chat cuts it off at the right instead of making it taller. Not measured in a window beside the files panel.
- Not needed: `d9f194c` (Qwen4 measured on the M4 Max: 65 tok/s in the benchmark, MTP slower on its Dutch story by 8% and faster on code and thinking, which agrees with `2acecad` here), `0afc0cf`, `e7689ff`, `37cfc43`, `f0dcfcc`, `9b012bd` (the Mac's release notes, numbers and zips). WinAIMagic takes 1.14.22 with this.
- The open question about Looped-Qwen3.8 on Splash is not answered yet (`e7689ff`: it is for the M4 Max).

Released as WinAIMagic 1.14.22 (2026-12-09) with 1.14.20's NVIDIA pack published again byte for byte (sha256 `07fee7e6…`): the CUDA engines did not change, so an update from 1.14.20 or 1.14.21 keeps them. The 1.14.21 release was removed, its tag kept.

### Up to `51be8fb` (Mac 1.14.21): the Mac took over Qwen4 and 1.14.21

`51be8fb` takes over WinAIMagic `64431fd` … `2eb139f` (Qwen4-35B-A3B with patch 0003, its template efforts, the engine's own release number, version 1.14.21), so nothing in it is new here. Its one note for the PC: Qwen4's template also accepts no effort at all (it takes high), so a request that sends only `enable_thinking` needs no change; that holds here too. Its Qwen4 tests are in the test list; the ones on the Mac's own fit and MTP file are checked by hand (Qwen4Tests here computes the plans per PC).

### Here first (1.14.21): no MTP on the processor alone

On the owner's request, measured on this PC (Ryzen 9 4900H, 8 threads, no card) with Qwen4-35B-A3B Q4 and the app's arguments, thinking off, two runs of 300-400 tokens each, in tok/s for ngram-mod alone / MTP with ngram-mod: Dutch prose 9.3 / 7.6 (34% of the drafts accepted), English prose 9.8 / 8.9, new code 9.3 / 10.8, changing a file 19.9 / 19.6. `LlamaEngine.Arguments` now gives MTP only to a plan with layers on a card that fits in VRAM + RAM; on the processor alone ngram-mod runs alone. That also closes a gap: without a card a model larger than RAM has no expert cache, so the old test (`ExpertCache == 0`) gave it MTP while it streamed from the SSD. Test: NoMtpOnTheProcessorAlone. Not needed on the Mac, which always computes on its GPU. Qwen4 is the only model with MTP that runs on the second engine on an ordinary PC without a card; Qwen3.8 would need about 96 GB of RAM, and GLM runs on the main engine, which needs an NVIDIA card.

Released as WinAIMagic 1.14.21 (2026-12-07) with 1.14.20's NVIDIA pack published again byte for byte (sha256 `07fee7e6…`): the CUDA engines did not change, so an update from 1.14.20 keeps them. The 1.14.20 release was removed, its tag kept.

### Here first (1.14.20): Qwen4-35B-A3B

No new Mac commits after `26276fc`. On the owner's request ("Qwen4 is uit, voeg deze toe als model, ook in de mac versie"), this adds a model the Mac has not got yet:

- **Qwen4-35B-A3B Q4** (unsloth UD-Q4_K_XL in two parts, 36.2 GB, Apache 2.0, pinned at `85a5118`, vision mmproj-F16 of 0.9 GB): architecture `qwen4exp` (Qwen3.8-Flash-Next's), 41 layers with experts (40 and its MTP layer), mtp `builtin`. From its headers: `memory` 24.71 GB, `dense` 2.76 GB, and 11.52 GB of `per_layer_token_embd`, which GGUFIndex already counts as Engram: it stays on the SSD, read row by row (`lazy read enabled` in the engine's log). Not recommended (`"recommend": false`) until it has run on a card.
- **The second engine gets patch 0003**: the engine part of upstream `74e7f4465` ("model: qwen4"), which b12828 does not have. Without it the engine stops on the pre-tokenizer "qwen4". It also parses Qwen4's compact `<think></think>` and its `tool` role. It touches only `common/parsers/qwen3-coder.cpp`, `src/llama-vocab.cpp` and `src/models/qwen4exp.cpp`, none of which 0001 or 0002 change, so it applies to plain b12828 as well. Built here for cpu, vulkan and cuda; run here on the processor only.
- **Qwen4's template has other thinking efforts**: xhigh, high, low and off only, and it stops on any other effort ("Unexpected reasoning effort") and on an effort beside `enable_thinking=false` ("Conflicting thinking settings"). Measured on its engine: the app's old values (medium; any effort with thinking off) gave a template error (500), the new ones work. `ChatClient.IsQwen4` (family qwen, name starting with Qwen4) and `TemplateKwargs(qwen, qwen4)`: Laag low, Gemiddeld and Hoog high (its own default), Maximaal xhigh, thinking off `off`. Qwen3.6 and Qwen3.8 get what they got. Test: Qwen4GetsOnlyTheEffortsItsTemplateKnows.
- **Plans computed** (Qwen4Tests, never "too big"): a 16 GB card with 32 GB of RAM holds 8.6 GB of its experts and fits; an 8 GB card with 32 GB fits with all experts in RAM; 8 GB with 16 GB, and no card with 16 GB, stream from the SSD; no card with 32 GB fits (8K of context in the computed plan). KV stays at 36,000 bytes per token for `qwen4exp` (Qwen3.8's figure): Qwen4 measured 25,600 here (400 MiB at 16K in 16 bits: 10 full-attention layers and their indexer keys) plus 63 MiB of fixed recurrent state, so the plans are on the safe side.
- **Measured on this PC** (Ryzen 9 4900H, no NVIDIA card, 31 GB RAM; the app chose the processor and 32K context, without vision for lack of room): load 28 s; the app's chat answered "Wat is de hoofdstad van Australië?" with Canberra after thinking, 9.9 tok/s, prompt 29 tok/s. On its engine: English correct, a tool call parsed and its result used, and with the vision file the text and shape of the test picture right. Writing a Dutch text of 250 tokens: 10.0 tok/s without MTP, 8.4 with (36% of the drafts accepted). Not measured: a card, the NVIDIA engines, Vulkan.
- Released as WinAIMagic 1.14.20 (2026-12-06) with a new NVIDIA pack (sha256 `07fee7e6…`); the 1.14.19 release was removed, its tag kept. Compared per file by CRC with 1.14.19's (which is 1.14.17's): only the second engine's `llama-server.exe` and `ggml-rpc-server.exe` differ; the main, image and speech engines and cuBLAS are identical. This PC has no NVIDIA card, so the new CUDA programs have not run on one. Its `llama-server.exe` started here, found no CUDA device and ran Qwen4 on the processor: every effort the app sends was accepted and medium refused, English was right, and a tool call and its result worked. The Vulkan build saw the AMD chip (Radeon, shared memory) but ran out of its memory with Qwen4 loaded, even with no layers on the chip, so it did not run here.
- For the Mac: copy `engine/llama-patches/0003-qwen4.patch` into its `patches/` (the same b12828), add the catalog and vision entries as they are here (same files and hashes), and give Qwen4 the template efforts above. Measure its own numbers; none of the above is the Mac's.

### Up to `26276fc` (Mac 1.14.18 and 1.14.19): Splash on the Mac, and two small points for the PC

The Mac's two releases are about Splash, a second engine for Apple silicon (M3 or newer) only. Two of its commits asked the PC to adapt something:

- **Taken over:**
  - `453d96f`, in part: the load bar of "Gekozen model" on the Modellen page follows the gauge in the pill beside it. Both read the engine's progress with its clock, but the bar was redrawn only when the engine reported something, and it says little while it reads 20 GB, so the bar stood still while the gauge went on. The bar now takes the gauge's value on each of its ticks (five a second). Seen in the released 1.14.19 on this PC (no NVIDIA card, Ling-3.0-tiny Q4 on the processor, its own data folder): read through UI Automation every 0.2 s, the bar went along with the pill's percentage on every reading (at most one of the gauge's ticks apart, as the two are read a moment apart), while loading (3% to 65% in 6 s, then the model was active) and while unloading (15% to 40% in 1.4 s). The window's screenshots came out black, so the check rests on those readings.
  - `cb89dbc`, the pipe only: every place in the app that reads a program's redirected output was checked for waiting before reading. None does: ChildProcess and CommandRunner read on a thread of their own from the start, DeveloperTools starts reading before it waits, McpClient reads both streams all along, and the UAC steps redirect nothing. The two `Junction` helpers of the Chat tests waited without reading (harmless with mklink's one line); they now read first. The fake servers write nothing after READY.
  - `ae37491`'s test names: the Mac took over Inkling-2-Mini from here with tests of its own names, so LoopedModelTests now uses them (TheLoopIsReadFromTheHeader, LayersOutsideTheLoopGoToTheProcessorFirst, LayersThatAreNotTheFirstOnesAreNamed), with the Mac's extra checks: the KV per token, a model without a loop, and `--n-cpu-moe` when the layers in RAM are the first ones.
- **Not needed:** `7ac3ba9`, `0df489a`, `0dc98ae`, `151ae19` (Splash itself; the Mac stopped sending the model name because Splash refuses a name it does not serve, which concerns only Splash), `e780da1` (a SwiftUI test aid), the Splash badge of `453d96f`, the rest of `cb89dbc` (Splash's measurements and its runner), `fd1f6a4` and `5a0b43f` (Splash, MTPLX and Qwen3.8-Flash-Next on Splash, measured on the Mac), `51619f8`, `e69a92a` (the owner's Mac build), `deb166a`, `26276fc` (the Mac's releases). Apart from those test names, `ae37491` and `86fc7b0` take over WinAIMagic's own 1.14.17 and answer the questions above.
- Released as WinAIMagic 1.14.19, the Mac's number (1.14.18 is skipped here). Its NVIDIA pack is 1.14.17's, byte for byte: this PC has no NVIDIA card, and only the second engine's two CUDA programs had been rebuilt here (for their version line), never run on a card. The same sha256 lets an update keep the engines it has.

### Here first (1.14.17): Inkling-2-Mini and the second engine on b12828

No new Mac commits after `7702cf5`. On the owner's request ("Magnitude and Inkling mini" for both versions; Magnitude turned out to be an engine, not a model, so only Inkling-2-Mini), this version adds a model the Mac has not got yet:

- **The second engine moves from `ddf48f8` to release b12828 (2026-11-28)**: v1.1.0 brought Inkling 2 Mini's looped layers. The patches were rebased: 0001 (DeepSeek's split Engram) with both sides' Engram fields; 0002 (expert streaming) from the Mac's rebase on `2cbe0ec`, keeping upstream's new lookup (`llama_moe_cache::build_lookup`, which took over the CPU part) and adding only the guessed read-ahead, the parallel uploads and the warm start, with the Windows prefetch that was 0003 and a `MAX_PATH` fallback (upstream no longer defines `PATH_MAX` on Windows); 0004 (Ctrl-Break) is upstream's own now. Measured on this PC, old against new engine, the app's arguments: Ministral-3-8B 68.5 -> 68.6 tok/s, Qwen3.6-35B-A3B 35.9 -> 37.0 tok/s, prompts the same or faster; the texts differ slightly (new kernels). Not tested: DeepSeek's Engram and streaming from the SSD (no such model on this PC).
- **Inkling-2-Mini Q4** (unsloth UD-Q4_K_XL, 17.6 GB, Apache 2.0, pinned at `8078d14`, vision mmproj-F16): `memory` and `dense` from its headers (17.62 and 1.82 GB), KV 32,768 bytes per token in 16 bits (8 full-attention layers, measured: 512 MiB at 16K). Never recommended. Measured with the app's arguments on the 5060 Ti: load 8 s, 13.4 GB VRAM, prompt 565 tok/s, writing 25.4 tok/s, a one-line change 43.4 tok/s with ngram-mod; correct Dutch answers and a correct picture.
- **A looped model keeps its loop on the card** (`GGUFIndex.Loop`, `MemoryPlanner.RamOrder`): the experts of the layers outside the loop go to RAM first, passed as `--override-tensor` instead of `--n-cpu-moe`. 10 layers in RAM: layers 0-9 20.0 tok/s, layers 0-5 and 18-21 26.5 tok/s. Tests: LoopedModelTests.
- **Inkling never gets a thinking budget of 0**: with 0 it wrote its template's own tokens instead of an answer, and with thinking off in its template it still thinks; with thinking off it gets 64 tokens (`ChatClient.InklingLeastThinking`). Test: InklingNeverGetsABudgetOfZero.
- For the Mac: its engine needs the same move (Inkling 2 Mini's Metal path is in v1.1.0, with later Metal fixes); its patch 0002 on `2cbe0ec` merges onto b12828 as described above.

### Up to `7702cf5` (1.14.16): Qwen's sampling, trimmed tool output, ngram-mod without MTP, Compare, long skills, the browser in the background, Portable

Measured on this PC (RTX 5060 Ti 16 GB, 128 GB RAM, the main engine of the package, temperature 0):
- Ministral-3-8B Q4 whole on the card: a one-line change in a long file 67.6 tok/s plain, **477 tok/s with ngram-mod**, the same text; a story 69.7 either way, a rename everywhere 67 -> 65.
- Qwen3.6-35B-A3B Q4 with the app's arguments (21 expert layers in RAM): story 34.6 plain, 35.3 with ngram-mod; the one-line change 35.3 plain, **45.2 with ngram-mod**, the same text. Unsloth's file with the MTP layer (sha256 as in the Mac's catalog): 38.6 (story) and 45.3 (change) with MTP 2 + ngram-mod.
- `--poll 0` with Ministral on the card: no difference here; the engine used one core either way (69.7 tok/s).

- **Taken over:**
  - `f94d0df`: a finished answer (KLAAR, or no next step announced) ticks off every step of the list (`WorkSteps.Finished`). Tests: AFinishedTaskTicksOffEveryStep, TheModelsStepListIsKept (now all done). The blank chat was a SwiftUI LazyVStack problem; the WinUI list was not changed.
  - `91cb8c8`: at 80% of the context old tool results (before the last 8 messages, longer than 1,200 characters) go to the model with their first 600 and last 200 characters, when that brings the conversation to half of the context; only otherwise the model summarizes (`ChatClient.TrimOldResults`, `ChatMessage.Trimmed`). Help (nl, en). Not run in a real full conversation.
  - `d9c31a4`: for Qwen (the family of the model that answers, `ChatClient.ModelFamily`) top_p 0.95/0.8, top_k 20, min_p 0; reasoning_content of the steps since the last question with preserve_thinking false; "max" sent as "high". Conversations of 1.14.13 and older keep empty thinking (`Conversation.ThinkingKept` null). Tests: QwenRequestTests (EarlierThinkingGoesBackWhenKept, AnOlderConversationKeepsSendingEmptyThinking, MaximaalBecomesHighForQwen, QwenGetsItsOwnSampling). Answer quality not measured.
  - `ffff5ba`, adapted: ngram-mod alone for a model without MTP (or with MTP off) that fits whole in VRAM + RAM (`plan.FitsInMemory`, no expert cache); the switch no longer greys out without MTP. Measured here, see above. Caption, help and translations without the Mac's "four times".
  - `2144748`, `3b96e58`, `5a0f173`: Compare gives the user's own model back afterwards (`BenchmarkRunner.AfterRun`), and before each model, with no engine running, waits up to 20 s for the GPU (the busiest engine, as Task Manager counts it) to fall under 50%; a result measured with a busier GPU gets the warning under the table (`BenchResult.OtherGpu`). Tests: BenchmarkRestoreTests. The 50% is the Mac's; not measured on a PC, and not seen in the app.
  - `b10dd36`, in part: a skill takes at most 0.8 characters per token of context; a longer one keeps its start, the headings of the rest (at most 80) and its file's path, with PowerShell commands to read a section (`Skills.Shortened`, also for skills the app loads by itself). Tests: SkillSizeTests. The KV per token of qwen35moe stays 16,000 here (measured on the 5060 Ti), not the Mac's 22,528.
  - `4102c2e`: the model's browser window starts minimized in the taskbar and comes forward only at a password, PIN or payment field (`IBrowserHost.Reveal`); the instruction and browser_open steer looking up and downloading to web_search, fetch_url or curl. Help (nl, en, Agent). Not seen in the app.
  - `7702cf5`, adapted: **WinAIMagic Portable** (`Support/Portable.cs`), on the `portable.txt` mode that was there. Everything in WinAIMagic-data beside the exe (or `data` of an older copy): settings, conversations, models, engine memory, Werkmap (the default work folder), Documenten, Afbeeldingen, the connectors' secrets (a DPAPI file instead of the Credential Manager). Offline at the first start (web search, browser, mail, controlling programs, Telegram, heartbeat, cluster network off), port 8090, no Windows notifications (the tray balloon instead), no Start with Windows, "USB · E:" in the sidebar (orange with the fallback to %LOCALAPPDATA%\WinAIMagic Portable when the drive cannot be written). `scripts/package.py --portable` builds WinAIMagic-Portable-<v>.zip with `installer/portable/LEESMIJ.txt`. Tests: PortableTests. Not done: signed binaries (no certificate), so Defender's rule against unsigned programs from USB blocks it where an organization turns that rule on; not run from a real USB drive; Windows itself still keeps traces such as recent programs.
  - `35a22fd`, `bce4561`, `7702cf5`: version 1.14.16.
- **Not taken over yet:**
  - `6b9edcd`, `8274827`: Qwen3.6 and its Heretic with the MTP layer. Measured here (above): +9% on plain writing, nothing on code changes, for a 22.7 GB download for whoever has the file now. Left to the owner.
  - `7b7fc7d`, `54ab91e`, `bb0eee7`: Qwen3.8-27B Q8 (29 GB, dense). On a 16 GB card most of it would run from RAM; not downloaded or measured. Left to the owner.
- **Not needed:** `0bb8ac1` (`--poll 0`: no difference measured here; its GGUFIndex fix is the Mac's own code), `8d8aed2` (Finder icon), `16f91cd`'s successor in `f94d0df` (SwiftUI only), `55f6a34` and the background part of `5a0f173` (the Mac's glass and SwiftUI redraws; the WinUI background takes no live input unless "Bewegende achtergrond" is on, and the mark, ring and edge are composition animations), `d76b984` (the Mac considering 89f9784). Research only: `8ae899e`, `f475aa2`, `dd87fe2`, `cc99e37`, `dca4997`, `9971aaf`, `ae87d87`, `9df3a31`, `ce83263`, `f066f49`, `95f278c`, `9c3cb05`, `1e2d2c6`.

### Up to `16f91cd` (1.14.13): pictures that stay, a stopped answer kept, saves on the way, notes on repeated errors and rewrites

- **Taken over:**
  - `889e9b5`: every picture the model looked at stays a picture for the rest of the conversation; only the last 3 used to, and each new look turned an old one into text far back, so a hybrid model read the whole conversation again (on the Mac 82K-149K tokens, 3-11 minutes). A conversation saved by 1.14.12 or older keeps its older looks as text (`ChatMessage.LookAsText`, set once at load by `Conversation.KeepLooksAsSent` when `looksKept` is missing; here through `IJsonOnDeserializing`, since a C# initializer would fill the missing field). Tests: APictureTheModelLookedAtStaysAndANewLookChangesNothingBefore, AConversationOfTheOlderVersionSendsWhatItSentBefore, ANewConversationKeepsItsLooks. The old test OnlyTheLastPicturesTheModelLookedAtAreSentAgain is gone. Not measured here with a real hybrid model.
  - `c6dcf2c`: the save of the conversation's place in the engine after an answer sat inside the try, so a stop skipped it; it now runs after the catch. A failed save stays to do (`SlotKeeper.SaveCurrentLocked` sets `unsaved` back). Test: AStoppedAnswerIsSavedAndAFailedSaveIsTriedAgain (against fake_engine.py). Not tried with the real engine.
  - `a0af8ad`: the conversations are saved at the top of each tool round, at most every 10 s (`ConversationStore.SaveOnTheWay`). Measured here: a 4.2 MB conversations file (410 messages) writes in 9 ms (debug build). Tests: ALongAnswerIsSavedOnTheWay (reads the file while the answer runs), WritingALargeConversationsFileIsQuick.
  - `a8c1679`: the same error three times in one answer gets a note on that tool result (`RepeatedErrors`). Adapted: the generic lines are also c64kbuild.py's `FOUT:` lines and PowerShell's `+ CategoryInfo` / `+ FullyQualifiedErrorId`; "is not recognized" and "cannot find" count as error lines; a folder is left out with `C:\` and `\` paths too. The Mac's second fix (the last step of a round not stored done) was not needed here: the step was already stored with its output; ALongAnswerIsSavedOnTheWay and TheThirdSameErrorTellsTheModel check it. Tests: TheTerminatorErrorIsRecognizedWhereverItMoves, OtherErrorsAndGoodBuildsDoNotCount, TheNewBuildOutputTheCheckerAndPython (with PowerShell's output), TheThirdSameErrorTellsTheModel.
  - `400dd33`: the third whole write of a file without a command that names it gets a note (`UntestedRewrites`). Tests: ThePatternOfTheTerminatorRun, AFileCountsAsRunWhenACommandNamesIt (with PowerShell commands), TheThirdWholeWriteWithoutARunTellsTheModel. Help (nl, en): "Als dezelfde fout steeds terugkomt", with c64kbuild.py as the example. Neither note was seen with a real model.
  - `8d63eb0`, adapted for PowerShell: `SystemTools.Words` refuses the typographic quotes (‘ ’ ‚ ‛ “ ” „; PowerShell closes a ' on a ’, so `Get-Content '‘; Remove-Item x ‘'` passed the check and would have run Remove-Item), control characters other than tab, Unicode spaces and invisible characters, and reads the dashes – — ― as -. Test: TheShellReadsACommandAsTheCheckDoes (14 commands). The zsh cases (backslash, braces, assignment) do not apply to PowerShell.
  - `5c355e1`, in part: the help topics are read once per language (`HelpCenter.Topics`). The rest was already so here: streamed text reaches the conversation at most every 0.1 s (`StreamThrottle`, `AppState`), and the turning mark, edge and ring are storyboards on the composition thread. Measured here with the debug app and the fake engine writing 4,000 lines of code: 0.83 s of CPU in 8 s (10% of one core), 6% idle. Not measured with a real model.
  - `eb08a1f`: version 1.14.13.
- **Fixed here, from 1.14.12's watching along:** the start of a command is taken from the clock the file system stamps files with (`WorkspaceTools.FileClockNow`, steps of about 15 ms); with the precise clock a screenshot made right after the start could look older, and the two screenshot tests failed in a full test run.
- **Not needed:** `16f91cd` (the chat already jumps to the end without animation here, and a ScrollViewer cannot stand past its end; not seen on Windows). `ba25414`, `ab87017`, `1a063f5`, `742e5a1`: measurements of the Mac's engine on Metal.
- **Open (research, no code):** `73df3f2` and `148a19b` suggest trying llamAmpere and a requantized Flash-Next on an RTX card; not measured on this PC.

### Up to `089c43c` (1.14.12): watching along, and the chat no longer scrolls into empty space

- `4443d5b`: while the model works only the newest text in the answer card is whole; an earlier text shows its first 3 lines (without a code fence) and "… N tekens verborgen · Toon alles", the same for the texts in the opened fold of a finished answer. On the Mac three rounds of assembler made the card 8,876 points high and it shrank by thousands when a text left the 14 live parts. Taken over in `AnswerPart.NewestText` and `AnswerPart.Preview` (the logic) and `PartView` (shortened). Tests: OnlyTheNewestTextIsShownWholeWhileTheModelWorks (here: which text is whole and that the others are three lines; the Mac measures the real view), APreviewIsTheFirstLinesWithoutTheCodeFence. Checked in the app with the fake engine's script `meekijken` through UI Automation: an earlier text shows "… 2.864 tekens verborgen · Toon alles", the three screenshots are buttons under the folded work, and the conversation saves them. The window captures came out black, so how it looks was not seen; the height of a real long C64 task was not measured here.
- `98c1fb4`: after run_command the app looks for pictures the command made (the work folder two folders deep, changed since the command started, and image paths named in the command or its output, quoted paths with spaces, `%TEMP%` and `$env:TEMP` too). The newest 4 get a small copy (at most 360 pixels, JPEG 0.6) on the step (`ToolActivity.Images`), shown in a row under the step line; after the answer a row of at most 8 under "Gedachtegang en N stappen"; a click shows one at 540 with its file name. Adapted: no 1-second margin on the file time (NTFS keeps 100 ns; with the margin a screenshot of the step before showed again). Help: "Meekijken" / "Watching along" in the chat page. Tests: TheImagesACommandMadeAreFound, TheChatCopyIsSmall, EachPictureShowsOnceWithItsNewestCopy, AnOldStepWithoutImagesStillLoads, plus APathInTempIsFoundThroughItsVariable and AScreenshotACommandMakesShowsWithItsStep (through the chat client). The Mac's view height test AFinishedAnswerShowsItsScreenshotsUnderTheFoldedSteps is not taken over: no UI test host here.
- `d38ac5f`: takes over WinAIMagic 46c0d7a; its help sentence differs here on purpose ("tot ruim een GB", measured on this PC). Nothing to do.
- `089c43c`: the Mac's release 1.14.12. The version here is 1.14.12 as well.

### Up to `475ef67` (after 1.14.10): the right C64 skill, the answer in view, ngram-mod

- `475ef67`: the skill the app loads by itself. Two words next to each other also count as one ("kick assembler" is "kickassembler", "commodore 64" is "c64"), a word of six letters or more inside a longer one counts, and the name word found must be the skill's own, not shared with another skill's name. Taken over as on the Mac (`Skills.QuestionWords`, `Skills.Matching`). Tests: AnAssemblerQuestionLoadsTheAssemblerSkill, WithAllSkillsTheRightC64SkillLoads, TwoWordsTogetherCountAsTheirName. On the test PC there is only the owner's BASIC skill, so an assembler question still loads that one: the rule picks between two skills on one subject, and there is no assembler skill here.
- `e080175`: a finished answer keeps its last text in view with at most two steps after it (the learning step "WINAIMAGIC.md bijgewerkt" folded the answer away). Here in `AnswerPart.TailStart`. Test: TheAnswerStaysInViewWithAStepAfterIt. Not seen on screen.
- `0909551` and `b834de4`: `--spec-type draft-mtp,ngram-mod` beside MTP, with the switch "Herhaalde tekst sneller schrijven" (on by default, greyed out without MTP, `NgramMod` for the model). Taken over as on the Mac, in `LlamaEngine` and the settings. Test: MtpFollowsTheSettingAndTheCache (the Mac's testMTPComesWithNgramModOnlyForAModelInMemory). Not measured on a PC: the Mac asked for a measurement first, but the test PC has no model that runs MTP on the main engine (Qwen3.8-Flash-Next is not downloaded; GLM-5.3 compact 24 runs on the second engine). The main engine here knows `ngram-mod` (its --help). Left out: the Mac's `tools/spec_bench.py` and its RESEARCH.md section.

### Up to `985eac3` (1.14.10 and after): the code review fixes, Documents' cover, long sections and sources

- **Taken over:**
  - `38b5413`: read_file ignores a tail of 0 or less and takes a limit of at least 1 (here it gave an empty answer, on the Mac the app stopped). The lessons asked after a task go with the same template settings as the answers (`ChatClient.TemplateKwargs`; thinking is stopped by the budget only), so the engine does not read the whole conversation again. A picture in a conversation while the engine runs without vision goes as a line of text, and Telegram says it cannot look at the photo. A second Telegram message that came in while the model loaded now gets "nog bezig". A stop saves the conversation only when the engine is idle (`SlotKeeper.EngineBusyAsync`, GET /slots), and after the stop nothing more is saved (`WillStop`); quitting does the same. An engine address typed in Settings that makes no URI falls back to this PC, and IPv6 gets brackets (`EngineBase.Url`). The help says that another thinking level mid-conversation makes DeepSeek read it once more. The Mac's fake_engine.py (GET /slots, /kwargs, the DRIE script). Tests: WorkspaceToolsTests.ANegativeTailOrLimitDoesNotStopTheApp, SlotKeeperTests.TheLessonsAskedAfterATaskKeepThePromptsStart and AStopDoesNotWaitForAnAnswerBeingWritten, ViewImageTests.WithoutVisionAPictureGoesAsText, EngineTests.AnAddressThatMakesNoUriFallsBackToThisPc.
  - `65c82b0`: the cover is read from what a small model writes (`DocumentStudio.CoverValues`: a "veld:" label, a bullet, bold, quotes; "onbekend" is no value), with the new prompt. Test: TheCoverReadsWhatASmallModelWrites.
  - `985eac3`: a section cut off at the token limit goes on from its last whole paragraph or sentence (at most twice), a page's own footnote marks are taken out, the writer is told how many sources there are, and each question gets twice its share of hits as stand-ins; only a question without any usable page is named. Tests: APageThatFailsIsReplacedAndOnlyAQuestionWithoutPagesIsNamed, ALongSectionGoesOnWhereItStopped, ACutOffTextEndsOnAWholeSentence; SourcesAreCheckedAndNumberedByTheApp changed as on the Mac.
- **Adapted:**
  - `65c82b0`, the derived check of a system change: here from one registry value, `reg add k /v n` → `reg query k /v n` and `Set-ItemProperty`/`New-ItemProperty -Path p -Name n` → `Get-ItemPropertyValue -Path p -Name n`, only when it passes `IsReadOnly` and the step writes one key (`SystemTools.DerivedCheck`). Test under the Mac's name ACheckIsDerivedForADefaultsWrite.
  - `9fa2d5d` (a start that waits for the cluster check): Documents already waited for the whole start here (`DocumentEngineHost.heavyStarting`). A scheduled task now awaits `StartEngineTask` (which covers the second engine making room and the cluster check) and then counts an old "failed"/"stopped" only after it saw "starting" or after 15 s, as `38b5413` does on the Mac.
- **Already so here:** write_file through a link to outside for a path that does not exist yet (`FinalOfExisting` resolves the deepest part that exists; test JunctionsLeadingOut); the Telegram loop clears only its own handle (`poll == cts`); a command that ignores the stop (the job object ends the whole tree at once); the image description saves the chat's conversation first (`ImagePrompt`); the files panel keeps its place and shows the file in a TextBox; the stop and wait covers the save and the terminate.
- **Not needed:** `7a86a39` (the Mac's release; WinAIMagic keeps its own number until it releases); the Mac's test fixes for its own catalog (FastModelTests, testAProjectCanBeRemoved).
- **Not measured here:** any of this with a real model; only the tests ran.

### Up to `5d78a65` (1.14.9): a conversation keeps its place in the engine

- **Taken over:**
  - `a53078d` and `9fae591` (SlotKeeper): the main engine starts with `--slot-save-path` (`%LOCALAPPDATA%\WinAIMagic\EngineMemory`, not on a cluster). When the model gate gives a run the model, `ChatClient.EnterEngine` saves the conversation that had it and restores this one if a file exists for the same setup (model, context, vision, draft head). An answer is saved when it is done, Documents and image prompts save the chat's conversation first (`SlotKeeper.YieldTo`), a stop saves before it breaks the engine (`EngineBase.BeforeStop`, at most 20 s), quitting saves blocking (`SaveForQuit`). Every save and restore writes a line in engine.log and the log view. At most 40 GB and a tenth of the free disk, oldest first; a deleted conversation takes its file. Instellingen → Engine: "Gesprekken in de engine bewaren" with "Wis (…)". Tests: SlotKeeperTests (the Mac's names, against the Mac's fake_engine.py, now in the fixtures) and EngineTests.TheEngineGetsTheFolderUnlessItIsACluster.
  - `5d78a65`: a conversation keeps the notes (both WINAIMAGIC.md files) and the skill list it began with (`Conversation.Notes`, `ChatClient.FrozenNotes`); a summary clears them. Test: SlotKeeperTests.AConversationKeepsTheNotesItBeganWith. "Gedachtegang en 1 stap" and "1 eerdere stap".
- **Adapted:** a run without a conversation (a task step, the heartbeat) only saves the conversation in the engine (`YieldAsync`) instead of entering a new random id as on the Mac, which would save a state nobody comes back to. The keeper lives in Core, since Chat, Studio and Engine all use it.
- **Measured here,** with the main engine on the processor (Ling-3.0-tiny Q4, `--n-gpu-layers 0`, 16K context): a prompt of 7,732 tokens read in 60.7 s; saved in 0.17 s (135 MB, to a folder with a space in its name); the engine stopped and started again (4.7 s); restored in 0.14 s; the next question read 29 tokens in 0.71 s. Not measured: a model on the card, DeepSeek or GLM, the app's own flow with a real model, a cluster.
- **Already so here:** the window coming back (`5d78a65`, MainWindow.show): a second start wakes the running app, which shows its window (`Program.Woken`, `ShowFromTray`), as does the tray icon. Read in the code, not run this time.
- **Not needed:** `4a009b4` (the Mac's own measurements); the rest of `5d78a65` takes over WinAIMagic 1.14.5 … 1.14.8.

### Up to `7729599` (1.14.5)

- `18b8ece` takes over WinAIMagic a320ea0 … 1cf5577 (Ling-3.0-tiny, the loop guard in Documents, the Telegram card): nothing to take back. The Mac's own rule that a small model with experts streams instead of being "too big" does not apply: there is no "too big" here.
- `7729599` is the Mac's 1.14.5 with new README screenshots: WinAIMagic takes the same number. The screenshots are the Mac's own; Windows' README keeps its own until it gets new ones.

### Up to `4994a01` (1.14.2): one card per answer, thinking off/low/normal/high

- `7a618c5` One answer is one card: thinking, text and steps of all its rounds in the order they came. Taken over: each round keeps its own steps (`ChatClient`), and the chat groups an answer's rounds into one `AnswerRow` (`ChatItem.Group`, `AnswerPart.Of` in `Chat/AnswerTimeline`, testable without a window). While working the latest 14 parts, with "N eerdere stappen"; when done, the work before the last text folds into "Gedachtegang en N stappen". Adapted: a finished step is copied into its own round right away, since Windows keeps copies of the steps per message (the Mac's tests did not need this); the summary line follows the answer that holds the last summarized message.
- `c40de84` Later rounds of an answer think at most 4,000 tokens (`ChatClient.ThinkingBudget`, `FollowUpThinking`). Taken over as is; "no limit" in the first round is still sent as -1 here, because the second engine otherwise applies its own default. Not measured on Windows: how much faster a long task gets done.
- `aba4a61` Thinking is one choice: off, low (2,000 tokens, effort low), normal (8,000, medium) or high (the setting, high or max). `Settings.ThinkingLevel`, `ThinkingBudgetNow`. Adapted: the composer's thinking toggle with its budget menu became one button "Denken: hoog" that opens the four choices; the budget stays under Instellingen.
- `4c5e54f` The label beside the menu said "Denken" twice: does not apply, the Windows button shows only the icon and the choice.
- `4994a01` "Ga door" (or verder, continue, weiter ...) after an answer that took steps starts with at most 4,000 tokens of thinking (`ChatClient.IsGoOn`, `IsGoOnText`). Taken over as is.

### Up to `6b0d00b` (1.14.2, WinAIMagic 1.14.3): skills by themselves, long answers, view_image

- **Taken over:**
  - `b0d14b7` and `0c3f53b` (a question clearly about a skill loads it): `Skills.Matching` compares the question with each skill's name and description (a word of the name, three words in all, a shared start of four letters counts). Before the first answer `ChatClient.LoadMatchingSkills` puts it into the conversation as a use_skill call and its result, once per skill per conversation, at most two per question. It shows as the step "Skill geladen: <name> (vanzelf)"; the push-on line is now only for the app's own messages with role user. Tests: SkillMatchTests (the Mac's two cases with the Windows skill uiterlijk in place of appearance-dock, plus TheSkillIsLoadedOnceAsAStep).
  - `08a02cb` (a long monologue no longer loops or blanks the chat): one answer takes at most a quarter of the context (`max_tokens`, 16K at 64K); a cut-off answer is marked `CutOff` and goes back to the model (and into a summary) as its first and last 3,000 characters; the nudge now says to take the next step with a tool and write large code in parts. A message over 12,000 characters shows its start and end with "Toon alles"; a long thinking text shows its end. Tests: LongAnswerTests and LongMessageViewTests (the Mac's cases, plus ACutOffAnswerIsSentBackShortened).
  - `90b2463` (the model looks at screenshots itself): the tool view_image (right: read), offered only while the engine runs with vision (`ChatClient.SeesImages`, from the engine's capabilities). The picture follows the tool results as an automatic user message; only the last 3 go to the engine again, older ones become a line of text. A picture under 1024 pixels is enlarged by a whole factor with sharp pixels (a 384 × 272 screenshot becomes 768 × 544). With vision the system prompt says to check a program with a window by a screenshot. After 6 rounds of tools without task_list, while steps are open, the round's last tool result carries a reminder with the list. The chat shows the picture small with "Het model bekijkt shot.png". Tests: ViewImageTests (the Mac's four cases plus ThePictureFollowsTheToolResults) and StepReminderTests.
  - `6b0d00b` (the "no model started" notice above the input field): the engine notice is now a rounded card right above the input field, as wide as it, below the step card and an approval card. Checked in the Debug app with UI Automation: its bottom is 38 pixels above the input field. Not seen on screen (the screen was locked).
- **Adapted:**
  - `416f204` (a stopped answer shows no red "cancelled"): a stop already ended quietly here (StopDuringTheAnswerKeepsWhatWasWritten). Made sure: after a stop, any error of the cancelled request (not only OperationCanceledException) ends the answer as a stop.
  - `08a02cb`, sorted keys: not needed. JsonObject keeps the order its keys were added in, so the requests already start the same each time (test ToolDefinitionsAlwaysSerializeTheSame).
- **Not run:** a real model using view_image or the step reminder; the automatic skill with a real model. The c64run.py script of `90b2463` is the owner's own skill on the Mac, outside the repository.
- **Not needed:** `2db95c9` and `9385f60` (the Mac's releases); `7d8f326`, `7c5ed51` and `344c57d`, already so here (see below).

### Up to `80f6c87` (1.14.1): what the model prepares, and the chat's end

- **Taken over, `7d8f326`:** while the model writes a tool call (a whole program for write_file), the reply says what it prepares, from the name and the arguments so far ("Schrijft bestand demo.bas · 1.188 tekens"), updated on the first and every 25th chunk through the stream throttle. Those chunks count in the speed. A reply with nothing yet says "Bezig…" beside the spinner. Tests: ChatClientTests.APreparingToolCallSaysWhatComes (the Mac's cases) and WhileAFileIsWrittenTheReplySaysSo. The app's fake engine has a script `bestand` for it.
- **Already so here, checked:**
  - `80f6c87` (back in a conversation it shows the end): the chat page pins to the end on a new conversation and follows its size; in the Debug app a conversation of five answers was at 100% before and after Modellen.
  - `7c5ed51` (the last message above the step card and the approval card): the scroller follows its own size change while it is pinned to the end.
  - `344c57d` (a requested stop is never a failure): EngineBase.Terminated already counts any exit after a requested stop as stopped.
- **Not needed:** `2db95c9` (the Mac's release; WinAIMagic takes 1.14.1).

### Up to `3ece2c5` (1.14.0): a model in one click, conversations, the step list, skills in one file

- **Not needed:** `3ece2c5` (the Mac's release; WinAIMagic takes its number, 1.14.0), and in `c7cba76` the Mac's quick build without notarization (`NOTARIZE=0` in make_app.sh).
- **Taken over, `ab8f005`, the step list:** while the model works every step shows as it comes, the latest twelve with a "N eerdere stappen" button that opens the whole list; a finished answer folds into "N stappen". The rows stay on the left. (The owner had reported this on the Mac; the earlier Windows fix of that report was taken back then, on their word, and this is the Mac's version.)
- **Taken over, `2c4548e` and `b1ae116`, conversations:** "Nieuw gesprek" is the first row under Gesprekken; a trash can shows on hover unless the conversation is busy or waits; Delete deletes the conversation that has the focus; every way of deleting, the right-click menu too, asks first ("Dit gesprek verwijderen?"). Help topic Chat (nl, en).
- **Taken over, `20da6a0`, skills:** create_skill and the prompt line ask for one complete, condensed Markdown text without references to files in the work folder.
- **Adapted, `c7cba76`, a model in one click:**
  - Every downloaded chat model's card has "Start dit model" (another model stops first, through `EngineHost.Choose`), Stop while it runs, and "Laden…" while it loads. The Zwaar button is gone; Snel stays, and a model that was Snel stops being that when it is started.
  - The pill at the top is a menu: every downloaded model, Stop model, Modellen… and Live-dashboard. With nothing running it says "Geen model · klik om te starten"; "(Zwaar)" only when a fast model runs beside it.
  - The same words elsewhere: "Start <model>" and "Stop model" on Live, the chat banner, and "Gekozen model" for the card that was called Engine.
  - Windows: StartModel stops the fast copy of the same model through the existing StartEngineTask; the Mac also stops its fast engine. Here the memory planner already plans the second engine beside the main one, so that is left as it was.
  - Test: HostTests.StartingAModelStopsTheOtherOne.
- Checked in the Debug app with the fake engine and a sparse stand-in model file:
  - the version v1.14.0;
  - the new conversation row;
  - the delete question, cancelled;
  - the trash can on hover;
  - the menu's items;
  - "Start dit model" on the card;
  - "Gekozen model".
- Not checked: starting a real model from the card or the menu, and the step list during a long real task.

### Windows only, after `19213aa`: speech on the PC

- Speaking a question and Telegram voice messages now go to the speech engine (a third engine, beside the image engine, `wam-speech.exe` per backend) with Whisper large-v3-turbo (5 bit, 0.6 GB, in the catalog under `speech`, downloaded from the Agent tab or from the microphone's tip). Windows dictation is gone: it went through Microsoft's online service and its recognizer read no recordings. The Mac already recognizes on the device (SpeechAnalyzer), so this brings Windows to the same place.
- The microphone through winmm at 16 kHz, in memory; the end of a question is two seconds of quiet after at least 0.3 s of speech, against a floor that follows the room (`SpeechPause`). A stop by hand puts the text in the field without sending.
- Telegram voice messages (Ogg Opus) are decoded in C# (Concentus) straight to 16 kHz.
- Where it runs: on the card when 1.6 GB of it is free at that moment (a loaded model may fill it), else on the processor, and a card that refuses falls back to the processor. On the processor the model's window is cut to the recording plus 2 s.
- Measured on the test PC (RTX 5060 Ti 16 GB, i9-10900K), a Dutch question of 5.7 s spoken by Windows' voice Frank, through the C# code, word for word right apart from a comma: processor 13 s with the full window and 3 to 4.3 s with the cut one; Vulkan 1.4 to 2.4 s (19 s the first time, while the card builds its shaders); CUDA 1.2 to 2.3 s. Not measured: a real microphone, a card beside a loaded model, an 8 GB card or a PC without a card.

### Up to `19213aa` (1.12.0 and 1.13.0): Telegram, tables, Agent (mail, browser, programs, speech)

- **Not needed:** `75e03b6`, `fd7a8b6`, `bd471ee` (the Mac taking over Windows' 0.2.12 and the shared version number; WinAIMagic's `eccb3d8` already made it 1.11.0), `a638bd7` and `19213aa` (the Mac's releases).
- **Taken over, `9644cb0`, `e39624e`, `cdca20f`, Telegram:**
  - The same Bot API calls, long polling, pairing (a 6-digit code, 10 minutes, once, private chats only, strangers ignored and only their id logged), one conversation per account ("✈︎ Telegram · name"), /nieuw, /stop, /status, the growing answer (an edit per 1.5 s, split at 3500 characters, Telegram HTML with plain text as fallback, tables as columns in `<pre>`), photos and text files, approval cards (only the conversation's account, a late press refused, administrator rights never, a day without answer is no), and tasks and the heartbeat reporting to the first account.
  - Windows: the token in the Credential Manager (the connectors' store), the accounts and the offset in `telegram.json` in the app data folder. Messages are handled on the UI thread. With Telegram on, closing the window keeps the app in the notification area. A question from Telegram counts as the user's, so a task does not stop the model it loaded.
  - Found here: one request failing on a closed pooled connection put the status on "problem" for 5 s, and an approval card in that time was dropped. Cards and notifications now go while polling runs, and a request that fails on the connection is tried once more.
  - Tests with the Mac's names, on its own `fake_telegram.py` and a C# stand-in engine: TelegramFormatTests, TelegramAccessTests, TelegramBridgeTests (a stranger, pairing and the answer in HTML, /nieuw, the offset kept, the button, administrator rights, a voice message with a stand-in recognizer, tasks to the first account), plus VoiceIsOffSaysSo.
  - Not run: the real Telegram with a real bot, a real model through Telegram.
- **Taken over, `9761d8b`, tables in the chat:** a run of `| … |` lines is a grid with a bold header; not in code, not a pipe in a sentence (ChatTableTests). The settings gear of `cdca20f` was already here; the settings dialog is larger now (720 × 600) for its seven tabs.
- **Taken over, `79063d7`:** the done-word also goes at the end ("… KLAAR"), and the loading line names the chosen model's size from 50 GB on, else only the state.
- **Taken over, `8264a5d`:** a last sentence that waits for the user ("laat het me weten zodra …") ends the turn, also after tool use; a click on a text field puts the cursor there.
- **Adapted, `f5a167a`, `99c233e`, `02ed384`, Agent (Instellingen → Agent, all off by default):**
  - The Mac's run / ask / refuse per call and `Approval.EveryTime` (no "Altijd in dit gesprek" on the card or in Telegram for what asks every time).
  - **Mail** through classic Outlook's COM interface (all its accounts, inbox and sent mail, short numbers for Outlook's long ids), on an STA thread with a time limit. The new Outlook and the Mail app have no such interface; without classic Outlook mail_draft opens a mailto: draft and the rest says what is missing. Tests on a stand-in mailbox (MailToolsTests with the Mac's names; TheValuesGoToOutlookAsTheyAre replaces the AppleScript argv test). Outlook itself was not used: the owner's mail was not read.
  - **Browser** in a WinUI window with WebView2 and its own profile in the app data folder. The Mac's page script, rules (a link runs, a button asks, risky words ask every time, secret fields refused) and output. Tested on a real WebView2 in a hidden window with the Mac's test pages (OpenReadClickAndType, plus typed text that tries to break out of the script). Checked in the Debug app with the fake engine: the window "Browser van het model · Example Domain" opened and the model got the page with numbered links.
  - **Programs** through UI Automation: the allowed programs are .exe paths; the never-list holds command lines and script hosts, PowerShell, Terminal, the Registry Editor, Settings, Control Panel, Task Manager, MMC, password managers, the sign-in and UAC screens and WinAIMagic. Keys go with SendInput; Alt+F4 and the Windows key are refused. ComputerToolsTests with the Mac's names. Not run against a real program: Notepad might be the owner's open document.
  - **Speech:** reading aloud with Windows' own voices (the speaker under an answer, "Lees antwoorden vanzelf voor", a voice choice), on the PC. Dictation uses Windows dictation, which goes through Microsoft's online speech service and needs online speech recognition switched on in Windows; the SAPI recognizers on the test PC have no Dutch. Two seconds of silence send the question. A question while the model is not loaded loads it first and then goes (typed or spoken). Telegram voice messages are not understood: Windows' recognizer reads no recordings. VoiceTests.WhatIsReadAloud.
  - Not run: Outlook, a real website with a model, a real program, the microphone, a voice read aloud by ear.

### Up to `bcaeacd` (1.10.0 and 1.11.0): conversations at once, a step list, tasks and heartbeat, connectors

- **Taken over, `e807ec2`, conversations at once:**
  - Each conversation has its own run, approval card, stop button and loaded connectors (`ChatClient.IsBusy`, `ApprovalFor`, `Stop(id)`). The folder of a run and its conversation travel as `AsyncLocal` values, so two runs never use each other's folder (`WorkspaceTools.Current` was a plain static: the first run against two folders wrote into the wrong one, caught by the test).
  - `ModelGate` queues the conversations, first come first served, only while the model writes. Here there is one gate per engine address, so the second engine is not held up by the main one. Nothing yet sends a second conversation to the second engine.
  - The sidebar shows a ring for a conversation at work and an amber dot for one waiting for approval; its menu has Stoppen, and Verwijderen is grey while it runs. The chat says "Wacht op het model: het schrijft nu in 'X'".
  - Tests with the Mac's names: ModelGateTests (TurnsInOrder, AStopWhileWaitingLeavesTheQueue), ConcurrentChatTests (ATaskWaitingForApprovalDoesNotHoldUpAnotherChat, StoppingOneConversationLeavesTheOther). The Mac's `fake_engine.py` is a C# handler here (`SlowEngine`), with the same scripts and the count of requests at once.
- **Taken over, `85f0399`, the step list:** `task_list` with the same arguments, offered with a work folder, system management or a connector; the card above the input with a spinner at the step in progress, folding; a finished list goes with the next question. Tests WorkStepsTests.Parse and ConcurrentChatTests.TheModelsStepListIsKept.
- **Taken over, `2483a24`:** the done-word (KLAAR, DONE, FERTIG, TERMINÉ) is taken off the final answer; "Klaar!" in ordinary writing stays (test DoneWordIsNotShown). The editor checks of the connector form (a name, a command or an https address, a name not taken; arguments and environment are multi-line, so Enter is no save). The tests already had a conversations file of their own here (`Paths.AppData` per test).
- **Taken over, `1dbfeda`, `09aacfc`, `763b52d`, `cb2371a`, `1cf0094`, tasks and heartbeat:**
  - The same schedules and rules (once; daily or weekdays; weekly; every N hours within active hours, also past midnight; 12 hours to catch up; a single run switches itself off), with clock times in the PC's time zone. The Mac's TasksTests run here with their names (Europe/Amsterdam around 29 March and 25 October 2026), plus TaskToolTests, HeartbeatTests and a test of `schedule_task` through the card (TheModelPlansATaskThroughTheCard).
  - The planner looks every 30 seconds. There is no wake event here (the system events package is not in this app): after sleep the next tick comes within 30 s and a missed run is made up for then.
  - Each run is a conversation "⏱ title · date"; the model is loaded when needed and stopped again afterwards if a task loaded it and the user did not use it (Instellingen → Taken). During a run the PC does not sleep (`SetThreadExecutionState`, not the screen).
  - Notifications are Windows notifications (Windows App SDK); a click opens the conversation. A copy with `--data` registers none and shows a balloon on the tray icon instead.
  - The page **Taken** (between Beeld and Cluster, in the owner's order) with Nu uitvoeren, "Model laden…" while it loads, Bewerken, Verwijderen and Laatste uitvoeringen. The editor is a dialog.
  - The heartbeat as on the Mac (off by default, `HEARTBEAT.md` whose example counts as empty, NIETS leaves no conversation), with its settings in the tab **Taken**.
- **Adapted, `663afe1`, the background:** a tray icon instead of the menu bar (status, next task, the heartbeat, Open, Taken, Nu controleren, Alles stoppen, WinAIMagic afsluiten). With tasks or a heartbeat on, closing the window hides it and the model stops unless something runs; without, the app quits as before. **Opstarten met Windows** writes the user's Run key (off by default; `--background` starts straight in the tray); no test switches it.
- **Adapted, `04e001a`, connectors (MCP):**
  - `mcp.json` in the app data folder in Claude Desktop's format with the Mac's extra fields; `keychain:<name>` values come from the Windows Credential Manager (split over several credentials when a value is longer than one holds). Import from `%APPDATA%\Claude\claude_desktop_config.json` and `%USERPROFILE%\.claude.json`, switched off.
  - Stdio: a program found as an .exe starts directly, anything else (npx.cmd, uvx shims, a .bat) through `cmd /d /s /c`, in a Job Object so it stops with the app. Streamable HTTP with JSON or SSE, the session id and a DELETE at the end; OAuth as on the Mac with a listener on 127.0.0.1.
  - Loading on demand (`use_connector`), kept per conversation, the same tool names, rights, card with the arguments as JSON and the warnings.
  - Presets: Bestanden (npx), Web ophalen (uvx) and GitHub (a token). **Agenda en Herinneringen** is the Mac's own (EventKit) and is listed as not available on Windows.
  - Tests with the Mac's names on its own fake servers (`fake_mcp_stdio.py`, `fake_mcp_http.py`): HandshakeToolsAndCalls, StoppedProgramFailsInsteadOfHanging, JsonAndServerSentEvents, UnauthorizedWithoutOAuthSaysSo, OAuthLoginEndToEnd, ToolNamesAndDecisions, ConfigFileRoundTripInClaudeDesktopFormat, ManagerWithStdioConnector, ServerSentEventsParsing, PKCEAndMetadataAddresses. Added here: AProgramThatIsNoExeStartsThroughCmd, ArgumentsAreQuotedAsTheyAreReadBack, SecretsInTheCredentialManager (a real write, read and delete), ImportFromClaudeComesInSwitchedOff, and TheModelLoadsAConnectorAndAsksBeforeAChange (the chat loads the fake connector, runs the read-only tool without a card and asks for the destructive one).
  - Not run: a real online service, GitHub with a token, the npx and uvx presets (they download packages), a real model choosing a connector.
- **Taken over, `66cd607`:** a helper that answers again takes part again (Windows kept it marked); the reachability check now asks every chosen helper at once.
- **Checked in the app** (Debug build, own data folder, fake engine): the sidebar order; conversation A waited on its approval card while B got its answer, with the amber dot at A; the step list (1/3, a struck-through step); "maak een taak" gave the card "Taak plannen: Schijfoverzicht / Elke werkdag om 08:00" and the task on the Taken page with its next run; Nu uitvoeren made "⏱ Schijfoverzicht" under Laatste uitvoeringen; the Connectors tab added a connector to the fake stdio server, Test verbinding said "Werkt: 3 tools", and it was saved in `mcp.json`; the Taken tab; closing the window with a task on left the app running with the window hidden. The connector list first failed to come back after the editor (an element reused in the tree); fixed before this commit.
- **Not checked:** a Windows notification on screen and its click, the tray menu by hand, Start with Windows, a task starting on its own at its time, a heartbeat with a real model, connectors with a real model.
- **Not needed:** `ed32830` and `bcaeacd` (the Mac's releases), and the rest of `66cd607` (it took Windows over).

### Up to `2631fc9` (1.9.13 and the agent features): Controleer op update, skills, system management, help, Qwen3.6 Heretic

- **Taken over, `a09ad3c`, Controleer op update:**
  - A model that is here and of the catalog's version has **Controleer op update** on its card.
  - It reads no model file. It compares size and the sha256 in each .ok with this version's catalog, then sends HEAD requests (no redirect followed) for the pinned address and the same file on `main`.
  - An update of the catalog's files starts at once. Otherwise the card says "Geen update beschikbaar", or that the maker has newer files this version does not use yet, or (no answer) that the files match this version.
  - Tests:
    - the Mac's names: AnOldOkIsTrustedOnItsSize, TheMakersServer;
    - added here: TheMakerHasNewerFilesOrNot and ControleerOpUpdateReadsNoFile, with the model file locked against reading during the check.
  - TheMakersServer was run for real (WINAIMAGIC_NETWORK_TEST=1): Ministral None, Qwen3.8 None. The Mac expects MakerHasNewer for Qwen3.8 because it still pins the files from before 2026-11-04; this catalog took the new ones over earlier.
  - In the app (Debug build, own data folder, a hard link to the owner's Ministral), the button said "Geen update beschikbaar." after asking the real server.
- **Adapted, `8b578c1`, `e3c8c55`, `c882c76`, `2631fc9`, skills and system management:** the same design as the Mac (plan, approval, run, check, undo), with these Windows counterparts.
  - *Settings:* tab **Systeembeheer** with `Skills` and `SystemManagement`, both on by default. The rights are `RightSystemRead` (allow) and `RightSystemChange` (ask), with the warning for allow and a ? that opens the help. With both off, the model gets the same tools and system prompt as before (test SkillsGoInThePromptOnlyWhenOn).
  - *Skills:*
    - The same SKILL.md format; the eight built-in skills have the Mac's names, with `platform: windows`.
    - They ship embedded in the app (`src/WinAIMagic.Core/Resources/skills`). Your own go in `Skills` in the app data folder, and one with the same name replaces the built-in one.
    - Only names and descriptions go in the prompt, sorted; `use_skill` gives the text.
    - Every read command in the skills was run on this PC, read-only. `Get-Counter` fails on a Windows that is not in English (the counters have translated names), so diagnose reads the load with `Win32_PerfFormattedData_*` instead. `powercfg /requests` and `manage-bde -status` need administrator rights, and the skills say so.
  - *system_read:* one PowerShell command from an allowlist:
    - any `Get-` cmdlet except Get-Credential;
    - `powercfg` queries; `ipconfig` without `/release`/`/renew`;
    - `winget list|show|search`, and `upgrade` without a package;
    - `reg query`, `netsh … show`, `sc query`, and similar.
    - `$`, backtick, `@`, `;`, `|`, `&`, `<`, `>`, `(`, `)`, `{`, `}`, `[`, `]` outside quotes are refused. `$` and backtick are refused inside quotes too, since PowerShell expands them there.
    - A check written as `… 2>$null`, `2>nul`, `-ErrorAction SilentlyContinue` or `|| echo "…"` is read without that tail (`e3c8c55` in PowerShell form).
  - *system_change:*
    - Admin steps run together after **one UAC prompt**: the elevated PowerShell runs a script that writes each step's output and status to a log, because an elevated process gives no output back. No in the UAC prompt (error 1223) means nothing changed.
    - The Mac's bash script runs every command even after one fails. Here the script stops at the first failing step, so the steps after it really are not run (test AdminStepsShareOnePrompt, which runs the same script without UAC).
    - The card's checkbox makes a **restore point** first (`Checkpoint-Computer`, through Windows PowerShell 5.1 because PowerShell 7 does not have it). A missing restore point does not stop the plan, and the report says whether one was made. Windows makes at most one per 24 hours, and the card says so.
  - *Undo:*
    - Every registry key a user step writes (`reg add/delete`, `*-ItemProperty -Path`) is exported before the change.
    - On undo, a key that still differs is imported again. Values the change added are removed, because `reg import` only adds. Explorer is restarted when a step restarted it.
    - Test ApplyAndUndoRoundTrip, on `HKCU\Software\WinAIMagicTest`, with a deliberately wrong undo and an added value.
  - *Warnings, not blocks:*
    - firewall, Defender, SmartScreen, BitLocker, UAC, users, bcdedit;
    - permanent deletion, execution policy, hibernation off, a step that elevates itself, iex;
    - Windows services, proxy, hosts, Windows Update, restart;
    - and, as on the Mac, a plan after the web or a step without undo.
  - *The record:* `Changes\<id>\plan.json` in the Mac's JSON format.
  - *The rest as on the Mac:*
    - there is no list of changes in the app; undo goes only through `system_undo`, with "Terugzetten:" on each step of its card (`2631fc9`);
    - an admin card has no "Altijd" button;
    - only work in a folder needs the model's KLAAR to end (`c882c76`);
    - system tools do not count for WINAIMAGIC.md.
  - *Checked in the app* with two scripts added to the fake engine (Debug only), on the test key:
    - the card showed the step with "Nu:", and after Toestaan the value had changed and the change was recorded;
    - the admin card showed Beheerder, the restore point checkbox, no Altijd, and the UAC line. After Weigeren nothing changed.
  - *Not run:* a real UAC prompt with admin steps, a real restore point, and a plan from a real model. Those change this PC's settings, which the owner does themselves.
- **Adapted, help:**
  - A **Hulp** page in the sidebar, a ? in the title bar for the page on screen, F1, and a ? in the Systeembeheer tab.
  - 18 topics in `help/nl` and `help/en`, embedded in the app, written for Windows: VRAM + RAM + SSD, two engines, UAC and a restore point, the app data folder, Ctrl, no Time Machine. Front matter icons are Segoe Fluent names.
  - The Mac's search scoring and block parsing, and its test names: BothLanguagesHaveTheSameTopics, EveryPageHasItsTopic, Search, Blocks.
- **Adapted, `c882c76`, Qwen3.6-35B-A3B Heretic Q4:**
  - The same file at the same commit, with memory and dense from the Mac. `check_catalog.py` found it on the server, headers only.
  - It is marked `"recommend": false`. Here a model that streams is recommended by the smallest size, and Heretic is 1 GB smaller than Qwen3.6, so it would have become the recommendation on 8 to 16 GB cards. On the Mac the order kept the original.
  - Licence: the Qwen community licence of the model it comes from, shown before the download. The Mac's commit says Apache-2.0, after the maker's page.
  - Computed here: it fits in VRAM + RAM wherever Qwen3.6 does (8 GB card with 32 GB RAM). Not downloaded or run here.
- **Not needed:** `15c5e32` (the Mac's 1.9.13 release).

### Up to `82723b8` (1.9.12): delete a model, recognise a newer version

- **Taken over, `fcae4fa`, Update:** the .ok beside a verified file already held its sha256 here, but only its existence was checked. Now one that differs from the catalog's, or a size that no longer matches, means another version: the card (and Beeld for the image model) says so in amber with how much comes down, and offers **Update**, which downloads only the files that differ. Until then the old version keeps working. The old file is deleted before the new one comes down, as on the Mac, so the model does not work during the download; the button says so and is grey while the model runs. A pack built from the old files is built again by its own staleness check. The Mac's test names (TheCatalogsVersion, AnotherVersionIsAnUpdate, TheOkIsReadFromDisk), plus AnUpdateFetchesOnlyTheFileThatDiffers against the fake server.
- **Taken over, `fcae4fa`, not deleting a running model:** Verwijder model was already here, but greyed only for the main engine. Like the Mac it is now grey too while the model runs as the fast model on the second engine. Before, the delete went through and that engine went on running a model that was gone.
- **Adapted, Controleer:** not taken over as a button. Windows has written the sha256 into the .ok from its first version, so it has no empty .ok files of its own. An empty one (a model folder copied from an older Mac) is trusted, as on the Mac before Controleer; the test is AnOldOkIsTrusted.
- **Measured here:** the Debug build with a Ministral whose .ok named another version showed Update and the amber line (5 GB); with Ministral running as the fast model its Verwijder model was grey, the heavy model's was not. Update itself was run against the fake server only, not against the real download.
- **Not needed:** `942aead` and `e1bbe1f` (the share button came from here), `246f8f9` (a take-over from here), `50cb728` and `82723b8` (Mac versions).

### `008ab2f` (1.9.11): an English, name-first description of only what can be seen

- **Taken over as it is:** the Mac's instruction word for word: English whatever the user wrote, the subject's common English name first, only what can be seen (no measurements, dates, history or construction), at most 60 words. An answer that is not English is asked for once more. When the model searched but read no page, the app reads the first page with text and an encyclopedia (no stock-photo sites) and has it rewrite from those. The Mac's test names.
- **Measured here** with Ministral as the fast model (on the processor) and "maak een foto van de eifeltoren" at 768 x 768: it searched, read en.wikipedia.org, wrote "A photograph of the Eiffel Tower in Paris, ...", and FLUX drew the real tower; 85 s for everything, most of it the description on the processor.

### Up to `e532c8a` (1.9.10): the fast model writes the description, and the pill names every model

- **Taken over, `fad00e7`:** with **Verbeteren met web** the fast model (Snel) writes the description: the one chosen under Modellen, else the smallest downloaded. The heavy model only when there is no other, or when it runs already and the fast one does not fit beside it. Pages are cut to 3,000 characters for the fast model's 16K context. The status pill names every model in memory with its role ("Ministral-3-8B actief (Snel) · FLUX.2 tekent", "Geen model geladen" when nothing is); the Engine card under Modellen keeps only its own engine. Beeld says who does what and lists every step with its model, and the list stays after the image. The speed gauge counts the second engine too.
- **Adapted:** the second engine runs on the processor here, so the fast model takes no room on the card and stays beside the image when the RAM has room for both; it stops only when it does not. The heavy model shares the card with FLUX and still always stops, as a step on the page. Measured here with Ministral as the fast model and DeepSeek chosen but not downloaded, as the owner had it on the Mac: Ministral loaded in 4 s, searched, read rijksmuseum.nl and one more page, wrote the description, stayed beside FLUX; 89 s for everything with a 512 x 512 image, most of it the description on the processor.
- **Does not apply:** `8998723` and `e532c8a` (the Mac's releases), `4fe3a48` (a sentence in the Mac's Dutch README).

### Up to `6696609` (1.9.8): a better description with the web, and one way to choose every role

- **Taken over, `c954667`:** **Verbeteren met web** on Beeld. The chosen chat model writes a better English description first, with web_search and fetch_url (at most four rounds, the last may only answer), and what goes to the search engine is cleaned as in the documents module. The chat model starts for it when it does not run. The page shows the description the image model got and the pages it came from; the user's words stay the image's description. When it fails, the image is made from the user's own words and the page says why. Measured here with Ministral and "het Rijksmuseum in Amsterdam bij avondlicht, foto": it described red brick and symmetrical towers, and FLUX drew a building like the museum, 18 s in all.
- **Not taken over:** a small chat model staying beside the image when the Mac has room. Here the chat model and FLUX share the card, so the chat engine still stops first.
- **Taken over, `6696609`:** every model card has role buttons in one style: Zwaar and Snel for a model that chats, Afbeeldingen for one that draws. Snel is now the user's choice (choosing it again goes back to the automatic one), and the heavy model is never the fast one too. Documents shows three rows alike: Zwaar (now with Start nu and Stop), Snel, and Afbeeldingen with Stop while an image is made. The buttons' names for screen readers now follow their text.
- **Does not apply:** `b8cbe33`, the Mac's own release.

### Up to `93853bc` (1.9.7): images among the models, and on the meters

Measured on the test PC (RTX 5060 Ti 16 GB): Compare makes the same image as on the Mac (a lighthouse, number 7, 1024 x 1024, with loading) in 10 s, about 5,000 image tokens per second. The Mac's figures (46 s, 450 per second on an M3 Max) are not measured here.

- **Taken over:** FLUX on the Models page with an "Afbeeldingen" badge and **Kies voor afbeeldingen**, chosen apart from the chat model; the page Beeld uses that choice. Compare lists FLUX and measures it by making that image, in charts of its own, with "–" in the text columns. The speed gauge, the mini dashboard and the token chart count image tokens (16 x 16 pixels, all of them in every step) while the model draws, and their scale grows with them. The page says that the model follows an English description best (`02e74f3`).
- **Not taken over:** working in parts only where memory is short. On the Mac that saves a third of the time; on a card here it costs about a second (8 s against 9 s at 1024 x 1024) and halves what the card holds, so the card keeps working in parts.
- **Does not apply:** the Mac's own commits for 1.9.7 and its README, the Mac's measurements, and `3060ea3`, which took Windows over to the Mac. Its note about Qwen3.8 is only for colleagues who kept the old files; the Windows catalog follows the new ones.

### `da25656` (1.9.6): a Mac with 16 GB can use Qwen3.6

All numbers here are computed by the planner for Qwen3.6-35B-A3B. None has been measured on a real PC with 16 GB of RAM.

- **Taken over:** when no model fits, the app recommends the smallest one that streams, if the dense weights, the buffers and a cache of 2 GB fit in VRAM + RAM. The system check says that it streams, has not been measured on so little memory and may be slow. The model card says so too.
- **Adapted, the 16K context:** on the Mac every PC below 24 GB gets it. Here it goes only to a PC that still reads from the SSD at 32K. A PC with 24 GB reports a little under 24 GiB, so the limit is 23 GiB.

| 16 GB RAM with | 32K context | 16K context |
|---|---|---|
| 16 GB card | nothing from the SSD; keeps 32K | one more layer's experts on the card |
| 12 GB card | cache 4.5 GB, 4.4 GB from the SSD | cache 4.8 GB, 4.2 GB from the SSD |
| 8 GB card | cache 0.2 GB, 8.7 GB from the SSD | cache 0.5 GB, 8.5 GB from the SSD |
| 6 GB card | 11 layers on the card | 15 layers on the card |
| No card | 6.1 GB of experts in RAM, 13.5 GB from the SSD | 6.4 GB in RAM, 13.3 GB from the SSD |

- **Not taken over, the expert cache limit of 3 GB:** on the Mac it protects memory that cannot be reclaimed. A separate card's VRAM is not system memory, so the limit would only send more to the SSD (12 GB card: 5.9 GB instead of 4.4 GB at 32K). Graphics in the processor are not used here, except on a Halo APU, which comes with far more memory.
- **Does not apply:** the wording of the label "too big" (there is no such label here), the smaller reserves on a small Mac (Windows keeps its fixed RAM margin, and there is no reserve for reading experts), the GPU limit row and the speed on 32 GB (neither exists here).

## Deliberate differences

- **GPU limit button:** removed, it has no Windows counterpart. The page file check takes its place.
- **Model files on disk** get a neutral name; the download servers keep theirs.
- **Moving models:** the Mac only points at another folder. Here the app also moves the files, resumable and verified.
- **Verwijder model** was the one added feature in the brief. The owner also asked for **skipping experts on GLM** (faster, answers change a little; off by default; see RESEARCH.md).
- **File and folder dialogs** use IFileOpenDialog directly: the WinRT folder picker failed with E_FAIL from this unpackaged app.
- **Stop for the main engine** closes its parent pipe rather than sending a console break, because the engine would otherwise lose its expert profile.
- **pwsh from the Microsoft Store** is skipped for `run_command`: its children leave the Job Object. Windows PowerShell 5.1 runs instead.

- **Ministral-3-8B Q4,** a small model for a PC with 8 or 16 GB of RAM, is in this catalog and not yet on the Mac. It has no experts, so the planner treats it differently here: it never repacks into RAM (the same 5.3 tok/s, 3.6 GB less private memory), has no expert cache, and gets 8K of context where memory is short. It is only recommended on a PC with less than 23 GiB and a card of at most 8 GB; a larger card still gets Qwen3.6.

- **Ling-3.0-tiny Q4** (4.9 GB, MIT, bartowski's GGUF pinned at one commit), a MoE of 8B with 1B active, is in this catalog and not yet on the Mac. It replaced Nanbeige4.2-3B (added and removed here on 8 November, never released): on 4 processor threads Ling writes 21.0 against 2.8 tok/s, and its Dutch was better. It is recommended on a PC with 6 to 12 GB of RAM, where Ministral streams; 16 GB keeps Ministral, which also reads pictures. A new catalog field `smallPc` keeps it from being recommended on a larger PC (it would otherwise beat Qwen3.6 on an AMD card of 8 GB with 32 GB), and such a model is judged for streaming against the RAM beside Windows rather than the engine's margin, which is for models that pin RAM. Its cache, `bailingmoe3`, is 9 KB per token in 16 bits, measured on the 5060 Ti. A model without experts still never gets less than 8K of context.

- **Making images** is here and not yet on the Mac: the **Images** page, FLUX.2 Klein 4B and an image engine of its own, one process per image so that all its memory is free afterwards. See `ImagePlanner` for what was measured. The Mac has one pool of memory and another GPU backend, so its rules will differ.

## Mac gaps fixed here (brief §11)

- **The app knows itself (new here, after 0.2.9; the Mac should take it over).** A model asked to make a skill wrote a file in the work folder and a line in WINAIMAGIC.md: it did not know where skills go, and could not write there. Now, under Settings → Systeembeheer → De app (on by default):
  - `app_help` reads the app's own help (a topic, a search, or the list);
  - `app_status` gives the app's state: version, PC, every model with its id, fit and download state, the roles, the engines, the settings it may change, the rights and the folders;
  - `app_action` does it: open a screen or help topic, download, pause, check for an update or delete a model, choose the heavy, fast or image model, start or stop the engine, change a setting, make an image, start a new conversation. A change asks on a card under the system-change right, and deleting a model always asks. What would stop the engine the conversation runs on (stopping it, a new heavy model, an image) waits until the answer is done. It may not change its own rights, the API keys, the server, the model folder or the cluster;
  - the cluster in both: `app_status` shows the role, the helpers found (name, chip, GPU memory, direct cable or network, reachable, in use), the transfer and any problem; `app_action` has find_helpers, add_helper, use_helper, cluster_role (helper stops the engine after the answer and starts the helper), allow_lan (always asks, with the no-password warning), start_helper and stop_helper. A Mac helper is listed like any other: both apps pin the second engine at the same commit (`ddf48f8`), so they speak the same RPC protocol; not tried with real machines;
  - before a start with helpers, each is asked on its port for 3 s; one that does not answer stays out of that start and the Cluster page and app_status say why (firewall, a Public network, helper not started) instead of the start waiting for minutes. While loading, the bytes sent are shown against about what goes to the helpers, and 90 s without a transfer is said. Tests: ClusterCheckTests (a real port on this PC, a fake helper, a fake byte counter). Not run with a real second PC;
  - `create_skill` writes `Skills\<name>\SKILL.md` after a card, and the system prompt says skills go nowhere else.
  - Run with the real Ministral in the Debug build, in its own data folder: "maak een skill c64-test ..." gave a card and the SKILL.md; "zet het denken uit" set Thinking to false after its card, once the setting names were in the tool's description (before that, Ministral asked back); "welk model raad je aan" read app_status and answered without downloading. A first version let Ministral offer a 95 GB download nobody asked for (declined is what a user would do; the test script approved it, and the partial file was removed): the prompt now says to never download, delete or switch a model on its own. Not run with a larger model.

| Mac behaviour | Here |
|---|---|
| A catalog address follows the newest version, so a file the maker replaces only fails once it has come down | Every address names one commit; the size is checked before a byte is written, and the model's download stops at once |
| A `&` process keeps the pipe open past the timeout | The timeout always works; detached programs keep running |
| Stop leaves a running command going | Stop ends the process tree |
| A `tool_call` without a result after Stop | Result "gestopt door de gebruiker" |
| Pause message on an invisible message | Visible in the chat |
| Download errors shown nowhere | On the model card |
| `engine.log` holds unfiltered upstream names | The log is filtered |
| The helper keeps running after quitting | Stops along, through a Job Object |
| An unreadable `conversations.json` is overwritten | Kept as `.bad` and reported |
| A Brave failure looks like "no results" | A message, then DuckDuckGo |
| API key visible in process arguments | In the config or environment |
| Search region always Dutch | Follows the app's language |

The same gaps still exist in MacAIMagic.

## Not done yet

**Features**

- **AMD:** no HIP engine ships, so AMD cards use the second engine through Vulkan (limited mode).
- **Images on DeepSeek and MiniMax:** wired (their vision tower goes into the pack, the engine runs it), but those models are not on the reference PC, so this has not run with a real image. GLM on the main engine and Qwen3.6 on the second engine have.
- **GLM images on a 16 GB card:** the expert pool cannot lend the encoder its 2.8 GB, so the encoder stays loaded and runs on the CPU, about 15 s per new picture against 0.14 s on the GPU. Lending on a larger card has not been run; the GPU encoder has only run on its own, on an RTX 5060 Ti (sm_120a), the other architectures are built but not run.
- **NVIDIA below RTX 20:** the toolkit used here (CUDA 13) cannot build Volta or Pascal.
- **Two heavy-and-fast models:** the heavy engine is not restarted with a lower RAM tier to make room. If the fast model does not fit beside it, one model does everything.
- **Idle unload** of the model has no setting yet.
- **Live page:** pinned RAM and the VRAM/RAM/SSD split come from the plan, not from engine telemetry.
- **Test allocation** when choosing a backend is missing; a failing driver shows up at engine start.
- **Images on other cards:** the image engine has only run on an RTX 5060 Ti (compute capability 12.0) and on the processor. RTX 20, 30 and 40 are built but not run, and Vulkan was only tried on that same NVIDIA card. A card that refuses falls back to the processor.

**Never run on real hardware**

- A clean Windows 11 PC, and any PC other than the one test PC.
- A PC with 8 or 16 GB of RAM: plans and recommendations are computed only. Ministral was measured on the test PC with limits on layers, threads and working set, which stand in for such a PC.
- DeepSeek, MiniMax, Qwen3.8 and the larger GLM models.
- The page file button: a dry run checked the commands, and the change itself needs someone to accept the UAC prompt.
- A real move of models; downloading through the app beyond a short test.
- A cluster of two separate PCs: the helper has run on the same PC only, and on its CPU build.
- The documents file dialogs and the models folder dialog past the chosen folder (the same code as the composer's, which ran).
- Images with skipped experts.
- Claude Code itself: the Anthropic API was tested directly, with and without tools.
- Web search and quick actions in the documents editor against a real model.
- Word was checked on two generated documents, by opening them and looking at the result, not with a comparison against the template.

**Release**

- The installer is not code-signed, so SmartScreen warns.
- The upstream name remains in the licence text, in model file names on download servers, in the log filter and in the original brief `WinAIMagic-PROMPT.md`.
- No separate zip is published next to the installer.
