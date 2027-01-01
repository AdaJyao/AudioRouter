; AudioRouter — Inno Setup 6 安装脚本
; 编译：ISCC.exe installer\AudioRouter.iss
; 前置：先运行 scripts\publish.ps1 生成 dist\win-x64\AudioRouter.Tray.exe
; 说明：按当前用户安装（PrivilegesRequired=lowest），默认目录 %LOCALAPPDATA%\Programs\AudioRouter
#define MyAppName "AudioRouter"
#define MyAppVersion "0.6.7"
#define MyAppExeName "AudioRouter.Tray.exe"

[Setup]
AppId={{6B9E8F0C-3C2D-4F6B-9B1E-2D9C7A5E4F11}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=AudioRouter
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist\installer
OutputBaseFilename=AudioRouter-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\assets\AudioRouter.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
AppMutex=Local\AudioRouter.Tray
UninstallDisplayName={#MyAppName} {#MyAppVersion}
VersionInfoVersion=0.6.7.0
VersionInfoProductName=AudioRouter
VersionInfoDescription=AudioRouter Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "开机自动启动 AudioRouter（当前用户，可稍后在托盘菜单切换）"; GroupDescription: "选项:"
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "选项:"; Flags: unchecked

[Files]
Source: "..\dist\win-x64\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\installer\AudioRouter-CodeSign.cer"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AudioRouter"; ValueData: """{app}\{#MyAppExeName}"" --autostart"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyAppExeName}"; Flags: runhidden; RunOnceId: "KillTray"

; 说明：用户规则/数据（%LOCALAPPDATA%\AudioRouter）默认保留，卸载不会删除它们。
