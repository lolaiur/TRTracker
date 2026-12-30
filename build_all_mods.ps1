# Power-Install Script for ALL TR Mods
# Compiles TRTracker, TRBarrels, TRBar, TRStats, and TRAutoloader, syncs to build/, and deploys to BepInEx/plugins

$ErrorActionPreference = "Stop"

# Setup Logging
$LogDir = Join-Path $PSScriptRoot "logs"
if (-Not (Test-Path $LogDir)) { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null }
$LogFile = Join-Path $LogDir "build_all_v2.log"
Start-Transcript -Path $LogFile -Force

try {
    # 1. Path Setup (auto-detects Steam / Traveler's Rest across drives, or uses $env:TR_GAME_PATH)
    . (Join-Path $PSScriptRoot "scripts\resolve-game-path.ps1")
    $GamePaths = Resolve-TRGamePaths
    $ManagedPath = $GamePaths.ManagedPath
    $BepInExPath = $GamePaths.BepInExPath
    $PluginsPath = $GamePaths.PluginsPath
    Write-Host "Found Managed Path: $ManagedPath" -ForegroundColor Green
    Write-Host "BepInEx Path: $BepInExPath" -ForegroundColor Cyan
    Write-Host "Plugins Path: $PluginsPath" -ForegroundColor Cyan

    if (-Not (Test-Path $PluginsPath)) {
        New-Item -ItemType Directory -Force -Path $PluginsPath | Out-Null
    }

    # Back up existing deployed TR*.dll before overwriting (deduplicated against latest backup)
    $ModDllNames = @("TRTracker.dll", "TRBarrels.dll", "TRBar.dll", "TRStats.dll", "TRAutoloader.dll")
    $ExistingInstalled = @($ModDllNames | Where-Object { Test-Path -LiteralPath (Join-Path $PluginsPath $_) })
    if ($ExistingInstalled.Count -gt 0) {
        $BackupsRoot = Join-Path $BepInExPath "TRModBackups"
        $NeedsBackup = $true
        if (Test-Path -LiteralPath $BackupsRoot) {
            $LatestBackup = Get-ChildItem -LiteralPath $BackupsRoot -Directory -ErrorAction SilentlyContinue |
                Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
            if ($LatestBackup) {
                $AllSame = $true
                foreach ($dn in $ExistingInstalled) {
                    $bFile = Join-Path $LatestBackup.FullName $dn
                    if (-not (Test-Path -LiteralPath $bFile)) { $AllSame = $false; break }
                    $h1 = (Get-FileHash -LiteralPath (Join-Path $PluginsPath $dn) -Algorithm SHA256).Hash
                    $h2 = (Get-FileHash -LiteralPath $bFile -Algorithm SHA256).Hash
                    if ($h1 -ne $h2) { $AllSame = $false; break }
                }
                if ($AllSame) { $NeedsBackup = $false }
            }
        }
        if ($NeedsBackup) {
            $Stamp = Get-Date -Format "yyyyMMdd-HHmmss"
            $BackupDir = Join-Path $BackupsRoot "pre-build-$Stamp"
            New-Item -ItemType Directory -Force -Path $BackupDir | Out-Null
            foreach ($dn in $ExistingInstalled) {
                Copy-Item -LiteralPath (Join-Path $PluginsPath $dn) -Destination (Join-Path $BackupDir $dn) -Force
            }
            Write-Host "Backed up existing deployed plugins to: $BackupDir" -ForegroundColor Cyan
        }
    }

    # Find CSC
    $CSC = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-Not (Test-Path $CSC)) {
        throw "C# Compiler (csc.exe) not found."
    }

    # References
    $RefList = @(
        "Assembly-CSharp.dll", "UnityEngine.dll", "UnityEngine.CoreModule.dll",
        "netstandard.dll", "Unity.TextMeshPro.dll", "UnityEngine.UI.dll",
        "UnityEngine.IMGUIModule.dll", "UnityEngine.TextRenderingModule.dll",
        "UnityEngine.InputLegacyModule.dll", "UnityEngine.UIModule.dll",
        "UnityEngine.TilemapModule.dll", "UnityEngine.GridModule.dll",
        "UnityEngine.Physics2DModule.dll", "Sirenix.OdinInspector.Attributes.dll",
        "Sirenix.Serialization.dll", "Sirenix.Utilities.dll", "Sirenix.Serialization.Config.dll",
        "PhotonUnityNetworking.dll", "PhotonRealtime.dll"
    )

    $BepRef = Join-Path $BepInExPath "core\BepInEx.dll"
    $HarRef = Join-Path $BepInExPath "core\0Harmony.dll"

    $RefArgs = @("/nologo", "/optimize+", "/t:library", "/r:$BepRef", "/r:$HarRef")
    foreach ($r in $RefList) {
        $p = Join-Path $ManagedPath $r
        if (Test-Path $p) {
            $RefArgs += "/r:$p"
        }
        else {
            Write-Host "Missing Ref: $r (at $p)" -ForegroundColor Magenta
        }
    }

    $LocalDllDir = Join-Path $PSScriptRoot "dll"
    $BuildDllDir = Join-Path $PSScriptRoot "build"
    if (-Not (Test-Path $LocalDllDir)) { New-Item -ItemType Directory -Force -Path $LocalDllDir | Out-Null }
    if (-Not (Test-Path $BuildDllDir)) { New-Item -ItemType Directory -Force -Path $BuildDllDir | Out-Null }

    $Failures = 0

    function Compile-Mod([string[]]$SourceFiles, [string]$DllName) {
        Write-Host "Compiling $DllName..." -ForegroundColor Yellow

        $OutDLL = Join-Path $LocalDllDir $DllName
        if (Test-Path $OutDLL) { Remove-Item $OutDLL -Force }

        $ArgsList = @() + $RefArgs + @("/out:$OutDLL")
        foreach ($src in $SourceFiles) {
            $ArgsList += (Join-Path $PSScriptRoot $src)
        }

        & $CSC @ArgsList
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $OutDLL)) {
            Write-Error "FAILED: $DllName compiler exited with code $LASTEXITCODE" -ErrorAction Continue
            $script:Failures++
            return
        }

        Copy-Item $OutDLL (Join-Path $BuildDllDir $DllName) -Force
        Copy-Item $OutDLL (Join-Path $PluginsPath $DllName) -Force
        $size = (Get-Item $OutDLL).Length
        Write-Host "SUCCESS: $DllName ($size bytes) built, synced to build/, and deployed." -ForegroundColor Green
    }

    Compile-Mod @("Plugins\TRTrackerPlugin\TRTrackerPlugin.cs", "Shared\TRWindowKit.cs", "Shared\TRGameBindings.cs") "TRTracker.dll"
    Compile-Mod @("Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs", "Shared\TRWindowKit.cs", "Shared\TRGameBindings.cs") "TRBarrels.dll"
    Compile-Mod @("Plugins\TRBarPlugin\TRBarPlugin.cs", "Shared\TRWindowKit.cs", "Shared\TRGameBindings.cs") "TRBar.dll"
    Compile-Mod @("Plugins\TRStatsPlugin\TRStatsPlugin.cs", "Plugins\TRStatsPlugin\Patches.cs", "Shared\TRWindowKit.cs", "Shared\TRGameBindings.cs") "TRStats.dll"
    Compile-Mod @("Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs", "Shared\TRWindowKit.cs", "Shared\TRGameBindings.cs") "TRAutoloader.dll"

    if ($Failures -gt 0) {
        throw "$Failures plugin(s) failed to compile."
    }

    Write-Host "All 5 plugins compiled, synced to build/, and deployed successfully." -ForegroundColor Green
}
finally {
    Stop-Transcript
}
