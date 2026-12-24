; Inno Setup script for Hearthpad. Build it with:  build.ps1 -Setup
; (one-time: winget install JRSoftware.InnoSetup)
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceExe
  #define SourceExe "C:\Dev\ConsoleUI-Test\Hearthpad.exe"
#endif
#ifndef SetupOut
  #define SetupOut "C:\Dev\ConsoleUI-Test"
#endif

[Setup]
AppId={{ED4E694A-27B9-4720-8CD3-9384623C0075}
AppName=Hearthpad
AppVersion={#AppVersion}
AppPublisher=Hearthpad
DefaultDirName={autopf}\Hearthpad
DisableProgramGroupPage=yes
OutputDir={#SetupOut}
OutputBaseFilename=Hearthpad-Setup
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\ConsoleUI.App\app.ico
UninstallDisplayIcon={app}\Hearthpad.exe
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start Hearthpad when Windows starts"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SetupOut}\HearthpadStart.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Hearthpad"; Filename: "{app}\Hearthpad.exe"
Name: "{autodesktop}\Hearthpad"; Filename: "{app}\Hearthpad.exe"; Tasks: desktopicon

[Run]
Filename: "schtasks.exe"; Parameters: "/create /tn Hearthpad /tr ""\""{app}\Hearthpad.exe\"""" /sc onlogon /delay 0000:05 /rl highest /f"; Flags: runhidden; Tasks: startup
Filename: "{app}\Hearthpad.exe"; Description: "Start Hearthpad"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\Hearthpad.exe"; Parameters: "--uninstall-cleanup"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreDesktop"
Filename: "schtasks.exe"; Parameters: "/delete /tn Hearthpad /f"; Flags: runhidden; RunOnceId: "RemoveStartupTask"
