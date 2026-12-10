#ifndef AppVersion
  #error AppVersion required
#endif
#ifndef PublishDir
  #error PublishDir required
#endif
#ifndef OutputDir
  #error OutputDir required
#endif
#ifndef Runtime
  #define Runtime "win-x64"
#endif
[Setup]
AppId={{835876BA-1B12-47C3-9B25-CF20D9789251}
AppName=TermFold
AppVersion={#AppVersion}
AppPublisher=TermFold
DefaultDirName={localappdata}\Programs\TermFold
DefaultGroupName=TermFold
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=TermFold-{#AppVersion}-{#Runtime}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\TermFold.exe
CloseApplications=yes
#if Runtime == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\TermFold"; Filename: "{app}\TermFold.exe"
Name: "{autodesktop}\TermFold"; Filename: "{app}\TermFold.exe"; Tasks: desktopicon
[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked
[Run]
Filename: "{app}\TermFold.exe"; Description: "Launch TermFold"; Flags: nowait postinstall skipifsilent unchecked
