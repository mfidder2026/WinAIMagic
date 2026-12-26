---
title: Chat
icon: Chat
keywords: addition correction queue send now typing while conversation question thinking temperature system prompt context summary go on image paste copy stop new conversation delete trash screenshot watch along memory remember search code colours slower error repeated stuck
---
## Asking a question
Type your question at the bottom and press **Enter**. **Shift+Enter** starts a new line. The answer appears while the model writes; **Stop** breaks it off (also with Ctrl+.).

Scroll up while the model writes and the conversation stays where you read. **To the end** follows it again.

When no model runs yet, your question starts it by itself. Another model starts with one click: click the button with the model's name at the top and choose it, or press **Start this model** on its card under Models.

## Typing while the model works
While the model works you can still type, as in Claude. **Enter** (or the arrow) puts your message above the input field, with a clock. It goes to the model by itself as soon as the current step is done (the command or file it works on), so it reads your addition right with that result. When the model was only writing its answer, your message goes as the next question after it. Several messages go as one question.
- **Send now** stops the model where it is and sends your message at once.
- **✕** puts a message back in the input field. After **Stop** or an error, what waited comes back there too.
- While the input field holds text, Enter and Esc do not answer an approval card: click **Allow** or **Deny**.

## Managing conversations
- **New conversation**: **New conversation** at the top of the conversations in the sidebar, the pencil at the top, or Ctrl+N. There is no maximum; the list scrolls.
- **Delete**: move over a conversation and click the trash can, or select it and press Delete (also with a right-click). The app asks first. Stop a conversation that is busy first. A Studio project takes the conversations of its agents along.
- **Not sent yet**: text and images in the input field stay with their conversation when you go to another one, as long as the app is open.
- **Stopping while the model works**: the app asks first when you stop the model or quit WinAIMagic.
- **Search**: type in **Search all conversations** in the sidebar (Ctrl+Shift+F). The app searches titles, questions and answers, also for a half-typed last word; accents and capitals do not matter. A click opens the conversation at that message. Tool output and thoughts are left out. The index is only on this PC, and a deleted conversation leaves it at once.

## Memory
Under **Settings → Memory** you let the model remember things across conversations; it is off until you do. Say for example *remember that I use KickAssembler*. Each memory is a readable Markdown file. That screen shows them all; there you change the text or make the model forget one (the file goes to the Recycle Bin).
- A new conversation gets the memories. One already under way does not change, not even when you switch the memory on or off.
- In a turn that could read the web (web, browser, mail, connectors, and commands, because those can always reach the internet) the model remembers nothing. If that happened earlier in the conversation, or it read a file, the app first asks whether the sentence may be kept.
- Not in shared chats, Telegram, tasks and the Studio. What looks like a password or a key is refused.

## Buttons below the input field
| Button | What it does |
|---|---|
| Image | Add an image (also drag, or paste with Ctrl+V). Works when *vision* is on. |
| Think | Off, low, normal or high: how long the model thinks first (low 2,000 tokens, normal 8,000, high what Settings says). Works with every model that can think. Longer is better for hard questions, but slower. When the model works in steps, it thinks at most 4,000 tokens per step after the first. Choosing another level in the middle of a long conversation makes the model read that conversation once more: with DeepSeek the level stands at the top of the prompt. |
| Web | The model may search the web and read pages. |
| Work folder | Choose a folder the model may work in. |
| R W X | The rights in that folder: read, write, execute. |

## Code in colour
Code in an answer gets colours, also while the model is still writing: PowerShell, C#, Python, JavaScript, C, Rust, SQL, JSON, HTML and more, and also 6502 assembler (Kick Assembler, ACME, ca65) and Commodore BASIC. The language comes from the label above the block; without a label the code stays white. **Copy** gives plain text without colours.

## Context and summarizing
At the top of the conversation a meter shows how much of the context the conversation uses. At 80% the app first shortens long old tool output (files read, command output): the model gets its start and end, and the rest of the conversation stays word for word. If that is not enough, the model summarizes the start; the messages stay visible. **Summarize now** in the meter does it at once.

## An answer in steps
When the model works in steps (files, commands, the web), the whole answer is in one card: every thought, text and step where it came. A thought is folded, with its start on one line; while the model thinks, you see the last lines of what it thinks now. While it works you see the latest 14 parts, with **earlier steps** for the rest; only the newest text is shown whole, of an earlier one you see its first lines and **Show all**. When the answer is done, all the work before the last text folds into one line **Reasoning and N steps**.

## Watching along
When the model takes a screenshot on the way (of a program or the C64 emulator), a small copy shows with that step. After the answer they stay in a row under **Reasoning**; click one for a larger copy.

## When the same error keeps coming back
When the model gets the same error three times in one answer (from a build or a script, for example), the app tells it: what it changed did not fix the error, so it should read the line the error names, word for word, and change only that line, instead of rewriting the whole file again. This happens again after every next three times. You see the note when you open that step. Line numbers do not count: an error that moved a few lines counts as the same one.

When the model writes the same file in full three times in one answer, and no command runs or builds it in between, the app says that too: build or run it now and fix only what goes wrong. A command counts when it names the file (for example `python c64kbuild.py intro.asm` or `build\intro.prg`).

## When the model stops before it is done
Local models sometimes stop halfway. The app notices and tells the model to go on; you see that in the conversation. If it stops three times in a row, the app asks you to say "go on" or to give a hint.

## Settings for answers
Under **Settings → Chat**: thinking level, how long the model may think at most (16,000 tokens by default), temperature (higher is more creative) and your own system prompt.

> General notes the model should know in every conversation go in WINAIMAGIC.md: Settings → Chat → System prompt → **Open file**.

Conversations are kept on this PC. Delete one with a right click in the sidebar.
