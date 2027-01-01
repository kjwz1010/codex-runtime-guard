#define ProductName "Codex Runtime Guard"
#define ProductExe "CodexRuntimeGuard.exe"
#define ProductVersion "2.0.1"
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
Source: "out\runtime\*"; DestDir: "{app}\runtime"; Excludes: "__pycache__,*.pyc,*.log"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#ProductName}"; Filename: "{app}\{#ProductExe}"; Parameters: "--show"; WorkingDir: "{app}"
Name: "{userdesktop}\{#ProductName}"; Filename: "{app}\{#ProductExe}"; Parameters: "--show"; WorkingDir: "{app}"; Tasks: desktop

[Run]
Filename: "{app}\{#ProductExe}"; Parameters: "--show"; Description: "运行 {#ProductName}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\CodexRuntimeFilter_is1';
  PreviousExe = 'CodexRuntimeFilter.exe';
var
  PreviousDirectory: String;
  UpgradingFrom200: Boolean;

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
  Directory, InstalledExe: String;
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
    if UpgradingFrom200 then
      InstalledExe := PreviousExe
    else
      InstalledExe := '{#ProductExe}';
    if FileExists(AddBackslash(Directory) + InstalledExe) then
      if not RunManager(Directory, InstalledExe, '--shutdown') then
        Result := '无法停止运行中的程序。请退出程序后重试。';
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

procedure CurStepChanged(CurStep: TSetupStep);
var
  Arguments: String;
begin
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

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not RunManager(ExpandConstant('{app}'), '{#ProductExe}', '--uninstall') then
    begin
      SuppressibleMsgBox('程序未能确认代理和证书已清理，卸载已停止。请使用原安装账户退出程序后重试。若程序文件缺失，请先重新安装以修复。', mbError, MB_OK, IDOK);
      Abort;
    end;
  end;
end;
