# Builds AlwaysVoice.exe and the one-file installer with the C# compiler included in Windows.
# The first run downloads the Vosk recognizer and its speech model from their official sites.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
Add-Type -AssemblyName System.IO.Compression.FileSystem
function Get-Part($folder, $url, $hash) {
  if (Test-Path "$PSScriptRoot\$folder") { return }
  [Net.ServicePointManager]::SecurityProtocol = 'Tls12'
  $zip = "$PSScriptRoot\$folder.zip"
  "Downloading $url"
  Invoke-WebRequest -UseBasicParsing $url -OutFile $zip
  if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $hash) { throw "$url is not the expected file" }
  [IO.Compression.ZipFile]::ExtractToDirectory($zip, "$PSScriptRoot\$folder.new")
  Move-Item (Get-ChildItem "$PSScriptRoot\$folder.new" -Directory)[0].FullName "$PSScriptRoot\$folder"
  Remove-Item "$PSScriptRoot\$folder.new", $zip
}
Get-Part engine 'https://github.com/alphacep/vosk-api/releases/download/v0.3.45/vosk-win64-0.3.45.zip' 'F1DCC9CCA460630F81EA8F71794F69C80BED6556D2A4E6237B5785E1D2DFF34B'
Get-Part model 'https://alphacephei.com/vosk/models/vosk-model-small-en-us-0.15.zip' '30F26242C4EB449F948E42CB302DD7A686CB29A3423A8367F99FF41780942498'

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
function Build($out, $sources, $extra) {
  & "$fw\csc.exe" /nologo /warn:4 /optimize /target:winexe /platform:x64 "/win32icon:$PSScriptRoot\AlwaysVoice.ico" "/out:$PSScriptRoot\$out" `
    "/lib:$fw,$fw\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll /r:System.Speech.dll `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    $extra ($sources | ForEach-Object { "$PSScriptRoot\$_" })
  if ($LASTEXITCODE) { throw 'Build failed' }
  "Built $out"
}
Build 'AlwaysVoice.exe' @('AlwaysVoice.cs', 'Listener.cs', 'FocusKeeper.cs', 'DesktopButton.cs', 'Bubble.cs', 'Looks.cs', 'Shortcuts.cs', 'Ui.cs', 'Installed.cs') @()

Add-Type -Path "$PSScriptRoot\SlimModel.cs"
$phrases = [regex]::Match((Get-Content "$PSScriptRoot\Listener.cs" -Raw), '(?s)Phrases = \{(.*?)\};').Groups[1].Value
$slim = "$PSScriptRoot\grammar.slim"
[SlimModel]::Write("$PSScriptRoot\model\graph\Gr.fst", $slim, ($phrases -split '[^a-z]+' -ne ''))

$payload = "$PSScriptRoot\payload.zip"
if (Test-Path $payload) { Remove-Item $payload }
$zip = [IO.Compression.ZipFile]::Open($payload, 'Create')
$files = @('AlwaysVoice.exe', 'LICENSE', 'THIRD-PARTY.txt') + @(Get-ChildItem "$PSScriptRoot\engine\*.dll", "$PSScriptRoot\model" -Recurse -File | ForEach-Object { $_.FullName.Substring($PSScriptRoot.Length + 1) })
foreach ($f in $files) {
  $source = if ($f -eq 'model\graph\Gr.fst') { $slim } else { "$PSScriptRoot\$f" }
  [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $source, $f.Replace('\', '/'))
}
$zip.Dispose()
Build 'AlwaysVoice-Setup.exe' @('Setup.cs', 'Ui.cs', 'Installed.cs') @("/resource:$payload,payload")
Remove-Item $payload, $slim
