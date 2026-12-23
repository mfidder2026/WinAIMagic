# Speed and memory

What was measured, on which PC, and what is only computed. The short version is in the [README](../README.md); the raw method is in [RESEARCH.md](RESEARCH.md).

## A laptop processor without a graphics card

Measured on 23 December 2026 with **Compare** in 1.14.54, once per model ([raw data](measurements/2026-12-23-laptop-processor-1.14.54.json)). The PC is a mini PC with a laptop processor: AMD Ryzen 9 4900H, 32 GB of RAM, Windows 11. The app computed on the processor alone.

| Model | Load | Prompt reading | Writing |
|---|---|---|---|
| Ling-3.0-tiny Q4 | 8 s | 101 tok/s | **27.7 tok/s** |
| Qwen4-35B-A3B Q4 | 17 s | 29 tok/s | **7.9 tok/s** |

In an ordinary conversation Ling wrote about 21 tok/s. A laptop with a more economical processor or slower memory is slower.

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

The owner measured all four again with 0.2.6 on 5 November ([raw data](measurements/2026-11-05-app-0.2.6.json)). GLM wrote 8.5 tok/s that time. Qwen3.6 wrote 31.4 tok/s, with the experts of 28 layers on the processor instead of 23; why the plan gave it fewer layers on the card that time has not been looked into.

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
