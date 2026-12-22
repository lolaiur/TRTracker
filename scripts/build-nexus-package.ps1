# Builds local Nexus Mods upload packages into dist\nexus\ without altering
# any plugin code, GitHub release ZIPs, or CI workflows.
#
# Outputs:
#   dist\nexus\TRTracker-Nexus-v<ModVersion>.zip        (Main File: Vortex-ready BepInEx/plugins/*.dll)
#   dist\nexus\TRTracker-Installer-v<InstVersion>.zip   (Optional/Misc File: zipped 8-bit .exe installer)

param(
    [string]$OutputDir = "dist\nexus",
    [switch]$IncludeIndividualMods
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$manifestPath = Join-Path $repoRoot "game-bindings.json"
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "game-bindings.json not found at $manifestPath"
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$modVersion = [string]$manifest.modSuiteVersion
$instVersion = [string]$manifest.installerVersion
$gameVersion = [string]$manifest.supportedGameVersion
$bepVersion = [string]$manifest.bepInExVersion

$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }
if (-not (Test-Path -LiteralPath $resolvedOut)) {
    New-Item -ItemType Directory -Path $resolvedOut -Force | Out-Null
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$buildDir = Join-Path $repoRoot "build"
$dllNames = @(
    "TRTracker.dll",
    "TRBarrels.dll",
    "TRBar.dll",
    "TRStats.dll",
    "TRAutoloader.dll"
)
foreach ($dll in $dllNames) {
    $p = Join-Path $buildDir $dll
    if (-not (Test-Path -LiteralPath $p)) {
        throw "Missing built DLL: $p"
    }
}

function New-CleanZip {
    param(
        [string]$ZipPath,
        [hashtable]$EntryMap
    )
    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }
    $fs = [System.IO.File]::Open($ZipPath, [System.IO.FileMode]::Create)
    try {
        $zip = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            foreach ($entryName in ($EntryMap.Keys | Sort-Object)) {
                $srcPath = $EntryMap[$entryName]
                # Use forward slashes inside ZIP entries for universal Vortex / cross-platform compatibility
                $normName = $entryName.Replace('\', '/')
                $entry = $zip.CreateEntry($normName, [System.IO.Compression.CompressionLevel]::Optimal)
                $inStream = [System.IO.File]::OpenRead($srcPath)
                try {
                    $outStream = $entry.Open()
                    try {
                        $inStream.CopyTo($outStream)
                    } finally {
                        $outStream.Dispose()
                    }
                } finally {
                    $inStream.Dispose()
                }
            }
        } finally {
            $zip.Dispose()
        }
    } finally {
        $fs.Dispose()
    }
}

# 1. Main Vortex-ready Nexus ZIP: BepInEx/plugins/*.dll
$mainZipPath = Join-Path $resolvedOut ("TRTracker-Nexus-v{0}.zip" -f $modVersion)
$mainMap = @{}
foreach ($dll in $dllNames) {
    $mainMap["BepInEx/plugins/$dll"] = Join-Path $buildDir $dll
}
New-CleanZip -ZipPath $mainZipPath -EntryMap $mainMap

# 2. Optional/Misc Nexus ZIP wrapping the standalone 8-bit installer .exe
$tempExePath = Join-Path $resolvedOut ("TRTracker-Installer-v{0}.exe" -f $instVersion)
& (Join-Path $PSScriptRoot "build-installer.ps1") `
    -InstallerVersion $instVersion `
    -Version $modVersion `
    -GameVersion $gameVersion `
    -OutputPath $tempExePath | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw "build-installer.ps1 failed"
}

$readmeTmp = Join-Path $resolvedOut "README-Installer.txt"
$readmeText = @"
TRTracker 8-Bit Chiptune Installer v$instVersion
================================================
Bundled Mod Suite : v$modVersion (for Traveler's Rest v$gameVersion)
BepInEx Required  : $bepVersion x64 (auto-installed if missing)
Source Repository : https://github.com/lolaiur/TRTracker

How to Use:
1. Extract TRTracker-Installer-v$instVersion.exe anywhere and double-click to run.
2. It auto-detects your Steam / Traveler's Rest folder, game version, BepInEx x64,
   and installed TR*.dll versions.
3. Click GET BEPINEX if BepInEx x64 is missing, then click INSTALL / UPDATE.
   (Automatic timestamped backups are saved to BepInEx\TRModBackups\.)
4. Press M or click the speaker icon in the top-right to mute/unmute chiptune music.

Prefer manual/Vortex installation without running an .exe?
Download the Main File (TRTracker-Nexus-v$modVersion.zip) instead.
"@
Set-Content -LiteralPath $readmeTmp -Value $readmeText -Encoding UTF8

$instZipPath = Join-Path $resolvedOut ("TRTracker-Installer-v{0}.zip" -f $instVersion)
$instMap = @{
    ("TRTracker-Installer-v{0}.exe" -f $instVersion) = $tempExePath
    "README-Installer.txt" = $readmeTmp
}
New-CleanZip -ZipPath $instZipPath -EntryMap $instMap

# Clean up intermediate loose files inside dist\nexus\ so only clean uploadable ZIPs remain
Remove-Item -LiteralPath $tempExePath -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $readmeTmp -Force -ErrorAction SilentlyContinue

# 3. Optional per-mod individual Vortex ZIPs
$extraZips = @()
if ($IncludeIndividualMods) {
    foreach ($dll in $dllNames) {
        $base = [System.IO.Path]::GetFileNameWithoutExtension($dll)
        $indZip = Join-Path $resolvedOut ("{0}-Nexus-v{1}.zip" -f $base, $modVersion)
        New-CleanZip -ZipPath $indZip -EntryMap @{ "BepInEx/plugins/$dll" = (Join-Path $buildDir $dll) }
        $extraZips += $indZip
    }
}

Write-Host "`n=== Nexus Mods Upload Packages Ready ===" -ForegroundColor Cyan
foreach ($z in (@($mainZipPath, $instZipPath) + $extraZips)) {
    $fi = Get-Item -LiteralPath $z
    $sha = (Get-FileHash -LiteralPath $z -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ("`nFile   : {0} ({1:N1} KB)" -f $fi.FullName, ($fi.Length / 1024.0)) -ForegroundColor Green
    Write-Host ("SHA256 : {0}" -f $sha) -ForegroundColor DarkGray
    $arch = [System.IO.Compression.ZipFile]::OpenRead($z)
    try {
        foreach ($e in $arch.Entries) {
            Write-Host ("  - {0} ({1:N1} KB)" -f $e.FullName, ($e.Length / 1024.0))
        }
    } finally {
        $arch.Dispose()
    }
}
