using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;

// Central durable game-assembly binding hub shared across all 5 TR plugins.
// Every obfuscation-sensitive lookup, structural IL resolver, and compiled hot-path delegate
// lives here instead of being scattered across individual plugins.
//
// Companion referential catalog: game-bindings.json (repo root)
// Live assembly auditor:         scripts/audit-obfuscation.ps1
// One-command update sync tool:  scripts/sync-game-update.ps1
namespace TRShared
{
    public static class GameBindings
    {
        private static readonly BindingFlags AnyInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly BindingFlags DeclaredInstance = AnyInstance | BindingFlags.DeclaredOnly;

        // ============================================================
        // 1. SINGLETONS (O(1) cached static backing fields; never FindObjectOfType)
        // ============================================================
        public static TavernManager GetTavernManager() { return FastReflection.GetStaticFieldSingleton<TavernManager>(); }
        public static TavernServiceManager GetTavernServiceManager() { return FastReflection.GetStaticFieldSingleton<TavernServiceManager>(); }
        public static TavernZonesManager GetTavernZonesManager() { return FastReflection.GetStaticFieldSingleton<TavernZonesManager>(); }
        public static DrinkDispensersManager GetDrinkDispensersManager() { return FastReflection.GetStaticFieldSingleton<DrinkDispensersManager>(); }
        public static HalloweenEvent GetHalloweenEvent() { return FastReflection.GetStaticFieldSingleton<HalloweenEvent>(); }
        public static Trends GetTrends() { return FastReflection.GetStaticFieldSingleton<Trends>(); }
        public static CommonReferences GetCommonReferences() { return FastReflection.GetStaticFieldSingleton<CommonReferences>(); }
        public static Barworker GetBarworkerSingleton() { return FastReflection.GetStaticFieldSingleton<Barworker>(); }

        // ============================================================
        // 2. WORLD TIME (durable type-based static resolution + compiled delegates)
        // ============================================================
        private static bool _worldDateResolved;
        private static Func<GameDate> _getGameDate;
        private static PropertyInfo _gameDateProp;
        private static FieldInfo _gameDateField;

        private static bool _worldMinuteResolved;
        private static Func<ulong> _getWorldMinute;
        private static PropertyInfo _worldMinuteProp;
        private static FieldInfo _worldMinuteField;

        public static bool TryGetGameDate(out GameDate date)
        {
            if (!_worldDateResolved)
            {
                _worldDateResolved = true;
                _gameDateProp = FastReflection.FindStaticPropertyOfType(typeof(WorldTime), typeof(GameDate));
                if (_gameDateProp != null)
                {
                    try
                    {
                        MethodInfo getter = _gameDateProp.GetGetMethod(true);
                        if (getter != null)
                        {
                            _getGameDate = (Func<GameDate>)Delegate.CreateDelegate(typeof(Func<GameDate>), getter);
                        }
                    }
                    catch { }
                }
                if (_getGameDate == null)
                {
                    _gameDateField = FastReflection.FindStaticFieldOfType(typeof(WorldTime), typeof(GameDate));
                }
            }

            if (_getGameDate != null) { try { date = _getGameDate(); return true; } catch { } }
            if (_gameDateProp != null) { try { date = (GameDate)_gameDateProp.GetValue(null, null); return true; } catch { } }
            if (_gameDateField != null) { try { date = (GameDate)_gameDateField.GetValue(null); return true; } catch { } }
            date = default(GameDate);
            return false;
        }

        public static ulong GetTotalWorldMinutes()
        {
            if (!_worldMinuteResolved)
            {
                _worldMinuteResolved = true;
                _worldMinuteProp = FastReflection.FindStaticPropertyOfType(typeof(WorldTime), typeof(ulong));
                if (_worldMinuteProp != null)
                {
                    try
                    {
                        MethodInfo getter = _worldMinuteProp.GetGetMethod(true);
                        if (getter != null)
                        {
                            _getWorldMinute = (Func<ulong>)Delegate.CreateDelegate(typeof(Func<ulong>), getter);
                        }
                    }
                    catch { }
                }
                if (_getWorldMinute == null)
                {
                    _worldMinuteField = FastReflection.FindStaticFieldOfType(typeof(WorldTime), typeof(ulong));
                }
            }

            if (_getWorldMinute != null) { try { return _getWorldMinute(); } catch { } }
            if (_worldMinuteProp != null) { try { return (ulong)_worldMinuteProp.GetValue(null, null); } catch { } }
            if (_worldMinuteField != null) { try { return (ulong)_worldMinuteField.GetValue(null); } catch { } }
            return 0UL;
        }

        // ============================================================
        // 3. TAVERN MANAGER (open state + typed HeatLevel / DirtLevel delegates)
        // ============================================================
        private static readonly FieldInfo TavernOpenField = typeof(TavernManager).GetField("_open", AnyInstance);

        private static bool _tavernEnvResolved;
        private static PropertyInfo _heatProp;
        private static Func<TavernManager, HeatLevel> _getHeatLevel;
        private static PropertyInfo _dirtProp;
        private static Func<TavernManager, DirtLevel> _getDirtLevel;

        private static void EnsureTavernEnvResolved()
        {
            if (_tavernEnvResolved) return;
            _tavernEnvResolved = true;

            _heatProp = FastReflection.FindInstancePropertyOfType(typeof(TavernManager), typeof(HeatLevel));
            if (_heatProp != null)
            {
                try
                {
                    MethodInfo getter = _heatProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        _getHeatLevel = (Func<TavernManager, HeatLevel>)Delegate.CreateDelegate(typeof(Func<TavernManager, HeatLevel>), getter);
                    }
                }
                catch { }
            }

            _dirtProp = FastReflection.FindInstancePropertyOfType(typeof(TavernManager), typeof(DirtLevel));
            if (_dirtProp != null)
            {
                try
                {
                    MethodInfo getter = _dirtProp.GetGetMethod(true);
                    if (getter != null)
                    {
                        _getDirtLevel = (Func<TavernManager, DirtLevel>)Delegate.CreateDelegate(typeof(Func<TavernManager, DirtLevel>), getter);
                    }
                }
                catch { }
            }
        }

        public static bool IsTavernOpen(TavernManager tm)
        {
            if (tm == null || TavernOpenField == null) return false;
            try
            {
                object val = TavernOpenField.GetValue(tm);
                return val is bool && (bool)val;
            }
            catch { return false; }
        }

        public static bool TryGetHeatLevel(TavernManager tm, out HeatLevel heat)
        {
            EnsureTavernEnvResolved();
            if (tm != null)
            {
                if (_getHeatLevel != null) { try { heat = _getHeatLevel(tm); return true; } catch { } }
                if (_heatProp != null) { try { heat = (HeatLevel)_heatProp.GetValue(tm, null); return true; } catch { } }
            }
            heat = default(HeatLevel);
            return false;
        }

        public static bool TryGetDirtLevel(TavernManager tm, out DirtLevel dirt)
        {
            EnsureTavernEnvResolved();
            if (tm != null)
            {
                if (_getDirtLevel != null) { try { dirt = _getDirtLevel(tm); return true; } catch { } }
                if (_dirtProp != null) { try { dirt = (DirtLevel)_dirtProp.GetValue(tm, null); return true; } catch { } }
            }
            dirt = default(DirtLevel);
            return false;
        }

        // ============================================================
        // 4. FOOD INSTANCE (100% durable structural IL + type resolution, ZERO obfuscated names)
        // ============================================================
        private static bool _agingResolved;
        private static PropertyInfo _agingProp;
        private static Func<FoodInstance, int> _getAgingDelegate;

        private static readonly Dictionary<Type, FieldInfo> _priceFieldCache = new Dictionary<Type, FieldInfo>();

        public static string ResolvedAgingMemberName
        {
            get
            {
                EnsureAgingResolved();
                return _agingProp != null ? _agingProp.Name : "<unresolved>";
            }
        }

        public static string ResolvedPriceFieldName
        {
            get
            {
                FieldInfo f = GetCachedPriceField(typeof(FoodInstance));
                return f != null ? f.Name : "<unresolved>";
            }
        }

        // Durable ID: food.aging_level
        // Resolves FoodInstance's obfuscated aging-level property structurally by IL signature:
        // the unique int property whose setter clamps at 4 (ldc.i4.4 = 0x1A) without 5 (ldc.i4.5 = 0x1B,
        // which belongs to quality 0..5). Survives BeeByte renames automatically with zero name lists.
        public static int GetAgingLevel(FoodInstance food)
        {
            if (food == null) return -1;
            EnsureAgingResolved();
            if (_getAgingDelegate != null) { try { return _getAgingDelegate(food); } catch { } }
            if (_agingProp != null) { try { return (int)_agingProp.GetValue(food, null); } catch { } }
            return -1;
        }

        private static void EnsureAgingResolved()
        {
            if (_agingResolved) return;
            _agingResolved = true;

            PropertyInfo prop = FindFoodAgingLevelProperty();
            if (prop == null) return;
            _agingProp = prop;
            try
            {
                MethodInfo getter = prop.GetGetMethod(true);
                if (getter != null)
                {
                    _getAgingDelegate = (Func<FoodInstance, int>)Delegate.CreateDelegate(typeof(Func<FoodInstance, int>), getter);
                }
            }
            catch { }
        }

        public static PropertyInfo FindFoodAgingLevelProperty()
        {
            PropertyInfo[] props = typeof(FoodInstance).GetProperties(DeclaredInstance);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (p.PropertyType != typeof(int) || p.GetIndexParameters().Length != 0) continue;
                MethodInfo getter = p.GetGetMethod(true);
                MethodInfo setter = p.GetSetMethod(true);
                if (getter == null || setter == null) continue;
                if (SetterClampsAtFourOnly(setter)) return p;
            }
            return null;
        }

        private static bool SetterClampsAtFourOnly(MethodInfo setter)
        {
            try
            {
                MethodBody body = setter.GetMethodBody();
                if (body == null) return false;
                byte[] il = body.GetILAsByteArray();
                if (il == null || il.Length == 0 || il.Length > 48) return false;

                bool hasFour = false;
                bool hasFive = false;
                for (int i = 0; i < il.Length; i++)
                {
                    byte op = il[i];
                    if (op == 0x1A) hasFour = true;      // ldc.i4.4
                    else if (op == 0x1B) hasFive = true; // ldc.i4.5
                }
                return hasFour && !hasFive;
            }
            catch { return false; }
        }

        // Durable ID: food.cached_price
        // Resolves FoodInstance's obfuscated cached Price field purely by FieldType == typeof(Price).
        public static bool TryGetCachedPrice(ItemInstance instance, out Price price)
        {
            if (instance != null)
            {
                try
                {
                    FieldInfo field = GetCachedPriceField(instance.GetType());
                    if (field != null)
                    {
                        object boxed = field.GetValue(instance);
                        if (boxed is Price)
                        {
                            price = (Price)boxed;
                            return true;
                        }
                    }
                }
                catch { }
            }
            price = default(Price);
            return false;
        }

        private static FieldInfo GetCachedPriceField(Type type)
        {
            if (type == null) return null;
            FieldInfo field;
            if (_priceFieldCache.TryGetValue(type, out field)) return field;
            field = FastReflection.FindInstanceFieldOfType(type, typeof(Price));
            _priceFieldCache[type] = field;
            return field;
        }

        // ============================================================
        // 5. ITEMS, CONTAINERS & DISPENSERS (unified across all plugins)
        // ============================================================
        private static readonly FieldInfo ItemInstanceItemField = typeof(ItemInstance).GetField("item", AnyInstance);
        private static readonly FieldInfo ItemIdField = typeof(Item).GetField("id", AnyInstance);
        private static readonly FieldInfo DispenserSpriteColorField =
            typeof(DrinkDispenser).GetField("_spriteColor", AnyInstance)
            ?? FastReflection.FindInstanceFieldOfType(typeof(DrinkDispenser), typeof(SpriteColor));
        private static readonly FieldInfo ItemContainerPlaceableField =
            typeof(ItemContainer).GetField("_placeable", AnyInstance)
            ?? FastReflection.FindInstanceFieldOfType(typeof(ItemContainer), typeof(Placeable));
        private static readonly PropertyInfo ItemContainerPlaceableProp =
            FastReflection.FindInstancePropertyOfType(typeof(ItemContainer), typeof(Placeable));
        private static readonly FieldInfo ContainerUIPlaceableField =
            FastReflection.FindInstanceFieldOfType(typeof(ContainerUI), typeof(Placeable));
        private static readonly PropertyInfo[] ContainerUICurrentContainerProps =
            FindAllInstancePropertiesOfType(typeof(ContainerUI), typeof(Container));
        private static readonly MethodInfo PlaceableUniqueIdGetter =
            typeof(Placeable).GetMethod("get_uniqueId", AnyInstance);

        private static readonly Dictionary<Type, MethodInfo> _itemFactoryCache = new Dictionary<Type, MethodInfo>();
        private static readonly Dictionary<string, MethodInfo> _itemCloneCache = new Dictionary<string, MethodInfo>();

        public static Item GetInstanceItem(ItemInstance instance)
        {
            if (instance == null || ItemInstanceItemField == null) return null;
            try { return ItemInstanceItemField.GetValue(instance) as Item; }
            catch { return null; }
        }

        public static int GetItemId(Item item)
        {
            if (item == null || ItemIdField == null) return -1;
            try { return (int)ItemIdField.GetValue(item); }
            catch { return -1; }
        }

        public static int GetItemId(ItemInstance instance)
        {
            return GetItemId(GetInstanceItem(instance));
        }

        // Durable ID: item.factory_method
        // Selects Item's virtual () -> ItemInstance factory method that is actually overridden by
        // concrete subclasses (skipping BeeByte decoy methods on Item).
        public static ItemInstance CreateItemInstance(Item item)
        {
            if (item == null) return null;
            try
            {
                Type itemType = item.GetType();
                MethodInfo factory;
                if (!_itemFactoryCache.TryGetValue(itemType, out factory))
                {
                    factory = FindItemFactoryMethod(itemType);
                    _itemFactoryCache[itemType] = factory;
                }
                if (factory == null) return null;
                return factory.Invoke(item, null) as ItemInstance;
            }
            catch { return null; }
        }

        private static MethodInfo FindItemFactoryMethod(Type itemType)
        {
            Type probeSubtype = (itemType != null && itemType != typeof(Item)) ? itemType : typeof(Food);
            MethodInfo fallback = null;
            MethodInfo[] methods = typeof(Item).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.GetParameters().Length != 0) continue;
                if (!typeof(ItemInstance).IsAssignableFrom(m.ReturnType)) continue;
                if (fallback == null) fallback = m;
                if (!m.IsVirtual) continue;

                MethodInfo derived = probeSubtype.GetMethod(m.Name, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (derived != null && derived.DeclaringType != typeof(Item)) return m;
            }
            return fallback;
        }

        // Durable ID: item.clone_method
        // Selects Item's virtual (ItemInstance) -> ItemInstance clone method overridden by concrete
        // subclasses (skipping BeeByte decoy overloads on base Item).
        public static ItemInstance CloneItemInstance(ItemInstance source)
        {
            if (source == null) return null;
            Item item = GetInstanceItem(source);
            if (item == null) return null;

            try
            {
                MethodInfo cloneMethod = FindItemCloneMethod(item.GetType(), source.GetType());
                if (cloneMethod != null)
                {
                    ItemInstance clone = cloneMethod.Invoke(item, new object[] { source }) as ItemInstance;
                    if (clone != null) return clone;
                }
            }
            catch { }

            return CreateItemInstance(item);
        }

        private static MethodInfo FindItemCloneMethod(Type itemType, Type sourceType)
        {
            if (itemType == null || sourceType == null) return null;
            string key = itemType.FullName + "|" + sourceType.FullName;
            MethodInfo cached;
            if (_itemCloneCache.TryGetValue(key, out cached)) return cached;

            Type probeSubtype = (itemType != typeof(Item)) ? itemType : typeof(Food);
            MethodInfo fallback = null;
            MethodInfo[] baseMethods = typeof(Item).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            for (int i = 0; i < baseMethods.Length; i++)
            {
                MethodInfo m = baseMethods[i];
                if (!typeof(ItemInstance).IsAssignableFrom(m.ReturnType)) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length != 1 || !ps[0].ParameterType.IsAssignableFrom(sourceType)) continue;
                if (fallback == null) fallback = m;
                if (!m.IsVirtual) continue;

                MethodInfo derived = probeSubtype.GetMethod(m.Name, BindingFlags.Public | BindingFlags.Instance, null, new Type[] { ps[0].ParameterType }, null);
                if (derived != null && derived.DeclaringType != typeof(Item))
                {
                    _itemCloneCache[key] = m;
                    return m;
                }
            }

            _itemCloneCache[key] = fallback;
            return fallback;
        }

        public static bool TryGetDispenserSpriteColor(DrinkDispenser dispenser, out SpriteColor color)
        {
            if (dispenser != null && DispenserSpriteColorField != null)
            {
                try
                {
                    object val = DispenserSpriteColorField.GetValue(dispenser);
                    if (val is SpriteColor)
                    {
                        color = (SpriteColor)val;
                        return true;
                    }
                }
                catch { }
            }
            color = default(SpriteColor);
            return false;
        }

        public static Placeable GetContainerPlaceable(ItemContainer container)
        {
            if (container == null) return null;
            try
            {
                if (ItemContainerPlaceableProp != null)
                {
                    Placeable p = ItemContainerPlaceableProp.GetValue(container, null) as Placeable;
                    if (p != null) return p;
                }
                if (ItemContainerPlaceableField != null)
                {
                    Placeable p = ItemContainerPlaceableField.GetValue(container) as Placeable;
                    if (p != null) return p;
                }
            }
            catch { }
            return null;
        }

        public static Container GetCurrentContainer(ContainerUI ui)
        {
            if (ui == null || ContainerUICurrentContainerProps == null) return null;
            for (int i = 0; i < ContainerUICurrentContainerProps.Length; i++)
            {
                PropertyInfo prop = ContainerUICurrentContainerProps[i];
                if (prop == null) continue;
                try
                {
                    Container c = prop.GetValue(ui, null) as Container;
                    if (c != null) return c;
                }
                catch { }
            }
            return null;
        }

        private static PropertyInfo[] FindAllInstancePropertiesOfType(Type ownerType, Type valueType)
        {
            List<PropertyInfo> found = new List<PropertyInfo>(2);
            while (ownerType != null && ownerType != typeof(object))
            {
                PropertyInfo[] props = ownerType.GetProperties(DeclaredInstance);
                for (int i = 0; i < props.Length; i++)
                {
                    if (props[i].PropertyType == valueType &&
                        props[i].GetIndexParameters().Length == 0 &&
                        props[i].GetGetMethod(true) != null)
                    {
                        found.Add(props[i]);
                    }
                }
                ownerType = ownerType.BaseType;
            }
            return found.ToArray();
        }

        public static Placeable GetContainerUIPlaceable(ContainerUI ui)
        {
            if (ui == null || ContainerUIPlaceableField == null) return null;
            try { return ContainerUIPlaceableField.GetValue(ui) as Placeable; }
            catch { return null; }
        }

        public static int GetPlaceableUniqueId(Placeable placeable)
        {
            if (placeable == null || PlaceableUniqueIdGetter == null) return 0;
            try { return (int)PlaceableUniqueIdGetter.Invoke(placeable, null); }
            catch { return 0; }
        }

        // ============================================================
        // 6. FARMING, ANIMALS, CUSTOMERS & MINE PIECE POOL
        // ============================================================
        private static readonly PropertyInfo CropSetterCropProp =
            FastReflection.FindInstancePropertyOfType(typeof(CropSetter), typeof(Crop));
        private static readonly FieldInfo GrowableStateField =
            typeof(Growable).GetField("_currentGrowState", AnyInstance);
        private static readonly FieldInfo AnimalFeederLevelField =
            typeof(AnimalFeeder).GetField("_level", AnyInstance);
        private static readonly FieldInfo CustomerStateCustomerField =
            FastReflection.FindInstanceFieldOfType(typeof(CustomerStateBase), typeof(Customer));

        public static readonly FieldInfo MinePoolDictionaryField =
            FastReflection.FindInstanceFieldOfType(typeof(MinePiecePool), typeof(Dictionary<int, Queue<MinePiece>>));
        public static readonly FieldInfo MinePoolPrewarmFlagField =
            FastReflection.FindInstanceFieldOfType(typeof(MinePiecePool), typeof(bool));
        private static readonly FieldInfo MinePieceIdField =
            typeof(MinePiece).GetField("_minePieceID", AnyInstance);

        public static readonly FieldInfo CrafterFuelField =
            typeof(Crafter).GetField("fuel", AnyInstance);
        public static readonly FieldInfo MagicBookStandFuelField =
            typeof(MagicBookStand).GetField("fuel", AnyInstance);

        public static Crop GetCrop(CropSetter cropSetter)
        {
            if (cropSetter == null || CropSetterCropProp == null) return null;
            try { return CropSetterCropProp.GetValue(cropSetter, null) as Crop; }
            catch { return null; }
        }

        public static void SetGrowableState(Growable growable, int state)
        {
            if (growable == null || GrowableStateField == null) return;
            try { GrowableStateField.SetValue(growable, state); } catch { }
        }

        public static int GetAnimalFeederLevel(AnimalFeeder feeder)
        {
            if (feeder == null || AnimalFeederLevelField == null) return 0;
            try
            {
                object val = AnimalFeederLevelField.GetValue(feeder);
                return val is int ? (int)val : 0;
            }
            catch { return 0; }
        }

        public static Customer GetStateCustomer(CustomerStateBase state)
        {
            if (state == null || CustomerStateCustomerField == null) return null;
            try { return CustomerStateCustomerField.GetValue(state) as Customer; }
            catch { return null; }
        }

        public static int GetMinePieceId(MinePiece piece)
        {
            if (piece == null) return -1;
            if (MinePieceIdField != null)
            {
                try
                {
                    object val = MinePieceIdField.GetValue(piece);
                    if (val is int) return (int)val;
                }
                catch { }
            }
            return 0;
        }

        // ============================================================
        // 7. STRUCTURAL IL PATCH TARGET FINDER (Harmony [HarmonyTargetMethods])
        // ============================================================
        private static readonly OpCode[] OneByteOpCodes = new OpCode[0x100];
        private static readonly OpCode[] TwoByteOpCodes = new OpCode[0x100];

        static GameBindings()
        {
            FieldInfo[] fields = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (int i = 0; i < fields.Length; i++)
            {
                OpCode op = (OpCode)fields[i].GetValue(null);
                ushort value = (ushort)op.Value;
                if (value < 0x100) OneByteOpCodes[value] = op;
                else if ((value & 0xff00) == 0xfe00) TwoByteOpCodes[value & 0xff] = op;
            }
        }

        // Durable ID: stats.well_water_methods
        public static IEnumerable<MethodBase> FindWellWaterMethods()
        {
            MethodInfo[] methods = typeof(Well).GetMethods(DeclaredInstance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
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

        // Durable ID: stats.crafter_bucket_return
        public static IEnumerable<MethodBase> FindCrafterReturnBucketMethods()
        {
            MethodInfo[] methods = typeof(Crafter).GetMethods(DeclaredInstance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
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

        // Durable ID: stats.crafter_fuel_writers / stats.bookstand_fuel_writers
        // Finds every (int, bool) -> void method storing to hostType.fuel (including BeeByte copies).
        public static IEnumerable<MethodBase> FindFuelWriters(Type hostType)
        {
            List<MethodBase> found = new List<MethodBase>();
            if (hostType == null) return found;

            MethodInfo[] methods = hostType.GetMethods(DeclaredInstance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo method = methods[i];
                if (method.ReturnType != typeof(void)) continue;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 2) continue;
                if (parameters[0].ParameterType != typeof(int) || parameters[1].ParameterType != typeof(bool)) continue;

                if (MethodStoresField(method, hostType.Name, "fuel")) found.Add(method);
            }

            if (found.Count == 0)
            {
                MethodInfo setFuel = hostType.GetMethod("SetFuel", AnyInstance);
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
                byte value = il[index++];
                OpCode op = (value == 0xfe) ? TwoByteOpCodes[il[index++]] : OneByteOpCodes[value];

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
                byte value = il[index++];
                OpCode op = (value == 0xfe) ? TwoByteOpCodes[il[index++]] : OneByteOpCodes[value];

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
                        member = (op.OperandType == OperandType.InlineField)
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

        // ============================================================
        // 8. SELF-DIAGNOSTICS
        // ============================================================
        public static string FormatResolvedSummary()
        {
            StringBuilder sb = new StringBuilder(256);
            sb.Append("AgingLevel=").Append(ResolvedAgingMemberName);
            sb.Append(" CachedPrice=").Append(ResolvedPriceFieldName);
            sb.Append(" PoolDict=").Append(MinePoolDictionaryField != null ? MinePoolDictionaryField.Name : "MISSING");
            sb.Append(" PoolFlag=").Append(MinePoolPrewarmFlagField != null ? MinePoolPrewarmFlagField.Name : "MISSING");
            sb.Append(" CustField=").Append(CustomerStateCustomerField != null ? CustomerStateCustomerField.Name : "MISSING");
            return sb.ToString();
        }
    }
}
