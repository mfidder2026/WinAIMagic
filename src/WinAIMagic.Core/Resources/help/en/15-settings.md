---
title: Settings
icon: Settings
keywords: settings memory keep conversation language preferences context vision MTP port address VRAM reserve page file backend system management skills connectors tasks heartbeat notification area start with windows repeated text ngram
---
Open the settings with the gear at the top right. The parts are listed at the left; a choice counts at once, and the app remembers which part was open.

## Chat
- **Language**: Dutch, English, German or French. The model gets its instructions in the same language. The help is in Dutch and English.
- **Answers**: thinking level, maximum thinking, temperature, system prompt, and general notes (WINAIMAGIC.md).
- **Web search**: your own Brave Search key.

## Memory
Whether the model remembers things across conversations, and what it remembered: change it, forget it, or open the folder (see *Chat*). Off by default.

## Work folder
- **Files and commands in the work folder** on/off, the **folder for a new conversation**, and the rights R W X.
- **Command sandbox** and **Putting files back**: whether a command may write only in the work folder, and whether the app keeps what a step changes (see *Working in a folder*). Both are on by default.
- **Long tasks**: keep what the model learns, and go on without pausing. Without that choice the model stops after 200 steps and asks whether it may go on.

## Engine
- **Context**: from 32K to 1M tokens. More context takes more memory.
- **Images (vision)**, **MTP**, **Write repeated text faster** (text already in the conversation, such as code the model changes, in large pieces at once; with or without MTP, when the model fits whole in VRAM and RAM), **Skip experts** (GLM), **Start the engine when the app opens**, **Moving background**.
- **Keep conversations in the engine** (on by default): what the engine has read of a conversation goes to the SSD as soon as another conversation, a task or Documents gets the model, after every answer, and when the engine stops. When you go on later, also after a restart, the model does not read that conversation again. With a large model that saves minutes. A long conversation takes a few hundred MB to over a GB. It takes at most 40 GB (and never more than a tenth of the free disk); the oldest go first, and a deleted conversation takes its own along. The fixed start of every conversation (the instructions and the tools) is kept too, when the model runs on the second engine: the app has it read as soon as the model is loaded, so your first question is answered at once. That start changes every day, and when you change settings, folder or skills; at most six stay, a few hundred MB each. **Clear** frees the space at once. Not on a cluster.
- **Graphics card**: the VRAM reserve, the page file and the engine backend.
- **Server**: address, port and API key (see *Local API*). When the address is open to the network without a key, the app warns.

## System management
**Skills** and **This PC**: whether the model may look at this PC and set it up, and the rights to read and change the system. Both are on by default. The ? there opens *System management*.

## Connectors
Tools from other programs and services, with rights per connector (see *Connectors*).

## Tasks
The **heartbeat** (on or off, how often, between which hours, and whether the model may load for it), **In the background** (stay in the notification area, stop the model when the window closes, start with Windows) and whether the model stops again after a task (see *Tasks and heartbeat*).

## Sharing
A chat page for colleagues, an address for VS Code, shared folders, and your own phone (see *Sharing and your own phone*).
