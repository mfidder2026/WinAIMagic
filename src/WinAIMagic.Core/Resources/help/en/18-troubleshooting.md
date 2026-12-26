---
title: Troubleshooting
icon: Repair
keywords: battery charger energy saver heat log page log file error message did not start NVIDIA pack DLL problem error does not work slow will not start stuck memory VRAM download failed Defender UAC log
---
## The engine does not start
- At the top it then says **did not start** with the reason; point at it for the whole message. The **Log** page in the sidebar (its icon turns pink) says what went wrong and why, and shows the log files.
- Open **System** and look at what is orange; usually there is a button next to it. On a PC with an NVIDIA card, System also installs the NVIDIA pack: without it a model runs in the limited mode.
- When Windows Defender blocks the engine, **Open Windows Security** opens the right page.
- Close large programs and games, and choose a smaller model when needed.

## Writing is slow
- Look under **Live** whether a lot is read from the SSD, and whether the VRAM is full. Then the model does not fit entirely: choose a compact model or close other programs.
- A page file that is too small makes the engine much slower: **System** says so and offers **Set up**.
- Set **Think** to low or off for simple questions.
- When there is an orange line above the input field, something outside the app holds the model back, and the line says what to do about it: another program on the graphics card, memory that is full, the battery or a charger that is too weak, energy saver, or a processor that may or can do less. When WinAIMagic is not in front you get one notification of it. The app does not read the temperature of the graphics card.
- A long context makes prompt reading slower. Start a new conversation, or let the conversation be summarized.

## The model stops halfway or repeats itself
Say "go on", or give a hint. For work in a folder a short note in WINAIMAGIC.md helps.

## A download fails
Press **Download** again: the download goes on where it was. When the card says there is a newer version, use **Update**. When a file arrived damaged, **Download** fetches that file again.

## Conversations or tasks could not be read
The app then starts empty and throws nothing away: the old file is beside it with `.bad` after its name. The message names the place.

## A system change did not work
- The model says afterwards which step failed; it is also shown with the steps in the conversation.
- Ask the model to undo the change: the steps that did run go back.
- When you answered No to the Windows prompt (UAC), nothing was changed.

## The Windows prompt (UAC) does not appear
It can be behind the WinAIMagic window. Look in the taskbar, or press Alt+Tab.

## The Log page
**Log** in the sidebar has two parts.
- **Now**: what goes wrong at this moment, in plain words. A model that did not start, with the reason and **Again**; an image or speech that did not work; and which engine the app chose. When it says the NVIDIA pack is missing, **Go to System** takes you to the button that installs it.
- **Log files**: what the engines and the app write down, per part (model, fast model, image, speech, Studio, app). **App** says line by line what the app did and what went wrong; **App, details** has the full error messages. Every line has an icon: a red cross for an error, an orange triangle for a warning, a terminal for the command the engine started with, and an i for a line of the app itself. Each tab shows its number of errors. While a model loads, new lines appear at the bottom by themselves.

**Only errors and warnings** shows just what matters. The copy button puts the lines on the clipboard, to share them; the file button and **Open folder** open the full log files.

- **Previous run** shows the log file of the last time that part ran, when it is still there. That helps when the engine stopped and has already started again.
- **Save all logs…** puts all log files in one zip, with a few lines about the app and the PC. It holds folder names of your PC; look it over before you share it.

## Still stuck?
Copy the message from the **Log** page, open **Compare → Export measurement**, or look in `%LOCALAPPDATA%\WinAIMagic\engine.log`.
