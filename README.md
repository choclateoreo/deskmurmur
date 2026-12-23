# DeskMurmur

Say **"Hey Claude, open Notepad and type hello"** and Claude does it on your Windows PC.

DeskMurmur is a small voice box that sits on top of your screen. It uses the Claude subscription you already have, through Claude Code. There is no extra fee and no API key.

![The DeskMurmur box showing a reply](docs/box.png)

> **Unofficial.** DeskMurmur is a hobby project. It is not made, endorsed or supported by Anthropic. Claude is a trademark of Anthropic.

## Install

You need Windows 10 (2004 or newer) or 11, a microphone, and a paid Claude plan that includes Claude Code.

**Let Claude do it.** Send this to Claude Code, or to the Code tab of the Claude desktop app:

```
Set up DeskMurmur from https://github.com/choclateoreo/deskmurmur for me. Follow skills/setup/SKILL.md in that repo.
```

**Or do it yourself.**

1. Click **Code > Download ZIP** above and extract it.
2. Double-click **Install.cmd**. If Windows warns that it is from the internet, that is because it is not signed. You can read every line of it first.
3. If you are not signed in to Claude yet, your browser opens so you can sign in to your own account.

**Or add it as a Claude Code plugin,** then run `/deskmurmur:setup`:

```
/plugin marketplace add choclateoreo/deskmurmur
/plugin install deskmurmur@deskmurmur
```

The installer asks before it adds anything you are missing (Python, FFmpeg, Claude Code). The app is built on your PC from the source in this repo.

## Use

| To | Do this |
|---|---|
| Ask for something | Say "Hey Claude" or "Hey Jarvis" and what you want, or press Ctrl+Alt+T |
| Change your mind | Say "Hey Claude" again while it works |
| Stop it | Press Ctrl+Alt+T, or the Stop button |
| Answer a question it asks | "Hey Claude, yes" |
| Put it away | Close. It keeps listening from the ^ arrow by the clock |
| Turn listening off, change microphone, or quit | Menu |

## Read this before you use it

- **It clicks and types on your PC without asking each time.** It is told to ask before it sends, deletes, installs or submits anything, and never to buy things or type passwords. Those are instructions to an AI, not a hard lock. Watch it.
- **Anyone your microphone can hear can give it orders,** including a video on your speakers. Turn listening off when that matters.
- Text on your screen could try to trick the AI. Don't use it around things you can't afford to get wrong.
- It understands English only, and the small speech model mishears some words.
- It reads normal apps well, and games badly.

## Privacy

- Your voice is turned into text on your PC. Sound is never saved or uploaded.
- Only what you say after the wake phrase goes to Claude, with the screen text and small pictures Claude looks at to do the job.
- DeskMurmur has no server, no account and no tracking. Claude Code handles the sign-in, and DeskMurmur never sees your password.
- Claude Code keeps its usual chat history on your PC.

## Usage

Waiting for "Hey Claude" uses none of your plan. Requests do. It uses Claude Haiku, the small fast model, and reads the screen as text instead of sending constant screenshots. To use a stronger model, change `MODEL` at the top of `talk.pyw`.

## How it works

microphone → FFmpeg's Whisper filter → Claude Code → `live-screen` (Windows UI Automation: reads the screen as text, clicks, types)

- `app/talk.pyw`: the box, wake phrase and requests. `python talk.pyw --selftest` in the installed folder checks the parts.
- `app/DeskMurmur.cs`: the Windows app and its icon by the clock
- `live-screen/`: the screen reader

Remove it with **Uninstall.cmd**.

## Licence

[MIT](LICENSE). Downloaded separately at install: the [Whisper tiny.en model](https://huggingface.co/ggerganov/whisper.cpp) (MIT), and if you need them Python, FFmpeg and Claude Code under their own licences.
