using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BepInEx.Configuration;
using System.Reflection;
using TRShared;

namespace TRStats
{
    /// <summary>
    /// Harmony patches for modifying game stats, cheats, and event-driven staff/customer hooks.
    /// All obfuscation-resilient reflection and structural IL patch-target discovery live in
    /// Shared/TRGameBindings.cs (cataloged in game-bindings.json).
    /// </summary>
    public static class Patches
    {
        public static ConfigEntry<float> EmployeeWorkAvoidanceMultiplier;
        public static ConfigEntry<float> CustomerPatienceMultiplier;

        // Cached hot-path values kept in sync with ConfigEntry values.
        internal static bool InfiniteCoalActive;
        internal static bool InfiniteMagicFuelActive;
        internal static bool InfiniteWaterActive;
        internal static int ExtraCustomerCapacityValue;
        internal static float PriceModifierValue;
        internal static float CustomerSpeedValue = 1.0f;
        internal static float WorkAvoidanceValue = 1.0f;

        private static CommonReferences _cachedCommonRefs;

        public static void InitializeConfig(ConfigFile config)
        {
            EmployeeWorkAvoidanceMultiplier = config.Bind("Employees", "WorkAvoidanceMultiplier", 1.0f,
                new ConfigDescription("Employee work avoidance time multiplier (lower = less slacking)",
                    new AcceptableValueRange<float>(0.1f, 3.0f)));

            CustomerPatienceMultiplier = config.Bind("Customers", "PatienceMultiplier", 1.0f,
                new ConfigDescription("Customer patience multiplier (higher = more patient)",
                    new AcceptableValueRange<float>(0.5f, 5.0f)));
        }

        public static void SyncCachedConfig()
        {
            InfiniteCoalActive = Plugin.InfiniteCoal != null && Plugin.InfiniteCoal.Value;
            InfiniteMagicFuelActive = Plugin.InfiniteMagicFuel != null && Plugin.InfiniteMagicFuel.Value;
            InfiniteWaterActive = Plugin.InfiniteWater != null && Plugin.InfiniteWater.Value;
            ExtraCustomerCapacityValue = Plugin.ExtraCustomerCapacity != null ? Plugin.ExtraCustomerCapacity.Value : 0;
            PriceModifierValue = Plugin.PriceModifier != null ? Plugin.PriceModifier.Value : 0f;
            CustomerSpeedValue = Plugin.CustomerSpeedMultiplier != null ? Plugin.CustomerSpeedMultiplier.Value : 1.0f;
            WorkAvoidanceValue = EmployeeWorkAvoidanceMultiplier != null ? EmployeeWorkAvoidanceMultiplier.Value : 1.0f;
        }

        public static void ClearSceneCaches()
        {
            _cachedCommonRefs = null;
        }

        internal static CommonReferences GetCommonReferences()
        {
            if (_cachedCommonRefs != null) return _cachedCommonRefs;
            _cachedCommonRefs = GameBindings.GetCommonReferences();
            return _cachedCommonRefs;
        }

        public static void LogPatchDiagnostics()
        {
            try
            {
                int well = 0;
                foreach (MethodBase m in GameBindings.FindWellWaterMethods()) well++;
                int crafter = 0;
                foreach (MethodBase m in GameBindings.FindCrafterReturnBucketMethods()) crafter++;
                int crafterFuel = 0;
                foreach (MethodBase m in GameBindings.FindFuelWriters(typeof(Crafter))) crafterFuel++;
                int bookFuel = 0;
                foreach (MethodBase m in GameBindings.FindFuelWriters(typeof(MagicBookStand))) bookFuel++;
                ModLog.WriteLine(Plugin.LogPath,
                    "[Diag] Patch targets: well=" + well
                    + " crafterBucket=" + crafter
                    + " crafterFuel=" + crafterFuel
                    + " bookStandFuel=" + bookFuel
                    + " | Bindings: " + GameBindings.FormatResolvedSummary());
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(Plugin.LogPath, "diag", "[Diag] error: " + ex.Message, 30f);
            }
        }

        [HarmonyPatch(typeof(TavernReputation))]
        public static class TavernReputationPatches
        {
            [HarmonyPatch("GetPerksBonus")]
            [HarmonyPostfix]
            public static void GetPerksBonus_Postfix(ref int __result)
            {
                if (ExtraCustomerCapacityValue != 0)
                {
                    __result += ExtraCustomerCapacityValue;
                }
            }
        }

        [HarmonyPatch(typeof(Money))]
        public static class MoneyPatches
        {
            [HarmonyPatch("GetPlusPricesSatisfaction")]
            [HarmonyPostfix]
            public static void GetPlusPricesSatisfaction_Postfix(ref float __result)
            {
                if (PriceModifierValue != 0f)
                {
                    __result += PriceModifierValue;
                }
            }
        }

        /// <summary>
        /// Tracks live Employee instances and applies work avoidance multipliers both on spawn and
        /// live when the slider is moved, preserving each employee's vanilla values for Reset.
        /// </summary>
        [HarmonyPatch(typeof(Employee))]
        public static class EmployeePatches
        {
            [HarmonyPatch("Start")]
            [HarmonyPostfix]
            public static void Start_Postfix(Employee __instance)
            {
                if (__instance == null) return;
                StatsManager.RegisterEmployee(__instance);
            }

            [HarmonyPatch("OnDestroy")]
            [HarmonyPostfix]
            public static void OnDestroy_Postfix(Employee __instance)
            {
                if (__instance == null) return;
                StatsManager.UnregisterEmployee(__instance);
            }
        }

        /// <summary>
        /// Event-driven barworker tracking. Eliminates the periodic FindObjectsOfType&lt;Barworker&gt;
        /// scene scan while ensuring newly hired barworkers pick up the active serve speed immediately.
        /// </summary>
        [HarmonyPatch(typeof(Barworker))]
        public static class BarworkerPatches
        {
            [HarmonyPatch("Start")]
            [HarmonyPostfix]
            public static void Start_Postfix(Barworker __instance)
            {
                if (__instance == null) return;
                StatsManager.RegisterBarworker(__instance);
            }

            [HarmonyPatch("OnDestroy")]
            [HarmonyPostfix]
            public static void OnDestroy_Postfix(Barworker __instance)
            {
                if (__instance == null) return;
                StatsManager.UnregisterBarworker(__instance);
            }
        }

        /// <summary>
        /// Event-driven customer eating speed hook. Scales currentFinishEatTime exactly once when a
        /// customer begins eating instead of polling FindObjectsOfType&lt;Customer&gt; every second
        /// (which also caused exponential compounding on remaining eat time).
        /// </summary>
        [HarmonyPatch(typeof(CustomerStateEatingAtTable))]
        public static class CustomerEatingPatches
        {
            [HarmonyPatch("EnterState")]
            [HarmonyPostfix]
            public static void EnterState_Postfix(CustomerStateEatingAtTable __instance)
            {
                float mult = CustomerSpeedValue;
                if (mult >= 0.99f && mult <= 1.01f) return;
                if (__instance == null) return;

                try
                {
                    Customer customer = GameBindings.GetStateCustomer(__instance);
                    if (customer == null) return;
                    float remaining = customer.currentFinishEatTime - Time.time;
                    if (remaining > 0f)
                    {
                        customer.currentFinishEatTime = Time.time + Mathf.Max(0.5f, remaining * mult);
                    }
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(Fireplace))]
        public static class FireplacePatches
        {
            private static float _savedFuel;

            [HarmonyPatch("Update")]
            [HarmonyPrefix]
            public static void Update_Prefix(Fireplace __instance)
            {
                if (InfiniteCoalActive)
                {
                    _savedFuel = __instance.currentFuel;
                }
            }

            [HarmonyPatch("Update")]
            [HarmonyPostfix]
            public static void Update_Postfix(Fireplace __instance)
            {
                if (InfiniteCoalActive && __instance.currentFuel < _savedFuel)
                {
                    __instance.currentFuel = _savedFuel;
                }
            }
        }

        internal static class FuelHosts
        {
            internal static void BlockSpend(FieldInfo fuelField, object host, ref int newFuel)
            {
                if (fuelField == null || host == null) return;
                try
                {
                    int current = (int)fuelField.GetValue(host);
                    if (newFuel < current) newFuel = current;
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(Crafter))]
        public static class CrafterPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return GameBindings.FindFuelWriters(typeof(Crafter));
            }

            [HarmonyPrefix]
            public static void FuelWrite_Prefix(Crafter __instance, ref int __0)
            {
                if (__instance == null) return;
                bool active = __instance.arcaneCrafter ? InfiniteMagicFuelActive : InfiniteCoalActive;
                if (!active) return;
                FuelHosts.BlockSpend(GameBindings.CrafterFuelField, __instance, ref __0);
            }
        }

        [HarmonyPatch(typeof(MagicBookStand))]
        public static class MagicBookStandPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return GameBindings.FindFuelWriters(typeof(MagicBookStand));
            }

            [HarmonyPrefix]
            public static void FuelWrite_Prefix(MagicBookStand __instance, ref int __0)
            {
                if (!InfiniteMagicFuelActive) return;
                FuelHosts.BlockSpend(GameBindings.MagicBookStandFuelField, __instance, ref __0);
            }
        }

        [HarmonyPatch(typeof(Well))]
        public static class WellPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return GameBindings.FindWellWaterMethods();
            }

            [HarmonyPrefix]
            public static bool EmptyBuckets_Prefix(ref bool __result)
            {
                if (InfiniteWaterActive)
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }

        [HarmonyPatch(typeof(Crafter))]
        public static class CrafterWaterPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return GameBindings.FindCrafterReturnBucketMethods();
            }

            [HarmonyPrefix]
            public static void ReturnBucket_Prefix(ref ItemAmount __1)
            {
                if (!InfiniteWaterActive) return;

                CommonReferences commonReferences = GetCommonReferences();
                if (commonReferences != null &&
                    commonReferences.bucketItem != null &&
                    commonReferences.bucketOfWaterItem != null &&
                    __1.item != null &&
                    string.Equals(__1.item.nameId, commonReferences.bucketItem.nameId, StringComparison.Ordinal))
                {
                    __1.item = commonReferences.bucketOfWaterItem;
                }
            }
        }

        [HarmonyPatch(typeof(AnimalFeeder), "CanFillWithWater")]
        public static class AnimalFeederWaterPatches
        {
            [HarmonyPrefix]
            public static bool CanFillWithWater_Prefix(ref bool __result)
            {
                if (InfiniteWaterActive)
                {
                    __result = true;
                    return false;
                }
                return true;
            }
        }

        /// <summary>
        /// Optionally skips MinePiecePool up-front prewarming during Gameplay scene load and marks
        /// the pool's prewarm flag initialized so MinePiecePool.Get allocates lazily without
        /// triggering a synchronous prewarm stall later.
        /// </summary>
        [HarmonyPatch(typeof(MinePiecePool), "Awake")]
        public static class MinePiecePoolPatches
        {
            [HarmonyPrefix]
            public static bool Awake_Prefix(MinePiecePool __instance)
            {
                if (Plugin.SkipMinePiecePoolPrewarm == null || !Plugin.SkipMinePiecePoolPrewarm.Value) return true;
                if (__instance == null) return true;

                try
                {
                    MinePiecePool._instance = __instance;
                    if (GameBindings.MinePoolPrewarmFlagField != null)
                    {
                        GameBindings.MinePoolPrewarmFlagField.SetValue(__instance, true);
                    }
                    SeedPoolDictionary(__instance);
                    ModLog.WriteLine(Plugin.LogPath, "[Compat] Skipped MinePiecePool prewarm during save load.");
                    return false;
                }
                catch (Exception ex)
                {
                    ModLog.WriteErrorThrottled(Plugin.LogPath, "minepool", "[Compat] MinePiecePool skip failed: " + ex.Message, 30f);
                    return true;
                }
            }

            private static void SeedPoolDictionary(MinePiecePool pool)
            {
                if (GameBindings.MinePoolDictionaryField == null || pool.poolPieces == null) return;

                Dictionary<int, Queue<MinePiece>> dictionary =
                    GameBindings.MinePoolDictionaryField.GetValue(pool) as Dictionary<int, Queue<MinePiece>>;
                if (dictionary == null)
                {
                    dictionary = new Dictionary<int, Queue<MinePiece>>();
                    GameBindings.MinePoolDictionaryField.SetValue(pool, dictionary);
                }

                for (int i = 0; i < pool.poolPieces.Length; i++)
                {
                    MinePiece piece = pool.poolPieces[i];
                    if (piece == null) continue;
                    int key = GameBindings.GetMinePieceId(piece);
                    if (!dictionary.ContainsKey(key)) dictionary[key] = new Queue<MinePiece>();
                }
            }
        }
    }
}
