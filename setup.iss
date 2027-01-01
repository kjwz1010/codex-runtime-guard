#define ProductName "Codex Runtime Guard"
#define ProductExe "CodexRuntimeGuard.exe"
#define DriverPath "packages\mitmproxy_windows\WinDivert64.sys"
#define DriverDigest GetSHA256OfFile(SourcePath + "\out\runtime\" + DriverPath)
#define ProductVersion "2.0.3"
#ifndef ChineseLanguageFile
  #define ChineseLanguageFile "compiler:Languages\ChineseSimplified.isl"
#endif

[Setup]
AppId=CodexRuntimeFilter
AppName={#ProductName}
AppVersion={#ProductVersion}
AppVerName={#ProductName} {#ProductVersion}
VersionInfoVersion={#ProductVersion}.0
VersionInfoDescription={#ProductName} 安装程序
DefaultDirName={localappdata}\Programs\CodexRuntimeGuard
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64os
UsePreviousAppDir=yes
CloseApplications=no
RestartApplications=no
UninstallDisplayIcon={app}\{#ProductExe}
SetupIconFile=app.ico
WizardStyle=modern
OutputDir=out
OutputBaseFilename=CodexRuntimeGuard_Setup
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "zhCN"; MessagesFile: "{#ChineseLanguageFile}"

[Tasks]
Name: "desktop"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式"
Name: "login"; Description: "登录 Windows 后自动启动"; GroupDescription: "启动选项"; Check: IsFreshInstall
Name: "minimized"; Description: "自动启动时最小化到系统托盘"; GroupDescription: "启动选项"; Check: IsFreshInstall

[Files]
Source: "payload\{#ProductExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "payload\engine\guard.py"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "payload\engine\launcher.py"; DestDir: "{app}\engine"; Flags: ignoreversion
Source: "third_party\mitmproxy_rs.LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "THIRD_PARTY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "out\runtime\*"; DestDir: "{app}\runtime"; Excludes: "\{#DriverPath},__pycache__,*.pyc,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs

Source: "out\runtime\{#DriverPath}"; DestDir: "{app}\runtime\packages\mitmproxy_windows"; Flags: ignoreversion; Check: InstallDriver

[Icons]
Name: "{userprograms}\{#ProductName}"; Filename: "{app}\{#ProductExe}"; Parameters: "--show"; WorkingDir: "{app}"
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\{#ProductExe}"; Parameters: "--show"; WorkingDir: "{app}"; Tasks: desktop

[Run]
Filename: "{app}\{#ProductExe}"; Parameters: "--show"; Description: "运行 {#ProductName}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexRuntimeFilter_is1';
  RetryKey = 'Software\Microsoft\Windows\CurrentVersion\RunOnce';
  RetryName = 'CodexRuntimeGuardUninstall';
  RetryMarker = 'CleanupPending';
  PreviousExe = 'CodexRuntimeFilter.exe';
var
  PreviousDirectory: String;
  UpgradingFrom200: Boolean;
  ReuseDriver: Boolean;

function CurrentProcessId: Cardinal;
  external 'GetCurrentProcessId@kernel32.dll stdcall';

function InstallDriver: Boolean;
begin
  Result := not ReuseDriver;
end;

function IsFreshInstall: Boolean;
begin
  Result := PreviousDirectory = '';
end;

function InitializeSetup: Boolean;
var
  PreviousVersion: String;
begin
  if RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', PreviousDirectory) then
  begin
    PreviousDirectory := RemoveBackslashUnlessRoot(PreviousDirectory);
    if RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', PreviousVersion) then
      UpgradingFrom200 := (PreviousDirectory <> '') and (PreviousVersion = '2.0.0');
  end;
  Result := True;
end;

function HasEntries(const Directory: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Directory) + '*', Entry) then
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function RunManager(const Directory, Executable, Arguments: String): Boolean;
var
  ExitCode: Integer;
begin
  Result := Exec(AddBackslash(Directory) + Executable, Arguments, Directory,
    SW_HIDE, ewWaitUntilTerminated, ExitCode);
  if Result then
    Result := ExitCode = 0;
  if not Result then
    Log(Format('Manager %s failed (%d)', [Arguments, ExitCode]));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Directory, InstalledExe, DriverFile, Arguments: String;
  ExitCode: Integer;
begin
  Directory := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  Result := '';
  if IsFreshInstall then
  begin
    if HasEntries(Directory) then
      Result := '此文件夹中已有其他文件。请返回并选择空文件夹或新建安装目录。';
  end
  else if CompareText(PreviousDirectory, Directory) <> 0 then
    Result := '升级时请保留原安装位置 ' + PreviousDirectory + '。如要更改位置，请先卸载旧版本。'
  else
  begin
    DriverFile := AddBackslash(Directory) + 'runtime\{#DriverPath}';
    ReuseDriver := False;
    if FileExists(DriverFile) then
    begin
      try
        ReuseDriver := CompareText(GetSHA256OfFile(DriverFile), '{#DriverDigest}') = 0;
      except
        Result := '无法读取现有 WinDivert 驱动，请关闭相关程序后重试。';
        Exit;
      end;
    end;
    if ReuseDriver then Log('Reusing identical WinDivert driver (SHA-256 matched).');
    if not FileExists(ExpandConstant('{tmp}\{#ProductExe}')) then
      ExtractTemporaryFile('{#ProductExe}');
    if UpgradingFrom200 then
      InstalledExe := PreviousExe
    else
      InstalledExe := '{#ProductExe}';
    if FileExists(AddBackslash(Directory) + InstalledExe) then
      if not RunManager(Directory, InstalledExe, '--shutdown') then
      begin
        Result := '无法停止运行中的程序。请退出程序后重试。';
        Exit;
      end;

    Arguments := '--prepare-upgrade "' + Directory + '"';
    if not ReuseDriver and FileExists(DriverFile) then
      Arguments := Arguments + ' --replace-driver';
    if WizardSilent then Arguments := Arguments + ' --silent';
    if not Exec(ExpandConstant('{tmp}\{#ProductExe}'), Arguments, ExpandConstant('{tmp}'),
                SW_HIDE, ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
      Result := '代理或驱动文件仍被占用。请关闭使用 WinDivert 的程序，必要时重启后再升级。';
  end;
end;

procedure RemovePreviousShortcut(const ShortcutPath, PreviousTarget: String);
var
  Shell, Shortcut: Variant;
  Target: String;
begin
  if not FileExists(ShortcutPath) then
    Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(ShortcutPath);
    Target := Shortcut.TargetPath;
    if CompareText(Target, PreviousTarget) = 0 then
      if not DeleteFile(ShortcutPath) then
        Log('Could not remove previous shortcut ' + ShortcutPath);
  except
    Log('Could not verify shortcut ' + ShortcutPath + ': ' + GetExceptionMessage);
  end;
end;

procedure RemovePreviousFiles;
var
  PreviousTarget: String;
begin
  PreviousTarget := AddBackslash(PreviousDirectory) + PreviousExe;
  RemovePreviousShortcut(ExpandConstant('{userprograms}\Codex 运行时拦截器.lnk'), PreviousTarget);
  RemovePreviousShortcut(ExpandConstant('{userdesktop}\Codex 运行时拦截器 2.lnk'), PreviousTarget);
  if FileExists(PreviousTarget) then
    if not DeleteFile(PreviousTarget) then
      SuppressibleMsgBox('旧版程序文件未能删除。请退出旧版后手动删除 ' + PreviousTarget, mbError, MB_OK, IDOK);
end;

function OptionValue(const Task: String): String;
begin
  if WizardIsTaskSelected(Task) then
    Result := '1'
  else
    Result := '0';
end;

procedure CancelPendingCleanup;
begin
  if RegValueExists(HKCU, RetryKey, RetryName) then
    RegDeleteValue(HKCU, RetryKey, RetryName);
  if RegValueExists(HKCU, UninstallKey, RetryMarker) then
    RegDeleteValue(HKCU, UninstallKey, RetryMarker);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Arguments: String;
begin
  if CurStep = ssInstall then CancelPendingCleanup;
  if CurStep = ssPostInstall then
  begin
    if IsFreshInstall then
      Arguments := '--configure ' + OptionValue('login') + ' ' + OptionValue('minimized')
    else
      Arguments := '--configure-upgrade';
    if not RunManager(ExpandConstant('{app}'), '{#ProductExe}', Arguments) then
      SuppressibleMsgBox('程序已安装，但启动选项未保存。请打开程序，在设置中重新选择。', mbError, MB_OK, IDOK)
    else if UpgradingFrom200 then
      RemovePreviousFiles;
  end;
end;

function InitializeUninstall: Boolean;
var
  Token, Pending: String;
begin
  Token := ExpandConstant('{param:CRGRETRY|}');
  Result := Token = '';
  if not Result then
    Result := RegQueryStringValue(HKCU, UninstallKey, RetryMarker, Pending) and (Pending = Token);
end;

function ScheduleCleanup: Boolean;
var
  Command, Token: String;
begin
  Result := False;
  if ExpandConstant('{param:CRGRETRY|}') <> '' then Exit;
  Token := GetDateTimeString('yyyymmddhhnnsszzz', '', '');
  Command := '"' + ExpandConstant('{uninstallexe}') + '" /SILENT /NORESTART /CRGRETRY=' + Token;
  if Length(Command) > 260 then Exit;
  if not RegWriteStringValue(HKCU, UninstallKey, RetryMarker, Token) then Exit;
  Result := RegWriteStringValue(HKCU, RetryKey, RetryName, Command);
  if not Result then CancelPendingCleanup;
end;

procedure ReportUninstallIssue(const Detail: String);
begin
  Log(Detail);
  SuppressibleMsgBox(Detail, mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Arguments, Directory, Remaining: String;
  ExitCode: Integer;
begin
  Directory := ExpandConstant('{app}');
  if CurUninstallStep = usUninstall then
  begin
    CancelPendingCleanup;
    Arguments := '--uninstall ' + IntToStr(CurrentProcessId);
    if UninstallSilent then Arguments := Arguments + ' --silent';
    if not Exec(AddBackslash(Directory) + '{#ProductExe}', Arguments, Directory,
                SW_HIDE, ewWaitUntilTerminated, ExitCode) then
    begin
      ReportUninstallIssue('无法启动清理程序。请重新安装以修复，再卸载。');
      Abort;
    end;
    if ExitCode = 3 then
    begin
      if ScheduleCleanup then
        ReportUninstallIssue('代理或驱动文件仍被占用，卸载尚未完成。请重启电脑并登录当前账户，系统将自动重试一次卸载。')
      else
        ReportUninstallIssue('代理或驱动文件仍被占用。请关闭其他使用 WinDivert 的程序，重启后手动重试卸载。');
      Abort;
    end;
    if ExitCode <> 0 then
    begin
      ReportUninstallIssue('清理未完成，已保留程序文件。请使用原安装账户退出程序后重试。');
      Abort;
    end;
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    Remaining := '';
    if HasEntries(Directory) then Remaining := Directory + #13#10;
    if HasEntries(ExpandConstant('{localappdata}\CodexRuntimeGuard')) then
      Remaining := Remaining + ExpandConstant('{localappdata}\CodexRuntimeGuard') + #13#10;
    if HasEntries(ExpandConstant('{localappdata}\CodexRuntimeFilter')) then
      Remaining := Remaining + ExpandConstant('{localappdata}\CodexRuntimeFilter') + #13#10;
    if Remaining <> '' then
      ReportUninstallIssue('以下位置仍有文件，请核对后处理。' + #13#10 + Remaining);
  end;
end;
