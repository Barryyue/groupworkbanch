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
SetupIconFile=..\src\TermFold.Desktop\Assets\app.ico
UninstallDisplayName=TermFold
UninstallDisplayIcon={app}\TermFold.exe
CloseApplications=yes
CloseApplicationsFilter=TermFold.exe,TermFold.SessionHost.exe,Workbench.SessionHost.exe,OpenConsole.exe
ChangesEnvironment=yes
#if Runtime == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
; Match the languages the app itself ships (Localization.Strings: zh-CN, zh-TW, en-US). Chinese
; Simplified is bundled with Inno Setup 6.5.0+; Traditional is taken from jrsoftware's official
; translation set because the released compiler does not ship it yet (see scripts/languages/).
; With more than one language the wizard opens on a language picker; the uninstaller reuses the choice.
LanguageDetectionMethod=uilanguage
[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "chinesetraditional"; MessagesFile: "languages\ChineseTraditional.isl"
[CustomMessages]
; English is the fallback for any language without an override below.
CreateDesktopIcon=Create a desktop shortcut
AddCliToPath=Add the termfold CLI to the user PATH
LaunchApp=Launch TermFold
HostRunningConfirm=TermFold still has running terminal sessions. Stop them before changing the installation? Session metadata is kept; running commands will end.
HostStillRunning=Close TermFold terminal sessions before continuing the installation.
chinesesimplified.CreateDesktopIcon=创建桌面快捷方式
chinesesimplified.AddCliToPath=将 termfold 命令行工具加入当前用户 PATH
chinesesimplified.LaunchApp=启动 TermFold
chinesesimplified.HostRunningConfirm=TermFold 仍有正在运行的终端会话。是否在更改安装前结束它们？会话信息会保留，正在运行的命令会被终止。
chinesesimplified.HostStillRunning=请先关闭 TermFold 的终端会话，再继续安装。
chinesetraditional.CreateDesktopIcon=建立桌面捷徑
chinesetraditional.AddCliToPath=將 termfold 命令列工具加入目前使用者 PATH
chinesetraditional.LaunchApp=啟動 TermFold
chinesetraditional.HostRunningConfirm=TermFold 仍有執行中的終端機工作階段。是否在變更安裝前結束它們？工作階段資訊會保留，執行中的命令會被終止。
chinesetraditional.HostStillRunning=請先關閉 TermFold 的終端機工作階段，再繼續安裝。
[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[InstallDelete]
; 0.1.0-preview.4 and older shipped the host under the Workbench name.
Type: files; Name: "{app}\host\Workbench.SessionHost.exe"
Type: files; Name: "{app}\host\Workbench.SessionHost.deps.json"
Type: files; Name: "{app}\host\Workbench.SessionHost.runtimeconfig.json"
Type: files; Name: "{app}\host\Workbench.SessionHost.pdb"
[Icons]
Name: "{group}\TermFold"; Filename: "{app}\TermFold.exe"; IconFilename: "{app}\TermFold.exe"
Name: "{autodesktop}\TermFold"; Filename: "{app}\TermFold.exe"; IconFilename: "{app}\TermFold.exe"; Tasks: desktopicon
[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: addtopath; Description: "{cm:AddCliToPath}"; Flags: checkedonce
[Run]
Filename: "{app}\TermFold.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
function StopInstalledHost(ForceStop: Boolean): Boolean;
var
  Wmi, Processes, Item, Remaining: Variant;
  I, ExitCode: Integer;
  HostPath, AppPath: String;
begin
  Result := True;
  HostPath := ExpandConstant('{app}\host\TermFold.SessionHost.exe');
  AppPath := ExpandConstant('{app}\TermFold.exe');
  try
    Wmi := GetActiveOleObject('winmgmts:');
  except
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Wmi.ConnectServer('', 'root\CIMV2');
  end;
  Processes := Wmi.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name=''TermFold.SessionHost.exe''');
  for I := 0 to Processes.Count - 1 do begin
    Item := Processes.ItemIndex(I);
    if CompareText(String(Item.ExecutablePath), HostPath) = 0 then begin
      if IsUninstaller and UninstallSilent then begin Result := False; Exit; end;
      // The app stops its own host before launching a silent install; interactive installs ask.
      if not ForceStop then begin
        if MsgBox(ExpandConstant('{cm:HostRunningConfirm}'), mbConfirmation, MB_YESNO) <> IDYES then begin
          Result := False; Exit;
        end;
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
  // Builds before 0.1.0-preview.5 installed the host as Workbench.SessionHost.exe. It uses the old pipe
  // identity, so the graceful shutdown above cannot reach it; end it directly before the files are replaced.
  Processes := Wmi.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name=''Workbench.SessionHost.exe''');
  for I := 0 to Processes.Count - 1 do begin
    Item := Processes.ItemIndex(I);
    if CompareText(String(Item.ExecutablePath), ExpandConstant('{app}\host\Workbench.SessionHost.exe')) = 0 then begin
      if not Exec(ExpandConstant('{sys}\taskkill.exe'), '/PID ' + IntToStr(Integer(Item.ProcessId)) + ' /T /F', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then begin
        Result := False; Exit;
      end;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopInstalledHost(WizardSilent) then
    Result := ExpandConstant('{cm:HostStillRunning}');
end;

function InitializeUninstall(): Boolean;
begin
  Result := StopInstalledHost(False);
end;

function PathContainsEntry(const PathValue, Entry: String): Boolean;
var
  NormalizedPath, NormalizedEntry: String;
begin
  NormalizedPath := ';' + Lowercase(PathValue) + ';';
  NormalizedEntry := ';' + Lowercase(RemoveBackslashUnlessRoot(Entry)) + ';';
  Result := Pos(NormalizedEntry, NormalizedPath) > 0;
  if not Result then begin
    NormalizedEntry := ';' + Lowercase(AddBackslash(Entry)) + ';';
    Result := Pos(NormalizedEntry, NormalizedPath) > 0;
  end;
end;

procedure AddCliToUserPath();
var
  CurrentPath, CliDir: String;
begin
  CliDir := ExpandConstant('{app}\cli');
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', CurrentPath) then
    CurrentPath := '';
  if PathContainsEntry(CurrentPath, CliDir) then Exit;
  if (CurrentPath <> '') and (Copy(CurrentPath, Length(CurrentPath), 1) <> ';') then
    CurrentPath := CurrentPath + ';';
  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', CurrentPath + CliDir);
end;

procedure RemoveCliFromUserPath();
var
  CurrentPath, CliDir, UpdatedPath, Segment: String;
  P: Integer;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', CurrentPath) then Exit;
  CliDir := Lowercase(RemoveBackslashUnlessRoot(ExpandConstant('{app}\cli')));
  UpdatedPath := '';
  while CurrentPath <> '' do begin
    P := Pos(';', CurrentPath);
    if P > 0 then begin
      Segment := Copy(CurrentPath, 1, P - 1);
      Delete(CurrentPath, 1, P);
    end else begin
      Segment := CurrentPath;
      CurrentPath := '';
    end;
    if (Segment <> '') and (Lowercase(RemoveBackslashUnlessRoot(Segment)) <> CliDir) then begin
      if UpdatedPath <> '' then UpdatedPath := UpdatedPath + ';';
      UpdatedPath := UpdatedPath + Segment;
    end;
  end;
  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', UpdatedPath);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('addtopath') then
    AddCliToUserPath();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RemoveCliFromUserPath();
end;
