# Obfuscation Audit - 2026-12-19 (Game v0.7.7.6.1)

Checked against the installed game assembly and freshly decompiled source:

- Assembly: `C:\Games\Steam\steamapps\common\Travellers Rest\Windows\TravellersRest_Data\Managed\Assembly-CSharp.dll`
- Reference dump: `C:\j0sh\projects\tr-dis`
- Detected game version: **v0.7.7.6.1** (verified live from `Player.log` / `VersionNumberManager`)

## Broken Canaries Found & Resolved

1. **`TRBarrels` — `FoodInstance` aging-level property**
   - `0.7.6.12`: `JBLCDOEDODA`
   - `0.7.7.6`: `FGAHADLHIDO` (`public int FGAHADLHIDO`, backing field `KMJNHJJKLNF`, clamps `value > 4`)
   - **Hardening added**: `AgingLevelAccessor` tries `FGAHADLHIDO` first and falls back to IL inspection of `FoodInstance` `int` property setters clamping at `4` (`ldc.i4.4` without `ldc.i4.5`, distinguishing it from quality `HHCNOKPOJBN` which clamps `0..5`), then binds a compiled `Func<FoodInstance, int>` delegate.

2. **`TRAutoloader` — `FoodInstance` cached-price field**
   - `0.7.6.12`: `KEPEKHAMHBI`
   - `0.7.7.6`: `CFFANFCMBPL` (`protected Price CFFANFCMBPL`)
   - **Hardening added**: `GetCachedPriceField` checks `CFFANFCMBPL` first and falls back to `FastReflection.FindInstanceFieldOfType(type, typeof(Price))` (the sole `Price` field on `FoodInstance`).

3. **`TRStats` — `MinePiecePool` prewarm compatibility patch**
   - In `0.7.7.6`, `MinePiecePool.Awake()` now runs a gradual coroutine (5 pieces per frame) and checks a `bool` flag (`DFGLDKJJGEN`) inside `MinePiecePool.Get` before falling back to synchronous prewarm.
   - `MinePiecePoolPatches` now sets the `bool` prewarm-started field (resolved by type) to `true` when skipping prewarm so `MinePiecePool.Get` stays lazy.

## New Direct / Event-Driven APIs Verified (43/43 Passed)

- `Money.GetGold()`, `Money.GetSilver()`, `Money.GetCopper()`
- `TavernReputation.GetMilestone()`, `TavernReputation.GetReputationExp()`, `TavernReputation.GetReputationExpMax()`
- `DrinkDispensersManager.allDrinkDispensers` + static singleton field
- `BanquetDrinksManager.instance` + `banquetBarrels`
- `Trends.HasUnlockedTrends()`, `Trends.IsTrendingMeal(Food)`, `Trends.IsUnpopularTrendingMeal(Food)` + static singleton field
- `AgingBarrel.OnEnable()`, `AgingBarrel.OnDisable()`
- `CustomerStateEatingAtTable.EnterState(bool)` + `CustomerStateBase` `Customer` field
- `Barworker.Start()`, `Barworker.OnDestroy()` + static singleton field
- `Employee.Start()`, `Employee.OnDestroy()`
- `FertileSoil.ChangeCropAppearanceIfWatered()`
- `Container.CanFitItems(ItemInstance, int)` (verified read-only) & `Container.AddItemInstances(...)`

Run `.\scripts\audit-obfuscation.ps1` or `.\tests.ps1` after any future game update to verify all 43 checks.
