; Built by build.ps1. /DTestBuild makes a separately named copy that cannot touch a real installation.
#ifdef TestBuild
  #define Name "Instant Replay Test"
  #define Id "InstantReplayTestBuild"
#else
  #define Name "Instant Replay"
  #define Id "InstantReplay"
#endif

[Setup]
AppId={#Id}
AppName={#Name}
AppVersion={#Version}
AppPublisher=hardixnph
DefaultDirName={localappdata}\Programs\InstantReplay
DisableDirPage=auto
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\dist
OutputBaseFilename={#OutputName}
SetupIconFile=..\assets\app.ico
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\InstantReplay.exe
CloseApplications=no
#ifndef TestBuild
; Asks the user to exit the running app from its tray icon, so no footage is lost by surprise.
AppMutex=Local\InstantReplay
#endif

[Files]
Source: "..\dist\app\InstantReplay.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#Name}"; Filename: "{app}\InstantReplay.exe"

[Run]
Filename: "{app}\InstantReplay.exe"; Description: "Start Instant Replay"; Flags: nowait postinstall skipifsilent

#ifndef TestBuild
[Registry]
; Written by the app's "Start with Windows" option.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "InstantReplay"; Flags: uninsdeletevalue dontcreatekey
#endif
