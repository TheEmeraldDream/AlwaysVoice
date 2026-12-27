# AlwaysVoice

A small Windows tray app that starts voice mode in the Claude desktop app when you say "Hey Claude" or click a button on your desktop.

It presses Claude's own voice buttons, so it needs no API key. The app makes no internet connections itself: it matches the wake phrase on your PC and never saves or sends that audio.

## Use it

- **Start:** say "Hey Claude", or click the desktop button. It continues whatever chat is open.
- **Stop:** say "Goodbye Claude", click the button again, or stay quiet for a minute. In Claude Code sessions, use the button or end the call in Claude.
- **Pause:** press Ctrl+Alt+V. It also pauses itself when another app is using the microphone or the PC is locked.
- **Train it on your voice:** right-click the tray icon and choose Train "Hey Claude".

## The desktop button

It stays faint and behind your windows until you hover over it. Drag it anywhere. To make it easier to see, right-click it and choose Button opacity, from 12% to 100%. The dot shows what the app is doing:

![Button colors: blue waiting, green listening, grey paused, amber starting or retrying](images/status.png)

It also dresses for the time of year, using only the PC's clock:

![Seasonal looks for the button, with the dates each one shows](images/looks.png)

## Install

Needs Windows, the Claude desktop app and US English speech recognition. In PowerShell, from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

It starts by itself the next time you sign in. To start it now, run `AlwaysVoice.exe` in the `AlwaysVoice` folder inside your user folder. To remove it from startup, run `uninstall.ps1`.

**Can't see the button?** It's mostly transparent by design, so it's easy to miss at first. Minimize your windows and look near the bottom right corner of your main screen. Hover over it and it turns solid.

### Windows security warnings

AlwaysVoice is not code signed, so Windows can't verify who made it. What you see depends on your PC:

- **Built with the steps above:** you normally won't get a warning, because the app is compiled on your own PC instead of downloaded.
- **Copied or downloaded as a ready-made `AlwaysVoice.exe`:** SmartScreen may show "Windows protected your PC". This project doesn't publish a ready-made exe, so be wary of any you find elsewhere.
- **Smart App Control turned on (Windows 11):** it may block the app even if you built it yourself, and it has no "Run anyway" button.
- **Work or school PCs:** your organization's policy may block unsigned apps or scripts.

Both commands use `-ExecutionPolicy Bypass`, which lets just that script run without changing your PC's settings. All the source is in this repo, so you can read it before you run it.

## Good to know

This is an unofficial personal project. It finds Claude's buttons by their names, so a Claude update can break it.
