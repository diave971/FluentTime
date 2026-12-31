; FluentTime 安装脚本（Inno Setup 6.3+ / 7.x）
;
; 一般不直接编译这个文件，而是运行 scripts/package.ps1：
;   它先执行 Native AOT Release 发布，再调用 ISCC.exe /DAppVersion=<版本> /DTargetArch=<x64|arm64> /DPublishDir=<发布目录> installer\fluenttime.iss
; 手动编译：ISCC.exe /DAppVersion=1.2612.2 /DTargetArch=x64 installer\fluenttime.iss
;
; 本文件必须保存为 UTF-8（带 BOM，CRLF），否则中文会乱码。
; 路径均相对于本文件所在目录（installer\）。

#ifndef AppVersion
  #define AppVersion "0.0.0-dev"
#endif

#ifndef TargetArch
  #define TargetArch "x64"
#endif

#if LowerCase(TargetArch) == "arm64"
  #define NormalizedArch    "arm64"
  #define ArchAllowed       "arm64"
  #define DefaultPublishDir "..\src\FluentTime.App\bin\ARM64\Release\net10.0-windows10.0.22621.0\win-arm64\publish"
#elif LowerCase(TargetArch) == "x64"
  #define NormalizedArch    "x64"
  #define ArchAllowed       "x64compatible"
  #define DefaultPublishDir "..\src\FluentTime.App\bin\x64\Release\net10.0-windows10.0.22621.0\win-x64\publish"
#else
  #error Unsupported TargetArch: must be x64 or arm64
#endif

#ifndef PublishDir
  #define PublishDir DefaultPublishDir
#endif

#define AppName       "FluentTime"
#define AppExe        "FluentTime.exe"
#define DaemonExe     "FluentTimeDaemon.exe"
#define AppAumid      "FluentTime.App"

; ---------------------------------------------------------------- 语言
#if FileExists(AddBackslash(CompilerPath) + "Languages\ChineseSimplified.isl")
  #define LangFile "compiler:Languages\ChineseSimplified.isl"
#elif FileExists(AddBackslash(SourcePath) + "ChineseSimplified.isl")
  #define LangFile "ChineseSimplified.isl"
#else
  #define LangFile "compiler:Default.isl"
  #pragma message "未找到 ChineseSimplified.isl，安装向导将使用英文界面（见 installer/README.md）"
#endif

[Setup]
; AppId 固定不变（新 GUID，不覆盖升级旧 Echo）。
AppId={{4BDCE3BF-6C5B-4DB0-A6AF-1F3775A9A62F}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppName}
AppCopyright=Copyright (C) {#AppName}

; 按用户安装，不弹 UAC
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=auto
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UsePreviousTasks=yes
UsedUserAreasWarning=no

; Windows 10 1903+（按 TargetArch 自动切换 x64compatible / arm64）
MinVersion=10.0.18362
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchAllowed}

; 输出 → dist\FluentTime-Setup-<版本>-<架构>.exe
OutputDir=..\dist
OutputBaseFilename=FluentTime-Setup-{#AppVersion}-{#NormalizedArch}
Compression=lzma2/max
SolidCompression=yes

; 现代向导外观（无吉祥物向导图）
WizardStyle=modern
DisableWelcomePage=no
SetupIconFile=..\src\FluentTime.App\Assets\appicon.ico
ShowLanguageDialog=no

; 卸载信息（「设置 → 应用」中显示）
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}

; 覆盖安装时关闭占用文件的 FluentTime.exe（daemon 在 PrepareToInstall 中先用 --quit 通知退出）
CloseApplications=yes
CloseApplicationsFilter=*.exe
RestartApplications=no

[Languages]
Name: "chs"; MessagesFile: "{#LangFile}"

[CustomMessages]
TaskGroupShortcuts=快捷方式：
TaskDesktopIcon=创建桌面快捷方式
TaskGroupStartup=启动：
TaskAutostart=开机时自动启动 FluentTime
LaunchApp=立即打开 FluentTime
ShortcutComment=查看本机屏幕使用时间与键鼠统计
AskDeleteData=是否同时删除 FluentTime 的记录数据？%n%n选择「否」会保留数据，以后重新安装可以继续使用。

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:TaskGroupShortcuts}"; Flags: unchecked
Name: "autostart";   Description: "{cm:TaskAutostart}";   GroupDescription: "{cm:TaskGroupStartup}"

[Files]
; WinAppSDK 自包含发布目录需整目录递归复制（排除 *.pdb）
Source: "{#PublishDir}\*";         DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE";                 DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
; 开始菜单快捷方式带 AUMID，系统 Toast 通知依赖它
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "{cm:ShortcutComment}"; AppUserModelID: "{#AppAumid}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "{cm:ShortcutComment}"; Tasks: desktopicon

[Registry]
; 开机自启：值为带引号的 daemon 完整路径（设置页读写同一个键）
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#DaemonExe}"""; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#AppName}"; Flags: deletevalue; Tasks: not autostart
; fluenttime:// URL 协议：用于 Toast 按钮协议激活与外部唤起，卸载时整个键清除
Root: HKCU; Subkey: "Software\Classes\fluenttime"; ValueType: string; ValueName: ""; ValueData: "URL:FluentTime"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\fluenttime"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\fluenttime\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"",0"
Root: HKCU; Subkey: "Software\Classes\fluenttime\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""
; AUMID 通知元数据：供 Windows 11 系统 Toast 与通知设置显示应用名称与图标，卸载时清除
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\{#AppAumid}"; ValueType: expandsz; ValueName: "DisplayName"; ValueData: "{#AppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\{#AppAumid}"; ValueType: expandsz; ValueName: "IconUri"; ValueData: "{app}\Assets\logo-256.png"
Root: HKCU; Subkey: "Software\Classes\AppUserModelId\{#AppAumid}"; ValueType: dword; ValueName: "ShowInSettings"; ValueData: "1"

[Run]
; 安装完成后启动 daemon（静默安装 / 升级也启动）
Filename: "{app}\{#DaemonExe}"; WorkingDir: "{app}"; Flags: nowait
; 可选：立即打开界面
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent
; 静默安装并带 /relaunch=1 时：装完重新打开界面
Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Flags: nowait; Check: ShouldRelaunch

[UninstallRun]
; 卸载前通知 daemon 退出（--quit 最多等 5 秒）
Filename: "{app}\{#DaemonExe}"; Parameters: "--quit"; Flags: runhidden waituntilterminated; RunOnceId: "QuitDaemon"

[Code]
var
  DeleteUserData: Boolean;

function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:relaunch|0}') = '1');
end;

procedure QuitDaemon(const Exe: String);
var
  ResultCode: Integer;
begin
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  QuitDaemon(ExpandConstant('{app}\{#DaemonExe}'));
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  case CurUninstallStep of
    usUninstall:
      begin
        { 默认保留数据；静默卸载不询问，直接保留 }
        DeleteUserData := False;
        if not UninstallSilent then
          DeleteUserData := MsgBox(CustomMessage('AskDeleteData'),
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
        QuitDaemon(ExpandConstant('{app}\{#DaemonExe}'));
      end;
    usPostUninstall:
      begin
        RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
        RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Classes\AppUserModelId\{#AppAumid}');
        if DeleteUserData then
        begin
          DataDir := ExpandConstant('{localappdata}\{#AppName}');
          if DirExists(DataDir) then
            DelTree(DataDir, True, True, True);
        end;
      end;
  end;
end;
