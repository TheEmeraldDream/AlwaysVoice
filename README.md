# AlwaysVoice

A free "Hey Claude" wake word for the Claude desktop app on Windows. Say it, and Claude's voice mode starts. No clicking around, and no API key.

![A small pixel robot waits on the desktop, shows a speech bubble when you say "Hey Claude", dances when you say "dance", and dresses up for Halloween and December](images/demo.gif)

It's a small, unofficial tray app. It listens for the wake phrase on your PC, and that audio is never saved or sent anywhere.

## Install

You need 64-bit Windows 10 or 11 and the Claude desktop app.

1. Download [AlwaysVoice-Setup.exe](https://github.com/TheEmeraldDream/AlwaysVoice/releases/latest/download/AlwaysVoice-Setup.exe) (42 MB).
2. Open it. If Windows says it "protected your PC", click **More info**, then **Run anyway**.
3. Click **Install**.

It starts right away, and again whenever you sign in. To uninstall, go to Windows Settings > Apps.

### About that warning

You'll probably see it, because the app isn't code signed and Windows doesn't know who made it. Only download it from this repo. If you'd rather not trust the installer, you can read the code and build it yourself (see below).

Work PCs, and Windows 11 PCs with Smart App Control on, may block it completely.

## Using it

- **Start:** say "Hey Claude" or click the desktop button. It picks up in whatever chat you have open.
- **Stop:** say "Goodbye Claude", click the button again, or just stop talking for a minute. In Claude Code, use the button or end the call in Claude.
- **Pause:** press Ctrl+Alt+V. It also pauses when your PC is locked or another app is using the mic.
- **Shortcuts:** right-click the button and choose **Shortcuts** to change the pause keys, or to set keys that start and end a call.

## The button

It sits near the bottom right of your desktop, behind your windows. It's very faint until you hover over it, so it's easy to miss. Drag it wherever you like, or right-click it to make it less see-through or keep it on top of your windows.

The dot shows what it's doing:

![Button colors: blue waiting, green listening, grey paused, amber starting or retrying](images/status.png)

It also dresses up for the time of year:

![Seasonal looks for the button, with the dates each one shows](images/looks.png)

It has a bit of life, too. A speech bubble pops up while you or Claude is talking on a call. It dances if you say "dance", or something like "good job" or "happy new year", and every few hours on its own. To turn all that off, right-click the button and untick **Animations**.

## Troubleshooting

- **It doesn't react to "Hey Claude":** check the dot. Grey means it's paused, or another app is using the mic. Otherwise, make sure the right microphone is set as the default in Windows, and that Windows lets desktop apps use it (Settings > Privacy & security > Microphone).
- **It chimes, but voice mode doesn't start:** make sure you're signed in to Claude and that Claude is set to English, because the app finds Claude's buttons by their English names. If it stopped working right after a Claude update, look for a newer version under [Releases](https://github.com/TheEmeraldDream/AlwaysVoice/releases).
- **Still stuck?** Right-click the button, choose **Open log**, and copy the last few lines into a [new issue](https://github.com/TheEmeraldDream/AlwaysVoice/issues/new).

## Privacy

- **Waiting for "Hey Claude":** the listening happens on your PC. The audio is never saved or sent anywhere, and the app itself never goes online.
- **On a call:** that's Claude's own voice mode, so what you say goes to Anthropic, just as if you had started it yourself.
- **The log:** a small text file on your PC. It notes when it heard "Hey Claude" or "Goodbye Claude", when calls started and stopped, which other app was using the mic, and any errors. It doesn't record anything else you say.

## Build it yourself

Open PowerShell in this folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

That makes `AlwaysVoice-Setup.exe`. The first build also downloads [Vosk](https://github.com/alphacep/vosk-api), the open-source speech recognizer it uses. Licenses are in [THIRD-PARTY.txt](THIRD-PARTY.txt).

## Heads up

This is a personal project and isn't made by Anthropic. It works by pressing Claude's own voice buttons, so a Claude update could break it.

The app never goes online to check for new versions. To hear about updates, click **Watch > Custom > Releases** at the top of this page.
