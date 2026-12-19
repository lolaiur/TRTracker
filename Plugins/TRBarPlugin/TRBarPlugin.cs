using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using TRShared;

namespace TRBarPlugin
{
    [BepInPlugin("com.lolaiur.trbar", "TRBar", "2.5.1")]
    [BepInProcess("TravellersRest.exe")]
    public class TRBarPlugin : BaseUnityPlugin
    {
        public static string LogPath;
        private static BarTrackerManager _managerRef;

        void Awake()
        {
            LogPath = Path.Combine(Path.Combine(Paths.GameRootPath, "ModLogs"), "bar_debug.txt");
            ModLog.Init(LogPath, "TRBar 2.5.1");
            Logger.LogInfo("TRBar 2.5.1");

            EnsureManager();

            // Do NOT unsubscribe in OnDestroy: with BepInEx HideManagerGameObject=false,
            // Unity destroys the bootstrap manager GO on the first scene transition.
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void EnsureManager()
        {
            if (_managerRef != null) return;
            _managerRef = FindObjectOfType<BarTrackerManager>();
            if (_managerRef != null) return;

            GameObject go = new GameObject("TRBar_Tracker");
            DontDestroyOnLoad(go);
            _managerRef = go.AddComponent<BarTrackerManager>();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            try
            {
                if (_managerRef == null)
                {
                    EnsureManager();
                }
                else
                {
                    _managerRef.OnSceneChanged();
                }
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(LogPath, "sceneLoad", "SceneLoad Err: " + ex.Message, 10f);
            }
        }
    }

    public class BarTrackerManager : MonoBehaviour
    {
        private GameObject _uiObj;
        private Text _mainText;
        private RectTransform _panelRT;
        private bool _showUI = true;

        private class KegData
        {
            public string Name;
            public int Qty;
            public float FlowRate;
            public int Id;
            public int PreviousQty;
            public string ColorHex;
            public bool Special;
            public int TrendState; // +1 trending, -1 unpopular, 0 neutral
        }

        private class FoodData
        {
            public string Name;
            public int Qty;
            public float FlowRate;
            public int PreviousQty;
            public bool Special;
            public int TrendState;
        }

        private readonly List<KegData> _kegs = new List<KegData>(16);
        private readonly List<FoodData> _food = new List<FoodData>(32);
        private readonly Dictionary<int, KegData> _kegMap = new Dictionary<int, KegData>(16);
        private readonly Dictionary<string, FoodData> _foodMap = new Dictionary<string, FoodData>(32);
        private readonly Dictionary<string, FoodData> _foodCounts = new Dictionary<string, FoodData>(32);

        private const float UpdateInterval = 2.0f;
        private const float FallbackDispenserRescan = 10.0f;
        private float _nextFallbackScanTime = 0f;
        private Coroutine _loopCoroutine;

        private TavernManager _cachedTavern;
        private DrinkDispensersManager _cachedDispenserMgr;
        private DrinkDispenser[] _fallbackDispensers = new DrinkDispenser[0];

        private static readonly FieldInfo TavernOpenField =
            typeof(TavernManager).GetField("_open", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo DispenserSpriteColorField =
            typeof(DrinkDispenser).GetField("_spriteColor", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo ItemInstanceItemField =
            typeof(ItemInstance).GetField("item", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo ItemIdField =
            typeof(Item).GetField("id", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly Dictionary<Item, string> _itemNameCache = new Dictionary<Item, string>(64);
        private readonly Dictionary<int, string> _colorHexCache = new Dictionary<int, string>(16);

        private readonly StringBuilder _sb = new StringBuilder(1024);
        private string _lastText;
        private static bool _bannerShown;

        void Start()
        {
            try
            {
                if (!_bannerShown)
                {
                    _bannerShown = true;
                    LoadStatusBanner banner = new GameObject("TRBar_LoadMsg").AddComponent<LoadStatusBanner>();
                    banner.ModName = "TRBar";
                    banner.SlotIndex = 2;
                    DontDestroyOnLoad(banner.gameObject);
                }
                CreateUI();
                EnsureGameLoop();
            }
            catch { }
        }

        void OnEnable() { EnsureGameLoop(); }

        void OnDisable()
        {
            if (_loopCoroutine != null)
            {
                StopCoroutine(_loopCoroutine);
                _loopCoroutine = null;
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F3))
            {
                _showUI = !_showUI;
                if (_uiObj != null)
                {
                    _uiObj.SetActive(_showUI);
                    if (_showUI)
                    {
                        try
                        {
                            ScanBar();
                            UpdateText();
                        }
                        catch { }
                    }
                }
            }
        }

        public void OnSceneChanged()
        {
            _cachedTavern = null;
            _cachedDispenserMgr = null;
            _fallbackDispensers = new DrinkDispenser[0];
            _nextFallbackScanTime = 0f;
            _itemNameCache.Clear();

            try
            {
                if (_uiObj == null) CreateUI();
                EnsureGameLoop();
            }
            catch { }
        }

        private void EnsureGameLoop()
        {
            if (_loopCoroutine == null)
            {
                _loopCoroutine = StartCoroutine(GameLoop());
            }
        }

        private IEnumerator GameLoop()
        {
            WaitForSecondsRealtime wait = new WaitForSecondsRealtime(UpdateInterval);
            while (true)
            {
                if (_uiObj == null) CreateUI();
                if (_showUI && _uiObj != null && _uiObj.activeInHierarchy)
                {
                    try
                    {
                        ScanBar();
                        UpdateText();
                    }
                    catch { }
                }
                yield return wait;
            }
        }

        private void CreateUI()
        {
            try
            {
                if (_uiObj != null) return;

                Font uiFont = UIFontUtil.GetUIFont();
                Font monoFont = UIFontUtil.GetMonoFont(12);

                _uiObj = new GameObject("TRBarCanvas");
                DontDestroyOnLoad(_uiObj);

                Canvas c = _uiObj.AddComponent<Canvas>();
                c.renderMode = RenderMode.ScreenSpaceOverlay;
                c.sortingOrder = 103;

                CanvasScaler cs = _uiObj.AddComponent<CanvasScaler>();
                cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                cs.referenceResolution = new Vector2(1920, 1080);

                _uiObj.AddComponent<GraphicRaycaster>();

                GameObject panel = new GameObject("TRBarPanel");
                panel.transform.SetParent(_uiObj.transform, false);

                Image border = panel.AddComponent<Image>();
                border.color = new Color(0.6f, 0.4f, 0.2f);
                border.raycastTarget = false;

                _panelRT = panel.GetComponent<RectTransform>();
                _panelRT.anchorMin = new Vector2(1, 1);
                _panelRT.anchorMax = new Vector2(1, 1);
                _panelRT.pivot = new Vector2(1, 1);
                _panelRT.anchoredPosition = new Vector2(-20, -585);
                _panelRT.sizeDelta = new Vector2(360, 400);

                GameObject bg = new GameObject("Background");
                bg.transform.SetParent(panel.transform, false);

                Image bgImg = bg.AddComponent<Image>();
                bgImg.color = new Color(0.15f, 0.1f, 0.05f, 0.98f);
                bgImg.raycastTarget = true;
                bg.AddComponent<WindowPointerFocus>();

                RectTransform bgRT = bg.GetComponent<RectTransform>();
                bgRT.anchorMin = Vector2.zero;
                bgRT.anchorMax = Vector2.one;
                bgRT.offsetMin = new Vector2(2, 2);
                bgRT.offsetMax = new Vector2(-2, -2);

                GameObject header = new GameObject("Header");
                header.transform.SetParent(bg.transform, false);

                Image hImg = header.AddComponent<Image>();
                hImg.color = new Color(0.25f, 0.15f, 0.05f, 1f);

                RectTransform headerRT = header.GetComponent<RectTransform>();
                headerRT.anchorMin = new Vector2(0, 1);
                headerRT.anchorMax = new Vector2(1, 1);
                headerRT.pivot = new Vector2(0, 1);
                headerRT.anchoredPosition = Vector2.zero;
                headerRT.sizeDelta = new Vector2(0, 30);

                GameObject hTitle = new GameObject("Title");
                hTitle.transform.SetParent(header.transform, false);
                Text ht = hTitle.AddComponent<Text>();
                if (uiFont != null) ht.font = uiFont;
                ht.text = "TR BAR TRACKER 2.5.1 (F3)";
                ht.alignment = TextAnchor.MiddleCenter;
                ht.color = new Color(1f, 0.8f, 0.4f);
                ht.fontSize = 14;
                ht.raycastTarget = false;

                RectTransform htRT = hTitle.GetComponent<RectTransform>();
                htRT.anchorMin = Vector2.zero;
                htRT.anchorMax = Vector2.one;
                htRT.offsetMin = Vector2.zero;
                htRT.offsetMax = Vector2.zero;

                WindowDragger drag = header.AddComponent<WindowDragger>();
                drag.TargetRect = _panelRT;

                // --- SCROLL VIEW ---
                GameObject scrollObj = new GameObject("Scroll View");
                scrollObj.transform.SetParent(bg.transform, false);
                RectTransform scrollRT = scrollObj.AddComponent<RectTransform>();
                scrollRT.anchorMin = Vector2.zero;
                scrollRT.anchorMax = Vector2.one;
                scrollRT.offsetMin = new Vector2(10, 22);
                scrollRT.offsetMax = new Vector2(-24, -35);

                ScrollRect sr = scrollObj.AddComponent<ScrollRect>();
                sr.horizontal = false;
                sr.vertical = true;
                sr.scrollSensitivity = 25f;
                sr.movementType = ScrollRect.MovementType.Elastic;
                sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

                GameObject viewport = new GameObject("Viewport");
                viewport.transform.SetParent(scrollObj.transform, false);
                viewport.AddComponent<WindowPointerFocus>();
                RectTransform viewRT = viewport.AddComponent<RectTransform>();
                viewRT.anchorMin = Vector2.zero;
                viewRT.anchorMax = Vector2.one;
                viewRT.offsetMin = Vector2.zero;
                viewRT.offsetMax = Vector2.zero;
                viewport.AddComponent<RectMask2D>();
                Image vImg = viewport.AddComponent<Image>();
                vImg.color = new Color(0, 0, 0, 0);
                vImg.raycastTarget = true;
                sr.viewport = viewRT;

                GameObject content = new GameObject("Content");
                content.transform.SetParent(viewport.transform, false);
                RectTransform contentRT = content.AddComponent<RectTransform>();
                contentRT.anchorMin = new Vector2(0, 1);
                contentRT.anchorMax = new Vector2(1, 1);
                contentRT.pivot = new Vector2(0, 1);
                contentRT.sizeDelta = Vector2.zero;
                sr.content = contentRT;

                ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
                VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
                vlg.childControlHeight = true;
                vlg.childControlWidth = true;
                vlg.childForceExpandHeight = false;
                vlg.childForceExpandWidth = true;

                // --- SCROLLBAR ---
                GameObject scrollbarObj = new GameObject("Scrollbar Vertical");
                scrollbarObj.transform.SetParent(bg.transform, false);
                RectTransform sbRT = scrollbarObj.AddComponent<RectTransform>();
                sbRT.anchorMin = new Vector2(1, 0);
                sbRT.anchorMax = new Vector2(1, 1);
                sbRT.pivot = new Vector2(1, 1);
                sbRT.anchoredPosition = new Vector2(-4, -35);
                sbRT.sizeDelta = new Vector2(14, -58);

                Image sbBgImg = scrollbarObj.AddComponent<Image>();
                sbBgImg.color = new Color(0.1f, 0.1f, 0.1f, 0.5f);
                sbBgImg.raycastTarget = false;

                Scrollbar sb = scrollbarObj.AddComponent<Scrollbar>();
                sb.direction = Scrollbar.Direction.BottomToTop;
                sr.verticalScrollbar = sb;

                GameObject slidingArea = new GameObject("Sliding Area");
                slidingArea.transform.SetParent(scrollbarObj.transform, false);
                RectTransform slideRT = slidingArea.AddComponent<RectTransform>();
                slideRT.anchorMin = Vector2.zero;
                slideRT.anchorMax = Vector2.one;
                slideRT.offsetMin = Vector2.zero;
                slideRT.offsetMax = Vector2.zero;

                GameObject handle = new GameObject("Handle");
                handle.transform.SetParent(slidingArea.transform, false);
                RectTransform handleRT = handle.AddComponent<RectTransform>();
                handleRT.offsetMin = Vector2.zero;
                handleRT.offsetMax = Vector2.zero;
                Image handleImg = handle.AddComponent<Image>();
                handleImg.color = new Color(0.45f, 0.35f, 0.25f, 0.85f);
                sb.handleRect = handleRT;
                sb.targetGraphic = handleImg;

                // --- TEXT CONTENT ---
                GameObject textObj = new GameObject("ContentText");
                textObj.transform.SetParent(content.transform, false);
                _mainText = textObj.AddComponent<Text>();
                if (monoFont != null) _mainText.font = monoFont;
                _mainText.color = Color.white;
                _mainText.fontSize = 12;
                _mainText.lineSpacing = 1.1f;
                _mainText.alignment = TextAnchor.UpperLeft;
                _mainText.horizontalOverflow = HorizontalWrapMode.Overflow;
                _mainText.verticalOverflow = VerticalWrapMode.Overflow;
                _mainText.raycastTarget = false;

                // --- RESIZE GRIP ---
                GameObject grip = new GameObject("ResizeGrip");
                grip.transform.SetParent(bg.transform, false);
                RectTransform gripRT = grip.AddComponent<RectTransform>();
                gripRT.anchorMin = new Vector2(1, 0);
                gripRT.anchorMax = new Vector2(1, 0);
                gripRT.pivot = new Vector2(1, 0);
                gripRT.anchoredPosition = Vector2.zero;
                gripRT.sizeDelta = new Vector2(20, 20);

                Image gripImg = grip.AddComponent<Image>();
                gripImg.color = new Color(0.5f, 0.35f, 0.15f, 0.9f);

                GameObject tri = new GameObject("Triangle");
                tri.transform.SetParent(grip.transform, false);
                Text triText = tri.AddComponent<Text>();
                if (uiFont != null) triText.font = uiFont;
                triText.text = "\u25E2";
                triText.fontSize = 16;
                triText.color = new Color(1f, 0.9f, 0.7f, 0.8f);
                triText.alignment = TextAnchor.MiddleCenter;
                triText.raycastTarget = false;
                RectTransform triRT = tri.GetComponent<RectTransform>();
                triRT.anchorMin = Vector2.zero;
                triRT.anchorMax = Vector2.one;
                triRT.sizeDelta = Vector2.zero;

                ResizeHandler rh = grip.AddComponent<ResizeHandler>();
                rh.PanelRect = _panelRT;

                // --- COLLAPSE BUTTON ---
                GameObject btnObj = new GameObject("CollapseBtn");
                btnObj.transform.SetParent(header.transform, false);
                Image btnImg = btnObj.AddComponent<Image>();
                btnImg.color = new Color(0.18f, 0.28f, 0.18f, 1f);

                RectTransform btnRT = btnObj.GetComponent<RectTransform>();
                btnRT.anchorMin = new Vector2(1, 0.5f);
                btnRT.anchorMax = new Vector2(1, 0.5f);
                btnRT.pivot = new Vector2(1, 0.5f);
                btnRT.anchoredPosition = new Vector2(-5, 0);
                btnRT.sizeDelta = new Vector2(18, 18);

                Button btn = btnObj.AddComponent<Button>();
                btn.targetGraphic = btnImg;
                UIStyleUtil.ApplyButtonColors(btn, btnImg.color);

                GameObject btnLabelObj = new GameObject("Label");
                btnLabelObj.transform.SetParent(btnObj.transform, false);
                Text btnLabel = btnLabelObj.AddComponent<Text>();
                if (uiFont != null) btnLabel.font = uiFont;
                btnLabel.text = "-";
                btnLabel.alignment = TextAnchor.MiddleCenter;
                btnLabel.color = Color.white;
                btnLabel.fontStyle = FontStyle.Bold;
                btnLabel.raycastTarget = false;
                RectTransform btnLabelRT = btnLabelObj.GetComponent<RectTransform>();
                btnLabelRT.anchorMin = Vector2.zero;
                btnLabelRT.anchorMax = Vector2.one;
                btnLabelRT.offsetMin = Vector2.zero;
                btnLabelRT.offsetMax = Vector2.zero;

                CollapseHandler ch = btnObj.AddComponent<CollapseHandler>();
                ch.PanelRect = _panelRT;
                ch.ContentObj = scrollObj;
                ch.ExtraHideObj = scrollbarObj;
                ch.ExtraHideObj2 = grip;
                ch.ExpandedHeight = 400f;
                ch.CollapsedHeight = 34f;
                ch.Label = btnLabel;
                btn.onClick.AddListener(ch.OnToggle);

                _mainText.text = "Waiting for data...";
                UIRaycastUtil.Optimize(_uiObj);
                _uiObj.SetActive(_showUI);
                ModLog.WriteLine(TRBarPlugin.LogPath, "UI created (font=" + (monoFont != null ? monoFont.name : "null") + ")");
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(TRBarPlugin.LogPath, "CreateUI", "UI Err: " + ex.Message, 30f);
                if (_uiObj != null)
                {
                    Destroy(_uiObj);
                    _uiObj = null;
                }
            }
        }

        private Slot GetActiveDispenserSlot(DrinkDispenser d)
        {
            if (d == null || d.slots == null || d.slots.Length == 0) return null;
            if (!d.isBeerTap && d.slots.Length > 1 && d.slots[1] != null && d.slots[1].itemInstance != null)
            {
                return d.slots[1];
            }
            return d.slots[0];
        }

        private IList<DrinkDispenser> GetDispensersFast()
        {
            if (_cachedDispenserMgr == null)
            {
                _cachedDispenserMgr = FastReflection.GetStaticFieldSingleton<DrinkDispensersManager>();
            }
            if (_cachedDispenserMgr != null && _cachedDispenserMgr.allDrinkDispensers != null)
            {
                return _cachedDispenserMgr.allDrinkDispensers;
            }

            if (Time.unscaledTime >= _nextFallbackScanTime)
            {
                _fallbackDispensers = FindObjectsOfType<DrinkDispenser>();
                _nextFallbackScanTime = Time.unscaledTime + FallbackDispenserRescan;
            }
            return _fallbackDispensers;
        }

        private void ScanBar()
        {
            try
            {
                // --- 1. Tavern Open State (O(1) cached singleton) ---
                bool isOpen = false;
                if (_cachedTavern == null) _cachedTavern = FastReflection.GetStaticFieldSingleton<TavernManager>();
                if (_cachedTavern != null && TavernOpenField != null)
                {
                    isOpen = (bool)TavernOpenField.GetValue(_cachedTavern);
                }

                // O(1) static-field checks — zero FindObjectOfType scans.
                bool halloweenActive = FastReflection.GetStaticFieldSingleton<HalloweenEvent>() != null;
                Trends trends = null;
                try
                {
                    if (Trends.HasUnlockedTrends())
                    {
                        trends = FastReflection.GetStaticFieldSingleton<Trends>();
                    }
                }
                catch { }

                // --- 2. Track Taps & Service Barrels (O(1) manager list) ---
                _kegMap.Clear();
                for (int i = 0; i < _kegs.Count; i++) _kegMap[_kegs[i].Id] = _kegs[i];
                _kegs.Clear();

                IList<DrinkDispenser> dispensers = GetDispensersFast();
                for (int i = 0; i < dispensers.Count; i++)
                {
                    DrinkDispenser d = dispensers[i];
                    if (d == null || !d.isActiveAndEnabled) continue;

                    Slot slot = GetActiveDispenserSlot(d);
                    if (slot == null || slot.itemInstance == null) continue;

                    int qty;
                    OldKegInstance keg = slot.itemInstance as OldKegInstance;
                    if (keg != null)
                    {
                        qty = keg.beersLeft;
                    }
                    else if (slot.itemInstance is FoodInstance)
                    {
                        qty = slot.Stack;
                    }
                    else
                    {
                        continue;
                    }

                    int uniqueId = d.GetInstanceID();
                    Item itemObj = GetItemDef(slot.itemInstance);
                    string name = GetCachedItemName(itemObj, slot.itemInstance);
                    string colorHex = GetDispenserColorHex(d);

                    Food foodDef = itemObj as Food;
                    bool special = halloweenActive && foodDef != null && foodDef.halloweenFood;
                    int trendState = GetTrendState(trends, foodDef);

                    float rate = 0f;
                    KegData entry;
                    if (_kegMap.TryGetValue(uniqueId, out entry))
                    {
                        int diff = entry.PreviousQty - qty;
                        if (diff < 0)
                        {
                            // Refill/restock (e.g. autoloader) — preserve measured flow rate.
                            rate = entry.FlowRate;
                        }
                        else
                        {
                            if (diff > 0 && isOpen && diff < 20) rate = diff * (60f / UpdateInterval);
                            if (diff == 0) rate = Mathf.Lerp(entry.FlowRate, 0f, 0.1f);
                            else rate = Mathf.Lerp(entry.FlowRate, rate, 0.5f);
                        }

                        entry.PreviousQty = qty;
                        entry.Qty = qty;
                        entry.FlowRate = rate;
                        entry.Name = name;
                        entry.ColorHex = colorHex;
                        entry.Special = special;
                        entry.TrendState = trendState;
                        _kegs.Add(entry);
                    }
                    else
                    {
                        entry = new KegData();
                        entry.Id = uniqueId;
                        entry.Name = name;
                        entry.Qty = qty;
                        entry.PreviousQty = qty;
                        entry.FlowRate = 0f;
                        entry.ColorHex = colorHex;
                        entry.Special = special;
                        entry.TrendState = trendState;
                        _kegs.Add(entry);
                    }
                }
                _kegs.Sort(CompareKegs);

                // --- 3. Track Food (reuse pooled FoodData entries) ---
                _foodMap.Clear();
                for (int i = 0; i < _food.Count; i++) _foodMap[_food[i].Name] = _food[i];
                _food.Clear();

                BarMenuInventory barInv = BarMenuInventory.GetInstance();
                if (barInv != null && barInv.slots != null)
                {
                    _foodCounts.Clear();
                    Slot[] slots = barInv.slots;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        Slot slot = slots[i];
                        if (slot == null || slot.itemInstance == null) continue;
                        int stack = slot.Stack;
                        if (stack <= 0) continue;

                        Item itemObj = GetItemDef(slot.itemInstance);
                        string name = GetCachedItemName(itemObj, slot.itemInstance);

                        FoodData existing;
                        if (_foodCounts.TryGetValue(name, out existing))
                        {
                            existing.Qty += stack;
                        }
                        else
                        {
                            Food foodDef = itemObj as Food;
                            bool special = halloweenActive && foodDef != null && foodDef.halloweenFood;
                            int trendState = GetTrendState(trends, foodDef);

                            FoodData pooled;
                            if (!_foodMap.TryGetValue(name, out pooled))
                            {
                                pooled = new FoodData();
                                pooled.Name = name;
                                pooled.PreviousQty = stack;
                                pooled.FlowRate = 0f;
                            }
                            pooled.Qty = stack;
                            pooled.Special = special;
                            pooled.TrendState = trendState;
                            _foodCounts[name] = pooled;
                        }
                    }

                    foreach (KeyValuePair<string, FoodData> kv in _foodCounts)
                    {
                        FoodData fd = kv.Value;
                        if (_foodMap.ContainsKey(fd.Name))
                        {
                            int diff = fd.PreviousQty - fd.Qty;
                            float rate;
                            if (diff < 0)
                            {
                                rate = fd.FlowRate;
                            }
                            else
                            {
                                rate = (diff > 0 && isOpen && diff < 50) ? (diff * (60f / UpdateInterval)) : 0f;
                                if (diff == 0) rate = Mathf.Lerp(fd.FlowRate, 0f, 0.1f);
                                else rate = Mathf.Lerp(fd.FlowRate, rate, 0.5f);
                            }
                            fd.PreviousQty = fd.Qty;
                            fd.FlowRate = rate;
                        }
                        else
                        {
                            fd.PreviousQty = fd.Qty;
                            fd.FlowRate = 0f;
                        }
                        _food.Add(fd);
                    }
                    _food.Sort(CompareFood);
                }
            }
            catch (Exception ex)
            {
                ModLog.WriteErrorThrottled(TRBarPlugin.LogPath, "scan", "Scan Err: " + ex.Message, 30f);
            }
        }

        private static int CompareKegs(KegData a, KegData b)
        {
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        }

        private static int CompareFood(FoodData a, FoodData b)
        {
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        }

        private static int GetTrendState(Trends trends, Food food)
        {
            if (trends == null || food == null) return 0;
            try
            {
                if (trends.IsTrendingMeal(food)) return 1;
                if (trends.IsUnpopularTrendingMeal(food)) return -1;
            }
            catch { }
            return 0;
        }

        private static void AppendPaddedName(StringBuilder sb, string name, int maxLen, int padWidth, bool special, int trendState)
        {
            int len = name.Length > maxLen ? maxLen : name.Length;
            if (special) sb.Append("<color=#FFA500>");
            sb.Append(name, 0, len);
            if (special) sb.Append("</color>");

            if (trendState > 0)
            {
                sb.Append("<color=#66ff66>\u25B2</color>");
                len++;
            }
            else if (trendState < 0)
            {
                sb.Append("<color=#ff6666>\u25BC</color>");
                len++;
            }

            for (int i = len; i < padWidth; i++) sb.Append(' ');
        }

        private void UpdateText()
        {
            if (_mainText == null) return;
            try
            {
                _sb.Length = 0;
                _sb.Append("<size=13><b>TAPS (Flow/min)</b></size>\n");
                if (_kegs.Count == 0)
                {
                    _sb.Append("No Taps Found\n");
                }
                else
                {
                    for (int i = 0; i < _kegs.Count; i++)
                    {
                        KegData k = _kegs[i];
                        string c;
                        if (k.Qty >= 20) c = "green";
                        else if (k.Qty >= 11) c = "cyan";
                        else if (k.Qty >= 5) c = "white";
                        else c = "red";

                        if (!string.IsNullOrEmpty(k.ColorHex))
                        {
                            _sb.Append("<size=18><color=").Append(k.ColorHex).Append(">\u25CF</color></size> ");
                        }

                        AppendPaddedName(_sb, k.Name, 14, 15, k.Special, k.TrendState);
                        _sb.Append(" <color=").Append(c).Append('>');
                        if (k.Qty > 0)
                        {
                            string qStr = k.Qty.ToString();
                            for (int p = qStr.Length; p < 5; p++) _sb.Append(' ');
                            _sb.Append(qStr);
                        }
                        else
                        {
                            _sb.Append("EMPTY");
                        }
                        _sb.Append("</color> ");
                        string rateStr = k.FlowRate.ToString("F1");
                        for (int p = rateStr.Length; p < 5; p++) _sb.Append(' ');
                        _sb.Append(rateStr).Append('\n');
                    }
                }

                _sb.Append("\n--------------------------\n");
                _sb.Append("<size=13><b>FOOD (Flow/min)</b></size>\n");

                int shownFood = 0;
                for (int i = 0; i < _food.Count; i++)
                {
                    FoodData f = _food[i];
                    if (f.Qty <= 0 || f.Name == "Unknown") continue;
                    shownFood++;

                    AppendPaddedName(_sb, f.Name, 19, 20, f.Special, f.TrendState);
                    _sb.Append(' ');
                    string qStr = f.Qty.ToString();
                    for (int p = qStr.Length; p < 5; p++) _sb.Append(' ');
                    _sb.Append(qStr).Append(' ');
                    string rateStr = f.FlowRate.ToString("F1");
                    for (int p = rateStr.Length; p < 5; p++) _sb.Append(' ');
                    _sb.Append(rateStr).Append('\n');
                }
                if (shownFood == 0)
                {
                    _sb.Append("No Food Stocked\n");
                }

                UITextUtil.SetTextIfChanged(_mainText, _sb, ref _lastText);
            }
            catch
            {
                UITextUtil.SetTextIfChanged(_mainText, "Error");
            }
        }

        private string GetDispenserColorHex(DrinkDispenser dispenser)
        {
            if (dispenser == null || DispenserSpriteColorField == null) return "#FFFFFF";
            try
            {
                object raw = DispenserSpriteColorField.GetValue(dispenser);
                if (!(raw is SpriteColor)) return "#FFFFFF";
                SpriteColor sc = (SpriteColor)raw;
                Color32 c32 = sc.color;
                int rgbKey = (c32.r << 16) | (c32.g << 8) | c32.b;
                string hex;
                if (!_colorHexCache.TryGetValue(rgbKey, out hex))
                {
                    hex = "#" + ColorUtility.ToHtmlStringRGB(sc.color);
                    _colorHexCache[rgbKey] = hex;
                }
                return hex;
            }
            catch
            {
                return "#FFFFFF";
            }
        }

        private static Item GetItemDef(ItemInstance instance)
        {
            if (instance == null || ItemInstanceItemField == null) return null;
            try { return ItemInstanceItemField.GetValue(instance) as Item; } catch { return null; }
        }

        private string GetCachedItemName(Item itemObj, ItemInstance instance)
        {
            if (itemObj != null)
            {
                string cached;
                if (_itemNameCache.TryGetValue(itemObj, out cached)) return cached;

                string resolved = ResolveCleanItemName(itemObj, instance);
                _itemNameCache[itemObj] = resolved;
                return resolved;
            }
            return ResolveCleanItemName(null, instance);
        }

        private static string ResolveCleanItemName(Item itemObj, ItemInstance instance)
        {
            string name = null;
            if (itemObj != null)
            {
                try
                {
                    if (!string.IsNullOrEmpty(itemObj.nameId))
                    {
                        name = LocalisationSystem.Get(itemObj.nameId);
                    }
                    if (string.IsNullOrEmpty(name) && ItemIdField != null)
                    {
                        int idVal = (int)ItemIdField.GetValue(itemObj);
                        name = LocalisationSystem.Get("Items/item_name_" + idVal);
                    }
                }
                catch { }

                if (string.IsNullOrEmpty(name))
                {
                    name = itemObj.name;
                }
            }

            if (string.IsNullOrEmpty(name) && instance != null)
            {
                string raw = instance.ToString();
                if (!string.IsNullOrEmpty(raw))
                {
                    int dash = raw.IndexOf('-');
                    name = dash >= 0 ? raw.Substring(dash + 1).Trim() : raw;
                }
            }

            if (!string.IsNullOrEmpty(name))
            {
                int sep = name.LastIndexOf(" - ", StringComparison.Ordinal);
                if (sep >= 0) name = name.Substring(sep + 3).Trim();
                if (name.EndsWith("(Food)", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 6).Trim();
            }

            return string.IsNullOrEmpty(name) ? "Unknown" : name;
        }
    }
}
