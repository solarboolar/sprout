; Sprout's installer: one file that puts Sprout on a PC, for the person signed in.
; Built with Inno Setup (6.3 or newer) by build.ps1, which passes the four values below.
;
; What it does, and nothing more:
;   - copies Sprout into the user's own programs folder (no administrator rights, no UAC prompt)
;   - adds a Start menu shortcut, and a desktop shortcut unless the box is unticked
;   - adds Sprout to "Installed apps", with an uninstaller
;   - closes a running Sprout first when it updates or removes it
;
; "Start with Windows" is not switched on here. Sprout's own welcome asks that on the first
; run, and its settings can change it later, so there is one switch and it lives in the app.
; What the installer does do: when the user already has Sprout starting with Windows, it
; makes that entry start the Sprout it just installed, wherever the old one lived.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef AppNumericVersion
  #define AppNumericVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
; Never change AppId: it is how a newer installer finds the Sprout already there.
AppId={{B948B9AE-D195-49A7-8C9E-6328360F9707}
AppName=Sprout
AppVersion={#AppVersion}
AppVerName=Sprout {#AppVersion}
AppPublisher=Sprout
AppPublisherURL=https://github.com/solarboolar/sprout
AppSupportURL=https://github.com/solarboolar/sprout/issues
AppUpdatesURL=https://github.com/solarboolar/sprout/releases
VersionInfoVersion={#AppNumericVersion}
VersionInfoDescription=Sprout Setup

; For the signed-in user only. {autopf} is then the user's own programs folder
; (under their local app data), next to but not inside Sprout's data folder.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Sprout
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041

; A short wizard: one page with the desktop-shortcut box and Install, then Finish.
DisableWelcomePage=yes
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ShowLanguageDialog=no
WizardStyle=modern
SetupIconFile=..\assets\app\sprout.ico

UninstallDisplayName=Sprout
UninstallDisplayIcon={app}\Sprout.exe

; Sprout is asked to quit by the code below. Should a file still be in use after that,
; Setup offers to close whatever holds it.
CloseApplications=yes
RestartApplications=no

Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=Sprout-Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
; The only page before installing is the one with the desktop-shortcut box, so its button
; installs (see CurPageChanged below) and its text says so.
WizardSelectTasks=Install Sprout
SelectTasksDesc=Sprout is ready to install.
SelectTasksLabel2=Sprout will be installed for you alone, with a shortcut in the Start menu. Click Install to continue.

[Tasks]
Name: "desktopicon"; Description: "Put a shortcut on the &desktop"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
; The Start menu shortcut carries the id Windows files Sprout's notifications under. It
; must stay the same shortcut the app would write for itself (ToastIdentity.Live in
; Sprout.App): same folder, same name, same target, same id.
Name: "{autoprograms}\Sprout"; Filename: "{app}\Sprout.exe"; WorkingDir: "{app}"; Comment: "Sprout keeps an eye on this PC's health."; AppUserModelID: "Sprout.Tray"
Name: "{autodesktop}\Sprout"; Filename: "{app}\Sprout.exe"; WorkingDir: "{app}"; Comment: "Sprout keeps an eye on this PC's health."; Tasks: desktopicon

[Run]
Filename: "{app}\Sprout.exe"; Description: "Start Sprout now"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  RunValue = 'Sprout';

{ Asks the Sprout that is running to quit, the same as Quit in its tray menu, and waits
  until it has gone (Sprout.exe --quit gives up after about ten seconds). It reaches every
  Sprout this user has running, also one started from another folder. }
procedure AskSproutToQuit();
var
  Exe: String;
  ResultCode: Integer;
begin
  Exe := ExpandConstant('{app}\Sprout.exe');
  if FileExists(Exe) then
    Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

{ With the "ready to install" page switched off, the page with the desktop-shortcut box is
  the last one before installing. Its button says what it does. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
end;

{ Updating: the Sprout already installed is closed before its files are replaced. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  AskSproutToQuit();
  Result := '';
end;

{ "Start with Windows" is an entry that names a program. If the user has one for Sprout, it
  should start the Sprout just installed: an entry left by an older copy in another folder
  would start that copy, or nothing at all. Nothing is added when there is no entry. }
procedure AdoptStartupEntry();
var
  Command, Wanted: String;
begin
  Wanted := '"' + ExpandConstant('{app}\Sprout.exe') + '"';
  if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) and
     (CompareText(Command, Wanted) <> 0) then
    RegWriteStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Wanted);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    { On a first install there was no installed Sprout to ask before the files were copied,
      yet a Sprout from another folder may be running. While it runs, the one just installed
      would only hand over to it. Now that Sprout.exe is here, it can be asked to leave. }
    AskSproutToQuit();
    AdoptStartupEntry();
  end;
end;

function InitializeUninstall(): Boolean;
begin
  AskSproutToQuit();
  Result := True;
end;

{ Sprout adds itself to the programs Windows starts at sign-in when the user asks it to.
  Take that entry away with the program, but only when it points at this installation. }
procedure RemoveStartupEntry();
var
  Command: String;
begin
  if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) and
     (Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0) then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
    RegDeleteValue(HKEY_CURRENT_USER, ApprovedKey, RunValue);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usUninstall then
    RemoveStartupEntry();

  if CurUninstallStep = usPostUninstall then
  begin
    { What Sprout saved stays unless the user says otherwise: nothing of theirs is deleted
      without asking, and a silent uninstall never asks, so it keeps everything. }
    DataDir := ExpandConstant('{localappdata}\Sprout');
    if DirExists(DataDir) and (not UninstallSilent()) then
    begin
      if MsgBox('Sprout has been removed.' + #13#10 + #13#10 +
                'Also delete what it saved on this PC: your settings, the history and your plant''s growth?' + #13#10 + #13#10 +
                'Choose No to keep them for the next time you install Sprout.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
