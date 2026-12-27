# Removes AlwaysVoice from startup. Exit it from the tray icon first.
$link = Join-Path ([Environment]::GetFolderPath('Startup')) 'AlwaysVoice.lnk'
if (Test-Path $link) { Remove-Item $link }
"Removed from startup. You can now delete $env:USERPROFILE\AlwaysVoice"
