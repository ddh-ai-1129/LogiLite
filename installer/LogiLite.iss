; LogiLite 安装包脚本（Inno Setup 6）
; 编译：ISCC.exe installer\LogiLite.iss    —— 或直接运行 installer\build.bat
; 产物：dist\LogiLite-Setup-<版本>.exe

#define AppName      "LogiLite"
#define AppVersion   "1.30"
#define AppExe       "LogiLite.exe"
#define AppPublisher "代浩"
; 仓库地址（会显示在「添加/删除程序」的链接里）
#define AppURL       "https://github.com/ddh-ai-1129/LogiLite"

[Setup]
AppId={{8F3D2A16-5C41-4B7E-9E0B-2F6C1D5A7B93}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppComments=罗技鼠标轻量电量/DPI 工具，常驻托盘显示电量
DefaultDirName={localappdata}\Programs\LogiLite
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableReadyMemo=no
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=LogiLite-Setup-{#AppVersion}
SetupIconFile=..\src\LogiLite.ico
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=no
VersionInfoVersion=1.30.0.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} 安装程序
VersionInfoCompany={#AppPublisher}

[Languages]
Name: "cn"; MessagesFile: "ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: checkedonce
Name: "autostart";   Description: "开机自动启动（托盘静默运行，不弹窗口）"; GroupDescription: "附加选项:"; Flags: checkedonce

[Files]
Source: "..\dist\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md";      DestDir: "{app}"; Flags: ignoreversion
Source: "..\CHANGELOG.md";   DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist

[Icons]
Name: "{group}\{#AppName}";        Filename: "{app}\{#AppExe}"; Comment: "打开主窗口"
Name: "{group}\卸载 {#AppName}";    Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}";  Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{userstartup}\{#AppName}";  Filename: "{app}\{#AppExe}"; Parameters: "-tray"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\{#AppExe}"; Parameters: "-quit"; Flags: runhidden; RunOnceId: "QuitLogiLite"

[UninstallDelete]
Type: files;      Name: "{app}\LogiLite.log"
Type: files;      Name: "{app}\LogiLite.ini"
Type: filesandordirs; Name: "{app}\LogiLite-report-*.txt"
Type: dirifempty; Name: "{app}"

[Code]
// 安装前请正在运行的 LogiLite 自己退出（它是托盘常驻的，直接覆盖 exe 会失败）
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  Exe: String;
  I: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{app}\{#AppExe}');
  if FileExists(Exe) and CheckForMutexes('LogiLite-SingleInstance-9F2C') then
  begin
    Exec(Exe, '-quit', '', SW_HIDE, ewNoWait, ResultCode);
    for I := 1 to 40 do
    begin
      Sleep(150);
      if not CheckForMutexes('LogiLite-SingleInstance-9F2C') then
        Break;
    end;
  end;
end;

// 卸载时也要先让它退出，否则托盘图标会残留到下次资源管理器重启
function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
  Exe: String;
  I: Integer;
begin
  Result := True;
  Exe := ExpandConstant('{app}\{#AppExe}');
  if FileExists(Exe) and CheckForMutexes('LogiLite-SingleInstance-9F2C') then
  begin
    Exec(Exe, '-quit', '', SW_HIDE, ewNoWait, ResultCode);
    for I := 1 to 40 do
    begin
      Sleep(150);
      if not CheckForMutexes('LogiLite-SingleInstance-9F2C') then
        Break;
    end;
  end;
end;
