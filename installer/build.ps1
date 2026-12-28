# Makes dist\InstantReplay-Setup.exe.
param([switch]$TestBuild)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is needed: winget install JRSoftware.InnoSetup' }
$version = ([xml](Get-Content "$root\src\InstantReplay\InstantReplay.csproj")).Project.PropertyGroup.Version

dotnet publish "$root\src\InstantReplay" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$root\dist\app"
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$output = if ($TestBuild) { 'InstantReplay-Setup-Test' } else { 'InstantReplay-Setup' }
$options = @("/DVersion=$version", "/DOutputName=$output", '/Q')
if ($TestBuild) { $options += '/DTestBuild' }
& $iscc @options "$PSScriptRoot\InstantReplay.iss"
if ($LASTEXITCODE -ne 0) { throw 'The installer could not be made.' }
Get-Item "$root\dist\$output.exe"
