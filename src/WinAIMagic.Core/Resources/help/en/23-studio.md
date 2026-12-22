---
title: Studio: a team of agents
icon: Team
keywords: studio team agents agent director designer programmer artist tester reviewer c64 commodore game website project parallel second model review quality check lesson attempt git
---
In the **Studio** a team of agents makes a project together in a folder: a game, a website, a program. Each agent is a conversation of its own, and several work at the same time.

## The team
- The **director** divides the work and guards the quality. It does not write code itself.
- The **designer** writes DESIGN.md: what it will be, who gets which files, the rounds, and a numbered list **Done when**.
- The **programmer** writes the code and builds until there are no errors.
- **Graphics & sound** makes figures, pictures (with the image model) and music.
- The **tester** runs the project and writes PASS or FAIL per check in TESTREPORT.md.
- The **reviewer** reads the code for real mistakes and writes REVIEW.md.

It is done only when every check is PASS and the reviewer finds no more mistakes. The director commits every round that builds with git.

## Starting a project
1. Choose **Studio** in the sidebar.
2. Choose a folder and describe what the team makes, as precisely as you can.
3. Click **Start the studio**.

Under the project you see what everyone does now, which checks passed, the lessons and the rounds. In the sidebar the agents stand indented under their director. Click one to read its conversation or to say something. **Stop all** stops the whole team, **Go on** lets the director go on where it was.

## Learning and checking
- **Lessons**: every mistake becomes a line in LESSONS.md, and every new agent gets those with its task. Lessons that hold for every project are under **Team and models**.
- **Fixed check**: a command that ends with 0 when the work is right, for example `.\build.ps1`. The app runs it itself after every agent that changed something.
- **Attempts**: the director lets two or three agents try a hard step at the same time, each in its own copy of the project (a git worktree). The best one stays. This needs git on the pc.

## Two models
Under **Team and models** you choose which model the team runs on and how many agents work at once (2 to 6). That model is also the chat's model. It has to fit in VRAM + RAM completely: a model that streams from the SSD or runs on the main engine does the team's work one by one. More agents at once means a smaller context for each.

The **second model** runs beside it on an engine of its own and makes other mistakes than the team, which is what a design and a review need. The list shows only models that still fit. When it does not fit on the graphics card, it computes on the processor. That is slower, but the team notices little of it.

With an **image model** the agents draw figures. The app turns them into sprites itself, also for the Commodore 64.

## What the team may do
With **Agents work in the project folder without asking** the team works on while you are away: writing and commands in that folder go without a card. What you forbid under Settings → Work folder stays forbidden. Switched off, every agent asks you on a card. The memory, your mail and your programs are not available to the agents.

To steer the team, write in the director's conversation, or in `WINAIMAGIC.md` in the project folder: every agent reads your notes with its next step, also one that is already working. When an agent works on for long, the director hears what it is doing. If it goes round in circles, the director stops it and gives a smaller task to a new agent.

## Changing the roles
Each role is a Markdown file (button **Edit roles…**). At the top: the name, the model (`team` or `review`) and the files the role may write; below that the instructions. Add a role of your own with a new file.
