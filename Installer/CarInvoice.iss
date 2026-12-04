; CarInvoice Inno Setup 6 installer script.
; Compile with Scripts\build-installer.ps1, or after a publish from the Inno Setup IDE.
;
; Command-line overrides (ISCC /D...):
;   AppVersion, PublishDir, PrereqsDir, OutputDir, IconFile, LicenseFile

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "publish"
#endif
#ifndef PrereqsDir
  #define PrereqsDir "prereqs"
#endif
#ifndef OutputDir
  #define OutputDir "output"
#endif
#ifndef IconFile
  #define IconFile "..\CarInvoice.Desktop\Assets\app.ico"
#endif
#ifndef LicenseFile
  #define LicenseFile "EULA.txt"
#endif

#define MyAppName "CarInvoice"
#define MyAppExeName "CarInvoice.exe"
#define MyAppPublisher "Rayder-23"
#define MyAppCopyright "Copyright © 2026 Rayder-23"
#define MyAppDescription "Offline-first second-hand car invoice desk for pasted/dropped emails, chassis plates, and Word invoices."

[Setup]
; Stable across upgrades — do not change.
AppId={{ED2EFAF6-426F-4FB2-9CD1-4CBF3EAD1D7F}
AppName={#MyAppName}
AppVersion={#AppVersion}
AppVerName={#MyAppName} {#AppVersion}
AppPublisher={#MyAppPublisher}
AppCopyright={#MyAppCopyright}
VersionInfoCompany={#MyAppPublisher}
VersionInfoCopyright={#MyAppCopyright}
VersionInfoDescription={#MyAppDescription}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoVersion={#AppVersion}

; Per-user install: no UAC prompt for CarInvoice itself, upgrades by a standard user work.
; Program files go to %LocalAppData%\Programs\CarInvoice; the database, templates and backups stay in %LocalAppData%\CarInvoice; generated Word documents default to Documents\CarInvoice.
; Only the VC++ runtime step (when that runtime is missing) asks for administrator rights.
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
WizardStyle=modern
SetupIconFile="{#IconFile}"
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
LicenseFile="{#LicenseFile}"

Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes

OutputDir="{#OutputDir}"
OutputBaseFilename=CarInvoice-Setup-{#AppVersion}

; Close a running CarInvoice.exe so upgrades can replace files.
CloseApplications=yes
RestartApplications=no
RestartIfNeededByRun=yes

; User data: database, templates and backups in %LocalAppData%\CarInvoice; generated invoices and ECJ documents default to Documents\CarInvoice.
; Never delete that folder on upgrade or uninstall — there is no [UninstallDelete]
; or [InstallDelete] entry for it on purpose.

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Self-contained win-x64 publish output (includes the .NET 8 runtime).
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Extracted only when the VC++ 2015-2022 x64 runtime is missing or older than 14.38.
Source: "{#PrereqsDir}\VC_redist.x64.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; Check: NeedsVCRedist

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; The VC++ runtime (machine-wide, needs admin) is installed from [Code] CurStepChanged with an
; elevation prompt, and only when it is missing — see InstallVCRedistIfNeeded.
Filename: "{app}\{#MyAppExeName}"; \
    Description: "{cm:LaunchProgram,{#MyAppName}}"; \
    Flags: postinstall nowait skipifsilent

[Code]
const
  VCRuntimesKey = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64';
  VCRequiredMajor = 14;
  VCRequiredMinor = 38;
  { Uninstall key written by the old per-machine (Program Files) installer; same AppId. }
  OldMachineUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{ED2EFAF6-426F-4FB2-9CD1-4CBF3EAD1D7F}_is1';

var
  VCRedistNeedsRestart: Boolean;

function NeedsVCRedist: Boolean;
var
  Installed, Major, Minor: Cardinal;
begin
  { True when the 14.38+ x64 runtime is missing or too old. }
  Result := True;

  { HKLM64 = the 64-bit view of HKLM, matching the documented
    HKLM\SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64 key. }
  if not RegQueryDWordValue(HKLM64, VCRuntimesKey, 'Installed', Installed) then
    Exit;
  if Installed <> 1 then
    Exit;
  if not RegQueryDWordValue(HKLM64, VCRuntimesKey, 'Major', Major) then
    Exit;
  if not RegQueryDWordValue(HKLM64, VCRuntimesKey, 'Minor', Minor) then
    Exit;

  if (Major > VCRequiredMajor) or
     ((Major = VCRequiredMajor) and (Minor >= VCRequiredMinor)) then
    Result := False;
end;

{ ---- Upgrade from the old per-machine install (C:\Program Files\CarInvoice) ---- }

function FindOldMachineUninstaller(var Uninstaller: String): Boolean;
begin
  Result :=
    RegQueryStringValue(HKLM64, OldMachineUninstallKey, 'UninstallString', Uninstaller) or
    RegQueryStringValue(HKLM32, OldMachineUninstallKey, 'UninstallString', Uninstaller);
  if Result then
    Uninstaller := RemoveQuotes(Uninstaller);
  Result := Result and (Uninstaller <> '') and FileExists(Uninstaller);
end;

function InitializeSetup: Boolean;
var
  Uninstaller: String;
  Answer, ResultCode: Integer;
begin
  Result := True;
  if not FindOldMachineUninstaller(Uninstaller) then
    Exit;

  Answer := MsgBox(
    'An older CarInvoice is installed for all users in Program Files.' + #13#10#13#10 +
    'This version installs just for you (no administrator rights needed). ' +
    'Remove the old copy first so there is only one CarInvoice shortcut?' + #13#10#13#10 +
    'Your data is NOT affected: the database, templates and backups stay in ' +
    '%LocalAppData%\CarInvoice; generated Word documents default to Documents\CarInvoice. Both versions use the same folders.' + #13#10#13#10 +
    'Yes = remove the old copy (Windows asks for administrator approval)' + #13#10 +
    'No = keep it and continue' + #13#10 +
    'Cancel = exit Setup',
    mbConfirmation, MB_YESNOCANCEL);

  if Answer = IDCANCEL then
  begin
    Result := False;
    Exit;
  end;

  if Answer = IDYES then
  begin
    if not ShellExec('runas', Uninstaller, '/SILENT /NORESTART /SUPPRESSMSGBOXES', '',
                     SW_SHOW, ewWaitUntilTerminated, ResultCode) then
      MsgBox('The old copy was not removed (administrator approval was declined or failed). ' +
             'Setup will continue; you can uninstall the old copy later from Settings > Apps.',
             mbInformation, MB_OK)
    else if FindOldMachineUninstaller(Uninstaller) then
      MsgBox('The old copy may still be installed. Setup will continue; ' +
             'you can uninstall it later from Settings > Apps.', mbInformation, MB_OK);
  end;
end;

{ ---- VC++ runtime: machine-wide, so it needs elevation; asked for only when missing ---- }

procedure InstallVCRedistIfNeeded;
var
  ResultCode: Integer;
  Redist: String;
begin
  if not NeedsVCRedist then
    Exit;
  Redist := ExpandConstant('{tmp}\VC_redist.x64.exe');
  if not FileExists(Redist) then
    Exit;

  WizardForm.StatusLabel.Caption := 'Installing Microsoft Visual C++ Redistributable (administrator approval needed)...';
  if not ShellExec('runas', Redist, '/install /quiet /norestart', '', SW_HIDE,
                   ewWaitUntilTerminated, ResultCode) then
  begin
    MsgBox('The Microsoft Visual C++ Redistributable (x64) could not be installed because administrator ' +
           'approval was declined or failed.' + #13#10#13#10 +
           'CarInvoice is installed, but reading certificate PDFs (OCR) may not work until an administrator ' +
           'installs "VC_redist.x64.exe" from Microsoft.', mbError, MB_OK);
    Exit;
  end;
  { 3010 = success, restart required }
  if ResultCode = 3010 then
    VCRedistNeedsRestart := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    InstallVCRedistIfNeeded;
end;

function NeedRestart: Boolean;
begin
  Result := VCRedistNeedsRestart;
end;
