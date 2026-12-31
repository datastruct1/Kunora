; ============================================================================
; Kunora (KAgent) Windows Installer Script (Inno Setup 6)
; Per-user install ({localappdata}\Programs\Kunora), no admin UAC required,
; seamlessly compatible with Kunora's built-in hot-update engine.
; ============================================================================

#ifndef AppVersion
  #define AppVersion "1.1.1"
#endif

#ifndef SourceDir
  #define SourceDir "..\dist\kagent_build"
#endif

#ifndef OutputDir
  #define OutputDir "..\dist\installer"
#endif

#define AppName "Kunora"
#define AppExeName "Agent.View.exe"
#define AppPublisher "xukun (datastruct1)"
#define AppURL "https://github.com/datastruct1/Kunora"

[Setup]
AppId={{E8B42D1C-5A9F-4C2E-B61A-84D9C7E31F05}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=Kunora-Setup-v{#AppVersion}
SetupIconFile=..\src\Agent.View\Assets\kuno.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
Uninstallable=yes
CreateUninstallRegKey=yes
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Desktop AI Agent Installer

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle=安装 %1
WelcomeLabel1=欢迎使用 [name] 安装向导
WelcomeLabel2=本程序将在您的计算机上安装 [name/ver]。%n%nKunora 是一款通用桌面 AI Agent 工作台，支持多模型、工具箱、独立 MCP 服务与 Skills 技能，安装后支持软件内一键热更新。%n%n建议先关闭正在运行的 Kunora 后再继续。
SelectDirLabel3=安装程序将把 [name] 安装到以下目录（无需管理员权限）。
SelectDirBrowseLabel=如需更改安装路径，请点击「浏览」。
SelectTasksLabel2=请选择安装过程中的附加选项：
ReadyLabel1=安装程序现已准备就绪，即将把 [name] 安装到您的计算机。
FinishedHeadingLabel=[name] 安装完成
FinishedLabelNoIcons=安装程序已完成 [name] 的安装。
FinishedLabel=安装程序已完成 [name] 的安装。您可以通过桌面或开始菜单快捷方式启动。
ButtonNext=下一步 >
ButtonBack=< 上一步
ButtonInstall=立即安装
ButtonFinish=完成
ButtonCancel=取消
ButtonBrowse=浏览...

[CustomMessages]
CreateDesktopIcon=创建桌面快捷方式
LaunchAfterInstall=安装完成后立即启动 Kunora

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "快捷方式："; Flags: checkablealone

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Comment: "Kunora Desktop AI Agent"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{app}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon; Comment: "Kunora Desktop AI Agent"

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExeName}"; Flags: nowait skipifnotsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\WebAssets"
Type: filesandordirs; Name: "{app}\runtimes"
Type: filesandordirs; Name: "{app}"

[Code]
procedure KillRunningKunora();
var
  ResultCode: Integer;
begin
  // 卸载或覆盖安装前强制结束正在运行的 Kunora 及其 WebView2/MCP 子进程树，防止 exe/dll 被占用导致卸载残留
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function InitializeSetup(): Boolean;
begin
  KillRunningKunora();
  Result := True;
end;

function InitializeUninstall(): Boolean;
begin
  KillRunningKunora();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    KillRunningKunora();
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    // 二次兜底清理安装目录内热更新新增的所有残留文件
    DelTree(ExpandConstant('{app}'), True, True, True);
  end;
end;
