# Installs AlwaysVoice for this Windows user and adds it to startup. No admin rights needed.
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:USERPROFILE 'AlwaysVoice'
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'AlwaysVoice.lnk'
$exe  = Join-Path $dest 'AlwaysVoice.exe'
if (Get-Process AlwaysVoice -ErrorAction SilentlyContinue) { throw 'AlwaysVoice is running. Right-click its tray icon, choose Exit, then run this again.' }
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item "$PSScriptRoot\AlwaysVoice.exe","$PSScriptRoot\AlwaysVoice.cs","$PSScriptRoot\VoicePrint.cs","$PSScriptRoot\TrainForm.cs","$PSScriptRoot\FocusKeeper.cs","$PSScriptRoot\DesktopButton.cs","$PSScriptRoot\Looks.cs","$PSScriptRoot\build.ps1","$PSScriptRoot\uninstall.ps1" $dest -Force
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$s.TargetPath = $exe
$s.WorkingDirectory = $dest
$s.Description = 'Keeps Claude in voice mode'
$s.Save()
"Installed: $exe"
"Starts at sign-in: $link"
