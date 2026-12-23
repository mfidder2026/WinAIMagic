---
title: Models
icon: Library
keywords: model download compact Q4 MTP memory VRAM RAM SSD stream update delete fast heavy start stop images model folder repeated text ngram
---
## Which model?
A large model does not have to fit in memory entirely here. Each card says for this PC:
- **Fits in VRAM + RAM**: everything is on the graphics card and in main memory. The fast choice.
- **Streams from SSD**: what does not fit comes from the SSD while the model writes. It works, but is slower; a fast NVMe drive helps.

**System** recommends the model that suits this PC best.

| Kind | What it means |
|---|---|
| **Compact** | Made smaller, so more of it fits in VRAM + RAM. |
| **Q4** | Closer to the original weights, but larger: the most used experts sit on the graphics card, the rest in RAM or on the SSD. |
| **MTP** | GLM and Qwen guess the next tokens ahead; the same answers, written faster. Only with a graphics card: on the processor alone it made ordinary text slower. On/off under Settings → Engine. Below it, **Write repeated text faster**: text already in the conversation, such as code the model changes, is written in large pieces at once, also with the models without MTP (DeepSeek, Qwen3.6, Ministral, Ling), as long as the model fits whole in VRAM and RAM. |

**Qwen4-35B-A3B** comes in two sizes: the **Q4** and the smaller **IQ4_XS**, which answers almost as well. The smaller one is for a PC with little memory: without a graphics card and with 32 GB of RAM it fits in memory with a long conversation (65,536 tokens), the Q4 there only with a short one (8,192). With an 8 GB card and 24 GB of RAM it fits too, while the Q4 streams from the SSD. This was computed, not measured. With more memory, choose the Q4.

**Mistral 5** (Mistral, December 2026) comes in three sizes, all preview versions by Mistral that read images too. **Mistral-5-Nano Q4** (53 GB) fits from 64 GB of RAM. **Mistral-5-Nano Compact** is the same model with smaller experts (27 GB) and fits with 32 GB of RAM and a graphics card. **Mistral-5-Flash Compact** is far larger (118 GB) and fits from 128 GB of RAM; with less it streams from the SSD. Mistral 5 cannot do without thinking: with **thinking off** it thinks briefly and then answers. **Normal** and **High** are the same for this model.

**Muse-Glimmer-1.5-30B Q4** (Meta, December 2026) uses all its weights for every word, so it is mainly for a graphics card with 24 GB or more. On a smaller card a part of it runs on the processor, with a short conversation (8,192 tokens). It reads text only here. Glimmer too still thinks briefly with **thinking off**.

What fits is computed for these models, not measured.

## Two engines
The **main engine** divides a large model over VRAM, RAM and SSD. The **second engine** runs smaller models, the fast model, and the limited mode on a PC with little VRAM.

## Buttons on a card
- **Download**: resumes after an interruption, and every file is checked (sha256).
- **Check for update**: finds out in a few seconds whether there is a newer version, without reading the model. An update starts at once.
- **Update**: appears when there is a newer version; downloads only the files that differ.
- **Start this model**: loads the model to chat with; another model that runs stops first. While it runs, the button says **Stop**. At the top, the button with the model's name starts any downloaded model too, on every page.
- **Fast**: the model for small work in Documents and Beeld.
- **Images**: the model for Beeld.
- **Delete model**: frees the disk space (stop the model first).

## Model folder
By default the models are in `%LOCALAPPDATA%\WinAIMagic\models`, or the folder you chose in the setup. Choose another folder, also on another drive, under Models → Model folder → **Choose folder…**. The models move along, without downloading again.
