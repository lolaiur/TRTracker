# TRTracker - Traveler's Rest Mod Collection

[![CodeQL](https://github.com/lolaiur/TRTracker/actions/workflows/codeql.yml/badge.svg)](https://github.com/lolaiur/TRTracker/actions/workflows/codeql.yml)
[![Validate Code](https://github.com/lolaiur/TRTracker/actions/workflows/validate.yml/badge.svg)](https://github.com/lolaiur/TRTracker/actions/workflows/validate.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A set of BepInEx plugins for Traveler's Rest: live tavern stats, barrel and bar panels, gameplay cheats, and automated food and drink loading.

## Supported game version: 0.7.7.6.1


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

### Prerequisites

Install BepInEx 5.x (64-bit) first.

#### Installing BepInEx 5.x (64-bit)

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

#### Installing the mods

1. Download the latest release from [Releases](https://github.com/lolaiur/TRTracker/releases).
2. Extract `TRTracker-vX.X.X.zip`.
3. Copy the `.dll` files into `Travellers Rest/Windows/BepInEx/plugins/`.
4. Launch the game. Open the panels with F1 through F5.

## Requirements

- Traveler's Rest (Steam)
- BepInEx 5.4.23.4 x64 or newer ([Download](https://github.com/BepInEx/BepInEx/releases))

## Source Code

All source is in this repository:

- `Shared/TRWindowKit.cs` (shared window chrome, UI layout/dirty-text helpers, fast reflection, and logging)
- `Plugins/TRTrackerPlugin/TRTrackerPlugin.cs`
- `Plugins/TRBarPlugin/TRBarPlugin.cs`
- `Plugins/TRBarrelsPlugin/TRBarrelsPlugin.cs`
- `Plugins/TRStatsPlugin/TRStatsPlugin.cs` and `Patches.cs`
- `Plugins/TRAutoloaderPlugin/TRAutoloaderPlugin.cs`

The release DLLs in `build/` are compiled from this source. The version string in each plugin matches its release version.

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

2. Or run the obfuscation audit standalone after a game update:
   ```powershell
   .\scripts\audit-obfuscation.ps1
   ```

## Development

GitHub Actions handle validation, security scanning, and releases:

- **CodeQL Security Scan** runs on every push/PR and weekly.
- **Validate Code** runs on every push/PR to confirm source files and DLLs are present and versions match.
- **Create Release** is a manual workflow for tagged releases.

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
