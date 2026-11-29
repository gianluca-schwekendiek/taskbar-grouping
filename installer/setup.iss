; TaskbarFolders Inno Setup Script

#define MyAppName "TaskbarFolders"
#define MyAppVersion "0.4.10"
#define MyAppPublisher "Gian Luca Schwekendiek"
#define MyAppURL "https://github.com/gianluca-schwekendiek/taskbar-grouping"
#define MyAppExeName "TaskbarFolders.Manager.exe"

[Setup]
AppId={{B8F4E2A1-3C5D-4E6F-A7B8-9C0D1E2F3A4B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=Output
OutputBaseFilename=TaskbarFolders-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; The launcher checks the Global mutex and starts nothing while Setup replaces its files.
; Keep the name in sync with HostEndpoint.SetupMutexName.
SetupMutex=TaskbarFoldersSetup,Global\TaskbarFoldersSetup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.LauncherInUse=TaskbarFolders is still in use, possibly by another signed-in user. Close any open group and any pinning dialog, sign out other users, then try again. Nothing has been changed.
german.LauncherInUse=TaskbarFolders wird noch verwendet, möglicherweise von einem anderen angemeldeten Benutzer. Schließen Sie geöffnete Gruppen und Dialoge zum Anheften, melden Sie andere Benutzer ab und versuchen Sie es erneut. Es wurde nichts geändert.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Start with Windows"; GroupDescription: "Other:"

[InstallDelete]
; PrepareToInstall has already checked that nothing in here is in use. Removing it first
; keeps files from older runtime versions, and the old single-file launcher, from staying.
Type: filesandordirs; Name: "{app}\Launcher"

[Files]
Source: "..\publish\Manager\*"; DestDir: "{app}\Manager"; Flags: ignoreversion recursesubdirs
Source: "..\publish\Launcher\*"; DestDir: "{app}\Launcher"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\{#MyAppName} Manager"; Filename: "{app}\Manager\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\Manager\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TaskbarFolders"; ValueData: """{app}\Manager\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart
; Written by the Manager (LauncherHostService.RunEntryName); listed here only so that
; uninstalling removes it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "TaskbarFoldersLauncher"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\Manager\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
// Stops the background launcher of this session, if this version has one. Version 0.4.10
// and older have no Host folder and would treat the option as a click without a group.
procedure StopLauncherHost;
var
  ResultCode: Integer;
begin
  if DirExists(ExpandConstant('{app}\Launcher\Host')) then
    Exec(ExpandConstant('{app}\Launcher\TaskbarFolders.Launcher.exe'), '--stop-host', '',
      SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// Windows refuses to rename a folder while any program in it runs. Unlike stopping the
// host, this also detects other users' launchers, which Setup cannot close.
function LauncherIsInUse: Boolean;
var
  Folder, Probe: String;
begin
  Result := False;
  Folder := ExpandConstant('{app}\Launcher');
  Probe := Folder + '.in-use-check';
  if DirExists(Folder) then
  begin
    Result := not RenameFile(Folder, Probe);
    if not Result then
      Result := not RenameFile(Probe, Folder);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  StopLauncherHost;
  if LauncherIsInUse then
    Result := CustomMessage('LauncherInUse');
end;

function InitializeUninstall: Boolean;
begin
  StopLauncherHost;
  Result := not LauncherIsInUse;
  if not Result then
    SuppressibleMsgBox(CustomMessage('LauncherInUse'), mbError, MB_OK, IDOK);
end;
