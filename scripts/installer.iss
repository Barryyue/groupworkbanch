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
SetupIconFile=..\src\Workbench.Desktop\Assets\app.ico
UninstallDisplayName=TermFold
UninstallDisplayIcon={app}\TermFold.exe
CloseApplications=yes
CloseApplicationsFilter=TermFold.exe,Workbench.SessionHost.exe,OpenConsole.exe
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
Name: "{group}\TermFold"; Filename: "{app}\TermFold.exe"; IconFilename: "{app}\TermFold.exe"
Name: "{autodesktop}\TermFold"; Filename: "{app}\TermFold.exe"; IconFilename: "{app}\TermFold.exe"; Tasks: desktopicon
[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"; Flags: unchecked
[Run]
Filename: "{app}\TermFold.exe"; Description: "Launch TermFold"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function StopInstalledHost(): Boolean;
var
  Wmi, Processes, Item, Remaining: Variant;
  I, ExitCode: Integer;
  HostPath, AppPath: String;
begin
  Result := True;
  HostPath := ExpandConstant('{app}\host\Workbench.SessionHost.exe');
  AppPath := ExpandConstant('{app}\TermFold.exe');
  try
    Wmi := GetActiveOleObject('winmgmts:');
  except
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Wmi.ConnectServer('', 'root\CIMV2');
  end;
  Processes := Wmi.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name=''Workbench.SessionHost.exe''');
  for I := 0 to Processes.Count - 1 do begin
    Item := Processes.ItemIndex(I);
    if CompareText(String(Item.ExecutablePath), HostPath) = 0 then begin
      if IsUninstaller then begin
        if UninstallSilent then begin Result := False; Exit; end;
      end else if WizardSilent then begin Result := False; Exit; end;
      if MsgBox('TermFold has running terminal sessions. Continue to stop them before changing the installation? Session metadata is retained; running commands will end.', mbConfirmation, MB_YESNO) <> IDYES then begin
        Result := False; Exit;
      end;
      // New versions expose a graceful shutdown command. Older previews require the tree fallback.
      if FileExists(ExpandConstant('{app}\host\shutdown-supported')) then
        Exec(AppPath, '--shutdown-host', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
      // Revalidate identity after the graceful shutdown before using the legacy fallback.
      Remaining := Wmi.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE ProcessId=' + IntToStr(Integer(Item.ProcessId)));
      if Remaining.Count = 0 then Continue;
      if CompareText(String(Remaining.ItemIndex(0).ExecutablePath), HostPath) <> 0 then Continue;
      if not Exec(ExpandConstant('{sys}\taskkill.exe'), '/PID ' + IntToStr(Integer(Item.ProcessId)) + ' /T /F', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then begin
        Result := False; Exit;
      end;
      Remaining := Wmi.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE ProcessId=' + IntToStr(Integer(Item.ProcessId)));
      if Remaining.Count > 0 then begin
        if CompareText(String(Remaining.ItemIndex(0).ExecutablePath), HostPath) = 0 then begin Result := False; Exit; end;
      end;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopInstalledHost() then
    Result := 'Close TermFold terminal sessions before continuing the installation.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := StopInstalledHost();
end;
