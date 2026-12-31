# One-command game update assistant for TRTracker.
# 1. Detects the installed Traveler's Rest version (or uses -GameVersion)
# 2. Audits every binding in game-bindings.json against the live Assembly-CSharp.dll
#    and refreshes lastObservedSymbol so obfuscated renames are tracked cleanly
# 3. Synchronizes supportedGameVersion, modSuiteVersion, and installerVersion across
#    every plugin source file, CI workflow, test suite, installer, and README.md.

param(
    [string]$GameVersion = "",
    [string]$ModVersion = "",
    [string]$InstallerVersion = "",
    [string]$GameRoot = "",
    [switch]$SkipAudit
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "resolve-game-path.ps1")
if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    if (-not $SkipAudit -or [string]::IsNullOrWhiteSpace($GameVersion)) {
        $GameRoot = (Resolve-TRGamePaths -AllowMissingBepInEx).GameRoot
    }
} elseif (Test-Path -LiteralPath $GameRoot) {
    $GameRoot = (Resolve-TRGamePaths -CandidatePath $GameRoot -AllowMissingBepInEx).GameRoot
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$manifestPath = Join-Path $repoRoot "game-bindings.json"
if (-not (Test-Path -LiteralPath $manifestPath)) {
    throw "Manifest not found: $manifestPath"
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json

# 1. Auto-detect installed game version if not provided (level1 first so fresh Steam downloads work pre-launch)
if ([string]::IsNullOrWhiteSpace($GameVersion)) {
    $detected = $null
    $level1 = Join-Path $GameRoot "TravellersRest_Data\level1"
    if (Test-Path -LiteralPath $level1) {
        $raw = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($level1))
        $all = [regex]::Matches($raw, 'v?(0\.\d+\.\d+(?:\.\d+){1,2})') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -ne '0.4.4.4' } | Select-Object -Unique
        if ($all) { $detected = @($all)[-1] }
    }
    if (-not $detected) {
        $playerLog = Join-Path $env:USERPROFILE "AppData\LocalLow\Louqou\TravellersRest\Player.log"
        if (Test-Path -LiteralPath $playerLog) {
            $match = Get-Content -LiteralPath $playerLog -TotalCount 120 | Select-String 'Current game version:\s*v?(0\.\d+\.\d+(?:\.\d+){1,2})' | Select-Object -First 1
            if ($match) { $detected = $match.Matches[0].Groups[1].Value }
        }
    }
    $GameVersion = if ($detected) { $detected } else { [string]$manifest.supportedGameVersion }
}
$GameVersion = $GameVersion.Trim().TrimStart('v', 'V')

if ([string]::IsNullOrWhiteSpace($ModVersion)) {
    $ModVersion = [string]$manifest.modSuiteVersion
}
$ModVersion = $ModVersion.Trim().TrimStart('v', 'V')

if ([string]::IsNullOrWhiteSpace($InstallerVersion)) {
    $InstallerVersion = [string]$manifest.installerVersion
}
$InstallerVersion = $InstallerVersion.Trim().TrimStart('v', 'V')

Write-Host ("=== Syncing TRTracker -> Game v{0} | Mods v{1} | Installer v{2} ===" -f $GameVersion, $ModVersion, $InstallerVersion) -ForegroundColor Cyan

# 2. Update manifest version fields first, then run live assembly audit to refresh observed symbols
$manifest.supportedGameVersion = $GameVersion
$manifest.modSuiteVersion = $ModVersion
$manifest.installerVersion = $InstallerVersion
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $manifestPath -Encoding UTF8

if (-not $SkipAudit) {
    $asmPath = Join-Path $GameRoot "TravellersRest_Data\Managed\Assembly-CSharp.dll"
    & (Join-Path $PSScriptRoot "audit-obfuscation.ps1") -AssemblyPath $asmPath -ManifestPath $manifestPath -WriteObserved
    if ($LASTEXITCODE -ne 0) {
        throw "Live assembly audit reported broken bindings! Fix them in Shared/TRGameBindings.cs before releasing."
    }
}

function Update-RegexInFile {
    param(
        [string]$RelPath,
        [string]$Pattern,
        [string]$Replacement
    )
    $full = Join-Path $repoRoot $RelPath
    if (-not (Test-Path -LiteralPath $full)) { throw "File not found: $full" }
    $orig = Get-Content -LiteralPath $full -Raw
    $next = [regex]::Replace($orig, $Pattern, $Replacement)
    if ($next -ne $orig) {
        Set-Content -LiteralPath $full -Value $next -NoNewline -Encoding UTF8
        Write-Host ("  Updated: {0}" -f $RelPath) -ForegroundColor Green
    } else {
        Write-Host ("  In sync: {0}" -f $RelPath) -ForegroundColor DarkGray
    }
}

Write-Host "`n--- Synchronizing version constants across repository ---" -ForegroundColor Cyan

# Plugins
Update-RegexInFile "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs" '(\[BepInPlugin\("com\.lolaiur\.trtracker",\s*"[^"]+",\s*")[0-9]+\.[0-9]+\.[0-9]+("\)\])' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs" '(ModLog\.Init\(LogPath,\s*"TRTracker )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs" '(Logger\.LogInfo\("TRTracker )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs" '(TR TAVERN TRACKER )[0-9]+\.[0-9]+\.[0-9]+( \(F1\))' ('${1}' + $ModVersion + '${2}')

Update-RegexInFile "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs" '(\[BepInPlugin\("com\.lolaiur\.trbarrels",\s*"[^"]+",\s*")[0-9]+\.[0-9]+\.[0-9]+("\)\])' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs" '(ModLog\.Init\(LogPath,\s*"TRBarrels )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs" '(Logger\.LogInfo\("TRBarrels )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs" '(TR AGING TRACKER )[0-9]+\.[0-9]+\.[0-9]+( \(F2\))' ('${1}' + $ModVersion + '${2}')

Update-RegexInFile "Plugins\TRBarPlugin\TRBarPlugin.cs" '(\[BepInPlugin\("com\.lolaiur\.trbar",\s*"[^"]+",\s*")[0-9]+\.[0-9]+\.[0-9]+("\)\])' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarPlugin\TRBarPlugin.cs" '(ModLog\.Init\(LogPath,\s*"TRBar )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarPlugin\TRBarPlugin.cs" '(Logger\.LogInfo\("TRBar )[0-9]+\.[0-9]+\.[0-9]+("\))' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRBarPlugin\TRBarPlugin.cs" '(TR BAR TRACKER )[0-9]+\.[0-9]+\.[0-9]+( \(F3\))' ('${1}' + $ModVersion + '${2}')

Update-RegexInFile "Plugins\TRStatsPlugin\TRStatsPlugin.cs" '(public const string PLUGIN_VERSION = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs" '(public const string PLUGIN_VERSION = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $ModVersion + '${2}')

# Installer & Build Script
Update-RegexInFile "Installer\InstallerVersion.cs" '(public const string InstallerAppVersion = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $InstallerVersion + '${2}')
Update-RegexInFile "Installer\InstallerVersion.cs" '(public const string Current = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile "Installer\InstallerVersion.cs" '(public const string SupportedGameVersion = ")[0-9]+(?:\.[0-9]+)+(")' ('${1}' + $GameVersion + '${2}')
Update-RegexInFile "scripts\build-installer.ps1" '(\[string\]\$InstallerVersion = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $InstallerVersion + '${2}')
Update-RegexInFile "scripts\build-installer.ps1" '(\[string\]\$GameVersion = ")[0-9]+(?:\.[0-9]+)+(")' ('${1}' + $GameVersion + '${2}')

# Tests, CI & Docs
Update-RegexInFile "tests.ps1" '(\$ExpectedVersion = ")[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $ModVersion + '${2}')
$escMod = $ModVersion.Replace('.', '\.')
Update-RegexInFile ".github\workflows\validate.yml" '(BepInPlugin\.\*)[0-9]+\\\.[0-9]+\\\.[0-9]+' ('${1}' + $escMod)
Update-RegexInFile ".github\workflows\validate.yml" '(PLUGIN_VERSION = ")[0-9]+\\\.[0-9]+\\\.[0-9]+(")' ('${1}' + $escMod + '${2}')
Update-RegexInFile ".github\workflows\validate.yml" '(v)[0-9]+\.[0-9]+\.[0-9]+(")' ('${1}' + $ModVersion + '${2}')
Update-RegexInFile ".github\workflows\release-installer.yml" '(for Traveler''{1,2}s Rest v)[0-9]+(?:\.[0-9]+)+' ('${1}' + $GameVersion)
Update-RegexInFile "README.md" '(## Supported game version: )[0-9]+(?:\.[0-9]+)+' ('${1}' + $GameVersion)
Update-RegexInFile "README.md" '(installer-v)[0-9]+\.[0-9]+\.[0-9]+' ('${1}' + $InstallerVersion)
if (Test-Path -LiteralPath (Join-Path $repoRoot "docs\nexus-description.bbcode")) {
    Update-RegexInFile "docs\nexus-description.bbcode" '(\[b\]Supported Game Version:\[/b\] )[0-9]+(?:\.[0-9]+)+' ('${1}' + $GameVersion)
    Update-RegexInFile "docs\nexus-description.bbcode" '(\[b\]Mod Version:\[/b\] )[0-9]+\.[0-9]+\.[0-9]+' ('${1}' + $ModVersion)
    Update-RegexInFile "docs\nexus-description.bbcode" '(TRTracker-Nexus-v)[0-9]+\.[0-9]+\.[0-9]+(\.zip)' ('${1}' + $ModVersion + '${2}')
}

Write-Host "`nSync complete! Next step: run .\tests.ps1 to compile, verify, and deploy." -ForegroundColor Green
