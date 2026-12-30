param(
    [string]$InstallerVersion = "1.0.2",
    [string]$Version = "",
    [string]$GameVersion = "0.7.7.10.0",
    [string]$OutputPath = "dist\TRTracker-Installer.exe"
)

$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$buildDir = Join-Path $repoRoot "build"
$installerDir = Join-Path $repoRoot "Installer"

# 1. Resolve version from Plugins/TRTrackerPlugin/TRTrackerPlugin.cs if not supplied
if ([string]::IsNullOrWhiteSpace($Version)) {
    $verFile = Join-Path $repoRoot "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs"
    $content = Get-Content $verFile -Raw
    if ($content -match '\[BepInPlugin\([^,]+,\s*[^,]+,\s*"([0-9]+\.[0-9]+\.[0-9]+)"\)\]') {
        $Version = $Matches[1]
    } else {
        throw "Could not determine mod version from $verFile"
    }
}
$Version = $Version.TrimStart('v', 'V')
$InstallerVersion = $InstallerVersion.TrimStart('v', 'V')

# 2. Verify all 5 plugin DLLs exist in build/
$dllNames = @(
    "TRTracker.dll",
    "TRBarrels.dll",
    "TRBar.dll",
    "TRStats.dll",
    "TRAutoloader.dll"
)
foreach ($dll in $dllNames) {
    $dllPath = Join-Path $buildDir $dll
    if (-not (Test-Path $dllPath)) {
        throw "Required plugin DLL missing: $dllPath"
    }
}

# 3. Keep Installer/InstallerVersion.cs synchronized
$versionCsPath = Join-Path $installerDir "InstallerVersion.cs"
$expectedVersionCs = @"
namespace TRTrackerInstaller
{
    /// <summary>
    /// Version constants synchronized automatically by scripts/build-installer.ps1.
    /// </summary>
    internal static class InstallerVersion
    {
        public const string InstallerAppVersion = "$InstallerVersion";
        public const string Current = "$Version";
        public const string SupportedGameVersion = "$GameVersion";
    }
}
"@
$existingVersionCs = if (Test-Path $versionCsPath) { Get-Content $versionCsPath -Raw } else { "" }
if ($existingVersionCs.Trim() -ne $expectedVersionCs.Trim()) {
    Set-Content -Path $versionCsPath -Value $expectedVersionCs -Encoding UTF8
}

# 4. Prepare output directory
$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutputPath)) { $OutputPath } else { Join-Path $repoRoot $OutputPath }
$outDir = Split-Path -Parent $resolvedOut
if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

# 5. Generate 32x32 8-bit pixel-art foaming tavern mug .ico (PNG-in-ICO format)
Add-Type -AssemblyName System.Drawing
$iconPath = Join-Path $outDir "tavern_icon.ico"

$mugSprite = @(
    "....ww..www.....",
    "...wwwwwwwww....",
    "..wwcwwwwwwcw...",
    "..kgggggggggk...",
    "..kgygaaaagdkkk.",
    "..kgygaaaagdk.k.",
    "..kgygbbbbgdk.k.",
    "..kgygaaaagdk.k.",
    "..kgygaaaagdk.k.",
    "..kgygaaaagdk.k.",
    "..kgggggggggkkk.",
    "..kgygbbbbgdk...",
    "..kgygbbbbgdk...",
    "..kgggggggggk...",
    "...kkkkkkkkk....",
    "................"
)

$palette = @{
    'k' = [System.Drawing.Color]::FromArgb(255, 18, 11, 7)
    'w' = [System.Drawing.Color]::FromArgb(255, 248, 244, 232)
    'c' = [System.Drawing.Color]::FromArgb(255, 220, 206, 178)
    'y' = [System.Drawing.Color]::FromArgb(255, 255, 224, 96)
    'g' = [System.Drawing.Color]::FromArgb(255, 218, 158, 44)
    'a' = [System.Drawing.Color]::FromArgb(255, 176, 108, 26)
    'b' = [System.Drawing.Color]::FromArgb(255, 94, 54, 24)
    'd' = [System.Drawing.Color]::FromArgb(255, 62, 34, 15)
}

$bmp = New-Object System.Drawing.Bitmap(32, 32, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
try {
    for ($r = 0; $r -lt 16; $r++) {
        $line = $mugSprite[$r]
        for ($c = 0; $c -lt 16; $c++) {
            $ch = [string]$line[$c]
            if ($palette.ContainsKey($ch)) {
                $col = $palette[$ch]
                $bmp.SetPixel($c * 2,     $r * 2,     $col)
                $bmp.SetPixel($c * 2 + 1, $r * 2,     $col)
                $bmp.SetPixel($c * 2,     $r * 2 + 1, $col)
                $bmp.SetPixel($c * 2 + 1, $r * 2 + 1, $col)
            }
        }
    }

    $pngStream = New-Object System.IO.MemoryStream
    $bmp.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBytes = $pngStream.ToArray()
    $pngStream.Dispose()

    $icoStream = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($icoStream)
    # ICONDIR header (6 bytes)
    $bw.Write([UInt16]0)         # reserved
    $bw.Write([UInt16]1)         # type = 1 (icon)
    $bw.Write([UInt16]1)         # image count = 1
    # ICONDIRENTRY (16 bytes)
    $bw.Write([Byte]32)          # width
    $bw.Write([Byte]32)          # height
    $bw.Write([Byte]0)           # color count
    $bw.Write([Byte]0)           # reserved
    $bw.Write([UInt16]1)         # planes
    $bw.Write([UInt16]32)        # bit count
    $bw.Write([UInt32]$pngBytes.Length) # bytes in res
    $bw.Write([UInt32]22)        # image offset (6 + 16)
    $bw.Write($pngBytes)
    $bw.Flush()
    [System.IO.File]::WriteAllBytes($iconPath, $icoStream.ToArray())
    $bw.Dispose()
    $icoStream.Dispose()
} finally {
    $bmp.Dispose()
}

# 6. Locate .NET Framework 4.x C# compiler
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    $csc = "C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"
}
if (-not (Test-Path $csc)) {
    throw "Could not locate .NET Framework 4.x csc.exe"
}

$sources = @(
    (Join-Path $installerDir "InstallerVersion.cs"),
    (Join-Path $installerDir "ChiptuneSynth.cs"),
    (Join-Path $installerDir "PixelAssets.cs"),
    (Join-Path $installerDir "GameScanner.cs"),
    (Join-Path $installerDir "ReleaseManager.cs"),
    (Join-Path $installerDir "TavernInstallerForm.cs"),
    (Join-Path $installerDir "Program.cs")
)

$cscArgs = @(
    "/nologo",
    "/optimize+",
    "/platform:anycpu",
    "/target:winexe",
    "/win32icon:$iconPath",
    "/out:$resolvedOut",
    "/reference:System.dll",
    "/reference:System.Core.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Net.Http.dll",
    "/reference:System.IO.Compression.dll",
    "/reference:System.IO.Compression.FileSystem.dll",
    "/reference:System.Web.Extensions.dll"
)

foreach ($dll in $dllNames) {
    $dllPath = Join-Path $buildDir $dll
    $cscArgs += "/resource:$dllPath,$dll"
}
$cscArgs += $sources

Write-Host "Building TRTracker 8-Bit Installer v$InstallerVersion (bundled mods v$Version)..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

if (Test-Path $iconPath) {
    Remove-Item $iconPath -Force -ErrorAction SilentlyContinue
}

$fi = Get-Item $resolvedOut
$hash = (Get-FileHash $resolvedOut -Algorithm SHA256).Hash
Write-Host ("Built: {0} ({1:N1} KB)" -f $resolvedOut, ($fi.Length / 1024.0))
Write-Host ("SHA256: {0}" -f $hash)
