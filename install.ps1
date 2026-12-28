# Builds Instant Replay, installs it for this user and starts it.
$ErrorActionPreference = 'Stop'
$target = "$env:LOCALAPPDATA\Programs\InstantReplay"
$exe = "$target\InstantReplay.exe"

$running = Get-Process InstantReplay -ErrorAction SilentlyContinue
if ($running) {
    $answer = Read-Host 'Instant Replay is running. Close it and update? Unsaved replay footage is lost. (y/n)'
    if ($answer -ne 'y') { Write-Host 'Nothing was changed.'; exit 1 }
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
}

dotnet publish "$PSScriptRoot\src\InstantReplay" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $target
if ($LASTEXITCODE -ne 0) { throw 'The build failed; Instant Replay was not installed.' }

$shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut("$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Instant Replay.lnk")
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $target
$shortcut.Save()

Start-Process $exe
Write-Host "Installed to $target and started. Look for the red dot in the tray."
