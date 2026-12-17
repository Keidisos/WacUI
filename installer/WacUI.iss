; WacUI installer (Inno Setup 6). Built by tools/build-installer.ps1, which publishes
; WacUI.exe to publish\win-x64 first:
;   powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1
;
; Per-user install, no administrator rights: %LOCALAPPDATA%\Programs\WacUI, a Start menu
; shortcut and, only if the user ticks it, a "start with Windows" entry under HKCU\...\Run.
; Installing or uninstalling first stops WacUI with "WacUI.exe --restore-taskbar", which puts
; the Windows taskbar back.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\publish"
#endif

#define AppName "WacUI"
#define AppExe "WacUI.exe"
#define AppUrl "https://github.com/Keidisos/WacUI"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{B6CD3324-7476-4E4F-8155-096C98BD7327}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Keidisos
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

; Per user, never elevated.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=auto
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
UsePreviousTasks=yes

; Windows 11 x64 only, like WacUI.
MinVersion=10.0.22000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; WacUI is stopped by the [Code] section below: no Restart Manager prompt.
CloseApplications=no
RestartApplications=no

WizardStyle=modern
SetupIconFile=..\src\WacUI.App\Assets\WacUI.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir={#OutputDir}
OutputBaseFilename=WacUI-Setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
french.AutoStart=Ouvrir WacUI à l'ouverture de session Windows
french.LaunchAfterInstall=Lancer WacUI maintenant
french.StoppingWacUI=Fermeture de WacUI et rétablissement de la barre des tâches…
french.DeleteSettings=Supprimer aussi vos réglages WacUI ?%n%nIls comprennent le Dock, la disposition de la barre de menus, les réglages, le cache d'icônes et les journaux (%1).%n%nChoisissez « Non » pour les garder en vue d'une réinstallation.

[Tasks]
Name: "autostart"; Description: "{cm:AutoStart}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "Barre de menus et Dock façon macOS"

[Registry]
; The same value WacUI's own "start with Windows" setting writes.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchAfterInstall}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Stops WacUI and restores the Windows taskbar before its files are removed.
Filename: "{app}\{#AppExe}"; Parameters: "--restore-taskbar"; Flags: runhidden waituntilterminated; RunOnceId: "RestoreTaskbar"

[Code]
const
  SingleInstanceMutex = 'Local\WacUI.SingleInstance';

{ Stops a running WacUI (it restores the taskbar on its way out). The copy being installed is
  used, so this also works for a first install over a WacUI started from elsewhere. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  if CheckForMutexes(SingleInstanceMutex) then
  begin
    WizardForm.PreparingLabel.Caption := CustomMessage('StoppingWacUI');
    ExtractTemporaryFile('{#AppExe}');
    if not Exec(ExpandConstant('{tmp}\{#AppExe}'), '--restore-taskbar', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
      Log('Could not run --restore-taskbar: ' + SysErrorMessage(ResultCode));
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir, RunValue: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { WacUI's own setting may have written the Run value without the installer's task: remove
      it when it starts this copy (a value for a WacUI elsewhere is left alone). }
    if RegQueryStringValue(HKCU, '{#RunKey}', '{#AppName}', RunValue) and
       (Pos(Lowercase(ExpandConstant('{app}\{#AppExe}')), Lowercase(RunValue)) > 0) then
      RegDeleteValue(HKCU, '{#RunKey}', '{#AppName}');

    DataDir := ExpandConstant('{localappdata}\{#AppName}');
    if DirExists(DataDir) and not UninstallSilent and
       (MsgBox(FmtMessage(CustomMessage('DeleteSettings'), [DataDir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    begin
      DelTree(DataDir, True, True, True);
      { Only the saved taskbar state lives here; the taskbar has just been restored. }
      RegDeleteKeyIncludingSubkeys(HKCU, 'Software\{#AppName}');
    end;
  end;
end;
