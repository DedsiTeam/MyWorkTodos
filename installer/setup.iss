; Inno Setup 脚本：把 dist\MyWorkTodos 打成安装包
; 由 pack.ps1 调用，也可手动：ISCC.exe /DAppVersion=0.0.1 installer\setup.iss

#ifndef AppVersion
  #define AppVersion "0.0.1"
#endif

#define AppName "MyWorkTodos"
#define AppExe  "MyWorkTodos.exe"

[Setup]
AppId={{6F1B7D52-3C0A-4E8B-9A57-4647AE0D0001}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Cohen
DefaultDirName={autopf}\MyWorkTodos
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\src\MyWorkTodos.App\Assets\app.ico
OutputDir=..\dist
OutputBaseFilename=MyWorkTodos-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 默认装到当前用户目录，不需要管理员权限；用户也可以在安装时选择为所有用户安装
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked
Name: "autostart";   Description: "开机自动启动（在系统托盘中运行）"; GroupDescription: "附加任务："; Flags: unchecked

[InstallDelete]
; 覆盖安装前先清掉旧版本残留的文件，避免升级后留下无用文件（用户数据在 %AppData%，不受影响）
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "..\dist\MyWorkTodos\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{userstartup}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "立即运行 {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
// 程序关闭窗口后会驻留在托盘，安装/卸载前先结束它，避免文件被占用
procedure KillApp();
var
  code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, code);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  KillApp();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then KillApp();
end;
