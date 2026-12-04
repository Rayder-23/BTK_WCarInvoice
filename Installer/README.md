# CarInvoice Windows installer

Inno Setup 6 wizard that installs a **self-contained** 64-bit build of CarInvoice (the .NET 8 Desktop runtime is bundled). The wizard also ships `VC_redist.x64.exe` and quietly installs the Visual C++ 2015–2022 x64 runtime when it is missing or older than 14.38. Target PCs do not need internet access.

**Publisher:** Rayder-23 · **Product:** CarInvoice  
Setup shows [`EULA.txt`](EULA.txt) (end-user agreement for the installed binary). Repository source code remains under the root [MIT LICENSE](../LICENSE).

The SQLite database, copied templates, and backups are stored in `%LocalAppData%\CarInvoice`. Generated invoice and ECJ Word documents default to `Documents\CarInvoice\Invoices` and `Documents\CarInvoice\ECJ`. The installer and uninstaller **never** delete the LocalAppData data folder.

## Build the installer (Windows)

Prerequisites:

- Windows x64, with the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6.3 or later](https://jrsoftware.org/isinfo.php) (needed for `x64compatible` and `MinVersion=10.0.19041`)

```powershell
winget install JRSoftware.InnoSetup
```

From the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File Scripts\build-installer.ps1
```

The script:

1. Reads the version from `CarInvoice.Desktop/CarInvoice.Desktop.csproj` (override with `-Version 1.2.3`; default `1.0.0` if the property is missing)
2. Runs `dotnet publish` (`Release`, `win-x64`, `--self-contained true`) into `Installer\publish`
3. Fails if any required native library, OCR model, MeCab dictionary, or Word template is missing
4. Downloads `VC_redist.x64.exe` into `Installer\prereqs\` if it is not already cached
5. Compiles `Installer\CarInvoice.iss` to `Installer\output\CarInvoice-Setup-<version>.exe`

Optional switches:

| Parameter | Meaning |
|-----------|---------|
| `-Version 1.0.0` | Override the csproj version |
| `-Configuration Release` | MSBuild configuration (default `Release`) |
| `-SkipVCRedistDownload` | Do not download; fail if `Installer\prereqs\VC_redist.x64.exe` is absent |
| `-SkipInnoBuild` | Publish and verify only — useful before opening the `.iss` in the Inno Setup IDE |

`Installer\publish\`, `Installer\prereqs\`, and `Installer\output\` are gitignored build outputs.

## Clean-machine test

Use a 64-bit **Windows 10 version 2004** (build 19041) or **Windows 11** PC. A VM or spare machine without .NET 8, and ideally without the VC++ 2015–2022 x64 runtime, is best.

1. Copy `Installer\output\CarInvoice-Setup-<version>.exe` to the test PC (no other files are required).
2. Run the installer and accept the UAC prompt. Confirm the modern wizard (Welcome → **EULA** → Install location → optional Desktop shortcut → Install).
3. Confirm it installs to `C:\Program Files\CarInvoice`, creates a Start Menu shortcut, and — if VC++ was missing — shows **Installing Microsoft Visual C++ Redistributable...** without failing if the redist returns exit code `3010` (reboot required; Setup will prompt).
4. Tick **Launch CarInvoice** on the finish page (or use the Start Menu shortcut). Create a test invoice and open an ECJ PDF to confirm OCR, templates, and SQLite work. First-run data should appear under `%LocalAppData%\CarInvoice` (database, templates, backups) and `Documents\CarInvoice` (generated invoices and ECJ documents).
5. Leave the app running and re-run the same installer (upgrade). Confirm Setup closes `CarInvoice.exe`, replaces program files, and leaves `%LocalAppData%\CarInvoice` (database, templates, backups) and `Documents\CarInvoice` untouched.
6. Uninstall from Settings → Apps or the Start Menu uninstall entry. Confirm `C:\Program Files\CarInvoice` is removed and `%LocalAppData%\CarInvoice` is still present.

## Opening the script in the Inno Setup IDE

After `Scripts\build-installer.ps1 -SkipInnoBuild` (or a full run), open `Installer\CarInvoice.iss`. Defaults assume `publish\` and `prereqs\` sit next to the script. The PowerShell script passes absolute `/DPublishDir=...`, `/DPrereqsDir=...`, `/DOutputDir=...`, and `/DAppVersion=...` when compiling from the command line.
