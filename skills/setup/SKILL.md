---
name: setup
description: Install, update, repair or remove DeskMurmur, the "Hey Claude" voice box for Windows. Use when the user asks to set up, update, fix or uninstall DeskMurmur.
---

# Set up DeskMurmur

Windows 10 (2004 or newer) or 11 only. On anything else, say so and stop.

1. Find the folder with `Install.cmd`. As a plugin it is `${CLAUDE_PLUGIN_ROOT}`. If you are reading this on GitHub, first clone or download https://github.com/choclateoreo/deskmurmur into the user's Downloads folder.
2. Tell the user in two or three lines what will happen, and wait for a yes:
   - it may install Python, FFmpeg and Claude Code with winget, and downloads 226 MB of speech models
   - the app listens to the microphone for "Hey Claude", everything it hears while its box is open goes to Claude, and Claude can see the screen, click and type
   - what they ask counts toward their own Claude plan
3. Open the installer in its own window with `explorer.exe "<folder>\Install.cmd"`, using backslashes. Do not run install.ps1 directly: started from the Claude desktop app, its shortcuts would be invisible to the rest of Windows.
4. Ask the user to answer the questions in that window. If a browser opens, they sign in to Claude there themselves. Never ask for, type or read a password or code.
5. Check `%USERPROFILE%\deskmurmur-setup.txt` until it says `DONE` or `FAILED: <reason>`. If it says `Missing:`, the downloads are listed at https://github.com/choclateoreo/deskmurmur#what-you-need. On any other failure, explain the reason plainly and help fix it, then open the installer again.
6. When it is done, tell them to say "Hey Claude, which window is open?" as a first try. If it hears nothing, they can pick another microphone under Menu.

To update, get the newest files and open `Install.cmd` again. To remove it, open `Uninstall.cmd` the same way.
