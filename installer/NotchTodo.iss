; NotchTodo 刘海便签 — Windows 安装程序（Inno Setup 6）
;
; 一般用 build.sh 编译（它会先 Release 构建、复制文档、再调用 ISCC 并传入下面这些 /D 参数）。
; 也可以直接编译：
;   H:\devtools\InnoSetup6\ISCC.exe NotchTodo.iss
;   H:\devtools\InnoSetup6\ISCC.exe /DAppVersion=1.0.1 /DSourceDir=D:\out\publish NotchTodo.iss
; 相对路径都以本脚本所在的 installer\ 文件夹为基准。

#ifndef AppVersion
  #define AppVersion "1.1.4"
#endif
#ifndef ProjectDir
  #define ProjectDir "..\NotchTodo"
#endif
#ifndef SourceDir
  #define SourceDir ProjectDir + "\bin\Release\publish"
#endif
#ifndef DocsDir
  #define DocsDir SourceDir + "\docs"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif

#define AppName      "NotchTodo 刘海便签"
#define AppExe       "NotchTodo.exe"
#define AppPublisher "JiajunBaobao"
; 与 App.cs 里 AutoStart 使用的值保持一致：HKCU\...\Run 下名为 NotchTodo，数据为带引号的 exe 路径
#define RunKey       "Software\Microsoft\Windows\CurrentVersion\Run"
#define RunValue     "NotchTodo"

[Setup]
AppId={{999526CA-5BCD-47DE-A02D-4E80831A76E8}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} · 离线开源版 {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=© 2026 {#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName} · 离线开源版
VersionInfoDescription={#AppName} 安装程序
; 默认装给当前用户（%LOCALAPPDATA%\Programs\NotchTodo，不需要管理员权限），也可以在对话框里改为所有用户
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\NotchTodo
DisableDirPage=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
WizardStyle=modern
MinVersion=6.1sp1
ArchitecturesAllowed=x86compatible x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir={#OutDir}
OutputBaseFilename=NotchTodo-Setup-{#AppVersion}
#if Pos(":", ProjectDir) > 0 || Copy(ProjectDir, 1, 2) == "\\"
  #define IconFile ProjectDir + "\Assets\app.ico"
#else
  #define IconFile AddBackslash(SourcePath) + ProjectDir + "\Assets\app.ico"
#endif
#if FileExists(IconFile)
SetupIconFile={#IconFile}
#endif
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chs"; MessagesFile: "Languages\ChineseSimplified.isl"

[CustomMessages]
chs.TaskDesktop=创建桌面快捷方式
chs.TaskAutostart=开机自动启动（之后可在托盘菜单或设置里随时更改）
chs.GroupShortcuts=快捷方式：
chs.GroupOther=其他：
chs.ShortcutGuide=使用说明
chs.ShortcutUninstall=卸载 {#AppName}
chs.LaunchApp=立即运行 {#AppName}

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:GroupShortcuts}"
Name: "autostart"; Description: "{cm:TaskAutostart}"; GroupDescription: "{cm:GroupOther}"; Flags: unchecked

[Files]
; Release 输出：exe、dll、.config、Fonts\（MiSans 字体 + 许可）等；不带用户数据、调试符号和日志
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "\data\*,\docs\*,*.pdb,*.log,hooks.log,*.vshost.*"; Flags: ignoreversion recursesubdirs
; 文档（build.sh 会把 docs\*.md 复制到 publish\docs，并加上 UTF-8 BOM 便于记事本打开）
Source: "{#DocsDir}\*.md"; DestDir: "{app}\docs"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{group}\{cm:ShortcutGuide}"; Filename: "{win}\notepad.exe"; Parameters: """{app}\docs\使用说明.md"""; IconFilename: "{app}\{#AppExe}"
Name: "{group}\{cm:ShortcutUninstall}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
; 勾选“开机自动启动”时写入与程序自身完全相同的值（程序之后也会自己维护它）
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchApp}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[UninstallRun]
; [UninstallRun] 是卸载的第一步，在删除任何文件之前执行：把便签加进 Claude Code / Codex 配置里的钩子撤掉
Filename: "{app}\{#AppExe}"; Parameters: "--unhook"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; RunOnceId: "NotchTodoUnhook"

[Code]
const
  NetFxKey = 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full';
  NetFx48Release = 528040;
  NetFxUrl = 'https://dotnet.microsoft.com/download/dotnet-framework/net48';

var
  DeleteUserData: Boolean;

function HasNetFx48: Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, NetFxKey, 'Release', Release) and (Release >= NetFx48Release);
end;

{ 只结束从安装目录里运行的 NotchTodo.exe，不误伤其他位置的副本（例如便携版或开发版）。
  优先用 PowerShell 按路径筛选；找不到 PowerShell 时退回 taskkill。 }
procedure CloseRunningApp(const Dir: String);
var
  Code: Integer;
  Ps, Cmd, Quoted: String;
begin
  Ps := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
  if FileExists(Ps) then
  begin
    Quoted := AddBackslash(Dir);
    StringChangeEx(Quoted, '''', '''''', True);
    Cmd := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' +
      '$d = ''' + Quoted + '''; ' +
      'Get-Process -Name NotchTodo -ErrorAction SilentlyContinue | ' +
      'Where-Object { $_.Path -and $_.Path.StartsWith($d, [StringComparison]::OrdinalIgnoreCase) } | ' +
      'Stop-Process -Force -ErrorAction SilentlyContinue"';
    if Exec(Ps, Cmd, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    begin
      Sleep(300);
      Exit;
    end;
  end;
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/im {#AppExe} /f', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(300);
end;

function InitializeSetup: Boolean;
var
  Code: Integer;
begin
  Result := True;
  if HasNetFx48 then Exit;
  if SuppressibleMsgBox(
       '{#AppName} 需要 Microsoft .NET Framework 4.8 才能运行，但这台电脑上还没有安装。' + #13#10#13#10 +
       'Windows 10（1903 及以后）和 Windows 11 已经自带，无需额外安装；' +
       'Windows 7 SP1 / 8.1 和较早的 Windows 10 需要先到微软官网下载安装（免费，约 70 MB，装完可能需要重启）。' + #13#10#13#10 +
       '现在打开下载页面吗？安装好 .NET Framework 4.8 后，再重新运行本安装程序即可。',
       mbConfirmation, MB_YESNO, IDNO) = IDYES then
    ShellExec('open', NetFxUrl, '', '', SW_SHOWNORMAL, ewNoWait, Code);
  Result := False;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{app}\data\cloud.local')) or FileExists(ExpandConstant('{app}\docs\线上内测版.md')) then
    Result := '这是线上版的数据目录，请为离线版选择单独的目录。';
end;

{ 程序第一次运行时默认会打开“开机自动启动”。没勾选这个任务、又是全新安装（还没有设置文件）时，
  预先写一份只含 AutoStart=false 的设置，让安装时的选择和程序里的开关保持一致。
  数据目录规则与 Core/Storage.cs 相同：安装目录\data 可写就用它，否则用 %APPDATA%\NotchTodo。 }
procedure SeedAutoStartOff;
var
  Dir: String;
begin
  if IsAdminInstallMode then
    Dir := ExpandConstant('{userappdata}\NotchTodo')
  else
    Dir := ExpandConstant('{app}\data');
  if FileExists(AddBackslash(Dir) + 'settings.json') then Exit;
  if ForceDirectories(Dir) then
    SaveStringToFile(AddBackslash(Dir) + 'settings.json', '{"AutoStart":false}', False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    SeedAutoStartOff;
end;

{ 程序自己写的开机启动项也一并清掉，但只清指向本安装目录的那一条 }
procedure RemoveOwnRunValue;
var
  Data, Exe: String;
begin
  Exe := ExpandConstant('{app}\{#AppExe}');
  if RegQueryStringValue(HKCU, '{#RunKey}', '{#RunValue}', Data) then
    if Pos(Uppercase(Exe), Uppercase(Data)) > 0 then
      RegDeleteValue(HKCU, '{#RunKey}', '{#RunValue}');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  AppDataDir: String;
begin
  case CurUninstallStep of
    usUninstall:
      begin
        { 在 [UninstallRun]（--unhook）和删除文件之前执行 }
        CloseRunningApp(ExpandConstant('{app}'));
        DeleteUserData := SuppressibleMsgBox(
          '要同时删除你的待办、设置、主题和歌词封面缓存吗？' + #13#10#13#10 +
          '选“是”会永久删除这些数据，无法恢复；' + #13#10 +
          '选“否”则保留，下次安装后可以接着用。',
          mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
      end;
    usPostUninstall:
      begin
        RemoveOwnRunValue;
        if DeleteUserData then
        begin
          DelTree(ExpandConstant('{app}\data'), True, True, True);
          AppDataDir := ExpandConstant('{userappdata}\NotchTodo');
          if DirExists(AppDataDir) then
            DelTree(AppDataDir, True, True, True);
        end;
        RemoveDir(ExpandConstant('{app}'));
      end;
  end;
end;
