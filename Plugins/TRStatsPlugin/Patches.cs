using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using BepInEx.Configuration;
using System.Reflection;
using System.Reflection.Emit;
using TRShared;

namespace TRStats
{
    internal static class PatchTargetFinder
    {
        private static readonly OpCode[] OneByteOpCodes = new OpCode[0x100];
        private static readonly OpCode[] TwoByteOpCodes = new OpCode[0x100];

        static PatchTargetFinder()
        {
            foreach (FieldInfo field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                OpCode op = (OpCode)field.GetValue(null);
                ushort value = (ushort)op.Value;
                if (value < 0x100) OneByteOpCodes[value] = op;
                else if ((value & 0xff00) == 0xfe00) TwoByteOpCodes[value & 0xff] = op;
            }
        }

        public static IEnumerable<MethodBase> FindWellWaterMethods()
        {
            foreach (MethodInfo method in typeof(Well).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.ReturnType != typeof(bool)) continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1 || parameters[0].ParameterType != typeof(int)) continue;

                if (MethodReferences(method, "CommonReferences", "bucketItem") &&
                    MethodReferences(method, "CommonReferences", "bucketOfWaterItem"))
                {
                    yield return method;
                }
            }
        }

        public static IEnumerable<MethodBase> FindCrafterReturnBucketMethods()
        {
            foreach (MethodInfo method in typeof(Crafter).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.ReturnType != typeof(void)) continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 2) continue;
                if (parameters[0].ParameterType != typeof(int) || parameters[1].ParameterType != typeof(ItemAmount)) continue;

                if (MethodReferences(method, "PlayerInventory", "AddItems"))
                {
                    yield return method;
                }
            }
        }

        // Every method on a fuel host that stores to its fuel field with the (int amount, bool sync)
        // shape. The obfuscator emits renamed copies of SetFuel and the game calls several of them,
        // so patching SetFuel by name alone lets part of the spending through.
        public static IEnumerable<MethodBase> FindFuelWriters(Type hostType)
        {
            List<MethodBase> found = new List<MethodBase>();
            foreach (MethodInfo method in hostType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (method.ReturnType != typeof(void)) continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 2) continue;
                if (parameters[0].ParameterType != typeof(int) || parameters[1].ParameterType != typeof(bool)) continue;

                if (MethodStoresField(method, hostType.Name, "fuel")) found.Add(method);
            }

            if (found.Count == 0)
            {
                MethodInfo setFuel = hostType.GetMethod("SetFuel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (setFuel != null) found.Add(setFuel);
            }
            return found;
        }

        private static bool MethodStoresField(MethodInfo method, string declaringTypeName, string fieldName)
        {
            MethodBody body = method.GetMethodBody();
            if (body == null) return false;

            byte[] il = body.GetILAsByteArray();
            Module module = method.Module;
            int index = 0;

            while (index < il.Length)
            {
                OpCode op;
                byte value = il[index++];
                if (value == 0xfe) op = TwoByteOpCodes[il[index++]];
                else op = OneByteOpCodes[value];

                int operandStart = index;
                int operandSize = GetOperandSize(op.OperandType, il, operandStart);

                if (op == OpCodes.Stfld)
                {
                    FieldInfo field = null;
                    try { field = module.ResolveField(BitConverter.ToInt32(il, operandStart)); } catch { }
                    if (field != null &&
                        field.DeclaringType != null &&
                        field.DeclaringType.Name == declaringTypeName &&
                        field.Name == fieldName)
                    {
                        return true;
                    }
                }

                index += operandSize;
            }

            return false;
        }

        private static bool MethodReferences(MethodInfo method, string declaringTypeName, string memberName)
        {
            MethodBody body = method.GetMethodBody();
            if (body == null) return false;

            byte[] il = body.GetILAsByteArray();
            Module module = method.Module;
            int index = 0;

            while (index < il.Length)
            {
                OpCode op;
                byte value = il[index++];
                if (value == 0xfe) op = TwoByteOpCodes[il[index++]];
                else op = OneByteOpCodes[value];

                int operandStart = index;
                int operandSize = GetOperandSize(op.OperandType, il, operandStart);

                if (op.OperandType == OperandType.InlineField ||
                    op.OperandType == OperandType.InlineMethod ||
                    op.OperandType == OperandType.InlineTok)
                {
                    MemberInfo member = null;
                    try
                    {
                        int token = BitConverter.ToInt32(il, operandStart);
                        member = op.OperandType == OperandType.InlineField
                            ? (MemberInfo)module.ResolveField(token)
                            : module.ResolveMember(token);
                    }
                    catch { }

                    if (member != null &&
                        member.DeclaringType != null &&
                        member.DeclaringType.Name == declaringTypeName &&
                        member.Name == memberName)
                    {
                        return true;
                    }
                }

                index += operandSize;
            }

            return false;
        }

        private static int GetOperandSize(OperandType operandType, byte[] il, int index)
        {
            switch (operandType)
            {
                case OperandType.InlineNone:
                    return 0;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    return 1;
                case OperandType.InlineVar:
                    return 2;
                case OperandType.InlineI:
                case OperandType.InlineBrTarget:
                case OperandType.InlineField:
                case OperandType.InlineMethod:
                case OperandType.InlineSig:
                case OperandType.InlineString:
                case OperandType.InlineTok:
                case OperandType.InlineType:
                case OperandType.ShortInlineR:
                    return 4;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    return 8;
                case OperandType.InlineSwitch:
                    return 4 + (BitConverter.ToInt32(il, index) * 4);
                default:
                    return 0;
            }
        }
    }

    /// <summary>
    /// Harmony patches for modifying game stats, cheats, and event-driven staff/customer hooks.
    /// Hot-path patches read plain static fields synced from ConfigEntry values to eliminate
    /// config-wrapper lookups and scene polling on every game frame.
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
            _cachedCommonRefs = FastReflection.GetStaticFieldSingleton<CommonReferences>();
            return _cachedCommonRefs;
        }

        public static void LogPatchDiagnostics()
        {
            try
            {
                int well = 0;
                foreach (MethodBase m in PatchTargetFinder.FindWellWaterMethods()) well++;
                int crafter = 0;
                foreach (MethodBase m in PatchTargetFinder.FindCrafterReturnBucketMethods()) crafter++;
                int crafterFuel = 0;
                foreach (MethodBase m in PatchTargetFinder.FindFuelWriters(typeof(Crafter))) crafterFuel++;
                int bookFuel = 0;
                foreach (MethodBase m in PatchTargetFinder.FindFuelWriters(typeof(MagicBookStand))) bookFuel++;
                ModLog.WriteLine(Plugin.LogPath,
                    "[Diag] Patch targets: well=" + well
                    + " crafterBucket=" + crafter
                    + " crafterFuel=" + crafterFuel
                    + " bookStandFuel=" + bookFuel);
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
            private static readonly FieldInfo StateCustomerField =
                FastReflection.FindInstanceFieldOfType(typeof(CustomerStateBase), typeof(Customer));

            [HarmonyPatch("EnterState")]
            [HarmonyPostfix]
            public static void EnterState_Postfix(CustomerStateEatingAtTable __instance)
            {
                float mult = CustomerSpeedValue;
                if (mult >= 0.99f && mult <= 1.01f) return;
                if (__instance == null || StateCustomerField == null) return;

                try
                {
                    Customer customer = StateCustomerField.GetValue(__instance) as Customer;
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
            internal static readonly FieldInfo CrafterFuel =
                typeof(Crafter).GetField("fuel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            internal static readonly FieldInfo BookStandFuel =
                typeof(MagicBookStand).GetField("fuel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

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
                return PatchTargetFinder.FindFuelWriters(typeof(Crafter));
            }

            [HarmonyPrefix]
            public static void FuelWrite_Prefix(Crafter __instance, ref int __0)
            {
                if (__instance == null) return;
                bool active = __instance.arcaneCrafter ? InfiniteMagicFuelActive : InfiniteCoalActive;
                if (!active) return;
                FuelHosts.BlockSpend(FuelHosts.CrafterFuel, __instance, ref __0);
            }
        }

        [HarmonyPatch(typeof(MagicBookStand))]
        public static class MagicBookStandPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return PatchTargetFinder.FindFuelWriters(typeof(MagicBookStand));
            }

            [HarmonyPrefix]
            public static void FuelWrite_Prefix(MagicBookStand __instance, ref int __0)
            {
                if (!InfiniteMagicFuelActive) return;
                FuelHosts.BlockSpend(FuelHosts.BookStandFuel, __instance, ref __0);
            }
        }

        [HarmonyPatch(typeof(Well))]
        public static class WellPatches
        {
            [HarmonyTargetMethods]
            public static IEnumerable<MethodBase> TargetMethods()
            {
                return PatchTargetFinder.FindWellWaterMethods();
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
                return PatchTargetFinder.FindCrafterReturnBucketMethods();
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
            private static readonly FieldInfo PoolDictionaryField =
                FastReflection.FindInstanceFieldOfType(typeof(MinePiecePool), typeof(Dictionary<int, Queue<MinePiece>>));
            private static readonly FieldInfo PrewarmStartedField =
                FastReflection.FindInstanceFieldOfType(typeof(MinePiecePool), typeof(bool));
            private static readonly FieldInfo MinePieceIdField =
                typeof(MinePiece).GetField("_minePieceID", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            [HarmonyPrefix]
            public static bool Awake_Prefix(MinePiecePool __instance)
            {
                if (Plugin.SkipMinePiecePoolPrewarm == null || !Plugin.SkipMinePiecePoolPrewarm.Value) return true;
                if (__instance == null) return true;

                try
                {
                    MinePiecePool._instance = __instance;
                    if (PrewarmStartedField != null) PrewarmStartedField.SetValue(__instance, true);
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
                if (PoolDictionaryField == null || pool.poolPieces == null) return;

                Dictionary<int, Queue<MinePiece>> dictionary = PoolDictionaryField.GetValue(pool) as Dictionary<int, Queue<MinePiece>>;
                if (dictionary == null)
                {
                    dictionary = new Dictionary<int, Queue<MinePiece>>();
                    PoolDictionaryField.SetValue(pool, dictionary);
                }

                for (int i = 0; i < pool.poolPieces.Length; i++)
                {
                    MinePiece piece = pool.poolPieces[i];
                    if (piece == null) continue;
                    int key = GetMinePieceId(piece);
                    if (!dictionary.ContainsKey(key)) dictionary[key] = new Queue<MinePiece>();
                }
            }

            private static int GetMinePieceId(MinePiece piece)
            {
                if (piece == null) return -1;
                if (MinePieceIdField != null)
                {
                    object val = MinePieceIdField.GetValue(piece);
                    if (val is int) return (int)val;
                }
                return 0;
            }
        }
    }
}
