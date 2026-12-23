---
title: Sharing and your own phone
icon: Share
keywords: share sharing colleague network chat page access code browser VS Code Continue Cline port 8090 firewall folder logo name phone tailscale wifi wi-fi QR pair pairing code connected globe
---
Under **Settings → Sharing** you make this PC's model available on your own network, in three ways: a chat page for colleagues, an address for programs such as VS Code, and your own phone. Everything is off until you turn it on.

## A chat page for colleagues
1. Turn on **Share on the network**.
2. Windows asks once whether WinAIMagic may receive connections. Choose **Allow**, otherwise nobody gets in.
3. Give your colleague the address and the **access code**. The page works in any browser.

There a colleague can ask questions, have the web searched, and add files and images. Each browser sees only its own conversations. They are kept on this PC: you see them all in the sidebar, with a globe.

Requests take their turn with your own conversations. If the model is not loaded, it loads at the first question. After ten wrong codes from one address the door closes to that address for ten minutes. With **New code…** the old code stops working at once.

Under **Name and logo** you give the page a name and a logo of your own. They show on the login screen, in the page's sidebar and on the browser tab.

## Shared folders
A colleague can work in a folder with the model when you share it under **Shared folders**. They choose such a folder, or a folder inside it. The model reads and writes files there. Every file it writes is first approved by the colleague in the browser, also where you allowed writing for yourself. A right you set to Deny stays a no.

**Commands cannot be run in the shared chat**, not with an approval either: a command runs as your user and can reach other devices in your network. That also holds when you go on yourself in a colleague's conversation. If something has to be run, start a new conversation of your own in that folder.

> Whoever has the code can read and change everything in a shared folder. Only give it to people you trust. Check a script or program from such a folder before you start it, or before you let the model or the Studio work with it: what you start runs with your rights.

Your mail, programs, system settings, tasks and connectors cannot be used from the chat page. When the browser for the model is on, a colleague gets a separate private window, without your logins. That window and the reading of web pages open addresses on the internet only: not this PC, your router or your NAS. Your system prompt and your general notes (WINAIMAGIC.md) do apply in every conversation, also a colleague's: do not put anything secret in them. A colleague's conversation adds nothing to them.

## VS Code and other programs
The address `http://<address of this PC>:8090/v1` is OpenAI-compatible. The access code is the API key. In VS Code, for example, use the Continue or Cline extension. The settings show the address, the model and a ready `config.yaml` for Continue, each with a **Copy** button. A program sends an image in the request itself; the PC does not fetch an image by its address.

## Your own phone
On your phone you get all your own conversations, with the same tools and approvals as on the PC. A message you send while the model works goes with its next step.

1. Install **Tailscale** on this PC and on your phone, and sign in on both with the same account. It is an encrypted connection between your own devices, at home and away.
2. Turn on **Use from your phone** and click **Pair a phone…**.
3. Scan the QR code with your phone's camera. Or open the address, tap **Pair your phone** and enter the code.

The pairing code works once, for ten minutes. Your phone gets a key of its own; the PC keeps only a check number of it. **Unpair** shuts a phone out again.

It also works without Tailscale, with **Also over Wi-Fi, without Tailscale**. Then your phone only works on the same network as the PC, and the connection is not encrypted: anyone watching that network can see the key. Only do this on your own network at home. Your phone remembers the pairing per address.

What needs administrator rights is always approved on the PC itself.

## Who is connected?
Beside the name WinAIMagic in the sidebar is a green mark as long as somebody uses the page, your phone or a program. Hover over it to see who; a click opens these settings. Whoever asks nothing for 20 seconds no longer counts.

## When it does not work
- **The page does not open**: try the other address. Check in Windows Security → Firewall & network protection → Allow an app through firewall that WinAIMagic is listed, for the kind of network you are on.
- **The PC sleeps**: then it cannot be reached. As long as the model is loaded the PC stays awake; after that your Windows power settings apply.
- **The window is closed**: WinAIMagic stays in the notification area at the bottom right and keeps sharing (Settings → Tasks → In the background).
- **"Port 8090 is not free"**: another program uses that port. Choose another one and pass on the new address.
- The **Log** page names every question under "Delen", without the code.
