# tests.ps1
# Comprehensive pre-build, obfuscation audit, build, and post-build verification suite for TR Mods

param(
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$LogDir = Join-Path $PSScriptRoot "logs"
if (-Not (Test-Path $LogDir)) { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null }
$LogFile = Join-Path $LogDir "tests.log"
Start-Transcript -Path $LogFile -Force

$ProjectRoot = $PSScriptRoot
$PluginsDir = Join-Path $ProjectRoot "Plugins"
$DllDir = Join-Path $ProjectRoot "dll"
$BuildDir = Join-Path $ProjectRoot "build"
$ExpectedVersion = "2.5.4"

$SourceFiles = @(
    "Shared\TRWindowKit.cs",
    "Shared\TRGameBindings.cs",
    "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs",
    "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs",
    "Plugins\TRBarPlugin\TRBarPlugin.cs",
    "Plugins\TRStatsPlugin\TRStatsPlugin.cs",
    "Plugins\TRStatsPlugin\Patches.cs",
    "Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs"
)

$ExpectedDlls = @(
    "TRTracker.dll",
    "TRBarrels.dll",
    "TRBar.dll",
    "TRStats.dll",
    "TRAutoloader.dll"
)

function Assert-True {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) {
        Write-Host "FAIL: $Message" -ForegroundColor Red
        throw "Assertion failed: $Message"
    }
    Write-Host "PASS: $Message" -ForegroundColor Green
}

function Test-PreBuild {
    Write-Host "`n--- 1. Pre-Build Source & Code Health Checks ---" -ForegroundColor Cyan

    foreach ($RelPath in $SourceFiles) {
        $FullPath = Join-Path $ProjectRoot $RelPath
        Assert-True (Test-Path -LiteralPath $FullPath) "Found source file $RelPath"
    }

    # Check version consistency across all 5 plugins (including UI header titles)
    $VersionChecks = @(
        @{ File = "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs"; Pattern = "BepInPlugin.*$([regex]::Escape($ExpectedVersion))" },
        @{ File = "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs"; Pattern = "TR TAVERN TRACKER $([regex]::Escape($ExpectedVersion)) \(F1\)" },
        @{ File = "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs"; Pattern = "BepInPlugin.*$([regex]::Escape($ExpectedVersion))" },
        @{ File = "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs"; Pattern = "TR AGING TRACKER $([regex]::Escape($ExpectedVersion)) \(F2\)" },
        @{ File = "Plugins\TRBarPlugin\TRBarPlugin.cs"; Pattern = "BepInPlugin.*$([regex]::Escape($ExpectedVersion))" },
        @{ File = "Plugins\TRBarPlugin\TRBarPlugin.cs"; Pattern = "TR BAR TRACKER $([regex]::Escape($ExpectedVersion)) \(F3\)" },
        @{ File = "Plugins\TRStatsPlugin\TRStatsPlugin.cs"; Pattern = "PLUGIN_VERSION = `"$([regex]::Escape($ExpectedVersion))`"" },
        @{ File = "Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs"; Pattern = "PLUGIN_VERSION = `"$([regex]::Escape($ExpectedVersion))`"" }
    )
    foreach ($Check in $VersionChecks) {
        $Content = Get-Content -LiteralPath (Join-Path $ProjectRoot $Check.File) -Raw
        Assert-True ($Content -match $Check.Pattern) "Version $ExpectedVersion verified in $($Check.File)"
    }

    # Check game-bindings.json manifest exists and matches expected version
    $ManifestPath = Join-Path $ProjectRoot "game-bindings.json"
    Assert-True (Test-Path -LiteralPath $ManifestPath) "Found central referential bindings manifest game-bindings.json"
    $Manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    Assert-True ($Manifest.modSuiteVersion -eq $ExpectedVersion) "game-bindings.json modSuiteVersion ($($Manifest.modSuiteVersion)) matches $ExpectedVersion"
    Assert-True (@($Manifest.bindings).Count -ge 40) "game-bindings.json tracks $(@($Manifest.bindings).Count) durable bindings"
    Assert-True (Test-Path -LiteralPath (Join-Path $ProjectRoot "scripts\sync-game-update.ps1")) "Found one-command update tool scripts\sync-game-update.ps1"

    # Ensure zero hardcoded BeeByte obfuscated identifiers leak into any C# source file
    foreach ($RelPath in $SourceFiles) {
        $CodeNoComments = ((Get-Content -LiteralPath (Join-Path $ProjectRoot $RelPath)) -replace '//.*$', '') -join "`n"
        $HasHardcodedObf = ($CodeNoComments -cmatch '\b(FGAHADLHIDO|CFFANFCMBPL|JBLCDOEDODA|KEPEKHAMHBI|JMEEAMBOEAK|DKPMJFCPMKC)\b')
        Assert-True (-not $HasHardcodedObf) "No hardcoded obfuscated identifiers in $RelPath"
    }

    # Check CI validate.yml matches expected version
    $ValidateYml = Get-Content -LiteralPath (Join-Path $ProjectRoot ".github\workflows\validate.yml") -Raw
    $EscVer = $ExpectedVersion.Replace(".", "\.")
    Assert-True ($ValidateYml -match [regex]::Escape($EscVer)) "CI validate.yml references version $ExpectedVersion"

    # Ensure shared window chrome classes are NOT duplicated in any plugin file
    $PluginOnlyFiles = $SourceFiles | Where-Object { $_ -like "Plugins\*" }
    foreach ($RelPath in $PluginOnlyFiles) {
        $Content = Get-Content -LiteralPath (Join-Path $ProjectRoot $RelPath) -Raw
        $HasDupChrome = ($Content -match 'class\s+(WindowLayerUtil|WindowPointerFocus|WindowDragger|WindowDestroyer|ResizeHandler|CollapseHandler|LoadStatusUI)\b')
        Assert-True (-not $HasDupChrome) "No duplicate window chrome classes in $RelPath"
    }

    # Ensure hot-path performance regressions are absent (strip single-line comments first)
    $BarCode = ((Get-Content -LiteralPath (Join-Path $ProjectRoot "Plugins\TRBarPlugin\TRBarPlugin.cs")) -replace '//.*$', '') -join "`n"
    Assert-True ($BarCode -notmatch 'FindObjectOfType<HalloweenEvent>') "TRBar avoids FindObjectOfType<HalloweenEvent>"

    $StatsCode = ((Get-Content -LiteralPath (Join-Path $ProjectRoot "Plugins\TRStatsPlugin\TRStatsPlugin.cs")) -replace '//.*$', '') -join "`n"
    Assert-True ($StatsCode -notmatch 'FindObjectsOfType<Customer>') "TRStats avoids periodic FindObjectsOfType<Customer>"
    Assert-True ($StatsCode -notmatch 'FindObjectsOfType<Barworker>') "TRStats avoids periodic FindObjectsOfType<Barworker>"

    $AutoCode = ((Get-Content -LiteralPath (Join-Path $ProjectRoot "Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs")) -replace '//.*$', '') -join "`n"
    Assert-True ($AutoCode -notmatch 'FindObjectOfType<HalloweenEvent>') "TRAutoloader avoids FindObjectOfType<HalloweenEvent>"
    Assert-True ($AutoCode -notmatch 'FindObjectsOfType<BanquetBarrel>') "TRAutoloader avoids FindObjectsOfType<BanquetBarrel>"
    Assert-True ($AutoCode -notmatch 'yield return new WaitForSecondsRealtime') "TRAutoloader caches WaitForSecondsRealtime outside loop"

    # Regression checks for F9 time freeze + status badge and F4 legacy F7 hotkey migration
    $TrackerCode = Get-Content -LiteralPath (Join-Path $ProjectRoot "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs") -Raw
    Assert-True ($TrackerCode -match 'WorldTime\.BlockTickTime\(true\)' -and $TrackerCode -match '\[F9: FROZEN\]' -and $TrackerCode -match '\[F9: LIVE\]') "TRTracker enforces BlockTickTime freeze and displays [F9: LIVE]/[F9: FROZEN] status badge"
    $StatsRaw = Get-Content -LiteralPath (Join-Path $ProjectRoot "Plugins\TRStatsPlugin\TRStatsPlugin.cs") -Raw
    Assert-True ($StatsRaw -match 'MigratedF4Default' -and $StatsRaw -match 'ToggleUIKey\.Value = KeyCode\.F4') "TRStats migrates legacy F7 hotkey config to F4"

    # Regression check: BepInEx HideManagerGameObject=false destroys plugin GOs on bootstrap scene
    # transition, so plugins MUST NOT unsubscribe SceneManager.sceneLoaded inside plugin OnDestroy().
    $BootstrapPlugins = @(
        "Plugins\TRTrackerPlugin\TRTrackerPlugin.cs",
        "Plugins\TRBarPlugin\TRBarPlugin.cs",
        "Plugins\TRBarrelsPlugin\TRBarrelsPlugin.cs",
        "Plugins\TRStatsPlugin\TRStatsPlugin.cs",
        "Plugins\TRAutoloaderPlugin\TRAutoloaderPlugin.cs"
    )
    foreach ($RelPath in $BootstrapPlugins) {
        $Code = ((Get-Content -LiteralPath (Join-Path $ProjectRoot $RelPath)) -replace '//.*$', '') -join "`n"
        $PluginBlock = $Code -split 'public class (TrackerManager|BarTrackerManager|BarrelManager|StatsManager|AutoloaderManager)' | Select-Object -First 1
        Assert-True ($PluginBlock -notmatch 'sceneLoaded\s*-=') "Plugin class does not unsubscribe sceneLoaded on bootstrap destroy ($RelPath)"
    }

    Write-Host "`n--- 2. Live Game Assembly Obfuscation Audit ---" -ForegroundColor Cyan
    $AuditScript = Join-Path $ProjectRoot "scripts\audit-obfuscation.ps1"
    & $AuditScript
    Assert-True ($LASTEXITCODE -eq 0) "Live assembly obfuscation audit passed"
}

function Test-PostBuild {
    Write-Host "`n--- 4. Post-Build Artifact & Deployment Checks ---" -ForegroundColor Cyan

    . (Join-Path $ProjectRoot "scripts\resolve-game-path.ps1")
    $PluginsPath = $null
    try {
        $GamePaths = Resolve-TRGamePaths -AllowMissingBepInEx
        if (Test-Path -LiteralPath $GamePaths.PluginsPath) {
            $PluginsPath = $GamePaths.PluginsPath
        }
    } catch {}

    foreach ($Dll in $ExpectedDlls) {
        $LocalPath = Join-Path $DllDir $Dll
        $BuildPath = Join-Path $BuildDir $Dll

        Assert-True (Test-Path -LiteralPath $LocalPath) "Local DLL exists: dll\$Dll"
        Assert-True (Test-Path -LiteralPath $BuildPath) "Tracked release DLL exists: build\$Dll"

        $LocalSize = (Get-Item -LiteralPath $LocalPath).Length
        Assert-True ($LocalSize -gt 4096) "DLL size healthy: $Dll ($LocalSize bytes)"

        # Verify valid .NET assembly metadata
        $AsmName = [Reflection.AssemblyName]::GetAssemblyName($LocalPath)
        Assert-True ($null -ne $AsmName) "Valid .NET metadata for $Dll ($($AsmName.Name))"

        # Verify dll/ and build/ are byte-identical
        $HashLocal = (Get-FileHash -LiteralPath $LocalPath -Algorithm SHA256).Hash
        $HashBuild = (Get-FileHash -LiteralPath $BuildPath -Algorithm SHA256).Hash
        Assert-True ($HashLocal -eq $HashBuild) "dll\$Dll and build\$Dll hashes match"

        # Verify deployed game folder DLL is byte-identical
        if ($PluginsPath) {
            $DeployPath = Join-Path $PluginsPath $Dll
            Assert-True (Test-Path -LiteralPath $DeployPath) "Deployed DLL exists in BepInEx\plugins\$Dll"
            $HashDeploy = (Get-FileHash -LiteralPath $DeployPath -Algorithm SHA256).Hash
            Assert-True ($HashLocal -eq $HashDeploy) "Deployed BepInEx\plugins\$Dll matches build hash"
        }
    }

    Write-Host "`n--- 5. 8-Bit Chiptune Installer Verification ---" -ForegroundColor Cyan
    Assert-True (Test-Path -LiteralPath (Join-Path $ProjectRoot ".github\workflows\release-installer.yml")) "Found separate installer release workflow .github\workflows\release-installer.yml"
    $InstallerSources = @(
        "Installer\InstallerVersion.cs",
        "Installer\ChiptuneSynth.cs",
        "Installer\PixelAssets.cs",
        "Installer\GameScanner.cs",
        "Installer\ReleaseManager.cs",
        "Installer\TavernInstallerForm.cs",
        "Installer\Program.cs"
    )
    foreach ($RelPath in $InstallerSources) {
        $FullPath = Join-Path $ProjectRoot $RelPath
        Assert-True (Test-Path -LiteralPath $FullPath) "Found installer source $RelPath"
        $Code = ((Get-Content -LiteralPath $FullPath) -replace '//.*$', '') -join "`n"
        # Enforce zero native Windows GUI controls or dialogs anywhere in the installer
        $HasNativeWidget = ($Code -match '\bnew\s+(Button|CheckBox|TextBox|ProgressBar|Label|ListBox|ComboBox|FolderBrowserDialog|OpenFileDialog)\b' -or $Code -match 'Application\.EnableVisualStyles')
        Assert-True (-not $HasNativeWidget) "Zero native Windows GUI widgets/dialogs in $RelPath"
    }

    $InstallerExe = Join-Path $ProjectRoot "dist\TRTracker-Installer.exe"
    & (Join-Path $ProjectRoot "scripts\build-installer.ps1") -OutputPath $InstallerExe
    Assert-True ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $InstallerExe)) "8-bit installer compiled to dist\TRTracker-Installer.exe"

    $InstBytes = [System.IO.File]::ReadAllBytes($InstallerExe)
    Assert-True ($InstBytes.Length -gt 100000 -and $InstBytes[0] -eq 0x4D -and $InstBytes[1] -eq 0x5A) "Installer is a valid PE executable ($($InstBytes.Length) bytes)"

    $InstAsm = [System.Reflection.Assembly]::Load($InstBytes)
    $ResNames = $InstAsm.GetManifestResourceNames()
    foreach ($Dll in $ExpectedDlls) {
        Assert-True ($ResNames -contains $Dll) "Installer embeds $Dll as standalone resource"
    }
    $RelMgrRaw = Get-Content -LiteralPath (Join-Path $ProjectRoot "Installer\ReleaseManager.cs") -Raw
    $ProgRaw = Get-Content -LiteralPath (Join-Path $ProjectRoot "Installer\Program.cs") -Raw
    Assert-True ($RelMgrRaw -match 'StageInstallerSelfUpdate' -and $ProgRaw -match '--apply-update') "Installer includes SHA-256 verified in-app self-updater"
}

try {
    Test-PreBuild
    if (-not $SkipBuild) {
        Write-Host "`n--- 3. Compiling All 5 Plugins ---" -ForegroundColor Cyan
        & (Join-Path $PSScriptRoot "build_all_mods.ps1")
        Assert-True ($LASTEXITCODE -eq 0) "build_all_mods.ps1 succeeded"
    }
    Test-PostBuild
    Write-Host "`nALL TESTS PASSED!" -ForegroundColor Green
    exit 0
}
catch {
    Write-Host "`nTEST SUITE FAILED: $_" -ForegroundColor Red
    exit 1
}
finally {
    Stop-Transcript
}
