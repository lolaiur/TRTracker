# Power-Install Script for ALL TR Mods
# Compiles TRTracker, TRBarrels, TRBar, TRStats, and TRAutoloader, syncs to build/, and deploys to BepInEx/plugins

$ErrorActionPreference = "Stop"

# Setup Logging
$LogDir = Join-Path $PSScriptRoot "logs"
if (-Not (Test-Path $LogDir)) { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null }
$LogFile = Join-Path $LogDir "build_all_v2.log"
Start-Transcript -Path $LogFile -Force

try {
    # 1. Path Setup
    $GenericGamePath = "C:\Games\Steam\steamapps\common\Travellers Rest"
    Write-Host "Searching for Managed folder in: $GenericGamePath" -ForegroundColor Cyan

    $Assembly = Get-ChildItem -Path $GenericGamePath -Filter "Assembly-CSharp.dll" -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $Assembly) {
        throw "Could not find Assembly-CSharp.dll in $GenericGamePath"
    }
    $ManagedPath = $Assembly.DirectoryName
    Write-Host "Found Managed Path: $ManagedPath" -ForegroundColor Green

    $BepInExPath = [System.IO.Path]::GetFullPath((Join-Path $ManagedPath "..\..\BepInEx"))
    if (-not (Test-Path $BepInExPath)) {
        $BepInExPath = Join-Path $GenericGamePath "BepInEx"
    }
    if (-not (Test-Path $BepInExPath)) {
        $BepInExPath = Join-Path $GenericGamePath "Windows\BepInEx"
    }

    $PluginsPath = Join-Path $BepInExPath "plugins"
    Write-Host "BepInEx Path: $BepInExPath" -ForegroundColor Cyan
    Write-Host "Plugins Path: $PluginsPath" -ForegroundColor Cyan

    if (-Not (Test-Path $BepInExPath)) {
        throw "BepInEx not found! Please check path."
    }
    if (-Not (Test-Path $PluginsPath)) {
        New-Item -ItemType Directory -Force -Path $PluginsPath | Out-Null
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
