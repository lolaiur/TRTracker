# Changelog

## 2.5.4

Supports game version 0.7.7.11.0.

### Game 0.7.7.11.0 Compatibility
- **Game 0.7.7.11.0 Support**: Verified and rebuilt all 5 plugins (`TRTracker`, `TRBarrels`, `TRBar`, `TRStats`, `TRAutoloader`) against Traveler's Rest `v0.7.7.11.0`. All 48 game hooks and all 26 BeeByte obfuscation renames resolved cleanly via `Shared/TRGameBindings.cs` and were refreshed in `game-bindings.json`.

## Installer 1.0.2 (`installer-v1.0.2`)

Updated standalone 8-Bit Chiptune Windows Installer bundling **TRTracker Mods v2.5.3** (for Traveler's Rest **v0.7.7.10.0**) and introducing **in-app installer self-updating**.

### Changes
- **In-App Installer Self-Updater (`Installer/ReleaseManager.cs`, `Installer/TavernInstallerForm.cs`, `Installer/Program.cs`)**: When a newer `installer-v*` release is published on GitHub in the future, the installer now prompts inside its 8-bit pixel UI (`UPDATE & RESTART` / `LATER`, plus an `APP UPD!` title-bar badge), downloads and verifies the new `.exe` against its SHA-256 release checksum, replaces itself in-place, and relaunches automatically — eliminating manual browser re-downloads for future installer code updates.
- **Bundled Mod Suite v2.5.3**: Embeds all 5 updated v2.5.3 plugin DLLs for Traveler's Rest `v0.7.7.10.0` so offline installs work out of the box (while future `v*` mod-only updates continue to download live without requiring an installer update).

## 2.5.3

Supports game version 0.7.7.10.0.

### Game 0.7.7.10.0 Compatibility, Fixes & Tooling Improvements
- **Game 0.7.7.10.0 Support**: Verified and rebuilt all 5 plugins (`TRTracker`, `TRBarrels`, `TRBar`, `TRStats`, `TRAutoloader`) against Traveler's Rest `v0.7.7.10.0`, refreshing all 25 auto-healed BeeByte symbol renames in `game-bindings.json`.
- **TRTracker — F9 Time Freeze Fix & Live Status Badge (`Plugins/TRTrackerPlugin/TRTrackerPlugin.cs`)**: Fixed `F9` time freeze being immediately undone on the next frame by `WorldTime.Update()` resetting `multiplier == 0f` back to `1f` when `WorldTime.BlockTickTime(true)` was not asserted. Added an always-visible `[F9: LIVE]` / `[F9: FROZEN]` indicator directly next to `TIME:` on the `F1` panel.
- **TRStats — Legacy F7 -> F4 Hotkey Migration (`Plugins/TRStatsPlugin/TRStatsPlugin.cs`)**: Added an automatic one-time migration updating legacy `ToggleKey = F7` entries in existing `com.trstats.mod.cfg` files to `F4` (and displaying the active `ToggleKey` in the panel header) so `F4` works out of the box for upgrading users.
- **TRAutoloader (`Shared/TRGameBindings.cs`)**: Hardened `ContainerUI` open-container resolution to inspect all `Container`-typed properties on `ContainerUI` (`PDFBNNHAFNP` and `JLKHJDGLMGD`), ensuring open-container loader assignment stays resilient when multiple `Container` properties exist.
- **Panel Header Version Sync**: Fixed `TRTracker` (F1), `TRBarrels` (F2), and `TRBar` (F3) window title bars displaying `2.5.1` instead of the active mod version, and added automated synchronization and regression checks in `scripts/sync-game-update.ps1` and `tests.ps1`.
- **Portable Local Build & Audit Scripts (`scripts/resolve-game-path.ps1`)**: Replaced hardcoded `C:\Games\Steam\...` paths across `build_all_mods.ps1`, `tests.ps1`, `scripts/audit-obfuscation.ps1`, `scripts/sync-game-update.ps1`, and `scripts/deploy-built-mods.ps1` with automatic Steam registry, `libraryfolders.vdf`, and multi-drive detection.

## Installer 1.0.1 (`installer-v1.0.1`)

Updated standalone 8-Bit Chiptune Windows Installer bundling **TRTracker Mods v2.5.2** (for Traveler's Rest **v0.7.7.7.0**).

### Changes
- **Bundled Mod Suite v2.5.2**: Embeds all 5 updated v2.5.2 plugin DLLs for Traveler's Rest `v0.7.7.7.0` so offline installs work out of the box.
- **Instant Pre-Launch Game Version Detection (`Installer/GameScanner.cs`)**: Inspects `TravellersRest_Data/level1` before `Player.log` (ignoring the `0.4.4.4` default field literal) so freshly downloaded Steam updates are detected immediately before launching the game.
- **Note for `installer-v1.0.0` users**: Existing `installer-v1.0.0` installations automatically detect and download mod release `v2.5.2` live via **CHECK UPD** — updating to `installer-v1.0.1` is optional.

## 2.5.2

Supports game version 0.7.7.7.0. Introduces a centralized durable game-binding layer and referential bindings manifest so future game updates auto-heal across BeeByte obfuscation renames and can be audited/synced from one place.

### Game 0.7.7.7.0 Compatibility & Durable Update Architecture
- **Central Game Bindings Hub (`Shared/TRGameBindings.cs`)**: Consolidated all game-assembly reflection, singleton accessors, compiled delegates, and structural IL patch-target finders out of individual plugins into one shared `TRShared.GameBindings` class. Eliminated ~800 lines of duplicated per-plugin reflection and removed **all** hardcoded BeeByte obfuscated identifier strings (`FGAHADLHIDO`, `CFFANFCMBPL`, etc.) from plugin code.
  - `FoodInstance` aging level (`food.aging_level`, renamed `FGAHADLHIDO` -> `JMEEAMBOEAK` in 0.7.7.7.0) now resolves purely by structural IL clamp detection (setter clamps at 4 without 5).
  - `FoodInstance` cached price (`food.cached_price`, renamed `CFFANFCMBPL` -> `DKPMJFCPMKC` in 0.7.7.7.0) now resolves purely by exact `FieldType == typeof(Price)`.
  - `Item` factory & clone methods (`item.factory_override`, `item.clone_override`) now check concrete subclass virtual overrides to bypass BeeByte decoy overloads cleanly.
- **Referential Bindings Manifest (`game-bindings.json`)**: Single source of truth tracking `supportedGameVersion`, `modSuiteVersion`, `installerVersion`, and all **48 semantic game binding IDs** (26 auto-healing durable bindings + 22 un-obfuscated public/Unity APIs) with affected plugins, resolution strategies, and last-observed symbol names.
- **Manifest-Driven Auditor (`scripts/audit-obfuscation.ps1`)**: Rewritten to read `game-bindings.json` dynamically, report exact resolved symbols per durable ID, distinguish `[HEALED]` auto-adapted renames from genuine `[BROKEN]` API changes, and optionally refresh `lastObservedSymbol` (`-WriteObserved`).
- **One-Command Update Sync (`scripts/sync-game-update.ps1`)**: Auto-detects newly downloaded game versions (reading `level1` before `Player.log`), runs the live assembly audit, updates `game-bindings.json`, and synchronizes game/mod versions across all 5 plugins, `tests.ps1`, CI workflows, installer metadata, and `README.md` in one step.
- **Installer (`Installer/GameScanner.cs`)**: Updated game version detection to inspect `TravellersRest_Data/level1` before `Player.log` (skipping the `0.4.4.4` default literal) so fresh Steam updates are detected immediately before launching the game.
- **Test Suite (`tests.ps1`)**: Added automated regression checks verifying `game-bindings.json`, `Shared/TRGameBindings.cs`, `scripts/sync-game-update.ps1`, and enforcing zero hardcoded BeeByte obfuscated identifiers across all C# sources.

## Installer 1.0.0 (`installer-v1.0.0`)

Separate standalone release for the optional **8-Bit Chiptune Windows Installer** (`Installer/`, `scripts/build-installer.ps1`), bundling TRTracker Mods v2.5.1 and kept independent from manual `.zip` mod file releases (`v*`).

### Added
- **Standalone 8-Bit Chiptune Windows Installer**:
  - ~282 KB self-contained Windows `.exe` built from source by GitHub Actions (`.github/workflows/release-installer.yml`) on its own `installer-v*` release track (`make_latest: false`, leaving manual `v*` DLL `.zip` releases as GitHub Latest).
  - 100% custom pixel-rendered borderless tavern UI (`380x275` virtual canvas scaled 2x nearest-neighbor) with zero native Windows GUI controls or dialogs (including a built-in 8-bit pixel folder picker).
  - Real-time 4-channel NES/GameBoy procedural chiptune synthesizer (`ChiptuneSynth.cs`, medieval tavern jig + 8-bit UI SFX + live 4-bar EQ visualizer + `M` mute toggle).
  - Pixel-art animations: foaming tavern mug with bubbles, cozy stone hearth with radial glow and rising embers, drifting tavern dust motes, animated progress stripes, celebratory sparkle bursts, and scrolling demoscene marquee.
  - Full automation: Steam registry + `libraryfolders.vdf` game directory auto-detection, game version detection, BepInEx x64 check and one-click BepInEx 5.4.23.4 x64 installation, non-locking mod version/SHA-256 inspection, live GitHub Releases mod update check (filtering `v*` ZIP releases cleanly from `installer-v*` releases), automatic timestamped backups, uninstall, and backup restore.
  - Optional secret-gated Authenticode code-signing hook (`SIGN_CERT_BASE64` / `SIGN_CERT_PASSWORD`) in `.github/workflows/release-installer.yml`.

## 2.5.1

Supports game version 0.7.7.6.1.

### Fixes
- **All five plugins**: Fixed panels not appearing on game launch under default BepInEx (`HideManagerGameObject = false`). Unity destroys the bootstrap `BepInEx_Manager` object on the initial `LoadingScene` transition; the `OnDestroy` handlers added in 2.5.0 unsubscribed `SceneManager.sceneLoaded`, preventing managers and UI panels from recreating after bootstrap. All five plugins now use persistent static `sceneLoaded` handlers and defer startup banners until each surviving manager's `Start()`.
- **TRBarrels**: Moved `F2` hotkey handling onto the persistent `TRBarrels_Manager` object so `F2` continues toggling reliably even after bootstrap cleanup.

## 2.5.0

Supports game version 0.7.7.6.1. Major performance overhaul, obfuscation-resilient lookups, UI fixes, and feature additions across all five plugins.

### Game 0.7.7.6.1 Compatibility & Obfuscation Resilience
- **TRBarrels**: Updated the `FoodInstance` aging-level member (`JBLCDOEDODA` -> `FGAHADLHIDO`) and added an automatic IL-based structural fallback (resolving the `int` property clamped at 4) compiled to a typed delegate so future obfuscation passes keep working automatically.
- **TRAutoloader**: Updated the `FoodInstance` cached-price field (`KEPEKHAMHBI` -> `CFFANFCMBPL`) and added a type-based fallback (`FieldType == typeof(Price)`) so future obfuscation renames resolve automatically.
- **TRStats**: Updated `MinePiecePool` compatibility patch for 0.7.7.6 to also mark the pool's prewarm flag initialized, preventing lazy fallback to synchronous prewarming.
- Updated `scripts/audit-obfuscation.ps1` to verify all 43 tracked game APIs, hooks, and obfuscation canaries (exiting non-zero on failure).

### Extensive Performance Improvements
- **Eliminated periodic full-scene `FindObjectsOfType` scans across all five mods**:
  - **TRBar & TRAutoloader** now read `DrinkDispensersManager.allDrinkDispensers` and `BanquetDrinksManager.instance.banquetBarrels` in O(1), fixing a bug in TRAutoloader where empty banquet barrels triggered `FindObjectsOfType<DrinkDispenser>()` and `FindObjectsOfType<BanquetBarrel>()` on every single tick outside the Banquet event.
  - **TRBar & TRAutoloader** check `HalloweenEvent` and `Trends` via cached O(1) static field reads instead of calling `FindObjectOfType<HalloweenEvent>()` every 10 seconds.
  - **TRBarrels** now tracks active `AgingBarrel` instances via event-driven Harmony `OnEnable`/`OnDisable` hooks instead of scanning the scene every 5 seconds.
  - **TRStats** replaced its 1-second `FindObjectsOfType<Customer>()` polling loop with an event-driven Harmony postfix on `CustomerStateEatingAtTable.EnterState` (and `TavernManager.customers` on live slider drags), and replaced its 5-second `FindObjectsOfType<Barworker>()` loop with `Barworker.Start`/`OnDestroy` hooks.
  - **TRAutoloader** adds a retry cooldown when a configured loader container is missing from the scene so UI refreshes stop scanning for `ItemContainer` twice every 2 seconds.
- **Eliminated hot-path reflection storms & per-tick allocations**:
  - **TRAutoloader** no longer clones items via reflection before calling the read-only `Container.CanFitItems` (previously up to hundreds of reflected `FoodInstance` clones per tick).
  - **TRAutoloader** now batches drink and food transfers (`Container.AddItemInstances` and atomic stack top-offs with zero wasted clones), firing dispenser callbacks (`DrinkDispenserContainerUpdated`) and multiplayer `SendSlot` syncs **once per batch** instead of up to 20 times in a single frame.
  - **TRAutoloader** caches its `WaitForSecondsRealtime` yield object, reuses scratch collections, caches localized item labels, and stops writing synchronously to disk on every routine load.
  - **TRTracker** calls `Money.GetGold/GetSilver/GetCopper` and `TavernReputation.GetMilestone/GetReputationExp/GetReputationExpMax` directly (removing all per-refresh Money/Reputation reflection), binds `WorldTime` / `HeatLevel` / `DirtLevel` to typed zero-boxing delegates, caches enum display names, and builds its text directly into a `StringBuilder`.
  - **TRBarrels** uses strongly-typed direct access for `AgingBarrel`, `Slot`, `Timer`, and `Item.nameId`, reads `WorldTime` once per refresh instead of once per barrel slot, pools `BarrelEntry` objects, and caches localized item names.
  - **TRBar** caches `TavernManager`, dispenser color hex strings, and localized item names, reads `Slot.Stack` directly, and pools `FoodData` objects.
  - **TRStats** caches hot-path cheat flags as plain static fields (removing `ConfigEntry` lookups inside `Fireplace.Update` every frame), caches `CommonReferences`, `CropSetter`, and `Growable` reflection, and pauses its coroutine work completely when the F4 panel is hidden.
- **Dirty-checked UI rendering & zero-GC startup banners (`Shared/TRWindowKit.cs`)**:
  - All five panels compare their `StringBuilder` contents character-by-character before assigning `Text.text`, eliminating both string allocations and Unity Canvas mesh/layout rebuilds when nothing changed.
  - Consolidated all duplicate window-chrome and `LoadStatusUI` classes into `Shared/TRWindowKit.cs` with cached `GUIStyle` and vertically stacked banners.

### Bug Fixes & Feature Additions
- **TRStats**: Fixed an exponential compounding bug in **Customer Speed** where re-multiplying remaining eat time every second caused `< 1x` to collapse prematurely and `> 1x` to extend eating indefinitely. Scaling is now mathematically exact.
- **TRStats**: **Work Avoidance** now applies live to already-hired employees and restores true vanilla values on Reset. **Reset to Defaults** also restores Player 2 speed cleanly without firing intermediate slider callbacks. **Water All Crops** now refreshes crop visuals immediately. Added in-panel status feedback for crop/animal/apply actions.
- **TRTracker**: Fixed cross-level XP tracking so leveling up preserves XP gained up to the level cap, and displays current/max XP progress (`XP: current/max (Lvl N)`).
- **TRBar**: Added service-barrel (`slots[1]`) support alongside beer taps, plus **Trends** indicators (`▲` trending in green, `▼` unpopular in red).
- **TRBarrels**: Added a live summary bar (`Grand R` / `Aging` / `Empty` counts) above the list.
- **TRAutoloader**: Smart-fill now factors in active **Trends** (prioritizing trending dishes/drinks and deprioritizing unpopular ones). Fixed the Food Loader summary wrongly displaying `"Drinks:"` and `"inactive"` outside the Dining Room. Fixed `GetActiveDrinkCounts` to check the active slot on service barrels.

### UI Fixes & Polish
- **Resolution-independent dragging & resizing**: Window drag and resize deltas now divide by `Canvas.scaleFactor`, giving 1:1 cursor tracking on 1080p, 1440p, and 4K displays, with on-screen clamping so headers can never be dragged off-screen. `BringToFront` now runs on pointer-down instead of every drag pixel.
- **Collapse fixes**: Collapsing a window now hides its vertical scrollbar and resize grip too (instead of leaving them floating below the title bar) and remembers any custom height you resized the panel to.
- **TRAutoloader (F5)**: Added an in-panel **Refill Interval slider (2s–30s)**, **Scroll View**, **Resize Grip**, and non-overlapping top-right default placement.
- **TRBarrels (F2)**: Switched columns to proportional anchors so resizing scales columns cleanly, prevented long names from bleeding into the Stage column, and fixed scroll content height calculation.
- **TRStats (F4)**: Fixed initial slider value formatting (`1.00x`, `+0`, `+0%`, `2s`), added layout padding/spacing, and added button hover/press color transitions across all panels.

### Tooling & Tests
- Expanded `tests.ps1` to run code-health/regression assertions, live assembly obfuscation audit (`scripts/audit-obfuscation.ps1`), full build, .NET metadata checks, and SHA-256 hash verification across `dll/`, `build/`, and deployed `BepInEx/plugins/`.

## 2.4.0

Supports game version 0.7.6.12.

### TRStats (2.4.0)
- Added **Infinite Magic Fuel**. Arcane crafters (Arcane Oven, Arcane Distillery) and the Arcane Book Stand keep their magic fuel instead of burning it. A machine still needs some fuel in it to start, but once loaded it stays topped up.
- Added **Spawn Magic Fuel**: type a quantity and click the button to drop that many Magic Shards at your feet. It only spawns when you click, and gives exactly the number you typed, up to 999 per click. The item is looked up in the game's item database at runtime (any fuel flagged as magical), so it keeps working if the game renames or adds magic fuels. The first spawn logs which magic fuel items it found.
- Infinite Coal/Fuel now covers regular fuel only. Arcane machines follow the new Infinite Magic Fuel toggle.
- Fixed Infinite Coal letting crafters burn fuel anyway. Crafting spends fuel through a renamed copy of SetFuel, and the cheat only blocked SetFuel itself. Both cheats now block every fuel setter on crafters and the book stand, found by what the method does rather than by name.
- Fixed Care for Animals filling food troughs with the wrong kind of item. The lookup for the game's item factory picked a decoy method that builds a plain item instead of food. It now picks the factory the item's own type overrides. The fuel spawner uses the same lookup.
- Removed a helper that re-resolved the crafter fuel field by reflection on every fuel change.

### TRBarrels (2.4.0), TRAutoloader (2.4.0)
- Compatibility with the September 8 game update, which renamed the FoodInstance aging-level member and cached-price field again.
- TRBarrels: removed dead code left over from the old stage scanner.

## 2.3.0

Performance and code-health pass across all five mods. No feature or behaviour changes.

### Performance
- **TRStats** no longer writes to the log file on every tick. With Serve Speed engaged it appended a line to disk every couple of seconds for the whole session; it now logs only when the applied value or the barworker count actually changes. The scene scan behind it also moved off the UI cadence, since it only exists to catch newly hired staff. Changing the slider still applies immediately.
- **TRBar** caches the reflection it uses per tap and per food item. The dispenser tint lookup and the slot stack lookup were resolved fresh for every item on every scan; they are now resolved once per type, like the item-name lookup already was. This was the most frequent reflection left in the mod.
- **TRBar** stopped rebuilding its previous-scan lookups with LINQ. Two dictionaries (plus closures) were allocated on every scan and are now reused.
- **TRTracker** caches the six date-field lookups and the tavern open-state lookup it was resolving by name on every refresh, matching how the heat, dirt, and reputation lookups were already cached.
- **TRTracker** no longer runs a full-scene search once a second for the whole session. Its manager survives scene loads, so it now holds a reference and only searches when that is genuinely gone.
- **TRTracker** computes its earnings rate from the sample it just recorded instead of having LINQ walk the whole history queue twice per refresh.

### Fixes
- **TRStats** no longer holds on to barworkers the game has destroyed. The cache of original serve timings grew for the life of the session; destroyed staff are now dropped from it.

### Code health
- The raycast optimisation pass was copied verbatim into all five mods, which is how a past fix to it reached only some of them. It now lives once in the shared window kit.
- Removed an unused import in TRTracker.

## 2.2.2

Supports game version 0.7.6.11.

### TRBarrels (2.2.2), TRAutoloader (2.2.2)
- Compatibility with the game's latest obfuscation pass. The FoodInstance aging-level member (still a property, same 0/2/3/4 values) and the cached-price field were renamed again and re-resolved. No behavior change.

## 2.2.1

Supports game version 0.7.6.9.

### TRBarrels (2.2.1), TRAutoloader (2.2.1)
- Compatibility with the game's latest obfuscation pass. The FoodInstance aging-level member (renamed again, still a property with the same 0/2/3/4 values) and the cached-price field were re-resolved; no behavior change.

## 2.2.0

Supports game version 0.7.6.6.

### All mods
- Updated for the game's latest obfuscation pass. The obfuscated members the plugins hardcode were renamed and re-resolved, and the audit script now tracks them as canaries so the next game update flags them by name.
- All UI refresh and scan intervals are 2 seconds. The faster loops caused periodic stutter.
- Non-interactive UI graphics no longer have `raycastTarget`, so the mod windows stop intercepting clicks meant for the game underneath. Sliders and checkboxes keep working because the check walks up to parent objects that handle input.

### TRStats
- Cheats no longer persist across game restarts. Every launch starts at vanilla (neutral sliders, toggles off), so a session's 1x really means 1x instead of compounding on whatever the last session applied.
- The Reset button restores true vanilla values, including barworker serve timing (previously it forced 2 seconds). Serve speed is captured when engaged and restored exactly; it is also no longer re-applied behind your back on scene changes.
- Removed a per-frame cursor override that made the hardware cursor flash.

### TRBarrels
- Fixed the aging stage showing Unaged for finished barrels (a Grand Reserve read as Unaged). The stage now comes from the food's own aging-level value, the same one the game uses for the (Young)/(Reserve)/(Grand Reserve) name suffix, instead of estimating from the barrel timer, which reads zero once aging completes. Stage labels now match the game exactly: Unaged, Young, Reserve, Grand Reserve.
- The percentage column keeps the live timer number while a barrel is actively aging, and shows 100% for finished ones.

### TRAutoloader
- Updated the obfuscated price-field lookup for the game update (item valuation for smart-fill).

## 2.1.0

### TRStats
- Added **Serve Speed** slider (1-25 seconds) to the BAR section of F4. Controls how long barworkers take per serve.
- Added **Customer Speed** slider (0.1x-3x) to the BAR section. Scales customer eating duration so tables free up faster (lower = faster turnover).

## 2.0.0

### Bug fixes
- Fixed drink duplication: empty-drink-fill used direct slot transfer which bypassed the game's item tracking, causing bartenders to serve without consuming (extra drinks in player and multiplayer inventories). Now uses the game's AddItemInstance path so items are properly registered and consumed on serve.

### Improvements
- Diversity over price: the smart-fill now places a different drink/food in each empty container/slot (tracked by item ID), prioritizing higher-value items but ensuring no two containers get the same item. If the loader only has one type, only one container is filled and the rest stay empty rather than stacking duplicates.

### Aging tracker (TRBarrels)
- Fixed quality items showing wrong aging stage. The stage scanner was picking up int properties from the item (including quality properties, e.g. "two dots" = value 2) and interpreting them as aging stages, showing unaged quality items as "Young" or "Normal". Now computes aging progress from the barrel's timer FIRST, and only scans item properties for stage if the item is actually aging (progress > 0). Unaged items always show "Unaged".

### Performance
- TRBar: cached the per-item reflection that walks the type hierarchy for the `item` field on every tap and food item each update cycle (GetItemName and IsSpecialItem). The FieldInfo is now looked up once per runtime type and reused, and the `nameId` / `id` fields on Item are cached statically. This eliminates the most frequent reflection in the bar tracker.
- Other mods assessed: TRAutoloader already caches the zone-manager singleton, price fields, and clone methods; TRTracker uses a singleton cache cleared on scene load; TRStats and TRBarrels are light.
- TRAutoloader: removed the dead "observed drink cap" cluster (`_observedDrinkCaps`, `RememberObservedDrinkCap`, `GetObservedDrinkCap`). `GetDrinkTargetMax` stopped reading it in 1.0.9, so the store was being written but never consumed.
- TRAutoloader: removed the dead `Reset()` method (never called; `NotifySceneLoaded` already does the same cache clears).
- Compiler sweep across all mods confirmed no unused fields or locals remain.

### Performance
- TRTracker: the 0.25s refresh no longer re-resolves its reflected members every tick. The WorldTime type lookup and the TavernReputation level, TavernManager heat, and TavernManager dirt property lookups (each of which iterated every member of the type via FindInstancePropertyByType) are now cached after first use, removing that iteration from the hot path.

### Cheats
- "Fill Animal Water" is now "Care for Animals" and also fills food troughs (AnimalFeederFood and AnimalFeederChicken) up to each feeder's max using its allowed food. A reflection-based item factory (finds the no-arg ItemInstance method on Item) is used so the obfuscated factory name does not matter, and each feeder is guarded so a bad one cannot abort the rest.

### Bar tracker (TRBar)
- Flow rate is now refill-tolerant: when a tap's quantity goes up (a refill by the autoloader or a restock), the baseline resyncs without zeroing the measured rate, so drinks still being served keep showing a flow instead of dropping to 0.
- Added a food flow rate (per minute) shown next to each food's quantity, tracked the same refill-tolerant way.
- Event-special items (halloween food while halloween is active) are highlighted in orange in both the taps and food lists.

### Autoloader
- Smart-fill for empty slots. When a drink dispenser/keg target slot or a bar-menu food slot is empty, the loader now fills it by priority: event-special items first (halloween food while halloween is active), then the highest-revenue item from the loader. Non-empty dispensers and slots keep the "top off the same item, never mix" rule. Event-active is detected via the HalloweenEvent in-scene singleton (cached for 10s).
- Multiplayer sync. In multiplayer the loader now runs only on the host (master client) and propagates its transfers to the other player: food/bar-menu moves use the container online flag, and direct drink-slot writes push via OnlineSlotsManager.SendSlot. Single-player is unchanged. Needs multiplayer testing.

## 2026-07-10 (3)

### TRStats 1.3.4

- The "Fill Animal Water" button now also tops off hen-house water feeders (AnimalFeederWaterHenHouse), which have no public fill method. It sets currentAmount to the max for the feeder's level and refreshes the sprite. Standard water bowls and hen houses are both handled with per-feeder error guards, so a farm with only one type (or neither) is fine.

## 2026-07-10 (2)

### TRStats 1.3.3

- Added a "Fill Animal Water" cheat button to the F4 panel. It tops off every animal water feeder (AnimalFeederWater) to its max in one click, covering cows, sheep, pigs, and chickens that use a standard water bowl. Food feeders and hen-house water are not yet covered (they need per-animal food items and a separate fill path).

## 2026-07-10

### TRStats 1.3.2

- Fixed the infinite-water cheat for pet and animal water bowls. Filling a cat/dog bowl or hen-house water feeder consumes a water bucket via AnimalFeeder.CanFillWithWater, which the previous Well/Crafter patches did not cover. When infinite water is on, that method is now skipped so the bowl fills and the bucket is kept.

## 2026-07-09

### TRAutoloader 1.2.0

- Fixed food not loading and a recurring lag spike. A stale compatibility cache made the loader keep trying to add a food that no longer fit the bar menu (it spammed "cannot fit Pescado Asado" every tick and blocked all food). The cache is removed so fit is checked fresh each time.
- Raised the per-tick caps (drink targets, drink units, food moves) so more dispensers and kegs fill per tick instead of one at a time. Unity requires all game-object access on the main thread, so true background threading is not safe; raising the caps is how the loader attends multiple kegs in the same tick.
- Verbose debug logging is off by default (still available via Debug / VerboseDrinkLog) and the log clears on each launch. Only event-level lines (loads, assignments, errors) remain.
- Added a rolling "recent actions" feed to the F5 panel.

### TRStats 1.3.1

- Added diagnostics for the infinite-water cheat (logs the patch target counts and when the bucket patches fire) so we can confirm whether they attach and fire after the game update.

## 2026-07-08 (4)

### TRAutoloader 1.1.4

- Fixed wine kegs still not filling. They sit in unzoned bar space (zone=none), so even the relaxed "any tavern zone" check skipped them. The zone requirement is dropped entirely: any active drink dispenser is now eligible, and the existing "only top off dispensers that already hold a drink" rule still prevents unwanted fills.

## 2026-07-08 (3)

### TRAutoloader 1.1.3

- Fixed wine kegs (and other drink dispensers) not filling when placed outside the dining room zone. The loader only filled dispensers in the dining room, but kegs are often placed in the bar area, which is zoned separately. It now fills any dispenser that is inside a tavern zone.
- Enriched the verbose skip log so a skipped dispenser reports its type (tap or keg), its zone, and the drink it holds.

## 2026-07-08 (2)

### TRAutoloader 1.1.2

- The debug log now appends across game restarts instead of wiping on each launch, so test data is not lost between sessions while drink loading is being diagnosed. No loading behavior change.

## 2026-07-08

### TRAutoloader 1.1.1

- Fixed drinks not transferring into dispensers. The loader was using the game's AddItemInstance path for beer taps, but the dispenser's item filters reject cloned items there (it returns null even when the slot has room), so nothing moved. All dispensers (taps, kegs, and bar barrels) now use direct slot transfer, topping off by incrementing the existing drink's stack, which is how the game itself fills dispensers.

## 2026-07-07 (6)

### TRAutoloader 1.1.0

- Fixed the drink cap. The loader was capping some dispensers at the per-slot maxStack (for example cider at 10) instead of the dispenser's own maxStack (30, what every bar dispenser actually holds and what AddItemInstance accepts). Partially filled dispensers now top off to the full 30.
- Added a verbose entry log for each drink target so silent skips (for example a dispenser with a null slot) are visible in the trace.

## 2026-07-07 (5)

### TRAutoloader 1.0.9

- Fixed partially-filled dispensers never topping off. The autoloader kept a "learned capacity" per dispenser that locked in after a single failed add (for example, cider stuck at 10), then treated the dispenser as permanently full. That learned cap is no longer used; the loader now relies on the slot and item max values, and the compatibility cooldown already prevents re-trying genuinely full dispensers.
- Verbose log now prints the current count and max when a dispenser is reported full, to confirm the cap.

## 2026-07-07 (4)

### TRAutoloader 1.0.8

- Fixed drinks not transferring even when the loader had them. The autoloader was filling empty dispensers with whatever drink was already active elsewhere (for example, beer into an empty wine tap), so it would never put the intended drink back. It now only tops off dispensers that already hold a drink: leave a drink in a dispenser and the autoloader keeps it stocked from the loader; empty dispensers are left alone.
- Verbose drink logging is forced on for this build so the per-target trace is captured for confirmation.

## 2026-07-07 (3)

### TRAutoloader 1.0.7

- The F5 panel now lists the distinct drinks held by each assigned loader (food and drink), so you can see exactly which drinks the loader you assigned actually contains. This makes it obvious when a dispenser is not filling because the drink it holds is not in the assigned loader (for example, a cider dispenser when the loader holds only wine and beer).

## 2026-07-07 (2)

### Window title renames

- TRTracker window: "TAVERN TRACKER" -> "TR TAVERN TRACKER"
- TRBarrels window: "AGING STATS" -> "TR AGING TRACKER"
- TRBar window: "TR BAR" -> "TR BAR TRACKER"
- TRStats window: "TR STATS" -> "TR CHEATS"
- TRAutoloader window title unchanged.

### TRAutoloader 1.0.6

- Added an always-on (throttled) diagnostic for drink loading. When a target finds no source, the log now names the drink it wanted and lists every loader slot with its item type, so it is clear whether the wanted drink is present and whether it is being excluded (for example wine held as kegs rather than loose bottles). Runs without verbose mode.

## 2026-07-07

### TRAutoloader 1.0.5

- Verbose drink logging is now a config toggle (Debug / VerboseDrinkLog, default off) instead of a hardcoded flag, so the trace can be turned back on for diagnosis without a rebuild. Default off removes the logging lag.
- No behavior change to loading. Diagnosis showed the loader is working correctly: dispensers only fill when the loader holds the same drink they already contain, so they never mix drinks. A tap holding a drink that is not in the loader is skipped on purpose.

## 2026-07-06 (5)

### TRAutoloader 1.0.4

- Restored drink loading. The 1.0.3 change to skip the item clone broke it, because the game rejects a still-slotted item in its fit check. The clone is back.
- Added a food compatibility cache so food fit checks only clone once per item and target, then reuse the result. Lowered the per-tick drink cap (12 to 8) to spread moves across ticks.
- Verbose drink logging is on for this build so the per-target trace lands in the log. Expect a little extra lag from the logging.

### TRTracker 1.3.4

- Debug build for the still-missing tracker window. The plugin now also creates the manager on scene loads (not only in Awake), and logs the manager lifecycle, the plugin Awake completion, the scene hook, and the first Update. This should show exactly when and whether the manager gets created.

## 2026-07-06 (4)

### TRTracker 1.3.3

- Fixed the tracker window never appearing. Diagnostic logging showed the manager GameObject was destroyed during the bootstrap scene change before it ever started (OnDestroy fired, Start did not). The plugin now recreates the manager from its own Update loop once a real scene is active, which reliably survives.

### TRAutoloader 1.0.3

- Reduced the per-tick lag. Container.CanFitItems is a read-only check, so the loader no longer clones items just to test whether they fit. That clone was the main cost during source selection on every tick.
- Halved the per-tick drink cap (24 to 12) so item moves spread out over more ticks instead of spiking one frame.

## 2026-07-06 (3)

### TRAutoloader 1.0.2

- Fixed drinks not loading: kegs/service barrels (non-beer-tap dispensers) keep their drink in `slots[1]`, but the loader was filling `slots[0]` for every dispenser. It now targets `slots[1]` for kegs and `slots[0]` for beer taps (matching how the game itself fills them), and kegs are back on the direct-slot transfer path.

### TRTracker 1.3.2

- Diagnostic build to locate the missing tracker window: logs the manager Start/CreateUI result, OnDestroy, and first Update so we can see whether the panel is created and whether something destroys it. Also bumped the canvas sort order (100 -> 104) so it can't sit behind the other mod windows.

## 2026-07-06 (2)

### TRAutoloader 1.0.1

- Fixed the loader panel overlapping its own title bar, which made it look broken and blocked dragging. Content is now anchored below the header so the header is always grabbable.
- Added an "Auto-Loading Enabled" master toggle (top of the panel, also in config as `Autoloaders/Enabled`) so loading can be paused without clearing loader assignments; state is shown in the status line.
- Fixed kegs (non-beer-tap drink dispensers) not loading. They now use the same add-path as beer taps instead of the failing direct-slot path.
- Relaxed the food loader so it stocks the bar menu from any room (it was previously rejected unless placed in the dining room).

## 2026-07-06

### TRAutoloader 1.0.0

- Split the auto food/drink loader out of TRStats into its own standalone plugin (`com.lolaiur.trautoloader`, toggle **F5**).
- Optimized the loader tick to remove the per-tick reflection storms that dragged game performance:
  - Cached the `TavernZonesManager` singleton instead of re-resolving it via reflection on every dispenser and barrel zone check (previously the dominant per-tick cost).
  - Wired up the compatibility cache so drink-source compatibility probes skip the reflection item clone on the hot path.
  - Cached the obfuscated price field per item type instead of walking the type hierarchy for every candidate each tick.
- Added a compact loader panel (assign/clear food and drink loaders, interval, live status).

### TRStats 1.3.0

- Removed the autoloader (now shipped as TRAutoloader). The autoloader config keys (`FoodLoaderGuid`, `DrinkLoaderGuid`, `IntervalSeconds`) moved from `com.trstats.mod.cfg` to `com.lolaiur.trautoloader.cfg`. Reassign your loaders once after updating.

## 2026-04-10

### TRTracker 1.3.0

- Rebuilt against the current Traveler's Rest assemblies after the latest obfuscation changes.
- Replaced fragile singleton lookups with more resilient runtime reflection where needed.
- Moved the tavern-open hook to the live `get_open` accessor.
- Reduced tracker UI refresh frequency to cut hot-path reflection and UI churn.
- Improved UI interaction by bringing the window to the front on click or drag.
- Updated the tracker window title and log version strings.

### TRBar 1.3.0

- Rebuilt against the current game assemblies and updated tavern-open access to the current runtime shape.
- Collapsed the bar UI into a single managed refresh coroutine to avoid duplicate loops.
- Reduced per-update work by caching the coroutine and only refreshing on the configured interval.
- Normalized the canvas to screen-space overlay for more predictable layering.
- Added bring-to-front behavior so the bar window can be focused without moving other windows first.
- Spread the default window position to reduce overlap with other mod panels.
- Updated the bar window title and log version strings.

### TRBarrels 1.3.0

- Rebuilt against the current game assemblies and replaced the old static world-time property lookup with type-based runtime lookup.
- Replaced the expensive broad `FindObjectsOfType<MonoBehaviour>()` sweep with targeted aging-barrel discovery.
- Split barrel scanning from list refresh timing so discovery runs less often than UI updates.
- Normalized the canvas to screen-space overlay for more predictable layering.
- Added bring-to-front behavior so the barrels window can be focused directly.
- Spread the default window position to reduce overlap with other mod panels.
- Updated the barrels window title and version strings.

### TRStats 1.1.0

- Rebuilt against the current game assemblies and updated crop, fuel, and common-reference access for the latest obfuscation pass.
- Replaced brittle private method-name patches with dynamic target resolution for bucket/well behavior.
- Collapsed the stats UI into a single managed refresh coroutine to avoid duplicate loops.
- Throttled info text updates instead of rebuilding them every frame.
- Added bring-to-front behavior so the stats window no longer permanently blocks lower windows.
- Updated the stats window title, plugin version constant, and log version strings.

### Tooling and Workflows

- Replaced the old dump-only obfuscation audit with a live assembly audit script.
- Updated validation checks for the current plugin versions and added TRStats source validation.
- Updated release workflow packaging and release notes metadata to include TRStats and the tracked `build` output directory.
