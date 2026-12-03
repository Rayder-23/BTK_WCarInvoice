#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes a self-contained win-x64 build of CarInvoice and compiles the Inno Setup installer.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Scripts\build-installer.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Scripts\build-installer.ps1 -Version 1.0.0
#>
[CmdletBinding()]
param(
    [string]$Version,
    [string]$Configuration = "Release",
    [switch]$SkipVCRedistDownload,
    [switch]$SkipInnoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$DesktopCsproj = Join-Path $RepoRoot "CarInvoice.Desktop\CarInvoice.Desktop.csproj"
$IssPath = Join-Path $RepoRoot "Installer\CarInvoice.iss"
$PublishDir = Join-Path $RepoRoot "Installer\publish"
$PrereqsDir = Join-Path $RepoRoot "Installer\prereqs"
$OutputDir = Join-Path $RepoRoot "Installer\output"
$VcRedistPath = Join-Path $PrereqsDir "VC_redist.x64.exe"
$VcRedistUrl = "https://aka.ms/vs/17/release/vc_redist.x64.exe"

function Write-Step {
    param([string]$Message)
    Write-Host ""
    Write-Host "==> $Message" -ForegroundColor Cyan
}

function Get-CsprojVersion {
    param([string]$Path)
    if (-not (Test-Path -LiteralPath $Path)) {
        return $null
    }
    $text = Get-Content -LiteralPath $Path -Raw
    if ($text -match '<Version>\s*([^<]+?)\s*</Version>') {
        return $Matches[1].Trim()
    }
    return $null
}

function ConvertTo-InnoPath {
    param([string]$Path)
    return ([System.IO.Path]::GetFullPath($Path)).TrimEnd('\')
}

if (-not (Test-Path -LiteralPath $DesktopCsproj)) {
    throw "CarInvoice.Desktop project not found: $DesktopCsproj"
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-CsprojVersion -Path $DesktopCsproj
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = "1.0.0"
        Write-Host "No <Version> found in CarInvoice.Desktop.csproj; defaulting to $Version."
    } else {
        Write-Host "Using version $Version from CarInvoice.Desktop.csproj."
    }
}

Write-Step "Publishing self-contained win-x64 ($Configuration, $Version)"
if (Test-Path -LiteralPath $PublishDir) {
    Remove-Item -LiteralPath $PublishDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

$publishArgs = @(
    "publish", $DesktopCsproj,
    "-c", $Configuration,
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=false",
    "-p:PublishTrimmed=false",
    "-p:Version=$Version",
    "-o", $PublishDir
)
& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

Write-Step "Verifying published files"
$required = @(
    "CarInvoice.exe",
    "onnxruntime.dll",
    "pdfium.dll",
    "e_sqlite3.dll",
    "libSkiaSharp.dll",
    "IpaDic\char.bin",
    "OcrModels\japan_PP-OCRv4_rec_mobile.onnx",
    "Templates\EcjCertificateTemplate.docx",
    "Templates\DefaultInvoiceTemplate.docx"
)
$missing = @()
foreach ($rel in $required) {
    $full = Join-Path $PublishDir $rel
    if (Test-Path -LiteralPath $full) {
        Write-Host "  OK  $rel"
    } else {
        Write-Host "  MISSING  $rel" -ForegroundColor Red
        $missing += $rel
    }
}
if ($missing.Count -gt 0) {
    throw "Publish output is missing required file(s): $($missing -join ', '). Expected under $PublishDir."
}

Write-Step "Preparing Visual C++ Redistributable (x64)"
New-Item -ItemType Directory -Path $PrereqsDir -Force | Out-Null
if (Test-Path -LiteralPath $VcRedistPath) {
    Write-Host "Using cached $VcRedistPath"
} elseif ($SkipVCRedistDownload) {
    throw "VC_redist.x64.exe was not found at $VcRedistPath and -SkipVCRedistDownload was set."
} else {
    Write-Host "Downloading $VcRedistUrl"
    $ProgressPreference = "SilentlyContinue"
    try {
        Invoke-WebRequest -Uri $VcRedistUrl -OutFile $VcRedistPath -UseBasicParsing
    } catch {
        throw "Failed to download VC_redist.x64.exe from $VcRedistUrl. $($_.Exception.Message)"
    }
}

$vcInfo = Get-Item -LiteralPath $VcRedistPath
if ($vcInfo.Length -lt 1MB) {
    throw "VC_redist.x64.exe at $VcRedistPath is only $($vcInfo.Length) bytes; download looks incomplete. Delete the file and re-run."
}
Write-Host ("VC_redist.x64.exe is {0:N1} MB." -f ($vcInfo.Length / 1MB))

if ($SkipInnoBuild) {
    Write-Host ""
    Write-Host "Skipping Inno Setup compile (-SkipInnoBuild). Publish output is at $PublishDir"
    return
}

Write-Step "Locating Inno Setup Compiler (ISCC.exe)"
$isccCandidates = @()
$cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
if ($cmd) {
    $isccCandidates += $cmd.Source
}
$isccCandidates += @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $iscc) {
    Write-Host ""
    Write-Host "ISCC.exe was not found. Install Inno Setup 6.3 or later, then re-run this script:" -ForegroundColor Yellow
    Write-Host "  winget install JRSoftware.InnoSetup"
    Write-Host ""
    Write-Host "Publish and VC++ redistributable are ready:"
    Write-Host "  $PublishDir"
    Write-Host "  $VcRedistPath"
    throw "ISCC.exe is not installed."
}
Write-Host "Using $iscc"

if (-not (Test-Path -LiteralPath $IssPath)) {
    throw "Installer script not found: $IssPath"
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

$setupName = "CarInvoice-Setup-$Version.exe"
$setupPath = Join-Path $OutputDir $setupName

Write-Step "Compiling installer $setupName"
$isccArgs = @(
    "/DAppVersion=$Version",
    "/DPublishDir=$(ConvertTo-InnoPath $PublishDir)",
    "/DPrereqsDir=$(ConvertTo-InnoPath $PrereqsDir)",
    "/DOutputDir=$(ConvertTo-InnoPath $OutputDir)",
    $IssPath
)
& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE."
}
if (-not (Test-Path -LiteralPath $setupPath)) {
    throw "ISCC.exe finished but $setupPath was not created."
}

Write-Host ""
Write-Host "Installer built successfully:" -ForegroundColor Green
Write-Host "  $setupPath"
Write-Host ("  Size: {0:N1} MB" -f ((Get-Item -LiteralPath $setupPath).Length / 1MB))
