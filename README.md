# TRTracker - Traveler's Rest Mod Collection

[![CodeQL](https://github.com/lolaiur/TRTracker/actions/workflows/codeql.yml/badge.svg)](https://github.com/lolaiur/TRTracker/actions/workflows/codeql.yml)
[![Validate Code](https://github.com/lolaiur/TRTracker/actions/workflows/validate.yml/badge.svg)](https://github.com/lolaiur/TRTracker/actions/workflows/validate.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A set of BepInEx plugins for Traveler's Rest: live tavern stats, barrel and bar panels, gameplay cheats, and automated food and drink loading.

## Supported game version: 0.7.7.11.0

> **Ways to Install:**
> - **Nexus Mods / Vortex (Mod Manager Download)** → Download from [**Nexus Mods**](https://www.nexusmods.com/travellersrest/mods/173) (`BepInEx/plugins/` Vortex-ready archive, automatically updated on every mod release).
> - **8-Bit Chiptune Installer (Optional, One-Click `.exe`)** → Download from the separate [**Installer Release (`installer-v1.0.2`)**](https://github.com/lolaiur/TRTracker/releases/tag/installer-v1.0.2). Automatically locates Traveler's Rest, installs BepInEx x64 if needed, verifies mod versions, checks GitHub for newer mod releases, and backs up existing mods before updating.
> - **Manual Mod Files (`.zip` DLLs Only)** → Download from the [**Latest Mod File Release**](https://github.com/lolaiur/TRTracker/releases/latest) (`TRTracker-vX.X.X.zip`) if you prefer copying the DLLs into `BepInEx/plugins/` yourself.
>
> *Installer releases (`installer-v*`) and mod file releases (`v*`) are kept completely separate so manual-install users always get a clean DLL-only ZIP on Latest.*


<img width="2557" height="972" alt="image" src="https://github.com/user-attachments/assets/3ab57655-5fba-4b39-a70c-d407a53b087f" />


Five DLLs are included. Each one works on its own, or you can install all of them. See [CHANGELOG.md](CHANGELOG.md) for per-mod version history.


## Mods Included

Each panel opens and closes with the key shown next to it. All five panels are draggable (with resolution-independent scaling and on-screen clamping), resizable, and collapsible (preserving your custom height).

### 🎯 TRTracker (F1)
Live tavern stats: time and date (with F9 time freeze), tavern open status, temperature, zone comfort, dirt level, wealth, profit per minute and per session, exact XP progress and cross-level session gain, and active/served customer counts.

### 🍺 TRBarrels (F2)
Tracks all aging barrels in real time with a Grand Reserve / Aging / Empty summary bar, responsive columns, exact game aging stage labels (`Unaged`, `Young`, `Reserve`, `Grand R.`), and live progress percentages.

### 📊 TRBar (F3)
Bar stock panel showing taps, service barrels, and bar menu food with refill-tolerant consumption flow rates (per minute), dispenser color indicators, event-special highlighting (orange), and Trends indicators (`▲` trending / `▼` unpopular).

### 🍔 TRStats (F4)
Cheats and gameplay tweaks: player speed (Player 1 & 2), extra customer capacity, price modifier, live employee work avoidance, barworker serve speed, exact customer eating speed, infinite coal/fuel, infinite water bucket, infinite magic fuel, a magic fuel spawner (up to 999 per click at your feet), crop watering and instant-grow tools, and one-click animal care (water bowls, hen-house water, and food troughs) with in-panel status feedback. Cheat values reset to vanilla on every game launch (they are not saved), and the Reset button restores true vanilla defaults.

### 🔄 TRAutoloader (F5)
Keeps the bar menu stocked and tops off beer taps, service barrels/kegs, and banquet barrels from loader containers you assign. Each dispenser keeps the drink it already holds (never mixing drinks), and empty slots smart-fill by priority (event specials, trending items, then highest revenue, preferring diversity). Includes an on/off toggle, an in-panel refill interval slider (2s–30s), scrollable status and rolling action feed, and multiplayer host sync.

## Installation

TRTracker provides **two separate release tracks** on the [Releases page](https://github.com/lolaiur/TRTracker/releases):
- **Installer Releases (`installer-v*`)**: Optional standalone Windows `.exe` for automated one-click setup and live updates.
- **Mod File Releases (`v*`, marked Latest)**: Pure `.zip` containing only the five plugin `.dll` files for manual installation.

### Option 1: 8-Bit Chiptune Installer (Optional, One-Click)

1. Download `TRTracker-Installer-vX.X.X.exe` from the separate [Installer Release (`installer-v1.0.2`)](https://github.com/lolaiur/TRTracker/releases/tag/installer-v1.0.2) and double-click to run it.
2. What it does automatically:
   - **Scans & Detects**: Finds your Steam / Traveler's Rest directory (with a built-in 8-bit folder browser fallback), detects your installed game version, checks whether **BepInEx x64** is installed, and inspects installed `TR*.dll` versions and SHA-256 hashes.
   - **One-Click BepInEx Setup**: If BepInEx x64 is missing or 32-bit, click **`GET BEPINEX`** to download and extract **BepInEx 5.4.23.4 x64** automatically.
   - **Offline Bundle + Live GitHub Updater + In-App Self-Update**: Embeds all 5 mod DLLs so it works offline, automatically fetches newer mod file releases (`v*`) via **`CHECK UPD`** without needing new installer releases, and prompts to self-update its own `.exe` in-place (with SHA-256 verification and auto-restart) if a newer `installer-v*` release is ever published.
   - **Safe Backups & Controls**: Select which mods to install, click **`INSTALL / UPDATE`** (creates timestamped backups in `BepInEx/TRModBackups/` and verifies SHA-256 hashes), or use **`RESTORE`**, **`REMOVE`**, and **`PLAY`**.
   - **Chiptune Music**: Plays an original 4-channel NES/GameBoy medieval tavern loop with live EQ bars — press **`M`** or click the speaker icon in the top-right to mute/unmute anytime.
3. **Windows SmartScreen Notice**: Because this open-source `.exe` is not yet signed with a commercial Authenticode certificate, Windows SmartScreen may show *"Windows protected your PC"* on first run. Click **More info → Run anyway**, verify its SHA-256 checksum on the release page, or use **Option 2 (Manual ZIP)** below if you prefer not to run an executable.

### Option 2: Manual ZIP Installation (Mod File Release)

#### Prerequisites — Installing BepInEx 5.x (64-bit)

1. Download **BepInEx 5.4.23.4 x64** from [BepInEx Releases](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.4). Get `BepInEx_win_x64_5.4.23.4.zip`. Use the x64 (64-bit) build, not x86.
2. Extract the ZIP into your Traveler's Rest folder. On Steam the game files live under a `Windows` subfolder, so the layout looks like:
   ```
   Travellers Rest/
   └── Windows/
       ├── BepInEx/
       │   ├── core/
       │   ├── plugins/   <- Mods go here
       │   └── config/
       ├── doorstop_config.ini
       ├── winhttp.dll
       └── TravellersRest.exe
   ```
3. Run the game once to initialize BepInEx (a console window will appear), then close it.

#### Installing the mods manually

1. Download `TRTracker-vX.X.X.zip` from the [Latest Mod File Release](https://github.com/lolaiur/TRTracker/releases/latest).
2. Extract the `.dll` files into `Travellers Rest/Windows/BepInEx/plugins/`.
3. Launch the game. Open the panels with F1 through F5.

## Requirements

- Traveler's Rest (Steam)
- BepInEx 5.4.23.4 x64 or newer ([Download](https://github.com/BepInEx/BepInEx/releases))

## Source Code

All source is in this repository:

- `Shared/TRWindowKit.cs` (shared window chrome, UI layout/dirty-text helpers, fast reflection, and logging)
- `Shared/TRGameBindings.cs` (centralized durable game-API reflection, structural IL resolvers, and compiled delegates — zero hardcoded obfuscated names)
- `game-bindings.json` (single referential manifest of all 48 game hooks, durable binding IDs, observed symbols, and version truth table)
- `Plugins/TRTrackerPlugin/TRTrackerPlugin.cs`
- `Plugins/TRBarPlugin/TRBarPlugin.cs`
- `Plugins/TRBarrelsPlugin/TRBarrelsPlugin.cs`
- `Plugins/TRStatsPlugin/TRStatsPlugin.cs` and `Patches.cs`
- `Plugins/TRAutoloaderPlugin/TRAutoloaderPlugin.cs`
- `Installer/` and `scripts/build-installer.ps1` (optional standalone 8-bit chiptune Windows installer)

The release DLLs in `build/` and the optional `.exe` installer are compiled from this source. The version string in each plugin matches its release version.

## Building & Testing Locally

These mods reference game assemblies, so you need the game installed to compile them.

### Prerequisites
- .NET Framework 4.x (`csc.exe`) or Mono
- PowerShell (`pwsh`) on Windows
- Traveler's Rest installed with BepInEx

### Build & Test Steps

1. Run the full verification, live-assembly obfuscation audit, build, and deployment suite:
   ```powershell
   .\tests.ps1
   ```
   This validates source integrity and versions, audits all 43 game assembly hooks via `scripts/audit-obfuscation.ps1`, compiles all five plugins (`build_all_mods.ps1`), syncs them into `build/`, deploys them to `BepInEx/plugins/`, and verifies SHA-256 hashes across local, tracked, and deployed DLLs.

2. Or after a **game update**, run the one-command audit & version sync tool:
   ```powershell
   .\scripts\sync-game-update.ps1 -ModVersion 2.5.X
   ```
   This auto-detects the installed game version, audits all 48 durable binding IDs in `game-bindings.json` against the live `Assembly-CSharp.dll` (auto-reporting any BeeByte renames that self-healed vs any genuine API breaks), updates observed symbols, and synchronizes versions across all 5 plugins, tests, CI workflows, installer, and README.

3. Or run the manifest-driven obfuscation audit standalone:
   ```powershell
   .\scripts\audit-obfuscation.ps1
   ```

4. Or build the optional 8-bit chiptune installer standalone (outputs `dist\TRTracker-Installer.exe`):
   ```powershell
   .\scripts\build-installer.ps1
   ```

## Development

GitHub Actions handle validation, security scanning, and releases:

- **CodeQL Security Scan** runs on every push/PR and weekly.
- **Validate Code** runs on every push/PR to confirm plugin source files, DLLs, versions, and the 8-bit installer all compile and verify cleanly.
- **Create Mod Release** (`release.yml`) publishes tagged mod DLL `.zip` releases (`vX.Y.Z`, marked Latest) and automatically uploads a Vortex-ready `BepInEx/plugins/` ZIP + changelog to [Nexus Mods](https://www.nexusmods.com/travellersrest/mods/173) via `Nexus-Mods/upload-action` when `NEXUSMODS_FILE_ID` and `NEXUSMODS_API_KEY` are configured.
- **Create Installer Release** (`release-installer.yml`) builds and publishes the separate 8-bit `.exe` installer release (`installer-vX.Y.Z`, `make_latest: false`) via tag push or manual workflow dispatch, with an optional Authenticode signing hook (`SIGN_CERT_BASE64` / `SIGN_CERT_PASSWORD`).

Security scan results are in the [Security tab](https://github.com/lolaiur/TRTracker/security/code-scanning).

## Contributing

Pull requests are welcome. Fork the repo, work on a feature branch, and test your changes in-game before opening a PR.

## License

MIT. See the [LICENSE](LICENSE) file.

## Support

- Report issues: [GitHub Issues](https://github.com/lolaiur/TRTracker/issues)
- Game: [Traveler's Rest on Steam](https://store.steampowered.com/app/1139980/Travellers_Rest/)

## Credits

Created by lolaiur for the Traveler's Rest modding community. Built with [BepInEx](https://github.com/BepInEx/BepInEx) and [HarmonyX](https://github.com/BepInEx/HarmonyX).
