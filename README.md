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

Needs 64-bit Windows 10 or 11 and the Claude desktop app.

1. Download [AlwaysVoice-Setup.exe](https://github.com/TheEmeraldDream/AlwaysVoice/releases/latest/download/AlwaysVoice-Setup.exe) (55 MB).
2. Open it. Windows will probably warn you first: click **More info**, then **Run anyway**. [Why?](#windows-security-warnings)
3. Click **Install**.

That's everything. The speech model is inside, so there's nothing else to download. AlwaysVoice starts right away and each time you sign in. To remove it, use Windows Settings > Apps.

**Can't see the button?** It's mostly transparent by design, so it's easy to miss at first. Minimize your windows and look near the bottom right corner of your main screen. Hover over it and it turns solid.

### Windows security warnings

Expect a warning. AlwaysVoice is not code signed, so Windows can't verify who made it. What you see depends on your PC:

- **Downloaded installer:** SmartScreen will probably show "Windows protected your PC". To go on, click **More info**, then **Run anyway**. Your browser may also ask whether to keep the file. Only use the installer from this repo's Releases page, and be wary of copies elsewhere.
- **Built from source (below):** a warning is less likely, because the app is compiled on your own PC instead of downloaded, but Windows may still show one.
- **Smart App Control turned on (Windows 11):** it may block the app even if you built it yourself, and it has no "Run anyway" button.
- **Work or school PCs:** your organization's policy may block unsigned apps or scripts.

### Build it yourself

All the source is in this repo, so you can read it before you run it. In PowerShell, from this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This makes `AlwaysVoice-Setup.exe`, using the compiler included in Windows. The first build downloads the speech recognizer and its model from their official sites. `-ExecutionPolicy Bypass` lets just that script run without changing your PC's settings.

## Speech recognition

It uses [Vosk](https://github.com/alphacep/vosk-api), an open-source recognizer that runs on your PC. Training it on your own voice is optional and adds a second matcher that knows how you say the phrase. Licenses for the included parts are in [THIRD-PARTY.txt](THIRD-PARTY.txt).

## Good to know

This is an unofficial personal project. It finds Claude's buttons by their names, so a Claude update can break it.
