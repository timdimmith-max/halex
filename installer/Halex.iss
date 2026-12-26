; Halex installer (Inno Setup 6). Per-user, no admin rights.
; Build:  ISCC.exe /DAppVersion=0.1.1 installer\Halex.iss      (expects out\pub\Halex.exe from `dotnet publish`)
;
; Halex expects to live in %LocalAppData%\Halex\App (its Roblox links, self-update and uninstall all point there),
; so the install folder is fixed and the folder page is hidden.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{B7A6E3C2-5D41-4C8E-9A57-3F2B1C0D8E11}
AppName=Halex
AppVersion={#AppVersion}
AppVerName=Halex {#AppVersion}
AppPublisher=Halex
AppPublisherURL=https://github.com/timdimmith-max/halex
AppSupportURL=https://github.com/timdimmith-max/halex/issues
AppUpdatesURL=https://github.com/timdimmith-max/halex/releases
DefaultDirName={localappdata}\Halex\App
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\out\installer
OutputBaseFilename=Halex-Setup-{#AppVersion}
SetupIconFile=..\src\Halex.App\Assets\halex.ico
UninstallDisplayIcon={app}\Halex.exe
UninstallDisplayName=Halex
LicenseFile=..\LICENSE
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
SetupMutex=HalexSetupMutex
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Halex
VersionInfoDescription=Halex setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "registerlinks"; Description: "Make Halex my Roblox launcher (join buttons on roblox.com open Halex)"; GroupDescription: "Roblox:"
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "..\out\pub\Halex.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\PRIVACY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Halex"; Filename: "{app}\Halex.exe"
Name: "{userdesktop}\Halex"; Filename: "{app}\Halex.exe"; Tasks: desktopicon

[Registry]
; An earlier portable run of Halex may have added its own Apps & Features entry: the installer's replaces it.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\Halex"; Flags: deletekey

[Run]
Filename: "{app}\Halex.exe"; Parameters: "--install-handlers"; Tasks: registerlinks; Flags: runhidden waituntilterminated; StatusMsg: "Setting up Roblox links..."
Filename: "{app}\Halex.exe"; Description: "Open Halex"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Restores the Roblox links to whatever handled them before Halex, and removes Halex's downloaded Roblox, caches and temp files.
Filename: "{app}\Halex.exe"; Parameters: "--uninstall --keep-files --quiet --purge"; Check: ShouldPurge; Flags: runhidden waituntilterminated; RunOnceId: "HalexUninstallPurge"
Filename: "{app}\Halex.exe"; Parameters: "--uninstall --keep-files --quiet"; Check: not ShouldPurge; Flags: runhidden waituntilterminated; RunOnceId: "HalexUninstallKeep"

[UninstallDelete]
Type: files; Name: "{app}\Halex.exe.old"
Type: files; Name: "{app}\Halex.exe.bad"
Type: dirifempty; Name: "{app}"

[Code]
var
  PurgeData: Boolean;

function RobloxRunning(): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{app}\Halex.exe'), '--uninstall-check', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 1);
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  PurgeData := False;
  while (not UninstallSilent) and RobloxRunning() do
    if MsgBox('Roblox is running. Close it, then press OK to continue uninstalling Halex.', mbInformation, MB_OKCANCEL) = IDCANCEL then
    begin
      Result := False;
      Exit;
    end;
  if not UninstallSilent then
    PurgeData := MsgBox('Also delete your Halex settings, mod packs and play history?' + #13#10 + #13#10 +
                        'Choose No to keep them in case you reinstall Halex later.',
                        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

function ShouldPurge(): Boolean;
begin
  Result := PurgeData;
end;
