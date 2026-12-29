---
title: Privacy and safety
icon: Lock
keywords: privacy safety local cloud data password key prompt injection UAC
---
- **Everything local**: the model runs on this PC. Your conversations, files and documents do not go to an AI service.
- **What does go to the internet**: search queries and web pages (only when **Web** is on), downloading models, and what you share yourself with **Share on GitHub**.
- **Rights**: in a work folder, and for system management, you decide what the model may do without asking.
- **Commands**: a command from the model can write only in the work folder; Windows enforces that. Windows cannot close off reading and the internet: a command can read the files that you can read (see *Working in a folder*).
- **Passwords and keys**: the app never asks for your password. When administrator rights are needed, Windows itself asks for permission (UAC). API keys are stored encrypted in the settings.
- **Prompt injection**: a web page or file can contain text that tries to steer the model. That is why you approve changes yourself, and the app warns when a plan follows reading the web, the browser or your mail; "always allow" does not count for system management then.
- **Memory and search**: what the model remembers (when you turn that on) is in readable files on this PC, and so is the search index over your conversations. They go nowhere.
- **Network**: the API and cluster helpers only listen on this PC or on the direct cable by default.
- **Connectors**: a connector on the internet sends what the model passes along to that service; one on this PC does not. Tokens are in the Windows Credential Manager.
- **Tasks**: a task or heartbeat works with the same rights as a conversation. A change always waits for your approval, also when you are not there.
- **Telegram**: your messages and the answers go through Telegram's servers, not end-to-end encrypted. Only paired accounts get an answer; the token is in the Windows Credential Manager. The model and your files stay on the PC.
- **Agent**: e-mail, the browser, programs and speech are off by default. Mail stays in Outlook; the browser window has its own cookies; reading aloud and speaking happen on this PC: the speech model understands you here, Telegram voice messages too. Sending, buying and deleting ask every time.
- **Recordings**: the sound, the texts and the reports stay on this PC. They only go to a model that runs here itself, and not to the chat, the phone, Telegram or a cluster. In an online conversation the app also records the sound of Teams, Zoom or another app, only when you start the recording. When you switch on the question whether to record, the app looks which app uses the microphone: no window titles, and only the name of the app goes into the log with the time. Tell everybody that you record.
- **Sharing**: off by default. When you turn it on, WinAIMagic listens on your own network, on a port of its own and with an access code. The connection is not encrypted, so share only on a network you trust. Colleagues' conversations are kept on this PC. Your phone gets in over Tailscale (encrypted), and over Wi-Fi only when you turn that on; the PC keeps only a check number of its key.
- **Shared chat**: someone who joins through the chat page cannot have the model's search, page reading or browser open addresses on this PC or in your own network, not by a redirect either. An image on the internet shows as a link, so it is not fetched unasked. Commands cannot be run there; reading and writing files in a shared folder can (see *Sharing and your own phone*).
