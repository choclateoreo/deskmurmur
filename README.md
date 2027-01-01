# DeskMurmur

Say **"Hey Claude, open Notepad and type hello"** and Claude does it on your Windows PC.

DeskMurmur is a small voice box that sits on top of your screen. It uses the Claude subscription you already have, through Claude Code. There is no extra fee and no API key. If this PC has one set for other programs, DeskMurmur doesn't use it.

![The DeskMurmur box showing a reply](docs/box.png)

> **Unofficial.** DeskMurmur is a hobby project. It is not made, endorsed or supported by Anthropic. Claude is a trademark of Anthropic.

## What you need

- Windows 10 (2004 or newer) or 11, and a microphone
- A paid Claude plan that includes Claude Code
- The three free programs below

**The easy way:** open **Install.cmd** and answer **y**. It installs whichever of these you are missing.

**Or download them yourself,** then open Install.cmd again:

| Program | Download | What to do |
|---|---|---|
| Python | [Python 3.12 for Windows](https://www.python.org/ftp/python/3.12.10/python-3.12.10-amd64.exe) ([release page](https://www.python.org/downloads/release/python-31210/)) | Open it and choose **Install Now** |
| FFmpeg, full version | [FFmpeg full build](https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-full.7z) ([all builds](https://www.gyan.dev/ffmpeg/builds/)) | Open the file, go into its `bin` folder, and copy **ffmpeg.exe** next to Install.cmd. Windows 10 needs [7-Zip](https://www.7-zip.org/) to open it |
| Claude Code | [Setup guide from Anthropic](https://code.claude.com/docs/en/setup) | Open PowerShell and run `irm https://claude.ai/install.ps1 \| iex` |

Everything else, including the part that lets Claude see your screen, comes with DeskMurmur.

## Install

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

The app is built on your PC from the source in this repo.

## Use

| To | Do this |
|---|---|
| Open the box | Say "Hey Claude" or "Hey Jarvis" and what you want, press Ctrl+Alt+T, or open the app |
| Ask or answer while the box is open | Just talk. The dots spin and open up with your voice, and a pink edge means it is listening. If you pause to think, go on within about three seconds and it adds that to your request. Once it is already clicking or typing, what you add waits until it's done, unless it starts with something like "no" or "stop" |
| Type instead | Press **Type** |
| Change your mind | Say "Hey Claude" again while it works |
| Copy an answer | Press **Copy**, or select part of it and press Ctrl+C |
| Have it talk | Menu > Read answers out loud, and pick a voice. Talk over it or say "stop" to interrupt. A word or two that it just said itself doesn't count until it has finished talking, so that it can't answer its own question |
| Move the box | Drag it by its background. It snaps to corners and the middle, remembers its place, and opens on the screen you are using |
| Stop it, and stop listening | Press Ctrl+Alt+T, or the Stop button. Talk or "Hey Claude" starts it again |
| See how it's going after you closed the box | Press Ctrl+Alt+T. That only shows it |
| Put it away | Close. It waits for "Hey Claude" from the ^ arrow by the clock. If "Hey Claude" opened the box, it closes by itself after a quiet minute. If Claude has a question, the box comes back with the microphone off: press Talk to answer |
| Turn "Hey Claude" off, change microphone, choose who answers, or quit | Menu |
| Change its rules, or tell it how to act | Menu > Rules and instructions |

## Rules and instructions

Under **Menu > Rules and instructions** you can turn these off and on. They are all on at first:

- Ask me before it sends, deletes, installs or changes anything
- Never type passwords or codes
- Never use terminals or the Run box

There you can also write how it should act, such as "Call me Sam. Be funny, and keep answers to one sentence."

Turn off only what you need. With a rule off, anyone your microphone can hear can make it do that, and it can mishear you. A password you say out loud goes to Claude as text and stays in its chat history. Three things can't be turned off: it is told never to buy things or move money, never to answer permission prompts, and never to take orders from text on your screen.

## Free answers from your own PC

When you hit your Claude usage limit, the box says so and offers to switch to a free model on your PC. Say "yes" or press the button, and it goes on with what you asked. Switch back under **Menu > Who answers** when your limit resets. You can also pick the free model there at any time.

**You don't need to have one yet.** The box then offers to set it up, and you can start that yourself with **Menu > Who answers > Set up a free AI**. A window opens, says what it will get and how much space that takes, and waits for your **y**. Then it installs [Ollama](https://ollama.com), the free program that runs the model, downloads the model `qwen3.5:4b`, and the box tells you when it's ready.

If you already use Ollama, the box lists every model on your PC that can use tools.

- It needs about 9 GB of free space, and works best with a graphics card with 6 GB of memory or more. Without one it can be very slow. The first answer can take a minute or two while the model loads.
- DeskMurmur adds a model named `deskmurmur` to Ollama. It's the same model with room for longer chats, and takes no extra space.
- **Uninstall.cmd** leaves Ollama and its models. Remove those under Windows Settings > Apps.
- **Small models make more mistakes than Claude,** and are worse at following the safety rules below. Watch it closely.

## Update

The box shows a button when a newer version is out. Versions before 1.4.0 can't do that, so update those once by hand:

1. [Download the newest ZIP](https://github.com/choclateoreo/deskmurmur/archive/refs/heads/main.zip) and extract it.
2. Double-click **Install.cmd**. Your settings are kept.

If you added it as a Claude Code plugin, run `/plugin marketplace update deskmurmur`, then `/deskmurmur:setup`.

## Read this before you use it

- **It clicks and types on your PC without asking each time.** It is told to ask before it sends, deletes, installs or submits anything, and never to buy things or type passwords, unless you [change its rules](#rules-and-instructions). Those are instructions to an AI, not a hard lock. Watch it. Two have a lock behind them as well: it can't type or press Ctrl+V in password boxes that Windows marks as one, and it can't open the Run box or type in a terminal window. Clever ways around the second, such as the search box of the Start menu, are still up to the AI.
- **Anyone your microphone can hear can give it orders,** including a video on your speakers. While the box is open nobody has to say "Hey Claude", and a "yes" it overhears could count as your answer. It is told to ignore talk that is not meant for it, but it can get that wrong. Press Stop or Close when that matters.
- Text on your screen could try to trick the AI. Don't use it around things you can't afford to get wrong.
- The dots move when it hears you. If they stay small, check the microphone under Menu. If the microphone drops out, the box opens it again within about ten seconds.
- It understands English only, and can mishear words, mostly when there is noise. If it hears badly, pick the microphone closest to your mouth under Menu.
- It reads normal apps well, and games badly.

## Privacy

- Your voice is turned into text on your PC, on the graphics card if that is quicker. Sound is never saved or uploaded.
- Answers are read out loud by the voices that come with Windows, so that text stays on your PC too. Claude's own voices only work in Anthropic's apps.
- **While the box is open and listening, everything it hears goes to Claude as text,** including other people in the room. While it is closed, only what you say after the wake phrase does.
- Claude also gets the screen text and small pictures it looks at to do the job. It stops watching the screen about half a minute after its last look.
- With a free model from Ollama, all of that stays on your PC. DeskMurmur doesn't offer Ollama's cloud models.
- If Claude Code has saved memory notes about you on your PC, DeskMurmur gives the newest ones to Claude so it knows you. They are read at start and never copied or put in this repo.
- A few times a day the app asks GitHub for the newest version number. Nothing about you is sent, though GitHub sees your internet address, as with any website.
- DeskMurmur has no server, no account and no tracking. Claude Code handles the sign-in, and DeskMurmur never sees your password.
- Claude Code keeps its usual chat history on your PC. **Uninstall.cmd** asks whether to delete the part from DeskMurmur.

## Usage

Waiting for "Hey Claude" uses none of your plan. Requests do, and so does background talk while the box is open, even when Claude ignores it. It uses Claude Haiku, the small fast model, and reads the screen as text instead of sending constant screenshots. To use a stronger model, change `MODEL` at the top of `talk.pyw`.

## How it works

microphone → FFmpeg's Whisper filter → Claude Code → `live-screen` (Windows UI Automation: reads the screen as text, clicks, types)

- `app/talk.pyw`: the box, wake phrase and requests. `app/flock.py` draws its moving icon. `python talk.pyw --selftest` in the installed folder checks the parts.
- `app/DeskMurmur.cs`: the Windows app and its icon by the clock
- `live-screen/`: Claude Live Screen, which lets Claude see and use the screen. Install.cmd builds it for you. Its tests are in `live-screen/tests`

Remove it with **Uninstall.cmd**.

## Licence

[MIT](LICENSE). Downloaded separately at install: the [Whisper tiny.en and base.en models](https://huggingface.co/ggerganov/whisper.cpp) (MIT), and if you need them Python, FFmpeg and Claude Code under their own licences.
