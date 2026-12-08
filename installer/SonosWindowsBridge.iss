; Inno Setup 6.3+. Build with build-release.ps1 (expects publish\SonosWindowsBridge-win-x64).
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName "Sonos Windows Bridge"
#define AppExe "SonosWindowsBridge.App.exe"
#define RuleName "SonosWindowsBridge"
#define Port "51400"

[Setup]
AppId={{7C0B9A3E-5C1F-4E36-9E55-2B3C1E0A9D41}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Damon C. Wohlgemuth-Link
AppPublisherURL=https://github.com/dwohlgemuth-link
AppSupportURL=https://github.com/dwohlgemuth-link/SonosWindowsBridge/issues
AppCopyright=Copyright © 2026 Damon C. Wohlgemuth-Link
DefaultDirName={autopf}\SonosWindowsBridge
; Fixed folder: uninstall removes {app} completely, so it must never be a folder shared with other files.
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
InfoBeforeFile=..\PRIVACY.md
SetupIconFile=..\src\SonosWindowsBridge.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
OutputDir=..\release
OutputBaseFilename=SonosWindowsBridge-v{#AppVersion}-win-x64-Setup
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=admin
; The autostart value belongs to the user who runs the setup; same account in the usual UAC case.
UsedUserAreasWarning=no
CloseApplications=yes
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Own artwork (installer\make-art.ps1), one bitmap per DPI step.
WizardImageFile=wizard-large.bmp,wizard-large-125.bmp,wizard-large-150.bmp,wizard-large-175.bmp,wizard-large-200.bmp
WizardSmallImageFile=wizard-small.bmp,wizard-small-125.bmp,wizard-small-150.bmp,wizard-small-175.bmp,wizard-small-200.bmp
WizardImageStretch=no
ShowLanguageDialog=auto

[Languages]
; First entry is the fallback for all other Windows languages.
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[CustomMessages]
english.Firewall=Allow incoming connections from the local network only (Windows Firewall, TCP {#Port}, all network types)
german.Firewall=Eingehende Verbindungen nur aus dem lokalen Netz erlauben (Windows-Firewall, TCP {#Port}, alle Netzwerktypen)
english.Autostart=Start with Windows
german.Autostart=Mit Windows starten
english.RemoveData=Also delete your saved settings and log files?%n%nChoose "No" to keep them for a later installation.
german.RemoveData=Sollen auch deine gespeicherten Einstellungen und Protokolle gelöscht werden?%n%nBei „Nein“ bleiben sie für eine spätere Installation erhalten.

[Tasks]
Name: "firewall"; Description: "{cm:Firewall}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked

[Files]
Source: "..\publish\SonosWindowsBridge-win-x64\*"; DestDir: "{app}"; Excludes: "\{#AppExe}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Last file: its AfterInstall runs once everything is copied and before [Run] starts the app.
Source: "..\publish\SonosWindowsBridge-win-x64\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: SaveSetupHash

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Same value the app's "Start with Windows" switch uses.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SonosWindowsBridge"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart
; Remove it on uninstall even if it was enabled later inside the app.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "SonosWindowsBridge"; Flags: dontcreatekey uninsdeletevalue

[Run]
; Replace older rules first: same name (earlier copies) and any inbound rule for this exe, including blocks.
; All network types, because Windows often classifies home networks as public; local subnet only.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#RuleName}"" dir=in"; Flags: runhidden; Tasks: firewall
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all dir=in program=""{app}\{#AppExe}"""; Flags: runhidden; Tasks: firewall
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#RuleName}"" dir=in action=allow protocol=TCP localport={#Port} program=""{app}\{#AppExe}"" profile=any remoteip=localsubnet"; Flags: runhidden; Tasks: firewall
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
; Update from inside the app: silent setup, then start the app again.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: RelaunchRequested

[UninstallRun]
; Also removes a rule the app itself created for this installation.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all dir=in program=""{app}\{#AppExe}"""; Flags: runhidden; RunOnceId: "Firewall"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
// The app compares this with the checksum of the setup on GitHub to notice a re-published build.
procedure SaveSetupHash();
var
  Target: String;
begin
  Target := ExpandConstant('{app}\setup.sha256');
  DeleteFile(Target);
  try
    SaveStringToFile(Target, AnsiString(GetSHA256OfFile(ExpandConstant('{srcexe}'))), False);
  except
    Log('Setup checksum not saved: ' + GetExceptionMessage);
  end;
end;

function RelaunchRequested(): Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

procedure QuitApp();
var
  ResultCode: Integer;
begin
  // Regular exit first, so the app stops the stream and restores speaker volume and PC sound.
  Exec(ExpandConstant('{app}\{#AppExe}'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  // Fallback if it hangs; fails harmlessly when nothing is running.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function InitializeUninstall(): Boolean;
begin
  QuitApp();
  Result := True;
end;

// Updates: quit the installed app before files are replaced, so no "close applications" page appears.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if FileExists(ExpandConstant('{app}\{#AppExe}')) then
    QuitApp();
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Settings, Local: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;

  Settings := ExpandConstant('{userappdata}\SonosWindowsBridge');
  Local := ExpandConstant('{localappdata}\SonosWindowsBridge');

  // A silent uninstall never deletes user data.
  if (not UninstallSilent) and (DirExists(Settings) or DirExists(Local))
    and (MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
  begin
    DelTree(Settings, True, True, True);
    DelTree(Local, True, True, True);
  end
  else
    RemoveDir(Local); // Only removes it when empty.
end;
