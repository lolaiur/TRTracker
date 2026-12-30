# Shared Traveler's Rest installation & BepInEx path auto-detector for local build/audit/deploy scripts.
# Mirrors Installer/GameScanner.cs so workflows run seamlessly across drives and machines without hardcoded paths.

function Resolve-TRGamePaths {
    param(
        [string]$CandidatePath = "",
        [switch]$AllowMissingBepInEx
    )

    $candidates = New-Object System.Collections.Generic.List[string]

    if (-not [string]::IsNullOrWhiteSpace($CandidatePath)) {
        $candidates.Add($CandidatePath.Trim().Trim('"'))
    }
    if (-not [string]::IsNullOrWhiteSpace($env:TR_GAME_PATH)) {
        $candidates.Add($env:TR_GAME_PATH.Trim().Trim('"'))
    }

    # 1. Steam Registry + libraryfolders.vdf
    $steamRoots = New-Object System.Collections.Generic.List[string]
    foreach ($regSpec in @(
        @{ Path = "HKCU:\Software\Valve\Steam"; Prop = "SteamPath" },
        @{ Path = "HKLM:\SOFTWARE\WOW6432Node\Valve\Steam"; Prop = "InstallPath" },
        @{ Path = "HKLM:\SOFTWARE\Valve\Steam"; Prop = "InstallPath" }
    )) {
        try {
            if (Test-Path -LiteralPath $regSpec.Path) {
                $val = (Get-ItemProperty -LiteralPath $regSpec.Path -ErrorAction Stop).($regSpec.Prop)
                if (-not [string]::IsNullOrWhiteSpace($val)) {
                    $norm = ([string]$val).Replace('/', '\')
                    if (-not $steamRoots.Contains($norm)) { $steamRoots.Add($norm) }
                }
            }
        } catch {}
    }

    foreach ($sr in $steamRoots) {
        $candidates.Add((Join-Path $sr "steamapps\common\Travellers Rest"))
        $vdf = Join-Path $sr "steamapps\libraryfolders.vdf"
        if (Test-Path -LiteralPath $vdf) {
            try {
                $vdfText = Get-Content -LiteralPath $vdf -Raw -ErrorAction Stop
                foreach ($m in [regex]::Matches($vdfText, '"path"\s+"([^"]+)"')) {
                    $lib = $m.Groups[1].Value.Replace('\\', '\')
                    $candidates.Add((Join-Path $lib "steamapps\common\Travellers Rest"))
                }
            } catch {}
        }
    }

    # 2. Common install paths across all ready fixed drives
    try {
        foreach ($d in [System.IO.DriveInfo]::GetDrives()) {
            if ($d.DriveType -ne [System.IO.DriveType]::Fixed -or -not $d.IsReady) { continue }
            $root = $d.RootDirectory.FullName
            $candidates.Add((Join-Path $root "Games\Steam\steamapps\common\Travellers Rest"))
            $candidates.Add((Join-Path $root "SteamLibrary\steamapps\common\Travellers Rest"))
            $candidates.Add((Join-Path $root "Steam\steamapps\common\Travellers Rest"))
            $candidates.Add((Join-Path $root "Program Files (x86)\Steam\steamapps\common\Travellers Rest"))
            $candidates.Add((Join-Path $root "Program Files\Steam\steamapps\common\Travellers Rest"))
            $candidates.Add((Join-Path $root "GOG Games\Travellers Rest"))
        }
    } catch {}

    foreach ($cand in $candidates) {
        if ([string]::IsNullOrWhiteSpace($cand)) { continue }

        # Accept direct Assembly-CSharp.dll path, Windows GameRoot, or parent Travellers Rest folder
        $asmPath = $null
        if ((Test-Path -LiteralPath $cand -PathType Leaf) -and ([System.IO.Path]::GetFileName($cand) -ieq "Assembly-CSharp.dll")) {
            $asmPath = (Resolve-Path -LiteralPath $cand).Path
        } elseif (Test-Path -LiteralPath $cand -PathType Container) {
            foreach ($rel in @(
                "TravellersRest_Data\Managed\Assembly-CSharp.dll",
                "Windows\TravellersRest_Data\Managed\Assembly-CSharp.dll"
            )) {
                $probe = Join-Path $cand $rel
                if (Test-Path -LiteralPath $probe -PathType Leaf) {
                    $asmPath = (Resolve-Path -LiteralPath $probe).Path
                    break
                }
            }
        }

        if (-not $asmPath) { continue }

        $managedPath = Split-Path -Parent $asmPath
        $dataPath = Split-Path -Parent $managedPath
        $gameRoot = Split-Path -Parent $dataPath
        $installDir = if ((Split-Path -Leaf $gameRoot) -ieq "Windows") { Split-Path -Parent $gameRoot } else { $gameRoot }

        $bepPath = Join-Path $gameRoot "BepInEx"
        if (-not (Test-Path -LiteralPath $bepPath)) {
            $altBep = Join-Path $installDir "BepInEx"
            if (Test-Path -LiteralPath $altBep) { $bepPath = $altBep }
        }
        if (-not $AllowMissingBepInEx -and -not (Test-Path -LiteralPath $bepPath)) {
            throw "Found Traveler's Rest at '$gameRoot', but BepInEx is not installed at '$bepPath'."
        }

        $pluginsPath = Join-Path $bepPath "plugins"

        return [pscustomobject]@{
            InstallDir   = $installDir
            GameRoot     = $gameRoot
            ManagedPath  = $managedPath
            AssemblyPath = $asmPath
            BepInExPath  = $bepPath
            PluginsPath  = $pluginsPath
        }
    }

    throw "Could not auto-detect Traveler's Rest installation (Assembly-CSharp.dll). Set `$env:TR_GAME_PATH or pass -GameRoot / -AssemblyPath."
}
