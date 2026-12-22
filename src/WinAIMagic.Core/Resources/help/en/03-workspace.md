---
title: Working in a folder
icon: Folder
keywords: work folder files panel preview picture source code developer folder files write read execute command rights allow ask deny WINAIMAGIC.md learned PowerShell sandbox keys passwords internet restore undo put back snapshot git server running
---
Give the model a folder, and it can really work there: read and write files, run scripts, read logs and keep improving until it works. Commands run in PowerShell.

## Choosing a work folder
Click **Work folder** in the chat and choose a folder. The folder applies to that conversation.

## The files alongside
The **</>** button next to the work folder turns on a panel to the right of the chat with the files of the work folder. Click a folder to open it, or a file to see it below the list: text and code in colours, or a picture. A small picture, such as a sprite, is enlarged and stays sharp. What the model writes shows up within a second, also in the file that is open; a dot marks what was just changed.
- The panel only reads. With a right-click you open a file in its own program, show it in File Explorer or copy its path. The panel does not start programs or scripts.
- At the top of the panel: collapse all, refresh, and open the folder in File Explorer or in Terminal.
- Of a binary file (such as a .prg) there is nothing to show; of a file over 1 MB you see the start. Hidden files and .git stay out.
- Drag the left edge to make the panel wider, and the line below the list to make the preview taller.

## Rights: R W X
Next to the folder button are three letters. For each kind of action you choose **Allow**, **Ask first** or **Deny**:
- **R – Read**: look at folders and read files (default: allow)
- **W – Write**: create and change files (default: ask first)
- **X – Execute**: run commands, scripts and apps (default: ask first)

With "ask first" a card shows exactly what the model wants to do. Choose **Allow**, **Deny** or **Always in this conversation**. Enter is Allow, Esc is Deny.

> The model can only write inside the work folder. A link pointing outside the folder does not work.

## Commands run in a sandbox
What the model starts with **Execute** runs one step lower than your own programs, in the Studio too. Windows enforces that, also for the scripts and programs the command starts:
- **Writing** works only in the work folder, and in temporary folders and build caches of WinAIMagic. A command cannot change your other files or your Windows settings. Not protected are a stick or drive with FAT32 or exFAT (it has no rights per file) and the folder `AppData\LocalLow`, which Windows itself leaves open.
- **Git** works as usual (add, commit, branch, merge), but the model cannot change `.git/config` and `.git/hooks`: git starts what they name outside the sandbox. A new `git init` or `git clone` is allowed; afterwards the app switches off hooks and settings that start a program. They stay there with `.winaimagic-off` behind their name.
- **Opening** with `start` works for documents, folders and web addresses. A script or a program just built starts inside the sandbox.
- **A mark on your files**: Windows has to know where a command may write. So the app puts a mark on the files in the work folder. Your own programs do not notice it. It goes away when you turn the sandbox off, or when you do not use the folder for a month.

> **What the sandbox does not stop:** reading and the internet. Windows cannot close those off for a single program. The app does refuse a command that names a place with keys, passwords, browser profiles or mail (such as `.ssh`), but a script can get around that. So read what you allow.

A few things do not work inside the sandbox: `winget`, `ping`, apps from the Microsoft Store, and Git Bash while you have a Git Bash window open yourself. Do those yourself in Terminal, or turn off **Run commands in a sandbox** under Settings → Work folder. What a command installs with `npm install -g` or `pip install --user` goes into a folder of WinAIMagic: the next commands find it, your own Terminal does not.

Some folders cannot have it: your whole user folder, a whole drive, a network drive, a folder with WinAIMagic's own data, or a folder with more than 200,000 files. Commands run there without the sandbox; the result of the command and the settings say so.

## Putting files back
Before and after each step that changes files, the app keeps a snapshot of the work folder. Below the answer you see what changed: click a file for the lines, and **Put everything back** to return the folder to how it was. Open a step to put back only that step.
- Only the files of those steps go back; what you did in other files stays. If you changed a file after that, the app says so first. **Undo** reverses the putting back.
- The first time in a folder the app reads all files: about a second per thousand files. After that it takes a fraction of a second per step.
- The snapshots are in a store of the app, separate from your own git, and stay for 30 days. Turn them off or clear them under Settings → Work folder.
- Not kept: files above 50 MB, and folders a build or install makes again (such as `node_modules`, `.venv`, and `bin` and `obj` of a .NET project). There is no snapshot around a command when the work folder is a whole drive or your whole user folder, or has more than 20,000 files or 1 GB; the answer then says so.

## Programs that keep running
A command can start something that keeps running, such as a test server or a game. This is how they do not pile up:
- **Without a window** (a server) it stops when the model starts a next program in the same conversation, when you delete the conversation, and when you quit the app.
- **With a window** (a game, an editor) it is yours and stays open, also when you quit the app. Only when the model starts the same program again does that take its place.
- **In the Studio** everything an agent left stops, also with a window, as soon as its task is done.

## WINAIMAGIC.md: notes and what the model learns
- Put a file **WINAIMAGIC.md** in the work folder with what the model should know about it, such as how to build the project. A new conversation reads it with its first message.
- A conversation keeps the notes as they were when it began. That way the model does not have to read a long conversation again when a lesson is added. A change counts for new conversations, and for a running conversation after it has been summarized. If the model should know something right away, say it in the chat.
- After a task of a few steps the model writes under *Learned* what worked and what did not, so it does not make that mistake again. You can turn that off under Settings → Work folder → Long tasks.

## Good to know
- A command that takes too long is stopped after the time-out, with everything it started. Programs with a window stay open.
- Commands in the work folder get no administrator rights. For Windows settings there is *System management*.
- Without developer tools (such as Python or Git) the app tells the model they are missing.
