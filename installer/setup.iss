; TaskbarFolders Inno Setup Script

#define MyAppName "TaskbarFolders"
#define MyAppVersion "0.5.0-rc1"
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

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.LauncherInUse=TaskbarFolders is still in use, possibly by another signed-in user. Close any open group and any pinning dialog, sign out other users, then try again. Nothing has been changed.
german.LauncherInUse=TaskbarFolders wird noch verwendet, möglicherweise von einem anderen angemeldeten Benutzer. Schließen Sie geöffnete Gruppen und Dialoge zum Anheften, melden Sie andere Benutzer ab und versuchen Sie es erneut. Es wurde nichts geändert.

english.LauncherMoved=Setup could not move a folder back after checking it. Your taskbar groups will not open until you rename "%1" to "%2" or run Setup again.
german.LauncherMoved=Das Setup konnte einen Ordner nach der Prüfung nicht zurückverschieben. Ihre Gruppen in der Taskleiste öffnen sich erst wieder, wenn Sie "%1" in "%2" umbenennen oder das Setup erneut ausführen.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Start with Windows"; GroupDescription: "Other:"

[InstallDelete]
; PrepareToInstall has already checked that nothing in here is in use. Removing these
; first keeps files from older runtime versions, and the old single-file launcher, from
; staying. Only our own files: the user may have chosen a folder that already contains an
; unrelated Launcher folder.
Type: filesandordirs; Name: "{app}\Launcher\Host"
Type: files; Name: "{app}\Launcher\TaskbarFolders.*"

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
const
  // Keep in sync with HostEndpoint.FileUpdateMutexName. While this exists, clicks start
  // nothing. SetupMutex would not work here, because it exists as soon as the wizard
  // opens, so a page left open would disable every tile.
  FileUpdateMutex = 'Global\TaskbarFoldersFileUpdate';

var
  FileUpdateMutexHandle: Longint;

// Inno Setup's own CreateMutex cannot be released before Setup exits. Tiles would then
// stay disabled while the final page is open.
function CreateMutexW(Attributes: Longint; InitialOwner: Longint; Name: String): Longint;
  external 'CreateMutexW@kernel32.dll stdcall';
function CloseHandle(Handle: Longint): Longint;
  external 'CloseHandle@kernel32.dll stdcall';

procedure AllowLauncherStart;
begin
  if FileUpdateMutexHandle <> 0 then
  begin
    CloseHandle(FileUpdateMutexHandle);
    FileUpdateMutexHandle := 0;
  end;
end;

procedure PreventLauncherStart;
begin
  if FileUpdateMutexHandle = 0 then
    FileUpdateMutexHandle := CreateMutexW(0, 0, FileUpdateMutex);
end;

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

// Retries for five seconds. A host that is closing, or a virus scanner, can keep a file
// open for a moment, and --stop-host cannot wait for a host of a different account.
function RenameWithRetry(const Source, Destination: String): Boolean;
var
  Attempt: Integer;
begin
  Result := RenameFile(Source, Destination);
  for Attempt := 1 to 10 do
  begin
    if Result then
      Exit;
    Sleep(500);
    Result := RenameFile(Source, Destination);
  end;
end;

// Returns an error message, or an empty string if no launcher is running. Windows refuses
// to rename the folder while one is. Unlike stopping the host, this also detects other
// users' launchers, which Setup cannot close.
function CheckLauncherNotInUse: String;
var
  Folder, Probe: String;
begin
  Result := '';
  Folder := ExpandConstant('{app}\Launcher');
  Probe := Folder + '.in-use-check';

  // Left over if an earlier check was interrupted. Without this, the rename below would
  // fail for good, and every later upgrade or uninstall would report "in use".
  if DirExists(Probe) then
  begin
    if DirExists(Folder) then
      DelTree(Probe, True, True, True)
    else
      RenameWithRetry(Probe, Folder);
  end;

  if not DirExists(Folder) then
    Exit;

  if not RenameWithRetry(Folder, Probe) then
    Result := CustomMessage('LauncherInUse')
  else if not RenameWithRetry(Probe, Folder) then
    Result := FmtMessage(CustomMessage('LauncherMoved'), [Probe, Folder]);
end;

// Blocks new launchers first. Otherwise a click could start one again after the check.
function StopAndCheckLauncher: String;
begin
  PreventLauncherStart;
  StopLauncherHost;
  Result := CheckLauncherNotInUse;
  if Result <> '' then
    AllowLauncherStart;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := StopAndCheckLauncher;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    AllowLauncherStart;
end;

procedure DeinitializeSetup;
begin
  AllowLauncherStart;
end;

function InitializeUninstall: Boolean;
var
  Error: String;
begin
  // Windows also releases the mutex if the user cancels the confirmation that follows.
  Error := StopAndCheckLauncher;
  Result := Error = '';
  if not Result then
    SuppressibleMsgBox(Error, mbError, MB_OK, IDOK);
end;

procedure DeinitializeUninstall;
begin
  AllowLauncherStart;
end;
