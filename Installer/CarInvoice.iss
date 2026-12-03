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
  #define LicenseFile "..\LICENSE"
#endif

#define MyAppName "CarInvoice"
#define MyAppExeName "CarInvoice.exe"
#define MyAppPublisher "CarInvoice"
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

DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=admin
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

; User data lives in %LocalAppData%\CarInvoice (database, invoices, templates).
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
; Runs before the Finish page (no postinstall). Exit code 3010 (reboot required)
; does not fail Setup; RestartIfNeededByRun prompts the user instead.
Filename: "{tmp}\VC_redist.x64.exe"; \
    Parameters: "/install /quiet /norestart"; \
    StatusMsg: "Installing Microsoft Visual C++ Redistributable..."; \
    Flags: waituntilterminated runhidden; \
    Check: NeedsVCRedist
Filename: "{app}\{#MyAppExeName}"; \
    Description: "{cm:LaunchProgram,{#MyAppName}}"; \
    Flags: postinstall nowait skipifsilent

[Code]
const
  VCRuntimesKey = 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64';
  VCRequiredMajor = 14;
  VCRequiredMinor = 38;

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
