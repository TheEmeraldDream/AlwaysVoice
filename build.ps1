# Builds AlwaysVoice.exe with the C# compiler included in Windows.
$ErrorActionPreference = 'Stop'
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /warn:4 /optimize /target:winexe "/out:$PSScriptRoot\AlwaysVoice.exe" `
  "/lib:$fw,$fw\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Speech.dll `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\AlwaysVoice.cs" "$PSScriptRoot\VoicePrint.cs" "$PSScriptRoot\TrainForm.cs" "$PSScriptRoot\FocusKeeper.cs" "$PSScriptRoot\DesktopButton.cs" "$PSScriptRoot\Looks.cs"
if ($LASTEXITCODE) { throw "Build failed" }
'Built AlwaysVoice.exe'
